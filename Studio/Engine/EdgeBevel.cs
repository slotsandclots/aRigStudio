namespace Studio;

// The bevel behind Prop.BevelEdges. Around every point of a cut edge the old point is replaced by a ring:
// each edge that stays gets one point a little way along it, and each corner between two cut edges gets one
// point inside its face. Every cut edge becomes a strip between the points on its two sides, and what is
// left open in the middle of a ring gets a cap. All ring points move away from the old point in a straight
// line as the width grows, which is what makes the largest safe width easy to find.
internal sealed class EdgeBevel
{
    // Leaves a sliver between two cuts, so an edge between them never shrinks to nothing.
    const float Room = .98f;

    sealed class Site
    {
        public V Way;           // How far it moves for a width of 1.
        public int End = -1;    // The far point of the edge it slides on, or -1 for a point inside a face.
        public int Corner;      // The corner of the fan it lies in, when inside a face.
        public int Id;
    }
    sealed class Spot
    {
        public int At;
        public List<(int Face, int Corner)> Corners = [];
        public List<int> Ends = [];
        public bool Open;
        public bool[] Cut = [];
        public List<Site> Ring = [];
        public int[] In = [], Out = [];     // For each corner, the ring point on its incoming and its outgoing edge.
        public int[][] Profile = [];        // For each cut edge, its points from the corner before it to the corner after it.
        public float[] Apex = [];           // For each cut edge, where on it the round part has its middle, as a share of its length.
        public Dictionary<int, Vector2> Uv = [];
        public int Cuts => Cut.Count(c => c);
        public int Before(int i) => i > 0 ? i - 1 : Corners.Count - 1;
    }

    readonly Prop mesh;
    readonly EdgeMap map;
    readonly int segments;
    readonly List<(int A, int B)> cuts = [];
    readonly SortedDictionary<int, Spot> spots = [];
    readonly Dictionary<int, V> normals = [];
    MeshCarry carry = null!;
    List<int[]> faces = null!;
    List<Vector2[]>? uvs;

    public EdgeBevel(Prop mesh, IEnumerable<(int, int)> edges, int segments)
    {
        this.mesh = mesh; this.segments = segments;
        map = new(mesh);
        foreach (var (a, b) in edges.Select(e => EdgeMap.Key(e.Item1, e.Item2)).Distinct())
        {
            int uses = map.Uses(a, b);
            if (uses == 0) throw new InvalidOperationException($"There is no edge between points {a} and {b}.");
            if (uses > 2) throw EdgeMap.Odd(a);
            // A border edge has only one face, so there is no ridge to cut.
            if (uses == 2) cuts.Add((a, b));
        }
        if (cuts.Count == 0) throw new InvalidOperationException("Choose at least one edge that has a face on both sides.");
        var chosen = cuts.ToHashSet();
        foreach (int v in cuts.SelectMany(c => new[] { c.A, c.B }).Distinct())
        {
            var fan = map.Fan(v) ?? throw EdgeMap.Odd(v);
            spots[v] = new Spot { At = v, Corners = fan.Corners, Ends = fan.Ends, Open = fan.Open, Cut = fan.Ends.Select(e => chosen.Contains(EdgeMap.Key(v, e))).ToArray() };
        }
        foreach (var (a, b) in cuts)
        {
            if (!(V.Distance(P(a), P(b)) > 1e-7f)) throw new InvalidOperationException($"Edge {a}-{b} has no length. Merge its points first.");
            var (one, two) = Sides(a, b);
            V along = V.Normalize(P(b) - P(a));
            if (V.Dot(V.Cross(Normal(one), along), V.Cross(Normal(two), -along)) > .9998f)
                throw new InvalidOperationException($"The two faces at edge {a}-{b} lie flat on each other, so there is no room for a bevel.");
        }
        foreach (var s in spots.Values) Lay(s);
    }

    V P(int i) => mesh.Points[i];
    V Normal(int face)
    {
        if (normals.TryGetValue(face, out var n)) return n;
        n = OutlineMath.Direction(mesh.Faces[face].Select(P).ToArray());
        return normals[face] = n != default ? n : throw new InvalidOperationException($"Face {face} beside the bevel has no area. Remove it first.");
    }
    // The face running from a to b, then the one running back.
    (int One, int Two) Sides(int a, int b)
    {
        var s = map.Edges[EdgeMap.Key(a, b)];
        return s[0].Out == a < b ? (s[0].Face, s[1].Face) : (s[1].Face, s[0].Face);
    }

