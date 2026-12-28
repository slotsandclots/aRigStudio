using System.Runtime.InteropServices;

namespace Studio.Tests;

[Trait("Category", "Slow")]
public class OwnExpressionTests
{
    static Session Start(params string[] lines) { var s = new Session(); foreach (string l in lines) s.Run(l); return s; }
    static Session Celeste(params string[] lines) => Start(["recipe celeste", .. lines]);
    static Session Man()
    {
        var recipe = CharacterRecipe.Load(CharacterRecipe.FindPath("base-male-average"));
        recipe.Face = recipe.Face with { MaleHead = true };
        var s = new Session(); var rig = CharacterBuilder.Build(recipe);
        s.LoadRig(new Scene { Model = "Empty", Recipe = "man", Design = recipe }, rig);
        return s;
    }
    static Surface Skin(Rig rig) => rig.Parts.First(p => p.Name is "face_skin" or "skin_face");
    static V[] Moves(Rig rig, string part, string shape) => rig.Parts.First(p => p.Name == part).Morphs[Array.IndexOf(rig.Expressions, shape)];
    static void AssertClose(V[] a, V[] b, float within = 1e-5f)
    {
        Assert.Equal(a.Length, b.Length);
        for (int i = 0; i < a.Length; i++) Assert.True(V.Distance(a[i], b[i]) < within, $"Point {i}: {a[i]} and {b[i]}");
    }
    static void AssertWhole(Rig rig)
    {
        foreach (var p in rig.Parts.Where(p => p.Morphs.Length > 0))
        {
            Assert.Equal(rig.Expressions.Length, p.Morphs.Length);
            Assert.All(p.Morphs, m => Assert.Equal(p.Vertices.Length, m.Length));
        }
    }
    static string Stops(Session s, string line)
    {
        string before = s.Scene.Pack();
        var e = Assert.ThrowsAny<Exception>(() => s.Run(line));
        Assert.True(e is InvalidOperationException or InvalidDataException, line + ": " + e);
        Assert.Equal(before, s.Scene.Pack());
        return e.Message;
    }
    static V[] Accessor(byte[] glb, JsonNode g, int index)
    {
        int start = 28 + BitConverter.ToInt32(glb, 12);
        var a = g["accessors"]![index]!; int n = (int)a["count"]!;
        V[] Read(JsonNode holder, int count) => MemoryMarshal.Cast<byte, V>(glb.AsSpan(start + (int)(g["bufferViews"]![(int)holder["bufferView"]!]!["byteOffset"] ?? 0) + (int)(holder["byteOffset"] ?? 0), count * 12)).ToArray();
        var all = a["bufferView"] == null ? new V[n] : Read(a, n);
        if (a["sparse"] is { } sparse)
        {
            int count = (int)sparse["count"]!; var values = Read(sparse["values"]!, count); var where = sparse["indices"]!;
            int at = start + (int)(g["bufferViews"]![(int)where["bufferView"]!]!["byteOffset"] ?? 0) + (int)(where["byteOffset"] ?? 0);
            for (int i = 0; i < count; i++) all[(int)where["componentType"]! == 5123 ? BitConverter.ToUInt16(glb, at + 2 * i) : BitConverter.ToInt32(glb, at + 4 * i)] = values[i];
        }
        return all;
    }

    [Theory]
    [InlineData("new Mira")]
    [InlineData("recipe celeste")]
    public void MixesAddUpAndTheHalvesMakeTheWhole(string start)
    {
        var s = Start(start, "expression new Whole from MTH_Fun", "expression new Lefty", "expression mix Lefty MTH_Fun 1 left",
            "expression new Righty", "expression mix Righty MTH_Fun 1 right", "expression new Blend", "expression mix Blend MTH_Fun 0.5", "expression mix Blend BRW_Angry -0.25");
        AssertWhole(s.Rig);
        foreach (var part in s.Rig.Parts.Where(p => p.Morphs.Length > 0))
        {
            V[] M(string n) => Moves(s.Rig, part.Name, n);
            AssertClose(M("MTH_Fun"), M("Whole"));
            AssertClose(M("MTH_Fun"), M("Lefty").Zip(M("Righty"), (a, b) => a + b).ToArray());
            AssertClose(M("Blend"), M("MTH_Fun").Zip(M("BRW_Angry"), (a, b) => a * .5f - b * .25f).ToArray());
        }
        // Left is the character's own left, which is +X, and the far right stays still.
        var skin = Skin(s.Rig); var left = Moves(s.Rig, skin.Name, "Lefty");
        Assert.Contains(Enumerable.Range(0, left.Length), i => skin.Vertices[i].X > .01f && left[i].Length() > .001f);
        Assert.All(Enumerable.Range(0, left.Length).Where(i => skin.Vertices[i].X < -.01f), i => Assert.Equal(V.Zero, left[i]));
        // The value for it moves the drawn face, as for any built-in shape.
        var before = skin.World.ToArray();
        s.Run("face Lefty 1");
        Assert.Contains(skin.World.Zip(before), p => V.Distance(p.First, p.Second) > .001f);
    }

