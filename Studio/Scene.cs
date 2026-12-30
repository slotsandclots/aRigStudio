global using System.IO;
global using System.Numerics;
global using System.Text.Json;
global using V = System.Numerics.Vector3;
global using M = System.Numerics.Matrix4x4;
using System.Globalization;
using System.Text.Json.Serialization;

namespace Studio;

public sealed partial class Scene
{
    // 2 since skin points can follow up to four joints. Format 1 projects open unchanged: their
    // two-joint weights are already valid four-joint weights, so the upgrade only moves the number.
    // Older editors discard unknown fields on save. Use the earliest format
    // that preserves the recipe (3), any non-neutral face sculpt (4), and several clips, eased
    // keys or an object tree (5), non-neutral calf shaping (6), and male bodies, the later face sliders and the
    // finishing options (7), mouth depth or curve (8), drawn hair, painted layers or authored expressions (9),
    // non-neutral hip joint spacing (10), fitted arms (11), the hourglass base (12), region curves (13)
    // motion fitting (14) and iris detail or a layered bob (15).
    public const int StandardFormat = 2, RecipeFormat = 3, SculptFormat = 4, StudioFormat = 5, CalfFormat = 6, FinishFormat = 7,
        MouthProfileFormat = 8, CreatorFormat = 9, HipSpacingFormat = 10, ArmFitFormat = 11, HourglassFormat = 12, RegionCurveFormat = 13, MotionFitFormat = 14, PortraitFormat = 15, Newest = PortraitFormat;
    static bool UsesIrisDetail(FaceSpec? face) => face != null && (face.Eyes is { Detail: > 0 } || UsesIrisDetail(face.Own));
    static bool UsesMouthProfile(FaceSpec? face) => face != null &&
        (face.MouthDepth != 0 || face.MouthCurve != 0 || UsesMouthProfile(face.Own));
    static bool UsesFinish(CharacterRecipe d)
    {
        static bool Face(FaceSpec? f) => f != null && (f.EyeSize != 0 || f.LidArch != 0 || f.LowerLid != 0 || f.EyeLength != 0 || f.NoseBridge != 0 || f.FaceLength != 0 ||
            f.NoseHeight != 0 || f.NoseWidth != 0 || f.MouthWidth != 0 || f.MouthHeight != 0 || f.BrowTilt != 0 || f.BrowArch != 0 || f.BrowThickness != 0 || f.BrowHeight != 0 ||
            f.Head != null || f.SmoothOutline || f.ChinShadow != 0 || f.LipLine != 0 || f.MaleHead || f.FemaleHead || f.Design != null || f.TidyFolds || f.SoftEars != 0 ||
            f.Eyes is { } e && (!e.Lashes || e.LineWeight != 1 || e.Depth != 0 || e.Detail != 0 || e.LidShadow != 0) || Face(f.Own));
        return d.Body.Form != "female" || d.Body.Curves != 0 || d.Body.SkinGlow != 0 || d.Body.Finish != 0 || d.Body.Sculpt != null || d.Body.MaleHands || d.Hair.Finish != 0 || d.Hair.NapeLift != 0 || d.Hair.SoftLines || d.Hair.Back.Open != 0 || d.Hair.Bangs.Points != 0 || Face(d.Face);
    }
    // Each feature that older editors would lose says here whether this project uses it.
    partial void UsesClips(ref bool used);
    partial void UsesObjectTree(ref bool used);
    // Drawn hair, painted layers and authored expressions (CreatorTools.cs says which files).
    partial void UsesDrawnHair(ref bool used);
    partial void UsesPaintLayers(ref bool used);
    partial void UsesOwnExpressions(ref bool used);
    partial void CheckDrawnHair();
    partial void CheckPaintLayers();
    partial void CheckOwnExpressions();
    partial void CheckClips();
    partial void CheckObjectTree();
    // Export works on a copy: hidden objects leave it and parents come before their children.
    partial void ArrangeObjects();
    internal void PrepareExport() => ArrangeObjects();
    public int Format { get; set; } = StandardFormat;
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
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RenderSettings? Render { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Recipe { get; set; }
    // Keep the editable design with the project. Older files contain just
    // the name, resolved once when the character is first opened.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CharacterRecipe? Design { get; set; }
    internal Rig BuildRig(string? folder = null)
    {
        if (Recipe == null) return new Rig(Model);
        Design ??= CharacterRecipe.Load(CharacterRecipe.FindPath(Recipe, folder));
        return CharacterBuilder.Build(Design);
    }
    internal bool SameCharacter(Scene other) =>
        Model == other.Model && Recipe == other.Recipe &&
        (ReferenceEquals(Design, other.Design) || JsonSerializer.Serialize(Design) == JsonSerializer.Serialize(other.Design));
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<SpringChain>? Springs { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<SpringCollider>? Colliders { get; set; }
    // Preserve simulated rotations through save and undo without adding data to neutral scenes.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public HashSet<string>? PhysicsOwned { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WindField? Wind { get; set; }
    public const int Fps = 24;
    // The built-in characters, in the order the editor lists them. A project stores one of these
    // names (or "Empty"), so only ever add to this list: removing or renaming a name stops old
    // projects from opening.
    public static readonly string[] Starters = ["Mira", "Nova", "Aria", "Wren"];
    // Wren wears trousers, so the skirt length and flare settings do not apply to her.
    public static bool HasSkirt(string model) => model != "Wren";
    public static readonly JsonSerializerOptions Options = new() { IncludeFields = true };
    public string Pack()
    {
        bool newer = false;
        UsesClips(ref newer); UsesObjectTree(ref newer);
        bool creator = false;
        UsesDrawnHair(ref creator); UsesPaintLayers(ref creator); UsesOwnExpressions(ref creator);
        // Missing HipSpacing in older designs defaults to the original skeleton.
        Format = Design != null && (UsesIrisDetail(Design.Face) || HairFinish.Bob(Design.Hair)) ? PortraitFormat :
            Design?.Body.HasMotionFit == true ? MotionFitFormat :
            Design?.Body.SplitCurves == true ? RegionCurveFormat :
            Design != null && Design.Body.Hourglass != 0 ? HourglassFormat :
            Design?.Body.FitsArms == true ? ArmFitFormat :
            Design != null && Design.Body.HipSpacing != 1f ? HipSpacingFormat :
            creator ? CreatorFormat : UsesMouthProfile(Design?.Face) ? MouthProfileFormat :
            Design != null && UsesFinish(Design) ? FinishFormat : Design != null && Design.Body.Calves != 1 ? CalfFormat : newer ? StudioFormat : Design == null ? StandardFormat :
            Design.Face == Design.Face.NeutralShape() ? RecipeFormat : SculptFormat;
        return JsonSerializer.Serialize(this, Options);
    }
    public static Scene Read(string json)
    {
        var s = JsonSerializer.Deserialize<Scene>(json, Options) ?? throw new InvalidDataException();
        if (s.Props == null || s.Keys == null || s.Colors == null || s.Values == null || s.Joints == null)
            throw new InvalidDataException("Incomplete project data.");
        if (s.Format is < 1 or > Newest || (s.Model != "Empty" && !Starters.Contains(s.Model)) ||
            s.End is < 1 or > 2400 || s.Keys.Any(k => k.Key < 0 || k.Key > s.End || k.Value == null || k.Value.Keys.Any(key => !Animated(key))))
            throw new InvalidDataException("Unsupported project version, model or timeline.");
        var jointMap = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var j in s.Joints)
        {
            if (j == null || string.IsNullOrWhiteSpace(j.Name) || !jointMap.TryAdd(j.Name, j.Parent ?? ""))
                throw new InvalidDataException("Invalid or duplicate joint definition.");
        }
        foreach (var name in jointMap.Keys)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal) { name };
            string cur = jointMap[name];
            while (!string.IsNullOrEmpty(cur))
            {
                if (!seen.Add(cur)) throw new InvalidDataException("Cyclic joint hierarchy.");
                if (!jointMap.TryGetValue(cur, out cur!)) break;
            }
        }
        foreach (var p in s.Props) { if (p == null) throw new InvalidDataException("Null prop."); p.Check(); }
        if (s.Format < RecipeFormat && s.Design != null || s.Format is RecipeFormat or SculptFormat or CalfFormat or FinishFormat or MouthProfileFormat or HipSpacingFormat or ArmFitFormat or HourglassFormat or RegionCurveFormat or MotionFitFormat or PortraitFormat && s.Design == null ||
            s.Design != null && (string.IsNullOrWhiteSpace(s.Recipe) || s.Design.Body == null ||
            s.Design.Face?.Eyes == null || s.Design.Hair == null || s.Design.Outfit == null || s.Design.Accessories == null))
            throw new InvalidDataException("Incomplete character design.");
        s.Design?.Body.CheckFit();
        s.CheckClips(); s.CheckObjectTree();
        s.CheckDrawnHair(); s.CheckPaintLayers(); s.CheckOwnExpressions();
        if (s.Format == 1) s.Format = StandardFormat;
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
    public static bool Animated(string k) => k.StartsWith("r/") || k.StartsWith("t/") || k.StartsWith("f/") || k.StartsWith("m/");
    public void Key(int frame)
    {
        string ease = EaseFor(frame);
        Keys[frame] = Values.Where(x => Animated(x.Key)).ToDictionary();
        SetEase(frame, ease);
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
        SetEase(frame, Easing.Linear);
        foreach (string k in tracks) Values.Remove(k);
        Seek(frame);
    }
    public void Seek(float t, string[]? tracks = null)
    {
        Playhead = (int)t;
        if (Keys.Count == 0) return;
        // A transform added after recording began stays constant until it has its own keys.
        Easing.Sample(Keys, Eases, t, tracks ?? Tracks(), Values);
    }
    // Lifts an arm from straight out to the side: 90 is straight up, negative lowers it. A real
    // shoulder barely rises at first, so the collarbone joins in above 30 degrees and gives up to
    // 20 by the time the arm is overhead, which carries the top of the shoulder up with the arm.
    // The lift replaces any earlier turn of the two joints. Without a collarbone joint (shoulder
    // null) the upper arm does it all. Returns the lift it used, kept within Lowest..Highest.
    public const float LowestArm = -90, HighestArm = 100;
    public float RaiseArm(bool left, float degrees, string arm, string? shoulder)
    {
        degrees = Math.Clamp(degrees, LowestArm, HighestArm);
        // Wide shoulders need the collarbone to rise further, or the arm folds against a flat shelf.
        bool man = Design is { } design && MaleBody.Wanted(design.Body);
        float shared = shoulder == null ? 0 : man ? Math.Clamp((degrees - 15) * .6f, 0, 46) : Math.Clamp((degrees - 30) / 3, 0, 20);
        int sign = left ? 1 : -1;
        foreach (string? joint in new[] { shoulder, arm })
            if (joint != null) foreach (char axis in "xyz") Values.Remove($"r/{joint}/{axis}");
        if (shoulder != null) Values[$"r/{shoulder}/z"] = sign * shared;
        Values[$"r/{arm}/z"] = sign * (degrees - shared);
        return degrees;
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
        foreach (var d in AllPoses())
            foreach (string k in d.Keys.Where(k => Mentions(k, id)).ToArray()) d.Remove(k);
        foreach (var clip in OtherClips ?? []) clip.Known.Remove(id);
        Colors.Remove(id);
    }
}
public record Joint(string Name, string Parent, V Offset)
{
    // Generated support joints share their driver's pivot. The driver is rebuilt
    // from the recipe, leaving animation keys on the ordinary humanoid joints.
    internal string? HalfTurnOf { get; init; }
    internal Quaternion Turn(Scene s) => HalfTurnOf == null ? s.Rotation(Name) :
        Quaternion.Slerp(Quaternion.Identity, s.Rotation(HalfTurnOf), .5f) * s.Rotation(Name);
    internal V Place(Scene s) => Offset + s.Move(Name) + (HalfTurnOf == null ? V.Zero : s.Move(HalfTurnOf));
    internal M Local(Scene s) => M.CreateScale(s.Scale(Name)) * M.CreateFromQuaternion(Turn(s)) * M.CreateTranslation(Place(s));
}
// How one point follows its joints: up to four of them. Blend is B's share, WeightC and WeightD
// are C's and D's, and A gets whatever is left, so the shares always add up to 1. A point with
// only A and B is stored exactly as projects stored it before four-joint skinning.
public record Influence(int A, int B, float Blend,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int C = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] float WeightC = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int D = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] float WeightD = 0)
{
    public const int Most = 4;
    // Rounding can leave a few billionths; those must not count as a joint still in use.
    [JsonIgnore] public float WeightA => 1 - Blend - WeightC - WeightD is var rest && rest > 1e-6f ? rest : 0;
    [JsonIgnore] public bool TwoJoints => WeightC == 0 && WeightD == 0;
    // Every joint with its share, A first. A joint can appear twice; unused slots have a share of 0.
    public (int Joint, float Weight)[] Shares() => [(A, WeightA), (B, Blend), (C, WeightC), (D, WeightD)];
    public bool Valid(int joints) =>
        A >= 0 && B >= 0 && C >= 0 && D >= 0 && A < joints && B < joints && C < joints && D < joints &&
        Blend is >= 0 and <= 1 && WeightC is >= 0 and <= 1 && WeightD is >= 0 and <= 1 && Blend + WeightC + WeightD <= 1.0001f;
    // Keeps the four strongest joints from any mix and rescales their shares to add up to 1.
    public static Influence From(IEnumerable<KeyValuePair<int, float>> mix)
    {
        var top = mix.OrderByDescending(t => t.Value).Take(Most).ToArray();
        float sum = top.Sum(t => t.Value);
        if (top.Length == 0 || !(sum > 0)) throw new InvalidDataException("A skin point needs at least one joint.");
        float Share(int i) => i < top.Length ? top[i].Value / sum : 0;
        // The second slot always names a joint, as it did when there were only two.
        var b = top[Math.Min(1, top.Length - 1)];
        return new(top[0].Key, b.Key, top.Length == 1 ? 0 : Share(1),
            Share(2) > 0 ? top[2].Key : 0, Share(2), Share(3) > 0 ? top[3].Key : 0, Share(3));
    }
    // The joints and their shares as one mix, with a joint that fills two slots counted once.
    // Code that edits weights can change this and hand it back to From.
    public Dictionary<int, float> ToMix()
    {
        var mix = new Dictionary<int, float>();
        foreach (var (joint, weight) in Shares())
            if (weight > 0) mix[joint] = mix.GetValueOrDefault(joint) + weight;
        return mix;
    }
    // The most a slot's share can be raised to (slot 1 is B, 2 is C, 3 is D): what the other two leave.
    public float Room(int slot) => Math.Clamp(1 - (slot == 1 ? 0 : Blend) - (slot == 2 ? 0 : WeightC) - (slot == 3 ? 0 : WeightD), 0, 1);
    // Sets one slot's share, up to the room the other two leave. They are never changed, so
    // lowering one joint is the only way to make room for another; A keeps the rest.
    public Influence WithShare(int slot, float share)
    {
        if (slot is < 1 or > 3) throw new ArgumentOutOfRangeException(nameof(slot));
        share = float.IsNaN(share) ? 0 : Math.Clamp(share, 0, Room(slot));
        return slot == 1 ? this with { Blend = share } : slot == 2 ? this with { WeightC = share } : this with { WeightD = share };
    }
}
public sealed class Skin
{
    public string[] Names { get; set; } = [];
    public M[] Inverse { get; set; } = [];
    public List<Influence> Weights { get; set; } = [];
    public bool Uses(string name)
    {
        int i = Array.IndexOf(Names, name);
        return i >= 0 && Weights.Any(w => w.Shares().Any(s => s.Joint == i && s.Weight > 0));
    }
    public void Forget(string name)
    {
        int i = Array.IndexOf(Names, name);
        if (i < 0) return;
        if (Uses(name)) throw new InvalidOperationException("A vertex still uses this joint.");
        Names = Names.Where((_, n) => n != i).ToArray();
        Inverse = Inverse.Where((_, n) => n != i).ToArray();
        int Map(int k) => k == i ? 0 : k < i ? k : k - 1;
        Weights = Weights.Select(w => w with { A = Map(w.A), B = Map(w.B), C = Map(w.C), D = Map(w.D) }).ToList();
    }

