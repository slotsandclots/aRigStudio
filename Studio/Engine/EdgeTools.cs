namespace Studio;

// Tools that work on edges: follow a loop, bevel, bridge, fill a hole and dissolve. An edge is a pair
// of point numbers in either order. Everything is worked out first and handed to MeshCarry at the end,
// so a tool that cannot do its work says why and leaves the mesh as it was.
public sealed partial class Prop
{
    // The loop an edge belongs to, in walking order. Inside the mesh it runs straight on through points
    // where four edges meet. From an edge on the border it follows the whole border.
    // Two points that share no edge give an empty list.
    public List<(int, int)> EdgeLoop(int a, int b) => EdgeLoop(new EdgeMap(this), a, b);
    // Every loop that these edges are part of, each followed once.
    public HashSet<(int, int)> EdgeLoops(IEnumerable<(int, int)> edges)
    {
        var map = new EdgeMap(this); var all = new HashSet<(int, int)>();
        foreach (var (a, b) in edges) if (!all.Contains(UnorderedEdge(a, b))) all.UnionWith(EdgeLoop(map, a, b));
        return all;
    }
    // True when the edge is on the rim of a hole or the border of a sheet.
    public bool OnBorder(int a, int b) => Faces.Sum(f => Enumerable.Range(0, f.Length).Count(k => UnorderedEdge(f[k], f[(k + 1) % f.Length]) == UnorderedEdge(a, b))) == 1;
    List<(int, int)> EdgeLoop(EdgeMap map, int a, int b)
    {
        int uses = map.Uses(a, b);
        if (uses == 0) return [];
        if (uses > 2) return [UnorderedEdge(a, b)];
        var seen = new HashSet<(int, int)> { UnorderedEdge(a, b) };
        List<(int, int)> Walk(int from, int at)
        {
            var found = new List<(int, int)>();
            while ((uses == 1 ? map.NextOnBorder(from, at) : map.StraightOn(from, at)) is int to && seen.Add(UnorderedEdge(at, to)))
            {
                found.Add(UnorderedEdge(at, to));
                (from, at) = (at, to);
            }
            return found;
        }
        var ahead = Walk(a, b); var behind = Walk(b, a);
        behind.Reverse();
        return [.. behind, UnorderedEdge(a, b), .. ahead];
    }

    // Edges whose two faces meet at more than this angle. Flat ground is 0, a cube's edges are 90.
    public List<(int, int)> SharpEdges(float degrees = 30)
    {
        var map = new EdgeMap(this);
        var normals = Enumerable.Range(0, Faces.Count).Select(i => OutlineMath.Direction(Faces[i].Select(v => Points[v]).ToArray())).ToArray();
        float limit = MathF.Cos(Math.Clamp(degrees, 0, 180) * MathF.PI / 180) - 1e-6f;
        var sharp = new List<(int, int)>();
        foreach (var (edge, sides) in map.Edges)
        {
            if (sides.Count != 2) continue;
            V n = normals[sides[0].Face], m = normals[sides[1].Face];
            if (n != default && m != default && V.Dot(n, m) < limit) sharp.Add(edge);
        }
        return sharp;
    }

    // Cuts the chosen edges off at an angle, or round with more than one segment. "width" is how far
    // the cut reaches into the faces on each side, and the answer is the width that fitted.
    public float BevelEdges(IEnumerable<(int, int)> edges, float width, int segments = 1) =>
        new EdgeBevel(this, edges, Math.Clamp(segments, 1, 8)).Run(width);

    // Joins two open borders, or two strings of border edges, with a band of new faces.
    public int Bridge(IEnumerable<(int, int)> edges)
    {
        var chosen = edges.Select(e => UnorderedEdge(e.Item1, e.Item2)).ToHashSet();
        var map = new EdgeMap(this);
        foreach (var (a, b) in chosen)
        {
            int uses = map.Uses(a, b);
            if (uses == 0) throw new InvalidOperationException($"There is no edge between points {a} and {b}.");
            if (uses != 1) throw new InvalidOperationException($"Edge {a}-{b} is not on an open border. Bridge joins open borders; to join closed parts choose two faces instead.");
        }
        var strings = EdgeBridge.Strings(chosen);
        if (strings.Count != 2 || strings[0].Closed != strings[1].Closed)
            throw new InvalidOperationException(strings.Count == 2
                ? "One of the borders is closed and the other is open. Choose two whole holes, or two open strings of edges."
                : $"Bridge needs exactly two separate borders, and this selection has {strings.Count}.");
        // The band runs along each edge the opposite way to the face already there.
        var rims = strings.ConvertAll(s =>
        {
            int n = s.Closed ? s.Points.Count : s.Points.Count - 1, against = 0;
            for (int i = 0; i < n; i++) if (!map.Runs(s.Points[i], s.Points[(i + 1) % s.Points.Count])) against++;
            if (against != 0 && against != n) throw new InvalidOperationException("Some faces along this border are inside out. Flip them first so they all face the same way.");
            var points = s.Points.ToArray();
            if (against == 0) Array.Reverse(points);
            return points;
        });
        return new EdgeBridge(this, map, []).Join(rims[0], rims[1], strings[0].Closed);
    }

