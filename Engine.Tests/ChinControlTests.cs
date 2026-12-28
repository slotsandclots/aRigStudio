namespace Studio.Tests;

[Trait("Category", "Slow")]
public class ChinControlTests
{
    [Fact]
    public void WidthAndDepthActOnSeparateAxesAndFadeBeforeTheLipsAndNeck()
    {
        var width = new FaceShape(ChinWidth: 1);
        var depth = new FaceShape(ChinDepth: 1);
        var both = width with { ChinDepth = 1 };
        var side = new V(.035f, -.132f, .09f);
        var other = new V(-side.X, side.Y, side.Z);
        var tip = new V(0, -.147f, .09f);
        Assert.True(width.Offset(side).X > .005f);
        Assert.Equal(new V(-width.Offset(side).X, 0, 0), width.Offset(other));
        Assert.Equal(V.Zero, width.Offset(tip));
        Assert.True(depth.Offset(tip).Z > .005f);
        Assert.Equal(new V(0, 0, depth.Offset(side).Z), depth.Offset(other));
        Assert.Equal(new V(width.Offset(side).X, 0, depth.Offset(side).Z), both.Offset(side));
        Assert.Equal(-both.Offset(side), new FaceShape(ChinWidth: -1, ChinDepth: -1).Offset(side));
        Assert.Equal(V.Zero, both.Offset(new(.02f, -.091f, .125f)));
        Assert.Equal(V.Zero, both.Offset(new(.02f, -.132f, .02f)));
        Assert.Equal(V.Zero, both.Offset(new(.02f, -.18f, .06f)));
        Assert.Equal(V.Zero, both.Offset(new(.105f, -.132f, .09f)));
    }

    [Fact]
    public void EditingAndResettingAnOlderFaceKeepsItsSettingsAndHandSculpt()
    {
        var original = System.Text.Json.JsonSerializer.Deserialize<FaceShape>(
            """{"Jaw":0.2,"Cheeks":-0.3,"Chin":0.5,"Nose":0.1,"Lips":-0.2}""")!;
        Assert.Equal(new FaceShape(.2f, -.3f, .5f, .1f, -.2f), original);
        var head = new Figure().Create(true);
        head.ShapeFace(original);
        var anchors = head.FaceAnchors!;
        int chin = Enumerable.Range(0, anchors.Count).MinBy(i =>
            V.DistanceSquared(anchors[i], new V(.03f, -.132f, .09f)));
        head.Points[chin] += new V(.001f, -.002f, .003f);
        var sculpt = head.Points.ToArray();
        head.ShapeFace(original with { ChinWidth = 1 });
        Assert.True(head.Points[chin].X > sculpt[chin].X);
        var wider = head.Points[chin];
        head.ShapeFace(head.Portrait! with { ChinDepth = -1 });
        Assert.Equal(wider.X, head.Points[chin].X);
        Assert.Equal(sculpt[chin].Y, head.Points[chin].Y);
        Assert.True(head.Points[chin].Z < sculpt[chin].Z);

        var scene = new Scene { Model = "Empty", Props = [head] };
        var loaded = Assert.Single(Scene.Read(scene.Pack()).Props);
        Assert.Equal(original with { ChinWidth = 1, ChinDepth = -1 }, loaded.Portrait);
        loaded.ShapeFace(original);
        Assert.True(loaded.Points.Zip(sculpt).All(p => V.Distance(p.First, p.Second) < .000001f));
    }

    [Fact]
    public void BatchChinEditsPreserveLengthAndUndoOneLineAtATime()
    {
        var session = new Session();
        session.Run("figure");
        session.Run("shape jaw 0.3 chin -0.5");
        var before = session.Scene.Pack();
        var body = Assert.Single(session.Scene.Props);
        var points = body.Points.ToArray();
        session.Run("shape chin-width 75% chin-depth -1");
        Assert.Equal(new FaceShape(Jaw: .3f, Chin: -.5f, ChinWidth: .75f, ChinDepth: -1), body.Portrait);
        var moved = Enumerable.Range(0, points.Length).Where(i => points[i] != body.Points[i]).ToArray();
        Assert.Contains(moved, i => body.Points[i].X > points[i].X + .002f && body.Points[i].Z < points[i].Z - .002f);
        Assert.All(moved, i =>
        {
            var anchor = body.FaceAnchors![i];
            Assert.InRange(anchor.Y, -.18f, -.11f);
            Assert.True(anchor.Z > .02f);
            Assert.Equal(points[i].Y, body.Points[i].Y);
        });
        var edited = session.Scene.Pack();
        session.Run("shape chinDepth 0.4");
        Assert.Equal(.75f, body.Portrait!.ChinWidth);
        Assert.Equal(.4f, body.Portrait.ChinDepth);
        Assert.Throws<InvalidOperationException>(() => session.Run("shape chin-width 0 chin-depth 1.1"));
        Assert.Throws<InvalidOperationException>(() => session.Run("shape chin-width -1.1"));
        Assert.Equal(.75f, body.Portrait.ChinWidth);
        session.Run("undo");
        Assert.Equal(edited, session.Scene.Pack());
        session.Run("undo");
        Assert.Equal(before, session.Scene.Pack());
    }
}
