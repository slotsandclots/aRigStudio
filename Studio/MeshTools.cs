namespace Studio;

public partial class Prop
{
    public bool Smooth { get; set; }
    public int[]? Partners { get; set; }
    public int[] Pairs()
    {
        if (Partners?.Length == Points.Count) return Partners;
        // Establish point identities before any asymmetric edits and save them with the mesh.
        float epsilon = Math.Max(1e-7f, (Points.Aggregate(V.Max) - Points.Aggregate(V.Min)).Length() * 1e-5f);
        (int, int, int) Cell(V v) => ((int)MathF.Round(v.X / epsilon), (int)MathF.Round(v.Y / epsilon), (int)MathF.Round(v.Z / epsilon));
        var map = new Dictionary<(int, int, int), int>();
        for (int i = 0; i < Points.Count; i++) map[Cell(Points[i])] = i;
        Partners = new int[Points.Count]; Array.Fill(Partners, -1);
        for (int i = 0; i < Points.Count; i++)
        {
            V p = Points[i]; var (x, y, z) = Cell(new V(-p.X, p.Y, p.Z));
            if (Partners[i] >= 0) continue;
            float best = epsilon * epsilon; int match = -1;
            for (int a = -1; a <= 1; a++) for (int b = -1; b <= 1; b++) for (int c = -1; c <= 1; c++)
            {
                if (!map.TryGetValue((x + a, y + b, z + c), out int j) || Partners[j] >= 0) continue;
                float d = V.DistanceSquared(Points[j], new V(-p.X, p.Y, p.Z));
                if (d < best) { match = j; best = d; }
            }
            if (match >= 0) { Partners[i] = match; Partners[match] = i; }
        }
        return Partners;
    }
    public Figure? Blueprint { get; set; }
    public V[] Normals(IReadOnlyList<V> points)
    {
        var result = new V[points.Count];
        foreach (var face in Faces)
        {
            V n = default, origin = points[face[0]];
            for (int j = 2; j < face.Length; j++)
                n += V.Cross(points[face[j - 1]] - origin, points[face[j]] - origin);
            foreach (int i in face) result[i] += n;
        }
        for (int i = 0; i < result.Length; i++) result[i] = result[i].LengthSquared() > 1e-18f ? V.Normalize(result[i]) : V.UnitY;
        return result;
    }

    public List<int>[] Neighbors()
    {
        var rows = Enumerable.Range(0, Points.Count).Select(_ => new List<int>(6)).ToArray();
        foreach (var face in Faces) for (int j = 0; j < face.Length; j++)
        {
            int a = face[j], b = face[(j + 1) % face.Length];
            if (!rows[a].Contains(b)) rows[a].Add(b);
            if (!rows[b].Contains(a)) rows[b].Add(a);
        }
        return rows;
    }

