namespace Studio.Tests;

public class HipSpacingTests
{
    [Theory]
    [InlineData("female", .85f, .90f)]
    [InlineData("female", 1.20f, 1.25f)]
    [InlineData("male", 1.20f, 1f)]
    public void PivotsAndSkinMoveTogetherWithoutMovingTheKnees(string form, float spacing, float length)
    {
        var body = new BodySpec { Form = form, LegLength = length, Hips = 1.18f, Thighs = 1.12f };
        var original = VrmLoader.LoadBase(body);
        body.HipSpacing = spacing;
        var fitted = VrmLoader.LoadBase(body);
        Surface Skin(Rig rig) => rig.Parts.Single(p => p.Name == "skin_body");
        var before = Skin(original);
        var after = Skin(fitted);
        Assert.Equal(before.Indices, after.Indices);
        Assert.Equal(before.Bones, after.Bones);
        Assert.Equal(before.Weights, after.Weights);
        foreach (string side in new[] { "left", "right" })
        {
            string joint = side + "UpperLeg";
            V old = original.Rest[joint], hip = fitted.Rest[joint];
            float shift = (old.X - original.Rest["hips"].X) * (spacing - 1);
            Assert.Equal(old.X + shift, hip.X, .00001f);
            Assert.True(Math.Abs(shift) > .005f);
            foreach (string bone in new[] { "LowerLeg", "Foot", "Toes" })
                Assert.True(V.Distance(original.Rest[side + bone], fitted.Rest[side + bone]) < .00001f);

            // Just below the pivot the outer surface follows the socket. Above it the
            // shift already tapers towards the waist, especially on short torsos.
            var outer = before.Indices.Distinct().Where(i =>
                before.Vertices[i].X / old.X > 1 && hip.Y - before.Vertices[i].Y is >= 0 and < .045f).ToArray();
            Assert.NotEmpty(outer);
            Assert.All(outer, i => Assert.Equal(shift, after.Vertices[i].X - before.Vertices[i].X, .001f));

            var scene = new Scene { Model = "Empty" };
            scene.Values[$"r/{joint}/z"] = 30;
            fitted.Update(scene);
            var expected = hip + V.Transform(fitted.Rest[side + "LowerLeg"] - hip, M.CreateRotationZ(MathF.PI / 6));
            Assert.True(V.Distance(expected, fitted.World[side + "LowerLeg"].Translation) < .0001f);
        }
        foreach (int i in before.Indices.Distinct())
        {
            V p = before.Vertices[i], q = after.Vertices[i];
            if (p.Y <= original.Rest["leftLowerLeg"].Y || p.Y >= original.Rest["spine"].Y)
                Assert.Equal(p, q);
            Assert.Equal(p.Y, q.Y);
            Assert.Equal(p.Z, q.Z);
            Assert.Equal(Math.Sign(p.X), Math.Sign(q.X));
        }
        for (int t = 0; t < before.Indices.Length; t += 3)
        {
            int a = before.Indices[t], b = before.Indices[t + 1], c = before.Indices[t + 2];
            V Face(V[] v) => V.Cross(v[b] - v[a], v[c] - v[a]);
            V normal = Face(before.Vertices);
            if (normal.LengthSquared() > 1e-14f)
                Assert.True(V.Dot(normal, Face(after.Vertices)) > 0, $"Triangle {t / 3} flipped");
        }
    }

