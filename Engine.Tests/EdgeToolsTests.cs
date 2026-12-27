using System.Text.Json;
using Studio;

namespace Studio.Tests;

// Bevel, bridge, fill, dissolve and edge loops (Studio/Engine/EdgeTools.cs), checked against exact geometry.
public class EdgeToolsTests
{
    const float L = .36f;   // The side of the built-in cube.

    static V[][] Triangles(Prop p) => Enumerable.Range(0, p.Faces.Count)
        .SelectMany(i => Polygon.Triangles(p, i).Select(t => new[] { p.Points[p.Faces[i][t.a]], p.Points[p.Faces[i][t.b]], p.Points[p.Faces[i][t.c]] })).ToArray();
    static double Volume(Prop p)
    {
        V o = p.Points[0]; double sum = 0;
        foreach (var t in Triangles(p)) { V c = V.Cross(t[1] - o, t[2] - o); sum += V.Dot(t[0] - o, c) / 6.0; }
        return sum;
    }
    static V Area(Prop p, int face)
    {
        var f = p.Faces[face]; V n = default;
        for (int i = 2; i < f.Length; i++) n += V.Cross(p.Points[f[i - 1]] - p.Points[f[0]], p.Points[f[i]] - p.Points[f[0]]);
        return n / 2;
    }
    // Finite points, no face with a corner twice or without area, no edge used twice in the same direction.
    static void AssertClean(Prop p, string what = "")
    {
        p.Check();
        Assert.All(p.Points, v => Assert.True(float.IsFinite(v.X + v.Y + v.Z)));
        var runs = new HashSet<(int, int)>();
        for (int i = 0; i < p.Faces.Count; i++)
        {
            var f = p.Faces[i];
            Assert.True(f.Distinct().Count() == f.Length, $"{what}: face {i} has a corner twice");
            float around = f.Select((v, k) => V.Distance(p.Points[v], p.Points[f[(k + 1) % f.Length]])).Sum();
            Assert.True(Area(p, i).Length() > around * around * 1e-6f, $"{what}: face {i} ({f.Length} corners) has no area {string.Join(" ", f.Select(v => p.Points[v]))}");
            for (int k = 0; k < f.Length; k++) Assert.True(runs.Add((f[k], f[(k + 1) % f.Length])), $"{what}: face {i} runs against its neighbour");
        }
    }
    static void AssertSolid(Prop p, string what = "") { AssertClean(p, what); Mesh.AssertWatertight(p); Assert.True(Volume(p) > 0, what + ": inside out"); }
    // For a body that bulges everywhere, each face must look away from the middle.
    static void AssertOutward(Prop p, V middle = default)
    {
        for (int i = 0; i < p.Faces.Count; i++)
            Assert.True(V.Dot(Area(p, i), p.Faces[i].Aggregate(V.Zero, (s, v) => s + p.Points[v]) / p.Faces[i].Length - middle) > 0, $"Face {i} is turned inwards");
    }
    static List<(int, int)> AllEdges(Prop p) => p.Faces.SelectMany(f => f.Select((v, k) => EdgeMap.Key(v, f[(k + 1) % f.Length]))).Distinct().ToList();
    static int Near(Prop p, V at) => Enumerable.Range(0, p.Points.Count).MinBy(i => V.Distance(p.Points[i], at));
    static Prop Cube() => Prop.Primitive("Cube");
    // A flat-sided cube with n x n faces on each side.
    static Prop Blocks(int n)
    {
        var p = new Prop { Name = "Blocks" }; var ids = new Dictionary<(int, int, int), int>();
        int At(int x, int y, int z) => ids.TryGetValue((x, y, z), out int i) ? i : ids[(x, y, z)] = Add(new V(x, y, z) / n * L - new V(L / 2));
        int Add(V v) { p.Points.Add(v); return p.Points.Count - 1; }
        for (int a = 0; a < n; a++) for (int b = 0; b < n; b++)
        {
            p.Faces.Add([At(a, b, n), At(a + 1, b, n), At(a + 1, b + 1, n), At(a, b + 1, n)]);
            p.Faces.Add([At(a, b, 0), At(a, b + 1, 0), At(a + 1, b + 1, 0), At(a + 1, b, 0)]);
            p.Faces.Add([At(n, a, b), At(n, a + 1, b), At(n, a + 1, b + 1), At(n, a, b + 1)]);
            p.Faces.Add([At(0, a, b), At(0, a, b + 1), At(0, a + 1, b + 1), At(0, a + 1, b)]);
            p.Faces.Add([At(b, n, a), At(b, n, a + 1), At(b + 1, n, a + 1), At(b + 1, n, a)]);
            p.Faces.Add([At(b, 0, a), At(b + 1, 0, a), At(b + 1, 0, a + 1), At(b, 0, a + 1)]);
        }
        return p;
    }
    // An outline in X and Y pulled out along Z.
    static Prop Pulled(params (float X, float Y)[] outline)
    {
        var p = new Prop { Name = "Pulled" }; int n = outline.Length;
        foreach (float z in new[] { -.1f, .1f }) foreach (var (x, y) in outline) p.Points.Add(new(x, y, z));
        p.Faces.Add(Enumerable.Range(0, n).Reverse().ToArray()); p.Faces.Add(Enumerable.Range(n, n).ToArray());
        for (int i = 0; i < n; i++) p.Faces.Add([i, (i + 1) % n, (i + 1) % n + n, i + n]);
        return p;
    }
    static Prop LShape() => Pulled((0, 0), (.3f, 0), (.3f, .1f), (.1f, .1f), (.1f, .3f), (0, .3f));
    static Prop Grid(int n)
    {
        var p = new Prop { Name = "Grid" };
        for (int y = 0; y <= n; y++) for (int x = 0; x <= n; x++) p.Points.Add(new(x * .1f, y * .1f, 0));
        for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) { int a = y * (n + 1) + x; p.Faces.Add([a, a + 1, a + n + 2, a + n + 1]); }
        return p;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    public void OneCubeEdgeIsCutToTheExactShape(int segments)
    {
        var p = Cube(); const float w = .06f;
        Assert.Equal(w, p.BevelEdges([(5, 4)], w, segments));
        AssertSolid(p); AssertOutward(p);
        Assert.Equal(8 + 2 * segments, p.Points.Count); Assert.Equal(6 + segments, p.Faces.Count);
        // What is left of the corner square is a fan of triangles inside the circle.
        double left = segments * w * w * Math.Sin(Math.PI / 2 / segments) / 2;
        Assert.Equal(L * L * L - (w * w - left) * L, Volume(p), 6);
        V axis = new(0, L / 2 - w, L / 2 - w);
        Assert.Equal(2 * segments + 2, p.Points.Count(v => MathF.Abs((v - axis with { X = v.X }).Length() - w) < 1e-6f && v.Y >= axis.Y - 1e-6f && v.Z >= axis.Z - 1e-6f));
    }

