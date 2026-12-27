namespace Studio;

// Builds the band between two outlines for Prop.Bridge and Prop.BridgeFaces.
internal sealed class EdgeBridge(Prop mesh, EdgeMap map, HashSet<int> gone)
{
    // Sorts loose edges into strings of points. A closed one doesn't repeat its first point.
    public static List<(List<int> Points, bool Closed)> Strings(HashSet<(int, int)> edges)
    {
        var links = new Dictionary<int, List<int>>();
        foreach (var (a, b) in edges)
        {
            (links.TryGetValue(a, out var x) ? x : links[a] = []).Add(b);
            (links.TryGetValue(b, out var y) ? y : links[b] = []).Add(a);
        }
        foreach (var (p, ends) in links)
            if (ends.Count > 2) throw new InvalidOperationException($"More than two of the chosen edges meet at point {p}. Each border must be one plain line.");
        var result = new List<(List<int>, bool)>(); var seen = new HashSet<int>();
        // Loose ends first, so an open string is always walked from one end to the other.
        foreach (int start in links.Keys.OrderBy(p => links[p].Count).ToArray())
        {
            if (!seen.Add(start)) continue;
            var line = new List<int> { start };
            while (links[line[^1]].FindIndex(p => !seen.Contains(p)) is >= 0 and var i) { int to = links[line[^1]][i]; seen.Add(to); line.Add(to); }
            result.Add((line, links[start].Count == 2));
        }
        return result;
    }

    // "one" and "two" both run the way the band runs along them.
    public int Join(int[] one, int[] two, bool closed)
    {
        // The band meets the second outline coming back, so that one is followed in reverse.
        var across = two.Reverse().ToArray();
        var (cost, turn) = Twist(one, across, closed); var (other, otherTurn) = Twist(one, two, closed);
        List<int>? turned = null;
        // Two separate sheets that face the same way would give a band folded through itself. Turning one of
        // them inside out gives a proper tube.
        if (other < cost * .5f && Pieces() is var piece && piece[one[0]] != piece[two[0]])
        {
            across = two; turn = otherTurn;
            // Of the two, turn the one that leaves the tube facing outwards.
            V centre = one.Concat(two).Aggregate(V.Zero, (sum, i) => sum + mesh.Points[i]) / (one.Length + two.Length); float inside = 0;
            for (int i = 0; closed && i < one.Length; i++)
            {
                V a = mesh.Points[one[i]] - centre, b = mesh.Points[one[(i + 1) % one.Length]] - centre;
                V c = mesh.Points[across[(turn + i * across.Length / one.Length) % across.Length]] - centre;
                inside += V.Dot(a, V.Cross(b, c));
            }
            int flip = piece[inside < 0 ? one[0] : two[0]];
            if (inside < 0) { Array.Reverse(one); across = [.. across.Reverse()]; (_, turn) = Twist(one, across, closed); }
            turned = [.. Enumerable.Range(0, mesh.Faces.Count).Where(i => piece[mesh.Faces[i][0]] == flip)];
        }
        across = [.. across[turn..], .. across[..turn]];

        // The longer outline gives each new face one whole edge, so the shorter one only ever adds triangles.
        bool swap = across.Length > one.Length;
        var (many, few) = swap ? (across, one) : (one, across);
        int n = closed ? many.Length : many.Length - 1, m = closed ? few.Length : few.Length - 1;
        var steps = Steps(many, few, n, m);

        var carry = new MeshCarry(mesh); var flips = turned?.ToHashSet() ?? [];
        var faces = new List<int[]>(mesh.Faces.Count + n); var uvs = carry.Uvs ? new List<Vector2[]>(mesh.Faces.Count + n) : null;
        for (int fi = 0; fi < mesh.Faces.Count; fi++)
        {
            if (gone.Contains(fi)) continue;
            faces.Add(flips.Contains(fi) ? [.. mesh.Faces[fi].Reverse()] : mesh.Faces[fi]);
            uvs?.Add(flips.Contains(fi) ? [.. mesh.FaceUvs![fi].Reverse()] : mesh.FaceUvs![fi]);
        }
        int at = 0;
        for (int i = 0; i < n; i++)
        {
            int a = many[i], b = many[(i + 1) % many.Length], c = few[at % few.Length];
            Rung(a, c);
            int d = c;
            if (steps[i]) d = few[++at % few.Length];
            Rung(b, d);
            int[] face = steps[i] ? [a, b, d, c] : [a, b, c];
            Vector2[]? uv = uvs == null ? null : Continue(a, b, face.Length);
            if (swap) { Array.Reverse(face); if (uv != null) Array.Reverse(uv); }
            faces.Add(face); if (uv != null) uvs!.Add(uv);
        }
        carry.Finish(faces, uvs);
        return n;
    }