    // Catmull-Clark with shared edge points, separate boundary rule, and the same
    // interpolation for joint weights as for the positions.
    public void Subdivide()
    {
        bool hasUvs = FaceUvs != null && FaceUvs.Count == Faces.Count;
        var prepared = new List<int[]>();
        var preparedUvs = hasUvs ? new List<Vector2[]>() : null;
        for (int i = 0; i < Faces.Count; i++)
        {
            var f = Faces[i]; var n = Normal(i);
            bool convex = true;
            for (int j = 0; j < f.Length; j++)
            {
                var a = Points[f[j]]; var b = Points[f[(j + 1) % f.Length]]; var c = Points[f[(j + 2) % f.Length]];
                if (V.Dot(n, V.Cross(b - a, c - b)) < 0) { convex = false; break; }
            }
            if (convex)
            {
                prepared.Add(f);
                if (hasUvs) preparedUvs!.Add(FaceUvs![i]);
            }
            else
            {
                var fuv = hasUvs && FaceUvs![i].Length == f.Length ? FaceUvs[i] : null;
                foreach (var (a, b, c) in Polygon.Triangles(this, i))
                {
                    prepared.Add([f[a], f[b], f[c]]);
                    if (hasUvs)
                        preparedUvs!.Add(fuv != null ? [fuv[a], fuv[b], fuv[c]] : [Vector2.Zero, Vector2.UnitX, Vector2.UnitY]);
                }
            }
        }
        var original = Faces;
        var originalUvs = FaceUvs;
        Faces = prepared;
        if (hasUvs) FaceUvs = preparedUvs;
        try { Refine(); } catch { Faces = original; FaceUvs = originalUvs; throw; }
    }
    void Refine()
    {
        if (Faces.Sum(f => (long)f.Length) > 360000) throw new InvalidOperationException("This mesh is already dense. Use local subdivision or Voxel Remesh.");
        var verts = new List<V>(Points);
        var anchors = FaceAnchors == null ? null : new List<V>(FaceAnchors);
        // Interpolate the neutral sculpt, then evaluate the current face shape
        // on the refined anchors. This keeps Reset exact for nonlinear controls.
        var offsets = Portrait == null ? null : FaceAnchors!.Select(v => FaceOffset(Portrait, v)).ToArray();
        var weights = Skin == null ? null : new List<Influence>(Skin.Weights);
        var mask = Mask != null && Mask.Length == Points.Count ? new List<float>(Mask) : null;
        var skSrc = ShapeKeys != null && ShapeKeys.Count > 0
            ? ShapeKeys.Where(kv => kv.Value != null && kv.Value.Length == Points.Count).ToArray()
            : null;
        var skDst = skSrc?.ToDictionary(kv => kv.Key, kv => new List<V>(kv.Value), StringComparer.Ordinal);
        bool carryUvs = FaceUvs != null && FaceUvs.Count == Faces.Count;
        var newFaceUvs = carryUvs ? new List<Vector2[]>(Faces.Count * 4) : null;
        var faces = new List<int[]>();
        var around = Enumerable.Range(0, Points.Count).Select(_ => new List<int>()).ToArray();
        var adjacent = Neighbors();
        var edges = new Dictionary<(int, int), List<int>>();
        (int, int) Pair(int i, int j) => i < j ? (i, j) : (j, i);
        void Blend(int to, List<(int id, float w)> terms)
        {
            var influences = Skin == null ? null : new Dictionary<int, float>();
            V v = default, anchor = default;
            float mVal = 0f;
            foreach (var (id, w) in terms)
            {
                v += (Points[id] - (offsets?[id] ?? default)) * w;
                if (anchors != null) anchor += FaceAnchors![id] * w;
                if (mask != null) mVal += Mask![id] * w;
                if (influences == null) continue;
                var item = Skin!.Weights[id];
                if (item.TwoJoints)
                {
                    influences[item.A] = influences.GetValueOrDefault(item.A) + w * (1 - item.Blend);
                    influences[item.B] = influences.GetValueOrDefault(item.B) + w * item.Blend;
                }
                else foreach (var (joint, share) in item.ToMix()) influences[joint] = influences.GetValueOrDefault(joint) + w * share;
            }
            if (Portrait != null) v += FaceOffset(Portrait, anchor);
            if (to == verts.Count) verts.Add(v); else verts[to] = v;
            if (anchors != null)
            {
                if (to == anchors.Count) anchors.Add(anchor); else anchors[to] = anchor;
            }
            if (mask != null)
            {
                if (to == mask.Count) mask.Add(mVal); else mask[to] = mVal;
            }
            if (skSrc != null && skDst != null)
            {
                foreach (var (name, srcArr) in skSrc)
                {
                    V d = V.Zero;
                    foreach (var (id, w) in terms) d += srcArr[id] * w;
                    var list = skDst[name];
                    if (to == list.Count) list.Add(d); else list[to] = d;
                }
            }
            if (influences == null) return;
            // A new point between differently weighted neighbours keeps up to four of their joints.
            var value = Influence.From(influences);
            if (to == weights!.Count) weights.Add(value); else weights[to] = value;
        }
        for (int fi = 0; fi < Faces.Count; fi++)
        {
            var f = Faces[fi];
            Blend(verts.Count, f.Select(i => (i, 1f / f.Length)).ToList());
            for (int j = 0; j < f.Length; j++)
            {
                int i = f[j]; around[i].Add(fi);
                var pair = Pair(i, f[(j + 1) % f.Length]);
                if (!edges.TryGetValue(pair, out var fs)) edges[pair] = fs = [];
                fs.Add(fi);
            }
        }
        var mids = new Dictionary<(int, int), int>();
        foreach (var (pair, fs) in edges)
        {
            var (a, b) = pair;
            if (fs.Count > 2 || a == b) throw new InvalidOperationException("Fix overlapping edges before subdivision.");
            float w = fs.Count == 2 ? .25f : .5f;
            List<(int, float)> terms = [(a, w), (b, w)];
            if (fs.Count == 2) foreach (int fi in fs) foreach (int j in Faces[fi]) terms.Add((j, .25f / Faces[fi].Length));
            mids[pair] = verts.Count; Blend(verts.Count, terms);
        }
        for (int i = 0; i < Points.Count; i++)
        {
            var ns = adjacent[i]; int n = ns.Count;
            var boundary = ns.Where(j => edges[Pair(i, j)].Count == 1).ToArray();
            if (boundary.Length == 2) Blend(i, [(i, .75f), (boundary[0], .125f), (boundary[1], .125f)]);
            else if (boundary.Length == 0 && n >= 3 && around[i].Count == n)
            {
                List<(int, float)> terms = [(i, (n - 2f) / n)];
                foreach (int j in ns) terms.Add((j, 1f / (n * n)));
                foreach (int fi in around[i]) foreach (int j in Faces[fi]) terms.Add((j, 1f / (n * n * Faces[fi].Length)));
                Blend(i, terms);
            }
        }
        for (int fi = 0; fi < Faces.Count; fi++)
        {
            var f = Faces[fi];
            var fuv = carryUvs && FaceUvs![fi].Length == f.Length ? FaceUvs[fi] : null;
            Vector2 uvCenter = default;
            Vector2[]? uvMids = null;
            if (fuv != null)
            {
                foreach (var u in fuv) uvCenter += u;
                uvCenter /= fuv.Length;
                uvMids = new Vector2[fuv.Length];
                for (int k = 0; k < fuv.Length; k++) uvMids[k] = (fuv[k] + fuv[(k + 1) % fuv.Length]) * 0.5f;
            }
            for (int k = 0; k < f.Length; k++)
            {
                faces.Add([f[k], mids[Pair(f[k], f[(k + 1) % f.Length])], Points.Count + fi, mids[Pair(f[k], f[(k + f.Length - 1) % f.Length])]]);
                if (newFaceUvs != null && uvMids != null)
                    newFaceUvs.Add([fuv![k], uvMids[k], uvCenter, uvMids[(k + f.Length - 1) % f.Length]]);
            }
        }
        var old = Pairs();
        var paired = new int[verts.Count]; Array.Fill(paired, -1); old.CopyTo(paired, 0);
        for (int fi = 0; fi < Faces.Count; fi++)
        {
            var other = Faces[fi].Select(j => old[j]).ToArray();
            if (other.Contains(-1)) continue;
            int mirror = around[other[0]].FindIndex(k => Faces[k].Length == other.Length && other.All(j => Faces[k].Contains(j)));
            if (mirror >= 0) paired[Points.Count + fi] = Points.Count + around[other[0]][mirror];
        }
        foreach (var ((a, b), mid) in mids)
            paired[mid] = mids.GetValueOrDefault(Pair(old[a], old[b]), -1);
        Points = verts; Faces = faces; Smooth = true; Partners = paired;
        FaceAnchors = anchors;
        if (mask != null) Mask = mask.ToArray();
        if (skDst != null) ShapeKeys = skDst.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray(), StringComparer.Ordinal);
        if (newFaceUvs != null) FaceUvs = newFaceUvs;
        if (Skin != null) Skin.Weights = weights!;
        SanitizeAfterTopologyChange();
    }
}