    // Decides which points the ring of a spot has and which way each of them moves.
    void Lay(Spot s)
    {
        int n = s.Ends.Count, c = s.Corners.Count;
        var way = s.Ends.Select(e => P(e) - P(s.At)).ToArray();
        for (int i = 0; i < n; i++)
            way[i] = way[i].Length() > 1e-7f ? V.Normalize(way[i]) : throw new InvalidOperationException($"Edge {s.At}-{s.Ends[i]} has no length. Merge its points first.");
        var far = Reach(s, way); var ofEdge = new int[n]; var ofCorner = new int[c];
        for (int i = 0; i < n; i++)
        {
            ofEdge[i] = -1;
            if (!s.Cut[i])
            {
                ofEdge[i] = s.Ring.Count;
                s.Ring.Add(new() { Way = way[i] * far[i], End = s.Ends[i] });
            }
            if (i >= c) continue;
            ofCorner[i] = -1;
            int next = (i + 1) % n;
            if (!s.Cut[i] || !s.Cut[next]) continue;
            // The spot as far from one edge as from the other, inside the face.
            V face = Normal(s.Corners[i].Face), local = V.Cross(way[i], way[next]);
            if (local.Length() > .05f) face = V.Normalize(V.Dot(local, face) < 0 ? -local : local);
            V left = V.Cross(face, way[i]), right = V.Cross(way[next], face), mid = left + right;
            mid = mid.Length() > 1e-3f ? V.Normalize(mid) : way[i];
            ofCorner[i] = s.Ring.Count;
            s.Ring.Add(new() { Way = mid / MathF.Max(V.Dot(mid, left), .2f), Corner = i });
        }
        s.In = new int[c]; s.Out = new int[c];
        for (int i = 0; i < c; i++)
        {
            int next = (i + 1) % n;
            s.Out[i] = ofCorner[i] >= 0 ? ofCorner[i] : !s.Cut[i] ? ofEdge[i] : ofEdge[next];
            s.In[i] = ofCorner[i] >= 0 ? ofCorner[i] : !s.Cut[next] ? ofEdge[next] : ofEdge[i];
        }
    }

    // How far a point slides along each edge that stays, for a width of 1: far enough to lie that much away
    // from the cut edge beside it. An edge that almost runs along the cut would need to go endlessly far, so
    // that is limited. Edges further from a cut fall in between their neighbours, which keeps the ring even.
    float[] Reach(Spot s, V[] way)
    {
        int n = way.Length; var far = new float[n];
        // Walks away from edge i until it finds a cut, adding up the angle on the way there.
        (float Reach, float Angle)? Look(int i, int step)
        {
            float angle = 0;
            for (int k = i; ; k = (k + step + n) % n)
            {
                int next = k + step;
                if (s.Open && (next < 0 || next >= n)) return null;
                next = (next + n) % n; float lean = V.Dot(way[k], way[next]), across = V.Cross(way[k], way[next]).Length();
                if (s.Cut[next]) return (1 / MathF.Max(across, lean > 0 ? .25f : .5f), angle);
                angle += MathF.Atan2(across, lean);
            }
        }
        for (int i = 0; i < n; i++)
        {
            if (s.Cut[i]) continue;
            far[i] = (Look(i, -1), Look(i, 1)) switch
            {
                ({ } a, { } b) => a.Angle + b.Angle > 1e-4f ? (a.Reach * b.Angle + b.Reach * a.Angle) / (a.Angle + b.Angle) : (a.Reach + b.Reach) / 2,
                ({ } a, null) => a.Reach, (null, { } b) => b.Reach, _ => 1
            };
        }
        // Where a face bends inwards at the point, the cut beside it runs on past the point, into that face. The
        // edge that stays then has to grow back to meet it. That only fits when the strip has no cap at its end.
        int sites = s.Cut.Count(c => !c) + Enumerable.Range(0, s.Corners.Count).Count(i => s.Cut[i] && s.Cut[(i + 1) % n]);
        if (sites != 2) return far;
        for (int i = 0; i < n; i++)
        {
            if (s.Cut[i]) continue;
            var beside = new List<bool>();
            if ((i < s.Corners.Count) && s.Cut[(i + 1) % n]) beside.Add(Inward(s, way, i));
            if ((i > 0 || !s.Open) && s.Cut[(i + n - 1) % n]) beside.Add(Inward(s, way, s.Before(i)));
            if (beside.Count > 0 && beside.All(b => b)) far[i] = -far[i];
        }
        return far;
    }
    // True when a face has an inside corner here, wider than half a turn.
    bool Inward(Spot s, V[] way, int corner)
    {
        V turn = V.Cross(way[corner], way[(corner + 1) % way.Length]);
        return turn.Length() > .02f && V.Dot(turn, Normal(s.Corners[corner].Face)) < 0;
    }

