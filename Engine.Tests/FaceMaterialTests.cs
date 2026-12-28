namespace Studio.Tests;

[Trait("Category", "Slow")]
public class FaceMaterialTests
{
    static string Mode(JsonNode material) => material["alphaMode"]?.ToString() ?? "OPAQUE";

    static ReadOnlySpan<byte> View(byte[] glb, JsonNode g, JsonNode index)
    {
        var view = g["bufferViews"]![index.GetValue<int>()]!;
        int start = 28 + BitConverter.ToInt32(glb, 12) + (view["byteOffset"]?.GetValue<int>() ?? 0);
        return glb.AsSpan(start, view["byteLength"]!.GetValue<int>());
    }

    static int[] Pixels(byte[] glb, JsonNode g, JsonNode material)
    {
        int texture = material["pbrMetallicRoughness"]!["baseColorTexture"]!["index"]!.GetValue<int>();
        int image = g["textures"]![texture]!["source"]!.GetValue<int>();
        return Png.Read(View(glb, g, g["images"]![image]!["bufferView"]!)).pixels;
    }

    // Inspect the serialized joint/weight pairs, after atlas merging and welding.
    static void CheckWeights(byte[] glb, JsonNode g)
    {
        int checkedPoints = 0;
        foreach (var mesh in g["meshes"]!.AsArray())
        foreach (var primitive in mesh!["primitives"]!.AsArray())
        {
            var attrs = primitive!["attributes"]!;
            if (attrs["JOINTS_0"] == null) continue;
            ReadOnlySpan<byte> Data(string key)
            {
                var accessor = g["accessors"]![attrs[key]!.GetValue<int>()]!;
                return View(glb, g, accessor["bufferView"]!).Slice(accessor["byteOffset"]?.GetValue<int>() ?? 0);
            }
            var joints = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ushort>(Data("JOINTS_0"));
            var weights = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(Data("WEIGHTS_0"));
            Assert.Equal(joints.Length, weights.Length);
            for (int i = 0; i < joints.Length; i += 4)
            {
                float total = 0;
                for (int k = i; k < i + 4; k++)
                {
                    if (weights[k] == 0) Assert.Equal(0, joints[k]);
                    else
                    {
                        Assert.True(weights[k] > 0);
                        for (int j = i; j < k; j++)
                            Assert.True(weights[j] == 0 || joints[j] != joints[k]);
                    }
                    total += weights[k];
                }
                Assert.InRange(total, .99999f, 1.00001f);
                checkedPoints++;
            }
        }
        Assert.True(checkedPoints > 1000);
    }

    [Theory]
    [InlineData("celeste", "unreal")]
    [InlineData("vesper", "unity")]
    [InlineData("celeste", "neutral")]
    public void GroupedRecipeKeepsSoftDetailsCutoutsAndAnimatedSkin(string recipe, string profile)
    {
        var rig = CharacterBuilder.BuildByName(recipe);
        var scene = new Scene { Model = "Empty", Recipe = recipe, End = 2 };
        scene.Key(0);
        scene.Values["f/EYE_Close"] = 1;
        scene.Values["f/ALL_Joy"] = .5f;
        scene.Key(2);
        byte[] glb = Export.Glb(scene, rig, ExportProfiles.Find(profile), groupMaterials: true);
        var g = Mesh.GltfJson(glb);
        CheckWeights(glb, g);
        var materials = g["materials"]!.AsArray();
        Assert.InRange(materials.Count, 3, 10);
        var meshes = g["meshes"]!.AsArray();
        var face = Assert.Single(meshes, m => m!["extras"]?["targetNames"] != null)!;
        var names = face["extras"]!["targetNames"]!.AsArray().Select(n => n!.ToString()).ToArray();
        Assert.Equal(56, names.Length);
        Assert.Equal(rig.Expressions, names);

        // Unreal gets the face in the same mesh as the body, after the body's own parts.
        var primitives = face["primitives"]!.AsArray().ToArray();
        Assert.Equal(profile == "unreal", primitives.Length > 3);
        primitives = primitives[^3..];
        JsonNode Material(JsonNode p) => materials[p["material"]!.GetValue<int>()]!;
        var byMode = primitives.ToDictionary(p => Mode(Material(p!)), p => p!);
        Assert.Equal(3, byMode.Count);
        foreach (var p in primitives)
            Assert.Equal(names.Length, p!["targets"]!.AsArray().Count);

        // Count the triangles on the animated mesh, even when skin shares the body atlas.
        int IndexCount(string mode) => g["accessors"]![byMode[mode]["indices"]!.GetValue<int>()]!["count"]!.GetValue<int>();
        var parts = rig.Parts.Where(p => p.MaterialGroup == "Face").ToArray();
        Assert.Equal(parts.Single(p => p.Name == "face_skin").Indices.Length, IndexCount("OPAQUE"));
        Assert.Equal(parts.Where(p => p.Alpha == "BLEND").Sum(p => p.Indices.Length), IndexCount("BLEND"));
        Assert.Equal(parts.Sum(p => p.Indices.Length), byMode.Keys.Sum(IndexCount));
        // The soft layer must actually move on a blink, even with sparse target storage.
        int blink = Array.IndexOf(names, "EYE_Close");
        int delta = byMode["BLEND"]["targets"]![blink]!["POSITION"]!.GetValue<int>();
        var movement = g["accessors"]![delta]!;
        Assert.True(movement["min"]![1]!.GetValue<float>() < 0 || movement["max"]![1]!.GetValue<float>() > 0);

        var soft = Material(byMode["BLEND"]);
        Assert.Null(soft["alphaCutoff"]);
        Assert.Null(soft["emissiveFactor"]);
        Assert.Contains(Pixels(glb, g, soft), pixel => (pixel >>> 24) is > 0 and < 255);
        Assert.Equal(.5f, Material(byMode["MASK"])["alphaCutoff"]!.GetValue<float>());

        var animation = Assert.Single(g["animations"]!.AsArray())!;
        var weights = Assert.Single(animation["channels"]!.AsArray(), c => c!["target"]!["path"]!.ToString() == "weights")!;
        int node = weights["target"]!["node"]!.GetValue<int>();
        Assert.Equal(meshes.IndexOf(face), g["nodes"]![node]!["mesh"]!.GetValue<int>());
        var sampler = animation["samplers"]![weights["sampler"]!.GetValue<int>()]!;
        var output = g["accessors"]![sampler["output"]!.GetValue<int>()]!;
        var values = View(glb, g, output["bufferView"]!).Slice(output["byteOffset"]?.GetValue<int>() ?? 0);
        Assert.Equal(3 * names.Length, output["count"]!.GetValue<int>());
        for (int frame = 0; frame <= 2; frame++)
        {
            scene.Seek(frame);
            var expected = rig.Face(scene);
            for (int i = 0; i < names.Length; i++)
                Assert.Equal(expected[i], BitConverter.ToSingle(values.Slice(4 * (frame * names.Length + i))));
        }
    }

