namespace Studio;

// Where a brush or a decal meets a surface: the triangle, the place on it and the way it faces.
public readonly record struct PaintHit(int Triangle, V Point, V Normal, float A, float B, float C);

// Which pixels of a painted surface belong to which triangle, and how the triangles hang together.
// Brushes work in 3D: they find the triangles under them and colour the pixels of those, so a stroke
// runs on across a cut in the flat layout as if it were not there.
sealed class PaintMap
{
    // Pixels painted past the edge of each piece, so that blending between pixels never shows the bare picture at a cut.
    public const int Pad = 4;
    readonly Surface part;
    public readonly int W, H, Count;
    // Triangle number + 1 of each pixel, negative on the padding, 0 on the unused rest.
    public readonly int[] Owner;
    readonly bool[] edge;
    readonly int[] weld;
    readonly int[][] beside;
    public readonly int[] Body, Island;

    public PaintMap(Surface part, int w, int h)
    {
        this.part = part; W = w; H = h; Count = part.Indices.Length / 3;
        Owner = new int[w * h]; edge = new bool[Count];
        weld = PaintUnwrap.Weld(part.Original);
        for (int t = 0; t < Count; t++) Pixels(t, 0, (i, _, _, _) => { if (Owner[i] == 0) Owner[i] = t + 1; });
        var ring = new List<int>();
        for (int i = 0; i < Owner.Length; i++) if (Owner[i] > 0 && (Open(i, 1) || Open(i, -1) || Open(i, w) || Open(i, -w))) ring.Add(i);
        int[] steps = [1, -1, w, -w];
        for (int round = 0; round < Pad && ring.Count > 0; round++)
        {
            var next = new List<int>();
            foreach (int i in ring)
                foreach (int step in steps)
                    if (Open(i, step)) { int t = Math.Abs(Owner[i]); Owner[i + step] = -t; edge[t - 1] = true; next.Add(i + step); }
            ring = next;
        }

        var edges = new Dictionary<(int, int), List<int>>(Count * 2);
        beside = new int[Count][];
        for (int t = 0; t < Count; t++)
            for (int k = 0; k < 3; k++) (edges.TryGetValue(Edge(t, k), out var list) ? list : edges[Edge(t, k)] = new(2)).Add(t);
        for (int t = 0; t < Count; t++) beside[t] = Enumerable.Range(0, 3).SelectMany(k => edges[Edge(t, k)]).Where(o => o != t).Distinct().ToArray();
        Body = Groups((t, o) => true);
        var flat = new Dictionary<(int, int, int), int>();
        var spot = new int[part.Uv.Length];
        for (int i = 0; i < spot.Length; i++)
        {
            var key = (weld[i], (int)MathF.Round(part.Uv[i].X * 8192), (int)MathF.Round(part.Uv[i].Y * 8192));
            if (!flat.TryGetValue(key, out spot[i])) flat[key] = spot[i] = i;
        }
        Island = Groups((t, o) => Enumerable.Range(0, 3).Count(k => Enumerable.Range(0, 3).Any(j => spot[part.Indices[t * 3 + k]] == spot[part.Indices[o * 3 + j]])) >= 2);
        N = new V[Count]; middle = new V[Count]; reach = new float[Count]; mark = new int[Count];
        rest = new (V, float)[Count];
        for (int t = 0; t < Count; t++)
        {
            V a = part.Original[part.Indices[t * 3]], b = part.Original[part.Indices[t * 3 + 1]], c = part.Original[part.Indices[t * 3 + 2]], m = (a + b + c) / 3;
            rest[t] = (m, MathF.Sqrt(MathF.Max(V.DistanceSquared(a, m), MathF.Max(V.DistanceSquared(b, m), V.DistanceSquared(c, m)))));
        }
        Pose();
    }
    bool Open(int i, int step)
    {
        int to = i + step;
        return to >= 0 && to < Owner.Length && Owner[to] == 0 && (step is not (1 or -1) || to / W == i / W);
    }
    (int, int) Edge(int t, int k)
    {
        int a = weld[part.Indices[t * 3 + k]], b = weld[part.Indices[t * 3 + (k + 1) % 3]];
        return a < b ? (a, b) : (b, a);
    }
    int[] Groups(Func<int, int, bool> joined)
    {
        var group = new int[Count]; int groups = 0;
        var queue = new Stack<int>();
        for (int s = 0; s < Count; s++)
        {
            if (group[s] != 0) continue;
            group[s] = ++groups; queue.Push(s);
            while (queue.TryPop(out int t)) foreach (int o in beside[t]) if (group[o] == 0 && joined(t, o)) { group[o] = groups; queue.Push(o); }
        }
        return group;
    }

