using System.Globalization;

namespace Studio;

// "object ..." instructions: arranging the objects of a scene without the editor.
public sealed partial class Session
{
    // Objects picked so far, newest last, by Id. Undo keeps Ids, so taking back a new or deleted
    // object brings the earlier pick back without storing the selection in the project.
    readonly List<string> picks = [];
    HashSet<string> seen = [];
    void ForgetSelection() { picks.Clear(); seen = []; }
    void Pick(Prop p)
    {
        picks.Remove(p.Id); picks.Add(p.Id);
        seen = Scene.Props.Select(x => x.Id).ToHashSet();
    }
    // What mesh editing works on: the picked object, unless something was added after picking it.
    Prop? Target()
    {
        var last = Scene.Props.LastOrDefault();
        if (last == null || picks.Count == 0 || !seen.Contains(last.Id)) return last;
        for (int i = picks.Count - 1; i >= 0; i--)
            if (Scene.Props.Find(p => p.Id == picks[i]) is { } picked) return picked;
        return last;
    }
    internal void NeedUnlocked(Prop p)
    {
        if (p.Locked) throw Problem($"\"{p.Name}\" is locked. Unlock it first: object unlock {p.Name}");
        if (Scene.GroupOf(p) is { Locked: true } g) throw Problem($"\"{p.Name}\" is locked because its group \"{g.Name}\" is locked. Unlock it first: object unlock group {g.Name}");
    }

    // ---- Finding things by name ----

