namespace Studio.Tests;

[Trait("Category", "Slow")]
public class CalfShapeTests
{
    [Theory]
    [InlineData(1.66f, 1.10f, 1f)]
    [InlineData(1.48f, .93f, 1.12f)]
    public void CalvesChangeBothLowerLegsWithoutMovingFeetKneesOrHead(
        float height, float legLength, float legThickness)
    {
        var body = new BodySpec { Height = height, LegLength = legLength, LegThickness = legThickness };
        Assert.Equal(1f, body.Calves);
        var neutral = VrmLoader.LoadBase(body);
        var original = neutral.Parts.Single(p => p.Name == "skin_body");
        var head = neutral.Parts.Single(p => p.Name == "face_skin");
        var used = original.Indices.Distinct().ToArray();

        foreach (float size in new[] { .8f, 1.2f })
        {
            body.Calves = size;
            var rig = VrmLoader.LoadBase(body);
            var skin = rig.Parts.Single(p => p.Name == "skin_body");
            Assert.Equal(original.Indices, skin.Indices);
            Assert.Equal(head.Vertices, rig.Parts.Single(p => p.Name == "face_skin").Vertices);

            foreach (string side in new[] { "left", "right" })
            {
                string joint = side + "LowerLeg";
                V knee = neutral.Rest[joint], ankle = neutral.Rest[side + "Foot"];
                Assert.Equal(knee, rig.Rest[joint]);
                Assert.Equal(ankle, rig.Rest[side + "Foot"]);

                // Use the same visible points on both meshes, relative to this
                // leg's joints so shorter characters exercise the same region.
                float Down(V p) => (knee.Y - p.Y) / (knee.Y - ankle.Y);
                var leg = used.Where(i => original.Vertices[i].X * knee.X > 0).ToArray();
                var calf = leg.Where(i => Down(original.Vertices[i]) is >= .25f and <= .55f).ToArray();
                Assert.NotEmpty(calf);
                float Depth(Surface s) => calf.Max(i => s.Vertices[i].Z) - calf.Min(i => s.Vertices[i].Z);
                float change = Depth(skin) - Depth(original);
                Assert.True(MathF.Sign(size - 1) * change > .001f,
                    $"{side} calf at {size:P0} changed depth by {change * 1000:F2} mm");
                int shin = calf.MaxBy(i => original.Vertices[i].Z);
                Assert.Equal(original.Vertices[shin], skin.Vertices[shin]);

                foreach (int i in leg)
                {
                    V before = original.Vertices[i], after = skin.Vertices[i];
                    if (Down(before) is <= .10f or >= .90f)
                        Assert.Equal(before, after);
                    else
                    {
                        Assert.Equal(before.Y, after.Y);
                        Assert.True(float.IsFinite(after.LengthSquared()));
                        Assert.InRange(skin.Normals[i].Length(), .999f, 1.001f);
                    }
                }

                var scene = new Scene { Model = "Empty" };
                scene.Values[$"r/{joint}/x"] = 45;
                rig.Update(scene);
                var muscle = calf.Where(i => V.Distance(original.Vertices[i], skin.Vertices[i]) > .001f).ToArray();
                Assert.NotEmpty(muscle);
                Assert.True(muscle.Average(i => V.Distance(skin.World[i], skin.Vertices[i])) > .03f,
                    $"{side} calf did not follow the bent knee at {size:P0}");
            }

            // Reject newly collapsed or reversed triangles in the edited region.
            for (int t = 0; t < skin.Indices.Length; t += 3)
            {
                int a = skin.Indices[t], b = skin.Indices[t + 1], c = skin.Indices[t + 2];
                if (original.Vertices[a] == skin.Vertices[a] && original.Vertices[b] == skin.Vertices[b] &&
                    original.Vertices[c] == skin.Vertices[c]) continue;
                V Face(V[] v) => V.Cross(v[b] - v[a], v[c] - v[a]);
                V normal = Face(original.Vertices);
                if (normal.LengthSquared() > 1e-14f)
                    Assert.True(V.Dot(normal, Face(skin.Vertices)) > 0, $"Triangle {t / 3} flipped at {size:P0}");
            }
        }
    }
}