    // Half a millimetre: on a body-sized mesh, points closer than this count as one spot.
    const float Hair = .0005f;
    // Evens out the weights across the mesh: each point moves part of the way toward the average
    // of the points it shares an edge with, several times over. Where every neighbour follows the
    // same joint nothing changes, so the straight parts of limbs stay rigid at first; every pass
    // reaches one ring of points further, so many passes do soften limbs. Where regions meet
    // (armpit, top of the shoulder, groin, base of the neck) abrupt steps become gradual, and a
    // point can end up shared between up to four joints. Abrupt steps are what make a surface
    // crease when a joint turns. Points where only is false keep their weights exactly.
    public void Relax(Prop p, int passes, float amount = .5f, Func<int, bool>? only = null)
    {
        if (Weights.Count != p.Points.Count) throw new InvalidDataException("Skin does not match the mesh.");
        amount = float.IsNaN(amount) ? 0 : Math.Clamp(amount, 0, 1);
        var links = p.Neighbors();
        var free = Enumerable.Range(0, Weights.Count).Select(i => only == null || only(i)).ToArray();
        var mixes = Weights.Select(w => w.ToMix()).ToArray();
        var changed = new bool[mixes.Length];
        for (int pass = 0; pass < passes; pass++)
        {
            var next = new Dictionary<int, float>[mixes.Length];
            for (int i = 0; i < mixes.Length; i++)
            {
                if (!free[i] || links[i].Count == 0 || links[i].All(n => Same(mixes[n], mixes[i]))) { next[i] = mixes[i]; continue; }
                var mix = new Dictionary<int, float>();
                foreach (var (joint, share) in mixes[i]) mix[joint] = share * (1 - amount);
                float each = amount / links[i].Count;
                foreach (int n in links[i])
                    foreach (var (joint, share) in mixes[n]) mix[joint] = mix.GetValueOrDefault(joint) + share * each;
                // Keep the four strongest, as the finished weight will.
                next[i] = Influence.From(mix).ToMix();
                changed[i] = true;
            }
            mixes = next;
        }
        // Points that sit practically on top of each other must move as one, or the sliver between
        // them stretches many times over. "Practically" is judged against this mesh's own edges, so
        // a small or finely divided mesh is not mistaken for one spot, and a cluster only takes
        // points within that distance of its first point, so clusters cannot chain across the mesh.
        var lengths = new List<float>();
        for (int i = 0; i < mixes.Length; i++)
            foreach (int n in links[i]) if (n > i) lengths.Add(V.Distance(p.Points[i], p.Points[n]));
        lengths.Sort();
        float hair = lengths.Count == 0 ? 0 : Math.Min(Hair, lengths[lengths.Count / 2] * .05f);
        var cluster = Enumerable.Repeat(-1, mixes.Length).ToArray();
        for (int i = 0; i < mixes.Length; i++)
        {
            if (cluster[i] >= 0 || !free[i]) continue;
            // Join a neighbour's cluster if this point is that close to the cluster's first point.
            foreach (int n in links[i])
                if (cluster[n] >= 0 && V.DistanceSquared(p.Points[cluster[n]], p.Points[i]) < hair * hair) { cluster[i] = cluster[n]; break; }
            if (cluster[i] >= 0) continue;
            foreach (int n in links[i])
                if (cluster[n] < 0 && free[n] && n != i && (changed[i] || changed[n]) && V.DistanceSquared(p.Points[i], p.Points[n]) < hair * hair)
                    cluster[n] = cluster[i] = i;
        }
        foreach (var members in Enumerable.Range(0, mixes.Length).Where(i => cluster[i] >= 0).GroupBy(i => cluster[i]))
        {
            var shared = new Dictionary<int, float>();
            foreach (int i in members)
                foreach (var (joint, share) in mixes[i]) shared[joint] = shared.GetValueOrDefault(joint) + share / members.Count();
            shared = Influence.From(shared).ToMix();
            foreach (int i in members) { mixes[i] = shared; changed[i] = true; }
        }
        // Only points the smoothing touched are rewritten. For those, a share under one percent
        // moves nothing you can see; dropping it keeps weights tidy.
        for (int i = 0; i < mixes.Length; i++)
        {
            if (!changed[i]) continue;
            var kept = mixes[i].Where(x => x.Value >= .01f).ToList();
            Weights[i] = Influence.From(kept.Count > 0 ? kept : mixes[i]);
        }
        static bool Same(Dictionary<int, float> a, Dictionary<int, float> b) =>
            a.Count == b.Count && a.All(x => b.TryGetValue(x.Key, out float share) && share == x.Value);
    }

