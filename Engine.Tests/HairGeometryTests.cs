namespace Studio.Tests;

[Trait("Category", "Slow")]
public class HairGeometryTests
{
    [Theory]
    [InlineData(.85f, 1f)]
    [InlineData(1.22f, -1f)]
    public void ShortFringeLeavesForeheadOpenAndCoversCrown(float volume, float sweep)
    {
        var head = new Figure().Create(true);
        head.Hair = new(Fringe: .65f, Volume: volume, Sweep: sweep);
        var scene = new Scene { Model = "Empty", Props = [head] };
        var rig = new Rig("Empty");
        rig.Update(scene);
        var view = new Painter { Spin = 0, Tilt = 0, Center = V.Zero, Zoom = 4.5f, Grid = false };
        view.Draw(scene, rig, 400, 400);
        // Test the visible surface between locks, independent of dye and lighting.
        int Face(float x, float y)
        {
            var pixel = view.Project(new(x, y, 0));
            return view.Pick((int)pixel.X, (int)pixel.Y).face;
        }
        for (int mm = -40; mm <= 40; mm++)
        {
            Assert.True(Face(mm * .001f, .06f) >= 0);
            Assert.Equal(-2, Face(mm * .001f, .12f));
        }
        view.Tilt = MathF.PI / 2;
        view.Draw(scene, rig, 400, 400);
        for (int x = 140; x <= 260; x += 3)
        for (int y = 140; y <= 260; y += 3)
            Assert.Equal(-2, view.Pick(x, y).face);
    }

    [Theory]
    [InlineData(.82f)]
    [InlineData(1.4f)]
    public void HairKeepsItsWorldPositionWhenDetachedFromTurnedHead(float size)
    {
        var plan = new Figure(Head: size);
        var body = plan.Create();
        body.Hair = new(Length: .6f, Sweep: -.55f);
        var scene = new Scene { Model = "Empty", Props = [body], Joints = plan.Skeleton() };
        var rig = new Rig("Empty");
        rig.Update(scene);
        body.Skin = plan.Bind(body, rig);
        scene.Values["t/hips/x"] = .32f;
        scene.Values["r/head/y"] = 40;
        scene.Values["r/head/z"] = -12;
        rig.Update(scene);
        var turn = body.Skin.Inverse[Array.IndexOf(body.Skin.Names, "head")] * rig.World["head"];
        var fitted = body.BuildHair()!.Value.Mesh;
        body.Detach(rig);
        rig.Update(scene);
        var detached = body.BuildHair()!.Value.Mesh;
        Assert.Null(detached.Skin);
        Assert.Equal(body.Id, detached.Parent);
        Assert.Equal(fitted.Points.Count, detached.Points.Count);
        var transform = body.HairTransform(rig);
        for (int i = 0; i < fitted.Points.Count; i++)
            Assert.True(V.Distance(V.Transform(fitted.Points[i], turn),
                V.Transform(detached.Points[i], transform)) < .00001f);
    }
}
