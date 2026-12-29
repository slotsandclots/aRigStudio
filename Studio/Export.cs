using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
namespace Studio;

public static partial class Export
{
    static readonly byte[] PngSignature = [137, 80, 78, 71, 13, 10, 26, 10];
    static readonly uint[] PngCrc = Enumerable.Range(0, 256).Select(n =>
    {
        uint c = (uint)n;
        for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xedb88320 ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    static JsonNode J(object value) => JsonSerializer.SerializeToNode(value)!;
    static float[] XYZ(V v) => [v.X, v.Y, v.Z];
    static float[] XYZW(Quaternion q) => [q.X, q.Y, q.Z, q.W];
    static float[] Linear(string color, float alpha = 1f)
    {
        float Channel(int i)
        {
            float c = Convert.ToByte(color.Substring(i, 2), 16) / 255f;
            return c < .04045f ? c / 12.92f : MathF.Pow((c + .055f) / 1.055f, 2.4f);
        }
        return [Channel(0), Channel(2), Channel(4), alpha];
    }
    static float[] LinearRgb(int rgb, float alpha = 1f)
    {
        static float Ch(int b)
        {
            float c = b / 255f;
            return c < .04045f ? c / 12.92f : MathF.Pow((c + .055f) / 1.055f, 2.4f);
        }
        return [Ch((rgb >> 16) & 255), Ch((rgb >> 8) & 255), Ch(rgb & 255), alpha];
    }

    // Classifies a Surface into one of 5 clean anime character material groups when MaterialGroup is unset.
    public static string InferMaterialGroup(Surface surface)
    {
        if (!string.IsNullOrWhiteSpace(surface.MaterialGroup)) return surface.MaterialGroup.Trim();
        string n = surface.Name.ToLowerInvariant();
        if (n.Contains("face") || n.Contains("eye") || n.Contains("iris") || n.Contains("brow") ||
            n.Contains("lash") || n.Contains("mouth") || n.Contains("lip") || n.Contains("tooth") ||
            n.Contains("teeth") || n.Contains("tongue") || n.Contains("highlight") || n.Contains("cheek") ||
            n.Contains("blush"))
            return "Face";
        if (n.Contains("hair") || n.Contains("bang") || n.Contains("ponytail") || n.Contains("ahoge") || n.Contains("braid"))
            return "Hair";
        if (n.Contains("skin") || n.Contains("body") || n.Contains("neck"))
            return "Skin";
        if (n.Contains("halo") || n.Contains("ear") || n.Contains("tail") || n.Contains("bow") ||
            n.Contains("choker") || n.Contains("ribbon") || n.Contains("garter") || n.Contains("buckle") ||
            n.Contains("stud") || n.Contains("jewel") || n.Contains("ring") || n.Contains("collar") ||
            n.Contains("acc") || n.Contains("glass") || n.Contains("hat") || n.Contains("metal") ||
            n.Contains("gold") || n.Contains("brass") || n.Contains("wing") || n.Contains("horn"))
            return "Accessories";
        return "Outfit";
    }

    // The profile sets what the bones are called in the file and whether a built-in character's
    // materials are gathered into a handful (see ExportProfiles.cs and MaterialMerge.cs).
    // When rig.Procedural is true or groupMaterials is true, serializes a fresh glTF 2.0 binary
    // directly from Rig data with optional material consolidation into per-group texture atlases.
    public static byte[] Glb(Scene original, Rig rig, ExportProfile? profile = null, bool groupMaterials = false)
    {
        profile ??= ExportProfiles.Neutral;
        if (original.Model == "Empty" && original.Props.Count == 0 && !rig.Procedural && rig.Parts.Count == 0)
            throw new InvalidOperationException("Add a mesh to export first.");

        if (rig.Procedural || groupMaterials)
            return BuildProceduralOrGroupedGlb(original, rig, profile, groupMaterials);

        var s = Scene.Read(original.Pack());
        s.PrepareExport();
        rig.MatchPaint(s);
        var g = rig.Source.DeepClone();
        var nodes = g["nodes"]!.AsArray();
        var roots = g["scenes"]![0]!["nodes"]!.AsArray();
        var materials = g["materials"]!.AsArray();
        var meshes = g["meshes"]!.AsArray();
        var views = g["bufferViews"]!.AsArray();
        var accessors = g["accessors"]!.AsArray();
        using var bin = new MemoryStream();
        bin.Write(rig.Bin);
        rig.WritePaint(g, bin);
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
            if (s.TintFor(mat!["name"]!.ToString()) is { } color)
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
        var bound = new HashSet<string>();
        var bufDel = new BufferDelegate
        {
            Vec3 = Buffer,
            Vec2 = Buffer,
            Vec4 = Buffer,
            UShort = Buffer,
            Int32 = Buffer,
            Mat4 = Buffer
        };
        var (clips, frames) = PrepareAnimation(s);
        var shapes = AppendProps(s, g, nodes, materials, meshes, accessors, ids, bound, bufDel, PaintTexture, Add);
        var origins = rig.Base.Concat(s.Joints).ToDictionary(x => x.Name, x => x.Offset);
        var moving = new List<Moving>();
        void Moves(int node, string path, Func<float[]> read) => moving.Add(new(node, path, read, read()));
        foreach (var (id, i) in ids)
        {
            if (bound.Contains(id)) continue;
            float[] Position() => XYZ(origins.GetValueOrDefault(id) + s.Move(id));
            float[] Rotation() => XYZW(s.Rotation(id));
            nodes[i]!["translation"] = J(Position());
            nodes[i]!["rotation"] = J(Rotation());
            nodes[i]!["scale"] = J(XYZ(s.Scale(id)));
            Moves(i, "translation", Position);
            Moves(i, "rotation", Rotation);
        }
        AddOwnTargets(g, rig, moves => Buffer(moves, "VEC3", 5126, 0, XYZ(moves.Aggregate(V.Min)), XYZ(moves.Aggregate(V.Max))));
        if (rig.Expressions.Length > 0)
        {
            var (morphMesh, morphNode) = FindMorphTargetMeshAndNode(g, rig.Base.Count);
            if (morphMesh >= 0 && morphNode >= 0)
            {
                meshes[morphMesh]!["weights"] = J(rig.Face(s));
                Moves(morphNode, "weights", () => rig.Face(s));
            }
        }
        moving.AddRange(shapes);
        AddAnimations(g, s, clips, frames, moving, accessors, Buffer);
        // Engine exports gather the character's materials into a handful. If that cannot be done
        // the file is left as it was, and says so, which is still a complete export.
        var animeLook = profile.MergeMaterials && rig.Base.Count > 0 ? new AnimeLook() : null;
        animeLook?.Attach(g, bin, rig, rig.Source["meshes"]!.AsArray().Count);
        if (profile.MergeMaterials && rig.Base.Count > 0)
            (g["asset"]!["extras"] ??= new JsonObject())["materials"] =
                MaterialMerge.Apply(g, bin, rig.Source["materials"]!.AsArray().Count, rig.Source["meshes"]!.AsArray().Count) ? "merged" : "separate";
        animeLook?.MarkAll(g, rig);
        animeLook?.Write(g, s.Render);
        if (profile.OneMesh) JoinFaceToBody(g, bin, ids, rig.Base.Count);
        var finalBoneNames = RenameNodesForProfile(g, nodes, rig, s, ids, profile);
        AppendSpringBoneExtras(g, s, rig, ids, finalBoneNames);
        return PackGlb(g, bin);
    }

    // One thing an animation can move, and the value the file holds for it when nothing plays.
    sealed record Moving(int Node, string Path, Func<float[]> Read, float[] Rest);

    // Capture other clips before sampling. Props, bones and faces all rest at the active
    // clip's first frame, or at the current pose if that clip has no keys.
    static (List<ExportClip> Clips, List<Dictionary<string, float>> Frames) PrepareAnimation(Scene s)
    {
        var clips = s.ExportClips();
        var frames = clips.First(c => c.Active).Frames();
        if (frames.Count > 0) s.Values = frames[0];
        return (clips, frames);
    }

    // Writes each clip that has keys as its own named animation, sampled at every frame.
    static void AddAnimations(JsonNode g, Scene s, List<ExportClip> clips, List<Dictionary<string, float>> current, List<Moving> moving,
        JsonArray accessors, Func<float[], string, int, int, float[]?, float[]?, int> buffer)
    {
        var rest = s.Values;
        var animations = new JsonArray();
        foreach (var clip in clips)
        {
            var frames = clip.Active ? current : clip.Frames();
            if (frames.Count == 0) continue;
            var channels = new JsonArray(); var samplers = new JsonArray();
            int input = -1;
            void Channel(Moving m, bool always = false)
            {
                var values = new List<float>();
                float[]? first = null;
                bool changes = always;
                foreach (var pose in frames)
                {
                    s.Values = pose;
                    var v = m.Read();
                    first ??= v;
                    if (!first.SequenceEqual(v)) changes = true;
                    values.AddRange(v);
                }
                // A part that stays still needs no channel, unless this clip holds it somewhere
                // else than the file does: otherwise the edited clip's pose would show through.
                if (!changes && (clips.Count == 1 || first!.SequenceEqual(m.Rest))) return;
                if (input < 0)
                {
                    var times = Enumerable.Range(0, frames.Count).Select(i => (float)i / Scene.Fps).ToArray();
                    input = buffer(times, "SCALAR", 5126, 0, [0], [times[^1]]);
                }
                var type = m.Path == "weights" ? "SCALAR" : m.Path == "rotation" ? "VEC4" : "VEC3";
                int output = buffer(values.ToArray(), type, 5126, 0, null, null);
                accessors[output]!["count"] = m.Path == "weights" ? values.Count : frames.Count;
                channels.Add(J(new { sampler = samplers.Count, target = new { node = m.Node, path = m.Path } }));
                samplers.Add(J(new { input, output, interpolation = "LINEAR" }));
            }
            foreach (var m in moving) Channel(m);
            // Next to other clips, a held pose still has to arrive under its own name.
            if (channels.Count == 0 && clips.Count > 1 && moving.Count > 0) Channel(moving[0], always: true);
            if (channels.Count > 0) animations.Add(new JsonObject { ["name"] = clip.Name, ["channels"] = channels, ["samplers"] = samplers });
        }
        s.Values = rest;
        if (animations.Count > 0) g["animations"] = animations;
    }

    static byte[] BuildProceduralOrGroupedGlb(Scene original, Rig rig, ExportProfile profile, bool groupMaterials, AvatarPaint? avatar = null)
    {
        var s = Scene.Read(original.Pack());
        s.PrepareExport();
        rig.MatchPaint(s);
        rig.Style(s);

        var g = JsonNode.Parse("""{"asset":{"version":"2.0","generator":"aRigStudio"},"scene":0,"scenes":[{"nodes":[]}],"nodes":[],"materials":[],"meshes":[],"accessors":[],"bufferViews":[],"buffers":[{}]}""")!;
        var nodes = g["nodes"]!.AsArray();
        var roots = g["scenes"]![0]!["nodes"]!.AsArray();
        var materials = g["materials"]!.AsArray();
        var meshes = g["meshes"]!.AsArray();
        var views = g["bufferViews"]!.AsArray();
        var accessors = g["accessors"]!.AsArray();
        using var bin = new MemoryStream();

        void Pad4()
        {
            while ((bin.Length & 3) != 0) bin.WriteByte(0);
        }

        int Buffer<T>(T[] data, string type, int component, int target = 0, float[]? min = null, float[]? max = null) where T : struct
        {
            Pad4();
            var bytes = MemoryMarshal.AsBytes(data.AsSpan());
            var view = J(new { buffer = 0, byteOffset = bin.Length, byteLength = bytes.Length });
            if (target != 0) view["target"] = target;
            var a = J(new { bufferView = views.Count, type, componentType = component, count = data.Length });
            if (min != null) { a["min"] = J(min); a["max"] = J(max!); }
            views.Add(view); accessors.Add(a); bin.Write(bytes);
            Pad4();
            return accessors.Count - 1;
        }

        int? linearSampler = null;
        int? clampSampler = null;
        int AddPngTexture(int[] pixels, int w, int h, bool clamp)
        {
            var images = (g["images"] ??= new JsonArray()).AsArray();
            var textures = (g["textures"] ??= new JsonArray()).AsArray();
            var samplers = (g["samplers"] ??= new JsonArray()).AsArray();
            int samplerIndex;
            if (clamp)
            {
                if (clampSampler == null)
                {
                    clampSampler = samplers.Count;
                    samplers.Add(J(new { magFilter = 9729, minFilter = 9729, wrapS = 33071, wrapT = 33071 }));
                }
                samplerIndex = clampSampler.Value;
            }
            else
            {
                if (linearSampler == null)
                {
                    linearSampler = samplers.Count;
                    samplers.Add(J(new { magFilter = 9729, minFilter = 9729, wrapS = 10497, wrapT = 10497 }));
                }
                samplerIndex = linearSampler.Value;
            }
            Pad4();
            byte[] png = WritePngAuto(pixels, w, h);
            images.Add(J(new { bufferView = views.Count, mimeType = "image/png" }));
            views.Add(J(new { buffer = 0, byteOffset = bin.Length, byteLength = png.Length }));
            bin.Write(png);
            Pad4();
            textures.Add(J(new { sampler = samplerIndex, source = images.Count - 1 }));
            return textures.Count - 1;
        }

        int PortraitTexture(Surface portrait) => AddPngTexture(portrait.Pixels!, portrait.W, portrait.H, clamp: true);

        // 1. Skeleton bone nodes (rig.Base followed by s.Joints).
        var ids = new Dictionary<string, int>(rig.Base.Count + s.Joints.Count + 8);
        foreach (var b in rig.Base)
        {
            ids[b.Name] = nodes.Count;
            nodes.Add(J(new { name = b.Name }));
        }
        foreach (var b in rig.Base)
        {
            int idx = ids[b.Name];
            if (b.Parent == "" || !ids.TryGetValue(b.Parent, out int parentIdx))
                roots.Add(idx);
            else
                (nodes[parentIdx]!["children"] ??= new JsonArray()).AsArray().Add(idx);
        }

        void AddNode(string id, string name, string parent)
        {
            ids.Add(id, nodes.Count);
            if (parent == "" || !ids.TryGetValue(parent, out int pIdx)) roots.Add(nodes.Count);
            else (nodes[pIdx]!["children"] ??= new JsonArray()).AsArray().Add(nodes.Count);
            nodes.Add(J(new { name }));
        }
        foreach (var j in s.Joints) AddNode(j.Name, j.Name, j.Parent);

        int baseSkinIndex = -1;
        if (rig.Base.Count > 0)
        {
            var invMatrices = ResolveInverseBindMatrices(rig);
            int invAccessor = Buffer(invMatrices, "MAT4", 5126);
            var skins = (g["skins"] ??= new JsonArray()).AsArray();
            baseSkinIndex = skins.Count;
            skins.Add(J(new { joints = Enumerable.Range(0, rig.Base.Count).ToArray(), inverseBindMatrices = invAccessor }));
        }

        // 2. Serialize Rig.Parts (either grouped into <= 5-6 consolidated materials or 1 material per part).
        var activeParts = rig.Parts.Where(p => p.Vertices.Length > 0 && p.Indices.Length >= 3).ToList();
        int morphCount = rig.Expressions.Length;
        var bodyPrimitives = new JsonArray();
        var facePrimitives = new JsonArray();

        int BufferViewOnly<T>(T[] data) where T : struct
        {
            Pad4();
            var bytes = MemoryMarshal.AsBytes(data.AsSpan());
            var view = J(new { buffer = 0, byteOffset = bin.Length, byteLength = bytes.Length });
            views.Add(view);
            bin.Write(bytes);
            Pad4();
            return views.Count - 1;
        }

        var bufDel = new BufferDelegate
        {
            Vec3 = Buffer,
            Vec2 = Buffer,
            Vec4 = Buffer,
            UShort = Buffer,
            Int32 = Buffer,
            Mat4 = Buffer,
            ViewUShort = BufferViewOnly,
            ViewInt32 = BufferViewOnly,
            ViewVec3 = BufferViewOnly
        };

        var usedExtensions = new HashSet<string>(StringComparer.Ordinal);
        var animeLook = profile.MergeMaterials && activeParts.Count > 0 ? new AnimeLook() : null;
        if (activeParts.Count > 0)
        {
            if (groupMaterials)
                BuildGroupedPrimitives(s, rig, activeParts, morphCount, materials, accessors, bodyPrimitives, facePrimitives, bufDel, AddPngTexture, usedExtensions, animeLook, avatar);
            else
                BuildIndividualPrimitives(s, rig, activeParts, morphCount, materials, accessors, bodyPrimitives, facePrimitives, bufDel, AddPngTexture, usedExtensions);
        }
        if (usedExtensions.Count > 0)
        {
            var extArr = new JsonArray();
            foreach (string ext in usedExtensions.Order(StringComparer.Ordinal)) extArr.Add(ext);
            g["extensionsUsed"] = extArr;
        }

        int morphMeshIndex = -1;
        int morphNodeIndex = -1;

        if (bodyPrimitives.Count > 0)
        {
            int mIdx = meshes.Count;
            meshes.Add(new JsonObject { ["name"] = "Body", ["primitives"] = bodyPrimitives });
            var node = new JsonObject { ["name"] = "Body", ["mesh"] = mIdx };
            if (baseSkinIndex >= 0) node["skin"] = baseSkinIndex;
            roots.Add(nodes.Count);
            nodes.Add(node);
        }

        if (facePrimitives.Count > 0)
        {
            morphMeshIndex = meshes.Count;
            var faceMesh = new JsonObject
            {
                ["name"] = "Face",
                ["primitives"] = facePrimitives
            };
            if (morphCount > 0)
                faceMesh["extras"] = J(new { targetNames = rig.Expressions });
            meshes.Add(faceMesh);
            var node = new JsonObject { ["name"] = "Face", ["mesh"] = morphMeshIndex };
            if (baseSkinIndex >= 0) node["skin"] = baseSkinIndex;
            morphNodeIndex = nodes.Count;
            roots.Add(morphNodeIndex);
            nodes.Add(node);
        }

        // 3. Serialize custom Props.
        var bound = new HashSet<string>();
        var (clips, frames) = PrepareAnimation(s);
        var shapes = AppendProps(s, g, nodes, materials, meshes, accessors, ids, bound, bufDel, PortraitTexture, AddNode, avatar);

        // 4. Pose + 24 fps animations.
        var joints = rig.Base.Concat(s.Joints).ToDictionary(x => x.Name);
        var moving = new List<Moving>();
        void Moves(int node, string path, Func<float[]> read) => moving.Add(new(node, path, read, read()));
        foreach (var (id, i) in ids)
        {
            if (bound.Contains(id)) continue;
            var joint = joints.GetValueOrDefault(id);
            float[] Position() => XYZ(joint?.Place(s) ?? s.Move(id));
            float[] Rotation() => XYZW(joint?.Turn(s) ?? s.Rotation(id));
            nodes[i]!["translation"] = J(Position());
            nodes[i]!["rotation"] = J(Rotation());
            nodes[i]!["scale"] = J(XYZ(s.Scale(id)));
            Moves(i, "translation", Position);
            Moves(i, "rotation", Rotation);
        }
        if (morphCount > 0 && morphMeshIndex >= 0 && morphNodeIndex >= 0)
        {
            meshes[morphMeshIndex]!["weights"] = J(rig.Face(s));
            Moves(morphNodeIndex, "weights", () => rig.Face(s));
        }
        moving.AddRange(shapes);
        AddAnimations(g, s, clips, frames, moving, accessors, Buffer);

        animeLook?.MarkAll(g, rig);
        animeLook?.Write(g, s.Render);

        // 5. Engine profile mesh joining, bone renaming + extras.springBones metadata.
        if (profile.OneMesh) JoinFaceToBody(g, bin, ids, rig.Base.Count);
        var finalBoneNames = RenameNodesForProfile(g, nodes, rig, s, ids, profile);
        AppendSpringBoneExtras(g, s, rig, ids, finalBoneNames);
        Pad4();
        return PackGlb(g, bin);
    }

    sealed class BufferDelegate
    {
        public required Func<V[], string, int, int, float[]?, float[]?, int> Vec3;
        public required Func<Vector2[], string, int, int, float[]?, float[]?, int> Vec2;
        public required Func<Vector4[], string, int, int, float[]?, float[]?, int> Vec4;
        public required Func<ushort[], string, int, int, float[]?, float[]?, int> UShort;
        public required Func<int[], string, int, int, float[]?, float[]?, int> Int32;
        public required Func<M[], string, int, int, float[]?, float[]?, int> Mat4;
        public Func<ushort[], int>? ViewUShort;
        public Func<int[], int>? ViewInt32;
        public Func<V[], int>? ViewVec3;
    }

    static void BuildIndividualPrimitives(
        Scene s,
        Rig rig,
        List<Surface> parts,
        int morphCount,
        JsonArray materials,
        JsonArray accessors,
        JsonArray bodyPrimitives,
        JsonArray facePrimitives,
        BufferDelegate writeBuf,
        Func<int[], int, int, bool, int> addPngTexture,
        HashSet<string> usedExtensions)
    {
        foreach (var part in parts)
        {
            int tint = s.TintFor(part.Name) is { } hex ? Convert.ToInt32(hex, 16) : part.Color;
            var style = part.Style ?? MaterialStyle.DefaultFor(part.Name);
            float opacity = part.Alpha == "BLEND" ? Math.Clamp(style.Opacity, 0f, 1f) : 1f;

            var pbr = new JsonObject
            {
                ["baseColorFactor"] = J(part.Pixels != null && tint == 0xffffff ? new float[] { 1, 1, 1, opacity } : LinearRgb(tint, opacity)),
                ["metallicFactor"] = Math.Clamp(style.Metallic, 0f, 1f),
                ["roughnessFactor"] = Math.Clamp(style.Roughness, 0.04f, 1f)
            };
            if (part.Pixels != null && part.W > 0 && part.H > 0)
            {
                int texIdx = addPngTexture(part.Pixels, part.W, part.H, part.LinearClamp);
                pbr["baseColorTexture"] = J(new { index = texIdx });
            }

            var matObj = new JsonObject
            {
                ["name"] = string.IsNullOrWhiteSpace(part.Name) ? $"Material_{materials.Count}" : part.Name,
                ["doubleSided"] = part.TwoSided,
                ["pbrMetallicRoughness"] = pbr
            };
            if (part.Alpha == "MASK")
            {
                matObj["alphaMode"] = "MASK";
                matObj["alphaCutoff"] = Math.Clamp(part.Cutoff, 0f, 1f);
            }
            else if (part.Alpha == "BLEND")
            {
                matObj["alphaMode"] = "BLEND";
            }
            if (style.Emissive > 0.01f)
            {
                var em = LinearRgb(rig.TintOf(s, part), 1f);
                float e = Math.Clamp(style.Emissive, 0f, 1f);
                matObj["emissiveFactor"] = J(new float[] { Math.Clamp(em[0] * e, 0f, 1f), Math.Clamp(em[1] * e, 0f, 1f), Math.Clamp(em[2] * e, 0f, 1f) });
            }
            ApplyTactileMaterialExtensions(matObj, style, usedExtensions);

            int matIdx = materials.Count;
            materials.Add(matObj);

            bool hasMorphs = morphCount > 0 && part.Morphs.Length > 0;
            var prim = WriteSurfacePrimitive(part, matIdx, rig.Base.Count > 0, hasMorphs ? morphCount : 0, accessors, writeBuf);
            if (hasMorphs) facePrimitives.Add(prim); else bodyPrimitives.Add(prim);
        }
    }

    static void ApplyTactileMaterialExtensions(JsonObject matObj, MaterialStyle style, HashSet<string> usedExtensions)
    {
        JsonObject? exts = null;
        if (style.Clearcoat > 0.01f)
        {
            exts ??= new JsonObject();
            exts["KHR_materials_clearcoat"] = new JsonObject
            {
                ["clearcoatFactor"] = Math.Clamp(style.Clearcoat, 0f, 1f),
                ["clearcoatRoughnessFactor"] = Math.Clamp(style.ClearcoatRoughness, 0f, 1f)
            };
            usedExtensions.Add("KHR_materials_clearcoat");
        }
        if (style.Sheen > 0.01f)
        {
            exts ??= new JsonObject();
            float sheen = Math.Clamp(style.Sheen, 0f, 1f);
            var sc = LinearRgb(style.SheenColor, 1f);
            exts["KHR_materials_sheen"] = new JsonObject
            {
                ["sheenColorFactor"] = J(new float[] { sc[0] * sheen, sc[1] * sheen, sc[2] * sheen }),
                ["sheenRoughnessFactor"] = Math.Clamp(1f - sheen * 0.45f, 0.25f, 0.85f)
            };
            usedExtensions.Add("KHR_materials_sheen");
        }
        if (style.Iridescence > 0.01f)
        {
            exts ??= new JsonObject();
            exts["KHR_materials_iridescence"] = new JsonObject
            {
                ["iridescenceFactor"] = Math.Clamp(style.Iridescence, 0f, 1f)
            };
            usedExtensions.Add("KHR_materials_iridescence");
        }
        if (style.Anisotropy > 0.1f)
        {
            exts ??= new JsonObject();
            exts["KHR_materials_anisotropy"] = new JsonObject
            {
                ["anisotropyStrength"] = Math.Clamp(style.Anisotropy, 0f, 1f)
            };
            usedExtensions.Add("KHR_materials_anisotropy");
        }
        if (style.Emissive > 1.01f)
        {
            exts ??= new JsonObject();
            exts["KHR_materials_emissive_strength"] = new JsonObject
            {
                ["emissiveStrength"] = Math.Clamp(style.Emissive, 1f, 4f)
            };
            usedExtensions.Add("KHR_materials_emissive_strength");
        }
        if (exts != null) matObj["extensions"] = exts;

        // Preserve anime/tactile shader metadata for Unreal, Unity, and Blender importers (incl. Sheer/Opacity).
        if (style.Sss > 0.01f || style.Anisotropy > 0.01f || style.HairRing > 0.01f || style.ShadowTint != 0 || style.Opacity < 0.99f || style.Clearcoat > 0.01f || style.Sheen > 0.01f)
        {
            var ms = new JsonObject
            {
                ["sss"] = Math.Clamp(style.Sss, 0f, 1f),
                ["anisotropy"] = Math.Clamp(style.Anisotropy, 0f, 1f),
                ["hairRing"] = Math.Clamp(style.HairRing, 0f, 1f),
                ["opacity"] = Math.Clamp(style.Opacity, 0f, 1f)
            };
            if (style.ShadowTint != 0)
                ms["shadowTint"] = "#" + (style.ShadowTint & 0xffffff).ToString("X6");
            var extras = (matObj["extras"] ??= new JsonObject()).AsObject();
            extras["materialStyle"] = ms;
        }
    }

    // Lengyel / MikkTSpace-compatible per-vertex tangent frame (Gram-Schmidt orthonormalized
    // against N with bitangent handedness w = ±1 and deterministic fallback on degenerate UVs).
    internal static Vector4[] ComputeTangents(V[] pos, V[] normals, Vector2[] uvs, int[] indices)
    {
        int n = pos.Length;
        if (n == 0) return [];
        var tan1 = new V[n];
        var tan2 = new V[n];

        for (int t = 0; t + 2 < indices.Length; t += 3)
        {
            int i0 = indices[t], i1 = indices[t + 1], i2 = indices[t + 2];
            if ((uint)i0 >= (uint)n || (uint)i1 >= (uint)n || (uint)i2 >= (uint)n) continue;

            V p0 = pos[i0], p1 = pos[i1], p2 = pos[i2];
            Vector2 w0 = uvs[i0], w1 = uvs[i1], w2 = uvs[i2];

            V e1 = p1 - p0;
            V e2 = p2 - p0;
            float du1 = w1.X - w0.X, dv1 = w1.Y - w0.Y;
            float du2 = w2.X - w0.X, dv2 = w2.Y - w0.Y;

            float det = du1 * dv2 - du2 * dv1;
            if (!float.IsFinite(det) || MathF.Abs(det) < 1e-12f) continue;

            float scale = (det > 0f ? 1f : -1f) / MathF.Max(MathF.Abs(det), 1e-6f);
            V sdir = (e1 * dv2 - e2 * dv1) * scale;
            V tdir = (e2 * du1 - e1 * du2) * scale;
            if (!float.IsFinite(sdir.X + sdir.Y + sdir.Z + tdir.X + tdir.Y + tdir.Z)) continue;

            tan1[i0] += sdir; tan1[i1] += sdir; tan1[i2] += sdir;
            tan2[i0] += tdir; tan2[i1] += tdir; tan2[i2] += tdir;
        }

        var result = new Vector4[n];
        for (int i = 0; i < n; i++)
        {
            V nm = i < normals.Length ? normals[i] : V.UnitY;
            float nLen2 = nm.LengthSquared();
            nm = (nLen2 > 1e-12f && float.IsFinite(nLen2)) ? nm / MathF.Sqrt(nLen2) : V.UnitY;

            V t = tan1[i];
            V ortho = t - nm * V.Dot(nm, t);
            float oLen2 = ortho.LengthSquared();
            float w = 1f;
            if (oLen2 > 1e-16f && float.IsFinite(oLen2))
            {
                ortho /= MathF.Sqrt(oLen2);
                w = V.Dot(V.Cross(nm, ortho), tan2[i]) < 0f ? -1f : 1f;
            }
            else
            {
                V refAxis = MathF.Abs(nm.Y) < 0.9f ? V.UnitY : V.UnitX;
                ortho = V.Normalize(V.Cross(refAxis, nm));
                w = 1f;
            }
            result[i] = new Vector4(ortho.X, ortho.Y, ortho.Z, w);
        }
        return result;
    }

    static JsonObject WriteSurfacePrimitive(
        Surface part,
        int materialIndex,
        bool skinned,
        int morphCount,
        JsonArray accessors,
        BufferDelegate buf)
    {
        int n = part.Vertices.Length;
        V lo = part.Vertices[0], hi = part.Vertices[0];
        for (int i = 1; i < n; i++) { lo = V.Min(lo, part.Vertices[i]); hi = V.Max(hi, part.Vertices[i]); }

        var normals = part.Normals.Length == n ? part.Normals : Enumerable.Repeat(V.UnitY, n).ToArray();
        int posAcc = buf.Vec3(part.Vertices, "VEC3", 5126, 34962, XYZ(lo), XYZ(hi));
        int normAcc = buf.Vec3(normals, "VEC3", 5126, 34962, null, null);
        int idxAcc;
        if (n <= 65535)
        {
            var idx16 = new ushort[part.Indices.Length];
            for (int i = 0; i < idx16.Length; i++) idx16[i] = (ushort)part.Indices[i];
            idxAcc = buf.UShort(idx16, "SCALAR", 5123, 34963, null, null);
        }
        else
        {
            idxAcc = buf.Int32(part.Indices, "SCALAR", 5125, 34963, null, null);
        }

        var attrs = new JsonObject
        {
            ["POSITION"] = posAcc,
            ["NORMAL"] = normAcc
        };

        if (part.Uv.Length == n)
        {
            attrs["TEXCOORD_0"] = buf.Vec2(part.Uv, "VEC2", 5126, 34962, null, null);
            attrs["TANGENT"] = buf.Vec4(ComputeTangents(part.Vertices, normals, part.Uv, part.Indices), "VEC4", 5126, 34962, null, null);
        }
        if (part.LookRow.Length == n)
            attrs["TEXCOORD_1"] = buf.Vec2(part.LookRow, "VEC2", 5126, 34962, null, null);

        if (skinned && part.Bones.Length >= n * 4 && part.Weights.Length >= n * 4)
        {
            var joints = new ushort[n * 4];
            var weights = new Vector4[n];
            for (int i = 0; i < n; i++)
            {
                float sum = 0f;
                int count = 0, start = i * 4;
                for (int k = 0; k < 4; k++)
                {
                    // At the end of a spring chain two neighboring influences
                    // can resolve to the same bone. glTF requires unique active
                    // joints and zero joint indices for unused components.
                    float w = part.Weights[start + k];
                    if (w <= 0 || !float.IsFinite(w)) continue;
                    ushort bone = part.Bones[start + k];
                    int slot = 0;
                    while (slot < count && joints[start + slot] != bone) slot++;
                    if (slot == count) joints[start + count++] = bone;
                    weights[i][slot] += w;
                    sum += w;
                }
                if (sum > 1e-6f && float.IsFinite(sum))
                    weights[i] /= sum;
                else
                {
                    Array.Clear(joints, start, 4);
                    weights[i] = new Vector4(1, 0, 0, 0);
                }
            }
            int jAcc = buf.UShort(joints, "VEC4", 5123, 34962, null, null);
            accessors[jAcc]!["count"] = n;
            attrs["JOINTS_0"] = jAcc;
            attrs["WEIGHTS_0"] = buf.Vec4(weights, "VEC4", 5126, 34962, null, null);
        }

        var prim = new JsonObject
        {
            ["attributes"] = attrs,
            ["indices"] = idxAcc,
            ["material"] = materialIndex
        };

        if (morphCount > 0)
        {
            var targets = new JsonArray();
            for (int m = 0; m < morphCount; m++)
            {
                V[] deltas = m < part.Morphs.Length && part.Morphs[m].Length == n
                    ? part.Morphs[m]
                    : new V[n];
                int dAcc = WriteMorphDeltaAccessor(deltas, accessors, buf);
                targets.Add(new JsonObject { ["POSITION"] = dAcc });
            }
            prim["targets"] = targets;
        }

        return prim;
    }

    static void BuildGroupedPrimitives(
        Scene s,
        Rig rig,
        List<Surface> parts,
        int morphCount,
        JsonArray materials,
        JsonArray accessors,
        JsonArray bodyPrimitives,
        JsonArray facePrimitives,
        BufferDelegate buf,
        Func<int[], int, int, bool, int> addPngTexture,
        HashSet<string> usedExtensions,
        AnimeLook? animeLook,
        AvatarPaint? avatar)
    {
        // Bucket surfaces by (MaterialGroup, FinishBucket) so incompatible finishes NEVER cross-contaminate:
        // Glow (emissive > 0.25) is strictly isolated (e.g. halo / eye highlights never leak onto skin or ears),
        // Gloss (clearcoat/metal) stays separate from Fabric (matte/velvet sheen) and Sheer (BLEND).
        var buckets = new Dictionary<string, List<Surface>>(StringComparer.Ordinal);
        // Recipe faces can mix cut-out irises with soft lashes, brows and highlights.
        // Keep the original Face material name when a single blend mode suffices.
        bool splitSoftFace = rig.Procedural && parts.Any(p => InferMaterialGroup(p) == "Face" && p.Alpha == "BLEND")
            && parts.Any(p => InferMaterialGroup(p) == "Face" && p.Alpha != "BLEND");
        bool faceHasMask = splitSoftFace && parts.Any(p => InferMaterialGroup(p) == "Face" && p.Alpha == "MASK");
        // The recipe uses the same opaque finish on the head and body. Share that atlas
        // when possible. The morphing head still goes to the Face mesh below.
        bool shareSkin = faceHasMask && parts.Any(p => p.Name == "skin_body" && InferMaterialGroup(p) == "Skin")
            && parts.Where(p => InferMaterialGroup(p) == "Skin").All(p => p.Alpha == "OPAQUE");

        bool outfitHasOpaque = parts.Any(p => InferMaterialGroup(p) == "Outfit" && p.Alpha != "BLEND");
        bool outfitHasGloss = parts.Any(p => InferMaterialGroup(p) == "Outfit" && p.Alpha != "BLEND" && ((p.Style?.Clearcoat ?? 0f) >= 0.45f || (p.Style?.Metallic ?? 0f) >= 0.50f));
        bool outfitHasFabric = parts.Any(p => InferMaterialGroup(p) == "Outfit" && p.Alpha != "BLEND" && (p.Style?.Clearcoat ?? 0f) < 0.45f && (p.Style?.Metallic ?? 0f) < 0.50f);
        bool accHasGloss = parts.Any(p => InferMaterialGroup(p) == "Accessories" && (p.Style?.Emissive ?? 0f) <= 0.25f && ((p.Style?.Clearcoat ?? 0f) >= 0.45f || (p.Style?.Metallic ?? 0f) >= 0.50f || (p.Style?.Iridescence ?? 0f) >= 0.40f));
        bool accHasFabric = parts.Any(p => InferMaterialGroup(p) == "Accessories" && (p.Style?.Emissive ?? 0f) <= 0.25f && (p.Style?.Clearcoat ?? 0f) < 0.45f && (p.Style?.Metallic ?? 0f) < 0.50f && (p.Style?.Iridescence ?? 0f) < 0.40f);

        foreach (var part in parts)
        {
            string group = InferMaterialGroup(part);
            var st = part.Style ?? MaterialStyle.DefaultFor(part.Name);
            if (group == "Face" && splitSoftFace && part.Alpha == "BLEND")
                group = "Face_Soft";
            else if (group == "Face" && faceHasMask && part.Name == "face_skin" && part.Alpha == "OPAQUE")
                group = shareSkin ? "Skin" : "Face_Skin";
            else if (st.Emissive > 0.25f && group != "Face")
                group += "_Glow";
            else if (group == "Outfit" && part.Alpha == "BLEND" && outfitHasOpaque)
                group = "Outfit_Sheer";
            else if (group == "Outfit" && outfitHasGloss && outfitHasFabric)
                group = (st.Clearcoat >= 0.45f || st.Metallic >= 0.50f) ? "Outfit_Gloss" : "Outfit_Fabric";
            else if (group == "Accessories" && accHasGloss && accHasFabric)
                group = (st.Clearcoat >= 0.45f || st.Metallic >= 0.50f || st.Iridescence >= 0.40f) ? "Accessories_Hardware" : "Accessories_Fabric";

            if (!buckets.TryGetValue(group, out var list)) buckets[group] = list = [];
            list.Add(part);
        }

        // Avatars carry shine as a picture per material, so parts that shine differently part ways.
        static bool Shines(string group) => !group.EndsWith("_Glow", StringComparison.Ordinal) && (group == "Face_Skin" || !group.StartsWith("Face", StringComparison.Ordinal));
        // They stay as they would be together otherwise: some parts are only seen from behind, and
        // are visible because a neighbour made the material two-sided.
        var groups = buckets.Select(b => (Name: b.Key, Parts: b.Value, TwoSided: b.Value.Any(p => p.TwoSided)));
        if (avatar != null)
            groups = groups.SelectMany(g => !Shines(g.Name) || g.Name is "Skin" or "Face_Skin" || g.Parts.All(p => p.Alpha == "BLEND") ? [g]
                : avatar.SplitByShine(g.Parts, s).Select((parts, i) => (i == 0 ? g.Name : g.Name + "_" + (i + 1), parts, g.TwoSided)));

        foreach (var (groupName, groupParts, twoSided) in groups)
        {
            // Pack all surfaces in this group into a single clean texture atlas and 1 material.
            var (atlasPixels, atlasW, atlasH, remappedUvs, hasAlpha) = PackGroupAtlas(s, groupParts, avatar == null ? null : avatar.Lit);
            int texIdx = addPngTexture(atlasPixels, atlasW, atlasH, true);

            // Derive aggregate PBR + tactile finish properties for the group material.
            float metallic = 0f, roughness = 0f, emissive = 0f;
            float clearcoat = 0f, clearcoatRough = 0.08f, sheen = 0f, iridescence = 0f;
            float sss = 0f, anisotropy = 0f, hairRing = 0f;
            int sheenColor = 0xffffff, shadowTint = 0;
            // A recipe iris can specify a cutoff above 0.5. Keep the existing defaults for other groups.
            bool recipeFace = rig.Procedural && groupName == "Face";
            float cutoff = recipeFace ? 1f : 0.5f;
            bool allBlend = true;
            bool anyMask = false;
            int emissiveRgb = 0xffffff;

            foreach (var p in groupParts)
            {
                var st = p.Style ?? MaterialStyle.DefaultFor(p.Name);
                metallic += Math.Clamp(st.Metallic, 0f, 1f);
                roughness += Math.Clamp(st.Roughness, 0.04f, 1f);
                if (st.Emissive > emissive)
                {
                    emissive = st.Emissive;
                    emissiveRgb = rig.TintOf(s, p);
                }
                if (st.Clearcoat > clearcoat) { clearcoat = st.Clearcoat; clearcoatRough = st.ClearcoatRoughness; }
                if (st.Sheen > sheen) { sheen = st.Sheen; sheenColor = st.SheenColor; }
                if (st.Iridescence > iridescence) iridescence = st.Iridescence;
                if (st.Sss > sss) sss = st.Sss;
                if (st.Anisotropy > anisotropy) anisotropy = st.Anisotropy;
                if (st.HairRing > hairRing) hairRing = st.HairRing;
                if (shadowTint == 0 && st.ShadowTint != 0) shadowTint = st.ShadowTint;
                if (p.Alpha != "BLEND") allBlend = false;
                if (p.Alpha == "MASK") { anyMask = true; cutoff = MathF.Min(cutoff, p.Cutoff); }
            }
            metallic /= groupParts.Count;
            roughness /= groupParts.Count;

            var matObj = new JsonObject
            {
                ["name"] = groupName,
                ["doubleSided"] = twoSided,
                ["pbrMetallicRoughness"] = new JsonObject
                {
                    ["baseColorFactor"] = J(new float[] { 1f, 1f, 1f, 1f }),
                    ["baseColorTexture"] = J(new { index = texIdx }),
                    ["metallicFactor"] = metallic,
                    ["roughnessFactor"] = roughness
                }
            };
            if (allBlend)
                matObj["alphaMode"] = "BLEND";
            else if (anyMask || hasAlpha)
            {
                matObj["alphaMode"] = "MASK";
                matObj["alphaCutoff"] = recipeFace ? Math.Clamp(cutoff, 0f, 1f) : Math.Clamp(cutoff, 0.05f, 0.95f);
            }
            // Only emit emissiveFactor on dedicated Glow buckets (prevents eye highlight/halo leaking onto Face skin or ears!).
            bool isGlowGroup = groupName.EndsWith("_Glow", StringComparison.Ordinal);
            float effectiveEmissive = isGlowGroup ? emissive : 0f;
            if (effectiveEmissive > 0.20f)
            {
                var em = LinearRgb(emissiveRgb, 1f);
                float e = Math.Clamp(effectiveEmissive, 0f, 1f);
                matObj["emissiveFactor"] = J(new float[] { Math.Clamp(em[0] * e, 0f, 1f), Math.Clamp(em[1] * e, 0f, 1f), Math.Clamp(em[2] * e, 0f, 1f) });
            }
            var groupStyle = new MaterialStyle
            {
                Clearcoat = clearcoat,
                ClearcoatRoughness = clearcoatRough,
                Sheen = sheen,
                SheenColor = sheenColor,
                Iridescence = iridescence,
                Sss = sss,
                Anisotropy = anisotropy,
                HairRing = hairRing,
                ShadowTint = shadowTint,
                Emissive = effectiveEmissive,
                Opacity = allBlend ? groupParts.Min(p => p.Style?.Opacity ?? 1f) : 1f
            };
            ApplyTactileMaterialExtensions(matObj, groupStyle, usedExtensions);
            if (avatar != null)
            {
                // Same parts, same places on the sheet, in the colours of their shaded side.
                var shaded = PackGroupAtlas(s, groupParts, avatar.Shaded);
                var extras = (matObj["extras"] ??= new JsonObject());
                extras["shadeTexture"] = addPngTexture(shaded.Pixels, shaded.W, shaded.H, true);
                if (!allBlend && Shines(groupName))
                    extras["shineTexture"] = addPngTexture(avatar.Shine(groupParts.MaxBy(p => p.Vertices.Length)!, s), AvatarPaint.ShineSize, AvatarPaint.ShineSize, true);
            }
            if (animeLook != null) AnimeLook.Mark(matObj, animeLook.Row(groupParts[0]));

            int matIdx = materials.Count;
            materials.Add(matObj);

            // Merge non-morphed and morphed parts separately (both reference the SAME material index!).
            var unmorphed = new List<(Surface Part, Vector2[] Uv)>();
            var morphed = new List<(Surface Part, Vector2[] Uv)>();
            for (int i = 0; i < groupParts.Count; i++)
            {
                var item = (groupParts[i], remappedUvs[i]);
                if (morphCount > 0 && groupParts[i].Morphs.Length > 0) morphed.Add(item);
                else unmorphed.Add(item);
            }

            if (unmorphed.Count > 0)
            {
                var merged = WeldSurface(MergeSurfaces(groupName, unmorphed, 0, animeLook));
                bodyPrimitives.Add(WriteSurfacePrimitive(merged, matIdx, rig.Base.Count > 0, 0, accessors, buf));
            }
            if (morphed.Count > 0)
            {
                var merged = WeldSurface(MergeSurfaces(groupName + "_Face", morphed, morphCount, animeLook));
                facePrimitives.Add(WriteSurfacePrimitive(merged, matIdx, rig.Base.Count > 0, morphCount, accessors, buf));
            }
        }
    }

    sealed class AtlasTile
    {
        public required int[] Pixels;
        public int W, H;
        public int X, Y;
    }

    static (int[] Pixels, int W, int H, Vector2[][] RemappedUvs, bool HasAlpha) PackGroupAtlas(Scene s, List<Surface> groupParts, Func<Surface, int[], int[]>? repaint = null)
    {
        const int MaxTileDim = 512;
        const int MaxPaintedTileDim = 1024;
        const int Gutter = 2;

        // Deduplicate source tiles across surfaces in the group.
        var tiles = new List<AtlasTile>();
        var partTileIndex = new int[groupParts.Count];
        var texCache = new Dictionary<(int[]? Pixels, int Tint, byte Alpha, string Look), int>();

        for (int i = 0; i < groupParts.Count; i++)
        {
            var p = groupParts[i];
            int tint = s.TintFor(p.Name) is { } hex ? Convert.ToInt32(hex, 16) : p.Color;
            var style = p.Style ?? MaterialStyle.DefaultFor(p.Name);
            byte opacityByte = p.Alpha == "BLEND"
                ? (byte)Math.Clamp((int)MathF.Round(style.Opacity * 255f), 0, 255)
                : (byte)255;

            // Repainted parts share a tile only if the shading gives them the same colours.
            var key = (p.Pixels, tint, opacityByte, repaint == null ? "" : Convert.ToHexString(AnimeLook.Encode(p)));
            if (!texCache.TryGetValue(key, out int tIdx))
            {
                int[] tilePixels;
                int tw, th;
                if (p.Pixels != null && p.W > 0 && p.H > 0)
                {
                    (tilePixels, tw, th) = PrepareTilePixels(p.Pixels, p.W, p.H, tint, opacityByte, p.Alpha == "OPAQUE", Math.Max(style.TextureSize, s.PaintOn(p.Name) == null ? MaxTileDim : MaxPaintedTileDim));
                }
                else
                {
                    tw = 16; th = 16;
                    tilePixels = new int[tw * th];
                    Array.Fill(tilePixels, (opacityByte << 24) | (tint & 0xffffff));
                }
                if (repaint != null) tilePixels = repaint(p, tilePixels);
                tIdx = tiles.Count;
                tiles.Add(new AtlasTile { Pixels = tilePixels, W = tw, H = th });
                texCache[key] = tIdx;
            }
            partTileIndex[i] = tIdx;
        }

        // Fast path: single tile in group -> no atlas padding needed.
        if (tiles.Count == 1)
        {
            var only = tiles[0];
            bool alpha = only.Pixels.Any(px => ((px >> 24) & 255) < 255);
            var uvs = new Vector2[groupParts.Count][];
            for (int i = 0; i < groupParts.Count; i++)
            {
                var p = groupParts[i];
                if (p.Pixels != null && p.Uv.Length == p.Vertices.Length)
                    uvs[i] = p.Uv.ToArray();
                else
                    uvs[i] = Enumerable.Repeat(new Vector2(0.5f, 0.5f), p.Vertices.Length).ToArray();
            }
            return (only.Pixels, only.W, only.H, uvs, alpha);
        }

        // Shelf-pack tiles sorted by descending height into a compact atlas (<= 2048px wide).
        var order = Enumerable.Range(0, tiles.Count).OrderByDescending(i => tiles[i].H).ThenByDescending(i => tiles[i].W).ToArray();
        long totalArea = tiles.Sum(t => (long)(t.W + Gutter * 2) * (t.H + Gutter * 2));
        // One large picture with its edge can be a little wider than that by itself.
        int widest = tiles.Max(t => t.W + Gutter * 2);
        int targetWidth = Math.Clamp((int)MathF.Ceiling(MathF.Sqrt(totalArea) * 1.15f), widest, Math.Max(2048, widest));

        int curX = 0, curY = 0, rowH = 0, atlasW = 0;
        foreach (int idx in order)
        {
            var t = tiles[idx];
            int pw = t.W + Gutter * 2;
            int ph = t.H + Gutter * 2;
            if (curX > 0 && curX + pw > targetWidth)
            {
                curX = 0;
                curY += rowH;
                rowH = 0;
            }
            t.X = curX + Gutter;
            t.Y = curY + Gutter;
            curX += pw;
            atlasW = Math.Max(atlasW, curX);
            rowH = Math.Max(rowH, ph);
        }
        int atlasH = Math.Max(1, curY + rowH);
        atlasW = Math.Max(1, atlasW);

        var atlas = new int[atlasW * atlasH];
        bool anyAlpha = false;
        foreach (var t in tiles)
        {
            for (int y = -Gutter; y < t.H + Gutter; y++)
            {
                int sy = Math.Clamp(y, 0, t.H - 1);
                int dy = t.Y + y;
                if ((uint)dy >= (uint)atlasH) continue;
                for (int x = -Gutter; x < t.W + Gutter; x++)
                {
                    int sx = Math.Clamp(x, 0, t.W - 1);
                    int dx = t.X + x;
                    if ((uint)dx >= (uint)atlasW) continue;
                    int px = t.Pixels[sy * t.W + sx];
                    if (((px >> 24) & 255) < 255) anyAlpha = true;
                    atlas[dy * atlasW + dx] = px;
                }
            }
        }

        // Remap every surface's UVs cleanly into its packed tile rectangle.
        var remapped = new Vector2[groupParts.Count][];
        for (int i = 0; i < groupParts.Count; i++)
        {
            var p = groupParts[i];
            var t = tiles[partTileIndex[i]];
            var uvOut = new Vector2[p.Vertices.Length];
            if (p.Pixels != null && p.Uv.Length == p.Vertices.Length)
            {
                float u0 = (float)t.X / atlasW;
                float v0 = (float)t.Y / atlasH;
                float su = (float)t.W / atlasW;
                float sv = (float)t.H / atlasH;
                for (int k = 0; k < uvOut.Length; k++)
                {
                    float u = p.Uv[k].X;
                    float v = p.Uv[k].Y;
                    u = u is >= -1e-3f and <= 1.001f ? Math.Clamp(u, 0f, 1f) : u - MathF.Floor(u);
                    v = v is >= -1e-3f and <= 1.001f ? Math.Clamp(v, 0f, 1f) : v - MathF.Floor(v);
                    uvOut[k] = new Vector2(u0 + u * su, v0 + v * sv);
                }
            }
            else
            {
                var center = new Vector2((t.X + t.W * 0.5f) / atlasW, (t.Y + t.H * 0.5f) / atlasH);
                Array.Fill(uvOut, center);
            }
            remapped[i] = uvOut;
        }

        return (atlas, atlasW, atlasH, remapped, anyAlpha);
    }

    static (int[] Pixels, int W, int H) PrepareTilePixels(int[] src, int w, int h, int tint, byte opacityByte, bool forceOpaque, int maxDim)
    {
        // Before anything is shrunk, so the edges keep their colour.
        if (!forceOpaque) src = Png.Bleed(src, w, h);
        int dstW = w, dstH = h;
        if (Math.Max(w, h) > maxDim)
        {
            float scale = (float)maxDim / Math.Max(w, h);
            dstW = Math.Max(1, (int)MathF.Round(w * scale));
            dstH = Math.Max(1, (int)MathF.Round(h * scale));
        }

        int tr = (tint >> 16) & 255;
        int tg = (tint >> 8) & 255;
        int tb = tint & 255;
        var dst = new int[dstW * dstH];

        if (dstW == w && dstH == h)
        {
            for (int i = 0; i < src.Length; i++)
            {
                int px = src[i];
                int a = forceOpaque ? 255 : (((px >> 24) & 255) * opacityByte + 127) / 255;
                int r = (((px >> 16) & 255) * tr + 127) / 255;
                int g = (((px >> 8) & 255) * tg + 127) / 255;
                int b = ((px & 255) * tb + 127) / 255;
                dst[i] = (a << 24) | (r << 16) | (g << 8) | b;
            }
            return (dst, dstW, dstH);
        }

        // Bilinear downsample to keep atlas crisp and compact.
        float sxScale = (float)(w - 1) / Math.Max(1, dstW - 1);
        float syScale = (float)(h - 1) / Math.Max(1, dstH - 1);
        for (int y = 0; y < dstH; y++)
        {
            float fy = y * syScale;
            int y0 = Math.Clamp((int)fy, 0, h - 1);
            int y1 = Math.Min(y0 + 1, h - 1);
            float wy = fy - y0;
            for (int x = 0; x < dstW; x++)
            {
                float fx = x * sxScale;
                int x0 = Math.Clamp((int)fx, 0, w - 1);
                int x1 = Math.Min(x0 + 1, w - 1);
                float wx = fx - x0;

                int c00 = src[y0 * w + x0], c10 = src[y0 * w + x1];
                int c01 = src[y1 * w + x0], c11 = src[y1 * w + x1];

                int Ch(int shift)
                {
                    float v00 = (c00 >> shift) & 255;
                    float v10 = (c10 >> shift) & 255;
                    float v01 = (c01 >> shift) & 255;
                    float v11 = (c11 >> shift) & 255;
                    float v0 = v00 + (v10 - v00) * wx;
                    float v1 = v01 + (v11 - v01) * wx;
                    return Math.Clamp((int)MathF.Round(v0 + (v1 - v0) * wy), 0, 255);
                }

                int a = forceOpaque ? 255 : (Ch(24) * opacityByte + 127) / 255;
                int r = (Ch(16) * tr + 127) / 255;
                int g = (Ch(8) * tg + 127) / 255;
                int b = (Ch(0) * tb + 127) / 255;
                dst[y * dstW + x] = (a << 24) | (r << 16) | (g << 8) | b;
            }
        }
        return (dst, dstW, dstH);
    }

    static Surface MergeSurfaces(string name, List<(Surface Part, Vector2[] Uv)> items, int morphCount, AnimeLook? animeLook = null)
    {
        int totalVerts = items.Sum(x => x.Part.Vertices.Length);
        int totalIndices = items.Sum(x => x.Part.Indices.Length);
        bool anySkinned = items.Any(x => x.Part.Bones.Length >= x.Part.Vertices.Length * 4 && x.Part.Weights.Length >= x.Part.Vertices.Length * 4);

        var verts = new V[totalVerts];
        var norms = new V[totalVerts];
        var uvs = new Vector2[totalVerts];
        var lookRows = animeLook != null ? new Vector2[totalVerts] : [];
        var indices = new int[totalIndices];
        var bones = anySkinned ? new ushort[totalVerts * 4] : Array.Empty<ushort>();
        var weights = anySkinned ? new float[totalVerts * 4] : Array.Empty<float>();
        var morphs = morphCount > 0 ? Enumerable.Range(0, morphCount).Select(_ => new V[totalVerts]).ToArray() : Array.Empty<V[]>();

        int vBase = 0, iBase = 0;
        foreach (var (part, uv) in items)
        {
            int n = part.Vertices.Length;
            Array.Copy(part.Vertices, 0, verts, vBase, n);
            if (part.Normals.Length == n) Array.Copy(part.Normals, 0, norms, vBase, n);
            else Array.Fill(norms, V.UnitY, vBase, n);
            Array.Copy(uv, 0, uvs, vBase, n);
            if (animeLook != null) Array.Fill(lookRows, new(animeLook.Row(part), 0), vBase, n);

            if (anySkinned)
            {
                if (part.Bones.Length >= n * 4 && part.Weights.Length >= n * 4)
                {
                    Array.Copy(part.Bones, 0, bones, vBase * 4, n * 4);
                    Array.Copy(part.Weights, 0, weights, vBase * 4, n * 4);
                }
                else
                {
                    for (int k = 0; k < n; k++) weights[(vBase + k) * 4] = 1f;
                }
            }

            if (morphCount > 0)
            {
                for (int m = 0; m < morphCount; m++)
                {
                    if (m < part.Morphs.Length && part.Morphs[m].Length == n)
                        Array.Copy(part.Morphs[m], 0, morphs[m], vBase, n);
                }
            }

            for (int k = 0; k < part.Indices.Length; k++)
                indices[iBase + k] = part.Indices[k] + vBase;

            vBase += n;
            iBase += part.Indices.Length;
        }

        return new Surface
        {
            Name = name,
            Vertices = verts,
            Normals = norms,
            Uv = uvs,
            LookRow = lookRows,
            Indices = indices,
            Bones = bones,
            Weights = weights,
            Morphs = morphs
        };
    }

    // Losslessly welds identical vertices (matching Position, Normal, UV, Skin weights, and all Morph deltas)
    // and strips unreferenced vertices, typically cutting unwelded triangle-soup vertex & morph size by 2-3x.
    static Surface WeldSurface(Surface s)
    {
        int n = s.Vertices.Length;
        if (n == 0 || s.Indices.Length == 0) return s;

        bool hasUv = s.Uv.Length == n;
        bool hasLook = s.LookRow.Length == n;
        bool hasSkin = s.Bones.Length >= n * 4 && s.Weights.Length >= n * 4;
        int morphCount = s.Morphs.Length;

        static int Q(float v, float scale) => (int)MathF.Round(v * scale);

        long QuantKey(int i)
        {
            V p = s.Vertices[i];
            V nm = s.Normals[i];
            var hc = new HashCode();
            hc.Add(Q(p.X, 10000f)); hc.Add(Q(p.Y, 10000f)); hc.Add(Q(p.Z, 10000f));
            hc.Add(Q(nm.X, 1000f)); hc.Add(Q(nm.Y, 1000f)); hc.Add(Q(nm.Z, 1000f));
            if (hasUv) { hc.Add(Q(s.Uv[i].X, 10000f)); hc.Add(Q(s.Uv[i].Y, 10000f)); }
            if (hasSkin)
            {
                for (int k = 0; k < 4; k++)
                {
                    hc.Add(s.Bones[i * 4 + k]);
                    hc.Add(Q(s.Weights[i * 4 + k], 1000f));
                }
            }
            return ((long)hc.ToHashCode() << 32) ^ (uint)Q(p.Y, 10000f);
        }

        bool SameVertex(int a, int b)
        {
            if (V.DistanceSquared(s.Vertices[a], s.Vertices[b]) > 1e-10f) return false;
            if (V.DistanceSquared(s.Normals[a], s.Normals[b]) > 1e-6f) return false;
            if (hasUv && Vector2.DistanceSquared(s.Uv[a], s.Uv[b]) > 1e-10f) return false;
            if (hasLook && s.LookRow[a] != s.LookRow[b]) return false;
            if (hasSkin)
            {
                for (int k = 0; k < 4; k++)
                {
                    if (s.Bones[a * 4 + k] != s.Bones[b * 4 + k]) return false;
                    if (MathF.Abs(s.Weights[a * 4 + k] - s.Weights[b * 4 + k]) > 1e-4f) return false;
                }
            }
            for (int m = 0; m < morphCount; m++)
                if (V.DistanceSquared(s.Morphs[m][a], s.Morphs[m][b]) > 1e-10f) return false;
            return true;
        }

        var buckets = new Dictionary<long, List<int>>(n);
        var remap = new int[n];
        Array.Fill(remap, -1);
        var kept = new List<int>(n);

        // Only process vertices actually referenced by indices.
        for (int t = 0; t < s.Indices.Length; t++)
        {
            int oldIdx = s.Indices[t];
            if (remap[oldIdx] >= 0) continue;

            long key = QuantKey(oldIdx);
            int match = -1;
            if (buckets.TryGetValue(key, out var list))
            {
                for (int j = 0; j < list.Count; j++)
                {
                    int newIdx = list[j];
                    if (SameVertex(kept[newIdx], oldIdx)) { match = newIdx; break; }
                }
            }
            else
            {
                buckets[key] = list = new List<int>(2);
            }

            if (match >= 0)
            {
                remap[oldIdx] = match;
            }
            else
            {
                int newIdx = kept.Count;
                kept.Add(oldIdx);
                list.Add(newIdx);
                remap[oldIdx] = newIdx;
            }
        }

        if (kept.Count == n) return s;

        int newN = kept.Count;
        var verts = new V[newN];
        var norms = new V[newN];
        var uvs = hasUv ? new Vector2[newN] : Array.Empty<Vector2>();
        var looks = hasLook ? new Vector2[newN] : [];
        var bones = hasSkin ? new ushort[newN * 4] : Array.Empty<ushort>();
        var weights = hasSkin ? new float[newN * 4] : Array.Empty<float>();
        var morphs = morphCount > 0 ? Enumerable.Range(0, morphCount).Select(_ => new V[newN]).ToArray() : Array.Empty<V[]>();

        for (int i = 0; i < newN; i++)
        {
            int old = kept[i];
            verts[i] = s.Vertices[old];
            norms[i] = s.Normals[old];
            if (hasUv) uvs[i] = s.Uv[old];
            if (hasLook) looks[i] = s.LookRow[old];
            if (hasSkin)
            {
                Array.Copy(s.Bones, old * 4, bones, i * 4, 4);
                Array.Copy(s.Weights, old * 4, weights, i * 4, 4);
            }
            for (int m = 0; m < morphCount; m++) morphs[m][i] = s.Morphs[m][old];
        }

        var indices = new int[s.Indices.Length];
        for (int t = 0; t < indices.Length; t++) indices[t] = remap[s.Indices[t]];

        return new Surface
        {
            Name = s.Name,
            Vertices = verts,
            Normals = norms,
            Uv = uvs,
            LookRow = looks,
            Indices = indices,
            Bones = bones,
            Weights = weights,
            Morphs = morphs
        };
    }

    static M[] ResolveInverseBindMatrices(Rig rig)
    {
        if (rig.Inverse.Length == rig.Base.Count) return rig.Inverse;
        var world = new Dictionary<string, M>(rig.Base.Count);
        var inv = new M[rig.Base.Count];
        for (int i = 0; i < rig.Base.Count; i++)
        {
            var b = rig.Base[i];
            M parent = b.Parent == "" ? M.Identity : world.GetValueOrDefault(b.Parent, M.Identity);
            M m = M.CreateTranslation(b.Offset) * parent;
            world[b.Name] = m;
            inv[i] = M.Invert(m, out var res) ? res : M.Identity;
        }
        return inv;
    }

    // Dynamic morph-target mesh & node lookup (never assumes meshes[1]).
    static (int MeshIndex, int NodeIndex) FindMorphTargetMeshAndNode(JsonNode g, int fallbackBaseCount)
    {
        var meshes = g["meshes"]?.AsArray();
        var nodes = g["nodes"]?.AsArray();
        if (meshes == null || nodes == null) return (-1, -1);

        int meshIndex = -1;
        for (int i = 0; i < meshes.Count; i++)
        {
            var mesh = meshes[i];
            if (mesh == null) continue;
            if (mesh["extras"]?["targetNames"] != null) { meshIndex = i; break; }
            var prims = mesh["primitives"]?.AsArray();
            if (prims != null && prims.Any(pr => pr?["targets"] is JsonArray t && t.Count > 0))
            {
                meshIndex = i;
                break;
            }
        }
        if (meshIndex < 0) return (-1, -1);

        for (int i = 0; i < nodes.Count; i++)
        {
            if (nodes[i]?["mesh"] is { } m && Rig.Index(m) == meshIndex)
                return (meshIndex, i);
        }
        return (meshIndex, fallbackBaseCount + meshIndex);
    }

    static Dictionary<string, string> RenameNodesForProfile(
        JsonNode g,
        JsonArray nodes,
        Rig rig,
        Scene s,
        Dictionary<string, int> ids,
        ExportProfile profile)
    {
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
        var renamed = new Dictionary<string, string>(bones.Count);
        foreach (var bone in bones)
        {
            string finalName = Free(profile.Name(bone.Name));
            nodes[ids[bone.Name]]!["name"] = finalName;
            renamed[bone.Name] = finalName;
        }
        if (!neutral)
        {
            var boneNodes = bones.Select(b => ids[b.Name]).ToHashSet();
            for (int i = 0; i < nodes.Count; i++)
                if (!boneNodes.Contains(i) && nodes[i]!["name"] is { } name) nodes[i]!["name"] = Free(name.ToString());
            (g["asset"]!["extras"] ??= new JsonObject())["boneNames"] = profile.Id;
        }
        return renamed;
    }

    static void AppendSpringBoneExtras(
        JsonNode g,
        Scene s,
        Rig rig,
        Dictionary<string, int> ids,
        Dictionary<string, string> renamedBones)
    {
        var chains = SpringSolver.AllChains(s, rig);
        var colliders = SpringSolver.AllColliders(s, rig);
        if (chains.Count == 0 && colliders.Count == 0) return;

        var chainsJson = new JsonArray();
        foreach (var c in chains)
        {
            var exportedNames = new List<string>(c.Bones.Length);
            var exportedNodes = new List<int>(c.Bones.Length);
            foreach (string b in c.Bones)
            {
                if (!ids.TryGetValue(b, out int nIdx)) continue;
                exportedNames.Add(renamedBones.GetValueOrDefault(b, b));
                exportedNodes.Add(nIdx);
            }
            if (exportedNames.Count == 0) continue;
            chainsJson.Add(J(new
            {
                name = c.Name,
                bones = exportedNames,
                nodes = exportedNodes,
                stiffness = c.Stiffness,
                drag = c.Drag,
                gravity = c.Gravity,
                radius = c.Radius,
                maxAngle = c.MaxAngle
            }));
        }

        var collidersJson = new JsonArray();
        foreach (var col in colliders)
        {
            if (!ids.TryGetValue(col.Bone, out int nIdx)) continue;
            var colObj = new JsonObject
            {
                ["bone"] = renamedBones.GetValueOrDefault(col.Bone, col.Bone),
                ["node"] = nIdx,
                ["offset"] = J(XYZ(col.Offset)),
                ["radius"] = col.Radius
            };
            if (col.IsCapsule && col.Tail is { } tail)
                colObj["tail"] = J(XYZ(tail));
            collidersJson.Add(colObj);
        }

        if (chainsJson.Count == 0 && collidersJson.Count == 0) return;
        JsonObject BuildSpringPayload() => new()
        {
            ["chains"] = chainsJson.DeepClone(),
            ["colliders"] = collidersJson.DeepClone()
        };
        var rootExtras = (g["extras"] ??= new JsonObject()).AsObject();
        rootExtras["springBones"] = BuildSpringPayload();
        var assetExtras = (g["asset"]!["extras"] ??= new JsonObject()).AsObject();
        assetExtras["springBones"] = BuildSpringPayload();
    }

    // A shape that moves nothing, written as one point that moves by zero.
    static int StillShape(JsonArray accessors, int count, int indexView, int valueView)
    {
        accessors.Add(new JsonObject
        {
            ["type"] = "VEC3",
            ["componentType"] = 5126,
            ["count"] = count,
            ["min"] = J(XYZ(V.Zero)),
            ["max"] = J(XYZ(V.Zero)),
            ["sparse"] = new JsonObject
            {
                ["count"] = 1,
                ["indices"] = new JsonObject { ["bufferView"] = indexView, ["byteOffset"] = 0, ["componentType"] = 5123 },
                ["values"] = new JsonObject { ["bufferView"] = valueView, ["byteOffset"] = 0 }
            }
        });
        return accessors.Count - 1;
    }

    // Unreal makes one Skeletal Mesh asset per mesh in the file, so a character whose face is a mesh
    // of its own arrives in two pieces that someone has to fit together. This puts the face in with
    // the body, which wear the same skeleton. Every part of one mesh needs the same list of shapes, so
    // the body's parts get shapes that move nothing. Node numbers in ids are kept up to date.
    static void JoinFaceToBody(JsonNode g, MemoryStream bin, Dictionary<string, int> ids, int baseCount)
    {
        var nodes = g["nodes"]!.AsArray();
        var meshes = g["meshes"]!.AsArray();
        var (faceMesh, faceNode) = FindMorphTargetMeshAndNode(g, baseCount);
        if (faceMesh < 0 || faceNode < 0 || faceNode >= nodes.Count || nodes[faceNode]!["skin"] is not { } skin) return;
        // An object the user bound to the character has a skin of its own, so it is never picked here.
        int bodyNode = Enumerable.Range(0, nodes.Count).FirstOrDefault(i => i != faceNode && nodes[i]!["mesh"] != null &&
            nodes[i]!["skin"] is { } other && Rig.Index(other) == Rig.Index(skin) && meshes[Rig.Index(nodes[i]!["mesh"])]!["extras"]?["targetNames"] == null, -1);
        if (bodyNode < 0) return;
        var body = meshes[Rig.Index(nodes[bodyNode]!["mesh"])]!;
        var face = meshes[faceMesh]!;
        var parts = body["primitives"]!.AsArray();
        var faceParts = face["primitives"]!.AsArray();
        int shapes = face["extras"]!["targetNames"]!.AsArray().Count;
        if (parts.Any(p => p!["targets"] != null) || faceParts.Any(p => p!["targets"]?.AsArray().Count != shapes)) return;

        var views = g["bufferViews"]!.AsArray();
        var accessors = g["accessors"]!.AsArray();
        int View(int bytes)
        {
            bin.Position = bin.Length;
            while ((bin.Length & 3) != 0) bin.WriteByte(0);
            views.Add(J(new { buffer = 0, byteOffset = bin.Length, byteLength = bytes }));
            bin.Write(new byte[bytes]);
            return views.Count - 1;
        }
        int indexView = View(2), valueView = View(12);
        var still = new Dictionary<int, int>();
        foreach (var part in parts)
        {
            int count = Rig.Index(accessors[Rig.Index(part!["attributes"]!["POSITION"])]!["count"]);
            if (!still.TryGetValue(count, out int shape)) shape = still[count] = StillShape(accessors, count, indexView, valueView);
            part["targets"] = new JsonArray([.. Enumerable.Range(0, shapes).Select(_ => (JsonNode)new JsonObject { ["POSITION"] = shape })]);
        }
        foreach (var part in faceParts) parts.Add(part!.DeepClone());
        body["extras"] ??= new JsonObject();
        body["extras"]!["targetNames"] = face["extras"]!["targetNames"]!.DeepClone();
        if (face["weights"] is { } weights) body["weights"] = weights.DeepClone();
        foreach (var channel in (g["animations"] as JsonArray ?? []).SelectMany(a => a!["channels"]!.AsArray()))
            if (Rig.Index(channel!["target"]!["node"]) == faceNode) channel["target"]!["node"] = bodyNode;

        // Take the emptied face out, and move every number after it down by one.
        meshes.RemoveAt(faceMesh);
        foreach (var node in nodes)
            if (node!["mesh"] is { } m && Rig.Index(m) > faceMesh) node["mesh"] = Rig.Index(m) - 1;
        int Moved(int node) => node > faceNode ? node - 1 : node;
        void Renumber(JsonNode? holder, string key)
        {
            if (holder?[key] is JsonArray list)
                holder[key] = new JsonArray([.. list.Select(n => Rig.Index(n)).Where(n => n != faceNode).Select(n => (JsonNode)Moved(n))]);
        }
        nodes.RemoveAt(faceNode);
        foreach (var node in nodes)
        {
            Renumber(node, "children");
            if (node!["children"] is JsonArray { Count: 0 }) node.AsObject().Remove("children");
        }
        foreach (var scene in g["scenes"]!.AsArray()) Renumber(scene, "nodes");
        foreach (var each in g["skins"]!.AsArray())
        {
            Renumber(each, "joints");
            if (each!["skeleton"] is { } top) each["skeleton"] = Moved(Rig.Index(top));
        }
        foreach (var channel in (g["animations"] as JsonArray ?? []).SelectMany(a => a!["channels"]!.AsArray()))
            channel!["target"]!["node"] = Moved(Rig.Index(channel["target"]!["node"]));
        foreach (string id in ids.Keys.ToList()) ids[id] = Moved(ids[id]);
    }

    // Writes a morph target POSITION delta accessor using glTF 2.0 sparse accessors whenever
    // omitting zero/near-zero deltas saves bytes (cuts 56-morph face GLBs by ~75-85%).
    static int WriteMorphDeltaAccessor(V[] deltas, JsonArray accessors, BufferDelegate buf)
    {
        const float EpsSq = 1e-10f; // 1e-5 m = 0.01 mm threshold
        int n = deltas.Length;
        V lo = new(float.MaxValue), hi = new(float.MinValue);
        int nonZero = 0;
        for (int i = 0; i < n; i++)
        {
            V d = deltas[i];
            if (d.LengthSquared() > EpsSq)
            {
                lo = V.Min(lo, d);
                hi = V.Max(hi, d);
                nonZero++;
            }
        }

        // A shape that leaves this part alone still has to point at some data. glTF allows an accessor
        // with none, but Unreal then throws away every part of the face that has such a shape.
        if (nonZero == 0)
            return buf.ViewVec3 == null ? buf.Vec3(deltas, "VEC3", 5126, 34962, XYZ(V.Zero), XYZ(V.Zero))
                : StillShape(accessors, n, buf.ViewUShort!([0]), buf.ViewVec3([V.Zero]));

        // Include zero in bounds whenever any vertex is omitted (implicit zero).
        if (nonZero < n)
        {
            lo = V.Min(lo, V.Zero);
            hi = V.Max(hi, V.Zero);
        }

        bool useU16 = n <= 65535;
        int idxBytes = useU16 ? 2 : 4;
        bool sparseWins = buf.ViewVec3 != null && (long)nonZero * (idxBytes + 12) < (long)n * 12;
        if (!sparseWins)
            return buf.Vec3(deltas, "VEC3", 5126, 34962, XYZ(lo), XYZ(hi));

        var sparseVals = new V[nonZero];
        int idxView;
        int idxComponentType;
        if (useU16)
        {
            var sparseIdx = new ushort[nonZero];
            int k = 0;
            for (int i = 0; i < n; i++)
            {
                if (deltas[i].LengthSquared() > EpsSq)
                {
                    sparseIdx[k] = (ushort)i;
                    sparseVals[k] = deltas[i];
                    k++;
                }
            }
            idxView = buf.ViewUShort!(sparseIdx);
            idxComponentType = 5123;
        }
        else
        {
            var sparseIdx = new int[nonZero];
            int k = 0;
            for (int i = 0; i < n; i++)
            {
                if (deltas[i].LengthSquared() > EpsSq)
                {
                    sparseIdx[k] = i;
                    sparseVals[k] = deltas[i];
                    k++;
                }
            }
            idxView = buf.ViewInt32!(sparseIdx);
            idxComponentType = 5125;
        }

        int valView = buf.ViewVec3!(sparseVals);
        int sparseAccIdx = accessors.Count;
        accessors.Add(new JsonObject
        {
            ["type"] = "VEC3",
            ["componentType"] = 5126,
            ["count"] = n,
            ["min"] = J(XYZ(lo)),
            ["max"] = J(XYZ(hi)),
            ["sparse"] = new JsonObject
            {
                ["count"] = nonZero,
                ["indices"] = new JsonObject
                {
                    ["bufferView"] = idxView,
                    ["byteOffset"] = 0,
                    ["componentType"] = idxComponentType
                },
                ["values"] = new JsonObject
                {
                    ["bufferView"] = valView,
                    ["byteOffset"] = 0
                }
            }
        });
        return sparseAccIdx;
    }

    static List<Moving> AppendProps(
        Scene s,
        JsonNode g,
        JsonArray nodes,
        JsonArray materials,
        JsonArray meshes,
        JsonArray accessors,
        Dictionary<string, int> ids,
        HashSet<string> bound,
        BufferDelegate buf,
        Func<Surface, int> portraitTexture,
        Action<string, string, string> addNode,
        AvatarPaint? avatar = null)
    {
        var exportedMorphs = new List<Moving>();
        // Append only to the export copy, after the objects that parent unskinned hair.
        var hairMaps = new Dictionary<Prop, Surface>();
        foreach (var owner in s.Props.ToArray())
        {
            if (owner.Hair is not { Visible: true } || owner.BuildHair() is not { } hair) continue;
            hair.Mesh.Check();
            hairMaps.Add(hair.Mesh, hair.Map);
            s.Props.Add(hair.Mesh);
        }
        foreach (var p in s.Props)
        {
            addNode(p.Id, p.Name, p.Parent);
            string color = s.Colors.GetValueOrDefault(p.Id, "94B8EB");
            var hairMap = hairMaps.GetValueOrDefault(p);
            var portraitMap = hairMap == null ? p.PortraitSurface(Convert.ToInt32(color, 16)) : null;
            var customPaint = hairMap == null && portraitMap == null ? p.PaintSurface() : null;
            bool hasFaceUvs = customPaint != null && p.FaceUvs != null && p.FaceUvs.Count == p.Faces.Count;
            var map = hairMap ?? portraitMap ?? (hasFaceUvs ? customPaint : null);
            if (map != null && !hasFaceUvs && map.Uv.Length != p.Points.Count)
                throw new InvalidDataException("Texture coordinates must match the mesh points.");
            // Portraits mask the back of the head. Hair and 3D-painted props use their map on every face.
            var front = map == null || hairMap != null || hasFaceUvs ? null : p.Faces.Select(p.PortraitFront).ToArray();
            var uv = map == null ? null : new List<Vector2>();
            var backCopies = new Dictionary<int, int>();
            var influences = new List<Influence>();
            var srcVertIndices = new List<int>();
            var pos = new List<V>(); var normals = new List<V>(); var indices = new List<int>();
            V low = new(float.MaxValue), high = new(float.MinValue);
            var smoothNorms = p.Smooth ? p.Normals(p.Points) : null;
            if (p.Smooth && !hasFaceUvs)
            {
                pos.AddRange(p.Points); normals.AddRange(smoothNorms!);
                for (int vi = 0; vi < p.Points.Count; vi++) srcVertIndices.Add(vi);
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
                pos.Add(pos[j]); normals.Add(normals[j]); uv.Add(Vector2.Zero); srcVertIndices.Add(j);
                if (p.Skin != null) influences.Add(influences[j]);
                return copy;
            }
            for (int i = 0; i < p.Faces.Count; i++)
            {
                var f = p.Faces[i]; int start = pos.Count;
                bool back = front != null && !front[i];
                if (p.Smooth && !hasFaceUvs)
                {
                    foreach (var (a, b, c) in Polygon.Triangles(p, i))
                    {
                        if (back) indices.AddRange([BackIndex(f[a]), BackIndex(f[b]), BackIndex(f[c])]);
                        else indices.AddRange([f[a], f[b], f[c]]);
                    }
                    continue;
                }
                var flatN = smoothNorms == null ? p.Normal(i) : default;
                for (int k = 0; k < f.Length; k++)
                {
                    int j = f[k];
                    var v = p.Points[j]; pos.Add(v); normals.Add(smoothNorms != null ? smoothNorms[j] : flatN);
                    srcVertIndices.Add(j);
                    if (hasFaceUvs) uv!.Add(p.FaceUvs![i][k]);
                    else uv?.Add(back ? Vector2.Zero : map!.Uv[j]);
                    if (p.Skin != null) influences.Add(p.Skin.Weights[j]);
                    low = V.Min(v, low); high = V.Max(v, high);
                }
                foreach (var (a, b, c) in Polygon.Triangles(p, i)) indices.AddRange([start + a, start + b, start + c]);
            }
            int position = buf.Vec3(pos.ToArray(), "VEC3", 5126, 34962, XYZ(low), XYZ(high));
            int normal = buf.Vec3(normals.ToArray(), "VEC3", 5126, 34962, null, null);
            int index = buf.Int32(indices.ToArray(), "SCALAR", 5125, 34963, null, null);
            var primitive = J(new { attributes = new { POSITION = position, NORMAL = normal }, indices = index, material = materials.Count });
            if (p.Skin is { } skin)
            {
                bound.Add(p.Id);
                var skins = (g["skins"] ??= new JsonArray()).AsArray();
                nodes[ids[p.Id]]!["skin"] = skins.Count;
                int inverse = buf.Mat4!(skin.Inverse, "MAT4", 5126, 0, null, null);
                skins.Add(J(new { joints = skin.Names.Select(n => ids[n]).ToArray(), inverseBindMatrices = inverse }));
                var joints = new ushort[influences.Count * 4];
                var weights = new Vector4[influences.Count];
                for (int i = 0; i < influences.Count; i++)
                {
                    var shares = influences[i].ToMix().Where(x => x.Value > 1e-6f).OrderByDescending(x => x.Value).ToArray();
                    float total = shares.Sum(x => x.Value);
                    for (int k = 0; k < shares.Length; k++)
                    {
                        joints[i * 4 + k] = (ushort)shares[k].Key;
                        weights[i][k] = shares[k].Value / total;
                    }
                }
                int jointAccessor = buf.UShort(joints, "VEC4", 5123, 34962, null, null);
                accessors[jointAccessor]!["count"] = influences.Count;
                primitive["attributes"]!["JOINTS_0"] = jointAccessor;
                primitive["attributes"]!["WEIGHTS_0"] = buf.Vec4(weights, "VEC4", 5126, 34962, null, null);
            }
            // Export authored Prop.ShapeKeys as native glTF 2.0 morph targets!
            List<string>? propTargetNames = null;
            float[]? propMorphWeights = null;
            if (p.ShapeKeys is { Count: > 0 } skMap)
            {
                var targets = new JsonArray();
                propTargetNames = [];
                foreach (string skName in p.ShapeKeyNames())
                {
                    var srcDeltas = skMap[skName];
                    if (srcDeltas == null || srcDeltas.Length != p.Points.Count) continue;
                    var outDeltas = new V[pos.Count];
                    V dMin = new(float.MaxValue), dMax = new(float.MinValue);
                    for (int vi = 0; vi < pos.Count; vi++)
                    {
                        V d = srcDeltas[srcVertIndices[vi]];
                        outDeltas[vi] = d;
                        dMin = V.Min(dMin, d); dMax = V.Max(dMax, d);
                    }
                    int tAcc = buf.Vec3(outDeltas, "VEC3", 5126, 34962, XYZ(dMin), XYZ(dMax));
                    var target = J(new { POSITION = tAcc });
                    if (smoothNorms != null)
                    {
                        // A baked cape changes its shading as it folds. Compute normals before
                        // UV splits, then map their deltas to the same vertices as POSITION.
                        var points = p.Points.ToArray();
                        for (int j = 0; j < points.Length; j++) points[j] += srcDeltas[j];
                        var shaped = p.Normals(points);
                        var normalDeltas = new V[pos.Count];
                        for (int vi = 0; vi < pos.Count; vi++)
                            normalDeltas[vi] = shaped[srcVertIndices[vi]] - normals[vi];
                        target["NORMAL"] = buf.Vec3(normalDeltas, "VEC3", 5126, 34962, null, null);
                    }
                    targets.Add(target);
                    propTargetNames.Add(skName);
                }
                if (targets.Count > 0)
                {
                    primitive["targets"] = targets;
                    var tracks = propTargetNames.Select(name => Prop.ShapeKeyParam(p.Id, name)).ToArray();
                    float[] Weights() => tracks.Select(k => s.Get(k)).ToArray();
                    propMorphWeights = Weights();
                    exportedMorphs.Add(new Moving(ids[p.Id], "weights", Weights, propMorphWeights));
                }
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
                var uvArr = uv!.ToArray();
                primitive["attributes"]!["TEXCOORD_0"] = buf.Vec2(uvArr, "VEC2", 5126, 34962, null, null);
                primitive["attributes"]!["TANGENT"] = buf.Vec4(ComputeTangents(pos.ToArray(), normals.ToArray(), uvArr, indices.ToArray()), "VEC4", 5126, 34962, null, null);
                if (avatar == null) material["pbrMetallicRoughness"]!["baseColorTexture"] = J(new { index = portraitTexture(map) });
            }
            if (avatar != null) PaintPropForAvatar(material, p, Convert.ToInt32(color, 16), map, hair: hairMap != null, portrait: portraitMap != null, avatar, portraitTexture);
            materials.Add(material);
            nodes[ids[p.Id]]!["mesh"] = meshes.Count;
            var meshObj = J(new { name = p.Name, primitives = new[] { primitive } });
            if (propTargetNames != null && propMorphWeights != null)
            {
                meshObj["weights"] = J(propMorphWeights);
                meshObj["extras"] = new JsonObject { ["targetNames"] = J(propTargetNames) };
            }
            meshes.Add(meshObj);
        }
        return exportedMorphs;
    }

    static byte[] PackGlb(JsonNode g, MemoryStream bin)
    {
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

    // Writes RGB PNG via Png.Write when opaque, or RGBA PNG (color type 6) when any pixel has alpha < 255.
    static byte[] WritePngAuto(int[] argb, int w, int h)
    {
        bool hasAlpha = false;
        for (int i = 0; i < argb.Length; i++)
            if (((argb[i] >> 24) & 255) < 255) { hasAlpha = true; break; }
        if (!hasAlpha) return Png.Write(argb, w, h);

        using var file = new MemoryStream();
        file.Write(PngSignature);
        void Chunk(string name, byte[] data)
        {
            var body = new byte[data.Length + 4];
            Encoding.ASCII.GetBytes(name, body);
            data.CopyTo(body, 4);
            uint c = 0xffffffff;
            foreach (byte b in body) c = PngCrc[(c ^ b) & 255] ^ (c >> 8);
            c ^= 0xffffffff;
            void Number(uint v) => file.Write([(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v]);
            Number((uint)data.Length); file.Write(body); Number(c);
        }
        Chunk("IHDR", [(byte)(w >> 24), (byte)(w >> 16), (byte)(w >> 8), (byte)w, (byte)(h >> 24), (byte)(h >> 16), (byte)(h >> 8), (byte)h, 8, 6, 0, 0, 0]);
        using var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, CompressionLevel.Optimal, true))
        {
            var line = new byte[w * 4 + 1];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int c = argb[y * w + x];
                    line[x * 4 + 1] = (byte)(c >> 16);
                    line[x * 4 + 2] = (byte)(c >> 8);
                    line[x * 4 + 3] = (byte)c;
                    line[x * 4 + 4] = (byte)(c >> 24);
                }
                z.Write(line);
            }
        }
        Chunk("IDAT", packed.ToArray());
        Chunk("IEND", []);
        return file.ToArray();
    }
}
