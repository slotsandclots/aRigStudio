namespace Studio;

// "faces ..." and "mesh ..." instructions: moving part of a mesh, cleaning, joining and repeating.
public sealed partial class Session
{
    // Makes a change and only then adds the undo step, so a refused change leaves no trace.
    T Reshaped<T>(Func<T> change)
    {
        string before = Scene.Pack();
        T result = change();
        undo.Push(before);
        Rig.Update(Scene);
        return result;
    }
    static int[] FaceNumbers(Prop p, string[] words, string usage)
    {
        if (words.Length == 0) throw Problem("Write it like this: " + usage);
        if (words.Length == 1 && Same(words[0], "all")) return Enumerable.Range(0, p.Faces.Count).ToArray();
        return words.Select(word =>
        {
            float n = Number(word);
            if (n != MathF.Floor(n)) throw Problem($"\"{word}\" is not a face number.");
            if (n < 0 || n >= p.Faces.Count) throw Problem($"There is no face {word}. \"{p.Name}\" has faces 0 to {p.Faces.Count - 1}.");
            return (int)n;
        }).Distinct().ToArray();
    }
    static V AxisNamed(string word) => word.ToLowerInvariant() switch
    {
        "x" => V.UnitX, "y" => V.UnitY, "z" => V.UnitZ, _ => throw Problem($"\"{word}\" is not a direction to turn around. Use x, y or z.")
    };
    // One object has one kind of shading, so joining a smooth and a flat one changes the second.
    internal static string Shading(Prop into, Prop other) => into.Smooth == other.Smooth ? "" : $" All of it now has the {(into.Smooth ? "smooth" : "flat")} shading of \"{into.Name}\".";
    static string Many(int n, string one) => n == 1 ? "1 " + one : $"{n} {one}s";

    partial void RunReshapeCommand(string[] w, string rest, ref bool handled)
    {
        if (Same(w[0], "faces")) { handled = true; ReshapeFaces(w); }
        else if (Same(w[0], "mesh")) { handled = true; ReshapeMesh(w); }
    }