    // An edge between the outlines that is already there would end up with four faces on it.
    void Rung(int a, int b)
    {
        if (map.Edges.TryGetValue(EdgeMap.Key(a, b), out var sides) && sides.Any(s => !gone.Contains(s.Face)))
            throw new InvalidOperationException($"The two outlines are already joined by edge {a}-{b}, so a band there would lie on top of faces that exist. Choose openings that don't share an edge between them, or inset them first.");
    }

    // A band has no paint of its own. It shows the paint beside its long edge, mirrored, so the colours run on.
    // For a removed face that is the very paint the face had.
    Vector2[] Continue(int a, int b, int corners)
    {
        var sides = map.Edges[EdgeMap.Key(a, b)];
        int fi = sides.FindIndex(s => gone.Contains(s.Face)) is >= 0 and var i ? sides[i].Face : sides[0].Face;
        return Beside(mesh, fi, a, b, corners);
    }
    public static Vector2[] Beside(Prop mesh, int fi, int a, int b, int corners)
    {
        var f = mesh.Faces[fi]; var uv = mesh.FaceUvs![fi];
        Vector2 from = uv[Array.IndexOf(f, a)], to = uv[Array.IndexOf(f, b)], middle = uv.Aggregate(Vector2.Add) / uv.Length;
        return corners == 3 ? [from, to, Vector2.Lerp((from + to) / 2, middle, .9f)] : [from, to, Vector2.Lerp(to, middle, .6f), Vector2.Lerp(from, middle, .6f)];
    }

    // An outline moved to the middle and brought to size 1, so only its shape and direction count.
    V[] Centred(int[] line)
    {
        var p = line.Select(i => mesh.Points[i]).ToArray(); V middle = p.Aggregate(V.Add) / p.Length;
        float size = MathF.Sqrt(p.Average(v => V.DistanceSquared(v, middle)));
        return p.Select(v => (v - middle) / MathF.Max(size, 1e-12f)).ToArray();
    }
    static float[] Along(V[] p, bool closed)
    {
        var at = new float[p.Length + (closed ? 1 : 0)];
        for (int i = 1; i < at.Length; i++) at[i] = at[i - 1] + V.Distance(p[i - 1], p[i % p.Length]);
        float whole = MathF.Max(at[^1], 1e-12f);
        return Array.ConvertAll(at, v => v / whole);
    }
    // How far apart the two outlines lie in the best position, and where on the second one that starts.
    (float Cost, int Turn) Twist(int[] one, int[] two, bool closed)
    {
        V[] p = Centred(one), q = Centred(two); var along = Along(p, closed); var other = Along(q, closed);
        float best = float.MaxValue; int turn = 0;
        for (int r = 0; r < (closed ? q.Length : 1); r++)
        {
            float cost = 0; int j = 0;
            float Reach(int k) => closed ? (r + k < q.Length ? other[r + k] : other[r + k - q.Length] + 1) - other[r] : other[k];
            for (int i = 0; i < p.Length && cost < best; i++)
            {
                while (j + 1 < q.Length && MathF.Abs(Reach(j + 1) - along[i]) < MathF.Abs(Reach(j) - along[i])) j++;
                cost += V.DistanceSquared(p[i], q[(r + j) % q.Length]);
            }
            // A clear gain is needed to turn further, so equal choices don't depend on rounding.
            if (cost < best - 1e-4f) { best = cost; turn = r; }
        }
        return (best, turn);
    }