    [Theory]
    [InlineData("vesper")]
    [InlineData("base-male-slim")]
    public void ACharacterWithoutOwnExpressionsIsUnchanged(string name)
    {
        var s = Start("recipe " + name);
        string project = s.Scene.Pack(); byte[] file = Export.Glb(s.Scene, s.Rig, groupMaterials: true), avatar = Export.Vrm(s.Scene, s.Rig, new("x", "y"));
        Assert.DoesNotContain("OwnExpressions", project); Assert.DoesNotContain("ShapeFixes", project); Assert.True(s.Scene.Format < Scene.CreatorFormat);
        foreach (string line in new[] { "expression new Smirk from MTH_Fun", "expression push Smirk leftMouthCorner 0 0.004 0 0.02", "expression push MTH_A chin 0 -0.004 0 0.03" }) s.Run(line);
        Assert.Equal(Scene.CreatorFormat, Scene.Read(s.Scene.Pack()).Format);
        Assert.NotEqual(file, Export.Glb(s.Scene, s.Rig, groupMaterials: true));
        s.Run("expression delete Smirk"); s.Run("expression reset MTH_A");
        Assert.Equal(project, s.Scene.Pack());
        Assert.Equal(file, Export.Glb(s.Scene, s.Rig, groupMaterials: true));
        Assert.Equal(avatar, Export.Vrm(s.Scene, s.Rig, new("x", "y")));
    }

    [Fact]
    public void MiraIsUnchangedWithoutOwnExpressions()
    {
        var s = Start("new Mira"); var file = Export.Glb(s.Scene, s.Rig);
        s.Run("expression new Smirk from MTH_Fun"); s.Run("undo");
        Assert.Equal(56, s.Rig.Expressions.Length);
        Assert.Equal(file, Export.Glb(s.Scene, s.Rig));
    }

    [Fact]
    public void EveryInstructionIsOneUndoStep()
    {
        var s = Celeste("expression new Smirk from MTH_Fun");
        foreach (string line in new[] { "expression mix Smirk EYE_Joy 0.4 left", "expression push Smirk leftMouthCorner 0.002 0.005 0 0.02 mirror", "expression smooth Smirk leftMouthCorner 0.03 80%",
            "expression inflate Smirk leftCheek 0.04", "expression erase Smirk leftCheek 0.03", "expression copy Smirk Grin", "expression mirror Smirk Other", "expression rename Smirk Sly", "expression vrm Sly happy",
            "expression push MTH_A chin 0 -0.004 0 0.03", "expression reset Sly", "expression reset MTH_A", "expression delete Sly" })
        {
            string before = s.Scene.Pack(); s.Run(line); string after = s.Scene.Pack();
            Assert.NotEqual(before, after);
            var moved = Skin(s.Rig).Morphs.Select(m => m.ToArray()).ToArray();
            s.Run("undo"); Assert.Equal(before, s.Scene.Pack()); AssertWhole(s.Rig);
            s.Run(line); Assert.Equal(after, s.Scene.Pack());
            for (int m = 0; m < moved.Length; m++) AssertClose(moved[m], Skin(s.Rig).Morphs[m]);
        }
    }

    [Fact]
    public void KeysInEveryClipFollowARenameAndLeaveWithTheExpression()
    {
        var s = Celeste("expression new Smirk from MTH_Fun", "face Smirk 1", "key 0", "clip new Second", "face Smirk 0.5", "key 10");
        int Uses(string name) => s.Scene.AllPoses().Count(p => p.ContainsKey("f/" + name));
        int uses = Uses("Smirk"); Assert.True(uses >= 4);
        s.Run("expression rename Smirk Sly");
        Assert.Equal((0, uses), (Uses("Smirk"), Uses("Sly")));
        Scene.Read(s.Scene.Pack());
        s.Run("undo"); Assert.Equal(uses, Uses("Smirk"));
        s.Run("expression delete Smirk"); Assert.Equal(0, Uses("Smirk"));
        s.Run("undo"); Assert.Equal(uses, Uses("Smirk"));
        // Easing between keys works on it as on any shape.
        s.Run("clip use Take 01"); s.Run("face Smirk 0"); s.Run("key 20"); s.Run("frame 0"); s.Run("face Smirk 1"); s.Run("frame 10");
        Assert.InRange(s.Scene.Get("f/Smirk"), .4f, .6f);
    }

