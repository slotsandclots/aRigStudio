using System.Runtime.InteropServices;
using System.Text;
namespace Studio;

public static class Export
{
    static JsonNode J(object value) => JsonSerializer.SerializeToNode(value)!;
    static float[] XYZ(V v) => [v.X, v.Y, v.Z];
    static float[] XYZW(Quaternion q) => [q.X, q.Y, q.Z, q.W];
    static float[] Linear(string color)
    {
        float Channel(int i)
        {
            float c = Convert.ToByte(color.Substring(i, 2), 16) / 255f;
            return c < .04045f ? c / 12.92f : MathF.Pow((c + .055f) / 1.055f, 2.4f);
        }
        return [Channel(0), Channel(2), Channel(4), 1];
    }
    // The profile sets what the bones are called in the file and whether a built-in character's
    // materials are gathered into a handful (see ExportProfiles.cs and MaterialMerge.cs).
    public static byte[] Glb(Scene original, Rig rig, ExportProfile? profile = null)
    {
        profile ??= ExportProfiles.Neutral;
        if (original.Model == "Empty" && original.Props.Count == 0) throw new InvalidOperationException("Add a mesh to export first.");
        var s = Scene.Read(original.Pack());
        var g = rig.Source.DeepClone();
        var nodes = g["nodes"]!.AsArray();
        var roots = g["scenes"]![0]!["nodes"]!.AsArray();
        var materials = g["materials"]!.AsArray();
        var meshes = g["meshes"]!.AsArray();
        var views = g["bufferViews"]!.AsArray();
        var accessors = g["accessors"]!.AsArray();
        using var bin = new MemoryStream();
        bin.Write(rig.Bin);
        rig.Style(s);
        foreach (var part in rig.Parts.Where(p => p.Styled))
        {
            void Overwrite(int index, V[] values, bool bounds)
            {
                var a = accessors[index]!;
                var view = views[Rig.Index(a["bufferView"])]!;
                var bytes = MemoryMarshal.AsBytes(values.AsSpan());
                if (bytes.Length != Rig.Index(view["byteLength"])) throw new InvalidDataException("Mesh size changed.");
                bin.Position = Rig.Index(view["byteOffset"]);
                bin.Write(bytes);
                if (bounds)
                {
                    a["min"] = J(XYZ(values.Aggregate(V.Min)));
                    a["max"] = J(XYZ(values.Aggregate(V.Max)));
                }
            }
            Overwrite(part.PositionAccessor, part.Vertices, true);
            Overwrite(part.NormalAccessor, part.Normals, false);
        }
        bin.Position = bin.Length;
        int? paintSampler = null;
        int PaintTexture(Surface map)
        {
            var images = (g["images"] ??= new JsonArray()).AsArray();
            var textures = (g["textures"] ??= new JsonArray()).AsArray();
            if (paintSampler == null)
            {
                var samplers = (g["samplers"] ??= new JsonArray()).AsArray();
                paintSampler = samplers.Count;
                // Linear filtering, clamp both edges so the opposite edge never bleeds in.
                samplers.Add(J(new { magFilter = 9729, minFilter = 9729, wrapS = 33071, wrapT = 33071 }));
            }
            var png = Png.Write(map.Pixels!, map.W, map.H);
            images.Add(J(new { bufferView = views.Count, mimeType = "image/png" }));
            views.Add(J(new { buffer = 0, byteOffset = bin.Length, byteLength = png.Length }));
            bin.Write(png);
            // Padding belongs to the GLB buffer, outside the PNG's view.
            while ((bin.Length & 3) != 0) bin.WriteByte(0);
            textures.Add(J(new { sampler = paintSampler.Value, source = images.Count - 1 }));
            return textures.Count - 1;
        }
        int Buffer<T>(T[] data, string type, int component, int target = 0, float[]? min = null, float[]? max = null) where T : struct
        {
            var bytes = MemoryMarshal.AsBytes(data.AsSpan());
            var view = J(new { buffer = 0, byteOffset = bin.Length, byteLength = bytes.Length });
            if (target != 0) view["target"] = target;
            var a = J(new { bufferView = views.Count, type, componentType = component, count = data.Length });
            if (min != null) { a["min"] = J(min); a["max"] = J(max!); }
            views.Add(view); accessors.Add(a); bin.Write(bytes);
            return accessors.Count - 1;
        }
        foreach (var mat in materials)
            if (s.Colors.TryGetValue(mat!["name"]!.ToString(), out string? color))
                mat["pbrMetallicRoughness"]!["baseColorFactor"] = J(Linear(color));
        var ids = rig.Base.Select((b, i) => (b.Name, i)).ToDictionary(x => x.Name, x => x.i);
        void Add(string id, string name, string parent)
        {
            ids.Add(id, nodes.Count);
            if (parent == "") roots.Add(nodes.Count);
            else (nodes[ids[parent]]!["children"] ??= new JsonArray()).AsArray().Add(nodes.Count);
            nodes.Add(J(new { name }));
        }
        foreach (var j in s.Joints) Add(j.Name, j.Name, j.Parent);
        // Append only to the export copy, after the objects that parent unskinned hair.
        var hairMaps = new Dictionary<Prop, Surface>();
        foreach (var owner in s.Props.ToArray())
        {
            if (owner.Hair is not { Visible: true } || owner.BuildHair() is not { } hair) continue;
            hair.Mesh.Check();
            hairMaps.Add(hair.Mesh, hair.Map);
            s.Props.Add(hair.Mesh);
        }
        var bound = new HashSet<string>();
        foreach (var p in s.Props)
        {
            Add(p.Id, p.Name, p.Parent);
            string color = s.Colors.GetValueOrDefault(p.Id, "94B8EB");
            var hairMap = hairMaps.GetValueOrDefault(p);
            var map = hairMap ?? p.PortraitSurface(Convert.ToInt32(color, 16));
            if (map != null && map.Uv.Length != p.Points.Count)
                throw new InvalidDataException("Texture coordinates must match the mesh points.");
            // Portraits mask the back of the head. Hair uses its map on every face.
            var front = map == null || hairMap != null ? null : p.Faces.Select(p.PortraitFront).ToArray();
            var uv = map == null ? null : new List<Vector2>();
            var backCopies = new Dictionary<int, int>();
            var influences = new List<Influence>();
            var pos = new List<V>(); var normals = new List<V>(); var indices = new List<int>();
            V low = new(float.MaxValue), high = new(float.MinValue);
            if (p.Smooth)
            {
                pos.AddRange(p.Points); normals.AddRange(p.Normals(p.Points));
                if (p.Skin != null) influences.AddRange(p.Skin.Weights);
                if (hairMap != null) uv!.AddRange(hairMap.Uv);
                else if (map != null)
                {
                    uv!.AddRange(new Vector2[p.Points.Count]);
                    for (int i = 0; i < p.Faces.Count; i++)
                        if (front![i])
                            foreach (int j in p.Faces[i]) uv[j] = map.Uv[j];
                }
                low = pos.Aggregate(V.Min); high = pos.Aggregate(V.Max);
            }
            // Only split shared points where the back needs a different UV.
            int BackIndex(int j)
            {
                if (uv![j] == Vector2.Zero) return j;
                if (backCopies.TryGetValue(j, out int copy)) return copy;
                copy = pos.Count;
                backCopies.Add(j, copy);
                pos.Add(pos[j]); normals.Add(normals[j]); uv.Add(Vector2.Zero);
                if (p.Skin != null) influences.Add(influences[j]);
                return copy;
            }
            for (int i = 0; i < p.Faces.Count; i++)
            {
                var f = p.Faces[i]; int start = pos.Count;
                bool back = front != null && !front[i];
                if (p.Smooth)
                {
                    foreach (var (a, b, c) in Polygon.Triangles(p, i))
                    {
                        if (back) indices.AddRange([BackIndex(f[a]), BackIndex(f[b]), BackIndex(f[c])]);
                        else indices.AddRange([f[a], f[b], f[c]]);
                    }
                    continue;
                }
                var n = p.Normal(i);
                foreach (int j in f)
                {
                    var v = p.Points[j]; pos.Add(v); normals.Add(n);
                    uv?.Add(back ? Vector2.Zero : map!.Uv[j]);
                    if (p.Skin != null) influences.Add(p.Skin.Weights[j]);
                    low = V.Min(v, low); high = V.Max(v, high);
                }
                foreach (var (a, b, c) in Polygon.Triangles(p, i)) indices.AddRange([start + a, start + b, start + c]);
            }
            int position = Buffer(pos.ToArray(), "VEC3", 5126, 34962, XYZ(low), XYZ(high));
            int normal = Buffer(normals.ToArray(), "VEC3", 5126, 34962);
            int index = Buffer(indices.ToArray(), "SCALAR", 5125, 34963);
            var primitive = J(new { attributes = new { POSITION = position, NORMAL = normal }, indices = index, material = materials.Count });
            if (p.Skin is { } skin)
            {
                bound.Add(p.Id);
                var skins = (g["skins"] ??= new JsonArray()).AsArray();
                nodes[ids[p.Id]]!["skin"] = skins.Count;
                int inverse = Buffer(skin.Inverse, "MAT4", 5126);
                skins.Add(J(new { joints = skin.Names.Select(n => ids[n]).ToArray(), inverseBindMatrices = inverse }));
                var joints = new ushort[influences.Count * 4];
                var weights = new Vector4[influences.Count];
                for (int i = 0; i < influences.Count; i++)
                {
                    // Up to four joints per point, which is also the most Unreal and Unity read from
                    // a glTF file. Engines want each joint once, the strongest first, shares that add
                    // up to exactly 1, and joint 0 in an unused slot.
                    var shares = influences[i].ToMix().Where(x => x.Value > 1e-6f).OrderByDescending(x => x.Value).ToArray();
                    float total = shares.Sum(x => x.Value);
                    for (int k = 0; k < shares.Length; k++)
                    {
                        joints[i * 4 + k] = (ushort)shares[k].Key;
                        weights[i][k] = shares[k].Value / total;
                    }
                }
                int jointAccessor = Buffer(joints, "VEC4", 5123, 34962);
                accessors[jointAccessor]!["count"] = influences.Count;
                primitive["attributes"]!["JOINTS_0"] = jointAccessor;
                primitive["attributes"]!["WEIGHTS_0"] = Buffer(weights, "VEC4", 5126, 34962);
            }
            var material = J(new
            {
                name = p.Name,
                doubleSided = true,
                pbrMetallicRoughness = new
                {
                    // Painted maps already include their base color.
                    baseColorFactor = map == null ? Linear(color) : new float[] { 1, 1, 1, 1 },
                    metallicFactor = 0,
                    roughnessFactor = .75
                }
            });
            if (map != null)
            {
                primitive["attributes"]!["TEXCOORD_0"] = Buffer(uv!.ToArray(), "VEC2", 5126, 34962);
                material["pbrMetallicRoughness"]!["baseColorTexture"] = J(new { index = PaintTexture(map) });
            }
            materials.Add(material);
            nodes[ids[p.Id]]!["mesh"] = meshes.Count;
            meshes.Add(J(new { name = p.Name, primitives = new[] { primitive } }));
        }
        // Sample at the editor's frame rate so Euler turns and facial curves play consistently.
        var origins = rig.Base.Concat(s.Joints).ToDictionary(x => x.Name, x => x.Offset);
        var times = Enumerable.Range(0, s.End + 1).Select(i => (float)i / Scene.Fps).ToArray();
        var tracks = new List<Dictionary<string, float>>();
        var animated = s.Tracks();
        if (s.Keys.Count > 0) foreach (int i in Enumerable.Range(0, times.Length))
        {
            s.Seek(i, animated); tracks.Add(new(s.Values));
        }
        var channels = new JsonArray(); var samplers = new JsonArray();
        int input = -1;
        void Channel(int node, string path, Func<float[]> read)
        {
            if (tracks.Count == 0) return;
            var values = new List<float>();
            float[]? first = null;
            bool changes = false;
            foreach (var track in tracks)
            {
                s.Values = track;
                var v = read();
                first ??= v;
                if (!first.SequenceEqual(v)) changes = true;
                values.AddRange(v);
            }
            s.Values = tracks[0];
            if (!changes) return;
            if (input < 0) input = Buffer(times, "SCALAR", 5126, 0, [0], [times[^1]]);
            var type = path == "weights" ? "SCALAR" : path == "rotation" ? "VEC4" : "VEC3";
            int output = Buffer(values.ToArray(), type, 5126);
            accessors[output]!["count"] = path == "weights" ? values.Count : times.Length;
            channels.Add(J(new { sampler = samplers.Count, target = new { node, path } }));
            samplers.Add(J(new { input, output, interpolation = "LINEAR" }));
        }
        if (tracks.Count > 0) s.Values = tracks[0];
        foreach (var (id, i) in ids)
        {
            if (bound.Contains(id)) continue;
            float[] Position() => XYZ(origins.GetValueOrDefault(id) + s.Move(id));
            float[] Rotation() => XYZW(s.Rotation(id));
            nodes[i]!["translation"] = J(Position());
            nodes[i]!["rotation"] = J(Rotation());
            nodes[i]!["scale"] = J(XYZ(s.Scale(id)));
            Channel(i, "translation", Position);
            Channel(i, "rotation", Rotation);
        }
        if (rig.Expressions.Length > 0)
        {
            int face = rig.Base.Count + 1;
            meshes[1]!["weights"] = J(rig.Face(s));
            Channel(face, "weights", () => rig.Face(s));
        }
        if (channels.Count > 0) g["animations"] = new JsonArray(new JsonObject
        {
            ["name"] = s.Clip,
            ["channels"] = channels,
            ["samplers"] = samplers
        });
        // Engine exports gather the character's materials into a handful. If that cannot be done
        // the file is left as it was, and says so, which is still a complete export.
        if (profile.MergeMaterials && rig.Base.Count > 0)
            (g["asset"]!["extras"] ??= new JsonObject())["materials"] =
                MaterialMerge.Apply(g, bin, rig.Source["materials"]!.AsArray().Count, rig.Source["meshes"]!.AsArray().Count) ? "merged" : "separate";
        // Rename the bones for the chosen engine last, because everything above finds them by
        // the editor's own names. Engines need every bone name to be different, and Unreal
        // ignores capitals when it compares them, so a joint the user added whose name is
        // already taken gets a number. So does any other object that shares a bone's name.
        // The neutral export keeps every name exactly as the editor shows it.
        bool neutral = profile.Bones.Count == 0;
        var taken = new HashSet<string>(neutral ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
        string Free(string wanted)
        {
            string name = wanted;
            for (int n = 2; !taken.Add(name); n++) name = wanted + "_" + n;
            return name;
        }
        var bones = rig.Base.Concat(s.Joints).ToList();
        foreach (var bone in bones) nodes[ids[bone.Name]]!["name"] = Free(profile.Name(bone.Name));
        if (!neutral)
        {
            var boneNodes = bones.Select(b => ids[b.Name]).ToHashSet();
            for (int i = 0; i < nodes.Count; i++)
                if (!boneNodes.Contains(i) && nodes[i]!["name"] is { } name) nodes[i]!["name"] = Free(name.ToString());
            (g["asset"]!["extras"] ??= new JsonObject())["boneNames"] = profile.Id;
        }
        g["buffers"]![0]!["byteLength"] = bin.Length;
        var json = Encoding.UTF8.GetBytes(g.ToJsonString());
        int padded = (json.Length + 3) & ~3;
        using var result = new MemoryStream();
        using var writer = new BinaryWriter(result);
        writer.Write(0x46546c67); writer.Write(2); writer.Write(28 + padded + (int)bin.Length);
        writer.Write(padded); writer.Write(0x4e4f534a); writer.Write(json);
        for (int i = json.Length; i < padded; i++) writer.Write((byte)32);
        writer.Write((int)bin.Length); writer.Write(0x004e4942); bin.WriteTo(result);
        return result.ToArray();
    }
}
