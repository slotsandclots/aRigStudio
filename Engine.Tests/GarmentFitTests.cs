namespace Studio.Tests;

[Trait("Category", "Slow")]
public class GarmentFitTests
{
    [Fact]
    public void VesperShortsStayClearOfSkirtAndLiningWhileWalking()
    {
        var rig = CharacterBuilder.BuildByName("vesper");
        var shorts = rig.Parts.Single(p => p.Name == "outfit_under_shorts");
        var skirt = rig.Parts.Single(p => p.Name == "outfit_skirt");
        var lining = rig.Parts.Single(p => p.Name == "outfit_skirt_lining");
        var scene = new Scene { Model = "Empty", Recipe = "vesper" };
        foreach (float stride in new[] { 0f, 16f, -16f, 32f, -32f })
        {
            scene.Values["r/leftUpperLeg/x"] = stride;
            scene.Values["r/rightUpperLeg/x"] = -stride;
            rig.Update(scene);
            foreach (var cloth in new[] { skirt, lining })
                Assert.False(Intersects(shorts, cloth), $"Shorts cross {cloth.Name} at {stride} degrees");
        }
    }

    // Check edges in both directions so a fold crossing a triangle between
    // its vertices is caught even when no vertex sits on the other surface.
    static bool Intersects(Surface shorts, Surface cloth)
    {
        for (int i = 0; i < shorts.Indices.Length; i += 3)
        {
            V a = shorts.World[shorts.Indices[i]], b = shorts.World[shorts.Indices[i + 1]], c = shorts.World[shorts.Indices[i + 2]];
            V low = V.Min(a, V.Min(b, c)), high = V.Max(a, V.Max(b, c));
            for (int j = 0; j < cloth.Indices.Length; j += 3)
            {
                V p = cloth.World[cloth.Indices[j]], q = cloth.World[cloth.Indices[j + 1]], r = cloth.World[cloth.Indices[j + 2]];
                V min = V.Min(p, V.Min(q, r)), max = V.Max(p, V.Max(q, r));
                if (min.X > high.X || min.Y > high.Y || min.Z > high.Z ||
                    max.X < low.X || max.Y < low.Y || max.Z < low.Z) continue;
                if (Crosses(a, b, p, q, r) || Crosses(b, c, p, q, r) || Crosses(c, a, p, q, r) ||
                    Crosses(p, q, a, b, c) || Crosses(q, r, a, b, c) || Crosses(r, p, a, b, c)) return true;
            }
        }
        return false;

        // Möller–Trumbore with the ray restricted to the edge.
        static bool Crosses(V start, V end, V a, V b, V c)
        {
            V direction = end - start, ab = b - a, ac = c - a;
            V h = V.Cross(direction, ac);
            float det = V.Dot(ab, h);
            if (MathF.Abs(det) < 1e-12f) return false;
            V offset = start - a, k = V.Cross(offset, ab);
            float u = V.Dot(offset, h) / det, v = V.Dot(direction, k) / det;
            float t = V.Dot(ac, k) / det;
            return u >= 0 && v >= 0 && u + v <= 1 && t > 0 && t < 1;
        }
    }

    [Theory]
    [InlineData("vesper")]
    [InlineData("nova")]
    public void LinedSkirtHasNoOpenEdgesBelowWaistDuringStride(string name)
    {
        var rig = CharacterBuilder.BuildByName(name);
        var skirt = rig.Parts.Single(p => p.Name == "outfit_skirt");
        var lining = rig.Parts.Single(p => p.Name == "outfit_skirt_lining");
        var scene = new Scene { Model = "Empty", Recipe = name };
        foreach (float stride in new[] { 0f, 32f, -32f })
        {
            scene.Values["r/leftUpperLeg/x"] = stride;
            scene.Values["r/rightUpperLeg/x"] = -stride;
            rig.Update(scene);
            if (stride != 0)
                Assert.Contains(Enumerable.Range(0, skirt.World.Length),
                    i => skirt.Uv[i].Y == 1 && V.Distance(skirt.World[i], skirt.Vertices[i]) > 0.01f);

            // Materials and hard folds split vertices. Every physical edge except
            // the waistband must still have a matching face on the other side.
            var edges = new HashSet<(V From, V To)>();
            foreach (var part in new[] { skirt, lining })
            {
                for (int t = 0; t < part.Indices.Length; t += 3)
                for (int k = 0; k < 3; k++)
                {
                    int a = part.Indices[t + k], b = part.Indices[t + (k + 1) % 3];
                    if (part.Uv[a].Y == 0 && part.Uv[b].Y == 0) continue;
                    Assert.True(edges.Add((part.World[a], part.World[b])), "Duplicate skirt edge");
                }
            }
            int open = edges.Count(e => !edges.Contains((e.To, e.From)));
            Assert.True(open == 0, $"{name} has {open} open edges at stride {stride}");
        }
    }

    [Fact]
    public void VesperSkirtKeepsAllTenPointsAndSmoothFrontSeam()
    {
        var rig = CharacterBuilder.BuildByName("vesper");
        var skirt = rig.Parts.Single(p => p.Name == "outfit_skirt");
        var hem = Enumerable.Range(0, skirt.Uv.Length)
            .Where(i => skirt.Uv[i].Y == 1 && skirt.Uv[i].X < 1)
            .OrderBy(i => skirt.Uv[i].X).ToArray();
        // The asymmetric cut changes the heights, but tips and notches should
        // still alternate at equal intervals around the skirt.
        var extrema = new List<float>();
        for (int i = 0; i < hem.Length; i++)
        {
            float y = skirt.Vertices[hem[i]].Y;
            float prev = skirt.Vertices[hem[(i + hem.Length - 1) % hem.Length]].Y;
            float next = skirt.Vertices[hem[(i + 1) % hem.Length]].Y;
            if ((y - prev) * (y - next) > 0) extrema.Add(skirt.Uv[hem[i]].X);
        }
        Assert.Equal(Enumerable.Range(0, 20).Select(i => i / 20f), extrema);

        foreach (var part in new[] { skirt, rig.Parts.Single(p => p.Name == "outfit_skirt_lining") })
        {
            var front = Enumerable.Range(0, part.Uv.Length).Where(i => part.Uv[i].X == 0);
            var wrap = Enumerable.Range(0, part.Uv.Length).Where(i => part.Uv[i].X == 1);
            Assert.Equal(front.Select(i => part.Normals[i]), wrap.Select(i => part.Normals[i]));
        }
    }
}