    // For each edge of the longer outline: true when it faces an edge of the shorter one, false when it
    // faces a point. Every short edge is used once, in order, with the shortest cross edges overall.
    bool[] Steps(int[] many, int[] few, int n, int m)
    {
        var steps = new bool[n];
        if (n == m) { Array.Fill(steps, true); return steps; }
        if ((long)n * m > 30_000_000) { for (int i = 0; i < n; i++) steps[i] = (long)(i + 1) * m / n > (long)i * m / n; return steps; }
        V[] p = Centred(many), q = Centred(few);
        var took = new System.Collections.BitArray((n + 1) * (m + 1));
        var cost = new float[m + 1]; Array.Fill(cost, float.MaxValue); cost[0] = 0;
        for (int i = 1; i <= n; i++)
            for (int j = Math.Min(i, m); j >= 0; j--)
            {
                float stay = cost[j], step = j > 0 ? cost[j - 1] : float.MaxValue;
                bool forward = step < stay;
                took[i * (m + 1) + j] = forward;
                float least = MathF.Min(stay, step);
                cost[j] = least == float.MaxValue ? least : least + V.DistanceSquared(p[i % p.Length], q[j % q.Length]);
            }
        for (int i = n, j = m; i > 0; i--) if (steps[i - 1] = took[i * (m + 1) + j]) j--;
        return steps;
    }

    // Which connected part each point belongs to, once the chosen faces are gone.
    int[] Pieces()
    {
        var part = Enumerable.Range(0, mesh.Points.Count).ToArray();
        int Root(int i) { while (part[i] != i) i = part[i] = part[part[i]]; return i; }
        for (int fi = 0; fi < mesh.Faces.Count; fi++)
            if (!gone.Contains(fi)) foreach (int v in mesh.Faces[fi]) part[Root(v)] = Root(mesh.Faces[fi][0]);
        return Enumerable.Range(0, part.Length).Select(Root).ToArray();
    }
}

// Closes holes for Prop.FillHole. Several can be closed in one go.
internal sealed class HoleFill
{
    readonly Prop mesh;
    readonly EdgeMap map;
    readonly MeshCarry carry;
    readonly List<int[]> faces;
    readonly List<Vector2[]>? uvs;
    public HoleFill(Prop mesh, EdgeMap map)
    {
        this.mesh = mesh; this.map = map; carry = new(mesh);
        faces = [.. mesh.Faces]; uvs = carry.Uvs ? [.. mesh.FaceUvs!] : null;
    }
    public void Finish() => carry.Finish(faces, uvs);

    // The points around the hole, in the order its new face needs them.
    public List<int> Border(int a, int b)
    {
        var rim = new List<int> { a, b }; int from = a, at = b;
        for (int steps = 0; ; steps++)
        {
            if (map.NextOnBorder(from, at) is not int to || steps > map.Edges.Count) throw EdgeMap.Odd(at);
            if (to == a) break;
            // Two holes that touch at a point are two holes: keep the one with the starting edge.
            int again = rim.IndexOf(to, 1);
            if (again >= 0) rim.RemoveRange(again, rim.Count - again);
            rim.Add(to); (from, at) = (at, to);
        }
        int against = 0;
        for (int i = 0; i < rim.Count; i++) if (!map.Runs(rim[i], rim[(i + 1) % rim.Count])) against++;
        if (against != 0 && against != rim.Count) throw new InvalidOperationException("Some faces around this hole are inside out. Flip them first so they all face the same way.");
        if (against == 0) rim.Reverse();
        return rim;
    }

