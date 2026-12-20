namespace Studio;

// Pure-C# post-processing pipeline: 2x SSAA crisp downsampling and strict emissive/specular-peak anime bloom.
public static class PostProcess
{
    // Downsamples a 2x-resolution RGB buffer (srcW = dstW * 2, srcH = dstH * 2) into dstRgb,
    // plus matching depth and hit buffers so picking/visibility stay exact at output resolution.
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

    // Half-resolution emissive + extreme specular-peak bloom (never blooms white gloves or pale skin!).
    public static void ApplyBloom(int[] rgb, V[]? emissive, int w, int h, float strength)
    {
        strength = Math.Clamp(strength, 0f, 1.5f);
        if (strength <= 0.001f || w < 4 || h < 4) return;

        int bw = Math.Max(2, w / 2);
        int bh = Math.Max(2, h / 2);
        var bufA = new V[bw * bh];
        var bufB = new V[bw * bh];

        // 1. Strict emissive + extreme specular-peak extraction (threshold luma > 0.985 only for non-emissive).
        void ExtractRow(int by)
        {
            int sy0 = Math.Min(h - 1, by * 2);
            int sy1 = Math.Min(h - 1, sy0 + 1);
            int dstRow = by * bw;
            for (int bx = 0; bx < bw; bx++)
            {
                int sx0 = Math.Min(w - 1, bx * 2);
                int sx1 = Math.Min(w - 1, sx0 + 1);
                V sum = default;
                int[] ids = [sy0 * w + sx0, sy0 * w + sx1, sy1 * w + sx0, sy1 * w + sx1];
                for (int k = 0; k < 4; k++)
                {
                    int idx = ids[k];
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
                }
                bufA[dstRow + bx] = sum * 0.25f;
            }
        }

        if (bh >= 128)
            Parallel.For(0, bh, ExtractRow);
        else
            for (int y = 0; y < bh; y++) ExtractRow(y);

        // Quick early exit if nothing emissive/peak was found in the frame.
        bool anyGlow = false;
        for (int i = 0; i < bufA.Length; i++)
        {
            if (bufA[i].X > 0.002f || bufA[i].Y > 0.002f || bufA[i].Z > 0.002f) { anyGlow = true; break; }
        }
        if (!anyGlow) return;

        // 2. Separable Gaussian blur (two stages: tight halo core + wide luminous anime aura).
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
            bufA[i] = bufA[i] * 0.65f + wide[i] * 0.60f;

        // 3. Bilinearly upsample and additively composite with gentle highlight shoulder.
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
                V glow = V.Lerp(top, bot, ty) * strength;
                if (glow.X <= 0.001f && glow.Y <= 0.001f && glow.Z <= 0.001f) continue;

                V baseCol = AnimeShader.UnpackRgb(rgb[row + x]);
                V added = new(
                    SoftAdd(baseCol.X, glow.X),
                    SoftAdd(baseCol.Y, glow.Y),
                    SoftAdd(baseCol.Z, glow.Z));
                rgb[row + x] = AnimeShader.PackRgb(added);
            }
        }

        if (h >= 200)
            Parallel.For(0, h, CompositeRow);
        else
            for (int y = 0; y < h; y++) CompositeRow(y);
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