    [Fact]
    public void FaceSlidersKeepBuiltInShapesPristineAndRemakeTheExpressions()
    {
        var with = Celeste("expression new Smirk", "expression mix Smirk MTH_Fun 1 left", "expression push MTH_A chin 0 -0.004 0 0.03", "expression push Smirk leftCheek 0 0.003 0.002 0.03",
            "sculpt-face jawWidth 0.6 mouthWidth 0.5", "sculpt-face jawWidth -0.4 mouthWidth 0.5");
        var plain = Celeste("sculpt-face jawWidth 0.6 mouthWidth 0.5", "sculpt-face jawWidth -0.4 mouthWidth 0.5");
        AssertWhole(with.Rig);
        foreach (string shape in plain.Rig.Expressions.Where(e => e != "MTH_A")) AssertClose(Moves(plain.Rig, "face_skin", shape), Moves(with.Rig, "face_skin", shape), 1e-7f);
        // The expression is the same as one made after the sliders.
        var later = Celeste("sculpt-face jawWidth -0.4 mouthWidth 0.5", "expression new Smirk", "expression mix Smirk MTH_Fun 1 left");
        var skin = Skin(with.Rig); var a = Moves(with.Rig, "face_skin", "Smirk"); var b = Moves(later.Rig, "face_skin", "Smirk");
        foreach (int i in skin.Indices.Distinct().Where(i => skin.Vertices[i].X < .02f && skin.Vertices[i].Y < with.Rig.Rest["head"].Y + .005f)) Assert.True(V.Distance(a[i], b[i]) < .002f);
        with.Run("expression delete Smirk"); with.Run("expression reset MTH_A");
        for (int m = 0; m < 56; m++) AssertClose(skin.Morphs[m], Skin(plain.Rig).Morphs[m], 1e-7f);
        // A saved project rebuilds to the same face.
        with.Run("undo 2"); var again = Scene.Read(with.Scene.Pack()); var rig = again.BuildRig(); rig.Update(again);
        AssertClose(Moves(with.Rig, "face_skin", "Smirk"), Moves(rig, "face_skin", "Smirk"), 2e-5f);
        Assert.Empty(rig.ExpressionNotes);
    }

    [Theory]
    [InlineData("celeste")]
    [InlineData("Mira")]
    [InlineData("man")]
    [InlineData("base-male-average")]
    public void SculptingKeepsTheSeamsClosedAndLeavesTheNeckAndTeeth(string who)
    {
        var s = who == "man" ? Man() : Start(who == "Mira" ? "new Mira" : "recipe " + who);
        s.Run("expression new Odd");
        foreach (string line in new[] { "push Odd leftMouthCorner 0.004 0.006 0.002 0.025", "push Odd upperLip 0 0.005 0.002 0.015", "push Odd leftUpperLid 0 -0.008 0 0.025 mirror", "smooth Odd mouth 0.03 100%", "inflate Odd leftCheek 0.05 100% mirror", "push Odd chin 0 -0.006 0 0.08", "erase Odd upperLip 0.01 50%" })
            s.Run("expression " + line);
        var parts = s.Rig.Parts.Where(p => p.Morphs.Length > 0).ToArray(); int m = Array.IndexOf(s.Rig.Expressions, "Odd");
        // Every pair of points that every built-in shape keeps together stays together.
        var spots = new Dictionary<V, List<(Surface P, int I)>>();
        foreach (var p in parts) foreach (int i in p.Indices.Distinct()) { if (!spots.TryGetValue(p.Vertices[i], out var list)) spots[p.Vertices[i]] = list = []; list.Add((p, i)); }
        int seams = 0;
        foreach (var list in spots.Values.Where(l => l.Count > 1))
            foreach (var (p, i) in list.Skip(1))
            {
                var (q, j) = list[0];
                if (Enumerable.Range(0, m).Any(k => p.Morphs[k][i] != q.Morphs[k][j])) continue;
                Assert.Equal(q.Morphs[m][j], p.Morphs[m][i]); seams++;
            }
        Assert.True(seams > 30, "Only " + seams + " shared points");
        var skin = Skin(s.Rig); var moves = skin.Morphs[m];
        Assert.Contains(moves, v => v.Length() > .003f);
        float tall = skin.Vertices.Max(v => v.Y) - skin.Vertices.Min(v => v.Y);
        Assert.All(skin.Indices.Distinct().Where(i => skin.Vertices[i].Z < -.01f && skin.Vertices[i].Y > s.Rig.Rest["head"].Y + .03f), i => Assert.True(moves[i].Length() < 1e-4f));
        // Where the head meets the body nothing moves.
        var body = s.Rig.Parts.Where(p => p.Morphs.Length == 0 && p.Name.Contains("skin")).SelectMany(p => p.Indices.Distinct().Select(i => p.Vertices[i])).ToHashSet();
        foreach (int i in skin.Indices.Distinct().Where(i => body.Contains(skin.Vertices[i]))) Assert.Equal(V.Zero, moves[i]);
        var mouth = s.Rig.Parts.First(p => p.Name == "face_mouth");
        if (who != "man") Assert.All(mouth.Indices.Distinct().Where(i => FaceFinish.IsTongue(mouth, i)), i => Assert.Equal(V.Zero, mouth.Morphs[m][i]));
        // A finer skin has points part way along the lining's straight edges, which must stay on them, for half shapes too.
        s.Run("expression mix Odd MTH_A 1 left"); var net = s.Rig.Face3D;
        V Of(int c) { var (p, i) = net.Members[c][0]; return net.Parts[p].Morphs[m][i]; }
        Assert.Equal(who == "base-male-average", net.Rails.Count > 20);
        Assert.All(net.Rails, r => Assert.True(V.Distance(Of(r.At), V.Lerp(Of(r.A), Of(r.B), r.T)) < 4e-6f));
    }

