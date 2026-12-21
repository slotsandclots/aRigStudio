using System.Text;
using System.Text.Json.Nodes;
using Studio;
using Xunit;

namespace Engine.Tests;

public class ModelingFollowUpTests
{
    static Prop MakeCubeWithShapeKey(out V expectedDelta)
    {
        var p = Prop.Primitive("Cube");
        expectedDelta = new V(0.05f, 0.03f, 0.08f);
        var arr = p.AddShapeKey("Bulge");
        for (int i = 0; i < p.Points.Count; i++)
            if (p.Points[i].X > 0f && p.Points[i].Z > 0f)
                arr[i] = expectedDelta;
        return p;
    }

    [Theory]
    [InlineData("Extrude")]
    [InlineData("ExtrudeFaces")]
    [InlineData("Inset")]
    [InlineData("LoopCut")]
    [InlineData("BevelFaces")]
    [InlineData("MirrorX")]
    [InlineData("Solidify")]
    [InlineData("VoxelRemesh")]
    [InlineData("SubdivideFaces")]
    [InlineData("SubdivideUnmasked")]
    [InlineData("Subdivide")]
    public void AllMeshChangingEditsPreserveNonZeroShapeKeyDeltas(string editKind)
    {
        var p = MakeCubeWithShapeKey(out V delta);
        if (editKind == "MirrorX")
        {
            // Place cube cleanly on +X with one face on x=0 so MirrorX mirrors +X -> -X
            float minX = p.Points.Min(v => v.X);
            for (int i = 0; i < p.Points.Count; i++)
                p.Points[i] = p.Points[i] with { X = p.Points[i].X - minX };
        }
        else if (editKind == "Solidify")
        {
            p = Prop.Primitive("Plane");
            var arr = p.AddShapeKey("Bulge");
            for (int i = 0; i < p.Points.Count; i++)
                if (p.Points[i].X > 0f) arr[i] = delta;
        }
        else if (editKind == "SubdivideUnmasked")
        {
            var m = p.EnsureMask();
            for (int i = 0; i < p.Points.Count; i++)
                m[i] = p.Points[i].Y < 0f ? 1f : 0f;
        }

        switch (editKind)
        {
            case "Extrude": p.Extrude(0, 0.05f, 0.1f); break;
            case "ExtrudeFaces": p.ExtrudeFaces([0, 2], 0.05f, 0f); break;
            case "Inset": p.ExtrudeFaces([0, 2], 0f, 0.25f); break;
            case "LoopCut": p.LoopCut(0, 0, 0.5f); break;
            case "BevelFaces": p.BevelFaces([0, 1], 0.2f, 0.01f); break;
            case "MirrorX": p.MirrorX(weldCenter: true); break;
            case "Solidify": p.Solidify(0.01f); break;
            case "VoxelRemesh": p.VoxelRemesh(0.05f); break;
            case "SubdivideFaces": p.SubdivideFaces([0, 2]); break;
            case "SubdivideUnmasked": p.SubdivideUnmasked(); break;
            case "Subdivide": p.Subdivide(); break;
        }

        Assert.NotNull(p.ShapeKeys);
        Assert.True(p.ShapeKeys!.TryGetValue("Bulge", out var preserved));
        Assert.Equal(p.Points.Count, preserved!.Length);
        Assert.Contains(preserved, d => d.Length() > 0.02f);

        if (editKind == "MirrorX")
        {
            // Mirrored vertices on the -X side must carry the negated-X delta!
            bool hasMirroredNegX = false;
            for (int i = 0; i < p.Points.Count; i++)
                if (p.Points[i].X < -0.05f && preserved[i].X < -0.02f) { hasMirroredNegX = true; break; }
            Assert.True(hasMirroredNegX, "MirrorX did not mirror the negated-X shape key delta onto the -X side.");
        }
    }