    V Way(int point, int face, bool outgoing)
    {
        if (!spots.TryGetValue(point, out var s)) return default;
        int i = s.Corners.FindIndex(c => c.Face == face);
        return s.Ring[outgoing ? s.Out[i] : s.In[i]].Way;
    }
    IEnumerable<int> Touched() => spots.Values.SelectMany(s => s.Corners.Select(c => c.Face)).Distinct();
    // The largest width, up to the wanted one, at which no two cuts meet.
    float Fit(float wanted)
    {
        float width = wanted;
        var check = new List<(V[] Old, V[] Ways, V Normal)>();
        foreach (int fi in Touched())
        {
            var f = mesh.Faces[fi]; var old = new List<V>(); var ways = new List<V>();
            for (int k = 0; k < f.Length; k++)
            {
                int a = f[k], b = f[(k + 1) % f.Length];
                V along = P(b) - P(a); float length = along.Length();
                V start = Way(a, fi, true), end = Way(b, fi, false);
                float eaten = length > 0 ? V.Dot(start - end, along) / length : 0;
                if (eaten > 0) width = MathF.Min(width, length * Room / eaten);
                V first = Way(a, fi, false);
                old.Add(P(a)); ways.Add(first);
                if (V.DistanceSquared(first, start) > 1e-12f) { old.Add(P(a)); ways.Add(start); }
            }
            var outline = f.Select(P).ToArray(); V n = OutlineMath.Direction(outline);
            // A face that was already crossed says nothing about the width.
            if (n != default && f.Length <= 400 && OutlineMath.Simple(outline, n)) check.Add(([.. old], [.. ways], n));
        }
        foreach (var (old, ways, n) in check)
            for (int tries = 0; !OutlineMath.Simple(old.Select((v, i) => v + ways[i] * width).ToArray(), n); tries++)
            {
                if (tries == 120) throw new InvalidOperationException("There is no room for a bevel here. Remove very thin faces beside these edges first.");
                width *= .92f;
            }
        if (!(width > 1e-6f)) throw new InvalidOperationException("There is no room for a bevel here. Merge very short edges first.");
        return width;
    }

    public float Run(float wanted)
    {
        if (!float.IsFinite(wanted) || wanted <= 0) throw new InvalidOperationException("The bevel width must be more than zero.");
        float width = Fit(wanted);
        carry = new(mesh);
        faces = []; uvs = carry.Uvs ? [] : null;
        foreach (var s in spots.Values) { Place(s, width); Round(s); }
        for (int fi = 0; fi < mesh.Faces.Count; fi++) Trim(fi);
        foreach (var (a, b) in cuts) Strip(a, b);
        foreach (var s in spots.Values) Cap(s);
        carry.Finish(faces, uvs);
        return width;
    }

    // How much of its edge a point slides along for a width of 1. Below zero it moves away from the edge.
    float Share(Site site, V from) => V.Dot(site.Way, P(site.End) - from) / V.DistanceSquared(from, P(site.End));

    void Place(Spot s, float width)
    {
        V v = P(s.At);
        foreach (var site in s.Ring)
        {
            V to = v + site.Way * width;
            if (site.End >= 0) { site.Id = carry.Between(s.At, site.End, Share(site, v) * width); continue; }
            int fi = s.Corners[site.Corner].Face; var f = mesh.Faces[fi];
            site.Id = carry.Add(OutlineMath.Shares(f.Select(P).ToArray(), Normal(fi), to).Select((w, i) => (f[i], w)).ToArray(), to);
        }
    }

