namespace Studio.Tests;

public class HourglassTests
{
    static Surface Skin(Rig rig) => rig.Parts.Single(p => p.Name == "skin_body");

    [Theory]
    [InlineData("celeste")]
    [InlineData("nyx")]
    [InlineData("vesper")]
    [InlineData("lyra")]
    public void ProfileReshapesTheRestMeshWithoutTurningFacesInsideOut(string name)
    {
        var body = CharacterRecipe.Load(CharacterRecipe.FindPath(name)).Body;
        Rig Build(float strength)
        {
            body.Hourglass = strength;
            return VrmLoader.LoadBase(body);
        }
        var original = Build(0);
        // A nonzero blend activates local subdivision. Sample the same topology
        // at negligible displacement for a one-to-one face comparison.
        var before = Skin(Build(float.Epsilon));
        var soft = Build(.5f);
        var full = Build(1);
        var after = Skin(full);
        Assert.True(after.Indices.Length > Skin(original).Indices.Length);
        Assert.Equal(before.Indices, after.Indices);
        var a = BodyMetrics.Measure(original);
        var b = BodyMetrics.Measure(soft, .5f);
        var c = BodyMetrics.Measure(full, 1f);
        Assert.True(a.BustPeakZ < b.BustPeakZ && b.BustPeakZ < c.BustPeakZ);
        Assert.True(a.WaistRadiusX > b.WaistRadiusX && b.WaistRadiusX > c.WaistRadiusX);
        Assert.True(a.HipRadiusX < b.HipRadiusX && b.HipRadiusX < c.HipRadiusX);
        float legY = float.Lerp(full.Rest["leftUpperLeg"].Y, full.Rest["leftLowerLeg"].Y, .3f);
        float Width(Surface skin) => skin.Vertices.Where(v => Math.Abs(v.Y - legY) < .02f).Max(v => v.X);
        Assert.True(Width(after) > Width(before) + .015f);
        foreach (string joint in new[] { "head", "leftHand", "rightHand", "leftFoot", "rightFoot" })
            Assert.True(V.Distance(original.Rest[joint], full.Rest[joint]) < .00001f);
        foreach (int i in after.Indices.Distinct())
        {
            float total = 0;
            for (int k = i * 4; k < i * 4 + 4; k++) total += after.Weights[k];
            Assert.Equal(1f, total, .0001f);
        }
        for (int i = 0; i < before.Indices.Length; i += 3)
        {
            int p = before.Indices[i], q = before.Indices[i + 1], r = before.Indices[i + 2];
            V Face(V[] v) => V.Cross(v[q] - v[p], v[r] - v[p]);
            V normal = Face(before.Vertices);
            if (normal.LengthSquared() > 1e-14f)
                Assert.True(V.Dot(normal, Face(after.Vertices)) > 0, $"Triangle {i / 3} reversed");
        }
    }

    [Fact]
    public void RefitRebuildsClothesAndJointsAndPreservesAnimation()
    {
        var s = new Session();
        s.Run("recipe celeste");
        s.Run("pose relax");
        s.Run("key 0");
        var original = s.Rig;
        string before = s.Scene.Pack();
        V[] Outfit(Rig rig) => rig.Parts.Where(p => p.MaterialGroup == "Outfit").SelectMany(p => p.Vertices).ToArray();
        s.Run("shape-body hourglass 100%");
        var full = s.Rig;
        Assert.False(Outfit(original).SequenceEqual(Outfit(full)));
        foreach (string side in new[] { "left", "right" })
        {
            string hip = side + "UpperLeg", bust = side + "Bust";
            Assert.True(Math.Abs(full.Rest[hip].X) > Math.Abs(original.Rest[hip].X));
            Assert.True(full.Rest[bust].Z > original.Rest[bust].Z);
            Assert.Contains(s.Scene.Colliders!, c => c.Bone == hip);
            int bone = full.Base.FindIndex(j => j.Name == bust);
            Assert.Contains(full.Parts, p => p.MaterialGroup == "Outfit" && p.Bones.Contains((ushort)bone));
        }
        var saved = Scene.Read(s.Scene.Pack());
        Assert.Equal(Scene.HourglassFormat, saved.Format);
        Assert.Equal(1f, saved.Design!.Body.Hourglass);
        Assert.Contains(0, saved.Keys.Keys);
        var reopened = saved.BuildRig();
        reopened.Update(saved);
        Assert.Equal(Outfit(full), Outfit(reopened));
        s.Run("shape-body hourglass 1");
        Assert.Same(full, s.Rig);
        s.Run("undo");
        Assert.Equal(before, s.Scene.Pack());
        var feet = new[] { "leftFoot", "rightFoot" }.ToDictionary(n => n, n => full.World[n].Translation);
        s.Run("shape-body hourglass 1");
        s.Run("lower-hips 12");
        foreach (var (name, position) in feet)
            Assert.True(V.Distance(position, s.Rig.World[name].Translation) < .0001f);
    }

    [Fact]
    public void OlderProjectsAndInvalidEditsLeaveTheBaseIntact()
    {
        var s = new Session();
        s.Run("recipe celeste");
        var original = s.Rig;
        var old = JsonNode.Parse(s.Scene.Pack())!;
        var body = old["Design"]!["Body"]!.AsObject();
        body.Remove("Hourglass");
        Assert.Equal(0f, Scene.Read(old.ToJsonString()).Design!.Body.Hourglass);
        body["Hourglass"] = 2;
        Assert.Throws<InvalidDataException>(() => Scene.Read(old.ToJsonString()));
        foreach (string edit in new[] { "waist .95 hourglass -1", "hourglass 101%", "hourglass .2 hourglass 1" })
            Assert.Throws<InvalidOperationException>(() => s.Run("shape-body " + edit));
        Assert.Same(original, s.Rig);
        s.Run("shape-body hourglass .5");
        s.Run("shape-body hourglass 0");
        Assert.Equal(old["Format"]!.GetValue<int>(), Scene.Read(s.Scene.Pack()).Format);
        Assert.Equal(Skin(original).Vertices, Skin(s.Rig).Vertices);
        s.Run("recipe base-male-average");
        Assert.Throws<InvalidOperationException>(() => s.Run("shape-body hourglass 1"));
    }
}
