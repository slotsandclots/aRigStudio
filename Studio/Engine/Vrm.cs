using System.Runtime.InteropServices;

namespace Studio;

// Who made the avatar and what its owner may do with it. VRM files carry this inside them.
public sealed record VrmInfo(string Title, string Author, string Version = "1.0", string Contact = "");

// Which kind of avatar file to write. See Vrm1.cs for what the newer one can do.
public enum VrmVersion { Old, New }

// VRM 0.x, the avatar file VTuber programs open. It is a GLB with one more block that says which
// bone is which, which shapes are blinks, mouth sounds and moods, how hair and ears swing, and how
// the anime shading looks. 0.x is what we write unless asked for 1.0, because VSeeFace opens only
// 0.x. Vrm1.cs turns the finished block into the 1.0 one. Three things differ from our own GLBs: the avatar faces -Z, it stands in a T-pose with
// unturned bones, and it holds no animation, because the performer's tracking moves it.
public static partial class Export
{
    static readonly string[] VrmRequired =
    [
        "hips", "spine", "chest", "neck", "head", "leftUpperArm", "leftLowerArm", "leftHand", "rightUpperArm", "rightLowerArm", "rightHand",
        "leftUpperLeg", "leftLowerLeg", "leftFoot", "rightUpperLeg", "rightLowerLeg", "rightFoot"
    ];

    public static byte[] Vrm(Scene original, Rig rig, VrmInfo info, VrmVersion version = VrmVersion.Old)
    {
        if (!rig.Procedural || VrmRequired.Any(b => rig.Base.All(j => j.Name != b)) || rig.Expressions.Length == 0)
            throw new InvalidOperationException("Avatar files (VRM) need a dressed character with a face and a full skeleton. Start from a recipe such as Celeste.");

        var s = Scene.Read(original.Pack());
        s.Keys.Clear(); s.OtherClips = null; s.Playhead = 0; s.Pending = false; s.BeforePose = null;
        var bones = rig.Base.Concat(s.Joints).Select(b => b.Name).ToHashSet();
        foreach (string k in s.Values.Keys.Where(k => k.StartsWith("f/") || bones.Any(b => k.StartsWith("r/" + b + "/") || k.StartsWith("t/" + b + "/"))).ToArray())
            s.Values.Remove(k);
        if (s.Values.Any(v => v.Value != 1 && bones.Any(b => v.Key.StartsWith("s/" + b + "/"))))
            throw new InvalidOperationException("Avatar files (VRM) cannot hold resized bones. Change the character's proportions in its recipe instead.");

        // The tracking shapes exist only in the avatar file, so they are lent to the rig while it is written.
        var expressions = rig.Expressions;
        var morphs = rig.Parts.ToDictionary(p => p, p => p.Morphs);
        var (tracked, shapes) = FaceTracking.Build(rig);
        var avatar = new AvatarPaint(s.Render);
        byte[] glb;
        try
        {
            rig.Expressions = [.. expressions, .. tracked];
            foreach (var (part, extra) in shapes) part.Morphs = [.. part.Morphs, .. extra];
            glb = BuildProceduralOrGroupedGlb(s, rig, ExportProfiles.Neutral, groupMaterials: true, avatar);
        }
        finally
        {
            rig.Expressions = expressions;
            foreach (var (part, kept) in morphs) part.Morphs = kept;
        }

        int jsonLength = BitConverter.ToInt32(glb, 12);
        var g = JsonNode.Parse(glb.AsSpan(20, jsonLength))!;
        var data = glb.AsSpan(28 + jsonLength).ToArray();
        bool backwards = version == VrmVersion.Old;   // VRM 1.0 faces +Z, as we do.
        if (backwards)
        {
            data = HangOnSwingingBones(g, data, SpringSolver.AllChains(s, rig).Select(c => c.Bones[0]));
            FaceBackwards(g, data);
        }
        using var bin = new MemoryStream();
        bin.Write(data);

        var nodes = g["nodes"]!.AsArray();
        int Node(string name) => Enumerable.Range(0, nodes.Count).First(i => nodes[i]!["name"]?.ToString() == name);
        var meshes = g["meshes"]!.AsArray();
        int face = Enumerable.Range(0, meshes.Count).First(i => meshes[i]!["extras"]?["targetNames"] != null);
        var names = meshes[face]!["extras"]!["targetNames"]!.AsArray().Select(n => n!.ToString()).ToList();
        // Some readers look for the shape names on the mesh and some on its parts.
        foreach (var part in meshes[face]!["primitives"]!.AsArray())
            part!["extras"] = new JsonObject { ["targetNames"] = J(names) };

        rig.Update(s);
        var shut = LidsShut(rig);
        var portrait = Png.Write(Sheet.Picture(s, rig, "face", 512, 512), 512, 512);
        rig.Update(original);
        int Picture(string name, byte[] png)
        {
            g["images"]!.AsArray().Add(J(new { name, bufferView = g["bufferViews"]!.AsArray().Count, mimeType = "image/png" }));
            g["bufferViews"]!.AsArray().Add(J(new { buffer = 0, byteOffset = bin.Length, byteLength = png.Length }));
            bin.Write(png);
            while ((bin.Length & 3) != 0) bin.WriteByte(0);
            g["textures"]!.AsArray().Add(J(new { sampler = 0, source = g["images"]!.AsArray().Count - 1 }));
            return g["textures"]!.AsArray().Count - 1;
        }
        float[] Values(JsonNode part, string kind, int each)
        {
            var a = g["accessors"]![Rig.Index(part["attributes"]![kind])]!; var view = g["bufferViews"]![Rig.Index(a["bufferView"])]!;
            int start = (view["byteOffset"]?.GetValue<int>() ?? 0) + (a["byteOffset"]?.GetValue<int>() ?? 0);
            return MemoryMarshal.Cast<byte, float>(data.AsSpan(start, Rig.Index(a["count"]) * each * 4)).ToArray();
        }
        int? thin = null;
        if (meshes[face]!["primitives"]!.AsArray().FirstOrDefault(p => g["materials"]![Rig.Index(p!["material"])]!["name"]!.ToString() is "Skin" or "Face_Skin") is { } bare &&
            FemaleHead.OutlineMask(rig, Values(bare, "POSITION", 3), backwards, Values(bare, "TEXCOORD_0", 2)) is { } mask) thin = Picture("Outline_Width", mask);
        int cover = Picture("Thumbnail", portrait);

        g["asset"]!.AsObject().Remove("extras");
        g.AsObject().Remove("extras");
        // The block a 0.x file carries. A 1.0 file is made from it.
        var old = new JsonObject
        {
            ["exporterVersion"] = "aRigStudio",
            ["specVersion"] = "0.0",
            // A sold avatar is for its buyer: it may be used to earn money, but not passed on.
            ["meta"] = J(new
            {
                title = info.Title, version = info.Version, author = info.Author, contactInformation = info.Contact, reference = "",
                texture = cover,
                allowedUserName = "ExplicitlyLicensedPerson", violentUssageName = "Disallow", sexualUssageName = "Disallow", commercialUssageName = "Allow",
                otherPermissionUrl = "", licenseName = "Redistribution_Prohibited", otherLicenseUrl = ""
            }),
            ["humanoid"] = VrmHumanoid(rig, Node),
            ["firstPerson"] = VrmLook(meshes.Count, Node("head"), rig.Parts.Any(p => p.Name == "face_skin" && p.Style?.LargeIris == true)),
            ["blendShapeMaster"] = new JsonObject { ["blendShapeGroups"] = AddOwnClips(VrmClips(names, face), s, names, face) },
            ["secondaryAnimation"] = VrmSprings(s, rig, TryNode),
            ["materialProperties"] = VrmMaterials(g, rig, avatar, thin)
        };
        if (version == VrmVersion.New) WriteVrm1(g, old, s, rig, info, shut);
        else
        {
            g["extensionsUsed"] = J(new[] { "KHR_materials_unlit", "VRM" });
            g["extensions"] = new JsonObject { ["VRM"] = old };
        }
        return PackGlb(g, bin);

        int TryNode(string name)
        {
            for (int i = 0; i < nodes.Count; i++)
                if (nodes[i]!["name"]?.ToString() == name) return i;
            return -1;
        }
    }

