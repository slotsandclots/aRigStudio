namespace Studio;

// The "motion" instruction: brings in animations made in other programs.
public sealed partial class Session
{
    const string MotionUsage = "Write it like this: motion import walk.fbx as Walk   (or: motion list walk.fbx; also: take Run, take all, from 1 to 4, in-place, face-front, loose-feet, loose-hands, no-face, face KeyAction, joints names.txt)";

    partial void RunMotionCommand(string[] w, string rest, ref bool handled)
    {
        if (!Same(w[0], "motion")) return;
        handled = true;
        if (w.Length < 3) throw Problem(MotionUsage);
        // The file name can hold spaces, so it runs until its ending.
        int end = Array.FindIndex(w, 2, x => Path.GetExtension(x.Trim('"')).ToLowerInvariant() is ".fbx" or ".glb" or ".gltf" or ".vrm" or ".vrma" or ".bvh");
        if (end < 0) throw Problem("Animations can come from FBX, GLB, glTF, VRMA and BVH files. " + MotionUsage);
        string name = string.Join(' ', w[2..(end + 1)]).Trim('"');
        if (Same(w[1], "list"))
        {
            if (w.Length != end + 1) throw Problem("Write it like this: motion list walk.fbx");
            var held = MotionFile.Open(PathOf(name));
            Say($"Animations in {name}: " + string.Join(", ", held.Takes.Select(t => $"{t.Name} ({t.Seconds.ToString("0.##", Plain)} seconds)")) + "." +
                (held.FaceTakes.Count == 0 ? "" : $" These only move the face, and can be laid over one of those with \"face\": {string.Join(", ", held.FaceTakes.Select(t => t.Name))}."));
            return;
        }
        if (!Same(w[1], "import")) throw Problem(MotionUsage);
        var options = ReadMotionOptions(w[(end + 1)..], out string? face);
        if (face != null && options.NoFace) throw Problem("Use either face or no-face, not both.");
        NeedRecordedPose();
        var file = MotionFile.Open(PathOf(name));
        if (options.Take is { } take && file.OnlyMovesFace(take) is { } why) throw Problem(why);
        if (face != null) file = file.WithFace(face);
        foreach (var made in MotionRetarget.Import(Scene, Rig, file, options, Remember))
        {
            Say($"Brought in \"{made.Clip}\" from {name}: {Count(made.Frames, "frame")} ({(made.Frames / (float)Scene.Fps).ToString("0.##", Plain)} seconds), fitted to this character.");
            foreach (string note in made.Notes) Say(note);
        }
    }
    MotionOptions ReadMotionOptions(string[] w, out string? face)
    {
        string? laid = null;
        static bool Word(string x) => Simple(x) is "as" or "take" or "from" or "to" or "inplace" or "facefront" or "loosefeet" or "loosehands" or "noface" or "joints";
        // "face" is also a likely end of a name, as in "as Sad face", so it only counts with a name after it.
        bool Starts(int i) => Word(w[i]) || Same(w[i], "face") && i + 1 < w.Length && !Word(w[i + 1]);
        var options = new MotionOptions();
        for (int i = 0; i < w.Length;)
        {
            string word = Simple(w[i++]);
            string Text()
            {
                int start = i;
                // Quotes let a name hold one of the setting words.
                if (i < w.Length && w[i].StartsWith('"')) { while (i < w.Length && !(w[i].EndsWith('"') && (i > start || w[i].Length > 1))) i++; i = Math.Min(i + 1, w.Length); }
                else while (i < w.Length && (!Starts(i) || i == start && Same(w[i], "face"))) i++;
                return i > start ? string.Join(' ', w[start..i]).Trim('"') : throw Problem($"\"{word}\" needs something after it. " + MotionUsage);
            }
            if (word == "face") { laid = Text(); continue; }
            options = word switch
            {
                "as" => options with { Name = Text() },
                "take" => Text() is var take && Same(take, "all") ? options with { All = true } : options with { Take = take },
                "from" => options with { From = Number(Text()) },
                "to" => options with { To = Number(Text()) },
                "inplace" => options with { InPlace = true },
                "facefront" => options with { FaceFront = true },
                "loosefeet" => options with { LooseFeet = true },
                "loosehands" => options with { LooseHands = true },
                "noface" => options with { NoFace = true },
                "joints" => options with { Joints = MotionNames.Spelled(PathOf(Text())) },
                _ => throw Problem($"Unknown setting \"{w[i - 1]}\". " + MotionUsage)
            };
        }
        face = laid;
        return options;
    }
}