    static Surface Triangle(string name, string mode) => new()
    {
        Name = name, MaterialGroup = "Face", Alpha = mode, Cutoff = .72f,
        Vertices = [V.Zero, V.UnitX, V.UnitY], Normals = [V.UnitZ, V.UnitZ, V.UnitZ],
        Indices = [0, 1, 2], Uv = [Vector2.Zero, Vector2.UnitX, Vector2.UnitY],
        W = 2, H = 1, Pixels = [0x40ffffff, unchecked((int)0xffffffff)]
    };

    [Theory]
    [InlineData("OPAQUE")]
    [InlineData("MASK")]
    [InlineData("BLEND")]
    public void CompatibleSurfacesKeepOneFaceMaterial(string mode)
    {
        var rig = new Rig("Empty") { Procedural = true };
        rig.Parts.AddRange([Triangle("face_a", mode), Triangle("face_b", mode)]);
        var g = Mesh.GltfJson(Export.Glb(new Scene { Model = "Empty" }, rig, groupMaterials: true));
        var mat = Assert.Single(g["materials"]!.AsArray())!;
        Assert.Equal("Face", mat["name"]!.ToString());
        Assert.Equal(mode, Mode(mat));
        if (mode == "MASK") Assert.Equal(.72f, mat["alphaCutoff"]!.GetValue<float>());
    }

    [Theory]
    [InlineData("MASK")]
    [InlineData("OPAQUE")]
    public void SoftDetailsOnlyAddOneMaterialToASimpleFace(string mode)
    {
        var rig = new Rig("Empty") { Procedural = true };
        rig.Parts.AddRange([Triangle("face_detail", mode), Triangle("face_brow", "BLEND"), Triangle("face_lash", "BLEND")]);
        var g = Mesh.GltfJson(Export.Glb(new Scene { Model = "Empty" }, rig, groupMaterials: true));
        var modes = g["materials"]!.AsArray().Select(m => Mode(m!)).ToArray();
        Assert.Equal(2, modes.Length);
        Assert.Contains(mode, modes);
        Assert.Contains("BLEND", modes);
    }

    [Fact]
    public void FaceWithoutBodyKeepsOpaqueSkinAndBakesSoftOpacityOnce()
    {
        var rig = new Rig("Empty") { Procedural = true };
        var lash = Triangle("face_lash", "BLEND");
        lash.Style = new MaterialStyle { Opacity = .5f };
        rig.Parts.AddRange([lash, Triangle("face_skin", "OPAQUE"), Triangle("face_eye_iris", "MASK")]);
        byte[] glb = Export.Glb(new Scene { Model = "Empty" }, rig, groupMaterials: true);
        var g = Mesh.GltfJson(glb);
        var mats = g["materials"]!.AsArray().ToDictionary(m => Mode(m!), m => m!);
        Assert.Equal(.72f, mats["MASK"]["alphaCutoff"]!.GetValue<float>());
        Assert.Equal(new[] { 255, 255 }, Pixels(glb, g, mats["OPAQUE"]).Select(px => px >>> 24));
        Assert.Equal(new[] { 64, 255 }, Pixels(glb, g, mats["MASK"]).Select(px => px >>> 24));
        Assert.Equal(new[] { 32, 128 }, Pixels(glb, g, mats["BLEND"]).Select(px => px >>> 24));
        Assert.Equal(1f, mats["BLEND"]["pbrMetallicRoughness"]!["baseColorFactor"]![3]!.GetValue<float>());
    }
}
