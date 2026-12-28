using System.Runtime.InteropServices;

namespace Studio.Tests;

[Trait("Category", "Slow")]
public class PortraitExportTests
{
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void PortraitStaysOnFrontAndOnlySplitsSmoothSeams(bool smooth, bool headOnly)
    {
        var figure = new Figure();
        var p = figure.Create(headOnly);
        p.Smooth = smooth;
        var scene = new Scene { Model = "Empty", Props = [p, Prop.Primitive("Cube")] };
        scene.Colors[p.Id] = "CFA681";
        var rig = new Rig("Empty");
        if (!headOnly)
        {
            scene.Joints = figure.Skeleton();
            rig.Update(scene);
            p.Skin = figure.Bind(p, rig);
            scene.Key(0);
            scene.Values["r/head/y"] = 35;
            scene.Key(12);
        }
        rig.Update(scene);
        var portrait = p.PortraitSurface(0xCFA681)!;
        Assert.NotNull(portrait);
        var profile = headOnly ? ExportProfiles.Neutral : smooth ? ExportProfiles.Unreal : ExportProfiles.Unity;
        byte[] glb = Export.Glb(scene, rig, profile);
        var g = Mesh.GltfJson(glb);
        if (!headOnly)
            Assert.Contains(g["nodes"]!.AsArray(), n => n!["name"]!.ToString() == profile.Name("leftUpperLeg"));
        int bin = 28 + BitConverter.ToInt32(glb, 12);
        Assert.Equal(0, glb.Length % 4);
        foreach (var view in g["bufferViews"]!.AsArray())
            Assert.Equal(0, Rig.Index(view!["byteOffset"]) % 4);
        ReadOnlySpan<byte> View(JsonNode? index)
        {
            var v = g["bufferViews"]![Rig.Index(index)]!;
            return glb.AsSpan(bin + Rig.Index(v["byteOffset"]), Rig.Index(v["byteLength"]));
        }
        T[] Read<T>(JsonNode? index) where T : struct =>
            MemoryMarshal.Cast<byte, T>(View(g["accessors"]![Rig.Index(index)]!["bufferView"])).ToArray();

        var prim = g["meshes"]![0]!["primitives"]![0]!;
        var attrs = prim["attributes"]!;
        var mat = g["materials"]![Rig.Index(prim["material"])]!["pbrMetallicRoughness"]!;
        Assert.Equal(new float[] { 1, 1, 1, 1 }, Rig.ArrayOf(mat["baseColorFactor"]));
        var tex = g["textures"]![Rig.Index(mat["baseColorTexture"]!["index"])]!;
        var image = g["images"]![Rig.Index(tex["source"])]!;
        Assert.Equal("image/png", image["mimeType"]!.ToString());
        var (pixels, width, height) = Png.Read(View(image["bufferView"]));
        Assert.Equal((portrait.W, portrait.H), (width, height));
        Assert.True(pixels.Select(value => value & 0xffffff).SequenceEqual(portrait.Pixels!));
        Assert.Null(g["meshes"]![1]!["primitives"]![0]!["attributes"]!["TEXCOORD_0"]);

        var indices = Read<int>(prim["indices"]);
        var positions = Read<V>(attrs["POSITION"]);
        var normals = Read<V>(attrs["NORMAL"]);
        var uv = Read<Vector2>(attrs["TEXCOORD_0"]);
        var joints = headOnly ? null : Read<ushort>(attrs["JOINTS_0"]);
        var weights = headOnly ? null : Read<Vector4>(attrs["WEIGHTS_0"]);
        var expectedNormals = p.Normals(p.Points);
        var unique = new HashSet<(int, Vector2)>();
        int cursor = 0;
        for (int i = 0; i < p.Faces.Count; i++)
        {
            var face = p.Faces[i];
            bool front = p.PortraitFront(face);
            foreach (var (a, b, c) in Polygon.Triangles(p, i))
            foreach (int corner in new[] { a, b, c })
            {
                int j = face[corner], k = indices[cursor++];
                var expected = front ? portrait.Uv[j] : Vector2.Zero;
                unique.Add((j, expected));
                Assert.Equal(expected, uv[k]);
                Assert.Equal(p.Points[j], positions[k]);
                if (smooth) Assert.Equal(expectedNormals[j], normals[k]);
                if (p.Skin == null) continue;
                var w = p.Skin.Weights[j];
                // Export writes each joint once, strongest first, so compare joint by joint.
                var mix = w.ToMix();
                var written = Enumerable.Range(0, 4).Where(n => weights![k][n] > 0).ToDictionary(n => (int)joints![4 * k + n], n => weights![k][n]);
                Assert.Equal(mix.Keys.Order(), written.Keys.Order());
                foreach (var (joint, share) in mix) Assert.Equal(share, written[joint], .000001f);
            }
        }
        Assert.Equal(indices.Length, cursor);
        Assert.Equal(smooth ? unique.Count : p.Faces.Sum(f => f.Length), positions.Length);
        Assert.Contains(Vector2.Zero, uv);
        Assert.Contains(uv, v => v != Vector2.Zero);
    }
}
