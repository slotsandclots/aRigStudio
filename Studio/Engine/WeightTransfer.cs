using System.Runtime.CompilerServices;

namespace Studio;

// Surface-based 4-bone skin weight transfer and Laplacian weight smoothing.
public static class WeightTransfer
{
    public const int MaxInfluences = 4;

    // Transfers 4-bone skinning weights from src onto dst using closest-triangle projection
    // blended with k-nearest-vertex inverse-distance weighting. Every vertex in dst receives
    // up to 4 normalized bone weights summing to 1.0f.
    public static void Transfer(Surface src, Surface dst, int k = 6)
    {
        ArgumentNullException.ThrowIfNull(src);
        ArgumentNullException.ThrowIfNull(dst);
        int srcCount = src.Vertices.Length;
        int dstCount = dst.Vertices.Length;
        if (srcCount == 0) throw new InvalidOperationException("Source surface has no vertices.");
        if (src.Bones.Length < srcCount * 4 || src.Weights.Length < srcCount * 4)
            throw new InvalidOperationException("Source surface is missing skinning data.");

        k = Math.Clamp(k, 1, Math.Min(32, srcCount));
        dst.Bones = new ushort[dstCount * 4];
        dst.Weights = new float[dstCount * 4];
        if (dstCount == 0) return;

        var srcVerts = src.Vertices;
        var grid = new SpatialGrid(srcVerts);
        var incidentTris = BuildVertexTriangles(srcCount, src.Indices);

        var nearestIdx = new int[k];
        var nearestDistSq = new float[k];
        var mix = new Dictionary<int, float>(32);

        for (int i = 0; i < dstCount; i++)
        {
            V p = dst.Vertices[i];
            int found = grid.FindKNearest(p, k, nearestIdx, nearestDistSq);
            mix.Clear();

            // Check triangles incident to the closest vertex for exact surface projection.
            bool usedExactHit = false;
            if (found > 0 && incidentTris != null)
            {
                int closestVert = nearestIdx[0];
                var tris = incidentTris[closestVert];
                if (tris != null && tris.Count > 0)
                {
                    float bestTriDistSq = float.MaxValue;
                    int bestA = 0, bestB = 0, bestC = 0;
                    V bestBary = default;

                    for (int t = 0; t < tris.Count; t++)
                    {
                        int ti = tris[t];
                        int a = src.Indices[ti], b = src.Indices[ti + 1], c = src.Indices[ti + 2];
                        var (proj, bary) = ClosestPointOnTriangle(p, srcVerts[a], srcVerts[b], srcVerts[c]);
                        float dSq = V.DistanceSquared(p, proj);
                        if (dSq < bestTriDistSq)
                        {
                            bestTriDistSq = dSq;
                            bestA = a; bestB = b; bestC = c;
                            bestBary = bary;
                        }
                    }

                    if (bestTriDistSq < float.MaxValue)
                    {
                        // If the vertex lies practically on the source triangle, barycentric interpolation is exact.
                        if (bestTriDistSq < 1e-10f)
                        {
                            AccumulateVertex(mix, src, bestA, bestBary.X);
                            AccumulateVertex(mix, src, bestB, bestBary.Y);
                            AccumulateVertex(mix, src, bestC, bestBary.Z);
                            usedExactHit = true;
                        }
                        else
                        {
                            // Blend surface projection strongly alongside k-NN vertices for smooth offset garment transfer.
                            float triWeight = 2f / (bestTriDistSq + 1e-7f);
                            AccumulateVertex(mix, src, bestA, bestBary.X * triWeight);
                            AccumulateVertex(mix, src, bestB, bestBary.Y * triWeight);
                            AccumulateVertex(mix, src, bestC, bestBary.Z * triWeight);
                        }
                    }
                }
            }

            if (!usedExactHit)
            {
                for (int n = 0; n < found; n++)
                {
                    float dSq = nearestDistSq[n];
                    if (dSq < 1e-10f)
                    {
                        mix.Clear();
                        AccumulateVertex(mix, src, nearestIdx[n], 1f);
                        break;
                    }
                    float w = 1f / (dSq + 1e-7f);
                    AccumulateVertex(mix, src, nearestIdx[n], w);
                }
            }

            WriteTop4(mix, dst.Bones, dst.Weights, i * 4);
        }
    }

