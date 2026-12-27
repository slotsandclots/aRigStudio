using System.Globalization;

namespace Studio;

// What CleanUp did, and what it could not mend: open borders and edges with more than two faces.
public sealed record CleanReport(int Merged, int Removed, int Loose, int Flipped, int Holes, int Tangled)
{
    public string Say() => MeshWords.Say("The mesh was already clean.",
        [MeshWords.Did(Merged, "merged # point", "merged # points"), MeshWords.Did(Removed, "fixed or removed # broken face", "fixed or removed # broken faces"),
         MeshWords.Did(Loose, "dropped # loose point", "dropped # loose points"), MeshWords.Did(Flipped, "turned # face the right way round", "turned # faces the right way round")], Holes, Tangled);
}
// The same findings from only looking.
public sealed record MeshReport(int Merged, int Removed, int Loose, int Flipped, int Holes, int Tangled)
{
    public string Say() => MeshWords.Say("The mesh is clean.",
        [MeshWords.Did(Merged, "# point lies on top of another", "# points lie on top of others"), MeshWords.Did(Removed, "# face is broken or doubled", "# faces are broken or doubled"),
         MeshWords.Did(Loose, "# point is loose", "# points are loose"), MeshWords.Did(Flipped, "# face is inside out", "# faces are inside out")], Holes, Tangled);
}
static class MeshWords
{
    public static string? Did(int n, string one, string many) => n == 0 ? null : (n == 1 ? one : many).Replace("#", n.ToString("N0", CultureInfo.InvariantCulture));
    public static string Say(string clean, string?[] found, int holes, int tangled)
    {
        static string Sentence(string?[] parts, string none)
        {
            var some = parts.OfType<string>().ToArray();
            if (some.Length == 0) return none;
            string text = some.Length == 1 ? some[0] : string.Join(", ", some[..^1]) + " and " + some[^1];
            return char.ToUpperInvariant(text[0]) + text[1..] + ".";
        }
        string left = Sentence([Did(holes, "it has # open border", "it has # open borders"), Did(tangled, "# edge has more than two faces", "# edges have more than two faces")], "");
        return Sentence(found, clean) + (left == "" ? "" : " " + left);
    }
}

public sealed partial class Prop
{
    // ---- Moving a selection ----

    // Every point within "reach" of the given ones, with a share that fades from 1 to 0. The distance
    // runs along the mesh edges, so one finger does not drag the finger next to it.
    public Dictionary<int, float> SoftReach(IEnumerable<int> points, float reach)
    {
        var far = new Dictionary<int, float>();
        var next = new PriorityQueue<int, float>();
        foreach (int i in points) if (i >= 0 && i < Points.Count && far.TryAdd(i, 0)) next.Enqueue(i, 0);
        if (reach > 0 && float.IsFinite(reach))
        {
            var links = Neighbors();
            while (next.TryDequeue(out int i, out float d))
            {
                if (d > far[i]) continue;
                foreach (int n in links[i])
                {
                    float to = d + V.Distance(Points[i], Points[n]);
                    if (to >= reach || far.TryGetValue(n, out float known) && known <= to) continue;
                    far[n] = to; next.Enqueue(n, to);
                }
            }
        }
        var shares = new Dictionary<int, float>(far.Count);
        foreach (var (i, d) in far)
        {
            float near = d == 0 ? 1 : 1 - d / reach, share = near * near * (3 - 2 * near) * (1 - Math.Clamp(MaskAt(i), 0, 1));
            if (share > 0) shares[i] = share;
        }
        return shares;
    }

    public int MovePoints(IReadOnlyDictionary<int, float> shares, V by) => Reshape(shares, (p, share) => p + by * share);
    public int TurnPoints(IReadOnlyDictionary<int, float> shares, V axis, float degrees, V centre)
    {
        if (!(axis.LengthSquared() > 1e-12f)) throw new InvalidOperationException("Say which way to turn: around x, y or z.");
        axis = V.Normalize(axis);
        return Reshape(shares, (p, share) => centre + V.Transform(p - centre, Quaternion.CreateFromAxisAngle(axis, degrees * share * (MathF.PI / 180))));
    }
    public int ScalePoints(IReadOnlyDictionary<int, float> shares, V factors, V centre) =>
        Reshape(shares, (p, share) => centre + (p - centre) * (V.One + (factors - V.One) * share));

    // Works out every new place before changing anything, so a refusal leaves the mesh as it was.
    int Reshape(IReadOnlyDictionary<int, float> shares, Func<V, float, V> to)
    {
        var moves = new List<(int Point, V By)>(shares.Count);
        var key = EditedKey();
        foreach (var (i, share) in shares)
        {
            if (i < 0 || i >= Points.Count || !(share > 0)) continue;
            V from = Points[i] + (key?[i] ?? default), place = to(from, share);
            if (!(place.Length() < 1e5f)) throw new InvalidOperationException("That would move points too far away.");
            if (place != from) moves.Add((i, place - from));
        }
        if (moves.Count == 0) return 0;
        // Symmetry is found by matching places, so note who mirrors whom before that stops working.
        Pairs();
        foreach (var (i, by) in moves) ApplyVertexDelta(i, by);
        return moves.Count;
    }
    V[]? EditedKey() => !string.IsNullOrEmpty(ActiveShapeKey) && ShapeKeys?.GetValueOrDefault(ActiveShapeKey) is { } key && key.Length == Points.Count ? key : null;

