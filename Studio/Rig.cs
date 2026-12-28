global using System.Text.Json.Nodes;
using System.Runtime.InteropServices;

namespace Studio;

public sealed class Surface
{
    public string Name = "";
    public int Color = 0xffffff, Tint = 0xffffff;
    public int[]? Pixels;
    public int W, H;
    public bool TwoSided;
    public bool LinearClamp;
    public string Alpha = "OPAQUE";
    public float Cutoff = .5f;
    public MaterialStyle? Style;
    public string MaterialGroup = "";
    public V[] Vertices = [], Normals = [], World = [], Directions = [];
    public V[] Original = [], OriginalNormals = [];
    public int PositionAccessor, NormalAccessor;
    public bool Styled;
    public Vector2[] Uv = [];
    // Only set while exporting: which row of the anime look table each point uses (AnimeLook.cs).
    public Vector2[] LookRow = [];
    public int[] Indices = [];
    public ushort[] Bones = [];
    public float[] Weights = [];
    public V[][] Morphs = [];
    // How much of each point belongs to the torso (chest and waist) and to the hips and
    // upper legs, from its joint weights. Arms, head and lower legs count as zero.
    public float[] Torso = [], Seat = [];
    public void Restore()
    {
        Original.CopyTo(Vertices, 0); OriginalNormals.CopyTo(Normals, 0);
        Styled = false;
    }
    // Widens or narrows the body inside one band of height, fading out above and below it.
    // Front is how strongly the front half moves forward and back how strongly the back half does.
    public void Swell(float[] share, float amount, float centre, float reach, float axis, float side, float front, float back)
    {
        if (amount == 0 || reach <= 0) return;
        for (int i = 0; i < Vertices.Length; i++)
        {
            if (share[i] == 0) continue;
            var v = Vertices[i];
            float near = 1 - Math.Abs(v.Y - centre) / reach;
            if (near <= 0) continue;
            float a = amount * share[i] * near * near * (3 - 2 * near);
            float sx = 1 + a * side, sz = 1 + a * (v.Z > axis ? front : back);
            Vertices[i] = new(v.X * sx, v.Y, axis + (v.Z - axis) * sz);
            var n = Normals[i];
            Normals[i] = V.Normalize(new V(n.X / sx, n.Y, n.Z / sz));
        }
        Styled = true;
    }
    public void Shape(Scene scene, float top, float bottom)
    {
        bool hair = Name.StartsWith("hair", StringComparison.Ordinal);
        float length = scene.Get(hair ? "hairLength" : "skirtLength", 1);
        float width = scene.Get(hair ? "hairWidth" : "skirtFlare", 1);
        Styled = length != 1 || width != 1;
        for (int i = 0; i < Vertices.Length; i++)
        {
            var v = Original[i];
            // Keep the crown and waistband fixed while adjusting the ends and matching trim.
            float anchor = hair ? top - (top - bottom) * .47f : top;
            float fraction = Math.Clamp((anchor - v.Y) / (anchor - bottom), 0, 1);
            float scale = 1 + (width - 1) * (hair ? 1 : fraction);
            float height = v.Y < anchor ? length : 1;
            Vertices[i] = new(v.X * scale, anchor + (v.Y - anchor) * height, v.Z * scale);
            var n = OriginalNormals[i];
            float slope = !hair && fraction > 0 && fraction < 1 ? (1 - width) / (anchor - bottom) : 0;
            Normals[i] = V.Normalize(new V(n.X / scale, (n.Y - slope * (v.X * n.X + v.Z * n.Z) / scale) / height, n.Z / scale));
        }
    }
    public void Pose(M[] matrices, float[] face, DualQuaternion[]? dqs = null, bool[]? rigid = null, float dqsBlend = 0f)
    {
        int count = Vertices.Length;
        if (count == 0) return;

        int morphLen = Math.Min(Morphs.Length, face.Length);
        int activeCount = 0;
        for (int m = 0; m < morphLen; m++)
            if (face[m] != 0f) activeCount++;

        float blend = dqs != null && dqsBlend > 0f ? Math.Clamp(dqsBlend, 0f, 1f) : 0f;

        if (count < 1024)
        {
            PoseRange(0, count, matrices, face, morphLen, activeCount, dqs, rigid, blend);
            return;
        }

        int chunkSize = Math.Max(256, (count + Environment.ProcessorCount * 2 - 1) / (Environment.ProcessorCount * 2));
        int chunks = (count + chunkSize - 1) / chunkSize;
        Parallel.For(0, chunks, c =>
        {
            int start = c * chunkSize;
            int end = Math.Min(count, start + chunkSize);
            PoseRange(start, end, matrices, face, morphLen, activeCount, dqs, rigid, blend);
        });
    }

