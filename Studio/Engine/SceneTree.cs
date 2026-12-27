using System.Text.Json.Serialization;

namespace Studio;

public sealed partial class Prop
{
    // Left out of the file when unused, so projects without these features are saved as before.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Hidden { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Locked { get; set; }
    // The Id of the group this object is in. An object attached to another one goes by that one's group.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Group { get; set; }
}

// A named folder of objects. It has no place of its own; it only organises, hides and locks.
public sealed class ObjectGroup
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Group";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Hidden { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Locked { get; set; }
}

// Where an object goes when it changes parent. Working this out first means a refusal changes nothing.
internal sealed record Placement(Prop Object, string Parent, string? Group, V Move, V Turn, V Scale);

public sealed partial class Scene
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<ObjectGroup>? Groups { get; set; }

    static InvalidOperationException Refuse(string why) => new(why);
    Dictionary<string, Prop> ById()
    {
        var all = new Dictionary<string, Prop>(Props.Count);
        foreach (var p in Props) all.TryAdd(p.Id, p);
        return all;
    }
    public Prop? ParentOf(Prop p) => p.Parent == "" ? null : Props.Find(x => x.Id == p.Parent);
    public List<Prop> ChildrenOf(Prop p) => Props.FindAll(x => x.Parent == p.Id);
    Prop RootOf(Prop p)
    {
        for (int i = 0; i <= Props.Count; i++)
        {
            if (ParentOf(p) is not { } up) return p;
            p = up;
        }
        throw new InvalidDataException("Some objects are attached to each other in a circle.");
    }
    public ObjectGroup? GroupOf(Prop p) => RootOf(p).Group is { } id ? Groups?.Find(g => g.Id == id) : null;
    // An object and everything attached to it, directly or further down, parents first.
    public List<Prop> Branch(Prop top)
    {
        var found = new HashSet<string> { top.Id };
        return Ordered().Where(p => p == top || found.Contains(p.Parent) && found.Add(p.Id)).ToList();
    }

    // Parents before the objects attached to them. Without attached objects this is the plain list.
    public List<Prop> Ordered()
    {
        if (Props.All(p => p.Parent == "")) return Props;
        var all = ById();
        if (!Props.Any(p => all.ContainsKey(p.Parent))) return Props;
        var done = new HashSet<string>();
        var result = new List<Prop>(Props.Count);
        var chain = new Stack<Prop>();
        foreach (var p in Props)
        {
            for (var at = p; at != null && !done.Contains(at.Id); at = all.GetValueOrDefault(at.Parent))
            {
                if (chain.Count > Props.Count) throw new InvalidDataException("Some objects are attached to each other in a circle.");
                chain.Push(at);
            }
            while (chain.TryPop(out var next)) { done.Add(next.Id); result.Add(next); }
        }
        return result;
    }

    // Hidden by itself, by its group, or by anything it is attached to.
    internal HashSet<string> HiddenIds()
    {
        var hidden = new HashSet<string>();
        if (!Props.Any(p => p.Hidden) && Groups?.Any(g => g.Hidden) != true) return hidden;
        var folders = (Groups ?? []).Where(g => g.Hidden).Select(g => g.Id).ToHashSet();
        var all = ById();
        foreach (var p in Ordered())
            if (p.Hidden || (all.ContainsKey(p.Parent) ? hidden.Contains(p.Parent) : p.Group != null && folders.Contains(p.Group)))
                hidden.Add(p.Id);
        return hidden;
    }
    public bool IsHidden(Prop p) => HiddenIds().Contains(p.Id);
    // Everything that draws, measures or picks goes through this list.
    public List<Prop> Shown()
    {
        var hidden = HiddenIds();
        return hidden.Count == 0 ? Props : Props.FindAll(p => !hidden.Contains(p.Id));
    }
    public bool IsLocked(Prop p) => p.Locked || GroupOf(p)?.Locked == true;
    // What to undo to get at an object: itself, its group, or the object it is attached to.
    public string? WhyHidden(Prop p)
    {
        if (p.Hidden) return $"\"{p.Name}\" is hidden.";
        for (var up = ParentOf(p); up != null; up = ParentOf(up))
            if (up.Hidden) return $"\"{p.Name}\" is hidden because it is attached to \"{up.Name}\", which is hidden.";
        return GroupOf(p) is { Hidden: true } g ? $"\"{p.Name}\" is hidden because its group \"{g.Name}\" is hidden." : null;
    }
    public string? WhyLocked(Prop p) =>
        p.Locked ? $"\"{p.Name}\" is locked." :
        GroupOf(p) is { Locked: true } g ? $"\"{p.Name}\" is locked because its group \"{g.Name}\" is locked." : null;
    void NeedUnlocked(Prop p)
    {
        if (WhyLocked(p) is { } why) throw Refuse(why + " Unlock it first.");
    }

    // ---- Attaching ----

    static readonly string[] PlaceTracks = ["t/", "r/"];
    static IEnumerable<string> Tracks(string id) => PlaceTracks.SelectMany(g => "xyz".Select(a => g + id + "/" + a));
    static bool Holds(StoredClip c, string id) => c.Known.Contains(id) || c.Keys.Values.Append(c.Pose).Any(d => d.Keys.Any(k => Mentions(k, id)));
    // The values one track really takes: a key without the track counts as 0 once another key in
    // that clip has it, and otherwise the track rests at the clip's own value.
    IEnumerable<float> Taken(string id, string track)
    {
        yield return Get(track);
        if (Keys.Values.Any(d => d.ContainsKey(track)))
            foreach (var d in Keys.Values) yield return d.GetValueOrDefault(track);
        foreach (var c in OtherClips ?? [])
        {
            if (!Holds(c, id)) continue;
            yield return c.Pose.GetValueOrDefault(track);
            if (c.Keys.Values.Any(d => d.ContainsKey(track)))
                foreach (var d in c.Keys.Values) yield return d.GetValueOrDefault(track);
        }
    }
    // Whether the object itself moves or turns anywhere. Following a parent or joint does not count.
    public bool MovesByItself(Prop p) => Tracks(p.Id).Any(k => { var v = Taken(p.Id, k).ToArray(); return v.Max() - v.Min() > 1e-5f; });

    // Whether any clip keys the object or keeps it somewhere else, so fitting or binding it would lose that.
    public bool Animates(Prop p) =>
        (OtherClips ?? []).SelectMany(c => c.Keys.Values).Concat(Keys.Values).Any(d => d.Keys.Any(k => Mentions(k, p.Id))) ||
        (OtherClips ?? []).Any(c => Tracks(p.Id).Any(k => c.Pose.GetValueOrDefault(k) != 0));

    // Works out how to hang an object from another object, a joint or nothing ("") without moving
    // it on screen. The rig must be up to date. Throws in plain English when that is not possible.
    internal Placement Place(Rig rig, Prop p, string parent)
    {
        var target = Props.Find(x => x.Id == parent);
        if (parent != "" && target == null && !rig.Bones.Any(b => b.Name == parent)) throw Refuse("There is nothing with that name to attach to.");
        if (target == p) throw Refuse($"\"{p.Name}\" cannot be attached to itself.");
        for (var up = target; up != null; up = ParentOf(up))
            if (up == p) throw Refuse($"\"{target!.Name}\" is already attached to \"{p.Name}\", directly or through other objects, so \"{p.Name}\" cannot be attached to it.");
        if (p.Skin != null) throw Refuse($"\"{p.Name}\" is bound to the skeleton and follows its joints, so it cannot be attached to anything else. Detach it from the skeleton first.");
        if (target?.Skin != null) throw Refuse($"\"{target.Name}\" bends with its skeleton, so nothing can be attached to it. Attach to one of its joints instead, such as {rig.Bones[^1].Name}.");
        if (Pending) throw Refuse("Save or discard the current pose first.");
        // A turn blended between two keys follows another path under a different parent, so keys
        // could be converted but the motion between them would still change.
        if (MovesByItself(p)) throw Refuse($"\"{p.Name}\" has its own animation, which would change if it were attached to something else or detached. Remove its movement first, or attach it before animating it.");
        // Keep the group it was in, so detaching does not quietly show or unlock an object.
        var group = target == null ? GroupOf(p)?.Id : null;
        if (parent == p.Parent) return new(p, parent, group, Move(p.Id), Vector("r/" + p.Id + "/"), Scale(p.Id));

        string from = target?.Name ?? parent, old = ParentOf(p)?.Name ?? p.Parent;
        var world = rig.World[p.Id];
        var frame = rig.Parent(parent);
        if (!M.Invert(frame, out var inverse)) throw Refuse($"\"{from}\" is squashed flat, so nothing can be attached to it. Give it a scale above 0 first.");
        if (!Split(world * inverse, out var move, out var turn, out var scale) || !Matches(world, frame, move, turn, scale))
            throw Refuse(parent == ""
                ? $"\"{p.Name}\" is stretched at an angle by the uneven scale of \"{old}\", and could not keep that shape on its own. Give \"{old}\" the same scale in x, y and z first."
                : $"\"{p.Name}\" would change shape, because \"{(old == "" ? from : from + "\" or \"" + old)}\" has an uneven scale and the two are at an angle. Use the same scale in x, y and z first.");
        return new(p, parent, group, move, turn, scale);
    }
    static bool Matches(M world, M frame, V move, V turn, V scale)
    {
        var again = Compose(move, turn, scale) * frame;
        static V Row(M m, int i) => new(m[i, 0], m[i, 1], m[i, 2]);
        for (int i = 0; i < 3; i++)
            if (!(V.Distance(Row(world, i), Row(again, i)) <= 2e-4f * Row(world, i).Length())) return false;
        return V.Distance(world.Translation, again.Translation) <= 1e-5f * (1 + world.Translation.Length() + frame.Translation.Length());
    }
    static M Compose(V move, V turn, V scale)
    {
        var a = turn * (MathF.PI / 180);
        return M.CreateScale(scale) * M.CreateFromQuaternion(Quaternion.CreateFromYawPitchRoll(a.Y, a.X, a.Z)) * M.CreateTranslation(move);
    }
    // The opposite of Local: the position, turn in degrees and scale that give this matrix.
    static bool Split(M m, out V move, out V turn, out V scale)
    {
        V x = new(m.M11, m.M12, m.M13), y = new(m.M21, m.M22, m.M23), z = new(m.M31, m.M32, m.M33);
        move = m.Translation; turn = default; scale = new(x.Length(), y.Length(), z.Length());
        if (!(Math.Min(scale.X, Math.Min(scale.Y, scale.Z)) > 1e-9f)) return false;
        if (V.Dot(V.Cross(x, y), z) < 0) scale.X = -scale.X;
        x /= scale.X; y /= scale.Y; z /= scale.Z;
        double flat = Math.Sqrt((double)z.X * z.X + (double)z.Z * z.Z);
        const double degrees = 180 / Math.PI;
        turn = flat > 1e-5
            ? new((float)(Math.Atan2(-z.Y, flat) * degrees), (float)(Math.Atan2(z.X, z.Z) * degrees), (float)(Math.Atan2(x.Y, y.Y) * degrees))
            // Looking straight up or down, y and z turn around the same line, so y does all of it.
            : new((float)(Math.Atan2(-z.Y, flat) * degrees), (float)(Math.Atan2(-x.Z, x.X) * degrees), 0);
        for (int i = 0; i < 3; i++)
        {
            if (Math.Abs(move[i]) < 1e-7f) move[i] = 0;
            if (Math.Abs(turn[i]) < 1e-5f) turn[i] = 0;
            if (Math.Abs(scale[i] - 1) < 1e-6f) scale[i] = 1;
        }
        return true;
    }
    internal void Apply(Placement to)
    {
        var p = to.Object;
        if (p.Parent != to.Parent)
        {
            foreach (var d in AllPoses())
                for (int i = 0; i < 3; i++)
                {
                    d["t/" + p.Id + "/" + "xyz"[i]] = to.Move[i];
                    d["r/" + p.Id + "/" + "xyz"[i]] = to.Turn[i];
                }
            // Size is never animated, so it is stored once and not in the keys.
            for (int i = 0; i < 3; i++) Values["s/" + p.Id + "/" + "xyz"[i]] = to.Scale[i];
            p.Parent = to.Parent;
        }
        p.Group = to.Group;
        TidyGroups();
    }
    internal Placement PlanAttach(Rig rig, Prop p, string parent)
    {
        NeedUnlocked(p);
        // It would join the locked group, and then could not be taken out again.
        if (Props.Find(x => x.Id == parent) is { } target && GroupOf(target) is { Locked: true } g && GroupOf(p) != g)
            throw Refuse($"\"{target.Name}\" is in the locked group \"{g.Name}\". Unlock the group first.");
        return Place(rig, p, parent);
    }
    // Binding clears an object's own place, so anything attached to it would be left behind.
    public void NeedBindable(Prop p)
    {
        NeedUnlocked(p);
        if (ChildrenOf(p) is { Count: > 0 } held)
            throw Refuse($"\"{held[0].Name}\" is attached to \"{p.Name}\". Detach it first, because an object that bends with a skeleton cannot carry others.");
    }
    // For an object that has just been bound to the skeleton.
    internal void Unhang(Prop p)
    {
        p.Group = GroupOf(p)?.Id;
        p.Parent = "";
        TidyGroups();
    }

    // Objects attached to a deleted one move up to whatever it was attached to, and stay in place.
    internal List<Placement> PlanDelete(Rig rig, Prop p, string done = "deleted")
    {
        NeedUnlocked(p);
        var moves = new List<Placement>();
        foreach (var child in ChildrenOf(p))
        {
            if (child.Skin != null) { moves.Add(new(child, "", GroupOf(p)?.Id, default, default, V.One)); continue; }
            try { moves.Add(Place(rig, child, p.Parent)); }
            catch (InvalidOperationException e) { throw Refuse($"\"{p.Name}\" was not {done}, because \"{child.Name}\" is attached to it. {e.Message}"); }
        }
        return moves;
    }
    internal void Delete(Prop p, List<Placement> moves)
    {
        foreach (var move in moves) Apply(move);
        Props.Remove(p); Drop(p.Id);
        TidyGroups();
    }

    // Removes a shape and its amount from every clip, so a new shape with that name starts fresh.
    internal void RemoveShapeKey(Prop p, string name)
    {
        p.RemoveShapeKey(name);
        foreach (var d in AllPoses()) d.Remove(Prop.ShapeKeyParam(p.Id, name));
    }

    // ---- Copying ----

    internal string FreeName(string wanted)
    {
        string name = wanted;
        for (int n = 2; Props.Any(p => Session.Same(p.Name, name)); n++) name = wanted + " " + n;
        return name;
    }
    // Copies an object with everything attached to it, a little to the side, with its movement in
    // every clip. The copies start unlocked and showing.
    internal Prop Duplicate(Prop top)
    {
        if (GroupOf(top) is { Locked: true } g) throw Refuse($"The group \"{g.Name}\" is locked. Unlock it first.");
        var ids = new Dictionary<string, string>();
        Prop? first = null;
        foreach (var p in Branch(top))
        {
            var copy = JsonSerializer.Deserialize<Prop>(JsonSerializer.Serialize(p, Options), Options)!;
            copy.Id = Guid.NewGuid().ToString("N");
            copy.Name = FreeName(p.Name + " copy");
            copy.Locked = false; copy.Hidden = false;
            if (ids.TryGetValue(p.Parent, out var parent)) copy.Parent = parent;
            ids[p.Id] = copy.Id;
            foreach (var d in AllPoses())
                foreach (var (k, v) in d.Where(kv => Mentions(kv.Key, p.Id)).ToArray())
                    d[k.Replace("/" + p.Id + "/", "/" + copy.Id + "/")] = v;
            foreach (var c in OtherClips ?? [])
                if (c.Known.Contains(p.Id)) c.Known.Add(copy.Id);
            if (Colors.TryGetValue(p.Id, out var colour)) Colors[copy.Id] = colour;
            Props.Add(copy);
            first ??= copy;
        }
        if (first!.Skin != null) first.Points = first.Points.Select(v => v + V.UnitX * .22f).ToList();
        else Shift("t/" + first.Id + "/x", first.Id, .22f);
        return first;
    }
    // Adds to one track in every pose, so the whole movement shifts and nothing starts moving.
    void Shift(string track, string id, float by)
    {
        void Move(IEnumerable<Dictionary<string, float>> keys, params Dictionary<string, float>?[] poses)
        {
            foreach (var d in keys.Concat(poses.OfType<Dictionary<string, float>>()))
                d[track] = d.GetValueOrDefault(track) + by;
        }
        Move(Keys.Values, Values, BeforePose);
        foreach (var c in OtherClips ?? [])
            if (Holds(c, id)) Move(c.Keys.Values, c.Pose);
    }
    // Puts an object somewhere in every pose of every clip, as a new object needs.
    internal void Put(Prop p, V place)
    {
        foreach (var d in AllPoses())
            for (int i = 0; i < 3; i++) d["t/" + p.Id + "/" + "xyz"[i]] = place[i];
    }
    // Before a new key records an object's first movement: the other keys have to say where it
    // was, or it would sit at the origin there.
    internal void HoldPlace(Prop p)
    {
        foreach (string k in Tracks(p.Id))
            if (Values.TryGetValue(k, out float v) && !Keys.Values.Any(d => d.ContainsKey(k)))
                foreach (var d in Keys.Values) d[k] = v;
    }

    // ---- Groups ----

    public ObjectGroup? FindGroup(string name) =>
        Groups?.Find(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase)) ?? Groups?.Find(g => Session.Same(g.Name, name));
    internal string CheckGroupName(string name, ObjectGroup? renaming = null)
    {
        name = name.Trim();
        if (Session.Simple(name) == "" || name.Any(char.IsControl)) throw Refuse("Give the group a name.");
        if (name.Length > 60) throw Refuse("Use a group name of up to 60 letters.");
        // The editor's group menu uses these words itself.
        if (Session.Same(name, "No group") || Session.Same(name, "New group")) throw Refuse($"\"{name}\" is already used in the group menu. Choose another name.");
        if (Groups?.Find(g => g != renaming && Session.Same(g.Name, name)) is { } taken) throw Refuse($"There is already a group called \"{taken.Name}\". Choose another name.");
        return name;
    }
    public string NextGroup()
    {
        int n = 1;
        while (FindGroup("Group " + n) != null) n++;
        return "Group " + n;
    }
    // Checks a change of group without making it. Leave the group out for taking an object out.
    internal void CheckGrouping(Prop p, ObjectGroup? to = null)
    {
        if (ParentOf(p) is { } up) throw Refuse($"\"{p.Name}\" is attached to \"{up.Name}\" and goes by its group. Change the group of \"{RootOf(p).Name}\" instead.");
        NeedUnlocked(p);
        if (to is { Locked: true }) throw Refuse($"The group \"{to.Name}\" is locked. Unlock it first.");
    }
    internal void SetGroup(Prop p, ObjectGroup? to)
    {
        if (to != null && Groups?.Contains(to) != true) (Groups ??= []).Add(to);
        p.Group = to?.Id;
        TidyGroups();
    }
    internal void Dissolve(ObjectGroup g)
    {
        foreach (var p in Props) if (p.Group == g.Id) p.Group = null;
        TidyGroups();
    }
    // A group lasts as long as something is in it.
    void TidyGroups()
    {
        Groups?.RemoveAll(g => !Props.Any(p => p.Group == g.Id));
        if (Groups?.Count == 0) Groups = null;
    }

    // ---- Saving and exporting ----

    partial void UsesObjectTree(ref bool used)
    {
        TidyGroups();
        if (used || Groups != null || Props.Any(p => p.Hidden || p.Locked || p.Group != null)) { used = true; return; }
        if (Props.All(p => p.Parent == "")) return;
        var all = ById();
        used = Props.Any(p => all.ContainsKey(p.Parent));
    }
    partial void CheckObjectTree()
    {
        static InvalidDataException Bad(string what) => new("Invalid objects: " + what + ".");
        var ids = new HashSet<string>();
        foreach (var p in Props)
            if (p.Id == null || p.Parent == null) throw Bad("part of an object is missing");
            else if (!ids.Add(p.Id)) throw Bad("two objects share an identity");
        var folders = new HashSet<string>();
        foreach (var g in Groups ?? [])
            if (g?.Id == null || string.IsNullOrWhiteSpace(g.Name)) throw Bad("a group has no name");
            else if (!folders.Add(g.Id)) throw Bad("two groups share an identity");
        // A built-in character's joints are not known until it is loaded, so for those only a name
        // that looks like an object's own Id is certain to be missing.
        bool allJointsKnown = Format == StudioFormat && Model == "Empty" && Recipe == null;
        foreach (var p in Props)
        {
            if (p.Group != null && !folders.Contains(p.Group)) throw Bad($"the group of \"{p.Name}\" is missing");
            if (p.Parent == "" || ids.Contains(p.Parent) || Joints.Any(j => j.Name == p.Parent)) continue;
            if (allJointsKnown || Guid.TryParseExact(p.Parent, "N", out _)) throw Bad($"what \"{p.Name}\" is attached to is missing");
        }
        Ordered();
    }
    partial void ArrangeObjects()
    {
        var shown = Shown();
        if (Props.Count > 0 && shown.Count == 0 && Model == "Empty" && Recipe == null)
            throw Refuse("Everything in this scene is hidden, so there is nothing to export. Show at least one object first.");
        // Ordered first: a shown object's parents are always shown too.
        var keep = shown.ToHashSet();
        Props = Ordered().Where(keep.Contains).ToList();
    }
}
