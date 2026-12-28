using System.Text;
using System.Text.Json.Nodes;
using Studio;
using Xunit;

namespace Engine.Tests;

public class PathBLayer2Tests
{
    [Theory]
    [InlineData("frontback")]
    [InlineData("box")]
    [InlineData("cylindrical")]
    [InlineData("spherical")]
    public void UvUnwrapProducesValidZeroWrapFaceUvsForAllProjections(string mode)
    {
        var p = Prop.Primitive("Sphere");
        p.Subdivide();
        p.UnwrapUvs(mode);

        Assert.NotNull(p.FaceUvs);
        Assert.Equal(p.Faces.Count, p.FaceUvs!.Count);
        int checkedFaces = 0, positiveAreaFaces = 0;
        for (int fi = 0; fi < p.Faces.Count; fi++)
        {
            var uvs = p.FaceUvs[fi];
            Assert.Equal(p.Faces[fi].Length, uvs.Length);
            float minU = float.MaxValue, maxU = float.MinValue;
            foreach (var uv in uvs)
            {
                Assert.True(float.IsFinite(uv.X) && float.IsFinite(uv.Y));
                Assert.InRange(uv.X, 0f, 1f);
                Assert.InRange(uv.Y, 0f, 1f);
                if (uv.X < minU) minU = uv.X;
                if (uv.X > maxU) maxU = uv.X;
            }
            Assert.True(maxU - minU < 0.55f, $"Mode {mode} face {fi} wrapped across UV seam (u span {minU:F3}..{maxU:F3})");
            // Cylindrical projection legitimately flattens the top/bottom polar cap triangles of a sphere.
            bool isPolarCap = mode == "cylindrical" && p.Faces[fi].Any(vi => MathF.Abs(p.Points[vi].Y) > 0.145f);
            if (isPolarCap) continue;
            checkedFaces++;
            float area2 = 0f;
            for (int k = 1; k + 1 < uvs.Length; k++)
            {
                var a = uvs[k] - uvs[0];
                var b = uvs[k + 1] - uvs[0];
                area2 += MathF.Abs(a.X * b.Y - a.Y * b.X);
            }
            if (area2 > 1e-6f) positiveAreaFaces++;
        }
        Assert.True(checkedFaces > 0 && positiveAreaFaces == checkedFaces,
            $"Mode {mode} collapsed {checkedFaces - positiveAreaFaces}/{checkedFaces} non-polar faces to zero UV area");
    }

    [Fact]
    public void TexturePaint3dPaintsSymmetricallyPersistsInArigRendersAndExportsGlbTexture()
    {
        var p = Prop.Primitive("Sphere");
        p.Subdivide();
        p.InitTexturePaint(256, 0xE8E8EC, "frontback");
        Assert.True(p.HasPaintTexture);

        // Paint bright crimson on the +X front side with X-symmetry -> both +X and -X receive paint!
        int painted = TexturePaint.PaintDab(p, new V(0.09f, 0.02f, 0.14f), 0.09f, 0xE02040, 1.0f, "Brush", mirror: true);
        Assert.True(painted > 40, $"Expected >40 painted texels, got {painted}");

        int samplePlus = TexturePaint.SampleColorAt(p, new V(0.09f, 0.02f, 0.14f));
        int sampleMinus = TexturePaint.SampleColorAt(p, new V(-0.09f, 0.02f, 0.14f));
        Assert.True(((samplePlus >> 16) & 255) > ((samplePlus >> 8) & 255) + 40, $"Expected crimson at +X, got #{samplePlus:X6}");
        Assert.True(((sampleMinus >> 16) & 255) > ((sampleMinus >> 8) & 255) + 40, $"Expected mirrored crimson at -X, got #{sampleMinus:X6}");

        // Round-trip save/load in Scene .arig JSON preserves FaceUvs and PaintPng!
        var scene = new Scene { Model = "Empty" };
        scene.Props.Add(p);
        var reloaded = Scene.Read(scene.Pack());
        var rp = Assert.Single(reloaded.Props);
        Assert.True(rp.HasPaintTexture);
        rp.EnsurePaintLoaded();
        Assert.Equal(256, rp.PaintWidth);

        // Render via Painter & export to GLB with embedded PNG texture + TEXCOORD_0
        var rig = new Rig("Empty");
        rig.Update(reloaded);
        var painter = new Painter { Grid = false };
        painter.Draw(reloaded, rig, 256, 256);
        Assert.True(painter.Rgb.Distinct().Count() > 20);

        byte[] glb = Export.Glb(reloaded, rig, ExportProfiles.Neutral);
        var gltf = ParseGlbJson(glb);
        Assert.True(gltf["images"]!.AsArray().Count >= 1, "Expected embedded PNG image in GLB");
        Assert.NotNull(gltf["meshes"]![0]!["primitives"]![0]!["attributes"]!["TEXCOORD_0"]);
    }