    // Calls back with every pixel of a triangle and where on it the pixel lies. With padding, also the
    // pixels just outside that belong to this triangle, held at its edge.
    public void Pixels(int t, int pad, Action<int, float, float, float> pixel)
    {
        Vector2 size = new(W, H), a = part.Uv[part.Indices[t * 3]] * size, b = part.Uv[part.Indices[t * 3 + 1]] * size, c = part.Uv[part.Indices[t * 3 + 2]] * size;
        float det = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
        if (!(MathF.Abs(det) > 1e-7f)) return;
        if (!edge[t]) pad = 0;
        float inv = 1 / det;
        int left = (int)MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X))) - pad, right = (int)MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X))) + pad;
        int top = (int)MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y))) - pad, bottom = (int)MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, c.Y))) + pad;
        // A layout that runs on for many pictures' widths is no layout.
        if ((long)(right - left) * (bottom - top) > 4L * W * H) return;
        for (int y = top; y < bottom; y++)
            for (int x = left; x < right; x++)
            {
                float qx = x + .5f - a.X, qy = y + .5f - a.Y;
                float wb = (qx * (c.Y - a.Y) - (c.X - a.X) * qy) * inv, wc = ((b.X - a.X) * qy - qx * (b.Y - a.Y)) * inv, wa = 1 - wb - wc;
                bool inside = wa >= -1e-4f && wb >= -1e-4f && wc >= -1e-4f;
                if (!inside && pad == 0) continue;
                int i = (uint)x < (uint)W && (uint)y < (uint)H ? y * W + x : ((y % H + H) % H) * W + (x % W + W) % W;
                if (!inside)
                {
                    if (Owner[i] != -(t + 1)) continue;
                    wa = MathF.Max(0, wa); wb = MathF.Max(0, wb); wc = MathF.Max(0, wc);
                    float sum = 1 / (wa + wb + wc); wa *= sum; wb *= sum; wc *= sum;
                }
                pixel(i, wa, wb, wc);
            }
    }

    // Copies the surface's own picture into the new layout.
    public void Bake(int[] to, Surface made) => Parallel.For(0, Count, t => Bake(t, to, made, false));
    // Copies paint into a layout where places may share pixels. The strongest paint wins, or bare places would wipe it out.
    public void BakePaint(int[] to, Surface made) { for (int t = 0; t < Count; t++) Bake(t, to, made, true); }
    void Bake(int t, int[] to, Surface made, bool strongest)
    {
        // Doubled points keep their picture through the triangle's old corners.
        Vector2 a = made.Uv[made.Indices[t * 3]], b = made.Uv[made.Indices[t * 3 + 1]], c = made.Uv[made.Indices[t * 3 + 2]];
        bool clear = made.Alpha != "OPAQUE";
        Pixels(t, Pad, (i, wa, wb, wc) =>
        {
            // Pixels on an edge belong to two triangles. The same one colours them every time.
            if (!strongest && Math.Abs(Owner[i]) != t + 1) return;
            var uv = a * wa + b * wb + c * wc;
            int got = clear ? AnimeShader.SampleBilinearAlphaAware(made, uv) : AnimeShader.SampleBilinear(made, uv);
            if (!strongest || got >>> 24 > to[i] >>> 24) to[i] = got;
        });
    }

    // The posed triangles: which way they face, their middle and how far they reach from it.
    public readonly V[] N;
    readonly V[] middle; readonly float[] reach; readonly (V Middle, float Reach)[] rest;
    readonly int[] mark; int stamp;
    public void Pose()
    {
        for (int t = 0; t < Count; t++)
        {
            var (a, b, c) = Corners(t);
            V n = V.Cross(b - a, c - a), m = (a + b + c) / 3;
            // Triangles wound the other way still face where the shading says.
            if (V.Dot(n, Mean(t)) < 0) n = -n;
            N[t] = n.LengthSquared() > 1e-20f ? V.Normalize(n) : Mean(t);
            middle[t] = m;
            reach[t] = MathF.Sqrt(MathF.Max(V.DistanceSquared(a, m), MathF.Max(V.DistanceSquared(b, m), V.DistanceSquared(c, m))));
        }
    }
    V Mean(int t) => part.Directions[part.Indices[t * 3]] + part.Directions[part.Indices[t * 3 + 1]] + part.Directions[part.Indices[t * 3 + 2]];
    public (V A, V B, V C) Corners(int t) => (part.World[part.Indices[t * 3]], part.World[part.Indices[t * 3 + 1]], part.World[part.Indices[t * 3 + 2]]);
    public (V A, V B, V C) AtRest(int t) => (part.Original[part.Indices[t * 3]], part.Original[part.Indices[t * 3 + 1]], part.Original[part.Indices[t * 3 + 2]]);
    PaintHit Hit(int t, float a, float b, float c)
    {
        var (pa, pb, pc) = Corners(t);
        V n = part.Directions[part.Indices[t * 3]] * a + part.Directions[part.Indices[t * 3 + 1]] * b + part.Directions[part.Indices[t * 3 + 2]] * c;
        n = n.LengthSquared() > 1e-10f ? V.Normalize(n) : N[t];
        return new(t, pa * a + pb * b + pc * c, V.Dot(n, N[t]) > .2f ? n : N[t], a, b, c);
    }

    // The nearest place on the surface. Where two sheets lie close together, the one that faces the eye wins.
    public PaintHit? Nearest(V p, float within, V? eye = null)
    {
        int best = -1; float least = within; (float, float, float) spot = default;
        for (int t = 0; t < Count; t++)
        {
            if (V.Distance(p, middle[t]) - reach[t] > least) continue;
            var (a, b, c) = Corners(t);
            var w = Closest(p, a, b, c);
            float d = V.Distance(p, a * w.A + b * w.B + c * w.C) + (eye is { } e && V.Dot(N[t], e) < 0 ? part.TwoSided ? .0005f : .01f : 0);
            if (d < least) { least = d; best = t; spot = w; }
        }
        return best < 0 ? null : Hit(best, spot.Item1, spot.Item2, spot.Item3);
    }

    // The first place a straight look from outside meets.
    public PaintHit? Look(V from, V along)
    {
        int best = -1; float least = float.MaxValue; (float, float, float) spot = default;
        for (int t = 0; t < Count; t++)
        {
            V to = middle[t] - from; float ahead = V.Dot(to, along);
            if ((to - along * ahead).LengthSquared() > reach[t] * reach[t] || ahead - reach[t] > least) continue;
            if (!part.TwoSided && V.Dot(N[t], along) >= 0) continue;
            var (a, b, c) = Corners(t);
            V e1 = b - a, e2 = c - a, p = V.Cross(along, e2); float det = V.Dot(e1, p);
            if (MathF.Abs(det) < 1e-14f) continue;
            V s = from - a; float u = V.Dot(s, p) / det; V q = V.Cross(s, e1); float v = V.Dot(along, q) / det, d = V.Dot(e2, q) / det;
            if (u < 0 || v < 0 || u + v > 1 || d < 0 || d >= least) continue;
            least = d; best = t; spot = (1 - u - v, u, v);
        }
        return best < 0 ? null : Hit(best, spot.Item1, spot.Item2, spot.Item3);
    }

    // The place across the body from this one. It is found on the unposed character, so it is right in any pose.
    public PaintHit? Opposite(PaintHit hit, float within)
    {
        var (a, b, c) = AtRest(hit.Triangle);
        V p = a * hit.A + b * hit.B + c * hit.C; p.X = -p.X;
        int best = -1; float least = within; (float, float, float) spot = default;
        for (int t = 0; t < Count; t++)
        {
            if (V.Distance(p, rest[t].Middle) - rest[t].Reach > least) continue;
            var (ra, rb, rc) = AtRest(t);
            var w = Closest(p, ra, rb, rc);
            float d = V.Distance(p, ra * w.A + rb * w.B + rc * w.C);
            if (d < least) { least = d; best = t; spot = w; }
        }
        return best < 0 ? null : Hit(best, spot.Item1, spot.Item2, spot.Item3);
    }

    // The place shown at a spot on the flat picture.
    public PaintHit? AtFlat(float x, float y)
    {
        int px = (int)MathF.Floor(x), py = (int)MathF.Floor(y);
        if (px < 0 || py < 0 || px >= W || py >= H || Owner[py * W + px] is not (not 0 and var owner)) return null;
        int t = Math.Abs(owner) - 1; PaintHit? found = null;
        Pixels(t, Pad, (i, a, b, c) => { if (i == py * W + px) found = Hit(t, a, b, c); });
        return found;
    }
    public Vector2 Flat(PaintHit hit) => (part.Uv[part.Indices[hit.Triangle * 3]] * hit.A + part.Uv[part.Indices[hit.Triangle * 3 + 1]] * hit.B + part.Uv[part.Indices[hit.Triangle * 3 + 2]] * hit.C) * new Vector2(W, H);

    // The triangles a round brush reaches: those joined to the one it stands on without leaving the
    // brush or turning away from it, which keeps it off the far side of a sleeve, the inside of a
    // mouth, or the arm lying next to the body. Separate pieces nearby (the next lock of hair) count
    // when they face the brush and lie at about the same depth.
    public List<int> Under(PaintHit hit, float radius)
    {
        var found = new List<int>(); var near = new List<int>();
        int joined = ++stamp, candidate = ++stamp;
        for (int t = 0; t < Count; t++)
        {
            float far = radius + reach[t];
            if (V.DistanceSquared(hit.Point, middle[t]) > far * far) continue;
            var (a, b, c) = Corners(t); var w = Closest(hit.Point, a, b, c); V at = a * w.A + b * w.B + c * w.C;
            if (t != hit.Triangle && (V.DistanceSquared(at, hit.Point) >= radius * radius || V.Dot(N[t], hit.Normal) <= 0)) continue;
            mark[t] = candidate; near.Add(t);
            if (Body[t] != Body[hit.Triangle] && V.Dot(N[t], hit.Normal) > .2f && MathF.Abs(V.Dot(at - hit.Point, hit.Normal)) < radius * .5f) found.Add(t);
        }
        var next = new Stack<int>(); next.Push(hit.Triangle); mark[hit.Triangle] = joined;
        while (next.TryPop(out int t))
        {
            found.Add(t);
            foreach (int o in beside[t]) if (mark[o] == candidate) { mark[o] = joined; next.Push(o); }
        }
        return found;
    }

    // Unrolls the surface around a place, the way a sticker lies on it: every point within reach gets
    // its position on the sticker by walking outwards from the middle along the surface.
    public Dictionary<int, Vector2> Unroll(PaintHit hit, V across, float distance)
    {
        corners ??= CornerLinks();
        var flat = new Dictionary<int, Vector2>(); var side = new Dictionary<int, V>(); var length = new Dictionary<int, float>();
        V Facing(int w) => facing.TryGetValue(w, out var n) ? n : hit.Normal;
        facing.Clear();
        for (int i = 0; i < weld.Length; i++) facing[weld[i]] = facing.GetValueOrDefault(weld[i]) + part.Directions[i];
        foreach (int w in facing.Keys.ToArray()) facing[w] = facing[w].LengthSquared() > 1e-10f ? V.Normalize(facing[w]) : hit.Normal;
        static V Turn(V v, V from, V to)
        {
            V axis = V.Cross(from, to); float dot = V.Dot(from, to);
            if (dot < -.999f) return v;
            return v + V.Cross(axis, v) + V.Cross(axis, V.Cross(axis, v)) / (1 + dot);
        }
        static Vector2 Lay(V d, V n, V t)
        {
            V on = d - n * V.Dot(n, d); float size = on.Length();
            if (size < 1e-9f) return default;
            on *= d.Length() / size;
            return new(V.Dot(on, t), V.Dot(on, V.Cross(n, t)));
        }
        var queue = new PriorityQueue<int, float>();
        for (int k = 0; k < 3; k++)
        {
            int w = weld[part.Indices[hit.Triangle * 3 + k]]; V d = part.World[w] - hit.Point;
            flat[w] = Lay(d, hit.Normal, across); side[w] = Turn(across, hit.Normal, Facing(w)); length[w] = d.Length();
            queue.Enqueue(w, length[w]);
        }
        var done = new HashSet<int>();
        while (queue.TryDequeue(out int w, out float far))
        {
            if (!done.Add(w)) continue;
            if (!flat.ContainsKey(w))
            {
                Vector2 sum = default; V turned = default; float total = 0;
                foreach (int o in corners[w])
                {
                    if (!done.Contains(o) || !flat.TryGetValue(o, out var from)) continue;
                    V d = part.World[w] - part.World[o], n = Facing(o) + Facing(w); n = n.LengthSquared() > 1e-6f ? V.Normalize(n) : Facing(o);
                    float share = 1 / MathF.Max(1e-6f, d.LengthSquared());
                    sum += (from + Lay(d, n, V.Normalize(Turn(side[o], Facing(o), n)))) * share; turned += Turn(side[o], Facing(o), Facing(w)) * share; total += share;
                }
                if (total <= 0) continue;
                flat[w] = sum / total; V along = turned - Facing(w) * V.Dot(turned, Facing(w));
                side[w] = along.LengthSquared() > 1e-10f ? V.Normalize(along) : across;
            }
            if (far > distance) continue;
            foreach (int o in corners[w])
                if (!done.Contains(o)) { float to = far + V.Distance(part.World[w], part.World[o]); if (!length.TryGetValue(o, out float known) || to < known) { length[o] = to; queue.Enqueue(o, to); } }
        }
        return flat;
    }
    readonly Dictionary<int, V> facing = [];
    Dictionary<int, int[]>? corners;
    Dictionary<int, int[]> CornerLinks()
    {
        var links = new Dictionary<int, HashSet<int>>();
        for (int t = 0; t < Count; t++)
            for (int k = 0; k < 3; k++)
            {
                int a = weld[part.Indices[t * 3 + k]];
                if (!links.TryGetValue(a, out var set)) links[a] = set = [];
                set.Add(weld[part.Indices[t * 3 + (k + 1) % 3]]); set.Add(weld[part.Indices[t * 3 + (k + 2) % 3]]);
            }
        return links.ToDictionary(l => l.Key, l => l.Value.ToArray());
    }
    public int Welded(int t, int k) => weld[part.Indices[t * 3 + k]];

    // Pixels per metre on one triangle.
    public float Fineness(int t)
    {
        Vector2 size = new(W, H), a = part.Uv[part.Indices[t * 3]] * size, b = part.Uv[part.Indices[t * 3 + 1]] * size - a, c = part.Uv[part.Indices[t * 3 + 2]] * size - a;
        var (pa, pb, pc) = Corners(t);
        float area = V.Cross(pb - pa, pc - pa).Length();
        return area > 1e-14f ? MathF.Sqrt(MathF.Abs(b.X * c.Y - c.X * b.Y) / area) : 0;
    }
    // How far a small move in space goes on the flat picture, in pixels.
    public Vector2 Shift(int t, V move)
    {
        Vector2 size = new(W, H), a = part.Uv[part.Indices[t * 3]] * size, b = part.Uv[part.Indices[t * 3 + 1]] * size - a, c = part.Uv[part.Indices[t * 3 + 2]] * size - a;
        var (pa, pb, pc) = Corners(t); V e1 = pb - pa, e2 = pc - pa;
        float aa = V.Dot(e1, e1), ab = V.Dot(e1, e2), bb = V.Dot(e2, e2), det = aa * bb - ab * ab, ma = V.Dot(move, e1), mb = V.Dot(move, e2);
        if (MathF.Abs(det) < 1e-20f) return default;
        return b * ((ma * bb - mb * ab) / det) + c * ((mb * aa - ma * ab) / det);
    }

    // The shares of the three corners at the place on the triangle that is nearest to a point.
    internal static (float A, float B, float C) Closest(V p, V a, V b, V c)
    {
        V ab = b - a, ac = c - a, ap = p - a;
        float d1 = V.Dot(ab, ap), d2 = V.Dot(ac, ap);
        if (d1 <= 0 && d2 <= 0) return (1, 0, 0);
        V bp = p - b; float d3 = V.Dot(ab, bp), d4 = V.Dot(ac, bp);
        if (d3 >= 0 && d4 <= d3) return (0, 1, 0);
        float vc = d1 * d4 - d3 * d2;
        if (vc <= 0 && d1 >= 0 && d3 <= 0) { float v = d1 == d3 ? 0 : d1 / (d1 - d3); return (1 - v, v, 0); }
        V cp = p - c; float d5 = V.Dot(ab, cp), d6 = V.Dot(ac, cp);
        if (d6 >= 0 && d5 <= d6) return (0, 0, 1);
        float vb = d5 * d2 - d1 * d6;
        if (vb <= 0 && d2 >= 0 && d6 <= 0) { float w = d2 == d6 ? 0 : d2 / (d2 - d6); return (1 - w, 0, w); }
        float va = d3 * d6 - d5 * d4;
        if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0) { float w = (d4 - d3) / (d4 - d3 + (d5 - d6)); return (0, 1 - w, w); }
        float sum = va + vb + vc;
        return sum == 0 ? (1, 0, 0) : (va / sum, vb / sum, vc / sum);
    }
}