    [Fact]
    public void PullingOneLipLeavesTheOther()
    {
        var s = Celeste("expression new Apart", "expression push Apart upperLip 0 0.006 0 0.012", "expression new Pout", "expression push Pout upperLip 0 0 0.006 0.02 together");
        var skin = Skin(s.Rig); int open = Array.IndexOf(s.Rig.Expressions, "MTH_A");
        // The lower lip is what opening the mouth carries down, near the middle.
        var lower = skin.Indices.Distinct().Where(i => MathF.Abs(skin.Vertices[i].X) < .005f && skin.Morphs[open][i].Y < -.004f).OrderByDescending(i => skin.Vertices[i].Y).Take(3).ToArray();
        Assert.All(lower, i => Assert.True(Moves(s.Rig, "face_skin", "Apart")[i].Length() < .001f));
        Assert.All(lower, i => Assert.True(Moves(s.Rig, "face_skin", "Pout")[i].Z > .003f));
    }

    [Fact]
    public void ADragOnATurnedHeadMovesTheFaceWithTheHand()
    {
        var s = Celeste("expression new Pull from MTH_Fun", "turn head 12 48 -9", "turn neck 0 20 5", "set headSize 1.2");
        var rig = s.Rig; var e = s.Scene.OwnExpressions![0];
        var brush = new FaceBrush(rig, e, false); V at = brush.Spots(rig)["leftCheek"], by = new(.003f, .004f, -.002f);
        s.Run("face Pull 1"); var skin = Skin(rig); var before = skin.World.ToArray();
        int near = skin.Indices.Distinct().MinBy(i => V.Distance(before[i], at));
        Assert.True(V.Distance(before[near], at) < 1e-4f, "The spot is on the face as drawn");
        brush.Grab(at, new(.02f)); brush.Drag(by * 3); brush.Drag(by); rig.Update(s.Scene);
        Assert.True(V.Distance(skin.World[near] - before[near], by) < 1e-5f);
        Assert.All(skin.Indices.Distinct().Where(i => V.Distance(before[i], at) > .021f), i => Assert.True(V.Distance(skin.World[i], before[i]) < 2e-6f));
        // Going back to where the drag began leaves nothing behind.
        brush.Drag(V.Zero); Assert.Null(e.Sculpt);
    }

    [Fact]
    public void MirroredStrokesAndCopiesMatch()
    {
        var s = Celeste("expression new Even", "expression push Even leftMouthCorner 0.003 0.005 0 0.02 mirror", "expression new One", "expression mix One MTH_Fun 0.7 left", "expression mix One EYE_Close_L 0.5",
            "expression push One leftCheek 0.002 0.004 0.001 0.03", "expression mirror One Two", "expression mirror Two Three");
        var skin = Skin(s.Rig); float mid = s.Rig.Rest["head"].X;
        var ids = skin.Indices.Distinct().ToArray();
        void Mirrored(string a, string b)
        {
            var x = Moves(s.Rig, "face_skin", a); var y = Moves(s.Rig, "face_skin", b); int off = 0;
            foreach (int i in ids)
            {
                V over = skin.Vertices[i] with { X = 2 * mid - skin.Vertices[i].X };
                if (!ids.Where(j => V.Distance(skin.Vertices[j], over) < .002f).Any(j => V.Distance(y[j] with { X = -y[j].X }, x[i]) < .0012f)) off++;
            }
            Assert.True(off < ids.Length / 25, $"{a}/{b}: {off} of {ids.Length} points differ");
        }
        Mirrored("Even", "Even"); Mirrored("One", "Two");
        Assert.Contains(new ShapePart("EYE_Close_R", .5f), s.Scene.NeedExpression("Two").Mix);
        Assert.Contains(new ShapePart("MTH_Fun", .7f, "right"), s.Scene.NeedExpression("Two").Mix);
        Assert.Equal(s.Scene.NeedExpression("One").Mix, s.Scene.NeedExpression("Three").Mix);
    }

