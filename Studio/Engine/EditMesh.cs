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

    // The parts of a selection that share an edge, so checkerboard/bowtie selections don't merge into non-manifold hubs.
    internal List<List<int>> Regions(IEnumerable<int> which)
    {
        var left = which.Where(i => i >= 0 && i < Faces.Count).ToHashSet();
        var around = new Dictionary<(int, int), List<int>>();
        foreach (int fi in left)
        {
            var f = Faces[fi];
            for (int k = 0; k < f.Length; k++)
            {
                var key = UnorderedEdge(f[k], f[(k + 1) % f.Length]);
                (around.TryGetValue(key, out var list) ? list : around[key] = []).Add(fi);
            }
        }
        var regions = new List<List<int>>();
        foreach (int first in left.ToArray())
        {
            if (!left.Remove(first)) continue;
            var region = new List<int> { first };
            for (int i = 0; i < region.Count; i++)
            {
                var f = Faces[region[i]];
                for (int k = 0; k < f.Length; k++)
                    foreach (int fi in around[UnorderedEdge(f[k], f[(k + 1) % f.Length])])
                        if (left.Remove(fi)) region.Add(fi);
            }
            regions.Add(region);
        }
        return regions;
    }

    // Extrudes and insets a selection. Faces that touch move as one block, with walls only around the
    // outside; parts that don't touch each go their own way. The selected faces keep their numbers.
    public List<int> ExtrudeFaces(IEnumerable<int> selectedIndices, float distance, float inset = 0f)
    {
        var regions = Regions(selectedIndices);
        if (regions.Count == 0) return [];
        float pull = Math.Clamp(inset, -0.5f, 0.9f);
        var carry = new MeshCarry(this);
        var faces = Faces.Select(f => (int[])f.Clone()).ToList();
        var uvs = carry.Uvs ? new List<Vector2[]>(FaceUvs!) : null;
        foreach (var region in regions)
        {
            V normal = V.Zero, centroid = V.Zero;
            var verts = new HashSet<int>();
            var edges = new Dictionary<(int, int), int>();
            foreach (int fi in region)
            {
                normal += Normal(fi);
                var f = Faces[fi]; verts.UnionWith(f);
                for (int k = 0; k < f.Length; k++) { var key = UnorderedEdge(f[k], f[(k + 1) % f.Length]); edges[key] = edges.GetValueOrDefault(key) + 1; }
            }
            normal = normal.LengthSquared() > 1e-10f ? V.Normalize(normal) : V.UnitY;
            foreach (int v in verts) centroid += Points[v] / verts.Count;
            // One point in the middle of the region stands in for all of them. No face uses it, so it is dropped at the end.
            int middle = pull > 0 ? carry.Add(verts.Select(v => (v, 1f / verts.Count)).ToArray()) : -1;
            var top = new Dictionary<int, int>(verts.Count);
            foreach (int v in verts)
            {
                V to = V.Lerp(Points[v], centroid, pull) + normal * distance;
                // An inset point sits inside the region, so it also takes on what lies there.
                top[v] = pull <= 0 ? carry.Copy(v, to - Points[v])
                    : carry.Add([(v, 1 - pull), (middle, pull)], to);
            }
            foreach (int fi in region)
            {
                var f = Faces[fi]; var uv = uvs?[fi]; Vector2[]? inner = null;
                if (uv != null)
                {
                    var centre = uv.Aggregate(Vector2.Add) / uv.Length;
                    uvs![fi] = inner = Array.ConvertAll(uv, u => pull == 0 ? u : Vector2.Lerp(u, centre, pull));
                }
                for (int k = 0; k < f.Length; k++)
                {
                    int n = (k + 1) % f.Length, a = f[k], b = f[n];
                    if (edges[UnorderedEdge(a, b)] != 1) continue;
                    faces.Add([a, b, top[b], top[a]]);
                    uvs?.Add([uv![k], uv[n], inner![n], inner[k]]);
                }
                faces[fi] = Array.ConvertAll(f, v => top[v]);
            }
        }
        carry.Finish(faces, uvs);
        return regions.SelectMany(r => r).ToList();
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

        // Collect ordered (faceIdx, alignedEdgeIdx) across the entire quad ring in both directions
        // such that (f[e], f[(e+1)%4]) ALWAYS runs from side0 -> side1 consistently along the ring.
        var visited = new HashSet<int> { faceIndex };
        var ring = new List<(int fi, int eIdx)> { (faceIndex, edgeLocalIdx) };

        void Walk(int startF, int startAlignedE, bool forward)
        {
            int curF = startF, curAlignedE = startAlignedE;
            for (int guard = 0; guard < Faces.Count; guard++)
            {
                var f = Faces[curF];
                int crossE = forward ? curAlignedE : (curAlignedE + 2) % 4;
                int a = f[crossE], b = f[(crossE + 1) % 4];
                int side0Vert = forward ? a : b;
                if (!edgeMap.TryGetValue(UnorderedEdge(a, b), out var adj) || adj.Count != 2) break;
                int nextF = adj[0] == curF ? adj[1] : adj[0];
                if (Faces[nextF].Length != 4 || !visited.Add(nextF)) break;

                var nf = Faces[nextF];
                int shared = -1;
                for (int k = 0; k < 4; k++)
                    if (UnorderedEdge(nf[k], nf[(k + 1) % 4]) == UnorderedEdge(a, b)) { shared = k; break; }
                if (shared < 0) break;

                // In nextF, pick alignedE so nf[alignedE] sits on side0 (matching side0Vert across the shared edge).
                int opp = (shared + 2) % 4;
                int nextAlignedE = nf[shared] == side0Vert ? shared : opp;
                if (forward) ring.Add((nextF, nextAlignedE));
                else ring.Insert(0, (nextF, nextAlignedE));
                curF = nextF;
                curAlignedE = nextAlignedE;
            }
        }

        Walk(faceIndex, edgeLocalIdx, forward: true);
        Walk(faceIndex, edgeLocalIdx, forward: false);

        // Split every crossed edge once, always measured from side0 -> side1 of the ring.
        var carry = new MeshCarry(this);
        var split = new Dictionary<(int, int), int>();
        int Cut(int a, int b) => split.TryGetValue(UnorderedEdge(a, b), out int at) ? at : split[UnorderedEdge(a, b)] = carry.Between(a, b, slide);
        var faces = new List<int[]>(Faces);
        var uvs = carry.Uvs ? new List<Vector2[]>(FaceUvs!) : null;
        foreach (var (fi, e) in ring)
        {
            var f = Faces[fi];
            int v0 = f[e], v1 = f[(e + 1) % 4], v2 = f[(e + 2) % 4], v3 = f[(e + 3) % 4];
            int near = Cut(v0, v1), far = Cut(v3, v2);
            faces[fi] = [v0, near, far, v3];
            faces.Add([near, v1, v2, far]);
            if (uvs == null) continue;
            var uv = uvs[fi];
            Vector2 u0 = uv[e], u1 = uv[(e + 1) % 4], u2 = uv[(e + 2) % 4], u3 = uv[(e + 3) % 4];
            Vector2 un = Vector2.Lerp(u0, u1, slide), uf = Vector2.Lerp(u3, u2, slide);
            uvs[fi] = [u0, un, uf, u3];
            uvs.Add([un, u1, u2, uf]);
        }
        // Where the ring ends at a face without four sides, or meets itself, the face next to the cut
        // edge takes the new point too. Without it there would be a crack.
        for (int fi = 0; fi < faces.Count; fi++)
            for (int k = 0; k < faces[fi].Length; k++)
            {
                var f = faces[fi]; int n = (k + 1) % f.Length;
                if (!split.TryGetValue(UnorderedEdge(f[k], f[n]), out int at)) continue;
                faces[fi] = [.. f[..(k + 1)], at, .. f[(k + 1)..]];
                if (uvs != null)
                {
                    float t = V.Distance(carry[f[k]], carry[at]) / MathF.Max(1e-12f, V.Distance(carry[f[k]], carry[f[n]]));
                    uvs[fi] = [.. uvs[fi][..(k + 1)], Vector2.Lerp(uvs[fi][k], uvs[fi][n], t), .. uvs[fi][(k + 1)..]];
                }
                k++;
            }
        carry.Finish(faces, uvs);
        return ring.Count;
    }

    // Bevels the perimeter of the selected face(s), replacing sharp 90-degree ridges with clean chamfer strips!
    public List<int> BevelFaces(IEnumerable<int> selectedIndices, float width = 0.22f, float lift = 0f)
    {
        float inset = Math.Clamp(width, 0.04f, 0.45f);
        return ExtrudeFaces(selectedIndices, lift, inset);
    }

    // Makes the -X side a copy of the +X side. Faces that cross the middle are cut there, so both halves
    // meet in one clean seam. An object that lies on one side only is simply doubled. Paint is kept:
    // the copied side shows the same part of the picture, so painting one side paints both.
    public void MirrorX(bool weldCenter = true, float weldTolerance = 0.004f)
    {
        if (Points.Count == 0 || Faces.Count == 0) return;
        bool cut = Points.Any(p => p.X < -weldTolerance) && Points.Any(p => p.X > weldTolerance);
        var carry = new MeshCarry(this);
        bool Middle(int i) => MathF.Abs(Points[i].X) <= weldTolerance;
        var kept = new List<int[]>(Faces.Count);
        var keptUvs = carry.Uvs ? new List<Vector2[]>(Faces.Count) : null;
        var seam = new HashSet<int>();
        if (weldCenter) for (int i = 0; i < Points.Count; i++) if (Middle(i)) seam.Add(i);
        var crossing = new Dictionary<(int, int), int>();
        for (int fi = 0; fi < Faces.Count; fi++)
        {
            var f = Faces[fi]; var uv = keptUvs == null ? null : FaceUvs![fi];
            var face = new List<int>(f.Length + 1); var place = new List<Vector2>();
            for (int k = 0; k < f.Length; k++)
            {
                int n = (k + 1) % f.Length, a = f[k], b = f[n];
                if (!cut || Points[a].X > 0 || Middle(a)) { face.Add(a); if (uv != null) place.Add(uv[k]); }
                if (!cut || Middle(a) || Middle(b) || Points[a].X > 0 == Points[b].X > 0) continue;
                // Measured from the same end each time, so neighbours share exactly the same point.
                var (low, high) = UnorderedEdge(a, b);
                float t = Points[low].X / (Points[low].X - Points[high].X);
                if (!crossing.TryGetValue((low, high), out int at)) { crossing[(low, high)] = at = carry.Between(low, high, t); seam.Add(at); }
                face.Add(at); if (uv != null) place.Add(Vector2.Lerp(uv[k], uv[n], a == low ? t : 1 - t));
            }
            // A wall lying in the middle would end up inside the finished object.
            if (face.Count < 3 || weldCenter && face.All(seam.Contains)) continue;
            kept.Add([.. face]); keptUvs?.Add([.. place]);
        }
        if (kept.Count == 0) throw new InvalidOperationException("This object lies flat in the middle, so there is nothing to mirror.");
        foreach (int i in seam) carry.Centre(i);

        // Points on the left arm must follow the right arm on the other side.
        int[]? swap = Skin?.Names.Select((n, i) =>
        {
            string other = n.StartsWith("left", StringComparison.Ordinal) ? "right" + n[4..] : n.StartsWith("right", StringComparison.Ordinal) ? "left" + n[5..]
                : n.StartsWith("Left", StringComparison.Ordinal) ? "Right" + n[4..] : n.StartsWith("Right", StringComparison.Ordinal) ? "Left" + n[5..] : n;
            int at = Array.IndexOf(Skin.Names, other);
            return at >= 0 ? at : i;
        }).ToArray();
        var twin = new Dictionary<int, int>();
        int Twin(int i) => seam.Contains(i) ? i : twin.TryGetValue(i, out int t) ? t : twin[i] = carry.Mirror(i, swap);
        for (int fi = 0, n = kept.Count; fi < n; fi++)
        {
            kept.Add(kept[fi].Reverse().Select(Twin).ToArray());
            keptUvs?.Add(keptUvs[fi].Reverse().ToArray());
        }
        carry.Finish(kept, keptUvs);
        Pairs();
    }

    // Gives an open sheet (a skirt, cape, collar or plate) a thickness: a second wall and a closed rim.
    // Both walls face outwards and show the same part of a painted picture.
    public void Solidify(float thickness = 0.008f, bool outward = true)
    {
        if (Points.Count == 0 || Faces.Count == 0 || MathF.Abs(thickness) < 1e-5f) return;
        var norms = Normals(Points);
        var carry = new MeshCarry(this);
        var wall = norms.Select((n, i) => carry.Copy(i, n * (outward ? thickness : -thickness))).ToArray();
        var edges = BuildEdgeFaceMap();
        var faces = new List<int[]>(Faces.Count * 2); var uvs = carry.Uvs ? new List<Vector2[]>(Faces.Count * 2) : null;
        void Put(int[] face, Vector2[]? uv) { faces.Add(face); if (uv != null) uvs?.Add(uv); }
        for (int fi = 0; fi < Faces.Count; fi++)
        {
            var f = Faces[fi]; var uv = uvs == null ? null : FaceUvs![fi];
            Put(outward ? f.Reverse().ToArray() : f, outward ? uv?.Reverse().ToArray() : uv);
        }
        for (int fi = 0; fi < Faces.Count; fi++)
        {
            var f = Array.ConvertAll(Faces[fi], v => wall[v]); var uv = uvs == null ? null : FaceUvs![fi];
            Put(outward ? f : f.Reverse().ToArray(), outward ? uv : uv?.Reverse().ToArray());
        }
        for (int fi = 0; fi < Faces.Count; fi++)
        {
            var f = Faces[fi]; var uv = uvs == null ? null : FaceUvs![fi];
            for (int k = 0; k < f.Length; k++)
            {
                int n = (k + 1) % f.Length, a = f[k], b = f[n];
                if (edges[UnorderedEdge(a, b)].Count != 1) continue;
                if (outward) Put([a, b, wall[b], wall[a]], uv == null ? null : [uv[k], uv[n], uv[n], uv[k]]);
                else Put([b, a, wall[a], wall[b]], uv == null ? null : [uv[n], uv[k], uv[k], uv[n]]);
            }
        }
        carry.Finish(faces, uvs);
        Pairs();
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
        Partners = null;
        Pairs();
        return moved;
    }

    internal static (V point, V bary) ClosestPtBary(V p, V a, V b, V c)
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
