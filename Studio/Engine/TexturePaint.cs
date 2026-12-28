using System.Text.Json.Serialization;

namespace Studio;

public partial class Prop
{
    // Per-face-corner UV coordinates (matching Faces[fi].Length) for zero-seam-stretch UV unwrapping!
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<Vector2[]>? FaceUvs { get; set; }

    // Persisted lossless base64-encoded PNG for 3D texture painting (null until texture painting is used).
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PaintPng { get; set; }

    [JsonIgnore] public int[]? PaintPixels { get; set; }
    [JsonIgnore] public int PaintWidth { get; set; }
    [JsonIgnore] public int PaintHeight { get; set; }
    [JsonIgnore] public int PaintBaseColor { get; set; } = 0xD8DCE4;

    public bool HasPaintTexture =>
        FaceUvs != null && FaceUvs.Count == Faces.Count &&
        (PaintPixels != null || !string.IsNullOrEmpty(PaintPng));

    public void ClearPaintTexture()
    {
        FaceUvs = null;
        PaintPng = null;
        PaintPixels = null;
        PaintWidth = 0;
        PaintHeight = 0;
    }

    public void EnsurePaintLoaded()
    {
        if (PaintPixels != null && PaintWidth > 0 && PaintHeight > 0) return;
        if (!string.IsNullOrEmpty(PaintPng))
        {
            var (px, w, h) = Png.Read(Convert.FromBase64String(PaintPng));
            PaintPixels = px;
            PaintWidth = w;
            PaintHeight = h;
        }
    }

    public void SyncPaintPng()
    {
        if (PaintPixels == null || PaintWidth <= 0 || PaintHeight <= 0) return;
        PaintPng = Convert.ToBase64String(Png.Write(PaintPixels, PaintWidth, PaintHeight));
    }