    // Takes out two separate groups of faces and joins their outlines: a tunnel through one body,
    // or a tube between two.
    public int BridgeFaces(IEnumerable<int> faces)
    {
        var gone = faces.ToHashSet();
        if (gone.Any(i => i < 0 || i >= Faces.Count)) throw new InvalidOperationException($"This mesh has faces 0 to {Faces.Count - 1}.");
        var regions = Regions(gone);
        if (regions.Count != 2)
            throw new InvalidOperationException(regions.Count < 2
                ? "Choose two groups of faces that don't touch each other. These all touch."
                : $"Choose exactly two groups of faces. This selection has {regions.Count} separate ones.");
        var map = new EdgeMap(this);
        var rims = regions.ConvertAll(region =>
        {
            var inside = region.ToHashSet(); var next = new Dictionary<int, int>();
            foreach (int fi in region)
            {
                var f = Faces[fi];
                for (int k = 0; k < f.Length; k++)
                {
                    int a = f[k], b = f[(k + 1) % f.Length];
                    var sides = map.Edges[UnorderedEdge(a, b)];
                    if (sides.Count > 2 || sides.Count == 2 && sides[0].Out == sides[1].Out) throw EdgeMap.Odd(a);
                    if (sides.Count(s => inside.Contains(s.Face)) == 2) continue;
                    if (!next.TryAdd(a, b)) throw new InvalidOperationException($"The outline of a group touches itself at point {a}. Choose a group with one plain outline.");
                }
            }
            if (next.Count == 0) throw new InvalidOperationException("One of the groups is a whole closed body, so it has no outline to join.");
            var rim = new List<int>(); int at = next.Keys.First();
            while (rim.Count < next.Count && next.TryGetValue(at, out int to) && !(rim.Count > 0 && at == rim[0])) { rim.Add(at); at = to; }
            if (rim.Count != next.Count || at != rim[0]) throw new InvalidOperationException("One of the groups has a hole in it. Choose groups with one plain outline.");
            return rim.ToArray();
        });
        return new EdgeBridge(this, map, gone).Join(rims[0], rims[1], true);
    }

    // Closes the hole whose border passes through this edge.
    public int FillHole(int a, int b)
    {
        var map = new EdgeMap(this);
        int uses = map.Uses(a, b);
        if (uses == 0) throw new InvalidOperationException($"There is no edge between points {a} and {b}.");
        if (uses != 1) throw new InvalidOperationException($"Edge {a}-{b} is not on the border of a hole.");
        var fill = new HoleFill(this, map);
        int added = fill.Close(fill.Border(a, b));
        fill.Finish();
        return added;
    }
    // Closes every hole that can be closed. Gives back how many, and how many had to stay open.
    internal (int Closed, int Left) FillAllHoles()
    {
        var map = new EdgeMap(this); var fill = new HoleFill(this, map);
        var done = new HashSet<(int, int)>(); int closed = 0, left = 0;
        foreach (var (edge, sides) in map.Edges)
        {
            if (sides.Count != 1 || !done.Add(edge)) continue;
            try
            {
                var rim = fill.Border(edge.Item1, edge.Item2);
                for (int i = 0; i < rim.Count; i++) done.Add(UnorderedEdge(rim[i], rim[(i + 1) % rim.Count]));
                fill.Close(rim); closed++;
            }
            catch (InvalidOperationException) { left++; }
        }
        if (closed > 0) fill.Finish();
        return (closed, left);
    }

    // Removes edges and merges the faces beside them. Edges whose merge would give a face that crosses
    // or touches itself are left alone.
    public int DissolveEdges(IEnumerable<(int, int)> edges) => new EdgeDissolve(this).Run(edges);
}