    // Laplacian smoothing of 4-bone skin weights along mesh topology (plus coincident seam vertices)
    // to eliminate abrupt bending creases around shoulders, hips, and waist.
    public static void SmoothWeights(Surface surface, int iterations = 2, float factor = 0.5f)
    {
        ArgumentNullException.ThrowIfNull(surface);
        int n = surface.Vertices.Length;
        if (n == 0 || iterations <= 0 || factor <= 0f) return;
        if (surface.Bones.Length < n * 4 || surface.Weights.Length < n * 4) return;

        factor = Math.Clamp(factor, 0f, 1f);
        var neighbors = BuildAdjacency(surface);

        var nextBones = new ushort[n * 4];
        var nextWeights = new float[n * 4];
        var mix = new Dictionary<int, float>(32);

        for (int iter = 0; iter < iterations; iter++)
        {
            for (int i = 0; i < n; i++)
            {
                var adj = neighbors[i];
                if (adj.Count == 0)
                {
                    for (int s = 0; s < 4; s++)
                    {
                        nextBones[i * 4 + s] = surface.Bones[i * 4 + s];
                        nextWeights[i * 4 + s] = surface.Weights[i * 4 + s];
                    }
                    continue;
                }

                mix.Clear();
                float selfScale = 1f - factor;
                float nbrScale = factor / adj.Count;

                AccumulateVertex(mix, surface, i, selfScale);
                for (int j = 0; j < adj.Count; j++)
                    AccumulateVertex(mix, surface, adj[j], nbrScale);

                WriteTop4(mix, nextBones, nextWeights, i * 4);
            }

            Array.Copy(nextBones, surface.Bones, n * 4);
            Array.Copy(nextWeights, surface.Weights, n * 4);
        }
    }

