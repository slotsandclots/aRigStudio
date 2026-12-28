using System.IO.Compression;
using System.Text.Json.Nodes;
namespace Studio.Tests;

// What the reviews of the hands-on character tools found: limits, odd files and changes from outside the tool.
[Trait("Category", "Slow")]
public class CreatorToolsLimitsTests
{
    static Session Start(params string[] lines)
    {
        var s = new Session { Folder = Path.GetTempPath() };
        foreach (string line in lines) s.Run(line);
        return s;
    }
    static PaintLayer Layer(Session s, string surface, int at = 0) => s.Scene.PaintOn(surface)!.Layers[at];

    [Fact]
    public void AnotherBodyShapeKeepsObjectsOnHair()
    {
        // Shorter hair on a smaller body has fewer joints.
        var s = Start("recipe base-male-average", "draw-hair start long", "draw-hair set 1 length 100 count 20", "prop cube", "object attach Cube to hair_drawn_1_L_0");
        var before = s.Rig.World[s.Scene.Props[0].Id].Translation;
        s.Run("shape-body build 0");
        Assert.DoesNotContain(s.Rig.Base, b => b.Name == "hair_drawn_1_L_0");
        Assert.Equal("head", s.Scene.Props[0].Parent);
        var after = s.Rig.World[s.Scene.Props[0].Id].Translation; Assert.True(V.Distance(before, after) < .1f);
        var scene = Scene.Read(s.Scene.Pack()); scene.BuildRig().Update(scene);
        s.Run("undo");
        Assert.Equal("hair_drawn_1_L_0", s.Scene.Props[0].Parent);
        Assert.True(V.Distance(before, s.Rig.World[s.Scene.Props[0].Id].Translation) < 1e-4f);
    }

    [Fact]
    public void HairColourTintsDrawnHairToo()
    {
        var bald = Start("recipe base-male-average", "draw-hair start short", "color hair #336699");
        Assert.Equal(0x336699, bald.Rig.Parts.Single(p => p.Name == "hair_drawn").Tint);
        var s = Start("recipe celeste", "draw-hair start short", "color hair #336699");
        Assert.Equal(0x336699, s.Rig.Parts.Single(p => p.Name == "hair_drawn").Tint);
        // Paint takes the tint into its picture, once.
        s.Run("layer add hair_drawn Paint"); s.Run("layer fill hair_drawn Paint #FF0000 opacity 0");
        var painted = s.Rig.PaintOf("hair_drawn")!;
        var copy = Scene.Read(s.Scene.Pack()); var rig = copy.BuildRig(); rig.Update(copy);
        rig.MatchPaint(copy); rig.Update(copy);
        Assert.Equal(painted.Shown, rig.PaintOf("hair_drawn")!.Shown);
        Assert.Null(copy.TintFor("hair_drawn"));
        s.Run("color hair original");
        Assert.Null(s.Scene.TintFor("hair_drawn"));
    }

    [Fact]
    public void PaintFollowsAGroupToItsNewColour()
    {
        var s = Start("recipe celeste", "draw-hair start long", "layer add hair_drawn Paint", "layer fill hair_drawn Paint #FF0000");
        s.Run("draw-hair set 1 color #112233");
        string own = s.Rig.Parts.Single(p => p.Name.StartsWith("hair_drawn_")).Name;
        Assert.NotNull(s.Scene.PaintOn("hair_drawn"));
        Assert.Equal(Layer(s, "hair_drawn").Version, Layer(s, own).Version);
        Assert.NotNull(s.Rig.PaintOf(own));
        s.Run("draw-hair set 1 color #445566");
        Assert.Null(s.Scene.PaintOn(own));
        Assert.Equal(2, s.Scene.Painted!.Count);
        Assert.Empty(s.Rig.PaintProblems);
    }

    [Fact]
    public void AWholeHairstyleHidesWhatItReplaces()
    {
        var into = new DrawnHair();
        HairEdit.Load(into, new DrawnHair { HideFringe = true, Groups = [new HairGroup { Fill = new() }] }, false);
        Assert.True(into.HideFringe && !into.HideBack && into.Groups.Count == 1);
    }

