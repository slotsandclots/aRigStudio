namespace Studio;

// The no-mouse instructions for the person's own expressions. "expression concern 80%" and the other
// two moods add a short piece of acting to the animation instead, and stay in BatchRig.cs.
public sealed partial class Session
{
    static bool OwnExpressionWords(string[] w) => w.Length < 2 || !(w[1].ToLowerInvariant() is "surprise" or "concern" or "delight");

    const string ExpressionHelp = "Try expression new Smirk, expression mix Smirk MTH_Joy 0.8 left, expression push Smirk leftMouthCorner 0.003 0.006 0 0.02, " +
        "or one of: list, shapes, spots, copy, mirror, rename, delete, smooth, inflate, deflate, erase, reset, vrm, save, load. For a short piece of acting use expression surprise, concern or delight.";

    partial void RunExpressionCommand(string[] w, string rest, ref bool handled)
    {
        if (!Same(w[0], "expression")) return;
        handled = true;
        if (w.Length < 2) throw Problem(ExpressionHelp);
        string verb = w[1].ToLowerInvariant();
        void Words(int low, int high, string usage) { if (w.Length - 2 < low || w.Length - 2 > high) throw Problem("Write it like this: " + usage); }
        if (Rig.BuiltInShapes.Length == 0)
            throw Problem(Rig.Parts.Count == 0 ? "Expressions need a character. Start with: new Mira" : "This character's face has no shapes that can move, so it cannot have expressions. Mira and the recipe characters can.");
        void Done(string said)
        {
            Rig.Update(Scene); Say(said);
            foreach (string note in Rig.ExpressionNotes) Say("Note: " + note);
        }
        switch (verb)
        {
            case "new":
            {
                Words(1, 3, "expression new Smirk   (or: expression new Smirk from current, or from MTH_Joy)");
                if (w.Length == 4 || w.Length == 5 && !Same(w[3], "from")) throw Problem("Write it like this: expression new Smirk from current");
                string name = Scene.CheckExpressionName(w[2]);
                var e = new OwnExpression();
                if (w.Length == 5)
                {
                    if (Same(w[4], "current")) e = Scene.ExpressionFromFace(name, Rig);
                    else if (Scene.FindExpression(w[4]) is { } from) e = from.Copy(name);
                    else e.SetWeight(BuiltInShape(w[4]), ShapePart.Both, 1);
                }
                e.Name = name;
                Remember(); Scene.AddExpression(e);
                Done($"Made {name}" + (e.Mix.Count > 0 ? $" from {MixText(e)}." : ". It is blank until you mix or sculpt it.") + $" Show it with: face {name} 1");
                break;
            }
            case "mix":
            {
                Words(3, 4, "expression mix Smirk MTH_Joy 0.8 left   (left and right are the character's own; leave the side off for both)");
                var e = Scene.NeedExpression(w[2]); string shape = BuiltInShape(w[3]);
                float weight = Within("The amount", w[4], -1, 1);
                string side = w.Length == 6 ? w[5].ToLowerInvariant() : ShapePart.Both;
                if (!ShapePart.Sides.Contains(side)) throw Problem("The side is left, right or both.");
                Remember(); e.SetWeight(shape, side, weight);
                Done(weight == 0 ? $"Took {shape} ({side}) out of {e.Name}." : $"{e.Name} is now {MixText(e)}." + (Rig.HasShape(shape) ? "" : $" {shape} does nothing on this face, so sculpt it instead."));
                break;
            }
            case "push":
            {
                const string usage = "expression push Smirk leftMouthCorner 0.003 0.006 0 0.02   (a part of the face or x y z, then the move, then the radius, all in metres; end with mirror, together, or only brows)";
                var (e, fix) = Sculpted(w, usage); int i = 3;
                Rig.Update(Scene); var brush = new FaceBrush(Rig, e, fix);
                V at = FaceSpot(brush, w, ref i, usage);
                if (w.Length < i + 4) throw Problem("Write it like this: " + usage);
                V by = new(Number(w[i]), Number(w[i + 1]), Number(w[i + 2]));
                if (by.Length() > .1f) throw Problem("Push up to 0.1 metres at a time. A face is about 0.2 metres tall.");
                var o = Touch(w, i + 3, usage, .5f);
                brush.Grab(at, o);
                Remember(); Keep(e, fix); brush.Drag(by); Tidy(e, fix);
                Done($"Pushed {e.Name}.");
                break;
            }
            case "smooth": case "inflate": case "deflate": case "erase":
            {
                string usage = $"expression {verb} Smirk leftMouthCorner 0.02   (a part of the face or x y z, then the radius in metres; then a strength such as 80% and mirror, together, or only brows)";
                var (e, fix) = Sculpted(w, usage); int i = 3;
                Rig.Update(Scene); var brush = new FaceBrush(Rig, e, fix);
                V at = FaceSpot(brush, w, ref i, usage);
                var o = Touch(w, i, usage, verb == "erase" ? 1 : .5f);
                var kind = verb switch { "smooth" => FaceBrushKind.Smooth, "inflate" => FaceBrushKind.Inflate, "deflate" => FaceBrushKind.Deflate, _ => FaceBrushKind.Erase };
                var trial = e.Copy(e.Name); new FaceBrush(Rig, trial, fix).Dab(at, kind, o);
                Remember(); Keep(e, fix); e.Sculpt = trial.Sculpt; Tidy(e, fix);
                Done(verb switch { "smooth" => "Smoothed ", "erase" => "Erased sculpting from ", "inflate" => "Inflated ", _ => "Deflated " } + e.Name + ".");
                break;
            }
            case "spots":
            {
                Words(0, 1, "expression spots   (or: expression spots Smirk, to see where they are while it shows)");
                Rig.Update(Scene);
                var (e, fix) = w.Length == 3 ? Sculpted(w, "expression spots Smirk") : (new OwnExpression { Name = "plain" }, false);
                Say("Parts of the face, in metres: " + string.Join("; ", new FaceBrush(Rig, e, fix).Spots(Rig).Select(s => $"{s.Key} {At(s.Value)}")) + ".");
                break;
            }
            case "reset":
            {
                Words(1, 1, "expression reset Smirk   (removes its sculpting and keeps its mix; for a built-in shape it removes your correction)");
                var (e, fix) = Sculpted(w, "expression reset Smirk");
                if (e.Sculpt == null) { Say($"{e.Name} has no sculpting."); break; }
                Remember(); e.Sculpt = null; Tidy(e, fix); Done($"Removed the sculpting from {e.Name}.");
                break;
            }
            case "copy":
            {
                Words(2, 2, "expression copy Smirk Grin");
                var e = Scene.NeedExpression(w[2]); string name = Scene.CheckExpressionName(w[3]);
                Remember(); Scene.AddExpression(e.Copy(name)); Done($"Copied {e.Name} to {name}.");
                break;
            }
            case "mirror":
            {
                Words(1, 2, "expression mirror Smirk SmirkRight");
                var e = Scene.NeedExpression(w[2]); string name = Scene.CheckExpressionName(w.Length == 4 ? w[3] : Scene.FreeExpressionName(e.Name + "_mirrored"));
                var copy = Rig.Face3D.MirrorCopy(e, name);
                Remember(); Scene.AddExpression(copy); Done($"Made {name}, which is {e.Name} with left and right swapped.");
                break;
            }
            case "rename":
            {
                Words(2, 2, "expression rename Smirk Grin");
                var e = Scene.NeedExpression(w[2]); string was = e.Name, name = Scene.CheckExpressionName(w[3], e);
                Remember(); Scene.RenameExpression(e, name); Done($"{was} is now called {name}, in every clip.");
                break;
            }
            case "delete":
            {
                Words(1, 1, "expression delete Smirk");
                var e = Scene.NeedExpression(w[2]);
                Remember(); Scene.DeleteExpression(e); Done($"Deleted {e.Name} and its keys in every clip.");
                break;
            }
            case "vrm":
            {
                Words(2, 3, "expression vrm Smirk happy   (or: expression vrm Smirk none)");
                var e = Scene.NeedExpression(w[2]); string word = string.Join(' ', w.Skip(3));
                string? slot = Same(word, "none") ? null : Scene.FindVrmSlot(word) ?? throw Problem($"There is no VTuber expression called \"{word}\". Use none or one of: {string.Join(", ", Scene.VrmSlots.Values.Select(v => v.ToLowerInvariant()))}.");
                Remember(); Scene.AssignVrm(e, slot);
                Done(slot == null ? $"{e.Name} goes into avatar files under its own name only." : $"{e.Name} now shows when a VTuber program asks for {Scene.VrmSlots[slot].ToLowerInvariant()}.");
                break;
            }
            case "save":
            {
                Words(1, 99, "expression save my-faces.expressions");
                string file = string.Join(' ', w.Skip(2)); var data = ExpressionFile.Write(Scene);
                Directory.CreateDirectory(Path.GetDirectoryName(OutputPath(file))!);
                Scene.Write(OutputPath(file), data);
                Say($"Saved {Scene.OwnExpressions?.Count ?? 0} expressions and {Scene.ShapeFixes?.Count ?? 0} corrections to {file}.");
                break;
            }
            case "load":
            {
                Words(1, 99, "expression load my-faces.expressions");
                var set = ExpressionFile.Read(File.ReadAllBytes(PathOf(string.Join(' ', w.Skip(2)))));
                // Worked out on a copy, so a set that does not fit changes nothing.
                var next = Scene.Read(Scene.Pack()); var said = set.AddTo(next, Rig);
                Remember(); Scene = next;
                Done(string.Join(' ', said));
                break;
            }
            case "shapes":
                Words(0, 0, "expression shapes");
                Say("Built-in shapes that move this face: " + string.Join(", ", Rig.BuiltInShapes.Where(Rig.HasShape).DefaultIfEmpty("none, so make expressions by sculpting")) + ".");
                break;
            case "list":
                Words(0, 0, "expression list");
                Rig.Update(Scene);
                foreach (var e in Scene.OwnExpressions ?? [])
                    Say($"{e.Name}: {MixText(e)}{(e.Sculpt == null ? "" : ", sculpted")}{(e.VrmSlot == null ? "" : $", used as {Scene.VrmSlots[e.VrmSlot].ToLowerInvariant()} in avatar files")}.");
                if (Scene.ShapeFixes is { Count: > 0 } fixes) Say("Corrected built-in shapes: " + string.Join(", ", fixes.Select(f => f.Name)) + ".");
                if (Scene.OwnExpressions == null && Scene.ShapeFixes == null) Say("No expressions of your own yet. Make one with: expression new Smirk");
                foreach (string note in Rig.ExpressionNotes) Say("Note: " + note);
                break;
            default:
                throw Problem($"There is no expression instruction \"{w[1]}\". " + ExpressionHelp);
        }
    }

