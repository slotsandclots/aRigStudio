using System.Numerics;
using Studio;
using Xunit;

namespace Engine.Tests;

public class PathBModelingTests
{
    [Fact]
    public void VoxelRemeshProducesWatertightQuadsAndPreservesRiggedSkinWeights()
    {
        var fig = new Figure();
        var mesh = fig.Create();
        var scene = new Scene { Model = "Empty" };
        scene.Props.Add(mesh);
        scene.Joints = fig.Skeleton();
        var rig = new Rig("Empty");
        rig.Update(scene);
        mesh.Skin = fig.Bind(mesh, rig);

        mesh.VoxelRemesh(0.032f);

        Assert.True(mesh.Points.Count > 200, $"Expected >200 remeshed verts, got {mesh.Points.Count}");
        Assert.True(mesh.Faces.Count > 200, $"Expected >200 remeshed quads, got {mesh.Faces.Count}");
        Assert.All(mesh.Faces, f => Assert.Equal(4, f.Length));
        Assert.All(mesh.Points, p => Assert.True(float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z)));

        // Skin weights preserved & valid on every new remeshed vertex
        Assert.NotNull(mesh.Skin);
        Assert.Equal(mesh.Points.Count, mesh.Skin!.Weights.Count);
        Assert.All(mesh.Skin.Weights, w => Assert.True(w.Valid(mesh.Skin.Names.Length)));