    public V SelectionCentre(IEnumerable<int> faces)
    {
        var points = faces.Where(i => i >= 0 && i < Faces.Count).SelectMany(i => Faces[i]).Distinct().ToArray();
        var key = EditedKey();
        return points.Aggregate(V.Zero, (sum, i) => sum + (Points[i] + (key?[i] ?? default)) / points.Length);
    }
    // Large faces count for more, so cutting one of them up does not change the answer.
    public V SelectionNormal(IEnumerable<int> faces)
    {
        var key = EditedKey(); V sum = default;
        foreach (int i in faces.Distinct())
        {
            if (i < 0 || i >= Faces.Count) continue;
            var f = Faces[i]; V At(int k) => Points[f[k]] + (key?[f[k]] ?? default);
            for (int k = 2; k < f.Length; k++) sum += V.Cross(At(k - 1) - At(0), At(k) - At(0));
        }
        return sum.LengthSquared() > 1e-18f ? V.Normalize(sum) : V.UnitY;
    }

    // ---- Cleaning ----

    public CleanReport CleanUp(float weld = 0.0001f)
    {
        var (faces, uvs, changed, found) = Repair(weld);
        if (!changed) return found;
        if (faces.Count == 0) throw new InvalidOperationException("Nothing would be left of this mesh. Use a smaller distance for merging points.");
        // Without points coming or going, who mirrors whom stays the same.
        var pairs = found.Merged + found.Loose == 0 ? Partners : null;
        new MeshCarry(this).Finish(faces, uvs);
        Partners = pairs;
        return found;
    }
    public MeshReport Look(float weld = .0001f)
    {
        var r = Repair(weld).Found;
        return new(r.Merged, r.Removed, r.Loose, r.Flipped, r.Holes, r.Tangled);
    }

    // The mended faces, still using the present point numbers.
    (List<int[]> Faces, List<Vector2[]>? Uvs, bool Changed, CleanReport Found) Repair(float weld)
    {
        if (!(weld >= 0) || float.IsInfinity(weld)) throw new InvalidOperationException("The distance for merging points must be 0 or more.");
        var used = new bool[Points.Count];
        foreach (var f in Faces) foreach (int i in f) used[i] = true;
        var (into, merged) = Weld(used, weld);

        var faces = new List<int[]>(Faces.Count); var uvs = FaceUvs?.Count == Faces.Count ? new List<Vector2[]>(Faces.Count) : null;
        int removed = 0; bool changed = merged > 0;
        for (int i = 0; i < Faces.Count; i++)
        {
            var before = Faces[i];
            var parts = Untie(Array.ConvertAll(before, v => into[v]), uvs == null ? null : FaceUvs![i]);
            foreach (var (f, uv) in parts) { faces.Add(f); uvs?.Add(uv!); }
            if (parts is [var (only, _)] && only.Length == before.Length) continue;
            changed = true;
            // A corner that only went because its point was merged is counted there.
            if (parts.Count != 1 || before.Distinct().Count() != before.Length) removed++;
        }
        removed += DropThin(faces, uvs);
        var seen = new HashSet<string>();
        var keep = faces.Select(f => seen.Add(Outline(f))).ToArray();
        if (seen.Count < faces.Count)
        {
            removed += faces.Count - seen.Count;
            faces = faces.Where((_, i) => keep[i]).ToList(); uvs = uvs?.Where((_, i) => keep[i]).ToList();
        }
        var edges = new Dictionary<(int, int), List<(int Face, bool Up)>>(faces.Count * 2);
        for (int i = 0; i < faces.Count; i++)
            for (int k = 0; k < faces[i].Length; k++)
            {
                int a = faces[i][k], b = faces[i][(k + 1) % faces[i].Length];
                var key = UnorderedEdge(a, b);
                (edges.TryGetValue(key, out var list) ? list : edges[key] = new(2)).Add((i, a < b));
            }
        var turn = WrongWay(faces, edges);
        for (int i = 0; i < turn.Length; i++)
            if (turn[i])
            {
                faces[i] = faces[i].Reverse().ToArray();
                if (uvs != null) uvs[i] = uvs[i].Reverse().ToArray();
            }
        int flipped = turn.Count(t => t), loose = Points.Count - merged - faces.SelectMany(f => f).Distinct().Count();
        var found = new CleanReport(merged, removed, loose, flipped, Borders(edges.Where(e => e.Value.Count == 1).Select(e => e.Key)), edges.Count(e => e.Value.Count > 2));
        return (faces, uvs, changed || removed + loose + flipped > 0, found);
    }