    // Generates clean per-face-corner UV maps with ZERO seam stretching.
    // Supported modes: "frontback" (2-panel Front+Back character/garment atlas), "box" (6-panel 3x2 cube projection),
    // "cylindrical" (360-deg wrap around Y), and "spherical".
    public void UnwrapUvs(string mode = "frontback")
    {
        if (Points.Count == 0 || Faces.Count == 0) return;
        V bbMin = new(float.MaxValue), bbMax = new(float.MinValue);
        for (int i = 0; i < Points.Count; i++) { bbMin = V.Min(bbMin, Points[i]); bbMax = V.Max(bbMax, Points[i]); }
        V center = (bbMin + bbMax) * 0.5f;
        V size = bbMax - bbMin;
        float sx = MathF.Max(1e-4f, size.X), sy = MathF.Max(1e-4f, size.Y), sz = MathF.Max(1e-4f, size.Z);

        var result = new List<Vector2[]>(Faces.Count);
        string m = (mode ?? "frontback").Trim().ToLowerInvariant();

        for (int fi = 0; fi < Faces.Count; fi++)
        {
            var f = Faces[fi];
            var uvs = new Vector2[f.Length];
            V fn = Normal(fi);

            if (m == "box")
            {
                // 6-panel 3x2 atlas: col 0=X, col 1=Y, col 2=Z; row 0=positive normal, row 1=negative normal
                float ax = MathF.Abs(fn.X), ay = MathF.Abs(fn.Y), az = MathF.Abs(fn.Z);
                int col, row;
                if (ax >= ay && ax >= az) { col = 0; row = fn.X >= 0f ? 0 : 1; }
                else if (ay >= az) { col = 1; row = fn.Y >= 0f ? 0 : 1; }
                else { col = 2; row = fn.Z >= 0f ? 0 : 1; }

                float u0 = col / 3f + 0.015f, uSpan = 1f / 3f - 0.030f;
                float v0 = row / 2f + 0.020f, vSpan = 0.5f - 0.040f;

                for (int k = 0; k < f.Length; k++)
                {
                    V p = Points[f[k]];
                    float lu, lv;
                    if (col == 0) { lu = (p.Z - bbMin.Z) / sz; lv = 1f - (p.Y - bbMin.Y) / sy; }
                    else if (col == 1) { lu = (p.X - bbMin.X) / sx; lv = (p.Z - bbMin.Z) / sz; }
                    else { lu = (p.X - bbMin.X) / sx; lv = 1f - (p.Y - bbMin.Y) / sy; }
                    uvs[k] = new Vector2(u0 + Math.Clamp(lu, 0f, 1f) * uSpan, v0 + Math.Clamp(lv, 0f, 1f) * vSpan);
                }
            }
            else if (m == "cylindrical")
            {
                // Compute per-face wrapped angles cleanly so seam-crossing faces never wrap backwards or crush at u=0.99!
                var rawU = new float[f.Length];
                for (int k = 0; k < f.Length; k++)
                {
                    V d = Points[f[k]] - center;
                    rawU[k] = MathF.Atan2(d.X, d.Z) / MathF.Tau + 0.5f;
                }
                float minU = rawU.Min(), maxU = rawU.Max();
                if (maxU - minU > 0.5f)
                    for (int k = 0; k < f.Length; k++) if (rawU[k] < 0.5f) rawU[k] += 1f;
                for (int k = 0; k < f.Length; k++)
                {
                    float u = Math.Clamp(rawU[k] * 0.86f + 0.04f, 0.01f, 0.99f);
                    float v = Math.Clamp(1f - (Points[f[k]].Y - bbMin.Y) / sy, 0.02f, 0.98f);
                    uvs[k] = new Vector2(u, v);
                }
            }
            else if (m == "spherical")
            {
                var rawU = new float[f.Length];
                for (int k = 0; k < f.Length; k++)
                {
                    V d = Points[f[k]] - center;
                    rawU[k] = MathF.Atan2(d.X, d.Z) / MathF.Tau + 0.5f;
                }
                float minU = rawU.Min(), maxU = rawU.Max();
                if (maxU - minU > 0.5f)
                    for (int k = 0; k < f.Length; k++) if (rawU[k] < 0.5f) rawU[k] += 1f;
                for (int k = 0; k < f.Length; k++)
                {
                    V d = Points[f[k]] - center;
                    float len = MathF.Max(1e-6f, d.Length());
                    float u = Math.Clamp(rawU[k] * 0.86f + 0.04f, 0.01f, 0.99f);
                    float v = Math.Clamp(MathF.Acos(Math.Clamp(d.Y / len, -1f, 1f)) / MathF.PI, 0.02f, 0.98f);
                    uvs[k] = new Vector2(u, v);
                }
            }
            else // "frontback" — clean 2-panel Front (left half) + Back (right half) character/garment atlas!
            {
                bool isFront = fn.Z >= 0f;
                float u0 = isFront ? 0.02f : 0.52f;
                const float uSpan = 0.46f;
                for (int k = 0; k < f.Length; k++)
                {
                    V p = Points[f[k]];
                    float nx = (p.X - bbMin.X) / sx;
                    float lu = isFront ? nx : (1f - nx);
                    float lv = 1f - (p.Y - bbMin.Y) / sy;
                    uvs[k] = new Vector2(u0 + Math.Clamp(lu, 0f, 1f) * uSpan, 0.02f + Math.Clamp(lv, 0f, 1f) * 0.96f);
                }
            }
            result.Add(uvs);
        }

        FaceUvs = result;
    }

    public void InitTexturePaint(int size = 512, int baseRgb = 0xD8DCE4, string unwrapMode = "frontback")
    {
        size = Math.Clamp(size, 64, 2048);
        if (FaceUvs == null || FaceUvs.Count != Faces.Count)
            UnwrapUvs(unwrapMode);
        PaintWidth = size;
        PaintHeight = size;
        PaintBaseColor = baseRgb & 0xffffff;
        PaintPixels = new int[size * size];
        Array.Fill(PaintPixels, RecipeColor.WithAlpha(PaintBaseColor, 255));
        SyncPaintPng();
    }

    // Builds a lightweight Surface wrapper carrying the paint pixels for Picture.cs & Export.cs!
    internal Surface? PaintSurface()
    {
        if (!HasPaintTexture) return null;
        EnsurePaintLoaded();
        if (PaintPixels == null || PaintWidth <= 0 || PaintHeight <= 0) return null;
        return new Surface
        {
            Name = Name + "_paint",
            Pixels = PaintPixels,
            W = PaintWidth,
            H = PaintHeight,
            Alpha = "OPAQUE"
        };
    }
}

