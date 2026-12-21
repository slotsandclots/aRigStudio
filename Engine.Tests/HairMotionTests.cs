namespace Studio.Tests;

public class HairMotionTests
{
    [Theory]
    [InlineData("nyx", false)]
    [InlineData("nyx", true)]
    [InlineData("lyra", false)]
    [InlineData("lyra", true)]
    public void HairSettlesAfterAQuickTurn(string name, bool soft)
    {
        var session = new Session();
        session.Run("recipe " + name);
        var scene = session.Scene;
        scene.End = 60;
        scene.Key(0);
        scene.Values["r/head/y"] = 42;
        scene.Key(6);
        scene.Values["r/head/y"] = 0;
        scene.Key(12);
        scene.Key(60);
        SpringSolver.BakeHair(scene, session.Rig, soft);
        float Difference(int a, int b) => scene.Keys[a].Keys.Max(k => MathF.Abs(scene.Keys[a][k] - scene.Keys[b][k]));
        Assert.InRange(Difference(59, 60), 0, .1f);
        Assert.InRange(Difference(0, 60), 0, .5f);
    }

    [Theory]
    [InlineData("lyra", "twintail")]
    [InlineData("nyx", "pony")]
    [InlineData("celeste", "hair")]
    [InlineData("vesper", "hair")]
    public void HairFollowsMotionWithoutReplacingOtherTracks(string name, string prefix)
    {
        var editor = new Session();
        editor.Run("recipe " + name);
        var scene = editor.Scene;
        scene.End = 40;
        var chain = editor.Rig.Springs.First(c => c.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        var other = editor.Rig.Springs.First(c => !c.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        var keep = "r/" + other.Bones[0] + "/z";
        foreach (var (frame, yaw) in new[] { (0, 0), (8, 32), (17, -25), (23, 0), (40, 0) })
        {
            scene.Values["r/head/y"] = yaw;
            scene.Values[keep] = yaw * .1f;
            scene.Values["f/EYE_Joy_L"] = frame == 8 ? 1 : 0;
            scene.Key(frame);
        }
        scene.Seek(13);
        string original = scene.Pack();
        editor.Run("physics hair flow");
        Assert.Equal(13, scene.Playhead);
        Assert.Equal(41, scene.Keys.Count);
        var before = Scene.Read(original);
        foreach (var (frame, key) in scene.Keys)
        {
            before.Seek(frame);
            foreach (string track in new[] { keep, "r/head/y", "f/EYE_Joy_L" })
                Assert.Equal(before.Values[track], key[track]);
            Assert.All(key.Values, value => Assert.True(float.IsFinite(value)));
        }
        var tracks = chain.Bones.SelectMany(b => "xyz".Select(a => $"r/{b}/{a}")).ToArray();
        float[] Sample() => scene.Keys.Values.SelectMany(k => tracks.Select(t => k[t])).ToArray();
        var flow = Sample();
        Assert.Contains(tracks, t => Math.Abs(scene.Keys[23][t] - scene.Keys[26][t]) > .05f);
        editor.Run("physics hair flow");
        Assert.Equal(flow, Sample());
        editor.Run("physics hair soft");
        Assert.NotEqual(flow, Sample());
        editor.Run("undo 3");
        Assert.Equal(original, editor.Scene.Pack());
    }

    [Fact]
    public void RejectsEmptyAnimationAndInvalidModesWithoutChangingTheProject()
    {
        var editor = new Session();
        editor.Run("recipe nyx");
        string original = editor.Scene.Pack();
        Assert.Throws<InvalidOperationException>(() => editor.Run("physics hair soft"));
        Assert.Throws<InvalidOperationException>(() => editor.Run("physics hair unknown"));
        Assert.Equal(original, editor.Scene.Pack());
    }
}