public sealed record PaintBrush
{
    public static readonly string[] Kinds = ["brush", "soft", "eraser", "smudge", "blur"];
    public string Kind { get; init; } = "brush";
    public int Color { get; init; }
    // Size is the width of the brush in metres, or in pixels of the picture on the flat view.
    public float Size { get; init; } = .02f;
    public float Hardness { get; init; } = .7f;
    public float Opacity { get; init; } = 1;
    public bool Mirror { get; init; }
    public bool PressureSize { get; init; } = true;
    public bool PressureOpacity { get; init; }
}

// One stroke, from pressing the pen down to lifting it. Dabs that overlap within it never add up to
// more than its opacity, because every pixel remembers the most it has been covered.
sealed class PaintStroke
{
    readonly Rig rig; readonly Scene scene; readonly SurfacePaint paint; readonly PaintLayer layer; readonly PaintState state; readonly PaintBrush brush;
    readonly int[]? before; readonly int[] work; readonly ushort[] cover; readonly PaintMix.Sheet[] sheets;
    readonly List<int> touched = [];
    readonly List<(int Pixel, float Amount, float X, float Y)> moved = [];
    readonly V?[] last = new V?[2];
    Vector2? lastFlat;
    public bool Changed { get; private set; }
    public PaintState State => state;

