using System.Text.Json;

namespace Studio.Tests;

[Trait("Category", "Slow")]
public class DrawnHairTests
{
    static Session Start(string character = "celeste", params string[] lines)
    {
        var s = new Session { Folder = Path.GetTempPath() };
        s.Run("recipe " + character);
        foreach (string line in lines) s.Run(line);
        return s;
    }
    static Painter Look(Session s, bool perspective, float spin)
    {
        var p = new Painter { Spin = spin, Tilt = .1f, Zoom = 3.4f, Center = new(0, 1.45f, 0) };
        (s.Scene.Render ??= new()).Camera = perspective ? CameraMode.Perspective : CameraMode.Orthographic;
        p.Draw(s.Scene, s.Rig, 700, 700);
        return p;
    }
    static Vector2 Flat(V v) => new(v.X, v.Y);
    static HairStrand? Stroke(Session s, Painter look, HairGroup g, float pressure, params (float Azimuth, float Along)[] way)
    {
        var pen = new HairPen(s.Rig, g, false);
        var pose = HairPen.Head(s.Rig).ToPose;
        var at = way.Select(w => Flat(look.Project(V.Transform(g.Guide.At(s.Rig.HairBody!, w.Azimuth, w.Along), pose)))).ToArray();
        for (int i = 1; i < at.Length; i++)
            for (int k = 0; k <= 12; k++)
            {
                var p = Vector2.Lerp(at[i - 1], at[i], k / 12f);
                Assert.True(pen.Add(look.Ray(p.X, p.Y), pressure));
            }
        return pen.Finish();
    }
    static Surface[] Drawn(Rig r) => [.. r.Parts.Where(p => DrawnHairBuilder.Owns(p.Name))];

    static void AssertSame(Rig a, Rig b)
    {
        Assert.Equal(b.Base.Select(x => (x.Name, x.Parent, x.Offset)), a.Base.Select(x => (x.Name, x.Parent, x.Offset)));
        Assert.Equal(b.Inverse, a.Inverse);
        Assert.Equal(JsonSerializer.Serialize(b.Springs), JsonSerializer.Serialize(a.Springs));
        Assert.Equal(b.Parts.Select(p => p.Name), a.Parts.Select(p => p.Name));
        for (int i = 0; i < a.Parts.Count; i++)
        {
            // The first build in a process can round a last digit differently from later ones.
            V[] x = a.Parts[i].Vertices, y = b.Parts[i].Vertices;
            Assert.Equal(y.Length, x.Length);
            for (int v = 0; v < x.Length; v++) Assert.InRange(V.Distance(x[v], y[v]), 0, 1e-6f);
            Assert.Equal(b.Parts[i].Indices, a.Parts[i].Indices);
            Assert.Equal(b.Parts[i].Bones, a.Parts[i].Bones);
            Assert.Equal(b.Parts[i].Weights, a.Parts[i].Weights);
        }
    }

    [Theory]
    [InlineData(false, 0f)]
    [InlineData(true, 0f)]
    [InlineData(false, -1.2f)]
    [InlineData(true, 2.8f)]
    public void AStrokeOnScreenEndsUpUnderThePen(bool perspective, float spin)
    {
        var s = Start("celeste", "draw-hair hide-generated all", "draw-hair group Test", "turn head 0 20 8");
        var look = Look(s, perspective, spin);
        var g = s.Scene.Design!.DrawnHair!.Groups[0];
        // Facing the viewer, whichever way the head and the view are turned.
        var pose = HairPen.Head(s.Rig).ToPose;
        float facing = Enumerable.Range(0, 72).Select(i => i * MathF.Tau / 72).MaxBy(a => look.Project(V.Transform(g.Guide.At(s.Rig.HairBody!, a, 1.5f), pose)).Z);
        (float, float)[] way = [(facing + .1f, .7f), (facing + .02f, 1.2f), (facing - .1f, 1.7f)];
        var strand = Stroke(s, look, g, .5f, way);
        Assert.NotNull(strand);
        Assert.Null(strand!.Widths); // Middle pressure is the plain width.
        s.Rig = HairEdit.Change(s.Scene, s.Rig, h => h.Groups[0].Strands.Add(strand), s.Remember);
        var mesh = Assert.Single(s.Rig.DrawnStrands);
        foreach (var (i, w) in new[] { (0, way[0]), (mesh.Control.Length - 1, way[2]) })
        {
            var want = Flat(look.Project(V.Transform(g.Guide.At(s.Rig.HairBody!, w.Item1, w.Item2), pose)));
            Assert.InRange(Vector2.Distance(want, Flat(look.Project(HairView.Place(s.Rig, mesh, i)))), 0, 2.5f);
        }
        // What was drawn can be picked where it was drawn.
        look = Look(s, perspective, spin);
        var mid = look.Project(HairView.Place(s.Rig, mesh, 2));
        var view = HairView.Of(look);
        Assert.Equal(0, view.Pick(s.Rig, mid.X, mid.Y)?.Strand);
        Assert.Null(view.Pick(s.Rig, 5, 5));
    }

