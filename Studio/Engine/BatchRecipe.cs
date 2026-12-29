namespace Studio;

internal static class LegShape
{
    internal static CharacterRecipe Copy(CharacterRecipe design, float? length, float? calves)
    {
        var copy = JsonSerializer.Deserialize<CharacterRecipe>(JsonSerializer.Serialize(design))!;
        if (length.HasValue)
        {
            // An explicit edit supersedes the old top-level value, including on reopen.
            copy.LegLength = null;
            copy.Body.LegLength = length.Value;
        }
        if (calves.HasValue) copy.Body.Calves = calves.Value;
        return copy;
    }

    // Absolute dimensions replace only the matching adjustments from the Curves panel.
    internal static IEnumerable<string> Overrides(bool waist, bool hips, bool thighs, bool armLength)
    {
        if (waist) yield return "waist";
        if (hips) yield return "hips";
        if (armLength)
        {
            yield return "s/leftUpperArm/x";
            yield return "s/rightUpperArm/x";
        }
        if (thighs)
            foreach (var leg in new[] { "leftUpperLeg", "rightUpperLeg" })
                foreach (char axis in "xz") yield return $"s/{leg}/{axis}";
    }

    internal static IEnumerable<string> PresetOverrides() =>
        [.. Overrides(true, true, true, true), "chest", "body_torso", "body_pelvis", "body_stomach", "body_arms", "body_bustDrop"];

    internal static Rig Refit(Scene scene, Rig current, CharacterRecipe design, Action remember,
        IEnumerable<string>? overrides = null)
    {
        var rebuilt = CharacterBuilder.Build(design);
        var removed = JointSupport.CheckRefit(scene, current, rebuilt);
        var places = HairEdit.Places(current);
        // Replace generated body colliders, keeping any additional project colliders.
        var extra = scene.Colliders?.Where(c => !current.Colliders.Any(old =>
            old.Bone == c.Bone && old.Offset == c.Offset && old.Radius == c.Radius && old.Tail == c.Tail)).ToArray();
        remember();
        foreach (string id in removed)
        {
            foreach (var prop in scene.Props) prop.Skin?.Forget(id);
            scene.Drop(id);
        }
        if (overrides != null) foreach (string key in overrides) scene.Values.Remove(key);
        scene.Design = design;
        scene.Colliders = [.. rebuilt.Colliders, .. extra ?? []];
        HairEdit.Settle(scene, rebuilt, places);
        rebuilt.Update(scene);
        return rebuilt;
    }
}