    public PaintStroke(Scene scene, Rig rig, SurfacePaint paint, PaintLayer layer, PaintBrush brush)
    {
        this.rig = rig; this.scene = scene; this.paint = paint; this.layer = layer; this.brush = brush;
        state = rig.PaintOf(paint.Surface) ?? throw new InvalidOperationException(rig.PaintProblems.GetValueOrDefault(paint.Surface) ?? $"\"{paint.Surface}\" cannot be painted.");
        state.Map.Pose();
        before = layer.Pixels(paint.W, paint.H);
        work = before == null ? new int[paint.W * paint.H] : (int[])before.Clone();
        cover = new ushort[work.Length];
        sheets = PaintMix.Sheets(paint, layer, work);
    }

    // How strongly a brush covers at a share of its radius from the middle.
    internal static float Falloff(PaintBrush brush, float t, float pixel)
    {
        if (t >= 1) return 0;
        if (brush.Kind is "soft" or "smudge" or "blur") { float s = 1 - t * t; return s * s; }
        // Even the hardest edge is softened over a pixel and a half, or it would look like stairs.
        float hard = MathF.Max(0, MathF.Min(brush.Hardness, 1 - 1.5f * pixel));
        return t <= hard ? 1 : 1 - AnimeShader.SmoothStep(hard, 1, t);
    }