    // Lays the points of each cut edge from one side to the other: an arc that leaves both faces smoothly.
    void Round(Spot s)
    {
        int n = s.Ends.Count, count = s.Cuts;
        s.Profile = new int[n][]; s.Apex = new float[n];
        float Turn(int i)
        {
            V along = V.Normalize(P(s.Ends[i]) - P(s.At));
            V one = V.Cross(along, Normal(s.Corners[s.Before(i)].Face)), two = V.Cross(Normal(s.Corners[i].Face), along);
            return MathF.PI - MathF.Acos(Math.Clamp(V.Dot(one, two), -1, 1));
        }
        var cut = Enumerable.Range(0, n).Where(i => s.Cut[i]).ToArray();
        bool shared = count == 2 && s.Ring.Count == 2;
        float mean = shared ? cut.Average(Turn) : 0;
        foreach (int i in cut)
        {
            int from = s.Ring[s.In[s.Before(i)]].Id, to = s.Ring[s.Out[i]].Id;
            var line = s.Profile[i] = new int[segments + 1];
            if (shared && i == cut[1])
            {
                // A loop passing through uses one arc for both strips, so they join without a gap.
                line = s.Profile[i] = s.Profile[cut[0]].Reverse().ToArray();
                continue;
            }
            Array.Fill(line, from); line[segments] = to;
            V along = P(s.Ends[i]) - P(s.At); float length = along.Length(); along /= length;
            // Where cuts meet, the arc belongs further along the edge. Elsewhere it lies in the plane of the
            // end face or the mitre, which passes through the old point.
            float x = count == 1 || shared ? 0 : (V.Dot(carry[from] - P(s.At), along) + V.Dot(carry[to] - P(s.At), along)) / 2 / length;
            s.Apex[i] = x;
            if (from == to || segments == 1) continue;
            double turn = Math.Clamp(shared ? mean : Turn(i), .02, 2.9), slope = Math.Tan(turn / 2);
            for (int j = 1; j < segments; j++)
            {
                // Two legs, from one side to the edge and on to the other side, give a circle when they are equally long.
                double angle = turn * j / segments, second = (1 - Math.Cos(angle)) / (Math.Sin(turn) * slope), first = Math.Sin(angle) / slope - Math.Cos(turn) * second;
                float a = (float)(1 - first), mid = (float)(first - second), b = (float)second;
                line[j] = carry.Add([(from, a), (s.At, mid * (1 - x)), (s.Ends[i], mid * x), (to, b)]);
            }
        }
    }

    Vector2 CornerUv(int face, int k) { var uv = mesh.FaceUvs![face]; return uv[(k + uv.Length) % uv.Length]; }
    // The place on the picture of a ring point, as the given corner's face shows it.
    Vector2 SiteUv(Spot s, int corner, int ring)
    {
        var (fi, k) = s.Corners[corner]; var site = s.Ring[ring]; V v = P(s.At);
        bool inside = site.End < 0;
        if (!inside && Share(site, v) < 0)
        {
            var way = s.Ends.Select(e => V.Normalize(P(e) - v)).ToArray();
            if (!(inside = Inward(s, way, corner))) return CornerUv(fi, k);
        }
        if (inside)
        {
            var outline = mesh.Faces[fi].Select(P).ToArray(); var shares = OutlineMath.Shares(outline, Normal(fi), carry[site.Id]);
            Vector2 sum = default;
            for (int i = 0; i < shares.Length; i++) sum += mesh.FaceUvs![fi][i] * shares[i];
            return Vector2.Clamp(sum, Vector2.Zero, Vector2.One);
        }
        float t = V.Distance(carry[site.Id], v) / V.Distance(P(site.End), v);
        return Vector2.Lerp(CornerUv(fi, k), CornerUv(fi, site.End == s.Ends[corner] ? k + 1 : k - 1), Math.Clamp(t, 0, 1));
    }

    void Put(IReadOnlyList<int> ids, IReadOnlyList<Vector2>? places)
    {
        var face = new List<int>(ids.Count); var uv = new List<Vector2>();
        for (int i = 0; i < ids.Count; i++)
        {
            if (face.Count > 0 && (ids[i] == face[^1] || i == ids.Count - 1 && ids[i] == face[0])) continue;
            face.Add(ids[i]); if (places != null) uv.Add(places[i]);
        }
        if (face.Count < 3) return;
        faces.Add([.. face]); uvs?.Add([.. uv]);
    }

