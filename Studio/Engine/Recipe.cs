using System.Globalization;
using System.Text.Json.Serialization;

namespace Studio;

public sealed partial class CharacterRecipe
{
    public string Name { get; set; } = "character";
    public string Base { get; set; } = "vroid-female";
    /// <summary>Optional path to a custom base .vrm mesh overriding the bundled Base_Female.vrm.</summary>
    public string? BaseVrmPath { get; set; }
    public float? Height { get; set; }
    public float? LegLength { get; set; }
    public BodySpec Body { get; set; } = new();
    public FaceSpec Face { get; set; } = new();
    public HairSpec Hair { get; set; } = new();
    public OutfitSpec Outfit { get; set; } = new();
    public List<AccessorySpec> Accessories { get; set; } = [];

    static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public static CharacterRecipe Load(string path)
    {
        string json = File.ReadAllText(path);
        var recipe = JsonSerializer.Deserialize<CharacterRecipe>(json, ReadOptions)
            ?? throw new InvalidDataException($"Could not parse character recipe \"{path}\".");
        if (string.IsNullOrWhiteSpace(recipe.Name))
            recipe.Name = Path.GetFileNameWithoutExtension(path);
        recipe.Body.Form = string.IsNullOrWhiteSpace(recipe.Body.Form) ? "female" : recipe.Body.Form.Trim().ToLowerInvariant();
        if (recipe.Body.Form is not ("female" or "male"))
            throw new InvalidDataException($"The body form \"{recipe.Body.Form}\" is not known. Use \"female\" or \"male\".");
        recipe.Body.CheckFit();
        if (recipe.Height is > 0.5f and < 2.6f && Math.Abs(recipe.Body.Height - 1.66f) < 1e-4f)
            recipe.Body.Height = recipe.Height.Value;
        return recipe;
    }

    public static string FindPath(string nameOrPath, string? baseDir = null)
    {
        string trimmed = nameOrPath.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(trimmed))
            throw new InvalidOperationException("Specify a character recipe name or path, e.g. recipe celeste.");

        var candidates = new List<string>();
        if (Path.IsPathRooted(trimmed))
        {
            candidates.Add(trimmed);
            if (!trimmed.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                candidates.Add(trimmed + ".json");
        }
        else
        {
            string fileName = trimmed.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? trimmed : trimmed + ".json";
            foreach (string root in SearchRoots(baseDir))
            {
                candidates.Add(Path.Combine(root, trimmed));
                candidates.Add(Path.Combine(root, fileName));
                candidates.Add(Path.Combine(root, "characters", fileName));
            }
        }

        foreach (string c in candidates)
        {
            string full = Path.GetFullPath(c);
            if (File.Exists(full)) return full;
        }
        throw new FileNotFoundException($"Could not find character recipe \"{nameOrPath}\".");
    }

    internal static IEnumerable<string> SearchRoots(string? baseDir = null)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string? start in new[] { baseDir, Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            if (string.IsNullOrWhiteSpace(start)) continue;
            var dir = new DirectoryInfo(Path.GetFullPath(start));
            for (int depth = 0; depth < 8 && dir != null; depth++, dir = dir.Parent)
            {
                if (seen.Add(dir.FullName))
                    yield return dir.FullName;
            }
        }
    }
}