    void ReshapeFaces(string[] w)
    {
        const string verbs = "move, turn, scale, delete, separate";
        if (w.Length < 2) throw Problem($"Say what to do with the faces: {verbs}. For example: faces move 0 0.1 0 on 4");
        string verb = w[1].ToLowerInvariant();
        string usage = verb switch
        {
            "move" => "faces move 0 0.1 0 soft 0.2 on 4 5   (metres; soft can be left out, and \"on all\" takes every face)",
            "turn" => "faces turn y 30 soft 0.2 on 4 5   (degrees; soft can be left out)",
            "scale" => "faces scale 1.5 soft 0.2 on 4 5   (or: faces scale 1 2 1 on 4 5)",
            "delete" => "faces delete on 4 5",
            "separate" => "faces separate Lid on 4 5   (the name can be left out)",
            _ => throw Problem($"\"{w[1]}\" is not something to do with faces. Use one of: {verbs}.")
        };
        var p = NeedProp("faces");
        // A name can hold the word "on", but the face numbers after it cannot.
        int on = Array.FindLastIndex(w, word => Same(word, "on"));
        if (on < 2) throw Problem("Write it like this: " + usage);
        var faces = FaceNumbers(p, w[(on + 1)..], usage);
        var words = w[2..on];
        if (verb == "delete")
        {
            if (words.Length > 0) throw Problem("Write it like this: " + usage);
            Reshaped(() => p.DeleteFaces(faces));
            Say($"Deleted {Many(faces.Length, "face")} from \"{p.Name}\" ({Many(p.Faces.Count, "face")} left). The faces after them have new numbers.");
            return;
        }
        if (verb == "separate")
        {
            string name = string.Join(' ', words);
            var part = Reshaped(() =>
            {
                var made = Scene.Separate(Rig, p, faces);
                if (name != "") made.Name = name;
                return made;
            });
            Pick(part);
            Say($"Moved {Many(faces.Length, "face")} of \"{p.Name}\" into a new object called \"{part.Name}\". Mesh edits now target it." + Twice(part.Name, part));
            return;
        }
        float soft = 0;
        if (words.Length >= 2 && Same(words[^2], "soft"))
        {
            soft = Number(words[^1]);
            if (soft < 0 || soft > 1000) throw Problem("The soft reach goes from 0 to 1000 metres.");
            words = words[..^2];
        }
        var shares = p.SoftReach(faces.SelectMany(i => p.Faces[i]), soft);
        if (shares.Count == 0) throw Problem("These faces are covered by the sculpt mask, so they stay where they are. Clear it first: mask clear");
        V centre = p.SelectionCentre(faces);
        Func<int> change; string done;
        switch (verb)
        {
            case "move" when words.Length == 3:
                V by = Place([.. words.Select(Number)]);
                change = () => p.MovePoints(shares, by); done = "Moved"; break;
            case "turn" when words.Length == 2:
                V axis = AxisNamed(words[0]); float degrees = Number(words[1]);
                if (MathF.Abs(degrees) > 360) throw Problem("A turn goes from -360 to 360 degrees.");
                change = () => p.TurnPoints(shares, axis, degrees, centre); done = "Turned"; break;
            case "scale" when words.Length is 1 or 3:
                var n = words.Select(Number).ToArray();
                if (n.Any(v => v < 0 || v > 1000)) throw Problem("A scale goes from 0 to 1000, where 1 is the size it is now.");
                V size = n.Length == 1 ? new(n[0]) : new(n[0], n[1], n[2]);
                change = () => p.ScalePoints(shares, size, centre); done = "Scaled"; break;
            default: throw Problem("Write it like this: " + usage);
        }
        int moved = Reshaped(() => change() is var count and > 0 ? count : throw Problem("That would not change anything."));
        Say($"{done} {Many(faces.Length, "face")} of \"{p.Name}\" ({Many(moved, "point")}{(p.ActiveShapeKey is { Length: > 0 } key ? $", in the shape key \"{key}\"" : "")}).");
    }

    void ReshapeMesh(string[] w)
    {
        const string verbs = "check, clean, join, repeat";
        if (w.Length < 2) throw Problem($"Say what to do with the mesh: {verbs}. For example: mesh check");
        switch (w[1].ToLowerInvariant())
        {
            case "check":
            {
                if (w.Length > 2) throw Problem("Write it like this: mesh check");
                var p = Target() ?? throw Problem("Add a mesh or figure first before using mesh check.");
                Say($"\"{p.Name}\" ({Many(p.Points.Count, "point")}, {Many(p.Faces.Count, "face")}): {p.Look().Say()}");
                break;
            }
            case "clean":
            {
                if (w.Length > 3) throw Problem("Write it like this: mesh clean 0.001   (points closer than this many metres become one; it can be left out)");
                var p = NeedProp("mesh clean");
                float weld = w.Length == 3 ? Number(w[2]) : .0001f;
                if (weld < 0 || weld > 1) throw Problem("The distance for merging points goes from 0 to 1 metre.");
                string before = Scene.Pack();
                var report = p.CleanUp(weld);
                // A clean mesh stays as it is, so there is nothing to undo.
                if (Scene.Pack() != before) { undo.Push(before); Rig.Update(Scene); }
                Say($"\"{p.Name}\": {report.Say()}");
                break;
            }
            case "join":
            {
                var (from, to) = Split(w[2..], "into", "mesh join Lid into Box", IsObject, IsObject);
                Prop other = Object(from), into = Object(to);
                foreach (var p in new[] { other, into })
                {
                    NeedUnlocked(p);
                    if (Scene.WhyHidden(p) is { } why) throw Problem(why + " Show it before joining it.");
                }
                string name = other.Name, shading = Shading(into, other);
                Reshaped(() => { Scene.Join(Rig, into, other); return 0; });
                Pick(into);
                Say($"Joined \"{name}\" into \"{into.Name}\" ({Many(into.Points.Count, "point")}, {Many(into.Faces.Count, "face")}). Mesh edits now target it." + shading);
                break;
            }
            case "repeat":
            {
                const string usage = "mesh repeat 4 0.5 0 0   (four copies, each half a metre further)   or: mesh repeat 5 turn y 60";
                bool turned = w.Length == 6 && Same(w[3], "turn");
                if (w.Length != 6) throw Problem("Write it like this: " + usage);
                float count = Number(w[2]);
                if (count != MathF.Floor(count) || count < 1 || count > 500) throw Problem("Make 1 to 500 copies at a time.");
                var p = NeedProp("mesh repeat");
                V step = turned ? default : Place([.. w[3..].Select(Number)]), axis = turned ? AxisNamed(w[4]) : default;
                float degrees = turned ? Number(w[5]) : 0;
                var made = Reshaped(() => Scene.Repeat(p, (int)count, step, degrees, axis));
                Pick(p);
                Say($"Made {(made.Count == 1 ? "1 copy" : made.Count + " copies")} of \"{p.Name}\"{(turned ? $", each turned {F(degrees)} degrees further around {w[4].ToLowerInvariant()}" : $", each {F(step)} further")}. Mesh edits still target \"{p.Name}\".");
                break;
            }
            default:
                throw Problem($"\"{w[1]}\" is not something to do with a mesh. Use one of: {verbs}.");
        }
    }
}
