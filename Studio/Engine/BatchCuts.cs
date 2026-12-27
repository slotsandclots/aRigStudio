namespace Studio;

// "cut subtract Crate with Ball" and "simplify 50", which both need Blender (BlenderMesh.cs).
public sealed partial class Session
{
    partial void RunCutCommand(string[] w, string rest, ref bool handled)
    {
        if (Same(w[0], "cut")) { handled = true; CutObjects(w); }
        else if (Same(w[0], "simplify")) { handled = true; SimplifyObject(w); }
    }

    void CutObjects(string[] w)
    {
        const string usage = "cut subtract Crate with Ball   (subtract, union or intersect; end with \"keep\" to keep the second object)";
        if (w.Length < 4) throw Problem("Write it like this: " + usage);
        CutKind? found = Simple(w[1]) switch { "subtract" => CutKind.Subtract, "union" => CutKind.Union, "intersect" => CutKind.Intersect, _ => null };
        if (found is not { } kind) throw Problem($"\"{w[1]}\" is not a kind of cut. Use subtract (take the second object away), union (join both) or intersect (keep only where they overlap).");
        static string? Kept(string name) => name.EndsWith(" keep", StringComparison.OrdinalIgnoreCase) ? name[..^5] : null;
        var (left, right) = Split(w[2..], "with", usage, IsObject, t => IsObject(t) || Kept(t) is { } bare && IsObject(bare));
        // An object's name may end in the word itself.
        bool named = IsObject(right), keep = Kept(right) is { } other && (!named || IsObject(other));
        if (named && keep) throw Problem("This can be read in more than one way, because a name ends in \"keep\". Use the object's number from \"object list\" instead, such as: number 2 keep");
        Rig.Update(Scene);
        Prop target = Object(left), tool = Object(keep ? Kept(right)! : right);
        if (target == tool) throw Problem("Choose two different objects.");
        NeedUnlocked(target);
        if (!keep) NeedUnlocked(tool);
        foreach (var p in new[] { target, tool })
            if (Scene.WhyHidden(p) is { } why) throw Problem(why + " Show it before cutting with it.");
        // Planned first, since taking the tool away can be refused because of what is attached to it.
        var moves = keep ? [] : Scene.PlanDelete(Rig, tool, "used up");
        string blender = BlenderBridge.Find() ?? throw Problem(BlenderBridge.Missing.Replace("props can't be built yet", "objects can't be cut yet"));
        string before = Scene.Pack();
        string done = BlenderMesh.Cut(Scene, Rig, target, tool, kind, blender, Folder);
        undo.Push(before);
        if (!keep) Scene.Delete(tool, moves);
        Rig.Update(Scene); Pick(target);
        Say(done + (keep ? "" : $" \"{tool.Name}\" was removed." + (moves.Count == 0 ? "" : $" The {Count(moves.Count)} attached to it stayed in place.")));
    }

    void SimplifyObject(string[] w)
    {
        if (w.Length != 2) throw Problem("Write it like this: simplify 50   (keeps about 50 percent of the selected object's triangles)");
        float percent = Number(w[1].TrimEnd('%'));
        if (percent is < 2 or > 100) throw Problem("Choose how much to keep, from 2 to 100 percent.");
        var p = NeedProp("simplify");
        string blender = BlenderBridge.Find() ?? throw Problem(BlenderBridge.Missing.Replace("props can't be built yet", "objects can't be simplified yet"));
        string before = Scene.Pack();
        string done = BlenderMesh.Simplify(p, percent / 100, blender, Folder);
        undo.Push(before);
        Rig.Update(Scene);
        Say(done);
    }
}
