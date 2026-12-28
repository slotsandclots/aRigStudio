namespace Studio.Tests;

// The no-mouse mode: instruction files, pictures and turnaround sheets (Batch.cs and Picture.cs).
[Trait("Category", "Slow")]
public class NoMouseTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "arig-" + Guid.NewGuid().ToString("N"));
    public NoMouseTests() => Directory.CreateDirectory(folder);
    public void Dispose() => Directory.Delete(folder, true);
    Session Start(params string[] lines)
    {
        var session = new Session { Folder = folder };
        foreach (string line in lines) session.Run(line);
        return session;
    }
    static int Background(int y, int h) { int c = 37 + (int)(15f * y / h); return (c << 16) + ((c + 4) << 8) + c + 13; }

    [Fact]
    public void AChangeToMiraShowsOnTheSheetAndUndoPutsItBack()
    {
        var session = Start("new Mira");
        string start = session.Scene.Pack();
        session.Run("sheet before.png");
        session.Run("set hairLength 1.6");
        session.Run("color hair #3366FF");
        session.Run("face Joy 0.8");
        session.Run("sheet after.png");
        Assert.Equal(1.6f, session.Scene.Get("hairLength"));
        Assert.Equal("3366FF", session.Scene.Colors["hair"]);
        Assert.Equal(.8f, session.Scene.Get("f/ALL_Joy"));
        var before = Png.Read(File.ReadAllBytes(Path.Combine(folder, "before.png")));
        var after = Png.Read(File.ReadAllBytes(Path.Combine(folder, "after.png")));
        Assert.Equal((1728, 1440), (before.w, before.h));
        Assert.Equal((1728, 1440), (after.w, after.h));
        Assert.True(before.pixels.Zip(after.pixels).Count(p => p.First != p.Second) > 5000, "The change did not show on the sheet");

        session.Run("undo 3");
        Assert.Equal(start, session.Scene.Pack());
        session.Run("sheet undone.png");
        var undone = Png.Read(File.ReadAllBytes(Path.Combine(folder, "undone.png")));
        Assert.Equal(before.pixels, undone.pixels);
    }

    [Theory]
    [InlineData("Mira"), InlineData("Nova"), InlineData("Aria"), InlineData("Wren")]
    public void EveryViewShowsTheWholeCharacter(string model)
    {
        var session = Start("new " + model);
        foreach (var view in Sheet.Views)
        {
            const int w = 300, h = 400;
            var picture = Sheet.Picture(session.Scene, session.Rig, view.Name, w, h);
            int drawn = 0, edge = 0;
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
            {
                if (picture[y * w + x] == Background(y, h)) continue;
                drawn++;
                if (x < 4 || y < 4 || x >= w - 4 || y >= h - 4) edge++;
            }
            Assert.True(drawn > w * h / 50, $"{model} is missing from the {view.Name} view");
            // Only the face close-up may run off the picture.
            if (view.Name != "face") Assert.True(edge == 0, $"{model} is cut off in the {view.Name} view");
        }
    }

    [Fact]
    public void SidesAreNamedFromTheCharactersPointOfView()
    {
        V Seen(string view, V direction)
        {
            var v = Sheet.Views.First(x => x.Name == view);
            return V.TransformNormal(direction, Painter.Camera(v.Spin, v.Tilt));
        }
        // Z is towards the viewer. The character faces +Z and her left is +X.
        Assert.True(Seen("front", V.UnitZ).Z > .99f);
        Assert.True(Seen("back", -V.UnitZ).Z > .99f);
        Assert.True(Seen("left", V.UnitX).Z > .99f);
        Assert.True(Seen("right", -V.UnitX).Z > .99f);
        Assert.True(Seen("above", V.UnitY).Z > .99f);
        Assert.True(Seen("below", -V.UnitY).Z > .99f);
    }

    [Fact]
    public void PicturesSurviveSavingAndReading()
    {
        var pixels = Enumerable.Range(0, 37 * 23).Select(i => (i * 7919) & 0xffffff).ToArray();
        var read = Png.Read(Png.Write(pixels, 37, 23));
        Assert.Equal((37, 23), (read.w, read.h));
        Assert.Equal(pixels.Select(p => p | unchecked((int)0xff000000)), read.pixels);
        Assert.Throws<InvalidDataException>(() => Png.Read(new byte[40]));
    }

    [Theory]
    [InlineData("Mira"), InlineData("Nova"), InlineData("Aria")]
    public void CharacterTexturesAreRead(string model)
    {
        var rig = new Rig(model);
        var textured = rig.Parts.Where(p => p.Uv.Length > 0).ToList();
        Assert.NotEmpty(textured);
        Assert.All(textured, p => Assert.True(p.Pixels != null && p.W > 0 && p.Pixels.Length == p.W * p.H, p.Name));
        // A texture is a real picture, not one flat colour.
        Assert.True(textured.Any(p => p.Pixels!.Distinct().Take(50).Count() == 50));
    }

    [Fact]
    public void SettingsKeepTheEditorsLimits()
    {
        var session = Start("new Aria");
        session.Run("set height 1.2");
        session.Run("set head-size 110%");
        Assert.Equal(1.2f, session.Scene.Get("s/root/y"));
        Assert.Equal(1.1f, session.Scene.Get("s/head/x"), .0001f);
        var problem = Assert.Throws<InvalidOperationException>(() => session.Run("set height 3"));
        Assert.True(problem.Message.Contains("0.75") && problem.Message.Contains("1.25"), problem.Message);
        Assert.Throws<InvalidOperationException>(() => session.Run("set nose 1"));
        Assert.Throws<InvalidOperationException>(() => session.Run("dance"));
        Assert.Throws<InvalidOperationException>(() => session.Run("color hair purple"));
        Assert.Throws<InvalidOperationException>(() => session.Run("turn tail 0 0 0"));
        session.Run("set chest 1.2");
        session.Run("set hips 115%");
        Assert.Equal(1.2f, session.Scene.Get("chest"));
        Assert.Equal(1.15f, session.Scene.Get("hips"), .0001f);
        Assert.Throws<InvalidOperationException>(() => session.Run("set waist 2"));
        session.Run("reset all");
        Assert.Equal(1, session.Scene.Get("chest", 1));
        Assert.Equal(1, session.Scene.Get("s/root/y", 1));
        // A comment and an empty line do nothing.
        session.Run("# set height 0.8");
        session.Run("   ");
        session.Run("set height 0.8   # shorter");
        Assert.Equal(.8f, session.Scene.Get("s/root/y"));
    }

    [Fact]
    public void WrenHasNoSkirtOrFaceShapesToChange()
    {
        var session = Start("new Wren");
        Assert.True(Assert.Throws<InvalidOperationException>(() => session.Run("set skirtLength 1.2")).Message.Contains("trousers"));
        Assert.True(Assert.Throws<InvalidOperationException>(() => session.Run("face Joy 1")).Message.Contains("no face shapes"));
        session.Run("set hairLength 1.4");
        session.Run("color top #8899CC");
        Assert.Equal("8899CC", session.Scene.Colors["top"]);
    }

    [Fact]
    public void ReachMovesAHandAndTurnSetsAJoint()
    {
        var session = Start("new Mira");
        var before = session.Rig.World["leftHand"].Translation;
        session.Run("reach leftHand by 0.08 0.2 0");
        Assert.True(V.Distance(before + new V(.08f, .2f, 0), session.Rig.World["leftHand"].Translation) < .008f);
        session.Run("turn head 0 25 0");
        Assert.Equal(25, session.Scene.Get("r/head/y"));
        session.Run("pose relax");
        Assert.Equal(-65, session.Scene.Get("r/leftUpperArm/z"));
        Assert.Equal(0, session.Scene.Get("r/head/y"));
    }

    [Fact]
    public void AProjectCanBeSavedOpenedAnimatedAndExported()
    {
        var session = Start("new Nova", "set hairLength 1.3", "wave", "frame 24", "save out/nova.arig", "export out/nova.glb");
        Assert.Equal(7, session.Scene.Keys.Count);
        var gltf = Mesh.GltfJson(File.ReadAllBytes(Path.Combine(folder, "out", "nova.glb")));
        Assert.NotEmpty(gltf["animations"]!.AsArray());

        var again = Start("open out/nova.arig");
        Assert.Equal("Nova", again.Scene.Model);
        Assert.Equal(session.Scene.Pack(), again.Scene.Pack());
        again.Run("new Aria");
        again.Run("undo");
        Assert.Equal("Nova", again.Scene.Model);
        Assert.Equal(session.Scene.Pack(), again.Scene.Pack());
        Assert.Contains("hair", again.Rig.Parts.Select(p => p.Name));
    }

    [Fact]
    public void AnInstructionFileReportsWhatHappenedAndWhereItStopped()
    {
        string good = Path.Combine(folder, "good.txt"), bad = Path.Combine(folder, "bad.txt");
        File.WriteAllLines(good, ["# A taller Aria", "new Aria", "set height 1.1", "list", "picture front aria.png"]);
        File.WriteAllLines(bad, ["new Aria", "set height 9", "save never.arig"]);
        var said = new List<string>();
        Assert.Equal(0, Session.RunAndReport(good, said.Add));
        Assert.True(File.Exists(Path.Combine(folder, "aria.png")));
        Assert.Equal("Done.", said[^1]);
        Assert.Equal(said.ToArray(), File.ReadAllLines(good + ".log.txt"));

        said.Clear();
        Assert.Equal(1, Session.RunAndReport(bad, said.Add));
        Assert.True(said[^1].StartsWith("Stopped. Line 2"), said[^1]);
        Assert.False(File.Exists(Path.Combine(folder, "never.arig")));
    }

    [Fact]
    public void AnEmptySceneHasNothingToShow()
    {
        var session = Start("new Empty");
        Assert.Throws<InvalidOperationException>(() => session.Run("sheet nothing.png"));
        Assert.Throws<InvalidOperationException>(() => session.Run("set height 1.1"));
        Assert.Throws<InvalidOperationException>(() => session.Run("undo 5"));
    }

    [Fact]
    public void ExportCanPickAnEngine()
    {
        var session = Start("new Wren", "export out/wren.glb", "export out/wren unreal.glb for unreal", "export out/wren-unity.glb FOR Unity");
        string[] Bones(string file) => Mesh.GltfJson(File.ReadAllBytes(Path.Combine(folder, "out", file)))["nodes"]!.AsArray().Select(n => n!["name"]!.ToString()).ToArray();
        Assert.Contains("hips", Bones("wren.glb"));
        Assert.Contains("pelvis", Bones("wren unreal.glb"));
        Assert.Contains("Hips", Bones("wren-unity.glb"));
        var problem = Assert.Throws<InvalidOperationException>(() => session.Run("export out/wren.glb for blender"));
        Assert.Contains("for unreal, for unity", problem.Message);
        Assert.False(File.Exists(Path.Combine(folder, "out", "wren.glb for blender")));
    }
}
