namespace Studio.Tests;

[Trait("Category", "Slow")]
public class BatchHairTests
{
    [Fact]
    public void StyleEditsAreAtomicAndVisibilityIsReversible()
    {
        var s = new Session();
        s.Run("figure");
        var body = Assert.Single(s.Scene.Props);
        Assert.Null(body.Hair);
        s.Run("hair length 0.66 fringe 95% sweep -1 volume 1.22 curl 0 colour #1256AB tips #FFEEAA");
        var style = new HairStyle(.66f, .95f, -1, 1.22f, 0, 0x1256AB, 0xFFEEAA);
        Assert.Equal(style, body.Hair);
        s.Run("hair off");
        Assert.Null(body.BuildHair());
        s.Run("hair curl 80%");
        Assert.Equal(style with { Visible = false, Curl = .8f }, body.Hair);
        s.Run("hair on");
        Assert.Equal(style with { Curl = .8f }, body.Hair);
        s.Run("hair clear");
        Assert.Null(body.Hair);
        s.Run("hair on");
        Assert.Equal(new HairStyle(), body.Hair);
        s.Run("undo 5");
        Assert.Equal(style, s.Scene.Props[0].Hair);
        foreach (string bad in new[] { "length 0.67", "fringe 0.64", "sweep -2", "volume 0.84",
                     "curl 1.1", "color #xyz", "tips 123", "unknown 1", "length" })
            Assert.Throws<InvalidOperationException>(() => s.Run("hair curl 0.4 " + bad));
        Assert.Equal(style, s.Scene.Props[0].Hair);
        s.Run("undo");
        Assert.Null(s.Scene.Props[0].Hair);
    }

    [Fact]
    public void RequiresOneGeneratedPortrait()
    {
        var s = new Session();
        s.Run("new Mira");
        Assert.Throws<InvalidOperationException>(() => s.Run("hair on"));
        s.Run("new Empty");
        s.Scene.Props.Add(Prop.Primitive("Cube"));
        Assert.Throws<InvalidOperationException>(() => s.Run("hair on"));
        Assert.Null(s.Scene.Props[0].Hair);
        s.Scene.Props.Add(new Figure().Create(true));
        // A cube or landscape is unambiguous. Only the figure should get hair.
        s.Run("hair on");
        Assert.Null(s.Scene.Props[0].Hair);
        Assert.NotNull(s.Scene.Props[1].Hair);
        s.Scene.Props.Add(new Figure().Create(true));
        Assert.Throws<InvalidOperationException>(() => s.Run("hair on"));
        Assert.Null(s.Scene.Props[2].Hair);
    }

    [Fact]
    public void FittedStyleSurvivesSaveAndAppearsInExportOnlyWhenVisible()
    {
        var folder = Directory.CreateTempSubdirectory("arig-hair-");
        try
        {
            var s = new Session { Folder = folder.FullName };
            s.Run("figure");
            s.Run("hair length 0.5 color #00FF00 tips #00FF00");
            s.Run("fit");
            s.Run("turn head 0 30 12");
            s.Run("save styled.arig");
            s.Run("open styled.arig");
            var body = Assert.Single(s.Scene.Props);
            Assert.Equal(.5f, body.Hair!.Length);
            Assert.Contains(Sheet.Picture(s.Scene, s.Rig, "face", 240, 320), Green);
            int MeshCount()
            {
                s.Run("export styled.glb");
                var glb = Mesh.GltfJson(File.ReadAllBytes(Path.Combine(folder.FullName, "styled.glb")));
                return glb["meshes"]!.AsArray().Count;
            }
            Assert.Equal(2, MeshCount());
            s.Run("hair off");
            Assert.Equal(1, MeshCount());
            Assert.Single(s.Scene.Props);
        }
        finally { folder.Delete(true); }
    }

    static bool Green(int pixel) => (pixel >> 8 & 255) > (pixel >> 16 & 255) + 50;

    [Fact]
    public void TranslatedHeadFitsLongHairButKeepsFaceClose()
    {
        var s = new Session();
        var head = new Figure().Create(true);
        s.Scene.Props.Add(head);
        s.Scene.Colors[head.Id] = "F7CDBB";
        s.Scene.Values[$"t/{head.Id}/x"] = 2;
        s.Rig.Update(s.Scene);
        s.Run("hair length 0.66 volume 1.22 color #00FF00 tips #00FF00");
        const int w = 320, h = 320;
        int[] Picture(string view) => Sheet.Picture(s.Scene, s.Rig, view, w, h);
        var full = Picture("front");
        var close = Picture("face");
        Assert.Contains(close, Green);
        Assert.DoesNotContain(close.Take(w * 5), Green);
        Assert.Contains(full, Green);
        static int Skin(int[] pixels) => pixels.Count(p => (p >> 16 & 255) > (p >> 8 & 255) + 15);
        Assert.True(Skin(close) > 2 * Skin(full), "The face view should crop long ends.");

        var sheet = Sheet.Turnaround(s.Scene, s.Rig, h);
        int width = sheet.w / 4;
        for (int i = 0; i < Sheet.Views.Length; i++)
        {
            bool found = false;
            for (int y = 0; y < h; y++)
            for (int x = 0; x < width; x++)
            {
                if (!Green(sheet.rgb[(i / 4 * h + y) * sheet.w + i % 4 * width + x])) continue;
                found = true;
                Assert.True(y >= 34 && (Sheet.Views[i].Name == "face" ||
                    (x >= 5 && x < width - 5 && y < h - 5)), Sheet.Views[i].Name);
            }
            Assert.True(found, Sheet.Views[i].Name);
        }
        Assert.Single(s.Scene.Props);
        Assert.Single(s.Rig.Posed);
    }
}
