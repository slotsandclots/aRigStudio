using System.Text.Json;

namespace Studio.Tests;

[Trait("Category", "Slow")]
public class PerformanceTests
{
    [Fact]
    public void BreathingLoopsInStagesAndKeepsTheOriginalPoseUnderneath()
    {
        var scene = new Scene { Model = "Wren", End = 192, Playhead = 38 };
        var rig = scene.BuildRig();
        scene.Values["r/chest/x"] = 7;
        scene.Values["r/leftShoulder/z"] = -4;
        scene.Values["r/hips/y"] = 21;
        scene.Values["r/leftFoot/x"] = 6;
        rig.Update(scene);
        var left = rig.World["leftFoot"];
        var right = rig.World["rightFoot"];
        string before = scene.Pack();
        int undo = 0;
        Performance.Breathe(scene, rig, 1, () => { Assert.Equal(before, scene.Pack()); undo++; });
        Assert.Equal(1, undo);
        Assert.Equal(38, scene.Playhead);
        Assert.Equal(Enumerable.Range(0, 193), scene.Keys.Keys);
        rig.Update(scene);
        Assert.Equal(left, rig.World["leftFoot"]);
        Assert.Equal(right, rig.World["rightFoot"]);
        Assert.InRange(scene.Get("r/chest/x"), 6f, 6.3f);

        float At(int t, string key) => scene.Keys[t].GetValueOrDefault(key);
        int Peak(string key) => Enumerable.Range(0, 96).MaxBy(t => Math.Abs(At(t, key) - At(0, key)));
        Assert.True(Peak("r/spine/x") < Peak("r/chest/x"));
        Assert.True(Peak("r/chest/x") < Peak("r/leftShoulder/z"));
        foreach (int t in new[] { 0, 96, 192 })
        {
            Assert.Equal(7, At(t, "r/chest/x"));
            Assert.Equal(-4, At(t, "r/leftShoulder/z"));
            Assert.Equal(0, At(t, "r/rightShoulder/z"));
            Assert.Equal(0, At(t, "r/spine/x"));
        }
        for (int t = 1; t <= scene.End; t++)
        {
            Assert.Equal(At(t, "r/leftShoulder/z") + 4, -At(t, "r/rightShoulder/z"), .00001f);
            Assert.InRange(Math.Abs(At(t, "r/chest/x") - At(t - 1, "r/chest/x")), 0, .05f);
        }
    }

    [Fact]
    public void FittedFigureBreathesAtTheChosenStrengthAcrossAnOddLengthLoop()
    {
        var full = new Scene { Model = "Empty", Joints = Figure.Iris.Skeleton(), End = 179 };
        var soft = Scene.Read(full.Pack());
        var rig = full.BuildRig();
        rig.Update(full);
        Performance.Breathe(full, rig, 1);
        Performance.Breathe(soft, rig, .25f);
        foreach (string key in new[] { "r/spine/x", "r/chest/x", "r/leftShoulder/z", "r/rightShoulder/z" })
        {
            Assert.Equal(0, full.Keys[0][key]);
            Assert.Equal(0, full.Keys[179][key]);
            Assert.True(Math.Abs(full.Keys[36][key]) > .25f);
            for (int frame = 0; frame <= full.End; frame++)
                Assert.Equal(full.Keys[frame][key] * .25f, soft.Keys[frame][key], .00001f);
        }
    }

    [Theory]
    [InlineData("surprise", "BRW_Surprised", "EYE_Surprised", "MTH_Surprised")]
    [InlineData("concern", "BRW_Sorrow", "EYE_Sorrow", "MTH_Down")]
    [InlineData("delight", "BRW_Joy", "EYE_Joy", "MTH_Joy")]
    public void ExpressionBuildsInStagesAndReturnsToRestAtTheClipEnd(string mood, string brow, string lids, string mouth)
    {
        var scene = new Scene { Playhead = 9, End = 45 };
        var rig = scene.BuildRig();
        scene.Values["f/" + brow] = .2f;
        string before = scene.Pack();
        int undo = 0;
        Performance.Express(scene, rig, mood, .5f, () => { Assert.Equal(before, scene.Pack()); undo++; });
        Assert.Equal(1, undo);
        Assert.Equal(9, scene.Playhead);
        Assert.Equal(Enumerable.Range(9, 37), scene.Keys.Keys);
        int Peak(string shape, float rest)
        {
            var curve = scene.Keys.Values.Select(p => p.GetValueOrDefault("f/" + shape)).ToArray();
            Assert.Equal(rest, curve[0]);
            Assert.Equal(rest, curve[^1]);
            Assert.InRange(curve.Max(), rest + .1f, rest + .5f);
            return Array.IndexOf(curve, curve.Max());
        }
        int eyePeak = Peak(lids, 0);
        Assert.True(Peak(brow, .2f) < eyePeak);
        Assert.True(eyePeak < Peak(mouth, 0));
    }

    [Theory]
    [InlineData("wink-left", "_L", "_R")]
    [InlineData("wink-right", "_R", "_L")]
    public void DelightOverAHalfWinkKeepsFullJoyWithinEachLidsRange(string wink, string shut, string open)
    {
        var scene = new Scene();
        var rig = scene.BuildRig();
        const string joy = "f/EYE_Joy", close = "f/EYE_Close";
        scene.Values[joy] = 1;
        scene.Key(0);
        scene.Key(36);
        scene.Seek(10);
        FacialMotion.Add(scene, rig, wink, .5f);
        scene.Seek(0);
        Performance.Express(scene, rig, "delight", 1);

        var peak = scene.Keys[14];
        Assert.Equal(.5f, peak[close + shut]);
        Assert.Equal(.5f, peak[joy + open]);
        Assert.True(peak["f/BRW_Joy"] > 0 && peak["f/MTH_Joy"] > 0);
        foreach (var pose in scene.Keys.Values)
        {
            Assert.Equal(1, pose[joy] + pose.GetValueOrDefault(joy + open), .00001f);
            Assert.Equal(1, pose[joy] + pose.GetValueOrDefault(close + shut), .00001f);
        }
    }

