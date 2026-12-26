using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace Studio;

// One built-in shape inside an expression. Left and Right are the character's own.
public sealed record ShapePart(string Shape, float Weight, string Side = ShapePart.Both)
{
    public const string Both = "both", Left = "left", Right = "right";
    public static readonly string[] Sides = [Both, Left, Right];
}

// Where one surface of the face was moved by hand: point numbers and three numbers for each.
// Count and Mesh say which mesh those numbers belong to, so they are never used on another one.
public sealed class SculptedPart
{
    public int Count { get; set; }
    public int Mesh { get; set; }
    public int[] Points { get; set; } = [];
    public float[] Moves { get; set; } = [];
    public SculptedPart Copy() => new() { Count = Count, Mesh = Mesh, Points = [.. Points], Moves = [.. Moves] };
    public bool Same(SculptedPart o) => Count == o.Count && Mesh == o.Mesh &&
        Points.AsSpan().SequenceEqual(o.Points) && Moves.AsSpan().SequenceEqual(o.Moves);
    public bool Fits(Surface s) => Count == s.Vertices.Length && Mesh == Print(s);
    static readonly ConditionalWeakTable<int[], object> prints = [];
    // Tells one mesh from another by how its triangles are joined, whatever shape it is in.
    public static int Print(Surface s) => (int)prints.GetValue(s.Indices, ids =>
    {
        uint h = 2166136261;
        foreach (int i in ids) h = (h ^ (uint)i) * 16777619;
        return (int)h;
    });
}