    [Fact]
    public void RefitPreservesMotionRebuildsClothesAndUndoesInOneStep()
    {
        var s = new Session();
        s.Run("recipe vesper");
        s.Run("showcase-anim");
        s.Run("frame 24");
        s.Scene.Values["hips"] = 1.1f;
        s.Scene.Values["s/leftUpperLeg/x"] = 1.08f;
        s.Scene.Values["chest"] = .98f;
        string before = s.Scene.Pack();
        var keys = System.Text.Json.JsonSerializer.Serialize(s.Scene.Keys);
        V[] Clothes(Rig rig) => rig.Parts.Where(p => p.MaterialGroup == "Outfit").SelectMany(p => p.Vertices).ToArray();
        var outfit = Clothes(s.Rig);
        const string edit = "shape-body shoulders .94 waist .90 hips 1.14 hip-spacing 112% thighs 1.12 seat 1.15";
        s.Run(edit);
        Assert.False(s.Scene.Values.ContainsKey("hips"));
        Assert.False(s.Scene.Values.ContainsKey("s/leftUpperLeg/x"));
        Assert.Equal(.98f, s.Scene.Values["chest"]);
        var fitted = s.Rig;
        Assert.False(outfit.SequenceEqual(Clothes(fitted)));
        var saved = Scene.Read(s.Scene.Pack());
        Assert.Equal(Scene.HipSpacingFormat, saved.Format);
        Assert.Equal(1.12f, saved.Design!.Body.HipSpacing);
        Assert.Equal(1.15f, saved.Design.Body.Glutes);
        Assert.Equal(24, saved.Playhead);
        Assert.Equal(keys, System.Text.Json.JsonSerializer.Serialize(saved.Keys));
        var reopened = saved.BuildRig();
        reopened.Update(saved);
        Assert.Equal(fitted.Rest["leftUpperLeg"], reopened.Rest["leftUpperLeg"]);
        Assert.Equal(Clothes(fitted), Clothes(reopened));
        s.Run(edit);
        Assert.Same(fitted, s.Rig);
        s.Run("undo");
        Assert.Equal(before, s.Scene.Pack());
    }

    [Fact]
    public void SpacingIsOptionalAtomicAndReachesBothExportProfiles()
    {
        var s = new Session();
        s.Run("recipe vesper");
        var old = JsonNode.Parse(s.Scene.Pack())!;
        old["Design"]!["Body"]!.AsObject().Remove("HipSpacing");
        Assert.Equal(1f, Scene.Read(old.ToJsonString()).Design!.Body.HipSpacing);
        var original = s.Rig;
        foreach (string invalid in new[] { "waist .95 hip-spacing .84", "hip-spacing 1.21", "hipSpacing 1 hip-spacing 1.1", "hips NaN", "build .2" })
            Assert.Throws<InvalidOperationException>(() => s.Run("shape-body " + invalid));
        Assert.Same(original, s.Rig);
        s.Run("shape-body hip-spacing 1.2");
        foreach (string side in new[] { "left", "right" })
        {
            var collider = s.Scene.Colliders!.Single(c => c.Bone == side + "UpperLeg");
            var thigh = s.Rig.Rest[side + "LowerLeg"] - s.Rig.Rest[side + "UpperLeg"];
            Assert.True(collider.IsCapsule);
            Assert.True(V.Distance(collider.Offset, thigh * .14f) < .00001f);
            Assert.True(V.Distance(collider.Tail!.Value, thigh * .88f) < .00001f);
        }
        foreach (var profile in new[] { ExportProfiles.Unreal, ExportProfiles.Unity })
        {
            var nodes = Mesh.GltfJson(Export.Glb(s.Scene, s.Rig, profile))["nodes"]!.AsArray();
            foreach (string name in new[] { "leftUpperLeg", "rightUpperLeg", "leftLowerLeg", "rightLowerLeg" })
            {
                var node = nodes.Single(n => n!["name"]?.ToString() == profile.Name(name))!;
                float x = s.Rig.Base.Single(j => j.Name == name).Offset.X;
                Assert.Equal(x, node["translation"]![0]!.GetValue<float>(), .00001f);
            }
        }
        var feet = new[] { "leftFoot", "rightFoot" }.ToDictionary(n => n, n => s.Rig.World[n].Translation);
        s.Run("lower-hips 12");
        foreach (var (name, position) in feet)
            Assert.True(V.Distance(position, s.Rig.World[name].Translation) < .0001f);
        s.Run("shape-body hip-spacing 1");
        Assert.Equal(old["Format"]!.GetValue<int>(), Scene.Read(s.Scene.Pack()).Format);
        Assert.Equal(original.Rest["leftUpperLeg"], s.Rig.Rest["leftUpperLeg"]);
    }
}
