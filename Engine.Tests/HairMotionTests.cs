namespace Studio.Tests;

public class HairMotionTests
{
    [Theory]
    [InlineData("celeste", false)]
    [InlineData("lyra", true)]
    public void ContinuousTurnClosesWithMotionFromThePreviousCycle(string name, bool soft)
    {
        var editor = new Session();
        editor.Run("recipe " + name);
        editor.Run("showcase-anim");
        var scene = editor.Scene;
        int end = scene.End;
        // Two uninterrupted turns followed by a different pose make an open reference clip.
        var reference = Scene.Read(scene.Pack());
        reference.End = 2 * end + 1;
        foreach (var (frame, key) in scene.Keys) reference.Keys[end + frame] = new(key);
        reference.Keys[reference.End] = new(reference.Keys[0]) { ["r/head/y"] = 30 };
        SpringSolver.BakeHair(reference, editor.Rig, soft);
        SpringSolver.BakeHair(scene, editor.Rig, soft);

        var tracks = scene.Keys[0].Keys.Where(k => k.StartsWith("r/hair_") || k.StartsWith("r/twintail_")).ToArray();
        float Gap(int frame, Scene other, int otherFrame) =>
            tracks.Max(k => MathF.Abs(scene.Keys[frame][k] - other.Keys[otherFrame][k]));
        Assert.Equal(0f, Gap(0, scene, end));
        Assert.True(Gap(0, reference, 0) > .05f); // The open clip still starts at rest.
        for (int i = 0; i <= 3; i++)
            Assert.InRange(Gap(i, reference, end + i), 0f, .05f);
    }

    [Fact]
    public void RestoringABakePreservesHowHairSettles()
    {
        var editor = new Session();
        editor.Run("recipe celeste");
        editor.Run("showcase-anim");
        editor.Scene.Seek(24);
        string before = editor.Scene.Pack();
        editor.Run("physics hair flow");
        var baked = editor.Scene;
        string redo = baked.Pack();
        editor.Run("undo");
        Assert.Equal(before, editor.Scene.Pack());
        var restored = Scene.Read(redo);
        Assert.NotEmpty(restored.PhysicsOwned!);
        Assert.All(restored.PhysicsOwned!, bone => Assert.StartsWith("hair_", bone));
        SpringSolver.SolveStatic(baked, editor.Rig);
        SpringSolver.SolveStatic(restored, editor.Rig);
        foreach (var (key, value) in baked.Values.Where(kv => kv.Key.StartsWith("r/hair_")))
            Assert.Equal(value, restored.Values[key]);
    }

    [Fact]
    public void NeutralAndClearedProjectsOmitSimulationOwnership()
    {
        var neutral = Scene.Read("""{"Format":2,"Model":"Mira"}""");
        Assert.DoesNotContain("PhysicsOwned", neutral.Pack());
        Assert.Equal(2, neutral.Format);

        var editor = new Session();
        editor.Run("recipe nyx");
        editor.Run("physics settle");
        string settled = editor.Scene.Pack();
        editor.Run("physics clear");
        Assert.DoesNotContain("PhysicsOwned", editor.Scene.Pack());
        editor.Run("undo");
        Assert.Equal(settled, editor.Scene.Pack());
        Assert.NotEmpty(editor.Scene.PhysicsOwned!);
        Poses.APose(editor.Scene, editor.Rig);
        Assert.DoesNotContain("PhysicsOwned", editor.Scene.Pack());
    }

    [Theory]
    [InlineData("nyx", false)]
    [InlineData("vesper", false)]
    [InlineData("test-ponytail", false)]
    [InlineData("test-ponytail", true)]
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
        string worst = scene.Keys[59].Keys.MaxBy(k => MathF.Abs(scene.Keys[59][k] - scene.Keys[60][k]))!;
        Assert.True(Difference(59, 60) <= .1f, $"{worst} still moves: {string.Join(" ", Enumerable.Range(50, 11).Select(f => scene.Keys[f][worst].ToString("0.00")))}");
        Assert.InRange(Difference(0, 60), 0, .5f);
    }

    [Theory]
    [InlineData("lyra", "twintail")]
    [InlineData("test-ponytail", "pony")]
    [InlineData("celeste", "hair")]
    [InlineData("vesper", "hair")]
    public void HairFollowsMotionWithoutReplacingOtherTracks(string name, string prefix)
    {
        var editor = new Session();
        editor.Run("recipe " + name);
        var scene = editor.Scene;
        scene.End = 40;
        var chain = editor.Rig.Springs.First(c => c.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        // Something that is not hair at all: the strands beside the face move with the rest of the hair.
        var other = editor.Rig.Springs.First(c => !c.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !c.Name.StartsWith("hair", StringComparison.OrdinalIgnoreCase));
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
