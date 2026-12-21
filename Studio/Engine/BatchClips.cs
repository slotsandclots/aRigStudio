using System.Globalization;

namespace Studio;

// The "clip" and "ease" instructions: several animations in one project, and how motion moves
// between keys.
public sealed partial class Session
{
    const string ClipUsage = "Try clip list, clip new Walk, clip copy Run, clip rename Jog, clip use Walk, clip delete Walk or clip length 48.";
    const string EaseUsage = "Write it like this: ease 24 smooth   (or: ease all smooth; kinds: linear, smooth, in, out, hold, overshoot)";

    partial void RunClipCommand(string[] w, string rest, ref bool handled)
    {
        if (Same(w[0], "clip")) { handled = true; RunClip(w); }
        else if (Same(w[0], "ease")) { handled = true; RunEase(w); }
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