    [Fact]
    public void PressureSetsTheWidthAndATinyStrokeIsNoStrand()
    {
        var s = Start("celeste", "draw-hair group Test");
        var look = Look(s, false, 0);
        var g = s.Scene.Design!.DrawnHair!.Groups[0];
        float Width(float pressure) => Stroke(s, look, g, pressure, (0, .5f), (0, 1.5f))!.Widths!.Average();
        Assert.True(Width(1) > Width(.1f) * 2);
        Assert.Null(Stroke(s, look, g, .5f, (0, 1), (0, 1.02f)));
        Assert.False(new HairPen(s.Rig, g, false).Add(look.Ray(2, 2)));
    }

    [Theory]
    [InlineData("celeste", "bob")]
    [InlineData("vesper", "long")]
    [InlineData("base-male-average", "twintails")]
    public void QuickRebuildMatchesOpeningTheProjectAgain(string character, string style)
    {
        var s = Start(character, "draw-hair start " + style, "draw-hair group Extra color #AA3355 mirror on curl 1 twist 90",
            "draw-hair strand Extra -20,0.9 -30,0.4 -34,-0.4 -30,-1.4,1", "draw-hair flip Extra");
        s.Rig = HairEdit.Change(s.Scene, s.Rig, h => h.Groups[0].Shape.Width *= 1.3f);
        var again = Scene.Read(s.Scene.Pack());
        Assert.Equal(Scene.CreatorFormat, again.Format);
        AssertSame(s.Rig, again.BuildRig(null));
        Assert.Equal(s.Scene.Pack(), again.Pack());
    }

    [Fact]
    public void EveryStrandIsClosedFacesOutAndIsHeldByAtMostFourBones()
    {
        var s = Start("celeste", "draw-hair start long", "draw-hair group Odd section ridge twist 300 curl 2 wave 1 turns 4 tip 0.4",
            "draw-hair strand Odd 10,1 14,0.4 20,-0.8 -10,-0.9 0,-2", "draw-hair group Flat section flat", "draw-hair strand Flat 170,0.9 175,-1.5");
        var known = s.Rig.Base.Count;
        foreach (var part in Drawn(s.Rig))
        {
            var place = part.Vertices;
            for (int v = 0; v < place.Length; v++)
            {
                Assert.True(float.IsFinite(place[v].X + place[v].Y + place[v].Z));
                Assert.InRange(Enumerable.Range(0, 4).Sum(k => part.Weights[v * 4 + k]), .999f, 1.001f);
                Assert.All(Enumerable.Range(0, 4), k => Assert.True(part.Weights[v * 4 + k] >= 0 && part.Bones[v * 4 + k] < known));
            }
        }
        foreach (var strand in s.Rig.DrawnStrands)
        {
            var next = s.Rig.DrawnStrands.Where(o => o.Part == strand.Part && o.First > strand.First).Select(o => o.First).DefaultIfEmpty(strand.Part.Vertices.Length).Min();
            var edges = new Dictionary<(V, V), int>();
            float volume = 0;
            var pts = strand.Part.Vertices; var ix = strand.Part.Indices;
            for (int t = 0; t < ix.Length; t += 3)
            {
                if (ix[t] < strand.First || ix[t] >= next) continue;
                V a = pts[ix[t]], b = pts[ix[t + 1]], c = pts[ix[t + 2]];
                volume += V.Dot(a - strand.Control[0], V.Cross(b - strand.Control[0], c - strand.Control[0])) / 6;
                foreach (var e in new[] { (a, b), (b, c), (c, a) }) edges[e] = edges.GetValueOrDefault(e) + 1;
            }
            Assert.True(volume > 0, "A strand is inside out");
            Assert.All(edges, e => Assert.Equal(e.Value, edges.GetValueOrDefault((e.Key.Item2, e.Key.Item1))));
        }
    }