    public int Close(List<int> rim)
    {
        int n = rim.Count; var beside = Enumerable.Range(0, n).Select(i => map.Beside(rim[i], rim[(i + 1) % n])).ToArray();
        if (n < 3) throw EdgeMap.Odd(rim[0]);
        if (beside.All(f => f == beside[0]) && mesh.Faces[beside[0]].Length == n)
            throw new InvalidOperationException("This edge is the outside of a single loose face, not a hole. Use Solidify to give it a back.");
        var places = rim.Select(i => mesh.Points[i]).ToArray();
        if (n == 3 || OutlineMath.Level(places, .01f, out V normal) && OutlineMath.Simple(places, normal))
        {
            faces.Add([.. rim]); uvs?.Add(Picture(rim, beside, places));
            return 1;
        }
        // Uneven or winding holes get a point in the middle. Long edges count for more, so a dense stretch doesn't pull it over.
        var shares = new float[n]; float around = 0;
        for (int i = 0; i < n; i++) { float d = V.Distance(places[i], places[(i + 1) % n]) / 2; shares[i] += d; shares[(i + 1) % n] += d; around += d * 2; }
        int centre = carry.Add(rim.Select((p, i) => (p, around > 0 ? shares[i] / around : 1f / n)).ToArray());
        for (int i = 0; i < n; i++)
        {
            int a = rim[i], b = rim[(i + 1) % n];
            faces.Add([a, b, centre]); uvs?.Add(EdgeBridge.Beside(mesh, beside[i], a, b, 3));
        }
        return n;
    }

    // Where the new face sits on the picture. When the picture runs on around the hole, the hole in the picture
    // is used. Otherwise a small copy of the shape inside one face beside it, so it can't pick up strange colours.
    Vector2[] Picture(List<int> rim, int[] beside, V[] places)
    {
        int n = rim.Count; var uv = new Vector2[n]; bool whole = true;
        Vector2 Uv(int face, int point) => mesh.FaceUvs![face][Array.IndexOf(mesh.Faces[face], point)];
        for (int i = 0; i < n; i++)
        {
            uv[i] = Uv(beside[i], rim[i]);
            whole &= Vector2.DistanceSquared(uv[i], Uv(beside[(i + n - 1) % n], rim[i])) < 1e-8f;
        }
        static float Area(IReadOnlyList<Vector2> p) => p.Select((a, i) => { var b = p[(i + 1) % p.Count]; return a.X * b.Y - a.Y * b.X; }).Sum() / 2;
        // The hole must also lie the same way round as the faces beside it, or it is really the outside of the picture.
        if (whole && MathF.Abs(Area(uv)) > 1e-7f && Area(uv) * Area(mesh.FaceUvs![beside[0]]) > 0) return uv;
        var home = mesh.FaceUvs![beside.MaxBy(f => MathF.Abs(Area(mesh.FaceUvs![f])))];
        Vector2 middle = home.Aggregate(Vector2.Add) / home.Length; float room = float.MaxValue;
        for (int i = 0; i < home.Length; i++)
        {
            Vector2 a = home[i], d = home[(i + 1) % home.Length] - a; float t = d.LengthSquared() > 0 ? Math.Clamp(Vector2.Dot(middle - a, d) / d.LengthSquared(), 0, 1) : 0;
            room = MathF.Min(room, Vector2.Distance(middle, a + d * t));
        }
        V n3 = OutlineMath.Direction(places), centre = places.Aggregate(V.Add) / n; var (right, up) = OutlineMath.Axes(n3 == default ? V.UnitY : n3);
        float size = MathF.Max(places.Max(p => V.Distance(p, centre)), 1e-12f);
        return places.Select(p => middle + new Vector2(V.Dot(p - centre, right), V.Dot(p - centre, up)) / size * room * .9f).ToArray();
    }
}

// Merges faces across edges for Prop.DissolveEdges.
internal sealed class EdgeDissolve(Prop mesh)
{
    readonly List<int[]?> faces = [.. mesh.Faces];
    readonly Dictionary<(int, int), int> side = [];     // The face that runs from the first point to the second, or -1 when several do.
    List<Vector2[]?>? uvs;

    public int Run(IEnumerable<(int, int)> edges)
    {
        var carry = new MeshCarry(mesh);
        uvs = carry.Uvs ? [.. mesh.FaceUvs!] : null;
        for (int fi = 0; fi < faces.Count; fi++) foreach (var e in Around(faces[fi]!)) if (!side.TryAdd(e, fi)) side[e] = -1;
        int removed = 0; var ends = new HashSet<int>(); var chosen = edges.Select(e => EdgeMap.Key(e.Item1, e.Item2)).Distinct().ToList();
        // A merge can make room for one that was not possible before, so go over the rest again.
        for (bool more = true; more;)
        {
            more = false;
            for (int i = chosen.Count - 1; i >= 0; i--) if (!side.ContainsKey(chosen[i]) && !side.ContainsKey((chosen[i].Item2, chosen[i].Item1))) chosen.RemoveAt(i);
            foreach (var (a, b) in chosen) if (Merge(a, b, ends) is > 0 and var n) { removed += n; more = true; }
        }
        if (removed == 0) return 0;
        Tidy(ends);
        carry.Finish(faces.Where(f => f != null).ToList()!, uvs?.Where(u => u != null).ToList()!);
        return removed;
    }
    static IEnumerable<(int, int)> Around(int[] f) => f.Select((v, i) => (v, f[(i + 1) % f.Length]));

