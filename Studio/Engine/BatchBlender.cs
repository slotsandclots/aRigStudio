namespace Studio;

public sealed partial class Session
{
    partial void RunBlenderCommand(string[] w, string rest, ref bool handled)
    {
        switch (w[0].ToLowerInvariant())
        {
            case "blender":
                handled = true;
                BlenderStatusCommand(w);
                break;
            case "import-glb":
            case "importglb":
                handled = true;
                ImportGlbCommand(w, rest);
                break;
            case "blender-prop":
            case "blenderprop":
                handled = true;
                BlenderPropCommand(w);
                break;
        }
    }

    void BlenderStatusCommand(string[] w)
    {
        if (w.Length > 1 && !Same(w[1], "status"))
            throw Problem("Write it like this: blender status");
        var probe = BlenderBridge.Probe();
        if (!probe.Available)
            Say("Blender not found. " + BlenderBridge.MissingMessage);
        else
            Say($"Blender ready: {probe.Version} ({probe.ExecutablePath})");
    }

    void ImportGlbCommand(string[] w, string rest)
    {
        if (w.Length < 2)
            throw Problem("Write it like this: import-glb my-prop.glb");
        string path = PathOf(rest.Trim('"'));
        var imported = GlbImport.FromFile(path, skipCollisionAndLods: true);
        if (imported.Count == 0)
            throw Problem($"No mesh geometry found in \"{rest}\".");
        Remember();
        foreach (var item in imported)
        {
            Scene.Props.Add(item.Prop);
            if (!string.IsNullOrWhiteSpace(item.ColorHex))
                Scene.Colors[item.Prop.Id] = item.ColorHex;
        }
        Rig.Update(Scene);
        Say($"Imported {imported.Count} mesh part(s) from {Path.GetFileName(path)} ({imported.Sum(i => i.Prop.Faces.Count)} faces).");
    }

    void BlenderPropCommand(string[] w)
    {
        if (w.Length < 2)
            throw Problem($"Write it like this: blender-prop jrpg_crate [output.glb] [style=anime|realistic]   (built-in types: {string.Join(", ", PropRecipe.BuiltInTypes)})");

        string target = w[1];
        string? outputGlb = null;
        string? styleOverride = null;
        bool? lodsOverride = null;
        bool? collisionOverride = null;

        for (int i = 2; i < w.Length; i++)
        {
            string tok = w[i];
            int eq = tok.IndexOf('=');
            if (eq > 0)
            {
                string key = Simple(tok[..eq]);
                string val = tok[(eq + 1)..];
                switch (key)
                {
                    case "style": styleOverride = val; break;
                    case "lods": lodsOverride = Same(val, "true") || Same(val, "on") || val == "1"; break;
                    case "collision": collisionOverride = Same(val, "true") || Same(val, "on") || val == "1"; break;
                    default: throw Problem($"Unknown blender-prop option \"{tok}\". Use style=anime|realistic, lods=on|off, or collision=on|off.");
                }
            }
            else if (outputGlb == null)
            {
                outputGlb = PathOf(tok.Trim('"'));
            }
            else
            {
                throw Problem($"Unexpected extra argument \"{tok}\" in blender-prop.");
            }
        }

        PropRecipe recipe;
        string? recipePath = PropRecipe.TryFindPath(target, Folder);
        if (recipePath != null)
        {
            recipe = PropRecipe.Load(recipePath);
        }
        else if (PropRecipe.BuiltInTypes.Any(t => Same(t, target)))
        {
            recipe = PropRecipe.Starter(target, styleOverride ?? "anime");
        }
        else
        {
            throw Problem($"No prop recipe or built-in type called \"{target}\". Built-in types: {string.Join(", ", PropRecipe.BuiltInTypes)}.");
        }

        if (!string.IsNullOrWhiteSpace(styleOverride)) recipe.Style = styleOverride;
        if (lodsOverride.HasValue) recipe.GenerateLods = lodsOverride.Value;
        if (collisionOverride.HasValue) recipe.GenerateCollision = collisionOverride.Value;

        var (glbPath, imported) = PropRecipe.GenerateViaBlender(recipe, outputGlb, Folder);
        if (imported.Count == 0)
            throw Problem($"Blender built \"{glbPath}\" but no visible mesh parts were imported.");

        Remember();
        foreach (var item in imported)
        {
            Scene.Props.Add(item.Prop);
            if (!string.IsNullOrWhiteSpace(item.ColorHex))
                Scene.Colors[item.Prop.Id] = item.ColorHex;
        }
        Rig.Update(Scene);
        Say($"Generated {recipe.Name} ({recipe.Type}, {recipe.Style}) via Blender: {imported.Count} mesh part(s), {imported.Sum(i => i.Prop.Faces.Count)} faces -> {Path.GetFileName(glbPath)}.");
    }
}
