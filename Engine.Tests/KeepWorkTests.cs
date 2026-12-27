using System.Text.Json;
using Studio;

namespace Studio.Tests;

// No edit may lose what an object carries: paint, mask, shape keys, joint weights or a painted face.
public class KeepWorkTests
{
    const int Red = 0xD02020, Blue = 0x2030D0;

    // A sphere whose top half is painted red and bottom half blue.
    static Prop TwoTone(int size = 256)
    {
        var p = Prop.Primitive("Sphere");
        p.InitTexturePaint(size, Red, "frontback");
        for (int y = size / 2; y < size; y++) for (int x = 0; x < size; x++) p.PaintPixels![y * size + x] = RecipeColor.WithAlpha(Blue, 255);
        p.SyncPaintPng();
        return p;
    }
    static int Colour(Prop p, int face)
    {
        var uv = p.FaceUvs![face].Aggregate(Vector2.Add) / p.Faces[face].Length;
        return p.PaintPixels![(int)MathF.Round(uv.Y * (p.PaintHeight - 1)) * p.PaintWidth + (int)MathF.Round(uv.X * (p.PaintWidth - 1))] & 0xffffff;
    }
    static void AssertTwoTone(Prop p)
    {
        Assert.True(p.HasPaintTexture);
        int seen = 0;
        for (int i = 0; i < p.Faces.Count; i++)
        {
            float y = p.Faces[i].Average(v => p.Points[v].Y);
            if (MathF.Abs(y) < .035f) continue;
            Assert.Equal(y > 0 ? Red : Blue, Colour(p, i)); seen++;
        }
        Assert.True(seen > 20);
    }

    [Fact] public void PaintSurvivesMirror() { var p = TwoTone(); p.MirrorX(); AssertTwoTone(p); Mesh.AssertWatertight(p); }
    [Fact] public void PaintSurvivesRemesh() { var p = TwoTone(); p.VoxelRemesh(.02f); AssertTwoTone(p); Mesh.AssertWatertight(p); }
    [Fact]
    public void PaintSurvivesSolidify()
    {
        var p = TwoTone();
        p.DeleteFaces(Enumerable.Range(0, p.Faces.Count).Where(i => p.Faces[i].Average(v => p.Points[v].Z) > .1f));
        p.Solidify(.01f); AssertTwoTone(p); Mesh.AssertWatertight(p);
    }

    [Theory]
    [InlineData("mirror-x")]
    [InlineData("solidify 0.01")]
    [InlineData("remesh 0.05")]
    [InlineData("remesh 0.05 force")]
    public void PaintedObjectsNoLongerNeedForceAndUndoGivesTheOldOneBack(string command)
    {
        var s = new Session();
        s.Run("new Empty"); s.Run("prop sphere"); s.Run("texpaint-init 128 #EEEEEE box");
        string before = s.Scene.Pack();
        s.Run(command);
        Assert.True(s.Scene.Props[0].HasPaintTexture);
        s.Run("undo");
        Assert.Equal(before, s.Scene.Pack());
    }

    [Fact]
    public void MaskSurvivesRemesh()
    {
        var p = Prop.Primitive("Sphere");
        p.Mask = p.Points.Select(v => v.Y > 0 ? 1f : 0f).ToArray();
        p.VoxelRemesh(.02f);
        Assert.All(Enumerable.Range(0, p.Points.Count).Where(i => MathF.Abs(p.Points[i].Y) > .06f), i => Assert.Equal(p.Points[i].Y > 0 ? 1 : 0, p.Mask![i], 2));
    }

    [Theory]
    [InlineData("extrude")]
    [InlineData("loopcut")]
    [InlineData("subdivide")]
    [InlineData("mirror")]
    [InlineData("solidify")]
    [InlineData("remesh")]
    [InlineData("shrinkwrap")]
    [InlineData("delete")]
    public void AFiguresPaintedFaceHairAndFaceSlidersSurvive(string edit)
    {
        var p = new Figure().Create();
        p.InitializePortrait(); p.Hair = new();
        var plain = p.Points.ToArray();
        p.ShapeFace(new FaceShape(Jaw: .6f, Nose: .8f));
        int quad = p.Faces.FindIndex(f => f.Length == 4);
        switch (edit)
        {
            case "extrude": p.ExtrudeFaces(p.GrowFaceSelection([quad]), .01f); break;
            case "loopcut": p.LoopCut(quad); break;
            case "subdivide": p.SubdivideFaces([quad, quad + 1]); break;
            case "mirror": p.MirrorX(); break;
            case "solidify": p.Solidify(.004f); break;
            case "remesh": p.VoxelRemesh(.02f); break;
            case "shrinkwrap":
                var ball = Prop.Primitive("Sphere");
                p.ShrinkwrapTo([new Surface { Vertices = [.. ball.Points], Normals = ball.Normals(ball.Points), Indices = ball.Faces.SelectMany(f => new[] { f[0], f[1], f[2] }).ToArray() }], M.Identity); break;
            case "delete": p.DeleteFaces([quad]); break;
        }
        Assert.NotNull(p.Portrait);
        p.Check();
        Assert.Contains(p.Faces, p.PortraitFront);
        if (edit is "loopcut" or "subdivide")
        {
            // Resetting the sliders still gives the plain face, on the old points and in between.
            p.ShapeFace(new());
            for (int i = 0; i < plain.Length; i++) Assert.True(V.Distance(plain[i], p.Points[i]) < 1e-5f);
        }
    }

