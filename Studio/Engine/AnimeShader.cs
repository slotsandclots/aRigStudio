using System.Runtime.CompilerServices;

namespace Studio;

// Pure-C# NPR anime & soft-diffuse shading, lighting/IBL presets, tactile material finishes
// (clearcoat, velvet sheen, iridescence, SSS, anisotropic brushed metal), bilinear sampling,
// and G-buffer silhouette/interior ink outlines. Zero WPF or external dependencies.
public static class AnimeShader
{
    public readonly struct LightRig
    {
        public readonly V KeyDir;
        public readonly V KeyColor;
        public readonly V RimDir;
        public readonly V RimColor;
        public readonly float RimStrength;
        public readonly V Ambient;
        public readonly float ShadowDepth;
        public readonly V SkyColor;
        public readonly V BounceColor;

        public LightRig(
            V keyDir, V keyColor, V rimDir, V rimColor, float rimStrength,
            V ambient, float shadowDepth, V skyColor, V bounceColor)
        {
            KeyDir = V.Normalize(keyDir);
            KeyColor = keyColor;
            RimDir = V.Normalize(rimDir);
            RimColor = rimColor;
            RimStrength = rimStrength;
            Ambient = ambient;
            ShadowDepth = shadowDepth;
            SkyColor = skyColor;
            BounceColor = bounceColor;
        }
    }

    public readonly struct PreparedMaterial
    {
        public readonly MaterialStyle Style;
        public readonly float Roughness;
        public readonly float SpecPow;
        public readonly float Specular;
        public readonly float Metallic;
        public readonly float Rim;
        public readonly V RimColor;
        public readonly bool HasExplicitShadowTint;
        public readonly V ShadowTint;
        public readonly float ShadowShift;
        public readonly float Emissive;
        public readonly float HairRing;
        public readonly V HairRingColor;
        public readonly bool HasSecondaryRing;
        public readonly V HairRingSecondary;
        public readonly float Opacity;
        public readonly float Clearcoat;
        public readonly float ClearcoatRoughness;
        public readonly float ClearcoatPow;
        public readonly float Sheen;
        public readonly V SheenColor;
        public readonly float Iridescence;
        public readonly float Sss;
        public readonly V SssColor;
        public readonly float Anisotropy;
        public readonly int RenderLayer;
        public readonly float OverHairAlpha;
        public readonly bool Outline, SoftLines;
        public readonly bool ReceiveShadow;
        public readonly bool IsSkin;

        public PreparedMaterial(MaterialStyle style, string name)
        {
            Style = style;
            Roughness = Math.Clamp(style.Roughness, 0.05f, 1.0f);
            SpecPow = MathF.Pow(2f, (1f - Roughness) * 8.5f + 1.5f);
            Specular = Math.Clamp(style.Specular, 0f, 2f);
            Metallic = Math.Clamp(style.Metallic, 0f, 1f);
            Rim = Math.Clamp(style.Rim, 0f, 1.5f);
            RimColor = UnpackRgb(style.RimColor);
            HasExplicitShadowTint = style.ShadowTint != 0;
            ShadowTint = HasExplicitShadowTint ? UnpackRgb(style.ShadowTint) : default;
            ShadowShift = Math.Clamp(style.ShadowShift, -0.5f, 0.5f);
            Emissive = Math.Clamp(style.Emissive, 0f, 3f);
            HairRing = Math.Clamp(style.HairRing, 0f, 1.5f);
            HairRingColor = UnpackRgb(style.HairRingColor);
            HasSecondaryRing = style.HairRingSecondary != 0;
            HairRingSecondary = HasSecondaryRing ? UnpackRgb(style.HairRingSecondary) : default;
            Opacity = Math.Clamp(style.Opacity, 0f, 1f);
            Clearcoat = Math.Clamp(style.Clearcoat, 0f, 1f);
            ClearcoatRoughness = Math.Clamp(style.ClearcoatRoughness, 0.03f, 0.6f);
            ClearcoatPow = MathF.Pow(2f, (1f - ClearcoatRoughness) * 9.0f + 2.0f);
            Sheen = Math.Clamp(style.Sheen, 0f, 1f);
            SheenColor = UnpackRgb(style.SheenColor);
            Iridescence = Math.Clamp(style.Iridescence, 0f, 1f);
            Sss = Math.Clamp(style.Sss, 0f, 1f);
            SssColor = UnpackRgb(style.SssColor);
            Anisotropy = Math.Clamp(style.Anisotropy, 0f, 1f);
            RenderLayer = style.RenderLayer;
            OverHairAlpha = Math.Clamp(style.OverHairAlpha, 0f, 1f);
            Outline = style.Outline; SoftLines = style.SoftLines;
            ReceiveShadow = style.ReceiveShadow;
            string low = name.ToLowerInvariant();
            IsSkin = low.Contains("skin") || low == "body" || low == "face"
                || (low.Contains("body") && !low.Contains("bodysuit") && !low.StartsWith("outfit_"));
        }
    }

    public static LightRig GetLight(LightPreset preset, float azimuthDeg = 0f)
    {
        var rig = preset switch
        {
            LightPreset.Front => new LightRig(
                new(-0.16f, 0.30f, 0.94f), new(0.99f, 0.98f, 0.97f),
                new(0.55f, 0.40f, -0.73f), new(0.98f, 0.97f, 1.00f), 0.72f,
                new(0.95f, 0.93f, 0.95f), 0.83f,
                new(0.92f, 0.95f, 1.02f), new(0.86f, 0.80f, 0.82f)),
            LightPreset.Rim => new LightRig(
                new(-0.46f, 0.46f, 0.76f), new(0.96f, 0.95f, 0.98f),
                new(0.70f, 0.42f, -0.58f), new(0.84f, 0.96f, 1.14f), 1.42f,
                new(0.87f, 0.88f, 0.95f), 0.70f,
                new(0.82f, 0.90f, 1.06f), new(0.68f, 0.66f, 0.78f)),
            LightPreset.Dramatic => new LightRig(
                new(-0.56f, 0.52f, 0.65f), new(1.00f, 0.98f, 0.96f),
                new(0.72f, 0.38f, -0.58f), new(0.76f, 0.94f, 1.12f), 1.32f,
                new(0.85f, 0.84f, 0.93f), 0.69f,
                new(0.78f, 0.88f, 1.05f), new(0.64f, 0.56f, 0.68f)),
            LightPreset.Soft => new LightRig(
                new(-0.32f, 0.50f, 0.80f), new(0.98f, 0.97f, 0.96f),
                new(0.54f, 0.44f, -0.71f), new(0.98f, 0.97f, 1.02f), 0.66f,
                new(0.94f, 0.92f, 0.96f), 0.80f,
                new(0.94f, 0.95f, 1.03f), new(0.88f, 0.82f, 0.88f)),
            LightPreset.GoldenHour => new LightRig(
                new(-0.62f, 0.52f, 0.59f), new(1.02f, 0.98f, 0.93f),
                new(0.68f, 0.30f, -0.67f), new(1.18f, 0.90f, 0.62f), 1.38f,
                new(0.84f, 0.86f, 0.96f), 0.74f,
                new(0.76f, 0.84f, 1.02f), new(0.92f, 0.78f, 0.68f)),
            LightPreset.BlueHour => new LightRig(
                new(-0.44f, 0.56f, 0.70f), new(0.93f, 0.96f, 1.02f),
                new(0.72f, 0.32f, -0.62f), new(1.16f, 0.86f, 0.60f), 1.46f,
                new(0.66f, 0.74f, 0.96f), 0.66f,
                new(0.52f, 0.68f, 1.02f), new(0.58f, 0.52f, 0.68f)),
            LightPreset.Chiaroscuro => new LightRig(
                new(-0.88f, 0.34f, 0.33f), new(1.04f, 0.98f, 0.91f),
                new(0.80f, 0.32f, -0.50f), new(0.94f, 0.92f, 1.04f), 1.24f,
                new(0.48f, 0.46f, 0.58f), 0.46f,
                new(0.56f, 0.58f, 0.72f), new(0.42f, 0.34f, 0.32f)),
            LightPreset.Overcast => new LightRig(
                new(-0.18f, 0.78f, 0.60f), new(0.96f, 0.97f, 0.99f),
                new(0.45f, 0.55f, -0.70f), new(0.96f, 0.98f, 1.02f), 0.46f,
                new(0.95f, 0.97f, 1.00f), 0.86f,
                new(0.96f, 0.98f, 1.02f), new(0.86f, 0.85f, 0.88f)),
            _ => new LightRig( // Studio
                new(-0.40f, 0.56f, 0.72f), new(0.99f, 0.98f, 0.97f),
                new(0.65f, 0.35f, -0.67f), new(0.90f, 0.96f, 1.06f), 1.00f,
                new(0.92f, 0.91f, 0.96f), 0.76f,
                new(0.88f, 0.93f, 1.04f), new(0.80f, 0.74f, 0.78f))
        };

        if (MathF.Abs(azimuthDeg) > 0.001f)
        {
            float rad = azimuthDeg * (MathF.PI / 180f);
            var rot = M.CreateRotationY(rad);
            return new LightRig(
                V.TransformNormal(rig.KeyDir, rot), rig.KeyColor,
                V.TransformNormal(rig.RimDir, rot), rig.RimColor, rig.RimStrength,
                rig.Ambient, rig.ShadowDepth, rig.SkyColor, rig.BounceColor);
        }
        return rig;
    }

