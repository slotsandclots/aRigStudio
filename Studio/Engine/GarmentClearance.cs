namespace Studio;

// Automatic post-garment spatial-grid interpenetration resolver.
// Indexes lower anatomical layers in a 2cm uniform spatial hash grid and smoothly pushes
// penetrating outer garment shells outward along lower-layer interpolated normals without
// cracking UV seams or ballooning.
internal static class GarmentClearance
{
    const float CellSize = 0.02f;
    const float InvCellSize = 1f / CellSize;
    const float MinGap = 0.0018f;
    const float RimMinGap = 0.0004f;
    const float CaptureRadius = 0.012f;
    const float CaptureRadiusSq = CaptureRadius * CaptureRadius;
    const float MaxPush = 0.010f;

    readonly record struct TriRecord(
        int SurfId,
        V A, V B, V C,
        V Na, V Nb, V Nc,
        V FaceNorm,
        V Min, V Max);

    public static void Resolve(Rig rig)
    {
        if (rig == null || rig.Parts.Count < 2) return;

        var tiers = new List<Surface>[4];
        for (int t = 0; t < 4; t++) tiers[t] = [];

        foreach (var part in rig.Parts)
        {
            if (part.Vertices.Length == 0 || part.Indices.Length < 3) continue;
            int tier = ClassifyTier(part.Name);
            if (tier >= 0) tiers[tier].Add(part);
        }

        if (tiers[0].Count == 0 && tiers[1].Count == 0 && tiers[2].Count == 0) return;

        var tris = new List<TriRecord>(16384);
        var grid = new Dictionary<(int, int, int), List<int>>(4096);
        int indexedSurfaces = 0;

        // Index tier 0 (skin_body) first, then resolve each higher tier against all lower tiers
        // and append the resolved tier into the grid so outer shells clear updated inner shells.
        foreach (var baseSurf in tiers[0])
            IndexSurface(baseSurf, indexedSurfaces++, tris, grid);

        int[] triVisited = [];
        int visitStamp = 0;

        for (int tier = 1; tier <= 3; tier++)
        {
            if (tiers[tier].Count == 0) continue;

            if (tris.Count > 0)
            {
                if (triVisited.Length < tris.Count)
                {
                    triVisited = new int[Math.Max(tris.Count, triVisited.Length * 2)];
                    visitStamp = 0;
                }
                foreach (var surf in tiers[tier])
                    ResolveSurface(surf, indexedSurfaces, tris, grid, triVisited, ref visitStamp);
            }

            if (tier < 3)
            {
                foreach (var surf in tiers[tier])
                    IndexSurface(surf, indexedSurfaces++, tris, grid);
            }
        }
    }

    internal static int ClassifyTier(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return -1;
        string n = name.ToLowerInvariant();
        if (n == "skin_body") return 0;

        // Skip bikini ties (already geodesic-projected within 2mm), soles, face, hair, and accessories.
        if (n == "outfit_bikini_ties" ||
            n.StartsWith("face_", StringComparison.Ordinal) ||
            n.StartsWith("hair", StringComparison.Ordinal) ||
            n.StartsWith("acc_", StringComparison.Ordinal) ||
            n.Contains("sole", StringComparison.Ordinal))
            return -1;

        // Tier 3: outer shells, corsets, skirts/linings, jackets, harnesses, belts, trims & hardware.
        if (n.Contains("corset", StringComparison.Ordinal) ||
            n.Contains("skirt", StringComparison.Ordinal) ||
            n.Contains("jacket", StringComparison.Ordinal) ||
            n.Contains("harness", StringComparison.Ordinal) ||
            n.Contains("belt", StringComparison.Ordinal) ||
            n.Contains("trim", StringComparison.Ordinal) ||
            n.Contains("lace", StringComparison.Ordinal) ||
            n.Contains("lacing", StringComparison.Ordinal) ||
            n.Contains("shackle", StringComparison.Ordinal) ||
            n.Contains("buckle", StringComparison.Ordinal) ||
            n.Contains("hardware", StringComparison.Ordinal) ||
            n.Contains("stud", StringComparison.Ordinal) ||
            n.Contains("grommet", StringComparison.Ordinal) ||
            (n.Contains("cuff", StringComparison.Ordinal) && n != "outfit_cuffs"))
            return 3;

        // Tier 1: sheer stockings/fishnet/sleeves & under-shorts.
        if (n.Contains("stocking", StringComparison.Ordinal) ||
            n.Contains("fishnet", StringComparison.Ordinal) ||
            n.Contains("sleeve", StringComparison.Ordinal) ||
            n.Contains("socks", StringComparison.Ordinal) ||
            n.Contains("under_shorts", StringComparison.Ordinal))
            return 1;

        // Tier 2: fitted base garments (bodysuit, bikini, top, gloves/cuffs, shoes).
        if (n.Contains("bodysuit", StringComparison.Ordinal) ||
            n.Contains("bikini", StringComparison.Ordinal) ||
            n.Contains("top", StringComparison.Ordinal) ||
            n.Contains("glove", StringComparison.Ordinal) ||
            n == "outfit_cuffs" ||
            n.Contains("shoe", StringComparison.Ordinal))
            return 2;

        return n.StartsWith("outfit_", StringComparison.Ordinal) ? 3 : -1;
    }

