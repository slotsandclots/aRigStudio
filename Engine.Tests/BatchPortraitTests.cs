namespace Studio.Tests;

public class BatchPortraitTests
{
    [Fact]
    public void FigureEditsUndoOneLineAtATime()
    {
        var s = new Session();
        s.Run("figure height 1.76 head 95% waist 0.92 hips 1.1");
        var body = Assert.Single(s.Scene.Props);
        Assert.Equal(new Figure(1.76f, .95f) { Waist = .92f, Hips = 1.1f }, body.Blueprint);
        var original = body.Points.ToArray();
        s.Run("shape jaw -0.4 cheeks 0.2");
        Assert.False(original.SequenceEqual(body.Points));
        s.Run("paint color #357ED6 eye-width 105% smile 0.7");
        Assert.Throws<InvalidOperationException>(() => s.Run("paint smile 0.3 iris 9"));
        Assert.Equal(.7f, body.Paint.Smile);
        s.Run("fit");
        Assert.NotNull(body.Skin);
        Assert.Throws<InvalidOperationException>(() => s.Run("fit"));
        s.Run("undo");
        Assert.Empty(s.Rig.Bones);
        Assert.Null(s.Scene.Props[0].Skin);
        s.Run("undo");
        Assert.Equal(new FacePaint(), s.Scene.Props[0].Paint);
        Assert.Equal(-.4f, s.Scene.Props[0].Portrait!.Jaw);
        s.Run("undo");
        Assert.True(original.SequenceEqual(s.Scene.Props[0].Points));
        s.Run("undo");
        Assert.Empty(s.Scene.Props);
    }

    [Fact]
    public void FittedPortraitSurvivesSaveOpenAndExport()
    {
        var folder = Directory.CreateTempSubdirectory("arig-portrait-");
        try
        {
            var s = new Session { Folder = folder.FullName };
            s.Run("figure");
            s.Run("fit");
            s.Run("turn head 0 20 0");
            s.Run("key");
            s.Run("shape nose 0.35 lips 0.2");
            s.Run("paint pupil slit color #357ED6");
            s.Run("paint brow 0.4 part 0.3");
            s.Run("save portrait.arig");
            var loaded = new Session { Folder = folder.FullName };
            loaded.Run("open portrait.arig");
            var body = Assert.Single(loaded.Scene.Props);
            Assert.Equal(new FaceShape(Nose: .35f, Lips: .2f), body.Portrait);
            Assert.Equal(new FacePaint(Brow: .4f, Part: .3f, Color: 0x357ED6, Slit: true), body.Paint);
            Assert.Equal(20f, loaded.Scene.Keys[0]["r/head/y"]);
            Assert.Equal(body.Points.Count, body.Skin!.Weights.Count);
            loaded.Run("export portrait.glb");
            var glb = Mesh.GltfJson(File.ReadAllBytes(Path.Combine(folder.FullName, "portrait.glb")));
            Assert.Equal("image/png", glb["images"]![0]!["mimeType"]!.ToString());
            Assert.NotEmpty(glb["skins"]![0]!["joints"]!.AsArray());
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void LegacyFigureIsNeverSilentlyUpgraded()
    {
        var s = new Session();
        var body = new Prop { Blueprint = new Figure(), Points = [V.Zero, V.UnitX, V.UnitY], Faces = [[0, 1, 2]] };
        s.Scene.Props.Add(body);
        s.Rig.Update(s.Scene);
        string original = s.Scene.Pack();
        foreach (var command in new[] { "fit", "shape jaw 0.2", "paint smile 1", "figure hips 4" })
            Assert.Throws<InvalidOperationException>(() => s.Run(command));
        Assert.Equal(original, s.Scene.Pack());
        s.Run("figure");
        s.Run("undo");
        Assert.Equal(original, s.Scene.Pack());
    }
}
