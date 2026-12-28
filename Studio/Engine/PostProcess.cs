using System.Runtime.CompilerServices;

namespace Studio;

// Pure-C# post-processing pipeline: 2x SSAA, SSAO, creamy background bokeh orbs, Vogel-spiral DoF,
// strict emissive bloom + warm analog halation, graphic cel halftone, ACES/AgX filmic tone mapping
// + exposure, filmic color grades, edge chromatic aberration, optical vignette, and organic film grain.
public static class PostProcess
{
    const int DofTapCount = 24;
    static readonly (float Cos, float Sin)[] SsaoRotLut = BuildRotLut(16, 0.392699f);
    static readonly (float Cos, float Sin)[] DofRotLut64 = BuildRotLut(64, MathF.Tau / 64f);
    static readonly (float X, float Y)[] VogelDisk24 = BuildVogelDisk(DofTapCount);

    static (float Cos, float Sin)[] BuildRotLut(int count, float stepRad)
    {
        var lut = new (float, float)[count];
        for (int i = 0; i < count; i++)
        {
            float ang = i * stepRad;
            lut[i] = (MathF.Cos(ang), MathF.Sin(ang));
        }
        return lut;
    }

    static (float X, float Y)[] BuildVogelDisk(int count)
    {
        const float GoldenAngle = 2.39996323f; // pi * (3 - sqrt(5))
        var pts = new (float, float)[count];
        for (int i = 0; i < count; i++)
        {
            float r = MathF.Sqrt((i + 0.5f) / count);
            float theta = i * GoldenAngle;
            pts[i] = (r * MathF.Cos(theta), r * MathF.Sin(theta));
        }
        return pts;
    }

    public static void Downsample2x(
        int[] srcRgb, float[] srcDepth, int[] srcHit,
        int srcW, int srcH,
        int[] dstRgb, float[] dstDepth, int[] dstHit,
        int dstW, int dstH)
    {
        void Row(int y)
        {
            int sy0 = y * 2 * srcW;
            int sy1 = sy0 + srcW;
            int dy = y * dstW;
            for (int x = 0; x < dstW; x++)
            {
                int sx = x * 2;
                int c00 = srcRgb[sy0 + sx];
                int c10 = srcRgb[sy0 + sx + 1];
                int c01 = srcRgb[sy1 + sx];
                int c11 = srcRgb[sy1 + sx + 1];

                int r = (((c00 >> 16) & 255) + ((c10 >> 16) & 255) + ((c01 >> 16) & 255) + ((c11 >> 16) & 255) + 2) >> 2;
                int g = (((c00 >> 8) & 255) + ((c10 >> 8) & 255) + ((c01 >> 8) & 255) + ((c11 >> 8) & 255) + 2) >> 2;
                int b = ((c00 & 255) + (c10 & 255) + (c01 & 255) + (c11 & 255) + 2) >> 2;
                dstRgb[dy + x] = (r << 16) | (g << 8) | b;

                int bestIdx = sy0 + sx;
                float bestZ = srcDepth[bestIdx];
                int i1 = sy0 + sx + 1;
                if (srcDepth[i1] > bestZ) { bestZ = srcDepth[i1]; bestIdx = i1; }
                int i2 = sy1 + sx;
                if (srcDepth[i2] > bestZ) { bestZ = srcDepth[i2]; bestIdx = i2; }
                int i3 = sy1 + sx + 1;
                if (srcDepth[i3] > bestZ) { bestZ = srcDepth[i3]; bestIdx = i3; }
                dstDepth[dy + x] = bestZ;
                dstHit[dy + x] = srcHit[bestIdx];
            }
        }

        if (dstH >= 200)
            Parallel.For(0, dstH, Row);
        else
            for (int y = 0; y < dstH; y++) Row(y);
    }

