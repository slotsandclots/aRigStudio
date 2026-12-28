namespace Studio.Tests;

[Trait("Category", "Slow")]
public class StanceCommandTests
{
    [Theory]
    [InlineData(Easing.Smooth)]
    [InlineData(Easing.Hold)]
    public void HoldRespectsTimingAndLeavesOtherClipsAlone(string ease)
    {
        var editor = new Session();
        editor.Run("new Mira");
        var scene = editor.Scene;
        scene.Key(0);
        scene.Values["r/head/y"] = 32;
        scene.Key(16);
        scene.SetEase(0, ease);
        var name = scene.Clip;
        scene.CopyClip("Practice");
        scene.Seek(4);
        float quarter = scene.Get("r/head/y");
        editor.Run("hold-feet");
        Assert.Equal(quarter, scene.Get("r/head/y"));
        Assert.Equal(17, scene.Keys.Count);
        if (ease == Easing.Hold)
        {
            scene.Seek(15.5f);
            Assert.Equal(0, scene.Get("r/head/y"));
        }
        var copy = Scene.Read(scene.Pack());
        copy.UseClip(name);
        Assert.Equal(2, copy.Keys.Count);
        Assert.Equal(ease, copy.EaseAt(0));
    }

    [Theory]
    [InlineData("new Mira")]
    [InlineData("recipe vesper")]
    public void BendAndMirrorSurviveRecordingAndUndo(string start)
    {
        var editor = new Session();
        editor.Run(start);
        editor.Run("turn leftLowerArm 0 -35 0");
        editor.Run("mirror-pose left");
        var scene = editor.Scene;
        Assert.Equal(35f, scene.Get("r/rightLowerArm/y"));
        var foot = editor.Rig.World["leftFoot"].Translation;
        editor.Run("key 0");
        editor.Run("key 24");
        editor.Run("frame 12");
        editor.Run("lower-hips 12");
        string before = scene.Pack();
        editor.Run("hold-feet");
        Assert.Equal(25, scene.Keys.Count);
        for (int i = 0; i <= 24; i++)
        {
            scene.Seek(i);
            editor.Rig.Update(scene);
            Assert.True(V.Distance(foot, editor.Rig.World["leftFoot"].Translation) < .0001f);
        }
        editor.Run("undo");
        Assert.Equal(before, editor.Scene.Pack());
        editor.Run("pose relax");
        Assert.Equal(0f, editor.Scene.Get("t/hips/y"));
        Assert.True(V.Distance(foot, editor.Rig.World["leftFoot"].Translation) < .0001f);
    }

    [Fact]
    public void InvalidToolsDoNotConsumeUndoOrChangePose()
    {
        var editor = new Session();
        editor.Run("new Wren");
        string before = editor.Scene.Pack();
        editor.Run("turn head 0 15 0");
        string pose = editor.Scene.Pack();
        foreach (string command in new[] { "lower-hips 25", "lower-hips -3", "mirror-pose both", "hold-feet" })
        {
            Assert.Throws<InvalidOperationException>(() => editor.Run(command));
            Assert.Equal(pose, editor.Scene.Pack());
        }
        editor.Run("undo");
        Assert.Equal(before, editor.Scene.Pack());
    }
}
