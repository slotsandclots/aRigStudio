namespace Studio.Tests;

public class SkirtOwnershipTests
{
    const string Panel = "skirt_03_0", Other = "skirt_04_0";
    const string Turn = "r/skirt_03_0/z", Offset = "t/skirt_03_0/x", Neighbor = "r/skirt_04_0/x";

    static Scene Simulated()
    {
        var scene = new Scene { Model = "Empty", Clip = "Swing", End = 4, PhysicsOwned = [Panel, Other, "hair"] };
        scene.Values[Turn] = 2;
        scene.Values[Neighbor] = 3;
        scene.Key(0);
        scene.Values[Turn] = 6;
        scene.Values[Neighbor] = 7;
        scene.Key(4);
        return scene;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ManualTurnWinsInEitherJoinOrder(bool manualFirst)
    {
        var scene = Simulated();
        scene.CopyClip("Hand");
        scene.PhysicsOwned = null;
        scene.Values.Clear();
        scene.Keys[0].Clear();
        scene.Keys[2] = new() { [Turn] = 25 };
        scene.Keys[4].Clear();
        ClipMoves.Join(scene, new Rig("Empty"), "Joined",
            manualFirst ? ["Hand", "Swing"] : ["Swing", "Hand"], 1);
        Assert.DoesNotContain(Panel, scene.PhysicsOwned!);
        Assert.Contains(Other, scene.PhysicsOwned!);
        Assert.Contains("hair", scene.PhysicsOwned!);
        Assert.Equal(25f, scene.Keys[manualFirst ? 2 : 5][Turn]);
        scene.UseClip("Swing");
        Assert.Contains(Panel, scene.PhysicsOwned!);
        scene.UseClip("Hand");
        Assert.Null(scene.PhysicsOwned);
    }

    [Fact]
    public void TwoSimulationsStayEditableButAConstantManualOffsetWins()
    {
        var scene = Simulated();
        scene.CopyClip("Second");
        ClipMoves.Join(scene, new Rig("Empty"), "Both", ["Swing", "Second"], 1);
        Assert.Contains(Panel, scene.PhysicsOwned!);
        Assert.Contains(Other, scene.PhysicsOwned!);
        scene.NewClip("Offset");
        scene.PhysicsOwned = null;
        scene.Values.Clear();
        scene.End = 4;
        scene.Key(0);
        scene.Key(4);
        scene.Values[Offset] = .02f;
        scene.UseClip("Both");
        ClipMoves.Join(scene, new Rig("Empty"), "With offset", ["Both", "Offset"], 1);
        Assert.DoesNotContain(Panel, scene.PhysicsOwned!);
        Assert.Contains(Other, scene.PhysicsOwned!);
    }

    [Theory]
    [InlineData(Turn, 0f)]
    [InlineData(Turn, 25f)]
    [InlineData(Offset, .02f)]
    public void PasteProtectsOnlyChangedSkirtJoints(string track, float value)
    {
        var scene = Simulated();
        scene.PasteKey(2, new() { [track] = value, [Neighbor] = 5, ["r/hair/y"] = 10 }, Easing.Hold);
        Assert.DoesNotContain(Panel, scene.PhysicsOwned!);
        Assert.Contains(Other, scene.PhysicsOwned!);
        Assert.Contains("hair", scene.PhysicsOwned!);
        Assert.Equal(Easing.Hold, scene.EaseAt(2));
        Assert.Equal(value, scene.Keys[2][track]);
    }

    [Fact]
    public void UnrelatedPasteLeavesSimulationAloneAndLastManualEditClearsOwnership()
    {
        var scene = Simulated();
        scene.PhysicsOwned = [Panel];
        scene.PasteKey(1, new() { ["r/hips/y"] = 12 }, null);
        Assert.Contains(Panel, scene.PhysicsOwned!);
        scene.PasteKey(2, new() { [Turn] = 15 }, null);
        Assert.Null(scene.PhysicsOwned);
    }

    [Fact]
    public void PastedTurnSurvivesJoinAndAnotherSkirtBake()
    {
        var session = new Session();
        session.Run("recipe vesper");
        var scene = session.Scene;
        scene.RenameClip("Swing");
        scene.End = 4;
        scene.Key(0);
        scene.Values["r/hips/y"] = 20;
        scene.Key(4);
        SkirtMotion.Bake(scene, session.Rig);
        scene.CopyClip("Hand");
        scene.PasteKey(2, new(scene.Keys[2]) { [Turn] = 25 }, null);
        ClipMoves.Join(scene, session.Rig, "Joined", ["Swing", "Hand"], 1);
        SkirtMotion.Bake(scene, session.Rig);
        Assert.Equal(25f, scene.Keys[5][Turn], 3);
        Assert.DoesNotContain(Panel, scene.PhysicsOwned!);
        Assert.Contains(Other, scene.PhysicsOwned!);
    }
}
