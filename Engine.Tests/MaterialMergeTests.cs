using System.Runtime.InteropServices;
namespace Studio.Tests;

// Unreal and Unity exports gather a starter's many materials into a handful (MaterialMerge.cs).
public class MaterialMergeTests
{
    sealed class File
    {
        public byte[] Glb = [];
        public JsonNode Json = null!;
        public int BinStart;
        public JsonArray List(string name) => Json[name] as JsonArray ?? [];
        public ReadOnlySpan<byte> View(int view)
        {
            var v = List("bufferViews")[view]!;
            return Glb.AsSpan(BinStart + (v["byteOffset"]?.GetValue<int>() ?? 0), v["byteLength"]!.GetValue<int>());
        }
        public T[] Read<T>(JsonNode? accessor) where T : struct =>
            MemoryMarshal.Cast<byte, T>(View(List("accessors")[accessor!.GetValue<int>()]!["bufferView"]!.GetValue<int>())).ToArray();
        public IEnumerable<JsonNode> Primitives() => List("meshes").SelectMany(m => m!["primitives"]!.AsArray()).Select(p => p!);
    }

    static File Export(Scene scene, ExportProfile? profile)
    {
        var rig = new Rig(scene.Model);
        rig.Update(scene);
        byte[] glb = Studio.Export.Glb(scene, rig, profile);
        return new() { Glb = glb, Json = Mesh.GltfJson(glb), BinStart = 28 + BitConverter.ToInt32(glb, 12) };
    }

    static float Light(int c) { float v = c / 255f; return v < .04045f ? v / 12.92f : MathF.Pow((v + .055f) / 1.055f, 2.4f); }

    // The colour every point of the file ends up with: its material's colour times its texture
    // at that point, as light values, keyed by where the point is.
    static List<(V at, float r, float g, float b, float a)> Colours(File file)
    {
        var pictures = new Dictionary<int, (int[] pixels, int w, int h)>();
        var result = new List<(V, float, float, float, float)>();
        foreach (var p in file.Primitives())
        {
            var material = file.List("materials")[p["material"]!.GetValue<int>()]!;
            var pbr = material["pbrMetallicRoughness"]!;
            float[] factor = pbr["baseColorFactor"]?.AsArray().Select(x => x!.GetValue<float>()).ToArray() ?? [1, 1, 1, 1];
            var positions = file.Read<V>(p["attributes"]!["POSITION"]);
            (int[] pixels, int w, int h) picture = default;
            Vector2[] uv = [];
            if (pbr["baseColorTexture"] is { } texture)
            {
                int image = file.List("textures")[texture["index"]!.GetValue<int>()]!["source"]!.GetValue<int>();
                if (!pictures.TryGetValue(image, out picture))
                    pictures[image] = picture = Png.Read(file.View(file.List("images")[image]!["bufferView"]!.GetValue<int>()));
                uv = file.Read<Vector2>(p["attributes"]!["TEXCOORD_0"]);
            }
            bool solid = (material["alphaMode"]?.ToString() ?? "OPAQUE") == "OPAQUE";
            for (int i = 0; i < positions.Length; i++)
            {
                // Read the picture the way an engine does: blended between the four nearest pixels.
                float[] c = [1, 1, 1, 1];
                if (picture.pixels != null)
                {
                    float x = Math.Clamp(uv[i].X * picture.w - .5f, 0, picture.w - 1), y = Math.Clamp(uv[i].Y * picture.h - .5f, 0, picture.h - 1);
                    int x0 = (int)x, y0 = (int)y, x1 = Math.Min(x0 + 1, picture.w - 1), y1 = Math.Min(y0 + 1, picture.h - 1);
                    for (int k = 0; k < 4; k++)
                    {
                        float Channel(int px, int py) { int v = picture.pixels[py * picture.w + px] >>> (k == 3 ? 24 : 16 - 8 * k) & 255; return k == 3 ? v / 255f : Light(v); }
                        c[k] = float.Lerp(float.Lerp(Channel(x0, y0), Channel(x1, y0), x - x0), float.Lerp(Channel(x0, y1), Channel(x1, y1), x - x0), y - y0);
                    }
                }
                result.Add((positions[i], c[0] * factor[0], c[1] * factor[1], c[2] * factor[2], solid ? 1 : c[3] * factor[3]));
            }
        }
        return result;
    }

