namespace Studio;

/// <summary>
/// Pumps and loafers cut from the character's own foot. The upper is the foot's
/// surface moved out by the thickness of the leather and trimmed along a smooth
/// top line, so it meets the skin or stocking all round with no torn edge.
/// </summary>
internal sealed class FittedShoes
{
    readonly bool heeled;
    readonly float ankleY;
    readonly (float Back, float Front) left, right;

    FittedShoes(BodyMetrics m, bool heeled)
    {
        this.heeled = heeled;
        ankleY = m.AnkleY;
        left = (m.LeftFootMin.Z, m.LeftFootMax.Z);
        right = (m.RightFootMin.Z, m.RightFootMax.Z);
    }

    public static FittedShoes? For(ShoesSpec? spec, BodyMetrics m) =>
        spec == null || spec.Type.Equals("platform", StringComparison.OrdinalIgnoreCase) ? null
            : new(m, !spec.Type.Equals("loafer", StringComparison.OrdinalIgnoreCase));

    static float Smooth(float t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }

    // 0 at the back of the heel, 1 at the toes.
    float Along(V v)
    {
        var (back, front) = v.X >= 0 ? left : right;
        return (v.Z - back) / MathF.Max(.05f, front - back);
    }

    /// <summary>
    /// The base foot is flat. Raise its heel and lower its toes to follow the arch
    /// of the shoe, keeping the ankle, every bone and the character's height.
    /// </summary>
    public void ShapeFeet(Surface skin)
    {
        if (!heeled) return;
        for (int i = 0; i < skin.Vertices.Length; i++)
        {
            V v = skin.Vertices[i];
            if (v.Y >= ankleY) continue;
            float low = 1 - Smooth((v.Y - .02f) / MathF.Max(.02f, ankleY - .02f));
            skin.Vertices[i].Y += low * float.Lerp(.030f, -.012f, Smooth(Along(v) / .62f));
        }
    }

    /// <summary>How far below the shoe's top line a point is. Negative means bare foot.</summary>
    public float Inside(V v)
    {
        float f = Along(v);
        // Above the heel, down to a low side, then up over the whole forefoot.
        float line = heeled
            ? float.Lerp(ankleY - .006f, ankleY - .040f, Smooth(f / .42f)) + .11f * Smooth((f - .52f) / .22f)
            : float.Lerp(ankleY - .004f, ankleY - .024f, Smooth(f / .40f)) + .10f * Smooth((f - .40f) / .24f);
        return (line - v.Y) * .8f;
    }

    /// <summary>Draw the front of the upper out to a point, or round it off slightly.</summary>
    public void ShapeToes(Surface upper)
    {
        float reach = heeled ? .020f : .004f, pinch = heeled ? .42f : .06f;
        foreach (bool side in new[] { true, false })
        {
            var ids = Enumerable.Range(0, upper.Vertices.Length).Where(i => upper.Vertices[i].X >= 0 == side).ToArray();
            var toes = ids.Where(i => Along(upper.Vertices[i]) > .80f).ToArray();
            if (toes.Length == 0) continue;
            float mid = (toes.Min(i => upper.Vertices[i].X) + toes.Max(i => upper.Vertices[i].X)) / 2;
            foreach (int i in ids)
            {
                float s = Math.Clamp((Along(upper.Vertices[i]) - .62f) / .40f, 0, 1.1f);
                if (s <= 0) continue;
                V v = upper.Vertices[i];
                upper.Vertices[i] = new(v.X + (mid - v.X) * pinch * s * s, v.Y - (heeled ? .006f * s * s * Smooth((v.Y - .01f) / .03f) : 0), v.Z + reach * s * s);
            }
        }
    }

    /// <summary>The outsole follows the underside of the finished upper, measured slice by slice.</summary>
    public void AddSole(MeshBuilder mb, Surface upper, bool leftSide, int footBone, int toeBone, out V heel)
    {
        const int slices = 26;
        var pts = Enumerable.Range(0, upper.Vertices.Length).Where(i => upper.Vertices[i].X >= 0 == leftSide).Select(i => upper.Vertices[i]).ToArray();
        float back = pts.Min(p => p.Z), front = pts.Max(p => p.Z);
        var rows = new List<(float Z, float X0, float X1, float Y)>();
        for (int k = 0; k <= slices; k++)
        {
            float z = float.Lerp(back + .0015f, front - .0015f, (float)k / slices);
            var hits = new List<V>();
            for (int t = 0; t + 2 < upper.Indices.Length; t += 3)
                for (int e = 0; e < 3; e++)
                {
                    V p = upper.Vertices[upper.Indices[t + e]], q = upper.Vertices[upper.Indices[t + (e + 1) % 3]];
                    if (p.X >= 0 != leftSide || p.Z > z == q.Z > z) continue;
                    hits.Add(V.Lerp(p, q, (z - p.Z) / (q.Z - p.Z)));
                }
            if (hits.Count < 2) continue;
            float low = hits.Min(h => h.Y);
            var near = hits.Where(h => h.Y < low + .016f).ToArray();
            rows.Add((z, near.Min(h => h.X), near.Max(h => h.X), low));
        }
        heel = default;
        if (rows.Count < 4) return;
        // Even out the facets of the low-detail foot.
        for (int pass = 0; pass < 3; pass++)
            for (int k = 1; k < rows.Count - 1; k++)
            {
                var (a, b, c) = (rows[k - 1], rows[k], rows[k + 1]);
                rows[k] = (b.Z, (a.X0 + 2 * b.X0 + c.X0) / 4, (a.X1 + 2 * b.X1 + c.X1) / 4, (a.Y + 2 * b.Y + c.Y) / 4);
            }
        int first = mb.Vertices.Count;
        foreach (var r in rows)
        {
            float f = (r.Z - back) / (front - back), toe = Smooth((f - .5f) / .4f);
            float top = r.Y + .003f, bottom = heeled ? MathF.Max(0, r.Y - .006f) : f < .34f ? 0 : MathF.Min(.004f * Smooth((f - .34f) / .04f), r.Y);
            if (!heeled && f > .5f) bottom = 0;
            float x = (r.X0 + r.X1) / 2, w = (r.X1 - r.X0) / 2 + .0012f;
            V[] ring = [new(x - w, top, r.Z), new(x + w, top, r.Z), new(x + w * .96f, bottom, r.Z), new(x - w * .96f, bottom, r.Z)];
            V[] facing = [V.UnitY, V.UnitY, -V.UnitY, -V.UnitY];
            // Separate corners keep the edge of the sole crisp.
            for (int j = 0; j < 4; j++)
            {
                int n = (j + 1) % 4;
                V flat = j switch { 0 => V.UnitY, 1 => V.UnitX, 2 => -V.UnitY, _ => -V.UnitX };
                mb.AddVertex(ring[j], flat, new(j / 4f, f), footBone, 1 - toe, toeBone, toe);
                mb.AddVertex(ring[n], flat, new((j + 1) / 4f, f), footBone, 1 - toe, toeBone, toe);
            }
        }
        for (int k = 0; k + 1 < rows.Count; k++)
            for (int j = 0; j < 4; j++)
            {
                int a = first + k * 8 + j * 2, b = a + 8;
                mb.AddQuad(a, b, b + 1, a + 1);
            }
        int end = first + (rows.Count - 1) * 8;
        mb.AddQuad(first, first + 2, first + 4, first + 6);
        mb.AddQuad(end, end + 6, end + 4, end + 2);
        var seat = rows[Math.Min(rows.Count - 1, 4)];
        heel = new((seat.X0 + seat.X1) / 2, seat.Y, seat.Z);
    }
}