    // Transfers 4-bone weights from a character Surface onto a custom Prop, returning a valid Skin.
    public static Skin TransferToProp(Surface src, Prop dst, Rig rig, int k = 6, int smoothIterations = 1)
    {
        ArgumentNullException.ThrowIfNull(src);
        ArgumentNullException.ThrowIfNull(dst);
        ArgumentNullException.ThrowIfNull(rig);
        if (dst.Points.Count == 0) throw new InvalidOperationException("Target prop has no points.");

        var boneList = rig.Base.Count > 0 ? rig.Base : rig.Bones;
        if (boneList.Count == 0) throw new InvalidOperationException("Rig has no bones.");

        bool useWorld = rig.World.Count >= boneList.Count &&
                        boneList.All(b => rig.World.ContainsKey(b.Name)) &&
                        rig.World.ContainsKey(dst.Id);

        var names = boneList.Select(b => b.Name).ToArray();
        var inverse = new M[names.Length];
        if (useWorld)
        {
            for (int i = 0; i < names.Length; i++)
                if (!M.Invert(rig.World[names[i]], out inverse[i]))
                    throw new InvalidDataException($"Joint \"{names[i]}\" has zero scale.");
        }
        else if (rig.Inverse.Length == names.Length)
        {
            Array.Copy(rig.Inverse, inverse, names.Length);
        }
        else
        {
            var world = new Dictionary<string, M>(names.Length);
            for (int i = 0; i < boneList.Count; i++)
            {
                var b = boneList[i];
                var parent = b.Parent == "" ? M.Identity : world[b.Parent];
                var m = M.CreateTranslation(b.Offset) * parent;
                world[b.Name] = m;
                if (!M.Invert(m, out inverse[i]))
                    throw new InvalidDataException($"Joint \"{b.Name}\" has zero scale.");
            }
        }

        // Transform prop points into bind space if the prop has an unapplied transform.
        M propWorld = useWorld ? rig.World[dst.Id] : M.Identity;
        bool hasPropTransform = useWorld && propWorld != M.Identity && dst.Skin == null;
        var dstVerts = hasPropTransform
            ? dst.Points.Select(p => V.Transform(p, propWorld)).ToArray()
            : dst.Points.ToArray();

        // Use posed source vertices if matching posed rig world space, otherwise rest vertices.
        bool srcHasWorld = useWorld && src.World.Length == src.Vertices.Length &&
                           src.World.Any(v => v != default);
        var srcProxy = new Surface
        {
            Vertices = srcHasWorld ? src.World : src.Vertices,
            Indices = src.Indices,
            Bones = src.Bones,
            Weights = src.Weights
        };

        var triIndices = new List<int>(dst.Faces.Count * 3);
        foreach (var f in dst.Faces)
        {
            for (int j = 1; j + 1 < f.Length; j++)
            {
                triIndices.Add(f[0]);
                triIndices.Add(f[j]);
                triIndices.Add(f[j + 1]);
            }
        }

        var dstProxy = new Surface
        {
            Vertices = dstVerts,
            Indices = triIndices.ToArray()
        };

        Transfer(srcProxy, dstProxy, k);
        if (smoothIterations > 0) SmoothWeights(dstProxy, smoothIterations, 0.45f);

        var skin = new Skin
        {
            Names = names,
            Inverse = inverse,
            Weights = new List<Influence>(dstVerts.Length)
        };

        var mix = new Dictionary<int, float>(4);
        for (int i = 0; i < dstVerts.Length; i++)
        {
            mix.Clear();
            for (int s = 0; s < 4; s++)
            {
                float w = dstProxy.Weights[i * 4 + s];
                int bone = dstProxy.Bones[i * 4 + s];
                if (w > 1e-6f && bone >= 0 && bone < names.Length)
                    mix[bone] = mix.GetValueOrDefault(bone) + w;
            }
            if (mix.Count == 0) mix[0] = 1f;
            skin.Weights.Add(Influence.From(mix));
        }

        if (hasPropTransform)
        {
            if (dst.Portrait != null) dst.FaceBasis *= propWorld;
            dst.Points = dstVerts.ToList();
        }
        return skin;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void AccumulateVertex(Dictionary<int, float> mix, Surface src, int vertex, float scale)
    {
        if (scale <= 0f) return;
        int offset = vertex * 4;
        for (int s = 0; s < 4; s++)
        {
            float w = src.Weights[offset + s] * scale;
            if (w <= 0f) continue;
            int bone = src.Bones[offset + s];
            mix[bone] = mix.GetValueOrDefault(bone) + w;
        }
    }

    internal static void WriteTop4(Dictionary<int, float> mix, ushort[] bones, float[] weights, int offset)
    {
        // Select top 4 entries without allocating LINQ closures.
        Span<int> topB = stackalloc int[4];
        Span<float> topW = stackalloc float[4];
        int count = 0;

        foreach (var (bone, weight) in mix)
        {
            if (!(weight > 0f)) continue;
            int pos = count;
            while (pos > 0 && (weight > topW[pos - 1] || (weight == topW[pos - 1] && bone < topB[pos - 1])))
            {
                if (pos < 4)
                {
                    topB[pos] = topB[pos - 1];
                    topW[pos] = topW[pos - 1];
                }
                pos--;
            }
            if (pos < 4)
            {
                topB[pos] = bone;
                topW[pos] = weight;
                if (count < 4) count++;
            }
        }

        if (count == 0)
        {
            bones[offset] = 0; weights[offset] = 1f;
            for (int s = 1; s < 4; s++) { bones[offset + s] = 0; weights[offset + s] = 0f; }
            return;
        }

        float sum = 0f;
        for (int s = 0; s < count; s++) sum += topW[s];
        float invSum = 1f / sum;
        float running = 0f;
        for (int s = 0; s < 4; s++)
        {
            if (s < count)
            {
                bones[offset + s] = (ushort)topB[s];
                float normalized = s == count - 1 ? Math.Max(0f, 1f - running) : topW[s] * invSum;
                weights[offset + s] = normalized;
                running += normalized;
            }
            else
            {
                bones[offset + s] = 0;
                weights[offset + s] = 0f;
            }
        }
    }

    static List<int>[]? BuildVertexTriangles(int vertexCount, int[] indices)
    {
        if (indices.Length < 3) return null;
        var map = new List<int>[vertexCount];
        for (int i = 0; i + 2 < indices.Length; i += 3)
        {
            int a = indices[i], b = indices[i + 1], c = indices[i + 2];
            if ((uint)a >= (uint)vertexCount || (uint)b >= (uint)vertexCount || (uint)c >= (uint)vertexCount) continue;
            (map[a] ??= new List<int>(6)).Add(i);
            (map[b] ??= new List<int>(6)).Add(i);
            (map[c] ??= new List<int>(6)).Add(i);
        }
        return map;
    }

    static List<int>[] BuildAdjacency(Surface s)
    {
        int n = s.Vertices.Length;
        var sets = new HashSet<int>[n];
        for (int i = 0; i < n; i++) sets[i] = [];

        void Link(int a, int b)
        {
            if (a == b || (uint)a >= (uint)n || (uint)b >= (uint)n) return;
            sets[a].Add(b);
            sets[b].Add(a);
        }

        for (int i = 0; i + 2 < s.Indices.Length; i += 3)
        {
            int a = s.Indices[i], b = s.Indices[i + 1], c = s.Indices[i + 2];
            Link(a, b); Link(b, c); Link(c, a);
        }

        // Link coincident seam vertices so UV seams smooth identically without splitting.
        var byPos = new Dictionary<(int, int, int), List<int>>(n);
        for (int i = 0; i < n; i++)
        {
            var v = s.Vertices[i];
            var key = ((int)MathF.Round(v.X * 10000f), (int)MathF.Round(v.Y * 10000f), (int)MathF.Round(v.Z * 10000f));
            if (!byPos.TryGetValue(key, out var list)) byPos[key] = list = new List<int>(2);
            list.Add(i);
        }
        foreach (var group in byPos.Values)
        {
            if (group.Count < 2) continue;
            for (int i = 0; i < group.Count; i++)
                for (int j = i + 1; j < group.Count; j++)
                    if (V.DistanceSquared(s.Vertices[group[i]], s.Vertices[group[j]]) < 1e-9f)
                        Link(group[i], group[j]);
        }

        var result = new List<int>[n];
        for (int i = 0; i < n; i++) result[i] = [.. sets[i]];
        return result;
    }

    // Ericson's Real-Time Collision Detection closest point on triangle with barycentric coords.
    static (V Point, V Bary) ClosestPointOnTriangle(V p, V a, V b, V c)
    {
        V ab = b - a, ac = c - a, ap = p - a;
        float d1 = V.Dot(ab, ap), d2 = V.Dot(ac, ap);
        if (d1 <= 0f && d2 <= 0f) return (a, new(1f, 0f, 0f));

        V bp = p - b;
        float d3 = V.Dot(ab, bp), d4 = V.Dot(ac, bp);
        if (d3 >= 0f && d4 <= d3) return (b, new(0f, 1f, 0f));

        float vc = d1 * d4 - d3 * d2;
        if (vc <= 0f && d1 >= 0f && d3 <= 0f)
        {
            float v = d1 / (d1 - d3);
            return (a + v * ab, new(1f - v, v, 0f));
        }

        V cp = p - c;
        float d5 = V.Dot(ab, cp), d6 = V.Dot(ac, cp);
        if (d6 >= 0f && d5 <= d6) return (c, new(0f, 0f, 1f));

        float vb = d5 * d2 - d1 * d6;
        if (vb <= 0f && d2 >= 0f && d6 <= 0f)
        {
            float w = d2 / (d2 - d6);
            return (a + w * ac, new(1f - w, 0f, w));
        }

        float va = d3 * d6 - d5 * d4;
        if (va <= 0f && (d4 - d3) >= 0f && (d5 - d6) >= 0f)
        {
            float w = (d4 - d3) / ((d4 - d3) + (d5 - d6));
            return (b + w * (c - b), new(0f, 1f - w, w));
        }

        float denom = 1f / (va + vb + vc);
        float bv = vb * denom;
        float bw = vc * denom;
        float bu = 1f - bv - bw;
        return (a + ab * bv + ac * bw, new(bu, bv, bw));
    }

    sealed class SpatialGrid
    {
        readonly V[] points;
        readonly float cellSize;
        readonly float invCell;
        readonly V origin;
        readonly Dictionary<(int, int, int), List<int>> cells;
        readonly bool bruteForce;

        public SpatialGrid(V[] pts)
        {
            points = pts;
            if (pts.Length <= 192)
            {
                bruteForce = true;
                cells = [];
                cellSize = 1f;
                invCell = 1f;
                return;
            }
            V lo = pts[0], hi = pts[0];
            for (int i = 1; i < pts.Length; i++) { lo = V.Min(lo, pts[i]); hi = V.Max(hi, pts[i]); }
            origin = lo;
            float diag = V.Distance(lo, hi);
            cellSize = MathF.Max(0.015f, diag / 28f);
            invCell = 1f / cellSize;
            cells = new Dictionary<(int, int, int), List<int>>(pts.Length / 4);
            for (int i = 0; i < pts.Length; i++)
            {
                var key = CellOf(pts[i]);
                if (!cells.TryGetValue(key, out var list)) cells[key] = list = new List<int>(8);
                list.Add(i);
            }
        }

        (int x, int y, int z) CellOf(V p)
        {
            V d = (p - origin) * invCell;
            return ((int)MathF.Floor(d.X), (int)MathF.Floor(d.Y), (int)MathF.Floor(d.Z));
        }

        public int FindKNearest(V p, int k, int[] outIdx, float[] outDistSq)
        {
            int count = 0;
            if (bruteForce)
            {
                for (int i = 0; i < points.Length; i++)
                    Insert(i, V.DistanceSquared(p, points[i]), k, outIdx, outDistSq, ref count);
                return count;
            }

            var (cx, cy, cz) = CellOf(p);
            for (int r = 0; r <= 12; r++)
            {
                for (int dx = -r; dx <= r; dx++)
                for (int dy = -r; dy <= r; dy++)
                for (int dz = -r; dz <= r; dz++)
                {
                    if (r > 0 && Math.Abs(dx) < r && Math.Abs(dy) < r && Math.Abs(dz) < r) continue;
                    if (!cells.TryGetValue((cx + dx, cy + dy, cz + dz), out var bucket)) continue;
                    for (int i = 0; i < bucket.Count; i++)
                    {
                        int idx = bucket[i];
                        Insert(idx, V.DistanceSquared(p, points[idx]), k, outIdx, outDistSq, ref count);
                    }
                }

                // Safe early exit once the k-th nearest is closer than the inner boundary of the next ring.
                if (count == k)
                {
                    float minNextDist = MathF.Max(0f, r * cellSize);
                    if (outDistSq[k - 1] <= minNextDist * minNextDist) return count;
                }
            }

            if (count < k)
            {
                count = 0;
                for (int i = 0; i < points.Length; i++)
                    Insert(i, V.DistanceSquared(p, points[i]), k, outIdx, outDistSq, ref count);
            }
            return count;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void Insert(int idx, float dSq, int k, int[] outIdx, float[] outDistSq, ref int count)
        {
            if (count == k && dSq >= outDistSq[k - 1]) return;
            int pos = count < k ? count++ : k - 1;
            while (pos > 0 && dSq < outDistSq[pos - 1])
            {
                outIdx[pos] = outIdx[pos - 1];
                outDistSq[pos] = outDistSq[pos - 1];
                pos--;
            }
            outIdx[pos] = idx;
            outDistSq[pos] = dSq;
        }
    }
}
