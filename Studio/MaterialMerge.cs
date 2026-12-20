using System.Runtime.InteropServices;
namespace Studio;

// Game engines draw a character once for every material it has, and each material becomes a
// slot someone has to set up. The built-in characters have 16 to 40. For the Unreal and Unity
// exports this step gathers them into a handful (skin, face, hair, clothes, accessories): every
// material in a group is painted onto one shared picture, a "sheet", and the mesh is told where
// on the sheet to look. Colours, tints and textures end up the same; only the bookkeeping changes.
// Objects the user added keep their own materials.
public static class MaterialMerge
{
    // Pixels of spare border around each texture on a sheet, so neighbours never bleed in when
    // an engine shrinks the picture for distant views.
    const int Gutter = 4;
    // A plain colour needs only a small patch of the sheet.
    const int Swatch = 8;
    const int Largest = 4096;

    sealed class Tile
    {
        public int Material, W, H, X, Y;
        public int[] Pixels = [];
        public bool Plain;
    }

    // Which sheet a built-in material goes on, from its name.
    public static string Group(string name) =>
        name.StartsWith("skin") ? "skin" : name.StartsWith("face") ? "face" : name.StartsWith("hair") ? "hair" :
        name.StartsWith("acc_") ? "accessories" : "clothes";

    // builtInMaterials and builtInMeshes say how many of each came with the starter character;
    // anything after those belongs to the user's own objects and is left alone.
    public static void Apply(JsonNode g, MemoryStream bin, int builtInMaterials, int builtInMeshes)
    {
        if (builtInMaterials < 2) return;
        var materials = g["materials"]!.AsArray();
        var meshes = g["meshes"]!.AsArray();
        var accessors = g["accessors"]!.AsArray();
        var views = g["bufferViews"]!.AsArray();
        byte[] data = bin.ToArray();

        int ElementSize(JsonNode a) =>
            (a["type"]!.ToString() switch { "SCALAR" => 1, "VEC2" => 2, "VEC3" => 3, "VEC4" => 4, "MAT4" => 16, _ => throw new InvalidDataException("Unsupported mesh data.") }) *
            (Rig.Index(a["componentType"]) switch { 5120 or 5121 => 1, 5122 or 5123 => 2, _ => 4 });
        bool Simple(int accessor)
        {
            var a = accessors[accessor]!;
            return a["sparse"] == null && a["bufferView"] != null && views[Rig.Index(a["bufferView"])]!["byteStride"] == null;
        }
        ReadOnlySpan<byte> Bytes(int accessor)
        {
            var a = accessors[accessor]!;
            var view = views[Rig.Index(a["bufferView"])]!;
            int start = Rig.Index(view["byteOffset"] ?? 0) + Rig.Index(a["byteOffset"] ?? 0);
            return data.AsSpan(start, Rig.Index(a["count"]) * ElementSize(a));
        }
        int Add(ReadOnlySpan<byte> bytes, JsonObject accessor, int target)
        {
            while ((bin.Length & 3) != 0) bin.WriteByte(0);
            var view = new JsonObject { ["buffer"] = 0, ["byteOffset"] = (int)bin.Length, ["byteLength"] = bytes.Length };
            if (target != 0) view["target"] = target;
            accessor["bufferView"] = views.Count;
            views.Add(view); accessors.Add(accessor); bin.Write(bytes);
            return accessors.Count - 1;
        }

        // Every use of a built-in material, and whether each material can move onto a sheet.
        var uses = new Dictionary<int, List<JsonNode>>();
        for (int m = 0; m < builtInMeshes && m < meshes.Count; m++)
            foreach (var primitive in meshes[m]!["primitives"]!.AsArray())
                if (primitive!["material"] is { } id && Rig.Index(id) < builtInMaterials)
                    (uses.TryGetValue(Rig.Index(id), out var list) ? list : uses[Rig.Index(id)] = []).Add(primitive);
        var textures = new Dictionary<int, (int[] pixels, int w, int h)>();
        bool Movable(int id)
        {
            var mat = materials[id]!;
            var pbr = mat["pbrMetallicRoughness"];
            if (mat["normalTexture"] != null || mat["occlusionTexture"] != null || mat["emissiveTexture"] != null || mat["extensions"] != null ||
                pbr?["metallicRoughnessTexture"] != null) return false;
            var texture = pbr?["baseColorTexture"];
            if (texture != null)
            {
                if (texture["extensions"] != null || Rig.Index(texture["texCoord"] ?? 0) != 0) return false;
                try
                {
                    var image = g["images"]![Rig.Index(g["textures"]![Rig.Index(texture["index"])]!["source"])]!;
                    var view = views[Rig.Index(image["bufferView"])]!;
                    textures[id] = Png.Read(data.AsSpan(Rig.Index(view["byteOffset"] ?? 0), Rig.Index(view["byteLength"])));
                }
                catch (Exception e) when (e is InvalidDataException or NullReferenceException or InvalidOperationException) { return false; }
            }
            foreach (var primitive in uses[id])
            {
                if (Rig.Index(primitive["mode"] ?? 4) != 4) return false;
                var uv = primitive["attributes"]!["TEXCOORD_0"];
                if (texture == null) continue;
                // A texture that repeats across the mesh cannot share a sheet.
                if (uv == null || !Simple(Rig.Index(uv)) || Rig.Index(accessors[Rig.Index(uv)]!["componentType"]) != 5126) return false;
                foreach (float f in MemoryMarshal.Cast<byte, float>(Bytes(Rig.Index(uv))))
                    if (!(f >= -.001f && f <= 1.001f)) return false;
            }
            return true;
        }

        var groups = new SortedDictionary<string, List<int>>(StringComparer.Ordinal);
        foreach (int id in uses.Keys.Order())
        {
            if (!Movable(id)) continue;
            var mat = materials[id]!;
            string alpha = mat["alphaMode"]?.ToString() ?? "OPAQUE";
            // See-through and cut-out surfaces are drawn differently, so they get sheets of their own.
            string key = Group(mat["name"]?.ToString() ?? "") + (alpha == "BLEND" ? "_soft" : alpha == "MASK" ? "_cutout" : "");
            (groups.TryGetValue(key, out var list) ? list : groups[key] = []).Add(id);
        }

        var changed = new HashSet<JsonNode>();
        int sheetSampler = -1;
        foreach (var (name, members) in groups)
        {
            if (members.Count < 2) continue;
            var first = materials[members[0]]!;
            string alpha = first["alphaMode"]?.ToString() ?? "OPAQUE";
            var tiles = members.Select(id => Paint(materials[id]!, id, textures.GetValueOrDefault(id))).ToList();
            if (Pack(tiles) is not var (width, height)) continue;
            var sheet = Draw(tiles, width, height, alpha == "OPAQUE");

            var images = (g["images"] ??= new JsonArray()).AsArray();
            var samplers = (g["samplers"] ??= new JsonArray()).AsArray();
            var textureList = (g["textures"] ??= new JsonArray()).AsArray();
            byte[] png = Png.Write(sheet, width, height, alpha != "OPAQUE");
            while ((bin.Length & 3) != 0) bin.WriteByte(0);
            images.Add(new JsonObject { ["name"] = name, ["bufferView"] = views.Count, ["mimeType"] = "image/png" });
            views.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = (int)bin.Length, ["byteLength"] = png.Length });
            bin.Write(png);
            if (sheetSampler < 0)
            {
                // Smooth when enlarged or shrunk; clamped so the far edge of the sheet never wraps round.
                sheetSampler = samplers.Count;
                samplers.Add(new JsonObject { ["magFilter"] = 9729, ["minFilter"] = 9987, ["wrapS"] = 33071, ["wrapT"] = 33071 });
            }
            textureList.Add(new JsonObject { ["sampler"] = sheetSampler, ["source"] = images.Count - 1 });

