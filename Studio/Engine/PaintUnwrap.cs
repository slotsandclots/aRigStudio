using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Studio;

// Lays a surface out flat so that every place on it has pixels of its own.
// Some surfaces have no flat layout at all, and on others many parts share the same pixels (every
// lock of hair, both sides of a glove), so a mark painted once would show up everywhere. The layout
// made here is saved with the paint, which keeps old projects right even if this code changes.
public sealed class PaintUnwrap
{
    // The points that had to be doubled where the surface is cut open, by the point they copy.
    public int[] Extra = [];
    public int[]? Indices;
    public Vector2[] Uv = [];
    public string Shape = "", Id = "";

    static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes))[..16];
    static string ShapeOf(Surface made) => made.Vertices.Length + "-" + Hash(MemoryMarshal.AsBytes(made.Indices.AsSpan()));
    // False when the surface has other points or triangles than the ones that were laid out.
    public bool Fits(Surface made) => Uv.Length == made.Vertices.Length + Extra.Length && ShapeOf(made) == Shape && Extra.All(i => i < made.Vertices.Length) &&
        (Indices == null || Indices.Length == made.Indices.Length);

    public string Pack()
    {
        using var file = new MemoryStream();
        using (var z = new DeflateStream(file, CompressionLevel.Optimal, true))
        using (var w = new BinaryWriter(z))
        {
            w.Write(Shape); w.Write(Extra.Length); w.Write(Indices?.Length ?? 0); w.Write(Uv.Length);
            foreach (int i in Extra) w.Write(i);
            foreach (int i in Indices ?? []) w.Write(i);
            foreach (var uv in Uv) { w.Write(Short(uv.X)); w.Write(Short(uv.Y)); }
        }
        return Convert.ToBase64String(file.ToArray());
    }
    static ushort Short(float v) => (ushort)Math.Clamp((int)MathF.Round(v * 65535), 0, 65535);
    public static PaintUnwrap Unpack(string text)
    {
        var bytes = Convert.FromBase64String(text);
        using var r = new BinaryReader(new DeflateStream(new MemoryStream(bytes), CompressionMode.Decompress));
        // The length is looked at first: a damaged file could ask for any amount.
        int letters = r.Read7BitEncodedInt();
        if (letters is < 0 or > 200) throw new InvalidDataException("Damaged layout.");
        string shape = System.Text.Encoding.UTF8.GetString(r.ReadBytes(letters));
        int extra = r.ReadInt32(), indices = r.ReadInt32(), points = r.ReadInt32();
        if (extra < 0 || indices < 0 || points < 0 || points > 4_000_000 || extra > points || indices > 12_000_000 || indices % 3 != 0) throw new InvalidDataException("Damaged layout.");
        int[] Ints(int count, int below)
        {
            var list = new int[count];
            for (int i = 0; i < count; i++) if ((uint)(list[i] = r.ReadInt32()) >= (uint)below) throw new InvalidDataException("Damaged layout.");
            return list;
        }
        var made = new PaintUnwrap { Shape = shape, Id = Hash(bytes), Extra = Ints(extra, points - extra), Indices = indices == 0 ? null : Ints(indices, points), Uv = new Vector2[points] };
        for (int i = 0; i < points; i++) made.Uv[i] = new(r.ReadUInt16() / 65535f, r.ReadUInt16() / 65535f);
        return made;
    }

    // How a surface's own layout holds up for painting.
    public sealed record Report(bool Missing, float Shared, float Used, bool Outside)
    {
        // Paint would show up in more places than one, or would have next to no pixels.
        public bool Repeats => Shared > .3f;
        public bool Poor => Missing || Used < .1f;
    }
    public static Report Look(Surface made)
    {
        if (made.Uv.Length != made.Vertices.Length || made.Uv.Any(v => !float.IsFinite(v.X) || !float.IsFinite(v.Y))) return new(true, 0, 0, false);
        const int n = 384;
        var hits = new int[n * n]; long covered = 0, again = 0; bool outside = false;
        for (int t = 0; t + 2 < made.Indices.Length; t += 3)
        {
            Vector2 a = made.Uv[made.Indices[t]] * n, b = made.Uv[made.Indices[t + 1]] * n, c = made.Uv[made.Indices[t + 2]] * n;
            Fill(a, b, c, (x, y) =>
            {
                if (x < 0 || y < 0 || x >= n || y >= n) { outside = true; x = (x % n + n) % n; y = (y % n + n) % n; }
                if (hits[y * n + x]++ == 0) covered++; else again++;
            });
        }
        return new(false, covered == 0 ? 0 : (float)again / covered, (float)covered / (n * n), outside);
    }
    static void Fill(Vector2 a, Vector2 b, Vector2 c, Action<int, int> pixel)
    {
        float det = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
        if (MathF.Abs(det) < 1e-7f) return;
        var low = Vector2.Min(a, Vector2.Min(b, c)); var high = Vector2.Max(a, Vector2.Max(b, c));
        if ((high - low).LengthSquared() > 4e8f) return;
        for (int y = (int)MathF.Floor(low.Y); y <= high.Y; y++)
            for (int x = (int)MathF.Floor(low.X); x <= high.X; x++)
            {
                float qx = x + .5f - a.X, qy = y + .5f - a.Y;
                float wb = (qx * (c.Y - a.Y) - (c.X - a.X) * qy) / det, wc = ((b.X - a.X) * qy - qx * (b.Y - a.Y)) / det;
                if (wb >= 0 && wc >= 0 && wb + wc <= 1) pixel(x, y);
            }
    }

    // A picture size that gives a surface of this area a few pixels for every millimetre.
    public static int SizeFor(Surface made)
    {
        float area = 0;
        for (int t = 0; t + 2 < made.Indices.Length; t += 3)
            area += V.Cross(made.Original[made.Indices[t + 1]] - made.Original[made.Indices[t]], made.Original[made.Indices[t + 2]] - made.Original[made.Indices[t]]).Length() / 2;
        float side = MathF.Sqrt(area * 2) * 3000;
        return side <= 512 ? 512 : side <= 1024 ? 1024 : 2048;
    }

    sealed class Chart
    {
        public readonly List<int> Faces = [];
        public readonly List<Vector2> Corners = [];
        public Vector2 Size, At;
    }

    // Returns null when the surface moves with face shapes and would have to be cut apart: its shapes
    // are matched point by point, so its points have to stay as they are.
    public static PaintUnwrap? Build(Surface made, int size)
    {
        int count = made.Indices.Length / 3, n = made.Vertices.Length;
        if (count == 0) return null;
        var points = made.Original.Length == n ? made.Original : made.Vertices;
        V P(int t, int k) => points[made.Indices[t * 3 + k]];
        var charts = new List<Chart>();
        var left = new List<int>();
        bool hasUv = made.Uv.Length == n && made.Uv.All(v => float.IsFinite(v.X) && float.IsFinite(v.Y));
        if (!hasUv) left.AddRange(Enumerable.Range(0, count));
        else
        {
            // Pieces that are already flat on their own (one lock of hair, one glove panel) keep their
            // layout and only get a place and a true size, so nothing has to be cut.
            var root = Enumerable.Range(0, n).ToArray();
            int Root(int i) { while (root[i] != i) i = root[i] = root[root[i]]; return i; }
            for (int t = 0; t < count; t++) { root[Root(made.Indices[t * 3])] = Root(made.Indices[t * 3 + 1]); root[Root(made.Indices[t * 3 + 1])] = Root(made.Indices[t * 3 + 2]); }
            foreach (var piece in Enumerable.Range(0, count).GroupBy(t => Root(made.Indices[t * 3])))
            {
                var whole = piece.ToList();
                if (Keep(whole) is { } chart) { charts.Add(chart); continue; }
                if (made.Morphs.Length > 0) return null;
                // A lock of hair or a panel is often folded in half on its picture, front on back.
                // Opened along the fold, each half is flat and keeps the picture's own direction.
                foreach (bool back in new[] { false, true })
                    foreach (var half in Joined(whole.Where(t => Turned(t) < 0 == back).ToList(), made.Indices))
                        if (Keep(half) is { } side) charts.Add(side); else left.AddRange(half);
            }
        }
        Vector2 Uv(int t, int k) => made.Uv[made.Indices[t * 3 + k]];
        float Turned(int t) { Vector2 b = Uv(t, 1) - Uv(t, 0), c = Uv(t, 2) - Uv(t, 0); return b.X * c.Y - c.X * b.Y; }
        // The piece as it lies on its own picture, in true size, or null when it lies on itself or is squashed to nothing.
        Chart? Keep(List<int> faces)
        {
            double area = 0, across = 0, along = 0;
            foreach (int t in faces)
            {
                Vector2 b = Uv(t, 1) - Uv(t, 0), c = Uv(t, 2) - Uv(t, 0);
                V e1 = P(t, 1) - P(t, 0), e2 = P(t, 2) - P(t, 0);
                float det = Turned(t), size3 = V.Cross(e1, e2).Length() / 2;
                if (MathF.Abs(det) < 1e-10f || size3 <= 0) continue;
                area += size3; across += size3 * ((e1 * c.Y - e2 * b.Y) / det).LengthSquared(); along += size3 * ((e2 * b.X - e1 * c.X) / det).LengthSquared();
            }
            if (area <= 0) return null;
            var scale = new Vector2((float)Math.Sqrt(across / area), (float)Math.Sqrt(along / area));
            // A layout that starves part of the piece of pixels is worse than a fresh one.
            double starved = faces.Sum(t => { double size3 = V.Cross(P(t, 1) - P(t, 0), P(t, 2) - P(t, 0)).Length() / 2; return MathF.Abs(Turned(t)) / 2 * scale.X * scale.Y < size3 * .45 ? size3 : 0; });
            if (starved > area * .06) return null;
            var chart = new Chart();
            foreach (int t in faces) { chart.Faces.Add(t); for (int k = 0; k < 3; k++) chart.Corners.Add(Uv(t, k) * scale); }
            Settle(chart, false);
            return chart.Size.X > 0 && chart.Size.Y > 0 && chart.Size.X < 50 && chart.Size.Y < 50 && Overlap(chart) < .08f ? chart : null;
        }
        if (left.Count > 0)
        {
            if (made.Morphs.Length > 0) return null;
            charts.AddRange(Cut(made, points, left));
        }

        // Fill the square: the largest scale at which every piece still fits, on shelves from tall to low.
        const int gap = 8;
        var order = charts.OrderByDescending(c => c.Size.Y).ToArray();
        bool Fit(float scale)
        {
            float x = 2, y = 2, shelf = 0;
            foreach (var c in order)
            {
                float w = c.Size.X * scale + gap, h = c.Size.Y * scale + gap;
                if (w > size - 4) return false;
                if (x + w > size - 2) { x = 2; y += shelf; shelf = 0; }
                if (y + h > size - 2) return false;
                c.At = new(x + gap / 2, y + gap / 2);
                x += w; shelf = MathF.Max(shelf, h);
            }
            return true;
        }
        float lowScale = 0, highScale = 60000;
        if (!Fit(1e-3f)) return null;
        for (int i = 0; i < 40; i++) { float mid = (lowScale + highScale) / 2; if (Fit(mid)) lowScale = mid; else highScale = mid; }
        Fit(lowScale);

        var uv = new List<Vector2>(new Vector2[n]);
        var owner = new int[n]; Array.Fill(owner, -1);
        var extra = new List<int>(); var indices = (int[])made.Indices.Clone();
        for (int c = 0; c < charts.Count; c++)
        {
            var copies = new Dictionary<int, int>();
            for (int i = 0; i < charts[c].Faces.Count; i++)
                for (int k = 0; k < 3; k++)
                {
                    int corner = charts[c].Faces[i] * 3 + k, point = made.Indices[corner];
                    var spot = (charts[c].Corners[i * 3 + k] * lowScale + charts[c].At) / size;
                    spot = new(Short(spot.X) / 65535f, Short(spot.Y) / 65535f);
                    if (owner[point] < 0 || owner[point] == c) { owner[point] = c; uv[point] = spot; continue; }
                    if (!copies.TryGetValue(point, out int copy)) { copies[point] = copy = n + extra.Count; extra.Add(point); uv.Add(spot); }
                    indices[corner] = copy;
                }
        }
        return new() { Shape = ShapeOf(made), Extra = extra.ToArray(), Indices = extra.Count > 0 ? indices : null, Uv = uv.ToArray(), Id = "" };
    }

    // Moves a piece to the corner. Small ones are turned along their longest side and laid down, which
    // packs well. Large ones stay upright, so they can be recognised and painted on the flat picture.
    static void Settle(Chart c, bool turn, bool upright = false)
    {
        if (turn)
        {
            var mid = c.Corners.Aggregate(Vector2.Add) / c.Corners.Count;
            double xx = 0, yy = 0, xy = 0;
            foreach (var p in c.Corners) { var d = p - mid; xx += d.X * d.X; yy += d.Y * d.Y; xy += d.X * d.Y; }
            var (sin, cos) = MathF.SinCos((float)(-.5 * Math.Atan2(2 * xy, xx - yy)));
            for (int i = 0; i < c.Corners.Count; i++) { var p = c.Corners[i]; c.Corners[i] = new(p.X * cos - p.Y * sin, p.X * sin + p.Y * cos); }
        }
        var low = c.Corners.Aggregate(Vector2.Min); var high = c.Corners.Aggregate(Vector2.Max);
        bool lay = !upright && high.Y - low.Y > high.X - low.X;
        for (int i = 0; i < c.Corners.Count; i++) { var p = c.Corners[i] - low; c.Corners[i] = lay ? new(p.Y, high.X - low.X - p.X) : p; }
        c.Size = lay ? new(high.Y - low.Y, high.X - low.X) : high - low;
    }

    static List<List<int>> Joined(List<int> faces, int[] indices)
    {
        var root = new Dictionary<int, int>();
        int Root(int i) { if (!root.TryAdd(i, i)) while (root[i] != i) i = root[i] = root[root[i]]; return i; }
        foreach (int t in faces) { root[Root(indices[t * 3])] = Root(indices[t * 3 + 1]); root[Root(indices[t * 3 + 1])] = Root(indices[t * 3 + 2]); }
        return faces.GroupBy(t => Root(indices[t * 3])).Select(g => g.ToList()).ToList();
    }

    static float Overlap(Chart c)
    {
        const int n = 160;
        var hits = new bool[n * n]; int covered = 0, again = 0;
        var scale = new Vector2(n / MathF.Max(1e-6f, c.Size.X), n / MathF.Max(1e-6f, c.Size.Y)) * .9999f;
        for (int i = 0; i < c.Corners.Count; i += 3)
            Fill(c.Corners[i] * scale, c.Corners[i + 1] * scale, c.Corners[i + 2] * scale, (x, y) =>
            {
                if (x < 0 || y < 0 || x >= n || y >= n) return;
                if (hits[y * n + x]) again++; else { hits[y * n + x] = true; covered++; }
            });
        return covered == 0 ? 0 : (float)again / covered;
    }

    // Cuts the rest into pieces that face mostly one way and presses each one flat.
    static List<Chart> Cut(Surface made, V[] points, List<int> faces)
    {
        var charts = new List<Chart>();
        var weld = Weld(points);
        var edges = new Dictionary<(int, int), List<int>>();
        foreach (int t in faces)
            for (int k = 0; k < 3; k++)
            {
                int a = weld[made.Indices[t * 3 + k]], b = weld[made.Indices[t * 3 + (k + 1) % 3]];
                var key = a < b ? (a, b) : (b, a);
                (edges.TryGetValue(key, out var list) ? list : edges[key] = []).Add(t);
            }
        V Cross(int t) => V.Cross(points[made.Indices[t * 3 + 1]] - points[made.Indices[t * 3]], points[made.Indices[t * 3 + 2]] - points[made.Indices[t * 3]]);
        var free = faces.ToHashSet(); float whole = MathF.Max(1e-12f, faces.Sum(t => Cross(t).Length()));
        void Grow(IEnumerable<int> seeds, HashSet<int> open, float limit)
        {
            foreach (int seed in seeds)
            {
                if (!open.Contains(seed)) continue;
                V start = Cross(seed), sum = start;
                start = start.LengthSquared() > 0 ? V.Normalize(start) : V.UnitZ;
                var group = new List<int>();
                var next = new PriorityQueue<int, float>(); next.Enqueue(seed, 0);
                while (next.TryDequeue(out int t, out _))
                {
                    if (!open.Contains(t)) continue;
                    V c = Cross(t); float length = c.Length();
                    var mean = sum.LengthSquared() > 0 ? V.Normalize(sum) : start;
                    if (t != seed && length > 1e-12f && (V.Dot(c, mean) < limit * length || V.Dot(c, start) < (limit - .2f) * length)) continue;
                    open.Remove(t); group.Add(t); sum += c;
                    for (int k = 0; k < 3; k++)
                    {
                        int a = weld[made.Indices[t * 3 + k]], b = weld[made.Indices[t * 3 + (k + 1) % 3]];
                        foreach (int o in edges[a < b ? (a, b) : (b, a)])
                            if (open.Contains(o)) { V other = Cross(o); float far = other.Length(); next.Enqueue(o, far > 0 ? 1 - V.Dot(other, start) / far : 0); }
                    }
                }
                var up = sum.LengthSquared() > 0 ? V.Normalize(sum) : start;
                var side = V.Normalize(V.Cross(MathF.Abs(up.Y) < .9f ? V.UnitY : V.UnitX, up)); var over = V.Cross(up, side);
                var chart = new Chart();
                foreach (int t in group)
                {
                    chart.Faces.Add(t);
                    for (int k = 0; k < 3; k++) { var p = points[made.Indices[t * 3 + k]]; chart.Corners.Add(new(V.Dot(p, side), -V.Dot(p, over))); }
                }
                float share = group.Sum(t => Cross(t).Length()) / whole;
                Settle(chart, share < .06f, share >= .06f);
                // Something wound up on itself lies on its own shadow. Cut it into flatter pieces.
                if (limit < .9f && group.Count > 1 && Overlap(chart) > .02f) { Grow(group, group.ToHashSet(), limit < .7f ? .75f : .95f); continue; }
                charts.Add(chart);
            }
        }
        Grow(faces.OrderByDescending(t => Cross(t).LengthSquared()).ToArray(), free, .5f);
        return charts;
    }

    // Points in the same place count as one, whatever their number: seams and hard edges store them twice.
    internal static int[] Weld(V[] points)
    {
        var first = new Dictionary<(int, int, int), int>(points.Length);
        var weld = new int[points.Length];
        for (int i = 0; i < points.Length; i++)
        {
            var p = points[i];
            var key = ((int)MathF.Round(p.X * 50000), (int)MathF.Round(p.Y * 50000), (int)MathF.Round(p.Z * 50000));
            if (!first.TryGetValue(key, out weld[i])) first[key] = weld[i] = i;
        }
        return weld;
    }
}
