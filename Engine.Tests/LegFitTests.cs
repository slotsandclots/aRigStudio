namespace Studio.Tests;

public class LegFitTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SupportReducesSeatedAndHighStepStretchWithoutChangingRestShape(bool rounded)
    {
        var body = rounded ? CharacterRecipe.Load(CharacterRecipe.FindPath("celeste")).Body : new BodySpec();
        if (rounded) body.Hourglass = 1;
        var original = VrmLoader.LoadBase(body);
        body.BendSupport = 1;
        var fitted = VrmLoader.LoadBase(body);
        Surface Skin(Rig rig) => rig.Parts.Single(p => p.Name == "skin_body");
        var before = Skin(original);
        var after = Skin(fitted);
        Assert.Equal(before.Vertices, after.Vertices);
        Assert.Equal(before.Indices, after.Indices);
        Assert.Equal(original.Rest["leftUpperLeg"], fitted.Rest["leftUpperLeg"]);
        float height = fitted.Rest["leftUpperLeg"].Y;
        var edges = new HashSet<(int A, int B)>();
        for (int t = 0; t < after.Indices.Length; t += 3)
            for (int k = 0; k < 3; k++)
            {
                int i = after.Indices[t + k], j = after.Indices[t + (k + 1) % 3];
                if (Math.Abs(after.Vertices[i].Y - height) < .225f && V.Distance(after.Vertices[i], after.Vertices[j]) > .00005f)
                    edges.Add((Math.Min(i, j), Math.Max(i, j)));
            }
        var band = edges.SelectMany(e => new[] { e.A, e.B }).Distinct().ToArray();
        foreach (int i in band)
        {
            float sum = 0;
            for (int k = i * 4; k < i * 4 + 4; k++)
            {
                Assert.InRange(after.Weights[k], 0f, 1f);
                Assert.InRange((int)after.Bones[k], 0, fitted.Base.Count - 1);
                sum += after.Weights[k];
            }
            Assert.Equal(1f, sum, .00001f);
        }
        int Doubled(Surface s) => edges.Count(e =>
            V.Distance(s.World[e.A], s.World[e.B]) > 2 * V.Distance(s.Vertices[e.A], s.Vertices[e.B]));
        foreach (var (left, right) in new[] { (90, 90), (75, 0), (0, 75) })
        {
            var scene = new Scene { Model = "Empty" };
            scene.Values["r/leftUpperLeg/x"] = -left;
            scene.Values["r/leftLowerLeg/x"] = left;
            scene.Values["r/rightUpperLeg/x"] = -right;
            scene.Values["r/rightLowerLeg/x"] = right;
            original.Update(scene);
            fitted.Update(scene);
            int a = Doubled(before), b = Doubled(after);
            Assert.True(b < a, $"Hip flexion {left}/{right} degrees, doubled edges {a} to {b}");
            foreach (var seam in band.GroupBy(i => after.Vertices[i]).Where(g => g.Count() > 1))
                foreach (int i in seam) Assert.True(V.Distance(after.World[i], after.World[seam.First()]) < .0001f);
        }
    }
}
