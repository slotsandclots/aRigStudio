using System.Runtime.InteropServices;
namespace Studio.Tests;

// Unreal and Unity exports gather a starter's many materials into a handful (MaterialMerge.cs).
[Trait("Category", "Slow")]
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
        // A face shape may list only the points it moves, over a start of all zeros.
        public V[] Shape(JsonNode? accessor)
        {
            var a = List("accessors")[accessor!.GetValue<int>()]!;
            if (a["sparse"] is not { } sparse) return Read<V>(accessor);
            Assert.Null(a["bufferView"]);
            Assert.Equal(5123, sparse["indices"]!["componentType"]!.GetValue<int>());
            var all = new V[a["count"]!.GetValue<int>()];
            var at = MemoryMarshal.Cast<byte, ushort>(View(sparse["indices"]!["bufferView"]!.GetValue<int>()));
            var moved = MemoryMarshal.Cast<byte, V>(View(sparse["values"]!["bufferView"]!.GetValue<int>()));
            for (int i = 0; i < sparse["count"]!.GetValue<int>(); i++) all[at[i]] = moved[i];
            return all;
        }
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
                // Back to the 0..255 scale pictures are stored in, where equal steps look equal.
                static float Stored(float v) => 255 * (v <= .0031308f ? 12.92f * v : 1.055f * MathF.Pow(v, 1 / 2.4f) - .055f);
                result.Add((positions[i], Stored(c[0] * factor[0]), Stored(c[1] * factor[1]), Stored(c[2] * factor[2]), solid ? 255 : 255 * c[3] * factor[3]));
            }
        }
        return result;
    }

    [Theory]
    [InlineData("Mira", 28, 8), InlineData("Nova", 40, 5), InlineData("Aria", 22, 4), InlineData("Wren", 16, 4)]
    public void EngineExportsHaveAHandfulOfMaterials(string model, int before, int most)
    {
        var scene = new Scene { Model = model };
        var neutral = Export(scene, null);
        Assert.Equal(before, neutral.List("materials").Count);
        foreach (var profile in new[] { ExportProfiles.Unreal, ExportProfiles.Unity })
        {
            var merged = Export(scene, profile);
            var names = merged.List("materials").Select(m => m!["name"]!.ToString()).ToArray();
            Assert.Equal("merged", merged.Json["asset"]!["extras"]!["materials"]!.ToString());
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
            // Pixels are copied, not resized, so only rounding separates the two: 2 steps out of 255.
            // Merging also recolours fully clear pixels on purpose (Png.Bleed), which can shift the
            // hidden colour at a faint edge, so a difference counts by how much of it shows.
            bool Close((V at, float r, float g, float b, float a) o)
            {
                float shows = Math.Max(o.a, c.a) / 255;
                return Math.Abs(o.a - c.a) < 2 && shows * Math.Max(Math.Abs(o.r - c.r), Math.Max(Math.Abs(o.g - c.g), Math.Abs(o.b - c.b))) < 2;
            }
            Assert.True(known.Contains(c.at), "A point moved or appeared");
            if (!known[c.at].Any(Close)) { off++; examples.Add($"{c.at} now {c.r:F2},{c.g:F2},{c.b:F2},{c.a:F2} was {string.Join("|", known[c.at].Select(o => $"{o.r:F2},{o.g:F2},{o.b:F2},{o.a:F2}"))}"); }
        }
        Assert.True(off == 0, off + " of " + after.Count + " points changed colour, such as " + string.Join("; ", examples.Take(6)));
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
                var shapes = (p["targets"]?.AsArray() ?? []).Select(t => f.Shape(t!["POSITION"])).ToArray();
                for (int i = 0; i < at.Length; i++)
                    list.Add($"{at[i]} {normals[i]} {joints[i * 4]},{joints[i * 4 + 1]},{joints[i * 4 + 2]},{joints[i * 4 + 3]} {weights[i]} " +
                        shapes.Length + ":" + string.Join(" ", shapes.Where(s => s[i] != default).Select(s => s[i].ToString())));
            }
            list.Sort(StringComparer.Ordinal);
            return list;
        }
        Assert.Equal(Points(plain), Points(merged));

        var face = Assert.Single(merged.List("meshes"))!;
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
        // Mira's body texture already fills the largest sheet, so her two skin materials stay as they are.
        Assert.Equal(["accessories", "clothes", "face", "face_iris", "face_soft", "hair", "skin_body", "skin_face"], names);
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

    // A starter's own file, ready to be changed by hand before merging.
    static (JsonNode g, MemoryStream bin, int materials, int meshes) Raw(string model)
    {
        var rig = new Rig(model);
        var bin = new MemoryStream();
        bin.Write(rig.Bin);
        return (rig.Source.DeepClone(), bin, rig.Source["materials"]!.AsArray().Count, rig.Source["meshes"]!.AsArray().Count);
    }
    static JsonNode Material(JsonNode g, string name) => g["materials"]!.AsArray().Single(m => m!["name"]!.ToString() == name)!;

    [Fact]
    public void EveryPatchHasItsOwnBorderAndPlainColoursSitOnACoarseGrid()
    {
        var file = Export(new Scene { Model = "Mira" }, ExportProfiles.Unreal);
        int checkedPatches = 0;
        foreach (var material in file.List("materials").Where(m => m!["extras"]?["sheet"] != null))
        {
            var texture = file.List("textures")[material!["pbrMetallicRoughness"]!["baseColorTexture"]!["index"]!.GetValue<int>()]!;
            var (pixels, w, h) = Png.Read(file.View(file.List("images")[texture["source"]!.GetValue<int>()]!["bufferView"]!.GetValue<int>()));
            var sheet = material["extras"]!["sheet"]!;
            Assert.Equal((w, h), (sheet["width"]!.GetValue<int>(), sheet["height"]!.GetValue<int>()));
            var patches = sheet["patches"]!.AsArray().Select(p => (x: p!["x"]!.GetValue<int>(), y: p["y"]!.GetValue<int>(), w: p["width"]!.GetValue<int>(), h: p["height"]!.GetValue<int>(), plain: p["plain"]!.GetValue<bool>())).ToArray();
            Assert.Equal(material["extras"]!["merged"]!.AsArray().Count, patches.Length);
            foreach (var p in patches)
            {
                // Eight pixels all round repeat the patch's own edge, so no neighbour can bleed in.
                for (int y = p.y - 8; y < p.y + p.h + 8; y++)
                    for (int x = p.x - 8; x < p.x + p.w + 8; x++)
                        Assert.Equal(pixels[Math.Clamp(y, p.y, p.y + p.h - 1) * w + Math.Clamp(x, p.x, p.x + p.w - 1)], pixels[y * w + x]);
                Assert.True(p.x % 8 == 0 && p.y % 8 == 0, "A patch is off the grid");
                if (p.plain) Assert.True((p.x - 8) % 32 == 0 && (p.y - 8) % 32 == 0 && p.w == 16 && p.h == 16, "A plain colour is off its grid");
                // Borders included, no two patches overlap.
                Assert.DoesNotContain(patches, o => o != p && o.x - 8 < p.x + p.w + 8 && p.x - 8 < o.x + o.w + 8 && o.y - 8 < p.y + p.h + 8 && p.y - 8 < o.y + o.h + 8);
                checkedPatches++;
            }
        }
        Assert.True(checkedPatches > 15);
    }

    [Fact]
    public void MaterialsThatLookDifferentAreNotBlendedTogether()
    {
        var (g, bin, materials, meshes) = Raw("Wren");
        // A metal sole, a glowing brow and a one-sided lash would each be lost on a shared sheet.
        Material(g, "shoes_sole")["pbrMetallicRoughness"]!["metallicFactor"] = 1;
        Material(g, "face_brow")["emissiveFactor"] = new JsonArray(1, 0, 0);
        Material(g, "face_lash")["doubleSided"] = false;
        Assert.True(MaterialMerge.Apply(g, bin, materials, meshes));
        var names = g["materials"]!.AsArray().Select(m => m!["name"]!.ToString()).ToArray();
        Assert.Contains("shoes_sole", names);
        Assert.Contains("face_brow", names);
        Assert.Contains("face_lash", names);
        Assert.Equal("1", Material(g, "shoes_sole")["pbrMetallicRoughness"]!["metallicFactor"]!.ToJsonString());
        Assert.Equal(new[] { "top", "bottom", "shoes" }, Material(g, "clothes")["extras"]!["merged"]!.AsArray().Select(n => n!.ToString()));
        Assert.Equal(names.Length, names.Distinct().Count());
    }

    [Fact]
    public void AFileTheMergeCannotHandleIsLeftExactlyAsItWas()
    {
        var (g, bin, materials, meshes) = Raw("Wren");
        // Point a mesh part at data that does not exist.
        g["meshes"]![0]!["primitives"]![3]!["attributes"]!["POSITION"] = 99999;
        string before = g.ToJsonString();
        byte[] data = bin.ToArray();
        Assert.False(MaterialMerge.Apply(g, bin, materials, meshes));
        Assert.Equal(before, g.ToJsonString());
        Assert.Equal(data, bin.ToArray());
    }

    [Fact]
    public void PartsThatStoreDataDifferentlyShareAMaterialButStaySeparate()
    {
        var (g, bin, materials, meshes) = Raw("Wren");
        // Give one hair part 32-bit joint numbers, which cannot be joined to 16-bit ones.
        var part = g["meshes"]![0]!["primitives"]!.AsArray().First(p => g["materials"]![p!["material"]!.GetValue<int>()]!["name"]!.ToString() == "hair_under")!;
        var joints = g["accessors"]![part["attributes"]!["JOINTS_0"]!.GetValue<int>()]!;
        int count = joints["count"]!.GetValue<int>();
        var wide = new uint[count * 4];
        joints["componentType"] = 5125;
        joints["bufferView"] = g["bufferViews"]!.AsArray().Count;
        g["bufferViews"]!.AsArray().Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = (int)bin.Length, ["byteLength"] = wide.Length * 4 });
        bin.Write(MemoryMarshal.AsBytes(wide.AsSpan()));
        Assert.True(MaterialMerge.Apply(g, bin, materials, meshes));
        int hair = g["materials"]!.AsArray().Select((m, i) => (m, i)).Single(x => x.m!["name"]!.ToString() == "hair").i;
        Assert.Equal(2, g["meshes"]![0]!["primitives"]!.AsArray().Count(p => p!["material"]!.GetValue<int>() == hair));
    }

    [Fact]
    public void ASheetNeverTakesANameAnotherMaterialKeeps()
    {
        var scene = new Scene { Model = "Wren" };
        foreach (string name in new[] { "hair", "Clothes" })
        {
            var prop = Prop.Primitive("Cube"); prop.Name = name;
            scene.Props.Add(prop);
        }
        var names = Export(scene, ExportProfiles.Unity).List("materials").Select(m => m!["name"]!.ToString()).ToArray();
        Assert.Equal(names.Length, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Contains("hair_2", names);
        Assert.Contains("clothes_2", names);
    }

    [Fact]
    public void ExportsAreTheSameEveryTime()
    {
        var scene = new Scene { Model = "Aria" };
        Assert.Equal(Export(scene, ExportProfiles.Unreal).Glb, Export(scene, ExportProfiles.Unreal).Glb);
    }
}
