using System.Text.Json.Serialization;

namespace Studio;

public enum RenderLook { Classic = 0, Anime = 1, Soft = 2 }
public enum CameraMode { Orthographic = 0, Perspective = 1 }
public enum LightPreset
{
    Studio = 0, Front = 1, Rim = 2, Dramatic = 3, Soft = 4,
    GoldenHour = 5, BlueHour = 6, Chiaroscuro = 7, Overcast = 8
}
public enum ColorGrade { Neutral = 0, Portra = 1, Nordic = 2, TealOrange = 3, Bleach = 4 }
public enum ToneMapMode { None = 0, Aces = 1, AgX = 2 }
public enum SkinningMode { Lbs = 0, Hybrid = 1, Dqs = 2 }

public sealed class RenderSettings
{
    public RenderLook Look { get; set; } = RenderLook.Classic;
    public CameraMode Camera { get; set; } = CameraMode.Orthographic;
    public float Fov { get; set; } = 34f;
    public LightPreset Light { get; set; } = LightPreset.Studio;
    public float LightAzimuth { get; set; } = 0f;

    float hairSheen;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public float HairSheen
    {
        get => hairSheen;
        set => hairSheen = float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 0f;
    }

    float selfShadow;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public float SelfShadow
    {
        get => selfShadow;
        set => selfShadow = float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 0f;
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ToneMapMode ToneMap { get; set; } = ToneMapMode.None;

    float exposureEv;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public float ExposureEv
    {
        get => exposureEv;
        set => exposureEv = float.IsFinite(value) ? Math.Clamp(value, -4f, 4f) : 0f;
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public SkinningMode Skinning { get; set; } = SkinningMode.Lbs;

    float skinningBlend;
    // 0 means default blend (0.80f when Skinning == Hybrid); explicit values in (0, 1] override it.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public float SkinningBlend
    {
        get => skinningBlend;
        set => skinningBlend = float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 0f;
    }

    public bool Outlines { get; set; } = true;
    public float OutlineWidth { get; set; } = 1.0f;
    public int OutlineColor { get; set; } = 0x1a1520;
    public bool InteriorOutlines { get; set; } = true;
    public bool FloorShadow { get; set; } = false;
    public bool FloorReflection { get; set; } = false;
    public bool CastShadow { get; set; } = false;
    public bool ReflectionBlur { get; set; } = false;
    public float Ao { get; set; } = 0f;
    public float Sss { get; set; } = 0f;
    public float BounceStrength { get; set; } = 0f;
    public float EnvironmentIntensity { get; set; } = 0f;
    public float Bloom { get; set; } = 0f;
    public float Halation { get; set; } = 0f;
    public float Dof { get; set; } = 0f;
    public bool BokehBackground { get; set; } = false;
    public float Vignette { get; set; } = 0f;
    public float Grain { get; set; } = 0f;
    public float ChromaticAberration { get; set; } = 0f;
    public float Halftone { get; set; } = 0f;
    public ColorGrade Grade { get; set; } = ColorGrade.Neutral;
    public bool Silhouette { get; set; } = false;
    public bool Ssaa { get; set; } = false;
    public bool Bilinear { get; set; } = true;
    public int? BackgroundTop { get; set; }
    public int? BackgroundBottom { get; set; }
}

public sealed class MaterialStyle
{
    public float Roughness { get; set; } = 0.75f;      // 0.05 mirror/latex .. 1.0 matte
    public float Specular { get; set; } = 0f;          // 0..1.5 glossy highlight strength
    public float Metallic { get; set; } = 0f;          // 0..1 metal studs/buckles/halo
    public float Rim { get; set; } = 0.35f;            // 0..1 Fresnel rim light
    public int RimColor { get; set; } = 0xffffff;
    public int ShadowTint { get; set; } = 0;           // 0 = auto; e.g. 0xdca8a8 warm skin shadow
    public float ShadowShift { get; set; } = 0f;       // -0.5..0.5 cel terminator bias
    public float Emissive { get; set; } = 0f;          // 0..2 self-lit + bloom source
    public float HairRing { get; set; } = 0f;          // 0..1 jagged anime angel-ring band
    public int HairRingColor { get; set; } = 0xffffff;
    public int HairRingSecondary { get; set; } = 0;    // optional secondary tint band
    public float Opacity { get; set; } = 1f;           // 0..1 uniform sheer multiplier
    public float Clearcoat { get; set; } = 0f;         // 0..1 glazed mirror-gloss topcoat
    public float ClearcoatRoughness { get; set; } = 0.08f;
    public float Sheen { get; set; } = 0f;             // 0..1 velvet / micro-fiber grazing sheen
    public int SheenColor { get; set; } = 0xffffff;
    public float Iridescence { get; set; } = 0f;       // 0..1 pearlescent thin-film view-angle shift
    public float Sss { get; set; } = 0f;               // 0..1 subsurface translucency weight (skin/ears)
    public int SssColor { get; set; } = 0xe86452;      // warm crimson-amber internal scatter tint
    public float Anisotropy { get; set; } = 0f;        // 0..1 brushed metal stretched highlight
    public int RenderLayer { get; set; } = 0;          // 0=normal, 1=hair, 2=brow/lash over hair
    public float OverHairAlpha { get; set; } = 0.55f;
    public bool Outline { get; set; } = true;
    public bool ReceiveShadow { get; set; } = true;
    public int TextureSize { get; set; } = 512;        // the longest side an exported atlas keeps
    public bool QuietFolds { get; set; }               // no outline in the avatar file where this skin folds, round the eyes and mouth corners
    public bool LargeIris { get; set; }                // on the face skin: the avatar file lets the eyes turn less far
    public bool SoftLines { get; set; }                // outlines take a darker shade of the colour under them, so thin tips do not turn black
    public float OutlineTone { get; set; } = .5f;      // how light the avatar file's hair outline is, as a share of the hair's own colour

    public static MaterialStyle DefaultFor(string name)
    {
        string n = name.ToLowerInvariant();
        if (n.Contains("brow") || n.Contains("lash") || n.Contains("eyeline"))
            return new() { Roughness = 0.8f, Rim = 0.05f, RenderLayer = 2, OverHairAlpha = 0.55f, Outline = false, ReceiveShadow = false };
        if (n.Contains("eye") || n.Contains("iris") || n.Contains("highlight"))
            return new() { Roughness = 0.15f, Specular = 0.6f, Clearcoat = 0.7f, Rim = 0.05f, Emissive = n.Contains("highlight") ? 0.6f : 0.1f, Outline = false, ReceiveShadow = false };
        if (n.Contains("hair"))
            return new() { Roughness = 0.42f, Specular = 0.25f, Rim = 0.42f, Anisotropy = 0.45f, HairRing = 0.6f, HairRingColor = 0xffffff, RenderLayer = 1 };
        if (n.Contains("skin") || n.Contains("face") || n.Contains("body"))
            return new() { Roughness = 0.72f, Specular = 0.06f, Rim = 0.30f, Sss = 0.65f, ShadowTint = 0xdfa6a8, ShadowShift = 0.08f };
        if (n.Contains("halo") || n.Contains("glow"))
            return new() { Roughness = 0.15f, Specular = 0.4f, Iridescence = 0.5f, Emissive = 1.2f, Outline = false, ReceiveShadow = false };
        if (n.Contains("metal") || n.Contains("buckle") || n.Contains("gold") || n.Contains("brass") || n.Contains("stud"))
            return new() { Roughness = 0.20f, Specular = 0.95f, Metallic = 0.88f, Anisotropy = 0.65f, Rim = 0.50f };
        if (n.Contains("shoe") || n.Contains("boot") || n.Contains("heel") || n.Contains("bodysuit") || n.Contains("corset") || n.Contains("latex"))
            return new() { Roughness = 0.22f, Specular = 0.85f, Clearcoat = 0.82f, ClearcoatRoughness = 0.07f, Rim = 0.45f };
        if (n.Contains("velvet") || n.Contains("choker") || n.Contains("ear") || n.Contains("glove") || n.Contains("ribbon") || n.Contains("bow"))
            return new() { Roughness = 0.72f, Specular = 0.10f, Sheen = 0.55f, Rim = 0.32f };
        if (n.Contains("stocking") || n.Contains("fishnet") || n.Contains("sheer"))
            return new() { Roughness = 0.62f, Specular = 0.15f, Sheen = 0.35f, Rim = 0.30f, Opacity = 0.68f, Outline = false };
        return new() { Roughness = 0.68f, Specular = 0.12f, Rim = 0.32f };
    }
}

public sealed class SpringChain
{
    public string Name { get; set; } = "";
    public string[] Bones { get; set; } = [];
    public float Stiffness { get; set; } = 0.35f;
    public float Drag { get; set; } = 0.25f;
    public float Gravity { get; set; } = 0.4f;
    public float Radius { get; set; } = 0.025f;
    public float MaxAngle { get; set; } = 45f;
}

public sealed class SpringCollider
{
    public string Bone { get; set; } = "head";
    public V Offset { get; set; } = default;
    public float Radius { get; set; } = 0.1f;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public V? Tail { get; set; }
    [JsonIgnore]
    public bool IsCapsule => Tail is { } t && V.DistanceSquared(Offset, t) > 1e-8f;
}

public sealed class WindField
{
    public V Direction { get; set; } = new(1f, 0f, 0f);
    public float Strength { get; set; } = 0f;
    public float Gust { get; set; } = 0f;
    public float GustHz { get; set; } = 0.65f;
    public float Turbulence { get; set; } = 0f;
    public float Scale { get; set; } = 2.5f;

    // Deterministic world-space wind acceleration with optional periodic loop snapping so looping clips
    // enter and exit frame 0 with identical wind phase.
    public V Evaluate(V worldPos, float timeSec, float? loopPeriodSec = null)
    {
        if (!float.IsFinite(Strength) || Strength <= 1e-5f) return V.Zero;
        float len2 = Direction.LengthSquared();
        if (!float.IsFinite(len2) || len2 < 1e-10f) return V.Zero;
        V dirHat = Direction / MathF.Sqrt(len2);

        float gustAmp = float.IsFinite(Gust) ? Math.Clamp(Gust, 0f, 1f) : 0f;
        float turbAmp = float.IsFinite(Turbulence) ? Math.Clamp(Turbulence, 0f, 1f) : 0f;
        float hz = float.IsFinite(GustHz) && GustHz > 0.05f ? Math.Clamp(GustHz, 0.05f, 8f) : 0.65f;
        float spatialScale = float.IsFinite(Scale) && Scale > 0.05f ? Math.Clamp(Scale, 0.05f, 12f) : 2.5f;

        float w1 = MathF.Tau * hz;
        if (loopPeriodSec is { } period && period > 1e-4f)
        {
            float cycles = MathF.Max(1f, MathF.Round(hz * period));
            w1 = MathF.Tau * cycles / period;
        }
        float w2 = w1 * 2f;

        float along = V.Dot(worldPos, dirHat) * spatialScale;
        float phase = timeSec * w1 - along;
        float gustFactor = 1f + gustAmp * (0.65f * MathF.Sin(phase) + 0.35f * MathF.Sin(timeSec * w2 - along * 1.37f + 0.9f));
        V force = dirHat * (Strength * MathF.Max(0f, gustFactor));

        if (turbAmp > 1e-4f)
        {
            V refUp = MathF.Abs(dirHat.Y) < 0.9f ? V.UnitY : V.UnitX;
            V side = V.Normalize(V.Cross(dirHat, refUp));
            V lift = V.Normalize(V.Cross(side, dirHat));
            float pSide = timeSec * w1 + worldPos.Y * spatialScale * 1.3f + worldPos.X * spatialScale * 0.7f;
            float pLift = timeSec * w2 - worldPos.Z * spatialScale * 1.1f + worldPos.X * spatialScale * 0.9f;
            force += side * (Strength * turbAmp * 0.45f * MathF.Sin(pSide));
            force += lift * (Strength * turbAmp * 0.30f * MathF.Cos(pLift));
        }
        return force;
    }
}