    // An old face with its corners moved in.
    void Trim(int fi)
    {
        var f = mesh.Faces[fi];
        if (!f.Any(spots.ContainsKey)) { faces.Add(f); uvs?.Add(mesh.FaceUvs![fi]); return; }
        var ids = new List<int>(); var places = uvs == null ? null : new List<Vector2>();
        for (int k = 0; k < f.Length; k++)
        {
            if (!spots.TryGetValue(f[k], out var s)) { ids.Add(f[k]); places?.Add(CornerUv(fi, k)); continue; }
            int c = s.Corners.FindIndex(x => x.Face == fi), next = (c + 1) % s.Ends.Count;
            ids.Add(s.Ring[s.In[c]].Id); places?.Add(SiteUv(s, c, s.In[c]));
            if (s.In[c] == s.Out[c]) continue;
            if (s.Cuts == 1 && s.Ring.Count == 2 && !s.Cut[c] && !s.Cut[next])
            {
                // The end of a strip lies in this face, so the face takes on its shape and needs no cap.
                int cut = Array.IndexOf(s.Cut, true); var line = s.Profile[cut];
                for (int j = 1; j < segments; j++)
                {
                    ids.Add(line[j]);
                    if (places == null) continue;
                    // The arc lies between the two edges of this corner, so its place follows from theirs.
                    var (a, b) = Along(s, c, carry[line[j]]); Vector2 at = CornerUv(fi, k);
                    places.Add(at + (CornerUv(fi, k + 1) - at) * a + (CornerUv(fi, k - 1) - at) * b);
                }
            }
            ids.Add(s.Ring[s.Out[c]].Id); places?.Add(SiteUv(s, c, s.Out[c]));
        }
        Put(ids, places);
    }
    // A spot as shares of a corner's outgoing and incoming edge, kept inside the corner.
    (float Out, float In) Along(Spot s, int corner, V spot)
    {
        var (fi, k) = s.Corners[corner]; var f = mesh.Faces[fi];
        V v = P(s.At), a = P(f[(k + 1) % f.Length]) - v, b = P(f[(k + f.Length - 1) % f.Length]) - v, p = spot - v;
        float aa = a.LengthSquared(), bb = b.LengthSquared(), ab = V.Dot(a, b), pa = V.Dot(p, a), pb = V.Dot(p, b), det = aa * bb - ab * ab;
        float x, y;
        if (det > aa * bb * .01f) { x = (pa * bb - pb * ab) / det; y = (pb * aa - pa * ab) / det; }
        else { x = pa / aa; y = pb / bb; }
        x = Math.Clamp(x, 0, 1); y = Math.Clamp(y, 0, 1);
        return x + y > 1 ? (x / (x + y), y / (x + y)) : (x, y);
    }

    // The new faces along one cut edge. They show the part of the picture the cut took from the faces
    // beside it: straight across when the picture carries on over the edge, else each side its own.
    void Strip(int a, int b)
    {
        var (one, two) = Sides(a, b);
        Spot s = spots[a], t = spots[b];
        int i = s.Ends.IndexOf(b), j = t.Ends.IndexOf(a);
        var near = s.Profile[i].Reverse().ToArray(); var far = t.Profile[j];
        Vector2[]? first = null, second = null; bool whole = true; int half = (segments + 1) / 2;
        if (uvs != null)
        {
            // For one end: the place at the first side, at the edge as each side sees it, and at the second side.
            Vector2[] End(Spot p, int e, bool outgoingFirst)
            {
                int before = p.Before(e); float x = Math.Clamp(p.Apex[e], 0, 1);
                var (bf, bk) = p.Corners[before]; var (af, ak) = p.Corners[e];
                Vector2[] all = [SiteUv(p, before, p.In[before]), Vector2.Lerp(CornerUv(bf, bk), CornerUv(bf, bk - 1), x),
                    Vector2.Lerp(CornerUv(af, ak), CornerUv(af, ak + 1), x), SiteUv(p, e, p.Out[e])];
                if (outgoingFirst) Array.Reverse(all);
                return all;
            }
            first = End(s, i, true); second = End(t, j, false);
            whole = Close(first[1], first[2]) && Close(second[1], second[2]);
        }
        Vector2 At(Vector2[] end, int step, bool onFirst)
        {
            if (!whole) return onFirst ? Vector2.Lerp(end[0], end[1], (float)step / half) : Vector2.Lerp(end[2], end[3], (float)(step - half) / (segments - half));
            float x = 2f * step / segments;
            return x <= 1 ? Vector2.Lerp(end[0], end[1], x) : Vector2.Lerp(end[2], end[3], x - 1);
        }
        for (int k = 0; k < segments; k++)
        {
            bool side = k < half;
            Put([far[k], near[k], near[k + 1], far[k + 1]], first == null ? null : [At(second!, k, side), At(first, k, side), At(first, k + 1, side), At(second!, k + 1, side)]);
        }
    }
    static bool Close(Vector2 a, Vector2 b) => Vector2.DistanceSquared(a, b) < 1e-8f;