public sealed class OwnExpression
{
    public string Name { get; set; } = "";
    public List<ShapePart> Mix { get; set; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, SculptedPart>? Sculpt { get; set; }
    // Which of a VTuber program's own expressions this one replaces, such as Joy.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? VrmSlot { get; set; }

    public OwnExpression Copy(string? name = null) => new()
    {
        Name = name ?? Name, Mix = [.. Mix], VrmSlot = name == null ? VrmSlot : null,
        Sculpt = Sculpt?.ToDictionary(s => s.Key, s => s.Value.Copy())
    };
    public bool SameShape(OwnExpression o) => Name == o.Name && Mix.SequenceEqual(o.Mix) && (Sculpt?.Count ?? 0) == (o.Sculpt?.Count ?? 0) &&
        (Sculpt == null || Sculpt.All(s => o.Sculpt!.TryGetValue(s.Key, out var t) && s.Value.Same(t)));
    public float Weight(string shape, string side) => Mix.Find(m => m.Shape == shape && m.Side == side)?.Weight ?? 0;
    // Zero takes the shape out again.
    public void SetWeight(string shape, string side, float weight)
    {
        weight = float.IsFinite(weight) ? Math.Clamp(weight, -1, 1) : 0;
        int at = Mix.FindIndex(m => m.Shape == shape && m.Side == side);
        if (weight == 0) { if (at >= 0) Mix.RemoveAt(at); return; }
        if (at >= 0) Mix[at] = new(shape, weight, side); else Mix.Add(new(shape, weight, side));
    }
    // Adds another expression at some strength, both what it mixes and what was sculpted.
    public void Add(OwnExpression other, float strength)
    {
        foreach (var m in other.Mix) SetWeight(m.Shape, m.Side, Weight(m.Shape, m.Side) + m.Weight * strength);
        foreach (var (name, part) in other.Sculpt ?? [])
        {
            var sum = new SortedDictionary<int, V>();
            void Put(SculptedPart p, float by)
            {
                for (int i = 0; i < p.Points.Length; i++)
                    sum[p.Points[i]] = sum.GetValueOrDefault(p.Points[i]) + by * new V(p.Moves[3 * i], p.Moves[3 * i + 1], p.Moves[3 * i + 2]);
            }
            if ((Sculpt ??= []).TryGetValue(name, out var mine))
            {
                if (mine.Count != part.Count || mine.Mesh != part.Mesh) continue;
                Put(mine, 1);
            }
            Put(part, strength);
            Sculpt[name] = new() { Count = part.Count, Mesh = part.Mesh, Points = [.. sum.Keys], Moves = [.. sum.Values.SelectMany(v => new[] { v.X, v.Y, v.Z })] };
        }
    }
}

public sealed partial class Scene
{
    // The person's own expressions, and hand corrections to built-in shapes (named after the shape).
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<OwnExpression>? OwnExpressions { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<OwnExpression>? ShapeFixes { get; set; }

    public const int MostExpressions = 64;
    partial void UsesOwnExpressions(ref bool used)
    {
        if (OwnExpressions is { Count: 0 }) OwnExpressions = null;
        if (ShapeFixes is { Count: 0 }) ShapeFixes = null;
        used |= OwnExpressions != null || ShapeFixes != null;
    }
    partial void CheckOwnExpressions() => CheckExpressions(OwnExpressions, ShapeFixes);
    internal static void CheckExpressions(List<OwnExpression>? own, List<OwnExpression>? fixes)
    {
        static InvalidDataException Bad(string why) => new("This file's expressions cannot be read: " + why + ".");
        void Check(List<OwnExpression>? list, bool fix)
        {
            if (list == null) return;
            if (list.Count > (fix ? 200 : MostExpressions)) throw Bad("there are too many");
            var seen = new HashSet<string>();
            var slots = new HashSet<string>();
            foreach (var e in list)
            {
                if (e == null || e.Name == null || e.Mix == null) throw Bad("part of one is missing");
                if (fix ? e.Name.Length is 0 or > 100 || e.Mix.Count > 0 || e.VrmSlot != null : WrongName(e.Name) != null) throw Bad("one has a name that cannot be used");
                if (!seen.Add(fix ? e.Name : Session.Simple(e.Name))) throw Bad("two share a name");
                if (e.VrmSlot != null && (!VrmSlots.ContainsKey(e.VrmSlot) || !slots.Add(e.VrmSlot))) throw Bad("a VTuber slot is wrong or used twice");
                if (e.Mix.Count > 400 || e.Mix.Any(m => m == null || string.IsNullOrEmpty(m.Shape) || m.Shape.Length > 100 || !(MathF.Abs(m.Weight) <= 1) || !ShapePart.Sides.Contains(m.Side)) ||
                    e.Mix.DistinctBy(m => (m.Shape, m.Side)).Count() != e.Mix.Count) throw Bad($"the mix of {e.Name} is wrong");
                if (e.Sculpt == null) continue;
                if (e.Sculpt.Count > 60) throw Bad($"{e.Name} has too many sculpted parts");
                foreach (var part in e.Sculpt.Values)
                {
                    if (part == null || part.Points == null || part.Moves == null || part.Count is < 1 or > 400_000 || part.Moves.Length != 3 * part.Points.Length || part.Points.Length > part.Count)
                        throw Bad($"the sculpting of {e.Name} is incomplete");
                    for (int i = 0; i < part.Points.Length; i++)
                        if (part.Points[i] < 0 || part.Points[i] >= part.Count || i > 0 && part.Points[i] <= part.Points[i - 1]) throw Bad($"the sculpting of {e.Name} points outside its mesh");
                    if (part.Moves.Any(m => !(MathF.Abs(m) <= 1))) throw Bad($"the sculpting of {e.Name} has an impossible move");
                }
            }
        }
        Check(own, false); Check(fixes, true);
    }

    static readonly HashSet<string> taken = [.. FaceTracking.Names.Concat(["Neutral", "Angry", "Fun", "Joy", "Sorrow", "Surprised", "Blink", "Blink_L", "Blink_R", "MouthOpen",
        "A", "I", "U", "E", "O", "LookUp", "LookDown", "LookLeft", "LookRight", "both", "left", "right", "speech", "none", "current"]).Select(Session.Simple)];
    // Says what is wrong with a name, or nothing. Names end up in game engines and VTuber programs, so they stay plain.
    internal static string? WrongName(string name)
    {
        if (name.Length == 0 || !char.IsLetter(name[0])) return "Start the name with a letter.";
        if (name.Length > 40) return "Use a name of up to 40 letters.";
        if (!name.All(c => char.IsLetterOrDigit(c) || c is '_' or '-')) return "Use only letters, numbers, _ and - in the name.";
        string upper = name.ToUpperInvariant();
        if (taken.Contains(Session.Simple(name)) || new[] { "ALL_", "EYE_", "BRW_", "MTH_", "HA_" }.Any(upper.StartsWith)) return $"\"{name}\" is a name the built-in face shapes use. Choose another.";
        return null;
    }
    public OwnExpression? FindExpression(string name) => OwnExpressions?.Find(e => Session.Same(e.Name, name));
    public OwnExpression NeedExpression(string name) => FindExpression(name) ?? throw new InvalidOperationException(
        $"There is no expression of your own called \"{name}\"." + (OwnExpressions is { Count: > 0 } all ? $" Yours: {string.Join(", ", all.Select(e => e.Name))}." : " Make one with: expression new Smirk"));
    // Returns the name to use, or explains what is wrong with it. Call this before changing anything.
    public string CheckExpressionName(string name, OwnExpression? renaming = null)
    {
        name = string.Join('_', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (WrongName(name) is { } why) throw new InvalidOperationException(why);
        if (FindExpression(name) is { } other && other != renaming) throw new InvalidOperationException($"There is already an expression called \"{other.Name}\". Choose another name.");
        if (renaming == null && OwnExpressions?.Count >= MostExpressions) throw new InvalidOperationException($"A character can have up to {MostExpressions} expressions of its own.");
        return name;
    }
    public string FreeExpressionName(string wanted)
    {
        if (wanted.Length > 36) wanted = wanted[..36];
        string name = wanted;
        for (int n = 2; FindExpression(name) != null; n++) name = wanted + "_" + n;
        return name;
    }
    public OwnExpression AddExpression(OwnExpression e)
    {
        e.Name = CheckExpressionName(e.Name);
        (OwnExpressions ??= []).Add(e);
        return e;
    }
    // The face as it is set now, as the start of a new expression.
    public OwnExpression ExpressionFromFace(string name, Rig rig)
    {
        var e = new OwnExpression { Name = name };
        foreach (string shape in rig.Expressions)
        {
            float w = Get("f/" + shape);
            if (w == 0) continue;
            if (FindExpression(shape) is { } own) e.Add(own, w); else e.SetWeight(shape, ShapePart.Both, e.Weight(shape, ShapePart.Both) + w);
        }
        return e;
    }
    // Keys in every clip follow the new name.
    public void RenameExpression(OwnExpression e, string name)
    {
        name = CheckExpressionName(name, e);
        if (name == e.Name) return;
        foreach (var pose in AllPoses()) if (pose.Remove("f/" + e.Name, out float v)) pose["f/" + name] = v;
        e.Name = name;
    }
    public void DeleteExpression(OwnExpression e)
    {
        foreach (var pose in AllPoses()) pose.Remove("f/" + e.Name);
        OwnExpressions!.Remove(e);
        if (OwnExpressions.Count == 0) OwnExpressions = null;
    }
    // One expression per slot, so choosing a slot takes it from whichever had it.
    public void AssignVrm(OwnExpression e, string? slot)
    {
        if (slot != null) foreach (var other in OwnExpressions ?? []) if (other.VrmSlot == slot) other.VrmSlot = null;
        e.VrmSlot = slot;
    }

    // The clips a VRM 0.x file names its expressions by, and what people call them.
    public static readonly Dictionary<string, string> VrmSlots = new()
    {
        ["Joy"] = "Happy", ["Angry"] = "Angry", ["Sorrow"] = "Sad", ["Fun"] = "Relaxed", ["Surprised"] = "Surprised", ["Neutral"] = "Neutral",
        ["Blink"] = "Blink", ["Blink_L"] = "Blink left", ["Blink_R"] = "Blink right", ["A"] = "Mouth aa", ["I"] = "Mouth ih", ["U"] = "Mouth ou", ["E"] = "Mouth ee", ["O"] = "Mouth oh"
    };
    public static string? FindVrmSlot(string word)
    {
        string w = Session.Simple(word);
        if (w.Length == 2 && w is "aa" or "ih" or "ou" or "ee" or "oh") w = "mouth" + w;
        return VrmSlots.FirstOrDefault(s => Session.Simple(s.Key) == w || Session.Simple(s.Value) == w).Key;
    }
}

public sealed partial class Rig
{
    // The built-in shapes as they were made. Nothing of the person's is ever written into them:
    // the parts get new lists that point at these, at corrected copies and at the added shapes.
    sealed class BuiltIn
    {
        public string[] Names = [];
        public Dictionary<Surface, V[][]> Shapes = [];
        public Dictionary<string, (OwnExpression Of, Dictionary<Surface, V[]> Moves, List<string> Notes)> Fixed = [], Own = [];
    }
    BuiltIn? builtIn;
    FaceMesh? faceMesh;
    // What could not be used on this character, in plain words. Empty when all is well.
    public List<string> ExpressionNotes { get; private set; } = [];
    public string[] BuiltInShapes => builtIn?.Names ?? Expressions;
    internal V[][] BuiltInMoves(Surface s) => builtIn?.Shapes.GetValueOrDefault(s) ?? s.Morphs;
    internal IEnumerable<Surface> FaceParts => builtIn?.Shapes.Keys ?? Parts.Where(p => p.Morphs.Length > 0 && p.Morphs.Length == Expressions.Length);
    internal FaceMesh Face3D => faceMesh ??= new FaceMesh(this);
    HashSet<string>? movingShapes;
    // Some heads carry the names of the built-in shapes but nothing behind them.
    public bool HasShape(string name) => (movingShapes ??= [.. BuiltInShapes.Where((_, m) => FaceParts.Any(p => { var move = BuiltInMoves(p)[m]; return p.Indices.Any(i => move[i] != V.Zero); }))]).Contains(name);

    // Puts the rig back to the built-in shapes alone. Code that rewrites those shapes calls this first.
    internal void ForgetOwnExpressions()
    {
        faceMesh = null; movingShapes = null;
        if (builtIn == null) return;
        foreach (var (part, shapes) in builtIn.Shapes) part.Morphs = shapes;
        Expressions = builtIn.Names; builtIn = null;
    }

    partial void ApplyOwnExpressions(Scene s)
    {
        var own = s.OwnExpressions ?? []; var fixes = s.ShapeFixes ?? [];
        if (own.Count == 0 && fixes.Count == 0)
        {
            if (builtIn != null) { var keep = faceMesh; ForgetOwnExpressions(); faceMesh = keep; }
            if (ExpressionNotes.Count > 0) ExpressionNotes = [];
            return;
        }
        bool fresh = builtIn == null;
        builtIn ??= new() { Names = Expressions, Shapes = FaceParts.ToDictionary(p => p, p => p.Morphs) };
        var b = builtIn;
        if (!fresh && own.Count == b.Own.Count && fixes.Count == b.Fixed.Count && own.Select(e => e.Name).SequenceEqual(b.Own.Keys) &&
            own.All(e => b.Own[e.Name].Of.SameShape(e)) && fixes.All(e => b.Fixed.TryGetValue(e.Name, out var was) && was.Of.SameShape(e))) return;

        void Sculpted(OwnExpression e, Dictionary<Surface, V[]> into, List<string> notes)
        {
            foreach (var (name, part) in e.Sculpt ?? [])
            {
                var surface = b.Shapes.Keys.FirstOrDefault(p => p.Name == name);
                if (surface == null || !part.Fits(surface))
                {
                    notes.Add(surface == null ? $"The sculpting on {e.Name} was made on a surface called {name}, which this face does not have. It is kept in the project but not shown."
                        : $"The sculpting on {e.Name} was made on a different face mesh ({part.Count} points in {name}, this one has {surface.Vertices.Length}). It is kept in the project but not shown.");
                    continue;
                }
                var to = into[surface];
                for (int i = 0; i < part.Points.Length; i++) to[part.Points[i]] += new V(part.Moves[3 * i], part.Moves[3 * i + 1], part.Moves[3 * i + 2]);
            }
        }
        // Corrections come first, because expressions mix the corrected shapes.
        bool refixed = b.Fixed.Count != fixes.Count;
        var nowFixed = new Dictionary<string, (OwnExpression, Dictionary<Surface, V[]>, List<string>)>();
        foreach (var e in fixes)
        {
            if (b.Fixed.TryGetValue(e.Name, out var was) && was.Of.SameShape(e)) { nowFixed[e.Name] = was; continue; }
            refixed = true;
            int m = Array.IndexOf(b.Names, e.Name);
            var moves = new Dictionary<Surface, V[]>(); var notes = new List<string>();
            if (m < 0) notes.Add($"This character has no built-in shape called {e.Name}, so its correction is not used.");
            else { foreach (var (part, shapes) in b.Shapes) moves[part] = [.. shapes[m]]; Sculpted(e, moves, notes); }
            nowFixed[e.Name] = (e.Copy(), moves, notes);
        }
        b.Fixed = nowFixed;
        V[] Shape(Surface part, int m) => b.Fixed.TryGetValue(b.Names[m], out var f) && f.Moves.TryGetValue(part, out var moves) ? moves : b.Shapes[part][m];

        var nowOwn = new Dictionary<string, (OwnExpression, Dictionary<Surface, V[]>, List<string>)>();
        foreach (var e in own)
        {
            if (!refixed && b.Own.TryGetValue(e.Name, out var was) && was.Of.SameShape(e)) { nowOwn[e.Name] = was; continue; }
            var notes = new List<string>();
            foreach (var m in e.Mix.Where(m => !b.Names.Contains(m.Shape))) notes.Add($"{e.Name} uses the shape {m.Shape}, which this character does not have.");
            if (b.Names.Length > 0 && b.Names.Any(n => Session.Same(n, e.Name))) notes.Add($"{e.Name} has the same name as a built-in shape of this character. Rename it to use it.");
            var moves = b.Shapes.Keys.ToDictionary(p => p, p => new V[p.Vertices.Length]);
            MixInto(moves, e.Mix, b.Names, Shape);
            Sculpted(e, moves, notes);
            nowOwn[e.Name] = (e.Copy(), moves, notes);
        }
        b.Own = nowOwn;
        if (b.Names.Length == 0) ExpressionNotes = ["This character's face has no shapes that can move, so its expressions are not shown."];
        else
        {
            var shown = b.Own.Where(e => !b.Names.Any(n => Session.Same(n, e.Key))).ToArray();
            foreach (var part in b.Shapes.Keys)
                part.Morphs = [.. Enumerable.Range(0, b.Names.Length).Select(m => Shape(part, m)), .. shown.Select(e => e.Value.Moves[part])];
            Expressions = [.. b.Names, .. shown.Select(e => e.Key)];
            ExpressionNotes = [.. b.Fixed.Values.Concat(b.Own.Values).SelectMany(e => e.Notes).Distinct()];
        }
    }

    // One side of a shape fades out across the middle of the face, so left and right together make it whole again.
    internal float SideShare(V at, string side)
    {
        if (side == ShapePart.Both) return 1;
        var mesh = Face3D;
        float t = Math.Clamp(.5f + (at.X - mesh.Middle) * (side == ShapePart.Left ? .5f : -.5f) / mesh.Blend, 0, 1);
        return t * t * (3 - 2 * t);
    }
    internal void MixInto(Dictionary<Surface, V[]> moves, List<ShapePart> mix, string[] names, Func<Surface, int, V[]> shape)
    {
        foreach (var (name, weight, side) in mix)
        {
            int m = Array.IndexOf(names, name);
            if (m < 0) continue;
            foreach (var (part, to) in moves)
            {
                var from = shape(part, m);
                for (int i = 0; i < to.Length; i++)
                    if (from[i] != V.Zero) to[i] += from[i] * (weight * SideShare(part.Original[i], side));
            }
        }
        // A half shape bends across the middle. Points that lie along a neighbour's straight edge must stay on it.
        if (mix.Any(m => m.Side != ShapePart.Both)) Face3D.Straighten(moves);
    }

    // While the expression panel is open the view shows its expression alone. The scene, its keys
    // and every export stay as they are, because this only touches the points about to be drawn.
    internal Func<Scene, (string Name, float Strength, bool HideHair)?>? ExpressionPreview;
    void ShowExpressionPreview(Scene s, M[] matrices)
    {
        if (ExpressionPreview?.Invoke(s) is not { } show) return;
        var face = Expressions.Select(e => e == show.Name ? show.Strength : 0).ToArray();
        foreach (var part in Parts)
        {
            if (part.Morphs.Length > 0) part.Pose(matrices, face);
            else if (show.HideHair && part.World.Length > 0 && (part.MaterialGroup == "Hair" || part.Name.StartsWith("hair", StringComparison.Ordinal)))
                Array.Fill(part.World, World.TryGetValue("head", out var head) ? head.Translation : part.World[0]);
        }
    }
}

public static partial class Export
{
    // The untouched built-in models are exported from their own file, which knows nothing of added shapes.
    static void AddOwnTargets(JsonNode g, Rig rig, Func<V[], int> store)
    {
        int count = rig.BuiltInShapes.Length;
        if (rig.Expressions.Length == 0 || rig.FaceParts.All(p => ReferenceEquals(p.Morphs, rig.BuiltInMoves(p)))) return;
        int at = 0;
        foreach (var mesh in g["meshes"]!.AsArray())
        {
            foreach (var primitive in mesh!["primitives"]!.AsArray())
            {
                if (at >= rig.Parts.Count) return;
                var part = rig.Parts[at++];
                if (primitive!["targets"] is not JsonArray targets || targets.Count != count) continue;
                var before = rig.BuiltInMoves(part);
                for (int m = 0; m < part.Morphs.Length; m++)
                {
                    if (m < count && ReferenceEquals(part.Morphs[m], before[m])) continue;
                    var target = new JsonObject { ["POSITION"] = store(part.Morphs[m]) };
                    if (m < count) targets[m] = target; else targets.Add(target);
                }
            }
            if (mesh["extras"]?["targetNames"] != null) mesh["extras"]!["targetNames"] = J(rig.Expressions);
        }
    }

    // Each of the person's expressions becomes a clip of its own. One given a slot also takes the place
    // of that preset, which keeps its usual name because programs look for it. VRM 0.x has no setting
    // for whether an expression may override blinking or speech; that arrived with VRM 1.0.
    static JsonArray AddOwnClips(JsonArray clips, Scene s, List<string> names, int mesh)
    {
        foreach (var e in s.OwnExpressions ?? [])
        {
            int index = names.IndexOf(e.Name);
            if (index < 0) continue;
            JsonArray Binds() => new(J(new { mesh, index, weight = 100 }));
            clips.Add(new JsonObject { ["name"] = e.Name, ["presetName"] = "unknown", ["isBinary"] = false, ["binds"] = Binds(), ["materialValues"] = new JsonArray() });
            if (e.VrmSlot != null && clips.FirstOrDefault(c => c!["name"]!.ToString() == e.VrmSlot) is { } preset) preset["binds"] = Binds();
        }
        return clips;
    }
}

// A set of expressions in a small file of its own, to use again on another character.
public sealed class ExpressionFile
{
    public string Kind { get; set; } = "aRigStudio expressions";
    public int Version { get; set; } = 1;
    public List<OwnExpression> Expressions { get; set; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<OwnExpression>? Corrections { get; set; }

    public static byte[] Write(Scene s)
    {
        if (s.OwnExpressions is not { Count: > 0 } && s.ShapeFixes is not { Count: > 0 }) throw new InvalidOperationException("There are no expressions of your own to save yet.");
        return JsonSerializer.SerializeToUtf8Bytes(new ExpressionFile { Expressions = s.OwnExpressions ?? [], Corrections = s.ShapeFixes }, Scene.Options);
    }
    public static ExpressionFile Read(byte[] data)
    {
        const string wrong = "This is not a file of aRigStudio expressions.";
        if (data.Length > 100_000_000) throw new InvalidDataException("This expression file is too large.");
        ExpressionFile file;
        try { file = JsonSerializer.Deserialize<ExpressionFile>(data, Scene.Options) ?? throw new InvalidDataException(wrong); }
        catch (JsonException) { throw new InvalidDataException(wrong); }
        if (file.Kind != "aRigStudio expressions" || file.Expressions == null) throw new InvalidDataException(wrong);
        if (file.Version != 1) throw new InvalidDataException("This expression file was made by a newer aRigStudio.");
        Scene.CheckExpressions(file.Expressions, file.Corrections);
        return file;
    }
    // Adds the set to a scene. Same names are replaced. Sculpting made on another face mesh is left behind.
    // Returns what happened, in plain words, one line each.
    public List<string> AddTo(Scene s, Rig rig)
    {
        if (rig.BuiltInShapes.Length == 0) throw new InvalidOperationException("This character's face has no shapes that can move, so it cannot use expressions.");
        int more = Expressions.Count(e => s.FindExpression(e.Name) == null);
        if ((s.OwnExpressions?.Count ?? 0) + more > Scene.MostExpressions) throw new InvalidOperationException($"A character can have up to {Scene.MostExpressions} expressions of its own.");
        var said = new List<string>();
        bool Transfer(OwnExpression e)
        {
            if (e.Sculpt == null) return true;
            int all = e.Sculpt.Count;
            foreach (var (name, part) in e.Sculpt.ToArray())
                if (rig.FaceParts.FirstOrDefault(p => p.Name == name) is not { } to || !part.Fits(to)) e.Sculpt.Remove(name);
            if (e.Sculpt.Count == all) return true;
            // Half a face of sculpting would tear at the seams, so it comes over whole or not at all.
            e.Sculpt = null;
            return false;
        }
        var blank = new HashSet<string>();
        foreach (var from in Expressions)
        {
            var e = from.Copy(from.Name); e.VrmSlot = from.VrmSlot;
            bool sculpted = Transfer(e);
            blank.UnionWith(e.Mix.Select(m => m.Shape).Where(m => !rig.HasShape(m)));
            if (e.VrmSlot is { } slot) s.AssignVrm(e, slot);
            if (s.FindExpression(e.Name) is { } old)
            {
                if (old.Name != e.Name) s.RenameExpression(old, e.Name);
                s.OwnExpressions![s.OwnExpressions.IndexOf(old)] = e;
                said.Add($"Replaced {e.Name}.");
            }
            else { (s.OwnExpressions ??= []).Add(e); said.Add($"Added {e.Name}."); }
            if (!sculpted) said.Add($"{e.Name} was sculpted on a different face mesh, so only its mix of shapes came over.");
        }
        foreach (var from in Corrections ?? [])
        {
            var e = from.Copy();
            if (!rig.BuiltInShapes.Contains(e.Name) || !Transfer(e) || e.Sculpt == null) { said.Add($"The correction to {e.Name} was made on a different face mesh and was left out."); continue; }
            (s.ShapeFixes ??= []).RemoveAll(f => f.Name == e.Name);
            s.ShapeFixes.Add(e); said.Add($"Corrected {e.Name}.");
        }
        if (blank.Count > 0) said.Add($"This face does nothing for: {string.Join(", ", blank)}.");
        return said;
    }
}
