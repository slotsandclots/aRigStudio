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
        // The keys on either side of a time, which are the same one when only that one counts.
        // Faces can have two keys at one time, which is a jump, and then the later one counts.
        (int Before, int After) Around(ref float t)
        {
            // Adding times up rounds them, and a stepped value must not change a whole frame late for that.
            if (Steps) t += 1e-4f;
            int last = -1, next = Times.Length;
            while (next - last > 1) { int middle = (last + next) / 2; if (Times[middle] <= t) last = middle; else next = middle; }
            return last < 0 ? (0, 0) : next == Times.Length || Steps || Times[last] == t ? (last, last) : (last, next);
        }
        // The value at a time. Cubic tracks store a tangent before and after each value.
        public Vector4 At(float t, bool turn)
        {
            Vector4 Read(int key, int part = 1)
            {
                int start = (Curves ? key * 3 + part : key) * Size;
                return new(Values[start], Values[start + 1], Values[start + 2], Size == 4 ? Values[start + 3] : 0);
            }
            var (before, next) = Around(ref t);
            if (before == next) return Read(next);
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
        // One of the numbers in each key, for face shapes: a key holds one for every shape of the mesh.
        public float One(float t, int which)
        {
            float Read(int key, int part = 1) => Values[(Curves ? key * 3 + part : key) * Size + which];
            var (before, next) = Around(ref t);
            float a = Read(before), b = Read(next);
            if (before == next) return a;
            float gap = Times[next] - Times[before], f = (t - Times[before]) / gap, f2 = f * f, f3 = f2 * f;
            return !Curves ? a + (b - a) * f
                : a * (2 * f3 - 3 * f2 + 1) + Read(before, 2) * gap * (f3 - 2 * f2 + f) + b * (3 * f2 - 2 * f3) + Read(next, 0) * gap * (f3 - f2);
        }
        // When that number last changes, or nothing if it is zero all the way through.
        public float? Changes(int which)
        {
            float last = Times[0];
            bool any = false;
            int each = Curves ? 3 : 1;
            for (int i = 0; i < Times.Length * each; i++)
            {
                float v = Values[i * Size + which];
                any |= v != 0;
                // The value of a cubic key sits between its two tangents, and they can move it as well.
                if (i >= each && v != Values[(i - each) * Size + which] || each == 3 && i % 3 != 1 && v != 0) last = Times[i / each];
            }
            return any ? last : null;
        }
    }
    readonly record struct Local(V Move, Quaternion Turn, V Scale);

    static Quaternion Unit(Vector4 v) => v.LengthSquared() > 1e-12f ? Quaternion.Normalize(new(v.X, v.Y, v.Z, v.W)) : Quaternion.Identity;

    public static MotionFile Read(byte[] data, string? folder)
    {
        // Everything in the JSON is unchecked, so a wrong type or index anywhere means a damaged file.
        try { return Parse(data, folder); }
        catch (Exception e) when (Broken(e))
        {
            throw new InvalidDataException("This GLB or glTF file is damaged or incomplete.", e);
        }
    }

    static bool Broken(Exception e) => e is JsonException or InvalidOperationException or FormatException or ArgumentException or IndexOutOfRangeException or OverflowException or KeyNotFoundException or NullReferenceException;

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
        long total = 0, faceTotal = 0;
        var read = new Dictionary<int, float[]>();
        // Faces have a limit of their own, so that however much they hold, there is room for the body.
        float[] Floats(int index, bool face = false)
        {
            if (read.TryGetValue(index, out var known)) return known;
            var accessor = g["accessors"]![index]!;
            int count = accessor["count"]!.GetValue<int>(), size = accessor["type"]!.ToString() switch { "SCALAR" => 1, "VEC3" => 3, "VEC4" => 4, "MAT4" => 16, _ => throw new FormatException() };
            int kind = accessor["componentType"]!.GetValue<int>(), width = kind switch { 5120 or 5121 => 1, 5122 or 5123 => 2, 5126 => 4, _ => throw new FormatException() };
            if (accessor["sparse"] != null && !face) throw new InvalidDataException("This file stores its animation in a way aRigStudio cannot read. Export it again from Blender.");
            if (count < 0 || (long)count * size + (face ? faceTotal : total) > MostNumbers) throw new InvalidDataException("This file has too much animation in it. Export fewer or shorter animations.");
            if (face) faceTotal += (long)count * size; else total += (long)count * size;
            var values = new float[count * size];
            void Fill(JsonNode place, int many, Func<int, int> to)
            {
                var view = g["bufferViews"]![place["bufferView"]!.GetValue<int>()]!;
                var bytes = Buffer(view["buffer"]!.GetValue<int>());
                int start = checked((view["byteOffset"]?.GetValue<int>() ?? 0) + (place["byteOffset"]?.GetValue<int>() ?? 0));
                int stride = view["byteStride"]?.GetValue<int>() ?? size * width;
                for (int i = 0; i < many; i++)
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
                        values[to(i) * size + k] = v;
                    }
            }
            if (accessor["bufferView"] != null) Fill(accessor, count, i => i);
            // Faces are at rest most of the time, so some programs store only the numbers that are not zero.
            if (accessor["sparse"] is { } few)
            {
                int many = few["count"]!.GetValue<int>();
                if (many < 0 || many > count) throw new FormatException();
                var places = few["indices"]!;
                var view = g["bufferViews"]![places["bufferView"]!.GetValue<int>()]!;
                var bytes = Buffer(view["buffer"]!.GetValue<int>());
                int each = places["componentType"]!.GetValue<int>() switch { 5121 => 1, 5123 => 2, 5125 => 4, _ => throw new FormatException() };
                int start = checked((view["byteOffset"]?.GetValue<int>() ?? 0) + (places["byteOffset"]?.GetValue<int>() ?? 0));
                Fill(few["values"]!, many, i =>
                {
                    var from = bytes.AsSpan(checked(start + i * each), each);
                    return each switch { 1 => from[0], 2 => MemoryMarshal.Read<ushort>(from), _ => checked((int)MemoryMarshal.Read<uint>(from)) };
                });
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

        // The names of the face shapes on the mesh a node shows. Most programs keep them on the mesh, some on its parts.
        JsonNode? MeshOf(int node) => nodes[node]!["mesh"] is { } m ? g["meshes"]![m.GetValue<int>()] : null;
        string[] ShapeNames(int node)
        {
            var mesh = MeshOf(node);
            var names = (mesh?["extras"] as JsonObject)?["targetNames"] as JsonArray ??
                ((mesh?["primitives"] as JsonArray)?.FirstOrDefault()?["extras"] as JsonObject)?["targetNames"] as JsonArray;
            return [.. names?.Select(n => n?.ToString() ?? "") ?? []];
        }
        // The body can be fine when something about a face is not, so such a face is only left out.
        // The second is for what belongs to no animation in particular.
        bool harmed = false, harmedAll = false;
        bool Spoiled(Exception e) => Broken(e) || e is InvalidDataException;
        // Faces that stand somewhere other than at rest, for the animations that do not move them.
        List<(int Node, string Name, float Value)>? standing = null;
        List<(int Node, string Name, float Value)> Standing()
        {
            if (standing != null) return standing;
            standing = [];
            for (int i = 0; i < nodes.Count && standing.Count < MotionFace.MostTracks; i++)
                try
                {
                    if (nodes[i]!["mesh"] == null || (nodes[i]!["weights"] ?? MeshOf(i)!["weights"]) is not JsonArray { Count: > 0 } weights) continue;
                    float[] values = Rig.ArrayOf(weights);
                    if (values.All(v => v == 0)) continue;
                    var names = ShapeNames(i);
                    for (int k = 0; k < Math.Min(names.Length, values.Length); k++) if (values[k] != 0) standing.Add((i, names[k], values[k]));
                }
                catch (Exception e) when (Spoiled(e)) { harmedAll = true; }
            return standing;
        }
        // VRMA files give each expression a node of its own, and how far that is to the side is how strong it is.
        var expressions = new List<(string Name, int Node)>();
        foreach (string kind in new[] { "preset", "custom" })
            try
            {
                foreach (var (name, e) in g["extensions"]?["VRMC_vrm_animation"]?["expressions"]?[kind]?.AsObject() ?? [])
                    if (e?["node"] is { } node) { _ = nodes[node.GetValue<int>()]!; expressions.Add((name, node.GetValue<int>())); }
            }
            catch (Exception e) when (Spoiled(e)) { harmedAll = true; }
        // Nodes that are there only for an expression, so moving them wrongly does the body no harm.
        var spare = expressions.Select(e => e.Node).Where(n => !children[n].Any()).ToHashSet();
        spare.ExceptWith(human?.Values.ToArray() ?? []);
        foreach (var skin in skins) spare.ExceptWith(skin!["joints"]!.AsArray().Select(j => j!.GetValue<int>()));

        var takes = new List<MotionTake>();
        var faceTakes = new List<FaceTake>();
        // Whether times only go up (1), also stand still (0) or run backwards (-1). The same ones are often used by every joint.
        var ways = new Dictionary<float[], int>();
        int Way(float[] times)
        {
            if (ways.TryGetValue(times, out int way)) return way;
            way = 1;
            for (int i = 1; i < times.Length && way >= 0; i++) way = times[i] > times[i - 1] ? way : times[i] == times[i - 1] ? 0 : -1;
            return ways[times] = way;
        }
        int faces = 0;
        long looked = 0;
        foreach (var a in animations)
        {
            var samplers = a!["samplers"]!.AsArray();
            var tracks = new Dictionary<(int Joint, int Kind), Track>();
            if (takes.Count == 1000) throw new InvalidDataException("This file has too many animations.");
            var shown = new Dictionary<int, Track>(); // the face shapes of each mesh, by its node
            float first = float.MaxValue, last = float.MinValue;
            harmed = false;
            foreach (var c in a["channels"]!.AsArray())
            {
                int kind = c!["target"]!["path"]!.ToString() switch { "translation" => 0, "rotation" => 1, "scale" => 2, "weights" => 3, _ => -1 };
                if (kind < 0 || c["target"]!["node"] is not { } target) continue;
                bool forFace = kind == 3 || spare.Contains(target.GetValue<int>());
                try
                {
                    var sampler = samplers[c["sampler"]!.GetValue<int>()]!;
                    string way = sampler["interpolation"]?.ToString() ?? "LINEAR";
                    var track = new Track { Times = Floats(sampler["input"]!.GetValue<int>(), forFace), Values = Floats(sampler["output"]!.GetValue<int>(), forFace),
                        Steps = way == "STEP", Curves = way == "CUBICSPLINE", Size = kind == 1 ? 4 : 3 };
                    if (track.Times.Length == 0) continue;
                    // A key of a face holds one number for each shape, however many the mesh has.
                    if (kind == 3) track.Size = track.Values.Length / track.Times.Length / (track.Curves ? 3 : 1);
                    if (track.Values.Length != track.Times.Length * track.Size * (track.Curves ? 3 : 1)) throw new FormatException();
                    if (Way(track.Times) < (forFace ? 0 : 1)) throw new FormatException();
                    if (kind == 3) { int node = target.GetValue<int>(); _ = ShapeNames(node); shown[node] = track; continue; }
                    tracks[(index[target.GetValue<int>()], kind)] = track;
                    first = Math.Min(first, track.Times[0]); last = Math.Max(last, track.Times[^1]);
                }
                catch (Exception e) when (forFace && Spoiled(e)) { harmed = true; }
            }
            // glTF time starts at 0, but some programs keep the frames a clip was cut from.
            float start = last < first ? shown.Values.Select(t => t.Times[0]).DefaultIfEmpty().Min() : first;
            var face = new List<FaceTrack>();
            void Face(string name, Track track, int which)
            {
                if (faces == MotionFace.MostTracks) { harmed = true; return; }
                if (track.Changes(which) is not { } ends) return;
                faces++;
                face.Add(new(name, Math.Max(0, ends - start), seconds => track.One(start + seconds, which)));
            }
            foreach (var (node, track) in shown)
            {
                // Many meshes can share one long list of numbers, and each looks through all of it.
                if (looked + track.Values.Length > MostNumbers) { harmed = true; continue; }
                looked += track.Values.Length;
                var names = ShapeNames(node);
                for (int k = 0; k < track.Size; k++) Face(k < names.Length ? names[k] : "", track, k);
            }
            foreach (var (name, node) in expressions)
                if (index.TryGetValue(node, out int at) && tracks.TryGetValue((at, 0), out var track)) Face(name, track, 0);
            if (face.Count > 0)
            {
                void Stands(string name, float value) { if (faces == MotionFace.MostTracks) harmed = true; else { faces++; face.Add(new(name, 0, _ => value, false)); } }
                foreach (var (node, name, value) in Standing()) if (!shown.ContainsKey(node)) Stands(name, value);
                foreach (var (name, node) in expressions)
                    if (!(index.TryGetValue(node, out int at) && tracks.ContainsKey((at, 0))) && nodes[node]!["translation"] is { } place && Rig.ArrayOf(place)[0] is var value and not 0) Stands(name, value);
            }
            if (last < first) // Nothing here moves a joint.
            {
                if ((face.Count > 0 || harmed) && faceTakes.Count < 1000) faceTakes.Add(new(a["name"]?.ToString() ?? "Face " + (faceTakes.Count + 1), [.. face], harmed));
                continue;
            }
            takes.Add(new(a["name"]?.ToString() ?? (animations.Count == 1 ? "Motion" : "Motion " + (takes.Count + 1)), last - first, seconds => World(i =>
            {
                float t = start + seconds;
                V Three(int kind, V usual) => tracks.GetValueOrDefault((i, kind))?.At(t, false) is { } v ? new(v.X, v.Y, v.Z) : usual;
                return new(Three(0, still[i].Move), tracks.GetValueOrDefault((i, 1))?.At(t, true) is { } q ? Unit(q) : still[i].Turn, Three(2, still[i].Scale));
            })) { Face = [.. face], FaceDamaged = harmed });
        }
        if (takes.Count == 0) throw new InvalidDataException(faceTakes.Count > 0 ? MotionFace.OnlyFace : "There is no animation of a skeleton in this file.");
        if (harmedAll) takes = [.. takes.Select(t => t with { FaceDamaged = true })];

        var file = new MotionFile
        {
            Joints = [.. order.Select((n, i) => (nodes[n]!["name"]?.ToString() ?? "joint " + n, above[i]))],
            Rest = World(i => still[i]), Takes = takes, FaceTakes = faceTakes,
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