    [Fact]
    public void ErasingBringsBackTheMixAndSmoothingEvensOut()
    {
        var s = Celeste("expression new Bump from MTH_Fun", "expression push Bump leftCheek 0 0.004 0.006 0.012");
        var skin = Skin(s.Rig);
        float Peak() => Moves(s.Rig, "face_skin", "Bump").Max(v => v.Z);
        float Added() => Moves(s.Rig, "face_skin", "Bump").Zip(Moves(s.Rig, "face_skin", "MTH_Fun"), V.Distance).Max();
        float peak = Peak();
        for (int i = 0; i < 3; i++) s.Run("expression smooth Bump leftCheek 0.03 100%");
        Assert.InRange(Peak(), peak * .1f, peak * .7f);
        Assert.True(Added() > .0005f);
        for (int i = 0; i < 6; i++) s.Run("expression erase Bump leftCheek 0.12 100%");
        Assert.True(Added() < .0001f, $"{Added()} left");
    }

    [Fact]
    public void BrowsAloneSlideOverTheForehead()
    {
        var s = Celeste("expression new Up", "expression push Up leftBrow 0 0.008 0 0.06 only brows");
        var brow = s.Rig.Parts.First(p => p.Name == "face_brow"); var skin = Skin(s.Rig);
        Assert.All(Moves(s.Rig, "face_skin", "Up"), v => Assert.Equal(V.Zero, v));
        var moves = Moves(s.Rig, "face_brow", "Up");
        Assert.Contains(moves, v => v.Y > .006f);
        // It keeps lying on the forehead instead of sinking in or floating off.
        float Gap(V v) => skin.Indices.Chunk(3).Min(f => V.Distance(v, Enumerable.Range(0, 36).Select(k => (A: k % 6 / 5f, B: k / 6 / 5f)).Where(w => w.A + w.B <= 1).Select(w => skin.Vertices[f[0]] * (1 - w.A - w.B) + skin.Vertices[f[1]] * w.A + skin.Vertices[f[2]] * w.B).MinBy(q => V.DistanceSquared(q, v))));
        foreach (int i in brow.Indices.Distinct().Where(i => moves[i].Y > .004f)) Assert.InRange(Gap(brow.Vertices[i] + moves[i]) - Gap(brow.Vertices[i]), -.0015f, .0015f);
        // Pushing the skin takes the brow along.
        s.Run("expression new Lift"); s.Run("expression push Lift leftBrow 0 0.006 0 0.03");
        Assert.Contains(Moves(s.Rig, "face_brow", "Lift"), v => v.Y > .004f);
    }

    [Fact]
    public void ACorrectionReachesSpeechAndExpressionsThatUseTheShape()
    {
        var s = Celeste("expression new Talk from MTH_A"); var old = Moves(s.Rig, "face_skin", "MTH_A").ToArray();
        s.Run("expression push MTH_A chin 0 -0.005 0 0.03");
        var now = Moves(s.Rig, "face_skin", "MTH_A");
        Assert.Contains(now.Zip(old), p => p.First.Y < p.Second.Y - .004f);
        AssertClose(now, Moves(s.Rig, "face_skin", "Talk"));
        // The mouth parts of face tracking are built from the corrected shape too.
        var (names, shapes) = FaceTracking.Build(s.Rig);
        AssertClose(now, shapes[Skin(s.Rig)][Array.IndexOf(names, "JawOpen")]);
        s.Run("expression reset MTH_A"); Assert.Equal(old, Moves(s.Rig, "face_skin", "MTH_A"));
    }

    [Fact]
    public void ANewExpressionCanStartFromTheFaceAsItIs()
    {
        var s = Celeste("expression new Base", "expression mix Base BRW_Joy 0.5", "expression push Base leftCheek 0 0.004 0 0.02", "face MTH_Fun 0.6", "face Base 0.5");
        var shown = Skin(s.Rig).World.ToArray();
        s.Run("expression new Now from current"); s.Run("face clear"); s.Run("face Now 1");
        AssertClose(shown, Skin(s.Rig).World, 2e-5f);
    }

