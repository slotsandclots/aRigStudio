namespace Studio;

/// <summary>Redraw the eyebrows: their slant, arch, weight and height. They keep resting on the forehead.</summary>
internal static class BrowShape
{
    internal static void Apply(Rig rig, FaceSpec face, float ridge = 0)
    {
        static float Amount(float value) => float.IsFinite(value) ? Math.Clamp(value, -1, 1) : 0;
        float tilt = Amount(face.BrowTilt), arch = Amount(face.BrowArch), weight = Amount(face.BrowThickness), height = Amount(face.BrowHeight);
        ridge = Amount(ridge);
        if (tilt == 0 && arch == 0 && weight == 0 && height == 0 && ridge == 0) return;
        var brow = rig.Parts.Find(p => p.Name == "face_brow");
        var skin = rig.Parts.Find(p => p.Name == "face_skin");
        if (brow == null || skin == null || !rig.Rest.TryGetValue("leftEye", out var eye) || !rig.Rest.TryGetValue("rightEye", out var other)) return;

        float mid = (eye.X + other.X) / 2;
        var forehead = new List<(V A, V B, V C)>();
        for (int t = 0; t + 2 < skin.Indices.Length; t += 3)
        {
            V a = skin.Vertices[skin.Indices[t]], b = skin.Vertices[skin.Indices[t + 1]], c = skin.Vertices[skin.Indices[t + 2]];
            if (MathF.Max(a.Y, MathF.Max(b.Y, c.Y)) > eye.Y && a.Z > eye.Z - .02f && V.Cross(b - a, c - a).Z != 0) forehead.Add((a, b, c));
        }

        foreach (int side in new[] { -1, 1 })
        {
            int[] ids = [.. brow.Indices.Distinct().Where(i => (brow.Vertices[i].X - mid) * side > 0)];
            if (ids.Length < 3) continue;
            float inner = ids.Min(i => MathF.Abs(brow.Vertices[i].X - mid)), length = ids.Max(i => MathF.Abs(brow.Vertices[i].X - mid)) - inner;
            if (length <= 0) continue;
            float Along(V p) => (MathF.Abs(p.X - mid) - inner) / length;
            var middle = Curve(ids.Select(i => ((double)Along(brow.Vertices[i]), (double)brow.Vertices[i].Y)));
            foreach (int i in ids)
            {
                V p = brow.Vertices[i];
                float t = Along(p), centre = middle(t);
                V to = p with
                {
                    Y = centre + (p.Y - centre) * (1 + .75f * weight)
                        + length * (.20f * tilt * (t - .4f) + .15f * arch * (4 * t * (1 - t) - .6f) + .16f * height + .22f * ridge)
                };
                if (Front(p) is { } was && Front(to) is { } now) to.Z += now - was;
                // A brow that already sits low has less room to come down when it frowns, and wherever an
                // expression takes it, it has to keep resting on the skin there.
                float room = Math.Clamp(1 + 1.1f * MathF.Min(0, to.Y - p.Y) / (.38f * length), .2f, 1);
                foreach (var target in brow.Morphs)
                {
                    V given = target[i], move = given;
                    if (given == V.Zero) continue;
                    if (move.Y < 0) move.Y *= room;
                    if (Front(p) is { } a0 && Front(p + given) is { } a1 && Front(to) is { } b0 && Front(to + move) is { } b1) move.Z += b1 - b0 - (a1 - a0);
                    target[i] = move;
                }
                brow.Vertices[i] = brow.Original[i] = to;
            }
        }

        float? Front(V p)
        {
            float? best = null;
            foreach (var (a, b, c) in forehead)
            {
                float area = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
                float v = ((p.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (p.Y - a.Y)) / area, w = ((b.X - a.X) * (p.Y - a.Y) - (p.X - a.X) * (b.Y - a.Y)) / area;
                if (!(v >= 0 && w >= 0 && v + w <= 1)) continue;
                float z = a.Z + v * (b.Z - a.Z) + w * (c.Z - a.Z);
                if (best == null || z > best) best = z;
            }
            return best;
        }
    }

    // The least-squares parabola through the brow, which is the line it is drawn along.
    static Func<float, float> Curve(IEnumerable<(double X, double Y)> points)
    {
        double n = 0, x1 = 0, x2 = 0, x3 = 0, x4 = 0, y0 = 0, y1 = 0, y2 = 0;
        foreach (var (x, y) in points)
        {
            n++; x1 += x; x2 += x * x; x3 += x * x * x; x4 += x * x * x * x;
            y0 += y; y1 += x * y; y2 += x * x * y;
        }
        double Det(double a, double b, double c, double d, double e, double f, double g, double h, double i) => a * (e * i - f * h) - b * (d * i - f * g) + c * (d * h - e * g);
        double det = Det(n, x1, x2, x1, x2, x3, x2, x3, x4);
        if (Math.Abs(det) < 1e-12) return _ => (float)(y0 / n);
        double p = Det(y0, x1, x2, y1, x2, x3, y2, x3, x4) / det, q = Det(n, y0, x2, x1, y1, x3, x2, y2, x4) / det, r = Det(n, x1, y0, x1, x2, y1, x2, x3, y2) / det;
        return t => (float)(p + q * t + r * t * t);
    }
}