public sealed class BodySpec
{
    /// <summary>"female" or "male".</summary>
    public string Form { get; set; } = "female";
    /// <summary>Male bodies only: 0 is slim, 0.5 average, 1 broad and heavy.</summary>
    public float Build { get; set; } = 0.35f;
    /// <summary>Male bodies only: how clearly the muscles show, from 0 to 1.</summary>
    public float Muscle { get; set; } = 0.35f;
    public float Height { get; set; } = 1.66f;
    public float Head { get; set; } = 0.90f;
    /// <summary>Vertical torso/spine proportion from hips to neck (0.78 to 1.20). Lower values create compact petite anime builds.</summary>
    public float TorsoLength { get; set; } = 1.0f;
    /// <summary>Neck length scale between collar and head pivot (0.75 to 1.25).</summary>
    public float NeckLength { get; set; } = 1.0f;
    public float LegLength { get; set; } = 1.10f;
    public float LegThickness { get; set; } = 1.0f;
    /// <summary>Skeletal pelvis and full leg-chain width scale (0.85 to 1.35), widening hip sockets, thighs, knees and stance naturally.</summary>
    public float PelvisWidth { get; set; } = 1.0f;
    public float Waist { get; set; } = 0.90f;
    /// <summary>Midsection and lower-abdomen fullness (-0.40 to 1.0). Positive values soften the waist flanks and add natural belly volume.</summary>
    public float Stomach { get; set; } = 0.0f;
    /// <summary>Upper ribcage width under the bust (0.78 to 1.25). Below 1 narrows the ribcage; above 1 gives a fuller upper torso.</summary>
    public float Ribcage { get; set; } = 1.0f;
    public float Bust { get; set; } = 1.05f;
    public float Cleavage { get; set; } = 0.0f;
    public float BustLift { get; set; } = 0.0f;
    /// <summary>From 0 to 1: gravity-weighted teardrop bust profile with a gentle upper slope and fuller rounded lower curve.</summary>
    public float BustDrop { get; set; } = 0.0f;
    /// <summary>From 0 to 1: feminine lumbar S-curve (inward waist back curve, subtle lower-belly contour, and rearward pelvic sweep).</summary>
    public float Lumbar { get; set; } = 0.0f;
    public float Hips { get; set; } = 1.05f;
    /// <summary>Spacing of the two upper-leg pivots relative to the base skeleton.</summary>
    public float HipSpacing { get; set; } = 1f;
    /// <summary>Blend the original female rest shape toward the hourglass base, from 0 to 1.</summary>
    public float Hourglass { get; set; }
    // Missing regions inherit the single blend used by format 12 projects.
    public float? ChestCurve { get; set; }
    public float? WaistCurve { get; set; }
    public float? HipCurve { get; set; }
    public float? ThighCurve { get; set; }
    internal float ChestStrength => ChestCurve ?? Hourglass;
    internal float WaistStrength => WaistCurve ?? Hourglass;
    internal float HipStrength => HipCurve ?? Hourglass;
    internal float ThighStrength => ThighCurve ?? Hourglass;
    internal float GarmentStrength => Math.Max(ChestStrength, WaistStrength);
    internal bool SplitCurves => (ChestCurve ?? WaistCurve ?? HipCurve ?? ThighCurve).HasValue;
    internal bool HasSculpt => GarmentStrength > 0 || HipStrength > 0 || ThighStrength > 0;
    internal float SocketSpacing => Math.Clamp(HipSpacing * (1 + .12f * HipStrength), MinSpacing, MaxSpacing);

    internal void SetCurves(float? all, float? chest, float? waist, float? hip, float? thigh)
    {
        float c = chest ?? all ?? ChestStrength, w = waist ?? all ?? WaistStrength;
        float h = hip ?? all ?? HipStrength, t = thigh ?? all ?? ThighStrength;
        // Rejoin equal channels so a uniform shape can open in older builds.
        Hourglass = c == w && w == h && h == t ? c : all ?? Hourglass;
        ChestCurve = c == Hourglass ? null : c;
        WaistCurve = w == Hourglass ? null : w;
        HipCurve = h == Hourglass ? null : h;
        ThighCurve = t == Hourglass ? null : t;
    }

    public float BendSupport { get; set; }
    public float TwistSupport { get; set; }
    public float JointVolume { get; set; }
    internal bool HasMotionFit => BendSupport != 0 || TwistSupport != 0 || JointVolume != 0;