    // Which point each one joins. Points only ever join one that stays, so a row of close points
    // cannot shrink into one. Points that would part again when posed or shaped are left alone.
    (int[] Into, int Merged) Weld(bool[] used, float weld)
    {
        var into = Enumerable.Range(0, Points.Count).ToArray(); int merged = 0;
        if (weld == 0) return (into, 0);
        var grid = new Dictionary<(long, long, long), List<int>>();
        for (int i = 0; i < into.Length; i++)
        {
            if (!used[i]) continue;
            V p = Points[i]; long x = (long)Math.Floor((double)p.X / weld), y = (long)Math.Floor((double)p.Y / weld), z = (long)Math.Floor((double)p.Z / weld);
            float best = weld * weld; int to = -1;
            for (int a = -1; a <= 1; a++) for (int b = -1; b <= 1; b++) for (int c = -1; c <= 1; c++)
                if (grid.TryGetValue((x + a, y + b, z + c), out var near))
                    foreach (int n in near)
                        if (V.DistanceSquared(p, Points[n]) is var d && d < best && StayTogether(i, n, weld)) { best = d; to = n; }
            if (to >= 0) { into[i] = to; merged++; continue; }
            (grid.TryGetValue((x, y, z), out var own) ? own : grid[(x, y, z)] = []).Add(i);
        }
        return (into, merged);
    }
    bool StayTogether(int a, int b, float weld)
    {
        if (Skin is { } skin && skin.Weights.Count == Points.Count && skin.Weights[a] != skin.Weights[b])
        {
            var mix = skin.Weights[a].ToMix();
            foreach (var (joint, share) in skin.Weights[b].ToMix()) mix[joint] = mix.GetValueOrDefault(joint) - share;
            // The same share leaves one joint as arrives at another, so half the sum is what differs.
            if (mix.Values.Sum(MathF.Abs) / 2 > .05f) return false;
        }
        if (Mask?.Length == Points.Count && MathF.Abs(Mask[a] - Mask[b]) > .05f) return false;
        if (FaceAnchors?.Count == Points.Count && V.Distance(FaceAnchors[a], FaceAnchors[b]) > .01f + weld) return false;
        return ShapeKeys == null || ShapeKeys.Values.All(k => k.Length != Points.Count || V.Distance(k[a], k[b]) < weld);
    }

    // Takes repeated corners out of a face. A face that touches itself comes apart into its loops.
    List<(int[] Face, Vector2[]? Uv)> Untie(int[] f, Vector2[]? uv)
    {
        if (f.Distinct().Count() == f.Length) return [(f, uv)];
        var done = new List<(int[], Vector2[]?)>(); var open = new List<int>();
        void Take(List<int> corners) { if (corners.Count >= 3) done.Add(([.. corners.Select(k => f[k])], uv == null ? null : [.. corners.Select(k => uv[k])])); }
        for (int k = 0; k < f.Length; k++)
        {
            int at = open.FindIndex(o => f[o] == f[k]);
            if (at < 0) { open.Add(k); continue; }
            Take(open.GetRange(at, open.Count - at));
            open.RemoveRange(at + 1, open.Count - at - 1);
        }
        Take(open);
        V Side(int[] c) => Enumerable.Range(2, c.Length - 2).Aggregate(V.Zero, (sum, k) => sum + V.Cross(Points[c[k - 1]] - Points[c[0]], Points[c[k]] - Points[c[0]]));
        // Loops facing opposite ways are the rim and the hole of one face with a cut between them. Only
        // corners that directly follow themselves go there, or the hole would be filled.
        if (done.Count < 2 || done.Skip(1).All(d => V.Dot(Side(d.Item1), Side(done[0].Item1)) >= 0)) return done;
        var kept = Enumerable.Range(0, f.Length).Where(k => f[k] != f[(k + f.Length - 1) % f.Length]).ToArray();
        return [([.. kept.Select(k => f[k])], uv == null ? null : [.. kept.Select(k => uv[k])])];
    }

