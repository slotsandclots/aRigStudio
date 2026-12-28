using System.Text.Json;

namespace Studio.Tests;

[Trait("Category", "Slow")]
public class HairLoopTests
{
    const string Sway = "t/head/x", Hair = "r/hair_free/z", Hand = "r/hair_posed/x", Blink = "f/EYE_Close";

    // Weak damping leaves enough inertia to distinguish a continued simulation
    // from a single pose copied over the start of the clip.
    static Scene Swing(int end = 24)
    {
        var scene = new Scene
        {
            Model = "Empty", End = end,
            Joints = [new("head", "", V.Zero), new("hair_free", "head", new(0, -.1f, 0))],
            Springs = [new() { Name = "hair", Bones = ["hair_free"], Drag = .02f, Stiffness = .01f, Gravity = 0 }]
        };
        for (int frame = 0; frame <= end; frame += 6)
        {
            float x = (frame % 24) switch { 6 => .006f, 18 => -.006f, _ => 0 };
            scene.Keys[frame] = new() { [Sway] = x };
        }
        return scene;
    }

    [Fact]
    public void FirstStepFollowsTheUninterruptedSwingAcrossTheSeam()
    {
        var rig = new Rig("Empty");
        var loop = Swing();
        var ordinary = Swing();
        // Six lead-in cycles, the recorded cycle, then an open continuation.
        var continuous = Swing(174);
        SpringSolver.BakeHair(continuous, rig);
        SpringSolver.BakeHair(ordinary, rig);
        SpringSolver.BakeLoopHair(loop, rig);

        Assert.Equal(loop.Keys[24][Hair], loop.Keys[0][Hair]);
        Assert.Equal(continuous.Keys[168][Hair], loop.Keys[0][Hair], .0001f);
        float next = continuous.Keys[169][Hair];
        float oldError = MathF.Abs(ordinary.Keys[1][Hair] - next);
        Assert.True(oldError > .001f);
        Assert.InRange(MathF.Abs(loop.Keys[1][Hair] - next), 0f, oldError * .05f);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void KeepsHandPosesFacialTimingHoldsAndOtherClips(bool soft)
    {
        var rig = new Rig("Empty");
        var scene = Swing();
        scene.Joints.Add(new("hair_posed", "head", new(.02f, -.1f, 0)));
        scene.Springs!.Add(new() { Name = "hair_manual", Bones = ["hair_posed"] });
        scene.Keys[6][Hand] = 17;
        scene.Keys[6][Blink] = 1;
        scene.Keys[12]["r/head/y"] = 180;
        scene.Keys[24]["r/head/y"] = 360;
        scene.SetEase(0, Easing.Hold);
        scene.SetEase(6, Easing.Smooth);
        scene.SetEase(24, Easing.Out);
        scene.Values["f/ALL_Joy"] = .25f;
        scene.Seek(9);
        scene.CopyClip("Loop");
        string before = scene.Pack();
        var original = Scene.Read(before);

        int undo = 0;
        SpringSolver.BakeLoopHair(scene, rig, soft, () =>
        {
            Assert.Equal(before, scene.Pack());
            undo++;
        });
        Assert.Equal(1, undo);
        Assert.Equal(9, scene.Playhead);
        Assert.Equal(JsonSerializer.Serialize(original.OtherClips), JsonSerializer.Serialize(scene.OtherClips));
        Assert.Equal("hair_free", Assert.Single(scene.PhysicsOwned!));
        Assert.Equal(Easing.Out, scene.EaseAt(24));
        Assert.DoesNotContain(Blink, scene.Keys[0].Keys);
        Assert.DoesNotContain("f/ALL_Joy", scene.Tracks());
        Assert.Equal(.25f, scene.Get("f/ALL_Joy"));
        var tracks = original.Tracks();
        for (int i = 0; i <= scene.End; i++)
        {
            original.Seek(i);
            scene.Seek(i);
            foreach (string track in tracks) Assert.Equal(original.Get(track), scene.Get(track));
            Assert.All(scene.Keys[i].Values, value => Assert.True(float.IsFinite(value)));
        }
        scene.Seek(5.99f);
        Assert.Equal(0f, scene.Get(Blink));
        Assert.Equal(0f, scene.Get(Hand));
        scene.Seek(6);
        var first = scene.Keys.Values.Select(k => k[Hair]).ToArray();
        SpringSolver.BakeLoopHair(scene, rig, soft);
        Assert.Equal(first, scene.Keys.Values.Select(k => k[Hair]).ToArray());
    }

    [Theory]
    [InlineData(Sway)]
    [InlineData(Blink)]
    [InlineData("r/head/y")]
    public void OpenMotionIsRejectedBeforeAnyEdit(string track)
    {
        var scene = Swing();
        scene.Keys[24][track] = .5f;
        string before = scene.Pack();
        int undo = 0;
        var error = Assert.Throws<InvalidOperationException>(() =>
            SpringSolver.BakeLoopHair(scene, new Rig("Empty"), beforeApply: () => undo++));
        Assert.Equal(0, undo);
        Assert.Contains("first and last", error.Message);
        Assert.Equal(before, scene.Pack());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ManualMiddleJointProtectsTheWholeStrand(bool keyed)
    {
        var scene = Swing();
        scene.Joints.Add(new("hair_root", "head", new(.02f, -.1f, 0)));
        scene.Joints.Add(new("hair_posed", "hair_root", new(0, -.1f, 0)));
        scene.Joints.Add(new("hair_tip", "hair_posed", new(0, -.1f, 0)));
        scene.Springs!.Add(new() { Name = "hair_manual", Bones = ["hair_root", "hair_posed", "hair_tip"] });
        // An explicit straight pose and a constant unkeyed bend both belong to the artist.
        if (keyed) scene.Keys[6][Hand] = 0;
        else scene.Values[Hand] = 17;

        SpringSolver.BakeLoopHair(scene, new Rig("Empty"));

        Assert.Equal("hair_free", Assert.Single(scene.PhysicsOwned!));
        Assert.Contains(scene.Keys.Values, key => key[Hair] != 0);
        var rotations = scene.Tracks().Where(k => k.StartsWith("r/") && !k.StartsWith("r/hair_free/"));
        if (keyed)
        {
            Assert.Equal(Hand, Assert.Single(rotations));
            Assert.Equal(0f, scene.Keys[6][Hand]);
        }
        else
        {
            Assert.Empty(rotations);
            Assert.Equal(17f, scene.Get(Hand));
        }
    }

    [Fact]
    public void ManualTurnAfterBakeSurvivesAnotherLoopAndUndoRestoresOwnership()
    {
        var editor = new Session();
        var scene = Swing();
        scene.Joints.Add(new("hair_posed", "head", new(.02f, -.1f, 0)));
        scene.Springs!.Add(new() { Name = "hair_manual", Bones = ["hair_posed"] });
        editor.LoadRig(scene, new Rig("Empty"));
        SpringSolver.BakeLoopHair(scene, editor.Rig);
        editor.Run("frame 6");
        Assert.Contains("hair_posed", scene.PhysicsOwned!);
        string baked = scene.Pack();

        editor.Run("turn hair_posed 17 0 0");
        Assert.Equal("hair_free", Assert.Single(scene.PhysicsOwned!));
        Assert.Equal(17f, scene.Keys[6][Hand]);
        SpringSolver.BakeLoopHair(scene, editor.Rig, soft: true, beforeApply: editor.Remember);
        Assert.Equal(17f, scene.Keys[6][Hand]);
        Assert.Equal("hair_free", Assert.Single(scene.PhysicsOwned!));

        editor.Run("undo 2");
        Assert.Equal(baked, editor.Scene.Pack());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NeverOverwritesTheOnlyHandAnimatedStrand(bool settleAtNeutralFrame)
    {
        var rig = new Rig("Empty");
        var scene = Swing();
        scene.Keys[6][Hair] = 10;
        if (settleAtNeutralFrame)
        {
            // Settling frame zero must not give physics control of the artist's turn at six.
            scene.Seek(0);
            SpringSolver.SolveStatic(scene, rig);
            scene.Key(0);
        }
        string before = scene.Pack();
        int undo = 0;
        var error = Assert.Throws<InvalidOperationException>(() =>
            SpringSolver.BakeLoopHair(scene, rig, beforeApply: () => undo++));
        Assert.Contains("hand-set", error.Message);
        Assert.Equal(0, undo);
        Assert.Equal(before, scene.Pack());
    }
}