    float Strength(float pressure) => brush.Opacity * (brush.PressureOpacity ? Math.Clamp(pressure, 0, 1) : 1);
    float Radius(float pressure) => brush.Size / 2 * (brush.PressureSize ? .2f + .8f * Math.Clamp(pressure, 0, 1) : 1);

    // Paints where a point in space touches the surface. Returns false when it is not near enough.
    public bool Dab(V point, float pressure = 1, V? eye = null)
    {
        if (state.Map.Nearest(point, MathF.Max(.01f, brush.Size / 2), eye) is not { } hit) return false;
        Dab(hit, pressure); return true;
    }
    public void Dab(PaintHit hit, float pressure = 1)
    {
        // Dabs that are even on the screen lie far apart where the surface slopes away from the viewer.
        // Fill such gaps along the surface, unless the pen has jumped to another place altogether.
        if (before3 is { } from)
        {
            float gap = V.Distance(from.Point, hit.Point), step = MathF.Max(.0004f, Radius(MathF.Min(pressure, pressed)) * .25f);
            if (gap > step * 1.5f && gap < MathF.Max(.02f, brush.Size * 2))
            {
                int steps = Math.Min(60, (int)(gap / step));
                for (int i = 1; i < steps; i++)
                {
                    float t = (float)i / steps;
                    if (state.Map.Nearest(V.Lerp(from.Point, hit.Point, t), step + gap * .5f, V.Lerp(from.Normal, hit.Normal, t)) is { } between) Both(between, pressed + (pressure - pressed) * t);
                }
            }
        }
        before3 = hit; pressed = pressure;
        Both(hit, pressure);
        Show();
    }
    PaintHit? before3; float pressed = 1;
    // Starts a new line within the same stroke, after the pen left the surface.
    public void Lift() { before3 = null; last[0] = last[1] = null; lastFlat = null; }
    void Both(PaintHit hit, float pressure)
    {
        One(hit, pressure, 0);
        if (brush.Mirror && state.Map.Opposite(hit, MathF.Max(.02f, brush.Size / 2)) is { } other) One(other, pressure, 1);
    }

