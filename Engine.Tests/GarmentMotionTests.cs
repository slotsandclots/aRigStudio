namespace Studio.Tests;

public class GarmentMotionTests
{
    [Theory]
    [InlineData(1f, 1f)]
    [InlineData(.5f, .5f)]
    [InlineData(1f, .55f)]
    public void FittedClaspAndBeadsKeepTheirShapeThroughTorsoTurns(float chest, float waist)
    {
        var recipe = CharacterRecipe.Load(CharacterRecipe.FindPath("celeste"));
        recipe.Body.ChestCurve = chest;
        recipe.Body.WaistCurve = waist;
        var rig = CharacterBuilder.Build(recipe);
        var trim = rig.Parts.Single(p => p.Name == "outfit_bodysuit_trim");
        var suit = rig.Parts.Single(p => p.Name == "outfit_bodysuit");
        var scene = new Scene { Model = "Empty" };
        Assert.NotEmpty(trim.Indices);
        foreach (int sign in new[] { -1, 1 })
        {
            scene.Values["r/chest/y"] = sign * 30;
            scene.Values["r/chest/x"] = 15;
            scene.Values["r/upperChest/z"] = sign * 20;
            scene.Values["r/leftBust/x"] = sign * 8;
            scene.Values["r/rightBust/x"] = -sign * 8;
            rig.Update(scene);
            for (int i = 0; i < trim.Indices.Length; i++)
            {
                int a = trim.Indices[i], b = trim.Indices[i % 3 == 2 ? i - 2 : i + 1];
                float rest = V.Distance(trim.Vertices[a], trim.Vertices[b]);
                if (rest < .0001f) continue; // Duplicated poles on spherical beads.
                Assert.InRange(V.Distance(trim.World[a], trim.World[b]) / rest, .94f, 1.01f);
            }

            // Even a completely unbound ornament would pass a shape-only test.
            // Check the centers of the nine beads against the posed cloth too.
            var cloth = new Surface { Vertices = suit.World, Normals = suit.Directions, Indices = suit.Indices };
            var beads = trim.World.Skip(10).Chunk(7 * 9).ToArray();
            Assert.Equal(9, beads.Length);
            foreach (var bead in beads)
            {
                V center = (bead.Aggregate(V.Min) + bead.Aggregate(V.Max)) * .5f;
                float gap = MathF.Sqrt(GarmentGenerator.ProjectOntoSurface(cloth, center, sliceY: false).DistSq);
                Assert.InRange(gap, .0001f, .005f);
            }
        }
    }
}