    // Capture the current skeleton as the bind pose. Each vertex starts with two influences.
    public static Skin Bind(Prop p, Rig rig)
    {
        // Points take their nearest joints. The skirt's own joints lie between the hips and knees and
        // would win over the legs, so an object worn there would stop following them.
        var skin = new Skin { Names = rig.Bones.Select(j => j.Name).Where(n => !SkirtRing.Owns(n)).ToArray() };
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
        if (Points == null || Faces == null)
            throw new InvalidDataException("Missing mesh points or faces.");
        if (Hair != null && (Portrait == null || !Hair.Valid()))
            throw new InvalidDataException("Invalid hair settings.");
        if (Paint == null || (Portrait == null) != (FaceAnchors == null) ||
            FaceAnchors is { } anchors && (anchors.Count != Points.Count || anchors.Any(v => !(v.Length() < 10))))
            throw new InvalidDataException("Invalid face mapping.");
        if (Partners != null && (Partners.Length != Points.Count || Partners.Any(i => i < -1 || i >= Points.Count)))
            throw new InvalidDataException("Invalid symmetry pairs.");
        if (Skin is { } skin && (skin.Weights == null || skin.Names == null || skin.Inverse == null ||
            skin.Weights.Count != Points.Count || skin.Names.Length != skin.Inverse.Length ||
            skin.Weights.Any(w => w == null || !w.Valid(skin.Names.Length))))
            throw new InvalidDataException("Invalid joint weights.");
        if (Points.Count == 0 || Faces.Count == 0 || Faces.Any(f => f == null || f.Length < 3 || f.Any(i => i < 0 || i >= Points.Count)) ||
           Points.Any(p => !(p.Length() < 1e5f))) throw new InvalidDataException("Invalid mesh points or faces.");
        if (!string.IsNullOrEmpty(PaintPng))
        {
            if (PaintPng.Length > 24 * 1024 * 1024) throw new InvalidDataException("Painted texture exceeds size limit.");
            byte[] raw;
            try { raw = Convert.FromBase64String(PaintPng); }
            catch (FormatException) { throw new InvalidDataException("Invalid painted texture encoding."); }
            if (raw.Length < 33) throw new InvalidDataException("Invalid painted PNG texture.");
            int pw = (raw[16] << 24) | (raw[17] << 16) | (raw[18] << 8) | raw[19];
            int ph = (raw[20] << 24) | (raw[21] << 16) | (raw[22] << 8) | raw[23];
            if (pw < 1 || ph < 1 || pw > 4096 || ph > 4096) throw new InvalidDataException("Painted texture dimensions out of range.");
        }
        SanitizeAfterTopologyChange();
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
        var maskList = Mask != null && Mask.Length == Points.Count ? new List<float>(Mask) : null;
        var skLists = ShapeKeys != null && ShapeKeys.Count > 0
            ? ShapeKeys.Where(kv => kv.Value != null && kv.Value.Length == Points.Count)
                .ToDictionary(kv => kv.Key, kv => new List<V>(kv.Value), StringComparer.Ordinal)
            : null;
        bool carryUvs = FaceUvs != null && FaceUvs.Count == Faces.Count && FaceUvs[i].Length == old.Length;
        Vector2[]? oldUv = carryUvs ? FaceUvs![i] : null;
        Vector2[]? capUv = null;
        if (oldUv != null)
        {
            Vector2 uvCent = default;
            foreach (var u in oldUv) uvCent += u;
            uvCent /= oldUv.Length;
            capUv = new Vector2[oldUv.Length];
            for (int k = 0; k < oldUv.Length; k++)
                capUv[k] = inset != 0f ? Vector2.Lerp(oldUv[k], uvCent, inset) : oldUv[k];
        }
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
            maskList?.Add(maskList[j]);
            if (skLists != null)
                foreach (var list in skLists.Values) list.Add(list[j]);
            if (Skin != null) Skin.Weights.Add(Skin.Weights[j]);
            return Points.Count - 1;
        }).ToArray();
        Faces[i] = cap;
        if (capUv != null) FaceUvs![i] = capUv;
        for (int j = 0; j < old.Length; j++)
        {
            int k = (j + 1) % old.Length;
            Faces.Add([old[j], old[k], cap[k], cap[j]]);
            if (oldUv != null && capUv != null)
                FaceUvs!.Add([oldUv[j], oldUv[k], capUv[k], capUv[j]]);
        }
        if (maskList != null) Mask = maskList.ToArray();
        if (skLists != null)
            ShapeKeys = skLists.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray(), StringComparer.Ordinal);
        SanitizeAfterTopologyChange();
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