    static int CellCoord(float v) => (int)MathF.Floor(v * InvCellSize);

    static (int, int, int) SeamKey(V v) =>
        ((int)MathF.Round(v.X * 10000f), (int)MathF.Round(v.Y * 10000f), (int)MathF.Round(v.Z * 10000f));

    static void IndexSurface(Surface surf, int surfId, List<TriRecord> tris, Dictionary<(int, int, int), List<int>> grid)
    {
        var verts = surf.Vertices;
        var norms = surf.Normals;
        var indices = surf.Indices;
        bool hasNorms = norms.Length == verts.Length;

        for (int t = 0; t + 2 < indices.Length; t += 3)
        {
            int ia = indices[t], ib = indices[t + 1], ic = indices[t + 2];
            if ((uint)ia >= (uint)verts.Length || (uint)ib >= (uint)verts.Length || (uint)ic >= (uint)verts.Length)
                continue;

            V a = verts[ia], b = verts[ib], c = verts[ic];
            V cross = V.Cross(b - a, c - a);
            float cLen2 = cross.LengthSquared();
            if (cLen2 < 1e-14f || !float.IsFinite(cLen2)) continue;
            V faceN = cross / MathF.Sqrt(cLen2);

            V na = hasNorms && norms[ia].LengthSquared() > 1e-12f ? V.Normalize(norms[ia]) : faceN;
            V nb = hasNorms && norms[ib].LengthSquared() > 1e-12f ? V.Normalize(norms[ib]) : faceN;
            V nc = hasNorms && norms[ic].LengthSquared() > 1e-12f ? V.Normalize(norms[ic]) : faceN;

            V lo = V.Min(a, V.Min(b, c));
            V hi = V.Max(a, V.Max(b, c));
            int triIdx = tris.Count;
            tris.Add(new TriRecord(surfId, a, b, c, na, nb, nc, faceN, lo, hi));

            int minX = CellCoord(lo.X), maxX = CellCoord(hi.X);
            int minY = CellCoord(lo.Y), maxY = CellCoord(hi.Y);
            int minZ = CellCoord(lo.Z), maxZ = CellCoord(hi.Z);
            // Cap unusually huge triangles to avoid blowing up hash buckets.
            if ((maxX - minX) > 24 || (maxY - minY) > 24 || (maxZ - minZ) > 24) continue;

            for (int cx = minX; cx <= maxX; cx++)
            for (int cy = minY; cy <= maxY; cy++)
            for (int cz = minZ; cz <= maxZ; cz++)
            {
                var key = (cx, cy, cz);
                if (!grid.TryGetValue(key, out var bucket))
                    grid[key] = bucket = new List<int>(8);
                bucket.Add(triIdx);
            }
        }
    }

