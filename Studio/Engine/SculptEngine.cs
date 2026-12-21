using System.Text.Json.Serialization;

namespace Studio;

public partial class Prop
{
    static readonly int[,] CubeEdges =
    {
        {0,1},{2,3},{4,5},{6,7},
        {0,2},{1,3},{4,6},{5,7},
        {0,4},{1,5},{2,6},{3,7}
    };
    static readonly (int dx, int dy, int dz)[] CubeOff =
    [
        (0,0,0),(1,0,0),(0,1,0),(1,1,0),
        (0,0,1),(1,0,1),(0,1,1),(1,1,1)
    ];

    // Per-vertex sculpt mask in [0, 1] (0 = fully editable, 1 = locked). Persisted when present.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float[]? Mask { get; set; }

    public float[] EnsureMask()
    {
        if (Mask == null || Mask.Length != Points.Count)
            Mask = new float[Points.Count];
        return Mask;
    }

    public float MaskAt(int i) => Mask != null && i >= 0 && i < Mask.Length ? Mask[i] : 0f;

    public void ClearMask() => Mask = null;

    public void InvertMask()
    {
        var m = EnsureMask();
        for (int i = 0; i < m.Length; i++) m[i] = 1f - Math.Clamp(m[i], 0f, 1f);
    }

    public void BlurMask(int passes = 2)
    {
        if (Mask == null || Mask.Length != Points.Count) return;
        var links = Neighbors();
        for (int pass = 0; pass < passes; pass++)
        {
            var next = new float[Mask.Length];
            for (int i = 0; i < Mask.Length; i++)
            {
                var nbs = links[i];
                if (nbs.Count == 0) { next[i] = Mask[i]; continue; }
                float avg = 0f;
                foreach (int j in nbs) avg += Mask[j];
                avg /= nbs.Count;
                next[i] = Mask[i] * 0.5f + avg * 0.5f;
            }
            Mask = next;
        }
    }

    public void GrowMask(bool shrink = false)
    {
        if (Mask == null || Mask.Length != Points.Count) return;
        var links = Neighbors();
        var next = new float[Mask.Length];
        for (int i = 0; i < Mask.Length; i++)
        {
            float val = Mask[i];
            foreach (int j in links[i])
                val = shrink ? MathF.Min(val, Mask[j]) : MathF.Max(val, Mask[j]);
            next[i] = val;
        }
        Mask = next;
    }

