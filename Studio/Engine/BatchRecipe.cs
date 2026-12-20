namespace Studio;

public sealed partial class Session
{
    partial void RunRecipeCommand(string[] w, string rest, ref bool handled)
    {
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
            Recipe = rest,
            Render = Scene.Render,
            Springs = rig.Springs.Count > 0 ? [.. rig.Springs] : null,
            Colliders = rig.Colliders.Count > 0 ? [.. rig.Colliders] : null
        };
        LoadRig(next, rig);
        Posing.Rest(Scene, Rig, true);
        Rig.Update(Scene);
        Say($"Loaded recipe character \"{recipe.Name}\" ({rig.Base.Count} bones, {rig.Parts.Count} parts, {rig.Springs.Count} spring chains).");
    }

    partial void LoadRecipe(Scene next, ref Rig? built)
    {
        if (string.IsNullOrWhiteSpace(next.Recipe)) return;
        string path = CharacterRecipe.FindPath(next.Recipe, Folder);
        built = CharacterBuilder.BuildFromFile(path);
    }
}
