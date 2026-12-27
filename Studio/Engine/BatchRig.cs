namespace Studio;

// CLI batch commands for anime poses, showcase animation, spring physics, and grouped GLB export.
public sealed partial class Session
{
    partial void RunRigCommand(string[] w, string rest, ref bool handled)
    {
        string cmd = w[0].ToLowerInvariant();
        if (cmd is "breathe" or "visemes" or "voice" || cmd == "expression" && !OwnExpressionWords(w))
        {
            float Strength(int index) => w.Length > index ? Within("Strength", w[index], .1f, 1) : 1;
            switch (cmd)
            {
                case "breathe":
                    if (w.Length > 2) throw Problem("Use breathe or breathe 70%.");
                    Performance.Breathe(Scene, Rig, Strength(1), Remember);
                    break;
                case "expression":
                    if (w.Length is < 2 or > 3) throw Problem("Use expression concern 80%.");
                    Performance.Express(Scene, Rig, w[1].ToLowerInvariant(), Strength(2), Remember);
                    break;
                case "voice":
                    if (w.Length is < 2 or > 3) throw Problem("Use voice dialogue.wav 80%.");
                    using (var wav = File.OpenRead(PathOf(w[1])))
                        LipSync.Voice(Scene, Rig, wav, Strength(2), Remember);
                    break;
                default:
                    LipSync.Cues(Scene, Rig, rest, 1, Remember);
                    break;
            }
            Rig.Update(Scene);
            Say($"Applied {cmd} to {Scene.Clip}.");
            handled = true;
            return;
        }
        if (cmd == "gesture")
        {
            if (w.Length is < 2 or > 3) throw Problem("Use gesture blink or gesture smile 80%.");
            FacialMotion.Add(Scene, Rig, w[1].ToLowerInvariant(), w.Length == 3 ? Within("Strength", w[2], .1f, 1) : 1, Remember);
            Rig.Update(Scene);
            Say($"Added {w[1]} at frame {Scene.Playhead}.");
            handled = true;
            return;
        }
        if (cmd is "face-study" or "smooth-motion")
        {
            if (w.Length != 1) throw Problem($"Use {cmd} with no arguments.");
            if (cmd == "face-study") FacialMotion.Example(Scene, Rig, Remember);
            else MotionSmoothing.Apply(Scene, Remember);
            Rig.Update(Scene);
            Say(cmd == "face-study" ? $"Created {Scene.Clip}." : "Smoothed motion between the keys.");
            handled = true;
            return;
        }
        if (cmd == "hold-feet")
        {
            if (w.Length != 1) throw Problem("Use hold-feet with no arguments.");
            PlantedPose.Hold(Scene, Rig, Remember);
            Rig.Update(Scene);
            Say("Held both feet at the first pose through the last key.");
            handled = true;
            return;
        }
        if (cmd == "lower-hips")
        {
            if (w.Length != 2 || w[1].EndsWith('%')) throw Problem("Use lower-hips 8 to lower the hips by 8 centimetres.");
            float cm = Within("Centimetres", w[1], 1, 20);
            PlantedPose.Lower(Scene, Rig, cm / 100, Remember);
            Posed();
            Say($"Lowered the hips by {cm:0.##} cm with both feet planted.");
            handled = true;
            return;
        }
        if (cmd == "mirror-pose")
        {
            string direction = w.Length == 2 ? w[1].ToLowerInvariant() : "";
            if (direction is not ("left" or "right" or "swap"))
                throw Problem("Use mirror-pose left, right or swap. Left copies the left side to the right.");
            if (!MirrorPose.Available(Rig)) throw Problem("This skeleton needs paired limbs first.");
            Remember();
            MirrorPose.Apply(Scene, Rig, direction);
            Posed();
            Say("Mirrored the limb pose.");
            handled = true;
            return;
        }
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
                throw Problem("Try physics settle [steps], physics hair [soft|flow], physics hair-loop [soft|flow], physics skirt, physics cape, physics bake [warmup] or physics clear.");
            NeedCharacter("physics");
            string sub = w[1].ToLowerInvariant();
            switch (sub)
            {
                case "cape":
                    if (w.Length != 2) throw Problem("Use physics cape with no extra arguments.");
                    CapeMotion.Add(Scene, Rig, Remember);
                    Rig.Update(Scene);
                    Say("Added a shoulder cape with recorded cloth motion.");
                    handled = true;
                    return;
                case "skirt":
                    if (w.Length != 2) throw Problem("Use physics skirt with no extra arguments.");
                    SkirtMotion.Bake(Scene, Rig, Remember);
                    Say("Added skirt movement across the clip.");
                    handled = true;
                    return;
                case "hair-loop":
                    if (w.Length > 3 || (w.Length == 3 && !Same(w[2], "soft") && !Same(w[2], "flow")))
                        throw Problem("Use physics hair-loop soft or physics hair-loop flow.");
                    SpringSolver.BakeLoopHair(Scene, Rig, w.Length == 3 && Same(w[2], "soft"), Remember);
                    Rig.Update(Scene);
                    Say("Recorded looping hair movement.");
                    handled = true;
                    return;
                case "hair":
                {
                    if (w.Length > 3 || (w.Length == 3 && !Same(w[2], "soft") && !Same(w[2], "flow")))
                        throw Problem("Write it like this: physics hair soft   or   physics hair flow");
                    if (!SpringSolver.HasHair(Scene, Rig) || Scene.Keys.Count < 2)
                        throw Problem("Record two poses on a character with movable hair first.");
                    if (Scene.Pending) throw Problem("Save or discard the current pose before adding hair movement.");
                    Remember();
                    SpringSolver.BakeHair(Scene, Rig, w.Length == 3 && Same(w[2], "soft"));
                    Say("Added hair movement across the clip.");
                    handled = true;
                    return;
                }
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
                    if (SkirtMotion.CanBake(Scene, Rig)) SkirtMotion.Bake(Scene, Rig);
                    Say($"Baked spring physics across frames 0 to {Scene.End} (warmup {warmup}).");
                    handled = true;
                    return;
                }
                case "clear":
                {
                    if (w.Length != 2) throw Problem("Write it like this: physics clear");
                    Remember();
                    SpringSolver.Clear(Scene, Rig);
                    SkirtMotion.Clear(Scene, Rig);
                    Posed();
                    Say("Cleared spring physics rotations.");
                    handled = true;
                    return;
                }
                default:
                    throw Problem($"Unknown physics action \"{w[1]}\". Try physics settle [steps], physics hair [soft|flow], physics skirt, physics bake [warmup] or physics clear.");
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
            Say("Exported grouped " + file + " for " + profile.Label + "." + AnimeLook.WriteKitAndTell(PathOf(file), profile, Rig));
            handled = true;
        }
    }
}
