using System.Text.Json;
using System.Text.Json.Nodes;
using Studio;

namespace Studio.Tests;

// Cutting, joining and simplifying through Blender (Studio/Engine/BlenderMesh.cs, Blender/edit_mesh.py).
// Tests that start with "if (Blender is not" only run where it is installed; the rest answer for it.
public class BlenderMeshTests : IDisposable
{
    const int Red = 0xD02020, Blue = 0x2030D0;
    const float R = .18f, Whole = .36f * .36f * .36f;
    static readonly string? Blender = BlenderBridge.Find();
    readonly string folder = Directory.CreateTempSubdirectory("arig-cut-tests").FullName;
    public void Dispose() => Directory.Delete(folder, true);

    static (Scene Scene, Rig Rig, Prop Target, Prop Tool) Pair(string target = "Cube", string tool = "Cube", V at = default, V? scale = null, V? targetScale = null)
    {
        var scene = new Scene { Model = "Empty" }; var rig = new Rig("Empty");
        Prop a = Prop.Primitive(target), b = Prop.Primitive(tool);
        a.Name = "Crate"; b.Name = "Ball"; scene.Props.AddRange([a, b]);
        void Set(string track, Prop p, V v) { for (int i = 0; i < 3; i++) scene.Values[track + "/" + p.Id + "/" + "xyz"[i]] = v[i]; }
        Set("t", b, at); if (scale is { } s) Set("s", b, s); if (targetScale is { } t) Set("s", a, t);
        rig.Update(scene);
        return (scene, rig, a, b);
    }
    static float Volume(Prop p) => (float)BlenderMesh.Inside(p);
    static int Colour(Prop p, int face)
    {
        var uv = p.FaceUvs![face].Aggregate(Vector2.Add) / p.Faces[face].Length;
        return p.PaintPixels![(int)MathF.Round(uv.Y * (p.PaintHeight - 1)) * p.PaintWidth + (int)MathF.Round(uv.X * (p.PaintWidth - 1))] & 0xffffff;
    }
    static V Middle(Prop p, int face) => p.Faces[face].Aggregate(V.Zero, (s, i) => s + p.Points[i]) / p.Faces[face].Length;
    static string Json(Prop p) => JsonSerializer.Serialize(p, Scene.Options);
    static Prop Copy(Prop p) => JsonSerializer.Deserialize<Prop>(Json(p), Scene.Options)!;

    // ---- With Blender ----

    [Theory]
    [InlineData(CutKind.Subtract, 1 - .125f, 9)]
    [InlineData(CutKind.Union, 2 - .125f, 12)]
    [InlineData(CutKind.Intersect, .125f, 6)]
    public void CubesGiveExactVolumesAndStayClosed(CutKind kind, float share, int faces)
    {
        if (Blender is not { } blender) return;
        var (scene, rig, a, b) = Pair(at: new(R, R, R)); string tool = Json(b);
        string said = BlenderMesh.Cut(scene, rig, a, b, kind, blender);
        Assert.Equal(Whole * share, Volume(a), 6);
        Assert.Equal(faces, a.Faces.Count);
        Assert.Contains($"6 faces before, {faces} after.", said);
        Mesh.AssertWatertight(a); a.Check();
        Assert.Equal(tool, Json(b));
    }

    // A small mesh shown at a hundred times its size keeps the fine points of a cut.
    [Fact]
    public void FineCutsInTinyMeshesKeepTheirPoints()
    {
        if (Blender is not { } blender) return;
        var (scene, rig, a, b) = Pair(tool: "Cylinder");
        a.Points = [.. a.Points.Select(p => p * .01f)];
        for (int i = 0; i < 3; i++) { scene.Values["s/" + a.Id + "/" + "xyz"[i]] = 100; scene.Values["s/" + b.Id + "/" + "xyz"[i]] = i == 1 ? 2 : .05f; }
        rig.Update(scene);
        int around = b.Faces.Count(f => f.Length == 4);
        BlenderMesh.Cut(scene, rig, a, b, CutKind.Subtract, blender);
        Mesh.AssertWatertight(a);
        Assert.True(a.Faces.Count >= 6 + around, $"{a.Faces.Count} faces after a cut with {around} sides");
    }