    [Theory]
    [InlineData("Mira", 28, 7), InlineData("Nova", 40, 6), InlineData("Aria", 22, 6), InlineData("Wren", 16, 4)]
    public void EngineExportsHaveAHandfulOfMaterials(string model, int before, int most)
    {
        var scene = new Scene { Model = model };
        var neutral = Export(scene, null);
        Assert.Equal(before, neutral.List("materials").Count);
        foreach (var profile in new[] { ExportProfiles.Unreal, ExportProfiles.Unity })
        {
            var merged = Export(scene, profile);
            var names = merged.List("materials").Select(m => m!["name"]!.ToString()).ToArray();
            Assert.True(names.Length <= most, model + " still has " + names.Length + " materials: " + string.Join(", ", names));
            Assert.Equal(names.Length, names.Distinct().Count());
            // One mesh part per material, so the engine draws each material once per mesh.
            foreach (var mesh in merged.List("meshes"))
            {
                var used = mesh!["primitives"]!.AsArray().Select(p => p!["material"]!.GetValue<int>()).ToArray();
                Assert.Equal(used.Length, used.Distinct().Count());
            }
        }
    }

    [Theory]
    [InlineData("Mira"), InlineData("Nova"), InlineData("Aria"), InlineData("Wren")]
    public void MergingKeepsEveryPointAndItsColour(string model)
    {
        var scene = new Scene { Model = model };
        scene.Colors["hair"] = "3366FF";   // a tint from the Materials panel must be baked in too
        scene.Values["hairLength"] = 1.3f;
        var before = Colours(Export(scene, null));
        var after = Colours(Export(scene, ExportProfiles.Unreal));
        Assert.Equal(before.Count, after.Count);
        var known = before.ToLookup(c => c.at);
        int off = 0;
        var examples = new List<string>();
        foreach (var c in after)
        {
            // Textures are resized by a few pixels to make room on the sheet, so allow a small difference.
            bool Close((V at, float r, float g, float b, float a) o) =>
                Math.Abs(o.r - c.r) < .06f && Math.Abs(o.g - c.g) < .06f && Math.Abs(o.b - c.b) < .06f && Math.Abs(o.a - c.a) < .12f;
            Assert.True(known.Contains(c.at), "A point moved or appeared");
            if (!known[c.at].Any(Close)) { off++; examples.Add($"{c.at} now {c.r:F2},{c.g:F2},{c.b:F2},{c.a:F2} was {string.Join("|", known[c.at].Select(o => $"{o.r:F2},{o.g:F2},{o.b:F2},{o.a:F2}"))}"); }
        }
        // Points that sit exactly on a hard edge in a texture can land a pixel to either side.
        Assert.True(off <= after.Count / 200, off + " of " + after.Count + " points changed colour, such as " + string.Join("; ", examples.Take(6)));
    }

