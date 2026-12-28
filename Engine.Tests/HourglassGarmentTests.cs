namespace Studio.Tests;

public class HourglassGarmentTests
{
    [Theory]
    [InlineData(1f, 1f)]
    [InlineData(.5f, .5f)]
    [InlineData(1f, 0f)]
    [InlineData(0f, 1f)]
    public void TrimStaysOnTheNecklineAndWaist(float chest, float waist)
    {
        var recipe = CharacterRecipe.Load(CharacterRecipe.FindPath("celeste"));
        recipe.Body.ChestCurve = chest;
        recipe.Body.WaistCurve = waist;
        var rig = CharacterBuilder.Build(recipe);
        var trim = rig.Parts.Single(p => p.Name == "outfit_bodysuit_trim");
        var suit = rig.Parts.Single(p => p.Name == "outfit_bodysuit");
        float waistY = BodyMetrics.Measure(rig, recipe.Body.GarmentStrength).WaistY;

        // The clasp spans the neckline and at least one of its lateral tips
        // touches the fabric. The waist-only edit preserves the legacy clasp.
        const int starCount = 10;
        if (chest > 0)
        {
            var star = trim.Vertices.Take(starCount).ToArray();
            Assert.Equal(0f, star[0].X, .0001f);
            var tips = star.Where(v => Math.Abs(v.X) > .016f);
            Assert.True(tips.Min(p => GarmentGenerator.ProjectOntoSurface(suit, p).DistSq) < .002f * .002f);
        }

        // One central bead and four on either side, climbing away from the centre.
        var beads = trim.Vertices.Skip(starCount).Chunk(7 * 9)
            .Select(pts => (pts.Aggregate(V.Min) + pts.Aggregate(V.Max)) * .5f)
            .OrderBy(p => p.X).ToArray();
        Assert.Equal(9, beads.Length);
        Assert.Equal(0f, beads[4].X, .0001f);
        for (int i = 0; i < beads.Length; i++)
        {
            V bead = beads[i];
            Assert.Equal(waistY - .030f + .007f * Math.Abs(i - 4), bead.Y, .0001f);
            Assert.Equal(-beads[8 - i].X, bead.X, .0001f);
            var hit = GarmentGenerator.ProjectOntoSurface(suit, bead);
            Assert.InRange(bead.Z - hit.Point.Z, .0001f, .0031f);
        }
    }
}