    [Theory]
    [InlineData(-1f, 1f, 1f, 1f, 1f, 1f)]
    [InlineData(1f, 1f, 1f, 1f, -1f, 1f)]
    [InlineData(-2f, .5f, 1f, 1f, 1f, -3f)]
    [InlineData(2f, -.5f, -1.5f, .5f, 3f, 2f)]
    public void MirroredAndStretchedObjectsCutTheSame(float x, float y, float z, float tx, float ty, float tz)
    {
        if (Blender is not { } blender) return;
        V half = new V(tx, ty, tz) * R, knife = V.Abs(new V(x, y, z)) * R;
        foreach (var kind in Enum.GetValues<CutKind>())
        {
            // The tool's middle sits on the target's corner, so they share an eighth of a box.
            var (scene, rig, a, b) = Pair(at: V.Abs(half), scale: new V(x, y, z), targetScale: new V(tx, ty, tz));
            BlenderMesh.Cut(scene, rig, a, b, kind, blender);
            V o = V.Min(knife, V.Abs(half) * 2); float shared = o.X * o.Y * o.Z, one = 8 * MathF.Abs(half.X * half.Y * half.Z), two = 8 * knife.X * knife.Y * knife.Z;
            float want = kind == CutKind.Subtract ? one - shared : kind == CutKind.Union ? one + two - shared : shared;
            // The volume in the scene is the mesh's own times its scale, and stays outside out in its own space.
            Assert.InRange(Volume(a) * MathF.Abs(tx * ty * tz) / want, .9999f, 1.0001f);
            Mesh.AssertWatertight(a);
        }
    }

    [Fact]
    public void AnInsideOutTargetStaysInsideOut()
    {
        if (Blender is not { } blender) return;
        var (scene, rig, a, b) = Pair(at: new(R, R, R));
        a.InitTexturePaint(64, Red, "box"); a.FlipFaces([0, 1, 2, 3, 4, 5]); var old = Copy(a);
        BlenderMesh.Cut(scene, rig, a, b, CutKind.Subtract, blender);
        Assert.Equal(-Whole * .875f, Volume(a), 6); Mesh.AssertWatertight(a, requireOutward: false);
        AssertKept(old, a, 3);
    }

    // Faces the cut never reached keep their points, places on the picture and corner order.
    static void AssertKept(Prop old, Prop now, int least)
    {
        int seen = 0;
        for (int i = 0; i < old.Faces.Count; i++)
        {
            var was = old.Faces[i].Select(v => old.Points[v]).ToArray();
            int j = now.Faces.FindIndex(f => f.Select(v => now.Points[v]).SequenceEqual(was));
            if (j < 0) continue;
            seen++;
            if (old.FaceUvs != null) Assert.Equal(old.FaceUvs[i], now.FaceUvs![j]);
            for (int k = 0; k < was.Length; k++)
            {
                int p = old.Faces[i][k], q = now.Faces[j][k];
                if (old.Skin != null) Assert.Equal(old.Skin.Weights[p], now.Skin!.Weights[q]);
                if (old.Mask != null) Assert.Equal(old.Mask[p], now.Mask![q]);
                foreach (var (name, deltas) in old.ShapeKeys ?? []) Assert.Equal(deltas[p], now.ShapeKeys![name][q]);
            }
        }
        Assert.True(seen >= least, $"Only {seen} faces were kept.");
    }