    // Watertight all-quad Surface Nets Voxel Remesher.
    // Rebuilds uniform quad topology across the entire Prop at target voxelSize (metres),
    // automatically preserving X-symmetry pairs and transferring 4-bone Skin weights if rigged.
    public void VoxelRemesh(float voxelSize, int smoothPasses = 2)
    {
        if (Points.Count < 4 || Faces.Count < 2)
            throw new InvalidOperationException("Mesh needs at least 4 vertices to remesh.");

        // 1) Collect triangles from all faces
        var tris = new List<(V a, V b, V c, V min, V max)>(Faces.Count * 2);
        V bbMin = new(float.MaxValue), bbMax = new(float.MinValue);
        for (int i = 0; i < Points.Count; i++) { bbMin = V.Min(bbMin, Points[i]); bbMax = V.Max(bbMax, Points[i]); }
        for (int fi = 0; fi < Faces.Count; fi++)
        {
            var f = Faces[fi];
            if (f.Length < 3) continue;
            for (int k = 1; k + 1 < f.Length; k++)
            {
                V a = Points[f[0]], b = Points[f[k]], c = Points[f[k + 1]];
                if (V.Cross(b - a, c - a).LengthSquared() < 1e-12f) continue;
                V tMin = V.Min(a, V.Min(b, c)), tMax = V.Max(a, V.Max(b, c));
                tris.Add((a, b, c, tMin, tMax));
            }
        }
        if (tris.Count == 0)
            throw new InvalidOperationException("Mesh has no valid triangles to remesh.");

        V span = bbMax - bbMin;
        float maxSpan = MathF.Max(span.X, MathF.Max(span.Y, span.Z));
        float h = Math.Clamp(voxelSize, MathF.Max(0.002f, maxSpan / 96f), MathF.Max(0.004f, maxSpan / 6f));
        V origin = bbMin - new V(h * 2.5f);
        int nx = Math.Clamp((int)MathF.Ceiling((span.X + h * 5f) / h) + 1, 4, 108);
        int ny = Math.Clamp((int)MathF.Ceiling((span.Y + h * 5f) / h) + 1, 4, 108);
        int nz = Math.Clamp((int)MathF.Ceiling((span.Z + h * 5f) / h) + 1, 4, 108);

        // 2) Fast scanline +X ray-parity inside/outside classification for every grid corner (nx * ny * nz)
        //    + bucket triangles into YZ cells for O(1) scanline lookup!
        int totalCorners = nx * ny * nz;
        var inside = new bool[totalCorners];
        var yzBuckets = new List<int>[ny * nz];
        for (int ti = 0; ti < tris.Count; ti++)
        {
            var t = tris[ti];
            int y0 = Math.Clamp((int)MathF.Floor((t.min.Y - origin.Y) / h), 0, ny - 1);
            int y1 = Math.Clamp((int)MathF.Ceiling((t.max.Y - origin.Y) / h), 0, ny - 1);
            int z0 = Math.Clamp((int)MathF.Floor((t.min.Z - origin.Z) / h), 0, nz - 1);
            int z1 = Math.Clamp((int)MathF.Ceiling((t.max.Z - origin.Z) / h), 0, nz - 1);
            for (int iz = z0; iz <= z1; iz++)
                for (int iy = y0; iy <= y1; iy++)
                    (yzBuckets[iz * ny + iy] ??= []).Add(ti);
        }

        // Tiny deterministic jitter off exact vertex/edge hits avoids ray-edge double-counting
        const float epsY = 1.37e-5f, epsZ = 2.91e-5f;
        var hits = new List<float>(16);
        int CornerIdx(int ix, int iy, int iz) => (iz * ny + iy) * nx + ix;

        for (int iz = 0; iz < nz; iz++)
        {
            float rz = origin.Z + iz * h + epsZ;
            for (int iy = 0; iy < ny; iy++)
            {
                var bucket = yzBuckets[iz * ny + iy];
                if (bucket == null || bucket.Count == 0) continue;
                float ry = origin.Y + iy * h + epsY;
                hits.Clear();
                foreach (int ti in bucket)
                {
                    var t = tris[ti];
                    if (ry < t.min.Y || ry > t.max.Y || rz < t.min.Z || rz > t.max.Z) continue;
                    if (RayHitX(ry, rz, t.a, t.b, t.c, out float hx))
                        hits.Add(hx);
                }
                if (hits.Count < 2) continue;
                hits.Sort();
                int hi = 0;
                bool isIn = false;
                int rowBase = (iz * ny + iy) * nx;
                for (int ix = 0; ix < nx; ix++)
                {
                    float rx = origin.X + ix * h;
                    while (hi < hits.Count && hits[hi] < rx) { isIn = !isIn; hi++; }
                    inside[rowBase + ix] = isIn;
                }
            }
        }

        // 3) Build 3D triangle spatial grid for fast exact SDF evaluation strictly on sign-crossing corners!
        float cellS = MathF.Max(h * 2.5f, 0.01f);
        int gnx = Math.Clamp((int)MathF.Ceiling((span.X + h * 6f) / cellS) + 1, 1, 64);
        int gny = Math.Clamp((int)MathF.Ceiling((span.Y + h * 6f) / cellS) + 1, 1, 64);
        int gnz = Math.Clamp((int)MathF.Ceiling((span.Z + h * 6f) / cellS) + 1, 1, 64);
        var triGrid = new List<int>[gnx * gny * gnz];
        for (int ti = 0; ti < tris.Count; ti++)
        {
            var t = tris[ti];
            int x0 = Math.Clamp((int)MathF.Floor((t.min.X - origin.X) / cellS) - 1, 0, gnx - 1);
            int x1 = Math.Clamp((int)MathF.Ceiling((t.max.X - origin.X) / cellS) + 1, 0, gnx - 1);
            int y0 = Math.Clamp((int)MathF.Floor((t.min.Y - origin.Y) / cellS) - 1, 0, gny - 1);
            int y1 = Math.Clamp((int)MathF.Ceiling((t.max.Y - origin.Y) / cellS) + 1, 0, gny - 1);
            int z0 = Math.Clamp((int)MathF.Floor((t.min.Z - origin.Z) / cellS) - 1, 0, gnz - 1);
            int z1 = Math.Clamp((int)MathF.Ceiling((t.max.Z - origin.Z) / cellS) + 1, 0, gnz - 1);
            for (int iz = z0; iz <= z1; iz++)
                for (int iy = y0; iy <= y1; iy++)
                    for (int ix = x0; ix <= x1; ix++)
                        (triGrid[(iz * gny + iy) * gnx + ix] ??= []).Add(ti);
        }

        var sdfCache = new Dictionary<int, float>(4096);
        float EvalSdf(int ix, int iy, int iz)
        {
            int cid = CornerIdx(ix, iy, iz);
            if (sdfCache.TryGetValue(cid, out float cached)) return cached;
            V p = new(origin.X + ix * h, origin.Y + iy * h, origin.Z + iz * h);
            int gx = Math.Clamp((int)MathF.Floor((p.X - origin.X) / cellS), 0, gnx - 1);
            int gy = Math.Clamp((int)MathF.Floor((p.Y - origin.Y) / cellS), 0, gny - 1);
            int gz = Math.Clamp((int)MathF.Floor((p.Z - origin.Z) / cellS), 0, gnz - 1);
            float bestD2 = float.MaxValue;
            var list = triGrid[(gz * gny + gy) * gnx + gx];
            if (list != null)
            {
                foreach (int ti in list)
                {
                    var t = tris[ti];
                    float d2 = PointTriangleDistSq(p, t.a, t.b, t.c);
                    if (d2 < bestD2) bestD2 = d2;
                }
            }
            if (bestD2 == float.MaxValue) bestD2 = h * h;
            float val = MathF.Sqrt(bestD2) * (inside[cid] ? -1f : 1f);
            sdfCache[cid] = val;
            return val;
        }

        // 4) Surface Nets: emit one dual vertex per sign-changing cell
        int CellIdx(int ix, int iy, int iz) => (iz * (ny - 1) + iy) * (nx - 1) + ix;
        var cellVert = new int[(nx - 1) * (ny - 1) * (nz - 1)];
        Array.Fill(cellVert, -1);
        var newPts = new List<V>(4096);

        for (int iz = 0; iz < nz - 1; iz++)
        {
            for (int iy = 0; iy < ny - 1; iy++)
            {
                for (int ix = 0; ix < nx - 1; ix++)
                {
                    int maskBits = 0;
                    for (int c = 0; c < 8; c++)
                    {
                        var o = CubeOff[c];
                        if (inside[CornerIdx(ix + o.dx, iy + o.dy, iz + o.dz)]) maskBits |= 1 << c;
                    }
                    if (maskBits == 0 || maskBits == 255) continue;

                    V sum = V.Zero;
                    int crossCount = 0;
                    for (int e = 0; e < 12; e++)
                    {
                        int c0 = CubeEdges[e, 0], c1 = CubeEdges[e, 1];
                        bool in0 = (maskBits & (1 << c0)) != 0;
                        bool in1 = (maskBits & (1 << c1)) != 0;
                        if (in0 == in1) continue;
                        var o0 = CubeOff[c0]; var o1 = CubeOff[c1];
                        float s0 = EvalSdf(ix + o0.dx, iy + o0.dy, iz + o0.dz);
                        float s1 = EvalSdf(ix + o1.dx, iy + o1.dy, iz + o1.dz);
                        float denom = s0 - s1;
                        float t = MathF.Abs(denom) > 1e-8f ? Math.Clamp(s0 / denom, 0.02f, 0.98f) : 0.5f;
                        V p0 = new(origin.X + (ix + o0.dx) * h, origin.Y + (iy + o0.dy) * h, origin.Z + (iz + o0.dz) * h);
                        V p1 = new(origin.X + (ix + o1.dx) * h, origin.Y + (iy + o1.dy) * h, origin.Z + (iz + o1.dz) * h);
                        sum += V.Lerp(p0, p1, t);
                        crossCount++;
                    }
                    if (crossCount == 0) continue;
                    cellVert[CellIdx(ix, iy, iz)] = newPts.Count;
                    newPts.Add(sum / crossCount);
                }
            }
        }

        if (newPts.Count < 4)
            throw new InvalidOperationException("Voxel remesh produced an empty mesh. Use a smaller voxel size.");

        // 5) Emit outward-facing quads across every interior sign-changing grid edge
        var newFaces = new List<int[]>(newPts.Count);
        void EmitQuad(int a, int b, int c, int d, bool flip)
        {
            if (a < 0 || b < 0 || c < 0 || d < 0) return;
            if (flip) newFaces.Add([a, d, c, b]);
            else newFaces.Add([a, b, c, d]);
        }

        // X-aligned edges (from (ix, iy, iz) to (ix+1, iy, iz))
        for (int iz = 1; iz < nz - 1; iz++)
            for (int iy = 1; iy < ny - 1; iy++)
                for (int ix = 0; ix < nx - 1; ix++)
                {
                    bool in0 = inside[CornerIdx(ix, iy, iz)];
                    bool in1 = inside[CornerIdx(ix + 1, iy, iz)];
                    if (in0 == in1) continue;
                    EmitQuad(
                        cellVert[CellIdx(ix, iy - 1, iz - 1)],
                        cellVert[CellIdx(ix, iy, iz - 1)],
                        cellVert[CellIdx(ix, iy, iz)],
                        cellVert[CellIdx(ix, iy - 1, iz)],
                        flip: !in0);
                }

        // Y-aligned edges
        for (int iz = 1; iz < nz - 1; iz++)
            for (int iy = 0; iy < ny - 1; iy++)
                for (int ix = 1; ix < nx - 1; ix++)
                {
                    bool in0 = inside[CornerIdx(ix, iy, iz)];
                    bool in1 = inside[CornerIdx(ix, iy + 1, iz)];
                    if (in0 == in1) continue;
                    EmitQuad(
                        cellVert[CellIdx(ix - 1, iy, iz - 1)],
                        cellVert[CellIdx(ix - 1, iy, iz)],
                        cellVert[CellIdx(ix, iy, iz)],
                        cellVert[CellIdx(ix, iy, iz - 1)],
                        flip: !in0);
                }

        // Z-aligned edges
        for (int iz = 0; iz < nz - 1; iz++)
            for (int iy = 1; iy < ny - 1; iy++)
                for (int ix = 1; ix < nx - 1; ix++)
                {
                    bool in0 = inside[CornerIdx(ix, iy, iz)];
                    bool in1 = inside[CornerIdx(ix, iy, iz + 1)];
                    if (in0 == in1) continue;
                    EmitQuad(
                        cellVert[CellIdx(ix - 1, iy - 1, iz)],
                        cellVert[CellIdx(ix, iy - 1, iz)],
                        cellVert[CellIdx(ix, iy, iz)],
                        cellVert[CellIdx(ix - 1, iy, iz)],
                        flip: !in0);
                }

        // 6) Gentle volume-preserving Taubin smoothing for clean quad flow
        if (smoothPasses > 0 && newFaces.Count > 0)
        {
            var adj = Enumerable.Range(0, newPts.Count).Select(_ => new HashSet<int>()).ToArray();
            foreach (var f in newFaces)
                for (int k = 0; k < f.Length; k++)
                {
                    int a = f[k], b = f[(k + 1) % f.Length];
                    adj[a].Add(b); adj[b].Add(a);
                }
            void SmoothStep(float factor)
            {
                var next = new V[newPts.Count];
                for (int i = 0; i < newPts.Count; i++)
                {
                    var nbs = adj[i];
                    if (nbs.Count == 0) { next[i] = newPts[i]; continue; }
                    V avg = V.Zero;
                    foreach (int nb in nbs) avg += newPts[nb];
                    avg /= nbs.Count;
                    next[i] = newPts[i] + (avg - newPts[i]) * factor;
                }
                for (int i = 0; i < newPts.Count; i++) newPts[i] = next[i];
            }
            for (int s = 0; s < smoothPasses; s++) { SmoothStep(0.32f); SmoothStep(-0.33f); }
        }

        // 7) Preserve 4-bone Skin weights & ShapeKeys by nearest-neighbor transfer from old points!
        var oldPts = Points;
        var oldSkin = Skin;
        var oldShapeKeys = ShapeKeys;
        Points = newPts;
        Faces = newFaces;
        Smooth = true;
        Partners = null;
        Mask = null;
        FaceAnchors = null;
        Portrait = null;
        ClearPaintTexture();
        Pairs();

        if (oldSkin != null && oldSkin.Weights.Count == oldPts.Count)
            TransferPropSkinWeights(oldPts, oldSkin, Points, oldSkin);

        if (oldShapeKeys != null && oldShapeKeys.Count > 0)
            TransferPropShapeKeys(oldPts, oldShapeKeys, Points);

        SanitizeAfterTopologyChange();
    }