    [Fact]
    public void ALoopRoundTheTopIsMitred()
    {
        var p = Cube(); const double w = .05;
        p.BevelEdges([(4, 5), (5, 6), (6, 7), (7, 4)], (float)w);
        AssertSolid(p); AssertOutward(p);
        Assert.Equal(10, p.Faces.Count); Assert.Equal(12, p.Points.Count);
        Assert.Equal(L * L * L - (2 * L * w * w - 4 * w * w * w / 3), Volume(p), 6);
        var round = Cube(); round.BevelEdges([(4, 5), (5, 6), (6, 7), (7, 4)], (float)w, 4);
        AssertSolid(round); AssertOutward(round); Assert.Equal(6 + 16, round.Faces.Count);
        Assert.True(Volume(round) > Volume(p));
    }

    [Fact]
    public void AllCubeEdgesGiveTheExactChamferedCube()
    {
        var p = Cube(); const double w = .05;
        p.BevelEdges(AllEdges(p), (float)w);
        AssertSolid(p); AssertOutward(p);
        Assert.Equal(24, p.Points.Count); Assert.Equal(26, p.Faces.Count);
        Assert.Equal(L * L * L - 6 * w * w * (L - 2 * w) - 8 * 5 / 6.0 * w * w * w, Volume(p), 6);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(7)]
    [InlineData(8)]
    public void RoundedCubeCornersLieOnABall(int segments)
    {
        var p = Cube(); const float w = .05f;
        p.BevelEdges(AllEdges(p), w, segments);
        AssertSolid(p); AssertOutward(p);
        float inner = L / 2 - w;
        // The nearest spot of the shrunken cube is exactly w away from every point of a rounded one.
        Assert.All(p.Points, v => Assert.Equal(w, V.Distance(v, V.Clamp(v, new(-inner), new(inner))), 5));
        double full = Math.Pow(L - 2 * w, 3) + 6 * w * Math.Pow(L - 2 * w, 2) + 3 * Math.PI * w * w * (L - 2 * w) + 4 / 3.0 * Math.PI * w * w * w;
        Assert.InRange(Volume(p), full * (1 - .03 / (segments * segments) * 4), full);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void TwoAndThreeEdgesMeetingAtACornerStaySolid(int segments)
    {
        var two = Cube(); two.BevelEdges([(4, 5), (5, 6)], .05f, segments); AssertSolid(two); AssertOutward(two);
        var three = Cube(); three.BevelEdges([(4, 5), (5, 6), (1, 5)], .05f, segments); AssertSolid(three); AssertOutward(three);
        // The old corner is gone, also from the middle of the cap.
        V corner = new(L / 2, L / 2, L / 2);
        Assert.All(three.Points, v => Assert.True(V.Distance(v, corner) > .03f));
        if (segments > 1) Assert.Contains(three.Points, v => v.X > L / 2 - .045f && v.Y > L / 2 - .045f && v.Z > L / 2 - .045f);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void AnEdgeMayEndAtAPointWithFourOrMoreEdges(int segments)
    {
        // Half way along a ridge, and in the middle of a flat side.
        var p = Blocks(2); int mid = Near(p, new(0, L / 2, L / 2)), end = Near(p, new(L / 2, L / 2, L / 2)), flat = Near(p, new(0, 0, L / 2));
        p.BevelEdges([(mid, end)], .04f, segments); AssertSolid(p); AssertOutward(p);
        p = Blocks(2); double before = Volume(p);
        p.BevelEdges([(flat, Near(p, new(L / 2, 0, L / 2)))], .04f, segments); AssertSolid(p);
        Assert.InRange(Volume(p), before - .04 * .04 * .04, before + 1e-7);
        // The pole of a sphere has twenty four.
        p = Prop.Primitive("Sphere"); p.BevelEdges([(0, 1)], .01f, segments); AssertSolid(p); AssertOutward(p);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    public void AFullLoopRoundASphereAndACylinderStaysSolid(int segments)
    {
        var p = Prop.Primitive("Sphere"); int a = Near(p, new(.18f, 0, 0)); int b = p.Neighbors()[a].First(i => MathF.Abs(p.Points[i].Y) < 1e-5f);
        var loop = p.EdgeLoop(a, b); Assert.Equal(24, loop.Count);
        int faces = p.Faces.Count; p.BevelEdges(loop, .01f, segments);
        AssertSolid(p); AssertOutward(p); Assert.Equal(faces + 24 * segments, p.Faces.Count);
        p = Prop.Primitive("Cylinder"); double before = Volume(p);
        var rims = p.SharpEdges(45); Assert.Equal(48, rims.Count);
        p.BevelEdges(rims, .03f, segments); AssertSolid(p); AssertOutward(p); Assert.True(Volume(p) < before);
        Assert.Equal(26 + 48 * segments, p.Faces.Count);
    }

    [Fact]
    public void AConcaveEdgeIsFilledInsteadOfCut()
    {
        var p = LShape(); double before = Volume(p); const double w = .03;
        p.BevelEdges([(3, 9)], (float)w);
        AssertSolid(p); Assert.Equal(before + w * w / 2 * .2, Volume(p), 6);
        // An outside edge that ends in the inside corner is cut straight through to the wall it ends on.
        p = LShape(); p.BevelEdges([(3, 4)], (float)w); AssertSolid(p); Assert.Equal(before - w * w / 2 * .2, Volume(p), 6);
        p = LShape(); p.BevelEdges([(2, 3), (3, 4)], (float)w); AssertSolid(p); Assert.Equal(before - w * w / 2 * .4 - w * w * w / 3, Volume(p), 6);
        // A corner where edges go in and out at once.
        foreach (int s in new[] { 1, 4 })
        {
            p = LShape(); p.BevelEdges([(3, 9), (3, 2), (3, 4)], .03f, s); AssertSolid(p);
            p = LShape(); p.BevelEdges(AllEdges(p), .03f, s); AssertSolid(p);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void NearlyStraightEdgesAndPointsWithTwoEdgesWork(int segments)
    {
        // Point 1 lies in the middle of a straight edge, and point 2 a hair off it.
        var p = Pulled((0, 0), (.1f, 0), (.2f, -.0001f), (.3f, 0), (.3f, .3f), (0, .3f));
        p.BevelEdges([(0, 1), (1, 2), (2, 3)], .03f, segments); AssertSolid(p); AssertOutward(p, new(.15f, .15f, 0));
        p = Pulled((0, 0), (.1f, 0), (.2f, -.0001f), (.3f, 0), (.3f, .3f), (0, .3f));
        p.BevelEdges([(0, 1)], .03f, segments); AssertSolid(p);
        p = Pulled((0, 0), (.1f, 0), (.2f, -.0001f), (.3f, 0), (.3f, .3f), (0, .3f));
        p.BevelEdges([(1, 7)], .03f, segments); AssertSolid(p);
        // One extra point that only two faces share.
        p = Cube(); p.Points.Add((p.Points[4] + p.Points[5]) / 2);
        p.Faces[1] = [4, 8, 5, 6, 7]; p.Faces[2] = [0, 1, 5, 8, 4];
        p.BevelEdges([(4, 8)], .03f, segments); AssertSolid(p);
        p = Cube(); p.Points.Add((p.Points[4] + p.Points[5]) / 2);
        p.Faces[1] = [4, 8, 5, 6, 7]; p.Faces[2] = [0, 1, 5, 8, 4]; const float w = .03f;
        p.BevelEdges([(4, 8), (8, 5)], w); AssertSolid(p); Assert.Equal(L * L * L - w * w / 2 * L, Volume(p), 6);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void OpenMeshesKeepOneBorder(int segments)
    {
        // A sheet folded along its middle, cut along the whole fold.
        var p = Grid(4); for (int i = 0; i < p.Points.Count; i++) p.Points[i] = p.Points[i] with { Z = -MathF.Abs(p.Points[i].X - .2f) };
        var fold = Enumerable.Range(0, 4).Select(i => (i * 5 + 2, i * 5 + 7)).ToArray();
        p.BevelEdges([.. fold, (0, 1)], .02f, segments); AssertClean(p);
        int border = AllEdges(p).Count(e => new EdgeMap(p).Uses(e.Item1, e.Item2) == 1);
        Assert.Equal(16 + 2 * segments, border); Assert.Equal(16 + 4 * segments, p.Faces.Count);
        var start = AllEdges(p).First(e => new EdgeMap(p).Uses(e.Item1, e.Item2) == 1);
        Assert.Equal(border, p.EdgeLoop(start.Item1, start.Item2).Count);
        // Only the last edge of the fold, and two cuts reaching the same border point.
        p = Grid(4); p.BevelEdges([(2, 7)], .02f, segments); AssertClean(p);
        p = Pulled((0, 0), (.3f, 0), (.3f, .3f), (0, .3f)); p.DeleteFaces([0]); p.BevelEdges(AllEdges(p), .02f, segments); AssertClean(p);
    }

    [Fact]
    public void WidthIsLimitedSoCutsNeverCross()
    {
        var p = Cube(); float used = p.BevelEdges(AllEdges(p), 5); Assert.InRange(used, L * .48f, L * .5f); AssertSolid(p); AssertOutward(p);
        p = Cube(); used = p.BevelEdges([(4, 5)], 5, 3); Assert.InRange(used, L * .97f, L); AssertSolid(p); AssertOutward(p);
        // The arm of the L is .1 thick, so the cut must stop there although every edge is longer.
        p = LShape(); used = p.BevelEdges(AllEdges(p), 5, 2); Assert.InRange(used, .04f, .05f); AssertSolid(p);
        // A notch from the other side: no edge ends beside it, the outline itself limits the width.
        p = Pulled((0, 0), (.4f, 0), (.4f, .3f), (.21f, .3f), (.2f, .02f), (.19f, .3f), (0, .3f));
        used = p.BevelEdges([(0, 1)], .1f); Assert.InRange(used, .015f, .02f); AssertSolid(p);
    }

    [Fact]
    public void ProblemsAreFoundBeforeAnythingChanges()
    {
        void Refuses(Prop p, Action<Prop> edit, string says)
        {
            string before = JsonSerializer.Serialize(p);
            Assert.Contains(says, Assert.Throws<InvalidOperationException>(() => edit(p)).Message);
            Assert.Equal(before, JsonSerializer.Serialize(p));
        }
        Refuses(Cube(), p => p.BevelEdges([], .1f), "at least one edge");
        Refuses(Cube(), p => p.BevelEdges([(4, 6)], .1f), "no edge between points 4 and 6");
        Refuses(Cube(), p => p.BevelEdges([(4, 5)], 0), "more than zero");
        Refuses(Cube(), p => p.BevelEdges([(4, 5)], float.NaN), "more than zero");
        Refuses(Grid(2), p => p.BevelEdges([(0, 1)], .1f), "both sides");
        var flipped = Cube(); flipped.FlipFaces([1]); Refuses(flipped, p => p.BevelEdges([(4, 5)], .1f), "inside out");
        var third = Cube(); third.Points.Add(new(0, 1, 1)); third.Faces.Add([4, 5, 8]); Refuses(third, p => p.BevelEdges([(4, 5)], .1f), "clean surface");
        Refuses(third, p => p.BevelEdges([(5, 6)], .1f), "clean surface");
        var flat = Grid(1); flat.Faces.Add([.. flat.Faces[0].Reverse()]); Refuses(flat, p => p.BevelEdges([(0, 1)], .01f), "flat on each other");
        Refuses(Cube(), p => p.Bridge([(4, 5), (0, 1)]), "not on an open border");
        Refuses(Grid(2), p => p.Bridge([(0, 1), (1, 2)]), "exactly two");
        Refuses(Cube(), p => p.BridgeFaces([0, 1]), "already joined");
        Refuses(Cube(), p => p.BridgeFaces([1, 2]), "two groups");
        Refuses(Cube(), p => p.BridgeFaces([1, 9]), "faces 0 to 5");
        Refuses(Cube(), p => p.FillHole(4, 5), "border of a hole");
        Refuses(Grid(1), p => p.FillHole(0, 1), "single loose face");
    }

    [Fact]
    public void WhatPointsCarryIsMixedIn()
    {
        var p = Cube();
        p.Skin = new() { Names = ["left", "right"], Inverse = [M.Identity, M.Identity], Weights = p.Points.Select(v => v.X < 0 ? new Influence(0, 0, 0) : new Influence(1, 1, 0)).ToList() };
        p.Mask = p.Points.Select(v => v.Y > 0 ? 1f : 0f).ToArray();
        p.ShapeKeys = new() { ["Move"] = p.Points.Select(v => new V(v.Y, v.X, .1f)).ToArray() };
        p.BevelEdges(AllEdges(p), .05f, 1);
        AssertSolid(p); int n = p.Points.Count;
        Assert.Equal(n, p.Skin.Weights.Count); Assert.Equal(n, p.Mask!.Length); Assert.Equal(n, p.ShapeKeys["Move"].Length);
        for (int i = 0; i < n; i++)
        {
            // All three were even across the cube, so they must still be even across it.
            V v = p.Points[i]; float right = v.X / L + .5f;
            Assert.Equal(right, p.Skin.Weights[i].ToMix().GetValueOrDefault(1), 4);
            Assert.Equal(v.Y / L + .5f, p.Mask[i], 4);
            Assert.True(V.Distance(new(v.Y, v.X, .1f), p.ShapeKeys["Move"][i]) < 1e-4f);
        }
        var round = Cube(); round.Mask = Enumerable.Repeat(1f, 8).ToArray(); round.ShapeKeys = new() { ["Up"] = Enumerable.Repeat(V.UnitY, 8).ToArray() };
        round.BevelEdges(AllEdges(round), .05f, 5);
        Assert.All(round.Mask!, m => Assert.Equal(1, m, 4)); Assert.All(round.ShapeKeys["Up"], k => Assert.True(V.Distance(k, V.UnitY) < 1e-4f));
        var hole = Prop.Primitive("Cylinder"); hole.Mask = Enumerable.Repeat(1f, hole.Points.Count).ToArray();
        hole.DeleteFaces([0, hole.Faces.Count - 1]); hole.FillHole(0, 1); Assert.Equal(hole.Points.Count, hole.Mask!.Length);
    }

    [Fact]
    public void AFigureKeepsItsPaintedFace()
    {
        var p = new Figure().Create(); p.InitializePortrait(); p.Hair = new(); p.ShapeFace(new FaceShape(Jaw: .6f, Nose: .8f));
        var map = new EdgeMap(p);
        var edge = AllEdges(p).First(e => map.Uses(e.Item1, e.Item2) == 2 && p.Faces.Where(f => f.Contains(e.Item1) && f.Contains(e.Item2)).All(p.PortraitFront));
        p.BevelEdges(p.EdgeLoop(edge.Item1, edge.Item2), .002f, 2); p.Check();
        Assert.NotNull(p.Portrait); Assert.Contains(p.Faces, p.PortraitFront); Mesh.AssertWatertight(p);
    }

    const int Red = 0xD02020, Blue = 0x2030D0;
    static Prop Painted(Prop p, string projection)
    {
        p.InitTexturePaint(256, Red, projection);
        return p;
    }
    // Gives every face its own part of the picture, each in its own colour, with grey in between.
    static Prop Patchwork(Prop p, out int[] colours)
    {
        p.InitTexturePaint(256, 0x808080, "box"); int n = p.Faces.Count, side = (int)Math.Ceiling(Math.Sqrt(n)), cell = 256 / side;
        var of = new int[n];
        p.FaceUvs = [.. Enumerable.Range(0, n).Select(i =>
        {
            of[i] = 0x090000 * (i + 1) + 0x35 * i; int x0 = i % side * cell, y0 = i / side * cell;
            for (int y = 2; y < cell - 2; y++) for (int x = 2; x < cell - 2; x++) p.PaintPixels![(y0 + y) * 256 + x0 + x] = RecipeColor.WithAlpha(of[i], 255);
            Vector2 middle = new Vector2(x0 + cell / 2f, y0 + cell / 2f) / 255; int c = p.Faces[i].Length;
            return Enumerable.Range(0, c).Select(k => middle + new Vector2(MathF.Cos(k * MathF.Tau / c), MathF.Sin(k * MathF.Tau / c)) * (cell / 2f - 5) / 255).ToArray();
        })];
        p.SyncPaintPng(); colours = of; return p;
    }
    static int Colour(Prop p, Vector2 uv) => p.PaintPixels![(int)MathF.Round(uv.Y * (p.PaintHeight - 1)) * p.PaintWidth + (int)MathF.Round(uv.X * (p.PaintWidth - 1))] & 0xffffff;
    // Every face shows one colour only, from its middle to all of its corners.
    static void AssertPatchwork(Prop p, int[] colours)
    {
        Assert.Equal(p.Faces.Count, p.FaceUvs!.Count);
        for (int i = 0; i < p.Faces.Count; i++)
        {
            var uv = p.FaceUvs[i]; Assert.Equal(p.Faces[i].Length, uv.Length);
            Vector2 middle = uv.Aggregate(Vector2.Add) / uv.Length; int colour = Colour(p, middle);
            Assert.Contains(colour, colours);
            Assert.All(uv, u => Assert.Equal(colour, Colour(p, Vector2.Lerp(u, middle, .02f))));
        }
    }

    [Fact]
    public void SeparatePiecesOfAPictureNeverRunTogether()
    {
        foreach (int s in new[] { 1, 2, 3, 5 })
        {
            var p = Patchwork(Cube(), out var c); p.BevelEdges(AllEdges(p), .05f, s); AssertPatchwork(p, c); AssertSolid(p);
            p = Patchwork(Cube(), out c); p.BevelEdges([(4, 5), (5, 6)], .05f, s); AssertPatchwork(p, c);
            p = Patchwork(Cube(), out c); p.BevelEdges([(4, 5)], .05f, s); AssertPatchwork(p, c);
        }
        var q = Patchwork(Cube(), out var d); q.DeleteFaces([1]); q.FillHole(4, 5); AssertPatchwork(q, d); AssertSolid(q);
        q = Patchwork(Cube(), out d); q.DissolveEdges([(4, 5)]); Assert.Equal(5, q.Faces.Count); AssertPatchwork(q, d);
    }

    [Fact]
    public void AContinuousPictureStaysWhereItIs()
    {
        // Seen from the front, the picture is laid straight over the sheet: place on the picture = place in space.
        var p = Grid(4); Painted(p, "frontback"); p.FaceUvs = p.Faces.Select(f => f.Select(v => new Vector2(p.Points[v].X, p.Points[v].Y) * 2).ToArray()).ToList();
        void Same() { for (int i = 0; i < p.Faces.Count; i++) for (int k = 0; k < p.Faces[i].Length; k++) Assert.True(Vector2.Distance(p.FaceUvs![i][k], new Vector2(p.Points[p.Faces[i][k]].X, p.Points[p.Faces[i][k]].Y) * 2) < 1e-4f); }
        p.BevelEdges([(6, 7), (7, 8), (7, 12), (12, 13)], .02f, 2); AssertClean(p); Same();
        p.DissolveEdges(AllEdges(p).Take(20)); AssertClean(p); Same();
        int hole = p.Faces.FindIndex(f => f.All(v => p.Points[v].X is > .05f and < .35f && p.Points[v].Y is > .05f and < .35f)); var rim = p.Faces[hole];
        p.DeleteFaces([hole]); var start = AllEdges(p).Where(e => new EdgeMap(p).Uses(e.Item1, e.Item2) == 1).First(e => p.EdgeLoop(e.Item1, e.Item2).Count == rim.Length);
        Assert.Equal(1, p.FillHole(start.Item1, start.Item2)); Same();
    }

    [Fact]
    public void LoopsRunStraightAndAlongBorders()
    {
        var p = Blocks(3); int a = Near(p, new(-L / 6, L / 2, L / 6)), b = Near(p, new(L / 6, L / 2, L / 6));
        var loop = p.EdgeLoop(a, b); Assert.Equal(12, loop.Count); Assert.Contains(EdgeMap.Key(a, b), loop);
        Assert.All(loop, e => Assert.True(e.Item1 < e.Item2)); Assert.All(loop.SelectMany(e => new[] { e.Item1, e.Item2 }), i => Assert.Equal(L / 6, p.Points[i].Z, 5));
        Assert.Equal(loop.Order(), p.EdgeLoop(b, a).Order());
        // It stops where three edges meet.
        Assert.Equal([(4, 5)], Cube().EdgeLoop(5, 4));
        Assert.Empty(Cube().EdgeLoop(4, 6)); Assert.Empty(Cube().EdgeLoop(4, 99)); Assert.Empty(Cube().EdgeLoop(-1, 4));
        var g = Grid(3); Assert.Equal(12, g.EdgeLoop(0, 1).Count); Assert.Equal(3, g.EdgeLoop(5, 6).Count); Assert.Equal([(6, 7), (5, 6), (4, 5)], g.EdgeLoop(6, 5));
        g.DeleteFaces([4]); Assert.Equal(4, g.EdgeLoop(5, 6).Count); Assert.Equal(12, g.EdgeLoop(1, 0).Count);
    }

    [Fact]
    public void BridgeJoinsTwoHolesWithLittleTwist()
    {
        // A cylinder without its caps, inside a wider one: joining the rims gives a tube with walls.
        var p = Prop.Primitive("Cylinder"); int n = p.Points.Count; double outer = Volume(p);
        p.Faces = p.Faces.Skip(1).Take(24).ToList();
        p.Points.AddRange(p.Points.Take(n).Select(v => new V(v.X * .5f, v.Y, v.Z * .5f)).ToArray());
        p.Faces.AddRange(p.Faces.Take(24).Select(f => f.Reverse().Select(i => i + n).ToArray()).ToArray());
        int low = 0, high = Near(p, new(.18f, .18f, 0)), lowIn = n, highIn = Near(p, new(.09f, .18f, 0));
        int Next(int i) => p.Neighbors()[i].First(j => MathF.Abs(p.Points[j].Y - p.Points[i].Y) < 1e-5f);
        Assert.Equal(24, p.Bridge([.. p.EdgeLoop(low, Next(low)), .. p.EdgeLoop(lowIn, Next(lowIn))]));
        high = Near(p, new(.18f, .18f, 0)); highIn = Near(p, new(.09f, .18f, 0));
        Assert.Equal(24, p.Bridge([.. p.EdgeLoop(high, Next(high)), .. p.EdgeLoop(highIn, Next(highIn))]));
        AssertSolid(p); Assert.Equal(outer * .75, Volume(p), 6);
        // No cross edge leans: each joins the points straight across from each other.
        Assert.All(p.Faces.Skip(48), f => Assert.Equal(4, f.Select(i => new Vector2(p.Points[i].X, p.Points[i].Z)).Distinct().Count()));
        Assert.All(AllEdges(p), e => Assert.True(V.Distance(p.Points[e.Item1], p.Points[e.Item2]) < .37f));
    }

    [Theory]
    [InlineData(4, 24)]
    [InlineData(24, 5)]
    [InlineData(7, 7)]
    [InlineData(3, 40)]
    public void RimsMayHaveDifferentCounts(int lower, int upper)
    {
        // Two flat discs, both facing up. One must be turned over to give a closed body.
        foreach (bool facing in new[] { true, false })
        {
            var p = new Prop { Name = "Discs" };
            foreach (var (n, y) in new[] { (lower, 0f), (upper, .3f) })
            {
                int at = p.Points.Count; for (int i = 0; i < n; i++) p.Points.Add(new(.2f * MathF.Cos(i * MathF.Tau / n + .3f), y, -.2f * MathF.Sin(i * MathF.Tau / n + .3f)));
                p.Faces.Add(Enumerable.Range(at, n).ToArray());
            }
            if (facing) p.FlipFaces([0]);
            Assert.Equal(Math.Max(lower, upper), p.Bridge([(0, 1), .. p.EdgeLoop(0, 1), .. p.EdgeLoop(lower, lower + 1)]));
            AssertSolid(p); AssertOutward(p, new(0, .15f, 0));
        }
    }

    [Fact]
    public void OpenStringsOfEdgesAreJoinedToo()
    {
        // Two sheets side by side with a gap, three edges on one and two on the other.
        var p = Grid(3); int n = p.Points.Count; p.Points.AddRange(Grid(2).Points.Select(v => new V(v.X + .4f, v.Y * 1.5f, 0)).ToArray());
        p.Faces.AddRange(Grid(2).Faces.Select(f => f.Select(i => i + n).ToArray()).ToArray());
        Assert.Equal(3, p.Bridge([(3, 7), (7, 11), (11, 15), (n, n + 3), (n + 3, n + 6)]));
        AssertClean(p); Assert.All(Enumerable.Range(0, p.Faces.Count), i => Assert.True(Area(p, i).Z > 0));
        Assert.Equal(.3 * .3 + .2 * .3 + .1 * .3, Enumerable.Range(0, p.Faces.Count).Sum(i => Area(p, i).Z), 5);
    }

    [Fact]
    public void BridgedFacesMakeATunnelOrATube()
    {
        var p = Blocks(3); int top = p.Faces.FindIndex(f => f.All(i => p.Points[i].Y > .17f && MathF.Abs(p.Points[i].X) < .07f && MathF.Abs(p.Points[i].Z) < .07f));
        int bottom = p.Faces.FindIndex(f => f.All(i => p.Points[i].Y < -.17f && MathF.Abs(p.Points[i].X) < .07f && MathF.Abs(p.Points[i].Z) < .07f));
        Assert.Equal(4, p.BridgeFaces([top, bottom])); AssertSolid(p); Assert.Equal(L * L * L * 8 / 9, Volume(p), 6);
        // Two cubes in one mesh, joined by a square tube.
        p = Cube(); p.Points.AddRange(Cube().Points.Select(v => v + new V(1, 0, 0)).ToArray()); p.Faces.AddRange(Cube().Faces.Select(f => f.Select(i => i + 8).ToArray()).ToArray());
        Assert.Equal(4, p.BridgeFaces([3, 6 + 5])); AssertSolid(p); Assert.Equal(L * L * (1 + L), Volume(p), 6);
        p = Patchwork(Blocks(2), out var colours); Assert.Equal(4, p.BridgeFaces([.. Enumerable.Range(0, p.Faces.Count).Where(i => p.Faces[i].All(v => p.Points[v].Z > .17f)).Take(1),
            .. Enumerable.Range(0, p.Faces.Count).Where(i => p.Faces[i].All(v => p.Points[v].Z < -.17f)).Take(1)]));
        AssertPatchwork(p, colours);
    }

    [Fact]
    public void HolesAreClosedFlatOrRoundAMiddlePoint()
    {
        var p = Cube(); p.DeleteFaces([1]); Assert.Equal(1, p.FillHole(5, 4)); AssertSolid(p); AssertOutward(p); Assert.Equal(L * L * L, Volume(p), 6);
        // Around a corner of a cube the border is bent, so it needs a middle point.
        p = Blocks(2); V corner = new(L / 2); p.DeleteFaces(Enumerable.Range(0, p.Faces.Count).Where(i => p.Faces[i].Any(v => V.Distance(p.Points[v], corner) < .01f)));
        var rim = AllEdges(p).First(e => new EdgeMap(p).Uses(e.Item1, e.Item2) == 1); Assert.Equal(6, p.FillHole(rim.Item1, rim.Item2)); AssertSolid(p); AssertOutward(p);
        // Two holes that touch at one point are filled one at a time.
        p = Blocks(3); int mid = Near(p, new(L / 6, L / 6, L / 2));
        var around = Enumerable.Range(0, p.Faces.Count).Where(i => p.Faces[i].Contains(mid)).ToArray(); int first = around[0];
        int across = around.First(i => p.Faces[i].Intersect(p.Faces[first]).Count() == 1); p.DeleteFaces([first, across]);
        var (closed, left) = p.FillAllHoles(); Assert.Equal((2, 0), (closed, left)); AssertSolid(p); Assert.Equal(L * L * L, Volume(p), 6);
        Assert.Equal((0, 0), p.FillAllHoles());
    }

    [Fact]
    public void DissolvingMergesFacesAndTidiesStraightPoints()
    {
        var p = Blocks(2); int middle = Near(p, new(0, 0, L / 2));
        var cross = p.Neighbors()[middle].Select(i => (middle, i)).ToArray();
        Assert.Equal(4, p.DissolveEdges(cross)); AssertSolid(p); Assert.Equal(21, p.Faces.Count); Assert.Equal(25, p.Points.Count);
        Assert.Equal(L * L * L, Volume(p), 6);
        // Every edge that lies in a flat side goes, and the plain cube comes back.
        p = Blocks(3); var sharp = p.SharpEdges().ToHashSet();
        p.DissolveEdges(AllEdges(p).Where(e => !sharp.Contains(e))); AssertSolid(p);
        Assert.Equal(6, p.Faces.Count); Assert.Equal(8, p.Points.Count); Assert.Equal(L * L * L, Volume(p), 6);
        // A point with its own joint weight is not straight in every pose, so it stays.
        p = Blocks(2); p.Skin = new() { Names = ["a", "b"], Inverse = [M.Identity, M.Identity], Weights = p.Points.Select((_, i) => new Influence(i == 0 ? 1 : 0, 0, 0)).ToList() };
        sharp = p.SharpEdges().ToHashSet(); p.DissolveEdges(AllEdges(p).Where(e => !sharp.Contains(e))); Assert.True(p.Points.Count >= 8); p.Check();
        // Border edges have nothing to merge with, and a body can't be dissolved to nothing.
        Assert.Equal(0, Grid(2).DissolveEdges([(0, 1)])); Assert.Equal(0, Cube().DissolveEdges([(4, 6)]));
        p = Cube(); p.DissolveEdges(AllEdges(p)); AssertClean(p); Mesh.AssertWatertight(p); Assert.True(p.Faces.Count >= 3);
        // The middle of a ring of faces can't be merged into one face with a hole.
        p = Grid(3); p.DissolveEdges([(0 + 1, 5), (2, 6), (4, 5), (8, 9), (9, 13), (10, 14), (6, 7), (10, 11)]); AssertClean(p); Assert.Equal(.09, Enumerable.Range(0, p.Faces.Count).Sum(i => Area(p, i).Z), 5);
    }

    [Fact]
    public void SharpEdgesGoByTheAngleBetweenFaces()
    {
        Assert.Equal(12, Cube().SharpEdges().Count); Assert.Empty(Cube().SharpEdges(90)); Assert.Equal(12, Cube().SharpEdges(89).Count);
        Assert.Equal(48, Prop.Primitive("Cylinder").SharpEdges().Count); Assert.Equal(72, Prop.Primitive("Cylinder").SharpEdges(10).Count); Assert.Empty(Grid(3).SharpEdges(0));
    }

    static Session With(string shape) { var s = new Session(); s.Run("new Empty"); s.Run("prop " + shape); return s; }

    [Theory]
    [InlineData("cube", "edge bevel 0.02 3 4-5 6-5", 6 + 6)]
    [InlineData("cube", "edge bevel 0.02 1 sharp", 26)]
    [InlineData("cylinder", "edge bevel 0.02 2 sharp 45", 26 + 96)]
    [InlineData("cube", "edge dissolve 4-5", 5)]
    public void InstructionsWorkAndUndoGivesTheOldMeshBack(string shape, string command, int faces)
    {
        var s = With(shape); string before = s.Scene.Pack();
        s.Run(command); Assert.Equal(faces, s.Scene.Props[0].Faces.Count);
        s.Run("undo"); Assert.Equal(before, s.Scene.Pack());
    }

    [Fact]
    public void OpeningsAreBridgedAndFilledByInstruction()
    {
        var s = With("cube"); var p = s.Scene.Props[0];
        p.DeleteFaces([1]); s.Run("edge fill 5-4"); AssertSolid(p); s.Run("undo"); p = s.Scene.Props[0]; Assert.Equal(5, p.Faces.Count);
        s.Run("edge fill all"); AssertSolid(p); Assert.Contains("Filled 1 hole in", s.Log[^1]);
        s.Run("edge loop 4-5"); Assert.Contains("4-5", s.Log[^1]);
        s = With("cylinder"); p = s.Scene.Props[0]; int faces = p.Faces.Count;
        p.ExtrudeFaces([0], 0, .5f); p.ExtrudeFaces([faces - 1], 0, .5f);
        s.Run($"edge bridge-faces 0 {faces - 1}"); AssertSolid(p);
        s = With("plane"); p = s.Scene.Props[0]; p.Points.AddRange(p.Points.Select(v => v + new V(0, .2f, 0)).ToArray()); p.Faces.Add([4, 5, 6, 7]);
        s.Run("edge bridge 0-1 1-2 2-3 3-0 4-5 5-6 6-7 7-4"); AssertSolid(p); Assert.Equal(6, p.Faces.Count);
    }

    [Theory]
    [InlineData("edge", "Write it like this")]
    [InlineData("edge melt 0-1", "Unknown edge instruction")]
    [InlineData("edge bevel 0.02 3", "Write it like this")]
    [InlineData("edge bevel 0 3 4-5", "more than zero")]
    [InlineData("edge bevel 0.02 9 4-5", "1 to 8")]
    [InlineData("edge bevel 0.02 2.5 4-5", "1 to 8")]
    [InlineData("edge bevel wide 2 4-5", "not a number")]
    [InlineData("edge bevel 0.02 2 4-6", "no edge between points 4 and 6")]
    [InlineData("edge bevel 0.02 2 4-x", "is not an edge")]
    [InlineData("edge bevel 0.02 2 sharp 95", "no edges sharper")]
    [InlineData("edge bevel 0.02 2 sharp 200", "0 to 180")]
    [InlineData("edge bridge 4-5 0-1", "not on an open border")]
    [InlineData("edge bridge", "at least one edge")]
    [InlineData("edge bridge-faces 0 7", "not a face")]
    [InlineData("edge bridge-faces 0 1", "already joined")]
    [InlineData("edge fill all", "no holes")]
    [InlineData("edge fill 4-5", "border of a hole")]
    [InlineData("edge dissolve 4-6", "no edge between")]
    public void AMistakeChangesNothingAndLeavesNoUndoStep(string command, string says)
    {
        var s = With("cube"); string before = s.Scene.Pack();
        Assert.Contains(says, Assert.ThrowsAny<Exception>(() => s.Run(command)).Message);
        Assert.Equal(before, s.Scene.Pack());
        s.Run("undo"); Assert.Empty(s.Scene.Props);
    }

    static Prop Shape(int kind) => kind switch
    {
        0 => Cube(), 1 => Blocks(3), 2 => Prop.Primitive("Sphere"), 3 => Prop.Primitive("Cylinder"), 4 => LShape(), 5 => Prop.Primitive("Cone"),
        6 => Bumpy(), 7 => Star(), _ => Bossed()
    };
    static Prop Star() => Pulled([.. Enumerable.Range(0, 10).Select(i => ((i % 2 == 0 ? .3f : .15f) * MathF.Cos(i * MathF.Tau / 10), (i % 2 == 0 ? .3f : .15f) * MathF.Sin(i * MathF.Tau / 10)))]);
    static Prop Bossed() { var p = Blocks(3); p.ExtrudeFaces([24, 26, 28], .08f, .2f); p.ExtrudeFaces([25, 27], -.03f, .3f); return p; }
    // Rough on purpose: the first block sits on a corner and leans over it.
    static Prop Bumpy()
    {
        var p = Blocks(3); p.ExtrudeFaces([0, 7, 20], .08f, .2f); p.ExtrudeFaces([30, 41], -.03f, .3f); return p;
    }

    [Fact]
    public void RandomEdgesOnManyShapesAlwaysGiveASolid()
    {
        var random = new Random(41); var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int round = 0; round < 2700 && clock.Elapsed.TotalSeconds < 5; round++)
        {
            int kind = round % 9, segments = random.Next(1, 7); var p = Shape(kind); if (round % 18 >= 9) p.InitTexturePaint(16, Red, "box");
            var all = AllEdges(p); double share = random.NextDouble(); share *= share;
            var chosen = all.Where(_ => random.NextDouble() < share).ToList(); if (chosen.Count == 0) chosen.Add(all[random.Next(all.Count)]);
            float width = (float)(.002 + random.NextDouble() * .1); double before = Volume(p);
            string what = $"round {round}, shape {kind}, {segments} segments, width {width}, edges {string.Join(' ', chosen.Take(12))}";
            float used = p.BevelEdges(chosen, width, segments);
            Assert.InRange(used, 1e-5f, width); AssertSolid(p, what);
            if (kind is 0 or 1 or 2 or 3 or 5) Assert.True(Volume(p) <= before * 1.0001, what);
            if (kind is 0 or 1 or 2 or 3) AssertOutward(p);
            if (kind is 4 or 7) Assert.True(Fold(p) > Math.Min(Fold(Shape(kind)), 0) - .05, what + ": folded");
        }
    }

    // How sharply the most folded edge turns: 1 is flat, 0 a square corner, -1 doubled back.
    static double Fold(Prop p) => new EdgeMap(p).Edges.Values.Min(f => (double)V.Dot(V.Normalize(Area(p, f[0].Face)), V.Normalize(Area(p, f[1].Face))));

    [Fact]
    public void RandomDissolvesAndHolesStayClosed()
    {
        var random = new Random(7);
        for (int round = 0; round < 120; round++)
        {
            var p = Shape(round % 9); double before = Volume(p);
            p.DissolveEdges(AllEdges(p).Where(_ => random.NextDouble() < .3)); AssertClean(p, $"dissolve {round}"); Mesh.AssertWatertight(p);
            p = Shape(round % 9); int face = random.Next(p.Faces.Count);
            p.DeleteFaces([face, random.Next(p.Faces.Count)]); var (closed, left) = p.FillAllHoles(); Assert.True(closed > 0 && left == 0); AssertSolid(p, $"fill {round}");
        }
    }
}
