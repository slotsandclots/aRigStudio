namespace Studio.Tests;

static class Mesh
{
    // Every edge is shared by exactly two faces and every point is reachable from point 0.
    public static void AssertWatertight(Prop p)
    {
        var edges = new Dictionary<(int, int), int>();
        foreach (var f in p.Faces)
            for (int j = 0; j < f.Length; j++)
            {
                int a = f[j], b = f[(j + 1) % f.Length];
                var key = (Math.Min(a, b), Math.Max(a, b));
                edges[key] = edges.GetValueOrDefault(key) + 1;
            }
        Assert.True(edges.All(e => e.Value == 2), p.Name + " has boundary or nonmanifold edges: " + edges.Count(e => e.Value != 2));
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
