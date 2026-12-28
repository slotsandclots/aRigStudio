using System.Runtime.InteropServices;

namespace Studio.Tests;

// Painting on the character's own surfaces in layers (PaintLayers.cs, PaintUnwrap.cs, PaintBrush.cs, PaintDesk.cs, BatchPaintLayers.cs).
[Trait("Category", "Slow")]
public class PaintLayersTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "arig-paint-" + Guid.NewGuid().ToString("N"));
    public PaintLayersTests() => Directory.CreateDirectory(folder);
    public void Dispose() => Directory.Delete(folder, true);
    string In(string name) => Path.Combine(folder, name);
    Session Start(params string[] lines)
    {
        var session = new Session { Folder = folder };
        foreach (string line in lines) session.Run(line);
        return session;
    }
    static string Refused(Session s, string line)
    {
        string before = s.Scene.Pack();
        var problem = Assert.ThrowsAny<Exception>(() => s.Run(line));
        Assert.True(problem is InvalidOperationException or InvalidDataException, line + " gave " + problem);
        Assert.Equal(before, s.Scene.Pack());
        return problem.Message;
    }
    static Surface Part(Session s, string name) => s.Rig.Parts.Single(p => p.Name == name);

    // Images of a GLB by the name of the material that shows them.
    static (int[] Pixels, int W, int H, float[] Tint) Texture(byte[] glb, Func<JsonNode, bool> material)
    {
        var g = Mesh.GltfJson(glb); var m = g["materials"]!.AsArray().First(x => material(x!))!["pbrMetallicRoughness"]!;
        var image = g["images"]![Rig.Index(g["textures"]![Rig.Index(m["baseColorTexture"]!["index"])]!["source"])]!;
        var view = g["bufferViews"]![Rig.Index(image["bufferView"])]!;
        int start = 28 + BitConverter.ToInt32(glb, 12) + (view["byteOffset"]?.GetValue<int>() ?? 0);
        var (pixels, w, h) = Png.Read(glb.AsSpan(start, Rig.Index(view["byteLength"])).ToArray());
        return (pixels, w, h, m["baseColorFactor"]?.AsArray().Select(x => x!.GetValue<float>()).ToArray() ?? [1, 1, 1, 1]);
    }
    static bool Near(int a, int b, int within) => Math.Abs((a >> 16 & 255) - (b >> 16 & 255)) <= within && Math.Abs((a >> 8 & 255) - (b >> 8 & 255)) <= within && Math.Abs((a & 255) - (b & 255)) <= within;

    [Theory]
    [InlineData("new Mira", "skin_face"), InlineData("new Mira", "hair"), InlineData("new Wren", null), InlineData("recipe celeste", "face_skin"), InlineData("recipe celeste", "outfit_bodysuit")]
    public void TakingThePaintAwayBringsBackTheSameCharacter(string start, string? surface)
    {
        var s = Start(start); surface ??= s.Rig.Parts[0].Name;
        string clean = s.Scene.Pack(); byte[] plain = Export.Glb(s.Scene, s.Rig);
        Assert.DoesNotContain("Painted", clean);
        var part = Part(s, surface); var (pixels, uv, indices, points, color) = (part.Pixels, part.Uv, part.Indices, part.Original, part.Color);
        s.Run($"layer add {surface} Paint"); s.Run($"layer fill {surface} Paint #30C050 opacity 0.5");
        Assert.NotSame(pixels, part.Pixels);
        Assert.NotEqual(plain, Export.Glb(s.Scene, s.Rig));
        string painted = s.Scene.Pack();
        s.Run($"layer clear {surface}");
        Assert.Equal(clean, s.Scene.Pack());
        Assert.Same(pixels, part.Pixels); Assert.Same(uv, part.Uv); Assert.Same(indices, part.Indices); Assert.Same(points, part.Original); Assert.Equal(color, part.Color);
        Assert.Equal(plain, Export.Glb(s.Scene, s.Rig));
        s.Run("undo"); Assert.Equal(painted, s.Scene.Pack()); Assert.NotSame(pixels, Part(s, surface).Pixels);
        s.Run("undo 2"); Assert.Equal(clean, s.Scene.Pack());
        Assert.Equal(plain, Export.Glb(s.Scene, s.Rig));
    }

    [Fact]
    public void EveryBlendMixesAsItsNameSays()
    {
        const int under = unchecked((int)0xff408040), over = unchecked((int)0xffc04080);
        int Mix(string blend, float opacity = 1) => PaintMix.Pixel(under, [new([over], opacity, Array.IndexOf(PaintLayer.Blends, blend), false)], 0, true) & 0xffffff;
        Assert.Equal(0xC04080, Mix("normal"));
        Assert.Equal(0x302020, Mix("multiply"));
        Assert.True(Near(0xD0A0A0, Mix("screen"), 1));
        Assert.True(Near(0x604040, Mix("overlay"), 2));
        Assert.Equal(0xFFC0C0, Mix("add"));
        Assert.True(Near(0x806060, Mix("normal", .5f), 1));
        Assert.Equal(under & 0xffffff, Mix("add", 0));
    }

    [Fact]
    public void ClearSurfacesTakePaintAndClippedPaintStaysInside()
    {
        int clear = 0x00ffffff, red = unchecked((int)0xffff0000), half = unchecked((int)0x80ff0000);
        PaintMix.Sheet Red(int c, bool clip = false) => new([c], 1, 0, clip);
        Assert.Equal(red, PaintMix.Pixel(clear, [Red(red)], 0, false));
        Assert.Equal(clear, PaintMix.Pixel(clear, [Red(0)], 0, false));
        Assert.Equal(clear, PaintMix.Pixel(clear, [Red(red, true)], 0, false));
        // A solid surface keeps the alpha it had, which some shaders use for other things.
        Assert.Equal(0x40ff0000, PaintMix.Pixel(0x40ffffff, [Red(red)], 0, true));
        // Clipped to a half painted layer below, and to a hidden one.
        int both = PaintMix.Pixel(unchecked((int)0xff000000), [Red(half), new([unchecked((int)0xff0000ff)], 1, 0, true)], 0, true);
        Assert.InRange(both & 255, 126, 130);
        Assert.Equal(unchecked((int)0xff000000), PaintMix.Pixel(unchecked((int)0xff000000), [new([red], 0, 0, false), new([red], 1, 0, true)], 0, true));
    }

    [Fact]
    public void AStrokeNeverGoesPastItsOpacityAndTheNextOneAdds()
    {
        var s = Start("new Mira", "layer add skin_face Paint");
        var paint = s.Scene.PaintOn("skin_face")!; var layer = paint.Layers[0];
        int Most() => layer.Pixels(paint.W, paint.H)!.Max(c => c >>> 24);
        s.Run("layer stroke skin_face Paint #FF0000 front -0.02 1.47 0.02 1.47 -0.02 1.47 0.02 1.47 size 0.02 opacity 0.4");
        Assert.InRange(Most(), 100, 104);
        s.Run("layer stroke skin_face Paint #FF0000 front -0.02 1.47 0.02 1.47 size 0.02 opacity 0.4");
        Assert.InRange(Most(), 161, 165);
        s.Run("undo"); layer = s.Scene.PaintOn("skin_face")!.Layers[0];
        Assert.InRange(Most(), 100, 104);
    }

    // Which body points of a surface are covered, by the paint where each triangle has its middle.
    static List<(V At, V Normal, int Paint)> Covered(Session s, string surface, int layer = 0)
    {
        var paint = s.Scene.PaintOn(surface)!; var state = s.Rig.PaintOf(surface)!; var pixels = paint.Layers[layer].Pixels(paint.W, paint.H)!;
        state.Map.Pose(); var part = state.Part; var found = new List<(V, V, int)>();
        for (int t = 0; t < state.Map.Count; t++)
        {
            var (a, b, c) = state.Map.Corners(t);
            var uv = (part.Uv[part.Indices[t * 3]] + part.Uv[part.Indices[t * 3 + 1]] + part.Uv[part.Indices[t * 3 + 2]]) / 3;
            int x = (int)(uv.X * paint.W), y = (int)(uv.Y * paint.H);
            if ((uint)x < (uint)paint.W && (uint)y < (uint)paint.H) found.Add(((a + b + c) / 3, state.Map.N[t], pixels[y * paint.W + x]));
        }
        return found;
    }

    [Fact]
    public void ADabCoversItsCircleAcrossCutsAndNothingBehindIt()
    {
        // The forearm of a plain male body, all the way round, so that whichever cut runs along it is crossed.
        var s = Start("recipe base-male-average");
        string skin = s.Rig.Parts.First(p => p.Name.Contains("skin") && !p.Name.Contains("face")).Name;
        s.Run($"layer add {skin} Paint");
        var elbow = s.Rig.World["leftLowerArm"].Translation; var wrist = s.Rig.World["leftHand"].Translation; V middle = (elbow + wrist) / 2, axis = V.Normalize(wrist - elbow);
        V side = V.Normalize(V.Cross(axis, V.UnitZ)), front = V.Cross(side, axis);
        var state = s.Rig.PaintOf(skin)!; var paint = s.Scene.PaintOn(skin)!;
        bool crossed = false;
        for (int k = 0; k < 8; k++)
        {
            var (sin, cos) = MathF.SinCos(k * MathF.Tau / 8); V outward = side * cos + front * sin;
            var hit = state.Map.Look(middle + outward, -outward)!.Value;
            var stroke = new PaintStroke(s.Scene, s.Rig, paint, paint.Layers[0], new PaintBrush { Color = 0xff0000, Size = .03f, Hardness = 1 });
            stroke.Dab(hit); stroke.End(); s.Rig.Update(s.Scene);
            var covered = Covered(s, skin);
            var close = covered.Where(c => V.Distance(c.At, hit.Point) < .012f && V.Dot(c.Normal, hit.Normal) > .5f).ToArray();
            Assert.NotEmpty(close);
            Assert.All(close, c => Assert.True(c.Paint >>> 24 > 200, "A place under the brush was left bare"));
            Assert.All(covered.Where(c => V.Distance(c.At, hit.Point) > .017f), c => Assert.Equal(0, c.Paint >>> 24));
            // The same place in space with two places on the flat layout.
            var part = state.Part; var corners = state.Map.Under(hit, .012f).SelectMany(t => Enumerable.Range(0, 3).Select(j => part.Indices[t * 3 + j])).Distinct().ToArray();
            crossed |= corners.GroupBy(i => part.Original[i]).Any(g => g.Any(i => Vector2.Distance(part.Uv[i], part.Uv[g.First()]) > .02f));
            paint.Layers[0].Set(null, paint.W, paint.H);
        }
        Assert.True(crossed, "None of the dabs met a cut in the flat layout");
    }

    [Fact]
    public void ABrushOnTheChestLeavesTheBackAlone()
    {
        var s = Start("new Mira", "layer add top Paint", "layer dab top Paint #FF0000 front 0 1.12 size 0.3");
        var covered = Covered(s, "top");
        Assert.Contains(covered, c => c.Paint >>> 24 > 200 && c.Normal.Z > .5f);
        Assert.DoesNotContain(covered, c => c.Paint >>> 24 > 0 && c.Normal.Z < -.3f);
    }

    [Fact]
    public void MirrorFindsTheOtherArmInAnyPose()
    {
        var s = Start("recipe base-male-average", "reach rightHand -0.3 1.3 0.25");
        string skin = s.Rig.Parts.First(p => p.Name.Contains("skin") && !p.Name.Contains("face")).Name;
        s.Run($"layer add {skin} Paint"); V arm = (s.Rig.World["leftLowerArm"].Translation + s.Rig.World["leftHand"].Translation) / 2;
        s.Run(FormattableString.Invariant($"layer dab {skin} Paint #FF0000 at {arm.X} {arm.Y} {arm.Z} size 0.04 mirror on"));
        // Measured in square centimetres on the body at rest, where both sides are mirror images.
        var covered = Covered(s, skin); var map = s.Rig.PaintOf(skin)!.Map; float left = 0, right = 0;
        for (int t = 0; t < map.Count; t++)
        {
            var (a, b, c) = map.AtRest(t); float area = V.Cross(b - a, c - a).Length() * 5000 * (covered[t].Paint >>> 24) / 255f;
            if (a.X > 0) left += area; else right += area;
        }
        Assert.True(covered.Count == map.Count && left > 1.5f && right > 1.5f, $"left {left}, right {right}");
        Assert.InRange(right / left, .85f, 1.18f);
    }

    [Fact]
    public void LockedPaintOnlyRecoloursAndTheEraserAndBlurWork()
    {
        var s = Start("new Mira", "layer add skin_face Paint", "layer dab skin_face Paint #FF0000 front 0 1.46 size 0.02 hardness 1", "layer lock skin_face Paint on", "layer dab skin_face Paint #0000FF front 0 1.46 size 0.05 hardness 1");
        var paint = s.Scene.PaintOn("skin_face")!; int[] now = paint.Layers[0].Pixels(paint.W, paint.H)!; int count = now.Count(c => c >>> 24 > 0);
        Assert.Contains(now, c => c == unchecked((int)0xff0000ff));
        Assert.DoesNotContain(now, c => c >>> 24 > 200 && (c >> 16 & 255) > 30);
        s.Run("layer lock skin_face Paint off"); s.Run("layer dab skin_face Paint #0000FF front 0 1.46 size 0.05 hardness 1");
        paint = s.Scene.PaintOn("skin_face")!; now = paint.Layers[0].Pixels(paint.W, paint.H)!;
        Assert.True(now.Count(c => c >>> 24 > 0) > count * 3);
        double soft = now.Count(c => c >>> 24 is > 20 and < 235);
        s.Run("layer dab skin_face Paint front 0.025 1.46 0.025 1.462 0.025 1.458 size 0.03 brush blur");
        paint = s.Scene.PaintOn("skin_face")!; now = paint.Layers[0].Pixels(paint.W, paint.H)!;
        Assert.True(now.Count(c => c >>> 24 is > 20 and < 235) > soft * 1.1, "Blur did not soften the edge");
        s.Run("layer dab skin_face Paint front 0 1.46 size 0.02 brush eraser hardness 1");
        var state = s.Rig.PaintOf("skin_face")!; var at = state.Map.Flat(state.Map.Look(new(0, 1.46f, 5), -V.UnitZ)!.Value);
        Assert.Equal(0, s.Scene.PaintOn("skin_face")!.Layers[0].Pixels(paint.W, paint.H)![(int)at.Y * paint.W + (int)at.X] >>> 24);
        Assert.Equal(state.Under[(int)at.Y * paint.W + (int)at.X], state.Shown[(int)at.Y * paint.W + (int)at.X]);
    }

    [Fact]
    public void SmudgeCarriesPaintAlong()
    {
        var s = Start("new Mira", "layer add skin_face Paint", "layer dab skin_face Paint #FF0000 front -0.015 1.46 size 0.02 hardness 1");
        int At(float x) { var p = s.Scene.PaintOn("skin_face")!; var state = s.Rig.PaintOf("skin_face")!; state.Map.Pose(); var f = state.Map.Flat(state.Map.Look(new(x, 1.46f, 5), -V.UnitZ)!.Value); return p.Layers[0].Pixels(p.W, p.H)![(int)f.Y * p.W + (int)f.X] >>> 24; }
        Assert.Equal(0, At(0));
        s.Run("layer stroke skin_face Paint front -0.015 1.46 0.01 1.46 size 0.015 brush smudge");
        Assert.True(At(0) > 40, "Nothing was dragged along: " + At(0));
    }

    [Fact]
    public void TintingChangesTheSurfaceAndNotThePaint()
    {
        var s = Start("new Mira", "layer add hair Mark", "layer dab hair Mark #20C0FF back 0 1.5 size 0.04 hardness 1");
        var state = s.Rig.PaintOf("hair")!; int spot = Array.FindIndex(s.Scene.PaintOn("hair")!.Layers[0].Pixels(state.W, state.H)!, c => c >>> 24 == 255);
        int bare = Array.FindIndex(state.Map.Owner, o => o > 0); while (state.Shown[bare] != state.Under[bare]) bare++;
        int before = state.Shown[bare];
        s.Run("color hair #804020");
        state = s.Rig.PaintOf("hair")!;
        Assert.Equal(0x20C0FF, state.Shown[spot] & 0xffffff);
        Assert.Equal(PaintMix.Times(before, 0x804020), state.Shown[bare]);
        // The exported picture has the tint in it exactly once.
        var (pixels, w, h, tint) = Texture(Export.Glb(s.Scene, s.Rig), m => m["name"]!.GetValue<string>().Contains("hair", StringComparison.OrdinalIgnoreCase) && !m["name"]!.GetValue<string>().Contains("under"));
        Assert.Equal((state.W, state.H), (w, h)); Assert.All(tint, x => Assert.Equal(1, x));
        Assert.Equal(state.Shown[spot] & 0xffffff, pixels[spot] & 0xffffff); Assert.Equal(state.Shown[bare] & 0xffffff, pixels[bare] & 0xffffff);
        Assert.Equal("804020", s.Scene.Colors["hair"]);
    }

    [Theory]
    [InlineData("new Mira", "top_trim"), InlineData("new Wren", null), InlineData("recipe celeste", "hair")]
    public void ANewFlatLayoutIsWrittenToTheFile(string start, string? surface)
    {
        var s = Start(start); surface ??= s.Rig.Parts.First(p => p.Uv.Length != p.Vertices.Length || p.Pixels == null).Name;
        s.Run($"layer add {surface} Paint"); s.Run($"layer pattern {surface} Paint dots #FF2080 size 0.03");
        Assert.NotNull(s.Scene.PaintOn(surface)!.Unwrap);
        var part = Part(s, surface);         byte[] glb = Export.Glb(s.Scene, s.Rig); var g = Mesh.GltfJson(glb);
        var primitive = g["meshes"]!.AsArray().SelectMany(m => m!["primitives"]!.AsArray()).First(p => g["materials"]![Rig.Index(p!["material"])]!["name"]!.GetValue<string>() == surface)!;
        T[] Read<T>(JsonNode? accessor) where T : unmanaged
        {
            var a = g["accessors"]![Rig.Index(accessor)]!; var view = g["bufferViews"]![Rig.Index(a["bufferView"])]!;
            int from = 28 + BitConverter.ToInt32(glb, 12) + (view["byteOffset"]?.GetValue<int>() ?? 0) + (a["byteOffset"]?.GetValue<int>() ?? 0);
            int each = (typeof(T) == typeof(ushort) || typeof(T) == typeof(float)) && a["type"]!.GetValue<string>() == "VEC4" ? 4 : 1;
            return MemoryMarshal.Cast<byte, T>(glb.AsSpan(from))[..(a["count"]!.GetValue<int>() * each)].ToArray();
        }
        var attributes = primitive["attributes"]!;
        Assert.Equal(part.Uv, Read<Vector2>(attributes["TEXCOORD_0"]));
        // Recipe characters are written with their styling, which can round a point differently.
        Assert.All(part.Original.Zip(Read<V>(attributes["POSITION"])), p => Assert.True(V.Distance(p.First, p.Second) < 1e-6f)); Assert.All(part.OriginalNormals.Zip(Read<V>(attributes["NORMAL"])), p => Assert.True(V.Distance(p.First, p.Second) < 1e-3f));
        var (joints, weights) = (Read<ushort>(attributes["JOINTS_0"]), Read<float>(attributes["WEIGHTS_0"]));
        Assert.Equal(part.Weights.Length, weights.Length);
        // An exporter may join two shares of the same bone, so the total for each bone counts.
        for (int i = 0; i < weights.Length; i++)
        {
            int v = i / 4 * 4; float Share(ushort[] b, float[] w) => Enumerable.Range(v, 4).Where(k => b[k] == part.Bones[i]).Sum(k => w[k]);
            if (part.Weights[i] > 0) Assert.InRange(MathF.Abs(Share(joints, weights) - Share(part.Bones, part.Weights)), 0, 1e-4f);
        }
        bool small = g["accessors"]![Rig.Index(primitive["indices"])]!["componentType"]!.GetValue<int>() == 5123;
        Assert.Equal(part.Indices, small ? Read<ushort>(primitive["indices"]).Select(i => (int)i) : Read<int>(primitive["indices"]));
        // No two places share pixels any more.
        Assert.True(PaintUnwrap.Look(part).Shared < .02f);
        // The new points lie exactly on the ones they were split from, or the surface would come apart when it moves.
        var made = s.Rig.AsMade(part); var extra = s.Scene.PaintOn(surface)!.Layout()!.Extra;
        for (int i = 0; i < extra.Length; i++) Assert.Equal(part.World[extra[i]], part.World[made.Original.Length + i]);
    }

    [Fact]
    public void PaintReachesUnrealFilesAndAvatars()
    {
        var s = Start("recipe celeste", "layer add outfit_bodysuit Paint", "layer fill outfit_bodysuit Paint #11EE22", "layer add face_skin Paint", "layer fill face_skin Paint #EE11DD");
        static int Count((int[] Pixels, int W, int H, float[]) t, int rgb) => t.Pixels.Count(c => Near(c, rgb, 6));
        int Everywhere(byte[] file, int rgb)
        {
            int n = Mesh.GltfJson(file)["materials"]!.AsArray().Count, sum = 0;
            for (int i = 0; i < n; i++)
            {
                int k = 0, want = i; if (Mesh.GltfJson(file)["materials"]![i]!["pbrMetallicRoughness"]?["baseColorTexture"] == null) continue;
                sum += Count(Texture(file, _ => k++ == want), rgb);
            }
            return sum;
        }
        string before = s.Scene.Pack();
        // Avatars hold each colour as the editor shows it in the light (AvatarPaint.cs).
        int InTheLight(string part, int rgb) => new AvatarPaint(s.Scene.Render).Lit(s.Rig.Parts.Single(p => p.Name == part), [rgb])[0] & 0xffffff;
        foreach (var (file, avatar) in new[] { (Export.Glb(s.Scene, s.Rig), false), (Export.Glb(s.Scene, s.Rig, ExportProfiles.Find("unreal")), false), (Export.Vrm(s.Scene, s.Rig, new VrmInfo("Painted", "Tester")), true) })
        {
            Assert.True(Everywhere(file, avatar ? InTheLight("outfit_bodysuit", 0x11EE22) : 0x11EE22) > 20000, "The bodysuit's paint is missing");
            Assert.True(Everywhere(file, avatar ? InTheLight("face_skin", 0xEE11DD) : 0xEE11DD) > 20000, "The face's paint is missing");
        }
        Assert.Equal(before, s.Scene.Pack());
    }

    [Fact]
    public void SaveAndReopenKeepsEverything()
    {
        var s = Start("new Mira", "layer add skin_face Blush", "layer dab skin_face Blush #E05070 front 0.04 1.47 size 0.03 brush soft mirror on", "layer add skin_face Shade", "layer dab skin_face Shade #604060 front 0 1.44 size 0.03",
            "layer blend skin_face Shade multiply", "layer opacity skin_face Shade 0.4", "layer clip skin_face Shade on", "layer add hair Tips", "layer gradient hair Tips from clear to #40D0FF", "save a.arig");
        Assert.Equal(Scene.CreatorFormat, s.Scene.Format);
        var again = Start("open a.arig");
        Assert.Equal(s.Scene.Pack(), again.Scene.Pack());
        foreach (string name in new[] { "skin_face", "hair" }) Assert.Equal(Part(s, name).Pixels, Part(again, name).Pixels);
        Assert.Equal(Export.Glb(s.Scene, s.Rig), Export.Glb(again.Scene, again.Rig));
        // A project that never used layers does not mention them and keeps its old format.
        Assert.True(Start("new Mira", "color hair #123456").Scene is var plain && !plain.Pack().Contains("Painted") && plain.Format < Scene.CreatorFormat);
    }

    [Fact]
    public void LayersCanBeArrangedAndMerged()
    {
        var s = Start("new Mira", "layer add skin_face One", "layer dab skin_face One #FF0000 front 0 1.46 size 0.03", "layer add skin_face Two", "layer dab skin_face Two #0000FF front 0.01 1.46 size 0.03 opacity 0.6");
        string[] Names() => s.Scene.PaintOn("skin_face")!.Layers.Select(l => l.Name).ToArray();
        int[] shown = Part(s, "skin_face").Pixels!;
        s.Run("layer duplicate skin_face Two"); Assert.Equal(["One", "Two", "Two copy"], Names());
        s.Run("layer delete skin_face 3"); s.Run("layer down skin_face Two"); Assert.Equal(["Two", "One"], Names());
        Assert.NotEqual(shown, Part(s, "skin_face").Pixels);
        s.Run("undo"); Assert.Equal(["One", "Two"], Names()); Assert.Equal(shown, Part(s, "skin_face").Pixels);
        s.Run("layer merge skin_face Two"); Assert.Equal(["One"], Names());
        Assert.All(shown.Zip(Part(s, "skin_face").Pixels!), p => Assert.True(Near(p.First, p.Second, 2)));
        s.Run("layer rename skin_face One Warm glow"); Assert.Equal(["Warm glow"], Names());
        s.Run("layer hide skin_face 1"); Assert.Equal(s.Rig.PaintOf("skin_face")!.Under, Part(s, "skin_face").Pixels);
    }

    [Fact]
    public void FillingAPieceColoursOnlyThatPiece()
    {
        var s = Start("new Mira", "layer add hair Lock", "layer fill hair Lock #FF0000 back 0 1.5");
        var state = s.Rig.PaintOf("hair")!; state.Map.Pose(); var pixels = s.Scene.PaintOn("hair")!.Layers[0].Pixels(state.W, state.H)!;
        int piece = state.Map.Island[state.Map.Look(new(0, 1.5f, -5), V.UnitZ)!.Value.Triangle];
        Assert.True(state.Map.Island.Distinct().Count() > 1);
        for (int i = 0; i < pixels.Length; i++) if (state.Map.Owner[i] != 0) Assert.Equal(state.Map.Island[Math.Abs(state.Map.Owner[i]) - 1] == piece ? 255 : 0, pixels[i] >>> 24);
    }

    [Fact]
    public void ADecalKeepsItsSizeAndIsNotMirrored()
    {
        // Left half red, right half blue, so that a flipped picture shows.
        var picture = new int[64 * 32]; for (int i = 0; i < picture.Length; i++) picture[i] = unchecked((int)(i % 64 < 32 ? 0xffff0000 : 0xff0000ff));
        File.WriteAllBytes(In("flag.png"), Png.Write(picture, 64, 32, false));
        var s = Start("new Mira", "layer decal top Flag flag.png front 0 1.12 size 0.08");
        Assert.Equal("Flag", s.Scene.PaintOn("top")!.Layers[0].Name);
        var state = s.Rig.PaintOf("top")!; state.Map.Pose(); var pixels = s.Scene.PaintOn("top")!.Layers[0].Pixels(state.W, state.H)!;
        int At(float x, float y) { var f = state.Map.Flat(state.Map.Look(new(x, y, 5), -V.UnitZ)!.Value); return pixels[(int)f.Y * state.W + (int)f.X]; }
        // The viewer's left is the character's right.
        Assert.True(Near(At(-.02f, 1.12f), 0xff0000, 3) && At(-.02f, 1.12f) >>> 24 > 250); Assert.True(Near(At(.02f, 1.12f), 0x0000ff, 3) && At(.02f, 1.12f) >>> 24 > 250);
        Assert.Equal(0, At(-.05f, 1.12f) >>> 24); Assert.Equal(0, At(0, 1.15f) >>> 24); Assert.True(At(0, 1.13f) >>> 24 > 200);
    }

    [Fact]
    public void PicturesAndPaintFilesGoOutAndComeBack()
    {
        var s = Start("new Mira", "layer add skin_face Mark", "layer dab skin_face Mark #30A0E0 front 0.03 1.47 size 0.02", "layer export skin_face Mark mark.png", "layer export skin_face guide guide.png", "layer export skin_face all all.png", "layer save skin_face face.paint");
        var paint = s.Scene.PaintOn("skin_face")!; int[] mark = paint.Layers[0].Pixels(paint.W, paint.H)!;
        s.Run("layer import skin_face Copy mark.png");
        Assert.Equal(mark.Select(c => c >>> 24 == 0 ? 0 : c), s.Scene.PaintOn("skin_face")!.Layers[1].Pixels(paint.W, paint.H)!.Select(c => c >>> 24 == 0 ? 0 : c));
        Assert.Contains(Png.Read(File.ReadAllBytes(In("guide.png"))).pixels, c => c == -1);
        Assert.Equal(Part(Start("new Mira", "layer load skin_face face.paint"), "skin_face").Pixels!.Select(c => c & 0xffffff), Png.Read(File.ReadAllBytes(In("all.png"))).pixels.Select(c => c & 0xffffff));
        // Layers on a new flat layout do not fit another shape.
        s.Run("layer add collar Tips"); s.Run("layer save collar collar.paint");
        Assert.Contains("another shape", Refused(s, "layer load skin_body collar.paint"));
        File.WriteAllText(In("bad.paint"), "{\"Kind\":\"something\"}"); Assert.Contains("not an aRigStudio paint file", Refused(s, "layer load skin_face bad.paint"));
    }

    [Fact]
    public void DetailAndLayoutCanChangeUnderThePaint()
    {
        var s = Start("recipe celeste", "layer add hair Paint", "layer dab hair Paint #FF0000 back 0 1.5 size 0.08 hardness 1");
        int At() { var p = s.Scene.PaintOn("hair")!; var state = s.Rig.PaintOf("hair")!; state.Map.Pose(); var f = state.Map.Flat(state.Map.Look(new(0, 1.5f, -5), V.UnitZ)!.Value); return p.Layers[0].Pixels(p.W, p.H)![(int)f.Y * p.W + (int)f.X]; }
        Assert.Equal(unchecked((int)0xffff0000), At());
        s.Run("layer detail hair 512"); Assert.Equal(512, Math.Max(Part(s, "hair").W, Part(s, "hair").H)); Assert.True(At() >>> 24 > 240);
        s.Run("layer unwrap hair off"); Assert.Null(s.Scene.PaintOn("hair")!.Unwrap); Assert.True(At() >>> 24 > 200);
        s.Run("layer unwrap hair on"); Assert.True(At() >>> 24 > 200);
    }

    [Fact]
    public void AMistakeSaysWhatToDoAndChangesNothing()
    {
        var s = Start("new Mira", "layer add skin_face Blush");
        Assert.Contains("Surfaces:", Refused(s, "layer add nose Blush"));
        Assert.Contains("Blush", Refused(s, "layer hide skin_face Rouge"));
        Assert.Contains("cannot be seen", Refused(s, "layer dab skin_face Blush #FF0000 front 2 2"));
        foreach (string bad in new[] { "layer", "layer paint", "layer dab skin_face Blush front 0 1.47", "layer dab skin_face Blush #FF0000", "layer dab skin_face Blush #FF0000 front 0", "layer dab skin_face Blush #FF0000 front 0 1.47 size -1",
                     "layer dab skin_face Blush #FF0000 front 0 1.47 size NaN", "layer stroke skin_face Blush #FF0000 front 0 1.47", "layer dab skin_face Blush front 0 1.47 brush eraser", "layer opacity skin_face Blush 2", "layer blend skin_face Blush burn",
                     "layer merge skin_face Blush", "layer up skin_face Blush", "layer detail skin_face 5000", "layer detail skin_face 1000", "layer pattern skin_face Blush hearts #FF0000", "layer import skin_face Blush none.png", "layer decal skin_face Blush none.png front 0 1.47",
                     "layer lock skin_face Blush maybe", "layer export skin_face all face.jpg", "layer gradient skin_face Blush from clear to clear", "layer load skin_face", "layer list hair extra words" })
            Refused(s, bad);
        Assert.ThrowsAny<InvalidOperationException>(() => Start("new Empty", "layer add skin Blush"));
        for (int i = 1; i < SurfacePaint.MostLayers; i++) s.Run("layer add skin_face Blush");
        Assert.Contains("most", Refused(s, "layer add skin_face Blush"));
    }

    [Fact]
    public void DamagedProjectsAreRefusedInPlainWords()
    {
        string good = Start("new Mira", "layer add skin_face Blush", "layer dab skin_face Blush #FF0000 front 0 1.47", "layer add collar Tips").Scene.Pack();
        Scene.Read(good);
        void Bad(Action<JsonNode> change)
        {
            var g = JsonNode.Parse(good)!; change(g);
            Assert.Contains("ainted layers", Assert.Throws<InvalidDataException>(() => Scene.Read(g.ToJsonString())).Message);
        }
        static JsonNode Face(JsonNode g) => g["Painted"]![0]!; static JsonNode Blush(JsonNode g) => Face(g)["Layers"]![0]!;
        Bad(g => g["Format"] = Scene.StandardFormat); Bad(g => g["Painted"]!.AsArray().Add(null)); Bad(g => g["Painted"]!.AsArray().Add(Face(g).DeepClone()));
        Bad(g => Face(g)["Surface"] = ""); Bad(g => Face(g)["W"] = 100000); Bad(g => Face(g)["H"] = 0); Bad(g => Face(g)["Layers"] = new JsonArray()); Bad(g => Face(g)["Layers"] = null);
        Bad(g => Blush(g)["Opacity"] = 1.5); Bad(g => Blush(g)["Blend"] = "burn"); Bad(g => Blush(g)["Name"] = ""); Bad(g => Blush(g)["Id"] = null);
        Bad(g => Blush(g)["X"] = -1); Bad(g => Blush(g)["X"] = 5000); Bad(g => Blush(g)["Png"] = "hello"); Bad(g => Blush(g)["Png"] = Blush(g)["Png"]!.GetValue<string>()[..200]);
        Bad(g => Face(g)["W"] = 16); Bad(g => g["Painted"]![1]!["Unwrap"] = "AAAA"); Bad(g => g["Painted"]![1]!["Unwrap"] = "not base64!");
        Bad(g => { var all = g["Painted"]!.AsArray(); for (int i = 0; i < SurfacePaint.Most; i++) { var more = Face(g).DeepClone(); more["Surface"] = "s" + i; all.Add(more); } });
        // Paint for a surface this character does not have is kept and explained, not lost.
        var other = JsonNode.Parse(good)!; Face(other)["Surface"] = "wings"; var scene = Scene.Read(other.ToJsonString()); var rig = scene.BuildRig(null); rig.Update(scene);
        Assert.Contains("wings", rig.PaintProblems["wings"]); Assert.Contains("wings", scene.Pack());
    }

    [Theory]
    [InlineData(CameraMode.Orthographic), InlineData(CameraMode.Perspective)]
    public void TheLineOfSightMeetsWhatTheViewShows(CameraMode camera)
    {
        var s = Start("new Mira", "layer add skin_face Paint"); s.Scene.Render = new RenderSettings { Camera = camera, Fov = 40 };
        var view = new Painter { Spin = .4f, Tilt = .2f, Zoom = 4, Center = new(0, 1.5f, 0) }; view.Draw(s.Scene, s.Rig, 600, 500);
        var map = s.Rig.PaintOf("skin_face")!.Map; map.Pose(); int seen = 0;
        for (int y = 10; y < 490; y += 23)
            for (int x = 10; x < 590; x += 23)
            {
                if (view.Pick(x, y).id != "skin_face") continue;
                var (from, along) = PaintDesk.Ray(view.Spin, view.Tilt, view.Center, view.Unit, 600, 500, s.Scene.Render, x + .5f, y + .5f);
                if (map.Look(from, along) is not { } hit) continue;
                var back = view.Project(hit.Point); seen++;
                Assert.True(Vector2.Distance(new(back.X, back.Y), new(x + .5f, y + .5f)) < 1, $"{x},{y} came back as {back.X},{back.Y}");
                if (view.InFront(back, .004f)) continue;
                Assert.Fail($"The place found at {x},{y} is behind what the view shows");
            }
        Assert.True(seen > 20, "Only " + seen);
    }

    [Fact]
    public void AStrokeRunsEvenlyAndEndsAtThePointer()
    {
        var path = new PaintPath(.6f); var dabs = new List<Vector2>(path.Start(new(10, 10), 1).Select(d => d.At));
        for (int i = 1; i <= 20; i++) dabs.AddRange(path.Move(new(10 + i * 7, 10 + (i & 1) * 6), 1, 3).Select(d => d.At));
        dabs.AddRange(path.Finish(new(150, 10), 1, 3).Select(d => d.At));
        Assert.All(dabs.Zip(dabs.Skip(1)), p => Assert.InRange(Vector2.Distance(p.First, p.Second), 0, 5.5f));
        Assert.InRange(Vector2.Distance(dabs[^1], new(150, 10)), 0, 3.5f);
        // The shake of 6 pixels is calmed.
        var calm = dabs.Where(d => d.X is > 60 and < 120).ToArray();
        Assert.True(calm.Max(d => d.Y) - calm.Min(d => d.Y) < 4);
    }

    [Fact]
    public void APictureStaysTheSameForThoseWhoStillHoldIt()
    {
        var s = Start("new Mira", "layer add skin_face Paint", "layer dab skin_face Paint #FF0000 front 0 1.47");
        var paint = s.Scene.PaintOn("skin_face")!; var layer = paint.Layers[0]; var shown = Part(s, "skin_face").Pixels!; var held = layer.Pixels(paint.W, paint.H)!;
        var (a, b) = ((int[])shown.Clone(), (int[])held.Clone());
        var state = s.Rig.PaintOf("skin_face")!; var hit = state.Map.Look(new(.02f, 1.47f, 5), -V.UnitZ)!.Value;
        var stroke = new PaintStroke(s.Scene, s.Rig, paint, layer, new PaintBrush { Color = 0x00ff00, Size = .02f });
        stroke.Dab(hit); Assert.True(stroke.Changed); stroke.Cancel();
        s.Rig.Update(s.Scene); Assert.Equal(a, Part(s, "skin_face").Pixels); Assert.Same(held, layer.Pixels(paint.W, paint.H)); Assert.Equal(b, held);
        stroke = new(s.Scene, s.Rig, paint, layer, new PaintBrush { Color = 0x00ff00, Size = .02f }); stroke.Dab(hit); stroke.End();
        Assert.Equal(b, held); Assert.NotSame(held, layer.Pixels(paint.W, paint.H));
        // Working it out from nothing gives what the brush showed.
        var fresh = Scene.Read(s.Scene.Pack()); var rig = fresh.BuildRig(null); rig.Update(fresh);
        Assert.Equal(rig.Parts.Single(p => p.Name == "skin_face").Pixels, state.Part.Pixels);
    }
}
