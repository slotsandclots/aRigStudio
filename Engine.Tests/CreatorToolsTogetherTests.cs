namespace Studio.Tests;

// Drawn hair, painted layers and own expressions on one character.
[Trait("Category", "Slow")]
public class CreatorToolsTogetherTests
{
    static Session Celeste(params string[] lines)
    {
        var s = new Session { Folder = Path.GetTempPath() };
        s.Run("recipe celeste");
        foreach (string line in lines) s.Run(line);
        return s;
    }
    static Rig Reopen(Session s)
    {
        var scene = Scene.Read(s.Scene.Pack());
        var rig = scene.BuildRig();
        rig.Update(scene);
        return rig;
    }
    static void SamePlace(V a, V b) => Assert.True(V.Distance(a, b) < 1e-4f, $"{a} is not {b}");

    [Theory]
    [InlineData("draw-hair clear")]
    [InlineData("draw-hair hide 1")]
    [InlineData("draw-hair start short")]
    public void AnObjectOnAStrandThatGoesAwayMovesToTheHead(string change)
    {
        var s = Celeste("draw-hair start long", "prop cube");
        string bone = s.Rig.Base.First(b => b.Name.StartsWith("hair_drawn_1")).Name;
        s.Run($"object attach Cube to {bone}");
        var before = s.Rig.World[s.Scene.Props[0].Id].Translation;
        s.Run(change);
        if (!s.Rig.Rest.ContainsKey(bone)) Assert.Equal("head", s.Scene.Props[0].Parent);
        SamePlace(before, s.Rig.World[s.Scene.Props[0].Id].Translation);
        SamePlace(before, Reopen(s).World[s.Scene.Props[0].Id].Translation);
        s.Run("undo");
        Assert.Equal(bone, s.Scene.Props[0].Parent);
        SamePlace(before, s.Rig.World[s.Scene.Props[0].Id].Translation);
    }

    [Fact]
    public void HidingTheMadeHairKeepsWhatHungOnIt()
    {
        var s = Celeste("prop cube");
        string bone = s.Rig.Base.First(b => b.Name.StartsWith("hair")).Name;
        s.Run($"object attach Cube to {bone}");
        s.Run("draw-hair hide-generated all");
        Assert.False(s.Rig.Rest.ContainsKey(bone));
        Assert.Equal("head", s.Scene.Props[0].Parent);
        Reopen(s);
    }

    [Fact]
    public void AMeshBoundToStrandsFollowsTheHeadWhenTheyGo()
    {
        var s = Celeste("draw-hair start long", "prop cube");
        string bone = s.Rig.Base.First(b => b.Name.StartsWith("hair_drawn_1")).Name;
        var p = s.Scene.Props[0];
        p.Skin = Skin.Bind(p, s.Rig);
        int at = Array.IndexOf(p.Skin.Names, bone);
        for (int i = 0; i < p.Points.Count; i++) p.Skin.Weights[i] = new(at, at, 0);
        s.Run("draw-hair clear");
        Assert.DoesNotContain(bone, s.Scene.Props[0].Skin!.Names);
        Assert.True(s.Scene.Props[0].Skin!.Uses("head"));
        Reopen(s);
        Export.Glb(s.Scene, s.Rig);
    }

    [Fact]
    public void PaintOnDrawnHairStaysWhileStrandsChange()
    {
        var s = Celeste("draw-hair start bob", "layer add hair_drawn Green", "layer fill hair_drawn Green #00FF00");
        foreach (string change in new[] { "draw-hair set Fringe count 20", "draw-hair set Fringe width 6", "undo" })
        {
            s.Run(change);
            var now = s.Rig.Parts.Single(p => p.Name == "hair_drawn");
            var again = Reopen(s);
            Assert.Empty(s.Rig.PaintProblems); Assert.Empty(again.PaintProblems);
            var other = again.Parts.Single(p => p.Name == "hair_drawn");
            Assert.Equal(now.Pixels, other.Pixels);
            Assert.Equal(now.Uv, other.Uv);
            Assert.All(now.Pixels!, c => Assert.Equal(0x00FF00, c & 0xffffff));
        }
    }

    // A layout with a place for every spot fits one set of strands. The editor has to say so at once, not after reopening.
    [Fact]
    public void PaintLaidOutForOldStrandsIsSetAsideAndComesBackWithUndo()
    {
        var s = Celeste("draw-hair start bob", "layer add hair_drawn Green", "layer unwrap hair_drawn on", "layer fill hair_drawn Green #00FF00");
        s.Run("draw-hair set Fringe count 20");
        var now = s.Rig.Parts.Single(p => p.Name == "hair_drawn");
        Assert.Contains("hair_drawn", s.Rig.PaintProblems.Keys);
        Assert.Equal(Reopen(s).Parts.Single(p => p.Name == "hair_drawn").Uv, now.Uv);
        s.Run("undo");
        Assert.Empty(s.Rig.PaintProblems);
        Assert.All(s.Rig.Parts.Single(p => p.Name == "hair_drawn").Pixels!, c => Assert.Equal(0x00FF00, c & 0xffffff));
    }

    [Fact]
    public void AllThreeSurviveReopeningUndoAndExport()
    {
        var s = Celeste("draw-hair start twintails", "layer add face_skin Blush", "layer fill face_skin Blush #E8607A opacity 0.3",
            "expression new Smirk", "expression mix Smirk MTH_Fun 1 left", "expression push Smirk leftMouthCorner 0.002 0.004 0 0.02", "face Smirk 1");
        var again = Reopen(s);
        Assert.Contains("Smirk", again.Expressions);
        foreach (var part in s.Rig.Parts)
        {
            var other = again.Parts.Single(p => p.Name == part.Name);
            Assert.Equal(part.Pixels, other.Pixels);
            for (int i = 0; i < part.World.Length; i++) SamePlace(part.World[i], other.World[i]);
        }
        Assert.NotEmpty(Export.Vrm(s.Scene, s.Rig, new VrmInfo("Celeste", "Test")));
        Assert.NotEmpty(Export.Glb(s.Scene, s.Rig, ExportProfiles.Unreal, groupMaterials: true));
        s.Run("sculpt-face jawWidth 0.5");
        s.Run("draw-hair set 1 width 5");
        s.Run("undo 2");
        for (int k = 0; k < s.Rig.Parts.Count; k++) Assert.Equal(again.Parts.Single(p => p.Name == s.Rig.Parts[k].Name).Pixels, s.Rig.Parts[k].Pixels);
    }
}
