using System.Runtime.InteropServices;

namespace Studio;

// Animations in GLB and glTF files, and the VRM kinds of them: VRMA files hold one animation for
// VTuber avatars and say which joint is which.
internal static class MotionGltf
{
    const int MostNumbers = 40_000_000;

    sealed class Track
    {
        public float[] Times = [], Values = [];
        public bool Steps, Curves;
        public int Size;
        // The value at a time. Cubic tracks store a tangent before and after each value.
        public Vector4 At(float t, bool turn)
        {
            Vector4 Read(int key, int part = 1)
            {
                int start = (Curves ? key * 3 + part : key) * Size;
                return new(Values[start], Values[start + 1], Values[start + 2], Size == 4 ? Values[start + 3] : 0);
            }
            // Adding times up rounds them, and a stepped value must not change a whole frame late for that.
            if (Steps) t += 1e-4f;
            int next = Array.BinarySearch(Times, t);
            if (next >= 0) return Read(next);
            next = ~next;
            if (next == 0) return Read(0);
            if (next == Times.Length || Steps) return Read(next - 1);
            float gap = Times[next] - Times[next - 1], f = (t - Times[next - 1]) / gap;
            Vector4 a = Read(next - 1), b = Read(next);
            if (Curves)
            {
                float f2 = f * f, f3 = f2 * f;
                return a * (2 * f3 - 3 * f2 + 1) + Read(next - 1, 2) * gap * (f3 - 2 * f2 + f) + b * (3 * f2 - 2 * f3) + Read(next, 0) * gap * (f3 - f2);
            }
            if (!turn) return Vector4.Lerp(a, b, f);
            var q = Quaternion.Slerp(Unit(a), Unit(b), f);
            return new(q.X, q.Y, q.Z, q.W);
        }
    }
    readonly record struct Local(V Move, Quaternion Turn, V Scale);

    static Quaternion Unit(Vector4 v) => v.LengthSquared() > 1e-12f ? Quaternion.Normalize(new(v.X, v.Y, v.Z, v.W)) : Quaternion.Identity;

    public static MotionFile Read(byte[] data, string? folder)
    {
        // Everything in the JSON is unchecked, so a wrong type or index anywhere means a damaged file.
        try { return Parse(data, folder); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or ArgumentException or IndexOutOfRangeException or OverflowException or KeyNotFoundException or NullReferenceException)
        {
            throw new InvalidDataException("This GLB or glTF file is damaged or incomplete.", e);
        }
    }

