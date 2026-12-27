using System.Text.Json;
using Studio;

namespace Studio.Tests;

public class ReshapeToolsTests
{
    const int Red = 0xD02020, Blue = 0x2030D0;

    static (Scene Scene, Rig Rig) Make(params Prop[] props)
    {
        var s = new Scene { Model = "Empty" }; s.Props.AddRange(props);
        var r = new Rig("Empty"); r.Update(s);
        return (s, r);
    }
    static void Set(Scene s, string track, Prop p, float x, float y, float z)
    {
        s.Values[$"{track}/{p.Id}/x"] = x; s.Values[$"{track}/{p.Id}/y"] = y; s.Values[$"{track}/{p.Id}/z"] = z;
    }
    static Prop Named(string kind, string name) { var p = Prop.Primitive(kind); p.Name = name; return p; }
    static void Near(V expected, V actual, float within = 1e-5f) => Assert.True(V.Distance(expected, actual) <= within, $"Expected {expected}, got {actual}");
    static string Why(Action action) => Assert.Throws<InvalidOperationException>(action).Message;
    static Session Run(params string[] lines)
    {
        var s = new Session();
        foreach (string line in lines.Prepend("new Empty")) s.Run(line);
        return s;
    }
    static string Refused(Session s, string line)
    {
        string before = s.Scene.Pack();
        string message = Why(() => s.Run(line));
        Assert.Equal(before, s.Scene.Pack());
        return message;
    }
    // Paints every face its own plain colour, on a picture where faces do not overlap.
    static Prop Painted(Prop p, int size = 256, int seed = 0)
    {
        Assert.True(p.LayOutFlat(size));
        p.InitTexturePaint(size, 0x808080);
        for (int i = 0; i < p.Faces.Count; i++)
        {
            int rgb = 0x203040 + (i * 53 + seed * 91) % 150 * 0x010000 + (i * 97 + seed * 31) % 150 * 0x100 + (i * 31 + seed) % 150;
            var uv = p.FaceUvs![i]; var low = uv.Aggregate(Vector2.Min) * (size - 1); var high = uv.Aggregate(Vector2.Max) * (size - 1);
            for (int y = Math.Max(0, (int)low.Y - 1); y <= Math.Min(size - 1, (int)high.Y + 1); y++)
                for (int x = Math.Max(0, (int)low.X - 1); x <= Math.Min(size - 1, (int)high.X + 1); x++) p.PaintPixels![y * size + x] = RecipeColor.WithAlpha(rgb, 255);
        }
        p.SyncPaintPng();
        return p;
    }
    // The colour in the middle of a face, as the picture and the exported file show it.
    static int Colour(Scene s, Prop p, int face)
    {
        if (p.PaintSurface() is not { } paint) return Convert.ToInt32(s.Colors.GetValueOrDefault(p.Id, "94B8EB"), 16);
        return AnimeShader.SampleNearest(paint, p.FaceUvs![face].Aggregate(Vector2.Add) / p.Faces[face].Length) & 0xffffff;
    }
    // Every face in the world: its middle, its direction and its colour, in a fixed order.
    static List<(V Middle, V Normal, int Colour)> Faces(Scene s, Rig r, params Prop[] props)
    {
        r.Update(s);
        return props.SelectMany(p => p.Faces.Select((f, i) => (f.Aggregate(V.Zero, (a, v) => a + r.Posed[p.Id][v]) / f.Length, p.Normal(i, r.Posed[p.Id]), Colour(s, p, i)))).ToList();
    }
    static void SameFaces(List<(V Middle, V Normal, int Colour)> expected, List<(V Middle, V Normal, int Colour)> actual, int colour = 0, bool turned = false)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (int i = 0; i < expected.Count; i++)
        {
            Near(expected[i].Middle, actual[i].Middle, 1e-4f);
            if (!turned) Near(expected[i].Normal, actual[i].Normal, 1e-2f);
            var (r, g, b) = RecipeColor.Unpack(expected[i].Colour); var (r2, g2, b2) = RecipeColor.Unpack(actual[i].Colour);
            Assert.True(Math.Max(Math.Abs(r - r2), Math.Max(Math.Abs(g - g2), Math.Abs(b - b2))) <= colour, $"Face {i}: {expected[i].Colour:X6} became {actual[i].Colour:X6}");
        }
    }
    static int[] Picture(Scene s, Rig r, bool smoothPaint = true)
    {
        r.Update(s);
        var canvas = new Painter { Spin = .5f, Tilt = .3f, Grid = false, Center = new(.4f, 0, 0), Zoom = .9f };
        s.Render = new() { Outlines = false, Bilinear = smoothPaint };
        canvas.Draw(s, r, 320, 240);
        return canvas.Rgb;
    }
    static void SamePicture(int[] a, int[] b, int most)
    {
        int differ = 0;
        for (int i = 0; i < a.Length; i++)
        {
            var (r, g, c) = RecipeColor.Unpack(a[i]); var (r2, g2, c2) = RecipeColor.Unpack(b[i]);
            if (Math.Abs(r - r2) + Math.Abs(g - g2) + Math.Abs(c - c2) > 12) differ++;
        }
        Assert.True(a.Distinct().Count() > 4, "The picture is empty.");
        Assert.True(differ <= most, differ + " dots differ");
    }
    // A strip of quads in x, one unit each, "wide" quads across in z.
    static Prop Strip(int length)
    {
        var p = new Prop { Name = "Strip" };
        for (int i = 0; i <= length; i++) { p.Points.Add(new(i, 0, 0)); p.Points.Add(new(i, 0, 1)); }
        for (int i = 0; i < length; i++) p.Faces.Add([i * 2, i * 2 + 1, i * 2 + 3, i * 2 + 2]);
        return p;
    }

    // ---- Moving ----

    [Fact]
    public void SoftReachFadesSmoothlyAlongTheSurface()
    {
        var p = Strip(8);
        Assert.Equal(new Dictionary<int, float> { [0] = 1, [1] = 1 }, p.SoftReach([0, 1], 0));
        var s = p.SoftReach([0, 1], 4);
        Assert.Equal(8, s.Count);
        Assert.Equal(1, s[0]); Assert.Equal(.84375f, s[2], 5); Assert.Equal(.5f, s[4], 5); Assert.Equal(.15625f, s[6], 5);
        Assert.False(s.ContainsKey(8));
        Assert.Equal([3], p.SoftReach([3, 99, -1], float.NaN).Keys);
    }
    [Fact]
    public void SoftReachDoesNotJumpThroughAir()
    {
        // The strip folded into a U: both ends are 0.1 apart in the air but 8 apart along the surface.
        var p = Strip(8);
        for (int i = 0; i < p.Points.Count; i++) if (p.Points[i].X > 4) p.Points[i] = new(8 - p.Points[i].X, .1f, p.Points[i].Z);
        var s = p.SoftReach([0, 1], 3);
        Assert.Equal([0, 1, 2, 3, 4, 5], s.Keys.Order());
    }
    [Fact]
    public void MaskHoldsPointsBack()
    {
        var p = Strip(4); p.Mask = new float[p.Points.Count];
        p.Mask[0] = 1; p.Mask[1] = .25f; p.Mask[2] = .5f;
        var s = p.SoftReach([0, 1], 2);
        Assert.False(s.ContainsKey(0)); Assert.Equal(.75f, s[1], 5); Assert.Equal(.25f, s[2], 5); Assert.Equal(.5f, s[3], 5);
    }
    [Fact]
    public void MoveTurnAndScaleGiveExactPlaces()
    {
        var p = Prop.Primitive("Cube"); var old = p.Points.ToArray();
        int[] top = p.Faces[1];
        Near(new(0, .18f, 0), p.SelectionCentre([1])); Near(V.UnitY, p.SelectionNormal([1]));
        Near(V.Normalize(new(0, 1, 1)), p.SelectionNormal([1, 2]));
        Assert.Equal(4, p.MovePoints(p.SoftReach(top, 0), new(.1f, .2f, 0)));
        for (int i = 0; i < 8; i++) Near(top.Contains(i) ? old[i] + new V(.1f, .2f, 0) : old[i], p.Points[i]);
        p.MovePoints(p.SoftReach(top, 0), new(-.1f, -.2f, 0));
        Assert.Equal(4, p.TurnPoints(p.SoftReach(top, 0), V.UnitY * 3, 90, new(0, .18f, 0)));
        // A quarter turn around y takes z to x.
        Near(new(.18f, .18f, .18f), p.Points[4]); Near(new(.18f, .18f, -.18f), p.Points[5]);
        Assert.Equal(4, p.ScalePoints(p.SoftReach(top, 0), new(2, 1, .5f), new(0, .18f, 0)));
        Near(new(.36f, .18f, .09f), p.Points[4]); Near(old[0], p.Points[0]);
        // Shares count for part of the way.
        var q = Strip(1);
        q.TurnPoints(new Dictionary<int, float> { [2] = .5f }, V.UnitY, 180, V.Zero); Near(new(0, 0, -1), q.Points[2]);
        q.ScalePoints(new Dictionary<int, float> { [1] = .5f }, new(1, 1, 3), V.Zero); Near(new(0, 0, 2), q.Points[1]);
        Assert.Equal(0, q.MovePoints(new Dictionary<int, float> { [0] = 0, [77] = 1 }, V.One));
        string before = JsonSerializer.Serialize(q);
        Why(() => q.MovePoints(new Dictionary<int, float> { [0] = 1 }, new(1e6f, 0, 0))); Why(() => q.TurnPoints(new Dictionary<int, float> { [0] = 1 }, default, 9, default));
        Assert.Equal(before, JsonSerializer.Serialize(q));
    }
    [Fact]
    public void AnActiveShapeKeyTakesTheEdit()
    {
        var p = Prop.Primitive("Cube"); var old = p.Points.ToArray();
        p.AddShapeKey("Tall"); p.ActiveShapeKey = "Tall";
        p.MovePoints(p.SoftReach(p.Faces[1], 0), new(0, .1f, 0));
        Near(new(0, .28f, 0), p.SelectionCentre([1]));
        // The second edit starts from the shape as the key shows it.
        p.ScalePoints(p.SoftReach(p.Faces[1], 0), new(1, 2, 1), V.Zero);
        Assert.Equal(old, p.Points);
        Near(new(0, .56f - .18f, 0), p.ShapeKeys!["Tall"][4]); Near(default, p.ShapeKeys["Tall"][0]);
    }

    // ---- Cleaning ----

    // Every face with its own points, as many files store meshes.
    static Prop Loosened(Prop p)
    {
        var q = new Prop { Name = p.Name, FaceUvs = p.FaceUvs, PaintPixels = p.PaintPixels, PaintWidth = p.PaintWidth, PaintHeight = p.PaintHeight, PaintPng = p.PaintPng };
        foreach (var f in p.Faces) { q.Faces.Add(Enumerable.Range(q.Points.Count, f.Length).ToArray()); q.Points.AddRange(f.Select(i => p.Points[i])); }
        return q;
    }
    static float Volume(Prop p) => p.Faces.Sum(f => Enumerable.Range(2, f.Length - 2).Sum(k => V.Dot(p.Points[f[0]], V.Cross(p.Points[f[k - 1]], p.Points[f[k]])))) / 6;

    [Fact]
    public void CleaningJoinsLoosePiecesIntoOneClosedMesh()
    {
        var p = Loosened(Prop.Primitive("Cube"));
        p.Points.Add(new(5, 5, 5)); p.Faces.Add([0, 1, 1]); p.Faces.Add([.. p.Faces[2].Reverse()]);
        string before = JsonSerializer.Serialize(p);
        var look = p.Look();
        Assert.Equal(before, JsonSerializer.Serialize(p));
        var r = p.CleanUp();
        Assert.Equal(new CleanReport(16, 2, 1, 0, 0, 0), r);
        Assert.Equal((r.Merged, r.Removed, r.Loose, r.Flipped, r.Holes, r.Tangled), (look.Merged, look.Removed, look.Loose, look.Flipped, look.Holes, look.Tangled));
        Assert.Equal("Merged 16 points, fixed or removed 2 broken faces and dropped 1 loose point.", r.Say());
        Assert.Equal((8, 6), (p.Points.Count, p.Faces.Count)); Mesh.AssertWatertight(p); p.Check();
        before = JsonSerializer.Serialize(p);
        Assert.Equal("The mesh was already clean.", p.CleanUp().Say()); Assert.Equal("The mesh is clean.", p.Look().Say());
        Assert.Equal(before, JsonSerializer.Serialize(p));
    }
    [Theory]
    [InlineData("Cube")]
    [InlineData("Sphere")]
    [InlineData("Cone")]
    public void InsideOutMeshesFaceOutwardsAgainAndKeepTheirPaint(string kind)
    {
        var good = Painted(Prop.Primitive(kind)); float volume = Volume(good);
        var pairs = good.Faces.Select((f, i) => f.Zip(good.FaceUvs![i]).ToDictionary(x => x.First, x => x.Second)).ToArray();
        foreach (var wrong in new Func<int, bool>[] { _ => true, i => i % 3 == 0, i => i != 2 })
        {
            var p = JsonSerializer.Deserialize<Prop>(JsonSerializer.Serialize(good, Scene.Options), Scene.Options)!;
            var bad = Enumerable.Range(0, p.Faces.Count).Where(wrong).ToArray();
            p.FlipFaces(bad);
            Assert.Equal(bad.Length, p.CleanUp().Flipped);
            Assert.Equal(volume, Volume(p), 5); Assert.True(p.HasPaintTexture);
            for (int i = 0; i < p.Faces.Count; i++) Assert.All(p.Faces[i].Zip(p.FaceUvs![i]), x => Assert.Equal(pairs[i][x.First], x.Second));
        }
    }
    [Fact]
    public void OpenSheetsTurnAsFewFacesAsPossibleAndReportTheirBorder()
    {
        var p = Strip(5); p.FlipFaces([1, 3]);
        var up = p.Normal(0);
        Assert.Equal(new CleanReport(0, 0, 0, 2, 1, 0), p.CleanUp());
        Assert.All(Enumerable.Range(0, 5), i => Near(up, p.Normal(i)));
        Assert.Contains("1 open border", p.Look().Say());
        // A tube has two borders.
        var tube = Prop.Primitive("Cylinder"); tube.DeleteFaces([0, tube.Faces.Count - 1]);
        Assert.Equal(2, tube.Look().Holes);
    }
    [Fact]
    public void AWallInsideIsReportedAsTangled()
    {
        var p = Prop.Primitive("Cube"); p.LoopCut(2, 0);
        // Close the ring of the cut with a wall.
        var ring = Enumerable.Range(8, p.Points.Count - 8).OrderBy(i => MathF.Atan2(p.Points[i].Y, p.Points[i].Z)).ToArray();
        p.Faces.Add(ring);
        var r = p.CleanUp();
        Assert.Equal((ring.Length, 0), (r.Tangled, r.Holes));
        Assert.Contains($"{ring.Length} edges have more than two faces", r.Say());
        // Joined only along one edge, two boxes are still each closed and face outwards.
        var a = Prop.Primitive("Cube"); int n = a.Points.Count;
        var two = new Prop { Points = [.. a.Points, .. a.Points.Select(v => v + new V(.36f, .36f, 0))], Faces = [.. a.Faces, .. a.Faces.Select(f => f.Reverse().Select(i => i + n).ToArray())] };
        r = two.CleanUp();
        Assert.Equal((2, 6, 1), (r.Merged, r.Flipped, r.Tangled));
    }
    [Fact]
    public void ThinTrianglesGoWithoutLeavingACrack()
    {
        // The quad 0 1 2 3 has a point on its top edge that only a flat triangle joins to the next quads.
        var p = new Prop
        {
            Points = [new(0, 0, 0), new(2, 0, 0), new(2, 1, 0), new(0, 1, 0), new(.5f, 1, 0), new(0, 2, 0), new(.5f, 2, 0), new(2, 2, 0)],
            Faces = [[0, 1, 2, 3], [3, 2, 4], [3, 4, 6, 5], [4, 2, 7, 6]]
        };
        p.UnwrapUvs("frontback"); p.InitTexturePaint(64);
        var spot = p.FaceUvs![2][1];
        var r = p.CleanUp();
        Assert.Equal((1, 1, 0), (r.Removed, r.Holes, r.Tangled));
        Assert.Equal([0, 1, 2, 4, 3], p.Faces[0]);
        Assert.True(Vector2.Distance(spot, p.FaceUvs![0][3]) < 1e-5f);
        // A flat face that a shape key opens is meant to be there.
        p = new Prop { Points = [new(0, 0, 0), new(1, 0, 0), new(2, 0, 0), new(1, 1, 0)], Faces = [[0, 1, 2], [0, 2, 3]] };
        p.AddShapeKey("Open")[1] = new(0, -1, 0);
        Assert.Equal(0, p.CleanUp().Removed); Assert.Equal(2, p.Faces.Count);
    }
    [Fact]
    public void FacesThatTouchThemselvesComeApart()
    {
        var p = new Prop { Points = [new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(-1, 0, 0), new(-1, -1, 0)], Faces = [[0, 1, 1, 2, 0, 3, 4]] };
        Assert.Equal(1, p.CleanUp().Removed);
        Assert.Equal([[0, 1, 2], [0, 3, 4]], p.Faces.Select(f => f.Order().ToArray()));
        // A square with a hole, cut open from the rim to the hole, stays one face.
        var hole = new Prop
        {
            Points = [new(0, 0, 0), new(3, 0, 0), new(3, 3, 0), new(0, 3, 0), new(1, 1, 0), new(2, 1, 0), new(2, 2, 0), new(1, 2, 0)],
            Faces = [[0, 1, 2, 3, 0, 4, 7, 6, 5, 4]]
        };
        hole.CleanUp(); Assert.Single(hole.Faces); Assert.Equal(10, hole.Faces[0].Length);
    }
    [Fact]
    public void PointsThatWouldPartAgainAreNotMerged()
    {
        Prop Two() => Loosened(Strip(2));
        var p = Two(); p.AddShapeKey("Split")[4] = new(0, 1, 0);
        Assert.Equal(1, p.CleanUp().Merged);
        p = Two();
        p.Skin = new Skin { Names = ["a", "b"], Inverse = [M.Identity, M.Identity], Weights = p.Points.Select((_, i) => new Influence(0, 1, i is 4 ? 1 : i == 5 ? .01f : 0)).ToList() };
        Assert.Equal(1, p.CleanUp().Merged); p.Check();
        // Rows of close points do not shrink into one.
        p = Strip(10); for (int i = 0; i < p.Points.Count; i++) p.Points[i] *= new V(.6f, 1, 1);
        p.CleanUp(1); Assert.Equal(12, p.Points.Count);
        Assert.Contains("smaller distance", Why(() => Prop.Primitive("Cube").CleanUp(5)));
        Why(() => p.CleanUp(float.NaN)); Assert.Equal(0, Two().CleanUp(0).Merged);
    }

    // ---- Separating and joining ----

    [Fact]
    public void SeparateThenJoinGivesTheSameSurfaceBack()
    {
        var p = Painted(Named("Sphere", "Ball")); int n = p.Points.Count;
        p.Mask = p.Points.Select(v => v.Y > 0 ? 1f : 0).ToArray();
        p.AddShapeKey("Puff"); for (int i = 0; i < n; i++) p.ShapeKeys!["Puff"][i] = p.Points[i];
        var (s, r) = Make(p, Named("Cube", "Last"));
        s.Groups = [new() { Name = "Toys" }]; p.Group = s.Groups[0].Id; s.Colors[p.Id] = "336699";
        Set(s, "t", p, 1, 2, 3); Set(s, "r", p, 10, 20, 30); Set(s, "s", p, 2, 1, -1); s.Values[Prop.ShapeKeyParam(p.Id, "Puff")] = .5f;
        s.Key(0); s.Values[$"t/{p.Id}/x"] = 4; s.Key(10);
        var before = Faces(s, r, p);
        int[] top = Enumerable.Range(0, p.Faces.Count).Where(i => p.Faces[i].Average(v => p.Points[v].Y) > .05f).ToArray();
        var part = s.Separate(r, p, top);
        Assert.Equal([p, part], s.Props.Take(2)); Assert.Equal("Ball part", part.Name); Assert.NotEqual(p.Id, part.Id);
        Assert.Equal((p.Group, "336699", 4f, 1f), (part.Group, s.Colors[part.Id], s.Get($"t/{part.Id}/x"), s.Keys[0][$"t/{part.Id}/x"]));
        Assert.Equal(top.Length, part.Faces.Count); Assert.Equal(before.Count, p.Faces.Count + part.Faces.Count);
        var order = Enumerable.Range(0, before.Count).Except(top).Concat(top).ToArray();
        SameFaces(order.Select(i => before[i]).ToList(), Faces(s, r, p, part));
        s = Scene.Read(s.Pack()); (p, part) = (s.Props[0], s.Props[1]);
        s.Join(r, p, part);
        SameFaces(order.Select(i => before[i]).ToList(), Faces(s, r, p));
        Assert.Equal(256, p.PaintWidth); // still the one picture
        Assert.Equal(2, s.Props.Count); Assert.DoesNotContain(s.Keys[0].Keys, k => k.Contains(part.Id));
        p.CleanUp(); Mesh.AssertWatertight(p);
        Assert.Equal(n, p.Points.Count);
        Assert.All(Enumerable.Range(0, n), i => { Near(p.Points[i], p.ShapeKeys!["Puff"][i], 1e-4f); if (MathF.Abs(p.Points[i].Y) > .01f) Assert.Equal(p.Points[i].Y > 0 ? 1 : 0, p.Mask![i]); });
        Scene.Read(s.Pack());
    }
    [Fact]
    public void ABoundFigureComesApartAndTogetherWithItsWeightsFaceAndHair()
    {
        var body = new Figure().Create(); body.InitializePortrait(); body.Hair = new(); body.ShapeFace(new FaceShape(Jaw: .5f));
        var (s, r) = Make(body); s.Joints = body.Blueprint!.Skeleton(); r.Update(s); body.Skin = body.Blueprint.Bind(body, r);
        s.Values["r/leftUpperArm/z"] = -50; s.Values["r/head/y"] = 25;
        var before = Faces(s, r, body);
        int[] head = Enumerable.Range(0, body.Faces.Count).Where(i => body.Faces[i].All(v => body.FaceAnchors![v].Y > -.2f)).ToArray();
        var part = s.Separate(r, body, head);
        Assert.NotNull(part.Portrait); Assert.NotNull(part.Hair); Assert.Null(body.Portrait); Assert.Null(body.Hair);
        part.Check(); body.Check();
        var order = Enumerable.Range(0, before.Count).Except(head).Concat(head).ToArray();
        SameFaces(order.Select(i => before[i]).ToList(), Faces(s, r, body, part));
        s.Join(r, body, part);
        SameFaces(order.Select(i => before[i]).ToList(), Faces(s, r, body));
        Assert.NotNull(body.Hair); Assert.Equal(.5f, body.Portrait!.Jaw);
        Assert.Equal(head.Length, body.Faces.Skip(before.Count - head.Length).Count()); Assert.Contains(body.Faces, body.PortraitFront);
        body.ShapeFace(new()); body.Check(); Scene.Read(s.Pack());
        Assert.NotEmpty(Export.Glb(s, r));
        // Another colour cannot sit beside a painted face.
        var hat = Named("Cube", "Hat"); body.Detach(r); s.Props.Add(hat); r.Update(s);
        string packed = s.Pack();
        s.Colors[hat.Id] = "FF0000"; Assert.Contains("painted face", Why(() => s.Join(r, body, hat)));
        s.Colors.Remove(hat.Id); Assert.Equal(packed, s.Pack());
        s.Join(r, body, hat); body.Check(); Assert.False(body.PortraitFront(body.Faces[^1]));
    }
    [Theory]
    [InlineData(0f)]
    [InlineData(.7f)]
    public void DetachingKeepsTheShapeAndCountsShapeKeysOnce(float amount)
    {
        var body = new Figure().Create(); var (s, r) = Make(body); s.Joints = body.Blueprint!.Skeleton(); r.Update(s); body.Skin = body.Blueprint.Bind(body, r);
        body.ShapeKeys = new() { ["Puff"] = [.. body.Points.Select((_, i) => new V(.01f, i % 3 * .01f, 0))] }; body.ActiveShapeKey = "Puff";
        s.Values[Prop.ShapeKeyParam(body.Id, "Puff")] = amount; s.Values["r/leftUpperArm/z"] = -50; r.Update(s);
        var seen = r.Posed[body.Id];
        // The editor shows the key being edited at full strength; that must not end up in the mesh.
        r.Posed[body.Id] = [.. seen.Select(p => p + V.One)];
        body.Detach(r); r.Update(s);
        Assert.All(seen.Zip(r.Posed[body.Id]), p => Assert.True(V.Distance(p.First, p.Second) < 1e-4f));
    }
    [Theory]
    [InlineData("both")]
    [InlineData("into")]
    [InlineData("other")]
    [InlineData("tints")]
    [InlineData("plain")]
    public void JoiningChangesNeitherShapeNorColour(string paint)
    {
        var a = Named("Cube", "Box"); var b = Named("Cylinder", "Can");
        if (paint is "both" or "into") Painted(a, 256);
        if (paint is "both" or "other") Painted(b, 128, 7);
        var (s, r) = Make(a, b);
        // A painted object with a tint shows its paint only.
        if (paint != "plain") { s.Colors[a.Id] = "CC4488"; s.Colors[b.Id] = "44BB22"; }
        Set(s, "t", a, .1f, 0, 0); Set(s, "r", a, 0, 30, 0); Set(s, "s", a, 1.2f, 1, 1); Set(s, "t", b, .8f, .1f, 0); Set(s, "r", b, 40, 10, 5); Set(s, "s", b, 1, 1.5f, .7f);
        var before = Faces(s, r, a, b); var look = Picture(s, r);
        s.Join(r, a, b);
        Assert.Equal([a], s.Props);
        SameFaces(before, Faces(s, r, a));
        SamePicture(look, Picture(s, r), 40);
        Assert.Equal(paint != "plain", a.HasPaintTexture);
        if (paint == "both") Assert.Equal((512, 256), (a.PaintWidth, a.PaintHeight));
        // The same after saving, and one material and picture in the exported file.
        var again = Scene.Read(s.Pack()); SameFaces(before, Faces(again, r, again.Props[0]));
        r.Update(s);
        Assert.Single(Mesh.GltfJson(Export.Glb(s, r))["materials"]!.AsArray());
    }
    [Fact]
    public void LargePicturesAreScaledToFitAndPlainOnesTakeLittleRoom()
    {
        var a = Painted(Named("Cube", "A"), 2048); var b = Painted(Named("Cube", "B"), 1024, 5);
        var (s, r) = Make(a, b); Set(s, "t", b, 1, 0, 0);
        var before = Faces(s, r, a, b); s.Join(r, a, b);
        Assert.Equal((2048, 2048), (a.PaintWidth, a.PaintHeight)); SameFaces(before, Faces(s, r, a), 2);
        a = Painted(Named("Cube", "A"), 1024); b = Named("Cube", "B"); (s, r) = Make(a, b);
        s.Join(r, a, b); Assert.Equal((2048, 1024), (a.PaintWidth, a.PaintHeight));
    }
    [Fact]
    public void MirroredObjectsKeepFacingOutwards()
    {
        var a = Named("Cube", "A"); var b = Painted(Named("Cone", "B")); var (s, r) = Make(a, b);
        Set(s, "s", b, -1, 1, 1); Set(s, "t", b, 1, 0, 0);
        var before = Faces(s, r, a, b); float size = Volume(a) + Volume(b);
        s.Join(r, a, b);
        SameFaces(before, Faces(s, r, a), turned: true);
        Assert.Equal(size, Volume(a), 5); Assert.Equal(0, a.Look().Flipped);
        // Two mirrored objects are both seen the same way round already.
        a = Named("Cube", "A"); b = Named("Cone", "B"); (s, r) = Make(a, b); Set(s, "s", a, -1, 1, 1); Set(s, "s", b, -1, 1, 1);
        s.Join(r, a, b); Assert.Equal(0, a.Look().Flipped);
    }
    [Fact]
    public void ShapeKeysCombineByNameAndKeepTheirAmounts()
    {
        var a = Named("Cube", "A"); var b = Named("Cube", "B"); var (s, r) = Make(a, b);
        a.AddShapeKey("Up")[0] = V.UnitY; a.AddShapeKey("Mine")[1] = V.UnitX; b.AddShapeKey("Up")[2] = V.UnitX; b.AddShapeKey("Theirs")[3] = V.UnitX;
        Set(s, "r", b, 0, 90, 0); Set(s, "s", b, 2, 2, 2);
        s.Values[Prop.ShapeKeyParam(a.Id, "Up")] = s.Values[Prop.ShapeKeyParam(b.Id, "Up")] = .5f; s.Values[Prop.ShapeKeyParam(b.Id, "Theirs")] = .25f;
        var before = Faces(s, r, a, b); s.Join(r, a, b);
        SameFaces(before, Faces(s, r, a));
        Assert.Equal(["Mine", "Theirs", "Up"], a.ShapeKeyNames());
        Assert.Equal(V.UnitY, a.ShapeKeys!["Up"][0]); Near(new(0, 0, -2), a.ShapeKeys["Up"][10]); Assert.Equal(default, a.ShapeKeys["Mine"][11]);
        Assert.Equal(.25f, s.Get(Prop.ShapeKeyParam(a.Id, "Theirs")));
        Assert.DoesNotContain(s.Values.Keys, k => k.Contains(b.Id));
    }
    [Fact]
    public void BoundMeshesUniteTheirJointsOrRefuse()
    {
        Prop Bound(string name, float x, params (string Joint, V At)[] joints)
        {
            var p = Named("Cube", name); p.Points = p.Points.Select(v => v + new V(x, 0, 0)).ToList();
            p.Skin = new Skin { Names = joints.Select(j => j.Joint).ToArray(), Inverse = joints.Select(j => M.CreateTranslation(-j.At)).ToArray(), Weights = p.Points.Select((_, i) => new Influence(0, 1, i / 10f)).ToList() };
            return p;
        }
        var root = ("root", V.Zero); var arm = ("arm", new V(1, 0, 0)); var leg = ("leg", new V(0, -1, 0));
        var a = Bound("A", 0, root, arm); var b = Bound("B", 1, leg, root); var free = Named("Cube", "Free"); var odd = Bound("Odd", 0, ("root", V.UnitX), arm);
        var (s, r) = Make(); s.Props.AddRange([a, b, free, odd]);
        s.Joints = [new("root", "", V.Zero), new("arm", "root", new(1, 0, 0)), new("leg", "root", new(0, -1, 0))];
        s.Values["r/arm/z"] = 40; s.Values["r/leg/x"] = 70; s.Values["r/root/y"] = 20;
        var before = Faces(s, r, a, b); string packed = s.Pack();
        Assert.Contains("is bound to the skeleton and \"Free\" is not", Why(() => s.Join(r, a, free)));
        Assert.Contains("different places", Why(() => s.Join(r, a, odd)));
        Assert.Contains("two different", Why(() => s.Join(r, a, a)));
        Assert.Equal(packed, s.Pack());
        s.Join(r, a, b);
        Assert.Equal(["root", "arm", "leg"], a.Skin!.Names); a.Check();
        SameFaces(before, Faces(s, r, a));
    }
    [Fact]
    public void ThingsAttachedToAJoinedObjectStayInPlace()
    {
        var table = Named("Cube", "Table"); var leg = Named("Cube", "Leg"); var cup = Named("Cube", "Cup"); var (s, r) = Make(table, leg, cup);
        cup.Parent = leg.Id; Set(s, "t", leg, 1, 0, 0); Set(s, "t", cup, 0, 1, 0); r.Update(s);
        s.Join(r, table, leg);
        Assert.Equal("", cup.Parent); Near(new(1, 1, 0), r.World[cup.Id].Translation);
        // Joining a parent into what is attached to it.
        cup.Parent = table.Id; r.Update(s); var before = Faces(s, r, cup, table);
        s.Join(r, cup, table); SameFaces(before, Faces(s, r, cup)); Assert.Equal([cup], s.Props);
    }

    // ---- Repeating ----

    [Fact]
    public void RepeatPlacesCopiesInARowOrRing()
    {
        var p = Named("Cube", "Post"); var top = Named("Cube", "Knob"); var (s, r) = Make(p, top); top.Parent = p.Id;
        Set(s, "t", p, 1, 0, 0); Set(s, "t", top, 0, 1, 0); Set(s, "s", p, 2, 1, 1);
        var row = s.Repeat(p, 3, new(0, 0, .5f)); r.Update(s);
        Assert.Equal(8, s.Props.Count);
        for (int i = 0; i < 3; i++) { Near(new(1, 0, .5f * (i + 1)), r.World[row[i].Id].Translation); Near(new(1, 1, .5f * (i + 1)), r.World[s.ChildrenOf(row[i])[0].Id].Translation); }
        foreach (var (axis, check) in new (V, V[])[] { (V.UnitY, [new(0, 0, -1), new(-1, 0, 0), new(0, 0, 1)]), (-V.UnitY, [new(0, 0, 1), new(-1, 0, 0), new(0, 0, -1)]), (V.UnitZ, [new(0, 1, 0), new(-1, 0, 0), new(0, -1, 0)]) })
        {
            Set(s, "r", p, 25, 200, 40); r.Update(s);
            var ring = s.Repeat(p, 3, default, 90, axis); r.Update(s);
            for (int i = 0; i < 3; i++)
            {
                Near(check[i], r.World[ring[i].Id].Translation);
                // The copy is the original turned as a whole.
                var turn = M.CreateFromAxisAngle(axis, MathF.PI / 2 * (i + 1));
                for (int k = 0; k < 8; k++) Near(V.Transform(r.Posed[p.Id][k], turn), r.Posed[ring[i].Id][k], 1e-4f);
            }
        }
        Near(new(3, 1, 0), s.Move(s.Repeat(p, 1, V.UnitY, 180, V.UnitY, new(2, 0, 0))[0].Id));
        Assert.Contains("same spot", Why(() => s.Repeat(p, 2, default))); Why(() => s.Repeat(p, 0, V.One));
    }
    [Fact]
    public void RepeatedObjectsKeepTheirAnimation()
    {
        var p = Named("Cube", "Fan"); var (s, r) = Make(p);
        Set(s, "t", p, 1, 0, 0); Set(s, "r", p, 0, 0, 0); s.Key(0); Set(s, "r", p, 0, 340, 0); Set(s, "t", p, 1, 1, 0); s.Key(10);
        var copy = s.Repeat(p, 1, default, 90, V.UnitY)[0];
        foreach (int frame in new[] { 0, 3, 10 })
        {
            s.Seek(frame); r.Update(s);
            for (int k = 0; k < 8; k++) Near(V.Transform(r.Posed[p.Id][k], M.CreateRotationY(MathF.PI / 2)), r.Posed[copy.Id][k], 1e-4f);
        }
        Assert.Contains("turning animation", Why(() => s.Repeat(p, 1, default, 90, V.UnitX)));
    }

    // ---- Instructions ----

    [Theory]
    [InlineData("faces move 0 0.1 0 on 1")]
    [InlineData("faces move 0 0.1 0 soft 0.4 on 1 2")]
    [InlineData("faces turn y 30 on all")]
    [InlineData("faces scale 0.5 on 1")]
    [InlineData("faces scale 1 2 1 soft 0.1 on 0 1")]
    [InlineData("faces delete on 1")]
    [InlineData("faces separate Lid on 1")]
    [InlineData("faces separate on 1 2")]
    [InlineData("mesh join Box into Ball")]
    [InlineData("mesh repeat 3 0.5 0 0")]
    [InlineData("mesh repeat 5 turn z 60")]
    public void InstructionsWorkAndUndoGivesTheOldSceneBack(string line)
    {
        var s = Run("object add sphere as Ball", "object add cube as Box at 1 0 0", "color Box #AA3322", "object select Box");
        string before = s.Scene.Pack();
        s.Run(line);
        Assert.NotEqual(before, s.Scene.Pack()); Scene.Read(s.Scene.Pack());
        s.Run("undo"); Assert.Equal(before, s.Scene.Pack());
    }
    [Fact]
    public void InstructionsSayWhatHappened()
    {
        var s = Run("object add cube as Box", "faces move 0 0.1 0 on 1");
        Assert.Equal("Moved 1 face of \"Box\" (4 points).", s.Log[^1]);
        Assert.Equal(.28f, s.Scene.Props[0].Points.Max(v => v.Y), 5);
        s.Run("faces separate Turn on lid on 1"); Assert.Equal("Turn on lid", s.Scene.Props[1].Name);
        s.Run("mesh check"); Assert.Contains("open border", s.Log[^1]);
        s.Run("mesh join Turn on lid into Box"); s.Run("mesh clean"); Assert.Contains("Merged 4 points", s.Log[^1]);
        Assert.Equal((8, 6), (s.Scene.Props[0].Points.Count, s.Scene.Props[0].Faces.Count));
        s.Run("mesh clean"); Assert.Contains("already clean", s.Log[^1]);
        // Cleaning a clean mesh added no undo step, so this takes back the merge.
        s.Run("undo"); Assert.Equal(12, s.Scene.Props[0].Points.Count);
    }
    [Theory]
    [InlineData("faces")]
    [InlineData("faces bend on 1")]
    [InlineData("faces move 0 1 on 1")]
    [InlineData("faces move 0 0 0 on 1")]
    [InlineData("faces move 0 1 0")]
    [InlineData("faces move 0 1 0 on")]
    [InlineData("faces move 0 1 0 on 6")]
    [InlineData("faces move 0 1 0 on 1.5")]
    [InlineData("faces move 0 1 0 soft -1 on 1")]
    [InlineData("faces turn w 30 on 1")]
    [InlineData("faces scale -1 on 1")]
    [InlineData("faces delete on all")]
    [InlineData("faces separate Lid on all")]
    [InlineData("mesh")]
    [InlineData("mesh fold")]
    [InlineData("mesh clean 5")]
    [InlineData("mesh clean 0.9")]
    [InlineData("mesh join Box into Box")]
    [InlineData("mesh join Box into Nothing")]
    [InlineData("mesh repeat 0 1 0 0")]
    [InlineData("mesh repeat 2 0 0 0")]
    [InlineData("mesh repeat 2.5 1 0 0")]
    public void MistakesChangeNothing(string line)
    {
        var s = Run("object add sphere as Ball", "object add cube as Box");
        Refused(s, line);
        // The step before is still the last one to take back.
        s.Run("undo"); Assert.Equal(["Ball"], s.Scene.Props.Select(p => p.Name));
    }
    [Fact]
    public void LockedHiddenAndMaskedObjectsAreLeftAlone()
    {
        var s = Run("object add sphere as Ball", "object add cube as Box", "object lock Box");
        foreach (string line in new[] { "faces move 0 1 0 on 1", "mesh clean", "mesh repeat 2 1 0 0", "mesh join Box into Ball", "mesh join Ball into Box" }) Assert.Contains("locked", Refused(s, line));
        s.Run("mesh check"); s.Run("object unlock Box"); s.Run("object hide Box");
        foreach (string line in new[] { "faces delete on 1", "mesh join Ball into Box" }) Assert.Contains("hidden", Refused(s, line));
        s.Run("object show Box"); s.Scene.Props[1].Mask = Enumerable.Repeat(1f, 8).ToArray();
        Assert.Contains("mask", Refused(s, "faces move 0 1 0 on 1"));
    }

    [Fact]
    public void CleaningKeepsAHollowHollow()
    {
        var p = Prop.Primitive("Cube"); p.Solidify(.02f);
        Assert.Equal(0, p.Look().Flipped);
        string before = System.Text.Json.JsonSerializer.Serialize(p.Faces); p.CleanUp();
        Assert.Equal(before, System.Text.Json.JsonSerializer.Serialize(p.Faces));
        // A box that is inside out all by itself still gets turned.
        p = Prop.Primitive("Cube"); p.FlipFaces(Enumerable.Range(0, 6)); Assert.Equal(6, p.CleanUp().Flipped);
    }

    [Fact]
    public void MergingPointsKeepsTheEdgeOfAMask()
    {
        var p = Prop.Primitive("Plane"); p.SubdivideFaces([0]);
        p.Mask = p.Points.Select((_, i) => i < 4 ? 0f : 1f).ToArray();
        p.DissolveEdges(Enumerable.Range(0, 4).Select(i => (p.Faces[i][1], p.Faces[i][2])));
        Assert.Contains(p.Mask!, m => m == 1);
    }
}
