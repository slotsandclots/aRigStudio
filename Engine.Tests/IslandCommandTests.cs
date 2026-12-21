namespace Studio.Tests;

public class IslandCommandTests
{
    [Fact]
    public void AGeneratedFigureCanStillBeEditedBesideTheScenery()
    {
        var editor = new Session();
        editor.Run("figure");
        editor.Run("island");
        editor.Run("shape chin 0.4");
        editor.Run("fit");
        Assert.NotNull(editor.Scene.Props[0].Skin);
        Assert.Equal(.4f, editor.Scene.Props[0].Portrait!.Chin);
        editor.Run("color Island-rock-2 #ABCDEF");
        var rock = editor.Scene.Props.Single(p => p.Name == "Island-rock-2");
        Assert.Equal("ABCDEF", editor.Scene.Colors[rock.Id]);
    }

    [Theory]
    [InlineData("island", 42, 7, 6)]
    [InlineData("island 0 4 0", 0, 4, 0)]
    [InlineData("island 9999 12 12", 9999, 12, 12)]
    public void CommandPassesTheExpectedSettingsToTheBuilder(string command, int seed, int radius, int trees)
    {
        var editor = new Session();
        editor.Run(command);
        var reference = new Scene { Model = "Empty" };
        var expected = IslandBuilder.Add(reference, seed, radius, trees);

        Assert.NotEmpty(expected);
        Assert.Equal(expected.Count, editor.Scene.Props.Count);
        foreach (var (part, actual) in expected.Zip(editor.Scene.Props))
        {
            Assert.Equal(part.Points, actual.Points);
            Assert.Equal(reference.Colors[part.Id], editor.Scene.Colors[actual.Id]);
            Assert.Equal(part.Points.Count, editor.Rig.Posed[actual.Id].Length);
        }
    }

    [Fact]
    public void IslandKeepsTheCurrentSceneAndUndoesAsOneChange()
    {
        var editor = new Session();
        editor.Run("new Mira");
        editor.Run("prop cube");
        editor.Run("key 12");
        var cube = Assert.Single(editor.Scene.Props);
        string before = editor.Scene.Pack();

        editor.Run("island 17 8 3");
        Assert.Same(cube, editor.Scene.Props[0]);
        Assert.Equal("Mira", editor.Scene.Model);
        Assert.Equal(12, editor.Scene.Playhead);
        Assert.Single(editor.Scene.Keys);
        Assert.True(editor.Scene.Props.Count > 1);
        editor.Run("undo");
        Assert.Equal(before, editor.Scene.Pack());
        Assert.Single(editor.Rig.Posed);
    }

    [Fact]
    public void MeshCommandsStillTargetTheLastProp()
    {
        var editor = new Session();
        editor.Run("island");
        var target = editor.Scene.Props[^1];
        Assert.Contains(target.Name, editor.Log[^1]);
        editor.Run("shapekey-add Rise");
        Assert.Same(target, Assert.Single(editor.Scene.Props, p => p.ActiveShapeKey == "Rise"));
    }

    [Theory]
    [InlineData("island 42", "island <seed>")]
    [InlineData("island 42 7", "island <seed>")]
    [InlineData("island 42 7 6 extra", "island <seed>")]
    [InlineData("island -1 7 6", "seed")]
    [InlineData("island 10000 7 6", "seed")]
    [InlineData("island 2147483648 7 6", "seed")]
    [InlineData("island seed=42 7 6", "seed")]
    [InlineData("island 42 3 6", "radius")]
    [InlineData("island 42 13 6", "radius")]
    [InlineData("island 42 7.5 6", "radius")]
    [InlineData("island 42 7 -1", "tree count")]
    [InlineData("island 42 7 13", "tree count")]
    [InlineData("island 42 7 6%", "tree count")]
    [InlineData("island 42 7 6e0", "tree count")]
    public void InvalidInputLeavesSceneAndUndoHistoryIntact(string command, string message)
    {
        var editor = new Session();
        editor.Run("prop cube");
        string before = editor.Scene.Pack();
        var error = Assert.Throws<InvalidOperationException>(() => editor.Run(command));
        Assert.Contains(message, error.Message);
        Assert.Equal(before, editor.Scene.Pack());
        editor.Run("undo");
        Assert.Empty(editor.Scene.Props);
    }
}