    static void ResolveSurface(
        Surface surf,
        int surfCount,
        List<TriRecord> tris,
        Dictionary<(int, int, int), List<int>> grid,
        int[] triVisited,
        ref int visitStamp)
    {
        var verts = surf.Vertices;
        var norms = surf.Normals;
        var indices = surf.Indices;
        int n = verts.Length;
        bool hasNorms = norms.Length == n;
        bool isInwardLining = surf.Name.Equals("outfit_skirt_lining", StringComparison.OrdinalIgnoreCase);

        // Compute geometric face normals to detect tucked rolled-hem rim vertices and provide fallback normals.
        var geoNorms = new V[n];
        for (int t = 0; t + 2 < indices.Length; t += 3)
        {
            int ia = indices[t], ib = indices[t + 1], ic = indices[t + 2];
            if ((uint)ia >= (uint)n || (uint)ib >= (uint)n || (uint)ic >= (uint)n) continue;
            V fn = V.Cross(verts[ib] - verts[ia], verts[ic] - verts[ia]);
            if (!float.IsFinite(fn.X + fn.Y + fn.Z)) continue;
            geoNorms[ia] += fn;
            geoNorms[ib] += fn;
            geoNorms[ic] += fn;
        }

        var isRim = new bool[n];
        var vUnitNorm = new V[n];
        for (int i = 0; i < n; i++)
        {
            float gLen2 = geoNorms[i].LengthSquared();
            V gN = gLen2 > 1e-14f ? geoNorms[i] / MathF.Sqrt(gLen2) : V.UnitZ;
            if (hasNorms && norms[i].LengthSquared() > 1e-12f && float.IsFinite(norms[i].X + norms[i].Y + norms[i].Z))
            {
                V sN = V.Normalize(norms[i]);
                vUnitNorm[i] = sN;
                if (!isInwardLining && !surf.TwoSided && gLen2 > 1e-14f && V.Dot(gN, sN) < 0.35f)
                    isRim[i] = true;
            }
            else
            {
                vUnitNorm[i] = gN;
            }
        }

        var rawDisp = new V[n];
        var rawDir = new V[n];
        var rawNeed = new float[n];
        var surfBestD2 = new float[surfCount];
        var surfBestSigned = new float[surfCount];
        var surfBestNorm = new V[surfCount];
        var surfStamp = new int[surfCount];
        var touchedSurfs = new List<int>(4);
        bool anyPenetrating = false;

        for (int i = 0; i < n; i++)
        {
            V p = verts[i];
            if (!float.IsFinite(p.X + p.Y + p.Z)) continue;
            V vN = vUnitNorm[i];

            if (++visitStamp == int.MaxValue)
            {
                Array.Clear(triVisited);
                Array.Clear(surfStamp);
                visitStamp = 1;
            }
            int stamp = visitStamp;
            touchedSurfs.Clear();

            int cx0 = CellCoord(p.X), cy0 = CellCoord(p.Y), cz0 = CellCoord(p.Z);
            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
            for (int dz = -1; dz <= 1; dz++)
            {
                if (!grid.TryGetValue((cx0 + dx, cy0 + dy, cz0 + dz), out var bucket)) continue;
                for (int b = 0; b < bucket.Count; b++)
                {
                    int tIdx = bucket[b];
                    if (triVisited[tIdx] == stamp) continue;
                    triVisited[tIdx] = stamp;

                    var tri = tris[tIdx];
                    if (p.X < tri.Min.X - CaptureRadius || p.X > tri.Max.X + CaptureRadius ||
                        p.Y < tri.Min.Y - CaptureRadius || p.Y > tri.Max.Y + CaptureRadius ||
                        p.Z < tri.Min.Z - CaptureRadius || p.Z > tri.Max.Z + CaptureRadius)
                        continue;

                    V cp = ClosestPointOnTri(p, tri.A, tri.B, tri.C, out float wa, out float wb, out float wc);
                    V delta = p - cp;
                    float d2 = delta.LengthSquared();
                    if (d2 > CaptureRadiusSq) continue;

                    V triN = tri.Na * wa + tri.Nb * wb + tri.Nc * wc;
                    float tnLen2 = triN.LengthSquared();
                    triN = tnLen2 > 1e-12f ? triN / MathF.Sqrt(tnLen2) : tri.FaceNorm;

                    float align = V.Dot(vN, triN);
                    if (isInwardLining)
                    {
                        if (align > -0.10f) continue;
                    }
                    else if (!surf.TwoSided)
                    {
                        if (align < 0.10f) continue;
                    }
                    else
                    {
                        if (MathF.Abs(align) < 0.10f) continue;
                    }

                    float signedDist = V.Dot(delta, triN);
                    int sid = tri.SurfId;
                    if (surfStamp[sid] != stamp)
                    {
                        surfStamp[sid] = stamp;
                        surfBestD2[sid] = d2;
                        surfBestSigned[sid] = signedDist;
                        surfBestNorm[sid] = triN;
                        touchedSurfs.Add(sid);
                    }
                    else if (d2 < surfBestD2[sid])
                    {
                        surfBestD2[sid] = d2;
                        surfBestSigned[sid] = signedDist;
                        surfBestNorm[sid] = triN;
                    }
                }
            }

            if (touchedSurfs.Count == 0) continue;

            float targetGap = isRim[i] ? RimMinGap : MinGap;
            float bestNeed = 0f;
            V bestNormal = V.Zero;
            for (int sIdx = 0; sIdx < touchedSurfs.Count; sIdx++)
            {
                int sid = touchedSurfs[sIdx];
                float needed = targetGap - surfBestSigned[sid];
                if (needed > bestNeed)
                {
                    bestNeed = needed;
                    bestNormal = surfBestNorm[sid];
                }
            }

            if (bestNeed > 1e-5f)
            {
                bestNeed = MathF.Min(bestNeed, MaxPush);
                rawNeed[i] = bestNeed;
                rawDir[i] = bestNormal;
                rawDisp[i] = bestNormal * bestNeed;
                anyPenetrating = true;
            }
        }

        if (!anyPenetrating) return;

        // Build adjacency + spatial seam groups so Laplacian smoothing feathers transitions and keeps UV seams watertight.
        var neighbors = new List<int>[n];
        for (int i = 0; i < n; i++) neighbors[i] = new List<int>(6);
        void AddEdge(int u, int v)
        {
            if (u == v) return;
            if (!neighbors[u].Contains(v)) neighbors[u].Add(v);
            if (!neighbors[v].Contains(u)) neighbors[v].Add(u);
        }
        for (int t = 0; t + 2 < indices.Length; t += 3)
        {
            int ia = indices[t], ib = indices[t + 1], ic = indices[t + 2];
            if ((uint)ia >= (uint)n || (uint)ib >= (uint)n || (uint)ic >= (uint)n) continue;
            AddEdge(ia, ib);
            AddEdge(ib, ic);
            AddEdge(ic, ia);
        }

        var seamGroups = new Dictionary<(int, int, int), List<int>>(n);
        for (int i = 0; i < n; i++)
        {
            var key = SeamKey(verts[i]);
            if (!seamGroups.TryGetValue(key, out var group))
                seamGroups[key] = group = new List<int>(1);
            group.Add(i);
        }

        static void UnifySeams(V[] field, Dictionary<(int, int, int), List<int>> groups)
        {
            foreach (var group in groups.Values)
            {
                if (group.Count <= 1) continue;
                V sum = V.Zero;
                for (int k = 0; k < group.Count; k++) sum += field[group[k]];
                V avg = sum / group.Count;
                for (int k = 0; k < group.Count; k++) field[group[k]] = avg;
            }
        }

        // 2 Laplacian smoothing passes over the displacement field.
        var cur = (V[])rawDisp.Clone();
        var next = new V[n];
        for (int pass = 0; pass < 2; pass++)
        {
            UnifySeams(cur, seamGroups);
            for (int i = 0; i < n; i++)
            {
                var adj = neighbors[i];
                if (adj.Count == 0)
                {
                    next[i] = cur[i];
                    continue;
                }
                V avg = V.Zero;
                for (int k = 0; k < adj.Count; k++) avg += cur[adj[k]];
                avg /= adj.Count;
                next[i] = cur[i] * 0.55f + avg * 0.45f;
            }
            (cur, next) = (next, cur);
        }

        // Preserve required minimum clearance at penetrating vertices while clamping to MaxPush.
        for (int i = 0; i < n; i++)
        {
            if (rawNeed[i] > 0f)
            {
                float proj = V.Dot(cur[i], rawDir[i]);
                if (proj < rawNeed[i])
                    cur[i] += rawDir[i] * (rawNeed[i] - proj);
            }
            float len2 = cur[i].LengthSquared();
            if (len2 > MaxPush * MaxPush)
                cur[i] *= MaxPush / MathF.Sqrt(len2);
        }
        UnifySeams(cur, seamGroups);

        bool modified = false;
        for (int i = 0; i < n; i++)
        {
            V d = cur[i];
            if (d.LengthSquared() > 1e-12f && float.IsFinite(d.X + d.Y + d.Z))
            {
                verts[i] += d;
                modified = true;
            }
        }

        if (modified)
            RecomputeSmoothNormals(surf, isRim, seamGroups);
    }

