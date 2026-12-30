using System.Text.Json;

namespace Studio.Tests;

[Trait("Category", "Slow")]
public class FacialMotionTests
{
    const string Blink = "f/EYE_Close";
    const string Joy = "f/EYE_Joy";

    static float Warmth(Dictionary<string, float> pose, string side) =>
        pose.GetValueOrDefault(Joy) + pose.GetValueOrDefault(Joy + side);

    [Fact]
    public void StudyKeepsTheOpenEyeSmilingThroughoutTheWink()
    {
        var scene = new Scene { Model = "Empty", Recipe = "vesper-studio" };
        var rig = scene.BuildRig();
        Assert.Contains("EYE_Joy_L", rig.Expressions);
        Assert.Contains("EYE_Joy_R", rig.Expressions);
        var lids = rig.Parts.Single(p => p.Name == "face_eyeline");
        foreach (string side in new[] { "_L", "_R" })
        {
            var delta = lids.Morphs[Array.IndexOf(rig.Expressions, "EYE_Joy" + side)];
            bool OnSide(int i) => (lids.Vertices[i].X > 0) == (side == "_L");
            Assert.Contains(lids.Indices, i => OnSide(i) && delta[i].Length() > .001f);
            Assert.DoesNotContain(lids.Indices, i => !OnSide(i) && delta[i].Length() > .0001f);
        }
        FacialMotion.Example(scene, rig);

        for (int frame = 63; frame <= 76; frame++)
        {
            var pose = scene.Keys[frame];
            // The smile holds through 73, then eases out over 24 frames.
            float u = Math.Max(0, frame - 73) / 24f;
            float smile = .24f * .9f * (1 - u * u * (3 - 2 * u));
            Assert.Equal(smile, Warmth(pose, "_R"), .00001f);
            Assert.Equal(smile * (1 - pose[Blink + "_L"]), Warmth(pose, "_L"), .00001f);
        }
        foreach (int frame in new[] { 0, 120 })
        {
            scene.Seek(frame);
            Assert.All(rig.Face(scene), value => Assert.Equal(0, value));
        }
    }