    [Fact]
    public void OppositeFacesExtrudeEachTheirOwnWay()
    {
        var p = Prop.Primitive("Cube");
        p.ExtrudeFaces([0, 1], .1f);
        Assert.Equal(-.28f, p.Points.Min(v => v.Y), 4); Assert.Equal(.28f, p.Points.Max(v => v.Y), 4);
        Mesh.AssertWatertight(p);
        p = Prop.Primitive("Cube");
        p.ExtrudeFaces([0, 1], 0, .5f);
        Assert.Equal(.18f, p.Faces[1].Average(i => p.Points[i].Y), 4);
        Assert.Equal(.09f, p.Faces[1].Max(i => p.Points[i].X), 4);
    }

    [Fact]
    public void MirrorCutsFacesThatCrossTheMiddleAndLeavesNoWallInside()
    {
        var p = Prop.Primitive("Cube");
        for (int i = 0; i < p.Points.Count; i++) p.Points[i] += new V(.1f, 0, 0);
        p.MirrorX();
        Mesh.AssertWatertight(p);
        Assert.Equal(.28f, p.Points.Max(v => v.X), 4); Assert.Equal(-.28f, p.Points.Min(v => v.X), 4);
        // Mirroring twice changes nothing.
        int faces = p.Faces.Count; p.MirrorX(); Assert.Equal(faces, p.Faces.Count); Mesh.AssertWatertight(p);

        p = Prop.Primitive("Cube");
        for (int i = 0; i < p.Points.Count; i++) p.Points[i] += new V(.18f, 0, 0);
        p.MirrorX(); Mesh.AssertWatertight(p); Assert.Equal(10, p.Faces.Count);
    }

    [Fact]
    public void FlippingAPaintedFaceKeepsEachCornersColour()
    {
        var p = TwoTone(); var pairs = p.Faces[5].Zip(p.FaceUvs![5]).ToDictionary(x => x.First, x => x.Second);
        p.FlipFaces([5]);
        Assert.All(p.Faces[5].Zip(p.FaceUvs[5]), x => Assert.Equal(pairs[x.First], x.Second));
    }

    [Fact]
    public void AFailedEditLeavesTheMeshAlone()
    {
        var p = TwoTone(); string before = JsonSerializer.Serialize(p);
        Assert.Throws<InvalidOperationException>(() => p.DeleteFaces(Enumerable.Range(0, p.Faces.Count)));
        Assert.Equal(before, JsonSerializer.Serialize(p));
    }

    [Fact]
    public void ALoopCutLeavesNoCrackWhereItsRingEnds()
    {
        var p = Prop.Primitive("Sphere"); p.InitTexturePaint(64, Red, "box");
        p.LoopCut(60, 0, .4f);
        Mesh.AssertWatertight(p); Assert.True(p.HasPaintTexture);
        // A ring that crosses itself.
        p = Prop.Primitive("Cube"); p.LoopCut(0, 0, .3f); p.LoopCut(1, 1, .3f); Mesh.AssertWatertight(p);
    }

    [Fact]
    public void ThePaintedFaceIsDrawnOnTheRightPointsAfterMirroring()
    {
        var p = new Figure().Create(); p.InitializePortrait();
        p.PortraitSurface(0xF7CDBB); p.MirrorX();
        var uv = p.PortraitSurface(0xF7CDBB)!.Uv;
        for (int i = 0; i < p.Points.Count; i++)
            Assert.Equal(Math.Clamp(.5f + p.FaceAnchors![i].X / .256f, 0, 1), uv[i].X, 5);
    }

    [Fact]
    public void InsettingAVeryLargeSelectionStaysQuick()
    {
        var p = new Prop(); const int n = 150;
        for (int y = 0; y <= n; y++) for (int x = 0; x <= n; x++) p.Points.Add(new(x * .01f, 0, y * .01f));
        for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) { int a = y * (n + 1) + x; p.Faces.Add([a, a + n + 1, a + n + 2, a + 1]); }
        var clock = System.Diagnostics.Stopwatch.StartNew();
        p.ExtrudeFaces(Enumerable.Range(0, 20000), .1f, .2f);
        Assert.True(clock.Elapsed.TotalSeconds < 5, $"Took {clock.Elapsed.TotalSeconds:0.0} s");
    }
}