    internal void CheckFit()
    {
        static bool Invalid(float x) => !float.IsFinite(x) || x is < 0 or > 1;
        if (Invalid(BendSupport) || Invalid(TwistSupport) || Invalid(JointVolume))
            throw new InvalidDataException("Bend support, twist support and joint volume must each be between 0 and 1.");
        if (Invalid(Hourglass) || Invalid(ChestStrength) || Invalid(WaistStrength) || Invalid(HipStrength) ||
            Invalid(ThighStrength) || (Hourglass != 0 || SplitCurves) && MaleBody.Wanted(this))
            throw new InvalidDataException("Hourglass curves must be between 0 and 1 and are available on female bodies only.");
    }
    internal const float MinSpacing = .85f, MaxSpacing = 1.2f;
    public float Thighs { get; set; } = 1.0f;
    public float Calves { get; set; } = 1.0f;
    public float Glutes { get; set; } = 1.0f;
    public float Shoulders { get; set; } = 0.96f;
    public float UpperArmLength { get; set; } = 1;
    public float ForearmLength { get; set; } = 1;
    /// <summary>Upper-arm and forearm fullness, tapering at the wrist.</summary>
    public float ArmThickness { get; set; } = 1;
    public float ShoulderBlend { get; set; }
    internal const float MinArm = .85f, MaxArm = 1.15f;
    internal bool FitsArms => UpperArmLength != 1 || ForearmLength != 1 || ArmThickness != 1 || ShoulderBlend != 0;
    /// <summary>From 0 to 1: hips that flow into the thighs in one curve, and legs with shaped knees, calves and ankles.</summary>
    public float Curves { get; set; }
    /// <summary>Uses the original male hands, with separate fingers modelled on the finger joints.</summary>
    public bool MaleHands { get; set; }
    public string Skin { get; set; } = "#FFE4D8";
    public string SkinShadow { get; set; } = "#DBA4A4";
    public string RimColor { get; set; } = "#FFFFFF";
    public float Sss { get; set; } = 0.62f;
    public string SssColor { get; set; } = "#E86C58";
    public float SkinRoughness { get; set; } = 0.72f;
    public float SkinSpecular { get; set; } = 0.06f;
    public float SkinClearcoat { get; set; } = 0f;
    /// <summary>From 0 to 1: brighter, clearer skin that holds its colour in full light.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public float SkinGlow { get; set; }
    /// <summary>Female bodies only, from 0 to 1: rounded outlines, one line from waist to knee, even shading, modelled hands, and drawn collarbones and knees.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public float Finish { get; set; }
    /// <summary>A silhouette sculpted for this character, as rings up the body and along the arm.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SculptSpec? Sculpt { get; set; }
    public string? ArmDecal { get; set; }
    public string? ArmDecalColor { get; set; }
}

/// <summary>The build of the head, each from -1 to 1. Two characters with the same head look related, whatever their features.</summary>
public sealed record HeadSpec
{
    /// <summary>Above 0 sets the eyes further apart.</summary>
    public float EyeSpacing { get; set; }
    /// <summary>Above 0 sets the eyes and brows higher on the head.</summary>
    public float EyeHeight { get; set; }
    public float SkullWidth { get; set; }
    public float SkullHeight { get; set; }
    /// <summary>Width of the cheekbones.</summary>
    public float Cheekbones { get; set; }
    /// <summary>Where the cheekbones are widest: above 0 is nearer the eyes.</summary>
    public float CheekboneHeight { get; set; }
    /// <summary>Above 0 gives the jaw a visible corner, below 0 a long taper.</summary>
    public float JawCorner { get; set; }
    /// <summary>Width of the tip of the chin.</summary>
    public float ChinWidth { get; set; }
    public float EarSize { get; set; }
    /// <summary>Below 0 sets the brows down close over the eyes, further than the brow height slider goes.</summary>
    public float BrowRidge { get; set; }
    /// <summary>From 0 to 1: a straighter bridge, a lower and blunter nose tip, a stronger brow and a deeper chin, seen from the side.</summary>
    public float Profile { get; set; }
    /// <summary>From 0 to 1: a corner in the jaw under the ear, seen from the side.</summary>
    public float JawAngle { get; set; }
}