    static MotionFile Parse(byte[] data, string? folder)
    {
        byte[] json = data, binary = [];
        if (data.Length >= 12 && BitConverter.ToUInt32(data, 0) == 0x46546C67)
        {
            json = [];
            for (long at = 12; at + 8 <= data.Length;)
            {
                uint size = BitConverter.ToUInt32(data, (int)at), kind = BitConverter.ToUInt32(data, (int)at + 4);
                if (at + 8 + size > data.Length) throw new InvalidDataException("This GLB file is cut off.");
                var part = data.AsSpan((int)at + 8, (int)size).ToArray();
                if (kind == 0x4E4F534A) json = part; else if (kind == 0x004E4942 && binary.Length == 0) binary = part;
                at += 8 + size;
            }
        }
        var g = JsonNode.Parse(json, documentOptions: new() { MaxDepth = 64 })!.AsObject();
        if (g["extensionsRequired"]?.AsArray().Any(e => e!.ToString() is "EXT_meshopt_compression" or "KHR_meshopt_compression") == true)
            throw new InvalidDataException("This file is compressed in a way aRigStudio cannot read. Export it again without compression.");
        if (g["animations"]?.AsArray() is not { Count: > 0 } animations) throw new InvalidDataException("There is no animation in this file, only a model.");
        var nodes = g["nodes"]!.AsArray();
        if (nodes.Count > 100_000) throw new InvalidDataException("This file has too many joints.");

        var buffers = new Dictionary<int, byte[]>();
        byte[] Buffer(int index)
        {
            if (buffers.TryGetValue(index, out var known)) return known;
            string? uri = g["buffers"]![index]!["uri"]?.ToString();
            if (uri == null) return buffers[index] = binary;
            if (uri.StartsWith("data:", StringComparison.Ordinal)) return buffers[index] = Convert.FromBase64String(uri[(uri.IndexOf(',') + 1)..]);
            // Only a plain file name beside the glTF: a file must not be able to read elsewhere on the disk.
            string name = Uri.UnescapeDataString(uri);
            if (folder == null || name != Path.GetFileName(name) || name.IndexOfAny(['/', '\\', ':']) >= 0 || name is "." or "..")
                throw new InvalidDataException("This glTF file keeps its data somewhere aRigStudio does not read. Export it as one GLB file.");
            string path = Path.Combine(folder, name);
            if (!File.Exists(path)) throw new InvalidDataException($"This glTF file also needs {name}, which should be next to it.");
            if (new FileInfo(path).Length > MotionFile.LargestFile) throw new InvalidDataException("This file is too big to be read as an animation.");
            return buffers[index] = File.ReadAllBytes(path);
        }
        long total = 0;
        var read = new Dictionary<int, float[]>();
        float[] Floats(int index)
        {
            if (read.TryGetValue(index, out var known)) return known;
            var accessor = g["accessors"]![index]!;
            int count = accessor["count"]!.GetValue<int>(), size = accessor["type"]!.ToString() switch { "SCALAR" => 1, "VEC3" => 3, "VEC4" => 4, "MAT4" => 16, _ => throw new FormatException() };
            int kind = accessor["componentType"]!.GetValue<int>(), width = kind switch { 5120 or 5121 => 1, 5122 or 5123 => 2, 5126 => 4, _ => throw new FormatException() };
            if (accessor["sparse"] != null) throw new InvalidDataException("This file stores its animation in a way aRigStudio cannot read. Export it again from Blender.");
            if (count < 0 || (total += (long)count * size) > MostNumbers) throw new InvalidDataException("This file has too much animation in it. Export fewer or shorter animations.");
            var values = new float[count * size];
            if (accessor["bufferView"] == null) return read[index] = values;
            var view = g["bufferViews"]![accessor["bufferView"]!.GetValue<int>()]!;
            var bytes = Buffer(view["buffer"]!.GetValue<int>());
            int start = checked((view["byteOffset"]?.GetValue<int>() ?? 0) + (accessor["byteOffset"]?.GetValue<int>() ?? 0));
            int stride = view["byteStride"]?.GetValue<int>() ?? size * width;
            for (int i = 0; i < count; i++)
                for (int k = 0; k < size; k++)
                {
                    var from = bytes.AsSpan(checked(start + i * stride + k * width), width);
                    float v = kind switch
                    {
                        5120 => Math.Max((sbyte)from[0] / 127f, -1),
                        5121 => from[0] / 255f,
                        5122 => Math.Max(MemoryMarshal.Read<short>(from) / 32767f, -1),
                        5123 => MemoryMarshal.Read<ushort>(from) / 65535f,
                        _ => MemoryMarshal.Read<float>(from)
                    };
                    if (!(Math.Abs(v) < 1e9f)) throw new FormatException();
                    values[i * size + k] = v;
                }
            return read[index] = values;
        }

        // Joints are whatever a skin uses, whatever is animated or named by the file, and everything above those.
        var parent = Enumerable.Repeat(-1, nodes.Count).ToArray();
        for (int i = 0; i < nodes.Count; i++)
            foreach (var child in nodes[i]!["children"]?.AsArray() ?? [])
            {
                int c = child!.GetValue<int>();
                if (parent[c] < 0) parent[c] = i;
            }
        var used = new bool[nodes.Count];
        void Use(int i) { for (int guard = 0; i >= 0 && !used[i]; i = parent[i]) { used[i] = true; if (++guard > nodes.Count) break; } }
        var skins = g["skins"]?.AsArray() ?? [];
        foreach (var skin in skins) foreach (var j in skin!["joints"]!.AsArray()) Use(j!.GetValue<int>());
        var human = Humanoid(g);
        foreach (int node in human?.Values.ToArray() ?? []) Use(node);
        foreach (var a in animations)
            foreach (var c in a!["channels"]!.AsArray())
                if (c!["target"]?["path"]?.ToString() is "translation" or "rotation" or "scale" && c["target"]!["node"] is { } target) Use(target.GetValue<int>());
        var children = Enumerable.Range(0, nodes.Count).Where(i => used[i] && parent[i] >= 0).ToLookup(i => parent[i]);
        var order = new List<int>();
        var waiting = new Stack<int>(Enumerable.Range(0, nodes.Count).Where(i => used[i] && parent[i] < 0).Reverse());
        while (waiting.TryPop(out int i)) { order.Add(i); foreach (int c in children[i].Reverse()) waiting.Push(c); }
        if (order.Count != used.Count(u => u)) throw new InvalidDataException("The skeleton in this file is damaged: a joint is its own parent.");
        if (order.Count > 4096) throw new InvalidDataException("This file has too many joints.");
        var index = order.Select((node, i) => (node, i)).ToDictionary(x => x.node, x => x.i);
        int[] above = [.. order.Select(n => parent[n] < 0 ? -1 : index[parent[n]])];

        Local[] still = [.. order.Select(n =>
        {
            var node = nodes[n]!;
            float[] Get(string name, float[] usual)
            {
                var v = node[name] == null ? usual : Rig.ArrayOf(node[name]);
                return v.Length == usual.Length && v.All(x => Math.Abs(x) < 1e9f) ? v : throw new FormatException();
            }
            if (node["matrix"] != null)
            {
                var m = Get("matrix", new float[16]);
                if (!M.Decompose(Matrix(m, 0), out var s, out var q, out var t)) throw new FormatException();
                return new Local(t, q, s);
            }
            float[] move = Get("translation", [0, 0, 0]), turn = Get("rotation", [0, 0, 0, 1]), scale = Get("scale", [1, 1, 1]);
            return new Local(new(move[0], move[1], move[2]), Unit(new(turn[0], turn[1], turn[2], turn[3])), new(scale[0], scale[1], scale[2]));
        })];
        Placed[] World(Func<int, Local> local)
        {
            var pose = new Placed[order.Count];
            var full = new M[order.Count];
            for (int i = 0; i < pose.Length; i++)
            {
                var l = local(i);
                full[i] = M.CreateScale(l.Scale) * M.CreateFromQuaternion(l.Turn) * M.CreateTranslation(l.Move);
                if (above[i] >= 0) full[i] *= full[above[i]];
                // A joint shrunk to nothing points nowhere, so its scale is left out then.
                pose[i] = new(Straight(full[i]) ?? (above[i] < 0 ? l.Turn : Quaternion.Normalize(pose[above[i]].Turn * l.Turn)), full[i].Translation);
            }
            return pose;
        }

        var takes = new List<MotionTake>();
        var checkedTimes = new HashSet<float[]>(); // the same one is often used by every joint
        foreach (var a in animations)
        {
            var samplers = a!["samplers"]!.AsArray();
            var tracks = new Dictionary<(int Joint, int Kind), Track>();
            if (takes.Count == 1000) throw new InvalidDataException("This file has too many animations.");
            float first = float.MaxValue, last = float.MinValue;
            foreach (var c in a["channels"]!.AsArray())
            {
                int kind = c!["target"]!["path"]!.ToString() switch { "translation" => 0, "rotation" => 1, "scale" => 2, _ => -1 };
                if (kind < 0 || c["target"]!["node"] is not { } target) continue;
                var sampler = samplers[c["sampler"]!.GetValue<int>()]!;
                string way = sampler["interpolation"]?.ToString() ?? "LINEAR";
                var track = new Track { Times = Floats(sampler["input"]!.GetValue<int>()), Values = Floats(sampler["output"]!.GetValue<int>()),
                    Steps = way == "STEP", Curves = way == "CUBICSPLINE", Size = kind == 1 ? 4 : 3 };
                if (track.Times.Length == 0) continue;
                if (track.Values.Length != track.Times.Length * track.Size * (track.Curves ? 3 : 1)) throw new FormatException();
                if (checkedTimes.Add(track.Times)) for (int i = 1; i < track.Times.Length; i++) if (!(track.Times[i] > track.Times[i - 1])) throw new FormatException();
                tracks[(index[target.GetValue<int>()], kind)] = track;
                first = Math.Min(first, track.Times[0]); last = Math.Max(last, track.Times[^1]);
            }
            if (last < first) continue; // Nothing here moves a joint.
            // glTF time starts at 0, but some programs keep the frames a clip was cut from.
            float start = first;
            takes.Add(new(a["name"]?.ToString() ?? (animations.Count == 1 ? "Motion" : "Motion " + (takes.Count + 1)), last - first, seconds => World(i =>
            {
                float t = start + seconds;
                V Three(int kind, V usual) => tracks.GetValueOrDefault((i, kind))?.At(t, false) is { } v ? new(v.X, v.Y, v.Z) : usual;
                return new(Three(0, still[i].Move), tracks.GetValueOrDefault((i, 1))?.At(t, true) is { } q ? Unit(q) : still[i].Turn, Three(2, still[i].Scale));
            })));
        }
        if (takes.Count == 0) throw new InvalidDataException("There is no animation of a skeleton in this file.");

        var file = new MotionFile
        {
            Joints = [.. order.Select((n, i) => (nodes[n]!["name"]?.ToString() ?? "joint " + n, above[i]))],
            Rest = World(i => still[i]), Takes = takes,
            Known = human?.ToDictionary(h => h.Key, h => index[h.Value]), SureRest = human != null
        };
        // The nodes can be stored in the middle of a movement. The skin remembers how the skeleton
        // stood when it was attached, so that is tried first. Its top joint keeps the node's own
        // place, because a skin does not say how the whole model is turned.
        if (human == null && skins.Count > 0)
        {
            // A skin counts places from its own origin, so only two joints of the same skin compare.
            Dictionary<int, M> hung = [], tops = [];
            foreach (var skin in skins)
            {
                if (skin!["inverseBindMatrices"] is not { } matrices) continue;
                float[] m = Floats(matrices.GetValue<int>());
                var joints = skin["joints"]!.AsArray();
                var bound = new Dictionary<int, M>();
                for (int j = 0; j < joints.Count && j * 16 + 15 < m.Length; j++)
                    if (M.Invert(Matrix(m, j * 16), out var bind)) bound.TryAdd(index[joints[j]!.GetValue<int>()], bind);
                foreach (var (i, bind) in bound)
                    if (above[i] >= 0 && bound.TryGetValue(above[i], out var up) && M.Invert(up, out var back)) hung.TryAdd(i, bind * back);
                    else tops.TryAdd(i, bind);
            }
            bool sure = hung.Count > 0;
            var own = World(i =>
            {
                if (hung.TryGetValue(i, out var from)) return M.Decompose(from, out var s, out var q, out var t) ? new Local(t, Quaternion.Normalize(q), s) : still[i];
                if (!tops.TryGetValue(i, out var bind) || Straight(bind) is not { } stood) return still[i];
                // The skin's own axes may differ from the file's by quarter turns. Anything beyond
                // that is the top joint leaning or turning in the moment the file was saved.
                var apart = Quaternion.Normalize(file.Rest[i].Turn * Quaternion.Inverse(stood));
                if (Quarter(apart) is not { } axes) { sure = false; return still[i]; }
                float lean = MathF.Acos(Math.Min(1, Math.Abs(Quaternion.Dot(apart, axes)))) * 360 / MathF.PI;
                if (lean < 1) return still[i];
                if (lean > 35) sure = false;
                var over = above[i] < 0 ? Quaternion.Identity : file.Rest[above[i]].Turn;
                return still[i] with { Turn = Quaternion.Normalize(Quaternion.Inverse(over) * axes * stood) };
            });
            (file.Rest, file.OtherRests, file.SureRest) = (own, [file.Rest], sure);
        }
        return file;
    }
    static M Matrix(float[] m, int k) => new(m[k], m[k + 1], m[k + 2], m[k + 3], m[k + 4], m[k + 5], m[k + 6], m[k + 7],
        m[k + 8], m[k + 9], m[k + 10], m[k + 11], m[k + 12], m[k + 13], m[k + 14], m[k + 15]);
    // The turn inside a matrix that may also scale, mirror or lean. Turning the matrix turns the
    // answer by exactly as much, so motion measured against the rest pose is always right.
    static Quaternion? Straight(in M m)
    {
        V along = new(m.M11, m.M12, m.M13), side = new(m.M21, m.M22, m.M23);
        float x = along.Length(), was = side.Length();
        if (!(x > 1e-12f && was > 1e-12f)) return null;
        along /= x; side /= was; side -= along * V.Dot(along, side);
        float y = side.Length();
        if (!(y > 1e-4f)) return null;
        side /= y;
        V last = V.Cross(along, side);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new(along.X, along.Y, along.Z, 0, side.X, side.Y, side.Z, 0, last.X, last.Y, last.Z, 0, 0, 0, 0, 1)));
    }
    // The closest turn that only swaps axes, if there is a clear one.
    static Quaternion? Quarter(Quaternion q)
    {
        static V Axis(V v)
        {
            V size = V.Abs(v);
            return size.X >= size.Y && size.X >= size.Z ? new(MathF.Sign(v.X), 0, 0) : size.Y >= size.Z ? new(0, MathF.Sign(v.Y), 0) : new(0, 0, MathF.Sign(v.Z));
        }
        V x = Axis(V.Transform(V.UnitX, q)), y = Axis(V.Transform(V.UnitY, q)), z = V.Cross(x, y);
        if (V.Dot(x, y) != 0 || V.Dot(z, V.Transform(V.UnitZ, q)) <= 0) return null;
        return Quaternion.CreateFromRotationMatrix(new(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1));
    }

    // Our joint name to a node, from a VRMA file, a VRM 1 avatar or an older VRM avatar.
    static Dictionary<string, int>? Humanoid(JsonObject g)
    {
        var found = new Dictionary<string, int>();
        var extensions = g["extensions"];
        if ((extensions?["VRMC_vrm_animation"] ?? extensions?["VRMC_vrm"])?["humanoid"]?["humanBones"] is JsonObject bones)
            foreach (var (name, bone) in bones)
            {
                if (bone?["node"] is not { } node) continue;
                // VRM 1 names the thumb after the hand bones; ours, like older VRM, counts from the first bend.
                string ours = name.EndsWith("ThumbMetacarpal", StringComparison.Ordinal) ? name.Replace("Metacarpal", "Proximal")
                    : name.EndsWith("ThumbProximal", StringComparison.Ordinal) ? name.Replace("Proximal", "Intermediate") : name;
                found[ours] = node.GetValue<int>();
            }
        else if (extensions?["VRM"]?["humanoid"]?["humanBones"] is JsonArray old)
            foreach (var bone in old) found[bone!["bone"]!.ToString()] = bone["node"]!.GetValue<int>();
        return found.Count == 0 ? null : found;
    }
}