    // Closes what is left between the strips and the trimmed faces.
    void Cap(Spot s)
    {
        int m = s.Ring.Count, count = s.Cuts;
        if (m < 3) return;
        // The whole ring in order, with the arcs filled in.
        var ring = new List<int>(); var cut = Enumerable.Range(0, s.Ends.Count).Where(i => s.Cut[i]).ToArray();
        var arcAt = cut.ToDictionary(i => s.In[s.Before(i)], i => i);
        for (int r = 0; r < m; r++)
        {
            ring.Add(s.Ring[r].Id);
            if (arcAt.TryGetValue(r, out int i)) ring.AddRange(s.Profile[i][1..^1]);
        }
        if (uvs != null) Paint(s, cut, ring);
        var places = ring.Select(i => carry[i]).ToArray();
        // Seen from above, the ring always runs once around the old point. So a fan from right under that point can
        // never fold over, and it takes over when an uneven ring would fold the nicer shapes.
        V up = default;
        foreach (var (fi, k) in s.Corners) { var f = mesh.Faces[fi]; V n = V.Cross(P(f[(k + 1) % f.Length]) - P(s.At), P(f[(k + f.Length - 1) % f.Length]) - P(s.At)); up += V.Dot(n, Normal(fi)) < 0 ? -n : n; }
        up = up.Length() > 0 ? V.Normalize(up) : OutlineMath.Direction(places);
        // How high it sits follows from the ring, so a ring that slopes gets a centre on that slope.
        var shares = OutlineMath.Shares(places, up, P(s.At));
        V middle = places.Aggregate(V.Add) / places.Length, level = P(s.At) + up * V.Dot(middle - P(s.At), up);
        V under = shares.Min() > 0 && shares.Max() < .9f ? places.Select((p, i) => p * shares[i]).Aggregate(V.Add) : level;
        var best = Shape(s, cut, ring, places, under); float worst = Worst(best, up);
        if (worst < .02f)
            foreach (V centre in new[] { under, level, middle })
            {
                var fan = Fan(ring, Inside(s, ring, places, centre)); float w = Worst(fan, up);
                if (w > worst) (best, worst) = (fan, w);
            }
        foreach (var ids in best) Put(ids, uvs == null ? null : ids.Select(i => s.Uv[i]).ToArray());
    }
    static List<int[]> Fan(List<int> ring, int centre) => ring.Select((r, j) => new[] { r, ring[(j + 1) % ring.Count], centre }).ToList();
    // How far the most tilted face of a cap still looks the way the cap does. Below zero it is folded over.
    float Worst(List<int[]> cap, V up) => cap.Min(ids =>
    {
        var p = ids.Distinct().Select(i => carry[i]).ToArray();
        if (p.Length < 3) return 1;
        V way = OutlineMath.Direction(p);
        // A sliver counts as folded too, because rounding decides which way it looks.
        bool sliver = OutlineMath.Area(p).Length() < 1e-4f * p.Max(v => V.DistanceSquared(v, p[0]));
        return way == default || sliver || p.Length > 3 && !OutlineMath.Simple(p, up) ? -1 : V.Dot(way, up);
    });

    List<int[]> Shape(Spot s, int[] cut, List<int> ring, V[] places, V under)
    {
        int m = s.Ring.Count, count = cut.Length;
        if (count == 2 && segments > 1)
        {
            // Two cuts: carry the strips on into each other, and take in the points between them at both ends.
            var p = s.Profile[cut[0]]; var q = s.Profile[cut[1]];
            List<int> Between(int from, int to)
            {
                var list = new List<int>();
                for (int k = (ring.IndexOf(from) + 1) % ring.Count; from != to && ring[k] != to; k = (k + 1) % ring.Count) list.Add(ring[k]);
                return list;
            }
            return Enumerable.Range(0, segments).Select(j => (int[])
                [p[j], p[j + 1], .. j == segments - 1 ? Between(p[^1], q[0]) : [], q[segments - j - 1], q[segments - j], .. j == 0 ? Between(q[^1], p[0]) : []]).ToList();
        }
        if (segments == 1 || OutlineMath.Level(places, 1e-3f, out _)) return [[.. ring]];
        if (count == 1 && m == 3)
        {
            var p = s.Profile[cut[0]]; int tip = s.Ring.Select(r => r.Id).First(i => i != p[0] && i != p[^1]);
            return Enumerable.Range(0, segments).Select(j => new[] { p[j], p[j + 1], tip }).ToList();
        }
        var ball = count > 2 ? Ball(s, cut, places) : null;
        return count == m ? Dome(s, ring, places, ball) : Fan(ring, Inside(s, ring, places, OnBall(ball, under, places)));
    }