    int Merge(int a, int b, HashSet<int> ends)
    {
        if (!side.TryGetValue((a, b), out int fi) || !side.TryGetValue((b, a), out int gi) || fi < 0 || gi < 0 || fi == gi) return 0;
        int[] f = faces[fi]!, g = faces[gi]!; int n = f.Length;
        bool Shared(int k) => side[(f[(k + n) % n], f[(k + 1) % n])] >= 0 && side.TryGetValue((f[(k + 1) % n], f[(k + n) % n]), out int other) && other == gi;
        // Two faces can share several edges in a row. They all go together; if the faces also meet
        // somewhere else, merging them would leave a ring with a hole, which one face can't be.
        int first = Array.IndexOf(f, a), last = first, total = Enumerable.Range(0, n).Count(Shared);
        if (total == n || total == g.Length) return 0;
        while (Shared(first - 1 + n)) first = (first - 1 + n) % n;
        while (Shared((last + 1) % n)) last = (last + 1) % n;
        int run = (last - first + n) % n + 1;
        if (run != total) return 0;
        int start = f[first], end = f[(last + 1) % n], atEnd = (last + 1) % n, inG = Array.IndexOf(g, start);
        int[] keepF = [.. Enumerable.Range(0, n - run + 1).Select(k => (atEnd + k) % n)], keepG = [.. Enumerable.Range(1, g.Length - run - 1).Select(k => (inG + k) % g.Length)];
        int[] merged = [.. keepF.Select(k => f[k]), .. keepG.Select(k => g[k])];
        if (merged.Length < 3 || merged.Distinct().Count() != merged.Length) return 0;
        V[] Places(int[] ids) => ids.Select(i => mesh.Points[i]).ToArray();
        V nf = OutlineMath.Direction(Places(f)), ng = OutlineMath.Direction(Places(g)), whole = OutlineMath.Direction(Places(merged));
        if (whole == default || nf != default && V.Dot(nf, whole) < .1f || ng != default && V.Dot(ng, whole) < .1f || !OutlineMath.Simple(Places(merged), whole)) return 0;
        // A face with one and the same neighbour all around would just be the back of that neighbour.
        var next = Around(merged).Select(e => side.TryGetValue((e.Item2, e.Item1), out int o) ? o : -2).ToArray();
        if (next.All(o => o >= 0 && o == next[0])) return 0;

        if (uvs != null) uvs[fi] = Picture(fi, gi, keepF, keepG, start, end);
        foreach (var e in Around(f)) side.Remove(e);
        foreach (var e in Around(g)) side.Remove(e);
        faces[fi] = merged; faces[gi] = null; if (uvs != null) uvs[gi] = null;
        foreach (var e in Around(merged)) side[e] = fi;
        ends.Add(start); ends.Add(end);
        return run;
    }