    [Theory]
    [InlineData(false, "")]
    [InlineData(true, "")]
    [InlineData(true, "unreal")]
    public void RecipeExportsCarryTheExpressionAndItsKeys(bool grouped, string engine)
    {
        var s = Celeste("expression new Smirk", "expression mix Smirk MTH_Fun 1 left", "expression push Smirk leftMouthCorner 0 0.005 0 0.02", "key 0", "key 24", "face Smirk 1", "frame 0");
        var glb = Export.Glb(s.Scene, s.Rig, engine == "" ? null : ExportProfiles.Find(engine), grouped); var g = Mesh.GltfJson(glb);
        CheckTargets(s, glb, g, "Smirk");
    }
    [Theory]
    [InlineData("")]
    [InlineData("unity")]
    public void TheBuiltInMiraExportsThemToo(string engine)
    {
        var s = Start("new Mira", "expression new Smirk", "expression mix Smirk MTH_Fun 1 left", "expression push Smirk leftMouthCorner 0 0.005 0 0.02", "expression push MTH_A chin 0 -0.004 0 0.03", "key 0", "key 24", "face Smirk 1", "frame 0");
        var glb = Export.Glb(s.Scene, s.Rig, engine == "" ? null : ExportProfiles.Find(engine)); var g = Mesh.GltfJson(glb);
        CheckTargets(s, glb, g, "Smirk"); CheckTargets(s, glb, g, "MTH_A", animated: false);
    }
    static void CheckTargets(Session s, byte[] glb, JsonNode g, string name, bool animated = true)
    {
        var mesh = g["meshes"]!.AsArray().Single(m => m!["extras"]?["targetNames"] != null)!;
        var names = mesh["extras"]!["targetNames"]!.AsArray().Select(n => n!.ToString()).ToList();
        Assert.Equal(57, names.Count); Assert.Equal(57, mesh["weights"]!.AsArray().Count);
        int k = names.IndexOf(name);
        Assert.All(mesh["primitives"]!.AsArray(), p => Assert.Equal(57, p!["targets"]!.AsArray().Count));
        // The file holds the same moves as the editor shows.
        var wanted = s.Rig.Parts.Where(p => p.Morphs.Length > 0).SelectMany(p => p.Indices.Distinct().Select(i => p.Morphs[k][i])).Where(v => v.Length() > .002f).ToArray();
        var stored = mesh["primitives"]!.AsArray().SelectMany(p => Accessor(glb, g, (int)p!["targets"]![k]!["POSITION"]!)).ToArray();
        Assert.NotEmpty(wanted);
        Assert.All(wanted, v => Assert.Contains(stored, o => V.Distance(o, v) < 2e-5f));
        foreach (var p in mesh["primitives"]!.AsArray())
            Assert.Equal((int)g["accessors"]![(int)p!["attributes"]!["POSITION"]!]!["count"]!, (int)g["accessors"]![(int)p["targets"]![k]!["POSITION"]!]!["count"]!);
        if (!animated) return;
        var channel = g["animations"]![0]!["channels"]!.AsArray().Single(c => c!["target"]!["path"]!.ToString() == "weights")!;
        var output = g["accessors"]![(int)g["animations"]![0]!["samplers"]![(int)channel["sampler"]!]!["output"]!]!;
        int start = 28 + BitConverter.ToInt32(glb, 12) + (int)g["bufferViews"]![(int)output["bufferView"]!]!["byteOffset"]!;
        float At(int frame) => BitConverter.ToSingle(glb, start + 4 * (57 * frame + k));
        Assert.Equal(0, At(0)); Assert.Equal(.5f, At(12), 3); Assert.Equal(1, At(24));
    }

    [Fact]
    public void AvatarsCarryThemAsTheirOwnClipsAndInAChosenSlot()
    {
        var plain = Celeste(); var s = Celeste("expression new Smirk from MTH_Fun", "expression new Wink from EYE_Close_L", "expression vrm Smirk happy");
        JsonArray Clips(Session x) { var f = Export.Vrm(x.Scene, x.Rig, new("a", "b")); return Mesh.GltfJson(f)["extensions"]!["VRM"]!["blendShapeMaster"]!["blendShapeGroups"]!.AsArray(); }
        var was = Clips(plain); var now = Clips(s); Assert.Equal(was.Count + 2, now.Count);
        JsonNode Clip(JsonArray all, string name) => all.Single(c => c!["name"]!.ToString() == name)!;
        var names = Mesh.GltfJson(Export.Vrm(s.Scene, s.Rig, new("a", "b")))["meshes"]!.AsArray().Single(m => m!["extras"]?["targetNames"] != null)!["extras"]!["targetNames"]!.AsArray().Select(n => n!.ToString()).ToList();
        foreach (var (clip, shape) in new[] { ("Smirk", "Smirk"), ("Wink", "Wink"), ("Joy", "Smirk") })
        {
            var bind = Assert.Single(Clip(now, clip)["binds"]!.AsArray())!;
            Assert.Equal(shape, names[(int)bind["index"]!]); Assert.Equal(100, (int)bind["weight"]!);
        }
        Assert.Equal("unknown", Clip(now, "Smirk")["presetName"]!.ToString()); Assert.Equal("joy", Clip(now, "Joy")["presetName"]!.ToString());
        foreach (var c in was.Where(c => c!["name"]!.ToString() != "Joy"))
        {
            // Same preset, name and shapes as before; only the numbering of shapes may have moved on.
            var n = Clip(now, c!["name"]!.ToString());
            Assert.Equal(c["presetName"]!.ToString(), n["presetName"]!.ToString()); Assert.Equal(c["binds"]!.AsArray().Count, n["binds"]!.AsArray().Count);
        }
        s.Run("expression vrm Wink happy"); Assert.Null(s.Scene.NeedExpression("Smirk").VrmSlot);
        s.Run("expression vrm Wink none"); Assert.Equal(was.Count + 2, Clips(s).Count); Assert.True(Clip(Clips(s), "Joy")["binds"]!.AsArray().Count > 1);
    }