    // 0.x swings everything below the first bone of a chain, so an object hung on hair would flap about
    // by itself. Such an object is tied to its bone the way skin is instead, and stands beside the
    // skeleton in the file. It moves with the bone exactly as before.
    static byte[] HangOnSwingingBones(JsonNode g, byte[] data, IEnumerable<string> firstBones)
    {
        var nodes = g["nodes"]!.AsArray(); var roots = g["scenes"]![0]!["nodes"]!.AsArray();
        var accessors = g["accessors"]!.AsArray(); var views = g["bufferViews"]!.AsArray();
        using var added = new MemoryStream();
        int Store(ReadOnlySpan<byte> bytes, string type, int component, int count)
        {
            accessors.Add(J(new { bufferView = views.Count, type, componentType = component, count }));
            views.Add(J(new { buffer = 0, byteOffset = data.Length + added.Length, byteLength = bytes.Length }));
            added.Write(bytes);
            return accessors.Count - 1;
        }
        Span<V> Points(JsonNode accessor)
        {
            var a = accessors[Rig.Index(accessor)]!; var view = views[Rig.Index(a["bufferView"])]!;
            return MemoryMarshal.Cast<byte, V>(data.AsSpan((view["byteOffset"]?.GetValue<int>() ?? 0) + (a["byteOffset"]?.GetValue<int>() ?? 0), Rig.Index(a["count"]) * 12));
        }
        Span<Vector4> Tangents(JsonNode accessor)
        {
            var a = accessors[Rig.Index(accessor)]!; var view = views[Rig.Index(a["bufferView"])]!;
            return MemoryMarshal.Cast<byte, Vector4>(data.AsSpan((view["byteOffset"]?.GetValue<int>() ?? 0) + (a["byteOffset"]?.GetValue<int>() ?? 0), Rig.Index(a["count"]) * 16));
        }
        void Bounds(JsonNode accessor)
        {
            V low = new(float.MaxValue), high = new(float.MinValue);
            foreach (V v in Points(accessor)) { low = V.Min(low, v); high = V.Max(high, v); }
            var a = accessors[Rig.Index(accessor)]!;
            a["min"] = J(XYZ(low)); a["max"] = J(XYZ(high));
        }
        int[] Children(int i) => nodes[i]!["children"]?.AsArray().Select(c => Rig.Index(c)).ToArray() ?? [];

        // Joints a person added below a chain swing along with it, so they count too.
        var bones = new Queue<int>(firstBones.Distinct().Select(name => Enumerable.Range(0, nodes.Count).First(i => nodes[i]!["name"]?.ToString() == name)));
        var seen = new HashSet<int>();
        while (bones.TryDequeue(out int bone))
        {
            if (!seen.Add(bone)) continue;
            var hung = Children(bone).Where(c => nodes[c]!["mesh"] != null).ToArray();
            var kept = Children(bone).Except(hung).ToArray();
            foreach (int next in kept) bones.Enqueue(next);
            if (hung.Length == 0) continue;
            foreach (int top in hung) Tie(top, M.Identity, bone);
            if (kept.Length > 0) nodes[bone]!["children"] = J(kept); else nodes[bone]!.AsObject().Remove("children");
        }
        return [.. data, .. added.ToArray()];

        void Tie(int i, M above, int bone)
        {
            var n = nodes[i]!.AsObject();
            float[] t = Rig.ArrayOf(n["translation"]!), r = Rig.ArrayOf(n["rotation"]!), k = Rig.ArrayOf(n["scale"]!);
            M place = M.CreateScale(k[0], k[1], k[2]) * M.CreateFromQuaternion(new(r[0], r[1], r[2], r[3])) * M.CreateTranslation(t[0], t[1], t[2]) * above;
            foreach (int below in Children(i)) Tie(below, place, bone);
            foreach (string moved in new[] { "children", "translation", "rotation", "scale" }) n.Remove(moved);
            roots.Add(i);
            // The points move to where the object sits on the bone. Skinning would bend the normals of
            // a squashed object if its size stayed in the matrix.
            M.Invert(place, out var back);
            M upright = M.Transpose(back);
            V Turned(V normal) => V.Normalize(V.TransformNormal(normal, upright));
            float det3 = place.M11 * (place.M22 * place.M33 - place.M23 * place.M32)
                       - place.M12 * (place.M21 * place.M33 - place.M23 * place.M31)
                       + place.M13 * (place.M21 * place.M32 - place.M22 * place.M31);
            float handFlip = det3 < 0f ? -1f : 1f;
            foreach (var part in g["meshes"]![Rig.Index(n["mesh"])]!["primitives"]!.AsArray())
            {
                var with = part!["attributes"]!;
                var points = Points(with["POSITION"]!); var normals = Points(with["NORMAL"]!);
                foreach (var target in part["targets"]?.AsArray() ?? [])
                {
                    foreach (ref V move in Points(target!["POSITION"]!)) move = V.TransformNormal(move, place);
                    Bounds(target["POSITION"]!);
                    if (target["NORMAL"] is not { } bent) continue;
                    var bends = Points(bent);
                    for (int v = 0; v < bends.Length; v++) bends[v] = Turned(normals[v] + bends[v]) - Turned(normals[v]);
                }
                foreach (ref V point in points) point = V.Transform(point, place);
                foreach (ref V normal in normals) normal = Turned(normal);
                if (with["TANGENT"] is { } tanAcc)
                {
                    var tans = Tangents(tanAcc);
                    for (int v = 0; v < tans.Length; v++)
                    {
                        Vector4 tv = tans[v];
                        V nm = normals[v];
                        V tDir = V.TransformNormal(new V(tv.X, tv.Y, tv.Z), place);
                        V ortho = tDir - nm * V.Dot(nm, tDir);
                        float len2 = ortho.LengthSquared();
                        if (len2 > 1e-12f && float.IsFinite(len2))
                            ortho /= MathF.Sqrt(len2);
                        else
                        {
                            V refAxis = MathF.Abs(nm.Y) < 0.9f ? V.UnitY : V.UnitX;
                            ortho = V.Normalize(V.Cross(refAxis, nm));
                        }
                        float w = (tv.W < 0f ? -1f : 1f) * handFlip;
                        tans[v] = new Vector4(ortho.X, ortho.Y, ortho.Z, w);
                    }
                }
                Bounds(with["POSITION"]!);
                var weights = new Vector4[points.Length]; Array.Fill(weights, Vector4.UnitX);
                with["JOINTS_0"] = Store(new byte[points.Length * 8], "VEC4", 5123, points.Length);
                with["WEIGHTS_0"] = Store(MemoryMarshal.AsBytes(weights.AsSpan()), "VEC4", 5126, points.Length);
            }
            n["skin"] = g["skins"]!.AsArray().Count;
            g["skins"]!.AsArray().Add(J(new { joints = new[] { bone }, inverseBindMatrices = Store(MemoryMarshal.AsBytes(new[] { M.Identity }.AsSpan()), "MAT4", 5126, 1) }));
        }
    }