    public static MaterialStyle ResolveStyle(Surface part)
    {
        if (part.Style != null) return part.Style;
        var style = MaterialStyle.DefaultFor(part.Name);
        string n = part.Name.ToLowerInvariant();
        if (n.Contains("mouth"))
        {
            style.Outline = false;
            style.ShadowShift = 0.12f;
        }
        else if (n.Contains("hair_under"))
        {
            style.HairRing = 0.14f;
            style.Rim = 0.32f;
        }
        else if (n.Contains("hair_shine"))
        {
            style.HairRing = 0.20f;
            style.Outline = false;
            style.Emissive = 0.12f;
        }
        else if (n.StartsWith("acc_") && (n.Contains("e9c46a") || n.Contains("f0c869") || n.Contains("d9b566")))
        {
            style.Roughness = 0.20f;
            style.Specular = 0.95f;
            style.Metallic = 0.88f;
            style.Anisotropy = 0.65f;
            style.Rim = 0.50f;
        }
        return style;
    }

    public static PreparedMaterial Prepare(Surface part) => new(ResolveStyle(part), part.Name);

    // The painted face on the front of a figure's head.
    public static MaterialStyle PortraitSkin => new() { Roughness = 0.72f, Specular = 0.05f, Rim = 0.28f, Sss = 0.55f, ShadowTint = 0xdfa6a8, ShadowShift = 0.08f };