    [Fact]
    public void APaintedTargetKeepsItsPictureAndTheHoleTakesTheColourNearby()
    {
        if (Blender is not { } blender) return;
        var (scene, rig, a, b) = Pair("Sphere", at: new(.18f, 0, 0), scale: new V(.5f));
        a.InitTexturePaint(256, Red, "frontback");
        for (int y = 128; y < 256; y++) for (int x = 0; x < 256; x++) a.PaintPixels![y * 256 + x] = RecipeColor.WithAlpha(Blue, 255);
        a.SyncPaintPng();
        a.Mask = a.Points.Select(v => v.Y > 0 ? 1f : 0f).ToArray();
        a.AddShapeKey("Tall"); a.ShapeKeys!["Tall"] = a.Points.Select(v => new V(0, v.Y, 0)).ToArray();
        var old = Copy(a);
        BlenderMesh.Cut(scene, rig, a, b, CutKind.Subtract, blender);
        Mesh.AssertWatertight(a);
        AssertKept(old, a, 200);
        Assert.Equal(old.PaintPng, a.PaintPng);
        for (int i = 0; i < a.Faces.Count; i++)
            if (MathF.Abs(Middle(a, i).Y) > .035f) Assert.Equal(Middle(a, i).Y > 0 ? Red : Blue, Colour(a, i));
        // New points on the old surface take exactly their share.
        for (int i = 0; i < a.Points.Count; i++)
            if (MathF.Abs(a.Points[i].X - .09f) > 1e-4f) Assert.Equal(a.Points[i].Y, a.ShapeKeys!["Tall"][i].Y, 4);
        a.Check();
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void AJoinedToolKeepsItsOwnColours(bool paintTarget, bool paintTool)
    {
        if (Blender is not { } blender) return;
        var (scene, rig, a, b) = Pair(at: new(R, R, R));
        scene.Colors[a.Id] = "D02020"; scene.Colors[b.Id] = "2030D0";
        if (paintTarget) a.InitTexturePaint(128, Red, "box");
        if (paintTool) b.InitTexturePaint(300, Blue, "box");
        BlenderMesh.Cut(scene, rig, a, b, CutKind.Union, blender);
        Mesh.AssertWatertight(a);
        // Only a face reaching past the target's own corner can be the tool's, and it always reaches it.
        for (int i = 0; i < a.Faces.Count; i++) Assert.Equal(a.Faces[i].Any(v => a.Points[v].X > R + .01f || a.Points[v].Y > R + .01f || a.Points[v].Z > R + .01f) ? Blue : Red, Colour(a, i));
        var again = Copy(a); again.EnsurePaintLoaded(); Assert.Equal(a.PaintPixels, again.PaintPixels);
    }

    [Fact]
    public void ObjectsOfOneColourJoinWithoutBecomingPainted()
    {
        if (Blender is not { } blender) return;
        var (scene, rig, a, b) = Pair(at: new(R, R, R));
        BlenderMesh.Cut(scene, rig, a, b, CutKind.Union, blender);
        Assert.False(a.HasPaintTexture);
    }

    // A finely divided bar bound to two joints that bend it half way up.
    static (Scene, Rig, Prop Bar, Prop Tool) BoundBar(float bend)
    {
        var (scene, rig, a, b) = Pair("Cylinder", "Cube", new(0, .1f, .1f), new V(.5f));
        for (int i = 0; i < 2; i++) { a.SubdivideFaces(Enumerable.Range(0, a.Faces.Count)); }
        scene.Joints.AddRange([new("low", "", new V(0, -.18f, 0)), new("high", "low", new V(0, .18f, 0))]);
        rig.Update(scene);
        a.Skin = Skin.Bind(a, rig);
        for (int i = 0; i < a.Points.Count; i++) { float t = Math.Clamp(a.Points[i].Y / .1f * .5f + .5f, 0, 1); a.Skin.Weights[i] = new(0, 1, t); }
        a.AddShapeKey("Lean"); a.ShapeKeys!["Lean"] = a.Points.Select(v => new V(.1f * v.Y, 0, 0)).ToArray();
        scene.Values["r/high/x"] = bend;
        if (bend != 0) scene.Values[Prop.ShapeKeyParam(a.Id, "Lean")] = .7f;
        rig.Update(scene);
        return (scene, rig, a, b);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(40f)]
    public void ABoundTargetIsCutWhereItStandsAndStaysBound(float bend)
    {
        if (Blender is not { } blender) return;
        var (scene, rig, a, b) = BoundBar(bend);
        var old = Copy(a);
        var box = rig.Posed[b.Id]; V low = box.Aggregate(V.Min), high = box.Aggregate(V.Max);
        float Shown() => (float)BlenderMesh.Inside(new Prop { Points = [.. rig.Posed[a.Id]], Faces = a.Faces });
        float before = Shown();
        BlenderMesh.Cut(scene, rig, a, b, CutKind.Subtract, blender);
        a.Check(); Mesh.AssertWatertight(a); rig.Update(scene);
        Assert.Equal(a.Points.Count, a.Skin!.Weights.Count);
        AssertKept(old, a, 20);
        // As shown, nothing is left inside the tool and every wall of the hole lies on one of its sides.
        var shown = rig.Posed[a.Id]; int walls = 0;
        foreach (V p in shown)
        {
            V d = V.Min(p - low, high - p); float depth = MathF.Min(d.X, MathF.Min(d.Y, d.Z));
            Assert.True(depth < 1e-4f, $"{p} is {depth} inside the tool.");
            if (depth > -1e-5f) walls++;
        }
        Assert.True(walls > 8); Assert.InRange(Shown(), before * .5f, before * .98f);
    }

    [Fact]
    public void ACutFigureKeepsItsFace()
    {
        if (Blender is not { } blender) return;
        var (scene, rig, _, b) = Pair(); var p = new Figure().Create(); p.Name = "Figure"; p.InitializePortrait(); p.ShapeFace(new FaceShape(Jaw: .6f, Nose: .8f));
        scene.Props.Add(p);
        // Off to one side of the body, clear of the face.
        V low = p.Points.Aggregate(V.Min), high = p.Points.Aggregate(V.Max);
        for (int i = 0; i < 3; i++) scene.Values["t/" + b.Id + "/" + "xyz"[i]] = new V(high.X, (low.Y + high.Y) / 2, (low.Z + high.Z) / 2)[i];
        rig.Update(scene);
        foreach (int i in Enumerable.Range(0, 3)) scene.Values["s/" + b.Id + "/" + "xyz"[i]] = (high.Y - low.Y) / .72f;
        rig.Update(scene);
        BlenderMesh.Cut(scene, rig, p, b, CutKind.Subtract, blender);
        p.Check(); Assert.NotNull(p.Portrait); Assert.Contains(p.Faces, p.PortraitFront);
    }

    [Fact]
    public void AnOpenSheetGetsACleanHoleAndNoWalls()
    {
        if (Blender is not { } blender) return;
        var (scene, rig, a, b) = Pair("Plane", at: new(.01f, .02f, .03f), scale: new V(.5f));
        BlenderMesh.Cut(scene, rig, a, b, CutKind.Subtract, blender);
        Assert.All(a.Points, p => Assert.Equal(0, p.Y));
        float area = Enumerable.Range(0, a.Faces.Count).Sum(i => a.Faces[i].Select((v, k) => V.Cross(a.Points[v], a.Points[a.Faces[i][(k + 1) % a.Faces[i].Length]]).Y).Sum() / 2);
        Assert.Equal(.36f * .36f * .75f, area, 5);

        // A bowl: the top half of a sphere, which curves round the tool.
        (scene, rig, a, b) = Pair("Sphere", at: new(0, -.18f, 0), scale: new V(.5f));
        a.DeleteFaces(Enumerable.Range(0, a.Faces.Count).Where(i => Middle(a, i).Y > 0));
        BlenderMesh.Cut(scene, rig, a, b, CutKind.Subtract, blender);
        Assert.All(a.Points, p => Assert.True(MathF.Max(MathF.Abs(p.X), MathF.Max(MathF.Abs(p.Y + .18f), MathF.Abs(p.Z))) > .0899f));
        Assert.All(a.Points, p => Assert.InRange(p.Length(), .17f, .1801f));
        Assert.Contains("not closed", Assert.Throws<InvalidOperationException>(() => BlenderMesh.Cut(scene, rig, a, b, CutKind.Union, blender)).Message);
    }

    [Fact]
    public void AShapeThatRunsThroughItselfCanStillBeCut()
    {
        if (Blender is not { } blender) return;
        var (scene, rig, a, b) = Pair(at: new(R, R, R));
        var second = Prop.Primitive("Cube"); int n = a.Points.Count;
        a.Points.AddRange(second.Points.Select(p => p + new V(-.2f, .05f, .03f))); a.Faces.AddRange(second.Faces.Select(f => f.Select(i => i + n).ToArray()));
        BlenderMesh.Cut(scene, rig, a, b, CutKind.Subtract, blender);
        Assert.True(BlenderMesh.Closed(a.Faces)); a.Check();
    }

    [Theory]
    [InlineData(CutKind.Subtract, 1f, 0f, "don't touch")]
    [InlineData(CutKind.Union, 1f, 0f, "don't touch")]
    [InlineData(CutKind.Intersect, 1f, 0f, "don't touch")]
    [InlineData(CutKind.Subtract, .36f, 0f, "don't touch")]
    [InlineData(CutKind.Subtract, 0f, 3f, "Nothing would be left")]
    [InlineData(CutKind.Intersect, 0f, 3f, "completely inside")]
    [InlineData(CutKind.Union, 0f, .5f, "completely inside")]
    public void CutsThatMakeNoSenseSaySoAndChangeNothing(CutKind kind, float x, float scale, string why)
    {
        if (Blender is not { } blender) return;
        var (scene, rig, a, b) = Pair(at: new(x, 0, 0), scale: scale == 0 ? null : new V(scale));
        string before = scene.Pack();
        Assert.Contains(why, Assert.Throws<InvalidOperationException>(() => BlenderMesh.Cut(scene, rig, a, b, kind, blender)).Message);
        Assert.Equal(before, scene.Pack());
    }

    [Fact]
    public void ObjectsWhoseBoxesOverlapButShapesDoNotAreApart()
    {
        if (Blender is not { } blender) return;
        foreach (var kind in Enum.GetValues<CutKind>())
        {
            var (scene, rig, a, b) = Pair("Sphere", "Sphere", new(.24f, .24f, .24f)); string before = scene.Pack();
            Assert.Contains("don't touch", Assert.Throws<InvalidOperationException>(() => BlenderMesh.Cut(scene, rig, a, b, kind, blender)).Message);
            Assert.Equal(before, scene.Pack());
        }
    }

    [Fact]
    public void AHiddenHollowIsPointedOut()
    {
        if (Blender is not { } blender) return;
        var (scene, rig, a, b) = Pair(scale: new V(.5f));
        Assert.Contains("hollow", BlenderMesh.Cut(scene, rig, a, b, CutKind.Subtract, blender));
        Assert.Equal(Whole * .875f, Volume(a), 6);
    }

    [Fact]
    public void SimplifyKeepsTheOutlinePaintWeightsAndShape()
    {
        if (Blender is not { } blender) return;
        // A flat sheet with a notch cut out of its edge.
        var sheet = Prop.Primitive("Plane");
        for (int i = 0; i < 4; i++) sheet.SubdivideFaces(Enumerable.Range(0, sheet.Faces.Count));
        sheet.DeleteFaces(Enumerable.Range(0, sheet.Faces.Count).Where(i => Middle(sheet, i) is { Z: > .09f, X: > -.09f and < .09f }));
        float Area(Prop p) => Enumerable.Range(0, p.Faces.Count).Sum(i => p.Faces[i].Select((v, k) => V.Cross(p.Points[v], p.Points[p.Faces[i][(k + 1) % p.Faces[i].Length]]).Y).Sum() / 2);
        float area = Area(sheet); int triangles = sheet.Faces.Sum(f => f.Length - 2);
        BlenderMesh.Simplify(sheet, .1f, blender);
        Assert.InRange(sheet.Faces.Sum(f => f.Length - 2), 6, triangles * .11f);
        Assert.Equal(area, Area(sheet), 5);

        var p = Prop.Primitive("Sphere"); p.SubdivideFaces(Enumerable.Range(0, p.Faces.Count));
        p.InitTexturePaint(256, Red, "frontback");
        for (int y = 128; y < 256; y++) for (int x = 0; x < 256; x++) p.PaintPixels![y * 256 + x] = RecipeColor.WithAlpha(Blue, 255);
        p.SyncPaintPng();
        p.Skin = new Skin { Names = ["low", "high"], Inverse = [M.Identity, M.Identity], Weights = [.. p.Points.Select(v => new Influence(0, 1, v.Y > 0 ? 1 : 0))] };
        p.Mask = p.Points.Select(v => v.Y > 0 ? 1f : 0f).ToArray();
        float volume = Volume(p); int before = p.Faces.Sum(f => f.Length - 2);
        string said = BlenderMesh.Simplify(p, .25f, blender);
        int after = p.Faces.Sum(f => f.Length - 2);
        Assert.InRange(after, before * .2f, before * .26f); Assert.Contains($"{before:N0} triangles before, {after:N0} after", said);
        Mesh.AssertWatertight(p); p.Check(); Assert.InRange(Volume(p) / volume, .95f, 1.02f);
        for (int i = 0; i < p.Points.Count; i++)
            if (MathF.Abs(p.Points[i].Y) > .06f) { Assert.Equal(p.Points[i].Y > 0 ? 1 : 0, p.Mask![i], 2); Assert.Equal(p.Points[i].Y > 0 ? 1 : 0, p.Skin.Weights[i].ToMix().GetValueOrDefault(1), 2); }
        for (int i = 0; i < p.Faces.Count; i++) if (MathF.Abs(Middle(p, i).Y) > .06f) Assert.Equal(Middle(p, i).Y > 0 ? Red : Blue, Colour(p, i));
    }

    [Fact]
    public void InstructionsCutKeepAndUndo()
    {
        if (Blender == null) return;
        var s = new Session { Folder = folder };
        foreach (string line in new[] { "new Empty", "object add cube as Box with lid", "object add cube as Ball at 0.18 0.18 0.18", "object add cone as Hat at 0.2 0.5 0.2", "object attach Hat to Ball" }) s.Run(line);
        string before = s.Scene.Pack(); V hat = s.Rig.World[s.Scene.Props[2].Id].Translation;
        s.Run("cut subtract Box with lid with Ball keep");
        Assert.Equal(3, s.Scene.Props.Count); Assert.Equal(9, s.Scene.Props[0].Faces.Count);
        s.Run("undo"); Assert.Equal(before, s.Scene.Pack());
        s.Run("cut union Box with lid with Ball");
        Assert.Equal(["Box with lid", "Hat"], s.Scene.Props.Select(p => p.Name));
        Assert.Equal("", s.Scene.Props[1].Parent); Assert.True(V.Distance(hat, s.Rig.World[s.Scene.Props[1].Id].Translation) < 1e-5f);
        Assert.Contains("attached to it stayed in place", s.Log[^1]);
        // The joined object is the selected one now.
        s.Run("simplify 60%"); Assert.Contains("Simplified \"Box with lid\"", s.Log[^1]);
        s.Run("undo"); s.Run("undo"); Assert.Equal(before, s.Scene.Pack());
        s.Run("object move Ball 3 0 0"); before = s.Scene.Pack();
        Assert.Contains("don't touch", Assert.Throws<InvalidOperationException>(() => s.Run("cut subtract Box with lid with Ball")).Message);
        Assert.Equal(before, s.Scene.Pack());
        s.Run("undo"); Assert.NotEqual(before, s.Scene.Pack());
    }

    // ---- Without Blender ----

    // Stands in for the script: checks what it is handed and answers with "reply".
    BlenderMesh.Runner Fake(Func<JsonNode, object?> reply, string? error = null) => files =>
    {
        work = Path.GetDirectoryName(files[0])!;
        Assert.True(Directory.Exists(work));
        if (error != null) return (3, ["ARIG-ERROR: " + error]);
        var answer = reply(JsonNode.Parse(File.ReadAllText(files[0]))!);
        if (answer is string text) File.WriteAllText(files[1], text);
        else if (answer != null) File.WriteAllText(files[1], JsonSerializer.Serialize(answer));
        return (0, ["Blender quit"]);
    };
    string work = "";
    static object Same(JsonNode job, int[]? from = null)
    {
        var faces = job["target"]!["faces"]!.Deserialize<int[][]>()!;
        return new { points = job["target"]!["points"]!.Deserialize<float[]>(), faces, from = from ?? [.. Enumerable.Range(0, faces.Length)] };
    }

    [Fact]
    public void EveryFailureLeavesTheTargetAloneAndCleansUp()
    {
        var (scene, rig, a, b) = Pair(at: new(R, R, R));
        a.InitTexturePaint(64, Red, "box"); string before = scene.Pack();
        void Fails(string why, BlenderMesh.Runner run)
        {
            work = "";
            Assert.Contains(why, Assert.Throws<InvalidOperationException>(() => BlenderMesh.Cut(scene, rig, a, b, CutKind.Subtract, run)).Message);
            Assert.Equal(before, scene.Pack()); Assert.NotEqual("", work); Assert.False(Directory.Exists(work));
        }
        Fails("could not build the new shape: too thin", Fake(_ => null, "too thin"));
        Fails("Blender stopped", Fake(_ => null));
        Fails("could not be read", Fake(_ => "{ not json"));
        Fails("not a complete shape", Fake(_ => new { points = new[] { 0f, 1, 2 }, faces = new[] { new[] { 0, 1, 2 } }, from = new[] { 0 } }));
        Fails("not a complete shape", Fake(_ => "{}"));
        Fails("where the new faces came from", Fake(job => Same(job, [0, 1, 2, 3, 4, 99])));
        Fails("Nothing would be left", Fake(_ => new { points = Array.Empty<float>(), faces = Array.Empty<int[]>(), from = Array.Empty<int>() }));
        Fails("don't touch", Fake(job => Same(job)));
        Fails("closed shape", Fake(job => new { points = job["target"]!["points"]!.Deserialize<float[]>(), faces = job["target"]!["faces"]!.Deserialize<int[][]>()![..5], from = new[] { 0, 1, 2, 3, 4 } }));
        work = "";
        Assert.Contains("can't be made simpler", Assert.Throws<InvalidOperationException>(() => BlenderMesh.Simplify(a, .5f, Fake(job => Same(job)))).Message);
        Assert.Equal(before, scene.Pack()); Assert.False(Directory.Exists(work));
        foreach (float share in new[] { 0, .01f, 1, 1.5f, float.NaN }) Assert.Throws<InvalidOperationException>(() => BlenderMesh.Simplify(a, share, Fake(_ => throw new Exception("Blender should not start."))));
    }

    [Fact]
    public void ShapesBlenderCannotUseAreRefusedBeforeItStarts()
    {
        BlenderMesh.Runner never = _ => throw new Exception("Blender should not start.");
        void Refuses(string why, string target, string tool, CutKind kind, V at = default, Action<Prop, Prop>? change = null)
        {
            var (scene, rig, a, b) = Pair(target, tool, at); change?.Invoke(a, b); string before = scene.Pack();
            Assert.Contains(why, Assert.Throws<InvalidOperationException>(() => BlenderMesh.Cut(scene, rig, a, b, kind, never)).Message);
            Assert.Equal(before, scene.Pack());
        }
        Refuses("\"Ball\" is not closed", "Cube", "Plane", CutKind.Subtract);
        Refuses("\"Crate\" is not closed", "Plane", "Cube", CutKind.Union);
        Refuses("don't touch", "Cube", "Cube", CutKind.Subtract, new(1, 0, 0));
        Refuses("inside out", "Cube", "Cube", CutKind.Subtract, default, (_, b) => b.FlipFaces([2]));
        Refuses("no inside", "Cube", "Cube", CutKind.Subtract, default, (_, b) => b.Points = b.Points.Select(p => p with { Y = 0 }).ToList());
        var (scene, rig, a, _) = Pair();
        Assert.Contains("two different", Assert.Throws<InvalidOperationException>(() => BlenderMesh.Cut(scene, rig, a, a, CutKind.Union, never)).Message);
    }

    [Fact]
    public void BlenderIsHandedBothShapesInTheTargetsOwnSpace()
    {
        var (scene, rig, a, b) = Pair(at: new(.2f, 0, 0), scale: new(-1, 1, 1), targetScale: new(2, 1, 1));
        JsonNode? job = null;
        Assert.Throws<InvalidOperationException>(() => BlenderMesh.Cut(scene, rig, a, b, CutKind.Subtract, Fake(j => { job = j; return Same(j); })));
        Assert.Equal("subtract", (string)job!["operation"]!); Assert.True((bool)job["closed"]!);
        Assert.Equal(a.Points.SelectMany(p => new[] { p.X, p.Y, p.Z }), job["target"]!["points"]!.Deserialize<float[]>()!);
        var tool = job["tool"]!["points"]!.Deserialize<float[]>()!.Chunk(3).Select(p => new V(p[0], p[1], p[2])).ToList();
        Assert.Equal(.19f, tool.Max(p => p.X), 5); Assert.Equal(.01f, tool.Min(p => p.X), 5);
        // The mirrored tool is turned the right way out.
        Assert.True(BlenderMesh.Inside(new Prop { Points = tool, Faces = [.. job["tool"]!["faces"]!.Deserialize<int[][]>()!] }) > 0);
    }

    [Fact]
    public void InstructionsAreCheckedBeforeBlenderIsNeeded()
    {
        string? before = Environment.GetEnvironmentVariable(BlenderBridge.Setting);
        try
        {
            Environment.SetEnvironmentVariable(BlenderBridge.Setting, Path.Combine(folder, "no-blender.exe"));
            var s = new Session { Folder = folder };
            foreach (string line in new[] { "new Empty", "object add cube as Box", "object add cube as Ball", "object add cube as Ball keep", "object add cube as Zoo keep" }) s.Run(line);
            void Fails(string line, string why)
            {
                string start = s.Scene.Pack();
                Assert.Contains(why, Assert.Throws<InvalidOperationException>(() => s.Run(line)).Message);
                Assert.Equal(start, s.Scene.Pack());
            }
            const string ready = "there is no file there";
            Fails("cut", "Write it like this"); Fails("cut subtract Box Ball", "Write it like this"); Fails("cut slice Box with Ball", "not a kind of cut");
            Fails("cut subtract Box with Cat", "no object called \"Cat\""); Fails("cut subtract Box with Cat keep", "no object called \"Cat\"");
            Fails("cut subtract Box with Box", "two different");
            Fails("cut subtract Box with Ball", ready); Fails("cut subtract Box with number 2 keep", ready); Fails("cut subtract with Ball", ready);
            Fails("cut subtract Box with Zoo keep", ready); Fails("cut subtract Box with Zoo keep keep", ready); Fails("cut subtract Box with Ball keep", "more than one way");
            s.Run("object lock Ball"); Fails("cut subtract Box with Ball", "locked"); Fails("cut subtract Box with number 2 keep", ready); Fails("cut subtract Ball with Box", "locked");
            s.Run("object hide Zoo keep"); Fails("cut subtract Box with Zoo keep", "hidden");
            Fails("simplify", "Write it like this"); Fails("simplify 1", "2 to 100"); Fails("simplify 200%", "2 to 100"); Fails("simplify lots", "not a number");
            s.Run("object select Box"); Fails("simplify 50", ready);
            s.Run("object select Ball"); Fails("simplify 50", "locked");
        }
        finally { Environment.SetEnvironmentVariable(BlenderBridge.Setting, before); }
    }

    [Fact]
    public void TheScriptShipsUnderTheGpl() => Assert.StartsWith("# SPDX-License-Identifier: GPL-3.0-or-later", File.ReadAllText(BlenderBridge.Script("edit_mesh.py")));

    [Fact]
    public void ACutLeavesNoDoubledPointsAndCleaningKeepsItsHollow()
    {
        if (Blender is not { } blender) return;
        var (scene, rig, a, b) = Pair("Cube", "Sphere", new(R, R, R));
        a.BevelEdges(a.SharpEdges(), .03f, 3); rig.Update(scene);
        BlenderMesh.Cut(scene, rig, a, b, CutKind.Subtract, blender);
        Assert.Equal((0, 0), (a.Look().Merged, a.Look().Removed)); Mesh.AssertWatertight(a);

        (scene, rig, a, b) = Pair("Cube", "Sphere", scale: new V(.7f));
        BlenderMesh.Cut(scene, rig, a, b, CutKind.Subtract, blender);
        float volume = Volume(a); a.CleanUp(); Assert.Equal(volume, Volume(a), 6);
    }

    [Fact]
    public void AFigureKeepsItsFaceAndHairStyleInACut()
    {
        if (Blender is not { } blender) return;
        var (scene, rig, a, b) = Pair("Cube", "Sphere", new(0, 1.72f, 0), new V(.4f));
        var figure = new Figure().Create(); figure.Name = "Figure"; figure.InitializePortrait(); figure.Hair = new();
        scene.Props[0] = figure; scene.Colors[figure.Id] = "F7CDBB"; rig.Update(scene);
        string before = scene.Pack();
        Assert.Contains("face", Assert.Throws<InvalidOperationException>(() => BlenderMesh.Cut(scene, rig, b, figure, CutKind.Union, blender)).Message);
        Assert.Contains("colour", Assert.Throws<InvalidOperationException>(() => BlenderMesh.Cut(scene, rig, figure, b, CutKind.Union, blender)).Message);
        Assert.Equal(before, scene.Pack());
        float hair = figure.BuildHair()!.Value.Mesh.Points.Max(v => v.Y);
        BlenderMesh.Cut(scene, rig, figure, b, CutKind.Subtract, blender);
        Assert.Equal(hair, figure.BuildHair()!.Value.Mesh.Points.Max(v => v.Y), 2);
    }
}