    // Turns the whole file half way round, so what faced +Z faces -Z: x and z change sign everywhere.
    static void FaceBackwards(JsonNode g, byte[] data)
    {
        var views = g["bufferViews"]!.AsArray();
        var accessors = g["accessors"]!.AsArray();
        Span<float> Floats(JsonNode holder, int count)
        {
            var view = views[Rig.Index(holder["bufferView"])]!;
            int start = (view["byteOffset"]?.GetValue<int>() ?? 0) + (holder["byteOffset"]?.GetValue<int>() ?? 0);
            return MemoryMarshal.Cast<byte, float>(data.AsSpan(start, count * 4));
        }
        static void Turn(Span<float> v)
        {
            for (int i = 0; i + 2 < v.Length; i += 3) { v[i] = -v[i]; v[i + 2] = -v[i + 2]; }
        }
        static void TurnVec4(Span<float> v)
        {
            for (int i = 0; i + 3 < v.Length; i += 4) { v[i] = -v[i]; v[i + 2] = -v[i + 2]; }
        }
        var vectors = new HashSet<int>();
        var tangents = new HashSet<int>();
        var used = g["meshes"]!.AsArray().SelectMany(m => m!["primitives"]!.AsArray());
        foreach (var part in used)
        {
            var attrs = part!["attributes"]!;
            vectors.Add(Rig.Index(attrs["POSITION"]));
            vectors.Add(Rig.Index(attrs["NORMAL"]));
            if (attrs["TANGENT"] is { } tanAcc) tangents.Add(Rig.Index(tanAcc));
            foreach (var target in part["targets"]?.AsArray() ?? [])
                foreach (var (_, a) in target!.AsObject()) vectors.Add(Rig.Index(a));
        }
        // Different accessors may read the same bytes, which must be turned only once.
        var done = new HashSet<(int, int)>();
        void Once(JsonNode holder, int count)
        {
            if (done.Add((Rig.Index(holder["bufferView"]), holder["byteOffset"]?.GetValue<int>() ?? 0))) Turn(Floats(holder, count));
        }
        foreach (int i in vectors)
        {
            var a = accessors[i]!;
            if (a["bufferView"] != null) Once(a, Rig.Index(a["count"]) * 3);
            if (a["sparse"] is { } sparse) Once(sparse["values"]!, Rig.Index(sparse["count"]) * 3);
            if (a["min"] == null) continue;
            var lo = Rig.ArrayOf(a["min"]); var hi = Rig.ArrayOf(a["max"]);
            a["min"] = J(new[] { -hi[0], lo[1], -hi[2] });
            a["max"] = J(new[] { -lo[0], hi[1], -lo[2] });
        }
        foreach (int i in tangents)
        {
            var a = accessors[i]!;
            if (a["bufferView"] == null) continue;
            if (done.Add((Rig.Index(a["bufferView"]), a["byteOffset"]?.GetValue<int>() ?? 0)))
                TurnVec4(Floats(a, Rig.Index(a["count"]) * 4));
        }
        foreach (var skin in g["skins"]?.AsArray() ?? [])
        {
            var a = accessors[Rig.Index(skin!["inverseBindMatrices"])]!;
            if (!done.Add((Rig.Index(a["bufferView"]), 0))) continue;
            var m = Floats(a, Rig.Index(a["count"]) * 16);
            for (int i = 0; i < m.Length; i++)
                if ((i % 4 is 0 or 2) != (i % 16 / 4 is 0 or 2)) m[i] = -m[i];
        }
        foreach (var node in g["nodes"]!.AsArray())
        {
            if (node!["translation"] is { } t) { var v = Rig.ArrayOf(t); node["translation"] = J(new[] { -v[0], v[1], -v[2] }); }
            if (node["rotation"] is { } r) { var q = Rig.ArrayOf(r); node["rotation"] = J(new[] { -q[0], q[1], -q[2], q[3] }); }
        }
    }

