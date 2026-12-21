using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;

namespace Studio;

public sealed record ImportedGlbProp(Prop Prop, string ColorHex);

// Pure-C# glTF 2.0 (.glb) static prop importer.
// Reads meshes, node transforms, UVs (into FaceUvs), embedded PNG baseColor textures (into PaintPixels/PaintPng),
// and baseColorFactor tints cleanly into editable aRigStudio Props.
public static class GlbImport
{
    public static List<ImportedGlbProp> FromFile(string path, bool skipCollisionAndLods = true)
    {
        if (!File.Exists(path)) throw new FileNotFoundException($"GLB file not found: {path}");
        return FromBytes(File.ReadAllBytes(path), Path.GetFileNameWithoutExtension(path), skipCollisionAndLods);
    }

    public static List<ImportedGlbProp> FromBytes(byte[] glb, string defaultName = "Imported", bool skipCollisionAndLods = true)
    {
        if (glb.Length < 20 || BitConverter.ToUInt32(glb, 0) != 0x46546c67u)
            throw new InvalidDataException("Not a valid binary glTF 2.0 (.glb) file.");

        int jsonLen = BitConverter.ToInt32(glb, 12);
        string jsonText = Encoding.UTF8.GetString(glb, 20, jsonLen);
        var root = JsonNode.Parse(jsonText) ?? throw new InvalidDataException("Empty glTF JSON chunk.");

        int binHeader = 20 + ((jsonLen + 3) & ~3);
        byte[] bin = [];
        if (binHeader + 8 <= glb.Length && BitConverter.ToUInt32(glb, binHeader + 4) == 0x004e4942u)
        {
            int binLen = BitConverter.ToInt32(glb, binHeader);
            bin = new byte[Math.Min(binLen, glb.Length - (binHeader + 8))];
            Array.Copy(glb, binHeader + 8, bin, 0, bin.Length);
        }

        var accessors = root["accessors"]?.AsArray() ?? [];
        var views = root["bufferViews"]?.AsArray() ?? [];
        var meshes = root["meshes"]?.AsArray() ?? [];
        var nodes = root["nodes"]?.AsArray() ?? [];
        var materials = root["materials"]?.AsArray() ?? [];
        var textures = root["textures"]?.AsArray() ?? [];
        var images = root["images"]?.AsArray() ?? [];

        ReadOnlySpan<byte> SliceAccessor(int accIdx, out int count, out int compType, out string type, out int stride)
        {
            var acc = accessors[accIdx]!;
            int bvIdx = acc["bufferView"]!.GetValue<int>();
            var bv = views[bvIdx]!;
            int bvOff = bv["byteOffset"]?.GetValue<int>() ?? 0;
            int accOff = acc["byteOffset"]?.GetValue<int>() ?? 0;
            int bvLen = bv["byteLength"]!.GetValue<int>();
            stride = bv["byteStride"]?.GetValue<int>() ?? 0;
            count = acc["count"]!.GetValue<int>();
            compType = acc["componentType"]!.GetValue<int>();
            type = acc["type"]!.ToString();
            return bin.AsSpan(bvOff + accOff, Math.Min(bvLen - accOff, bin.Length - (bvOff + accOff)));
        }

        V[] ReadVec3(int accIdx)
        {
            var span = SliceAccessor(accIdx, out int count, out _, out _, out int stride);
            int step = stride > 0 ? stride : 12;
            var res = new V[count];
            for (int i = 0; i < count; i++)
                res[i] = MemoryMarshal.Read<V>(span.Slice(i * step, 12));
            return res;
        }

        Vector2[] ReadVec2(int accIdx)
        {
            var span = SliceAccessor(accIdx, out int count, out _, out _, out int stride);
            int step = stride > 0 ? stride : 8;
            var res = new Vector2[count];
            for (int i = 0; i < count; i++)
                res[i] = MemoryMarshal.Read<Vector2>(span.Slice(i * step, 8));
            return res;
        }

        int[] ReadIndices(int accIdx)
        {
            var span = SliceAccessor(accIdx, out int count, out int comp, out _, out int stride);
            var res = new int[count];
            if (comp == 5125)
            {
                int step = stride > 0 ? stride : 4;
                for (int i = 0; i < count; i++) res[i] = (int)MemoryMarshal.Read<uint>(span.Slice(i * step, 4));
            }
            else if (comp == 5123)
            {
                int step = stride > 0 ? stride : 2;
                for (int i = 0; i < count; i++) res[i] = MemoryMarshal.Read<ushort>(span.Slice(i * step, 2));
            }
            else if (comp == 5121)
            {
                int step = stride > 0 ? stride : 1;
                for (int i = 0; i < count; i++) res[i] = span[i * step];
            }
            return res;
        }

        M NodeLocal(JsonNode node)
        {
            if (node["matrix"] is JsonArray matArr && matArr.Count == 16)
            {
                var m = new float[16];
                for (int i = 0; i < 16; i++) m[i] = matArr[i]!.GetValue<float>();
                return new M(
                    m[0], m[1], m[2], m[3],
                    m[4], m[5], m[6], m[7],
                    m[8], m[9], m[10], m[11],
                    m[12], m[13], m[14], m[15]);
            }
            V t = node["translation"] is JsonArray ta ? new(ta[0]!.GetValue<float>(), ta[1]!.GetValue<float>(), ta[2]!.GetValue<float>()) : V.Zero;
            Quaternion r = node["rotation"] is JsonArray ra ? new(ra[0]!.GetValue<float>(), ra[1]!.GetValue<float>(), ra[2]!.GetValue<float>(), ra[3]!.GetValue<float>()) : Quaternion.Identity;
            V s = node["scale"] is JsonArray sa ? new(sa[0]!.GetValue<float>(), sa[1]!.GetValue<float>(), sa[2]!.GetValue<float>()) : V.One;
            return M.CreateScale(s) * M.CreateFromQuaternion(r) * M.CreateTranslation(t);
        }

        // Compute world matrices for all scene nodes
        var worldMats = new M[nodes.Count];
        Array.Fill(worldMats, M.Identity);
        var hasParent = new bool[nodes.Count];
        for (int i = 0; i < nodes.Count; i++)
            if (nodes[i]?["children"] is JsonArray ch)
                foreach (var c in ch) hasParent[c!.GetValue<int>()] = true;

        void WalkNode(int idx, M parentWorld)
        {
            M w = NodeLocal(nodes[idx]!) * parentWorld;
            worldMats[idx] = w;
            if (nodes[idx]?["children"] is JsonArray ch)
                foreach (var c in ch) WalkNode(c!.GetValue<int>(), w);
        }
        for (int i = 0; i < nodes.Count; i++)
            if (!hasParent[i]) WalkNode(i, M.Identity);

        (int[]? pixels, int w, int h, string colorHex) ReadMaterial(int matIdx)
        {
            if (matIdx < 0 || matIdx >= materials.Count) return (null, 0, 0, "C8CFD8");
            var mat = materials[matIdx]!;
            var pbr = mat["pbrMetallicRoughness"];
            string hex = "C8CFD8";
            if (pbr?["baseColorFactor"] is JsonArray cf && cf.Count >= 3)
            {
                static int ToSrgbByte(float lin) => Math.Clamp((int)MathF.Round(MathF.Pow(Math.Clamp(lin, 0f, 1f), 1f / 2.2f) * 255f), 0, 255);
                int r = ToSrgbByte(cf[0]!.GetValue<float>());
                int g = ToSrgbByte(cf[1]!.GetValue<float>());
                int b = ToSrgbByte(cf[2]!.GetValue<float>());
                hex = $"{r:X2}{g:X2}{b:X2}";
            }
            if (pbr?["baseColorTexture"]?["index"] is { } texNode)
            {
                int texIdx = texNode.GetValue<int>();
                if (texIdx >= 0 && texIdx < textures.Count && textures[texIdx]?["source"] is { } imgNode)
                {
                    int imgIdx = imgNode.GetValue<int>();
                    if (imgIdx >= 0 && imgIdx < images.Count && images[imgIdx]?["bufferView"] is { } bvNode)
                    {
                        var bv = views[bvNode.GetValue<int>()]!;
                        int off = bv["byteOffset"]?.GetValue<int>() ?? 0;
                        int len = bv["byteLength"]!.GetValue<int>();
                        if (off + len <= bin.Length)
                        {
                            var imgBytes = bin.AsSpan(off, len).ToArray();
                            if (imgBytes.Length >= 8 && imgBytes[0] == 137 && imgBytes[1] == 80)
                            {
                                var (px, iw, ih) = Png.Read(imgBytes);
                                return (px, iw, ih, hex);
                            }
                        }
                    }
                }
            }
            return (null, 0, 0, hex);
        }

        var results = new List<ImportedGlbProp>();

        void ImportMesh(int meshIdx, string nodeName, M worldMat)
        {
            if (meshIdx < 0 || meshIdx >= meshes.Count) return;
            var mesh = meshes[meshIdx]!;
            string baseName = string.IsNullOrWhiteSpace(nodeName) ? (mesh["name"]?.ToString() ?? defaultName) : nodeName;
            if (skipCollisionAndLods && (baseName.StartsWith("UCX_", StringComparison.OrdinalIgnoreCase)
                || baseName.EndsWith("_LOD1", StringComparison.OrdinalIgnoreCase)
                || baseName.EndsWith("_LOD2", StringComparison.OrdinalIgnoreCase)))
                return;

            var prims = mesh["primitives"]?.AsArray() ?? [];
            for (int pi = 0; pi < prims.Count; pi++)
            {
                var pr = prims[pi]!;
                var attr = pr["attributes"]!;
                if (attr["POSITION"] == null) continue;

                var rawPos = ReadVec3(attr["POSITION"]!.GetValue<int>());
                var rawUv = attr["TEXCOORD_0"] != null ? ReadVec2(attr["TEXCOORD_0"]!.GetValue<int>()) : null;
                int[] rawIdx = pr["indices"] != null
                    ? ReadIndices(pr["indices"]!.GetValue<int>())
                    : Enumerable.Range(0, rawPos.Length).ToArray();

                // Deduplicate spatially coincident vertices so sculpt/edit neighbors stay welded cleanly!
                var weldMap = new Dictionary<(int, int, int), int>(rawPos.Length);
                var pts = new List<V>(rawPos.Length);
                var remap = new int[rawPos.Length];
                for (int i = 0; i < rawPos.Length; i++)
                {
                    V wp = V.Transform(rawPos[i], worldMat);
                    var key = ((int)MathF.Round(wp.X * 10000f), (int)MathF.Round(wp.Y * 10000f), (int)MathF.Round(wp.Z * 10000f));
                    if (!weldMap.TryGetValue(key, out int id))
                    {
                        id = pts.Count;
                        weldMap[key] = id;
                        pts.Add(wp);
                    }
                    remap[i] = id;
                }

                var faces = new List<int[]>(rawIdx.Length / 3);
                var faceUvs = rawUv != null ? new List<Vector2[]>(rawIdx.Length / 3) : null;
                for (int t = 0; t + 2 < rawIdx.Length; t += 3)
                {
                    int ia = rawIdx[t], ib = rawIdx[t + 1], ic = rawIdx[t + 2];
                    int a = remap[ia], b = remap[ib], c = remap[ic];
                    if (a == b || b == c || c == a) continue;
                    faces.Add([a, b, c]);
                    faceUvs?.Add([rawUv![ia], rawUv[ib], rawUv[ic]]);
                }
                if (pts.Count < 3 || faces.Count == 0) continue;

                int matIdx = pr["material"]?.GetValue<int>() ?? -1;
                var (px, iw, ih, hex) = ReadMaterial(matIdx);
                string partName = prims.Count == 1 ? baseName : $"{baseName}_{pi + 1}";
                var prop = new Prop
                {
                    Name = partName,
                    Points = pts,
                    Faces = faces,
                    Smooth = true,
                    FaceUvs = faceUvs
                };
                if (px != null && iw > 0 && ih > 0 && faceUvs != null)
                {
                    prop.PaintPixels = px;
                    prop.PaintWidth = iw;
                    prop.PaintHeight = ih;
                    prop.SyncPaintPng();
                }
                prop.SanitizeAfterTopologyChange();
                results.Add(new ImportedGlbProp(prop, hex));
            }
        }

        if (nodes.Count > 0)
        {
            for (int i = 0; i < nodes.Count; i++)
                if (nodes[i]?["mesh"] is { } mNode)
                    ImportMesh(mNode.GetValue<int>(), nodes[i]?["name"]?.ToString() ?? defaultName, worldMats[i]);
        }
        else
        {
            for (int m = 0; m < meshes.Count; m++)
                ImportMesh(m, meshes[m]?["name"]?.ToString() ?? defaultName, M.Identity);
        }

        return results;
    }
}
