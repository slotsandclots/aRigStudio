namespace Studio.Tests;

public class SceneTests
{
    [Fact]
    public void MalformedKeysAreRejected() =>
        Assert.Throws<InvalidDataException>(() => Scene.Read("""{"Keys":{"1":null}}"""));

    [Theory]
    [InlineData("""{"Format":3}""")]
    [InlineData("""{"Format":0}""")]
    [InlineData("""{"Model":"Someone"}""")]
    [InlineData("""{"End":0}""")]
    [InlineData("""{"Colors":{"hair":"zzzzzz"}}""")]
    public void UnsupportedProjectsAreRejected(string json) =>
        Assert.Throws<InvalidDataException>(() => Scene.Read(json));

    // Projects saved before Wren was added name one of these models and must keep opening.
    [Theory]
    [InlineData("""{"Format":1,"Model":"Mira","Values":{"hairLength":1.5,"skirtFlare":1.15},"Colors":{"hair":"BBDDEE"}}""", "Mira")]
    [InlineData("""{"Format":1,"Model":"Nova"}""", "Nova")]
    [InlineData("""{"Format":1,"Model":"Aria"}""", "Aria")]
    [InlineData("""{"Format":1,"Model":"Empty"}""", "Empty")]
    [InlineData("""{}""", "Mira")]
    [InlineData("""{"Format":1,"Model":"Wren"}""", "Wren")]
    public void ProjectsOpenForEveryBuiltInModel(string json, string model) =>
        Assert.Equal(model, Scene.Read(json).Model);

    [Theory]
    [InlineData("""{"Model":"wren"}""")]
    [InlineData("""{"Model":""}""")]
    [InlineData("""{"Model":null}""")]
    public void UnknownModelNamesAreRejected(string json) =>
        Assert.Throws<InvalidDataException>(() => Scene.Read(json));

    [Fact]
    public void ProjectRoundTripsThroughSaveAndLoad()
    {
        var scene = new Scene { Model = "Empty" };
        var p = Prop.Primitive("Cone"); p.Parent = "Pivot";
        scene.Joints.Add(new("Pivot", "", new(0, .5f, 0)));
        scene.Props.Add(p);
        scene.Colors["hair"] = "BBDDEE";
        scene.Values["hairLength"] = 1.5f;
        scene.Values["r/Pivot/y"] = 30; scene.Key(10);
        string file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".arig");
        try
        {
            scene.Save(file);
            var read = Scene.Read(File.ReadAllText(file));
            Assert.Equal(scene.Pack(), read.Pack());
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void KeysInterpolateBetweenFrames()
    {
        var scene = new Scene { Model = "Empty" };
        scene.Key(0);
        scene.Values["r/Pivot/y"] = 90; scene.Key(72);
        scene.Seek(36);
        Assert.Equal(45, scene.Get("r/Pivot/y"));
    }

    [Fact]
    public void DiscardPoseRestoresKeyedPoseAndKeepsStyling()
    {
        var scene = new Scene { Model = "Empty", AutoKey = false };
        scene.Values["hairLength"] = 1.5f;
        scene.BeforePose = scene.Values.ToDictionary();
        scene.Values["r/head/x"] = 42; scene.Pending = true;
        scene = Scene.Read(scene.Pack());
        scene.DiscardPose(); scene.Seek(23);
        Assert.Equal(0, scene.Get("r/head/x"));
        Assert.Equal(1.5f, scene.Get("hairLength"));
        Assert.False(scene.Pending);
    }

    [Fact]
    public void RemovingAKeyClearsItsPose()
    {
        var scene = new Scene { Model = "Empty" };
        scene.Values["r/arm/z"] = 20; scene.Key(24);
        scene.RemoveKey(24); scene.Seek(0);
        Assert.Equal(Quaternion.Identity, scene.Rotation("arm"));
    }

    [Fact]
    public void DropRemovesAnObjectsTracksAndColour()
    {
        var scene = new Scene { Model = "Empty" };
        scene.Values["t/abc/x"] = 1; scene.Colors["abc"] = "FFFFFF"; scene.Key(0);
        scene.Drop("abc");
        Assert.Empty(scene.Values);
        Assert.Empty(scene.Colors);
        Assert.Empty(scene.Keys[0]);
    }
}