    // A new point inside a cap. It takes most from the ring points nearest to it.
    int Inside(Spot s, List<int> ring, V[] places, V at)
    {
        var shares = places.Select(p => 1 / MathF.Max(V.DistanceSquared(p, at), 1e-14f)).ToArray(); float sum = shares.Sum();
        int id = carry.Add(ring.Select((r, i) => (r, shares[i] / sum)).ToArray(), at);
        if (uvs != null) s.Uv[id] = ring.Select((r, i) => s.Uv[r] * (shares[i] / sum)).Aggregate(Vector2.Add);
        return id;
    }

    // Where every edge is cut, the arcs enclose a patch with one side per edge. It is filled with
    // quads: a small grid at each corner, meeting in the middle.
    List<int[]> Dome(Spot s, List<int> ring, V[] places, (V Middle, float Size)? ball)
    {
        int m = s.Ring.Count, half = segments / 2; bool even = segments % 2 == 0;
        int total = ring.Count, last = even ? half - 1 : half;
        // Grid point (a, b) of a corner is a steps along the arc after it and b steps along the arc before it.
        var ids = new Dictionary<(int, int, int), int>(); var spot = new List<V>(places); var links = new List<HashSet<int>>();
        int At(int corner, int a, int b)
        {
            corner = (corner + m) % m;
            if (b == 0) return (corner * segments + a) % total;
            if (a == 0) return (corner * segments - b + total) % total;
            if (even && a == half) return b == half ? Id((0, half, half)) : Id(((corner + 1) % m, b, half));
            return Id((corner, a, b));
        }
        int Id((int, int, int) key)
        {
            if (ids.TryGetValue(key, out int id)) return id;
            spot.Add(places.Aggregate(V.Add) / total);
            return ids[key] = spot.Count - 1;
        }
        var quads = new List<int[]>();
        for (int c = 0; c < m; c++)
        {
            for (int a = 0; a < half; a++) for (int b = 0; b < half; b++) quads.Add([At(c, a, b), At(c, a + 1, b), At(c, a + 1, b + 1), At(c, a, b + 1)]);
            if (!even) for (int b = 0; b < half; b++) quads.Add([At(c, half, b), At(c + 1, b, half), At(c + 1, b + 1, half), At(c, half, b + 1)]);
        }
        if (!even) quads.Add(Enumerable.Range(0, m).Select(c => At(c, half, half)).ToArray());
        while (links.Count < spot.Count) links.Add([]);
        foreach (var q in quads) for (int i = 0; i < q.Length; i++) { int j = (i + 1) % q.Length; links[q[i]].Add(q[j]); links[q[j]].Add(q[i]); }
        // Even the inner points out between the arcs, then set them on the ball the arcs lie on.
        for (int pass = 0; pass < 60; pass++)
            for (int i = total; i < spot.Count; i++) spot[i] = links[i].Aggregate(V.Zero, (sum, j) => sum + spot[j]) / links[i].Count;
        var final = new int[spot.Count];
        for (int i = 0; i < spot.Count; i++) final[i] = i < total ? ring[i] : Inside(s, ring, places, OnBall(ball, spot[i], places));
        return quads.ConvertAll(q => Array.ConvertAll(q, i => final[i]));
    }

