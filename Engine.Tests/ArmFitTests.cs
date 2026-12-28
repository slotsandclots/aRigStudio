namespace Studio.Tests;

public class ArmFitTests
{
    static Surface Skin(Rig rig) => rig.Parts.Single(p => p.Name == "skin_body");

    [Theory]
    [InlineData(.85f)]
    [InlineData(.96f)]
    [InlineData(1.18f)]
    public void ShoulderBlendReducesStretchOnBothSidesWithoutChangingRestShape(float shoulders)
    {
        var body = new BodySpec { Shoulders = shoulders };
        var original = VrmLoader.LoadBase(body);
        body.ShoulderBlend = 1;
        var fitted = VrmLoader.LoadBase(body);
        var before = Skin(original);
        var after = Skin(fitted);
        Assert.Equal(before.Vertices, after.Vertices);
        Assert.Equal(original.Rest, fitted.Rest);
        foreach (int i in after.Indices.Distinct())
        {
            float sum = 0;
            for (int k = 4 * i; k < 4 * i + 4; k++)
            {
                Assert.InRange(after.Weights[k], 0f, 1f);
                Assert.InRange((int)after.Bones[k], 0, fitted.Base.Count - 1);
                sum += after.Weights[k];
            }
            Assert.Equal(1f, sum, .00001f);
        }
        foreach (string side in new[] { "left", "right" })
        {
            var scene = new Scene { Model = "Empty" };
            scene.RaiseArm(side == "left", 90, side + "UpperArm", side + "Shoulder");
            original.Update(scene);
            fitted.Update(scene);
            V pivot = fitted.Rest[side + "UpperArm"];
            var edges = new HashSet<(int, int)>();
            for (int t = 0; t < after.Indices.Length; t += 3)
                for (int j = 0; j < 3; j++)
                {
                    int a = after.Indices[t + j], b = after.Indices[t + (j + 1) % 3];
                    if (V.Distance(after.Vertices[a], pivot) < .09f && V.Distance(after.Vertices[a], after.Vertices[b]) > .00005f)
                        edges.Add((Math.Min(a, b), Math.Max(a, b)));
                }
            float Stretch(Surface skin, (int a, int b) e) =>
                V.Distance(skin.World[e.a], skin.World[e.b]) / V.Distance(skin.Vertices[e.a], skin.Vertices[e.b]);
            int Doubled(Surface skin) => edges.Count(e => Stretch(skin, e) > 2);
            Assert.True(Doubled(after) < Doubled(before), $"{side} shoulder {shoulders}: {Doubled(before)} to {Doubled(after)} doubled edges");
            Assert.Equal(0, Doubled(after));
            Assert.All(after.Indices.Distinct().Where(i => after.Vertices[i].X * pivot.X < 0),
                i => Assert.True(V.Distance(before.World[i], after.World[i]) < .00001f));
        }
    }