    // Removes faces without any surface. A corner that sits on a neighbour's edge is given to that
    // neighbour, because just leaving the face out would open a crack there.
    int DropThin(List<int[]> faces, List<Vector2[]>? uvs)
    {
        var keys = ShapeKeys?.Values.Where(k => k.Length == Points.Count).ToArray() ?? [];
        bool Thin(int[] f)
        {
            if (!Line(i => Points[i])) return false;
            // An eyelid can be folded shut and only open with its shape key.
            foreach (var key in keys) if (f.Any(i => key[i] != default) && !Line(i => Points[i] + key[i])) return false;
            return true;
            bool Line(Func<int, V> at)
            {
                V start = at(f[0]), end = f.Select(at).MaxBy(p => V.DistanceSquared(p, start)), along = end - start;
                float length = along.Length(), slack = Math.Max(length * 1e-5f, 4e-7f * Math.Max(start.Length(), end.Length()));
                return length <= slack || f.All(i => V.Cross(at(i) - start, along).Length() / length <= slack);
            }
        }
        var left = new Stack<int>(Enumerable.Range(0, faces.Count).Where(i => Thin(faces[i])));
        if (left.Count == 0) return 0;
        int removed = left.Count;
        var beside = new Dictionary<(int, int), HashSet<int>>();
        void Note(int a, int b, int face) => (beside.TryGetValue(UnorderedEdge(a, b), out var list) ? list : beside[UnorderedEdge(a, b)] = []).Add(face);
        for (int i = 0; i < faces.Count; i++) for (int k = 0; k < faces[i].Length; k++) Note(faces[i][k], faces[i][(k + 1) % faces[i].Length], i);
        var gone = new HashSet<int>();
        while (left.TryPop(out int at))
        {
            var f = faces[at];
            if (f.Length > 3)
            {
                // Take it apart into triangles, which are simple to close up.
                faces.Add([f[0], .. f[2..]]); uvs?.Add([uvs[at][0], .. uvs[at][2..]]);
                Note(f[0], f[2], faces.Count - 1);
                for (int k = 2; k < f.Length; k++) Note(f[k], f[(k + 1) % f.Length], faces.Count - 1);
                left.Push(faces.Count - 1);
                faces[at] = f = f[..3]; if (uvs != null) uvs[at] = uvs[at][..3];
                Note(f[0], f[2], at);
            }
            gone.Add(at);
            int side = Enumerable.Range(0, 3).MaxBy(k => V.DistanceSquared(Points[f[k]], Points[f[(k + 1) % 3]]));
            int x = f[side], y = f[(side + 1) % 3], middle = f[(side + 2) % 3];
            float length = V.Distance(Points[x], Points[y]), t = length > 0 ? V.Distance(Points[x], Points[middle]) / length : .5f;
            foreach (int other in beside[UnorderedEdge(x, y)].ToArray())
            {
                var g = faces[other];
                if (gone.Contains(other) || g.Contains(middle)) continue;
                int k = Array.FindIndex(g, v => v == x || v == y);
                if (k == 0 && (g[^1] == x || g[^1] == y)) k = g.Length - 1;
                if (k < 0 || UnorderedEdge(g[k], g[(k + 1) % g.Length]) != UnorderedEdge(x, y)) continue;
                if (uvs != null) uvs[other] = [.. uvs[other][..(k + 1)], Vector2.Lerp(uvs[other][k], uvs[other][(k + 1) % g.Length], g[k] == x ? t : 1 - t), .. uvs[other][(k + 1)..]];
                faces[other] = [.. g[..(k + 1)], middle, .. g[(k + 1)..]];
                Note(x, middle, other); Note(middle, y, other);
            }
        }
        var keep = Enumerable.Range(0, faces.Count).Where(i => !gone.Contains(i)).ToArray();
        var (keptFaces, keptUvs) = (keep.Select(i => faces[i]).ToArray(), uvs == null ? null : keep.Select(i => uvs[i]).ToArray());
        faces.Clear(); faces.AddRange(keptFaces);
        if (uvs != null) { uvs.Clear(); uvs.AddRange(keptUvs!); }
        return removed;
    }
    // The same text for the same corners in the same order, wherever the face starts and whichever way it goes.
    static string Outline(int[] f)
    {
        int n = f.Length, first = Array.IndexOf(f, f.Min()), step = f[(first + 1) % n] < f[(first + n - 1) % n] ? 1 : n - 1;
        return string.Join(',', Enumerable.Range(0, n).Select(k => f[(first + k * step) % n]));
    }

    // Finds the faces to turn over so that neighbours agree. Closed parts end up facing outwards;
    // for open ones there is no outside, so as few faces as possible are turned.
    bool[] WrongWay(List<int[]> faces, Dictionary<(int, int), List<(int Face, bool Up)>> edges)
    {
        var turn = new bool[faces.Count]; var seen = new bool[faces.Count];
        var closed = new List<(List<int> Part, bool Agreed, bool All)>();
        for (int first = 0; first < faces.Count; first++)
        {
            if (seen[first]) continue;
            seen[first] = true;
            var part = new List<int> { first }; bool twisted = false;
            var sides = new Dictionary<(int, int), int>();
            for (int at = 0; at < part.Count; at++)
            {
                int i = part[at]; var f = faces[i];
                for (int k = 0; k < f.Length; k++)
                {
                    var edge = UnorderedEdge(f[k], f[(k + 1) % f.Length]);
                    sides[edge] = sides.GetValueOrDefault(edge) + 1;
                    if (edges[edge] is not [var one, var two] || one.Face == two.Face) continue;
                    int other = one.Face == i ? two.Face : one.Face;
                    bool should = turn[i] ^ one.Up == two.Up;
                    if (!seen[other]) { seen[other] = true; turn[other] = should; part.Add(other); }
                    else twisted |= turn[other] != should;
                }
            }
            // A twisted band has no two sides to tell apart.
            if (twisted) { foreach (int i in part) turn[i] = false; continue; }
            bool all = part.Count(i => turn[i]) * 2 > part.Count;
            if (sides.Values.All(n => n == 2))
            {
                V start = Points[faces[first][0]]; double volume = 0, size = 0;
                foreach (int i in part)
                {
                    var f = faces[i];
                    for (int k = 2; k < f.Length; k++)
                    {
                        double v = V.Dot(Points[f[0]] - start, V.Cross(Points[f[k - 1]] - start, Points[f[k]] - start));
                        volume += turn[i] ? -v : v; size += Math.Abs(v);
                    }
                }
                if (Math.Abs(volume) > size * 1e-5) all = volume < 0;
                closed.Add((part, !part.Any(i => turn[i]), all));
                continue;
            }
            if (all) foreach (int i in part) turn[i] = !turn[i];
        }
        foreach (var (part, agreed, all) in closed)
        {
            // The wall of a hollow looks inwards on purpose. Turning it round would fill the hollow.
            if (!all || agreed && closed.Any(o => o.Part != part && Holds(faces, o.Part, Points[faces[part[0]][0]]))) continue;
            foreach (int i in part) turn[i] = !turn[i];
        }
        return turn;
    }
    // Whether a closed part goes all the way round a point: a line from there leaves it an odd number of times.
    bool Holds(List<int[]> faces, List<int> part, V p)
    {
        V low = new(float.MaxValue), high = new(float.MinValue);
        foreach (int i in part) foreach (int v in faces[i]) { low = V.Min(low, Points[v]); high = V.Max(high, Points[v]); }
        if (V.Clamp(p, low, high) != p) return false;
        // A crooked direction, so the line does not run along the edges of boxes.
        V along = V.Normalize(new V(.5377f, .7071f, .4593f)); bool inside = false;
        foreach (int i in part)
        {
            var f = faces[i];
            for (int k = 2; k < f.Length; k++)
            {
                V a = Points[f[0]], u = Points[f[k - 1]] - a, v = Points[f[k]] - a, h = V.Cross(along, v);
                double det = V.Dot(u, h); if (Math.Abs(det) < 1e-20) continue;
                double s = V.Dot(p - a, h) / det; if (s < 0 || s >= 1) continue;
                V q = V.Cross(p - a, u); double t = V.Dot(along, q) / det;
                if (t < 0 || s + t >= 1) continue;
                if (V.Dot(v, q) / det > 0) inside = !inside;
            }
        }
        return inside;
    }
    static int Borders(IEnumerable<(int A, int B)> open)
    {
        var up = new Dictionary<int, int>(); int count = 0;
        int Top(int i) { while (up[i] != i) i = up[i] = up[up[i]]; return i; }
        foreach (var (a, b) in open)
        {
            if (up.TryAdd(a, a)) count++;
            if (up.TryAdd(b, b)) count++;
            int x = Top(a), y = Top(b);
            if (x != y) { up[x] = y; count--; }
        }
        return count;
    }

