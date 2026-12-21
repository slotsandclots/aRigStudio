namespace Studio;

public partial class Prop
{
    static (int, int) UnorderedEdge(int a, int b) => a < b ? (a, b) : (b, a);

    // Builds an undirected edge -> adjacent face indices lookup across the whole Prop.
    Dictionary<(int, int), List<int>> BuildEdgeFaceMap()
    {
        var map = new Dictionary<(int, int), List<int>>(Faces.Count * 2);
        for (int fi = 0; fi < Faces.Count; fi++)
        {
            var f = Faces[fi];
            for (int k = 0; k < f.Length; k++)
            {
                var key = UnorderedEdge(f[k], f[(k + 1) % f.Length]);
                if (!map.TryGetValue(key, out var list)) map[key] = list = [];
                list.Add(fi);
            }
        }
        return map;
    }

    // Walks a quad face-loop (ring of quads crossing opposite edges) starting from (faceIndex, edgeLocalIdx).
    public HashSet<int> SelectFaceLoop(int faceIndex, int edgeLocalIdx = 0)
    {
        var result = new HashSet<int>();
        if (faceIndex < 0 || faceIndex >= Faces.Count) return result;
        result.Add(faceIndex);
        var startFace = Faces[faceIndex];
        if (startFace.Length != 4) return result;

        var edgeMap = BuildEdgeFaceMap();
        edgeLocalIdx = ((edgeLocalIdx % 4) + 4) % 4;

        void Walk(int fi, int eIdx)
        {
            int curF = fi, curE = eIdx;
            for (int guard = 0; guard < Faces.Count; guard++)
            {
                var f = Faces[curF];
                int a = f[curE], b = f[(curE + 1) % 4];
                if (!edgeMap.TryGetValue(UnorderedEdge(a, b), out var adj) || adj.Count != 2) break;
                int nextF = adj[0] == curF ? adj[1] : adj[0];
                if (Faces[nextF].Length != 4) break;
                if (!result.Add(nextF)) break;

                // Find the shared edge inside nextF, then step to its opposite edge ((sharedIdx + 2) % 4)
                var nf = Faces[nextF];
                int sharedIdx = -1;
                for (int k = 0; k < 4; k++)
                    if (UnorderedEdge(nf[k], nf[(k + 1) % 4]) == UnorderedEdge(a, b)) { sharedIdx = k; break; }
                if (sharedIdx < 0) break;
                curF = nextF;
                curE = (sharedIdx + 2) % 4;
            }
        }

        Walk(faceIndex, edgeLocalIdx);
        Walk(faceIndex, (edgeLocalIdx + 2) % 4);
        return result;
    }

    // Expands a face selection by 1 topological ring (all faces sharing a vertex with any selected face).
    public HashSet<int> GrowFaceSelection(IEnumerable<int> selected)
    {
        var sel = new HashSet<int>(selected.Where(i => i >= 0 && i < Faces.Count));
        var touchedVerts = new HashSet<int>();
        foreach (int fi in sel)
            foreach (int v in Faces[fi]) touchedVerts.Add(v);
        for (int fi = 0; fi < Faces.Count; fi++)
            if (Faces[fi].Any(touchedVerts.Contains)) sel.Add(fi);
        return sel;
    }