    int NumberOf(Prop p) => Scene.Props.IndexOf(p) + 1;
    // Names can repeat, so "number 3" always means the third object in "object list".
    List<Prop> Named(string text)
    {
        Prop? At(string word) => int.TryParse(word, NumberStyles.None, Plain, out int n) && n >= 1 && n <= Scene.Props.Count ? Scene.Props[n - 1] : null;
        if (text.StartsWith("number ", StringComparison.OrdinalIgnoreCase) && At(text[7..]) is { } numbered) return [numbered];
        var found = Scene.Props.FindAll(p => string.Equals(p.Name, text, StringComparison.OrdinalIgnoreCase));
        if (found.Count == 0 && Simple(text) != "") found = Scene.Props.FindAll(p => Same(p.Name, text));
        return found.Count == 0 && At(text) is { } plain ? [plain] : found;
    }
    Prop Object(string text)
    {
        if (text == "")
            return picks.Count > 0 && Target() is { } p ? p : throw Problem("Say which object, by its name or its number in \"object list\".");
        var found = Named(text);
        if (found.Count == 1) return found[0];
        if (found.Count > 1) throw Repeated(text, found);
        var names = Scene.Props.Select(p => p.Name).Distinct().ToArray();
        throw Problem($"There is no object called \"{text}\". " + (names.Length == 0 ? "This scene has no objects yet." :
            $"Objects: {string.Join(", ", names.Take(30))}{(names.Length > 30 ? " and more (see \"object list\")" : "")}."));
    }
    InvalidOperationException Repeated(string text, List<Prop> found) =>
        Problem($"{found.Count} objects are called \"{text}\": {string.Join(", ", found.Select(p => "number " + NumberOf(p)))}. " +
            $"Write the number instead of the name, such as: number {NumberOf(found[0])}. \"object list\" shows them all.");
    // Hide, show, lock, unlock and ungroup take an object or a group.
    (Prop? Object, ObjectGroup? Group) Thing(string text)
    {
        if (text.StartsWith("group ", StringComparison.OrdinalIgnoreCase) && Named(text).Count == 0)
            return (null, Group(text[6..]));
        var group = text == "" ? null : Scene.FindGroup(text);
        if (group == null) return (Object(text), null);
        var found = Named(text);
        if (found.Count > 0) throw Problem($"\"{text}\" is both a group and an object. Write group {group.Name} or number {NumberOf(found[0])}.");
        return (null, group);
    }
    ObjectGroup Group(string name) => Scene.FindGroup(name)
        ?? throw Problem($"There is no group called \"{name}\". " + (Scene.Groups == null ? "This scene has no groups." : $"Groups: {string.Join(", ", Scene.Groups.Select(g => g.Name))}."));
    // Names may hold the joining word themselves, so only a split where both sides fit counts.
    (string Left, string Right) Split(string[] words, string joiner, string usage, Func<string, bool> left, Func<string, bool> right)
    {
        var cuts = Enumerable.Range(0, words.Length).Where(i => Same(words[i], joiner) && i < words.Length - 1)
            .Select(i => (Left: string.Join(' ', words[..i]), Right: string.Join(' ', words[(i + 1)..]))).ToArray();
        if (cuts.Length == 0) throw Problem("Write it like this: " + usage);
        var fit = cuts.Where(c => (c.Left == "" || left(c.Left)) && right(c.Right)).ToArray();
        if (fit.Length > 1) throw Problem($"This can be read in more than one way, because a name holds the word \"{joiner}\". Use the object's number from \"object list\" instead, such as: number 2.");
        // Nothing fits: let the plain reading explain which name is wrong.
        return fit.Length == 1 ? fit[0] : cuts[0];
    }
    bool IsObject(string text) => Named(text).Count > 0;
    string? JointNamed(string text) => Rig.Bones.FirstOrDefault(b => b.Name == text)?.Name ?? Rig.Bones.FirstOrDefault(b => Same(b.Name, text))?.Name;
    // The Id of an object or the name of a joint, and what to call it.
    (string Id, string Label) Holder(string text)
    {
        if (text.StartsWith("joint ", StringComparison.OrdinalIgnoreCase) && Named(text).Count == 0)
        {
            string named = Joint(text[6..]);
            return (named, "the joint " + named);
        }
        if (JointNamed(text) is not { } joint) { var p = Object(text); return (p.Id, $"\"{p.Name}\""); }
        var found = Named(text);
        if (found.Count > 0) throw Problem($"\"{text}\" is both a joint and an object. Write joint {joint} or number {NumberOf(found[0])}.");
        return (joint, "the joint " + joint);
    }

    // ---- Numbers after a name ----

    static bool IsNumber(string word) => float.TryParse(word.TrimEnd('%'), NumberStyles.Float, Plain, out float v) && float.IsFinite(v);
    static string F(float v) => v.ToString("0.###", Plain);
    static string F(V v) => $"{F(v.X)} {F(v.Y)} {F(v.Z)}";
    // Reads "NAME 1 2 3" with the name left out for the picked object. A name can end in a number.
    (Prop Object, float[] Numbers, bool By) Amounts(string[] words, string usage, bool by, params int[] counts)
    {
        var ways = new List<(string Name, float[] Numbers, bool By)>();
        foreach (int n in counts)
        {
            if (words.Length < n || !words[^n..].All(IsNumber)) continue;
            var numbers = words[^n..].Select(Number).ToArray();
            var name = words[..^n];
            ways.Add((string.Join(' ', name), numbers, false));
            if (by && name.Length > 0 && Same(name[^1], "by")) ways.Insert(0, (string.Join(' ', name[..^1]), numbers, true));
        }
        if (ways.Count == 0) throw Problem("Write it like this: " + usage);
        var fit = ways.Where(w => w.Name == "" || IsObject(w.Name)).ToArray();
        if (fit.Length > 1) throw Problem("This can be read in more than one way. Use the object's number from \"object list\" instead of its name, such as: number 2.");
        var way = fit.Length == 1 ? fit[0] : ways[0];
        return (Object(way.Name), way.Numbers, way.By);
    }
    static V Place(float[] n)
    {
        if (n.Any(v => Math.Abs(v) > 10000)) throw Problem("Keep positions within 10000 metres.");
        return new(n[0], n[1], n[2]);
    }
    // Skinned objects take their shape from the joints, so their own place has no effect.
    Prop NeedMovable(Prop p)
    {
        NeedUnlocked(p);
        if (p.Skin != null) throw Problem($"\"{p.Name}\" is bound to the skeleton and follows its joints. Pose the joints with turn or reach instead.");
        return p;
    }
    void SetPlace(Prop p, string track, V value)
    {
        Scene.HoldPlace(p);
        for (int i = 0; i < 3; i++) Scene.Values[track + "/" + p.Id + "/" + "xyz"[i]] = value[i];
        Posed();
    }
    // What a new position or turn is measured from, and where it was recorded.
    string Context(Prop p)
    {
        string from = p.Parent == "" ? "" : $", measured from {(Scene.ParentOf(p) is { } up ? $"\"{up.Name}\"" : "the joint " + p.Parent)}";
        return from + (Scene.Keys.Count > 0 ? $", recorded at frame {Scene.Playhead}" : "") + ".";
    }

    partial void RunObjectCommand(string[] w, string rest, ref bool handled)
    {
        if (!Same(w[0], "object")) return;
        handled = true;
        const string all = "list, select, add, rename, duplicate, delete, move, turn, scale, attach, detach, group, ungroup, hide, show, lock, unlock";
        if (w.Length < 2) throw Problem("Say what to do with an object: " + all + ". For example: object add cube as Crate");
        var args = w[2..];
        string name = string.Join(' ', args);
        string verb = w[1].ToLowerInvariant();
        Rig.Update(Scene);
        switch (verb)
        {
            case "list":
                if (args.Length > 0) throw Problem("Write it like this: object list");
                if (Scene.Props.Count == 0) Say("This scene has no objects yet. Add one with: object add cube");
                else ListObjects();
                break;
            case "select":
            {
                var p = Object(name);
                Pick(p);
                Say($"Selected \"{p.Name}\". Mesh edits now target it." + (Scene.WhyLocked(p) is { } locked ? " " + locked : "") + (Scene.WhyHidden(p) is { } hidden ? " " + hidden : ""));
                break;
            }
            case "add":
                AddObject(args);
                break;
            case "rename":
            {
                const string usage = "object rename Crate to Toy box   (or: object rename group Props to Furniture)";
                bool folder(string t) => t.StartsWith("group ", StringComparison.OrdinalIgnoreCase) && Scene.FindGroup(t[6..]) != null;
                var (from, to) = Split(args, "to", usage, t => IsObject(t) || folder(t), _ => true);
                if (from != "" && !IsObject(from) && from.StartsWith("group ", StringComparison.OrdinalIgnoreCase))
                {
                    var g = Group(from[6..]);
                    if (g.Locked) throw Problem($"The group \"{g.Name}\" is locked. Unlock it first: object unlock group {g.Name}");
                    to = Scene.CheckGroupName(to, g);
                    Remember();
                    Say($"Renamed the group \"{g.Name}\" to \"{to}\".");
                    g.Name = to;
                    break;
                }
                var p = Object(from);
                NeedUnlocked(p);
                Remember();
                Say($"Renamed \"{p.Name}\" to \"{to}\"." + Twice(to, p));
                p.Name = to;
                break;
            }
            case "duplicate":
            {
                var p = Object(name);
                if (Scene.GroupOf(p) is { Locked: true }) NeedUnlocked(p);
                int held = Scene.Branch(p).Count - 1;
                Remember();
                var copy = Scene.Duplicate(p);
                Rig.Update(Scene); Pick(copy);
                Say($"Copied \"{p.Name}\"{(held > 0 ? $" and the {Count(held)} attached to it" : "")} as \"{copy.Name}\", 0.22 m to the side. Mesh edits now target the copy.");
                break;
            }
            case "delete":
            {
                var p = Object(name);
                NeedUnlocked(p);
                var moves = Scene.PlanDelete(Rig, p);
                string up = Scene.ParentOf(p)?.Name ?? p.Parent;
                Remember();
                Scene.Delete(p, moves);
                Rig.Update(Scene);
                Say($"Deleted \"{p.Name}\"." + (moves.Count == 0 ? "" : $" The {Count(moves.Count)} attached to it stayed in place{(up == "" ? "" : $", now attached to {up}")}."));
                break;
            }
            case "move":
            {
                var (p, n, by) = Amounts(args, "object move Crate 1 0 0.5   (a spot in metres)   or: object move Crate by 0 0.2 0", true, 3);
                NeedMovable(p);
                var to = Place(n);
                if (by) to = Place([.. new[] { 0, 1, 2 }.Select(i => Scene.Move(p.Id)[i] + to[i])]);
                Remember(); SetPlace(p, "t", to);
                Say($"\"{p.Name}\" is at {F(to)}{Context(p)}");
                break;
            }
            case "turn":
            {
                var (p, n, _) = Amounts(args, "object turn Crate 0 45 0   (degrees around x, y and z)", false, 3);
                NeedMovable(p);
                if (n.Any(v => Math.Abs(v) > 180)) throw Problem("A turn goes from -180 to 180 degrees.");
                Remember(); SetPlace(p, "r", new(n[0], n[1], n[2]));
                Say($"\"{p.Name}\" is turned to {F(new V(n[0], n[1], n[2]))}{Context(p)}");
                break;
            }
            case "scale":
            {
                var (p, n, _) = Amounts(args, "object scale Crate 1.5   (or: object scale Crate 1 2 1 for x, y and z)", false, 3, 1);
                NeedMovable(p);
                if (n.Any(v => v < .001f || v > 1000)) throw Problem("A scale goes from 0.001 to 1000, where 1 is the size it was made.");
                var size = n.Length == 1 ? new V(n[0]) : new V(n[0], n[1], n[2]);
                Remember();
                for (int i = 0; i < 3; i++) Scene.Values["s/" + p.Id + "/" + "xyz"[i]] = size[i];
                Rig.Update(Scene);
                Say($"\"{p.Name}\" is scaled to {(n.Length == 1 ? F(n[0]) : F(size))}{(Scene.Keys.Count > 0 ? " in every frame" : "")}.");
                break;
            }
            case "attach":
            {
                bool holds(string t) => IsObject(t) || JointNamed(t) != null || t.StartsWith("joint ", StringComparison.OrdinalIgnoreCase) && JointNamed(t[6..]) != null;
                var (child, parent) = Split(args, "to", "object attach Lamp to Table   (or to a joint: object attach Hat to head)", IsObject, holds);
                var p = Object(child);
                NeedUnlocked(p);
                var (id, label) = Holder(parent);
                if (p.Parent == id) { Say($"\"{p.Name}\" is already attached to {label}."); break; }
                var place = Scene.PlanAttach(Rig, p, id);
                Remember();
                Scene.Apply(place); Rig.Update(Scene);
                Say($"Attached \"{p.Name}\" to {label}. It stayed where it was{Frame()} and now follows along." + (Scene.WhyHidden(p) is { } hidden ? " " + hidden : ""));
                break;
            }
            case "detach":
            {
                var p = Object(name);
                NeedUnlocked(p);
                if (p.Parent == "") { Say($"\"{p.Name}\" is not attached to anything."); break; }
                string from = Scene.ParentOf(p) is { } up ? $"\"{up.Name}\"" : "the joint " + p.Parent;
                var place = Scene.PlanAttach(Rig, p, "");
                Remember();
                Scene.Apply(place); Rig.Update(Scene);
                Say($"Detached \"{p.Name}\" from {from}. It stayed where it was{Frame()}.");
                break;
            }
            case "group":
            {
                var (who, into) = Split(args, "into", "object group Crate into Furniture", IsObject, _ => true);
                var p = Object(who);
                NeedUnlocked(p);
                var g = Scene.FindGroup(into);
                Scene.CheckGrouping(p, g);
                if (g != null && p.Group == g.Id) { Say($"\"{p.Name}\" is already in \"{g.Name}\"."); break; }
                bool fresh = g == null;
                g ??= new ObjectGroup { Name = Scene.CheckGroupName(into) };
                Remember();
                Scene.SetGroup(p, g); Rig.Update(Scene);
                Say($"Put \"{p.Name}\" into the {(fresh ? "new " : "")}group \"{g.Name}\"." + (g.Hidden ? " The group is hidden, so the object is too." : ""));
                break;
            }
            case "ungroup":
            {
                var (p, g) = Thing(name);
                if (g != null)
                {
                    if (g.Locked) throw Problem($"The group \"{g.Name}\" is locked. Unlock it first: object unlock group {g.Name}");
                    Remember();
                    Scene.Dissolve(g); Rig.Update(Scene);
                    Say($"Removed the group \"{g.Name}\". Its objects are still in the scene.");
                    break;
                }
                Scene.CheckGrouping(p!);
                if (Scene.GroupOf(p!) is not { } old) { Say($"\"{p!.Name}\" is not in a group."); break; }
                NeedUnlocked(p!);
                Remember();
                Scene.SetGroup(p!, null); Rig.Update(Scene);
                Say($"Took \"{p!.Name}\" out of \"{old.Name}\".");
                break;
            }
            case "hide" or "show":
            {
                var (p, g) = Thing(name);
                bool hide = verb == "hide";
                string label = p != null ? $"\"{p.Name}\"" : $"The group \"{g!.Name}\"";
                if ((p?.Hidden ?? g!.Hidden) != hide)
                {
                    Remember();
                    if (p != null) p.Hidden = hide; else g!.Hidden = hide;
                    Rig.Update(Scene);
                    if (hide) Say($"{label} is hidden, so it is left out of pictures and exports" + (p != null && Scene.Branch(p).Count > 1 ? ", with everything attached to it." : "."));
                    else Say($"{label} shows again." + (p != null && Scene.WhyHidden(p) is { } still ? " It cannot be seen yet. " + still : ""));
                }
                else if (!hide && p != null && Scene.WhyHidden(p) is { } why) throw Problem(why + " Show that instead.");
                else Say($"{label} is already {(hide ? "hidden" : "showing")}.");
                break;
            }
            case "lock" or "unlock":
            {
                var (p, g) = Thing(name);
                bool locked = verb == "lock";
                string label = p != null ? $"\"{p.Name}\"" : $"The group \"{g!.Name}\"";
                if ((p?.Locked ?? g!.Locked) != locked)
                {
                    Remember();
                    if (p != null) p.Locked = locked; else g!.Locked = locked;
                    Say(label + (locked ? " is locked, so it cannot be changed until it is unlocked. It still shows and exports." : " is unlocked.") +
                        (!locked && p != null && Scene.WhyLocked(p) is { } still ? " It cannot be changed yet. " + still : ""));
                }
                else if (!locked && p != null && Scene.WhyLocked(p) is { } why) throw Problem(why + " Unlock that instead.");
                else Say($"{label} is already {(locked ? "locked" : "unlocked")}.");
                break;
            }
            default:
                throw Problem($"\"{w[1]}\" is not something to do with an object. Use one of: {all}.");
        }
    }
    static string Count(int n) => n == 1 ? "object" : n + " objects";
    string Frame() => Scene.Keys.Count > 0 ? $" at frame {Scene.Playhead}" : "";
    string Twice(string name, Prop? except = null) =>
        Scene.Props.Any(p => p != except && Same(p.Name, name)) ? " Another object has that name too, so use its number from \"object list\" to tell them apart." : "";

    void AddObject(string[] args)
    {
        const string usage = "object add cube as Crate at 1 0 0   (cube, sphere, cylinder, cone, plane; the name and the spot can be left out)";
        if (args.Length == 0) throw Problem("Write it like this: " + usage);
        string kind = new[] { "Cube", "Sphere", "Cylinder", "Cone", "Plane" }.FirstOrDefault(k => Same(k, args[0]))
            ?? throw Problem($"Unknown shape \"{args[0]}\". Use: cube, sphere, cylinder, cone or plane.");
        var more = args[1..];
        V? spot = null;
        if (more.Length >= 4 && Same(more[^4], "at") && more[^3..].All(IsNumber))
        {
            spot = Place(more[^3..].Select(Number).ToArray());
            more = more[..^4];
        }
        string name = Scene.FreeName(kind);
        if (more.Length > 0)
        {
            if (more.Length < 2 || !Same(more[0], "as")) throw Problem("Write it like this: " + usage);
            name = string.Join(' ', more[1..]);
        }
        Remember();
        var p = Prop.Primitive(kind);
        p.Name = name;
        string twice = Twice(name);
        Scene.Props.Add(p);
        // Every key gets the spot, or the object would slide in from the origin between keys.
        if (spot is { } at) Scene.Put(p, at);
        Rig.Update(Scene); Pick(p);
        Say($"Added a {kind.ToLowerInvariant()} called \"{name}\"{(spot is { } v ? " at " + F(v) : "")}. Mesh edits now target it." + twice);
    }

    // The scene as a tree: groups first, then loose objects, with attached objects set in.
    void ListObjects()
    {
        Say($"Objects ({Scene.Props.Count}):");
        var children = Scene.Props.ToLookup(p => p.Parent);
        var ids = Scene.Props.Select(p => p.Id).ToHashSet();
        var roots = Scene.Props.FindAll(p => !ids.Contains(p.Parent));
        var target = picks.Count > 0 ? Target() : null;
        static string Notes(params string?[] notes) => notes.OfType<string>().ToArray() is { Length: > 0 } some ? $" ({string.Join(", ", some)})" : "";
        void Show(Prop p, int depth)
        {
            Say(new string(' ', 2 + depth * 2) + $"{NumberOf(p)}. {p.Name}" + Notes(p == target ? "selected" : null, p.Hidden ? "hidden" : null, p.Locked ? "locked" : null,
                p.Skin != null ? "bound to the skeleton" : depth == 0 || !ids.Contains(p.Parent) ? p.Parent == "" ? null : "attached to the joint " + p.Parent : null));
            foreach (var child in children[p.Id]) Show(child, depth + 1);
        }
        foreach (var g in Scene.Groups ?? [])
        {
            Say($"  Group {g.Name}" + Notes(g.Hidden ? "hidden" : null, g.Locked ? "locked" : null));
            foreach (var p in roots) if (p.Group == g.Id) Show(p, 1);
        }
        foreach (var p in roots) if (p.Group == null) Show(p, 0);
    }
    partial void DescribeObjects()
    {
        bool used = Scene.Props.Count > 1;
        if (!used && Scene.Props is [var only]) used = only.Hidden || only.Locked || only.Group != null || only.Parent != "";
        if (used) ListObjects();
    }
}