    static string At(V v) => $"{v.X.ToString("0.000", Plain)} {v.Y.ToString("0.000", Plain)} {v.Z.ToString("0.000", Plain)}";
    static string MixText(OwnExpression e) => e.Mix.Count == 0 ? "no built-in shapes" :
        string.Join(" + ", e.Mix.Select(m => $"{m.Shape} {m.Weight.ToString("0.##", Plain)}{(m.Side == ShapePart.Both ? "" : " " + m.Side)}"));
    string BuiltInShape(string word) => Rig.BuiltInShapes.FirstOrDefault(n => Same(n, word)) ?? Rig.BuiltInShapes.FirstOrDefault(n => Same(n, "ALL_" + word))
        ?? throw Problem($"There is no built-in shape called \"{word}\". See them with: expression shapes");
    // One of the person's own, or a built-in shape to correct. A correction joins the scene once it changes something.
    (OwnExpression Of, bool Fix) Sculpted(string[] w, string usage)
    {
        if (w.Length < 3) throw Problem("Write it like this: " + usage);
        if (Scene.FindExpression(w[2]) is { } own) return (own, false);
        string shape = Rig.BuiltInShapes.FirstOrDefault(n => Same(n, w[2])) ?? throw Problem($"There is no expression or built-in shape called \"{w[2]}\". Make one with: expression new {w[2]}");
        return (Scene.ShapeFixes?.Find(f => f.Name == shape) ?? new OwnExpression { Name = shape }, true);
    }
    void Keep(OwnExpression e, bool fix) { if (fix && Scene.ShapeFixes?.Contains(e) != true) (Scene.ShapeFixes ??= []).Add(e); }
    void Tidy(OwnExpression e, bool fix) { if (fix && e.Sculpt == null) { Scene.ShapeFixes?.Remove(e); if (Scene.ShapeFixes?.Count == 0) Scene.ShapeFixes = null; } }
    V FaceSpot(FaceBrush brush, string[] w, ref int i, string usage)
    {
        if (w.Length <= i) throw Problem("Write it like this: " + usage);
        if (char.IsLetter(w[i][0]))
        {
            string word = w[i++]; var spots = brush.Spots(Rig);
            var found = spots.FirstOrDefault(s => Same(s.Key, word));
            return found.Key == null ? throw Problem($"There is no part of the face called \"{word}\". Parts: {string.Join(", ", spots.Keys)}.") : found.Value;
        }
        if (w.Length < i + 3) throw Problem("Write it like this: " + usage);
        i += 3;
        return new(Number(w[i - 3]), Number(w[i - 2]), Number(w[i - 1]));
    }
    FaceBrushOptions Touch(string[] w, int i, string usage, float strength)
    {
        if (w.Length <= i) throw Problem("Write it like this: " + usage);
        var o = new FaceBrushOptions(Within("The radius", w[i++], .001f, .3f), Strength: strength);
        for (; i < w.Length; i++)
        {
            if (Same(w[i], "mirror")) o = o with { Mirror = true };
            else if (Same(w[i], "together")) o = o with { BothLips = true };
            else if (Same(w[i], "only") && i + 1 < w.Length)
                o = o with { On = Enum.TryParse<FaceBrushOn>(w[++i], true, out var on) && on != FaceBrushOn.Everything && !char.IsDigit(w[i][0]) ? on : throw Problem("Only takes brows, lashes, eyes or mouth.") };
            else if (char.IsDigit(w[i][0])) o = o with { Strength = Within("The strength", w[i], 0, 1) };
            else throw Problem("Write it like this: " + usage);
        }
        return o;
    }
}
