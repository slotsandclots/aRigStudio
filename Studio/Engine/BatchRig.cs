using System.Globalization;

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
        if (cmd == "motion-check")
        {
            if (w.Length != 1) throw Problem("Use motion-check with no arguments.");
            MotionCheck.Create(Scene, Rig, Remember);
            Say($"Created {Scene.Clip}. Play the clip or inspect frames 104, 140, 176, 198 and 210.");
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

        if (cmd == "skinning")
        {
            if (w.Length is < 2 or > 3)
                throw Problem("Use: skinning lbs | dqs | hybrid [0..1]");
            string modeRaw = w[1].ToLowerInvariant();
            SkinningMode mode = modeRaw switch
            {
                "lbs" or "linear" => SkinningMode.Lbs,
                "hybrid" => SkinningMode.Hybrid,
                "dqs" or "dual" or "dual-quaternion" => SkinningMode.Dqs,
                _ => throw Problem($"Unknown skinning mode \"{w[1]}\". Use: lbs, hybrid, or dqs.")
            };
            float blend = 0f;
            if (w.Length == 3)
            {
                if (mode != SkinningMode.Hybrid)
                    throw Problem("Blend factor is only used with: skinning hybrid <0..1>");
                blend = Within("Blend", w[2], 0.05f, 1f);
            }
            Remember();
            Scene.Render ??= new RenderSettings();
            Scene.Render.Skinning = mode;
            Scene.Render.SkinningBlend = blend;
            Rig.Update(Scene);
            Say(mode == SkinningMode.Hybrid
                ? $"Skinning set to Hybrid DQS ({(blend > 0f ? blend : 0.80f):0.##})."
                : $"Skinning set to {mode}.");
            handled = true;
            return;
        }

        if (cmd == "ik")
        {
            if (w.Length < 5)
                throw Problem("Use: ik <leftHand|rightHand|leftFoot|rightFoot> <x> <y> <z> [pole <px> <py> <pz>] [swivel <deg>] [keep-rot] [clavicle <0..1>] [from <f> to <f>] [ease <n>]");
            NeedCharacter("ik");
            string limb = w[1];
            V target = new(Number(w[2]), Number(w[3]), Number(w[4]));
            V? pole = null;
            float swivel = 0f, clavicle = 0f;
            bool keepRot = false;
            int? fromF = null, toF = null;
            int ease = 0;
            for (int i = 5; i < w.Length; i++)
            {
                string opt = w[i].ToLowerInvariant();
                if (opt == "pole" && i + 3 < w.Length)
                {
                    pole = new V(Number(w[i + 1]), Number(w[i + 2]), Number(w[i + 3]));
                    i += 3;
                }
                else if (opt == "swivel" && i + 1 < w.Length) { swivel = Number(w[++i]); }
                else if (opt is "keep-rot" or "keeprot") { keepRot = true; }
                else if (opt == "clavicle" && i + 1 < w.Length) { clavicle = Within("Clavicle", w[++i], 0f, 1f); }
                else if (opt == "from" && i + 1 < w.Length) { fromF = Math.Clamp((int)Number(w[++i]), 0, Scene.End); }
                else if (opt == "to" && i + 1 < w.Length) { toF = Math.Clamp((int)Number(w[++i]), 0, Scene.End); }
                else if (opt == "ease" && i + 1 < w.Length) { ease = Math.Clamp((int)Number(w[++i]), 0, 60); }
                else throw Problem($"Unknown ik option \"{w[i]}\".");
            }
            var spec = new IkTarget(limb, target, pole, swivel, null, keepRot, clavicle);
            if (fromF.HasValue || toF.HasValue)
            {
                int a = fromF ?? Scene.Playhead, b = toF ?? Scene.End;
                IkSolver.SolveRange(Scene, Rig, spec, a, b, ease, Remember);
                Rig.Update(Scene);
                Say($"Applied 2-bone IK on {limb} across frames {a}..{b}.");
            }
            else
            {
                var res = IkSolver.SolveTwoBone(Scene, Rig, spec, Remember);
                Posed();
                Say($"Solved 2-bone IK on {limb} (miss {res.MissMeters * 1000f:0.#} mm).");
            }
            handled = true;
            return;
        }

        if (cmd is "look-at" or "lookat")
        {
            if (w.Length < 2)
                throw Problem("Use: look-at <x> <y> <z> | clear | <bone/prop> [eyes <0..1>] [head <0..1>] [neck <0..1>] [chest <0..1>] [additive] [from <f> to <f>] [ease <n>]");
            NeedCharacter("look-at");
            if (Same(w[1], "clear") || Same(w[1], "off"))
            {
                LookAtSolver.Clear(Scene, Rig, Remember);
                Posed();
                Say("Cleared look-at gaze rotations.");
                handled = true;
                return;
            }
            V target;
            int argStart;
            if (w.Length >= 4 && float.TryParse(w[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float tx)
                && float.TryParse(w[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float ty)
                && float.TryParse(w[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float tz))
            {
                target = new V(tx, ty, tz);
                argStart = 4;
            }
            else
            {
                Rig.Update(Scene);
                if (Rig.World.TryGetValue(w[1], out var bm)) target = bm.Translation;
                else if (Scene.Props.FirstOrDefault(p => Same(p.Name, w[1]) || Same(p.Id, w[1])) is { } prop && Rig.World.TryGetValue(prop.Id, out var pm))
                    target = pm.Translation;
                else throw Problem($"Could not parse look-at target \"{w[1]}\" as coordinates, bone, or prop.");
                argStart = 2;
            }
            float eyesW = 1f, headW = 0.55f, neckW = 0.25f, chestW = 0.10f;
            bool additive = false;
            int? fromF = null, toF = null;
            int ease = 4;
            for (int i = argStart; i < w.Length; i++)
            {
                string opt = w[i].ToLowerInvariant();
                if (opt == "eyes" && i + 1 < w.Length) eyesW = Within("Eyes", w[++i], 0f, 1f);
                else if (opt == "head" && i + 1 < w.Length) headW = Within("Head", w[++i], 0f, 1f);
                else if (opt == "neck" && i + 1 < w.Length) neckW = Within("Neck", w[++i], 0f, 1f);
                else if (opt == "chest" && i + 1 < w.Length) chestW = Within("Chest", w[++i], 0f, 1f);
                else if (opt == "additive") additive = true;
                else if (opt == "from" && i + 1 < w.Length) fromF = Math.Clamp((int)Number(w[++i]), 0, Scene.End);
                else if (opt == "to" && i + 1 < w.Length) toF = Math.Clamp((int)Number(w[++i]), 0, Scene.End);
                else if (opt == "ease" && i + 1 < w.Length) ease = Math.Clamp((int)Number(w[++i]), 0, 60);
                else throw Problem($"Unknown look-at option \"{w[i]}\".");
            }
            var spec = new LookAtSpec(target, eyesW, headW, neckW, chestW, additive);
            if (fromF.HasValue || toF.HasValue)
            {
                int a = fromF ?? Scene.Playhead, b = toF ?? Scene.End;
                LookAtSolver.ApplyRange(Scene, Rig, spec, a, b, ease, Remember);
                Rig.Update(Scene);
                Say($"Applied look-at across frames {a}..{b}.");
            }
            else
            {
                LookAtSolver.Apply(Scene, Rig, spec, Remember);
                Posed();
                Say($"Applied look-at toward ({target.X:0.##}, {target.Y:0.##}, {target.Z:0.##}).");
            }
            handled = true;
            return;
        }

        if (cmd == "physics")
        {
            if (w.Length < 2)
                throw Problem("Try physics settle [steps], physics wind <x y z strength [gust] [turb]|breeze|gale|off>, physics hair [soft|flow], physics hair-loop [soft|flow], physics skirt [light|regular|stiff], physics cape, physics bake [warmup] or physics clear.");
            NeedCharacter("physics");
            string sub = w[1].ToLowerInvariant();
            switch (sub)
            {
                case "wind":
                {
                    if (w.Length < 3)
                        throw Problem("Use: physics wind <x> <y> <z> <strength> [gust] [turbulence]   (or: physics wind breeze|gale|left|right|back|off)");
                    string arg = w[2].ToLowerInvariant();
                    if (arg is "off" or "clear" or "none")
                    {
                        Remember();
                        Scene.Wind = null;
                        Say("Cleared scene wind.");
                        handled = true;
                        return;
                    }
                    WindField wind;
                    if (w.Length == 3 && arg is "breeze" or "gale" or "left" or "right" or "back")
                    {
                        wind = arg switch
                        {
                            "breeze" => new WindField { Direction = new(1f, 0.05f, -0.2f), Strength = 1.4f, Gust = 0.35f, Turbulence = 0.25f },
                            "gale" => new WindField { Direction = new(1f, 0.08f, -0.25f), Strength = 3.8f, Gust = 0.55f, Turbulence = 0.45f },
                            "left" => new WindField { Direction = new(-1f, 0f, 0f), Strength = 2.0f, Gust = 0.30f, Turbulence = 0.20f },
                            "right" => new WindField { Direction = new(1f, 0f, 0f), Strength = 2.0f, Gust = 0.30f, Turbulence = 0.20f },
                            _ => new WindField { Direction = new(0f, 0.05f, -1f), Strength = 2.2f, Gust = 0.35f, Turbulence = 0.25f }
                        };
                    }
                    else if (w.Length is >= 6 and <= 8)
                    {
                        V dir = new(Number(w[2]), Number(w[3]), Number(w[4]));
                        if (dir.LengthSquared() < 1e-8f) throw Problem("Wind direction cannot be (0, 0, 0).");
                        float strength = Within("Strength", w[5], 0f, 12f);
                        float gust = w.Length >= 7 ? Within("Gust", w[6], 0f, 1f) : 0.25f;
                        float turb = w.Length >= 8 ? Within("Turbulence", w[7], 0f, 1f) : 0.20f;
                        wind = new WindField { Direction = V.Normalize(dir), Strength = strength, Gust = gust, Turbulence = turb };
                    }
                    else
                    {
                        throw Problem("Use: physics wind <x> <y> <z> <strength> [gust] [turbulence]   (or: physics wind breeze|gale|left|right|back|off)");
                    }
                    Remember();
                    Scene.Wind = wind.Strength <= 1e-5f ? null : wind;
                    Say(Scene.Wind == null
                        ? "Cleared scene wind."
                        : $"Set wind dir=({wind.Direction.X:0.##},{wind.Direction.Y:0.##},{wind.Direction.Z:0.##}) strength={wind.Strength:0.##} gust={wind.Gust:0.##} turb={wind.Turbulence:0.##}.");
                    handled = true;
                    return;
                }
                case "cape":
                    if (w.Length != 2) throw Problem("Use physics cape with no extra arguments.");
                    CapeMotion.Add(Scene, Rig, Remember);
                    Rig.Update(Scene);
                    Say("Added a shoulder cape with recorded cloth motion.");
                    handled = true;
                    return;
                case "skirt":
                    var fabric = (w.Length == 2 ? "regular" : w.Length == 3 ? w[2].ToLowerInvariant() : "") switch
                    {
                        "light" => SkirtMotion.Fabric.Light,
                        "regular" => SkirtMotion.Fabric.Regular,
                        "stiff" => SkirtMotion.Fabric.Stiff,
                        _ => throw Problem("Use physics skirt [light|regular|stiff].")
                    };
                    SkirtMotion.Bake(Scene, Rig, Remember, fabric);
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
                    throw Problem($"Unknown physics action \"{w[1]}\". Try physics settle [steps], physics wind <...>, physics hair [soft|flow], physics skirt [light|regular|stiff], physics bake [warmup] or physics clear.");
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
            Directory.CreateDirectory(Path.GetDirectoryName(OutputPath(file))!);
            Rig.Update(Scene);
            Scene.Write(OutputPath(file), Export.Glb(Scene, Rig, profile, groupMaterials: true));
            Rig.Update(Scene);
            Say("Exported grouped " + file + " for " + profile.Label + "." + AnimeLook.WriteKitAndTell(OutputPath(file), profile, Rig, OutputPath));
            handled = true;
        }
    }
}