    // ---- Taking faces out ----

    // Moves the faces into a mesh of their own, with everything they carry.
    public Prop TakeOut(IEnumerable<int> faces)
    {
        var chosen = faces.Where(i => i >= 0 && i < Faces.Count).ToHashSet();
        if (chosen.Count == 0) throw new InvalidOperationException("Choose the faces to take out first.");
        if (chosen.Count == Faces.Count) throw new InvalidOperationException("Leave at least one face behind. These faces are the whole object.");
        var part = JsonSerializer.Deserialize<Prop>(JsonSerializer.Serialize(this, Scene.Options), Scene.Options)!;
        part.Id = Guid.NewGuid().ToString("N"); part.PaintBaseColor = PaintBaseColor;
        int crown = Hair != null && FaceAnchors != null ? Crown() : -1;
        bool hairStays = crown < 0 || Faces.Where((_, i) => !chosen.Contains(i)).Any(f => f.Contains(crown));

        void Keep(Prop p, bool taken)
        {
            var which = Enumerable.Range(0, p.Faces.Count).Where(i => chosen.Contains(i) == taken).ToArray();
            var carry = new MeshCarry(p);
            carry.Finish([.. which.Select(i => p.Faces[i])], carry.Uvs ? [.. which.Select(i => p.FaceUvs![i])] : null);
            // The made hair goes with the top of the head, and the painted face with the face.
            if (taken == hairStays) p.Hair = null;
            if (p.Portrait == null || p.Hair != null || p.Faces.Any(p.PortraitFront)) return;
            (p.Portrait, p.FaceAnchors, p.Paint) = (null, null, new());
            if (taken) p.Blueprint = null;
        }
        Keep(part, true); Keep(this, false);
        return part;
    }

    // ---- Joining ----

    const int WidestPicture = 2048;
    // Far behind and below the head: no face slider or painted face reaches there.
    static readonly V NoFace = new(0, -1, -1);