    [Theory]
    [InlineData("Extrude")]
    [InlineData("ExtrudeFaces")]
    [InlineData("BevelFaces")]
    [InlineData("LoopCut")]
    [InlineData("SubdivideFaces")]
    [InlineData("SubdivideUnmasked")]
    [InlineData("Subdivide")]
    public void PaintedPropKeepsTextureAndValidFaceUvsThroughFaceSplittingEdits(string editKind)
    {
        var p = Prop.Primitive("Cube");
        p.InitTexturePaint(128, 0xD8DCE4, "box");
        Assert.True(p.HasPaintTexture);

        if (editKind == "SubdivideUnmasked")
        {
            var m = p.EnsureMask();
            for (int i = 0; i < p.Points.Count; i++) m[i] = p.Points[i].Y < 0f ? 1f : 0f;
        }

        switch (editKind)
        {
            case "Extrude": p.Extrude(0, 0.05f, 0.15f); break;
            case "ExtrudeFaces": p.ExtrudeFaces([0, 2], 0.05f, 0.1f); break;
            case "BevelFaces": p.BevelFaces([0, 1], 0.2f, 0.01f); break;
            case "LoopCut": p.LoopCut(0, 0, 0.5f); break;
            case "SubdivideFaces": p.SubdivideFaces([0, 2]); break;
            case "SubdivideUnmasked": p.SubdivideUnmasked(); break;
            case "Subdivide": p.Subdivide(); break;
        }

        Assert.True(p.HasPaintTexture, $"HasPaintTexture became false after {editKind}.");
        Assert.Equal(p.Faces.Count, p.FaceUvs!.Count);
        for (int fi = 0; fi < p.Faces.Count; fi++)
            Assert.Equal(p.Faces[fi].Length, p.FaceUvs[fi].Length);
    }

