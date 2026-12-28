namespace Studio;

/// <summary>
/// Built-in skeletal &amp; soft-tissue female body archetypes, unified proportion option parsing,
/// and modular outfit swapping shared by the Studio UI and CLI.
/// </summary>
public static class BodyPresets
{
    public static readonly string[] Names = ["petite-curvy", "voluptuous", "athletic-curvy", "tall-slender", "balanced"];

    public static bool IsPreset(string name) => Normalize(name) is "petite-curvy" or "voluptuous" or "athletic-curvy" or "tall-slender" or "balanced";

    static string Normalize(string name) => name.Trim().ToLowerInvariant().Replace('_', '-').Replace(" ", "-") switch
    {
        "petite" or "petitecurvy" or "compact" => "petite-curvy",
        "plush" or "curvy" or "hourglass" => "voluptuous",
        "athletic" or "athleticcurvy" => "athletic-curvy",
        "tall" or "slender" or "tallslender" => "tall-slender",
        "default" or "normal" => "balanced",
        var other => other
    };

    public static bool ApplyPreset(BodySpec body, string name)
    {
        if (!IsPreset(name)) return false;
        // Start the proportions from the preset. A partial edit still preserves
        // every unrelated measurement when no preset is requested.
        body.SetCurves(0, null, null, null, null);
        body.HipSpacing = body.UpperArmLength = body.ForearmLength = 1;
        body.ShoulderBlend = 0;
        switch (Normalize(name))
        {
            case "petite-curvy":
                body.Height = 1.54f; body.Head = 1.08f; body.TorsoLength = 0.88f; body.NeckLength = 0.88f;
                body.LegLength = 1.00f; body.PelvisWidth = 1.12f; body.Shoulders = 0.94f;
                body.Ribcage = 1.02f; body.Waist = 1.06f; body.Stomach = 0.50f;
                body.Bust = 2.02f; body.Cleavage = 0.84f; body.BustDrop = 0.45f; body.BustLift = 0.20f;
                body.Lumbar = 0.75f; body.Hips = 1.26f; body.Glutes = 1.42f; body.Thighs = 1.28f;
                body.Calves = 1.05f; body.LegThickness = 1.12f; body.ArmThickness = 1.14f; body.Curves = 1.0f;
                return true;

            case "voluptuous":
                body.Height = 1.67f; body.Head = 0.94f; body.TorsoLength = 0.97f; body.NeckLength = 0.96f;
                body.LegLength = 1.07f; body.PelvisWidth = 1.18f; body.Shoulders = 1.00f;
                body.Ribcage = 1.06f; body.Waist = 1.08f; body.Stomach = 0.58f;
                body.Bust = 2.28f; body.Cleavage = 0.88f; body.BustDrop = 0.48f; body.BustLift = 0.12f;
                body.Lumbar = 0.72f; body.Hips = 1.32f; body.Glutes = 1.48f; body.Thighs = 1.38f;
                body.Calves = 1.08f; body.LegThickness = 1.16f; body.ArmThickness = 1.24f; body.Curves = 1.0f;
                return true;

            case "athletic-curvy":
                body.Height = 1.64f; body.Head = 0.96f; body.TorsoLength = 0.96f; body.NeckLength = 0.96f;
                body.LegLength = 1.06f; body.PelvisWidth = 1.10f; body.Shoulders = 0.96f;
                body.Ribcage = 0.99f; body.Waist = 1.04f; body.Stomach = 0.28f;
                body.Bust = 1.68f; body.Cleavage = 0.65f; body.BustDrop = 0.62f; body.BustLift = 0.0f;
                body.Lumbar = 0.68f; body.Hips = 1.24f; body.Glutes = 1.38f; body.Thighs = 1.24f;
                body.Calves = 1.03f; body.LegThickness = 1.08f; body.ArmThickness = 1.10f; body.Curves = 1.0f;
                return true;

            case "tall-slender":
                body.Height = 1.74f; body.Head = 0.88f; body.TorsoLength = 1.04f; body.NeckLength = 1.05f;
                body.LegLength = 1.15f; body.PelvisWidth = 1.00f; body.Shoulders = 0.94f;
                body.Ribcage = 0.94f; body.Waist = 0.94f; body.Stomach = 0.05f;
                body.Bust = 1.20f; body.Cleavage = 0.25f; body.BustDrop = 0.20f; body.BustLift = 0.0f;
                body.Lumbar = 0.35f; body.Hips = 1.06f; body.Glutes = 1.08f; body.Thighs = 1.02f;
                body.Calves = 1.00f; body.LegThickness = 0.96f; body.ArmThickness = 0.96f; body.Curves = 0.65f;
                return true;

            case "balanced":
                body.Height = 1.64f; body.Head = 0.94f; body.TorsoLength = 1.00f; body.NeckLength = 1.00f;
                body.LegLength = 1.08f; body.PelvisWidth = 1.04f; body.Shoulders = 0.96f;
                body.Ribcage = 0.98f; body.Waist = 0.98f; body.Stomach = 0.18f;
                body.Bust = 1.38f; body.Cleavage = 0.45f; body.BustDrop = 0.30f; body.BustLift = 0.0f;
                body.Lumbar = 0.45f; body.Hips = 1.14f; body.Glutes = 1.18f; body.Thighs = 1.12f;
                body.Calves = 1.02f; body.LegThickness = 1.02f; body.ArmThickness = 1.04f; body.Curves = 0.85f;
                return true;

            default:
                return false;
        }
    }