    void TransferPropShapeKeys(IReadOnlyList<V> srcPts, Dictionary<string, V[]> oldKeys, IReadOnlyList<V> dstPts)
    {
        var validKeys = oldKeys.Where(kv => kv.Value != null && kv.Value.Length == srcPts.Count).ToArray();
        if (validKeys.Length == 0) { ShapeKeys = null; ActiveShapeKey = null; return; }

        var next = new Dictionary<string, V[]>(validKeys.Length, StringComparer.Ordinal);
        foreach (var (name, _) in validKeys) next[name] = new V[dstPts.Count];

        for (int i = 0; i < dstPts.Count; i++)
        {
            V p = dstPts[i];
            int b0 = 0, b1 = 0, b2 = 0;
            float d0 = float.MaxValue, d1 = float.MaxValue, d2 = float.MaxValue;
            for (int j = 0; j < srcPts.Count; j++)
            {
                float d2s = V.DistanceSquared(p, srcPts[j]);
                if (d2s < d0) { d2 = d1; b2 = b1; d1 = d0; b1 = b0; d0 = d2s; b0 = j; }
                else if (d2s < d1) { d2 = d1; b2 = b1; d1 = d2s; b1 = j; }
                else if (d2s < d2) { d2 = d2s; b2 = j; }
            }
            float w0 = 1f / (MathF.Sqrt(d0) + 1e-4f);
            float w1 = srcPts.Count > 1 ? 1f / (MathF.Sqrt(d1) + 1e-4f) : 0f;
            float w2 = srcPts.Count > 2 ? 1f / (MathF.Sqrt(d2) + 1e-4f) : 0f;
            float invSum = 1f / (w0 + w1 + w2);
            foreach (var (name, srcArr) in validKeys)
            {
                V d = srcArr[b0] * w0;
                if (w1 > 0f) d += srcArr[b1] * w1;
                if (w2 > 0f) d += srcArr[b2] * w2;
                next[name][i] = d * invSum;
            }
        }
        ShapeKeys = next;
    }

