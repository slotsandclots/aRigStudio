using System.Runtime.CompilerServices;

namespace Studio;

// Pure-C# NPR anime & soft-diffuse shading, light presets, bilinear texture sampling,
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

        public LightRig(V keyDir, V keyColor, V rimDir, V rimColor, float rimStrength, V ambient, float shadowDepth)
        {
            KeyDir = V.Normalize(keyDir);
            KeyColor = keyColor;
            RimDir = V.Normalize(rimDir);
            RimColor = rimColor;
            RimStrength = rimStrength;
            Ambient = ambient;
            ShadowDepth = shadowDepth;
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
        public readonly int RenderLayer;
        public readonly float OverHairAlpha;
        public readonly bool Outline;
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
            RenderLayer = style.RenderLayer;
            OverHairAlpha = Math.Clamp(style.OverHairAlpha, 0f, 1f);
            Outline = style.Outline;
            ReceiveShadow = style.ReceiveShadow;
            string low = name.ToLowerInvariant();
            IsSkin = low.Contains("skin") || low.Contains("face") || low.Contains("body");
        }
    }

    // Balanced studio light rigs: keep lit diffuse below clipping so white silk & porcelain skin
    // preserve subtle nose/cheek/finger-crease shading while dark materials pop crisply.
    public static LightRig GetLight(LightPreset preset) => preset switch
    {
        LightPreset.Front => new(
            new(-0.16f, 0.30f, 0.94f), new(0.99f, 0.98f, 0.97f),
            new(0.55f, 0.40f, -0.73f), new(0.98f, 0.97f, 1.00f), 0.72f,
            new(0.95f, 0.93f, 0.95f), 0.83f),
        LightPreset.Rim => new(
            new(-0.46f, 0.46f, 0.76f), new(0.96f, 0.95f, 0.98f),
            new(0.70f, 0.42f, -0.58f), new(0.84f, 0.96f, 1.14f), 1.42f,
            new(0.87f, 0.88f, 0.95f), 0.70f),
        LightPreset.Dramatic => new(
            new(-0.56f, 0.52f, 0.65f), new(1.00f, 0.98f, 0.96f),
            new(0.72f, 0.38f, -0.58f), new(0.76f, 0.94f, 1.12f), 1.32f,
            new(0.85f, 0.84f, 0.93f), 0.69f),
        LightPreset.Soft => new(
            new(-0.32f, 0.50f, 0.80f), new(0.98f, 0.97f, 0.96f),
            new(0.54f, 0.44f, -0.71f), new(0.98f, 0.97f, 1.02f), 0.66f,
            new(0.94f, 0.92f, 0.96f), 0.80f),
        _ => new( // Studio
            new(-0.40f, 0.56f, 0.72f), new(0.99f, 0.98f, 0.97f),
            new(0.65f, 0.35f, -0.67f), new(0.90f, 0.96f, 1.06f), 1.00f,
            new(0.92f, 0.91f, 0.96f), 0.76f)
    };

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
            style.Rim = 0.50f;
        }
        return style;
    }

    public static PreparedMaterial Prepare(Surface part) => new(ResolveStyle(part), part.Name);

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

    // Filmic soft-shoulder roll-off for non-emissive surfaces: preserves linear richness below 0.82
    // and smoothly compresses high values into [0.82, 0.968] so porcelain skin & white silk gloves
    // never blow out to flat #FFFFFF while keeping bright luminous anime color.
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
        out V emissiveOut)
    {
        float ndotl = V.Dot(n, light.KeyDir);
        float ndotv = Math.Clamp(V.Dot(n, viewDir), 0f, 1f);
        V color;
        V specBloom = default;

        if (!mat.ReceiveShadow)
        {
            float lift = 0.94f + 0.05f * Math.Max(0f, ndotl);
            color = albedo * lift;
            if (mat.Specular > 0.01f)
            {
                V half = V.Normalize(light.KeyDir + viewDir);
                float sp = MathF.Pow(Math.Max(0f, V.Dot(n, half)), mat.SpecPow);
                color += light.KeyColor * (sp * mat.Specular * 0.42f);
            }
        }
        else if (look == RenderLook.Anime)
        {
            // HoYoverse / ZZZ crisp 2-step cel ramp with warm peach-rose skin shadows & cool cloth shadows.
            float shift = mat.IsSkin ? mat.ShadowShift * 0.45f : mat.ShadowShift;
            float t = ndotl + shift;
            float cel = mat.IsSkin ? SmoothStep(-0.02f, 0.085f, t) : SmoothStep(-0.025f, 0.045f, t);

            V shadowTint = mat.HasExplicitShadowTint
                ? mat.ShadowTint
                : AutoShadowTint(albedo, mat.IsSkin);

            // Deepen warm skin shadow slightly so nose bridge, under-chin, neck & knees sculpt crisply.
            if (mat.IsSkin)
                shadowTint = new(shadowTint.X * 0.95f, shadowTint.Y * 0.90f, shadowTint.Z * 0.92f);

            float depthScale = Math.Clamp(light.ShadowDepth / 0.76f, 0.80f, 1.10f);
            V effShadowTint = new(
                Math.Clamp(shadowTint.X * depthScale, 0.30f, 0.95f),
                Math.Clamp(shadowTint.Y * depthScale, 0.28f, 0.93f),
                Math.Clamp(shadowTint.Z * depthScale, 0.34f, 0.96f));

            V shadowCol = albedo * effShadowTint * light.Ambient;
            shadowCol += new V(0.014f, 0.013f, 0.024f) * (1f - cel);

            // Gentle directional modeling across the lit zone so cheeks, nose & white fabrics never flatten.
            float litGrad = 0.94f + 0.075f * Math.Clamp(ndotl, 0f, 1f);
            V litCol = albedo * light.KeyColor * litGrad;
            color = V.Lerp(shadowCol, litCol, cel);

            // Glossy Blinn-Phong / stylized GGX specular & metallic sheen.
            if (mat.Specular > 0.005f || mat.Metallic > 0.005f)
            {
                V half = V.Normalize(light.KeyDir + viewDir);
                float ndoth = Math.Max(0f, V.Dot(n, half));
                float rawSpec = MathF.Pow(ndoth, mat.SpecPow);
                float stylized = 0.52f * SmoothStep(0.26f, 0.44f, rawSpec) + 0.48f * rawSpec;
                float specAmt = stylized * mat.Specular * (0.40f + 0.60f * cel);
                V specCol = V.Lerp(light.KeyColor, albedo * 1.45f + new V(0.12f), mat.Metallic);
                color += specCol * specAmt;

                // Only crisp intense specular peaks feed a subtle glint into bloom.
                if (rawSpec > 0.82f && mat.Specular > 0.55f)
                    specBloom = specCol * ((rawSpec - 0.82f) * mat.Specular * 1.4f);

                if (mat.Metallic > 0.05f)
                {
                    V refl = 2f * ndotv * n - viewDir;
                    float skyBand = SmoothStep(0.28f, 0.72f, refl.Y) * 0.48f + SmoothStep(-0.6f, -0.1f, refl.Y) * 0.14f;
                    float metalRim = MathF.Pow(1f - ndotv, 2.0f) * 0.28f;
                    color = V.Lerp(color, albedo * (0.45f + skyBand + metalRim) * light.KeyColor + specCol * (specAmt * 1.15f), mat.Metallic * 0.65f);
                }
            }

            // Single crisp jagged anime hair angel-ring highlight band.
            if (mat.HairRing > 0.01f)
            {
                color += HairRingHighlight(albedo, n, ndotv, cel, mat, true);
            }

            // Directional Fresnel rim light strongly picking up silhouette edges.
            if (mat.Rim > 0.005f)
            {
                float fresnel = MathF.Pow(1f - ndotv, 2.9f);
                float dirGate = Math.Clamp(V.Dot(n, light.RimDir) * 0.62f + 0.56f, 0.18f, 1.0f);
                float rimBand = SmoothStep(0.20f, 0.48f, fresnel * dirGate);
                float lum = 0.2126f * albedo.X + 0.7152f * albedo.Y + 0.0722f * albedo.Z;
                float whiteGuard = 1f - 0.58f * SmoothStep(0.65f, 0.96f, lum);
                float rimAmt = rimBand * mat.Rim * light.RimStrength * 0.48f * whiteGuard;
                color += mat.RimColor * light.RimColor * rimAmt;
            }
        }
        else // RenderLook.Soft (Blue Archive / Asuna Sketchfab luminous soft anime look)
        {
            // Keep warm rose-peach shadow sculpting clearly legible on nose, chin, clavicle & white silk gloves!
            float halfLambert = ndotl * 0.5f + 0.5f;
            float softRamp = SmoothStep(0.24f, 0.78f, halfLambert + mat.ShadowShift * 0.32f);

            V shadowTint = mat.HasExplicitShadowTint
                ? mat.ShadowTint
                : AutoShadowTint(albedo, mat.IsSkin);

            // Preserve rich pastel shadow tint (warm rose on skin, delicate cool-lavender on white silk gloves).
            V softShadowTint = mat.IsSkin
                ? V.Lerp(shadowTint, new V(0.89f, 0.72f, 0.74f), 0.15f)
                : V.Lerp(shadowTint, new V(0.86f, 0.85f, 0.94f), 0.18f);

            V shadowCol = albedo * softShadowTint * light.Ambient;
            float litGrad = 0.92f + 0.08f * Math.Clamp(ndotl, 0f, 1f);
            V litCol = albedo * light.KeyColor * litGrad;
            color = V.Lerp(shadowCol, litCol, softRamp);

            if (mat.Specular > 0.005f || mat.Metallic > 0.005f)
            {
                V half = V.Normalize(light.KeyDir + viewDir);
                float ndoth = Math.Max(0f, V.Dot(n, half));
                float rawSpec = MathF.Pow(ndoth, mat.SpecPow * 0.78f);
                float specAmt = rawSpec * mat.Specular * (0.42f + 0.58f * softRamp) * 0.82f;
                V specCol = V.Lerp(light.KeyColor, albedo * 1.35f + new V(0.10f), mat.Metallic);
                color += specCol * specAmt;

                if (rawSpec > 0.84f && mat.Specular > 0.55f)
                    specBloom = specCol * ((rawSpec - 0.84f) * mat.Specular * 1.2f);
            }

            if (mat.HairRing > 0.01f)
            {
                color += HairRingHighlight(albedo, n, ndotv, softRamp, mat, false);
            }

            if (mat.Rim > 0.005f)
            {
                float fresnel = MathF.Pow(1f - ndotv, 3.2f);
                float dirGate = Math.Clamp(V.Dot(n, light.RimDir) * 0.5f + 0.6f, 0.25f, 1.0f);
                float lum = 0.2126f * albedo.X + 0.7152f * albedo.Y + 0.0722f * albedo.Z;
                float whiteGuard = 1f - 0.65f * SmoothStep(0.62f, 0.95f, lum);
                float rimAmt = fresnel * dirGate * mat.Rim * light.RimStrength * 0.30f * whiteGuard;
                color += mat.RimColor * light.RimColor * rimAmt;
            }
        }

        // Apply smooth filmic soft-shoulder to non-emissive surfaces so white gloves & porcelain faces never clip.
        if (mat.Emissive > 0.2f)
        {
            V em = albedo * mat.Emissive;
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

        return PackRgb(color);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static V AutoShadowTint(V albedo, bool isSkin)
    {
        if (isSkin || (albedo.X > albedo.Y && albedo.Y >= albedo.Z * 0.88f && albedo.X > 0.58f && (albedo.X - albedo.Z) < 0.45f))
            return new(0.86f, 0.63f, 0.66f); // Warm peach-rose anime skin shadow
        return new(0.68f, 0.67f, 0.81f); // Clean cool-lavender/slate anime shadow for cloth & silk
    }

    // Single crisp jagged anime angel-ring crown highlight band (eliminates concentric zebra striping).
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static V HairRingHighlight(V albedo, V n, float ndotv, float litFactor, in PreparedMaterial mat, bool crisp)
    {
        // Restrict cleanly to the upper-mid front crown envelope so it never repeats on poles or lower bangs.
        if (n.Z < 0.06f || n.Y < 0.04f || n.Y > 0.72f) return default;
        float envelope = SmoothStep(0.06f, 0.28f, n.Z) * SmoothStep(0.04f, 0.16f, n.Y) * (1f - SmoothStep(0.54f, 0.72f, n.Y));

        // Coherent view-space azimuth across adjacent ribbon locks (no disconnected per-lock UV seams).
        float az = MathF.Atan2(n.X, MathF.Max(0.12f, n.Z));
        float phase = az * 8.5f;
        float zig1 = SawTriangleWave(phase);
        float zig2 = SawTriangleWave(phase * 2.0f + 0.9f);
        float bandPos = n.Y + zig1 * 0.050f + zig2 * 0.018f;

        float viewWeight = envelope * Math.Clamp(ndotv * 1.45f, 0.28f, 1.0f) * (0.45f + 0.55f * litFactor);
        float d1 = MathF.Abs(bandPos - 0.36f);
        float ring1 = crisp
            ? (1f - SmoothStep(0.020f, 0.048f, d1))
            : (1f - SmoothStep(0.016f, 0.068f, d1)) * 0.78f;

        float lum = 0.2126f * albedo.X + 0.7152f * albedo.Y + 0.0722f * albedo.Z;
        float lumScale = 1f - 0.56f * SmoothStep(0.38f, 0.86f, lum);
        V tint1 = V.Lerp(albedo * 1.28f + new V(0.28f), mat.HairRingColor, 0.78f);
        V result = tint1 * (ring1 * mat.HairRing * viewWeight * 0.68f * lumScale);

        // Optional secondary tint hugs the lower fringe of the SAME single band (subtle chromatic accent).
        if (mat.HasSecondaryRing)
        {
            float d2 = MathF.Abs(bandPos - 0.312f);
            float fringe = (1f - SmoothStep(0.010f, 0.028f, d2)) * (1f - ring1 * 0.60f);
            result += mat.HairRingSecondary * (fringe * mat.HairRing * viewWeight * 0.46f * lumScale);
        }
        return result;
    }

    // Asymmetric jagged anime sawtooth-triangle wave in [-1, 1].
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static float SawTriangleWave(float x)
    {
        float t = x * (1f / MathF.PI);
        float m = t - MathF.Floor(t * 0.5f) * 2f; // [0, 2)
        float tri = m < 0.75f ? (m / 0.75f) : (2f - m) / 1.25f;
        return tri * 2f - 1f;
    }

    // Post-raster G-buffer silhouette & interior crease ink outlines with skin-warm vs cloth-charcoal ink.
    public static void ApplyOutlines(
        int[] rgb,
        int[] hit,
        float[] depth,
        V[] normals,
        byte[] outlineMask,
        byte[] skinMask,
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
        V skinInkBase = V.Lerp(UnpackRgb(0x4A2B2C), clothInkBase, 0.22f);

        float silMaxAlpha = softLook ? 0.68f : 0.96f;
        float depthMaxAlpha = softLook ? 0.44f : 0.84f;
        float creaseMaxAlpha = softLook ? 0.16f : 0.60f;
        float partMaxAlpha = softLook ? 0.38f : 0.74f;

        float depthEdgeMin = softLook ? 0.024f : 0.015f;
        float depthEdgeMax = softLook ? 0.070f : 0.052f;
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
                    int[] offsets = [
                        (x + step < w) ? i + step : i,
                        (x - step >= 0) ? i - step : i,
                        (y + step < h) ? i + step * w : i,
                        (y - step >= 0) ? i - step * w : i
                    ];

                    foreach (int ni in offsets)
                    {
                        if (ni == i) continue;
                        int nk = hit[ni];
                        if (nk == 0 || outlineMask[ni] == 0) continue;

                        // 1. Depth discontinuity (jawline over neck, fingers, hair locks over cheeks, thighs).
                        float dz = d0 - depth[ni];
                        if (dz > depthEdgeMin)
                        {
                            float s = SmoothStep(depthEdgeMin, depthEdgeMax, dz) * depthMaxAlpha;
                            if (s > interiorEdge) interiorEdge = s;
                        }

                        // 2. Normal crease discontinuity (collarbone, skirt pleats, corset ribs, glove folds).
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

                        // 3. Part/material seam (bodysuit/corset/skirt/choker/cuff over skin).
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
                float alpha = MathF.Max(silEdge * silMaxAlpha, interiorEdge);
                if (alpha <= 0.01f) continue;

                V pxCol = UnpackRgb(src[i]);
                V targetInk = isSkin
                    ? V.Lerp(skinInkBase, pxCol * 0.34f, silEdge > 0.5f ? 0.14f : 0.22f)
                    : V.Lerp(clothInkBase, pxCol * 0.22f, silEdge > 0.5f ? 0.10f : 0.22f);
                rgb[i] = PackRgb(V.Lerp(pxCol, targetInk, alpha));
            }
        }

        if (h >= 256)
            Parallel.For(1, h - 1, ProcessRow);
        else
            for (int y = 1; y < h - 1; y++) ProcessRow(y);
    }
}
