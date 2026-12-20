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

    public static LightRig GetLight(LightPreset preset) => preset switch
    {
        LightPreset.Front => new(
            new(-0.14f, 0.28f, 0.95f), new(1.04f, 1.02f, 1.00f),
            new(0.55f, 0.40f, -0.73f), new(1.00f, 0.99f, 1.02f), 0.78f,
            new(0.97f, 0.95f, 0.96f), 0.85f),
        LightPreset.Rim => new(
            new(-0.45f, 0.45f, 0.77f), new(0.98f, 0.97f, 1.00f),
            new(0.70f, 0.42f, -0.58f), new(0.84f, 0.96f, 1.16f), 1.48f,
            new(0.88f, 0.89f, 0.96f), 0.72f),
        LightPreset.Dramatic => new(
            new(-0.56f, 0.52f, 0.65f), new(1.06f, 1.03f, 1.00f),
            new(0.72f, 0.38f, -0.58f), new(0.76f, 0.94f, 1.15f), 1.38f,
            new(0.86f, 0.85f, 0.94f), 0.70f),
        LightPreset.Soft => new(
            new(-0.26f, 0.50f, 0.82f), new(1.05f, 1.04f, 1.02f),
            new(0.52f, 0.45f, -0.72f), new(1.02f, 1.00f, 1.05f), 0.72f,
            new(1.00f, 0.99f, 1.02f), 0.87f),
        _ => new( // Studio
            new(-0.38f, 0.58f, 0.72f), new(1.03f, 1.01f, 0.99f),
            new(0.65f, 0.35f, -0.67f), new(0.90f, 0.96f, 1.08f), 1.05f,
            new(0.94f, 0.93f, 0.97f), 0.79f)
    };

    public static MaterialStyle ResolveStyle(Surface part)
    {
        if (part.Style != null) return part.Style;
        var style = MaterialStyle.DefaultFor(part.Name);
        string n = part.Name.ToLowerInvariant();
        // Fine-tune legacy embedded starter sub-surfaces without mutating Contracts.cs.
        if (n.Contains("mouth"))
        {
            style.Outline = false;
            style.ShadowShift = 0.15f;
        }
        else if (n.Contains("hair_under"))
        {
            style.HairRing = 0.18f;
            style.Rim = 0.32f;
        }
        else if (n.Contains("hair_shine"))
        {
            style.HairRing = 0.25f;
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

    // Bilinear ARGB texture sampler for any textured surface.
    // Wraps UVs outside [0, 1] unless LinearClamp is set, and interpolates all 4 channels (A, R, G, B).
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

    // Computes per-pixel shaded RGB + optional emissive contribution for Anime and Soft looks.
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

        if (!mat.ReceiveShadow)
        {
            // Self-lit anime eyes, irises, brows, lashes, halos.
            float lift = 0.96f + 0.06f * Math.Max(0f, ndotl);
            color = albedo * lift;
            if (mat.Specular > 0.01f)
            {
                V half = V.Normalize(light.KeyDir + viewDir);
                float sp = MathF.Pow(Math.Max(0f, V.Dot(n, half)), mat.SpecPow);
                color += light.KeyColor * (sp * mat.Specular * 0.45f);
            }
        }
        else if (look == RenderLook.Anime)
        {
            // HoYoverse / ZZZ crisp 2-step cel ramp with warm/cool colored shadows.
            float t = ndotl + mat.ShadowShift;
            float cel = mat.IsSkin ? SmoothStep(-0.04f, 0.075f, t) : SmoothStep(-0.025f, 0.045f, t);

            V shadowTint = mat.HasExplicitShadowTint
                ? mat.ShadowTint
                : AutoShadowTint(albedo, mat.IsSkin);

            // Scale shadow tint cleanly with the light rig's shadow contrast.
            float depthScale = Math.Clamp(light.ShadowDepth / 0.78f, 0.78f, 1.12f);
            V effShadowTint = new(
                Math.Clamp(shadowTint.X * depthScale, 0.30f, 0.98f),
                Math.Clamp(shadowTint.Y * depthScale, 0.28f, 0.98f),
                Math.Clamp(shadowTint.Z * depthScale, 0.34f, 0.99f));

            V shadowCol = albedo * effShadowTint * light.Ambient;
            // Subtle cool-indigo shadow bounce prevents dark outfits from crushing to pure black.
            shadowCol += new V(0.015f, 0.014f, 0.026f) * (1f - cel);

            float litLift = 1.0f + 0.055f * Math.Max(0f, ndotl);
            V litCol = albedo * light.KeyColor * litLift;
            color = V.Lerp(shadowCol, litCol, cel);

            // Glossy Blinn-Phong / stylized GGX specular & metallic sheen.
            if (mat.Specular > 0.005f || mat.Metallic > 0.005f)
            {
                V half = V.Normalize(light.KeyDir + viewDir);
                float ndoth = Math.Max(0f, V.Dot(n, half));
                float rawSpec = MathF.Pow(ndoth, mat.SpecPow);
                // Crisp anime gloss band + soft tail.
                float stylized = 0.52f * SmoothStep(0.26f, 0.44f, rawSpec) + 0.48f * rawSpec;
                float specAmt = stylized * mat.Specular * (0.42f + 0.58f * cel);
                V specCol = V.Lerp(light.KeyColor, albedo * 1.45f + new V(0.12f), mat.Metallic);
                color += specCol * specAmt;

                if (mat.Metallic > 0.05f)
                {
                    // Fake studio softbox environment sheen for brass/gold/silver hardware.
                    V refl = 2f * ndotv * n - viewDir;
                    float skyBand = SmoothStep(0.28f, 0.72f, refl.Y) * 0.48f + SmoothStep(-0.6f, -0.1f, refl.Y) * 0.14f;
                    float metalRim = MathF.Pow(1f - ndotv, 2.0f) * 0.28f;
                    color = V.Lerp(color, albedo * (0.45f + skyBand + metalRim) * light.KeyColor + specCol * (specAmt * 1.15f), mat.Metallic * 0.65f);
                }
            }

            // Jagged anime hair angel-ring highlight band.
            if (mat.HairRing > 0.01f)
            {
                color += HairRingHighlight(albedo, n, ndotv, cel, uv, mat, true);
            }

            // Directional Fresnel rim light strongly picking up silhouette edges.
            if (mat.Rim > 0.005f)
            {
                float fresnel = MathF.Pow(1f - ndotv, 2.9f);
                float dirGate = Math.Clamp(V.Dot(n, light.RimDir) * 0.62f + 0.56f, 0.18f, 1.0f);
                float rimBand = SmoothStep(0.18f, 0.46f, fresnel * dirGate);
                // Slightly reduce rim blowout on already near-white surfaces so dark silhouettes pop cleanly.
                float lum = 0.2126f * albedo.X + 0.7152f * albedo.Y + 0.0722f * albedo.Z;
                float whiteGuard = 1f - 0.35f * SmoothStep(0.72f, 0.98f, lum);
                float rimAmt = rimBand * mat.Rim * light.RimStrength * 0.52f * whiteGuard;
                color += mat.RimColor * light.RimColor * rimAmt;
            }
        }
        else // RenderLook.Soft (Blue Archive / Asuna Sketchfab luminous soft anime look)
        {
            float halfLambert = ndotl * 0.5f + 0.5f;
            float softRamp = SmoothStep(0.12f, 0.84f, halfLambert + mat.ShadowShift * 0.5f);

            V shadowTint = mat.HasExplicitShadowTint
                ? mat.ShadowTint
                : AutoShadowTint(albedo, mat.IsSkin);

            // Soft luminous pastel shadows (lifted & warmer than Anime cel mode).
            V softShadowTint = V.Lerp(shadowTint, new V(0.95f, 0.92f, 0.96f), 0.38f);
            V shadowCol = albedo * softShadowTint * light.Ambient;
            V litCol = albedo * light.KeyColor * (1.03f + 0.04f * Math.Max(0f, ndotl));
            color = V.Lerp(shadowCol, litCol, softRamp);

            if (mat.Specular > 0.005f || mat.Metallic > 0.005f)
            {
                V half = V.Normalize(light.KeyDir + viewDir);
                float ndoth = Math.Max(0f, V.Dot(n, half));
                float rawSpec = MathF.Pow(ndoth, mat.SpecPow * 0.75f);
                float specAmt = rawSpec * mat.Specular * (0.45f + 0.55f * softRamp) * 0.85f;
                V specCol = V.Lerp(light.KeyColor, albedo * 1.35f + new V(0.10f), mat.Metallic);
                color += specCol * specAmt;
            }

            if (mat.HairRing > 0.01f)
            {
                color += HairRingHighlight(albedo, n, ndotv, softRamp, uv, mat, false);
            }

            if (mat.Rim > 0.005f)
            {
                float fresnel = MathF.Pow(1f - ndotv, 3.2f);
                float dirGate = Math.Clamp(V.Dot(n, light.RimDir) * 0.5f + 0.6f, 0.25f, 1.0f);
                float rimAmt = fresnel * dirGate * mat.Rim * light.RimStrength * 0.36f;
                color += mat.RimColor * light.RimColor * rimAmt;
            }
        }

        // Emissive self-illumination & bloom source extraction.
        if (mat.Emissive > 0.001f)
        {
            V em = albedo * mat.Emissive;
            color += em * 0.82f;
            emissiveOut = em;
        }
        else
        {
            emissiveOut = default;
        }

        return PackRgb(color);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static V AutoShadowTint(V albedo, bool isSkin)
    {
        if (isSkin || (albedo.X > albedo.Y && albedo.Y >= albedo.Z * 0.88f && albedo.X > 0.58f && (albedo.X - albedo.Z) < 0.45f))
            return new(0.875f, 0.655f, 0.675f); // Warm peach-rose anime skin shadow (never muddy grey!)
        return new(0.67f, 0.65f, 0.79f); // Crisp cool-violet/slate anime shadow for cloth & hair
    }

    // Jagged anime angel-ring highlight band using view-space normal elevation + angular zig-zag wave.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static V HairRingHighlight(V albedo, V n, float ndotv, float litFactor, Vector2 uv, in PreparedMaterial mat, bool crisp)
    {
        float az = MathF.Atan2(n.X, MathF.Abs(n.Z) + 0.08f);
        float phase = az * 7.5f + uv.X * 16.0f;
        float zig1 = TriangleWave(phase);
        float zig2 = TriangleWave(phase * 2.15f + 1.1f);
        float bandPos = n.Y + zig1 * 0.072f + zig2 * 0.032f;

        float viewWeight = Math.Clamp(ndotv * 1.45f, 0.20f, 1.0f) * (0.38f + 0.62f * litFactor);
        float d1 = MathF.Abs(bandPos - 0.35f);
        float ring1 = crisp
            ? (1f - SmoothStep(0.030f, 0.068f, d1))
            : (1f - SmoothStep(0.022f, 0.095f, d1)) * 0.76f;

        // Adapt highlight boost to base hair luminance so pale pastel hair stays silky while dark hair pops crisply.
        float lum = 0.2126f * albedo.X + 0.7152f * albedo.Y + 0.0722f * albedo.Z;
        float lumScale = 1f - 0.42f * SmoothStep(0.45f, 0.90f, lum);
        V tint1 = V.Lerp(albedo * 1.22f + new V(0.24f), mat.HairRingColor, 0.68f);
        V result = tint1 * (ring1 * mat.HairRing * viewWeight * 0.50f * lumScale);

        if (mat.HasSecondaryRing)
        {
            float d2 = MathF.Abs(bandPos - 0.23f);
            float ring2 = crisp
                ? (1f - SmoothStep(0.018f, 0.048f, d2))
                : (1f - SmoothStep(0.014f, 0.068f, d2)) * 0.70f;
            result += mat.HairRingSecondary * (ring2 * mat.HairRing * viewWeight * 0.42f * lumScale);
        }
        return result;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static float TriangleWave(float x)
    {
        float t = x * (1f / MathF.PI);
        float m = t - MathF.Floor(t * 0.5f) * 2f; // [0, 2)
        return MathF.Abs(m - 1f) * 2f - 1f;       // [-1, 1]
    }

    // Post-raster G-buffer silhouette & interior crease ink outlines.
    public static void ApplyOutlines(
        int[] rgb,
        int[] hit,
        float[] depth,
        V[] normals,
        byte[] outlineMask,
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

        V baseInk = UnpackRgb(settings.OutlineColor);
        float silMaxAlpha = softLook ? 0.62f : 0.94f;
        float depthMaxAlpha = softLook ? 0.38f : 0.76f;
        float creaseMaxAlpha = softLook ? 0.24f : 0.52f;
        float partMaxAlpha = softLook ? 0.30f : 0.62f;

        // Snapshot source colors so multi-pixel outline taps don't feedback into themselves.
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

                float silEdge = 0f;
                // Check outer silhouette against background within radius.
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

                        // 1. Depth discontinuity (draw on nearer occluding surface only for 1px crispness).
                        float dz = d0 - depth[ni];
                        if (dz > 0.032f)
                        {
                            float s = SmoothStep(0.032f, 0.085f, dz) * depthMaxAlpha;
                            if (s > interiorEdge) interiorEdge = s;
                        }

                        // 2. Normal crease discontinuity (folds, pleats, jaw/collar edges).
                        if (d0 >= depth[ni] - 0.008f)
                        {
                            float dot = V.Dot(n0, normals[ni]);
                            if (dot < 0.34f)
                            {
                                float s = SmoothStep(0.34f, -0.15f, dot) * creaseMaxAlpha;
                                if (s > interiorEdge) interiorEdge = s;
                            }
                        }

                        // 3. Part / surface seam (clothing over skin, choker over neck, skirt over thigh).
                        if (g0 != partGroup[ni] && d0 >= depth[ni] - 0.004f)
                        {
                            // Skip skin_face <-> skin_body seam (both marked group -2).
                            if (!(g0 < 0 && partGroup[ni] < 0))
                            {
                                if (partMaxAlpha > interiorEdge) interiorEdge = partMaxAlpha;
                            }
                        }
                    }
                }

                float alpha = MathF.Max(silEdge * silMaxAlpha, interiorEdge);
                if (alpha <= 0.01f) continue;

                // Harmonized anime ink: tint slightly with darkened underlying surface color.
                V pxCol = UnpackRgb(src[i]);
                float surfaceMix = silEdge > 0.5f ? 0.16f : 0.32f;
                V ink = V.Lerp(baseInk, pxCol * 0.28f, surfaceMix);
                rgb[i] = PackRgb(V.Lerp(pxCol, ink, alpha));
            }
        }

        if (h >= 256)
            Parallel.For(1, h - 1, ProcessRow);
        else
            for (int y = 1; y < h - 1; y++) ProcessRow(y);
    }
}
