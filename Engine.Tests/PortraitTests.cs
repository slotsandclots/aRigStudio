namespace Studio.Tests;

[Trait("Category", "Slow")]
public class PortraitTests
{
    [Fact]
    public void ResetAfterRefinementPreservesTheHandSculpt()
    {
        var plan = new Figure();
        var body = plan.Create();
        int cheek = body.FaceAnchors!.FindIndex(v => v.X > .06f && v.Y > -.05f && v.Z > .08f);
        body.Points[cheek] += new V(.005f, 0, .006f);
        var scene = new Scene { Model = "Empty", Props = [body] };
        var original = Scene.Read(scene.Pack()).Props.Single();
        body.ShapeFace(new(-.55f, .6f, .4f, .9f, -.5f));
        body.Paint = new(Iris: .8f, Tilt: .65f, Slit: true, Part: .3f);
        body.Subdivide();
        original.Subdivide();
        var loaded = Scene.Read(scene.Pack()).Props.Single();
        Assert.Equal(body.Portrait, loaded.Portrait);
        Assert.Equal(body.Paint, loaded.Paint);
        Assert.Equal(body.FaceAnchors, loaded.FaceAnchors);
        loaded.ShapeFace(new());
        Assert.Equal(original.Points.Count, loaded.Points.Count);
        Assert.True(loaded.Points.Zip(original.Points).Max(t => V.Distance(t.First, t.Second)) < .00001f);
    }

    [Theory]
    [InlineData(.82f)]
    [InlineData(1f)]
    [InlineData(1.4f)]
    public void FacialFeaturesMoveWithHeadAndDetachedProfileKeepsItsDirection(float size)
    {
        var plan = new Figure(Head: size);
        var body = plan.Create();
        var scene = new Scene { Model = "Empty", Props = [body], Joints = plan.Skeleton() };
        var rig = new Rig("Empty");
        rig.Update(scene);
        body.Skin = plan.Bind(body, rig);
        scene.Values["r/head/y"] = 55;
        rig.Update(scene);
        int head = Array.IndexOf(body.Skin.Names, "head");
        M turn = body.Skin.Inverse[head] * rig.World["head"];
        int samples = 0;
        for (int i = 0; i < body.Points.Count; i++)
        {
            V v = body.FaceAnchors![i];
            if (v.Z < .095f || v.Y < -.108f || v.Y > .028f) continue;
            samples++;
            Assert.True(V.Distance(V.Transform(body.Points[i], turn), rig.Posed[body.Id][i]) < .00001f);
        }
        Assert.True(samples > 20);
        body.Detach(rig);
        var before = body.Points.ToArray();
        body.ShapeFace(new(Nose: 1));
        V delta = body.Points.Zip(before).Select(t => t.First - t.Second).MaxBy(d => d.Length());
        Assert.True(delta.Length() > .004f);
        Assert.True(V.Dot(V.Normalize(delta), V.Normalize(V.TransformNormal(V.UnitZ, turn))) > .9999f);
    }

    [Fact]
    public void PaintTracksTheMeshAndCanBeHiddenWithoutLosingSettings()
    {
        var body = new Figure().Create();
        var uv = body.PortraitSurface(0xeca283)!.Uv.ToArray();
        body.ShapeFace(new(1, 1, 1, 1, 1));
        body.Points[0] += V.UnitX * .01f;
        Assert.Equal(uv, body.PortraitSurface(0xeca283)!.Uv);
        body.Extrude(0, .001f, .2f);
        body.Check();
        Assert.Equal(body.Points.Count, body.PortraitSurface(0xeca283)!.Uv.Length);
        body.Paint = new(Visible: false, Color: 0x1166aa);
        var scene = new Scene { Model = "Empty", Props = [body] };
        var loaded = Scene.Read(scene.Pack()).Props.Single();
        Assert.Null(loaded.PortraitSurface(0xeca283));
        Assert.Equal(body.Paint.Color, loaded.Paint.Color);
        var g = Mesh.GltfJson(Export.Glb(scene, new Rig("Empty")));
        Assert.Null(g["meshes"]![0]!["primitives"]![0]!["attributes"]!["TEXCOORD_0"]);
        loaded.FaceAnchors!.RemoveAt(0);
        Assert.Throws<InvalidDataException>(loaded.Check);
    }

    [Fact]
    public void LegacyFigureKeepsItsSurfaceUntilExplicitlyUpgraded()
    {
        var old = Scene.Read("""{"Model":"Empty","Props":[{"Blueprint":{},"Points":[{"X":0},{"X":1},{"Y":1}],"Faces":[[0,1,2]]}]}""");
        var body = old.Props.Single();
        Assert.Null(body.PortraitSurface(0xeeeeee));
        var points = body.Points.ToArray();
        body.InitializePortrait();
        Assert.Equal(points, body.Points);
        Assert.NotNull(body.PortraitSurface(0xeeeeee));
    }
}