    [Fact]
    public void ACharacterWithoutDrawnHairIsLeftAlone()
    {
        var plain = Start();
        string before = plain.Scene.Pack();
        Assert.DoesNotContain("DrawnHair", before);
        var s = Start("celeste", "draw-hair start bob");
        Assert.Contains("DrawnHair", s.Scene.Pack());
        s.Run("draw-hair clear");
        AssertSame(s.Rig, plain.Rig);
        var opened = Scene.Read(s.Scene.Pack());
        Assert.DoesNotContain("DrawnHair", s.Scene.Pack());
        Assert.True(opened.Format < Scene.CreatorFormat || Scene.Read(before).Format == Scene.CreatorFormat);
        AssertSame(opened.BuildRig(null), plain.Rig);
    }

    [Fact]
    public void HidingThePartsOfTheMadeHairLeavesTheOthersAsTheyWere()
    {
        var plain = Start();
        int Hair(Session x) => x.Rig.Parts.Where(p => p.MaterialGroup == "Hair" && !DrawnHairBuilder.Owns(p.Name)).Sum(p => p.Vertices.Length);
        int all = Hair(plain), left = all;
        foreach (string part in new[] { "fringe", "sides", "back" })
        {
            var s = Start("celeste", "draw-hair hide-generated " + part);
            Assert.True(Hair(s) < all, part);
            left -= all - Hair(s);
            // Every point that is still there is one that was there before.
            static (int, int, int) Spot(V p) => ((int)MathF.Round(p.X * 5000), (int)MathF.Round(p.Y * 5000), (int)MathF.Round(p.Z * 5000));
            var had = plain.Rig.Parts.Where(p => p.MaterialGroup == "Hair").SelectMany(p => p.Vertices).Select(Spot).ToHashSet();
            Assert.All(s.Rig.Parts.Where(p => p.MaterialGroup == "Hair").SelectMany(p => p.Vertices).Where(p => !had.Contains(Spot(p))).Take(200), p => Assert.Fail($"New point {p}"));
            s.Run("draw-hair show-generated " + part);
            AssertSame(s.Rig, plain.Rig);
        }
        Assert.InRange(left, 0, all - 1);
    }

    [Fact]
    public void EveryInstructionIsOneUndoStep()
    {
        var s = Start();
        var packs = new List<string> { s.Scene.Pack() };
        string[] lines =
        [
            "draw-hair start bob", "draw-hair group Extra", "draw-hair strand Extra 10,0.9 12,0.2 15,-0.6", "draw-hair set Extra width 5 joints 4 color #112233",
            "draw-hair set Extra strand 1 curl 1", "draw-hair move Extra 1 2 1,0,0.5", "draw-hair smooth Extra", "draw-hair widths Extra 1 0.5,2,1", "draw-hair dot Fringe 3 1 2", "draw-hair flip Extra", "draw-hair duplicate Extra",
            "draw-hair rename Extra Other", "draw-hair convert Fringe", "draw-hair hide Fringe", "draw-hair show Fringe", "draw-hair show-generated sides", "draw-hair settle",
            "draw-hair delete Other", "draw-hair clear"
        ];
        foreach (string line in lines) { s.Run(line); packs.Add(s.Scene.Pack()); Assert.NotEqual(packs[^2], packs[^1]); }
        for (int i = packs.Count - 2; i >= 0; i--)
        {
            s.Run("undo");
            Assert.Equal(packs[i], s.Scene.Pack());
            if (i % 5 == 0) AssertSame(s.Rig, Scene.Read(packs[i]).BuildRig(null));
        }
    }

    [Fact]
    public void ConvertKeepsTheShapeAndFlipTwiceChangesNothing()
    {
        var s = Start("celeste", "draw-hair start bob");
        V[] Points() => [.. Drawn(s.Rig).SelectMany(p => p.Vertices)];
        var filled = Points();
        foreach (var g in s.Scene.Design!.DrawnHair!.Groups.Select(g => g.Name).ToArray()) s.Run("draw-hair convert " + g.Replace(' ', '-'));
        Assert.All(s.Scene.Design!.DrawnHair!.Groups, g => Assert.True(g.Fill == null && g.Strands.Count > 0));
        var converted = Points();
        Assert.Equal(filled.Length, converted.Length);
        for (int i = 0; i < filled.Length; i++) Assert.InRange(V.Distance(filled[i], converted[i]), 0, .0005f);
        string before = JsonSerializer.Serialize(s.Scene.Design.DrawnHair.Groups[0]);
        s.Run("draw-hair flip 1"); Assert.NotEqual(before, JsonSerializer.Serialize(s.Scene.Design.DrawnHair!.Groups[0]));
        s.Run("draw-hair flip 1"); Assert.Equal(before, JsonSerializer.Serialize(s.Scene.Design.DrawnHair!.Groups[0]));
    }