    static JsonObject VrmHumanoid(Rig rig, Func<string, int> node) => new()
    {
        // Our bone names are VRM's own, apart from the root and the extra swinging bones.
        ["humanBones"] = J(rig.Base.Where(b => VrmBone(b.Name)).Select(b => new { bone = b.Name, node = node(b.Name), useDefaultValues = true })),
        ["armStretch"] = .05f, ["legStretch"] = .05f, ["upperArmTwist"] = .5f, ["lowerArmTwist"] = .5f,
        ["upperLegTwist"] = .5f, ["lowerLegTwist"] = .5f, ["feetSpacing"] = 0, ["hasTranslationDoF"] = false
    };
    static bool VrmBone(string name) =>
        ExportProfiles.Unity.Bones.ContainsKey(name) && name != "root";

    static JsonObject VrmLook(int meshCount, int head, bool drawnFace)
    {
        static JsonNode Map(float degrees) => J(new { curve = new[] { 0, 0, 0, 1, 1, 1, 1, 0 }, xRange = 90, yRange = degrees });
        return new()
        {
            ["firstPersonBone"] = head,
            ["firstPersonBoneOffset"] = J(new { x = 0, y = .06f, z = 0 }),
            ["meshAnnotations"] = J(Enumerable.Range(0, meshCount).Select(i => new { mesh = i, firstPersonFlag = "Auto" })),
            ["lookAtTypeName"] = "Bone",
            // The turns the CC0 base was made with: further than this the iris leaves the eye.
            // The new face has a larger iris, which the lids would cut sooner.
            ["lookAtHorizontalInner"] = Map(drawnFace ? 5.5f : 8), ["lookAtHorizontalOuter"] = Map(drawnFace ? 10 : 12), ["lookAtVerticalDown"] = Map(drawnFace ? 6 : 10), ["lookAtVerticalUp"] = Map(drawnFace ? 8 : 10)
        };
    }