    [Theory]
    [InlineData("wink-left", "_L", "_R", true)]
    [InlineData("wink-left", "_L", "_R", false)]
    [InlineData("wink-right", "_R", "_L", true)]
    [InlineData("wink-right", "_R", "_L", false)]
    public void SmileAndWinkRespectEachLidInEitherOrder(string wink, string shut, string open, bool smileFirst)
    {
        var scene = new Scene();
        var rig = scene.BuildRig();
        Assert.Contains("EYE_Joy" + open, rig.Expressions);
        foreach (var cue in smileFirst ? new[] { "smile", wink } : new[] { wink, "smile" })
        {
            scene.Seek(cue == "smile" ? 0 : 10);
            FacialMotion.Add(scene, rig, cue, 1);
        }
        for (int frame = 10; frame <= 23; frame++)
        {
            var pose = scene.Keys[frame];
            float u = frame < 12 ? (frame - 4) / 8f : Math.Min(1, (30 - frame) / 12f);
            float smile = .24f * u * u * (3 - 2 * u);
            Assert.Equal(smile, Warmth(pose, open), .00001f);
            Assert.Equal(smile * (1 - pose.GetValueOrDefault(Blink + shut)), Warmth(pose, shut), .00001f);
        }
        scene.Seek(13);
        FacialMotion.Add(scene, rig, "blink", 1);
        Assert.Equal(1, scene.Keys[15][Blink]);
        Assert.Equal(0, Warmth(scene.Keys[15], shut));
        Assert.Equal(0, Warmth(scene.Keys[15], open));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PairedSmileStillYieldsToWinksWithoutSideShapes(bool smileFirst)
    {
        var scene = new Scene();
        var rig = scene.BuildRig();
        rig.Expressions = rig.Expressions.Where(name => name is not ("EYE_Joy_L" or "EYE_Joy_R")).ToArray();
        foreach (var cue in smileFirst ? new[] { "smile", "wink-left" } : new[] { "wink-left", "smile" })
        {
            scene.Seek(cue == "smile" ? 0 : 10);
            FacialMotion.Add(scene, rig, cue, 1);
        }
        Assert.Equal(0, scene.Keys[15][Joy]);
        Assert.DoesNotContain(Joy + "_L", scene.Tracks());
        Assert.DoesNotContain(Joy + "_R", scene.Tracks());
    }

    [Fact]
    public void SmileUsesOnlyTheSpaceLeftByAuthoredWarmthAndABlink()
    {
        var scene = new Scene();
        var rig = scene.BuildRig();
        scene.Values[Joy] = .2f;
        scene.Values[Joy + "_R"] = .75f;
        scene.Seek(13);
        FacialMotion.Add(scene, rig, "blink", 1);
        scene.Seek(10);
        FacialMotion.Add(scene, rig, "wink-left", 1);
        scene.Seek(0);
        FacialMotion.Add(scene, rig, "smile", 1);
        for (int frame = 13; frame <= 17; frame++)
        {
            var pose = scene.Keys[frame];
            Assert.Equal(0, Warmth(pose, "_L"), .00001f);
            Assert.Equal((.95f + .05f * .24f) * (1 - pose[Blink]), Warmth(pose, "_R"), .00001f);
        }
    }

    [Fact]
    public void WinkTransfersOnlySharedWarmthAndKeepsAuthoredTracks()
    {
        var scene = new Scene();
        var rig = scene.BuildRig();
        foreach (int frame in new[] { 0, 6, 13 })
        {
            scene.Values[Joy] = .2f;
            scene.Values[Joy + "_L"] = .1f;
            scene.Values[Joy + "_R"] = frame * .02f;
            scene.Values["f/EYE_Highlight_Hide"] = .4f;
            scene.Values["f/BRW_Angry"] = frame * .05f;
            scene.Key(frame);
        }
        scene.Seek(0);
        FacialMotion.Add(scene, rig, "wink-left", 1);
        foreach (var (frame, pose) in scene.Keys)
        {
            Assert.Equal(.2f + frame * .02f, Warmth(pose, "_R"), .00001f);
            Assert.Equal(.3f * (1 - pose[Blink + "_L"]), Warmth(pose, "_L"), .00001f);
            Assert.Equal(.4f, pose["f/EYE_Highlight_Hide"]);
            Assert.Equal(frame * .05f, pose["f/BRW_Angry"], .00001f);
        }
    }

    [Fact]
    public void StudyStartsNeutralAndKeepsTheOriginalUnkeyedExpression()
    {
        var scene = new Scene();
        var rig = scene.BuildRig();
        string original = scene.Clip;
        scene.Values["f/ALL_Angry"] = .75f;
        scene.Values["r/rightEye/x"] = 5;
        scene.Values["r/head/y"] = 7;
        rig.Update(scene);
        FacialMotion.Example(scene, rig);
        Assert.All(rig.Face(scene), value => Assert.Equal(0, value));
        Assert.Equal(0, scene.Get("r/rightEye/x"));
        Assert.Equal(7, scene.Get("r/head/y"));
        scene.UseClip(original);
        Assert.Equal(.75f, scene.Get("f/ALL_Angry"));
        Assert.Equal(5, scene.Get("r/rightEye/x"));
    }

    [Fact]
    public void ScriptedGestureAndSmoothingEachUndoInOneStep()
    {
        var session = new Session();
        foreach (var command in new[] { "new Mira", "key 0", "turn head 0 15 0", "key 12",
                     "turn head 0 0 0", "key 24", "frame 8", "smooth-motion", "gesture blink 60%" })
            session.Run(command);
        Assert.Equal(.6f, session.Scene.Keys[10][Blink]);
        session.Run("undo");
        Assert.DoesNotContain(Blink, session.Scene.Tracks());
        Assert.Equal(25, session.Scene.Keys.Count);
        session.Run("undo");
        Assert.Equal(new[] { 0, 12, 24 }, session.Scene.Keys.Keys);
    }

    [Theory]
    [InlineData("blink", "wink-left")]
    [InlineData("wink-left", "blink")]
    public void OverlappingGesturesDoNotDoubleCloseTheEye(string first, string second)
    {
        var scene = new Scene();
        var rig = scene.BuildRig();
        rig.Update(scene);
        foreach (var cue in new[] { first, second })
        {
            scene.Seek(cue == "blink" ? 3 : 0);
            FacialMotion.Add(scene, rig, cue, 1);
        }
        Assert.All(scene.Keys.Values, p => Assert.InRange(
            p.GetValueOrDefault(Blink) + p.GetValueOrDefault(Blink + "_L"), 0, 1.000001f));
        Assert.Equal(1, scene.Keys[5][Blink]);
    }

    [Fact]
    public void AddingAGestureKeepsUnkeyedOffsetsAndHeldJumps()
    {
        var scene = new Scene();
        var rig = scene.BuildRig();
        rig.Update(scene);
        scene.Key(0);
        scene.Key(10);
        scene.Values["r/head/y"] = 20;
        scene.Key(24);
        scene.SetEase(10, Easing.Hold);
        scene.Key(36);
        scene.Values["t/hips/x"] = .1f;
        scene.Seek(16);
        FacialMotion.Add(scene, rig, "blink", 1);
        foreach (float frame in new[] { 0, 10, 16, 18, 23.99f, 24, 30, 36 })
        {
            scene.Seek(frame);
            Assert.Equal(.1f, scene.Get("t/hips/x"));
            Assert.Equal(frame < 24 ? 0 : 20, scene.Get("r/head/y"));
        }
    }

    static float[] Curve(Scene scene, string track) =>
        scene.Keys.Values.Select(pose => pose.GetValueOrDefault(track)).ToArray();

    [Theory]
    [InlineData(.1f)]
    [InlineData(.55f)]
    [InlineData(1f)]
    public void BlinkClosesQuicklyAndReopensMoreSlowlyAtTheEndOfTheClip(float strength)
    {
        var scene = new Scene { Model = "Mira", Playhead = 11, End = 17 };
        var rig = new Rig(scene.Model);
        rig.Update(scene);
        Assert.True(FacialMotion.Available(rig));
        FacialMotion.Add(scene, rig, "blink", strength);

        Assert.Equal(Enumerable.Range(11, 7), scene.Keys.Keys);
        var closure = Curve(scene, Blink);
        Assert.Equal(0f, closure[0]);
        Assert.Equal(0f, closure[^1]);
        Assert.Equal(strength, closure.Max(), .0001f);
        Assert.All(closure, v => Assert.InRange(v, 0f, 1f));
        int peak = Array.IndexOf(closure, closure.Max());
        Assert.InRange(peak, 1, 2);
        Assert.True(closure[1] > closure[^2], "Closing should be faster than reopening");
        for (int i = peak + 1; i < closure.Length; i++)
            Assert.True(closure[i] <= closure[i - 1]);
    }

    [Theory]
    [InlineData("wink-left", "L", "R")]
    [InlineData("wink-right", "R", "L")]
    public void WinkClosesOnlyTheRequestedEye(string cue, string side, string other)
    {
        var scene = new Scene { Model = "Mira", Playhead = 4 };
        var rig = new Rig(scene.Model);
        rig.Update(scene);
        FacialMotion.Add(scene, rig, cue, .7f);

        Assert.Equal(Enumerable.Range(4, 14), scene.Keys.Keys);
        var closure = Curve(scene, Blink + "_" + side);
        Assert.Equal(0f, closure[0]);
        Assert.Equal(.7f, closure.Max(), .0001f);
        Assert.Equal(0f, closure[^1]);
        Assert.All(Curve(scene, Blink + "_" + other), value => Assert.Equal(0f, value));
        Assert.All(Curve(scene, Blink), value => Assert.Equal(0f, value));
    }

    [Theory]
    [InlineData("glance-left", 1)]
    [InlineData("glance-right", -1)]
    public void BothEyesTurnInTheCharactersOwnDirectionAndReturn(string cue, int sign)
    {
        var scene = new Scene { Model = "Mira", Playhead = 3 };
        var rig = new Rig(scene.Model);
        rig.Update(scene);
        FacialMotion.Add(scene, rig, cue, 1);

        Assert.Equal(Enumerable.Range(3, 25), scene.Keys.Keys);
        foreach (string eye in new[] { "leftEye", "rightEye" })
        {
            var turns = Curve(scene, $"r/{eye}/y");
            Assert.Equal(0f, turns[0]);
            Assert.Equal(0f, turns[^1]);
            Assert.True(turns.Max(v => v * sign) > 0, $"{eye} did not turn during {cue}");
        }
    }

    [Fact]
    public void SmilePreservesEasedBodyMotionAndHeldKeysAcrossTheWholeClip()
    {
        var scene = new Scene { Model = "Mira", End = 48 };
        const string arm = "r/leftUpperArm/z", hips = "t/hips/x";
        foreach (int frame in new[] { 0, 12, 24, 48 })
        {
            scene.Values[arm] = frame - 20;
            scene.Values[hips] = frame / 100f;
            scene.Key(frame);
        }
        scene.SetEase(0, Easing.Smooth);
        scene.SetEase(12, Easing.Hold);
        scene.SetEase(24, Easing.Out);
        scene.Seek(7);
        scene.CopyClip("With smile");
        var rig = new Rig(scene.Model);
        rig.Update(scene);
        string before = scene.Pack();
        var original = Scene.Read(before);
        int undo = 0;
        FacialMotion.Add(scene, rig, "smile", 1, () =>
        {
            Assert.Equal(before, scene.Pack());
            undo++;
        });

        Assert.Equal(1, undo);
        Assert.Equal(original.End, scene.End);
        Assert.Equal(original.Clip, scene.Clip);
        Assert.Equal(JsonSerializer.Serialize(original.OtherClips), JsonSerializer.Serialize(scene.OtherClips));
        for (int frame = 7; frame <= 39; frame++) Assert.True(scene.Keys.ContainsKey(frame));
        for (int frame = 0; frame <= original.End; frame++)
        {
            original.Seek(frame);
            scene.Seek(frame);
            Assert.Equal(original.Get(arm), scene.Get(arm), .0001f);
            Assert.Equal(original.Get(hips), scene.Get(hips), .0001f);
            if (frame <= 7 || frame >= 39)
                Assert.All(rig.Face(scene), value => Assert.Equal(0f, value));
        }
        Assert.Contains(scene.Keys.Values, pose => pose.Any(kv => kv.Key.StartsWith("f/") && kv.Value > 0));
    }

    [Fact]
    public void VesperBlinkReturnsToTheExistingExpressionAtBothEndpoints()
    {
        var scene = new Scene { Model = "Empty", Recipe = "vesper" };
        var rig = scene.BuildRig();
        scene.Values[Blink] = .15f;
        scene.Key(0);
        scene.Values[Blink] = .35f;
        scene.Key(12);
        scene.Seek(3);
        rig.Update(scene);
        Assert.True(FacialMotion.Available(rig));
        var original = Scene.Read(scene.Pack());
        FacialMotion.Add(scene, rig, "blink", 1);
        foreach (int frame in new[] { 3, 9 })
        {
            original.Seek(frame);
            Assert.Equal(original.Get(Blink), scene.Keys[frame].GetValueOrDefault(Blink));
        }
        Assert.InRange(Curve(scene, Blink).Max(), .99f, 1f);
    }

    static void Reject<T>(Scene scene, Rig rig, float strength) where T : Exception
    {
        rig.Update(scene);
        string before = scene.Pack();
        int undo = 0;
        Assert.Throws<T>(() => FacialMotion.Add(scene, rig, "blink", strength, () => undo++));
        Assert.Equal(0, undo);
        Assert.Equal(before, scene.Pack());
    }

    [Fact]
    public void InvalidStrengthDoesNotRecordUndoOrChangeTheScene()
    {
        var scene = new Scene { Model = "Mira" };
        var rig = new Rig(scene.Model);
        foreach (float strength in new[] { .099f, 1.001f, float.NaN, float.NegativeInfinity, float.PositiveInfinity })
            Reject<ArgumentOutOfRangeException>(scene, rig, strength);
    }

    [Fact]
    public void UnsupportedRigShortClipAndPendingPoseFailWithoutEdits()
    {
        var empty = new Rig("Empty");
        Assert.False(FacialMotion.Available(empty));
        Reject<InvalidOperationException>(new Scene { Model = "Empty" }, empty, 1);
        var rig = new Rig("Mira");
        Reject<InvalidOperationException>(new Scene { Model = "Mira", Playhead = 7, End = 12 }, rig, 1);
        var pending = new Scene { Model = "Mira", AutoKey = false };
        pending.Key(0);
        pending.Values["r/head/y"] = 12;
        pending.Pending = true;
        Reject<InvalidOperationException>(pending, rig, 1);
    }
}