    [Fact]
    public void AMirroredStrandIsTheSameOnBothSides()
    {
        // The base body is the same left and right, so nothing but the mirror can make a difference.
        var s = Start("base-male-average", "draw-hair group Pair mirror on", "draw-hair strand Pair 60,0.8 70,0.1 72,-0.4");
        Assert.Equal(2, s.Rig.DrawnStrands.Count);
        var a = s.Rig.DrawnStrands[0].Control; var b = s.Rig.DrawnStrands[1].Control;
        for (int i = 0; i < a.Length; i++) Assert.InRange(V.Distance(a[i] with { X = -a[i].X }, b[i]), 0, .002f);
    }

    [Fact]
    public void DraggingAPointFollowsThePenAndKeepsFarPointsStill()
    {
        var s = Start("celeste", "draw-hair hide-generated all", "draw-hair group Test mirror on", "draw-hair strand Test 5,0.9 8,0.5 10,0.1 14,-0.3 16,-0.7");
        var look = Look(s, true, 0);
        var view = HairView.Of(look);
        foreach (bool mirrored in new[] { false, true })
        {
            var g = s.Scene.Design!.DrawnHair!.Groups[0];
            var mesh = s.Rig.DrawnStrands.Single(m => m.Mirrored == mirrored);
            V place = HairView.Place(s.Rig, mesh, 2);
            Vector2 at = Flat(look.Project(place)), to = at + new Vector2(18, 7);
            Assert.Equal(2, view.PickPoint(s.Rig, mesh, at.X, at.Y));
            var before = g.Strands[0].Copy();
            HairEdit.Move(g.Strands[0], before, 2, HairView.Steps(s.Rig, mesh, 2)(view.Step(place, at, to)), .5f);
            HairEdit.Live(s.Scene, s.Rig);
            mesh = s.Rig.DrawnStrands.Single(m => m.Mirrored == mirrored);
            Assert.InRange(Vector2.Distance(to, Flat(look.Project(HairView.Place(s.Rig, mesh, 2)))), 0, 2);
            Assert.Equal(before.Get(4), g.Strands[0].Get(4));
        }
    }

    [Fact]
    public void BrushesReachOnlyWhatIsUnderThem()
    {
        var s = Start("celeste", "draw-hair hide-generated all", "draw-hair group Test", "draw-hair strand Test -20,0.9 -22,0.4 -24,0 -25,-0.5", "draw-hair strand Test 30,0.9 32,0.4 34,0 35,-0.5");
        var view = HairView.Of(Look(s, false, 0));
        var g = s.Scene.Design!.DrawnHair!.Groups[0];
        string other = JsonSerializer.Serialize(g.Strands[1]);
        var at = Flat(view.Project(HairView.Place(s.Rig, s.Rig.DrawnStrands[0], 2)));
        Assert.True(view.Brush(s.Rig, g, -1, "Thicken", at, at, 30, 1) > 0);
        Assert.True(g.Strands[0].Widths![2] > 1);
        V root = g.Strands[0].Get(0), was = g.Strands[0].Get(2);
        view.Brush(s.Rig, g, -1, "Pull", at, at + new Vector2(-15, 0), 400, 1);
        // With a brush this wide the other strand moves too, but no root does.
        Assert.Equal(root, g.Strands[0].Get(0));
        Assert.True(g.Strands[0].Get(2).X < was.X);
        Assert.NotEqual(other, JsonSerializer.Serialize(g.Strands[1]));
        Assert.Equal(0, view.Brush(s.Rig, g, -1, "Thin", new(3, 3), new(3, 3), 20, 1));
    }

