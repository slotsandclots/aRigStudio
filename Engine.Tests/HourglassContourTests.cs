namespace Studio.Tests;

public class HourglassContourTests
{
    [Theory]
    [InlineData(.78f)]
    [InlineData(1.20f)]
    public void BroadChestStaysRoundedAtBothTorsoLengthLimits(float length)
    {
        var body = CharacterRecipe.Load(CharacterRecipe.FindPath("celeste")).Body;
        body.TorsoLength = length;
        body.Bust = 2.45f;
        body.BustDrop = .7f;
        body.Ribcage = 1.1f;
        body.Waist = 1.15f;
        // Isolate the chest. Compressing the torso used to compress the lateral
        // mask as well, turning triangles back on themselves near the armpits.
        body.ChestCurve = 0;
        var original = VrmLoader.LoadBase(body);
        body.ChestCurve = 1;
        var sculpted = VrmLoader.LoadBase(body);
        Assert.True(BodyMetrics.Measure(sculpted).BustPeakZ > BodyMetrics.Measure(original).BustPeakZ + .04f);

        // This recipe already activates the additional chest subdivision at zero.
        var before = original.Parts.Single(p => p.Name == "skin_body");
        var after = sculpted.Parts.Single(p => p.Name == "skin_body");
        Assert.Equal(before.Indices, after.Indices);
        for (int i = 0; i < before.Indices.Length; i += 3)
        {
            int a = before.Indices[i], b = before.Indices[i + 1], c = before.Indices[i + 2];
            V Face(V[] v) => V.Cross(v[b] - v[a], v[c] - v[a]);
            var normal = Face(before.Vertices);
            if (normal.LengthSquared() <= 1e-14f) continue;
            Assert.True(V.Dot(normal, Face(after.Vertices)) > 0, $"Triangle {i / 3} reversed");
        }
    }
}