    [Fact]
    public void TheNewMaleHeadCanSmileByHand()
    {
        var s = Man();
        Assert.True(s.Rig.HasShape("MTH_Fun"));
        s.Run("expression new Smile"); s.Run("expression push Smile leftMouthCorner 0.004 0.005 -0.002 0.016 mirror"); s.Run("expression push Smile leftUpperLid 0 -0.005 0 0.03 mirror");
        // The drawn mouth and lashes lie on the skin and go with it, keeping their small gap.
        Assert.Contains(Moves(s.Rig, "face_mouth", "Smile"), v => v.Y > .003f);
        Assert.Contains(Moves(s.Rig, "face_eyeline", "Smile"), v => v.Y < -.003f);
        Assert.All(Moves(s.Rig, "face_eye_iris", "Smile"), v => Assert.Equal(V.Zero, v));
        var again = Scene.Read(s.Scene.Pack()); var rig = again.BuildRig(); rig.Update(again);
        Assert.Empty(rig.ExpressionNotes); AssertClose(Moves(s.Rig, "face_skin", "Smile"), Moves(rig, "face_skin", "Smile"));
        s.Run("face Smile 1"); Assert.Equal(57, Mesh.GltfJson(Export.Glb(s.Scene, s.Rig))["meshes"]!.AsArray().Single(m => m!["extras"]?["targetNames"] != null)!["weights"]!.AsArray().Count);
    }

    [Fact]
    public void ASetMovesToAnotherCharacter()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var a = Celeste(); a.Folder = folder;
            foreach (string line in new[] { "expression new Smirk", "expression mix Smirk MTH_Fun 1 left", "expression push Smirk leftMouthCorner 0 0.005 0 0.02", "expression vrm Smirk happy", "expression push MTH_A chin 0 -0.004 0 0.03", "expression save my set.expressions" }) a.Run(line);
            // The recipe women share one face mesh, so the sculpting comes too.
            var b = Start("recipe nyx", "expression new smirk"); b.Folder = folder; b.Run("face smirk 1"); b.Run("expression load my set.expressions");
            var e = Assert.Single(b.Scene.OwnExpressions!); Assert.Equal("Smirk", e.Name); Assert.NotNull(e.Sculpt); Assert.Single(b.Scene.ShapeFixes!); Assert.Equal("Joy", e.VrmSlot);
            Assert.Equal(1, b.Scene.Get("f/Smirk")); AssertWhole(b.Rig); Assert.Empty(b.Rig.ExpressionNotes);
            b.Run("undo"); Assert.Null(b.Scene.ShapeFixes);
            // Mira's is another mesh: the mix transfers and the log says what did not.
            var c = Start("new Mira"); c.Folder = folder; c.Run("expression load my set.expressions");
            e = Assert.Single(c.Scene.OwnExpressions!); Assert.Null(e.Sculpt); Assert.Single(e.Mix); Assert.Null(c.Scene.ShapeFixes);
            Assert.Contains(c.Log, l => l.Contains("different face mesh") && l.Contains("Smirk"));
            var bald = Start("new Wren"); bald.Folder = folder; Assert.Contains("no shapes that can move", Stops(bald, "expression load my set.expressions"));
            File.WriteAllText(Path.Combine(folder, "bad.expressions"), "{}"); File.WriteAllText(Path.Combine(folder, "worse.expressions"), "hello");
            Stops(c, "expression load worse.expressions");
            File.WriteAllText(Path.Combine(folder, "bad.expressions"), File.ReadAllText(Path.Combine(folder, "my set.expressions")).Replace("\"Weight\":1", "\"Weight\":7"));
            Stops(c, "expression load bad.expressions");
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void SculptingFromAnotherMeshIsReportedAndNotUsed()
    {
        var s = Celeste("expression new Smirk from MTH_Fun", "expression push Smirk leftMouthCorner 0 0.005 0 0.02");
        s.Scene.OwnExpressions![0].Sculpt!["face_skin"].Mesh++;
        s.Rig.Update(s.Scene);
        AssertClose(Moves(s.Rig, "face_skin", "MTH_Fun"), Moves(s.Rig, "face_skin", "Smirk"));
        Assert.Contains("different face mesh", Assert.Single(s.Rig.ExpressionNotes));
        Scene.Read(s.Scene.Pack());
        Assert.Contains("different face mesh", Stops(s, "expression push Smirk chin 0 0.005 0 0.02"));
        s.Run("expression reset Smirk"); Assert.Empty(s.Rig.ExpressionNotes);
    }