    [Theory]
    [InlineData("remesh 0.06", "remesh 0.06 force")]
    [InlineData("mirror-x", "mirror-x force")]
    [InlineData("solidify 0.01", "solidify 0.01 force")]
    public void PaintClearingBatchCommandsThrowWithoutForceAndLeavePropUnchanged(string withoutForce, string withForce)
    {
        var s = new Session();
        s.Run("new Empty");
        s.Run("prop cube");
        s.Run("texpaint-init 128 #EEEEEE box");
        var p = Assert.Single(s.Scene.Props);
        int ptsBefore = p.Points.Count;
        int facesBefore = p.Faces.Count;
        string? pngBefore = p.PaintPng;

        var ex = Assert.Throws<InvalidOperationException>(() => s.Run(withoutForce));
        Assert.Contains("force", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(ptsBefore, p.Points.Count);
        Assert.Equal(facesBefore, p.Faces.Count);
        Assert.True(p.HasPaintTexture);
        Assert.Equal(pngBefore, p.PaintPng);

        // Passing force succeeds and cleanly clears the paint texture
        s.Run(withForce);
        Assert.False(p.HasPaintTexture);
        Assert.Null(p.FaceUvs);
        Assert.Null(p.PaintPng);
        Assert.Null(p.PaintPixels);
    }

    [Fact]
    public void SculptMaskAndActiveShapeKeySurviveSaveReloadAndUndo()
    {
        // 1) Mask & ActiveShapeKey survive Scene.Read(scene.Pack())
        var p = Prop.Primitive("Sphere");
        p.Subdivide();
        var mask = p.EnsureMask();
        for (int i = 0; i < p.Points.Count; i++)
            mask[i] = p.Points[i].Y > 0f ? 0.85f : 0f;
        p.AddShapeKey("Smile");
        p.ActiveShapeKey = "Smile";

        var scene = new Scene { Model = "Empty" };
        scene.Props.Add(p);
        var reloaded = Scene.Read(scene.Pack());
        var rp = Assert.Single(reloaded.Props);
        Assert.NotNull(rp.Mask);
        Assert.Equal(mask, rp.Mask);
        Assert.Equal("Smile", rp.ActiveShapeKey);

        // 2) Loading a file whose Mask length doesn't match Points.Count drops Mask cleanly
        rp.Mask = [0.5f, 0.5f];
        var cleaned = Scene.Read(reloaded.Pack());
        Assert.Null(Assert.Single(cleaned.Props).Mask);

        // 3) Session-level undo: paint mask -> sculpt dab -> undo preserves mask & active shape key!
        var session = new Session();
        session.Run("new Empty");
        session.Run("prop sphere");
        session.Run("shapekey-add Puff");
        session.Run("sculpt-dab Mask 0 0.14 0.10 0.16 1.0");
        var sp = Assert.Single(session.Scene.Props);
        Assert.NotNull(sp.Mask);
        float[] maskAfterPaint = sp.Mask!.ToArray();
        Assert.Contains(maskAfterPaint, m => m > 0.1f);
        Assert.Equal("Puff", sp.ActiveShapeKey);

        session.Run("sculpt-dab Inflate 0 -0.10 0.14 0.16 0.8");
        var spAfterDab = Assert.Single(session.Scene.Props);
        Assert.Contains(spAfterDab.ShapeKeys!["Puff"], d => d.Length() > 1e-4f);

        // Undo the sculpt dab: mask must equal state before dab, and ActiveShapeKey must still be "Puff"!
        session.Run("undo");
        var spAfterUndo1 = Assert.Single(session.Scene.Props);
        Assert.Equal(maskAfterPaint, spAfterUndo1.Mask);
        Assert.Equal("Puff", spAfterUndo1.ActiveShapeKey);
        Assert.All(spAfterUndo1.ShapeKeys!["Puff"], d => Assert.Equal(V.Zero, d));

        // Undo the mask dab itself: mask is back to null/empty!
        session.Run("undo");
        var spAfterUndo2 = Assert.Single(session.Scene.Props);
        Assert.Null(spAfterUndo2.Mask);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnimatedPropShapeKeysExportWeightsChannelInBothGlbPaths(bool proceduralGrouped)
    {
        var rig = proceduralGrouped ? CharacterBuilder.BuildByName("celeste") : new Rig("Empty");
        var scene = new Scene
        {
            Model = "Empty",
            Recipe = proceduralGrouped ? "celeste" : null,
            End = 24
        };

        // Animated prop with 2 shape keys (KeyA animated 0 -> 1 over 24 frames, KeyB static 0)
        var animProp = Prop.Primitive("Cube");
        animProp.Name = "AnimatedProp";
        var aArr = animProp.AddShapeKey("KeyA");
        var bArr = animProp.AddShapeKey("KeyB");
        aArr[0] = new V(0f, 0.08f, 0f);
        bArr[1] = new V(0.05f, 0f, 0f);
        scene.Props.Add(animProp);

        // Unanimated prop with 2 shape keys (neither key changes across frames -> must NOT emit weights channel)
        var staticProp = Prop.Primitive("Cube");
        staticProp.Name = "StaticProp";
        staticProp.AddShapeKey("IdleA")[0] = new V(0f, 0.04f, 0f);
        staticProp.AddShapeKey("IdleB")[1] = new V(0.04f, 0f, 0f);
        scene.Props.Add(staticProp);

        scene.Values[Prop.ShapeKeyParam(animProp.Id, "KeyA")] = 0f;
        scene.Values[Prop.ShapeKeyParam(animProp.Id, "KeyB")] = 0f;
        scene.Values[Prop.ShapeKeyParam(staticProp.Id, "IdleA")] = 0.3f;
        scene.Key(0);

        scene.Values[Prop.ShapeKeyParam(animProp.Id, "KeyA")] = 1f;
        scene.Key(24);
        scene.Seek(0);
        rig.Update(scene);

        byte[] glb = Export.Glb(scene, rig, ExportProfiles.Neutral, groupMaterials: proceduralGrouped);
        var gltf = ParseGlbJson(glb);

        var nodes = gltf["nodes"]!.AsArray();
        int animNode = -1, staticNode = -1;
        for (int i = 0; i < nodes.Count; i++)
        {
            string? n = nodes[i]?["name"]?.ToString();
            if (n == "AnimatedProp") animNode = i;
            if (n == "StaticProp") staticNode = i;
        }
        Assert.True(animNode >= 0 && staticNode >= 0);

        var anims = gltf["animations"]!.AsArray();
        var channels = anims[0]!["channels"]!.AsArray();
        var samplers = anims[0]!["samplers"]!.AsArray();
        var accessors = gltf["accessors"]!.AsArray();

        var animWeightChannel = channels.FirstOrDefault(ch =>
            ch!["target"]!["node"]!.GetValue<int>() == animNode &&
            ch["target"]!["path"]!.ToString() == "weights");
        Assert.NotNull(animWeightChannel);

        int samplerIdx = animWeightChannel!["sampler"]!.GetValue<int>();
        int outputAcc = samplers[samplerIdx]!["output"]!.GetValue<int>();
        int count = accessors[outputAcc]!["count"]!.GetValue<int>();
        Assert.Equal((scene.End + 1) * 2, count); // 25 frames x 2 shape keys = 50 scalars!

        // Static prop must NOT get a weights animation channel
        bool staticHasChannel = channels.Any(ch =>
            ch!["target"]!["node"]!.GetValue<int>() == staticNode &&
            ch["target"]!["path"]!.ToString() == "weights");
        Assert.False(staticHasChannel);
    }

    static JsonNode ParseGlbJson(byte[] glb)
    {
        int jsonLen = BitConverter.ToInt32(glb, 12);
        string json = Encoding.UTF8.GetString(glb, 20, jsonLen);
        return JsonNode.Parse(json)!;
    }
}
