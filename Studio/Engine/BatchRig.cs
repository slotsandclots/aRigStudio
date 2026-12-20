namespace Studio;

// CLI batch commands for anime poses, showcase animation, spring physics, and grouped GLB export.
public sealed partial class Session
{
    partial void RunRigCommand(string[] w, string rest, ref bool handled)
    {
        string cmd = w[0].ToLowerInvariant();
        if (cmd == "pose")
        {
            if (w.Length == 2 && Poses.IsPreset(w[1]))
            {
                NeedCharacter("pose");
                Remember();
                Poses.Apply(Scene, Rig, w[1]);
                Posed();
                Say($"Applied pose \"{w[1]}\".");
                handled = true;
            }
            return;
        }

        if (Same(cmd, "showcase-anim"))
        {
            if (w.Length != 1) throw Problem("Write it like this: showcase-anim");
            NeedCharacter("showcase-anim");
            Remember();
            Poses.ShowcaseAnim(Scene, Rig);
            Say($"Loaded the showcase animation (frames 0 to {Scene.End}).");
            handled = true;
            return;
        }

        if (cmd == "physics")
        {
            if (w.Length < 2)
                throw Problem("Write it like this: physics settle [steps]   or   physics bake [warmup]   or   physics clear");
            NeedCharacter("physics");
            string sub = w[1].ToLowerInvariant();
            switch (sub)
            {
                case "settle":
                {
                    if (w.Length > 3) throw Problem("Write it like this: physics settle [steps]");
                    int steps = w.Length == 3 ? Math.Clamp((int)Number(w[2]), 1, 240) : 24;
                    Remember();
                    SpringSolver.SolveStatic(Scene, Rig, steps);
                    Posed();
                    Say($"Settled spring physics ({steps} steps).");
                    handled = true;
                    return;
                }
                case "bake":
                {
                    if (w.Length > 3) throw Problem("Write it like this: physics bake [warmup]");
                    int warmup = w.Length == 3 ? Math.Clamp((int)Number(w[2]), 0, 120) : 12;
                    Remember();
                    SpringSolver.BakeToScene(Scene, Rig, warmup);
                    Say($"Baked spring physics across frames 0 to {Scene.End} (warmup {warmup}).");
                    handled = true;
                    return;
                }
                case "clear":
                {
                    if (w.Length != 2) throw Problem("Write it like this: physics clear");
                    Remember();
                    SpringSolver.Clear(Scene, Rig);
                    Posed();
                    Say("Cleared spring physics rotations.");
                    handled = true;
                    return;
                }
                default:
                    throw Problem($"Unknown physics action \"{w[1]}\". Use: physics settle [steps], physics bake [warmup], or physics clear.");
            }
        }

        if (Same(cmd, "export-grouped"))
        {
            if (w.Length < 2)
                throw Problem("Write it like this: export-grouped my-character.glb   (or: export-grouped my-character.glb for unreal)");
            var profile = ExportProfiles.Neutral;
            string file = rest;
            if (w.Length >= 4 && w[^2].Equals("for", StringComparison.OrdinalIgnoreCase))
            {
                try { profile = ExportProfiles.Find(w[^1]); }
                catch (ArgumentException) { throw Problem($"Unknown export target \"{w[^1]}\". Use: for unreal, for unity, or leave it off for Blender and other tools."); }
                file = string.Join(' ', w.Skip(1).SkipLast(2));
            }
            Directory.CreateDirectory(Path.GetDirectoryName(PathOf(file))!);
            Rig.Update(Scene);
            Scene.Write(PathOf(file), Export.Glb(Scene, Rig, profile, groupMaterials: true));
            Rig.Update(Scene);
            Say("Exported grouped " + file + " for " + profile.Label);
            handled = true;
        }
    }
}