    // Adds another mesh to this one. "place" takes its points to this mesh's own space; the colours
    // are what each shows where it is not painted. Nothing changes when it refuses.
    internal void Absorb(Prop other, M place, int colour, int otherColour)
    {
        if ((Skin == null) != (other.Skin == null))
        {
            var (bound, free) = Skin == null ? (other, this) : (this, other);
            throw new InvalidOperationException($"\"{bound.Name}\" is bound to the skeleton and \"{free.Name}\" is not. Bind both, or detach \"{bound.Name}\" from the skeleton first.");
        }
        int n = Points.Count, m = other.Points.Count;
        var whole = new Prop { Smooth = Smooth, ActiveShapeKey = ActiveShapeKey, Points = [.. Points, .. other.Points.Select(p => V.Transform(p, place))] };
        if (whole.Points.Any(p => !(p.Length() < 1e5f))) throw new InvalidOperationException("The two objects are too far apart or too different in size to join.");
        if (Skin != null) whole.Skin = Unite(Skin, other);
        if (Mask?.Length == n || other.Mask?.Length == m)
            whole.Mask = [.. Mask?.Length == n ? Mask : new float[n], .. other.Mask?.Length == m ? other.Mask : new float[m]];
        string[] Keys(Prop p) => p.ShapeKeys?.Where(k => k.Value.Length == p.Points.Count).Select(k => k.Key).ToArray() ?? [];
        string[] mine = Keys(this), theirs = Keys(other);
        if (mine.Length + theirs.Length > 0)
            whole.ShapeKeys = mine.Union(theirs).ToDictionary(k => k, k => (V[])[.. mine.Contains(k) ? ShapeKeys![k] : new V[n],
                .. theirs.Contains(k) ? other.ShapeKeys![k].Select(d => V.TransformNormal(d, place)) : new V[m]], StringComparer.Ordinal);

        // A figure's face: one mesh can have one of them. Two halves of the same face fit together again.
        var face = Portrait != null ? this : other.Portrait != null ? other : null;
        var basis = Portrait != null ? FaceBasis : other.FaceBasis * place;
        if (Portrait != null && other.Portrait != null && (Portrait != other.Portrait || Paint != other.Paint || HeadUnit != other.HeadUnit || !Alike(FaceBasis, other.FaceBasis * place)))
            throw new InvalidOperationException($"\"{Name}\" and \"{other.Name}\" each have a face of their own, and one object can only have one.");
        if (face != null)
            (whole.Portrait, whole.FaceAnchors) = (face.Portrait, [.. FaceAnchors ?? Enumerable.Repeat(NoFace, n), .. other.FaceAnchors ?? Enumerable.Repeat(NoFace, m)]);

        // A mirrored object would come in inside out, so its faces go round the other way.
        bool mirrored = place.GetDeterminant() < 0;
        T[] Round<T>(T[] f) => mirrored ? f.Reverse().ToArray() : f;
        whole.Faces = [.. Faces, .. other.Faces.Select(f => Round(Array.ConvertAll(f, i => i + n)))];
        var sheet = Sheets(other, colour, otherColour);
        if (sheet is { Pixels: not null, Same: false } && face is { Paint.Visible: true })
            throw new InvalidOperationException($"\"{face.Name}\" has a painted face, so all of it can only have one other colour. Give both objects the same colour first, or attach one to the other instead.");
        if (sheet != null) whole.FaceUvs = [.. sheet.Mine, .. sheet.Theirs.Select(Round)];
        // Checks the size and drops points that no face uses.
        new MeshCarry(whole).Finish(whole.Faces, whole.FaceUvs);

        (Points, Faces, Skin, Mask, ShapeKeys, Partners) = (whole.Points, whole.Faces, whole.Skin, whole.Mask, whole.ShapeKeys, null);
        (Portrait, FaceAnchors) = (whole.Portrait, whole.FaceAnchors);
        if (face == other) (FaceBasis, Paint, Hair, Blueprint) = (basis, other.Paint, other.Hair, other.Blueprint);
        else if (face != null) Hair ??= other.Hair;
        // The face picture is kept by the number of points, which can come out the same by chance.
        portraitSurface = null;
        FaceUvs = whole.FaceUvs;
        if (sheet is not { Pixels: { } pixels, Same: false }) return;
        if (!HasPaintTexture) PaintBaseColor = colour;
        (PaintPixels, PaintWidth, PaintHeight) = (pixels, sheet.W, sheet.H);
        SyncPaintPng();
    }

    static bool Alike(M a, M b)
    {
        for (int r = 0; r < 4; r++) for (int c = 0; c < 4; c++) if (!(MathF.Abs(a[r, c] - b[r, c]) <= 1e-4f * (1 + MathF.Abs(a[r, c])))) return false;
        return true;
    }
    // One list of joints for both. The bind matrix says where a joint was when the mesh was bound, so
    // two different ones for a joint that both follow cannot share a list.
    static Skin Unite(Skin a, Prop other)
    {
        var b = other.Skin!;
        var names = a.Names.ToList(); var inverse = a.Inverse.ToList(); var to = new int[b.Names.Length];
        for (int i = 0; i < to.Length; i++)
        {
            int at = names.IndexOf(b.Names[i]);
            if (at < 0) { at = names.Count; names.Add(b.Names[i]); inverse.Add(b.Inverse[i]); }
            else if (!Alike(inverse[at], b.Inverse[i]) && b.Uses(b.Names[i]))
            {
                if (a.Uses(b.Names[i])) throw new InvalidOperationException($"The two objects were bound with the joint {b.Names[i]} in different places, so they cannot share one skeleton. Detach \"{other.Name}\" from the skeleton and bind it again first.");
                inverse[at] = b.Inverse[i];
            }
            to[i] = at;
        }
        return new()
        {
            Names = [.. names], Inverse = [.. inverse],
            Weights = [.. a.Weights, .. b.Weights.Select(w => w with { A = to[w.A], B = to[w.B], C = w.WeightC > 0 ? to[w.C] : 0, D = w.WeightD > 0 ? to[w.D] : 0 })]
        };
    }

