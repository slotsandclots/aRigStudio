namespace Studio.Tests;

public class ForearmFitTests
{
    [Theory]
    [InlineData("female", 1f)]
    [InlineData("female", 1.15f)]
    [InlineData("male", .85f)]
    public void WristRotationSpreadsIntoForearmWithoutChangingFingers(string form, float forearm)
    {
        var body = new BodySpec { Form = form, ForearmLength = forearm, ArmThickness = forearm > 1 ? 1.45f : 1f };
        var original = VrmLoader.LoadBase(body);
        body.TwistSupport = 1;
        var fitted = VrmLoader.LoadBase(body);
        Surface Skin(Rig rig) => rig.Parts.Single(p => p.Name == "skin_body");
        var before = Skin(original);
        var after = Skin(fitted);
        Assert.Equal(original.Base, fitted.Base);
        Assert.Equal(before.Vertices, after.Vertices);
        Assert.Equal(before.Indices, after.Indices);

        var used = after.Indices.Distinct().ToArray();
        var seams = used.GroupBy(i => after.Vertices[i]).Where(g => g.Count() > 1).ToArray();
        foreach (int i in used)
        {
            float total = 0;
            for (int k = 4 * i; k < 4 * i + 4; k++)
            {
                Assert.InRange(after.Weights[k], 0f, 1f);
                Assert.InRange((int)after.Bones[k], 0, fitted.Base.Count - 1);
                total += after.Weights[k];
            }
            Assert.Equal(1f, total, .00001f);
        }

        var sides = new[] { "left", "right" };
        var checks = new List<Action<int, char>>();
        foreach (string side in sides)
        {
            var wrist = fitted.Rest[side + "Hand"];
            var edges = new HashSet<(int A, int B)>();
            for (int t = 0; t < after.Indices.Length; t += 3)
                for (int k = 0; k < 3; k++)
                {
                    int a = after.Indices[t + k], b = after.Indices[t + (k + 1) % 3];
                    if (V.Distance(after.Vertices[a], wrist) < .085f && V.Distance(after.Vertices[a], after.Vertices[b]) > .00005f)
                        edges.Add((Math.Min(a, b), Math.Max(a, b)));
                }

            float Peak(Surface s) => edges.Max(e =>
                V.Distance(s.World[e.A], s.World[e.B]) / V.Distance(s.Vertices[e.A], s.Vertices[e.B]));
            checks.Add((angle, axis) =>
            {
                float oldPeak = Peak(before), newPeak = Peak(after);
                float limit = Math.Abs(angle) == 90 ? oldPeak * .96f : oldPeak + .001f;
                Assert.True(newPeak <= limit, $"{side} hand {axis} {angle}° peak stretch {oldPeak} to {newPeak}");
            });
        }

        foreach (var (axis, angle) in new[] { ('x', 90), ('x', -90), ('x', 60), ('x', -60), ('y', 50), ('y', -50), ('z', 50), ('z', -50) })
        {
            var scene = new Scene { Model = "Empty" };
            foreach (string side in sides) scene.Values[$"r/{side}Hand/{axis}"] = angle;
            original.Update(scene);
            fitted.Update(scene);
            foreach (var check in checks) check(angle, axis);
            foreach (var seam in seams)
                foreach (int i in seam)
                    Assert.True(V.Distance(after.World[i], after.World[seam.First()]) < .0001f);
            // Beyond the pivot and above mid-forearm the original motion must survive exactly.
            foreach (int i in used)
            {
                float x = after.Vertices[i].X;
                string side = x > 0 ? "left" : "right";
                float wrist = fitted.Rest[side + "Hand"].X, elbow = fitted.Rest[side + "LowerArm"].X;
                float t = (wrist - x) / (wrist - elbow);
                if (t <= 0 || t >= .5f)
                    Assert.True(V.Distance(before.World[i], after.World[i]) < .00001f);
            }
        }
    }
}
