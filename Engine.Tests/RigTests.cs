namespace Studio.Tests;

public class RigTests
{
    [Theory]
    [InlineData("Mira"), InlineData("Nova"), InlineData("Aria"), InlineData("Wren")]
    public void BundledCharactersLoadAndPose(string model)
    {
        var rig = new Rig(model);
        var scene = new Scene { Model = model };
        rig.Update(scene);
        Assert.NotEmpty(rig.Parts);
        Assert.NotEmpty(rig.Bones);
        Assert.Contains("leftHand", rig.World.Keys);
        Assert.All(rig.Parts, part => Assert.All(part.World, v => Assert.True(float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z))));
    }

    [Fact]
    public void MiraHasFullSkeletonAndExpressions()
    {
        var rig = new Rig("Mira");
        rig.Update(new Scene());
        Assert.Equal(55, rig.Bones.Count);
        Assert.Equal(56, rig.Expressions.Length);
    }

    [Theory]
    [InlineData("Mira"), InlineData("Nova"), InlineData("Aria"), InlineData("Wren")]
    public void HairLengthChangesTheHair(string model)
    {
        var rig = new Rig(model);
        var scene = new Scene { Model = model };
        rig.Update(scene);
        float before = rig.Parts.First(p => p.Name == "hair").Vertices.Min(v => v.Y);
        scene.Values["hairLength"] = 1.5f;
        rig.Update(scene);
        Assert.True(rig.Parts.First(p => p.Name == "hair").Vertices.Min(v => v.Y) < before - .025f);
    }

    [Fact]
    public void EveryStarterIsEmbeddedAndOpensAsAProject()
    {
        Assert.Equal(["Mira", "Nova", "Aria", "Wren"], Scene.Starters);
        foreach (string model in Scene.Starters)
        {
            var scene = Scene.Read(new Scene { Model = model }.Pack());
            var rig = new Rig(scene.Model);
            rig.Update(scene);
            Assert.NotEmpty(rig.Parts);
        }
    }

    [Fact]
    public void WrenUsesTheStandardBodySkeletonAndBendsWithIt()
    {
        var aria = new Rig("Aria");
        var wren = new Rig("Wren");
        Assert.Equal(aria.Base.Select(j => (j.Name, j.Parent)), wren.Base.Select(j => (j.Name, j.Parent)));
        var scene = new Scene { Model = "Wren" };
        wren.Update(scene);
        var rest = wren.Parts.SelectMany(p => p.World).ToArray();
        // Every point follows the skeleton fully, and the rest pose matches the file.
        Assert.All(wren.Parts, p => Assert.All(Enumerable.Range(0, p.Vertices.Length), i =>
            Assert.Equal(1, p.Weights[i * 4] + p.Weights[i * 4 + 1] + p.Weights[i * 4 + 2] + p.Weights[i * 4 + 3], .001f)));
        Assert.All(wren.Parts, p => Assert.All(p.World.Zip(p.Vertices), v => Assert.True(V.Distance(v.First, v.Second) < .0001f)));
        float hand = wren.World["rightHand"].Translation.Y;
        scene.Values["r/rightUpperArm/z"] = 65;
        wren.Update(scene);
        Assert.True(wren.World["rightHand"].Translation.Y < hand - .2f, "Arm did not lower");
        var posed = wren.Parts.SelectMany(p => p.World).ToArray();
        Assert.True(rest.Zip(posed).Count(v => V.Distance(v.First, v.Second) > .05f) > 500, "Mesh did not follow the arm");
    }

    [Fact]
    public void SkirtSettingsLeaveWrensTrousersAlone()
    {
        var rig = new Rig("Wren");
        var scene = new Scene { Model = "Wren" };
        rig.Update(scene);
        var before = rig.Parts.First(p => p.Name == "bottom").World.ToArray();
        scene.Values["skirtLength"] = 1.5f; scene.Values["skirtFlare"] = 1.3f;
        rig.Update(scene);
        Assert.Equal(before, rig.Parts.First(p => p.Name == "bottom").World);
        Assert.DoesNotContain(rig.Parts, p => p.Name.StartsWith("bottom") && p.Styled);

        var aria = new Rig("Aria");
        var skirt = new Scene { Model = "Aria" };
        aria.Update(skirt);
        var plain = aria.Parts.First(p => p.Name == "bottom").World.ToArray();
        skirt.Values["skirtFlare"] = 1.3f;
        aria.Update(skirt);
        Assert.NotEqual(plain, aria.Parts.First(p => p.Name == "bottom").World);
    }

    [Fact]
    public void BindingKeepsRestPoseAndBendsWithJoint()
    {
        var scene = new Scene { Model = "Empty" };
        scene.Joints.Add(new("Base", "", new(0, -.18f, 0)));
        scene.Joints.Add(new("Tip", "Base", new(0, .3f, 0)));
        var rig = new Rig("Empty");
        var mesh = Prop.Primitive("Cylinder");
        scene.Props.Add(mesh);
        rig.Update(scene);
        mesh.Skin = Skin.Bind(mesh, rig);
        rig.Update(scene);
        Assert.All(rig.Posed[mesh.Id].Zip(mesh.Points), v => Assert.True(V.Distance(v.First, v.Second) < .00001f));

        scene.Key(0); scene.Values["r/Tip/z"] = 60; scene.Key(24); scene.Seek(24);
        rig.Update(scene);
        Assert.True(V.Distance(mesh.Points[^1], rig.Posed[mesh.Id][^1]) > .05f, "Custom skin did not bend");

        var restored = Scene.Read(scene.Pack());
        rig.Update(restored);
        Assert.True(V.Distance(mesh.Points[^1], rig.Posed[mesh.Id][^1]) > .05f, "Lost skin on save");
    }

    [Fact]
    public void ForgettingAJointInUseIsRefused()
    {
        var scene = new Scene { Model = "Empty" };
        scene.Joints.Add(new("Only", "", default));
        var rig = new Rig("Empty");
        var mesh = Prop.Primitive("Cube");
        scene.Props.Add(mesh);
        rig.Update(scene);
        mesh.Skin = Skin.Bind(mesh, rig);
        Assert.Throws<InvalidOperationException>(() => mesh.Skin.Forget("Only"));
    }

    [Fact]
    public void FittedSkeletonBindsFigureWithoutOverstretching()
    {
        var plan = new Figure();
        var figure = plan.Create();
        var scene = new Scene { Model = "Empty" };
        scene.Props.Add(figure);
        var rig = new Rig("Empty");
        scene.Joints = plan.Skeleton();
        rig.Update(scene);
        figure.Skin = plan.Bind(figure, rig);
        Assert.Equal(18, rig.Bones.Count);
        Assert.Equal(figure.Points.Count, figure.Skin.Weights.Count);
        figure.Check();

        scene.Values["r/leftUpperLeg/x"] = 45;
        rig.Update(scene);
        var bent = rig.Posed[figure.Id];
        int stretched = 0;
        foreach (var f in figure.Faces)
            for (int i = 0; i < f.Length; i++)
            {
                int a = f[i], b = f[(i + 1) % f.Length];
                if (V.Distance(bent[a], bent[b]) > 3 * V.Distance(figure.Points[a], figure.Points[b])) stretched++;
            }
        Assert.Equal(0, stretched);
    }
}