    [Theory]
    [InlineData("new Mira", "skin_face", "front leftCheek")]
    [InlineData("new Nova", "skin", "at head")]
    public void PaintedBuiltInCharactersExportAlignedData(string start, string surface, string place)
    {
        foreach (string color in new[] { "#E05070", "#E05071", "#30A060", "#112233", "#7F7F01" })
        {
            var s = Start(start, $"layer add {surface} Blush", $"layer dab {surface} Blush {color} {place} size 0.03 brush soft", "turn head 0 5 0", "key 0", "frame 10", "turn head 0 30 0", "key 10");
            var g = Mesh.GltfJson(Export.Glb(s.Scene, s.Rig));
            Assert.NotEmpty(g["animations"]!.AsArray());
            foreach (var a in g["accessors"]!.AsArray())
            {
                if (a!["bufferView"] is not { } view) continue;
                long at = (g["bufferViews"]![view.GetValue<int>()]!["byteOffset"]?.GetValue<long>() ?? 0) + (a["byteOffset"]?.GetValue<long>() ?? 0); int type = a["componentType"]!.GetValue<int>();
                Assert.Equal(0, at % (type is 5125 or 5126 ? 4 : type is 5122 or 5123 ? 2 : 1));
            }
        }
    }

    [Fact]
    public void AProjectOverThePaintLimitCanBeMadeSmaller()
    {
        var s = Start("recipe celeste", "layer add face_skin A", "layer add face_skin B", "layer add face_skin C");
        var paint = s.Scene.PaintOn("face_skin")!; var random = new Random(1);
        // Noise does not get smaller as a picture.
        foreach (var layer in paint.Layers) layer.Set(Enumerable.Range(0, paint.W * paint.H).Select(_ => random.Next() | unchecked((int)0xff000000)).ToArray(), paint.W, paint.H);
        for (int i = 0; s.Scene.PaintSize() <= Scene.MostPaint; i++) { var more = paint.Layers[i % 3].Copy(); more.Name = "More" + i; paint.Layers.Add(more); }
        s.Rig.Update(s.Scene);
        int count = paint.Layers.Count;
        Assert.Throws<InvalidOperationException>(() => s.Run("layer duplicate face_skin A"));
        Assert.Equal(count, s.Scene.PaintOn("face_skin")!.Layers.Count);
        s.Run("layer merge face_skin B");
        s.Run("layer delete face_skin C");
        Assert.Equal(count - 2, s.Scene.PaintOn("face_skin")!.Layers.Count);
        s.Run("layer detail face_skin 512");
        Assert.True(s.Scene.PaintSize() < Scene.MostPaint);
        s.Run("layer duplicate face_skin A");
    }

    [Fact]
    public void MergingALayerThatHoldsAClippedOneIsRefused()
    {
        var s = Start("recipe celeste", "layer add face_skin A", "layer add face_skin B", "layer add face_skin C", "layer fill face_skin A #FFFFFF", "layer dab face_skin B #FF0000 front leftCheek size 0.03", "layer fill face_skin C #0000FF", "layer clip face_skin C on");
        var shown = s.Rig.PaintOf("face_skin")!.Shown;
        Assert.Contains("clipped", Assert.Throws<InvalidOperationException>(() => s.Run("layer merge face_skin B")).Message);
        s.Run("layer merge face_skin C"); s.Run("layer merge face_skin B");
        var merged = s.Rig.PaintOf("face_skin")!.Shown;
        for (int i = 0; i < shown.Length; i++) for (int b = 0; b < 24; b += 8) Assert.InRange((shown[i] >> b & 255) - (merged[i] >> b & 255), -2, 2);
    }