    void One(PaintHit hit, float pressure, int side)
    {
        float radius = Radius(pressure), strength = Strength(pressure), per = 1 / radius;
        V move = last[side] is { } from ? hit.Point - from : default; last[side] = hit.Point;
        var near = state.Map.Under(hit, radius);
        // A wide brush covers millions of pixels. Several threads work out how much of each, every one on its own
        // run of triangles, and the runs are put together in order, so the result does not depend on the threads.
        int runs = near.Count < 64 ? 1 : Math.Min(near.Count / 16, Environment.ProcessorCount * 4);
        var found = new List<(int Pixel, float Amount, float X, float Y)>[runs];
        void Run(int run)
        {
            var list = found[run] = [];
            for (int n = (int)((long)near.Count * run / runs), end = (int)((long)near.Count * (run + 1) / runs); n < end; n++)
            {
                int t = near[n];
                var (a, b, c) = state.Map.Corners(t);
                // Fade out where the surface turns away, instead of ending in a jagged row of triangles.
                float turned = t == hit.Triangle ? 1 : AnimeShader.SmoothStep(0, .3f, V.Dot(state.Map.N[t], hit.Normal));
                float fine = state.Map.Fineness(t);
                float pixel = fine > 0 ? per / fine : 0;
                Vector2 shift = brush.Kind == "smudge" ? state.Map.Shift(t, move) : new(brush.Kind == "blur" ? Math.Clamp(radius * fine / 8, 1, 5) : 0, 0);
                state.Map.Pixels(t, PaintMap.Pad, (i, wa, wb, wc) =>
                {
                    float d = V.Distance(a * wa + b * wb + c * wc, hit.Point) * per;
                    if (d < 1) list.Add((i, Falloff(brush, d, pixel) * turned * strength, shift.X, shift.Y));
                });
            }
        }
        if (runs == 1) Run(0); else Parallel.For(0, runs, Run);
        if (brush.Kind is "smudge" or "blur")
        {
            foreach (var list in found) moved.AddRange(list);
            Slide();
            return;
        }
        int first = touched.Count;
        foreach (var list in found) foreach (var (i, amount, _, _) in list) Cover(i, amount);
        Settle(first);
    }