    void PoseRange(int start, int end, M[] matrices, float[] face, int morphLen, int activeCount,
        DualQuaternion[]? dqs, bool[]? rigid, float dqsBlend)
    {
        Span<int> activeMorphs = activeCount <= 256
            ? stackalloc int[activeCount]
            : new int[activeCount];
        if (activeCount > 0)
        {
            int idx = 0;
            for (int m = 0; m < morphLen; m++)
                if (face[m] != 0f) activeMorphs[idx++] = m;
        }

        bool useDqs = dqs != null && dqsBlend > 0f;
        bool pureDqs = dqsBlend >= 0.9999f;

        for (int i = start; i < end; i++)
        {
            V v = Vertices[i];
            for (int mi = 0; mi < activeCount; mi++)
            {
                int m = activeMorphs[mi];
                v += Morphs[m][i] * face[m];
            }
            V n0 = Normals[i];
            int o = i * 4;
            float w0 = Weights[o];

            // Single-influence fast path: exact for both rigid and scaled bones without blending.
            if (w0 >= 0.9999f)
            {
                ref var mat = ref matrices[Bones[o]];
                World[i] = V.Transform(v, mat);
                V nSingle = V.TransformNormal(n0, mat);
                Directions[i] = nSingle.LengthSquared() > 1e-20f ? V.Normalize(nSingle) : V.Zero;
                continue;
            }

            int b0 = Bones[o], b1 = Bones[o + 1], b2 = Bones[o + 2], b3 = Bones[o + 3];
            float w1 = Weights[o + 1], w2 = Weights[o + 2], w3 = Weights[o + 3];

            bool canDqs = useDqs
                && (rigid == null
                    || ((w0 == 0f || rigid[b0])
                        && (w1 == 0f || rigid[b1])
                        && (w2 == 0f || rigid[b2])
                        && (w3 == 0f || rigid[b3])));

            if (canDqs && DualQuaternionSkinning.Blend4(dqs!, b0, w0, b1, w1, b2, w2, b3, w3, out var dq))
            {
                V pDqs = dq.TransformPoint(v);
                V nDqs = dq.TransformNormal(n0);
                V nDqsU = nDqs.LengthSquared() > 1e-20f ? V.Normalize(nDqs) : V.Zero;

                if (pureDqs)
                {
                    World[i] = pDqs;
                    Directions[i] = nDqsU;
                    continue;
                }

                V pLbs = default, nLbs = default;
                if (w0 != 0f) { ref var mat = ref matrices[b0]; pLbs += V.Transform(v, mat) * w0; nLbs += V.TransformNormal(n0, mat) * w0; }
                if (w1 != 0f) { ref var mat = ref matrices[b1]; pLbs += V.Transform(v, mat) * w1; nLbs += V.TransformNormal(n0, mat) * w1; }
                if (w2 != 0f) { ref var mat = ref matrices[b2]; pLbs += V.Transform(v, mat) * w2; nLbs += V.TransformNormal(n0, mat) * w2; }
                if (w3 != 0f) { ref var mat = ref matrices[b3]; pLbs += V.Transform(v, mat) * w3; nLbs += V.TransformNormal(n0, mat) * w3; }

                World[i] = V.Lerp(pLbs, pDqs, dqsBlend);
                V nLbsU = nLbs.LengthSquared() > 1e-20f ? V.Normalize(nLbs) : V.Zero;
                V nMix = V.Lerp(nLbsU, nDqsU, dqsBlend);
                Directions[i] = nMix.LengthSquared() > 1e-20f ? V.Normalize(nMix) : nDqsU;
                continue;
            }

            V p = default, n = default;
            if (w0 != 0f) { ref var mat = ref matrices[b0]; p += V.Transform(v, mat) * w0; n += V.TransformNormal(n0, mat) * w0; }
            if (w1 != 0f) { ref var mat = ref matrices[b1]; p += V.Transform(v, mat) * w1; n += V.TransformNormal(n0, mat) * w1; }
            if (w2 != 0f) { ref var mat = ref matrices[b2]; p += V.Transform(v, mat) * w2; n += V.TransformNormal(n0, mat) * w2; }
            if (w3 != 0f) { ref var mat = ref matrices[b3]; p += V.Transform(v, mat) * w3; n += V.TransformNormal(n0, mat) * w3; }
            World[i] = p;
            Directions[i] = n.LengthSquared() > 1e-20f ? V.Normalize(n) : V.Zero;
        }
    }
}