    // Multi-face region extrude & inset: extrudes a whole selection of faces cleanly as one unified block
    // (preserving shared interior edges while generating clean perimeter side walls and skin weights!).
    public List<int> ExtrudeFaces(IEnumerable<int> selectedIndices, float distance, float inset = 0f)
    {
        var sel = new HashSet<int>(selectedIndices.Where(i => i >= 0 && i < Faces.Count));
        if (sel.Count == 0) return [];
        if (sel.Count == 1)
        {
            int single = sel.First();
            Extrude(single, distance, inset);
            return [single];
        }

        // Compute average outward normal & centroid of the selected face region
        V avgNormal = V.Zero, centroid = V.Zero;
        var regionVerts = new HashSet<int>();
        foreach (int fi in sel)
        {
            avgNormal += Normal(fi);
            foreach (int v in Faces[fi]) regionVerts.Add(v);
        }
        avgNormal = avgNormal.LengthSquared() > 1e-10f ? V.Normalize(avgNormal) : V.UnitY;
        foreach (int v in regionVerts) centroid += Points[v];
        centroid /= Math.Max(1, regionVerts.Count);

        // Find directed perimeter boundary edges (edges belonging to exactly ONE selected face)
        var edgeCounts = new Dictionary<(int, int), int>();
        var boundaryDirected = new List<(int a, int b, Vector2 uvA, Vector2 uvB, Vector2 capUvA, Vector2 capUvB)>();
        bool carryUvs = FaceUvs != null && FaceUvs.Count == Faces.Count;
        foreach (int fi in sel)
        {
            var f = Faces[fi];
            for (int k = 0; k < f.Length; k++)
            {
                var key = UnorderedEdge(f[k], f[(k + 1) % f.Length]);
                edgeCounts[key] = edgeCounts.GetValueOrDefault(key) + 1;
            }
        }
        foreach (int fi in sel)
        {
            var f = Faces[fi];
            var fuv = carryUvs && FaceUvs![fi].Length == f.Length ? FaceUvs[fi] : null;
            Vector2 uvCent = default;
            Vector2[]? newFuv = null;
            if (fuv != null)
            {
                foreach (var u in fuv) uvCent += u;
                uvCent /= fuv.Length;
                newFuv = new Vector2[fuv.Length];
                for (int k = 0; k < fuv.Length; k++)
                    newFuv[k] = inset != 0f ? Vector2.Lerp(fuv[k], uvCent, Math.Clamp(inset, -0.5f, 0.9f)) : fuv[k];
            }
            for (int k = 0; k < f.Length; k++)
            {
                int a = f[k], b = f[(k + 1) % f.Length];
                if (edgeCounts[UnorderedEdge(a, b)] == 1)
                {
                    int nk = (k + 1) % f.Length;
                    boundaryDirected.Add((a, b,
                        fuv != null ? fuv[k] : default,
                        fuv != null ? fuv[nk] : default,
                        newFuv != null ? newFuv[k] : default,
                        newFuv != null ? newFuv[nk] : default));
                }
            }
            if (newFuv != null) FaceUvs![fi] = newFuv;
        }

        // Duplicate all vertices in the selected region (offset along avgNormal and optionally inset toward centroid)
        var vMap = new Dictionary<int, int>(regionVerts.Count);
        var maskList = Mask != null && Mask.Length == Points.Count ? new List<float>(Mask) : null;
        var skLists = ShapeKeys != null && ShapeKeys.Count > 0
            ? ShapeKeys.Where(kv => kv.Value != null && kv.Value.Length == Points.Count)
                .ToDictionary(kv => kv.Key, kv => new List<V>(kv.Value), StringComparer.Ordinal)
            : null;
        foreach (int v in regionVerts)
        {
            int dst = Points.Count;
            vMap[v] = dst;
            V p = Points[v];
            if (inset != 0f) p = V.Lerp(p, centroid, Math.Clamp(inset, -0.5f, 0.9f));
            Points.Add(p + avgNormal * distance);
            maskList?.Add(maskList[v]);
            if (Skin != null) Skin.Weights.Add(Skin.Weights[v]);
            if (skLists != null)
                foreach (var list in skLists.Values) list.Add(list[v]);
        }

        // Remap selected faces onto the duplicated vertices
        foreach (int fi in sel)
        {
            var f = Faces[fi];
            for (int k = 0; k < f.Length; k++) f[k] = vMap[f[k]];
        }

        // Stitch clean perimeter side quads connecting old boundary edges to extruded boundary edges
        foreach (var (a, b, uvA, uvB, capUvA, capUvB) in boundaryDirected)
        {
            Faces.Add([a, b, vMap[b], vMap[a]]);
            if (carryUvs) FaceUvs!.Add([uvA, uvB, capUvB, capUvA]);
        }

        Mask = maskList?.ToArray();
        if (skLists != null)
            ShapeKeys = skLists.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray(), StringComparer.Ordinal);
        InvalidateTopologyMeta();
        SanitizeAfterTopologyChange();
        return sel.ToList();
    }

    // Quad Loop Cut (Ctrl+R): walks the quad ring from (faceIndex, edgeLocalIdx), splits every crossed edge
    // at `slide` in (0.05..0.95), and splits every crossed quad into two clean quads with interpolated Skin weights!
    public int LoopCut(int faceIndex, int edgeLocalIdx = 0, float slide = 0.5f)
    {
        if (faceIndex < 0 || faceIndex >= Faces.Count)
            throw new InvalidOperationException("Select a quad face first to add a loop cut.");
        if (Faces[faceIndex].Length != 4)
            throw new InvalidOperationException("Loop cut requires a 4-sided quad face.");

        slide = Math.Clamp(slide, 0.05f, 0.95f);
        var edgeMap = BuildEdgeFaceMap();
        edgeLocalIdx = ((edgeLocalIdx % 4) + 4) % 4;

        // Collect ordered (faceIdx, entryEdgeLocalIdx) across the entire quad ring in both directions
        var visited = new HashSet<int> { faceIndex };
        var ring = new List<(int fi, int eIdx)> { (faceIndex, edgeLocalIdx) };

        void Walk(int startF, int startE, bool prepend)
        {
            int curF = startF, curE = startE;
            for (int guard = 0; guard < Faces.Count; guard++)
            {
                var f = Faces[curF];
                int a = f[curE], b = f[(curE + 1) % 4];
                if (!edgeMap.TryGetValue(UnorderedEdge(a, b), out var adj) || adj.Count != 2) break;
                int nextF = adj[0] == curF ? adj[1] : adj[0];
                if (Faces[nextF].Length != 4 || !visited.Add(nextF)) break;

                var nf = Faces[nextF];
                int shared = -1;
                for (int k = 0; k < 4; k++)
                    if (UnorderedEdge(nf[k], nf[(k + 1) % 4]) == UnorderedEdge(a, b)) { shared = k; break; }
                if (shared < 0) break;
                int opp = (shared + 2) % 4;
                if (prepend) ring.Insert(0, (nextF, opp));
                else ring.Add((nextF, shared));
                curF = nextF;
                curE = opp;
            }
        }

        Walk(faceIndex, edgeLocalIdx, prepend: false);
        Walk(faceIndex, (edgeLocalIdx + 2) % 4, prepend: true);

        // Split every crossed edge once and orient slide consistently along the loop
        var edgeSplit = new Dictionary<(int, int), int>();
        var maskList = Mask != null && Mask.Length == Points.Count ? new List<float>(Mask) : null;
        var skLists = ShapeKeys != null && ShapeKeys.Count > 0
            ? ShapeKeys.Where(kv => kv.Value != null && kv.Value.Length == Points.Count)
                .ToDictionary(kv => kv.Key, kv => new List<V>(kv.Value), StringComparer.Ordinal)
            : null;
        bool carryUvs = FaceUvs != null && FaceUvs.Count == Faces.Count;

        int SplitEdge(int a, int b, float t)
        {
            var key = UnorderedEdge(a, b);
            if (edgeSplit.TryGetValue(key, out int existing)) return existing;
            int idx = Points.Count;
            edgeSplit[key] = idx;
            Points.Add(V.Lerp(Points[a], Points[b], t));
            maskList?.Add(float.Lerp(maskList[a], maskList[b], t));
            if (skLists != null)
                foreach (var list in skLists.Values) list.Add(V.Lerp(list[a], list[b], t));
            if (Skin != null)
            {
                var mix = new Dictionary<int, float>(8);
                foreach (var (j, w) in Skin.Weights[a].ToMix()) mix[j] = mix.GetValueOrDefault(j) + w * (1f - t);
                foreach (var (j, w) in Skin.Weights[b].ToMix()) mix[j] = mix.GetValueOrDefault(j) + w * t;
                Skin.Weights.Add(Influence.From(mix));
            }
            return idx;
        }

        // Replace each crossed quad with two clean quads (updating in-place + appending the second half)
        foreach (var (fi, eIdx) in ring)
        {
            var f = Faces[fi];
            int v0 = f[eIdx];
            int v1 = f[(eIdx + 1) % 4];
            int v2 = f[(eIdx + 2) % 4];
            int v3 = f[(eIdx + 3) % 4];
            int m01 = SplitEdge(v0, v1, slide);
            int m23 = SplitEdge(v3, v2, slide);
            Faces[fi] = [v0, m01, m23, v3];
            Faces.Add([m01, v1, v2, m23]);
            if (carryUvs && FaceUvs![fi].Length == 4)
            {
                var fuv = FaceUvs[fi];
                Vector2 u0 = fuv[eIdx];
                Vector2 u1 = fuv[(eIdx + 1) % 4];
                Vector2 u2 = fuv[(eIdx + 2) % 4];
                Vector2 u3 = fuv[(eIdx + 3) % 4];
                Vector2 um01 = Vector2.Lerp(u0, u1, slide);
                Vector2 um23 = Vector2.Lerp(u3, u2, slide);
                FaceUvs[fi] = [u0, um01, um23, u3];
                FaceUvs.Add([um01, u1, u2, um23]);
            }
        }

        Mask = maskList?.ToArray();
        if (skLists != null)
            ShapeKeys = skLists.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray(), StringComparer.Ordinal);
        InvalidateTopologyMeta();
        SanitizeAfterTopologyChange();
        return ring.Count;
    }

    // Bevels the perimeter of the selected face(s), replacing sharp 90-degree ridges with clean chamfer strips!
    public List<int> BevelFaces(IEnumerable<int> selectedIndices, float width = 0.22f, float lift = 0f)
    {
        float inset = Math.Clamp(width, 0.04f, 0.45f);
        return ExtrudeFaces(selectedIndices, lift, inset);
    }

    // Mirrors the +X half of the Prop across X == 0 with welded centerline vertices, flipped winding
    // for outward normals, and mirrored left* <-> right* bone weights when skinned!
    public void MirrorX(bool weldCenter = true, float weldTolerance = 0.004f)
    {
        if (Points.Count == 0 || Faces.Count == 0) return;

        // Keep faces whose centroid lies on the +X side (or all faces if the mesh is entirely on +X / symmetric clip)
        bool hasNeg = Points.Any(p => p.X < -weldTolerance);
        bool hasPos = Points.Any(p => p.X > weldTolerance);
        if (hasPos && hasNeg)
        {
            // Clip away the -X side so MirrorX acts like Blender's Mirror modifier with Clipping!
            var keptFaces = new List<int[]>(Faces.Count);
            foreach (var f in Faces)
            {
                float cx = 0f;
                foreach (int v in f) cx += Points[v].X;
                if (cx / f.Length >= -weldTolerance * 0.5f) keptFaces.Add(f);
            }
            if (keptFaces.Count > 0) Faces = keptFaces;
        }

        // Clamp near-center vertices cleanly onto x == 0
        if (weldCenter)
        {
            for (int i = 0; i < Points.Count; i++)
                if (MathF.Abs(Points[i].X) <= weldTolerance || (hasPos && hasNeg && Points[i].X < 0f))
                    Points[i] = Points[i] with { X = 0f };
        }

        // Build mirrored bone-name map (left* <-> right*) if skinned
        int[]? boneMirror = null;
        if (Skin != null)
        {
            boneMirror = new int[Skin.Names.Length];
            for (int i = 0; i < Skin.Names.Length; i++)
            {
                string n = Skin.Names[i];
                string flipped = n.StartsWith("left", StringComparison.Ordinal) ? "right" + n[4..]
                    : n.StartsWith("right", StringComparison.Ordinal) ? "left" + n[5..]
                    : n.StartsWith("Left", StringComparison.Ordinal) ? "Right" + n[4..]
                    : n.StartsWith("Right", StringComparison.Ordinal) ? "Left" + n[5..]
                    : n;
                int idx = Array.IndexOf(Skin.Names, flipped);
                boneMirror[i] = idx >= 0 ? idx : i;
            }
        }

        int origVertCount = Points.Count;
        int origFaceCount = Faces.Count;
        var mirrorVert = new int[origVertCount];
        var maskList = Mask != null && Mask.Length == Points.Count ? new List<float>(Mask) : null;
        var skLists = ShapeKeys != null && ShapeKeys.Count > 0
            ? ShapeKeys.Where(kv => kv.Value != null && kv.Value.Length == Points.Count)
                .ToDictionary(kv => kv.Key, kv => new List<V>(kv.Value), StringComparer.Ordinal)
            : null;

        for (int i = 0; i < origVertCount; i++)
        {
            V p = Points[i];
            if (weldCenter && MathF.Abs(p.X) <= 1e-5f)
            {
                mirrorVert[i] = i;
                if (skLists != null)
                    foreach (var list in skLists.Values) list[i] = list[i] with { X = 0f };
                continue;
            }
            int dst = Points.Count;
            mirrorVert[i] = dst;
            Points.Add(new V(-p.X, p.Y, p.Z));
            maskList?.Add(maskList[i]);
            if (skLists != null)
                foreach (var list in skLists.Values)
                {
                    V d = list[i];
                    list.Add(new V(-d.X, d.Y, d.Z));
                }
            if (Skin != null && boneMirror != null)
            {
                var w = Skin.Weights[i];
                Skin.Weights.Add(w with { A = boneMirror[w.A], B = boneMirror[w.B], C = boneMirror[w.C], D = boneMirror[w.D] });
            }
        }

        // Add mirrored faces with reversed winding so outward normals stay consistent!
        for (int fi = 0; fi < origFaceCount; fi++)
        {
            var f = Faces[fi];
            var mf = new int[f.Length];
            for (int k = 0; k < f.Length; k++)
                mf[k] = mirrorVert[f[f.Length - 1 - k]];
            Faces.Add(mf);
        }

        Mask = maskList?.ToArray();
        if (skLists != null)
            ShapeKeys = skLists.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray(), StringComparer.Ordinal);
        ClearPaintTexture();
        InvalidateTopologyMeta();
        Pairs();
        SanitizeAfterTopologyChange();
    }

    // Solidify modifier: converts an open single-sided shell (garment, skirt, cape, collar, armor plate)
    // into a watertight double-sided 3D mesh with inner wall, outer wall, and stitched perimeter rim quads!
    public void Solidify(float thickness = 0.008f, bool outward = true)
    {
        if (Points.Count == 0 || Faces.Count == 0 || MathF.Abs(thickness) < 1e-5f) return;

        var norms = Normals(Points);
        float sign = outward ? 1f : -1f;
        int origVertCount = Points.Count;
        int origFaceCount = Faces.Count;

        // Detect open boundary edges before duplicating
        var edgeCount = new Dictionary<(int, int), int>(Faces.Count * 2);
        var boundaryEdges = new List<(int a, int b)>();
        foreach (var f in Faces)
            for (int k = 0; k < f.Length; k++)
            {
                var key = UnorderedEdge(f[k], f[(k + 1) % f.Length]);
                edgeCount[key] = edgeCount.GetValueOrDefault(key) + 1;
            }
        foreach (var f in Faces)
            for (int k = 0; k < f.Length; k++)
            {
                int a = f[k], b = f[(k + 1) % f.Length];
                if (edgeCount[UnorderedEdge(a, b)] == 1) boundaryEdges.Add((a, b));
            }

        var maskList = Mask != null && Mask.Length == Points.Count ? new List<float>(Mask) : null;
        var skLists = ShapeKeys != null && ShapeKeys.Count > 0
            ? ShapeKeys.Where(kv => kv.Value != null && kv.Value.Length == Points.Count)
                .ToDictionary(kv => kv.Key, kv => new List<V>(kv.Value), StringComparer.Ordinal)
            : null;
        for (int i = 0; i < origVertCount; i++)
        {
            Points.Add(Points[i] + norms[i] * (thickness * sign));
            maskList?.Add(maskList[i]);
            if (skLists != null)
                foreach (var list in skLists.Values) list.Add(list[i]);
            if (Skin != null) Skin.Weights.Add(Skin.Weights[i]);
        }

        // Flip original faces to face inward if solidifying outward (or vice versa) so BOTH walls face outward!
        if (outward)
        {
            for (int fi = 0; fi < origFaceCount; fi++)
            {
                var f = Faces[fi];
                var outer = f.Select(v => v + origVertCount).ToArray();
                Array.Reverse(f);
                Faces.Add(outer);
            }
            foreach (var (a, b) in boundaryEdges)
                Faces.Add([a, b, b + origVertCount, a + origVertCount]);
        }
        else
        {
            for (int fi = 0; fi < origFaceCount; fi++)
            {
                var f = Faces[fi];
                var inner = f.Select(v => v + origVertCount).Reverse().ToArray();
                Faces.Add(inner);
            }
            foreach (var (a, b) in boundaryEdges)
                Faces.Add([b, a, a + origVertCount, b + origVertCount]);
        }

        Mask = maskList?.ToArray();
        if (skLists != null)
            ShapeKeys = skLists.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray(), StringComparer.Ordinal);
        ClearPaintTexture();
        InvalidateTopologyMeta();
        Pairs();
        SanitizeAfterTopologyChange();
    }

    // Shrinkwrap modifier: snaps vertices cleanly onto the closest triangle of target Surfaces (e.g. skin_body)
    // plus `offset` along surface normal — turning any rough mesh into a fitted garment shell!
    public int ShrinkwrapTo(
        IReadOnlyList<Surface> targets, M propWorld, float offset = 0.004f,
        IEnumerable<int>? onlyFaces = null, int smoothPasses = 1)
    {
        if (targets.Count == 0 || Points.Count == 0) return 0;
        if (!M.Invert(propWorld, out var invWorld)) return 0;

        HashSet<int>? activeVerts = null;
        if (onlyFaces != null)
        {
            activeVerts = [];
            foreach (int fi in onlyFaces)
                if (fi >= 0 && fi < Faces.Count)
                    foreach (int v in Faces[fi]) activeVerts.Add(v);
            if (activeVerts.Count == 0) return 0;
        }

        // Build posed-world triangles from target surfaces
        var tris = new List<(V a, V b, V c, V na, V nb, V nc)>();
        foreach (var surf in targets)
        {
            var wPts = surf.World.Length == surf.Vertices.Length ? surf.World : surf.Vertices;
            var wNrm = surf.Directions.Length == surf.Vertices.Length ? surf.Directions : surf.Normals;
            for (int t = 0; t + 2 < surf.Indices.Length; t += 3)
            {
                int ia = surf.Indices[t], ib = surf.Indices[t + 1], ic = surf.Indices[t + 2];
                tris.Add((wPts[ia], wPts[ib], wPts[ic], wNrm[ia], wNrm[ib], wNrm[ic]));
            }
        }
        if (tris.Count == 0) return 0;

        // Build spatial grid over target triangles for fast closest-triangle queries
        V bbMin = new(float.MaxValue), bbMax = new(float.MinValue);
        foreach (var t in tris)
        {
            bbMin = V.Min(bbMin, V.Min(t.a, V.Min(t.b, t.c)));
            bbMax = V.Max(bbMax, V.Max(t.a, V.Max(t.b, t.c)));
        }
        V span = bbMax - bbMin;
        float cell = MathF.Max(0.03f, MathF.Max(span.X, MathF.Max(span.Y, span.Z)) / 24f);
        var grid = new Dictionary<(int, int, int), List<int>>(2048);
        (int, int, int) Key(V p) => ((int)MathF.Floor(p.X / cell), (int)MathF.Floor(p.Y / cell), (int)MathF.Floor(p.Z / cell));
        for (int ti = 0; ti < tris.Count; ti++)
        {
            var t = tris[ti];
            var k0 = Key(V.Min(t.a, V.Min(t.b, t.c)));
            var k1 = Key(V.Max(t.a, V.Max(t.b, t.c)));
            for (int iz = k0.Item3; iz <= k1.Item3; iz++)
                for (int iy = k0.Item2; iy <= k1.Item2; iy++)
                    for (int ix = k0.Item1; ix <= k1.Item1; ix++)
                    {
                        var gk = (ix, iy, iz);
                        if (!grid.TryGetValue(gk, out var list)) grid[gk] = list = [];
                        list.Add(ti);
                    }
        }

        (V pt, V nrm) ProjectWorld(V wp)
        {
            var ck = Key(wp);
            float bestD2 = float.MaxValue;
            V bestPt = wp, bestN = V.UnitZ;
            void CheckTri(int ti)
            {
                var t = tris[ti];
                var (cp, bary) = ClosestPtBary(wp, t.a, t.b, t.c);
                float d2 = V.DistanceSquared(wp, cp);
                if (d2 < bestD2)
                {
                    bestD2 = d2;
                    bestPt = cp;
                    V n = t.na * bary.X + t.nb * bary.Y + t.nc * bary.Z;
                    bestN = n.LengthSquared() > 1e-10f ? V.Normalize(n) : V.UnitZ;
                }
            }
            for (int r = 1; r <= 3 && bestD2 == float.MaxValue; r++)
            {
                for (int dz = -r; dz <= r; dz++)
                    for (int dy = -r; dy <= r; dy++)
                        for (int dx = -r; dx <= r; dx++)
                            if (grid.TryGetValue((ck.Item1 + dx, ck.Item2 + dy, ck.Item3 + dz), out var list))
                                foreach (int ti in list) CheckTri(ti);
            }
            if (bestD2 == float.MaxValue)
                for (int ti = 0; ti < tris.Count; ti++) CheckTri(ti);
            return (bestPt, bestN);
        }

        int moved = 0;
        for (int i = 0; i < Points.Count; i++)
        {
            if (activeVerts != null && !activeVerts.Contains(i)) continue;
            V wp = Skin != null ? Points[i] : V.Transform(Points[i], propWorld);
            var (hitPt, hitN) = ProjectWorld(wp);
            V targetW = hitPt + hitN * offset;
            Points[i] = Skin != null ? targetW : V.Transform(targetW, invWorld);
            moved++;
        }

        // Optional gentle tangential smoothing + re-project pass so wrapped garments sit wrinkle-free!
        if (smoothPasses > 0 && moved > 0)
        {
            var links = Neighbors();
            for (int pass = 0; pass < smoothPasses; pass++)
            {
                var relaxed = new V[Points.Count];
                for (int i = 0; i < Points.Count; i++)
                {
                    if ((activeVerts != null && !activeVerts.Contains(i)) || links[i].Count == 0)
                    {
                        relaxed[i] = Points[i];
                        continue;
                    }
                    V avg = V.Zero;
                    foreach (int nb in links[i]) avg += Points[nb];
                    avg /= links[i].Count;
                    V blended = V.Lerp(Points[i], avg, 0.35f);
                    V wp = Skin != null ? blended : V.Transform(blended, propWorld);
                    var (hitPt, hitN) = ProjectWorld(wp);
                    V targetW = hitPt + hitN * offset;
                    relaxed[i] = Skin != null ? targetW : V.Transform(targetW, invWorld);
                }
                for (int i = 0; i < Points.Count; i++) Points[i] = relaxed[i];
            }
        }

        Smooth = true;
        InvalidateTopologyMeta();
        Pairs();
        return moved;
    }

    void InvalidateTopologyMeta()
    {
        Partners = null;
        FaceAnchors = null;
        Portrait = null;
    }

    static (V point, V bary) ClosestPtBary(V p, V a, V b, V c)
    {
        V ab = b - a, ac = c - a, ap = p - a;
        float d1 = V.Dot(ab, ap), d2 = V.Dot(ac, ap);
        if (d1 <= 0f && d2 <= 0f) return (a, new(1, 0, 0));

        V bp = p - b;
        float d3 = V.Dot(ab, bp), d4 = V.Dot(ac, bp);
        if (d3 >= 0f && d4 <= d3) return (b, new(0, 1, 0));

        float vc = d1 * d4 - d3 * d2;
        if (vc <= 0f && d1 >= 0f && d3 <= 0f)
        {
            float v = d1 / (d1 - d3);
            return (a + ab * v, new(1 - v, v, 0));
        }

        V cp = p - c;
        float d5 = V.Dot(ab, cp), d6 = V.Dot(ac, cp);
        if (d6 >= 0f && d5 <= d6) return (c, new(0, 0, 1));

        float vb = d5 * d2 - d1 * d6;
        if (vb <= 0f && d2 >= 0f && d6 <= 0f)
        {
            float w = d2 / (d2 - d6);
            return (a + ac * w, new(1 - w, 0, w));
        }

        float va = d3 * d6 - d5 * d4;
        if (va <= 0f && (d4 - d3) >= 0f && (d5 - d6) >= 0f)
        {
            float w = (d4 - d3) / ((d4 - d3) + (d5 - d6));
            return (b + (c - b) * w, new(0, 1 - w, w));
        }

        float denom = 1f / (va + vb + vc);
        float vn = vb * denom, wn = vc * denom;
        return (a + ab * vn + ac * wn, new(1 - vn - wn, vn, wn));
    }
}