    // Creamy optical background bokeh light orbs masked strictly above the floor horizon line.
    public static void DrawBokehBackground(int[] rgb, int w, int h, LightPreset light, int horizonY = -1)
    {
        if (w < 8 || h < 8) return;
        float floorHorizon = horizonY > 0 ? Math.Clamp(horizonY, (int)(h * 0.45f), h - 1) : h * 0.74f;
        float fadeStart = floorHorizon - h * 0.14f;
        // Palette harmonized with the active lighting preset.
        V[] palette = light switch
        {
            LightPreset.GoldenHour => [new(1.00f, 0.82f, 0.52f), new(0.98f, 0.72f, 0.50f), new(0.96f, 0.90f, 0.74f), new(0.68f, 0.74f, 0.98f)],
            LightPreset.BlueHour => [new(0.42f, 0.68f, 1.00f), new(1.00f, 0.78f, 0.48f), new(0.56f, 0.78f, 1.00f), new(0.95f, 0.68f, 0.50f)],
            LightPreset.Dramatic or LightPreset.Rim => [new(0.38f, 0.82f, 0.96f), new(0.86f, 0.38f, 0.50f), new(0.60f, 0.70f, 0.98f), new(0.94f, 0.82f, 0.60f)],
            LightPreset.Chiaroscuro => [new(0.92f, 0.78f, 0.56f), new(0.68f, 0.60f, 0.50f), new(0.55f, 0.60f, 0.78f), new(0.84f, 0.68f, 0.50f)],
            _ => [new(0.84f, 0.82f, 1.00f), new(1.00f, 0.88f, 0.74f), new(0.68f, 0.88f, 1.00f), new(0.96f, 0.78f, 0.90f)]
        };

        // Varied depth-hashed optical bokeh discs strictly above the studio floor horizon.
        const int orbCount = 24;
        float minDim = MathF.Min(w, h);
        for (int k = 0; k < orbCount; k++)
        {
            float fx = Hash01(k * 17 + 3);
            float fy = Hash01(k * 31 + 11) * 0.66f + 0.04f;
            float depthHash = Hash01(k * 47 + 7);
            float fr = 0.018f + depthHash * depthHash * 0.082f;
            float cx = fx * w, cy = fy * floorHorizon / 0.74f;
            if (cy > floorHorizon - minDim * 0.04f) continue;
            float rad = fr * minDim;
            float intensity = (0.055f + (1f - depthHash * 0.45f) * 0.135f) * (0.70f + 0.30f * Hash01(k * 59 + 19));
            V tint = palette[k % palette.Length];

            int x0 = Math.Max(0, (int)(cx - rad * 1.25f));
            int x1 = Math.Min(w - 1, (int)(cx + rad * 1.25f));
            int y0 = Math.Max(0, (int)(cy - rad * 1.25f));
            int y1 = Math.Min((int)floorHorizon, (int)(cy + rad * 1.25f));
            float invR = 1f / MathF.Max(1f, rad);

            for (int y = y0; y <= y1; y++)
            {
                float horizonMask = 1f - AnimeShader.SmoothStep(fadeStart, floorHorizon, y);
                if (horizonMask <= 0.002f) continue;
                float dy = (y + 0.5f - cy) * invR;
                int row = y * w;
                for (int x = x0; x <= x1; x++)
                {
                    float dx = (x + 0.5f - cx) * invR;
                    float d = MathF.Sqrt(dx * dx + dy * dy);
                    if (d >= 1.22f) continue;
                    float disc = 1f - AnimeShader.SmoothStep(0.74f, 1.18f, d);
                    float ring = MathF.Exp(-((d - 0.82f) * (d - 0.82f)) / (0.14f * 0.14f)) * 0.30f;
                    float a = (disc * 0.82f + ring) * intensity * horizonMask;
                    if (a <= 0.002f) continue;
                    V bg = AnimeShader.UnpackRgb(rgb[row + x]);
                    V col = bg + tint * a * (V.One - bg * 0.35f);
                    rgb[row + x] = AnimeShader.PackRgb(col);
                }
            }
        }
    }

    // Fast 12-tap tangent-plane-biased depth SSAO: suppresses false muddiness on smooth convex cheeks
    // while crisply darkening concave anatomical crevices (cleavage valley, underbust, under-chin,
    // collarbone, bangs, skirt pleats, fingers) with skin-tone-adaptive warm occlusion.
    public static void ApplySsao(
        int[] rgb, float[] depth, int[] hit, V[]? normals, byte[]? skinMask,
        int w, int h, float strength, float scale, float unit, in AnimeShader.LightRig light)
    {
        strength = Math.Clamp(strength, 0f, 1.5f);
        if (strength <= 0.005f || w < 8 || h < 8) return;

        var rawAo = new float[w * h];
        float r0 = 2.4f * scale;
        float r1 = 5.4f * scale;
        float r2 = 11.0f * scale;
        float invUnit = unit > 1f ? 1f / unit : 0.002f;

        // 12-tap rotated multi-ring offsets (tight crevice ring + mid + broad anatomical ambient ring).
        (float x, float y, float r)[] taps = [
            (1.000f,  0.000f, r0), (0.000f,  1.000f, r0), (-1.000f,  0.000f, r0), (0.000f, -1.000f, r0),
            (0.707f,  0.707f, r1), (-0.707f, 0.707f, r1), (-0.707f, -0.707f, r1), (0.707f, -0.707f, r1),
            (0.924f,  0.383f, r2), (-0.383f, 0.924f, r2), (-0.924f, -0.383f, r2), (0.383f, -0.924f, r2)
        ];

        void ComputeRow(int y)
        {
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                int i = row + x;
                if (hit[i] == 0) continue;
                float z0 = depth[i];
                if (!float.IsFinite(z0)) continue;

                V n0 = normals != null ? normals[i] : V.UnitZ;
                bool usePlaneBias = normals != null && n0.Z > 0.18f;
                float invNz = usePlaneBias ? 1f / MathF.Max(0.24f, n0.Z) : 0f;

                // Precomputed 4x4 per-pixel angle rotation eliminates directional banding without per-pixel trig.
                var (ca, sa) = SsaoRotLut[((x & 3) << 2) | (y & 3)];

                float occ = 0f;
                for (int k = 0; k < 12; k++)
                {
                    float dx = (taps[k].x * ca - taps[k].y * sa) * taps[k].r;
                    float dy = (taps[k].x * sa + taps[k].y * ca) * taps[k].r;
                    int sx = Math.Clamp(x + (int)MathF.Round(dx), 0, w - 1);
                    int sy = Math.Clamp(y + (int)MathF.Round(dy), 0, h - 1);
                    int si = sy * w + sx;
                    if (hit[si] == 0) continue;

                    float dz = depth[si] - z0;
                    if (usePlaneBias)
                    {
                        // Subtract local tangent plane slope so smooth tilted cheeks never darken falsely,
                        // while genuine concave valleys (cleavage, underbust, under-chin) pop crisply!
                        float dzPlane = -(n0.X * (dx * invUnit) - n0.Y * (dy * invUnit)) * invNz;
                        dz -= Math.Clamp(dzPlane, -0.025f, 0.025f);
                    }
                    if (dz > 0.0032f && dz < 0.115f)
                    {
                        float rangeFade = 1f - AnimeShader.SmoothStep(0.052f, 0.115f, dz);
                        float nearWeight = AnimeShader.SmoothStep(0.0032f, 0.018f, dz);
                        float ringBoost = k < 4 ? 1.25f : 1.0f;
                        occ += nearWeight * rangeFade * ringBoost;
                    }
                }
                rawAo[i] = Math.Clamp(occ * (1f / 6.8f), 0f, 1f);
            }
        }

