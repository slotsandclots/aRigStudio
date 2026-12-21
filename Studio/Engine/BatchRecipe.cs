namespace Studio;

public sealed partial class Session
{
    partial void RunRecipeCommand(string[] w, string rest, ref bool handled)
    {
        if (Same(w[0], "sculpt-face"))
        {
            handled = true;
            if (Scene.Design is not { } design || !Rig.Procedural)
                throw Problem("Start with a recipe such as Celeste or Vesper before using sculpt-face.");
            var nextFace = design.Face;
            if (w.Length == 2 && Same(w[1], "reset")) nextFace = nextFace.NeutralShape();
            else foreach (var (key, raw) in Options(w))
            {
                float value = Within(key, raw, -1, 1);
                nextFace = key switch
                {
                    "eyetilt" => nextFace with { EyeTilt = value },
                    "eyeopening" => nextFace with { EyeOpening = value },
                    "jawwidth" => nextFace with { JawWidth = value },
                    "chinlength" => nextFace with { ChinLength = value },
                    "chindepth" => nextFace with { ChinDepth = value },
                    "chinroundness" => nextFace with { ChinRoundness = value },
                    "cheeks" => nextFace with { Cheeks = value },
                    "nosedepth" => nextFace with { NoseDepth = value },
                    "lipfullness" => nextFace with { LipFullness = value },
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
