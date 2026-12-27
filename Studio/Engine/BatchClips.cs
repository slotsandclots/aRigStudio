using System.Globalization;

namespace Studio;

// The "clip" and "ease" instructions: several animations in one project, and how motion moves
// between keys.
public sealed partial class Session
{
    const string ClipUsage = "Try clip list, clip new Walk, clip copy Run, clip rename Jog, clip use Walk, clip delete Walk, clip length 48, clip join Fight from Walk, Jab or clip place 0 1.2 facing 180.";
    const string EaseUsage = "Write it like this: ease 24 smooth   (or: ease all smooth; kinds: linear, smooth, in, out, hold, overshoot)";
    const string JoinUsage = "Write it like this: clip join Fight from Walk, Jab, Kick blend 6   (blend is optional; add as-placed to leave every clip where it is)";
    const string PlaceUsage = "Write it like this: clip place 0 1.2 facing 180   (facing is optional)";
    const string TimeUsage = "Write it like this: time 24 to 40 at 30%   (add smooth to ease into it; or: time freeze 26 for 4)";

    partial void RunClipCommand(string[] w, string rest, ref bool handled)
    {
        if (Same(w[0], "clip")) { handled = true; RunClip(w); }
        else if (Same(w[0], "ease")) { handled = true; RunEase(w); }
        else if (Same(w[0], "time")) { handled = true; RunTime(w); }
    }
    // The clip methods check everything before they change anything, so a refused one leaves
    // nothing to undo.
    void EditClips(Action edit)
    {
        Remember();
        try { edit(); }
        catch { undo.Pop(); throw; }
        Rig.Update(Scene);
    }
    void NeedRecordedPose()
    {
        if (Scene.Pending) throw Problem("The current pose has not been recorded. Use key to record it first.");
    }
    static string Count(int n, string what) => n == 1 ? $"1 {what}" : $"{n} {what}s";
    void RunClip(string[] w)
    {
        if (w.Length < 2) throw Problem(ClipUsage);
        string action = w[1].ToLowerInvariant(), name = string.Join(' ', w.Skip(2)).Trim('"');
        if (action == "list")
        {
            if (w.Length != 2) throw Problem("Write it like this: clip list");
            ListClips();
            return;
        }
        if (action == "join") { JoinClips(w); return; }
        if (action == "place") { PlaceClip(w); return; }
        if (action is not ("new" or "copy" or "rename" or "use" or "delete" or "length")) throw Problem($"Unknown clip action \"{w[1]}\". {ClipUsage}");
        if (w.Length < 3) throw Problem(action == "length" ? "Write it like this: clip length 48" : $"Write it like this: clip {action} Walk");
        string before = Scene.Clip;
        switch (action)
        {
            case "new":
                NeedRecordedPose();
                EditClips(() => Scene.NewClip(name));
                Say($"Started clip \"{Scene.Clip}\" from the current pose. It has no keys yet and is {Count(Scene.End, "frame")} long.");
                break;
            case "copy":
                NeedRecordedPose();
                EditClips(() => Scene.CopyClip(name));
                Say($"Copied \"{before}\" to \"{Scene.Clip}\". Changes now go to \"{Scene.Clip}\".");
                break;
            case "rename":
                EditClips(() => Scene.RenameClip(name));
                Say($"Renamed clip \"{before}\" to \"{Scene.Clip}\".");
                break;
            case "use":
                NeedRecordedPose();
                EditClips(() => Scene.UseClip(name));
                Say($"Using clip \"{Scene.Clip}\", at frame {Scene.Playhead} of {Scene.End}.");
                break;
            case "delete":
                string? doomed = Scene.FindClip(name);
                if (doomed == Scene.Clip && Scene.ClipCount > 1) NeedRecordedPose();
                EditClips(() => Scene.DeleteClip(name));
                Say($"Deleted clip \"{doomed}\"." + (Scene.Clip == before ? "" : $" Now using \"{Scene.Clip}\"."));
                break;
            case "length":
                if (w.Length != 3 || !int.TryParse(w[2], NumberStyles.None, Plain, out int frames))
                    throw Problem("Give the length as a whole number of frames, 24 to a second. For two seconds: clip length 48");
                EditClips(() => Scene.SetLength(frames));
                Say($"Clip \"{Scene.Clip}\" is now {Count(frames, "frame")} long ({(frames / (float)Scene.Fps).ToString("0.##", Plain)} seconds).");
                break;
        }
    }
    static string Seconds(int frames) => $"{Count(frames, "frame")} long ({(frames / (float)Scene.Fps).ToString("0.##", Plain)} seconds)";
    static int WholeNumber(string word, string usage) => int.TryParse(word, NumberStyles.None, Plain, out int n) ? n : throw Problem($"\"{word}\" is not a whole number of frames. {usage}");
    void JoinClips(string[] w)
    {
        int from = Array.FindIndex(w, 2, x => Same(x, "from")), end = w.Length;
        // Quotes let the new name hold the word "from".
        if (w.Length > 2 && w[2].StartsWith('"') && Array.FindIndex(w, 2, x => x.Length > 1 && x.EndsWith('"')) is > 0 and var quoted) from = Array.FindIndex(w, quoted + 1, x => Same(x, "from"));
        if (from < 3) throw Problem(JoinUsage);
        bool asPlaced = false;
        int blend = 6;
        bool seen = false;
        // The settings come after the names, in either order.
        while (end > from + 1)
        {
            if (!asPlaced && Same(w[end - 1], "as-placed")) { asPlaced = true; end--; }
            else if (!seen && end > from + 2 && Same(w[end - 2], "blend") && !w[end - 1].EndsWith('"') &&
                (int.TryParse(w[end - 1], NumberStyles.None, Plain, out _) || Scene.FindClip(string.Join(' ', w[(from + 1)..end]).Split(',')[^1].Trim()) == null))
            {
                blend = WholeNumber(w[end - 1], JoinUsage);
                seen = true; end -= 2;
            }
            else break;
        }
        string[] names = [.. string.Join(' ', w[(from + 1)..end]).Split(',').Select(n => n.Trim().Trim('"').Trim())];
        if (names.Contains("")) throw Problem(JoinUsage);
        NeedRecordedPose();
        int frames = ClipMoves.Join(Scene, Rig, string.Join(' ', w[2..from]).Trim('"'), names, blend, asPlaced, Remember);
        Say($"Joined {string.Join(", ", names)} into \"{Scene.Clip}\", {Seconds(frames)}. The original clips are unchanged.");
    }
    void PlaceClip(string[] w)
    {
        if (w.Length is not (4 or 6) || w.Length == 6 && !Same(w[4], "facing")) throw Problem(PlaceUsage);
        if (w.Skip(2).Any(x => x.EndsWith('%'))) throw Problem(PlaceUsage);
        float x = Number(w[2]), z = Number(w[3]);
        float? facing = w.Length == 6 ? Number(w[5]) : null;
        if (Scene.Keys.Count > 0) NeedRecordedPose();
        float faces = ClipMoves.Place(Scene, Rig, x, z, facing, Remember);
        string where = $"at {x.ToString("0.###", Plain)} {z.ToString("0.###", Plain)}, facing {(MathF.Round(faces, 1) + 0f).ToString("0.#", Plain)} degrees";
        Say(Scene.Keys.Count > 0 ? $"Clip \"{Scene.Clip}\" now starts {where}." : $"The pose now stands {where}.");
    }
    void RunTime(string[] w)
    {
        if (w.Length == 5 && Same(w[1], "freeze") && Same(w[3], "for"))
        {
            int frame = WholeNumber(w[2], TimeUsage), extra = WholeNumber(w[4], TimeUsage);
            NeedRecordedPose();
            ClipMoves.Freeze(Scene, Rig, frame, extra, Remember);
            Say($"Frame {frame} now stays for {Count(extra, "extra frame")}. The clip is {Seconds(Scene.End)}.");
            return;
        }
        bool smooth = w.Length == 7 && Same(w[6], "smooth");
        if (w.Length != 6 && !smooth || !Same(w[2], "to") || !Same(w[4], "at")) throw Problem(TimeUsage);
        int start = WholeNumber(w[1], TimeUsage), end = WholeNumber(w[3], TimeUsage);
        // Without the sign, 30 could mean thirty percent or thirty times as fast.
        if (!w[5].EndsWith('%')) throw Problem("Give the speed as a percentage, such as 30% for slow motion or 200% for twice as fast.");
        float speed = Number(w[5]);
        NeedRecordedPose();
        int length = ClipMoves.Retime(Scene, Rig, start, end, speed, smooth, Remember);
        Say(length == end - start && speed != 1 ? $"Frames {start} to {end} are too few for that speed to make a difference, so nothing moved."
            : $"Frames {start} to {end} now play at {w[5]}{(smooth ? ", easing in and out," : "")} and take {Count(length, "frame")}. The clip is {Seconds(Scene.End)}.");
    }
    void RunEase(string[] w)
    {
        if (w.Length < 3) throw Problem(EaseUsage);
        string kind = Simple(string.Concat(w.Skip(2))) switch
        {
            "linear" or "none" => Easing.Linear,
            "smooth" or "easeinout" or "inout" => Easing.Smooth,
            "in" or "easein" => Easing.In,
            "out" or "easeout" => Easing.Out,
            "hold" => Easing.Hold,
            "overshoot" => Easing.Overshoot,
            _ => throw Problem($"There is no easing called \"{string.Join(' ', w.Skip(2))}\". Kinds: linear, smooth, in, out, hold, overshoot.")
        };
        if (Scene.Keys.Count == 0) throw Problem("This clip has no keys yet. Record poses with key first.");
        int[] frames;
        if (Same(w[1], "all")) frames = [.. Scene.Keys.Keys];
        else if (!int.TryParse(w[1], NumberStyles.None, Plain, out int frame)) throw Problem(EaseUsage);
        else if (!Scene.Keys.ContainsKey(frame)) throw Problem($"There is no key at frame {frame}. Keys at: {string.Join(", ", Scene.Keys.Keys)}.");
        else frames = [frame];
        NeedRecordedPose();
        EditClips(() =>
        {
            foreach (int f in frames) Scene.SetEase(f, kind);
            Scene.Seek(Scene.Playhead);
        });
        string where = Same(w[1], "all") ? "every key" : $"the key at frame {frames[0]}";
        bool waits = !Same(w[1], "all") && frames[0] == Scene.Keys.Keys.Last();
        Say($"Motion after {where} is now {kind}." + (waits ? " It is the last key, so this shows once there is a later one." : ""));
    }
    void ListClips()
    {
        Scene.TidyClips();
        string Describe(string name)
        {
            var other = name == Scene.Clip ? null : Scene.OtherClips?.Find(c => c.Name == name);
            int keys = (other?.Keys ?? Scene.Keys).Count;
            return $"{name} ({(other == null ? "in use, " : "")}{Count(other?.End ?? Scene.End, "frame")}, {(keys == 0 ? "no keys" : Count(keys, "key"))})";
        }
        Say("Clips: " + string.Join(", ", Scene.ClipNames().Select(Describe)) + ".");
        if (Scene.Eases != null) Say("Easing: " + string.Join(", ", Scene.Eases.Select(e => $"frame {e.Key} {e.Value}")) + ".");
    }
    partial void DescribeClips()
    {
        Scene.TidyClips();
        if (Scene.ClipCount > 1 || Scene.Eases != null) ListClips();
    }
}
