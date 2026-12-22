using System.Text.Json;

namespace Studio.Tests;

public class MotionSmoothingTests
{
    const string Turn = "r/head/y", Smile = "f/ALL_Joy", Move = "t/hips/x";

    static Scene Uneven()
    {
        var scene = new Scene { End = 30, AutoKey = false };
        scene.Keys[3] = new() { [Turn] = 0, [Move] = -3 };
        scene.Keys[7] = new() { [Turn] = 8, [Smile] = 1, [Move] = -7 };
        scene.Keys[19] = new() { [Turn] = 20, [Move] = -19 };
        scene.Seek(5);
        return scene;
    }

    [Fact]
    public void UnequalIntervalsShareOneSpeedAndMissingTracksReturnToZero()
    {
        var scene = Uneven();
        MotionSmoothing.Apply(scene);
        Assert.Equal(Enumerable.Range(3, 17), scene.Keys.Keys);
        // Speeds of 2 and 1 over 4 and 12 frames give a tangent of 24/17 at frame 7.
        const float tangent = 24f / 17;
        Assert.Equal(4 + .5f * (2 - tangent), scene.Keys[5][Turn], .00001f);
        Assert.Equal(14 + 1.5f * (tangent - 1), scene.Keys[13][Turn], .00001f);
        Assert.Equal(.625f, scene.Keys[5][Smile], .00001f);
        Assert.Equal(.625f, scene.Keys[13][Smile], .00001f);
        Assert.DoesNotContain(Smile, scene.Keys[3].Keys);
        Assert.DoesNotContain(Smile, scene.Keys[19].Keys);
        Assert.Equal(1f, scene.Keys[7][Smile]);
        Assert.Equal(8f, scene.Keys[7][Turn]);
        Assert.Equal(20f, scene.Keys[19][Turn]);
        foreach (var (frame, pose) in scene.Keys)
            Assert.Equal(-(float)frame, pose[Move]);
    }

    [Fact]
    public void SteepChangesStopsAndReversalsStayMonotoneWithinEachInterval()
    {
        var scene = new Scene { End = 220 };
        int[] frames = [0, 2, 105, 108, 115, 215, 220];
        float[] values = [-80, 4, 4.01f, 90, 90, -5, -80];
        for (int i = 0; i < frames.Length; i++) scene.Keys[frames[i]] = new() { [Turn] = values[i] };
        MotionSmoothing.Apply(scene);
        for (int i = 1; i < frames.Length; i++)
        {
            float previous = values[i - 1];
            for (int frame = frames[i - 1] + 1; frame <= frames[i]; frame++)
            {
                float current = scene.Keys[frame][Turn];
                Assert.InRange(current, Math.Min(previous, values[i]), Math.Max(previous, values[i]));
                previous = current;
            }
            Assert.Equal(values[i], previous);
        }
    }

    [Theory]
    [InlineData(Easing.Smooth)]
    [InlineData(Easing.In)]
    [InlineData(Easing.Out)]
    [InlineData(Easing.Overshoot)]
    [InlineData(Easing.Hold)]
    public void AuthoredSegmentsKeepTheirSamplesAndHoldsDoNotDrift(string kind)
    {
        var scene = Uneven();
        scene.SetEase(3, kind);
        scene.SetEase(7, Easing.Hold);
        var original = Scene.Read(scene.Pack());
        MotionSmoothing.Apply(scene);
        var saved = Scene.Read(scene.Pack());
        for (int frame = 3; frame <= 19; frame++)
        {
            original.Seek(frame);
            saved.Seek(frame);
            foreach (string track in original.Tracks())
                Assert.Equal(original.Get(track), saved.Get(track));
        }
        for (int frame = 7; frame < 19; frame++)
            Assert.Equal(Easing.Hold, saved.EaseAt(frame));
        saved.Seek(18.99f);
        Assert.Equal(8f, saved.Get(Turn));
        Assert.Equal(1f, saved.Get(Smile));
        saved.Seek(19);
        Assert.Equal(0f, saved.Get(Smile));
    }

    [Fact]
    public void HoldJumpCannotPullTheNextCurveAndAdjacentEasingSurvives()
    {
        var scene = Uneven();
        scene.SetEase(3, Easing.Hold);
        scene.Keys[20] = new() { [Turn] = 40 };
        scene.SetEase(19, Easing.In);
        scene.SetEase(20, Easing.Out);
        scene.Seek(27);
        MotionSmoothing.Apply(scene);
        Assert.Equal(27, scene.Playhead);
        Assert.Equal(40f, scene.Get(Turn));
        Assert.Equal(20, scene.Keys.Keys.Last());
        scene.Seek(6.99f);
        Assert.Equal(0f, scene.Get(Turn));
        Assert.Equal(8f, scene.Keys[7][Turn]);
        Assert.Equal(9.875f, scene.Keys[10][Turn], .00001f);
        Assert.Equal(Easing.In, scene.EaseAt(19));
        Assert.Equal(Easing.Out, scene.EaseAt(20));
        scene.Seek(19.5f);
        Assert.Equal(25f, scene.Get(Turn));
    }

    [Fact]
    public void OnlyActiveClipChangesAndUndoSeesTheOriginalOnce()
    {
        var scene = Uneven();
        scene.SetEase(7, Easing.Hold);
        scene.CopyClip("Edit");
        scene.SetEase(7, Easing.Linear);
        scene.Values["s/prop/x"] = 2;
        scene.Values["r/neck/z"] = 14;
        scene.PhysicsOwned = [Turn];
        string before = scene.Pack();
        string stored = JsonSerializer.Serialize(scene.OtherClips);
        int calls = 0;
        MotionSmoothing.Apply(scene, () => { calls++; Assert.Equal(before, scene.Pack()); });
        Assert.Equal(1, calls);
        Assert.Equal(stored, JsonSerializer.Serialize(scene.OtherClips));
        Assert.Equal("Edit", scene.Clip);
        Assert.Equal(30, scene.End);
        Assert.False(scene.AutoKey);
        Assert.Equal(5, scene.Playhead);
        Assert.Equal(scene.Keys[5][Turn], scene.Get(Turn));
        Assert.Equal(2f, scene.Get("s/prop/x"));
        Assert.Equal(14f, scene.Get("r/neck/z"));
        Assert.Contains(Turn, scene.PhysicsOwned!);
        Assert.Null(scene.Eases);
        string baked = scene.Pack();
        MotionSmoothing.Apply(scene);
        Assert.Equal(baked, scene.Pack());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void InvalidRequestsLeaveTheSceneAndUndoAlone(int count)
    {
        var scene = Uneven();
        foreach (int frame in scene.Keys.Keys.Skip(count).ToArray()) scene.Keys.Remove(frame);
        scene.Pending = count == 3;
        if (scene.Pending) scene.BeforePose = new(scene.Values);
        string before = scene.Pack();
        int calls = 0;
        Assert.Throws<InvalidOperationException>(() => MotionSmoothing.Apply(scene, () => calls++));
        Assert.Equal(0, calls);
        Assert.Equal(before, scene.Pack());
    }
}