// Which faces meet along each edge, and how to walk around a point.
internal sealed class EdgeMap
{
    readonly Prop mesh;
    // "Out" is true when the face runs from the lower point to the higher one.
    public readonly Dictionary<(int, int), List<(int Face, bool Out)>> Edges;
    readonly List<(int Face, int Corner)>?[] corners;

    public EdgeMap(Prop mesh)
    {
        this.mesh = mesh;
        Edges = new(mesh.Faces.Count * 2);
        corners = new List<(int, int)>?[mesh.Points.Count];
        for (int fi = 0; fi < mesh.Faces.Count; fi++)
        {
            var f = mesh.Faces[fi];
            for (int k = 0; k < f.Length; k++)
            {
                int a = f[k], b = f[(k + 1) % f.Length];
                (corners[a] ??= []).Add((fi, k));
                var key = Key(a, b);
                if (!Edges.TryGetValue(key, out var list)) Edges[key] = list = new(2);
                list.Add((fi, a < b));
            }
        }
    }
    public static (int, int) Key(int a, int b) => a < b ? (a, b) : (b, a);
    public static InvalidOperationException Odd(int point) =>
        new($"The faces around point {point} don't form one clean surface (too many faces on an edge, parts joined at a single point, or a face that is inside out). Fix that spot first.");
    public int Uses(int a, int b) => a != b && Edges.TryGetValue(Key(a, b), out var list) ? list.Count : 0;
    // True when some face runs from a to b in that order.
    public bool Runs(int a, int b) => Edges.TryGetValue(Key(a, b), out var list) && list.Any(s => s.Out == a < b);
    // The face beside a border edge.
    public int Beside(int a, int b) => Edges[Key(a, b)][0].Face;

    // The corners around a point, one after the other as seen from outside. Corner i lies between edge i
    // and edge i + 1; "Ends" names the far point of each edge. On a border there is one more edge than corners.
    // Null when the faces there don't make one plain fan.
    public (List<(int Face, int Corner)> Corners, List<int> Ends, bool Open)? Fan(int v)
    {
        if (v < 0 || v >= corners.Length || corners[v] is not { } around) return null;
        var after = new Dictionary<int, (int Face, int Corner, int Prev)>(); var before = new HashSet<int>();
        foreach (var (fi, k) in around)
        {
            var f = mesh.Faces[fi]; int next = f[(k + 1) % f.Length], prev = f[(k + f.Length - 1) % f.Length];
            if (next == prev || next == v || prev == v || !after.TryAdd(next, (fi, k, prev)) || !before.Add(prev)) return null;
        }
        var starts = after.Keys.Where(e => !before.Contains(e)).ToList();
        if (starts.Count > 1) return null;
        bool open = starts.Count == 1;
        int first = open ? starts[0] : after.Keys.First(), at = first;
        var list = new List<(int, int)>(); var ends = new List<int>();
        while (after.Remove(at, out var c)) { list.Add((c.Face, c.Corner)); ends.Add(at); at = c.Prev; }
        if (after.Count > 0 || !open && at != first) return null;
        if (open) ends.Add(at);
        return (list, ends, open);
    }
    // Where a loop goes next after arriving at a point with four edges.
    public int? StraightOn(int from, int at)
    {
        if (Fan(at) is not { Open: false } fan || fan.Ends.Count != 4) return null;
        return fan.Ends[(fan.Ends.IndexOf(from) + 2) % 4];
    }
    // The next point along a border. It turns through the faces at the point, so where two parts touch at
    // one point it stays on its own part.
    public int? NextOnBorder(int from, int at)
    {
        int face = Beside(from, at), edge = from;
        for (int guard = corners[at]!.Count; guard >= 0; guard--)
        {
            var f = mesh.Faces[face]; int k = Array.IndexOf(f, at);
            int next = f[(k + 1) % f.Length], prev = f[(k + f.Length - 1) % f.Length];
            edge = next == edge ? prev : next;
            var sides = Edges[Key(at, edge)];
            if (sides.Count == 1) return edge;
            if (sides.Count > 2) return null;
            face = sides[0].Face == face ? sides[1].Face : sides[0].Face;
        }
        return null;
    }
}

