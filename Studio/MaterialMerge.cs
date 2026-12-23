using System.Runtime.InteropServices;
namespace Studio;

// Game engines draw a character once for every material it has, and each material becomes a
// slot someone has to set up. The built-in characters have 16 to 40. For the Unreal and Unity
// exports this step gathers them into a handful (skin, face, hair, clothes, accessories): every
// material in a group is painted onto one shared picture, a "sheet", and the mesh is told where
// on the sheet to look. Base colours, tints and textures end up the same, pixel for pixel.
// Materials only share a sheet when the rest of their look matches too (shine, sidedness,
// see-through or cut-out), and a material with a glow or extra texture maps is left as it is.
// Objects the user added keep their own materials. If anything goes wrong the export carries
// on with the materials unmerged.
public static class MaterialMerge
{
    // Pixels of spare border around each texture on a sheet, so neighbours do not bleed in when
    // an engine shrinks the picture for distant views. Patches sit on a grid of the same size,
    // which also keeps them apart when engines compress the sheet in small blocks.
    const int Gutter = 8;
    // A plain colour gets a patch this size, on a grid of its own, so it stays pure even at
    // one thirty-second of the sheet's size.
    const int Swatch = 16, SwatchCell = Swatch + 2 * Gutter;
    // No sheet is larger than this on a side: every engine and phone accepts it, and a texture
    // that is already this large keeps its own material instead of forcing a giant sheet.
    const int Largest = 2048;
    // A sheet may hold this many times the pixels of the textures on it. Past that, merging
    // would cost the game more memory than the saved materials are worth.
    const float MostGrowth = 2;

    sealed class Tile
    {
        public int Material, W, H, X, Y;
        // For a texture: the corner of the part of it that the mesh uses, and its full size.
        public int CropX, CropY, SourceW, SourceH;
        public int[] Pixels = [];
        public bool Plain;
    }

    static float? Number(JsonNode? value) => value?.Deserialize<float>();

    // Which sheet a built-in material goes on, from its name.
    public static string Group(string name) =>
        name.StartsWith("skin", StringComparison.Ordinal) ? "skin" : name.StartsWith("face", StringComparison.Ordinal) ? "face" :
        name.StartsWith("hair", StringComparison.Ordinal) ? "hair" : name.StartsWith("acc_", StringComparison.Ordinal) ? "accessories" : "clothes";

    // builtInMaterials and builtInMeshes say how many of each came with the starter character;
    // anything after those belongs to the user's own objects and is left alone.
    // Returns whether anything was merged. The file is only changed if the whole merge worked.
    public static bool Apply(JsonNode g, MemoryStream bin, int builtInMaterials, int builtInMeshes)
    {
        if (builtInMaterials < 2) return false;
        // Everything that holds, or points at, the data this step rewrites.
        string[] touched = ["materials", "meshes", "accessors", "bufferViews", "images", "textures", "samplers", "skins", "animations"];
        var work = new JsonObject();
        foreach (string key in touched) if (g[key] != null) work[key] = g[key]!.DeepClone();
        using var data = new MemoryStream();
        bin.WriteTo(data);
        try
        {
            if (!Merge(work, data, builtInMaterials, builtInMeshes)) return false;
        }
        catch (Exception e) when (e is InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException or NullReferenceException or KeyNotFoundException)
        {
            return false;
        }
        foreach (string key in touched)
        {
            g.AsObject().Remove(key);
            if (work[key] is { } value) { work.Remove(key); g[key] = value; }
        }
        bin.SetLength(0);
        data.WriteTo(bin);
        return true;
    }

    static bool Merge(JsonNode g, MemoryStream bin, int builtInMaterials, int builtInMeshes)
    {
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
                pbr?["metallicRoughnessTexture"] != null || (mat["emissiveFactor"] is { } glow && Rig.ArrayOf(glow).Any(c => c != 0))) return false;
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
                catch (InvalidDataException) { return false; }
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

        // The part of a material's texture that its mesh actually looks at, as 0..1 corners.
        (Vector2 low, Vector2 high) Used(int id)
        {
            Vector2 low = new(1), high = new(0);
            foreach (var primitive in uses[id])
                if (primitive["attributes"]!["TEXCOORD_0"] is { } uv && textures.ContainsKey(id))
                    foreach (var v in MemoryMarshal.Cast<byte, Vector2>(Bytes(Rig.Index(uv))))
                    {
                        low = Vector2.Min(low, v); high = Vector2.Max(high, v);
                    }
            return (Vector2.Clamp(low, Vector2.Zero, Vector2.One), Vector2.Clamp(high, Vector2.Zero, Vector2.One));
        }