public sealed record FaceSpec
{
    public float EyeTilt { get; set; }
    public float EyeOpening { get; set; }
    public float EyeSize { get; set; }
    /// <summary>Where the upper lid peaks: above 0 towards the outer corner, below 0 towards the nose.</summary>
    public float LidArch { get; set; }
    /// <summary>Lower lid: above 0 is raised and flat, below 0 sags at the outer corner.</summary>
    public float LowerLid { get; set; }
    public float EyeLength { get; set; }
    /// <summary>The ridge between the eyes and the tip: above 0 is high and straight, below 0 is scooped.</summary>
    public float NoseBridge { get; set; }
    /// <summary>Distance from the eyes to the chin.</summary>
    public float FaceLength { get; set; }
    public float JawWidth { get; set; }
    public float ChinLength { get; set; }
    public float ChinDepth { get; set; }
    public float ChinRoundness { get; set; }
    public float Cheeks { get; set; }
    public float NoseDepth { get; set; }
    public float LipFullness { get; set; }
    public float NoseHeight { get; set; }
    public float NoseWidth { get; set; }
    public float MouthWidth { get; set; }
    public float MouthHeight { get; set; }
    /// <summary>Above zero brings the lips and the inside of the mouth forward together.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public float MouthDepth { get; set; }
    /// <summary>Above zero lifts the resting corners, below zero turns them down.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public float MouthCurve { get; set; }
    public float BrowTilt { get; set; }
    public float BrowArch { get; set; }
    public float BrowThickness { get; set; }
    public float BrowHeight { get; set; }
    /// <summary>Resting mouth: 0 is level, 1 is a clear smile, below 0 turns the corners down.</summary>
    public float Smile { get; set; } = .45f;
    /// <summary>
    /// What makes this character's face theirs. It is built in before the hair and
    /// clothes are fitted, so the sliders above start from it and reset to it.
    /// </summary>
    public FaceSpec? Own { get; set; }
    /// <summary>The head under the features. Left out, it is the head every character starts from.</summary>
    public HeadSpec? Head { get; set; }
    /// <summary>Rounds the outline of the head and neck, so it curves where the base mesh has straight edges.</summary>
    public bool SmoothOutline { get; set; }
    /// <summary>From 0 to 1: a painted shadow under the chin.</summary>
    public float ChinShadow { get; set; }
    /// <summary>From 0 to 1: a drawn line between the lips and a soft tint on the lower lip.</summary>
    public float LipLine { get; set; }
    /// <summary>Male bodies only: use the new head, modelled for men, in place of the reshaped shared one. Its expressions are still to be made.</summary>
    public bool MaleHead { get; set; }
    /// <summary>Female bodies only: use the new, originally modelled and drawn face in place of the reshaped shared one. All expressions work on it.</summary>
    public bool FemaleHead { get; set; }
    /// <summary>What sets one new female face apart from another. Only used with FemaleHead; left out, the face is as first drawn.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FaceDesign? Design { get; set; }
    /// <summary>Keeps the face as it is, but takes away stray outline specks where it folds and teeth that come through the chin.</summary>
    public bool TidyFolds { get; set; }
    /// <summary>From 0 to 1: draws the ears closer to the plain skin colour.</summary>
    public float SoftEars { get; set; }
    public FaceSpec NeutralShape() => this with
    {
        EyeTilt = 0, EyeOpening = 0, EyeSize = 0, LidArch = 0, LowerLid = 0, EyeLength = 0, NoseBridge = 0, FaceLength = 0, JawWidth = 0, ChinLength = 0, ChinDepth = 0, ChinRoundness = 0,
        Cheeks = 0, NoseDepth = 0, LipFullness = 0, NoseHeight = 0, NoseWidth = 0, MouthWidth = 0, MouthHeight = 0,
        MouthDepth = 0, MouthCurve = 0, BrowTilt = 0, BrowArch = 0, BrowThickness = 0, BrowHeight = 0
    };
    public EyeSpec Eyes { get; set; } = new();
    public string BrowColor { get; set; } = "#4A3C54";
    public string? EyelineColor { get; set; }
    public float OverHairAlpha { get; set; } = 0.60f;
}

/// <summary>The design of a new female face. Shape settings go from -1 to 1 with 0 as first drawn; the others say their own range.</summary>
public sealed record FaceDesign
{
    /// <summary>Width of the lower face, between the ears and the chin.</summary>
    public float Jaw { get; set; }
    /// <summary>Width of the tip of the chin: below 0 is finer.</summary>
    public float Chin { get; set; }
    /// <summary>Fullness beside the eyes and under them.</summary>
    public float Cheeks { get; set; }
    /// <summary>How far the nose stands out from the side.</summary>
    public float Nose { get; set; }
    /// <summary>Above 0 turns the tip of the nose up, below 0 gives a straighter bridge.</summary>
    public float NoseTurn { get; set; }
    /// <summary>How far the lips stand out from the side.</summary>
    public float Lips { get; set; }
    /// <summary>How far the chin stands out from the side.</summary>
    public float ChinDepth { get; set; }
    /// <summary>0 to 2: length of the wing the upper lid line is drawn out into.</summary>
    public float Wing { get; set; } = 1;
    /// <summary>Direction of that wing: above 0 up, below 0 down and gentle.</summary>
    public float WingLift { get; set; }
    /// <summary>0.4 to 1.6: weight of the upper lid line.</summary>
    public float LidWeight { get; set; } = 1;
    /// <summary>0 to 4 separate lashes over the outer corner.</summary>
    public int Lashes { get; set; } = 2;
    /// <summary>0 to 1: small lashes under the eye.</summary>
    public float LowerLashes { get; set; }
    /// <summary>0 to 2: strength of the fold above the eye.</summary>
    public float Crease { get; set; } = 1;
    /// <summary>0.4 to 2: weight of the brows.</summary>
    public float BrowWeight { get; set; } = 1;
    /// <summary>Above 0 bends the brows more, below 0 draws them straight.</summary>
    public float BrowCurve { get; set; }
    /// <summary>Above 0 raises the outer end of the brows, below 0 the inner end.</summary>
    public float BrowSlant { get; set; }
    /// <summary>0 to 2: colour in the cheeks.</summary>
    public float Blush { get; set; } = 1;
    /// <summary>0 to 1: painted colour on the lips.</summary>
    public float LipTint { get; set; }
    public string? LipColor { get; set; }
    /// <summary>0 to 1: tinted shadow on the upper lid.</summary>
    public float EyeShadow { get; set; }
    public string? EyeShadowColor { get; set; }
    /// <summary>A second colour that the iris fades into towards the bottom.</summary>
    public string? IrisLow { get; set; }
    /// <summary>0 to 1: turns the shading of the face towards one smooth form, so the shadow keeps to its edge and no fold breaks it.</summary>
    public float CleanShade { get; set; }
}