// Outlines looked at from straight above.
internal static class OutlineMath
{
    // The way an outline faces, or zero when it has no area.
    public static V Direction(IReadOnlyList<V> p)
    {
        V n = Area(p); float size = 0;
        for (int i = 1; i < p.Count; i++) size = MathF.Max(size, V.DistanceSquared(p[i], p[0]));
        return n.Length() > size * 1e-6f && size > 0 ? V.Normalize(n) : default;
    }
    // Points along the direction, as long as twice the area. Measured from a corner so that it stays exact far from the middle.
    public static V Area(IReadOnlyList<V> p)
    {
        V n = default;
        for (int i = 2; i < p.Count; i++) n += V.Cross(p[i - 1] - p[0], p[i] - p[0]);
        return n;
    }
    public static (V Right, V Up) Axes(V n)
    {
        V right = V.Normalize(V.Cross(MathF.Abs(n.X) < .7f ? V.UnitX : V.UnitY, n));
        return (right, V.Cross(n, right));
    }
    public static (double X, double Y)[] Seen(IReadOnlyList<V> p, V n)
    {
        var (right, up) = Axes(n);
        return p.Select(v => ((double)V.Dot(v - p[0], right), (double)V.Dot(v - p[0], up))).ToArray();
    }
    public static double Cross((double X, double Y) a, (double X, double Y) b, (double X, double Y) c) =>
        (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
    // True when an outline, seen against its direction, runs the right way round and never touches itself.
    public static bool Simple(IReadOnlyList<V> points, V n)
    {
        var p = Seen(points, n); int count = p.Length;
        if (count < 3) return false;
        double area = 0, size = 0;
        for (int i = 0; i < count; i++)
        {
            var (a, b) = (p[i], p[(i + 1) % count]);
            area += a.X * b.Y - a.Y * b.X; size = Math.Max(size, a.X * a.X + a.Y * a.Y);
        }
        if (!(area > size * 1e-7)) return false;
        for (int i = 0; i < count; i++)
        {
            var (a, b, c) = (p[i], p[(i + 1) % count], p[(i + 2) % count]);
            // Turning straight back over the edge just walked.
            if (Math.Abs(Cross(a, b, c)) <= size * 1e-9 && (b.X - a.X) * (c.X - b.X) + (b.Y - a.Y) * (c.Y - b.Y) <= 0) return false;
            for (int j = i + 2; j < count; j++)
            {
                if (i == 0 && j == count - 1) continue;
                var (d, e) = (p[j], p[(j + 1) % count]);
                if (Math.Max(a.X, b.X) < Math.Min(d.X, e.X) || Math.Max(d.X, e.X) < Math.Min(a.X, b.X) ||
                    Math.Max(a.Y, b.Y) < Math.Min(d.Y, e.Y) || Math.Max(d.Y, e.Y) < Math.Min(a.Y, b.Y)) continue;
                if (Cross(a, b, d) * Cross(a, b, e) <= 0 && Cross(d, e, a) * Cross(d, e, b) <= 0) return false;
            }
        }
        return true;
    }
    // How much each corner of an outline counts at a spot inside it (mean value coordinates). Mixing the
    // corners by these shares gives back the spot itself, so anything else on the corners mixes evenly too.
    public static float[] Shares(IReadOnlyList<V> outline, V n, V spot)
    {
        var p = Seen([spot, .. outline], n)[1..]; int count = p.Length;
        var length = p.Select(q => Math.Sqrt(q.X * q.X + q.Y * q.Y)).ToArray();
        var half = new double[count]; var shares = new double[count]; double sum = 0;
        for (int i = 0; i < count; i++)
        {
            int j = (i + 1) % count;
            if (length[i] < 1e-12) { var only = new float[count]; only[i] = 1; return only; }
            double cross = p[i].X * p[j].Y - p[i].Y * p[j].X, dot = p[i].X * p[j].X + p[i].Y * p[j].Y;
            if (Math.Abs(cross) < 1e-9 * length[i] * length[j] && dot < 0)
            {
                var two = new float[count]; two[j] = (float)(length[i] / (length[i] + length[j])); two[i] = 1 - two[j]; return two;
            }
            half[i] = cross == 0 ? 0 : (length[i] * length[j] - dot) / cross;
        }
        for (int i = 0; i < count; i++) sum += shares[i] = (half[(i + count - 1) % count] + half[i]) / length[i];
        return shares.Select(s => (float)(s / sum)).ToArray();
    }
    public static bool Level(IReadOnlyList<V> p, float share, out V n)
    {
        n = Direction(p); if (n == default) return false;
        V middle = p.Aggregate(V.Add) / p.Count; float off = 0, size = 0;
        foreach (var v in p) { off = MathF.Max(off, MathF.Abs(V.Dot(v - middle, n))); size = MathF.Max(size, V.Distance(v, middle)); }
        return off <= size * share;
    }
}