    [Fact]
    public void AGuideDotFollowsThePenAndNewStrokesFollowTheGuide()
    {
        var s = Start("celeste", "draw-hair hide-generated all", "draw-hair group Test");
        var view = HairView.Of(Look(s, false, 0));
        var g = s.Scene.Design!.DrawnHair!.Groups[0];
        var m = s.Rig.HairBody!;
        var pose = HairPen.Head(s.Rig).ToPose;
        int side = HairGuide.Columns + 2; // Character's left, in the second row.
        Vector2 At() => Flat(view.Project(HairView.DotPlace(g.Guide, m, pose, side)));
        var at = At();
        Assert.Equal(side, view.PickDot(s.Rig, g.Guide, at.X, at.Y));
        var (az, along) = g.Guide.DotAt(side);
        V before = g.Guide.At(m, az, along);
        view.MoveDot(s.Rig, g.Guide, null, side, at, at + new Vector2(20, 0));
        Assert.InRange(MathF.Abs(At().X - at.X - 20), 0, 2);
        Assert.True(g.Guide.At(m, az, along).X > before.X + .005f);
        g.Check();
    }

    [Fact]
    public void ExportsCarryTheHairItsBonesAndItsSwing()
    {
        var s = Start("vesper", "draw-hair start long", "draw-hair group Streak color #FF4488", "draw-hair strand Streak 15,0.9 20,0.2 24,-0.9 22,-2");
        var glb = Mesh.GltfJson(Export.Glb(s.Scene, s.Rig, ExportProfiles.Find("neutral")));
        string[] Nodes(JsonNode g) => [.. g["nodes"]!.AsArray().Select(n => n!["name"]?.ToString() ?? "")];
        var bones = s.Rig.Base.Where(b => DrawnHairBuilder.Owns(b.Name)).Select(b => b.Name).ToArray();
        Assert.NotEmpty(bones);
        Assert.All(bones, b => Assert.Contains(b, Nodes(glb)));
        Assert.Contains(glb["materials"]!.AsArray(), m => m!["name"]!.ToString().StartsWith("hair_drawn"));

        byte[] file = Export.Vrm(s.Scene, s.Rig, new VrmInfo("Test", "Tester"));
        var vrm = JsonNode.Parse(file.AsSpan(20, BitConverter.ToInt32(file, 12)))!;
        var names = Nodes(vrm);
        var swinging = vrm["extensions"]!["VRM"]!["secondaryAnimation"]!["boneGroups"]!.AsArray().SelectMany(g => g!["bones"]!.AsArray()).Select(b => names[(int)b!]).ToArray();
        Assert.Contains(swinging, n => n.StartsWith("hair_drawn_"));
        foreach (var group in s.Scene.Design!.DrawnHair!.Groups.Where(g => g.Bounce.Joints > 0))
            Assert.Contains(swinging, n => n.StartsWith($"hair_drawn_{group.Id}_"));
    }

    [Fact]
    public void HairSwingsWhenTheBodyMovesAndStaysPutWithoutJoints()
    {
        var s = Start("celeste", "draw-hair start long", "draw-hair hide-generated all", "draw-hair group Fixed joints 0", "draw-hair strand Fixed 100,0.5 100,-1");
        Assert.DoesNotContain(s.Rig.Base, b => b.Name.StartsWith($"hair_drawn_{s.Scene.Design!.DrawnHair!.Find(s.Scene.Design.DrawnHair.Groups[^1].Id)!.Id}_"));
        s.Run("showcase-anim"); s.Run("physics hair flow");
        var tracks = s.Scene.Keys.Values.SelectMany(k => k).Where(k => k.Key.StartsWith("r/hair_drawn_")).ToArray();
        Assert.All(tracks, t => Assert.True(float.IsFinite(t.Value)));
        Assert.True(tracks.Max(t => t.Value) - tracks.Min(t => t.Value) > 2);
        // Taking a group off takes its movement along, and nobody else's.
        string name = s.Scene.Design!.DrawnHair!.Groups[0].Name; int id = s.Scene.Design.DrawnHair.Groups[0].Id;
        int others = s.Scene.Keys.Values.Sum(k => k.Keys.Count(x => !x.StartsWith($"r/hair_drawn_{id}_")));
        s.Run("draw-hair delete " + name.Replace(' ', '-'));
        Assert.Equal(others, s.Scene.Keys.Values.Sum(k => k.Count));
        Scene.Read(s.Scene.Pack()).BuildRig(null);
    }