public static class TexturePaint
{
    public static readonly string[] Modes = ["Brush", "Soft", "Smudge", "Erase", "Fill", "Eyedropper"];

    // Paints directly in 3D world/local space across UV-unwrapped triangles of `p`,
    // eliminating UV seam breaks and supporting true 3D X-symmetry painting!
    public static int PaintDab(
        Prop p, V centerPos, float radius, int rgb, float strength,
        string mode = "Brush", bool mirror = true, IReadOnlyList<V>? evalPositions = null)
    {
        if (p.Points.Count == 0 || p.Faces.Count == 0 || radius <= 1e-6f) return 0;
        if (!p.HasPaintTexture) p.InitTexturePaint(512, p.PaintBaseColor);
        p.EnsurePaintLoaded();
        if (p.PaintPixels == null || p.FaceUvs == null || p.FaceUvs.Count != p.Faces.Count) return 0;

        int w = p.PaintWidth, h = p.PaintHeight;
        var pixels = p.PaintPixels;
        var pts = evalPositions ?? p.Points;
        strength = Math.Clamp(strength, 0.01f, 1f);
        int paintRgb = mode.Equals("Erase", StringComparison.OrdinalIgnoreCase) ? p.PaintBaseColor : (rgb & 0xffffff);

        if (mode.Equals("Fill", StringComparison.OrdinalIgnoreCase))
        {
            int filled = RecipeColor.WithAlpha(paintRgb, 255);
            Array.Fill(pixels, filled);
            p.SyncPaintPng();
            return pixels.Length;
        }

        bool isSoft = mode.Equals("Soft", StringComparison.OrdinalIgnoreCase);
        bool isSmudge = mode.Equals("Smudge", StringComparison.OrdinalIgnoreCase);
        int[]? snapshot = isSmudge ? pixels.ToArray() : null;

        V[] centers = mirror && MathF.Abs(centerPos.X) > 1e-4f
            ? [centerPos, new V(-centerPos.X, centerPos.Y, centerPos.Z)]
            : [centerPos];

        int touched = 0;
        float rad2 = radius * radius;

        for (int fi = 0; fi < p.Faces.Count; fi++)
        {
            var f = p.Faces[fi];
            var fuv = p.FaceUvs[fi];
            if (f.Length < 3 || fuv.Length != f.Length) continue;

            // Quick face bounding check against brush center(s)
            V fMin = new(float.MaxValue), fMax = new(float.MinValue);
            foreach (int vi in f) { fMin = V.Min(fMin, pts[vi]); fMax = V.Max(fMax, pts[vi]); }
            bool nearAny = false;
            foreach (var c in centers)
            {
                V clamped = V.Clamp(c, fMin, fMax);
                if (V.DistanceSquared(c, clamped) <= rad2 * 1.15f) { nearAny = true; break; }
            }
            if (!nearAny) continue;

            for (int k = 1; k + 1 < f.Length; k++)
            {
                V pa = pts[f[0]], pb = pts[f[k]], pc = pts[f[k + 1]];
                Vector2 ua = fuv[0], ub = fuv[k], uc = fuv[k + 1];

                float ax = ua.X * (w - 1), ay = ua.Y * (h - 1);
                float bx = ub.X * (w - 1), by = ub.Y * (h - 1);
                float cx = uc.X * (w - 1), cy = uc.Y * (h - 1);
                float det = (bx - ax) * (cy - ay) - (cx - ax) * (by - ay);
                if (MathF.Abs(det) < 1e-6f) continue;
                float invDet = 1f / det;

                int x0 = Math.Clamp((int)MathF.Floor(MathF.Min(ax, MathF.Min(bx, cx))) - 1, 0, w - 1);
                int x1 = Math.Clamp((int)MathF.Ceiling(MathF.Max(ax, MathF.Max(bx, cx))) + 1, 0, w - 1);
                int y0 = Math.Clamp((int)MathF.Floor(MathF.Min(ay, MathF.Min(by, cy))) - 1, 0, h - 1);
                int y1 = Math.Clamp((int)MathF.Ceiling(MathF.Max(ay, MathF.Max(by, cy))) + 1, 0, h - 1);

                for (int py = y0; py <= y1; py++)
                {
                    for (int px = x0; px <= x1; px++)
                    {
                        float qx = px - ax, qy = py - ay;
                        float wb = (qx * (cy - ay) - (cx - ax) * qy) * invDet;
                        float wc = ((bx - ax) * qy - qx * (by - ay)) * invDet;
                        float wa = 1f - wb - wc;
                        // Allow tiny 1-texel UV island bleed so mipmaps/bilinear filters never show edge seams!
                        if (wa < -0.06f || wb < -0.06f || wc < -0.06f) continue;
                        float swa = Math.Clamp(wa, 0f, 1f), swb = Math.Clamp(wb, 0f, 1f), swc = Math.Clamp(wc, 0f, 1f);
                        float ssum = swa + swb + swc;
                        if (ssum > 1e-5f) { swa /= ssum; swb /= ssum; swc /= ssum; }
                        V pos3d = pa * swa + pb * swb + pc * swc;

                        float bestT = 2f;
                        foreach (var c in centers)
                        {
                            float d = V.Distance(pos3d, c) / radius;
                            if (d < bestT) bestT = d;
                        }
                        if (bestT >= 1f) continue;

                        float fall = isSoft
                            ? MathF.Pow(1f - bestT, 2.2f)
                            : (1f - bestT * bestT) * (1f - bestT * bestT);
                        float alpha = Math.Clamp(fall * strength, 0f, 1f);
                        int idx = py * w + px;
                        int cur = pixels[idx] & 0xffffff;

                        int targetCol = paintRgb;
                        if (isSmudge && snapshot != null)
                        {
                            int sr = 0, sg = 0, sb = 0, cnt = 0;
                            for (int dy = -2; dy <= 2; dy++)
                            {
                                int ny = Math.Clamp(py + dy, 0, h - 1);
                                for (int dx = -2; dx <= 2; dx++)
                                {
                                    int nx = Math.Clamp(px + dx, 0, w - 1);
                                    int c = snapshot[ny * w + nx];
                                    sr += (c >> 16) & 255; sg += (c >> 8) & 255; sb += c & 255; cnt++;
                                }
                            }
                            targetCol = RecipeColor.PackRgb(sr / cnt, sg / cnt, sb / cnt);
                        }

                        pixels[idx] = RecipeColor.WithAlpha(RecipeColor.Lerp(cur, targetCol, alpha), 255);
                        touched++;
                    }
                }
            }
        }

        if (touched > 0) p.SyncPaintPng();
        return touched;
    }