    static JsonArray VrmClips(List<string> names, int mesh)
    {
        var clips = new JsonArray();
        void Clip(string name, string preset, params (string Shape, int Weight)[] shapes)
        {
            var binds = new JsonArray();
            foreach (var (shape, weight) in shapes)
            {
                int index = names.FindIndex(n => n.Equals(shape, StringComparison.OrdinalIgnoreCase));
                if (index >= 0) binds.Add(J(new { mesh, index, weight }));
            }
            clips.Add(new JsonObject { ["name"] = name, ["presetName"] = preset, ["isBinary"] = false, ["binds"] = binds, ["materialValues"] = new JsonArray() });
        }
        Clip("Neutral", "neutral");
        foreach (string vowel in new[] { "A", "I", "U", "E", "O" }) Clip(vowel, vowel.ToLowerInvariant(), ("MTH_" + vowel, 100));
        Clip("Blink", "blink", ("EYE_Close", 100));
        Clip("Blink_L", "blink_l", ("EYE_Close_L", 100));
        Clip("Blink_R", "blink_r", ("EYE_Close_R", 100));
        // Programs add the tracked mouth on top of a mood. A mood that already opens the
        // mouth fully would tear it, so moods leave most of the mouth to the speaker.
        foreach (string mood in new[] { "Joy", "Angry", "Sorrow", "Fun" }) Mood(mood, mood.ToLowerInvariant());
        foreach (string look in new[] { "LookUp", "LookDown", "LookLeft", "LookRight" }) Clip(look, look.ToLowerInvariant());
        Mood("Surprised", "unknown");
        // Clips with nothing in them still count: programs check that all 52 are there.
        foreach (string name in FaceTracking.Names) Clip(name, "unknown", (name, 100));
        return clips;

        void Mood(string mood, string preset) => Clip(mood, preset, ("EYE_" + mood, 100), ("BRW_" + mood, 100), ("MTH_" + mood, mood == "Surprised" ? 60 : 40));
    }

    enum SpringChainKind { Other, Bust, Wing, Cape, Tail, Twintail, Ponytail, HairSide, Hair }

    static SpringChainKind ClassifySpringChain(SpringChain chain)
    {
        string name = chain.Name ?? "";
        string first = chain.Bones.Length > 0 ? chain.Bones[0] : "";
        if (name.Contains("bust", StringComparison.OrdinalIgnoreCase) || first.Contains("bust", StringComparison.OrdinalIgnoreCase))
            return SpringChainKind.Bust;
        if (name.Contains("wing", StringComparison.OrdinalIgnoreCase) || first.StartsWith("wing", StringComparison.OrdinalIgnoreCase))
            return SpringChainKind.Wing;
        if (name.Contains("cape", StringComparison.OrdinalIgnoreCase) || first.StartsWith("cape", StringComparison.OrdinalIgnoreCase))
            return SpringChainKind.Cape;
        if (name.Contains("twintail", StringComparison.OrdinalIgnoreCase) || first.StartsWith("twintail", StringComparison.OrdinalIgnoreCase))
            return SpringChainKind.Twintail;
        if (name.Contains("pony", StringComparison.OrdinalIgnoreCase) || first.StartsWith("pony", StringComparison.OrdinalIgnoreCase))
            return SpringChainKind.Ponytail;
        if (name.StartsWith("hair_side", StringComparison.OrdinalIgnoreCase) || first.StartsWith("hair_side", StringComparison.OrdinalIgnoreCase))
            return SpringChainKind.HairSide;
        if (name.StartsWith("hair", StringComparison.OrdinalIgnoreCase) || first.StartsWith("hair", StringComparison.OrdinalIgnoreCase))
            return SpringChainKind.Hair;
        if (name.Contains("tail", StringComparison.OrdinalIgnoreCase) || first.Contains("tail", StringComparison.OrdinalIgnoreCase))
            return SpringChainKind.Tail;
        return SpringChainKind.Other;
    }

    static int ResolveSpringCenterNode(SpringChainKind kind, Func<string, int> tryNode) => kind switch
    {
        SpringChainKind.Bust or SpringChainKind.Wing =>
            tryNode("upperChest") is int uc && uc >= 0 ? uc : tryNode("chest"),
        SpringChainKind.Cape or SpringChainKind.Tail =>
            tryNode("hips"),
        _ => -1
    };

    // Builds the full collider list shared by VRM 0.x and VRM 1.0: preserves explicit spheres and
    // capsules from SpringSolver.AllColliders(s, rig), adds back-torso coverage, thigh & upper-arm
    // capsules (unless already present), and HairFinish colliders.
    static List<SpringCollider> BuildVrmColliders(Scene s, Rig rig, Func<string, int> tryNode)
    {
        var body = BodyMetrics.Measure(rig, s.Design?.Body.GarmentStrength ?? 0);
        var baseCols = SpringSolver.AllColliders(s, rig);
        var list = new List<SpringCollider>(baseCols.Count + 24);
        foreach (var c in baseCols)
            if (tryNode(c.Bone) >= 0) list.Add(c);

        // Only the joints of a chain are stopped by the body, and long hair/capes have few of them.
        // Fill in the back between our own colliders so they cannot swing through.
        foreach (string bone in new[] { "hips", "spine", "chest", "upperChest" })
        {
            if (tryNode(bone) < 0) continue;
            float width = bone == "hips" ? body.HipRadiusX : bone == "upperChest" ? body.ChestRadiusX : body.WaistRadiusX;
            float radius = MathF.Min(.10f, width * .78f);
            foreach (float side in new[] { -1f, 0f, 1f })
                list.Add(new SpringCollider { Bone = bone, Offset = new(side * (width - radius), .02f, 0), Radius = radius });
        }

        // Thigh capsules (emitted natively in VRM 1.0 and discretized to 3 spheres in VRM 0.x).
        foreach (string bone in new[] { "leftUpperLeg", "rightUpperLeg" })
        {
            if (tryNode(bone) < 0) continue;
            if (baseCols.Any(c => c.Bone == bone && c.IsCapsule)) continue;
            float r = MathF.Min(.08f, MathF.Max(.045f, body.ThighRadius * .95f));
            float len = MathF.Max(.18f, body.ThighLength);
            list.Add(new SpringCollider
            {
                Bone = bone,
                Offset = new(0, -len * .12f, 0),
                Tail = new(0, -len * .85f, 0),
                Radius = r
            });
        }

        // Upper-arm capsules (emitted natively in VRM 1.0 and discretized to 3 spheres in VRM 0.x).
        foreach (var (upper, lower) in new[] { ("leftUpperArm", "leftLowerArm"), ("rightUpperArm", "rightLowerArm") })
        {
            if (tryNode(upper) < 0) continue;
            if (baseCols.Any(c => c.Bone == upper && c.IsCapsule)) continue;
            if (!body.BoneWorld.TryGetValue(upper, out var uPos) || !body.BoneWorld.TryGetValue(lower, out var lPos)) continue;
            V span = lPos - uPos;
            if (span.LengthSquared() < 1e-4f) continue;
            float r = Math.Clamp(body.ArmRadius * 1.05f, .032f, .065f);
            list.Add(new SpringCollider
            {
                Bone = upper,
                Offset = span * .12f,
                Tail = span * .88f,
                Radius = r
            });
        }

        foreach (var hc in HairFinish.Colliders(rig, body))
            if (tryNode(hc.Bone) >= 0) list.Add(hc);

        return list;
    }