    [Fact]
    public void DamagedLayoutsAreRefused()
    {
        static string Packed(Action<BinaryWriter> write)
        {
            using var file = new MemoryStream();
            using (var z = new DeflateStream(file, CompressionLevel.Fastest, true)) using (var w = new BinaryWriter(z)) write(w);
            return Convert.ToBase64String(file.ToArray());
        }
        Assert.ThrowsAny<IOException>(() => PaintUnwrap.Unpack(Packed(w => w.Write("x"))));
        Assert.Throws<InvalidDataException>(() => PaintUnwrap.Unpack(Packed(w => { w.Write7BitEncodedInt(1_000_000_000); w.Write(new byte[1000]); })));

        var s = Start("recipe celeste", "layer add face_skin A", "layer unwrap face_skin on");
        var made = s.Rig.PaintOf("face_skin")!.Made; var good = s.Scene.PaintOn("face_skin")!.Layout()!;
        Assert.True(good.Fits(made));
        Assert.False(new PaintUnwrap { Shape = good.Shape, Id = "x", Extra = good.Extra, Uv = good.Uv, Indices = [.. made.Indices, 0, 1, 2] }.Fits(made));
    }

    [Fact]
    public void AFileWithFarTooManyLayersIsRefusedBeforeUnpacking()
    {
        var clear = new PaintLayer(); clear.Set(new int[256 * 256], 256, 256); string png = clear.Png!;
        var scene = new Scene { Model = "Empty", Painted = [.. Enumerable.Range(0, 5).Select(i => new SurfacePaint { Surface = "s" + i, W = 2048, H = 2048, Layers = [.. Enumerable.Range(0, 30).Select(n => new PaintLayer { Name = "L" + n, Png = png })] })] };
        Assert.Contains("memory", Assert.Throws<InvalidDataException>(() => Scene.Read(scene.Pack())).Message);
    }

    [Fact]
    public void UndoStepsSharePictures()
    {
        string picture = new('A', 100_000), other = new string('B', 99_999) + "C";
        string Project(int i, string png) => $"{{\"n\":{i},\"Png\":\"{png}\",\"x\":1,\"Png\":\"small\",\"Unwrap\":\"{picture}\"}}";
        var steps = new UndoSteps(50, 1_000_000);
        for (int i = 0; i < 60; i++) steps.Push(Project(i, i % 2 == 0 ? picture : other));
        Assert.Equal(50, steps.Count);
        Assert.InRange(steps.Size, 200_000, 210_000);
        for (int i = 59; i >= 10; i--) { Assert.Equal(Project(i, i % 2 == 0 ? picture : other), steps.Peek()); Assert.Equal(Project(i, i % 2 == 0 ? picture : other), steps.Pop()); }
        Assert.Equal(0, steps.Size); Assert.Equal(0, steps.Count);
        // The oldest go when there is no room, and the newest always stays.
        for (int i = 0; i < 20; i++) steps.Push(new string((char)('a' + i), 300_000));
        Assert.Equal(3, steps.Count); Assert.StartsWith("t", steps.Peek());
        steps.Push(new string('z', 2_000_000)); Assert.Equal(1, steps.Count);
        steps.Push("\"Png\":\"" + picture); Assert.Equal("\"Png\":\"" + picture, steps.Pop());
    }

    [Fact]
    public void OnlyGuideDotsFacingTheViewerCanBePicked()
    {
        var s = Start("recipe celeste", "draw-hair start short");
        var guide = s.Scene.Design!.DrawnHair!.Groups[0].Guide; V head = s.Rig.World["head"].Translation;
        var view = new HairView(v => new V((v.X - head.X) * 1000, -(v.Y - head.Y) * 1000, v.Z), (_, _) => default, _ => true);
        var pose = HairPen.Head(s.Rig).ToPose; var m = HairEdit.Body(s.Rig); int behind = 0;
        V middle = V.Transform(HairSpace.ToBody(m, V.Zero), pose);
        for (int i = 0; i < HairGuide.Rows * HairGuide.Columns; i++)
        {
            var at = HairView.DotPlace(guide, m, pose, i); var q = view.Project(at);
            int hit = view.PickDot(s.Rig, guide, q.X, q.Y, 1);
            if (at.Z < middle.Z) behind++;
            if (hit >= 0) Assert.True(HairView.DotPlace(guide, m, pose, hit).Z > middle.Z);
            else Assert.True(at.Z <= middle.Z);
        }
        Assert.True(behind > 5);
    }

