namespace Studio;

public enum RenderLook { Classic = 0, Anime = 1, Soft = 2 }
public enum CameraMode { Orthographic = 0, Perspective = 1 }
public enum LightPreset { Studio = 0, Front = 1, Rim = 2, Dramatic = 3, Soft = 4 }

public sealed class RenderSettings
{
    public RenderLook Look { get; set; } = RenderLook.Classic;
    public CameraMode Camera { get; set; } = CameraMode.Orthographic;
    public float Fov { get; set; } = 34f;
    public LightPreset Light { get; set; } = LightPreset.Studio;
    public bool Outlines { get; set; } = true;
    public float OutlineWidth { get; set; } = 1.0f;
    public int OutlineColor { get; set; } = 0x1a1520;
    public bool InteriorOutlines { get; set; } = true;
    public bool FloorShadow { get; set; } = false;
    public bool FloorReflection { get; set; } = false;
    public float Bloom { get; set; } = 0f;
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
    public int RenderLayer { get; set; } = 0;          // 0=normal, 1=hair, 2=brow/lash over hair
    public float OverHairAlpha { get; set; } = 0.55f;
    public bool Outline { get; set; } = true;
    public bool ReceiveShadow { get; set; } = true;

    public static MaterialStyle DefaultFor(string name)
    {
        string n = name.ToLowerInvariant();
        if (n.Contains("brow") || n.Contains("lash") || n.Contains("eyeline"))
            return new() { Roughness = 0.8f, Rim = 0.05f, RenderLayer = 2, OverHairAlpha = 0.55f, Outline = false, ReceiveShadow = false };
        if (n.Contains("eye") || n.Contains("iris") || n.Contains("highlight"))
            return new() { Roughness = 0.15f, Specular = 0.6f, Rim = 0.05f, Emissive = n.Contains("highlight") ? 0.6f : 0.1f, Outline = false, ReceiveShadow = false };
        if (n.Contains("hair"))
            return new() { Roughness = 0.42f, Specular = 0.25f, Rim = 0.42f, HairRing = 0.6f, HairRingColor = 0xffffff, RenderLayer = 1 };
        if (n.Contains("skin") || n.Contains("face") || n.Contains("body"))
            return new() { Roughness = 0.72f, Specular = 0.06f, Rim = 0.30f, ShadowTint = 0xdfa6a8, ShadowShift = 0.08f };
        if (n.Contains("halo") || n.Contains("glow"))
            return new() { Roughness = 0.15f, Specular = 0.4f, Emissive = 1.2f, Outline = false, ReceiveShadow = false };
        if (n.Contains("metal") || n.Contains("buckle") || n.Contains("gold") || n.Contains("brass") || n.Contains("stud"))
            return new() { Roughness = 0.20f, Specular = 0.95f, Metallic = 0.88f, Rim = 0.50f };
        if (n.Contains("shoe") || n.Contains("boot") || n.Contains("heel") || n.Contains("bodysuit") || n.Contains("corset") || n.Contains("latex"))
            return new() { Roughness = 0.22f, Specular = 0.85f, Rim = 0.45f };
        if (n.Contains("stocking") || n.Contains("fishnet") || n.Contains("sheer"))
            return new() { Roughness = 0.62f, Specular = 0.15f, Rim = 0.30f, Opacity = 0.68f, Outline = false };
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
}
