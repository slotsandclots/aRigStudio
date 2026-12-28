namespace Studio.Tests;

static class Mesh
{
    // Exact signed volume of a closed triangle/polygon mesh (positive for outward-facing CCW/CW convention used by Prop).
    public static float SignedVolume(Prop p)
    {
        double vol = 0;
        foreach (var f in p.Faces)
        {
            if (f.Length < 3) continue;
            V v0 = p.Points[f[0]];
            for (int i = 1; i + 1 < f.Length; i++)
            {
                V v1 = p.Points[f[i]], v2 = p.Points[f[i + 1]];
                vol += V.Dot(v0, V.Cross(v1, v2));
            }
        }
        return (float)(vol / 6.0);
    }

    // Every directed half-edge (a,b) appears once with a matching opposite (b,a), every point is reachable
    // from point 0, and (unless requireOutward is false) signed volume is strictly positive.
    public static void AssertWatertight(Prop p, bool requireOutward = true)
    {
        var directed = new Dictionary<(int, int), int>();
        var undirected = new Dictionary<(int, int), int>();
        foreach (var f in p.Faces)
            for (int j = 0; j < f.Length; j++)
            {
                int a = f[j], b = f[(j + 1) % f.Length];
                directed[(a, b)] = directed.GetValueOrDefault((a, b)) + 1;
                var key = (Math.Min(a, b), Math.Max(a, b));
                undirected[key] = undirected.GetValueOrDefault(key) + 1;
            }
        Assert.True(undirected.All(e => e.Value == 2),
            p.Name + " has boundary or nonmanifold edges: " + undirected.Count(e => e.Value != 2));
        int badWinding = directed.Count(e => e.Value != 1 || directed.GetValueOrDefault((e.Key.Item2, e.Key.Item1)) != 1);
        Assert.True(badWinding == 0,
            $"{p.Name} has {badWinding} half-edges with inconsistent/flipped adjacent face winding");
        if (requireOutward)
        {
            float vol = SignedVolume(p);
            Assert.True(vol > 0f, $"{p.Name} has non-positive signed volume ({vol:F6}) — mesh is inside-out or degenerate");
        }
        var links = p.Neighbors();
        var seen = new HashSet<int>();
        var queue = new Queue<int>([0]);
        while (queue.TryDequeue(out int i))
        {
            if (!seen.Add(i)) continue;
            foreach (int j in links[i]) queue.Enqueue(j);
        }
        Assert.Equal(p.Points.Count, seen.Count);
    }

    public static JsonNode GltfJson(byte[] glb)
    {
        Assert.Equal("glTF", System.Text.Encoding.ASCII.GetString(glb, 0, 4));
        Assert.Equal(2, BitConverter.ToInt32(glb, 4));
        Assert.Equal(glb.Length, BitConverter.ToInt32(glb, 8));
        return JsonNode.Parse(glb.AsSpan(20, BitConverter.ToInt32(glb, 12)))!;
    }
}