    // Paints straight on the flat picture. Position and size are in pixels.
    public void Flat(Vector2 at, float pressure = 1)
    {
        float radius = MathF.Max(.5f, Radius(pressure)), strength = Strength(pressure);
        Vector2 move = lastFlat is { } from ? at - from : default; lastFlat = at;
        bool sliding = brush.Kind is "smudge" or "blur"; int first = touched.Count;
        for (int y = Math.Max(0, (int)(at.Y - radius)); y <= Math.Min(paint.H - 1, (int)(at.Y + radius)); y++)
            for (int x = Math.Max(0, (int)(at.X - radius)); x <= Math.Min(paint.W - 1, (int)(at.X + radius)); x++)
            {
                float amount = Falloff(brush, Vector2.Distance(new(x + .5f, y + .5f), at) / radius, 1 / radius) * strength;
                if (amount <= 0) continue;
                if (sliding) moved.Add((y * paint.W + x, amount, brush.Kind == "blur" ? Math.Clamp(radius / 8, 1, 5) : move.X, move.Y)); else Cover(y * paint.W + x, amount);
            }
        if (sliding) Slide(); else Settle(first);
        Show();
    }

    // Colours one pixel, for fills and pictures.
    internal void Put(int i, int rgb, float amount)
    {
        work[i] = PaintMix.Over(before == null ? 0 : before[i], rgb, amount, layer.Lock); touched.Add(i);
    }

    // Notes how much of a pixel is covered. Settle then colours the ones noted since "first".
    void Cover(int i, float amount)
    {
        ushort now = (ushort)(Math.Clamp(amount, 0, 1) * 65535 + .5f);
        if (now <= cover[i]) return;
        cover[i] = now; touched.Add(i);
    }
    void Settle(int first) => Many(first, i =>
    {
        int old = before == null ? 0 : before[i]; float a = cover[i] / 65535f;
        if (brush.Kind != "eraser") work[i] = PaintMix.Over(old, brush.Color, a, layer.Lock);
        else if (!layer.Lock) { int left = (int)((old >>> 24) * (1 - a) + .5f); work[i] = left == 0 ? 0 : left << 24 | old & 0xffffff; }
    });
    // A pixel can be in the list twice. It comes out the same both times.
    void Many(int first, Action<int> pixel)
    {
        const int each = 4096; int count = touched.Count - first;
        if (count <= each * 2) { for (int n = first; n < touched.Count; n++) pixel(touched[n]); return; }
        Parallel.For(0, (count + each - 1) / each, run =>
        {
            for (int n = first + run * each, end = Math.Min(touched.Count, n + each); n < end; n++) pixel(touched[n]);
        });
    }

    // Smudge drags the paint along with the brush; blur evens it out with what is around it.
    void Slide()
    {
        var result = new int[moved.Count];
        bool blur = brush.Kind == "blur"; int w = paint.W, h = paint.H; var owner = state.Map.Owner;
        Parallel.For(0, moved.Count, n =>
        {
            var (i, amount, sx, sy) = moved[n];
            int x = i % w, y = i / w;
            Vector4 sum = default; float total = 0;
            void Take(float px, float py, float share)
            {
                int qx = (int)MathF.Floor(px), qy = (int)MathF.Floor(py);
                if (qx < 0 || qy < 0 || qx >= w || qy >= h || owner[qy * w + qx] == 0 && owner[i] != 0) return;
                int c = work[qy * w + qx]; float a = (c >>> 24) * share;
                sum += new Vector4((c >> 16 & 255) * a, (c >> 8 & 255) * a, (c & 255) * a, a); total += share;
            }
            if (blur)
                for (int dy = -2; dy <= 2; dy++) for (int dx = -2; dx <= 2; dx++) Take(x + .5f + dx * sx, y + .5f + dy * sx, 1f / (1 + dx * dx + dy * dy));
            else
            {
                float px = x - sx, py = y - sy, fx = px - MathF.Floor(px), fy = py - MathF.Floor(py);
                px = MathF.Floor(px) + .5f; py = MathF.Floor(py) + .5f;
                Take(px, py, (1 - fx) * (1 - fy)); Take(px + 1, py, fx * (1 - fy)); Take(px, py + 1, (1 - fx) * fy); Take(px + 1, py + 1, fx * fy);
            }
            int old = work[i];
            if (total <= 0) { result[n] = old; return; }
            sum /= total;
            float oa = old >>> 24, share = amount;
            var mixed = Vector4.Lerp(new((old >> 16 & 255) * oa, (old >> 8 & 255) * oa, (old & 255) * oa, oa), sum, share);
            float alpha = mixed.W;
            if (alpha < .5f) { result[n] = layer.Lock ? old : 0; return; }
            int One(float v) => Math.Clamp((int)(v / alpha + .5f), 0, 255);
            result[n] = (layer.Lock ? old >>> 24 : (int)(alpha + .5f)) << 24 | One(mixed.X) << 16 | One(mixed.Y) << 8 | One(mixed.Z);
        });
        for (int n = 0; n < moved.Count; n++) if (work[moved[n].Pixel] != result[n]) { work[moved[n].Pixel] = result[n]; touched.Add(moved[n].Pixel); }
        moved.Clear();
    }