        var groups = new SortedDictionary<string, List<int>>(StringComparer.Ordinal);
        foreach (int id in uses.Keys.Order())
        {
            if (!Movable(id)) continue;
            var mat = materials[id]!;
            string alpha = mat["alphaMode"]?.ToString() ?? "OPAQUE";
            // See-through and cut-out surfaces are drawn differently, so they get sheets of their own.
            // So do materials that differ in shine or sidedness, so none of that is lost.
            var look = mat["pbrMetallicRoughness"];
            string key = Group(mat["name"]?.ToString() ?? "") + (alpha == "BLEND" ? "_soft" : alpha == "MASK" ? "_cutout" : "") + "|" +
                (mat["doubleSided"]?.GetValue<bool>() == true) + "|" + (Number(look?["metallicFactor"]) ?? 1) + "|" + (Number(look?["roughnessFactor"]) ?? 1) + "|" +
                (alpha == "MASK" ? Number(mat["alphaCutoff"]) ?? .5f : 0);
            (groups.TryGetValue(key, out var list) ? list : groups[key] = []).Add(id);
        }

        var changed = new HashSet<JsonNode>();
        int sheetSampler = -1;
        // Engines file materials by name, so a sheet never takes a name another material keeps.
        var grouped = groups.Values.Where(m => m.Count >= 2).SelectMany(m => m).ToHashSet();
        var names = new HashSet<string>(Enumerable.Range(0, materials.Count).Where(i => !grouped.Contains(i)).Select(i => materials[i]!["name"]?.ToString() ?? ""), StringComparer.OrdinalIgnoreCase);
        foreach (var (key, members) in groups)
        {
            if (members.Count < 2) continue;
            string wanted = key[..key.IndexOf('|')], name = wanted;
            for (int n = 2; names.Contains(name); n++) name = wanted + "_" + n;
            var first = materials[members[0]]!;
            string alpha = first["alphaMode"]?.ToString() ?? "OPAQUE";
            var tiles = members.Select(id => Paint(materials[id]!, id, textures.GetValueOrDefault(id), Used(id))).ToList();
            if (alpha != "OPAQUE") foreach (var t in tiles) t.Pixels = Png.Bleed(t.Pixels, t.W, t.H);
            if (Pack(tiles) is not var (width, height)) continue;
            long textured = tiles.Where(t => !t.Plain).Sum(t => (long)t.SourceW * t.SourceH);
            if ((long)width * height > Math.Max(textured * MostGrowth, 512 * 512)) continue;
            names.Add(name);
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
                var wanted4 = new JsonObject { ["magFilter"] = 9729, ["minFilter"] = 9987, ["wrapS"] = 33071, ["wrapT"] = 33071 };
                sheetSampler = Enumerable.Range(0, samplers.Count).FirstOrDefault(i => JsonNode.DeepEquals(samplers[i], wanted4), -1);
                if (sheetSampler < 0) { sheetSampler = samplers.Count; samplers.Add(wanted4); }
            }
            textureList.Add(new JsonObject { ["sampler"] = sheetSampler, ["source"] = images.Count - 1 });