    [Theory]
    [InlineData("brush")] [InlineData("eraser")] [InlineData("smudge")] [InlineData("blur")]
    public void WideBrushesGiveTheSamePictureEveryTime(string kind)
    {
        int[] Paint()
        {
            var s = Start("recipe base-male-average", "layer add skin_body A", "layer detail skin_body 1024", "layer pattern skin_body A checks #3060C0 size 0.05");
            string color = kind == "brush" ? " #FF8800" : "";
            s.Run($"layer stroke skin_body A{color} front 0 1.35 0.05 1.3 size 0.3 brush {kind} opacity 0.7");
            return Layer(s, "skin_body").Pixels(1024, 1024)!;
        }
        Assert.Equal(Paint(), Paint());
    }

    [Fact]
    public void RecolouringPaintedHairStaysWithinTheLimit()
    {
        var s = Start("recipe celeste", "draw-hair start twintails", "layer add hair_drawn L1", "layer detail hair_drawn 2048", "layer fill hair_drawn L1 #FF0000");
        var paint = s.Scene.PaintOn("hair_drawn")!;
        for (int i = 0; i < 29; i++) { var more = paint.Layers[0].Copy(); more.Name = "More" + i; paint.Layers.Add(more); }
        var groups = s.Scene.Design!.DrawnHair!.Groups.Select(g => g.Id).ToArray(); int refused = 0;
        for (int i = 0; i < groups.Length; i++)
        {
            string before = s.Scene.Pack();
            try { s.Run($"draw-hair set {i + 1} color #1122{i:X2}"); } catch (InvalidOperationException) { refused++; Assert.Equal(before, s.Scene.Pack()); }
            Assert.True(s.Scene.PaintPixels() <= Scene.MostPixels);
        }
        Assert.True(refused > 0);
        Scene.Read(s.Scene.Pack());
    }

    [Fact]
    public void EveryGroupThatLeavesASurfaceTakesItsPaint()
    {
        var s = Start("recipe celeste", "draw-hair start long", "layer add hair_drawn L", "layer fill hair_drawn L #FF0000");
        s.Rig = HairEdit.Change(s.Scene, s.Rig, h => { int i = 0; foreach (var g in h.Groups) g.Color = $"#10203{i++}"; });
        Assert.Equal(s.Scene.Design!.DrawnHair!.Groups.Count, s.Scene.Painted!.Count);
        Assert.Null(s.Scene.PaintOn("hair_drawn")); Assert.Empty(s.Rig.PaintProblems);
    }

    [Theory]
    [InlineData(false, false)] [InlineData(true, false)] [InlineData(false, true)] [InlineData(true, true)]
    public void ExportsKeepTheHairTintWhicheverHairIsPainted(bool made, bool drawn)
    {
        var s = Start("recipe celeste", "draw-hair start short", "color hair #336699");
        if (made) s.Run("layer add hair P");
        if (drawn) s.Run("layer add hair_drawn P");
        var copy = Scene.Read(s.Scene.Pack()); var rig = copy.BuildRig(); rig.Update(copy); rig.MatchPaint(copy); rig.Update(copy);
        foreach (string name in new[] { "hair", "hair_drawn" })
        {
            bool painted = name == "hair" ? made : drawn;
            Assert.Equal(painted ? null : "336699", copy.TintFor(name));
            var on = rig.Parts.First(p => p.Name == name); var seen = s.Rig.Parts.First(p => p.Name == name);
            Assert.Equal(seen.Pixels, on.Pixels); Assert.Equal(seen.Tint, on.Tint);
            var material = Mesh.GltfJson(Export.Glb(s.Scene, s.Rig))["materials"]!.AsArray().First(m => m!["name"]!.ToString() == name)!;
            var factor = material["pbrMetallicRoughness"]!["baseColorFactor"];
            Assert.Equal(painted, factor == null || factor[0]!.GetValue<float>() > .99f);
        }
    }

    [Fact]
    public void MergingIntoAClippedLayerIsRefused()
    {
        var s = Start("recipe celeste", "layer add face_skin A", "layer add face_skin B", "layer add face_skin C", "layer clip face_skin B on");
        Assert.Contains("clipped", Assert.Throws<InvalidOperationException>(() => s.Run("layer merge face_skin C")).Message);
        s.Run("layer clip face_skin C on"); s.Run("layer merge face_skin C");
    }
}
