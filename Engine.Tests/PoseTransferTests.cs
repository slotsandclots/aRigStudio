namespace Studio.Tests;

public class PoseTransferTests
{
    [Theory]
    [InlineData(.25, 1, 16)]
    [InlineData(.5, 1, 12)]
    [InlineData(1, 1, 14)]
    [InlineData(2, 1, 18)]
    public void LoopIncludesBothEndpointsAndKeepsRate(double speed, double seconds, int expected)
    {
        var loop = new PreviewLoop(10, 19, speed);
        Assert.Equal(expected, loop.FrameAt(10, seconds));
        Assert.Equal(10, loop.FrameAt(0, 0));
        Assert.Equal(19, loop.FrameAt(19, 0));
        Assert.Equal(10, loop.FrameAt(19, 1d / (24 * speed)));
    }

    [Fact]
    public void ArmFadePreservesOtherMotionAndOriginalAfterReopen()
    {
        var rig = new Rig("Mira");
        var scene = new Scene();
        rig.Update(scene);
        const string wrist = "r/rightHand/y", finger = "r/rightIndexProximal/x", left = "r/leftUpperArm/x";
        scene.Values[wrist] = 60;
        scene.Values[finger] = 70;
        scene.Values[left] = 70;
        var pose = SavedPose.Capture(scene, rig);
        scene.Values.Clear();
        scene.Values[wrist] = -10;
        scene.Key(0);
        scene.Values[wrist] = 10;
        scene.Values[finger] = 45;
        scene.Values[left] = 50;
        scene.Values["t/hips/x"] = 1;
        scene.Values["f/ALL_Joy"] = .7f;
        scene.Key(48);
        scene.SetEase(0, Easing.Smooth);
        scene.Seek(12);
        var original = Scene.Read(scene.Pack());
        int undo = 0;
        pose.Apply(scene, rig, "Right arm", 50, 12, 36, true, () => undo++);
        Assert.Equal(1, undo);
        Assert.Equal(24, scene.Playhead);
        Assert.Equal(30, scene.Get(wrist), 4);
        var result = Scene.Read(scene.Pack());
        Assert.Equal(2, result.ClipCount);
        for (int i = 0; i <= 72; i++)
        {
            original.Seek(i);
            result.Seek(i);
            foreach (string key in original.Tracks())
                if (key != wrist || i <= 12 || i >= 36) Assert.Equal(original.Get(key), result.Get(key), 5);
        }
        result.UseClip(original.Clip);
        Assert.Equal(original.Keys.Keys, result.Keys.Keys);
        Assert.Equal(Easing.Smooth, result.EaseAt(0));
        foreach (int i in original.Keys.Keys) Assert.Equal(original.Keys[i], result.Keys[i]);
    }

    [Fact]
    public void UnsupportedAndInvalidEditsAreAtomic()
    {
        var scene = new Scene();
        var rig = new Rig("Mira");
        var pose = SavedPose.Capture(scene, rig);
        string before = scene.Pack();
        int undo = 0;
        void Apply(int a, int b, int amount, string region = "Face") =>
            pose.Apply(scene, rig, region, amount, a, b, true, () => undo++);
        Assert.Throws<InvalidOperationException>(() => Apply(0, 12, 50));
        Assert.Throws<InvalidOperationException>(() => Apply(15, 12, 50));
        Assert.Throws<InvalidOperationException>(() => Apply(0, 12, 101));
        Assert.Throws<InvalidOperationException>(() => pose.Apply(scene, rig, "Invalid", 50, 0, 0, false, () => undo++));
        Assert.Equal(0, undo);
        Assert.Equal(before, scene.Pack());
    }

    [Fact]
    public void SingleFrameResetsRelaxedWristAndPreservesNeighbours()
    {
        var scene = new Scene();
        var rig = new Rig("Mira");
        rig.Update(scene);
        var pose = SavedPose.Capture(scene, rig);
        scene.Values["r/leftHand/y"] = 45;
        scene.Key(0);
        scene.Key(48);
        pose.Apply(scene, rig, "Left hand", 100, 21, 21, false, () => { });
        Assert.Equal(1, scene.ClipCount);
        Assert.Equal(0, scene.Get("r/leftHand/y"));
        foreach (int frame in new[] { 0, 20, 22, 48 })
        {
            scene.Seek(frame);
            Assert.Equal(45, scene.Get("r/leftHand/y"));
        }
    }

    [Fact]
    public void BatchTransfersPoseAcrossCharactersAndUndoesOneCorrection()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var session = new Session { Folder = folder };
            session.Run("new Mira");
            session.Run("turn rightHand 0 45 0");
            session.Run("save-pose wrist turn.arigpose");
            session.Run("new Nova");
            session.Run("apply-pose right-hand 50 wrist turn.arigpose");
            Assert.Equal(22.5f, session.Scene.Get("r/rightHand/y"), 3);
            session.Run("wave");
            string before = session.Scene.Pack();
            session.Run("blend-pose right-arm 100 12 36 wrist turn.arigpose");
            Assert.Equal(45, session.Scene.Get("r/rightHand/y"), 3);
            Assert.Equal(2, session.Scene.ClipCount);
            session.Run("undo");
            Assert.Equal(before, session.Scene.Pack());
        }
        finally { Directory.Delete(folder, true); }
    }
}