    // The merged face keeps both pictures when they join along the edge. When they are separate pieces, it uses the
    // larger face's piece and the other side takes the colours nearest to it.
    Vector2[] Picture(int fi, int gi, int[] keepF, int[] keepG, int start, int end)
    {
        int[] f = faces[fi]!, g = faces[gi]!; Vector2[] uf = uvs![fi]!, ug = uvs[gi]!;
        bool Same(int p) => Vector2.DistanceSquared(uf[Array.IndexOf(f, p)], ug[Array.IndexOf(g, p)]) < 1e-8f;
        if (Same(start) && Same(end)) return [.. keepF.Select(k => uf[k]), .. keepG.Select(k => ug[k])];
        V[] Places(int[] ids) => ids.Select(i => mesh.Points[i]).ToArray();
        bool big = OutlineMath.Area(Places(f)).Length() >= OutlineMath.Area(Places(g)).Length() * .999f;
        var (home, at) = big ? (Places(f), uf) : (Places(g), ug);
        Vector2 Nearest(int point)
        {
            V p = mesh.Points[point]; float best = float.MaxValue; Vector2 found = default;
            for (int i = 0; i < home.Length; i++)
            {
                int j = (i + 1) % home.Length; V d = home[j] - home[i];
                float t = d.LengthSquared() > 0 ? Math.Clamp(V.Dot(p - home[i], d) / d.LengthSquared(), 0, 1) : 0, far = V.DistanceSquared(p, home[i] + d * t);
                if (far < best) { best = far; found = Vector2.Lerp(at[i], at[j], t); }
            }
            return found;
        }
        return [.. keepF.Select(k => big ? uf[k] : Nearest(f[k])), .. keepG.Select(k => big ? Nearest(g[k]) : ug[k])];
    }

    // Takes out points that are left in the middle of a straight edge. One that carries something its
    // neighbours don't give back in between, such as its own joint weights, stays.
    void Tidy(HashSet<int> ends)
    {
        var around = ends.ToDictionary(p => p, _ => new List<int>());
        for (int fi = 0; fi < faces.Count; fi++) if (faces[fi] is { } f) foreach (int v in f) if (around.TryGetValue(v, out var list)) list.Add(fi);
        foreach (var (p, on) in around)
        {
            if (on.Count is 0 or > 2) continue;
            int x = -1, y = -1; bool plain = true;
            foreach (int fi in on)
            {
                var f = faces[fi]!; int k = Array.IndexOf(f, p), prev = f[(k + f.Length - 1) % f.Length], next = f[(k + 1) % f.Length];
                if (x < 0) (x, y) = (prev, next); else plain &= (prev, next) == (y, x);
                plain &= f.Length > 3;
            }
            if (!plain || side.ContainsKey((x, y)) || side.ContainsKey((y, x))) continue;
            V a = mesh.Points[x], b = mesh.Points[p], c = mesh.Points[y]; float whole = V.Distance(a, c), t = whole > 0 ? V.Distance(a, b) / whole : 2;
            if (!(t < 1) || V.Distance(b, V.Lerp(a, c, t)) > whole * .002f || !Even(x, p, y, t, whole)) continue;
            if (uvs != null && on.Any(fi => { var f = faces[fi]!; var u = uvs[fi]!; Vector2 At(int q) => u[Array.IndexOf(f, q)]; return Vector2.Distance(At(p), Vector2.Lerp(At(x), At(y), t)) > .002f; })) continue;
            foreach (int fi in on)
            {
                var f = faces[fi]!; int k = Array.IndexOf(f, p);
                foreach (var e in Around(f)) side.Remove(e);
                faces[fi] = [.. f[..k], .. f[(k + 1)..]];
                if (uvs != null) uvs[fi] = [.. uvs[fi]![..k], .. uvs[fi]![(k + 1)..]];
                foreach (var e in Around(faces[fi]!)) side[e] = fi;
            }
        }
    }
    bool Even(int x, int p, int y, float t, float whole)
    {
        if (mesh.Mask is { } mask && mask.Length == mesh.Points.Count && MathF.Abs(mask[p] - float.Lerp(mask[x], mask[y], t)) > .02f) return false;
        if (mesh.ShapeKeys?.Values.Any(k => k?.Length == mesh.Points.Count && V.Distance(k[p], V.Lerp(k[x], k[y], t)) > whole * .002f) == true) return false;
        if (mesh.Skin is not { } skin || skin.Weights.Count != mesh.Points.Count) return true;
        var mix = skin.Weights[p].ToMix();
        foreach (var (joint, w) in skin.Weights[x].ToMix()) mix[joint] = mix.GetValueOrDefault(joint) - w * (1 - t);
        foreach (var (joint, w) in skin.Weights[y].ToMix()) mix[joint] = mix.GetValueOrDefault(joint) - w * t;
        return mix.Values.Sum(MathF.Abs) < .02f;
    }
}