    [Fact]
    public void MergingKeepsSkinFaceShapesAndAnimation()
    {
        var scene = new Scene { Model = "Mira" };
        scene.Key(0);
        scene.Values["r/rightUpperArm/z"] = -60; scene.Values["f/" + new Rig("Mira").Expressions[0]] = 1; scene.Key(24);
        var plain = Export(scene, ExportProfiles.Unreal with { MergeMaterials = false });
        var merged = Export(scene, ExportProfiles.Unreal);

        // The same triangles, as corner positions, in any order.
        static List<(V, V, V)> Triangles(File f)
        {
            var list = new List<(V, V, V)>();
            foreach (var p in f.Primitives())
            {
                var at = f.Read<V>(p["attributes"]!["POSITION"]);
                var corners = f.Read<uint>(p["indices"]);
                for (int i = 0; i < corners.Length; i += 3) list.Add((at[corners[i]], at[corners[i + 1]], at[corners[i + 2]]));
            }
            return list.OrderBy(t => t.Item1.X).ThenBy(t => t.Item1.Y).ThenBy(t => t.Item1.Z).ThenBy(t => t.Item2.X).ThenBy(t => t.Item2.Y).ThenBy(t => t.Item2.Z)
                .ThenBy(t => t.Item3.X).ThenBy(t => t.Item3.Y).ThenBy(t => t.Item3.Z).ToList();
        }
        Assert.Equal(Triangles(plain), Triangles(merged));

        // Every point keeps its normal, joints, weights and face-shape movement.
        static List<string> Points(File f)
        {
            var list = new List<string>();
            foreach (var p in f.Primitives())
            {
                var at = f.Read<V>(p["attributes"]!["POSITION"]);
                var normals = f.Read<V>(p["attributes"]!["NORMAL"]);
                var joints = f.Read<ushort>(p["attributes"]!["JOINTS_0"]);
                var weights = f.Read<Vector4>(p["attributes"]!["WEIGHTS_0"]);
                var shapes = (p["targets"]?.AsArray() ?? []).Select(t => f.Read<V>(t!["POSITION"])).ToArray();
                for (int i = 0; i < at.Length; i++)
                    list.Add($"{at[i]} {normals[i]} {joints[i * 4]},{joints[i * 4 + 1]},{joints[i * 4 + 2]},{joints[i * 4 + 3]} {weights[i]} " +
                        shapes.Length + ":" + string.Join(" ", shapes.Where(s => s[i] != default).Select(s => s[i].ToString())));
            }
            list.Sort(StringComparer.Ordinal);
            return list;
        }
        Assert.Equal(Points(plain), Points(merged));

        var face = merged.List("meshes")[1]!;
        Assert.Equal(56, face["weights"]!.AsArray().Count);
        Assert.Equal(56, face["extras"]!["targetNames"]!.AsArray().Count);
        Assert.All(face["primitives"]!.AsArray(), p => Assert.Equal(56, p!["targets"]!.AsArray().Count));

        // The animation plays the same values on the same bones.
        static List<string> Motion(File f) => f.List("animations")[0]!["channels"]!.AsArray().Select(c =>
        {
            var sampler = f.List("animations")[0]!["samplers"]![c!["sampler"]!.GetValue<int>()]!;
            return c["target"]!["node"] + " " + c["target"]!["path"] + " " + Convert.ToHexString(MemoryMarshal.AsBytes(f.Read<float>(sampler["output"]).AsSpan()));
        }).ToList();
        Assert.Equal(Motion(plain), Motion(merged));
        Assert.Contains(Motion(merged), m => m.Contains(" weights "));
    }

    [Fact]
    public void MergedFileCarriesNoLeftovers()
    {
        var file = Export(new Scene { Model = "Nova" }, ExportProfiles.Unity);
        // Everything in the file is used by something, and the data is packed end to end.
        var usedAccessors = new HashSet<int>();
        foreach (var p in file.Primitives())
        {
            foreach (var a in p["attributes"]!.AsObject()) usedAccessors.Add(a.Value!.GetValue<int>());
            usedAccessors.Add(p["indices"]!.GetValue<int>());
        }
        foreach (var s in file.List("skins")) usedAccessors.Add(s!["inverseBindMatrices"]!.GetValue<int>());
        Assert.Equal(file.List("accessors").Count, usedAccessors.Count);
        var usedViews = file.List("accessors").Select(a => a!["bufferView"]!.GetValue<int>()).Concat(file.List("images").Select(i => i!["bufferView"]!.GetValue<int>())).ToHashSet();
        Assert.Equal(file.List("bufferViews").Count, usedViews.Count);
        Assert.Equal(file.List("materials").Count, file.Primitives().Select(p => p["material"]!.GetValue<int>()).Distinct().Count());
        Assert.Equal(file.List("images").Count, file.List("textures").Count);
        int end = 0;
        foreach (var v in file.List("bufferViews"))
        {
            int start = v!["byteOffset"]!.GetValue<int>();
            Assert.True(start >= end && start - end < 4 && start % 4 == 0, "Gap or overlap in the file's data");
            end = start + v["byteLength"]!.GetValue<int>();
        }
        Assert.Equal(file.Json["buffers"]![0]!["byteLength"]!.GetValue<int>(), (end + 3) & ~3);
        // Sheets have sides that are powers of two and are no larger than engines accept everywhere.
        foreach (var material in file.List("materials").Where(m => m!["extras"]?["merged"] != null))
        {
            var texture = file.List("textures")[material!["pbrMetallicRoughness"]!["baseColorTexture"]!["index"]!.GetValue<int>()]!;
            var (_, w, h) = Png.Read(file.View(file.List("images")[texture["source"]!.GetValue<int>()]!["bufferView"]!.GetValue<int>()));
            Assert.True((w & (w - 1)) == 0 && (h & (h - 1)) == 0 && w <= 4096 && h <= 4096, $"Sheet is {w} by {h}");
        }
    }