    public static bool TryGetRange(string key, out float low, out float high)
    {
        (low, high) = key switch
        {
            "height" => (1.35f, 2.05f),
            "head" => (0.78f, 1.28f),
            "torso" or "torsolength" => (0.78f, 1.20f),
            "neck" or "necklength" => (0.75f, 1.25f),
            "legs" or "leglength" => (0.85f, 1.28f),
            "legthickness" => (0.80f, 1.40f),
            "pelvis" or "pelviswidth" => (0.85f, 1.35f),
            "shoulders" => (0.82f, 1.24f),
            "arms" or "armthickness" => (0.80f, 1.45f),
            "ribcage" => (0.78f, 1.25f),
            "waist" => (0.62f, 1.38f),
            "stomach" => (-0.40f, 1.00f),
            "bust" => (0.70f, 2.70f),
            "bustdrop" => (0f, 1f),
            "bustlift" => (-0.5f, 0.5f),
            "cleavage" => (0f, 1f),
            "lumbar" => (0f, 1f),
            "hips" => (0.80f, 1.65f),
            "thighs" => (0.80f, 1.65f),
            "calves" => (0.80f, 1.40f),
            "glutes" => (0.80f, 1.75f),
            "curves" => (0f, 1f),
            _ => (0f, -1f)
        };
        return low <= high;
    }

    public static bool ApplyOption(BodySpec body, string key, float value)
    {
        switch (key)
        {
            case "height": body.Height = value; return true;
            case "head": body.Head = value; return true;
            case "torso": case "torsolength": body.TorsoLength = value; return true;
            case "neck": case "necklength": body.NeckLength = value; return true;
            case "legs": case "leglength": body.LegLength = value; return true;
            case "legthickness": body.LegThickness = value; return true;
            case "pelvis": case "pelviswidth": body.PelvisWidth = value; return true;
            case "shoulders": body.Shoulders = value; return true;
            case "arms": case "armthickness": body.ArmThickness = value; return true;
            case "ribcage": body.Ribcage = value; return true;
            case "waist": body.Waist = value; return true;
            case "stomach": body.Stomach = value; return true;
            case "bust": body.Bust = value; return true;
            case "bustdrop": body.BustDrop = value; return true;
            case "bustlift": body.BustLift = value; return true;
            case "cleavage": body.Cleavage = value; return true;
            case "lumbar": body.Lumbar = value; return true;
            case "hips": body.Hips = value; return true;
            case "thighs": body.Thighs = value; return true;
            case "calves": body.Calves = value; return true;
            case "glutes": body.Glutes = value; return true;
            case "curves": body.Curves = value; return true;
            default: return false;
        }
    }

    public static CharacterRecipe CloneWithOutfit(CharacterRecipe target, CharacterRecipe donor, bool includeAccessories = true)
    {
        var copy = JsonSerializer.Deserialize<CharacterRecipe>(JsonSerializer.Serialize(target))!;
        var donorCopy = JsonSerializer.Deserialize<CharacterRecipe>(JsonSerializer.Serialize(donor))!;
        copy.Outfit = donorCopy.Outfit;
        if (includeAccessories)
            copy.Accessories = donorCopy.Accessories;
        return copy;
    }
}