    [Fact]
    public void AHairstyleMovesToAnotherCharacter()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var a = Start("celeste", "draw-hair start twintails"); a.Folder = folder;
            a.Run("draw-hair save all tails.hair.json");
            var b = Start("base-male-broad"); b.Folder = folder;
            b.Run("draw-hair load tails.hair.json");
            string Groups(Session x) => JsonSerializer.Serialize(x.Scene.Design!.DrawnHair!.Groups);
            Assert.Equal(Groups(a), Groups(b));
            // It is fitted to the other head, not copied in metres.
            V Top(Session x) => x.Rig.DrawnStrands.Select(m => m.Control[0]).MaxBy(p => p.Y);
            Assert.InRange(HairSpace.ToHead(b.Rig.HairBody!, Top(b)).Y - HairSpace.ToHead(a.Rig.HairBody!, Top(a)).Y, -.06f, .06f);
            b.Run("draw-hair load tails.hair.json replace");
            Assert.Equal(a.Scene.Design!.DrawnHair!.Groups.Count, b.Scene.Design!.DrawnHair!.Groups.Count);
            b.Run("draw-hair load tails.hair.json");
            Assert.Equal(b.Scene.Design!.DrawnHair!.Groups.Count, b.Scene.Design.DrawnHair.Groups.Select(g => g.Name).Distinct().Count());
            File.WriteAllText(Path.Combine(folder, "bad.hair.json"), "{\"nothing\":1}");
            string before = b.Scene.Pack();
            Assert.Contains("not a hair file", Assert.ThrowsAny<Exception>(() => b.Run("draw-hair load bad.hair.json")).Message);
            Assert.Equal(before, b.Scene.Pack());
        }
        finally { Directory.Delete(folder, true); }
    }

    [Theory]
    [InlineData("draw-hair", "Say what to do")]
    [InlineData("draw-hair braid", "does not know")]
    [InlineData("draw-hair start mohawk", "")]
    [InlineData("draw-hair set Nobody width 3", "no hair group called")]
    [InlineData("draw-hair set Fringe width 99", "")]
    [InlineData("draw-hair set Fringe width", "")]
    [InlineData("draw-hair set Fringe colour red", "not a colour")]
    [InlineData("draw-hair strand Fringe 0,1 0,0", "made from settings")]
    [InlineData("draw-hair strand Drawn 0,1 nonsense", "not a point")]
    [InlineData("draw-hair strand Drawn 0,1 0,1", "one place")]
    [InlineData("draw-hair set Drawn strand 7 width 3", "no strands yet")]
    [InlineData("draw-hair dot Fringe 9 1 1", "")]
    [InlineData("draw-hair load missing.hair.json", "no file called")]
    [InlineData("draw-hair procedural Too count 150 layers 4", "400")]
    public void AMistakeIsExplainedAndChangesNothing(string line, string says)
    {
        var s = Start("celeste", "draw-hair start bob", "draw-hair group Drawn");
        string before = s.Scene.Pack();
        var rig = s.Rig;
        var e = Assert.ThrowsAny<Exception>(() => s.Run(line));
        Assert.Contains(says, e.Message);
        Assert.Equal(before, s.Scene.Pack());
        Assert.Same(rig, s.Rig);
        s.Run("undo");
        Assert.Equal(before.Contains("Drawn\""), true);
        Assert.DoesNotContain(s.Scene.Design!.DrawnHair!.Groups, g => g.Name == "Drawn"); // The mistake left no undo step.
    }

    [Fact]
    public void OnlyRecipeCharactersCanHaveIt()
    {
        var s = new Session();
        s.Run("new Mira");
        Assert.Contains("recipe character", Assert.ThrowsAny<Exception>(() => s.Run("draw-hair start bob")).Message);
    }

    [Fact]
    public void ADamagedProjectIsRefused()
    {
        var s = Start("celeste", "draw-hair group Test", "draw-hair strand Test 0,1 0,0");
        void Refuse(Action<JsonNode> harm)
        {
            var project = JsonNode.Parse(s.Scene.Pack())!;
            harm(project["Design"]!["DrawnHair"]!["Groups"]![0]!);
            Assert.Throws<InvalidDataException>(() => Scene.Read(project.ToJsonString()));
        }
        Scene.Read(JsonNode.Parse(s.Scene.Pack())!.ToJsonString());
        Refuse(g => g["Strands"]![0]!["Points"]!.AsArray().Add(1));
        Refuse(g => g["Strands"]![0]!["Points"]![0] = 1e9);
        Refuse(g => g["Shape"]!["Section"] = "star");
        Refuse(g => g["Shape"]!["Width"] = -1);
        Refuse(g => g["Bounce"]!["Joints"] = 500);
        Refuse(g => g["Color"] = "red");
        Refuse(g => g["Strands"] = null);
        Refuse(g => g["Guide"]!["Dots"] = new JsonArray(1, 2));
        Refuse(g => g["Fill"] = new JsonObject { ["Count"] = 1000000 });
    }
}