    [Fact]
    public void ObjectsYouAddedKeepTheirOwnMaterial()
    {
        var scene = new Scene { Model = "Wren" };
        var hat = Prop.Primitive("Cone"); hat.Name = "Hat"; hat.Parent = "head";
        scene.Props.Add(hat);
        scene.Colors[hat.Id] = "FF0000";
        var file = Export(scene, ExportProfiles.Unreal);
        var material = file.List("materials").Single(m => m!["name"]!.ToString() == "Hat")!;
        Assert.Equal(1, material["pbrMetallicRoughness"]!["baseColorFactor"]![0]!.GetValue<float>());
        Assert.Null(material["pbrMetallicRoughness"]!["baseColorTexture"]);
        var mesh = file.List("meshes").Single(m => m!["name"]!.ToString() == "Hat")!;
        Assert.Same(material, file.List("materials")[mesh["primitives"]![0]!["material"]!.GetValue<int>()]);
        // A scene with only your own objects has nothing to merge and exports as before.
        var own = new Scene { Model = "Empty" };
        own.Props.Add(Prop.Primitive("Cube"));
        Assert.Equal(Export(own, ExportProfiles.Unreal with { MergeMaterials = false }).Glb, Export(own, ExportProfiles.Unreal).Glb);
    }

    [Fact]
    public void NeutralExportIsNotMerged()
    {
        Assert.False(ExportProfiles.Neutral.MergeMaterials);
        Assert.True(ExportProfiles.Unreal.MergeMaterials && ExportProfiles.Unity.MergeMaterials);
        var names = Export(new Scene { Model = "Aria" }, null).List("materials").Select(m => m!["name"]!.ToString());
        Assert.Contains("hair_under", names);
    }

    [Fact]
    public void MaterialsAreSortedOntoSheetsByName()
    {
        Assert.Equal("skin", MaterialMerge.Group("skin_body"));
        Assert.Equal("face", MaterialMerge.Group("face_iris"));
        Assert.Equal("hair", MaterialMerge.Group("hair_under"));
        Assert.Equal("accessories", MaterialMerge.Group("acc_e9c46a"));
        Assert.Equal("clothes", MaterialMerge.Group("jacket_trim"));
        // See-through and cut-out parts get their own sheets, because engines draw them differently.
        var names = Export(new Scene { Model = "Mira" }, ExportProfiles.Unreal).List("materials").Select(m => m!["name"]!.ToString()).Order().ToArray();
        Assert.Equal(["accessories", "clothes", "face", "face_iris", "face_soft", "hair", "skin"], names);
    }

    [Fact]
    public void PicturesWithOpacityRoundTrip()
    {
        int[] pixels = [unchecked((int)0x80112233), 0x00445566, unchecked((int)0xffa0b0c0), 0x01020304, 0x7f000000, unchecked((int)0xfeffffff)];
        var (read, w, h) = Png.Read(Png.Write(pixels, 3, 2, true));
        Assert.Equal((3, 2), (w, h));
        Assert.Equal(pixels, read);
        // Without opacity the picture is solid, as before.
        Assert.Equal(pixels.Select(p => p | unchecked((int)0xff000000)), Png.Read(Png.Write(pixels, 3, 2)).pixels);
    }
}
