namespace Studio.Tests;

[Trait("Category", "Slow")]
public class ModelStudyTests
{
    [Theory]
    [InlineData("recipe vesper", "profile")]
    [InlineData("recipe base-male-average", "mesh")]
    [InlineData("new Mira", "clay")]
    [InlineData("new Aria", "styled")]
    [InlineData("new Nova", "light")]
    [InlineData("new Wren", "profile")]
    public void ThreeViewsLeaveTheLiveCharacterAlone(string command, string kind)
    {
        var session = new Session();
        session.Run(command);
        session.Run("camera perspective");
        session.Run("light-angle 28");
        var before = session.Scene.Pack();
        var points = session.Rig.Parts.SelectMany(s => s.World).ToArray();
        var sheet = ModelStudy.Render(session.Scene, session.Rig, kind, 128);
        Assert.Equal((392, 128), (sheet.Width, sheet.Height));
        Assert.Equal(392 * 128, sheet.Pixels.Length);
        int[] Column(int index) => Enumerable.Range(0, 128)
            .SelectMany(y => sheet.Pixels.AsSpan(y * 392 + index * 132, 128).ToArray()).ToArray();
        Assert.False(Column(0).SequenceEqual(Column(1)));
        Assert.False(Column(1).SequenceEqual(Column(2)));
        Assert.Equal(before, session.Scene.Pack());
        Assert.True(points.SequenceEqual(session.Rig.Parts.SelectMany(s => s.World)));
    }

    [Fact]
    public void SheenChangesTheHairStudyButNotTheBareFace()
    {
        var s = new Session();
        s.Run("recipe vesper");
        s.Run("look anime");
        int[] Study(string kind) => ModelStudy.Render(s.Scene, s.Rig, kind, 160).Pixels;
        var bare = Study("profile");
        var lit = Study("light");
        s.Run("hair-sheen 1");
        Assert.Equal(1f, Scene.Read(s.Scene.Pack()).Render!.HairSheen);
        Assert.True(bare.SequenceEqual(Study("profile")));
        Assert.True(lit.Zip(Study("light")).Count(pair => pair.First != pair.Second) > 100);
        Assert.Throws<ArgumentException>(() => ModelStudy.Render(s.Scene, s.Rig, "light", 1024));
        Assert.Throws<ArgumentException>(() => ModelStudy.Render(s.Scene, s.Rig, "unknown"));
        s.Run("new Empty");
        Assert.Throws<InvalidOperationException>(() => Study("profile"));
    }
}
