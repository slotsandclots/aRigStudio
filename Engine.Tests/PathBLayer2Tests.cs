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
        for (int fi = 0; fi < p.Faces.Count; fi++)
        {
            Assert.Equal(p.Faces[fi].Length, p.FaceUvs[fi].Length);
            foreach (var uv in p.FaceUvs[fi])
            {
                Assert.True(float.IsFinite(uv.X) && float.IsFinite(uv.Y));
                Assert.InRange(uv.X, 0f, 1f);
                Assert.InRange(uv.Y, 0f, 1f);
            }
        }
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
        s.Run("texpaint-dab Brush #2080FF 0 0 0.18 0.14 0.9");
        s.Run("shapekey-add Smile");
        s.Run("shapekey-set Smile 0.65");
        s.Run("shapekey-reset Smile");
        s.Run("shapekey-remove Smile");

        var p = Assert.Single(s.Scene.Props);
        Assert.True(p.HasPaintTexture);
        Assert.Null(p.ShapeKeys);
    }

    static JsonNode ParseGlbJson(byte[] glb)
    {
        int jsonLen = BitConverter.ToInt32(glb, 12);
        string json = Encoding.UTF8.GetString(glb, 20, jsonLen);
        return JsonNode.Parse(json)!;
    }
}
