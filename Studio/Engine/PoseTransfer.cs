using System.Text.Json;

namespace Studio;

public sealed partial class Session
{
    void ApplySavedPose(string[] w)
    {
        bool copy = Same(w[0], "blend-pose");
        string usage = copy ? "blend-pose left-arm 75 12 36 salute.arigpose" : "apply-pose whole-pose 100 salute.arigpose";
        int offset = copy ? 5 : 3;
        if (w.Length <= offset) throw Problem("Try " + usage);
        string region = SavedPose.Regions.FirstOrDefault(r => Same(r.Replace(' ', '-'), w[1]))
            ?? throw Problem("Choose whole-pose, left-arm, right-arm, left-hand, right-hand, legs, torso or face.");
        if (!int.TryParse(w[2].TrimEnd('%'), out int strength)) throw Problem("Try " + usage);
        int start = copy ? WholeNumber(w[3], usage) : Scene.Playhead;
        int end = copy ? WholeNumber(w[4], usage) : start;
        var pose = SavedPose.Load(PathOf(string.Join(' ', w.Skip(offset))));
        int skipped = pose.Apply(Scene, Rig, region, strength, start, end, copy, Remember);
        Rig.Update(Scene);
        Say($"Applied {region} at {strength}% to {Scene.Clip}. {skipped} unmatched controls left alone.");
    }
}

// A portable pose contains only local humanoid rotations and expression weights.
// Explicit zeroes distinguish a relaxed joint from one missing on the source.
internal sealed record SavedPose(int Version, Dictionary<string, float> Values)
{
    internal static readonly string[] Regions =
        ["Whole pose", "Left arm", "Right arm", "Left hand", "Right hand", "Legs", "Torso", "Face"];

    static IEnumerable<string> Channels(Rig rig, string region)
    {
        var bones = rig.Base.Concat(rig.Bones).Select(b => b.Name).ToHashSet();
        var joints = new List<string>();
        bool all = region == "Whole pose";
        if (all || region == "Torso") joints.AddRange(["hips", "spine", "chest", "upperChest", "neck", "head"]);
        foreach (string side in new[] { "left", "right" })
        {
            string label = side == "left" ? "Left" : "Right";
            if (all || region == label + " arm")
                joints.AddRange([side + "Shoulder", side + "UpperArm", side + "LowerArm"]);
            if (all || region == label + " hand" || region == label + " arm")
            {
                joints.Add(side + "Hand");
                if (all || region == label + " hand")
                    foreach (string finger in Hands.Fingers)
                        joints.AddRange(Hands.Segments.Select(part => side + finger + part));
            }
            if (all || region == "Legs")
                joints.AddRange([side + "UpperLeg", side + "LowerLeg", side + "Foot", side + "Toes"]);
            if (all || region == "Face") joints.Add(side + "Eye");
        }
        foreach (string joint in joints.Where(bones.Contains))
            foreach (char axis in "xyz") yield return $"r/{joint}/{axis}";
        if (all || region == "Face")
            foreach (string expression in rig.Expressions.Distinct()) yield return "f/" + expression;
    }

    internal static SavedPose Capture(Scene scene, Rig rig)
    {
        var values = Channels(rig, "Whole pose").ToDictionary(k => k, k => scene.Get(k));
        if (values.Count == 0) throw new InvalidOperationException("Choose a character with matching joints or expressions.");
        return new(1, values);
    }

    internal void Save(string path) => Scene.Write(path, JsonSerializer.SerializeToUtf8Bytes(this));

    internal static SavedPose Load(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > 1_048_576) throw new InvalidDataException("This pose file is too large.");
        SavedPose? pose;
        try { pose = JsonSerializer.Deserialize<SavedPose>(stream); }
        catch (JsonException e) { throw new InvalidDataException("Cannot read this aRigStudio pose file.", e); }
        if (pose is not { Version: 1, Values.Count: > 0 } ||
            pose.Values.Any(p => !float.IsFinite(p.Value) || Math.Abs(p.Value) > 3600 ||
                !(p.Key.StartsWith("r/") || p.Key.StartsWith("f/") && p.Value is >= 0 and <= 1)))
            throw new InvalidDataException("Choose a valid aRigStudio pose file.");
        return pose;
    }

    // Validate and match before changing a project or pushing an undo entry.
    internal int Apply(Scene scene, Rig rig, string region, int percent, int start, int end,
        bool copy, Action remember)
    {
        if (scene.Pending) throw new InvalidOperationException("Record or discard the current pose first.");
        if (percent is < 1 or > 100) throw new InvalidOperationException("Use a strength from 1 to 100 percent.");
        if (start < 0 || start > end || end > scene.End || (!copy && start != end))
            throw new InvalidOperationException("Choose frames inside the clip, earliest first.");
        if (copy && scene.Keys.Count < 2) throw new InvalidOperationException("Record two keys before correcting a clip.");
        var channels = Channels(rig, region).ToArray();
        var shared = channels.Where(Values.ContainsKey).ToArray();
        if (shared.Length == 0) throw new InvalidOperationException("This pose and character have no matching controls for that region.");

        void Mix(Dictionary<string, float> pose, float fraction)
        {
            foreach (string k in shared)
            {
                float from = pose.GetValueOrDefault(k);
                float delta = Values[k] - from;
                if (k.StartsWith("r/")) delta = MathF.IEEERemainder(delta, 360);
                if (delta != 0) pose[k] = from + fraction * delta;
            }
        }

        remember();
        float amount = percent / 100f;
        if (!copy && scene.Keys.Count == 0) Mix(scene.Values, amount);
        else
        {
            if (copy)
            {
                string prefix = scene.Clip.Length > 44 ? scene.Clip[..44] : scene.Clip;
                scene.CopyClip(scene.FreeClipName(prefix + " edit"));
            }
            // Both endpoints are included. Fade only inside the range, never into adjacent frames.
            int fade = Math.Min(6, (end - start) / 2);
            MotionLayer.Apply(scene, start, end, (i, pose) =>
            {
                int distance = Math.Min(i, end - start - i);
                float weight = fade == 0 ? 1 : Easing.Share(Easing.Smooth, Math.Min(1, distance / (float)fade));
                if (weight > 0) Mix(pose, amount * weight);
            }, replaceEndpoints: true);
            scene.Seek(copy ? (start + end) / 2 : start);
        }
        return channels.Length - shared.Length;
    }
}

// Review settings belong to the player, never the saved clip or exported frames.
internal readonly record struct PreviewLoop(int First, int Last, double Speed)
{
    internal int FrameAt(int origin, double seconds)
    {
        int length = Last - First + 1;
        int offset = origin < First || origin > Last ? 0 : origin - First;
        return First + (int)((offset + Math.Floor(seconds * Scene.Fps * Speed)) % length);
    }
}