    static int[] SelectVrmColliderGroups(SpringChain chain, SpringChainKind kind, IReadOnlyList<string> groupBones)
    {
        if (kind is SpringChainKind.Bust or SpringChainKind.Other)
            return [];

        string firstBone = chain.Bones.Length > 0 ? chain.Bones[0] : "";
        var chainBones = chain.Bones.ToHashSet(StringComparer.Ordinal);
        var indices = new List<int>();
        for (int i = 0; i < groupBones.Count; i++)
        {
            string bone = groupBones[i];
            if (chainBones.Contains(bone)) continue;
            bool include = kind switch
            {
                SpringChainKind.HairSide => bone.EndsWith("Bust", StringComparison.Ordinal),
                SpringChainKind.Hair or SpringChainKind.Ponytail or SpringChainKind.Twintail =>
                    bone is not ("head" or "neck") && bone != firstBone,
                SpringChainKind.Cape =>
                    bone is "hips" or "spine" or "chest" or "upperChest" or "leftUpperLeg" or "rightUpperLeg" or "leftUpperArm" or "rightUpperArm",
                SpringChainKind.Wing =>
                    // Skip chest/upperChest colliders so wing roots behind the shoulder blades aren't pushed away.
                    bone is "hips" or "spine" or "leftUpperLeg" or "rightUpperLeg" or "leftUpperArm" or "rightUpperArm",
                SpringChainKind.Tail =>
                    bone is "hips" or "spine" or "chest" or "leftUpperLeg" or "rightUpperLeg",
                _ => false
            };
            if (include) indices.Add(i);
        }
        return indices.ToArray();
    }