    // Both pictures side by side, and where each corner is on them. Pixels stays null when neither
    // is painted and both have the same colour; Same means the picture both already have is kept.
    sealed record Sheet(List<Vector2[]> Mine, List<Vector2[]> Theirs, int[]? Pixels, int W, int H, bool Same);
    Sheet? Sheets(Prop other, int colour, int otherColour)
    {
        // Paint covers the tint completely, so a painted object keeps its picture as it is and an
        // unpainted one gets its tint as a plain picture.
        bool a = HasPaintTexture, b = other.HasPaintTexture;
        if (a) EnsurePaintLoaded();
        if (b) other.EnsurePaintLoaded();
        // Two parts of one painted object still have the same picture.
        if (a && b && PaintWidth == other.PaintWidth && PaintHeight == other.PaintHeight && PaintPixels.AsSpan().SequenceEqual(other.PaintPixels))
            return new(FaceUvs!, other.FaceUvs!, PaintPixels, PaintWidth, PaintHeight, true);
        bool picture = a || b || colour != otherColour;
        if (!picture && FaceUvs?.Count != Faces.Count && other.FaceUvs?.Count != other.Faces.Count) return null;

        static List<Vector2[]> Laid(Prop p)
        {
            if (p.FaceUvs?.Count == p.Faces.Count) return p.FaceUvs;
            var flat = new Prop { Points = p.Points, Faces = p.Faces };
            flat.UnwrapUvs("box");
            return flat.FaceUvs!;
        }
        // A plain colour needs little room, so it does not push a large painting into fewer dots.
        static (int W, int H) Plain(int w, int h) => (Math.Min(w, Math.Max(256, WidestPicture - w)), h);
        var (wa, ha) = a ? (PaintWidth, PaintHeight) : b ? Plain(other.PaintWidth, other.PaintHeight) : (512, 512);
        var (wb, hb) = b ? (other.PaintWidth, other.PaintHeight) : a ? Plain(PaintWidth, PaintHeight) : (512, 512);
        float fit = Math.Min(1, Math.Min(WidestPicture / (float)(wa + wb), WidestPicture / (float)Math.Max(ha, hb)));
        int Fit(int size) => Math.Max(1, (int)(size * fit));
        int ta = Fit(wa), tb = Fit(wb), sa = Fit(ha), sb = Fit(hb);
        int w = (int)BitOperations.RoundUpToPowerOf2((uint)(ta + tb)), h = (int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(sa, sb));
        // Dots land exactly on dots when nothing is scaled, measured the way pictures are drawn and
        // exported. Staying half a dot inside keeps one picture from showing at the edge of the other.
        List<Vector2[]> Shift(List<Vector2[]> all, int left, int tw, int th) => all.ConvertAll(uv => Array.ConvertAll(uv, u =>
            new Vector2((left + Math.Clamp(u.X * tw, .5f, tw - .5f)) / w, Math.Clamp(u.Y * th, .5f, th - .5f) / h)));
        var mine = Shift(Laid(this), 0, ta, sa); var theirs = Shift(Laid(other), w - tb, tb, sb);
        if (!picture) return new(mine, theirs, null, w, h, false);

        var pixels = new int[w * h];
        // Room left over takes the colour of the nearest edge, so blurring there stays invisible.
        int middle = (ta + w - tb) / 2;
        void Copy(int[]? from, int fw, int fh, int plain, int left, int tw, int th, int start, int end) => Parallel.For(0, h, y =>
        {
            int py = Math.Min(y, th - 1);
            for (int x = start; x < end; x++)
            {
                int px = Math.Clamp(x - left, 0, tw - 1);
                pixels[y * w + x] = from == null ? RecipeColor.WithAlpha(plain, 255) : tw == fw && th == fh ? from[py * fw + px]
                    : SurfaceCarry.Sample(from, fw, fh, new(((px + .5f) * fw / tw - .5f) / Math.Max(1, fw - 1), ((py + .5f) * fh / th - .5f) / Math.Max(1, fh - 1)));
            }
        });
        Copy(a ? PaintPixels : null, wa, ha, colour, 0, ta, sa, 0, middle);
        Copy(b ? other.PaintPixels : null, wb, hb, otherColour, w - tb, tb, sb, middle, w);
        return new(mine, theirs, pixels, w, h, false);
    }
}

public sealed partial class Scene
{
    int TintOf(Prop p) => Convert.ToInt32(Colors.GetValueOrDefault(p.Id, "94B8EB"), 16);

    // Moves faces into a new object that sits in the same place and moves the same way.
    public Prop Separate(Rig rig, Prop p, IEnumerable<int> faces)
    {
        NeedUnlocked(p);
        var part = p.TakeOut(faces);
        part.Name = FreeName(p.Name + " part");
        foreach (var d in AllPoses())
            foreach (var (k, v) in d.Where(kv => Mentions(kv.Key, p.Id)).ToArray()) d[k.Replace("/" + p.Id + "/", "/" + part.Id + "/")] = v;
        foreach (var c in OtherClips ?? []) if (c.Known.Contains(p.Id)) c.Known.Add(part.Id);
        if (Colors.TryGetValue(p.Id, out var colour)) Colors[part.Id] = colour;
        Props.Insert(Props.IndexOf(p) + 1, part);
        rig.Update(this);
        return part;
    }