    [Fact]
    public void AProjectWithBrokenExpressionsIsRefused()
    {
        var s = Celeste("expression new Smirk from MTH_Fun", "expression push Smirk leftMouthCorner 0 0.005 0 0.02");
        string good = s.Scene.Pack(); Scene.Read(good);
        void Refused(Action<JsonNode> spoil) { var j = JsonNode.Parse(good)!; spoil(j["OwnExpressions"]![0]!); Assert.Throws<InvalidDataException>(() => Scene.Read(j.ToJsonString())); }
        Refused(e => e["Name"] = "EYE_Close"); Refused(e => e["Name"] = ""); Refused(e => e["Name"] = "a/b"); Refused(e => e["Mix"] = null);
        Refused(e => e["Mix"]![0]!["Weight"] = 3); Refused(e => e["Mix"]![0]!["Side"] = "up"); Refused(e => e["VrmSlot"] = "Nope");
        Refused(e => e["Sculpt"]!["face_skin"]!["Points"]![0] = -1); Refused(e => e["Sculpt"]!["face_skin"]!["Count"] = 3); Refused(e => e["Sculpt"]!["face_skin"]!["Moves"]![0] = 40);
        Refused(e => e["Sculpt"]!["face_skin"]!["Moves"]!.AsArray().RemoveAt(0)); Refused(e => e["Sculpt"]!["face_skin"] = null);
        var twice = JsonNode.Parse(good)!; twice["OwnExpressions"]!.AsArray().Add(twice["OwnExpressions"]![0]!.DeepClone());
        Assert.Throws<InvalidDataException>(() => Scene.Read(twice.ToJsonString()));
    }

    [Fact]
    public void MistakesAreExplainedAndChangeNothing()
    {
        var s = Celeste("expression new Smirk");
        Assert.Contains("already", Stops(s, "expression new smirk"));
        Assert.Contains("built-in", Stops(s, "expression new Joy")); Assert.Contains("built-in", Stops(s, "expression new JawOpen")); Stops(s, "expression new MTH_Mine"); Stops(s, "expression new 9lives");
        Assert.Contains("expression shapes", Stops(s, "expression mix Smirk MTH_Nope 1")); Stops(s, "expression mix Smirk MTH_A 2"); Stops(s, "expression mix Smirk MTH_A 1 up"); Stops(s, "expression mix Smirk MTH_A lots");
        Assert.Contains("Parts:", Stops(s, "expression push Smirk leftToe 0 0 0 0.02")); Assert.Contains("cm from the face", Stops(s, "expression push Smirk 0 0 0 0 0.01 0 0.02"));
        Stops(s, "expression push Smirk chin 0 0.5 0 0.02"); Stops(s, "expression push Smirk chin 0 0.01 0 9"); Stops(s, "expression push Smirk chin 0 0.01 0 0.02 sideways"); Stops(s, "expression push Smirk chin");
        Stops(s, "expression push Smirk chin 0 0.01 0 0.02 only 1"); Stops(s, "expression delete Nope"); Stops(s, "expression vrm Smirk hungry"); Stops(s, "expression dance"); Stops(s, "expression");
        Stops(Start("new Nova"), "expression new Smirk"); Stops(Start("new Empty"), "expression new Smirk");
        // The three moods of the acting instruction still work.
        s.Run("expression concern 80%"); Assert.True(s.Scene.Keys.Count > 1);
    }

    [Fact]
    public void APreviewIsOnlySeen()
    {
        var s = Celeste("expression new Smirk from MTH_Fun", "face MTH_A 0.5"); var scene = s.Scene; string before = scene.Pack(); var real = Skin(s.Rig).World.ToArray(); var file = Export.Glb(scene, s.Rig);
        s.Rig.ExpressionPreview = x => ReferenceEquals(x, scene) ? ("Smirk", 1, true) : null; s.Rig.Update(scene);
        Assert.Contains(Skin(s.Rig).World.Zip(real), p => V.Distance(p.First, p.Second) > .001f);
        Assert.Equal(before, scene.Pack()); Assert.Equal(file, Export.Glb(scene, s.Rig));
        Assert.NotEmpty(Sheet.Picture(scene, s.Rig, "face", 120, 160));
        s.Rig.ExpressionPreview = null; s.Rig.Update(scene); Assert.Equal(real, Skin(s.Rig).World);
    }

    [Fact]
    public void PickingLooksThroughTheHair()
    {
        var s = Celeste("expression new Smirk"); var brush = new FaceBrush(s.Rig, s.Scene.OwnExpressions![0], false);
        V spot = brush.Spots(s.Rig)["leftBrow"];
        var hit = brush.Pick(v => new(v.X * 1000, -v.Y * 1000, v.Z), spot.X * 1000, -spot.Y * 1000);
        Assert.True(V.Distance(hit!.Value.World, spot) < .001f);
        Assert.Null(brush.Pick(v => new(v.X * 1000, -v.Y * 1000, v.Z), 900, -1500));
    }
}