    // The ball that best fits a ring. None when some cuts go in and others out, because the surface is then a saddle.
    (V Middle, float Size)? Ball(Spot s, int[] cut, V[] p)
    {
        int bend = 0;
        foreach (int i in cut)
        {
            V one = Normal(s.Corners[s.Before(i)].Face), two = Normal(s.Corners[i].Face);
            float side = V.Dot(V.Cross(two, one), P(s.Ends[i]) - P(s.At)) / V.Distance(P(s.Ends[i]), P(s.At));
            int way = MathF.Abs(side) < .01f ? 0 : MathF.Sign(side);
            if (way * bend < 0) return null;
            if (way != 0) bend = way;
        }
        V centre = p.Aggregate(V.Add) / p.Length; float size = p.Max(v => V.Distance(v, centre));
        if (!(size > 0)) return null;
        // Least squares for |v|^2 = 2 v.c + k, solved by elimination.
        var rows = new double[4, 5];
        foreach (var v in p)
        {
            V q = (v - centre) / size; double[] row = [2 * q.X, 2 * q.Y, 2 * q.Z, 1, q.LengthSquared()];
            for (int i = 0; i < 4; i++) for (int j = 0; j < 5; j++) rows[i, j] += row[i] * row[j];
        }
        for (int i = 0; i < 4; i++)
        {
            int best = i; for (int j = i + 1; j < 4; j++) if (Math.Abs(rows[j, i]) > Math.Abs(rows[best, i])) best = j;
            if (Math.Abs(rows[best, i]) < 1e-7) return null;
            for (int k = 0; k < 5; k++) (rows[i, k], rows[best, k]) = (rows[best, k], rows[i, k]);
            for (int j = 0; j < 4; j++) if (j != i) { double t = rows[j, i] / rows[i, i]; for (int k = i; k < 5; k++) rows[j, k] -= rows[i, k] * t; }
        }
        V middle = centre + new V((float)(rows[0, 4] / rows[0, 0]), (float)(rows[1, 4] / rows[1, 1]), (float)(rows[2, 4] / rows[2, 2])) * size;
        float mean = p.Average(v => V.Distance(v, middle));
        return mean < size * 50 && p.All(v => MathF.Abs(V.Distance(v, middle) - mean) < mean * .2f) ? (middle, mean) : null;
    }
    // Pushes a spot out onto the ball. Near each ring point it keeps that point's own distance, so the patch meets its arcs.
    static V OnBall((V Middle, float Size)? ball, V spot, V[] ring)
    {
        if (ball is not { } b || V.Distance(spot, b.Middle) < b.Size * .1f) return spot;
        float sum = 0, reach = 0;
        foreach (var v in ring) { float w = 1 / MathF.Max(V.DistanceSquared(v, spot), 1e-14f); sum += w; reach += w * V.Distance(v, b.Middle); }
        return b.Middle + V.Normalize(spot - b.Middle) * (reach / sum);
    }

    // Finds the place on the picture for every ring point, for use by the cap.
    void Paint(Spot s, int[] cut, List<int> ring)
    {
        var (face, k) = s.Corners[0];
        bool whole = !s.Open && Enumerable.Range(0, s.Corners.Count).All(c =>
        {
            var (f, i) = s.Corners[c]; var (g, j) = s.Corners[(c + 1) % s.Corners.Count];
            return Close(CornerUv(f, i), CornerUv(face, k)) && Close(CornerUv(f, i - 1), CornerUv(g, j + 1));
        });
        if (whole)
        {
            // The picture runs on all around the point, so each ring point keeps its own place on it.
            for (int c = 0; c < s.Corners.Count; c++)
                foreach (int r in new[] { s.In[c], s.Out[c] }) s.Uv[s.Ring[r].Id] = SiteUv(s, c, r);
            foreach (int i in cut)
            {
                var line = s.Profile[i]; var (f, at) = s.Corners[i];
                Vector2 mid = Vector2.Lerp(CornerUv(f, at), CornerUv(f, at + 1), Math.Clamp(s.Apex[i], 0, 1));
                for (int j = 1; j < segments; j++)
                {
                    float x = 2f * j / segments;
                    s.Uv[line[j]] = x <= 1 ? Vector2.Lerp(s.Uv[line[0]], mid, x) : Vector2.Lerp(mid, s.Uv[line[^1]], x - 1);
                }
            }
            return;
        }
        // Separate pieces of the picture meet here. Use one of them only: the corner cut from the widest face.
        int widest = 0; float most = -1;
        for (int c = 0; c < s.Corners.Count; c++)
        {
            var (fi, i) = s.Corners[c]; var f = mesh.Faces[fi]; V v = P(s.At);
            float area = V.Cross(V.Normalize(P(f[(i + 1) % f.Length]) - v), V.Normalize(P(f[(i + f.Length - 1) % f.Length]) - v)).Length();
            if (area > most) { most = area; widest = c; }
        }
        var (wide, corner) = s.Corners[widest]; Vector2 origin = CornerUv(wide, corner);
        foreach (int id in ring)
        {
            var (a, b) = Along(s, widest, carry[id]);
            s.Uv[id] = origin + (CornerUv(wide, corner + 1) - origin) * a + (CornerUv(wide, corner - 1) - origin) * b;
        }
    }
}