    public static PreparedMaterial PrepareProp(string name) => new(MaterialStyle.DefaultFor(name), name);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static V UnpackRgb(int hex) => new(
        ((hex >> 16) & 255) * (1f / 255f),
        ((hex >> 8) & 255) * (1f / 255f),
        (hex & 255) * (1f / 255f));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int PackRgb(V c)
    {
        int r = (int)(Math.Clamp(c.X, 0f, 1f) * 255f + 0.5f);
        int g = (int)(Math.Clamp(c.Y, 0f, 1f) * 255f + 0.5f);
        int b = (int)(Math.Clamp(c.Z, 0f, 1f) * 255f + 0.5f);
        return (r << 16) | (g << 8) | b;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float SmoothStep(float edge0, float edge1, float x)
    {
        float t = Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static float FilmicShoulder(float v)
    {
        if (v <= 0.82f) return v;
        float t = v - 0.82f;
        return 0.82f + 0.148f * (1f - MathF.Exp(-t * 3.2f));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static V ApplyFilmic(V c) => new(FilmicShoulder(c.X), FilmicShoulder(c.Y), FilmicShoulder(c.Z));

    // Bilinear ARGB texture sampler for any textured surface.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int SampleBilinear(Surface part, Vector2 uv)
    {
        int w = part.W, h = part.H;
        var pixels = part.Pixels!;
        float u = uv.X, v = uv.Y;
        if (part.LinearClamp)
        {
            u = Math.Clamp(u, 0f, 1f);
            v = Math.Clamp(v, 0f, 1f);
        }
        else
        {
            if (u < 0f || u > 1f) u -= MathF.Floor(u);
            if (v < 0f || v > 1f) v -= MathF.Floor(v);
        }
        float fx = Math.Clamp(u * w - 0.5f, 0f, w - 1);
        float fy = Math.Clamp(v * h - 0.5f, 0f, h - 1);
        int x0 = (int)fx, y0 = (int)fy;
        int x1 = x0 + 1 < w ? x0 + 1 : x0;
        int y1 = y0 + 1 < h ? y0 + 1 : y0;
        int tx = (int)((fx - x0) * 256f);
        int ty = (int)((fy - y0) * 256f);
        int row0 = y0 * w, row1 = y1 * w;
        int c00 = pixels[row0 + x0], c10 = pixels[row0 + x1];
        int c01 = pixels[row1 + x0], c11 = pixels[row1 + x1];
        int top = LerpArgb256(c00, c10, tx);
        int bot = LerpArgb256(c01, c11, tx);
        return LerpArgb256(top, bot, ty);
    }

    // Alpha-aware bilinear sampler for MASK / BLEND lattice textures (fishnet tights, lace, lashes):
    // interpolates alpha cleanly while weighting RGB strictly by texel alpha so transparent pixels
    // NEVER bleed white or wrong-color halos into fine dark fishnet threads.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int SampleBilinearAlphaAware(Surface part, Vector2 uv)
    {
        int w = part.W, h = part.H;
        var pixels = part.Pixels!;
        float u = uv.X, v = uv.Y;
        if (part.LinearClamp)
        {
            u = Math.Clamp(u, 0f, 1f);
            v = Math.Clamp(v, 0f, 1f);
        }
        else
        {
            if (u < 0f || u > 1f) u -= MathF.Floor(u);
            if (v < 0f || v > 1f) v -= MathF.Floor(v);
        }
        float fx = Math.Clamp(u * w - 0.5f, 0f, w - 1);
        float fy = Math.Clamp(v * h - 0.5f, 0f, h - 1);
        int x0 = (int)fx, y0 = (int)fy;
        int x1 = x0 + 1 < w ? x0 + 1 : x0;
        int y1 = y0 + 1 < h ? y0 + 1 : y0;
        float tx = fx - x0, ty = fy - y0;
        float w00 = (1f - tx) * (1f - ty), w10 = tx * (1f - ty), w01 = (1f - tx) * ty, w11 = tx * ty;
        int row0 = y0 * w, row1 = y1 * w;
        int c00 = pixels[row0 + x0], c10 = pixels[row0 + x1];
        int c01 = pixels[row1 + x0], c11 = pixels[row1 + x1];

        int a00 = c00 >>> 24, a10 = c10 >>> 24, a01 = c01 >>> 24, a11 = c11 >>> 24;
        float aOut = w00 * a00 + w10 * a10 + w01 * a01 + w11 * a11;
        if (aOut < 0.5f) return 0;

        float wa00 = w00 * a00, wa10 = w10 * a10, wa01 = w01 * a01, wa11 = w11 * a11;
        float invWa = 1f / (wa00 + wa10 + wa01 + wa11);
        int r = Math.Clamp((int)((((c00 >> 16) & 255) * wa00 + ((c10 >> 16) & 255) * wa10 + ((c01 >> 16) & 255) * wa01 + ((c11 >> 16) & 255) * wa11) * invWa + 0.5f), 0, 255);
        int g = Math.Clamp((int)((((c00 >> 8) & 255) * wa00 + ((c10 >> 8) & 255) * wa10 + ((c01 >> 8) & 255) * wa01 + ((c11 >> 8) & 255) * wa11) * invWa + 0.5f), 0, 255);
        int b = Math.Clamp((int)(((c00 & 255) * wa00 + (c10 & 255) * wa10 + (c01 & 255) * wa01 + (c11 & 255) * wa11) * invWa + 0.5f), 0, 255);
        int a = Math.Clamp((int)(aOut + 0.5f), 0, 255);
        return (a << 24) | (r << 16) | (g << 8) | b;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int SampleNearest(Surface part, Vector2 uv)
    {
        int x = Math.Clamp((int)(uv.X * part.W), 0, part.W - 1);
        int y = Math.Clamp((int)(uv.Y * part.H), 0, part.H - 1);
        return part.Pixels![y * part.W + x];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static int LerpArgb256(int a, int b, int w)
    {
        int iw = 256 - w;
        uint ua = (uint)a, ub = (uint)b;
        uint rb = (((ua & 0x00ff00ffu) * (uint)iw + (ub & 0x00ff00ffu) * (uint)w) >> 8) & 0x00ff00ffu;
        uint ag = ((((ua >> 8) & 0x00ff00ffu) * (uint)iw + ((ub >> 8) & 0x00ff00ffu) * (uint)w)) & 0xff00ff00u;
        return (int)(rb | ag);
    }

    // Analytic Studio HDRI Environment Reflection: softbox key strip, right fill strip,
    // clean cyclorama horizon, sky zenith, and ground bounce modulated by roughness.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static V SampleStudioEnv(V refl, float roughness, in LightRig light)
    {
        float r = Math.Clamp(roughness, 0.03f, 1.0f);
        float blur = r * 0.45f;

        // Sky / floor cyclorama gradient.
        float up = SmoothStep(-0.22f - blur, 0.35f + blur, refl.Y);
        V env = V.Lerp(light.BounceColor * 0.48f, light.SkyColor * 0.62f, up);

        // Clean luminous studio horizon band.
        float horW = 0.16f + r * 0.36f;
        float horizon = MathF.Exp(-(refl.Y * refl.Y) / (horW * horW));
        env += light.KeyColor * (horizon * (0.28f * (1f - r * 0.55f)));

        // Overhead studio softbox strip aligned with key hemisphere.
        float boxTop = SmoothStep(0.38f - blur, 0.56f + blur, refl.Y) * (1f - SmoothStep(0.84f - blur, 0.96f + blur, refl.Y));
        float boxSide = SmoothStep(-0.78f - blur, -0.52f + blur, refl.X) * (1f - SmoothStep(0.18f - blur, 0.42f + blur, refl.X));
        float keyBox = boxTop * boxSide * (1.15f * MathF.Pow(1f - r * 0.72f, 1.4f));
        env += light.KeyColor * keyBox;

        // Secondary vertical rim softbox strip on opposite edge.
        float fillSide = SmoothStep(0.46f - blur, 0.66f + blur, refl.X) * (1f - SmoothStep(0.88f - blur, 0.98f + blur, refl.X));
        float fillVert = SmoothStep(-0.35f - blur, -0.10f + blur, refl.Y) * (1f - SmoothStep(0.55f - blur, 0.78f + blur, refl.Y));
        env += light.RimColor * (fillSide * fillVert * (0.85f * MathF.Pow(1f - r * 0.75f, 1.4f)));

        return env;
    }

    // Thin-film view-angle pearlescent spectral shimmer (cyan -> violet -> gold).
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static V IridescenceShift(float ndotv, float ny)
    {
        float phase = (1f - ndotv) * 5.2f + ny * 1.35f;
        return new(
            0.52f + 0.48f * MathF.Cos(phase),
            0.52f + 0.48f * MathF.Cos(phase + 2.094395f),
            0.52f + 0.48f * MathF.Cos(phase + 4.188790f));
    }

    // Computes per-pixel shaded RGB + strict emissive/specular-peak bloom contribution.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int ShadePixel(
        RenderLook look,
        V albedo,
        V n,
        V viewDir,
        Vector2 uv,
        in PreparedMaterial mat,
        in LightRig light,
        RenderSettings rs,
        out V emissiveOut) =>
        PackRgb(ShadeColor(look, albedo, n, viewDir, uv, mat, light, rs, 1f, out emissiveOut));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int ShadePixel(
        RenderLook look,
        V albedo,
        V n,
        V viewDir,
        Vector2 uv,
        in PreparedMaterial mat,
        in LightRig light,
        RenderSettings rs,
        float shadowVis,
        out V emissiveOut) =>
        PackRgb(ShadeColor(look, albedo, n, viewDir, uv, mat, light, rs, shadowVis, out emissiveOut));

    // The same colour before it is rounded to 8 bits a channel, for painting avatar textures.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static V ShadeColor(
        RenderLook look,
        V albedo,
        V n,
        V viewDir,
        Vector2 uv,
        in PreparedMaterial mat,
        in LightRig light,
        RenderSettings rs,
        out V emissiveOut) =>
        ShadeColor(look, albedo, n, viewDir, uv, mat, light, rs, 1f, out emissiveOut);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static V ShadeColor(
        RenderLook look,
        V albedo,
        V n,
        V viewDir,
        Vector2 uv,
        in PreparedMaterial mat,
        in LightRig light,
        RenderSettings rs,
        float shadowVis,
        out V emissiveOut)
    {
        float ndotl = V.Dot(n, light.KeyDir);
        float ndotv = Math.Clamp(V.Dot(n, viewDir), 0f, 1f);
        float oneMinusV = 1f - ndotv;
        V color;
        V specBloom = default;
        float litWeight = 1f;

        if (!mat.ReceiveShadow)
        {
            float lift = 0.94f + 0.05f * Math.Max(0f, ndotl);
            color = albedo * lift;
            if (mat.Specular > 0.01f)
            {
                V half = SafeNormalize(light.KeyDir + viewDir, viewDir);
                float sp = MathF.Pow(Math.Max(0f, V.Dot(n, half)), mat.SpecPow);
                color += light.KeyColor * (sp * mat.Specular * 0.42f);
            }
            if (mat.Iridescence > 0.01f)
            {
                V irid = IridescenceShift(ndotv, n.Y);
                float iridAmt = mat.Iridescence * (0.28f + 0.45f * MathF.Pow(oneMinusV, 1.5f));
                color = V.Lerp(color, color * (new V(0.65f) + irid * 0.72f), iridAmt);
            }
        }
        else if (look == RenderLook.Anime)
        {
            // Sculpted underbust & lower-curve fullness: gently nudges downward-facing skin curves (n.Y < -0.20)
            // into warm peach-rose / mahogany shadow so curved bust, glutes & collarbones read with rich 3D volume.
            float underBias = mat.IsSkin ? SmoothStep(-0.20f, -0.70f, n.Y) * 0.24f : 0f;
            float shift = (mat.IsSkin ? mat.ShadowShift * 0.45f : mat.ShadowShift) - underBias;
            float t = ndotl + shift;
            float cel = mat.IsSkin ? SmoothStep(-0.02f, 0.085f, t) : SmoothStep(-0.025f, 0.045f, t);
            if (shadowVis < 1f) cel = MathF.Min(cel, MathF.Max(0f, shadowVis));
            litWeight = cel;

            V shadowTint = ResolveAdaptiveShadowTint(albedo, mat);

            if (mat.IsSkin)
                shadowTint = new(shadowTint.X * 0.95f, shadowTint.Y * 0.90f, shadowTint.Z * 0.91f);

            float depthScale = Math.Clamp(light.ShadowDepth / 0.76f, 0.60f, 1.12f);
            V effShadowTint = new(
                Math.Clamp(shadowTint.X * depthScale, 0.22f, 0.95f),
                Math.Clamp(shadowTint.Y * depthScale, 0.20f, 0.93f),
                Math.Clamp(shadowTint.Z * depthScale, 0.26f, 0.96f));

            V shadowCol = albedo * effShadowTint * light.Ambient;
            shadowCol += new V(0.014f, 0.013f, 0.024f) * (1f - cel);

            float litGrad = 0.94f + 0.075f * Math.Clamp(ndotl, 0f, 1f);
            V litCol = albedo * light.KeyColor * litGrad;
            if (mat.IsSkin)
            {
                // Luminous upper-bust / shoulder / collarbone dome volume lift (keeps curved anime skin plush, never flat).
                float upperDome = SmoothStep(0.16f, 0.72f, n.Y) * SmoothStep(0.12f, 0.78f, ndotl) * SmoothStep(0.18f, 0.72f, ndotv);
                litCol += (albedo * 0.35f + light.KeyColor * 0.65f) * (upperDome * 0.055f);
            }
            color = V.Lerp(shadowCol, litCol, cel);

            // Hemisphere IBL, ground bounce & core-shadow crescent right at the terminator.
            if (rs.BounceStrength > 0.005f)
            {
                float bStr = Math.Clamp(rs.BounceStrength, 0f, 1.5f);
                float coreTerm = MathF.Exp(-((ndotl + 0.08f) * (ndotl + 0.08f)) / (0.14f * 0.14f));
                color *= 1f - 0.18f * bStr * coreTerm;

                float skyUp = Math.Clamp(n.Y * 0.5f + 0.5f, 0f, 1f);
                float backBounce = SmoothStep(0.05f, -0.55f, ndotl) * 0.65f + SmoothStep(0.15f, -0.75f, n.Y) * 0.55f;
                color += albedo * light.SkyColor * (skyUp * 0.10f * bStr);
                color += albedo * light.BounceColor * (backBounce * 0.24f * bStr);
            }

            // Glossy Blinn-Phong / stylized GGX specular, anisotropic brushed metal & metallic sheen.
            if (mat.Specular > 0.005f || mat.Metallic > 0.005f || (mat.Anisotropy > 0.01f && mat.RenderLayer != 1))
            {
                V half = SafeNormalize(light.KeyDir + viewDir, viewDir);
                float ndoth = Math.Max(0f, V.Dot(n, half));
                float rawSpec = MathF.Pow(ndoth, mat.SpecPow);

                // Apply brushed-metal anisotropy strictly to hardware/non-hair surfaces (prevents chrome bevel streaks on hair ribbons).
                if (mat.Anisotropy > 0.01f && mat.RenderLayer != 1)
                {
                    V tangent = V.Normalize(V.Cross(n, MathF.Abs(n.Y) < 0.95f ? V.UnitY : V.UnitX));
                    V bitangent = V.Cross(n, tangent);
                    float th = V.Dot(tangent, half);
                    float bh = V.Dot(bitangent, half);
                    float aT = 0.36f;
                    float aB = MathF.Max(0.055f, mat.Roughness * 0.32f);
                    float denom = MathF.Max(0.08f, ndoth);
                    float anisoExp = -((th * th) / (aT * aT) + (bh * bh) / (aB * aB)) / (denom * denom);
                    float anisoSpec = MathF.Exp(MathF.Max(-20f, anisoExp));
                    rawSpec = float.Lerp(rawSpec, MathF.Max(rawSpec, anisoSpec), mat.Anisotropy * 0.85f);
                }

                // Dual-lobe satin skin sheen for glossy bronze skin (pvNJR dark-studio look: silky shoulder + thigh rolloff + crisp core);
                // soft cohesive sheen for hair; crisp cel-stepped gloss for latex, leather, patent pumps & metallic hardware.
                float specAmt;
                V specCol;
                if (mat.IsSkin && mat.Specular > 0.14f)
                {
                    float broadPow = MathF.Max(7.5f, mat.SpecPow * 0.12f);
                    V fillHalf = SafeNormalize(V.Normalize(new V(-0.16f, 0.14f, 0.98f)) + viewDir, viewDir);
                    float thighSatin = MathF.Pow(Math.Max(0f, V.Dot(n, fillHalf)), 11.5f) * 0.26f;
                    float satinLobe = MathF.Pow(ndoth, broadPow) * 0.44f + rawSpec * 0.66f + thighSatin;
                    specAmt = satinLobe * mat.Specular * (0.36f + 0.64f * cel);
                    specCol = V.Lerp(light.KeyColor, albedo * 1.18f + new V(0.28f), 0.36f);
                }
                else if (mat.RenderLayer == 1)
                {
                    // Silky smooth non-faceted hair specular (no chrome edge spikes on bangs/ponytail).
                    float hairSpec = MathF.Pow(ndoth, MathF.Min(mat.SpecPow, 48f));
                    specAmt = hairSpec * mat.Specular * 0.55f * (0.45f + 0.55f * cel);
                    specCol = V.Lerp(light.KeyColor, albedo * 1.25f + new V(0.20f), 0.45f);
                }
                else
                {
                    float stylized = 0.52f * SmoothStep(0.26f, 0.44f, rawSpec) + 0.48f * rawSpec;
                    specAmt = stylized * mat.Specular * (0.40f + 0.60f * cel);
                    specCol = V.Lerp(light.KeyColor, albedo * 1.45f + new V(0.12f), mat.Metallic);
                }
                color += specCol * specAmt;

                if (rawSpec > 0.82f && mat.Specular > 0.55f)
                    specBloom = specCol * ((rawSpec - 0.82f) * mat.Specular * 1.4f);

                if (mat.Metallic > 0.05f)
                {
                    V refl = 2f * ndotv * n - viewDir;
                    float skyBand = SmoothStep(0.28f, 0.72f, refl.Y) * 0.48f + SmoothStep(-0.6f, -0.1f, refl.Y) * 0.14f;
                    float metalRim = oneMinusV * oneMinusV * 0.28f;
                    color = V.Lerp(color, albedo * (0.45f + skyBand + metalRim) * light.KeyColor + specCol * (specAmt * 1.15f), mat.Metallic * 0.65f);
                }
            }

            if (mat.HairRing > 0.01f)
                color += HairRingHighlight(albedo, n, ndotv, cel, mat, true);

            if (mat.Rim > 0.005f)
            {
                float fresnel = MathF.Pow(oneMinusV, 2.9f);
                float dirGate = Math.Clamp(V.Dot(n, light.RimDir) * 0.62f + 0.56f, 0.18f, 1.0f);
                float rimBand = SmoothStep(0.20f, 0.48f, fresnel * dirGate);
                float lum = 0.2126f * albedo.X + 0.7152f * albedo.Y + 0.0722f * albedo.Z;
                float whiteGuard = 1f - 0.58f * SmoothStep(0.65f, 0.96f, lum);
                float rimAmt = rimBand * mat.Rim * light.RimStrength * 0.48f * whiteGuard;
                color += mat.RimColor * light.RimColor * rimAmt;
            }
        }
        else // RenderLook.Soft
        {
            float halfLambert = ndotl * 0.5f + 0.5f;
            float underBiasSoft = mat.IsSkin ? SmoothStep(-0.20f, -0.70f, n.Y) * 0.18f : 0f;
            float softRamp = SmoothStep(0.24f, 0.78f, halfLambert + mat.ShadowShift * 0.32f - underBiasSoft);
            if (shadowVis < 1f) softRamp = MathF.Min(softRamp, MathF.Max(0f, shadowVis));
            litWeight = softRamp;

            V shadowTint = ResolveAdaptiveShadowTint(albedo, mat);

            float skinLumSoft = 0.2126f * albedo.X + 0.7152f * albedo.Y + 0.0722f * albedo.Z;
            float tanLift = 1f - SmoothStep(0.42f, 0.76f, skinLumSoft);
            V softSkinFloor = V.Lerp(new V(0.89f, 0.72f, 0.74f), new V(0.76f, 0.53f, 0.45f), tanLift);
            V softShadowTint = mat.IsSkin
                ? V.Lerp(shadowTint, softSkinFloor, 0.15f)
                : V.Lerp(shadowTint, new V(0.86f, 0.85f, 0.94f), 0.18f);

            V shadowCol = albedo * softShadowTint * light.Ambient;
            float litGrad = 0.92f + 0.08f * Math.Clamp(ndotl, 0f, 1f);
            V litCol = albedo * light.KeyColor * litGrad;
            if (mat.IsSkin)
            {
                float upperDome = SmoothStep(0.16f, 0.72f, n.Y) * SmoothStep(0.12f, 0.78f, ndotl) * SmoothStep(0.18f, 0.72f, ndotv);
                litCol += (albedo * 0.35f + light.KeyColor * 0.65f) * (upperDome * 0.050f);
            }
            color = V.Lerp(shadowCol, litCol, softRamp);

            if (rs.BounceStrength > 0.005f)
            {
                float bStr = Math.Clamp(rs.BounceStrength, 0f, 1.5f);
                float coreTerm = MathF.Exp(-((ndotl + 0.08f) * (ndotl + 0.08f)) / (0.16f * 0.16f));
                color *= 1f - 0.12f * bStr * coreTerm;

                float skyUp = Math.Clamp(n.Y * 0.5f + 0.5f, 0f, 1f);
                float backBounce = SmoothStep(0.05f, -0.55f, ndotl) * 0.60f + SmoothStep(0.15f, -0.75f, n.Y) * 0.50f;
                color += albedo * light.SkyColor * (skyUp * 0.08f * bStr);
                color += albedo * light.BounceColor * (backBounce * 0.20f * bStr);
            }

            if (mat.Specular > 0.005f || mat.Metallic > 0.005f || (mat.Anisotropy > 0.01f && mat.RenderLayer != 1))
            {
                V half = SafeNormalize(light.KeyDir + viewDir, viewDir);
                float ndoth = Math.Max(0f, V.Dot(n, half));
                float rawSpec = MathF.Pow(ndoth, mat.SpecPow * 0.78f);

                if (mat.Anisotropy > 0.01f && mat.RenderLayer != 1)
                {
                    V tangent = V.Normalize(V.Cross(n, MathF.Abs(n.Y) < 0.95f ? V.UnitY : V.UnitX));
                    V bitangent = V.Cross(n, tangent);
                    float th = V.Dot(tangent, half);
                    float bh = V.Dot(bitangent, half);
                    float aT = 0.38f;
                    float aB = MathF.Max(0.06f, mat.Roughness * 0.35f);
                    float denom = MathF.Max(0.08f, ndoth);
                    float anisoSpec = MathF.Exp(MathF.Max(-20f, -((th * th) / (aT * aT) + (bh * bh) / (aB * aB)) / (denom * denom)));
                    rawSpec = float.Lerp(rawSpec, MathF.Max(rawSpec, anisoSpec), mat.Anisotropy * 0.80f);
                }

                float specAmt;
                V specCol;
                if (mat.IsSkin && mat.Specular > 0.14f)
                {
                    float broadPow = MathF.Max(7.5f, mat.SpecPow * 0.12f);
                    V fillHalf = SafeNormalize(V.Normalize(new V(-0.16f, 0.14f, 0.98f)) + viewDir, viewDir);
                    float thighSatin = MathF.Pow(Math.Max(0f, V.Dot(n, fillHalf)), 11.5f) * 0.24f;
                    float satinLobe = MathF.Pow(ndoth, broadPow) * 0.40f + rawSpec * 0.64f + thighSatin;
                    specAmt = satinLobe * mat.Specular * (0.38f + 0.62f * softRamp);
                    specCol = V.Lerp(light.KeyColor, albedo * 1.16f + new V(0.26f), 0.36f);
                }
                else if (mat.RenderLayer == 1)
                {
                    float hairSpec = MathF.Pow(ndoth, MathF.Min(mat.SpecPow * 0.75f, 40f));
                    specAmt = hairSpec * mat.Specular * 0.50f * (0.45f + 0.55f * softRamp);
                    specCol = V.Lerp(light.KeyColor, albedo * 1.25f + new V(0.20f), 0.45f);
                }
                else
                {
                    specAmt = rawSpec * mat.Specular * (0.42f + 0.58f * softRamp) * 0.82f;
                    specCol = V.Lerp(light.KeyColor, albedo * 1.35f + new V(0.10f), mat.Metallic);
                }
                color += specCol * specAmt;

                if (rawSpec > 0.84f && mat.Specular > 0.55f)
                    specBloom = specCol * ((rawSpec - 0.84f) * mat.Specular * 1.2f);
            }

            if (mat.HairRing > 0.01f)
                color += HairRingHighlight(albedo, n, ndotv, softRamp, mat, false);

            if (mat.Rim > 0.005f)
            {
                float fresnel = MathF.Pow(oneMinusV, 3.2f);
                float dirGate = Math.Clamp(V.Dot(n, light.RimDir) * 0.5f + 0.6f, 0.25f, 1.0f);
                float lum = 0.2126f * albedo.X + 0.7152f * albedo.Y + 0.0722f * albedo.Z;
                float whiteGuard = 1f - 0.65f * SmoothStep(0.62f, 0.95f, lum);
                float rimAmt = fresnel * dirGate * mat.Rim * light.RimStrength * 0.30f * whiteGuard;
                color += mat.RimColor * light.RimColor * rimAmt;
            }
        }

        if (rs.HairSheen > 0f && mat.RenderLayer == 1 && !mat.IsSkin &&
            (look is RenderLook.Anime or RenderLook.Soft) && ndotl > 0f && ndotv > 0f)
        {
            float band = DirectionalHairBand(n, viewDir, light.KeyDir, uv, look == RenderLook.Anime);
            float visibility = SmoothStep(0f, 0.45f, ndotl) * SmoothStep(0f, 0.35f, ndotv);
            V tint = light.KeyColor * V.Lerp(V.One, mat.HairRingColor, 0.35f);
            color += tint * (rs.HairSheen * band * visibility * 0.32f);
        }

        // === Phase 2 Tactile Surface Finishes & Optical IBL ===
        if (mat.ReceiveShadow)
        {
            // 1. Subsurface Scattering: strictly gated to shadow terminator & backlit grazing falloff
            // (never tints fully lit front skin or overshoots fingers).
            if (rs.Sss > 0.005f && mat.Sss > 0.005f)
            {
                float sssW = mat.Sss * Math.Clamp(rs.Sss, 0f, 1.2f);
                float unlit = 1f - Math.Clamp(ndotl, 0f, 1f);
                float graze = MathF.Pow(oneMinusV, 2.0f);
                float termBand = SmoothStep(-0.35f, 0.05f, ndotl) * (1f - SmoothStep(0.02f, 0.36f, ndotl));
                float scatter = Math.Clamp((termBand * 0.14f + unlit * graze * 0.24f) * sssW, 0f, 0.24f);
                V softPeach = V.Lerp(mat.SssColor, new V(0.96f, 0.72f, 0.66f), 0.45f);
                color += albedo * softPeach * scatter;
            }

            // 2. Analytic Studio HDRI Environment Reflection (strictly additive, Metallic vs Dielectric Fresnel).
            if (rs.EnvironmentIntensity > 0.005f)
            {
                V refl = 2f * ndotv * n - viewDir;
                V env = SampleStudioEnv(refl, mat.Roughness, light);
                float f5 = MathF.Pow(oneMinusV, 5f);
                V f0 = V.Lerp(new V(0.04f), albedo, mat.Metallic);
                V fresnel = f0 + (V.One - f0) * f5;
                float glossWeight = (1f - mat.Roughness * 0.82f);
                V envTint = V.Lerp(V.One, albedo * 1.15f, mat.Metallic);
                color += env * envTint * fresnel * (rs.EnvironmentIntensity * (0.20f + 0.55f * glossWeight));
            }

            // 3. Glazed Clearcoat (sharp clear neutral glass-like specular + studio softbox over pigment).
            if (mat.Clearcoat > 0.01f)
            {
                V half = SafeNormalize(light.KeyDir + viewDir, viewDir);
                float ccSpec = MathF.Pow(Math.Max(0f, V.Dot(n, half)), mat.ClearcoatPow);
                float ccFresnel = 0.04f + 0.96f * MathF.Pow(oneMinusV, 4.2f);
                V refl = 2f * ndotv * n - viewDir;
                V ccEnv = SampleStudioEnv(refl, mat.ClearcoatRoughness, light);
                float envBoost = 0.16f + rs.EnvironmentIntensity * 0.32f;
                V ccWhite = V.Lerp(V.One, light.KeyColor, 0.35f);
                V ccContribution = ccWhite * (ccSpec * mat.Clearcoat * 0.68f * (0.35f + 0.65f * litWeight))
                    + ccEnv * (ccFresnel * mat.Clearcoat * envBoost);
                color += ccContribution;
                if (ccSpec > 0.86f && mat.Clearcoat > 0.5f)
                    specBloom += ccWhite * ((ccSpec - 0.86f) * mat.Clearcoat * 1.0f);
            }

            // 4. Velvet / Micro-Fiber Grazing Sheen (inverted-Fresnel soft fabric rim lift).
            if (mat.Sheen > 0.01f)
            {
                float sheenFresnel = MathF.Pow(oneMinusV, 2.5f);
                float wrapVis = 0.35f + 0.65f * SmoothStep(-0.35f, 0.65f, ndotl);
                float lum = 0.2126f * albedo.X + 0.7152f * albedo.Y + 0.0722f * albedo.Z;
                float whiteGuard = 1f - 0.55f * SmoothStep(0.72f, 0.96f, lum);
                color += mat.SheenColor * (sheenFresnel * wrapVis * mat.Sheen * 0.28f * whiteGuard);
            }

            // 5. Pearlescent Iridescence (additive thin-film grazing shimmer preserving base color).
            if (mat.Iridescence > 0.01f)
            {
                V irid = IridescenceShift(ndotv, n.Y);
                float iridW = mat.Iridescence * (0.10f + 0.38f * MathF.Pow(oneMinusV, 1.8f));
                color += irid * (iridW * (0.35f + 0.40f * litWeight));
            }
        }

        // Apply smooth filmic soft-shoulder to non-emissive surfaces so white gloves & porcelain faces never clip.
        if (mat.Emissive > 0.2f)
        {
            V em = albedo * mat.Emissive;
            if (mat.Iridescence > 0.01f)
                em = V.Lerp(em, em * (new V(0.65f) + IridescenceShift(ndotv, n.Y) * 0.75f), mat.Iridescence * 0.55f);
            color += em * 0.85f;
            emissiveOut = em;
        }
        else
        {
            if (mat.Emissive > 0.001f)
                color += albedo * (mat.Emissive * 0.55f);
            color = ApplyFilmic(color);
            emissiveOut = specBloom;
        }

        return color;
    }

    // Resolves skin-tone-adaptive shadow tint: fair porcelain gets warm peach-rose,
    // while warm tan & rich bronze skin tones get deep warm mahogany/terracotta (never chalky pink or grey!).
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static V ResolveAdaptiveShadowTint(V albedo, in PreparedMaterial mat)
    {
        if (!mat.HasExplicitShadowTint)
            return AutoShadowTint(albedo, mat.IsSkin);

        if (mat.IsSkin)
        {
            float lum = 0.2126f * albedo.X + 0.7152f * albedo.Y + 0.0722f * albedo.Z;
            float tanFactor = 1f - SmoothStep(0.44f, 0.76f, lum);
            // If a tan/bronze skin surface still carries a pale-pink default shadow tint (B >= G * 0.96),
            // adaptively shift it to rich warm mahogany/terracotta.
            if (tanFactor > 0.05f && mat.ShadowTint.Z >= mat.ShadowTint.Y * 0.95f)
            {
                V mahogany = new(0.75f, 0.51f, 0.42f);
                return V.Lerp(mat.ShadowTint, mahogany, tanFactor * 0.82f);
            }
        }
        return mat.ShadowTint;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static V AutoShadowTint(V albedo, bool isSkin)
    {
        bool warmSkin = isSkin || (albedo.X > albedo.Y && albedo.Y >= albedo.Z * 0.82f && albedo.X > 0.32f && (albedo.X - albedo.Z) < 0.52f);
        if (warmSkin)
        {
            float lum = 0.2126f * albedo.X + 0.7152f * albedo.Y + 0.0722f * albedo.Z;
            float tanFactor = 1f - SmoothStep(0.42f, 0.76f, lum);
            // Fair skin -> warm peach-rose (0.86, 0.63, 0.66); tan/bronze skin -> warm mahogany/terracotta (0.74, 0.50, 0.41).
            return V.Lerp(new V(0.86f, 0.63f, 0.66f), new V(0.74f, 0.50f, 0.41f), tanFactor);
        }
        return new(0.68f, 0.67f, 0.81f);
    }

    // In camera space the reflection peaks halfway between the viewer and key.
    // Keep it wide across locks but narrow along their approximate downward flow.
    static float DirectionalHairBand(V n, V viewDir, V keyDir, Vector2 uv, bool crisp)
    {
        V half = keyDir + viewDir;
        float lengthSq = half.LengthSquared();
        if (lengthSq < 1e-8f) return 0f;
        half /= MathF.Sqrt(lengthSq);
        float across = SmoothStep(0.84f, 1f, V.Dot(n, half));
        if (across <= 0f) return 0f;

        // The ribbon generator maps U across locks and V from root to tip.
        // Small periodic offsets break up the edge without pinning it to the UVs.
        // Missing UVs (0,0) leave the normal-based band intact.
        float offset = 0f;
        if (float.IsFinite(uv.X) && float.IsFinite(uv.Y))
        {
            float u = uv.X - MathF.Floor(uv.X), v = uv.Y - MathF.Floor(uv.Y);
            offset = 0.034f * MathF.Sin(MathF.Tau * (5f * u + v))
                   + 0.014f * MathF.Sin(MathF.Tau * (13f * u - v));
        }
        float distance = MathF.Abs(n.Y - half.Y + offset);
        float along = crisp ? 1f - SmoothStep(0.018f, 0.083f, distance)
                            : 0.78f * (1f - SmoothStep(0f, 0.14f, distance));
        return across * along;
    }

    // Single cohesive silky anime angel-ring crown highlight band (smoothed against facet bevel jitter on bangs).
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static V HairRingHighlight(V albedo, V n, float ndotv, float litFactor, in PreparedMaterial mat, bool crisp)
    {
        if (n.Z < 0.10f || n.Y < 0.08f || n.Y > 0.70f) return default;
        float envelope = SmoothStep(0.10f, 0.34f, n.Z) * SmoothStep(0.08f, 0.20f, n.Y) * (1f - SmoothStep(0.52f, 0.70f, n.Y));

        // Gently dampen lateral normal jitter so beveled front bangs read as ONE silky cohesive halo band.
        float az = MathF.Atan2(n.X * 0.82f, MathF.Max(0.22f, n.Z));
        float phase = az * 6.5f;
        float zig1 = SawTriangleWave(phase);
        float zig2 = SawTriangleWave(phase * 1.9f + 0.8f);
        float bandPos = n.Y + zig1 * 0.042f + zig2 * 0.012f;

        float viewWeight = envelope * Math.Clamp(ndotv * 1.35f, 0.25f, 1.0f) * (0.42f + 0.58f * litFactor);
        float d1 = MathF.Abs(bandPos - 0.36f);
        float ring1 = crisp
            ? (1f - SmoothStep(0.024f, 0.064f, d1))
            : (1f - SmoothStep(0.020f, 0.076f, d1)) * 0.76f;

        float lum = 0.2126f * albedo.X + 0.7152f * albedo.Y + 0.0722f * albedo.Z;
        float lumScale = 1f - 0.58f * SmoothStep(0.36f, 0.85f, lum);
        V tint1 = V.Lerp(albedo * 1.24f + new V(0.22f), mat.HairRingColor, 0.72f);
        V result = tint1 * (ring1 * mat.HairRing * viewWeight * 0.56f * lumScale);

        if (mat.HasSecondaryRing)
        {
            float d2 = MathF.Abs(bandPos - 0.312f);
            float fringe = (1f - SmoothStep(0.012f, 0.034f, d2)) * (1f - ring1 * 0.62f);
            result += mat.HairRingSecondary * (fringe * mat.HairRing * viewWeight * 0.36f * lumScale);
        }
        return result;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static float SawTriangleWave(float x)
    {
        float t = x * (1f / MathF.PI);
        float m = t - MathF.Floor(t * 0.5f) * 2f;
        float tri = m < 0.75f ? (m / 0.75f) : (2f - m) / 1.25f;
        return tri * 2f - 1f;
    }

    // Post-raster G-buffer silhouette & interior crease ink outlines with skin-warm vs cloth-charcoal ink
    // plus crisp per-ribbon hair lock separation outlines for ponytails & twin-tails.
    public static void ApplyOutlines(
        int[] rgb,
        int[] hit,
        float[] depth,
        V[] normals,
        byte[] outlineMask,
        byte[] skinMask,
        byte[]? layer,
        int[] partGroup,
        int w,
        int h,
        RenderSettings settings,
        float scale,
        Func<int, bool>? isSelected)
    {
        if (!settings.Outlines) return;

        bool softLook = settings.Look == RenderLook.Soft;
        float widthPx = Math.Clamp(settings.OutlineWidth, 0.2f, 4.0f) * scale;
        int radius = Math.Clamp((int)MathF.Ceiling(widthPx), 1, 5);
        float maxDistSq = (widthPx + 0.35f) * (widthPx + 0.35f);

        V clothInkBase = UnpackRgb(settings.OutlineColor);
        V fairSkinInk = V.Lerp(UnpackRgb(0x4A2B2C), clothInkBase, 0.22f);
        V bronzeSkinInk = V.Lerp(UnpackRgb(0x281512), clothInkBase, 0.25f);
        V silverHairInk = UnpackRgb(0x5E728C);

        float silMaxAlpha = softLook ? 0.68f : 0.96f;
        float depthMaxAlpha = softLook ? 0.44f : 0.84f;
        float hairStrandAlpha = softLook ? 0.58f : 0.74f;
        float creaseMaxAlpha = softLook ? 0.16f : 0.60f;
        float partMaxAlpha = softLook ? 0.38f : 0.74f;

        float depthEdgeMin = softLook ? 0.024f : 0.015f;
        float depthEdgeMax = softLook ? 0.070f : 0.052f;
        const float hairDepthMin = 0.006f;
        const float hairDepthMax = 0.014f;
        float creaseDotHi = softLook ? 0.14f : 0.46f;

        var src = new int[rgb.Length];
        Array.Copy(rgb, src, rgb.Length);

        void ProcessRow(int y)
        {
            int row = y * w;
            for (int x = 1; x < w - 1; x++)
            {
                int i = row + x;
                int k = hit[i];
                if (k == 0 || outlineMask[i] == 0) continue;
                if (isSelected != null && isSelected(k)) continue;

                float d0 = depth[i];
                V n0 = normals[i];
                int g0 = partGroup[i];
                bool isSkin = skinMask[i] != 0;
                bool isHair = layer != null && layer[i] == 1;

                float silEdge = 0f;
                for (int dy = -radius; dy <= radius; dy++)
                {
                    int ny = y + dy;
                    if (ny < 0 || ny >= h) continue;
                    int nrow = ny * w;
                    for (int dx = -radius; dx <= radius; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        float dsq = dx * dx + dy * dy;
                        if (dsq > maxDistSq) continue;
                        int nx = x + dx;
                        if (nx < 0 || nx >= w) continue;
                        if (hit[nrow + nx] == 0)
                        {
                            float dist = MathF.Sqrt(dsq);
                            float wgt = Math.Clamp(1f - (dist - widthPx) / 0.85f, 0f, 1f);
                            if (wgt > silEdge) silEdge = wgt;
                        }
                    }
                }

                float interiorEdge = 0f;
                if (settings.InteriorOutlines && silEdge < 0.95f)
                {
                    int step = Math.Max(1, (int)MathF.Round(scale));
                    int stepW = step * w;
                    for (int dir = 0; dir < 4; dir++)
                    {
                        int ni;
                        float ox, oy;
                        switch (dir)
                        {
                            case 0: ni = x + step < w ? i + step : i; ox = 1f; oy = 0f; break;
                            case 1: ni = x - step >= 0 ? i - step : i; ox = -1f; oy = 0f; break;
                            case 2: ni = y + step < h ? i + stepW : i; ox = 0f; oy = -1f; break;
                            default: ni = y - step >= 0 ? i - stepW : i; ox = 0f; oy = 1f; break;
                        }
                        if (ni == i) continue;
                        int nk = hit[ni];
                        if (nk == 0 || outlineMask[ni] == 0) continue;

                        bool nbHair = layer != null && layer[ni] == 1;
                        bool nbSkin = skinMask[ni] != 0;
                        float dz = d0 - depth[ni];

                        // Crisp per-ribbon hair lock separation at >= 6mm depth jumps (ponytails & twin-tails)
                        // without blotching smooth scalp domes.
                        if (isHair && nbHair)
                        {
                            if (dz > hairDepthMin)
                            {
                                float s = SmoothStep(hairDepthMin, hairDepthMax, dz) * hairStrandAlpha;
                                if (s > interiorEdge) interiorEdge = s;
                            }
                            if (d0 >= depth[ni] - 0.004f)
                            {
                                float dot = V.Dot(n0, normals[ni]);
                                if (dot < 0.22f)
                                {
                                    float s = SmoothStep(0.22f, -0.25f, dot) * (hairStrandAlpha * 0.72f);
                                    if (s > interiorEdge) interiorEdge = s;
                                }
                            }
                            continue;
                        }

                        // Delicate skin-on-skin contour & concave valley ink: accentuates cleavage valleys,
                        // underbust folds, and overlapping curved bust silhouettes while keeping convex cheeks clean!
                        if (isSkin && nbSkin)
                        {
                            float skinDepthMin = softLook ? 0.018f : 0.012f;
                            float skinDepthMax = softLook ? 0.052f : 0.040f;
                            if (dz > skinDepthMin)
                            {
                                float s = SmoothStep(skinDepthMin, skinDepthMax, dz) * (softLook ? 0.46f : 0.78f);
                                if (s > interiorEdge) interiorEdge = s;
                            }
                            if (MathF.Abs(dz) < 0.014f)
                            {
                                // Concavity test: opposing normals converging into a valley (cleavage/underbust) -> > 0;
                                // smooth convex cheeks/foreheads -> <= 0 (zero unwanted face lines!).
                                V dn = normals[ni] - n0;
                                float concavity = -(dn.X * ox + dn.Y * oy);
                                if (concavity > 0.36f)
                                {
                                    float s = SmoothStep(0.36f, 0.92f, concavity) * (softLook ? 0.36f : 0.56f);
                                    if (s > interiorEdge) interiorEdge = s;
                                }
                            }
                            continue;
                        }

                        if (dz > depthEdgeMin)
                        {
                            float s = SmoothStep(depthEdgeMin, depthEdgeMax, dz) * depthMaxAlpha;
                            if (s > interiorEdge) interiorEdge = s;
                        }

                        if (d0 >= depth[ni] - 0.008f)
                        {
                            float dot = V.Dot(n0, normals[ni]);
                            if (dot < creaseDotHi)
                            {
                                float s = SmoothStep(creaseDotHi, -0.20f, dot) * creaseMaxAlpha;
                                if (softLook && !isSkin)
                                {
                                    V c0 = UnpackRgb(src[i]);
                                    float l0 = 0.2126f * c0.X + 0.7152f * c0.Y + 0.0722f * c0.Z;
                                    if (l0 > 0.74f) s *= 0.25f;
                                }
                                if (s > interiorEdge) interiorEdge = s;
                            }
                        }

                        if (g0 != partGroup[ni] && d0 >= depth[ni] - 0.004f)
                        {
                            if (!(g0 < 0 && partGroup[ni] < 0))
                            {
                                if (partMaxAlpha > interiorEdge) interiorEdge = partMaxAlpha;
                            }
                        }
                    }
                }

                if (isSkin) interiorEdge *= 0.86f;
                V pxCol = UnpackRgb(src[i]);
                float pxLum = 0.2126f * pxCol.X + 0.7152f * pxCol.Y + 0.0722f * pxCol.Z;

                // Albedo-adaptive hair-on-hair interior strand outlines: keep dark & orchid-lavender hair (Nyx)
                // crisp violet-black while softening bright silver-white/ice-blue hair (Lyra, lum > 0.65)
                // into cool silver-slate (zero black barcode striping!).
                bool hairInteriorOnly = isHair && silEdge < 0.5f;
                float lightHairMix = hairInteriorOnly ? SmoothStep(0.56f, 0.78f, pxLum) : 0f;
                if (hairInteriorOnly && lightHairMix > 0.01f)
                    interiorEdge *= float.Lerp(1.0f, 0.52f, lightHairMix);

                float alpha = MathF.Max(silEdge * silMaxAlpha, interiorEdge);
                if (alpha <= 0.01f) continue;

                V targetInk;
                if (isSkin)
                {
                    float tanInkMix = 1f - SmoothStep(0.42f, 0.74f, pxLum);
                    V skinInk = V.Lerp(fairSkinInk, bronzeSkinInk, tanInkMix);
                    targetInk = V.Lerp(skinInk, pxCol * 0.30f, silEdge > 0.5f ? 0.14f : 0.22f);
                }
                else if (hairInteriorOnly && lightHairMix > 0.01f)
                {
                    V darkHairInk = V.Lerp(clothInkBase, pxCol * 0.22f, 0.22f);
                    V lightHairInk = V.Lerp(silverHairInk, pxCol * 0.46f, 0.42f);
                    targetInk = V.Lerp(darkHairInk, lightHairInk, lightHairMix);
                }
                else
                {
                    targetInk = V.Lerp(clothInkBase, pxCol * 0.20f, silEdge > 0.5f ? 0.10f : 0.20f);
                }
                if (outlineMask[i] == 2) { targetInk = V.Lerp(pxCol * .40f, clothInkBase, .18f); alpha *= .88f; }
                rgb[i] = PackRgb(V.Lerp(pxCol, targetInk, alpha));
            }
        }

        if (h >= 256)
            Parallel.For(1, h - 1, ProcessRow);
        else
            for (int y = 1; y < h - 1; y++) ProcessRow(y);
    }

    static V SafeNormalize(V v, V fallback) => v.LengthSquared() > 1e-10f ? V.Normalize(v) : fallback;
}