    static JsonObject VrmSprings(Scene s, Rig rig, Func<string, int> tryNode)
    {
        // Offsets are kept in Unity's handedness, which is our own with x mirrored.
        // Capsules are discretized into 3 evenly spaced VRM 0.x spheres along [Offset, Tail].
        static IEnumerable<object> ToVrm0Spheres(SpringCollider b)
        {
            if (b.IsCapsule && b.Tail is { } tail)
            {
                for (int k = 0; k < 3; k++)
                {
                    V p = V.Lerp(b.Offset, tail, k * 0.5f);
                    yield return new { offset = new { x = -p.X, y = p.Y, z = p.Z }, radius = b.Radius };
                }
                yield break;
            }
            yield return new { offset = new { x = -b.Offset.X, y = b.Offset.Y, z = b.Offset.Z }, radius = b.Radius };
        }

        var colliders = BuildVrmColliders(s, rig, tryNode)
            .GroupBy(c => c.Bone)
            .Select(c => (Bone: c.Key, Group: J(new
            {
                node = tryNode(c.Key),
                colliders = c.SelectMany(ToVrm0Spheres).ToArray()
            })))
            .ToList();
        var groupBones = colliders.Select(c => c.Bone).ToList();

        var groups = new JsonArray();
        foreach (var chain in SpringSolver.AllChains(s, rig))
        {
            if (chain.Bones.Length == 0) continue;
            int firstNode = tryNode(chain.Bones[0]);
            if (firstNode < 0) continue;

            var kind = ClassifySpringChain(chain);
            var hold = HairFinish.Hold(rig, chain.Name);
            float stiff = hold?.Stiff ?? kind switch
            {
                SpringChainKind.Bust => Math.Clamp(chain.Stiffness * 3.0f, 0f, 4f),
                SpringChainKind.Wing => Math.Clamp(chain.Stiffness * 2.2f, 0f, 4f),
                SpringChainKind.Cape => Math.Clamp(chain.Stiffness * 1.4f, 0f, 4f),
                SpringChainKind.Tail => Math.Clamp(chain.Stiffness * 1.8f, 0f, 4f),
                SpringChainKind.Twintail => Math.Clamp(chain.Stiffness * 2.0f, 0f, 4f),
                SpringChainKind.Hair or SpringChainKind.HairSide or SpringChainKind.Ponytail => Math.Clamp(chain.Stiffness * 0.8f, 0f, 4f),
                _ => Math.Clamp(chain.Stiffness * 2.0f, 0f, 4f)
            };
            float grav = hold?.Weight ?? kind switch
            {
                SpringChainKind.Bust => Math.Clamp(chain.Gravity * 0.14f, 0f, 0.08f),
                SpringChainKind.Wing => Math.Clamp(chain.Gravity * 0.18f, 0f, 0.25f),
                SpringChainKind.Cape => Math.Clamp(chain.Gravity * 1.45f, 0f, 2f),
                SpringChainKind.Tail => Math.Clamp(chain.Gravity * 0.25f, 0f, 1f),
                SpringChainKind.Hair or SpringChainKind.HairSide or SpringChainKind.Ponytail => Math.Clamp(chain.Gravity * 2.2f, 0f, 2f),
                _ => Math.Clamp(chain.Gravity * 0.15f, 0f, 2f)
            };
            float drag = kind switch
            {
                SpringChainKind.Bust => Math.Clamp(MathF.Max(chain.Drag + 0.28f, 0.72f), 0f, 1f),
                SpringChainKind.Wing => Math.Clamp(MathF.Max(chain.Drag + 0.18f, 0.58f), 0f, 1f),
                SpringChainKind.Cape => Math.Clamp(MathF.Max(chain.Drag + 0.15f, 0.45f), 0f, 1f),
                _ => Math.Clamp(chain.Drag + 0.1f, 0f, 1f)
            };
            int centerNode = ResolveSpringCenterNode(kind, tryNode);
            groups.Add(J(new
            {
                comment = chain.Name,
                // Our stiffness is a share from 0 to 1; VRM's pulls harder as it grows, up to 4.
                stiffiness = stiff,
                gravityPower = grav,
                gravityDir = new { x = 0, y = -1, z = 0 },
                dragForce = drag,
                center = centerNode,
                hitRadius = chain.Radius,
                // VRM follows a chain from its first bone down.
                bones = new[] { firstNode },
                colliderGroups = SelectVrmColliderGroups(chain, kind, groupBones)
            }));
        }
        return new() { ["boneGroups"] = groups, ["colliderGroups"] = new JsonArray([.. colliders.Select(c => (JsonNode)c.Group)]) };
    }

    // An attached object, coloured the way the editor draws it. A plain one has no texture, so its two
    // colours go into the material as they are.
    static void PaintPropForAvatar(JsonNode material, Prop p, int rgb, Surface? map, bool hair, bool portrait, AvatarPaint avatar, Func<Surface, int> texture)
    {
        string name = hair ? "hair" : portrait ? "skin_face" : p.Name;
        var part = new Surface { Name = name, Color = map == null ? rgb : 0xffffff, Pixels = map?.Pixels, Style = portrait ? AnimeShader.PortraitSkin : MaterialStyle.DefaultFor(name) };
        var extras = new JsonObject { ["object"] = true, ["hair"] = hair };
        if (map == null)
        {
            material["pbrMetallicRoughness"]!["baseColorFactor"] = J(LinearRgb(avatar.Lit(part, [rgb])[0]));
            int shade = avatar.Shaded(part, [rgb])[0];
            extras["shadeColor"] = J(new[] { (shade >> 16 & 255) / 255f, (shade >> 8 & 255) / 255f, (shade & 255) / 255f, 1 });
        }
        else
        {
            int Painted(int[] pixels) => texture(new Surface { Name = name, Pixels = pixels, W = map.W, H = map.H });
            material["pbrMetallicRoughness"]!["baseColorTexture"] = J(new { index = Painted(avatar.Lit(part, map.Pixels!)) });
            extras["shadeTexture"] = Painted(avatar.Shaded(part, map.Pixels!));
        }
        // The scene is only asked for the tints of the character's own surfaces, which this is not.
        extras["shineTexture"] = texture(new Surface { Name = name, Pixels = avatar.Shine(part, new Scene()), W = AvatarPaint.ShineSize, H = AvatarPaint.ShineSize });
        material["extras"] = extras;
    }