    // T-junction-free local subdivision on a subset of faces (e.g. unmasked region or selected faces).
    // Splits flagged faces 1-to-4 and adds crack-free transition triangles/quads on boundary neighbors.
    public int SubdivideFaces(IEnumerable<int> targetFaceIndices)
    {
        var flagged = new bool[Faces.Count];
        int count = 0;
        foreach (int fi in targetFaceIndices)
            if (fi >= 0 && fi < Faces.Count && !flagged[fi]) { flagged[fi] = true; count++; }
        if (count == 0) return 0;

        long projectedCorners = Faces.Sum(f => (long)f.Length) + count * 12L;
        if (projectedCorners > 360_000)
            throw new InvalidOperationException("Local subdivision would exceed the 360,000-corner mesh limit.");

        static (int, int) EdgeKey(int a, int b) => a < b ? (a, b) : (b, a);
        var splitEdges = new HashSet<(int, int)>();
        for (int fi = 0; fi < Faces.Count; fi++)
        {
            if (!flagged[fi]) continue;
            var f = Faces[fi];
            for (int k = 0; k < f.Length; k++)
                splitEdges.Add(EdgeKey(f[k], f[(k + 1) % f.Length]));
        }

        var verts = new List<V>(Points);
        var mask = Mask != null && Mask.Length == Points.Count ? new List<float>(Mask) : null;
        var weights = Skin != null && Skin.Weights.Count == Points.Count ? new List<Influence>(Skin.Weights) : null;
        var skLists = ShapeKeys != null && ShapeKeys.Count > 0
            ? ShapeKeys.Where(kv => kv.Value != null && kv.Value.Length == Points.Count)
                .ToDictionary(kv => kv.Key, kv => new List<V>(kv.Value), StringComparer.Ordinal)
            : null;
        bool carryUvs = FaceUvs != null && FaceUvs.Count == Faces.Count;
        var newFaceUvs = carryUvs ? new List<Vector2[]>(Faces.Count + count * 3) : null;
        var edgeMid = new Dictionary<(int, int), int>();

        int AddInterpolated(IReadOnlyList<int> ids)
        {
            int idx = verts.Count;
            V p = V.Zero;
            float m = 0f;
            float inv = 1f / ids.Count;
            Dictionary<int, float>? mix = weights != null ? [] : null;
            foreach (int id in ids)
            {
                p += verts[id] * inv;
                if (mask != null) m += mask[id] * inv;
                if (mix != null)
                    foreach (var (j, w) in weights![id].ToMix())
                        mix[j] = mix.GetValueOrDefault(j) + w * inv;
            }
            verts.Add(p);
            mask?.Add(m);
            weights?.Add(Influence.From(mix!));
            if (skLists != null)
            {
                foreach (var list in skLists.Values)
                {
                    V d = V.Zero;
                    foreach (int id in ids) d += list[id] * inv;
                    list.Add(d);
                }
            }
            return idx;
        }

        int GetMid(int a, int b)
        {
            var key = EdgeKey(a, b);
            if (edgeMid.TryGetValue(key, out int m)) return m;
            m = AddInterpolated([a, b]);
            edgeMid[key] = m;
            return m;
        }

        var newFaces = new List<int[]>(Faces.Count + count * 3);
        for (int fi = 0; fi < Faces.Count; fi++)
        {
            var f = Faces[fi];
            int n = f.Length;
            var fuv = carryUvs ? FaceUvs![fi] : null;
            if (flagged[fi])
            {
                int center = AddInterpolated(f);
                var mids = new int[n];
                for (int k = 0; k < n; k++) mids[k] = GetMid(f[k], f[(k + 1) % n]);
                Vector2 uvCenter = default;
                Vector2[]? uvMids = null;
                if (fuv != null && fuv.Length == n)
                {
                    foreach (var u in fuv) uvCenter += u;
                    uvCenter /= n;
                    uvMids = new Vector2[n];
                    for (int k = 0; k < n; k++) uvMids[k] = (fuv[k] + fuv[(k + 1) % n]) * 0.5f;
                }
                for (int k = 0; k < n; k++)
                {
                    newFaces.Add([f[k], mids[k], center, mids[(k + n - 1) % n]]);
                    if (newFaceUvs != null && uvMids != null)
                        newFaceUvs.Add([fuv![k], uvMids[k], uvCenter, uvMids[(k + n - 1) % n]]);
                }
            }
            else
            {
                // Check if any boundary edge was split by an adjacent flagged face -> insert T-junction-free fan!
                var ring = new List<int>(n * 2);
                var uvRing = fuv != null && fuv.Length == n ? new List<Vector2>(n * 2) : null;
                bool anySplit = false;
                for (int k = 0; k < n; k++)
                {
                    int a = f[k], b = f[(k + 1) % n];
                    ring.Add(a);
                    uvRing?.Add(fuv![k]);
                    if (splitEdges.Contains(EdgeKey(a, b)))
                    {
                        ring.Add(GetMid(a, b));
                        uvRing?.Add((fuv![k] + fuv[(k + 1) % n]) * 0.5f);
                        anySplit = true;
                    }
                }
                if (!anySplit)
                {
                    newFaces.Add(f);
                    if (newFaceUvs != null && fuv != null) newFaceUvs.Add(fuv);
                }
                else
                {
                    // Fan from face center to keep every transition face convex and crack-free!
                    int center = AddInterpolated(f);
                    Vector2 uvCenter = default;
                    if (fuv != null && fuv.Length == n)
                    {
                        foreach (var u in fuv) uvCenter += u;
                        uvCenter /= n;
                    }
                    for (int k = 0; k < ring.Count; k++)
                    {
                        newFaces.Add([ring[k], ring[(k + 1) % ring.Count], center]);
                        if (newFaceUvs != null && uvRing != null)
                            newFaceUvs.Add([uvRing[k], uvRing[(k + 1) % uvRing.Count], uvCenter]);
                    }
                }
            }
        }

        Points = verts;
        Faces = newFaces;
        Mask = mask?.ToArray();
        if (Skin != null && weights != null) Skin.Weights = weights;
        if (skLists != null)
            ShapeKeys = skLists.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray(), StringComparer.Ordinal);
        if (newFaceUvs != null) FaceUvs = newFaceUvs;
        Partners = null;
        FaceAnchors = null;
        Portrait = null;
        Pairs();
        SanitizeAfterTopologyChange();
        return count;
    }

    public int SubdivideUnmasked()
    {
        if (Mask == null || Mask.Length != Points.Count)
            return SubdivideFaces(Enumerable.Range(0, Faces.Count));
        var unmasked = new List<int>();
        for (int fi = 0; fi < Faces.Count; fi++)
        {
            var f = Faces[fi];
            float sum = 0f;
            foreach (int v in f) sum += MaskAt(v);
            if (sum / f.Length < 0.5f) unmasked.Add(fi);
        }
        return SubdivideFaces(unmasked);
    }

    internal static void TransferPropSkinWeights(IReadOnlyList<V> srcPts, Skin srcSkin, IReadOnlyList<V> dstPts, Skin dstSkin)
    {
        var newWeights = new List<Influence>(dstPts.Count);
        for (int i = 0; i < dstPts.Count; i++)
        {
            V p = dstPts[i];
            int b0 = 0, b1 = 0, b2 = 0;
            float d0 = float.MaxValue, d1 = float.MaxValue, d2 = float.MaxValue;
            for (int j = 0; j < srcPts.Count; j++)
            {
                float d2s = V.DistanceSquared(p, srcPts[j]);
                if (d2s < d0) { d2 = d1; b2 = b1; d1 = d0; b1 = b0; d0 = d2s; b0 = j; }
                else if (d2s < d1) { d2 = d1; b2 = b1; d1 = d2s; b1 = j; }
                else if (d2s < d2) { d2 = d2s; b2 = j; }
            }
            var mix = new Dictionary<int, float>(8);
            void Accum(int idx, float distSq)
            {
                float w = 1f / (MathF.Sqrt(distSq) + 1e-4f);
                foreach (var (joint, share) in srcSkin.Weights[idx].ToMix())
                    mix[joint] = mix.GetValueOrDefault(joint) + share * w;
            }
            Accum(b0, d0);
            if (srcPts.Count > 1) Accum(b1, d1);
            if (srcPts.Count > 2) Accum(b2, d2);
            newWeights.Add(Influence.From(mix));
        }
        dstSkin.Weights = newWeights;
    }

    static bool RayHitX(float ry, float rz, V a, V b, V c, out float hitX)
    {
        hitX = 0f;
        float e1y = b.Y - a.Y, e1z = b.Z - a.Z;
        float e2y = c.Y - a.Y, e2z = c.Z - a.Z;
        float det = e1y * e2z - e1z * e2y;
        if (MathF.Abs(det) < 1e-12f) return false;
        float inv = 1f / det;
        float ty = ry - a.Y, tz = rz - a.Z;
        float u = (ty * e2z - tz * e2y) * inv;
        if (u < 0f || u > 1f) return false;
        float v = (e1y * tz - e1z * ty) * inv;
        if (v < 0f || u + v > 1f) return false;
        hitX = a.X + u * (b.X - a.X) + v * (c.X - a.X);
        return true;
    }

    internal static float PointTriangleDistSq(V p, V a, V b, V c)
    {
        V ab = b - a, ac = c - a, ap = p - a;
        float d1 = V.Dot(ab, ap), d2 = V.Dot(ac, ap);
        if (d1 <= 0f && d2 <= 0f) return V.DistanceSquared(p, a);

        V bp = p - b;
        float d3 = V.Dot(ab, bp), d4 = V.Dot(ac, bp);
        if (d3 >= 0f && d4 <= d3) return V.DistanceSquared(p, b);

        float vc = d1 * d4 - d3 * d2;
        if (vc <= 0f && d1 >= 0f && d3 <= 0f)
        {
            float v = d1 / (d1 - d3);
            return V.DistanceSquared(p, a + ab * v);
        }

        V cp = p - c;
        float d5 = V.Dot(ab, cp), d6 = V.Dot(ac, cp);
        if (d6 >= 0f && d5 <= d6) return V.DistanceSquared(p, c);

        float vb = d5 * d2 - d1 * d6;
        if (vb <= 0f && d2 >= 0f && d6 <= 0f)
        {
            float w = d2 / (d2 - d6);
            return V.DistanceSquared(p, a + ac * w);
        }

        float va = d3 * d6 - d5 * d4;
        if (va <= 0f && (d4 - d3) >= 0f && (d5 - d6) >= 0f)
        {
            float w = (d4 - d3) / ((d4 - d3) + (d5 - d6));
            return V.DistanceSquared(p, b + (c - b) * w);
        }

        float denom = 1f / (va + vb + vc);
        float vn = vb * denom, wn = vc * denom;
        V closest = a + ab * vn + ac * wn;
        return V.DistanceSquared(p, closest);
    }
}