public sealed partial class Session
{
    partial void RunRecipeCommand(string[] w, string rest, ref bool handled)
    {
        if (Same(w[0], "shape-legs"))
        {
            handled = true;
            if (Scene.Design is not { } current || !Rig.Procedural)
                throw Problem("Start with a recipe such as Celeste or Vesper before using shape-legs.");
            float? length = null, calves = null;
            foreach (var (key, raw) in Options(w))
            {
                switch (key)
                {
                    case "length" when length == null: length = Within(key, raw, .85f, 1.28f); break;
                    case "calves" when calves == null: calves = Within(key, raw, .80f, 1.20f); break;
                    default: throw Problem("Use length and calves at most once each. Try shape-legs length 1.05 calves 1.12.");
                }
            }
            if ((length.HasValue && (length != current.Body.LegLength || current.LegLength.HasValue)) ||
                (calves.HasValue && calves != current.Body.Calves))
            {
                var updated = LegShape.Copy(current, length, calves);
                Rig = LegShape.Refit(Scene, Rig, updated, Remember);
                Say(length.HasValue && Scene.Keys.Count > 0
                    ? "Refitted clothing. For a stationary clip, run hold-feet again after changing leg length."
                    : "Updated legs and refitted clothing across the animation.");
            }
            else Say("Leg proportions are unchanged.");
            return;
        }
        if (Same(w[0], "shape-body"))
        {
            handled = true;
            if (Scene.Design is not { } design || !Rig.Procedural)
                throw Problem("Start with a recipe such as Vesper or base-male-average before using shape-body.");
            bool male = MaleBody.Wanted(design.Body);
            var updated = LegShape.Copy(design, null, null);
            var body = updated.Body;
            var edits = new HashSet<string>();
            float? all = null, chestCurve = null, waistCurve = null, hipCurve = null, thighCurve = null;
            // Apply a preset first so explicit measurements win in any order.
            foreach (var (option, raw) in Options(w).OrderBy(o => o.name != "preset"))
            {
                string key = option switch
                {
                    "arms" => "armthickness", "seat" => "glutes", "leglength" => "legs",
                    "torsolength" => "torso", "necklength" => "neck", "pelviswidth" => "pelvis",
                    _ => option
                };
                if (!edits.Add(key)) throw Problem($"Use {key} only once per shape-body command.");
                float Value(float low, float high) => Within(key, raw, low, high);
                switch (key)
                {
                    case "build" when male: body.Build = Value(0, 1); break;
                    case "muscle" when male: body.Muscle = Value(0, 1); break;
                    case "hourglass" when !male: all = Value(0, 1); break;
                    case "chestcurve" when !male: chestCurve = Value(0, 1); break;
                    case "waistcurve" when !male: waistCurve = Value(0, 1); break;
                    case "hipcurve" when !male: hipCurve = Value(0, 1); break;
                    case "thighcurve" when !male: thighCurve = Value(0, 1); break;
                    case "preset" when !male:
                        if (!BodyPresets.ApplyPreset(body, raw))
                            throw Problem($"Unknown body preset \"{raw}\". Choose {string.Join(", ", BodyPresets.Names)}.");
                        updated.Height = updated.LegLength = null;
                        break;
                    case "shoulders" when male: body.Shoulders = Value(MaleBody.ShouldersLow, MaleBody.ShouldersHigh); break;
                    case "waist" when male: body.Waist = Value(MaleBody.WaistLow, MaleBody.WaistHigh); break;
                    case "hips" when male: body.Hips = Value(MaleBody.HipsLow, MaleBody.HipsHigh); break;
                    case "thighs" when male: body.Thighs = Value(.8f, MaleBody.ThighsHigh); break;
                    case "upperarm": body.UpperArmLength = Value(BodySpec.MinArm, BodySpec.MaxArm); break;
                    case "forearm": body.ForearmLength = Value(BodySpec.MinArm, BodySpec.MaxArm); break;
                    case "armthickness": body.ArmThickness = Value(.8f, male ? 1.2f : 1.45f); break;
                    case "bendsupport": body.BendSupport = Value(0, 1); break;
                    case "twistsupport": body.TwistSupport = Value(0, 1); break;
                    case "jointvolume": body.JointVolume = Value(0, 1); break;
                    case "shoulderblend": body.ShoulderBlend = Value(0, 1); break;
                    case "hipspacing": body.HipSpacing = Value(BodySpec.MinSpacing, BodySpec.MaxSpacing); break;
                    default:
                        if (male || !BodyPresets.TryGetRange(key, out float low, out float high))
                            throw Problem($"Unknown body option \"{key}\" for this character.");
                        BodyPresets.ApplyOption(body, key, Value(low, high));
                        if (key == "height") updated.Height = null;
                        if (key == "legs") updated.LegLength = null;
                        break;
                }
            }
            // Apply the common strength first regardless of argument order.
            if ((all ?? chestCurve ?? waistCurve ?? hipCurve ?? thighCurve).HasValue)
                body.SetCurves(all, chestCurve, waistCurve, hipCurve, thighCurve);
            bool reach = edits.Contains("upperarm") || edits.Contains("forearm");
            var overrides = LegShape.Overrides(edits.Contains("waist"), edits.Contains("hips"), edits.Contains("thighs"), reach).ToHashSet();
            if (edits.Contains("preset")) overrides.UnionWith(LegShape.PresetOverrides());
            if (edits.Contains("bust")) overrides.Add("chest");
            if (design.Height == updated.Height && design.LegLength == updated.LegLength &&
                JsonSerializer.Serialize(design.Body) == JsonSerializer.Serialize(body) && !overrides.Any(Scene.Values.ContainsKey))
            {
                Say("The body is unchanged.");
                return;
            }
            Rig = LegShape.Refit(Scene, Rig, updated, Remember, overrides);
            if (reach && Scene.Keys.Count > 0) Say("Arm lengths changed. Check hand contacts on the clip.");
            Say(body.SocketSpacing != design.Body.SocketSpacing && Scene.Keys.Count > 0
                ? "Refitted clothing. For a stationary clip, run hold-feet again after changing hip joint spacing."
                : "Updated the body and refitted clothing across the animation.");
            return;
        }
        if (Same(w[0], "outfit-from"))
        {
            handled = true;
            if (Scene.Design is not { } current || !Rig.Procedural)
                throw Problem("Start with a recipe character before using outfit-from.");
            if (w.Length is < 2 or > 3)
                throw Problem("Use: outfit-from <recipe>   (or: outfit-from <recipe> keep-accessories)");
            bool keepAcc = w.Length == 3 && Same(w[2], "keep-accessories");
            if (w.Length == 3 && !keepAcc)
                throw Problem("Use: outfit-from <recipe>   (or: outfit-from <recipe> keep-accessories)");
            var donor = CharacterRecipe.Load(CharacterRecipe.FindPath(w[1], Folder));
            var updated = BodyPresets.CloneWithOutfit(current, donor, includeAccessories: !keepAcc);
            Rig = LegShape.Refit(Scene, Rig, updated, Remember);
            Say($"Swapped outfit from \"{donor.Name}\" and refitted it onto \"{current.Name}\".");
            return;
        }
        if (Same(w[0], "base-vrm"))
        {
            handled = true;
            if (Scene.Design is not { } current || !Rig.Procedural)
                throw Problem("Start with a recipe character before using base-vrm.");
            if (w.Length != 2)
                throw Problem("Use: base-vrm <path/to/base.vrm>   (or: base-vrm default)");
            var updated = LegShape.Copy(current, null, null);
            if (Same(w[1], "default") || Same(w[1], "reset"))
            {
                updated.BaseVrmPath = null;
            }
            else
            {
                string full = PathOf(w[1]);
                if (!File.Exists(full)) throw Problem($"Base VRM file not found: {full}");
                updated.BaseVrmPath = full;
            }
            Rig = LegShape.Refit(Scene, Rig, updated, Remember);
            Say(updated.BaseVrmPath == null ? "Restored default base VRM mesh." : $"Switched base VRM mesh to {Path.GetFileName(updated.BaseVrmPath)}.");
            return;
        }
        if (Same(w[0], "sculpt-face"))
        {
            handled = true;
            if (Scene.Design is not { } design || !Rig.Procedural)
                throw Problem("Start with a recipe such as Celeste or Vesper before using sculpt-face.");
            if (design.Face.MaleHead) throw Problem("The new male head cannot be sculpted with sliders yet. Set maleHead to false in the recipe to use them.");
            var nextFace = design.Face;
            if (w.Length == 2 && Same(w[1], "reset")) nextFace = nextFace.NeutralShape();
            else foreach (var (key, raw) in Options(w))
            {
                float value = Within(key, raw, -1, 1);
                nextFace = key switch
                {
                    "eyetilt" => nextFace with { EyeTilt = value },
                    "eyeopening" => nextFace with { EyeOpening = value },
                    "eyesize" => nextFace with { EyeSize = value },
                    "lidarch" => nextFace with { LidArch = value },
                    "lowerlid" => nextFace with { LowerLid = value },
                    "eyelength" => nextFace with { EyeLength = value },
                    "nosebridge" => nextFace with { NoseBridge = value },
                    "facelength" => nextFace with { FaceLength = value },
                    "jawwidth" => nextFace with { JawWidth = value },
                    "chinlength" => nextFace with { ChinLength = value },
                    "chindepth" => nextFace with { ChinDepth = value },
                    "chinroundness" => nextFace with { ChinRoundness = value },
                    "cheeks" => nextFace with { Cheeks = value },
                    "nosedepth" => nextFace with { NoseDepth = value },
                    "lipfullness" => nextFace with { LipFullness = value },
                    "noseheight" => nextFace with { NoseHeight = value },
                    "nosewidth" => nextFace with { NoseWidth = value },
                    "mouthwidth" => nextFace with { MouthWidth = value },
                    "mouthheight" => nextFace with { MouthHeight = value },
                    "mouthdepth" => nextFace with { MouthDepth = value },
                    "mouthcurve" => nextFace with { MouthCurve = value },
                    "browtilt" => nextFace with { BrowTilt = value },
                    "browarch" => nextFace with { BrowArch = value },
                    "browthickness" => nextFace with { BrowThickness = value },
                    "browheight" => nextFace with { BrowHeight = value },
                    _ => throw Problem($"Unknown face shape control \"{key}\".")
                };
            }
            if (design.Face != nextFace)
            {
                Remember();
                Rig.ShapeDesignFace(nextFace);
                design.Face = nextFace;
                Rig.Update(Scene);
            }
            Say("Applied face shape across the animation.");
            return;
        }
        if (!Same(w[0], "recipe")) return;
        handled = true;
        if (w.Length < 2)
            throw Problem("Write it like this: recipe celeste   (or: recipe characters/vesper.json)");

        string path = CharacterRecipe.FindPath(rest, Folder);
        var recipe = CharacterRecipe.Load(path);
        var rig = CharacterBuilder.Build(recipe);

        Remember();
        var next = new Scene
        {
            Model = "Empty",
            Recipe = Path.GetFileNameWithoutExtension(path),
            Design = recipe,
            Render = Scene.Render,
            Springs = rig.Springs.Count > 0 ? [.. rig.Springs] : null,
            Colliders = rig.Colliders.Count > 0 ? [.. rig.Colliders] : null
        };
        LoadRig(next, rig);
        Posing.Rest(Scene, Rig, true);
        Rig.Update(Scene);
        Say($"Loaded recipe character \"{recipe.Name}\" ({rig.Base.Count} bones, {rig.Parts.Count} parts, {rig.Springs.Count} spring chains).");
    }
}