        if (h >= 200) Parallel.For(0, h, ComputeRow);
        else for (int y = 0; y < h; y++) ComputeRow(y);

        // Edge-preserving 3x3 bilateral smooth + skin-tone-adaptive warm crevice multiply.
        V clothAoTint = new(
            Math.Clamp(light.Ambient.X * 0.54f, 0.28f, 0.65f),
            Math.Clamp(light.Ambient.Y * 0.52f, 0.26f, 0.63f),
            Math.Clamp(light.Ambient.Z * 0.66f, 0.34f, 0.76f));
        V fairSkinAoTint = new(0.77f, 0.49f, 0.51f);
        V bronzeSkinAoTint = new(0.64f, 0.38f, 0.29f);

        void ApplyRow(int y)
        {
            int row = y * w;
            for (int x = 1; x < w - 1; x++)
            {
                int i = row + x;
                if (hit[i] == 0) continue;
                float z0 = depth[i];
                float sum = rawAo[i] * 2f;
                float wSum = 2f;
                for (int dy = -1; dy <= 1; dy++)
                {
                    int nr = (y + dy) * w;
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        int ni = nr + x + dx;
                        if (hit[ni] == 0 || MathF.Abs(depth[ni] - z0) > 0.022f) continue;
                        sum += rawAo[ni];
                        wSum += 1f;
                    }
                }
                float ao = (sum / wSum) * strength * 0.78f;
                if (ao <= 0.004f) continue;

                V c = AnimeShader.UnpackRgb(rgb[i]);
                V tint;
                if (skinMask != null && skinMask[i] != 0)
                {
                    float lum = 0.2126f * c.X + 0.7152f * c.Y + 0.0722f * c.Z;
                    float tanMix = 1f - AnimeShader.SmoothStep(0.42f, 0.76f, lum);
                    tint = V.Lerp(fairSkinAoTint, bronzeSkinAoTint, tanMix);
                }
                else
                {
                    tint = clothAoTint;
                }
                V mult = V.Lerp(V.One, tint, Math.Clamp(ao, 0f, 0.86f));
                rgb[i] = AnimeShader.PackRgb(c * mult);
            }
        }

        if (h >= 200) Parallel.For(1, h - 1, ApplyRow);
        else for (int y = 1; y < h - 1; y++) ApplyRow(y);
    }

    // Depth-of-Field blur keeping the median foreground focal plane razor-sharp while softening
    // background & out-of-focus depths via a 24-tap per-pixel rotated Vogel golden-angle bokeh spiral.
    public static void ApplyDof(int[] rgb, float[] depth, int[] hit, int w, int h, float strength)
    {
        strength = Math.Clamp(strength, 0f, 1f);
        if (strength <= 0.005f || w < 8 || h < 8) return;

        // True foreground depth median via 256-bin histogram so far outlier props never pull focus off the subject.
        float focusZ = EstimateForegroundMedianDepth(depth, hit);

        var src = new int[rgb.Length];
        Array.Copy(rgb, src, rgb.Length);
        float maxR = Math.Clamp(MathF.Min(w, h) * 0.015f * strength + 1.2f, 1.2f, 12f);
        const float bokehBoost = 2.5f;

        void Row(int y)
        {
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                int i = row + x;
                bool isBg = hit[i] == 0;
                float coc = isBg
                    ? maxR
                    : Math.Clamp((MathF.Abs(depth[i] - focusZ) - 0.14f) * 8.5f * strength * maxR, 0f, maxR * 0.65f);
                if (coc < 0.65f) continue;

                // Interleaved gradient noise per-pixel rotation quantized to 64-entry LUT.
                float f1 = 0.06711056f * x + 0.00583715f * y;
                f1 -= MathF.Floor(f1);
                float f2 = 52.9829189f * f1;
                float ign = f2 - MathF.Floor(f2);
                var (ca, sa) = DofRotLut64[Math.Clamp((int)(ign * 64f), 0, 63)];

                V c0 = AnimeShader.UnpackRgb(src[i]);
                float lum0 = 0.2126f * c0.X + 0.7152f * c0.Y + 0.0722f * c0.Z;
                float w0 = 1f + lum0 * lum0 * lum0 * bokehBoost;
                V acc = c0 * w0;
                float wSum = w0;
                float zSelf = depth[i];

                for (int k = 0; k < DofTapCount; k++)
                {
                    var tap = VogelDisk24[k];
                    float dx = (tap.X * ca - tap.Y * sa) * coc;
                    float dy = (tap.X * sa + tap.Y * ca) * coc;
                    int sx = Math.Clamp(x + (int)MathF.Round(dx), 0, w - 1);
                    int sy = Math.Clamp(y + (int)MathF.Round(dy), 0, h - 1);
                    int si = sy * w + sx;

                    // Foreground leakage guard: prevent sharp subject edges from bleeding into background
                    // and prevent background haze or closer in-focus foreground from leaking into out-of-focus planes.
                    if (isBg)
                    {
                        if (hit[si] != 0) continue;
                    }
                    else
                    {
                        if (hit[si] == 0) continue;
                        if (depth[si] > zSelf + 0.04f)
                        {
                            float sampleCoc = Math.Clamp((MathF.Abs(depth[si] - focusZ) - 0.14f) * 8.5f * strength * maxR, 0f, maxR * 0.65f);
                            if (sampleCoc < coc * 0.5f) continue;
                        }
                    }

                    V sc = AnimeShader.UnpackRgb(src[si]);
                    float luma = 0.2126f * sc.X + 0.7152f * sc.Y + 0.0722f * sc.Z;
                    float wgt = 1f + luma * luma * luma * bokehBoost;
                    acc += sc * wgt;
                    wSum += wgt;
                }

                if (wSum > 0f)
                    rgb[i] = AnimeShader.PackRgb(acc / wSum);
            }
        }

        if (h >= 200) Parallel.For(0, h, Row);
        else for (int y = 0; y < h; y++) Row(y);
    }

    static float EstimateForegroundMedianDepth(float[] depth, int[] hit)
    {
        float minZ = float.MaxValue, maxZ = float.MinValue;
        int cnt = 0;
        int stride = 4;
        for (int i = 0; i < hit.Length; i += stride)
        {
            if (hit[i] != 0 && float.IsFinite(depth[i]))
            {
                float z = depth[i];
                if (z < minZ) minZ = z;
                if (z > maxZ) maxZ = z;
                cnt++;
            }
        }
        if (cnt == 0)
        {
            stride = 1;
            for (int i = 0; i < hit.Length; i++)
            {
                if (hit[i] != 0 && float.IsFinite(depth[i]))
                {
                    float z = depth[i];
                    if (z < minZ) minZ = z;
                    if (z > maxZ) maxZ = z;
                    cnt++;
                }
            }
        }
        if (cnt == 0) return 0f;
        float span = maxZ - minZ;
        if (span < 1e-6f) return minZ;

        const int Bins = 256;
        Span<int> hist = stackalloc int[Bins];
        hist.Clear();
        float invSpan = (Bins - 1) / span;
        for (int i = 0; i < hit.Length; i += stride)
        {
            if (hit[i] != 0 && float.IsFinite(depth[i]))
            {
                int b = Math.Clamp((int)((depth[i] - minZ) * invSpan), 0, Bins - 1);
                hist[b]++;
            }
        }
        int half = (cnt + 1) >> 1;
        int cum = 0;
        for (int b = 0; b < Bins; b++)
        {
            cum += hist[b];
            if (cum >= half)
                return minZ + (b + 0.5f) * (span / Bins);
        }
        return (minZ + maxZ) * 0.5f;
    }

    // Half-resolution emissive + extreme specular-peak bloom, plus optional warm analog halation fringe.
    public static void ApplyBloom(int[] rgb, V[]? emissive, int w, int h, float strength, float halation = 0f)
    {
        strength = Math.Clamp(strength, 0f, 1.5f);
        halation = Math.Clamp(halation, 0f, 1.5f);
        if ((strength <= 0.001f && halation <= 0.001f) || w < 4 || h < 4) return;

        int bw = Math.Max(2, w / 2);
        int bh = Math.Max(2, h / 2);
        var bufA = new V[bw * bh];
        var bufB = new V[bw * bh];
        var halA = halation > 0.001f ? new V[bw * bh] : null;

        void ExtractRow(int by)
        {
            int sy0 = Math.Min(h - 1, by * 2);
            int sy1 = Math.Min(h - 1, sy0 + 1);
            int row0 = sy0 * w, row1 = sy1 * w;
            int dstRow = by * bw;
            for (int bx = 0; bx < bw; bx++)
            {
                int sx0 = Math.Min(w - 1, bx * 2);
                int sx1 = Math.Min(w - 1, sx0 + 1);
                V sum = default, hSum = default;
                for (int k = 0; k < 4; k++)
                {
                    int idx = k switch
                    {
                        0 => row0 + sx0,
                        1 => row0 + sx1,
                        2 => row1 + sx0,
                        _ => row1 + sx1
                    };
                    V contribution = default;
                    if (emissive != null)
                        contribution += emissive[idx] * 1.25f;

                    V c = AnimeShader.UnpackRgb(rgb[idx]);
                    float luma = 0.2126f * c.X + 0.7152f * c.Y + 0.0722f * c.Z;
                    if (luma > 0.982f)
                    {
                        float peak = AnimeShader.SmoothStep(0.982f, 1.0f, luma) * 0.25f;
                        contribution += c * peak;
                    }
                    sum += contribution;

                    if (halA != null)
                    {
                        float hBright = AnimeShader.SmoothStep(0.84f, 1.0f, luma) * 0.45f;
                        V em = emissive != null ? emissive[idx] * 0.85f : default;
                        float energy = hBright + (em.X + em.Y + em.Z) * 0.35f;
                        // Warm crimson-orange analog film halation fringe.
                        hSum += new V(1.00f, 0.27f, 0.10f) * energy;
                    }
                }
                bufA[dstRow + bx] = sum * 0.25f;
                if (halA != null) halA[dstRow + bx] = hSum * 0.25f;
            }
        }

        if (bh >= 128) Parallel.For(0, bh, ExtractRow);
        else for (int y = 0; y < bh; y++) ExtractRow(y);

        bool anyGlow = false;
        if (strength > 0.001f)
        {
            for (int i = 0; i < bufA.Length; i++)
                if (bufA[i].X > 0.002f || bufA[i].Y > 0.002f || bufA[i].Z > 0.002f) { anyGlow = true; break; }
        }
        bool anyHal = false;
        if (halA != null)
        {
            for (int i = 0; i < halA.Length; i++)
                if (halA[i].X > 0.002f) { anyHal = true; break; }
        }
        if (!anyGlow && !anyHal) return;

        if (anyGlow)
        {
            int r1 = Math.Clamp(Math.Min(bw, bh) / 55, 3, 14);
            var k1 = GaussianKernel(r1, r1 * 0.48f);
            BlurHorizontal(bufA, bufB, bw, bh, k1, r1);
            BlurVertical(bufB, bufA, bw, bh, k1, r1);

            int r2 = Math.Clamp(Math.Min(bw, bh) / 28, 5, 22);
            var k2 = GaussianKernel(r2, r2 * 0.52f);
            var wide = new V[bw * bh];
            BlurHorizontal(bufA, bufB, bw, bh, k2, r2);
            BlurVertical(bufB, wide, bw, bh, k2, r2);

            for (int i = 0; i < bufA.Length; i++)
                bufA[i] = (bufA[i] * 0.65f + wide[i] * 0.60f) * strength;
        }
        else
        {
            Array.Clear(bufA);
        }

        if (anyHal && halA != null)
        {
            int rh = Math.Clamp(Math.Min(bw, bh) / 24, 6, 24);
            var kh = GaussianKernel(rh, rh * 0.55f);
            BlurHorizontal(halA, bufB, bw, bh, kh, rh);
            BlurVertical(bufB, halA, bw, bh, kh, rh);
            for (int i = 0; i < bufA.Length; i++)
                bufA[i] += halA[i] * (halation * 0.85f);
        }

        void CompositeRow(int y)
        {
            float fy = Math.Clamp((y + 0.5f) * 0.5f - 0.5f, 0f, bh - 1);
            int y0 = (int)fy, y1 = Math.Min(bh - 1, y0 + 1);
            float ty = fy - y0;
            int row = y * w;
            int bRow0 = y0 * bw, bRow1 = y1 * bw;
            for (int x = 0; x < w; x++)
            {
                float fx = Math.Clamp((x + 0.5f) * 0.5f - 0.5f, 0f, bw - 1);
                int x0 = (int)fx, x1 = Math.Min(bw - 1, x0 + 1);
                float tx = fx - x0;

                V top = V.Lerp(bufA[bRow0 + x0], bufA[bRow0 + x1], tx);
                V bot = V.Lerp(bufA[bRow1 + x0], bufA[bRow1 + x1], tx);
                V glow = V.Lerp(top, bot, ty);
                if (glow.X <= 0.001f && glow.Y <= 0.001f && glow.Z <= 0.001f) continue;

                V baseCol = AnimeShader.UnpackRgb(rgb[row + x]);
                V added = new(
                    SoftAdd(baseCol.X, glow.X),
                    SoftAdd(baseCol.Y, glow.Y),
                    SoftAdd(baseCol.Z, glow.Z));
                rgb[row + x] = AnimeShader.PackRgb(added);
            }
        }

        if (h >= 200) Parallel.For(0, h, CompositeRow);
        else for (int y = 0; y < h; y++) CompositeRow(y);
    }

    // Combined final filmic/optical pass: Graphic cel halftone dots, Exposure + ACES/AgX Filmic Tone Map,
    // Color Grade, Edge Chromatic Aberration, Optical Vignette, and Organic Film Grain.
    public static void ApplyFilmAndOptics(int[] rgb, int[] hit, int w, int h, RenderSettings rs)
    {
        bool doHalftone = rs.Halftone > 0.005f;
        bool doToneMap = rs.ToneMap != ToneMapMode.None || MathF.Abs(rs.ExposureEv) > 1e-4f;
        bool doGrade = rs.Grade != ColorGrade.Neutral;
        bool doCA = rs.ChromaticAberration > 0.005f;
        bool doVignette = rs.Vignette > 0.005f;
        bool doGrain = rs.Grain > 0.005f;
        if (!doHalftone && !doToneMap && !doGrade && !doCA && !doVignette && !doGrain) return;

        // 1. Edge Chromatic Aberration first (requires clean source snapshot for radial R/B tap).
        if (doCA)
        {
            var src = new int[rgb.Length];
            Array.Copy(rgb, src, rgb.Length);
            float caStrength = Math.Clamp(rs.ChromaticAberration, 0f, 1f) * MathF.Max(1.5f, MathF.Min(w, h) * 0.0045f);
            float cx = w * 0.5f, cy = h * 0.5f;
            float invRx = 1f / MathF.Max(1f, cx), invRy = 1f / MathF.Max(1f, cy);

            void CaRow(int y)
            {
                float ny = (y - cy) * invRy;
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    float nx = (x - cx) * invRx;
                    float r2 = nx * nx + ny * ny;
                    if (r2 < 0.08f) continue;
                    float shift = r2 * caStrength;
                    int rx = Math.Clamp((int)MathF.Round(x + nx * shift), 0, w - 1);
                    int ry = Math.Clamp((int)MathF.Round(y + ny * shift), 0, h - 1);
                    int bx = Math.Clamp((int)MathF.Round(x - nx * shift), 0, w - 1);
                    int by = Math.Clamp((int)MathF.Round(y - ny * shift), 0, h - 1);
                    int r = (src[ry * w + rx] >> 16) & 255;
                    int g = (src[row + x] >> 8) & 255;
                    int b = src[by * w + bx] & 255;
                    rgb[row + x] = (r << 16) | (g << 8) | b;
                }
            }
            if (h >= 200) Parallel.For(0, h, CaRow);
            else for (int y = 0; y < h; y++) CaRow(y);
        }

        if (!doHalftone && !doToneMap && !doGrade && !doVignette && !doGrain) return;

        float exposureScale = doToneMap ? MathF.Pow(2f, rs.ExposureEv) : 1f;
        ToneMapMode toneMapMode = rs.ToneMap;
        float halfStrength = Math.Clamp(rs.Halftone, 0f, 1f);
        float vigStrength = Math.Clamp(rs.Vignette, 0f, 1f);
        float grainStrength = Math.Clamp(rs.Grain, 0f, 1f);
        float pitch = MathF.Max(4.5f, MathF.Min(w, h) / 145f);
        float invPitch = 1f / pitch;
        float cx2 = w * 0.5f, cy2 = h * 0.5f;
        float invW = 1f / MathF.Max(1f, cx2), invH = 1f / MathF.Max(1f, cy2);

        void FinalRow(int y)
        {
            float ny = (y - cy2) * invH;
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                int i = row + x;
                V c = AnimeShader.UnpackRgb(rgb[i]);

                // 2. Graphic Cel Halftone Shadow Dots (45° rotated comic screen in foreground shadow tones).
                if (doHalftone && hit[i] != 0)
                {
                    float lum = 0.2126f * c.X + 0.7152f * c.Y + 0.0722f * c.Z;
                    float shadowMask = 1f - AnimeShader.SmoothStep(0.28f, 0.64f, lum);
                    if (shadowMask > 0.02f)
                    {
                        // 45-degree rotated halftone lattice.
                        float u = (x + y) * 0.707107f * invPitch;
                        float v = (x - y) * 0.707107f * invPitch;
                        float fu = u - MathF.Floor(u) - 0.5f;
                        float fv = v - MathF.Floor(v) - 0.5f;
                        float dist = MathF.Sqrt(fu * fu + fv * fv);
                        float dotRad = 0.14f + 0.26f * shadowMask;
                        float dot = 1f - AnimeShader.SmoothStep(dotRad - 0.06f, dotRad + 0.06f, dist);
                        c *= 1f - dot * shadowMask * halfStrength * 0.42f;
                    }
                }

                // 2.5. Linear Exposure EV + ACES / AgX Filmic Tone Mapping.
                if (doToneMap)
                    c = ApplyToneMapSrgb(c, toneMapMode, exposureScale);

                // 3. Filmic Color Grading Palettes.
                if (doGrade)
                    c = ApplyColorGrade(c, rs.Grade);

                // 4. Optical Vignette.
                if (doVignette)
                {
                    float nx = (x - cx2) * invW;
                    float d2 = nx * nx + ny * ny;
                    float vig = 1f - vigStrength * 0.72f * AnimeShader.SmoothStep(0.32f, 1.48f, d2);
                    c *= vig;
                }

                // 5. Organic Film Grain (concentrated in foreground midtones; off background bokeh orbs).
                if (doGrain && (!rs.BokehBackground || hit[i] != 0))
                {
                    float lum = 0.2126f * c.X + 0.7152f * c.Y + 0.0722f * c.Z;
                    float midWeight = 4f * lum * (1f - lum);
                    float nVal = (Hash01(x * 73856093 ^ y * 19349663) - 0.5f) * 2f;
                    float gAmt = nVal * grainStrength * 0.075f * (0.35f + 0.65f * midWeight);
                    c += new V(gAmt, gAmt * 0.96f, gAmt * 1.04f);
                }

                rgb[i] = AnimeShader.PackRgb(c);
            }
        }

        if (h >= 200) Parallel.For(0, h, FinalRow);
        else for (int y = 0; y < h; y++) FinalRow(y);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static V ApplyToneMapSrgb(V srgb, ToneMapMode mode, float exposureScale)
    {
        V lin = new(SrgbToLinear(srgb.X), SrgbToLinear(srgb.Y), SrgbToLinear(srgb.Z));
        lin = V.Max(lin * exposureScale, V.Zero);
        if (mode == ToneMapMode.Aces)
            lin = ToneMapAces(lin);
        else if (mode == ToneMapMode.AgX)
            lin = ToneMapAgX(lin);
        return new(LinearToSrgb(lin.X), LinearToSrgb(lin.Y), LinearToSrgb(lin.Z));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static float SrgbToLinear(float c)
    {
        c = Math.Clamp(c, 0f, 1f);
        return c <= 0.04045f ? c * (1f / 12.92f) : MathF.Pow((c + 0.055f) * (1f / 1.055f), 2.4f);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static float LinearToSrgb(float c)
    {
        c = Math.Clamp(c, 0f, 1f);
        return c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1f / 2.4f) - 0.055f;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static V ToneMapAces(V v)
    {
        // Stephen Hill's sRGB -> AP1 -> RRT+ODT fitted curve -> sRGB transform.
        V a = new(
            0.59719f * v.X + 0.35458f * v.Y + 0.04823f * v.Z,
            0.07600f * v.X + 0.90834f * v.Y + 0.01566f * v.Z,
            0.02840f * v.X + 0.13383f * v.Y + 0.83777f * v.Z);
        V num = a * (a + new V(0.0245786f)) - new V(0.000090537f);
        V den = a * (a * 0.983729f + new V(0.4329510f)) + new V(0.238081f);
        V b = num / den;
        V o = new(
             1.60475f * b.X - 0.53108f * b.Y - 0.07367f * b.Z,
            -0.10208f * b.X + 1.10813f * b.Y - 0.00605f * b.Z,
            -0.00327f * b.X - 0.07276f * b.Y + 1.07602f * b.Z);
        return V.Clamp(o, V.Zero, V.One);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static V ToneMapAgX(V v)
    {
        // Troy Sobotka's AgX default look: inset matrix -> log2 EV -> 6th-order sigmoid -> outset -> linear.
        V val = new(
            0.842479062f * v.X + 0.078433600f * v.Y + 0.079223745f * v.Z,
            0.042328242f * v.X + 0.878468636f * v.Y + 0.079166127f * v.Z,
            0.042375655f * v.X + 0.078433600f * v.Y + 0.879142974f * v.Z);
        const float MinEv = -12.47393f;
        const float InvSpan = 1f / 16.5f;
        val = new(
            Math.Clamp((MathF.Log2(MathF.Max(val.X, 1e-10f)) - MinEv) * InvSpan, 0f, 1f),
            Math.Clamp((MathF.Log2(MathF.Max(val.Y, 1e-10f)) - MinEv) * InvSpan, 0f, 1f),
            Math.Clamp((MathF.Log2(MathF.Max(val.Z, 1e-10f)) - MinEv) * InvSpan, 0f, 1f));
        val = new(AgxSigmoid(val.X), AgxSigmoid(val.Y), AgxSigmoid(val.Z));
        V o = new(
             1.196879005f * val.X - 0.098020881f * val.Y - 0.099029744f * val.Z,
            -0.052896852f * val.X + 1.151903130f * val.Y - 0.098961177f * val.Z,
            -0.052971636f * val.X - 0.098043450f * val.Y + 1.151073673f * val.Z);
        o = V.Clamp(o, V.Zero, V.One);
        return new(MathF.Pow(o.X, 2.2f), MathF.Pow(o.Y, 2.2f), MathF.Pow(o.Z, 2.2f));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static float AgxSigmoid(float x)
    {
        float x2 = x * x;
        float x4 = x2 * x2;
        return 15.5f * x4 * x2
            - 40.14f * x4 * x
            + 31.96f * x4
            - 6.868f * x2 * x
            + 0.4298f * x2
            + 0.1191f * x
            - 0.00232f;
    }

    static V ApplyColorGrade(V c, ColorGrade grade)
    {
        float lum = 0.2126f * c.X + 0.7152f * c.Y + 0.0722f * c.Z;
        switch (grade)
        {
            case ColorGrade.Portra:
            {
                // Subtle editorial Kodak Portra warmth preserving crisp ivory whites & lavender tones.
                V shadowLift = new V(0.016f, 0.013f, 0.022f) * (1f - AnimeShader.SmoothStep(0f, 0.42f, lum));
                V warmMid = new(1.018f, 1.004f, 0.978f);
                V res = c * warmMid + shadowLift;
                res = V.Lerp(new V(lum), res, 1.03f);
                return res;
            }
            case ColorGrade.Nordic:
            {
                // Crisp cool-slate editorial shadows, clean pale-ivory highlights, refined desaturation.
                V desat = V.Lerp(new V(lum), c, 0.80f);
                V coolTint = V.Lerp(new V(0.92f, 0.97f, 1.06f), new V(1.00f, 1.005f, 1.02f), AnimeShader.SmoothStep(0.15f, 0.85f, lum));
                V res = desat * coolTint;
                return new(SContrast(res.X, 0.12f), SContrast(res.Y, 0.12f), SContrast(res.Z, 0.12f));
            }
            case ColorGrade.TealOrange:
            {
                // Restrained cinematic split-tone preserving character brand hues (vermilion, teal, ivory).
                float hi = AnimeShader.SmoothStep(0.24f, 0.84f, lum);
                V split = V.Lerp(new V(0.90f, 1.01f, 1.08f), new V(1.045f, 0.995f, 0.945f), hi);
                V res = c * split;
                return new(SContrast(res.X, 0.12f), SContrast(res.Y, 0.12f), SContrast(res.Z, 0.12f));
            }
            case ColorGrade.Bleach:
            {
                // Silver-retention bleach bypass: crisp contrast, ~45% desaturation, cool metallic sheen.
                V desat = V.Lerp(new V(lum), c, 0.54f);
                V silver = desat * new V(0.97f, 0.99f, 1.02f);
                return new(SContrast(silver.X, 0.42f), SContrast(silver.Y, 0.42f), SContrast(silver.Z, 0.42f));
            }
            default:
                return c;
        }
    }

    static float SContrast(float x, float amount)
    {
        x = Math.Clamp(x, 0f, 1f);
        float s = x * x * (3f - 2f * x);
        return float.Lerp(x, s, amount);
    }

    static float Hash01(int n)
    {
        uint u = (uint)n;
        u = (u ^ 61u) ^ (u >> 16);
        u *= 9u;
        u ^= u >> 4;
        u *= 0x27d4eb2du;
        u ^= u >> 15;
        return (u & 0x00ffffffu) * (1f / 16777216f);
    }

    static float SoftAdd(float baseVal, float glow)
    {
        float sum = baseVal + glow;
        if (sum <= 0.88f) return sum;
        float excess = sum - 0.88f;
        return 0.88f + 0.12f * (1f - MathF.Exp(-excess * 5.5f));
    }

    static float[] GaussianKernel(int radius, float sigma)
    {
        var k = new float[radius * 2 + 1];
        float inv2s2 = 1f / (2f * sigma * sigma);
        float sum = 0f;
        for (int i = -radius; i <= radius; i++)
        {
            float v = MathF.Exp(-i * i * inv2s2);
            k[i + radius] = v;
            sum += v;
        }
        float inv = 1f / sum;
        for (int i = 0; i < k.Length; i++) k[i] *= inv;
        return k;
    }

    static void BlurHorizontal(V[] src, V[] dst, int w, int h, float[] kernel, int r)
    {
        void Row(int y)
        {
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                V acc = default;
                for (int k = -r; k <= r; k++)
                {
                    int sx = Math.Clamp(x + k, 0, w - 1);
                    acc += src[row + sx] * kernel[k + r];
                }
                dst[row + x] = acc;
            }
        }
        if (h >= 128) Parallel.For(0, h, Row);
        else for (int y = 0; y < h; y++) Row(y);
    }

    static void BlurVertical(V[] src, V[] dst, int w, int h, float[] kernel, int r)
    {
        void Row(int y)
        {
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                V acc = default;
                for (int k = -r; k <= r; k++)
                {
                    int sy = Math.Clamp(y + k, 0, h - 1);
                    acc += src[sy * w + x] * kernel[k + r];
                }
                dst[row + x] = acc;
            }
        }
        if (h >= 128) Parallel.For(0, h, Row);
        else for (int y = 0; y < h; y++) Row(y);
    }
}
