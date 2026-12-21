using System.Text.Json;

namespace Studio;

// Recipe schema for Blender-backed game props (JRPG anime & Last Stop Motel stylized-realistic styles).
public sealed class PropRecipe
{
    public static readonly string[] BuiltInTypes = ["crate", "barrel", "lamp", "table", "chair", "door", "sword", "bottle"];

    public string Name { get; set; } = "Prop";
    public string Type { get; set; } = "crate";
    public string Style { get; set; } = "anime"; // "anime" (JRPG) or "realistic" (Last Stop Motel)
    public float Width { get; set; } = 0.80f;
    public float Height { get; set; } = 0.80f;
    public float Depth { get; set; } = 0.80f;
    public float Bevel { get; set; } = 0.015f;
    public int Detail { get; set; } = 24;
    public int Seed { get; set; } = 1;
    public string PrimaryColor { get; set; } = "#8C5A38";
    public string SecondaryColor { get; set; } = "#5A3820";
    public string AccentColor { get; set; } = "#3B4252";
    public float Roughness { get; set; } = 0.62f;
    public float Metallic { get; set; } = 0.15f;
    public bool GenerateLods { get; set; } = false;
    public bool GenerateCollision { get; set; } = true;

    static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true
    };

    public static PropRecipe Load(string path)
    {
        string json = File.ReadAllText(path);
        var recipe = JsonSerializer.Deserialize<PropRecipe>(json, JsonOpts)
            ?? throw new InvalidDataException($"Could not parse prop recipe \"{path}\".");
        if (string.IsNullOrWhiteSpace(recipe.Name))
            recipe.Name = Path.GetFileNameWithoutExtension(path);
        return recipe;
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOpts);

    public static PropRecipe Starter(string type, string style = "anime")
    {
        string t = (type ?? "crate").Trim().ToLowerInvariant();
        bool real = string.Equals(style, "realistic", StringComparison.OrdinalIgnoreCase);
        return t switch
        {
            "barrel" => new PropRecipe
            {
                Name = "Barrel", Type = "barrel", Style = style,
                Width = 0.62f, Height = 0.92f, Depth = 0.62f, Bevel = 0.010f, Detail = 24,
                PrimaryColor = real ? "#6E472B" : "#8E5B3A",
                SecondaryColor = real ? "#4C2F1C" : "#6A3F25",
                AccentColor = real ? "#343942" : "#444D5E",
                Roughness = real ? 0.68f : 0.56f, Metallic = 0.2f
            },
            "lamp" => new PropRecipe
            {
                Name = "MotelLamp", Type = "lamp", Style = style,
                Width = 0.34f, Height = 0.56f, Depth = 0.34f, Bevel = 0.008f, Detail = 28,
                PrimaryColor = real ? "#D9B27A" : "#F6D99A",
                SecondaryColor = real ? "#8F673B" : "#C99A49",
                AccentColor = "#FFF2C2",
                Roughness = real ? 0.42f : 0.35f, Metallic = 0.45f
            },
            "table" => new PropRecipe
            {
                Name = "Table", Type = "table", Style = style,
                Width = 1.25f, Height = 0.76f, Depth = 0.75f, Bevel = 0.012f, Detail = 16,
                PrimaryColor = real ? "#7A5236" : "#9E6B47",
                SecondaryColor = real ? "#523522" : "#6D442A",
                AccentColor = "#3A3F4B",
                Roughness = real ? 0.55f : 0.48f, Metallic = 0.05f
            },
            "chair" => new PropRecipe
            {
                Name = "Chair", Type = "chair", Style = style,
                Width = 0.48f, Height = 0.92f, Depth = 0.50f, Bevel = 0.010f, Detail = 16,
                PrimaryColor = real ? "#754C32" : "#966340",
                SecondaryColor = real ? "#A63D38" : "#C84B5A",
                AccentColor = "#3D424E",
                Roughness = real ? 0.58f : 0.50f, Metallic = 0.05f
            },
            "door" => new PropRecipe
            {
                Name = "Door", Type = "door", Style = style,
                Width = 0.96f, Height = 2.08f, Depth = 0.10f, Bevel = 0.010f, Detail = 16,
                PrimaryColor = real ? "#4F6B78" : "#7E563B",
                SecondaryColor = real ? "#384E59" : "#563825",
                AccentColor = "#D4AF5A",
                Roughness = real ? 0.52f : 0.46f, Metallic = 0.35f
            },
            "sword" => new PropRecipe
            {
                Name = "Sword", Type = "sword", Style = style,
                Width = 0.24f, Height = 1.18f, Depth = 0.06f, Bevel = 0.005f, Detail = 16,
                PrimaryColor = "#C9D4E2",
                SecondaryColor = "#3B2848",
                AccentColor = "#E5BA58",
                Roughness = 0.24f, Metallic = 0.88f
            },
            "bottle" => new PropRecipe
            {
                Name = "Bottle", Type = "bottle", Style = style,
                Width = 0.14f, Height = 0.32f, Depth = 0.14f, Bevel = 0.004f, Detail = 28,
                PrimaryColor = real ? "#2D7A5E" : "#3AA8E8",
                SecondaryColor = "#A8784C",
                AccentColor = "#E6D8B8",
                Roughness = 0.18f, Metallic = 0.05f
            },
            _ => new PropRecipe
            {
                Name = "Crate", Type = "crate", Style = style,
                Width = 0.80f, Height = 0.80f, Depth = 0.80f, Bevel = 0.014f, Detail = 16,
                PrimaryColor = real ? "#855A38" : "#A67046",
                SecondaryColor = real ? "#5D3D24" : "#7A4C2C",
                AccentColor = real ? "#363C46" : "#444D5C",
                Roughness = real ? 0.68f : 0.54f, Metallic = 0.25f
            }
        };
    }

    public static string? TryFindPath(string nameOrPath, string? baseDir = null)
    {
        string trimmed = nameOrPath.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(trimmed)) return null;
        var candidates = new List<string>();
        if (Path.IsPathRooted(trimmed))
        {
            candidates.Add(trimmed);
            if (!trimmed.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) candidates.Add(trimmed + ".json");
        }
        else
        {
            string file = trimmed.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? trimmed : trimmed + ".json";
            foreach (string root in CharacterRecipe.SearchRoots(baseDir))
            {
                candidates.Add(Path.Combine(root, trimmed));
                candidates.Add(Path.Combine(root, file));
                candidates.Add(Path.Combine(root, "props", file));
            }
        }
        foreach (string c in candidates)
            if (File.Exists(c)) return Path.GetFullPath(c);
        return null;
    }

    // Runs headless Blender with `blender/generate_prop.py` to build a game-ready GLB and returns imported Props!
    public static (string GlbPath, List<ImportedGlbProp> Props) GenerateViaBlender(
        PropRecipe recipe, string? outputGlbPath = null, string? baseDir = null, string? blenderOverride = null)
    {
        string scriptPath = BlenderBridge.FindScript("generate_prop.py", baseDir);
        string tempDir = Path.Combine(Path.GetTempPath(), "arig-blender-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string recipeFile = Path.Combine(tempDir, "recipe.json");
        string glbPath = string.IsNullOrWhiteSpace(outputGlbPath)
            ? Path.Combine(tempDir, $"{recipe.Name}.glb")
            : Path.GetFullPath(outputGlbPath);
        Directory.CreateDirectory(Path.GetDirectoryName(glbPath)!);

        try
        {
            File.WriteAllText(recipeFile, recipe.ToJson());
            BlenderBridge.RunScript(scriptPath, [recipeFile, glbPath], 120_000, blenderOverride);
            if (!File.Exists(glbPath))
                throw new InvalidOperationException("Blender completed without producing the expected GLB file.");
            var imported = GlbImport.FromFile(glbPath, skipCollisionAndLods: true);
            return (glbPath, imported);
        }
        finally
        {
            try { if (File.Exists(recipeFile)) File.Delete(recipeFile); } catch { }
            if (!string.IsNullOrWhiteSpace(outputGlbPath))
                try { Directory.Delete(tempDir, true); } catch { }
        }
    }
}
