namespace Studio.Tests;

public class SceneLightingTests
{
    [Theory]
    [InlineData(RenderLook.Classic)]
    [InlineData(RenderLook.Soft)]
    public void ReopenedSceneUsesTheSelectedLightOnAPlainObject(RenderLook look)
    {
        var scene = new Scene
        {
            Model = "Empty",
            Props = [Prop.Primitive("Cube")],
            Render = new() { Look = look, Light = LightPreset.GoldenHour, LightAzimuth = -45 }
        };
        var reopened = Scene.Read(scene.Pack());
        var settings = Assert.IsType<RenderSettings>(reopened.Render);
        Assert.Equal(LightPreset.GoldenHour, settings.Light);
        Assert.Equal(-45f, settings.LightAzimuth);

        var rig = new Rig("Empty");
        rig.Update(reopened);
        var painter = new Painter { Center = V.Zero, Spin = 0, Tilt = 0, Grid = false, Zoom = 3 };
        painter.Draw(reopened, rig, 96, 96);
        Assert.Equal(reopened.Props.Single().Id, painter.Pick(48, 48).id);
        int golden = painter.Rgb[48 * 96 + 48];
        settings.Light = LightPreset.BlueHour;
        painter.Draw(reopened, rig, 96, 96);
        Assert.NotEqual(golden, painter.Rgb[48 * 96 + 48]);
    }

    [Theory]
    [InlineData(RenderLook.Classic, false)]
    [InlineData(RenderLook.Classic, true)]
    [InlineData(RenderLook.Anime, false)]
    [InlineData(RenderLook.Soft, false)]
    public void RotatingLightDimsTheFrontOfAPlainCube(RenderLook look, bool smooth)
    {
        var cube = Prop.Primitive("Cube");
        cube.Smooth = smooth;
        var scene = new Scene { Model = "Empty", Props = [cube], Render = new() { Look = look, Outlines = false } };
        var rig = new Rig("Empty");
        rig.Update(scene);
        var painter = new Painter { Center = V.Zero, Spin = 0, Tilt = 0, Grid = false, Zoom = 3 };

        int FrontBrightness(float angle)
        {
            scene.Render.LightAzimuth = angle;
            painter.Draw(scene, rig, 96, 96);
            Assert.Equal(cube.Id, painter.Pick(48, 48).id);
            int color = painter.Rgb[48 * 96 + 48];
            return ((color >> 16) & 255) + ((color >> 8) & 255) + (color & 255);
        }

        int front = FrontBrightness(0);
        int back = FrontBrightness(180);
        Assert.True(front > back + 30, $"{look} cube brightness was {front} at 0° and {back} at 180°");
        Assert.Equal(front, FrontBrightness(0));
    }
}
