global using System.IO;
global using System.Numerics;
global using System.Text.Json;
global using V = System.Numerics.Vector3;
global using M = System.Numerics.Matrix4x4;
using System.Globalization;

namespace Studio;

public sealed class Scene
{
    public int Format { get; set; } = 1;
    public string Model { get; set; } = "Mira";
    public List<Prop> Props { get; set; } = [];
    public List<Joint> Joints { get; set; } = [];
    public Dictionary<string, string> Colors { get; set; } = [];
    public Dictionary<string, float> Values { get; set; } = [];
    public SortedDictionary<int, Dictionary<string, float>> Keys { get; set; } = [];
    public int End { get; set; } = 72;
    public int Playhead { get; set; }
    public bool AutoKey { get; set; } = true;
    public bool Pending { get; set; }
    public Dictionary<string, float>? BeforePose { get; set; }
    public string Clip { get; set; } = "Take 01";
    public const int Fps = 24;
    // The built-in characters, in the order the editor lists them. A project stores one of these
    // names (or "Empty"), so only ever add to this list: removing or renaming a name stops old
    // projects from opening.
    public static readonly string[] Starters = ["Mira", "Nova", "Aria", "Wren"];
    // Wren wears trousers, so the skirt length and flare settings do not apply to her.
    public static bool HasSkirt(string model) => model != "Wren";
    public static readonly JsonSerializerOptions Options = new() { IncludeFields = true };
    public string Pack() => JsonSerializer.Serialize(this, Options);
    public static Scene Read(string json)
    {
        var s = JsonSerializer.Deserialize<Scene>(json, Options) ?? throw new InvalidDataException();
        if (s.Format != 1 || (s.Model != "Empty" && !Starters.Contains(s.Model)) ||
            s.End is < 1 or > 2400 || s.Keys.Any(k => k.Key < 0 || k.Key > s.End || k.Value == null || k.Value.Keys.Any(key => !Animated(key))))
            throw new InvalidDataException("Unsupported project version, model or timeline.");
        foreach (var p in s.Props) p.Check();
        foreach (var c in s.Colors.Values)
            if (c == null || c.Length != 6 || !c.All(Uri.IsHexDigit)) throw new InvalidDataException("Invalid material colour.");
        return s;
    }
    public static void Write(string path, byte[] data)
    {
        var temp = path + "." + Guid.NewGuid() + ".tmp";
        try { File.WriteAllBytes(temp, data); File.Move(temp, path, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    public void Save(string path)
    {
        string json = Pack();
        Read(json);
        Write(path, System.Text.Encoding.UTF8.GetBytes(json));
    }
    // Keys store a complete pose. Shape and material edits remain global.
    public static bool Animated(string k) => k.StartsWith("r/") || k.StartsWith("t/") || k.StartsWith("f/");
    public void Key(int frame)
    {
        Keys[frame] = Values.Where(x => Animated(x.Key)).ToDictionary();
        Pending = false;
        BeforePose = null;
    }
    public void DiscardPose()
    {
        foreach (var k in Values.Keys.Where(Animated).ToArray()) Values.Remove(k);
        if (BeforePose != null)
            foreach (var (key, value) in BeforePose)
                if (Animated(key)) Values[key] = value;
        Pending = false;
        BeforePose = null;
        Seek(Playhead);
    }
    public string[] Tracks() => Keys.Values.SelectMany(v => v.Keys).Distinct().ToArray();
    public void RemoveKey(int frame)
    {
        var tracks = Tracks();
        if (!Keys.Remove(frame)) return;
        foreach (string k in tracks) Values.Remove(k);
        Seek(frame);
    }
    public void Seek(float t, string[]? tracks = null)
    {
        Playhead = (int)t;
        if (Keys.Count == 0) return;
        var a = Keys.LastOrDefault(k => k.Key <= t, Keys.First());
        var b = Keys.FirstOrDefault(k => k.Key >= t, Keys.Last());
        float f = a.Key == b.Key ? 0 : (t - a.Key) / (b.Key - a.Key);
        // A transform added after recording began stays constant until it has its own keys.
        foreach (string k in tracks ?? Tracks())
            Values[k] = float.Lerp(a.Value.GetValueOrDefault(k), b.Value.GetValueOrDefault(k), f);
    }
    public float Get(string k, float fallback = 0) => Values.GetValueOrDefault(k, fallback);
    public V Vector(string key, float d = 0) => new(Get(key + "x", d), Get(key + "y", d), Get(key + "z", d));
    public Quaternion Rotation(string id)
    {
        var v = Vector("r/" + id + "/") * (MathF.PI / 180);
        return Quaternion.CreateFromYawPitchRoll(v.Y, v.X, v.Z);
    }
    public V Move(string id) => Vector("t/" + id + "/");
    public V Scale(string id) => Vector("s/" + id + "/", 1);
    public M Local(string id, V origin) => M.CreateScale(Scale(id)) * M.CreateFromQuaternion(Rotation(id)) * M.CreateTranslation(origin + Move(id));
    public void Drop(string id)
    {
        foreach (var d in Keys.Values.Append(Values))
            foreach (string k in d.Keys.Where(k => k.Contains("/" + id + "/")).ToArray()) d.Remove(k);
        Colors.Remove(id);
    }
}
public record Joint(string Name, string Parent, V Offset);
public record Influence(int A, int B, float Blend);
public sealed class Skin
{
    public string[] Names { get; set; } = [];
    public M[] Inverse { get; set; } = [];
    public List<Influence> Weights { get; set; } = [];
    public bool Uses(string name)
    {
        int i = Array.IndexOf(Names, name);
        return i >= 0 && Weights.Any(w => (w.A == i && w.Blend < 1) || (w.B == i && w.Blend > 0));
    }
    public void Forget(string name)
    {
        int i = Array.IndexOf(Names, name);
        if (i < 0) return;
        if (Uses(name)) throw new InvalidOperationException("A vertex still uses this joint.");
        Names = Names.Where((_, n) => n != i).ToArray();
        Inverse = Inverse.Where((_, n) => n != i).ToArray();
        int Map(int k) => k == i ? 0 : k < i ? k : k - 1;
        Weights = Weights.Select(w => new Influence(Map(w.A), Map(w.B), w.Blend)).ToList();
    }

    // Capture the current skeleton as the bind pose. Each vertex starts with two influences.
    public static Skin Bind(Prop p, Rig rig)
    {
        var skin = new Skin { Names = rig.Bones.Select(j => j.Name).ToArray() };
        var matrices = skin.Names.Select(name => rig.World[name]).ToArray();
        skin.Inverse = matrices.Select(m => M.Invert(m, out var inv) ? inv : throw new InvalidDataException("A joint has zero scale.")).ToArray();
        var transformed = p.Points.Select(point => V.Transform(point, rig.World[p.Id])).ToList();
        if (transformed.Any(v => !(v.Length() < 1e5f))) throw new InvalidDataException("Reduce the object's scale before binding.");
        for (int i = 0; i < p.Points.Count; i++)
        {
            V point = transformed[i];
            var near = Enumerable.Range(0, matrices.Length)
                .Select(j => (index: j, d: V.DistanceSquared(point, matrices[j].Translation)))
                .OrderBy(x => x.d).Take(2).ToArray();
            var a = near[0]; var b = near[^1];
            skin.Weights.Add(new(a.index, b.index, a.d / Math.Max(1e-10f, a.d + b.d)));
        }
        if (p.Portrait != null) p.FaceBasis *= rig.World[p.Id];
        p.Points = transformed;
        return skin;
    }
}

public sealed partial class Prop
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Cube";
    public string Parent { get; set; } = "";
    public Skin? Skin { get; set; }
    public List<V> Points { get; set; } = [];
    public List<int[]> Faces { get; set; } = [];
    public void Check()
    {
        if (Paint == null || (Portrait == null) != (FaceAnchors == null) ||
            FaceAnchors is { } anchors && (anchors.Count != Points.Count || anchors.Any(v => !(v.Length() < 10))))
            throw new InvalidDataException("Invalid face mapping.");
        if (Partners != null && (Partners.Length != Points.Count || Partners.Any(i => i < -1 || i >= Points.Count)))
            throw new InvalidDataException("Invalid symmetry pairs.");
        if (Skin is { } skin && (skin.Weights.Count != Points.Count || skin.Names.Length != skin.Inverse.Length ||
            skin.Weights.Any(w => w.A < 0 || w.B < 0 || w.A >= skin.Names.Length || w.B >= skin.Names.Length || w.Blend is < 0 or > 1)))
            throw new InvalidDataException("Invalid joint weights.");
        if (Points.Count == 0 || Faces.Count == 0 || Faces.Any(f => f.Length < 3 || f.Any(i => i < 0 || i >= Points.Count)) ||
           Points.Any(p => !(p.Length() < 1e5f))) throw new InvalidDataException("Invalid mesh points or faces.");
    }
    public V Normal(int i, IReadOnlyList<V>? positions = null)
    {
        positions ??= Points;
        var face = Faces[i];
        V n = default;
        for (int j = 0; j < face.Length; j++) n += V.Cross(positions[face[j]], positions[face[(j + 1) % face.Length]]);
        return n.LengthSquared() > 1e-14f ? V.Normalize(n) : V.UnitY;
    }
    public void Extrude(int i, float amount, float inset = 0)
    {
        Partners = null;
        int[] old = Faces[i];
        V shift = Normal(i) * amount, center = old.Aggregate(V.Zero, (a, b) => a + Points[b]) / old.Length;
        V anchor = FaceAnchors == null ? default : old.Aggregate(V.Zero, (a, b) => a + FaceAnchors[b]) / old.Length;
        if (Portrait != null)
            center -= old.Aggregate(V.Zero, (a, b) => a + FaceOffset(Portrait, FaceAnchors![b])) / old.Length;
        var cap = old.Select(j =>
        {
            V source = Points[j], offset = default;
            if (Portrait != null)
            {
                source -= FaceOffset(Portrait, FaceAnchors![j]);
                var a = V.Lerp(FaceAnchors[j], anchor, inset);
                FaceAnchors.Add(a);
                offset = FaceOffset(Portrait, a);
            }
            Points.Add(V.Lerp(source, center, inset) + offset + shift);
            if (Skin != null) Skin.Weights.Add(Skin.Weights[j]);
            return Points.Count - 1;
        }).ToArray();
        Faces[i] = cap;
        for (int j = 0; j < old.Length; j++)
        {
            int k = (j + 1) % old.Length;
            Faces.Add([old[j], old[k], cap[k], cap[j]]);
        }
    }
    public static Prop Primitive(string type)
    {
        var p = new Prop { Name = type };
        const float r = .18f;
        if (type == "Cube" || type == "Plane")
        {
            foreach (float y in new[] { -r, r })
                p.Points.AddRange([new(-r, y, r), new(r, y, r), new(r, y, -r), new(-r, y, -r)]);
            if (type == "Plane")
            {
                p.Points = p.Points.Take(4).Select(v => v with { Y = 0 }).ToList();
                p.Faces = [[0, 1, 2, 3]];
            }
            else p.Faces = [[3, 2, 1, 0], [4, 5, 6, 7], [0, 1, 5, 4], [1, 2, 6, 5], [2, 3, 7, 6], [3, 0, 4, 7]];
            return p;
        }
        bool sphere = type == "Sphere", cone = type == "Cone";
        int steps = sphere ? 12 : 1, n = 24;
        int[]? prev = null;
        for (int j = 0; j <= steps; j++)
        {
            float angle = (float)j / steps * MathF.PI;
            bool pole = (sphere && (j == 0 || j == steps)) || (cone && j == steps);
            float y = sphere ? -r * MathF.Cos(angle) : j == 0 ? -r : r;
            float radius = pole ? 0 : sphere ? r * MathF.Sin(angle) : r;
            int[] ring = new int[n];
            for (int i = 0; i < n; i++)
            {
                float a = i * MathF.Tau / n;
                if (!pole || i == 0) p.Points.Add(new(radius * MathF.Cos(a), y, -radius * MathF.Sin(a)));
                ring[i] = p.Points.Count - 1;
            }
            if (j == 0 && !pole) p.Faces.Add(ring.Reverse().ToArray());
            if (prev != null) for (int i = 0; i < n; i++)
            {
                int k = (i + 1) % n;
                p.Faces.Add(new[] { prev[i], prev[k], ring[k], ring[i] }.Distinct().ToArray());
            }
            if (j == steps && !pole) p.Faces.Add(ring);
            prev = ring;
        }
        return p;
    }
    public static Prop FromObj(string file)
    {
        var p = new Prop { Name = Path.GetFileNameWithoutExtension(file) };
        foreach (var line in File.ReadLines(file))
        {
            var w = line.Split('#')[0].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (w.Length == 0) continue;
            float F(int i) => float.Parse(w[i], CultureInfo.InvariantCulture);
            if (w[0] == "v") p.Points.Add(new(F(1), F(2), F(3)));
            if (w[0] == "f") p.Faces.Add(w.Skip(1).Select(x => { int n = int.Parse(x.Split('/')[0]); return n < 0 ? p.Points.Count + n : n - 1; }).ToArray());
        }
        p.Check();
        return p;
    }
}
