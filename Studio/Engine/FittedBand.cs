namespace Studio;

/// <summary>
/// The outline of a character at one height, measured from the finished body
/// and clothes. Belts, chokers and straps built from it touch the wearer all
/// the way round instead of floating as a circle of a guessed size.
/// </summary>
internal sealed class FittedBand
{
    const int Rays = 72;
    readonly List<(float A, float B)> hull = [];
    public V Center { get; }
    public float Y { get; }
    public bool Found => hull.Count >= 3;

    public static FittedBand Neck(Rig rig, BodyMetrics m, float y)
    {
        var arms = Limb(m, "Arm", "Shoulder", "Hand");
        return new(Clothed(rig), y, (s, i) => BodyMetrics.BoneWeightSum(s, i, arms) < .2f && MathF.Abs(s.Vertices[i].X) < .09f);
    }

    public static FittedBand Torso(Rig rig, BodyMetrics m, float y)
    {
        var arms = Limb(m, "Arm", "Hand");
        return new(Clothed(rig), y, (s, i) => BodyMetrics.BoneWeightSum(s, i, arms) < .35f);
    }

    public static FittedBand Leg(Rig rig, BodyMetrics m, float y, bool left)
    {
        var arms = Limb(m, "Arm", "Hand");
        return new(Clothed(rig), y, (s, i) => s.Vertices[i].X * (left ? 1 : -1) > 0 && BodyMetrics.BoneWeightSum(s, i, arms) < .1f);
    }

    static HashSet<int> Limb(BodyMetrics m, params string[] words) =>
        [.. m.BoneIndices.Where(b => words.Any(b.Key.Contains)).Select(b => b.Value)];

    // A skirt or lace frill hangs away from the body, so a strap goes under it.
    static IEnumerable<Surface> Clothed(Rig rig) => rig.Parts.Where(p => p.Name == "skin_body" ||
        p.MaterialGroup == "Outfit" && !p.Name.Contains("skirt") && !p.Name.Contains("belt") && !p.Name.Contains("lace") && !p.Name.Contains("trim"));

    FittedBand(IEnumerable<Surface> surfaces, float y, Func<Surface, int, bool> belongs)
    {
        Y = y;
        var points = new List<(float A, float B)>();
        foreach (var s in surfaces)
            for (int t = 0; t + 2 < s.Indices.Length; t += 3)
            {
                int a = s.Indices[t], b = s.Indices[t + 1], c = s.Indices[t + 2];
                if (!belongs(s, a) || !belongs(s, b) || !belongs(s, c)) continue;
                Cross(s.Vertices[a], s.Vertices[b]);
                Cross(s.Vertices[b], s.Vertices[c]);
                Cross(s.Vertices[c], s.Vertices[a]);
            }

        void Cross(V p, V q)
        {
            if (p.Y > y == q.Y > y) return;
            V hit = V.Lerp(p, q, (y - p.Y) / (q.Y - p.Y));
            points.Add((hit.X, hit.Z));
        }

        // A strap bridges hollows such as the spine, which is what a convex outline does.
        points = [.. points.Distinct().OrderBy(p => p.A).ThenBy(p => p.B)];
        if (points.Count < 3) return;
        for (int pass = 0; pass < 2; pass++)
        {
            int start = hull.Count;
            foreach (var p in pass == 0 ? points : Enumerable.Reverse(points))
            {
                while (hull.Count >= start + 2 && Turn(hull[^2], hull[^1], p) <= 0) hull.RemoveAt(hull.Count - 1);
                hull.Add(p);
            }
            hull.RemoveAt(hull.Count - 1);
        }
        Center = new((points.Min(p => p.A) + points.Max(p => p.A)) / 2, y, (points.Min(p => p.B) + points.Max(p => p.B)) / 2);

        static float Turn((float A, float B) o, (float A, float B) p, (float A, float B) q) =>
            (p.A - o.A) * (q.B - o.B) - (p.B - o.B) * (q.A - o.A);
    }

    /// <summary>The outline in one direction: 0 is the front, a quarter turn is the character's left.</summary>
    public V At(float angle)
    {
        float dx = MathF.Sin(angle), dz = MathF.Cos(angle), best = 0;
        for (int i = 0; i < hull.Count; i++)
        {
            var (ax, az) = hull[i];
            var (bx, bz) = hull[(i + 1) % hull.Count];
            float ex = bx - ax, ez = bz - az, px = ax - Center.X, pz = az - Center.Z;
            float det = ex * dz - ez * dx;
            if (MathF.Abs(det) < 1e-9f) continue;
            float along = (ex * pz - ez * px) / det, part = (dx * pz - dz * px) / det;
            if (along > best && part is >= -.001f and <= 1.001f) best = along;
        }
        return Center + new V(dx, 0, dz) * best;
    }

    /// <summary>The direction the outline faces, level with the floor.</summary>
    public V Out(float angle)
    {
        V along = At(angle + .06f) - At(angle - .06f);
        V n = new(-along.Z, 0, along.X);
        V ray = new(MathF.Sin(angle), 0, MathF.Cos(angle));
        return n.LengthSquared() < 1e-12f ? ray : V.Normalize(V.Dot(n, ray) < 0 ? -n : n);
    }

    /// <summary>
    /// Closed strap between two outlines. It carries the skin weights beside it,
    /// so it bends with the body rather than swinging from one bone.
    /// </summary>
    public static bool AddStrap(MeshBuilder mb, FittedBand top, FittedBand bottom, float gap, float thick, int bone)
    {
        if (!top.Found || !bottom.Found) return false;
        int start = mb.Vertices.Count;
        for (int i = 0; i <= Rays; i++)
        {
            float u = (float)i / Rays, a = i == Rays ? 0 : u * MathF.Tau;
            V up = top.At(a), down = bottom.At(a), upOut = top.Out(a), downOut = bottom.Out(a);
            mb.AddVertex(up + upOut * (gap + thick), upOut, new(u, 0), bone);
            mb.AddVertex(down + downOut * (gap + thick), downOut, new(u, 1), bone);
            mb.AddVertex(up - upOut * .001f, V.UnitY, new(u, 0), bone);
            mb.AddVertex(down - downOut * .001f, -V.UnitY, new(u, 1), bone);
        }
        for (int i = 0; i < Rays; i++)
        {
            int a = start + i * 4, b = a + 4;
            mb.AddQuad(a, a + 1, b + 1, b);
            mb.AddQuad(a, b, b + 2, a + 2);
            mb.AddQuad(a + 1, a + 3, b + 3, b + 1);
        }
        return true;
    }
}