    static void RecomputeSmoothNormals(Surface surf, bool[] isRim, Dictionary<(int, int, int), List<int>> seamGroups)
    {
        var verts = surf.Vertices;
        var indices = surf.Indices;
        int n = verts.Length;
        var acc = new V[n];

        for (int t = 0; t + 2 < indices.Length; t += 3)
        {
            int ia = indices[t], ib = indices[t + 1], ic = indices[t + 2];
            if ((uint)ia >= (uint)n || (uint)ib >= (uint)n || (uint)ic >= (uint)n) continue;
            V fn = V.Cross(verts[ib] - verts[ia], verts[ic] - verts[ia]);
            if (!float.IsFinite(fn.X + fn.Y + fn.Z)) continue;
            acc[ia] += fn;
            acc[ib] += fn;
            acc[ic] += fn;
        }

        // Weld accumulated normals across coincident UV-seam vertices.
        foreach (var group in seamGroups.Values)
        {
            if (group.Count <= 1) continue;
            V sum = V.Zero;
            for (int k = 0; k < group.Count; k++)
                if (!isRim[group[k]]) sum += acc[group[k]];
            if (sum.LengthSquared() <= 1e-14f) continue;
            for (int k = 0; k < group.Count; k++)
                if (!isRim[group[k]]) acc[group[k]] = sum;
        }

        if (surf.Normals.Length != n) surf.Normals = new V[n];
        for (int i = 0; i < n; i++)
        {
            if (isRim[i]) continue;
            float len2 = acc[i].LengthSquared();
            if (len2 > 1e-14f && float.IsFinite(len2))
                surf.Normals[i] = acc[i] / MathF.Sqrt(len2);
        }
    }

