using System.Text.Json;

namespace Studio.Tests;

[Trait("Category", "Slow")]
public class LegCommandTests
{
    static V[] Outfit(Rig rig) => rig.Parts.Where(p => p.MaterialGroup == "Outfit")
        .SelectMany(p => p.Vertices).ToArray();

    [Fact]
    public void RefitKeepsTheEditedCharacterAndAnimationAndUndoesInOneStep()
    {
        var editor = new Session();
        editor.Run("recipe celeste");
        editor.Run("sculpt-face cheeks .35");
        editor.Run("prop cube");
        editor.Run("color skin_body #634ABC");
        editor.Run("set hips 1.1");
        editor.Run("showcase-anim");
        editor.Run("frame 24");
        var scene = editor.Scene;
        scene.Values["s/leftUpperLeg/x"] = 1.08f;
        scene.Recipe = "embedded-only";
        string before = scene.Pack();
        var old = Scene.Read(before);
        var clothes = Outfit(editor.Rig);
        float hips = editor.Rig.Rest["hips"].Y;

        const string command = "shape-legs length 1.05 calves 1.12";
        editor.Run(command);
        Assert.Same(scene, editor.Scene);
        Assert.Equal(1.05f, scene.Design!.Body.LegLength);
        Assert.Equal(1.12f, scene.Design.Body.Calves);
        Assert.NotEqual(hips, editor.Rig.Rest["hips"].Y);
        Assert.False(clothes.SequenceEqual(Outfit(editor.Rig)));
        Assert.Equal(0x634ABC, editor.Rig.Parts.Single(p => p.Name == "skin_body").Tint);
        Assert.True(editor.Rig.Posed.ContainsKey(Assert.Single(scene.Props).Id));
        var expected = old.Design!;
        expected.Body.LegLength = 1.05f;
        expected.Body.Calves = 1.12f;
        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(scene.Design));
        Assert.Equal(old.Values, scene.Values);
        Assert.Equal(old.Playhead, scene.Playhead);
        Assert.Equal(JsonSerializer.Serialize(old.Keys), JsonSerializer.Serialize(scene.Keys));
        var reopened = Scene.Read(scene.Pack());
        var restored = reopened.BuildRig();
        restored.Update(reopened);
        Assert.Equal(Outfit(editor.Rig), Outfit(restored));

        var refitted = editor.Rig;
        editor.Run(command);
        Assert.Same(refitted, editor.Rig);
        editor.Run("undo");
        Assert.Equal(before, editor.Scene.Pack());
    }

    [Fact]
    public void OnlyAnExplicitLengthEditSupersedesTheLegacyField()
    {
        var editor = new Session();
        editor.Run("recipe vesper");
        editor.Scene.Design!.LegLength = .49f;
        float length = editor.Scene.Design.Body.LegLength;
        editor.Run("shape-legs calves 80%");
        Assert.Equal(.49f, editor.Scene.Design!.LegLength);
        Assert.Equal(length, editor.Scene.Design.Body.LegLength);
        editor.Run("shape-legs length .85");
        Assert.Null(editor.Scene.Design!.LegLength);
        Assert.Equal(.85f, editor.Scene.Design.Body.LegLength);
        Assert.Equal(.8f, editor.Scene.Design.Body.Calves);
        editor.Run("shape-legs calves 1.2 length 1.28");
        Assert.Equal(1.28f, editor.Scene.Design!.Body.LegLength);
        Assert.Equal(1.2f, editor.Scene.Design.Body.Calves);
    }

    [Fact]
    public void RejectsBadSettingsBeforeRebuildingOrRecordingUndo()
    {
        var editor = new Session();
        Assert.Throws<InvalidOperationException>(() => editor.Run("shape-legs length 1"));
        editor.Run("recipe celeste");
        editor.Run("prop cube");
        string before = editor.Scene.Pack();
        var rig = editor.Rig;
        foreach (string line in new[] { "shape-legs", "shape-legs length", "shape-legs length .84",
            "shape-legs length 1.29", "shape-legs calves .79", "shape-legs length 1 calves 1.21",
            "shape-legs length 1 feet 1", "shape-legs length 1 length 1.1", "shape-legs calves NaN" })
            Assert.Throws<InvalidOperationException>(() => editor.Run(line));
        Assert.Same(rig, editor.Rig);
        Assert.Equal(before, editor.Scene.Pack());
        editor.Run("undo");
        Assert.Empty(editor.Scene.Props);
    }
}