public sealed class EyeSpec
{
    /// <summary>Off, only the lid line is drawn, without the separate long lashes.</summary>
    public bool Lashes { get; set; } = true;
    /// <summary>Thickness of the drawn lid line, from .3 to 1. At 1 it is the line as painted.</summary>
    public float LineWeight { get; set; } = 1f;
    /// <summary>From 0 to 1: more painted depth in the iris, with streaks running out from the pupil.</summary>
    public float Depth { get; set; }
    /// <summary>From 0 to 1: definition of the shaded rim and broken crescent on the standard iris.</summary>
    [JsonPropertyName("detail"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public float Detail { get; set => field = float.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0; }
    /// <summary>From 0 to 1: the shadow the upper lid casts on the eye.</summary>
    public float LidShadow { get; set; }
    public string Color { get; set; } = "#3AA0C8";
    public string? Highlight { get; set; }
    /// <summary>Colour of the bright pool at the bottom of the iris. Left out, it is a paler eye colour.</summary>
    public string? Glow { get; set; }
    public float IrisSize { get; set; } = 1.12f;
}

public sealed class HairSpec
{
    public string Style { get; set; } = "long";
    public string Color { get; set; } = "#D8CCE8";
    public string? Tip { get; set; }
    public string? UnderColor { get; set; }
    public string? HighlightColor { get; set; }
    public string? HighlightSecondary { get; set; }
    public float HairRing { get; set; } = 0.70f;
    /// <summary>Finished hair only: moves the ring of light down (above 0) or up the locks, as a share of their length.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public float RingDrop { get; set; }
    /// <summary>Finished hair only: above 0 makes the ring of light broader and softer.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public float RingSoft { get; set; }
    public float Shadow { get; set; } = 0.72f;
    public float Volume { get; set; } = 0.055f;
    public float Gloss { get; set; } = 0.50f;
    public float Anisotropy { get; set; } = 0.50f;
    public int Seed { get; set; } = 11;
    public int Flyaways { get; set; } = 5;
    public string? Band { get; set; }
    public string? TieColor { get; set; }
    public string? TieAccentColor { get; set; }
    public bool RuffledTie { get; set; } = false;
    /// <summary>Gives the scalp cap an inside surface, so gaps in a fringe show hair and not outline.</summary>
    public bool InnerCap { get; set; } = false;
    /// <summary>0 to 1: how far the hair cap stops above the neck, for short cuts that show the nape.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public float NapeLift { get; set; }
    /// <summary>Outlines in a darker shade of the hair itself, so thin tips do not turn black.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SoftLines { get; set; }
    /// <summary>1 builds long hair in clumps from a whorl, with painted shading (HairFinish). 0 keeps the first build.</summary>
    public int Finish { get; set; } = 0;
    /// <summary>Finished hair only: colour of the painted strand lines and hollows. Left out, it is the tip colour.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string? ShadeColor { get; set; }
    /// <summary>Finished hair only: colour the fringe fades to. Left out, it is the tip colour.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string? FringeTip { get; set; }
    public BangsSpec Bangs { get; set; } = new();
    public SideLocksSpec Sides { get; set; } = new();
    public BackLocksSpec Back { get; set; } = new();
    public HairSpringSpec Springs { get; set; } = new();
}

public sealed class BangsSpec
{
    public int Count { get; set; } = 9;
    public float Spread { get; set; } = 64f;
    public float Tip { get; set; } = 14f;
    public float Width { get; set; } = 0.036f;
    public float SideDrop { get; set; } = 16f;
    public float Hang { get; set; } = 0.015f;
    public float Part { get; set; } = -16f;
    public float Vary { get; set; } = 8f;
    public float Thick { get; set; } = 0.011f;
    public float Length { get; set; } = 0.145f;
    public bool Choppy { get; set; } = false;
    public bool Blunt { get; set; } = false;
    /// <summary>Finished hair only, 0 to 1: a longer strand that falls between the eyes.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public float Center { get; set; }
    /// <summary>Finished hair only, 0 to 1: draws a blunt fringe out to points of uneven length.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public float Points { get; set; }
    /// <summary>Finished hair only, 0 to 8: extra fine strands over the fringe.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Strands { get; set; }
}

public sealed class SideLocksSpec
{
    public int Count { get; set; } = 4;
    public float Length { get; set; } = 0.34f;
    public float Width { get; set; } = 0.034f;
    public float Curl { get; set; } = 0.55f;
    public float Flare { get; set; } = 0.0f;
    public float Thick { get; set; } = 0.014f;
    /// <summary>Finished hair only: a wide lock down each cheek in front of the ear. 1 ends at the chin, 0 is none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public float Frame { get; set; }
}

public sealed class BackLocksSpec
{
    public int Count { get; set; } = 14;
    public float Length { get; set; } = 0.85f;
    public float Width { get; set; } = 0.058f;
    public float Curl { get; set; } = 0.65f;
    public float InnerLength { get; set; } = 1.12f;
    /// <summary>Finished long hair only: extra width of the curtain behind the body, as a share. 0 leaves it as it is.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public float Open { get; set; }
    public float Thick { get; set; } = 0.018f;
    public float Vary { get; set; } = 0.25f;
    public int UnderCount { get; set; } = 0;
}

public sealed class HairSpringSpec
{
    public int Chains { get; set; } = 6;
    public int Segments { get; set; } = 4;
    public float Stiffness { get; set; } = 0.32f;
    public float Drag { get; set; } = 0.26f;
    public float Gravity { get; set; } = 0.42f;
}

public sealed class OutfitSpec
{
    public BodysuitSpec? Bodysuit { get; set; }
    public BikiniSpec? Bikini { get; set; }
    public CorsetSpec? Corset { get; set; }
    public TopSpec? Top { get; set; }
    public BottomSpec? Bottom { get; set; }
    public JacketSpec? Jacket { get; set; }
    public GlovesSpec? Gloves { get; set; }
    public SleevesSpec? Sleeves { get; set; }
    public StockingsSpec? Stockings { get; set; }
    public StockingsSpec? Socks { get; set; }
    public ShoesSpec? Shoes { get; set; }
}

public sealed class BikiniSpec
{
    public string Color { get; set; } = "#FF8EB4";
    public string? DotColor { get; set; } = "#FFF8FA";
    public string TieColor { get; set; } = "#F2D16B";
    public string? TrimColor { get; set; }
    /// <summary>"polka", "stripe", or "solid".</summary>
    public string Pattern { get; set; } = "polka";
    public float Coverage { get; set; } = 1.0f;
    public bool HighCut { get; set; } = true;
    public float Specular { get; set; } = 0.25f;
    public float Roughness { get; set; } = 0.52f;
    public float Sheen { get; set; } = 0.35f;
    public string? SheenColor { get; set; }
}

public sealed class BodysuitSpec
{
    public string Color { get; set; } = "#3E245E";
    public string Trim { get; set; } = "#F0C869";
    public string Accent { get; set; } = "#F6F2EE";
    public float Specular { get; set; } = 0.90f;
    public float Roughness { get; set; } = 0.20f;
    public float Metallic { get; set; } = 0.90f;
    public float Clearcoat { get; set; } = 0.90f;
    public float ClearcoatRoughness { get; set; } = 0.06f;
    public float Anisotropy { get; set; } = 0.72f;
    public bool Strapless { get; set; } = true;
    public bool HighCut { get; set; } = true;
    public bool ScallopedBustTrim { get; set; } = false;
    public string? SideLacingColor { get; set; }
    public string? BustPanelColor { get; set; }
    public bool Harness { get; set; } = false;
    public string? HarnessColor { get; set; }
    public string? HarnessMetalColor { get; set; }
    public string? WaistBeltColor { get; set; }
    public string? WaistBeltBuckleColor { get; set; }
    public string? BellyPanelColor { get; set; }
    public bool HeartCutout { get; set; } = false;
    public bool CheekyBack { get; set; } = false;
}

public sealed class CorsetSpec
{
    public string Color { get; set; } = "#1E202B";
    public string PanelColor { get; set; } = "#A62B38";
    public string PipingColor { get; set; } = "#D9B566";
    public float Specular { get; set; } = 0.95f;
    public float Roughness { get; set; } = 0.18f;
    public float Metallic { get; set; } = 0.92f;
    public float Clearcoat { get; set; } = 0.92f;
    public float ClearcoatRoughness { get; set; } = 0.07f;
    public float Anisotropy { get; set; } = 0.75f;
    public bool Halter { get; set; } = true;
    public bool Studs { get; set; } = true;
}

public sealed class TopSpec
{
    public string Color { get; set; } = "#F6F3EE";
    public float Sleeve { get; set; } = 0f;
    public float Hem { get; set; } = 0.42f;
    public float Neck { get; set; } = 0.92f;
    public string? Trim { get; set; }
    public string? Collar { get; set; }
}

public sealed class BottomSpec
{
    public string Type { get; set; } = "skirt";
    public string Color { get; set; } = "#2C3140";
    public string? Pattern { get; set; }
    public string? PatternColor { get; set; }
    public string? AccentColor { get; set; }
    public string? Lining { get; set; }
    public string? Trim { get; set; }
    public string? Waistband { get; set; }
    public string? BeltColor { get; set; }
    public string? BeltStudColor { get; set; }
    /// <summary>Lays the belt over the bodice and skirt instead of on a fixed ring that they can poke through.</summary>
    public bool FittedBelt { get; set; } = false;
    /// <summary>Draws the skirt along with the shins so it covers the lap when seated. Off, it turns with the thighs.</summary>
    public bool LapCover { get; set; } = true;
    public float Length { get; set; } = 0.28f;
    public float Flare { get; set; } = 0.38f;
    public int Pleats { get; set; } = 16;
    public float PleatDepth { get; set; } = 0.08f;
    public float Jagged { get; set; } = 0f;
    public float Asymmetry { get; set; } = 0f;
    public float Waist { get; set; } = 0.44f;
    public float Sheen { get; set; } = 0.40f;
    public string? SheenColor { get; set; }
    public float Anisotropy { get; set; } = 0.75f;
}

public sealed class JacketSpec
{
    public string Color { get; set; } = "#E86A7A";
    public float Hem { get; set; } = 0.60f;
    public float Sleeve { get; set; } = 0.85f;
    public float Gap { get; set; } = 32f;
    public string? Trim { get; set; }
    public string? CuffColor { get; set; }
    public bool OffShoulder { get; set; } = false;
}

public sealed class GlovesSpec
{
    public string Type { get; set; } = "opera";
    public string Color { get; set; } = "#F6F2EE";
    public string Trim { get; set; } = "#E6BE68";
    public string? BuckleColor { get; set; }
    public float Length { get; set; } = 0.72f;
    public bool Scalloped { get; set; } = true;
    public float Sheen { get; set; } = 0.62f;
    public string? SheenColor { get; set; }
    public float Clearcoat { get; set; } = 0f;
    public float Anisotropy { get; set; } = 0.72f;
    public string? StudColor { get; set; }
    public bool Shackles { get; set; } = false;
    public string? ShackleColor { get; set; }
    public string? ShackleMetalColor { get; set; }
}

public sealed class SleevesSpec
{
    public string Type { get; set; } = "fishnet";
    public string Color { get; set; } = "#1E222E";
    public float Opacity { get; set; } = 0.92f;
    public float Start { get; set; } = 0.14f;
    public float End { get; set; } = 0.94f;
    public float MeshScale { get; set; } = 1.0f;
    public float Sheen { get; set; } = 0.35f;
    public string? SheenColor { get; set; }
}

public sealed class StockingsSpec
{
    public string Type { get; set; } = "sheer";
    public string Color { get; set; } = "#2E2238";
    public string? WeltColor { get; set; }
    public string? StripeColor { get; set; }
    public string? Trim { get; set; }
    public float Height { get; set; } = 0.72f;
    public float Opacity { get; set; } = 0.62f;
    public float Sheen { get; set; } = 0.38f;
    public string? SheenColor { get; set; }
    public float MeshScale { get; set; } = 1.0f;
    public bool RuffledTopLace { get; set; } = false;
    public string? LaceColor { get; set; }
}

public sealed class ShoesSpec
{
    public string Type { get; set; } = "pumps";
    public string Color { get; set; } = "#2D1848";
    public string Sole { get; set; } = "#1C1428";
    public string? Accent { get; set; }
    public string? StrapColor { get; set; }
    public string? BuckleColor { get; set; }
    public string? Trim { get; set; }
    public float HeelHeight { get; set; } = 0.065f;
    public float Specular { get; set; } = 0.95f;
    public float Roughness { get; set; } = 0.16f;
    public float Clearcoat { get; set; } = 0.90f;
    public float ClearcoatRoughness { get; set; } = 0.06f;
    public float Anisotropy { get; set; } = 0.72f;
    public bool AnkleShackles { get; set; } = false;
    public string? ShackleColor { get; set; }
}

public sealed class AccessorySpec
{
    public string? Type { get; set; }
    public string? On { get; set; }
    public string? Side { get; set; }
    public float At { get; set; } = 0.5f;
    public float Width { get; set; } = 0.015f;
    public float Thickness { get; set; } = 0.006f;
    public float Length { get; set; } = 0.22f;
    public float Radius { get; set; } = 0.12f;
    public float HeightOffset { get; set; } = 0.06f;
    public float Tilt { get; set; } = 18f;
    public float CockAngle { get; set; } = 22f;
    public float ForwardCurve { get; set; } = 0f;
    public float Emissive { get; set; } = 1.4f;
    public float Clearcoat { get; set; } = 0f;
    public float ClearcoatRoughness { get; set; } = 0.07f;
    public float Sheen { get; set; } = 0f;
    public string? SheenColor { get; set; }
    public float Iridescence { get; set; } = 0f;
    public float Sss { get; set; } = 0f;
    public string? SssColor { get; set; }
    public float Anisotropy { get; set; } = 0.72f;
    public int Segments { get; set; } = 6;
    public int Studs { get; set; } = 0;
    public string Color { get; set; } = "#23242E";
    public string? InnerColor { get; set; }
    public string? AccentColor { get; set; }
    public string? TrimColor { get; set; }
    public string? MetalColor { get; set; }
    public string? GemColor { get; set; }
    public string? StudColor { get; set; }
    public string? Buckle { get; set; }
}

internal static class RecipeColor
{
    public static int Parse(string? hex, int fallback = 0xffffff)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        string s = hex.Trim().TrimStart('#');
        if (s.Length == 6 && int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb))
            return rgb;
        return fallback;
    }

