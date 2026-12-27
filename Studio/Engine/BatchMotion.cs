namespace Studio;

// The "motion" instruction: brings in animations made in other programs.
public sealed partial class Session
{
    const string MotionUsage = "Write it like this: motion import walk.fbx as Walk   (or: motion list walk.fbx; also: take Run, take all, from 1 to 4, in-place, face-front, loose-feet, loose-hands, no-face, joints names.txt)";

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
            Say($"Animations in {name}: " + string.Join(", ", MotionFile.Open(PathOf(name)).Takes.Select(t => $"{t.Name} ({t.Seconds.ToString("0.##", Plain)} seconds)")) + ".");
            return;
        }
        if (!Same(w[1], "import")) throw Problem(MotionUsage);
        var options = ReadMotionOptions(w[(end + 1)..]);
        NeedRecordedPose();
        foreach (var made in MotionRetarget.Import(Scene, Rig, MotionFile.Open(PathOf(name)), options, Remember))
        {
            Say($"Brought in \"{made.Clip}\" from {name}: {Count(made.Frames, "frame")} ({(made.Frames / (float)Scene.Fps).ToString("0.##", Plain)} seconds), fitted to this character.");
            foreach (string note in made.Notes) Say(note);
        }
    }
    MotionOptions ReadMotionOptions(string[] w)
    {
        static bool Word(string x) => Simple(x) is "as" or "take" or "from" or "to" or "inplace" or "facefront" or "loosefeet" or "loosehands" or "noface" or "joints";
        var options = new MotionOptions();
        for (int i = 0; i < w.Length;)
        {
            string word = Simple(w[i++]);
            string Text()
            {
                int start = i;
                // Quotes let a name hold one of the setting words.
                if (i < w.Length && w[i].StartsWith('"')) { while (i < w.Length && !(w[i].EndsWith('"') && (i > start || w[i].Length > 1))) i++; i = Math.Min(i + 1, w.Length); }
                else while (i < w.Length && !Word(w[i])) i++;
                return i > start ? string.Join(' ', w[start..i]).Trim('"') : throw Problem($"\"{word}\" needs something after it. " + MotionUsage);
            }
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
        return options;
    }
}