    // Mixes only the pixels the last dab changed.
    void Show()
    {
        if (touched.Count == 0) return;
        Changed = true;
        var shown = state.Shown; var under = state.Under; bool solid = state.Solid;
        Many(0, i => shown[i] = PaintMix.Pixel(under[i], sheets, i, solid));
        touched.Clear();
    }

    // Hands the picture to the layer. Until then the project does not know about the stroke.
    public void End()
    {
        Show();
        if (!Changed) return;
        layer.Set(work, paint.W, paint.H);
        state.Finish(rig.PaintKey(scene, paint, state.Part));
    }
    public void Cancel() { state.Key = ""; }
}

// Turns pointer positions into evenly spaced dabs on a smooth line. The pointer reports only so often,
// so a quick stroke arrives as a few points far apart.
public sealed class PaintPath(float steady = 0)
{
    readonly List<(Vector2 At, float Pressure)> points = [];
    Vector2 held; float pressed, left;
    public IEnumerable<(Vector2 At, float Pressure)> Start(Vector2 at, float pressure)
    {
        points.Clear(); points.Add((at, pressure)); held = at; pressed = pressure; left = 0;
        yield return (at, pressure);
    }
    // Steady hands: the brush follows the pointer on a short lead instead of copying every shake.
    public IEnumerable<(Vector2 At, float Pressure)> Move(Vector2 at, float pressure, float spacing)
    {
        float follow = 1 - Math.Clamp(steady, 0, .95f);
        held = Vector2.Lerp(held, at, follow); pressed += (pressure - pressed) * MathF.Max(follow, .3f);
        return Add(held, pressed, spacing);
    }
    // Catches up with the pointer.
    public List<(Vector2 At, float Pressure)> Finish(Vector2 at, float pressure, float spacing)
    {
        var rest = new List<(Vector2, float)>();
        if (points.Count > 0 && Vector2.Distance(points[^1].At, at) > .01f) rest.AddRange(Add(at, pressure, spacing));
        if (points.Count > 1) rest.AddRange(Walk((points[^2].At + points[^1].At) / 2, (points[^2].At * .25f + points[^1].At * .75f), points[^1].At, (points[^2].Pressure + points[^1].Pressure) / 2, points[^1].Pressure, spacing));
        points.Clear();
        return rest;
    }
    IEnumerable<(Vector2, float)> Add(Vector2 at, float pressure, float spacing)
    {
        points.Add((at, pressure));
        if (points.Count > 3) points.RemoveAt(0);
        // Bends run through the middles between points, with the points as handles, so there are no corners.
        var (b, a) = (points[^1], points[^2]);
        var mid = (a.At + b.At) / 2; float midPressure = (a.Pressure + b.Pressure) / 2;
        return points.Count == 2 ? Walk(a.At, (a.At + mid) / 2, mid, a.Pressure, midPressure, spacing)
            : Walk((points[0].At + a.At) / 2, a.At, mid, (points[0].Pressure + a.Pressure) / 2, midPressure, spacing);
    }
    IEnumerable<(Vector2, float)> Walk(Vector2 from, Vector2 bend, Vector2 to, float p0, float p1, float spacing)
    {
        spacing = MathF.Max(.25f, spacing);
        float length = Vector2.Distance(from, bend) + Vector2.Distance(bend, to);
        int steps = Math.Clamp((int)(length / MathF.Min(spacing, 2)) + 1, 1, 4000);
        var before = from;
        for (int i = 1; i <= steps; i++)
        {
            float t = (float)i / steps;
            var at = from * ((1 - t) * (1 - t)) + bend * (2 * t * (1 - t)) + to * (t * t);
            left += Vector2.Distance(before, at); before = at;
            if (left < spacing) continue;
            left = 0;
            yield return (at, p0 + (p1 - p0) * t);
        }
    }
}