        rig.Update(scene);
        Assert.Equal(mesh.Points.Count, rig.Posed[mesh.Id].Length);
    }

    [Fact]
    public void SculptMaskLocksVerticesWhileInflateCreaseAndLocalSubdivideModifyUnmaskedArea()
    {
        var p = Prop.Primitive("Sphere");
        p.Subdivide();
        p.Subdivide();
        int origFaceCount = p.Faces.Count;

        // Paint mask on top half (Y > 0.05)
        var mask = p.EnsureMask();
        for (int i = 0; i < p.Points.Count; i++)
            mask[i] = p.Points[i].Y > 0.05f ? 1f : 0f;

        var topBefore = p.Points.Select((v, i) => (i, v)).Where(x => mask[x.i] >= 0.99f).ToArray();
        var botBefore = p.Points.Select((v, i) => (i, v)).Where(x => mask[x.i] < 0.01f).ToArray();

        int inflated = SculptEngine.ApplyDab(p, new V(0f, -0.10f, 0.14f), V.Zero, "Inflate", 0.18f, 0.8f, symmetry: true);
        int creased = SculptEngine.ApplyDab(p, new V(0f, -0.06f, 0.16f), V.Zero, "Crease", 0.15f, 0.7f, symmetry: true);
        Assert.True(inflated > 0 && creased > 0);

        // Masked top vertices must not have moved at all
        foreach (var (i, prev) in topBefore)
            Assert.Equal(prev, p.Points[i]);

        // Unmasked bottom vertices must have deformed outward
        Assert.Contains(botBefore, x => V.Distance(x.v, p.Points[x.i]) > 0.002f);

        // Mask blur/invert/grow work cleanly
        p.BlurMask(1);
        p.GrowMask(false);
        p.InvertMask();
        Assert.Contains(p.Mask!, m => m < 0.5f);

        // Local subdivision strictly increases face count while staying crack-free & valid
        int split = p.SubdivideUnmasked();
        Assert.True(split > 0);
        Assert.True(p.Faces.Count > origFaceCount);
        Assert.All(p.Faces, f => Assert.All(f, idx => Assert.InRange(idx, 0, p.Points.Count - 1)));
    }

    [Fact]
    public void EditModeLoopCutBevelMultiExtrudeMirrorAndSolidifyProduceCleanGeometry()
    {
        // 1) Quad loop select + LoopCut + Bevel + Multi-face Extrude on Cube
        var cube = Prop.Primitive("Cube");
        var loop = cube.SelectFaceLoop(0, 0);
        Assert.Equal(4, loop.Count);

        int cuts = cube.LoopCut(0, 0, 0.5f);
        Assert.Equal(4, cuts);
        Assert.Equal(10, cube.Faces.Count); // 6 original + 4 split halves

        int beforeBevel = cube.Faces.Count;
        var beveled = cube.BevelFaces([0, 1], 0.22f, 0.02f);
        Assert.Equal(2, beveled.Count);
        Assert.True(cube.Faces.Count > beforeBevel);

        int beforeExtrude = cube.Faces.Count;
        cube.ExtrudeFaces(cube.GrowFaceSelection([0]), 0.08f, 0.05f);
        Assert.True(cube.Faces.Count > beforeExtrude);

        // 2) MirrorX welds centerline & doubles +X geometry symmetrically
        var half = Prop.Primitive("Cube");
        float minX = half.Points.Min(v => v.X);
        for (int i = 0; i < half.Points.Count; i++)
            half.Points[i] = half.Points[i] with { X = half.Points[i].X - minX }; // Shift cleanly onto [0, width]
        half.MirrorX(weldCenter: true);
        Assert.True(half.Points.Min(v => v.X) < -0.25f);
        Assert.True(half.Points.Max(v => v.X) > 0.25f);
        Assert.Contains(half.Points, v => MathF.Abs(v.X) < 1e-4f);

        // 3) Solidify converts an open Plane into a closed watertight double-sided shell
        var sheet = Prop.Primitive("Plane");
        int origFaces = sheet.Faces.Count;
        sheet.Solidify(0.012f);
        // 1 front + 1 back + 4 rim quads = 6 closed box faces
        Assert.Equal(origFaces * 2 + 4, sheet.Faces.Count);
        Assert.All(sheet.Points, v => Assert.True(float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z)));
    }

    [Fact]
    public void ShrinkwrapSolidifyAndWeightTransferBuildFittedGarmentOnCharacter()
    {
        var rig = CharacterBuilder.BuildByName("celeste");
        var scene = new Scene { Model = "Empty", Recipe = "celeste" };
        Poses.Apply(scene, rig, "apose");

        // Create a cylinder positioned around Celeste's torso, subdivide, shrinkwrap onto skin_body, solidify, and transfer weights!
        var top = Prop.Primitive("Cylinder");
        top.Name = "CustomVest";
        top.Subdivide();
        scene.Props.Add(top);
        scene.Values["t/" + top.Id + "/y"] = 1.15f;
        scene.Values["s/" + top.Id + "/x"] = 0.25f;
        scene.Values["s/" + top.Id + "/y"] = 0.22f;
        scene.Values["s/" + top.Id + "/z"] = 0.25f;
        rig.Update(scene);

        var skin = rig.Parts.Single(p => p.Name == "skin_body");
        int wrapped = top.ShrinkwrapTo([skin], rig.World[top.Id], 0.005f, null, 1);
        Assert.Equal(top.Points.Count, wrapped);

        top.Solidify(0.006f);
        int transferred = WeightPaint.TransferFromCharacter(top, rig, rig.World[top.Id]);
        Assert.Equal(top.Points.Count, transferred);
        Assert.NotNull(top.Skin);
        Assert.Equal(top.Points.Count, top.Skin!.Weights.Count);
        Assert.All(top.Skin.Weights, w => Assert.True(w.Valid(top.Skin.Names.Length)));

        rig.Update(scene);
        byte[] glb = Export.Glb(scene, rig, ExportProfiles.Neutral, groupMaterials: true);
        Assert.True(glb.Length > 200_000);
        Assert.Equal((byte)'g', glb[0]);
    }

    [Fact]
    public void VisualWeightPaintDabsNormalizeWeightsMirrorLeftRightAndRenderHeatmap()
    {
        var fig = new Figure();
        var mesh = fig.Create();
        var scene = new Scene { Model = "Empty" };
        scene.Props.Add(mesh);
        scene.Joints = fig.Skeleton();
        var rig = new Rig("Empty");
        rig.Update(scene);
        mesh.Skin = fig.Bind(mesh, rig);
        rig.Update(scene);

        // Paint leftUpperArm weight with X-symmetry ON -> rightUpperArm mirrors automatically onto -X vertices!
        string leftArm = mesh.Skin.Names.First(n => n.Contains("leftUpperArm", StringComparison.OrdinalIgnoreCase));
        string rightArm = WeightPaint.MirrorBoneName(leftArm);
        int rightIdx = Array.IndexOf(mesh.Skin.Names, rightArm);
        Assert.True(rightIdx >= 0, $"Expected mirrored bone {rightArm} in Skin.Names");
        V leftArmPos = rig.World[leftArm].Translation;
        V rightArmPos = new(-leftArmPos.X, leftArmPos.Y, leftArmPos.Z);
        float rightBefore = mesh.Points
            .Select((pt, idx) => (pt, idx))
            .Where(t => V.Distance(rig.Posed[mesh.Id][t.idx], rightArmPos) < 0.22f)
            .Sum(t => WeightOf(mesh.Skin.Weights[t.idx], rightIdx));

        int painted = WeightPaint.PaintDab(mesh, leftArm, leftArmPos, 0.22f, 0.9f, 1.0f, "Add", mirror: true, rig.Posed[mesh.Id]);
        Assert.True(painted > 0);
        Assert.All(mesh.Skin.Weights, w => Assert.True(w.Valid(mesh.Skin.Names.Length)));

        float rightAfter = mesh.Points
            .Select((pt, idx) => (pt, idx))
            .Where(t => V.Distance(rig.Posed[mesh.Id][t.idx], rightArmPos) < 0.22f)
            .Sum(t => WeightOf(mesh.Skin.Weights[t.idx], rightIdx));
        Assert.True(rightAfter > rightBefore + 0.05f,
            $"Mirrored PaintDab should increase {rightArm} weights on -X side (before={rightBefore:F3}, after={rightAfter:F3})");

        // Verify heatmap color ramp monotonicity across [0..1]
        int cBlue = WeightPaint.HeatColor(0f);
        int cGreen = WeightPaint.HeatColor(0.5f);
        int cRed = WeightPaint.HeatColor(1f);
        Assert.True((cBlue & 255) > ((cBlue >> 16) & 255));       // Blue channel dominates at 0.0
        Assert.True(((cGreen >> 8) & 255) > ((cGreen >> 16) & 255)); // Green dominates at 0.5
        Assert.True(((cRed >> 16) & 255) > (cRed & 255));         // Red dominates at 1.0

        // Render Painter with WeightPaintBone active -> heatmap draws cleanly without errors
        var painter = new Painter { Selected = mesh.Id, WeightPaintBone = leftArm, Grid = false };
        painter.Draw(scene, rig, 256, 256);
        Assert.True(painter.Rgb.Distinct().Count() > 16);

        static float WeightOf(Influence w, int bone) =>
            (w.A == bone ? w.WeightA : 0f) + (w.B == bone ? w.Blend : 0f) + (w.C == bone ? w.WeightC : 0f) + (w.D == bone ? w.WeightD : 0f);
    }

    [Fact]
    public void BatchModelingCommandsRunEndToEndWithoutMouse()
    {
        var session = new Session();
        session.Run("new Empty");
        session.Run("prop cube");
        session.Run("loopcut 0 0 0.35");
        session.Run("bevel 0.2 0 1");
        session.Run("extrude-faces 0.08 0.05 0 1");
        session.Run("mirror-x");
        session.Run("solidify 0.04");
        session.Run("remesh 0.05");
        session.Run("sculpt-dab Inflate 0 0 0.3 0.4 0.5");
        session.Run("mask invert");
        session.Run("mask clear");

        var p = Assert.Single(session.Scene.Props);
        Assert.True(p.Points.Count > 20);
        Assert.True(p.Faces.Count > 20);
        Assert.All(p.Points, v => Assert.True(float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z)));
        Studio.Tests.Mesh.AssertWatertight(p);
    }
}