public static class SculptEngine
{
    public static readonly string[] Brushes = ["Clay", "Inflate", "Carve", "Crease", "Grab", "Smooth", "Pinch", "Flatten", "Mask"];

    // Headless / scriptable sculpt dab usable from both Editor and CLI/tests.
    public static int ApplyDab(
        Prop p, V centerLocal, V strokeDirLocal, string brush,
        float radius, float strength, bool symmetry = true, bool inverted = false)
    {
        if (p.Points.Count == 0 || radius <= 1e-6f) return 0;
        var links = p.Neighbors();
        var normals = p.Normals(p.Points);
        var partners = symmetry ? p.Pairs() : null;
        float sign = inverted ? -1f : 1f;
        bool isMask = brush.Equals("Mask", StringComparison.OrdinalIgnoreCase);

        if (isMask)
        {
            var mask = p.EnsureMask();
            int touched = 0;
            for (int i = 0; i < p.Points.Count; i++)
            {
                float t = V.Distance(p.Points[i], centerLocal) / radius;
                if (t >= 1f) continue;
                float w = (1f - t * t) * (1f - t * t) * strength;
                mask[i] = Math.Clamp(mask[i] + w * sign, 0f, 1f);
                touched++;
                if (partners != null && partners[i] >= 0 && partners[i] != i)
                    mask[partners[i]] = mask[i];
            }
            return touched;
        }

        V plane = V.Zero;
        float wPlane = 0f;
        for (int i = 0; i < p.Points.Count; i++)
        {
            float t = V.Distance(p.Points[i], centerLocal) / radius;
            if (t >= 1f) continue;
            float w = 1f - t;
            plane += normals[i] * w;
            wPlane += w;
        }
        plane = plane.LengthSquared() > 1e-8f ? V.Normalize(plane) : V.UnitZ;

        var changes = new Dictionary<int, (V delta, float weight)>();
        for (int i = 0; i < p.Points.Count; i++)
        {
            float maskGuard = 1f - p.MaskAt(i);
            if (maskGuard <= 1e-4f) continue;
            V offset = p.Points[i] - centerLocal;
            float t = offset.Length() / radius;
            if (t >= 1f) continue;
            float weight = (1f - t * t) * (1f - t * t);
            float amount = strength * weight * maskGuard;
            V delta = ComputeBrushDelta(brush, p.Points, normals, links, i, offset, plane, strokeDirLocal, radius, amount, sign);
            changes[i] = (delta, weight);
        }

        if (partners != null)
        {
            foreach (var (i, ch) in changes.ToArray())
            {
                int m = partners[i];
                if (m < 0) continue;
                if (m == i) { changes[i] = (ch.delta with { X = 0f }, ch.weight); continue; }
                if (!changes.TryGetValue(m, out var other) || ch.weight > other.weight || (ch.weight == other.weight && p.Points[i].X > 0f))
                    changes[m] = (new V(-ch.delta.X, ch.delta.Y, ch.delta.Z), ch.weight);
            }
        }

        foreach (var (i, ch) in changes)
            p.ApplyVertexDelta(i, ch.delta);
        if (changes.Count > 0) p.Smooth = true;
        return changes.Count;
    }

    public static V ComputeBrushDelta(
        string brush, IReadOnlyList<V> world, IReadOnlyList<V> normals, List<int>[] links,
        int i, V offset, V plane, V motion, float radius, float amount, float sign)
    {
        return brush switch
        {
            "Grab" => motion * MathF.Min(1f, amount * 2.5f),
            "Smooth" => links[i].Count > 0
                ? (links[i].Aggregate(V.Zero, (v, j) => v + world[j]) / links[i].Count - world[i]) * amount
                : V.Zero,
            "Flatten" => -plane * V.Dot(offset, plane) * amount,
            "Pinch" => (plane * V.Dot(offset, plane) - offset) * (0.28f * amount * sign),
            "Inflate" => normals[i] * (radius * 0.14f * amount * sign),
            "Crease" =>
                (plane * V.Dot(offset, plane) - offset) * (0.34f * amount)
                - normals[i] * (radius * 0.12f * amount * sign),
            "Carve" => -normals[i] * (radius * 0.11f * amount * sign),
            _ => plane * (radius * 0.11f * amount * sign) // Clay builds smoothly along brush plane
        };
    }
}