    // MToon, VRM's anime shading: a lit colour, a shadow colour with a soft step between them,
    // a reflection picture for shine, and a thin outline. AvatarPaint makes the colours and the
    // shine with the editor's own shader, so the avatar looks as it does in the editor. The plain
    // glTF material stays underneath for other viewers.
    static JsonArray VrmMaterials(JsonNode g, Rig rig, AvatarPaint avatar, int? thin)
    {
        // Hair is lined in a dark shade of its own colour. A black line round pale hair looks cut
        // out, and shows as a black hole wherever the inside of the hair can be seen.
        float[] hairLine = [.22f, .16f, .26f, 1];
        if ((rig.Parts.Find(p => p.Name == "hair") ?? rig.Parts.Find(p => DrawnHairBuilder.Owns(p.Name))) is { Pixels: { Length: > 0 } pixels } strands)
            for (int k = 0; k < 3; k++) hairLine[k] = (float)pixels.Average(p => p >> (16 - 8 * k) & 255) / 255 * (strands.Style?.OutlineTone ?? .5f);
        var list = new JsonArray();
        int cutouts = 0, clear = 0;
        foreach (var m in g["materials"]!.AsArray())
        {
            string name = m!["name"]!.ToString();
            string alpha = m["alphaMode"]?.ToString() ?? "OPAQUE";
            bool twoSided = m["doubleSided"]?.GetValue<bool>() == true;
            // An object can have any name, so its name says nothing about what it is.
            bool thing = m["extras"]!["object"] != null;
            bool face = !thing && name.StartsWith("Face", StringComparison.Ordinal), glow = !thing && name.EndsWith("_Glow", StringComparison.Ordinal);
            bool skin = !thing && name is "Skin" or "Face_Skin", hair = thing ? m["extras"]!["hair"]!.GetValue<bool>() : name.StartsWith("Hair", StringComparison.Ordinal);
            int mode = alpha == "MASK" ? 1 : alpha == "BLEND" ? 2 : 0;
            bool lined = mode != 2 && !glow && (!face || skin);
            int? texture = m["pbrMetallicRoughness"]!["baseColorTexture"] is { } main ? Rig.Index(main["index"]) : null;
            // glTF keeps colours as light, MToon as they are stored in a picture.
            float[] tint = [.. Rig.ArrayOf(m["pbrMetallicRoughness"]!["baseColorFactor"]).Select((c, k) => k == 3 || c >= 1 ? c : c <= .0031308f ? 12.92f * c : 1.055f * MathF.Pow(c, 1 / 2.4f) - .055f)];
            float[] shadeTint = m["extras"]!["shadeColor"] is { } plain ? Rig.ArrayOf(plain) : [1, 1, 1, 1];
            float opacity = m["extras"]?["materialStyle"]?["opacity"]?.GetValue<float>() ?? 1;
            int? shade = m["extras"]!["shadeTexture"] is { } dark ? Rig.Index(dark) : null;
            int? shine = m["extras"]!["shineTexture"] is { } picture ? Rig.Index(picture) : null;
            var (shift, toony) = avatar.Step(skin, hair);
            var keywords = new JsonObject();
            if (mode == 1) keywords["_ALPHATEST_ON"] = true;
            if (mode == 2) keywords["_ALPHABLEND_ON"] = true;
            if (lined) { keywords["MTOON_OUTLINE_WIDTH_WORLD"] = true; keywords["MTOON_OUTLINE_COLOR_MIXED"] = true; }
            float glowing = glow ? .3f : 0;
            var pictures = new Dictionary<string, int>();
            if (texture is { } lit) pictures["_MainTex"] = lit;
            if (shade is { } shaded) pictures["_ShadeTexture"] = shaded;
            if (glow && texture is { } shining) pictures["_EmissionMap"] = shining;
            if (shine is { } reflection) pictures["_SphereAdd"] = reflection;
            list.Add(new JsonObject
            {
                ["name"] = name,
                ["shader"] = "VRM/MToon",
                ["renderQueue"] = mode == 0 ? 2000 : mode == 1 ? 2450 + cutouts++ : 3000 + clear++,
                ["floatProperties"] = J(new Dictionary<string, float>
                {
                    ["_Cutoff"] = m["alphaCutoff"]?.GetValue<float>() ?? .5f, ["_BumpScale"] = 1, ["_ReceiveShadowRate"] = face || skin ? 0 : 1, ["_ShadingGradeRate"] = 1,
                    ["_ShadeShift"] = shift, ["_ShadeToony"] = toony, ["_LightColorAttenuation"] = 0, ["_IndirectLightIntensity"] = .1f,
                    ["_RimLightingMix"] = .6f, ["_RimFresnelPower"] = 5, ["_RimLift"] = 0,
                    ["_OutlineWidth"] = skin ? .06f : .08f, ["_OutlineScaledMaxDistance"] = 1, ["_OutlineLightingMix"] = 1, ["_DebugMode"] = 0,
                    ["_BlendMode"] = mode, ["_OutlineWidthMode"] = lined ? 1 : 0, ["_OutlineColorMode"] = 1, ["_CullMode"] = twoSided ? 0 : 2, ["_OutlineCullMode"] = 1,
                    ["_SrcBlend"] = mode == 2 ? 5 : 1, ["_DstBlend"] = mode == 2 ? 10 : 0, ["_ZWrite"] = mode == 2 ? 0 : 1, ["_AlphaToMask"] = mode == 1 ? 1 : 0
                }),
                ["vectorProperties"] = J(new Dictionary<string, float[]>
                {
                    ["_Color"] = [tint[0], tint[1], tint[2], mode == 2 ? Math.Min(tint[3], opacity) : 1], ["_ShadeColor"] = shadeTint,
                    ["_MainTex"] = [0, 0, 1, 1], ["_ShadeTexture"] = [0, 0, 1, 1],
                    ["_RimColor"] = [0, 0, 0, 1],
                    ["_EmissionColor"] = [glowing, glowing, glowing, 1], ["_OutlineColor"] = skin ? [.45f, .2f, .2f, 1] : hair ? hairLine : [.22f, .16f, .26f, 1]
                }),
                ["textureProperties"] = J(pictures),
                ["keywordMap"] = keywords,
                ["tagMap"] = new JsonObject { ["RenderType"] = mode == 0 ? "Opaque" : mode == 1 ? "TransparentCutout" : "Transparent" }
            });
            if (skin && thin is { } width) list[^1]!["textureProperties"]!["_OutlineWidthTexture"] = width;
            m.AsObject().Remove("extras");
            m["extensions"] = new JsonObject { ["KHR_materials_unlit"] = new JsonObject() };
        }
        return list;
    }
}