public sealed partial class Rig
{
    public JsonNode Source;
    public string Model = "Empty";
    public byte[] Bin = [];
    public List<Surface> Parts = [];
    public List<Joint> Base = [];
    public List<Joint> Bones = [];
    public string[] Expressions = [];
    // Set by a head that makes its own face tracking shapes instead of the ones cut out of the base face.
    internal Func<(string[] Names, Dictionary<Surface, V[][]> Shapes)>? OwnTracking;
    public bool Procedural;
    public List<SpringChain> Springs = [];
    public List<SpringCollider> Colliders = [];
    public Dictionary<string, M> World = [];
    public Dictionary<string, V[]> Posed = [];
    // Where each built-in joint sits before any posing.
    public Dictionary<string, V> Rest = [];
    public M ForPoint(Prop p, int index)
    {
        if (p.Skin is not { } skin) return World[p.Id];
        var w = skin.Weights[index];
        M SkinMatrix(int k) => skin.Inverse[k] * World[skin.Names[k]];
        if (w.TwoJoints) return M.Lerp(SkinMatrix(w.A), SkinMatrix(w.B), w.Blend);
        M sum = default;
        foreach (var (joint, weight) in w.Shares())
            if (weight > 0) sum += SkinMatrix(joint) * weight;
        return sum;
    }
    public M[] Inverse = [];
    public static int Index(JsonNode? n) => n!.GetValue<int>();
    public static float[] ArrayOf(JsonNode? n) => n!.Deserialize<float[]>()!;
    public static int ToColor(float[] f)
    {
        int Srgb(float v) => (int)Math.Round(255 * (v <= .0031308 ? 12.92 * v : 1.055 * Math.Pow(v, 1 / 2.4) - .055));
        return (Srgb(f[0]) << 16) + (Srgb(f[1]) << 8) + Srgb(f[2]);
    }
    public Rig(string model)
    {
        if (model == "Empty")
        {
            Source = JsonNode.Parse("""{"asset":{"version":"2.0","generator":"aRigStudio"},"scene":0,"scenes":[{"nodes":[]}],"nodes":[],"materials":[],"meshes":[],"accessors":[],"bufferViews":[],"buffers":[{}]}""")!;
            return;
        }
        Model = model;
        using var br = new BinaryReader(typeof(Rig).Assembly.GetManifestResourceStream(model.ToLowerInvariant() + ".glb")!);
        br.BaseStream.Position = 12;
        int len = br.ReadInt32(); br.ReadInt32();
        Source = JsonNode.Parse(br.ReadBytes(len))!;
        int size = br.ReadInt32(); br.ReadInt32();
        Bin = br.ReadBytes(size);
        var nodes = Source["nodes"]!.AsArray();
        var bind = new List<M>();
        foreach (var id in Source["skins"]![0]!["joints"]!.AsArray())
        {
            var node = nodes[Index(id)]!;
            var parent = nodes.FirstOrDefault(n => n!["children"]?.AsArray().Any(x => Index(x) == Index(id)) == true);
            var t = ArrayOf(node["translation"]);
            var bone = new Joint(node["name"]!.ToString(), parent?["name"]?.ToString() ?? "", new(t[0], t[1], t[2]));
            Base.Add(bone);
            var mat = M.CreateTranslation(bone.Offset) * Parent(bone.Parent);
            World.Add(bone.Name, mat);
            Rest[bone.Name] = mat.Translation;
            M.Invert(mat, out var inv);
            bind.Add(inv);
        }
        Inverse = bind.ToArray();
        foreach (var mesh in Source["meshes"]!.AsArray())
        {
            if (mesh!["extras"]?["targetNames"] is { } names) Expressions = names.Deserialize<string[]>()!;
            foreach (var pr in mesh["primitives"]!.AsArray())
            {
                var attr = pr!["attributes"]!;
                var mat = Source["materials"]![Index(pr["material"])]!;
                var pbr = mat["pbrMetallicRoughness"]!;
                var s = new Surface
                {
                    Alpha = mat["alphaMode"]?.ToString() ?? "OPAQUE",
                    Cutoff = mat["alphaCutoff"]?.GetValue<float>() ?? .5f,
                    PositionAccessor = Index(attr["POSITION"]),
                    NormalAccessor = Index(attr["NORMAL"]),
                    Name = mat["name"]!.ToString(),
                    TwoSided = mat["doubleSided"]!.GetValue<bool>(),
                    Vertices = Read<V>(attr["POSITION"]),
                    Normals = Read<V>(attr["NORMAL"]),
                    Bones = Read<ushort>(attr["JOINTS_0"]),
                    Weights = Read<float>(attr["WEIGHTS_0"]),
                    Indices = Read<int>(pr["indices"]),
                    Morphs = pr["targets"]?.AsArray().Select(m => Read<V>(m!["POSITION"])).ToArray() ?? []
                };
                s.World = new V[s.Vertices.Length]; s.Directions = new V[s.Vertices.Length];
                s.Original = s.Vertices.ToArray(); s.OriginalNormals = s.Normals.ToArray();
                s.Torso = Share(s, ["hips", "spine", "chest", "upperChest"]);
                s.Seat = Share(s, ["hips", "spine", "leftUpperLeg", "rightUpperLeg"]);
                if (pbr["baseColorFactor"] is { } f) s.Color = ToColor(ArrayOf(f));
                if (pbr["baseColorTexture"] is { } tex)
                {
                    int image = Index(Source["textures"]![Index(tex["index"])]!["source"]);
                    (s.Pixels, s.W, s.H) = Png.Read(View(Source["images"]![image]!["bufferView"]));
                    s.Uv = Read<Vector2>(attr["TEXCOORD_0"]);
                }
                Parts.Add(s);
            }
        }
    }
    ReadOnlySpan<byte> View(JsonNode? n)
    {
        var v = Source["bufferViews"]![Index(n)]!;
        return Bin.AsSpan(Index(v["byteOffset"]), Index(v["byteLength"]));
    }
    T[] Read<T>(JsonNode? n) where T : struct => MemoryMarshal.Cast<byte, T>(View(Source["accessors"]![Index(n)]!["bufferView"])).ToArray();
    public M Parent(string id) => id == "" ? M.Identity : World[id];
    public float[] Face(Scene scene)
    {
        var weights = Expressions.Select(name => scene.Get("f/" + name)).ToArray();
        LipSync.Mix(scene, Expressions, weights);
        return weights;
    }
    float[] Share(Surface s, string[] joints)
    {
        // The skirt's joints took over a share of the hips, so they still count as the hips.
        var counted = Base.Select(b => joints.Contains(SkirtRing.Owns(b.Name) ? "hips" : b.Name)).ToArray();
        var share = new float[s.Vertices.Length];
        for (int k = 0; k < s.Weights.Length; k++)
            if (s.Weights[k] != 0 && s.Bones[k] < counted.Length && counted[s.Bones[k]]) share[k / 4] += s.Weights[k];
        return share;
    }
    public void InitProceduralShares()
    {
        World.Clear();
        Rest.Clear();
        var bind = new List<M>(Base.Count);
        foreach (var bone in Base)
        {
            var mat = M.CreateTranslation(bone.Offset) * Parent(bone.Parent);
            World[bone.Name] = mat;
            Rest[bone.Name] = mat.Translation;
            M.Invert(mat, out var inv);
            bind.Add(inv);
        }
        Inverse = bind.ToArray();
        foreach (var s in Parts)
        {
            s.World = new V[s.Vertices.Length];
            s.Directions = new V[s.Vertices.Length];
            s.Original = s.Vertices.ToArray();
            s.OriginalNormals = s.Normals.ToArray();
            s.Torso = Share(s, ["hips", "spine", "chest", "upperChest", "leftBust", "rightBust"]);
            s.Seat = Share(s, ["hips", "spine", "leftUpperLeg", "rightUpperLeg"]);
        }
    }
    public void Style(Scene s)
    {
        var shaped = new HashSet<Surface>();
        foreach (string group in new[] { "hair", "bottom" })
        {
            if (group == "bottom" && !Scene.HasSkirt(Model)) continue;
            if (Parts.Find(p => p.Name == group) is not { } main) continue;
            var top = main.Original.Max(v => v.Y); var bottom = main.Original.Min(v => v.Y);
            // Drawn hair has its own lengths, and has to stay where it was drawn.
            foreach (var part in Parts.Where(p => p.Name.StartsWith(group) && !DrawnHairBuilder.Owns(p.Name))) { part.Shape(s, top, bottom); shaped.Add(part); }
        }
        // Chest, waist and hips reshape the body and everything worn on it together, so
        // clothes keep covering the skin. 1 leaves the character as made.
        float chest = s.Get("chest", 1) - 1, waist = s.Get("waist", 1) - 1, hips = s.Get("hips", 1) - 1;
        bool body = (chest != 0 || waist != 0 || hips != 0) && new[] { "hips", "spine", "chest", "upperChest", "neck" }.All(Rest.ContainsKey);
        foreach (var part in Parts)
        {
            if (!shaped.Contains(part))
            {
                if (!body && !part.Styled) continue;
                part.Restore();
            }
            if (!body) continue;
            float low = Rest["hips"].Y, belly = Rest["spine"].Y, ribs = Rest["chest"].Y, bust = Rest["upperChest"].Y, neck = Rest["neck"].Y;
            float axis = Rest["spine"].Z;
            part.Swell(part.Torso, chest, bust + (neck - bust) * .15f, (neck - ribs) * .55f, axis, .35f, 1, .25f);
            part.Swell(part.Torso, waist, (belly + ribs) / 2, (bust - low) * .5f, axis, 1, 1, 1);
            part.Swell(part.Seat, hips, low - (belly - low) * .25f, (belly - low) * 2.2f, axis, 1, 1, 1);
        }
    }
    // Both run before posing, because they decide what there is to pose and draw.
    partial void ApplyPaintLayers(Scene s);
    partial void ApplyOwnExpressions(Scene s);
    public void Update(Scene s)
    {
        ApplyOwnExpressions(s);
        ApplyPaintLayers(s);
        Stand(s);
        var matrices = new M[Base.Count];
        for (int i = 0; i < Base.Count; i++) matrices[i] = Inverse[i] * World[Base[i].Name];
        Posed.Clear();
        var hidden = s.HiddenIds();
        foreach (var p in s.Ordered())
        {
            // Hidden objects keep a place but no drawn points, so nothing measures or frames them.
            if (hidden.Contains(p.Id)) continue;
            var morphed = p.EvaluateShapeKeys(s, includeActivePreview: false);
            Posed[p.Id] = morphed.Select((v, i) => V.Transform(v, ForPoint(p, i))).ToArray();
        }
        var face = Face(s);
        Style(s);
        float dqsBlend = (s.Render?.Skinning ?? SkinningMode.Lbs) switch
        {
            SkinningMode.Dqs => 1f,
            SkinningMode.Hybrid => s.Render!.SkinningBlend > 0f ? s.Render.SkinningBlend : 0.80f,
            _ => 0f
        };
        DualQuaternion[]? dqs = null;
        bool[]? rigid = null;
        if (dqsBlend > 0f)
            DualQuaternionSkinning.BuildBoneDualQuaternions(matrices, out dqs, out rigid);
        foreach (var part in Parts)
        {
            part.Tint = !IsPainted(part) && s.TintFor(part.Name) is { } col ? Convert.ToInt32(col, 16) : part.Color;
            part.Pose(matrices, face, dqs, rigid, dqsBlend);
        }
        ShowExpressionPreview(s, matrices);
    }
}
