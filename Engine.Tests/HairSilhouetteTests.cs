namespace Studio.Tests;

[Trait("Category", "Slow")]
public class HairSilhouetteTests
{
    [Theory]
    [InlineData("celeste")]
    [InlineData("vesper")]
    public void FrontLocksCoverTheCapFromCrownToHairline(string name)
    {
        var rig = CharacterBuilder.BuildByName(name);
        var m = BodyMetrics.Measure(rig);
        var hair = rig.Parts.Single(p => p.Name == "hair");
        var cap = CapVertices(hair, m);

        // Sample arcs across the forehead. A visible part is fine, but a strip
        // of exposed cap across multiple adjacent locks is not.
        for (int row = 0; row < 10; row++)
        {
            float phi = 0.32f + row * 0.08f;
            int run = 0, longest = 0;
            for (int col = -16; col <= 16; col++)
            {
                float az = col * 0.05f;
                V dir = new(MathF.Sin(phi) * MathF.Sin(az), MathF.Cos(phi), MathF.Sin(phi) * MathF.Cos(az));
                var (depth, vertex) = Outermost(hair, m.SkullCenter, dir);
                Assert.True(depth > 0, $"Gap at row {row}, column {col}");
                run = cap[vertex] ? run + 1 : 0;
                longest = Math.Max(longest, run);
            }
            Assert.True(longest <= 3, $"Row {row} exposes the cap across {longest} of 33 samples");
        }
    }

    [Theory]
    [InlineData("celeste")]
    [InlineData("vesper")]
    public void CrownIsContinuousAndCoversTheUnderlayer(string name)
    {
        var rig = CharacterBuilder.BuildByName(name);
        var m = BodyMetrics.Measure(rig);
        var hair = rig.Parts.Single(p => p.Name == "hair");
        var under = rig.Parts.Find(p => p.Name == "hair_under");
        for (int row = 0; row < 6; row++)
        {
            float phi = 0.08f + 0.18f * row;
            for (int col = 0; col < 40; col++)
            {
                float az = MathF.Tau * (col + 0.5f) / 40;
                V dir = new(MathF.Sin(phi) * MathF.Sin(az), MathF.Cos(phi), MathF.Sin(phi) * MathF.Cos(az));
                float depth = Outermost(hair, m.SkullCenter, dir).depth;
                Assert.True(depth > MathF.Min(m.SkullRx, MathF.Min(m.SkullRy, m.SkullRz)), $"Crown gap at {row}, {col}");
                if (under != null)
                    Assert.True(depth > Outermost(under, m.SkullCenter, dir).depth, $"Exposed underlayer at {row}, {col}");
            }
        }
    }

    [Theory]
    [InlineData("celeste")]
    [InlineData("vesper")]
    public void FringeLeavesBothIrisesClearFromTheFront(string name)
    {
        var rig = CharacterBuilder.BuildByName(name);
        var iris = rig.Parts.Single(p => p.Name == "face_eye_iris");
        var hair = rig.Parts.Single(p => p.Name == "hair");
        // Face materials share a vertex buffer. Only sample triangles that
        // actually belong to the iris, without relying on eye bone positions.
        var points = iris.Indices.Distinct().Select(i => iris.Vertices[i]).ToArray();
        Assert.Contains(points, p => p.X < 0);
        Assert.Contains(points, p => p.X > 0);
        foreach (var point in points)
            Assert.True(Outermost(hair, point, V.UnitZ).vertex < 0, $"Hair over iris at {point}");
    }

    [Theory]
    [InlineData("celeste")]
    [InlineData("vesper")]
    public void CrownStaysOnTheHeadWhileTheEndsFollowHairBones(string name)
    {
        var rig = CharacterBuilder.BuildByName(name);
        var m = BodyMetrics.Measure(rig);
        int head = m.BoneIdx("head");
        var chains = rig.Springs.Where(c => c.Name.StartsWith("hair_", StringComparison.Ordinal));
        var tips = chains.Select(c => m.BoneIdx(c.Bones[^1])).ToHashSet();
        Assert.NotEmpty(tips);
        var hair = rig.Parts.Single(p => p.Name == "hair");
        for (int i = 0; i < hair.Vertices.Length; i++)
        {
            if (hair.Vertices[i].Y > m.SkullCenter.Y + 0.5f * m.SkullRy)
            {
                Assert.Equal(head, (int)hair.Bones[4 * i]);
                Assert.Equal(1f, hair.Weights[4 * i], 0.001f);
            }
            for (int j = 4 * i; j < 4 * i + 4; j++)
                if (hair.Weights[j] > 0.5f) tips.Remove(hair.Bones[j]);
        }
        Assert.Empty(tips);
    }

    // The cap is the connected surface passing through the crown pole.
    // Find it by topology so changing ring and lock counts is harmless.
    static bool[] CapVertices(Surface hair, BodyMetrics m)
    {
        var cap = hair.Vertices.Select(p => p.Y > m.CrownY && MathF.Abs(p.X) < 1e-5f &&
            MathF.Abs(p.Z - m.SkullCenter.Z) < 1e-5f).ToArray();
        Assert.Contains(true, cap);
        var idx = hair.Indices;
        bool changed;
        do
        {
            changed = false;
            for (int i = 0; i < idx.Length; i += 3)
            {
                int a = idx[i], b = idx[i + 1], c = idx[i + 2];
                if (cap[a] == cap[b] && cap[b] == cap[c]) continue;
                cap[a] = cap[b] = cap[c] = true;
                changed = true;
            }
        } while (changed);
        return cap;
    }

    // Farthest forward ray hit, independent of shading, outlines or camera.
    static (float depth, int vertex) Outermost(Surface mesh, V origin, V dir)
    {
        float depth = 0;
        int vertex = -1;
        var idx = mesh.Indices;
        var p = mesh.Vertices;
        for (int i = 0; i < idx.Length; i += 3)
        {
            V a = p[idx[i]], ab = p[idx[i + 1]] - a, ac = p[idx[i + 2]] - a;
            V h = V.Cross(dir, ac);
            float det = V.Dot(ab, h);
            if (det >= -1e-10f) continue; // Only outward-facing triangles are visible.
            V s = origin - a;
            float u = V.Dot(s, h) / det;
            if (u < 0 || u > 1) continue;
            V q = V.Cross(s, ab);
            float v = V.Dot(dir, q) / det;
            if (v < 0 || u + v > 1) continue;
            float t = V.Dot(ac, q) / det;
            if (t <= depth) continue;
            depth = t;
            vertex = idx[i];
        }
        return (depth, vertex);
    }
}