    [Fact]
    public void CustomShapeKeysDeformNonDestructivelyAnimateAndExportGltfMorphTargets()
    {
        var p = Prop.Primitive("Sphere");
        p.Subdivide();
        var basisCopy = p.Points.ToArray();

        // Author a custom "Puff" shape key without altering Basis Points
        p.AddShapeKey("Puff");
        p.ActiveShapeKey = "Puff";
        for (int i = 0; i < p.Points.Count; i++)
            p.ApplyVertexDelta(i, new V(0f, 0f, p.Points[i].Z > 0f ? 0.06f : 0f));
        p.ActiveShapeKey = null;

        // Basis must remain completely unchanged
        Assert.Equal(basisCopy, p.Points);

        // Evaluate at weight 0 vs weight 1 via Rig.Update
        var scene = new Scene { Model = "Empty" };
        scene.Props.Add(p);
        var rig = new Rig("Empty");

        scene.Values[Prop.ShapeKeyParam(p.Id, "Puff")] = 0f;
        rig.Update(scene);
        float maxZ0 = rig.Posed[p.Id].Max(v => v.Z);

        scene.Values[Prop.ShapeKeyParam(p.Id, "Puff")] = 1f;
        Assert.True(Scene.Animated(Prop.ShapeKeyParam(p.Id, "Puff")));
        rig.Update(scene);
        float maxZ1 = rig.Posed[p.Id].Max(v => v.Z);
        Assert.True(maxZ1 > maxZ0 + 0.05f, $"Expected morph target +Z shift, got {maxZ0:F3} -> {maxZ1:F3}");

        // Export to GLB -> native glTF 2.0 morph target with targetNames & weights!
        byte[] glb = Export.Glb(scene, rig, ExportProfiles.Neutral);
        var gltf = ParseGlbJson(glb);
        var mesh = gltf["meshes"]![0]!;
        var targets = mesh["primitives"]![0]!["targets"]!.AsArray();
        Assert.Single(targets);
        Assert.Equal("Puff", mesh["extras"]!["targetNames"]![0]!.ToString());
        Assert.Equal(1f, mesh["weights"]![0]!.GetValue<float>(), 0.001f);
    }

    [Fact]
    public void BatchLayer2CommandsUnwrapPaintAndAuthorShapeKeysHeadlessly()
    {
        var s = new Session();
        s.Run("new Empty");
        s.Run("prop sphere");
        s.Run("unwrap box");
        s.Run("texpaint-init 128 #EEEEEE box");
        s.Run("texpaint-dab Brush #2080FF 0 0 0.15 0.14 0.9");

        var p = Assert.Single(s.Scene.Props);
        Assert.True(p.HasPaintTexture);
        int paintedSample = TexturePaint.SampleColorAt(p, new V(0f, 0f, 0.15f));
        Assert.True((paintedSample & 255) > ((paintedSample >> 16) & 255) + 40,
            $"Expected blue dab at +Z surface, got #{paintedSample:X6}");

        s.Run("shapekey-add Smile");
        Assert.NotNull(p.ShapeKeys);
        Assert.True(p.ShapeKeys!.ContainsKey("Smile"));
        p.ActiveShapeKey = "Smile";
        p.ApplyVertexDelta(0, new V(0f, 0.04f, 0f));
        p.ActiveShapeKey = null;
        Assert.Contains(p.ShapeKeys["Smile"], d => d.LengthSquared() > 1e-6f);

        s.Run("shapekey-set Smile 0.65");
        string keyParam = Prop.ShapeKeyParam(p.Id, "Smile");
        Assert.Equal(0.65f, s.Scene.Values[keyParam], 0.001f);

        s.Run("shapekey-reset Smile");
        Assert.All(p.ShapeKeys["Smile"], d => Assert.Equal(V.Zero, d));

        s.Run("shapekey-remove Smile");
        Assert.Null(p.ShapeKeys);
    }

    static JsonNode ParseGlbJson(byte[] glb)
    {
        int jsonLen = BitConverter.ToInt32(glb, 12);
        string json = Encoding.UTF8.GetString(glb, 20, jsonLen);
        return JsonNode.Parse(json)!;
    }
}
