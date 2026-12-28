namespace Studio.Tests;

[Trait("Category", "Slow")]
public class LimbAnatomyTests
{
    [Fact]
    public void BothForearmsHaveADefinedElbowTipAndTaperTowardTheWrist()
    {
        var rig = VrmLoader.LoadBase();
        var skin = rig.Parts.Single(p => p.Name == "skin_body");
        foreach (string side in new[] { "left", "right" })
        {
            V elbow = rig.Rest[side + "LowerArm"], wrist = rig.Rest[side + "Hand"];
            float length = V.Distance(elbow, wrist);
            var arm = skin.Indices.Distinct().Select(i => (skin.Vertices[i] - elbow) / length)
                .Where(p => p.Length() < 1).ToArray();
            float Width(float from, float to)
            {
                var band = arm.Where(p => p.X * MathF.Sign(wrist.X - elbow.X) > from && MathF.Abs(p.X) < to);
                return band.Max(p => p.Y) - band.Min(p => p.Y);
            }

            // Dimensions relative to forearm length on the detailed base.
            float tip = arm.Where(p => MathF.Abs(p.X) < .05f).Max(p => -p.Z);
            Assert.InRange(tip, .15f, .17f);
            float muscle = Width(.22f, .425f);
            Assert.InRange(muscle, .29f, .32f);
            Assert.True(muscle > 1.5f * Width(.62f, .83f));
        }
    }

    [Theory]
    [InlineData(1.66f, .96f)]
    [InlineData(1.42f, .85f)]
    [InlineData(1.93f, 1.18f)]
    [InlineData(1.66f, .96f, .85f, .85f, 1.2f)]
    [InlineData(1.66f, .96f, 1.15f, 1.15f, .8f)]
    public void BentElbowsKeepTheirSurfaceFacingOutAndSeamsClosed(float height, float shoulders,
        float upper = 1, float lower = 1, float thickness = 1)
    {
        var rig = VrmLoader.LoadBase(new BodySpec
        {
            Height = height, Shoulders = shoulders,
            UpperArmLength = upper, ForearmLength = lower, ArmThickness = thickness
        });
        var skin = rig.Parts.Single(p => p.Name == "skin_body");
        var scene = new Scene { Model = "Empty" };
        for (int angle = 60; angle <= 135; angle++)
        {
            scene.Values["r/leftLowerArm/y"] = -angle;
            scene.Values["r/rightLowerArm/y"] = angle;
            rig.Update(scene);

            foreach (string side in new[] { "left", "right" })
            {
                V elbow = rig.Rest[side + "LowerArm"];
                float radius = .35f * V.Distance(elbow, rig.Rest[side + "Hand"]);
                bool InRegion(int i) => V.Distance(skin.Vertices[i], elbow) <= radius;
                void CheckEdge(int i, int j)
                {
                    float stretch = V.Distance(skin.World[i], skin.World[j]) / V.Distance(skin.Vertices[i], skin.Vertices[j]);
                    Assert.True(stretch is >= .15f and <= 1.7f,
                        $"{side} elbow at {angle} degrees, edge {i}-{j} scaled to {stretch:P1} of its rest length");
                }

                var points = new HashSet<int>();
                for (int t = 0; t < skin.Indices.Length; t += 3)
                {
                    int a = skin.Indices[t], b = skin.Indices[t + 1], c = skin.Indices[t + 2];
                    if (!InRegion(a) && !InRegion(b) && !InRegion(c)) continue;
                    V normal = V.Cross(skin.World[b] - skin.World[a], skin.World[c] - skin.World[a]);
                    V outward = skin.Directions[a] + skin.Directions[b] + skin.Directions[c];
                    Assert.True(V.Dot(normal, outward) > 0, $"{side} elbow flipped at {angle} degrees, triangle {t / 3}");
                    CheckEdge(a, b);
                    CheckEdge(b, c);
                    CheckEdge(c, a);
                    points.Add(a);
                    points.Add(b);
                    points.Add(c);
                }

                // Only count seams used by rendered triangles, excluding unused copies in the source.
                var seams = points.GroupBy(i => skin.Vertices[i]).Where(g => g.Count() > 1).ToArray();
                Assert.NotEmpty(seams);
                foreach (var seam in seams)
                    foreach (int i in seam)
                        Assert.Equal(skin.World[seam.First()], skin.World[i]);
            }
        }
    }
}