    [Theory]
    [InlineData("female", .85f, 1.15f, 1.2f)]
    [InlineData("female", 1f, 1f, 1.45f)]
    [InlineData("female", 1.15f, .85f, .8f)]
    [InlineData("male", 1.1f, 1.1f, 1.12f)]
    public void ArmSegmentsFitIndependentlyAndMoveHandsRigidly(string form, float upper, float lower, float thickness)
    {
        var body = new BodySpec { Form = form };
        var original = VrmLoader.LoadBase(body);
        body.UpperArmLength = upper;
        body.ForearmLength = lower;
        body.ArmThickness = thickness;
        var fitted = VrmLoader.LoadBase(body);
        var skin = Skin(fitted);
        var scene = new Scene { Model = "Empty" };
        foreach (string side in new[] { "left", "right" })
        {
            V A(Rig r) => r.Rest[side + "UpperArm"];
            V B(Rig r) => r.Rest[side + "LowerArm"];
            V C(Rig r) => r.Rest[side + "Hand"];
            Assert.Equal(A(original), A(fitted));
            Assert.Equal(upper * V.Distance(A(original), B(original)), V.Distance(A(fitted), B(fitted)), .00001f);
            Assert.Equal(lower * V.Distance(B(original), C(original)), V.Distance(B(fitted), C(fitted)), .00001f);
            V delta = C(fitted) - C(original);
            foreach (var name in new[] { "ThumbProximal", "IndexDistal", "LittleDistal" })
                Assert.True(V.Distance(original.Rest[side + name] + delta, fitted.Rest[side + name]) < .00001f);

            var used = skin.Indices.Distinct().ToArray();
            var points = Skin(original).Vertices;
            var hand = used.Where(i => points[i].X / C(original).X > 1).ToArray();
            Assert.NotEmpty(hand);
            Assert.All(hand, i => Assert.True(V.Distance(points[i] + delta, skin.Vertices[i]) < .00001f));
            var band = used.Where(i => Math.Abs(points[i].X - (A(original).X + B(original).X) / 2) < .012f).ToArray();
            float Depth(V[] positions) => band.Max(i => positions[i].Z) - band.Min(i => positions[i].Z);
            Assert.Equal(thickness, Depth(skin.Vertices) / Depth(points), .03f);

            scene.Values[$"r/{side}LowerArm/y"] = side == "left" ? -105 : 105;
            fitted.Update(scene);
            Assert.Equal(V.Distance(B(fitted), C(fitted)), V.Distance(fitted.World[side + "LowerArm"].Translation,
                fitted.World[side + "Hand"].Translation), .00001f);
            foreach (var seam in used.GroupBy(i => points[i]).Where(g => g.Count() > 1))
                foreach (int i in seam) Assert.True(V.Distance(skin.World[seam.First()], skin.World[i]) < .0001f);
        }
        Assert.Equal(original.Rest["head"], fitted.Rest["head"]);
        Assert.Equal(original.Rest["leftFoot"], fitted.Rest["leftFoot"]);
    }

    [Fact]
    public void OneRefitKeepsKeysRefitsClothesAndExportsRealJointOffsets()
    {
        var s = new Session();
        s.Run("recipe vesper");
        s.Run("shape-body hip-spacing 1.08");
        s.Run("set armLength 1.1");
        s.Run("key 0");
        s.Run("turn leftLowerArm 0 -95 0");
        s.Run("key 24");
        string before = s.Scene.Pack();
        foreach (string bad in new[] { "upper-arm .84", "forearm 1.16", "arm-thickness 1.46", "shoulder-blend -1", "upper-arm 1 upperArm .9" })
            Assert.Throws<InvalidOperationException>(() => s.Run("shape-body " + bad));
        Assert.Equal(before, s.Scene.Pack());
        V[] Clothes(Rig r) => r.Parts.Where(p => p.MaterialGroup == "Outfit").SelectMany(p => p.Vertices).ToArray();
        var clothes = Clothes(s.Rig);
        const string change = "shape-body upper-arm 108% forearm 104% arm-thickness 110% shoulder-blend 100%";
        s.Run(change);
        var fitted = s.Rig;
        Assert.Equal(V.One, s.Scene.Scale("leftUpperArm"));
        Assert.Equal(V.One, s.Scene.Scale("rightUpperArm"));
        Assert.False(clothes.SequenceEqual(Clothes(fitted)));
        var reopened = Scene.Read(s.Scene.Pack());
        Assert.Equal(Scene.ArmFitFormat, reopened.Format);
        Assert.Equal(1.08f, reopened.Design!.Body.HipSpacing);
        Assert.Equal(1f, reopened.Design.Body.ShoulderBlend);
        Assert.Equal(-95f, reopened.Keys[24]["r/leftLowerArm/y"]);
        var restored = reopened.BuildRig();
        restored.Update(reopened);
        Assert.Equal(Clothes(fitted), Clothes(restored));
        foreach (var profile in new[] { ExportProfiles.Unreal, ExportProfiles.Unity })
        {
            var nodes = Mesh.GltfJson(Export.Glb(s.Scene, fitted, profile))["nodes"]!.AsArray();
            foreach (string name in new[] { "leftLowerArm", "rightLowerArm", "leftHand", "rightHand" })
            {
                var node = nodes.Single(n => n!["name"]?.ToString() == profile.Name(name))!;
                Assert.Equal(fitted.Base.Single(b => b.Name == name).Offset.X, node["translation"]![0]!.GetValue<float>(), .00001f);
                Assert.Equal(1f, node["scale"]![0]!.GetValue<float>());
            }
        }
        s.Run(change);
        Assert.Same(fitted, s.Rig);
        s.Run("undo");
        Assert.Equal(before, s.Scene.Pack());
        Assert.Equal(Scene.HipSpacingFormat, s.Scene.Format);
    }
}