    // Makes "other" part of "into", where both stand now. From then on it moves with "into".
    public void Join(Rig rig, Prop into, Prop other)
    {
        if (into == other) throw Refuse("Choose two different objects to join.");
        NeedUnlocked(into); NeedUnlocked(other);
        rig.Update(this);
        var place = M.Identity;
        // Bound meshes are both stored where they stood when they were bound, so they already fit.
        if (into.Skin == null && other.Skin == null)
        {
            if (!M.Invert(rig.World[into.Id], out var inverse)) throw Refuse($"\"{into.Name}\" is squashed flat, so nothing can be joined to it. Give it a scale above 0 first.");
            place = rig.World[other.Id] * inverse;
        }
        var moves = PlanDelete(rig, other, "used up");
        var fresh = other.ShapeKeyNames().Except(into.ShapeKeyNames()).ToArray();
        into.Absorb(other, place, TintOf(into), TintOf(other));
        // Shapes that only the other one had keep their amounts. Shared ones follow this object's.
        foreach (var d in AllPoses())
            foreach (string name in fresh)
                if (d.TryGetValue(Prop.ShapeKeyParam(other.Id, name), out float v)) d[Prop.ShapeKeyParam(into.Id, name)] = v;
        Delete(other, moves);
        rig.Update(this);
    }

    // Copies placed in a row, or round a centre when there is a turn. Step, axis and centre are in the
    // space the object is placed in: its parent's, or the world's. The turn is from one copy to the next.
    public List<Prop> Repeat(Prop p, int copies, V step, float turnDegrees = 0, V axis = default, V? centre = null)
    {
        if (copies is < 1 or > 500) throw Refuse("Make 1 to 500 copies at a time.");
        if (axis == default) axis = V.UnitY;
        V middle = centre ?? default;
        if (!float.IsFinite(turnDegrees) || !(step.Length() * copies < 1e5f) || !(middle.Length() < 1e5f) || !(axis.Length() is > 1e-6f and < 1e6f)) throw Refuse("That would place copies too far away.");
        if (step == default && turnDegrees == 0) throw Refuse("Give a step or a turn, or all copies would be in the same spot.");
        if (p.Skin != null) throw Refuse($"\"{p.Name}\" is bound to the skeleton and follows its joints, so copies of it cannot be placed. Detach it from the skeleton first.");
        if (GroupOf(p) is { Locked: true } g) throw Refuse($"The group \"{g.Name}\" is locked. Unlock it first.");
        if (Branch(p).Sum(x => x.Faces.Sum(f => (long)f.Length)) * copies > 4_000_000) throw Refuse("That many copies of such a dense object would be too much. Make fewer, or simplify it first.");
        axis = V.Normalize(axis);
        bool upright = MathF.Abs(axis.Y) > .99999f, moving = MovesByItself(p);
        // Turns are blended by their x, y and z angles. Only a turn around y leaves the way between two keys as it was.
        if (turnDegrees != 0 && !upright && moving && "xyz".Any(a => Taken(p.Id, $"r/{p.Id}/{a}").Distinct().Count() > 1))
            throw Refuse($"\"{p.Name}\" has a turning animation, so its copies can only be placed round the y axis.");

        // Every pose the object has, and how to read it: a key without a track that other keys have
        // counts as 0, and a track that no key has rests at the clip's own value.
        var poses = new List<(Dictionary<string, float> Pose, Func<string, float> Read)>();
        void Clip(IEnumerable<Dictionary<string, float>> keys, params Dictionary<string, float>?[] rest)
        {
            foreach (var d in keys) poses.Add((d, k => d.TryGetValue(k, out float v) ? v : keys.Any(o => o.ContainsKey(k)) ? 0 : rest[0]!.GetValueOrDefault(k)));
            foreach (var d in rest.OfType<Dictionary<string, float>>()) poses.Add((d, k => d.GetValueOrDefault(k)));
        }
        Clip(Keys.Values, Values, BeforePose);
        foreach (var c in OtherClips ?? []) if (Holds(c, p.Id)) Clip(c.Keys.Values, c.Pose);
        var from = poses.Select(x =>
        {
            V Read(string track) => new(x.Read(track + p.Id + "/x"), x.Read(track + p.Id + "/y"), x.Read(track + p.Id + "/z"));
            return (Move: Read("t/"), Turn: Read("r/"));
        }).ToArray();

        var made = new List<Prop>(copies);
        for (int n = 1; n <= copies; n++)
        {
            var copy = Duplicate(p); made.Add(copy);
            float angle = turnDegrees * n;
            var round = Quaternion.CreateFromAxisAngle(axis, MathF.IEEERemainder(angle, 360) * (MathF.PI / 180));
            for (int i = 0; i < from.Length; i++)
            {
                var (move, turn) = from[i];
                if (turnDegrees != 0)
                {
                    move = middle + V.Transform(move - middle, round);
                    // An object that spins keeps counting past 180, or it would turn back between two keys.
                    if (upright) turn.Y = moving ? turn.Y + angle * MathF.Sign(axis.Y) : MathF.IEEERemainder(turn.Y + angle * MathF.Sign(axis.Y), 360);
                    else Split(Compose(default, turn, V.One) * M.CreateFromQuaternion(round), out _, out turn, out _);
                }
                move += step * n;
                for (int k = 0; k < 3; k++)
                {
                    poses[i].Pose["t/" + copy.Id + "/" + "xyz"[k]] = move[k];
                    if (turnDegrees != 0) poses[i].Pose["r/" + copy.Id + "/" + "xyz"[k]] = turn[k];
                }
            }
        }
        return made;
    }
}