    public static (int r, int g, int b) Unpack(int rgb) =>
        ((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);

    public static int Pack(int r, int g, int b, int a = 255) =>
        (Math.Clamp(a, 0, 255) << 24) |
        (Math.Clamp(r, 0, 255) << 16) |
        (Math.Clamp(g, 0, 255) << 8) |
        Math.Clamp(b, 0, 255);

    public static int PackRgb(int r, int g, int b) =>
        (Math.Clamp(r, 0, 255) << 16) |
        (Math.Clamp(g, 0, 255) << 8) |
        Math.Clamp(b, 0, 255);

    public static int Lerp(int a, int b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        var (ar, ag, ab) = Unpack(a);
        var (br, bg, bb) = Unpack(b);
        return PackRgb(
            (int)MathF.Round(ar + (br - ar) * t),
            (int)MathF.Round(ag + (bg - ag) * t),
            (int)MathF.Round(ab + (bb - ab) * t));
    }

    public static int Scale(int rgb, float f)
    {
        var (r, g, b) = Unpack(rgb);
        return PackRgb((int)MathF.Round(r * f), (int)MathF.Round(g * f), (int)MathF.Round(b * f));
    }

    public static int WithAlpha(int rgb, byte alpha) => (alpha << 24) | (rgb & 0xffffff);
}