    static V ClosestPointOnTri(V p, V a, V b, V c, out float wa, out float wb, out float wc)
    {
        V ab = b - a, ac = c - a, ap = p - a;
        float d1 = V.Dot(ab, ap), d2 = V.Dot(ac, ap);
        if (d1 <= 0f && d2 <= 0f) { wa = 1f; wb = 0f; wc = 0f; return a; }

        V bp = p - b;
        float d3 = V.Dot(ab, bp), d4 = V.Dot(ac, bp);
        if (d3 >= 0f && d4 <= d3) { wa = 0f; wb = 1f; wc = 0f; return b; }

        float vc = d1 * d4 - d3 * d2;
        if (vc <= 0f && d1 >= 0f && d3 <= 0f)
        {
            float v = d1 / MathF.Max(1e-10f, d1 - d3);
            wa = 1f - v; wb = v; wc = 0f;
            return a + ab * v;
        }

        V cp = p - c;
        float d5 = V.Dot(ab, cp), d6 = V.Dot(ac, cp);
        if (d6 >= 0f && d5 <= d6) { wa = 0f; wb = 0f; wc = 1f; return c; }

        float vb = d5 * d2 - d1 * d6;
        if (vb <= 0f && d2 >= 0f && d6 <= 0f)
        {
            float w = d2 / MathF.Max(1e-10f, d2 - d6);
            wa = 1f - w; wb = 0f; wc = w;
            return a + ac * w;
        }

        float va = d3 * d6 - d5 * d4;
        if (va <= 0f && (d4 - d3) >= 0f && (d5 - d6) >= 0f)
        {
            float w = (d4 - d3) / MathF.Max(1e-10f, (d4 - d3) + (d5 - d6));
            wa = 0f; wb = 1f - w; wc = w;
            return b + (c - b) * w;
        }

        float denom = 1f / MathF.Max(1e-10f, va + vb + vc);
        float bv = vb * denom, bw = vc * denom;
        wa = 1f - bv - bw; wb = bv; wc = bw;
        return a + ab * bv + ac * bw;
    }
}