    [Fact]
    public void DelightAccountsForAuthoredJoyOnTheOpenEyeEvenWhenTheOtherLidHasRoom()
    {
        var scene = new Scene();
        var rig = scene.BuildRig();
        scene.Values["f/EYE_Close"] = .1f;
        scene.Values["f/EYE_Close_L"] = .25f;
        scene.Values["f/EYE_Joy"] = .2f;
        scene.Values["f/EYE_Joy_R"] = .55f;
        Performance.Express(scene, rig, "delight", 1);

        // The right eye has .15 left. Delight uses 30% of that at its peak.
        Assert.Equal(.245f, scene.Keys[14]["f/EYE_Joy"], .00001f);
        Assert.All(scene.Keys.Values, pose => Assert.Equal(.55f, pose["f/EYE_Joy_R"]));
        Assert.Equal(.2f, scene.Keys[0]["f/EYE_Joy"]);
        Assert.Equal(.2f, scene.Keys[36]["f/EYE_Joy"]);
    }

    [Theory]
    [InlineData("f/EYE_Close")]
    [InlineData("f/EYE_Close_L")]
    [InlineData("f/EYE_Close_R")]
    public void ExpressionYieldsToBlinksWinksAndBlendedVowels(string blink)
    {
        var scene = new Scene();
        var rig = scene.BuildRig();
        scene.Key(0);
        scene.Values[blink] = 1;
        scene.Values["f/MTH_A"] = .45f;
        scene.Values["f/MTH_O"] = .35f;
        scene.Key(14);
        scene.Values.Clear();
        scene.Key(18);
        scene.Seek(0);
        var original = Scene.Read(scene.Pack());
        Performance.Express(scene, rig, "delight", 1);
        for (int t = 0; t <= 36; t++)
        {
            original.Seek(t);
            foreach (string key in new[] { blink, "f/MTH_A", "f/MTH_O" })
                Assert.Equal(original.Get(key), scene.Keys[t].GetValueOrDefault(key), .00001f);
        }
        Assert.True(scene.Keys[14]["f/BRW_Joy"] > 0);
        Assert.Equal(0, scene.Keys[14]["f/EYE_Joy"]);
        Assert.Equal(0, scene.Keys[14]["f/MTH_Joy"]);
        Assert.True(scene.Keys[18]["f/EYE_Joy"] > 0);
        Assert.True(scene.Keys[18]["f/MTH_Joy"] > 0);
    }

    [Fact]
    public void LayeringBothEditsKeepsHeldBodyMotionAndOtherClips()
    {
        var scene = new Scene { End = 55 };
        var rig = scene.BuildRig();
        scene.Key(0);
        scene.Values["r/head/y"] = 16;
        scene.Key(24);
        scene.SetEase(0, Easing.Hold);
        scene.Seek(7);
        scene.CopyClip("Acting");
        string other = JsonSerializer.Serialize(scene.OtherClips);
        Performance.Breathe(scene, rig, .1f);
        Performance.Express(scene, rig, "concern", .1f);
        Assert.Equal(7, scene.Playhead);
        Assert.Equal(other, JsonSerializer.Serialize(scene.OtherClips));
        scene.Seek(23.99f);
        Assert.Equal(0, scene.Get("r/head/y"));
        scene.Seek(24);
        Assert.Equal(16, scene.Get("r/head/y"));
        Assert.True(scene.Get("f/BRW_Sorrow") > 0);
        Assert.InRange(scene.Get("r/chest/x"), -.1f, -.01f);
    }

    [Fact]
    public void InvalidEditsLeaveSceneAndUndoAlone()
    {
        var scene = new Scene();
        var rig = scene.BuildRig();
        var empty = new Rig("Empty");
        int undo = 0;
        void Save() => undo++;
        string before = scene.Pack();
        foreach (float strength in new[] { .099f, 1.01f, float.NaN, float.PositiveInfinity })
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => Performance.Breathe(scene, rig, strength, Save));
            Assert.Throws<ArgumentOutOfRangeException>(() => Performance.Express(scene, rig, "surprise", strength, Save));
        }
        Assert.Throws<InvalidOperationException>(() => Performance.Breathe(scene, empty, 1, Save));
        Assert.Throws<InvalidOperationException>(() => Performance.Express(scene, empty, "concern", 1, Save));
        Assert.Throws<InvalidOperationException>(() => Performance.Express(scene, rig, "unknown", 1, Save));
        Assert.Throws<InvalidOperationException>(() => Performance.Breathe(new Scene { End = 1 }, rig, 1, Save));
        scene.Playhead = scene.End - 35;
        Assert.Throws<InvalidOperationException>(() => Performance.Express(scene, rig, "delight", 1, Save));
        scene.Playhead = 0;
        scene.Pending = true;
        Assert.Throws<InvalidOperationException>(() => Performance.Breathe(scene, rig, 1, Save));
        Assert.Throws<InvalidOperationException>(() => Performance.Express(scene, rig, "surprise", 1, Save));
        scene.Pending = false;
        Assert.Equal(0, undo);
        Assert.Equal(before, scene.Pack());
    }
}