            var merged = new JsonObject
            {
                ["name"] = name,
                ["doubleSided"] = members.Any(id => materials[id]!["doubleSided"]?.GetValue<bool>() == true),
                ["pbrMetallicRoughness"] = new JsonObject
                {
                    ["baseColorFactor"] = new JsonArray(1, 1, 1, 1),
                    ["baseColorTexture"] = new JsonObject { ["index"] = textureList.Count - 1 },
                    ["metallicFactor"] = first["pbrMetallicRoughness"]?["metallicFactor"]?.DeepClone() ?? 1,
                    ["roughnessFactor"] = first["pbrMetallicRoughness"]?["roughnessFactor"]?.DeepClone() ?? 1
                },
                ["extras"] = new JsonObject { ["kind"] = Group(first["name"]?.ToString() ?? ""), ["merged"] = new JsonArray(members.Select(id => (JsonNode)materials[id]!["name"]!.ToString()).ToArray()) }
            };
            if (alpha != "OPAQUE") merged["alphaMode"] = alpha;
            if (alpha == "MASK") merged["alphaCutoff"] = members.Min(id => materials[id]!["alphaCutoff"]?.GetValue<float>() ?? .5f);
            materials.Add(merged);

            // Point every mesh part at its place on the sheet.
            foreach (var tile in tiles)
                foreach (var primitive in uses[tile.Material])
                {
                    int count = Rig.Index(accessors[Rig.Index(primitive["attributes"]!["POSITION"])]!["count"]);
                    var uv = new Vector2[count];
                    if (tile.Plain) Array.Fill(uv, new Vector2((tile.X + tile.W * .5f) / width, (tile.Y + tile.H * .5f) / height));
                    else
                    {
                        var old = MemoryMarshal.Cast<byte, Vector2>(Bytes(Rig.Index(primitive["attributes"]!["TEXCOORD_0"])));
                        for (int i = 0; i < count; i++)
                            uv[i] = new((tile.X + Math.Clamp(old[i].X, 0, 1) * tile.W) / width, (tile.Y + Math.Clamp(old[i].Y, 0, 1) * tile.H) / height);
                    }
                    primitive["attributes"]!["TEXCOORD_0"] = Add(MemoryMarshal.AsBytes(uv.AsSpan()),
                        new JsonObject { ["type"] = "VEC2", ["componentType"] = 5126, ["count"] = count }, 34962);
                    primitive["material"] = materials.Count - 1;
                    changed.Add(primitive);
                }
        }
        if (changed.Count == 0) return;

        // Parts of one mesh that now share a material become one part, so the engine draws them together.
        data = bin.ToArray();
        for (int m = 0; m < builtInMeshes && m < meshes.Count; m++)
        {
            var primitives = meshes[m]!["primitives"]!.AsArray();
            string Shape(JsonNode p) => Rig.Index(p["material"]) + "|" + string.Join(",", p["attributes"]!.AsObject().Select(a => a.Key).Order()) + "|" +
                string.Join(";", (p["targets"]?.AsArray() ?? []).Select(t => string.Join(",", t!.AsObject().Select(a => a.Key).Order())));
            bool Joinable(JsonNode p) => changed.Contains(p) && p["indices"] != null && Simple(Rig.Index(p["indices"])) &&
                p["attributes"]!.AsObject().All(a => Simple(Rig.Index(a.Value))) &&
                (p["targets"]?.AsArray() ?? []).All(t => t!.AsObject().All(a => Simple(Rig.Index(a.Value))));
            var result = new List<JsonNode>();
            foreach (var set in primitives.Select(p => p!).GroupBy(p => Joinable(p) ? Shape(p) : Guid.NewGuid().ToString()))
            {
                var parts = set.ToList();
                if (parts.Count == 1) { result.Add(parts[0]); continue; }
                int Join(Func<JsonNode, JsonNode?> pick, int target)
                {
                    var template = accessors[Rig.Index(pick(parts[0]))]!;
                    using var all = new MemoryStream();
                    foreach (var p in parts)
                    {
                        var a = accessors[Rig.Index(pick(p))]!;
                        if (a["type"]!.ToString() != template["type"]!.ToString() || Rig.Index(a["componentType"]) != Rig.Index(template["componentType"]))
                            throw new InvalidDataException("Mesh parts store their data differently.");
                        all.Write(Bytes(Rig.Index(pick(p))));
                    }
                    var joined = new JsonObject { ["type"] = template["type"]!.ToString(), ["componentType"] = Rig.Index(template["componentType"]), ["count"] = parts.Sum(p => Rig.Index(accessors[Rig.Index(pick(p))]!["count"])) };
                    if (template["normalized"] != null) joined["normalized"] = template["normalized"]!.DeepClone();
                    if (template["min"] != null && template["type"]!.ToString() == "VEC3" && Rig.Index(template["componentType"]) == 5126)
                    {
                        var points = MemoryMarshal.Cast<byte, V>(all.GetBuffer().AsSpan(0, (int)all.Length));
                        V low = new(float.MaxValue), high = new(float.MinValue);
                        foreach (var v in points) { low = V.Min(low, v); high = V.Max(high, v); }
                        joined["min"] = new JsonArray(low.X, low.Y, low.Z); joined["max"] = new JsonArray(high.X, high.Y, high.Z);
                    }
                    return Add(all.GetBuffer().AsSpan(0, (int)all.Length), joined, target);
                }
                var one = new JsonObject { ["attributes"] = new JsonObject(), ["material"] = Rig.Index(parts[0]["material"]), ["mode"] = 4 };
                foreach (string key in parts[0]["attributes"]!.AsObject().Select(a => a.Key).ToArray())
                    one["attributes"]![key] = Join(p => p["attributes"]![key], 34962);
                if (parts[0]["targets"] is JsonArray targets && targets.Count > 0)
                {
                    var joinedTargets = new JsonArray();
                    for (int t = 0; t < targets.Count; t++)
                    {
                        int index = t;
                        var target = new JsonObject();
                        foreach (string key in targets[t]!.AsObject().Select(a => a.Key).ToArray())
                            target[key] = Join(p => p["targets"]![index]![key], 0);
                        joinedTargets.Add(target);
                    }
                    one["targets"] = joinedTargets;
                }
                // Corner numbers start again at 0 in every part, so shift each part's by the points before it.
                var corners = new List<uint>();
                uint before = 0;
                foreach (var p in parts)
                {
                    var a = accessors[Rig.Index(p["indices"])]!;
                    var raw = Bytes(Rig.Index(p["indices"]));
                    switch (Rig.Index(a["componentType"]))
                    {
                        case 5121: foreach (byte i in raw) corners.Add(before + i); break;
                        case 5123: foreach (ushort i in MemoryMarshal.Cast<byte, ushort>(raw)) corners.Add(before + i); break;
                        default: foreach (uint i in MemoryMarshal.Cast<byte, uint>(raw)) corners.Add(before + i); break;
                    }
                    before += (uint)Rig.Index(accessors[Rig.Index(p["attributes"]!["POSITION"])]!["count"]);
                }
                one["indices"] = Add(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(corners)),
                    new JsonObject { ["type"] = "SCALAR", ["componentType"] = 5125, ["count"] = corners.Count }, 34963);
                result.Add(one);
            }
            if (result.Count == primitives.Count) continue;
            primitives.Clear();
            foreach (var p in result) primitives.Add(p.Parent == null ? p : p.DeepClone());
        }
        Tidy(g, bin);
    }

    // One material's look as a patch of pixels: its texture with the material's tint baked in,
    // or a small patch of its plain colour.
    static Tile Paint(JsonNode material, int id, (int[] pixels, int w, int h) texture)
    {
        float[] factor = material["pbrMetallicRoughness"]?["baseColorFactor"] is { } f ? Rig.ArrayOf(f) : [1, 1, 1, 1];
        int opacity = Math.Clamp((int)MathF.Round(factor[3] * 255), 0, 255);
        if (texture.pixels == null)
        {
            var patch = new int[Swatch * Swatch];
            Array.Fill(patch, opacity << 24 | Rig.ToColor(factor));
            return new() { Material = id, W = Swatch, H = Swatch, Pixels = patch, Plain = true };
        }
        // A texture exactly as wide or tall as a sheet would not fit beside its gutter, so
        // sizes that are a power of two give up the gutter's few pixels.
        int Fit(int size) => size >= 64 && (size & (size - 1)) == 0 ? size - 2 * Gutter : size;
        int w = Fit(texture.w), h = Fit(texture.h);
        var pixels = w == texture.w && h == texture.h ? texture.pixels.ToArray() : Resize(texture.pixels, texture.w, texture.h, w, h);
        if (factor.Any(c => c != 1))
        {
            // The tint multiplies light, not the stored numbers, so convert, multiply and convert back.
            var toLight = Enumerable.Range(0, 256).Select(i => { float c = i / 255f; return c < .04045f ? c / 12.92f : MathF.Pow((c + .055f) / 1.055f, 2.4f); }).ToArray();
            int Back(float v) => (int)Math.Round(255 * Math.Clamp(v <= .0031308 ? 12.92 * v : 1.055 * Math.Pow(v, 1 / 2.4) - .055, 0, 1));
            var tables = Enumerable.Range(0, 3).Select(c => toLight.Select(v => Back(v * factor[c])).ToArray()).ToArray();
            for (int i = 0; i < pixels.Length; i++)
            {
                int p = pixels[i];
                int a = Math.Clamp((int)MathF.Round((p >>> 24) * factor[3]), 0, 255);
                pixels[i] = a << 24 | tables[0][p >> 16 & 255] << 16 | tables[1][p >> 8 & 255] << 8 | tables[2][p & 255];
            }
        }
        return new() { Material = id, W = w, H = h, Pixels = pixels };
    }

    static int[] Resize(int[] source, int w, int h, int toW, int toH)
    {
        var result = new int[toW * toH];
        for (int y = 0; y < toH; y++)
        {
            float fy = Math.Clamp((y + .5f) * h / toH - .5f, 0, h - 1);
            int y0 = (int)fy, y1 = Math.Min(h - 1, y0 + 1);
            for (int x = 0; x < toW; x++)
            {
                float fx = Math.Clamp((x + .5f) * w / toW - .5f, 0, w - 1);
                int x0 = (int)fx, x1 = Math.Min(w - 1, x0 + 1);
                int pixel = 0;
                for (int shift = 0; shift < 32; shift += 8)
                {
                    float Channel(int px, int py) => source[py * w + px] >>> shift & 255;
                    float top = float.Lerp(Channel(x0, y0), Channel(x1, y0), fx - x0), bottom = float.Lerp(Channel(x0, y1), Channel(x1, y1), fx - x0);
                    pixel |= Math.Clamp((int)MathF.Round(float.Lerp(top, bottom, fy - y0)), 0, 255) << shift;
                }
                result[y * toW + x] = pixel;
            }
        }
        return result;
    }

    // Places the patches in rows, tallest first, and picks the smallest sheet that holds them.
    // Sheet sides are powers of two because engines handle those best. Returns null if they
    // would not fit on the largest sheet.
    static (int width, int height)? Pack(List<Tile> tiles)
    {
        (int width, int height)? best = null;
        var order = tiles.OrderByDescending(t => t.H).ThenByDescending(t => t.W).ThenBy(t => t.Material).ToList();
        for (int width = 64; width <= Largest; width *= 2)
        {
            if (order.Any(t => t.W + 2 * Gutter > width)) continue;
            int x = 0, y = 0, row = 0;
            foreach (var t in order)
            {
                if (x + t.W + 2 * Gutter > width) { x = 0; y += row; row = 0; }
                x += t.W + 2 * Gutter; row = Math.Max(row, t.H + 2 * Gutter);
            }
            int height = 64;
            while (height < y + row) height *= 2;
            if (height > Largest) continue;
            if (best == null || (long)width * height < (long)best.Value.width * best.Value.height) best = (width, height);
        }
        if (best is not var (w, _)) return null;
        int px = 0, py = 0, tallest = 0;
        foreach (var t in order)
        {
            if (px + t.W + 2 * Gutter > w) { px = 0; py += tallest; tallest = 0; }
            t.X = px + Gutter; t.Y = py + Gutter;
            px += t.W + 2 * Gutter; tallest = Math.Max(tallest, t.H + 2 * Gutter);
        }
        return best;
    }

    static int[] Draw(List<Tile> tiles, int width, int height, bool solid)
    {
        var sheet = new int[width * height];
        // Unused space takes a colour from the sheet, without opacity, so nothing dark creeps in at the edges.
        Array.Fill(sheet, tiles[0].Pixels[0] & 0xffffff | (solid ? 255 << 24 : 0));
        foreach (var t in tiles)
            for (int y = -Gutter; y < t.H + Gutter; y++)
            {
                int from = Math.Clamp(y, 0, t.H - 1) * t.W, to = (t.Y + y) * width + t.X;
                for (int x = -Gutter; x < t.W + Gutter; x++)
                {
                    int p = t.Pixels[from + Math.Clamp(x, 0, t.W - 1)];
                    sheet[to + x] = solid ? p | 255 << 24 : p;
                }
            }
        return sheet;
    }

    // Drops everything the file no longer uses (the old materials, their textures and the
    // mesh data that was joined) and closes the gaps, so the export does not carry dead weight.
    public static void Tidy(JsonNode g, MemoryStream bin)
    {
        JsonArray List(string name) => g[name] as JsonArray ?? [];
        var meshes = List("meshes");
        IEnumerable<JsonNode> Primitives() => meshes.SelectMany(m => m!["primitives"]!.AsArray()).Select(p => p!);
        string[] textureSlots = ["normalTexture", "occlusionTexture", "emissiveTexture"];
        IEnumerable<JsonNode> TextureUses(JsonNode material)
        {
            foreach (string slot in textureSlots) if (material[slot] is { } t) yield return t;
            if (material["pbrMetallicRoughness"]?["baseColorTexture"] is { } colour) yield return colour;
            if (material["pbrMetallicRoughness"]?["metallicRoughnessTexture"] is { } rough) yield return rough;
        }
        // Keeps the used entries of one list, in order, and returns where each old entry went.
        int[] Keep(string name, IEnumerable<int> used)
        {
            var list = List(name);
            var wanted = used.ToHashSet();
            var map = new int[list.Count];
            var kept = new List<JsonNode>();
            for (int i = 0; i < list.Count; i++)
            {
                map[i] = wanted.Contains(i) ? kept.Count : -1;
                if (map[i] >= 0) kept.Add(list[i]!);
            }
            list.Clear();
            foreach (var item in kept) list.Add(item);
            return map;
        }
        void Move(JsonNode? holder, string key, int[] map)
        {
            if (holder?[key] is { } old) holder[key] = map[Rig.Index(old)];
        }

        var materialMap = Keep("materials", Primitives().Where(p => p["material"] != null).Select(p => Rig.Index(p["material"])));
        foreach (var p in Primitives()) Move(p, "material", materialMap);
        var materials = List("materials");
        var textureMap = Keep("textures", materials.SelectMany(m => TextureUses(m!)).Select(t => Rig.Index(t["index"])));
        foreach (var use in materials.SelectMany(m => TextureUses(m!))) Move(use, "index", textureMap);
        var textures = List("textures");
        var imageMap = Keep("images", textures.Where(t => t!["source"] != null).Select(t => Rig.Index(t!["source"])));
        var samplerMap = Keep("samplers", textures.Where(t => t!["sampler"] != null).Select(t => Rig.Index(t!["sampler"])));
        foreach (var t in textures) { Move(t, "source", imageMap); Move(t, "sampler", samplerMap); }

        IEnumerable<(JsonNode holder, string key)> AccessorUses()
        {
            foreach (var p in Primitives())
            {
                foreach (var a in p["attributes"]!.AsObject().ToArray()) yield return (p["attributes"]!, a.Key);
                if (p["indices"] != null) yield return (p, "indices");
                foreach (var t in p["targets"]?.AsArray() ?? [])
                    foreach (var a in t!.AsObject().ToArray()) yield return (t, a.Key);
            }
            foreach (var skin in List("skins")) if (skin!["inverseBindMatrices"] != null) yield return (skin, "inverseBindMatrices");
            foreach (var animation in List("animations"))
                foreach (var sampler in animation!["samplers"]!.AsArray()) { yield return (sampler!, "input"); yield return (sampler!, "output"); }
        }
        var accessorUses = AccessorUses().ToList();
        var accessorMap = Keep("accessors", accessorUses.Select(u => Rig.Index(u.holder[u.key])));
        foreach (var (holder, key) in accessorUses) Move(holder, key, accessorMap);

        var accessors = List("accessors");
        var images = List("images");
        var oldViews = List("bufferViews").Select(v => v!.DeepClone()).ToArray();
        var viewMap = Keep("bufferViews", accessors.Where(a => a!["bufferView"] != null).Select(a => Rig.Index(a!["bufferView"]))
            .Concat(images.Where(i => i!["bufferView"] != null).Select(i => Rig.Index(i!["bufferView"]))));
        foreach (var a in accessors) Move(a, "bufferView", viewMap);
        foreach (var i in images) Move(i, "bufferView", viewMap);
        if (g["samplers"] is JsonArray { Count: 0 }) g.AsObject().Remove("samplers");
        if (g["images"] is JsonArray { Count: 0 }) g.AsObject().Remove("images");
        if (g["textures"] is JsonArray { Count: 0 }) g.AsObject().Remove("textures");

        byte[] old = bin.ToArray();
        bin.SetLength(0);
        var views = List("bufferViews");
        for (int i = 0; i < oldViews.Length; i++)
        {
            if (viewMap[i] < 0) continue;
            while ((bin.Length & 3) != 0) bin.WriteByte(0);
            int start = Rig.Index(oldViews[i]["byteOffset"] ?? 0), length = Rig.Index(oldViews[i]["byteLength"]);
            views[viewMap[i]]!["byteOffset"] = (int)bin.Length;
            bin.Write(old, start, length);
        }
        while ((bin.Length & 3) != 0) bin.WriteByte(0);
    }
}