            var merged = new JsonObject
            {
                ["name"] = name,
                ["doubleSided"] = first["doubleSided"]?.GetValue<bool>() == true,
                ["pbrMetallicRoughness"] = new JsonObject
                {
                    ["baseColorFactor"] = new JsonArray(1, 1, 1, 1),
                    ["baseColorTexture"] = new JsonObject { ["index"] = textureList.Count - 1 },
                    ["metallicFactor"] = first["pbrMetallicRoughness"]?["metallicFactor"]?.DeepClone() ?? 1,
                    ["roughnessFactor"] = first["pbrMetallicRoughness"]?["roughnessFactor"]?.DeepClone() ?? 1
                },
                // Where each original material sits on the sheet, in pixels, so later steps (a shadow
                // colour sheet, an engine material setup) can find the same places.
                ["extras"] = new JsonObject
                {
                    ["kind"] = Group(first["name"]?.ToString() ?? ""),
                    ["merged"] = new JsonArray(members.Select(id => (JsonNode)materials[id]!["name"]!.ToString()).ToArray()),
                    ["sheet"] = new JsonObject
                    {
                        ["width"] = width, ["height"] = height,
                        ["patches"] = new JsonArray(tiles.OrderBy(t => t.Material).Select(t => (JsonNode)new JsonObject
                            { ["name"] = materials[t.Material]!["name"]!.ToString(), ["x"] = t.X, ["y"] = t.Y, ["width"] = t.W, ["height"] = t.H, ["plain"] = t.Plain }).ToArray())
                    }
                }
            };
            if (alpha != "OPAQUE") merged["alphaMode"] = alpha;
            if (alpha == "MASK") merged["alphaCutoff"] = Number(first["alphaCutoff"]) ?? .5f;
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
                            uv[i] = new((tile.X + Math.Clamp(old[i].X, 0, 1) * tile.SourceW - tile.CropX) / width, (tile.Y + Math.Clamp(old[i].Y, 0, 1) * tile.SourceH - tile.CropY) / height);
                    }
                    primitive["attributes"]!["TEXCOORD_0"] = Add(MemoryMarshal.AsBytes(uv.AsSpan()),
                        new JsonObject { ["type"] = "VEC2", ["componentType"] = 5126, ["count"] = count }, 34962);
                    primitive["material"] = materials.Count - 1;
                    changed.Add(primitive);
                }
        }
        if (changed.Count == 0) return false;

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
                JsonNode? Accessor(JsonNode p, Func<JsonNode, JsonNode?> pick) => accessors[Rig.Index(pick(p))];
                bool Alike(Func<JsonNode, JsonNode?> pick) => parts.All(p => Accessor(p, pick)!["type"]!.ToString() == Accessor(parts[0], pick)!["type"]!.ToString() &&
                    Rig.Index(Accessor(p, pick)!["componentType"]) == Rig.Index(Accessor(parts[0], pick)!["componentType"]));
                // Parts that store their data differently stay separate; they still share the material.
                if (!parts[0]["attributes"]!.AsObject().All(a => Alike(p => p["attributes"]![a.Key])) ||
                    !(parts[0]["targets"]?.AsArray() ?? []).Select((t, i) => t!.AsObject().All(a => Alike(p => p["targets"]![i]![a.Key]))).All(x => x))
                {
                    result.AddRange(parts); continue;
                }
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
        return true;
    }

    // One material's look as a patch of pixels: the used part of its texture with the material's
    // tint baked in, or a small patch of its plain colour. Texture pixels are copied, never
    // resized, so nothing is blurred.
    static Tile Paint(JsonNode material, int id, (int[] pixels, int w, int h) texture, (Vector2 low, Vector2 high) used)
    {
        float[] factor = (material["pbrMetallicRoughness"]?["baseColorFactor"] is { } f ? Rig.ArrayOf(f) : [1, 1, 1, 1]).Select(c => Math.Clamp(c, 0, 1)).ToArray();
        int opacity = (int)MathF.Round(factor[3] * 255);
        if (texture.pixels == null)
        {
            var patch = new int[Swatch * Swatch];
            Array.Fill(patch, opacity << 24 | Rig.ToColor(factor));
            return new() { Material = id, W = Swatch, H = Swatch, Pixels = patch, Plain = true };
        }
        // One pixel more than the mesh reaches, because engines blend each point from its neighbours.
        int x0 = Math.Max(0, (int)MathF.Floor(used.low.X * texture.w - .5f) - 1), x1 = Math.Min(texture.w, (int)MathF.Ceiling(used.high.X * texture.w + .5f) + 1);
        int y0 = Math.Max(0, (int)MathF.Floor(used.low.Y * texture.h - .5f) - 1), y1 = Math.Min(texture.h, (int)MathF.Ceiling(used.high.Y * texture.h + .5f) + 1);
        if (x1 <= x0 || y1 <= y0) (x0, y0, x1, y1) = (0, 0, 1, 1);
        int w = x1 - x0, h = y1 - y0;
        var pixels = new int[w * h];
        for (int y = 0; y < h; y++) Array.Copy(texture.pixels, (y0 + y) * texture.w + x0, pixels, y * w, w);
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
        return new() { Material = id, W = w, H = h, CropX = x0, CropY = y0, SourceW = texture.w, SourceH = texture.h, Pixels = pixels };
    }

    // Places the patches in rows, tallest first, and picks the smallest sheet that holds them.
    // Sheet sides are powers of two because engines handle those best. Every patch sits on a
    // grid, with its gutter around it; plain colours come last on a coarser grid of their own.
    // Returns null if they would not fit on the largest sheet.
    static (int width, int height)? Pack(List<Tile> tiles)
    {
        var order = tiles.OrderBy(t => t.Plain).ThenByDescending(t => t.H).ThenByDescending(t => t.W).ThenBy(t => t.Material).ToList();
        static int Cell(int size) => (size + 2 * Gutter + Gutter - 1) / Gutter * Gutter;
        // Lays everything out for one sheet width and returns the height it needs.
        int Lay(int width, bool place)
        {
            int x = 0, y = 0, row = 0;
            bool plain = false;
            foreach (var t in order)
            {
                int w = t.Plain ? SwatchCell : Cell(t.W), h = t.Plain ? SwatchCell : Cell(t.H);
                if (t.Plain && !plain)
                {
                    plain = true; x = 0; y = (y + row + SwatchCell - 1) / SwatchCell * SwatchCell; row = 0;
                }
                if (x + w > width) { x = 0; y += row; row = 0; }
                if (place) { t.X = x + Gutter; t.Y = y + Gutter; }
                x += w; row = Math.Max(row, h);
            }
            return y + row;
        }
        (int width, int height)? best = null;
        for (int width = 64; width <= Largest; width *= 2)
        {
            if (order.Any(t => (t.Plain ? SwatchCell : Cell(t.W)) > width)) continue;
            int needed = Lay(width, false), height = 64;
            while (height < needed) height *= 2;
            if (height > Largest) continue;
            // The smallest sheet wins; between equals, the squarer one.
            if (best == null || (long)width * height < (long)best.Value.width * best.Value.height ||
                ((long)width * height == (long)best.Value.width * best.Value.height && Math.Abs(width - height) < Math.Abs(best.Value.width - best.Value.height)))
                best = (width, height);
        }
        if (best is var (w, _)) Lay(w, true);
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
    // It knows the kinds of data this exporter writes, not every glTF feature.
    static void Tidy(JsonNode g, MemoryStream bin)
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