    // Samples the painted color at the closest 3D point on the mesh (Eyedropper tool).
    public static int SampleColorAt(Prop p, V worldPos, IReadOnlyList<V>? evalPositions = null)
    {
        if (!p.HasPaintTexture) return p.PaintBaseColor;
        p.EnsurePaintLoaded();
        if (p.PaintPixels == null || p.FaceUvs == null) return p.PaintBaseColor;
        var pts = evalPositions ?? p.Points;
        int bestF = -1, bestK = 0;
        float bestD2 = float.MaxValue;
        for (int fi = 0; fi < p.Faces.Count; fi++)
        {
            var f = p.Faces[fi];
            for (int k = 0; k < f.Length; k++)
            {
                float d2 = V.DistanceSquared(pts[f[k]], worldPos);
                if (d2 < bestD2) { bestD2 = d2; bestF = fi; bestK = k; }
            }
        }
        if (bestF < 0 || bestF >= p.FaceUvs.Count) return p.PaintBaseColor;
        Vector2 uv = p.FaceUvs[bestF][bestK];
        int px = Math.Clamp((int)MathF.Round(uv.X * (p.PaintWidth - 1)), 0, p.PaintWidth - 1);
        int py = Math.Clamp((int)MathF.Round(uv.Y * (p.PaintHeight - 1)), 0, p.PaintHeight - 1);
        return p.PaintPixels[py * p.PaintWidth + px] & 0xffffff;
    }
}
