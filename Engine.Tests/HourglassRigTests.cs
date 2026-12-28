namespace Studio.Tests;

public class HourglassRigTests
{
    [Theory]
    [InlineData("celeste", 1.68f, 1f)]
    [InlineData("lyra", 1.68f, 1f)]
    [InlineData("nyx", 1.55f, .82f)]
    [InlineData("vesper", 1.90f, 1.18f)]
    public void ChestStopsCoverWeightedSkinAndGarmentsWhileTurning(string name, float height, float torso)
    {
        var recipe = CharacterRecipe.Load(CharacterRecipe.FindPath(name));
        recipe.Body.Height = height;
        recipe.Body.TorsoLength = torso;
        recipe.Body.ChestCurve = 1;
        var rig = CharacterBuilder.Build(recipe);
        var scene = new Scene { Model = "Empty" };
        foreach (string bone in new[] { "leftBust", "rightBust" })
        {
            var stop = rig.Colliders.Single(c => c.Bone == bone);
            Assert.InRange(stop.Radius, .080f, .103f);
            int joint = rig.Base.FindIndex(j => j.Name == bone);
            var points = rig.Parts.Where(p => p.Name == "skin_body" || p.MaterialGroup == "Outfit")
                .SelectMany(p => p.Indices.Distinct()
                    .Where(i => Enumerable.Range(4 * i, 4).Any(k => p.Bones[k] == joint && p.Weights[k] > .30f))
                    .Select(i => (Part: p, Index: i))).ToArray();
            Assert.NotEmpty(points);
            foreach (float angle in new[] { 0f, -8f, 8f })
            {
                scene.Values["r/upperChest/y"] = angle * 2;
                scene.Values[$"r/{bone}/x"] = angle;
                rig.Update(scene);
                var spheres = rig.Colliders.Select(c => (Center: V.Transform(c.Offset, rig.World[c.Bone]), c.Radius)).ToArray();
                float gap = points.Max(p => spheres.Min(c => V.Distance(p.Part.World[p.Index], c.Center) - c.Radius));
                Assert.True(gap <= .005f, $"{bone} at {angle}° left {gap * 1000:F1} mm uncovered");
            }
        }
    }

    [Fact]
    public void ThighOnlyFitKeepsChestAndHipJointsUnchanged()
    {
        var recipe = CharacterRecipe.Load(CharacterRecipe.FindPath("celeste"));
        var original = CharacterBuilder.Build(recipe);
        recipe.Body.ThighCurve = 1;
        var fitted = CharacterBuilder.Build(recipe);
        Assert.Equal(original.Base, fitted.Base);
        Assert.DoesNotContain(fitted.Colliders, c => c.Bone.EndsWith("Bust"));
        foreach (string side in new[] { "left", "right" })
        {
            var thigh = fitted.Colliders.Single(c => c.Bone == side + "UpperLeg");
            var axis = fitted.Rest[side + "LowerLeg"] - fitted.Rest[side + "UpperLeg"];
            Assert.True(thigh.IsCapsule);
            Assert.True(V.Distance(thigh.Offset, axis * .14f) < .00001f);
            Assert.True(V.Distance(thigh.Tail!.Value, axis * .88f) < .00001f);
        }
    }
}
