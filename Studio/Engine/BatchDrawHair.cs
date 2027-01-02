using System.Globalization;
namespace Studio;

// The draw-hair instructions: everything the Draw hair panel does, one line and one undo step each.
public sealed partial class Session
{
    partial void RunDrawHairCommand(string[] w, string rest, ref bool handled)
    {
        if (!Same(w[0], "draw-hair")) return;
        handled = true;
        if (!HairEdit.Available(Scene, Rig)) throw Problem(HairEdit.NeedsRecipe);
        if (w.Length < 2) throw Problem("Say what to do, such as draw-hair start bob, draw-hair group Fringe or draw-hair list.");
        var args = w[2..];
        string what = Simple(w[1]);
        void Edit(Action<DrawnHair> edit) => Rig = HairEdit.Change(Scene, Rig, edit, Remember);
        HairGroup Of(DrawnHair hair, string name) =>
            hair.Groups.Find(g => Same(g.Name, name)) ?? (int.TryParse(name, NumberStyles.None, Plain, out int n) && n >= 1 && n <= hair.Groups.Count ? hair.Groups[n - 1] : null) ??
            throw Problem(hair.Groups.Count == 0 ? "There is no drawn hair yet. Start with draw-hair start bob, or draw-hair group Fringe." :
                $"There is no hair group called \"{name}\". Groups: {string.Join(", ", hair.Groups.Select(g => g.Name.Replace(' ', '-')))}.");
        void Need(int least, int most, string example) { if (args.Length < least || args.Length > most) throw Problem($"Write it like this: {example}"); }
        int Whole(string word, string name, int low, int high) => (int)Within(name, word, low, high) is var v && v == Number(word) ? v : throw Problem($"{name} is a whole number.");
        HairStrand Strand(HairGroup g, string word) => g.Fill != null
            ? throw Problem($"\"{g.Name}\" is made from settings. Turn it into separate strands first: draw-hair convert {g.Name.Replace(' ', '-')}")
            : g.Strands.Count == 0 ? throw Problem($"\"{g.Name}\" has no strands yet.") : g.Strands[Whole(word, "Strand", 1, g.Strands.Count) - 1];
        // A copy or a flip can mean the group or one strand of it.
        void Target(string verb, Action<DrawnHair, HairGroup> group, Action<HairGroup, int> strand)
        {
            if (args.Length != 1 && !(args.Length == 3 && Same(args[1], "strand"))) throw Problem($"Write it like this: draw-hair {verb} Fringe   (or one strand: draw-hair {verb} Fringe strand 2)");
            Edit(hair =>
            {
                var g = Of(hair, args[0]);
                if (args.Length == 1) { group(hair, g); return; }
                Strand(g, args[2]);
                strand(g, (int)Number(args[2]) - 1);
            });
        }
        switch (what)
        {
            case "start":
                Need(1, 2, "draw-hair start bob   (or long, twintails, short; add keep to leave the made hair on)");
                if (args.Length == 2 && !Same(args[1], "keep")) throw Problem("Only keep can follow the name of the hairstyle.");
                Edit(hair =>
                {
                    HairEdit.Start(hair, Simple(args[0]));
                    if (args.Length == 1 && !HairEdit.Bald(Scene.Design!)) hair.HideFringe = hair.HideSides = hair.HideBack = true;
                });
                Say($"Started a {args[0].ToLowerInvariant()} hairstyle from {Scene.Design!.DrawnHair!.Groups.Count} groups. Change one with draw-hair set, or see them with draw-hair list.");
                break;
            case "group":
            case "procedural":
            {
                bool fill = what == "procedural";
                // The name can be left out in front of the settings.
                bool named = args.Length % 2 == 1;
                string name = named ? args[0].Replace('_', ' ').Replace('-', ' ') : fill ? "Hair" : "Strands";
                Edit(hair =>
                {
                    var g = HairEdit.Add(hair, new HairGroup { Name = name, Fill = fill ? new() : null });
                    name = g.Name;
                    HairSettings(g, args[(named ? 1 : 0)..]);
                });
                Say(fill ? $"Added hair group \"{name}\" with {Scene.Design!.DrawnHair!.Groups[^1].Fill!.Count * Scene.Design.DrawnHair.Groups[^1].Fill!.Layers} strands made from settings."
                    : $"Added hair group \"{name}\". Draw in it with draw-hair strand {name.Replace(' ', '-')} -20,0.9 -25,0.5 -28,0.1");
                break;
            }
            case "strand":
            {
                if (args.Length < 3) throw Problem("Give a group and two or more points from root to tip, each as degrees around the head and height: draw-hair strand Fringe -20,0.9 -25,0.5 -28,0.1");
                int count = 0;
                Edit(hair =>
                {
                    var g = Of(hair, args[0]);
                    if (g.Fill != null) throw Problem($"\"{g.Name}\" is made from settings. Add a group for drawn strands with draw-hair group, or use draw-hair convert.");
                    if (args.Length - 1 > DrawnHair.MostPoints) throw Problem($"A strand has at most {DrawnHair.MostPoints} points.");
                    var body = HairEdit.Body(Rig);
                    var strand = new HairStrand { Points = new float[(args.Length - 1) * 3] };
                    var widths = new float[args.Length - 1];
                    for (int i = 1; i < args.Length; i++)
                    {
                        var part = args[i].Split(',');
                        if (part.Length is < 2 or > 4) throw Problem($"\"{args[i]}\" is not a point. Write degrees,height, then centimetres away from the guide and a width share if you want them: -20,0.5,1,0.8");
                        float az = Within("Degrees around the head", part[0], -360, 360) * MathF.PI / 180, height = Within("Height (1 is the crown, 0 the middle of the head, below 0 hangs)", part[1], -12, 2);
                        float away = part.Length > 2 ? Within("Centimetres away from the guide", part[2], -5, 60) / 100 : 0;
                        widths[i - 1] = part.Length > 3 ? Within("Width share", part[3], 0, 8) : 1;
                        strand.Put(i - 1, HairSpace.ToHead(body, g.Guide.At(body, az, g.Guide.AlongAt(MathF.Min(height, g.Guide.Height)), away)));
                    }
                    if (widths.Any(x => x != 1)) strand.Widths = widths;
                    if (Enumerable.Range(1, strand.Count - 1).Sum(i => V.Distance(strand.Get(i), strand.Get(i - 1))) < .1f) throw Problem("These points are all in one place. A strand needs some length.");
                    g.Strands.Add(strand);
                    count = g.Strands.Count;
                });
                Say($"Added strand {count} to \"{args[0]}\".");
                break;
            }
            case "set":
            {
                if (args.Length < 3) throw Problem("Give a group, a setting and a value: draw-hair set Fringe width 4 tip 0.1");
                int one = -1;
                Edit(hair =>
                {
                    var g = Of(hair, args[0]);
                    var values = args[1..];
                    if (Same(values[0], "strand"))
                    {
                        if (values.Length < 4) throw Problem("Give the strand's number and then its settings: draw-hair set Fringe strand 2 width 5");
                        var s = Strand(g, values[1]);
                        one = (int)Number(values[1]);
                        s.Shape ??= g.Shape.Copy();
                        Pairs(values[2..], (key, raw) => { if (!ShapeSetting(s.Shape, key, raw)) throw Problem($"A single strand has these settings: {ShapeNames}."); });
                    }
                    else HairSettings(g, values);
                });
                Say(one > 0 ? $"Changed strand {one} of \"{args[0]}\"." : $"Changed hair group \"{args[0]}\".");
                break;
            }
            case "rename":
                Need(2, 2, "draw-hair rename Fringe Soft-fringe");
                Edit(hair => HairEdit.Rename(hair, Of(hair, args[0]), args[1].Replace('_', ' ').Replace('-', ' ')));
                Say("Renamed the hair group.");
                break;
            case "show":
            case "hide":
                Need(1, 1, $"draw-hair {what} Fringe");
                Edit(hair => Of(hair, args[0]).Visible = what == "show");
                Say(what == "show" ? $"\"{args[0]}\" is shown." : $"\"{args[0]}\" is hidden and left out of exports.");
                break;
            case "delete":
                Target("delete", (hair, g) => hair.Groups.Remove(g), (g, i) => g.Strands.RemoveAt(i));
                Say("Deleted.");
                break;
            case "duplicate":
                Target("duplicate", (hair, g) => HairEdit.Duplicate(hair, g), (g, i) => g.Strands.Add(HairEdit.Sideways(g.Strands[i], .13f)));
                Say(args.Length == 1 ? $"Made a copy called \"{Scene.Design!.DrawnHair!.Groups[^1].Name}\"." : "Made a copy of the strand beside it.");
                break;
            case "flip":
                Target("flip", (_, g) => HairEdit.Flip(g), (g, i) => g.Strands[i] = g.Strands[i].Flipped());
                Say("Flipped to the other side of the head.");
                break;
            case "smooth":
                Target("smooth", (_, g) => { if (g.Fill != null) Strand(g, "1"); foreach (var s in g.Strands) HairEdit.Smooth(s); }, (g, i) => HairEdit.Smooth(g.Strands[i]));
                Say("Smoothed.");
                break;
            case "convert":
                Need(1, 1, "draw-hair convert Fringe");
                Edit(hair => HairEdit.Convert(Of(hair, args[0]), HairEdit.Body(Rig)));
                Say($"\"{args[0]}\" now holds separate strands that can be drawn on and moved.");
                break;
            case "move":
            {
                Need(4, 5, "draw-hair move Fringe 2 5 1,0,0.5   (group, strand, point, centimetres left,up,forward; a fifth word sets how many centimetres of the strand come along)");
                Edit(hair =>
                {
                    var g = Of(hair, args[0]);
                    var s = Strand(g, args[1]);
                    int point = Whole(args[2], "Point", 1, s.Count) - 1;
                    var by = args[3].Split(',');
                    if (by.Length != 3) throw Problem("Say how far to move as three numbers of centimetres: left,up,forward. For example 1,0,0.5");
                    var m = HairEdit.Body(Rig);
                    V step = new(Within("Left", by[0], -60, 60) / 100 / m.SkullRx, Within("Up", by[1], -60, 60) / 100 / m.SkullRy, Within("Forward", by[2], -60, 60) / 100 / m.SkullRz);
                    HairEdit.Move(s, s.Copy(), point, step, args.Length > 4 ? Within("The part that comes along", args[4], 0, 100) / 100 / m.SkullRy : .5f);
                });
                Say($"Moved point {args[2]} of strand {args[1]}.");
                break;
            }
            case "dot":
                Need(4, 4, "draw-hair dot Fringe 2 1 1.5   (group, row 1-5 from the crown down, column 1-8 around from the front to the character's left, centimetres out)");
                Edit(hair =>
                {
                    var g = Of(hair, args[0]);
                    int row = Whole(args[1], "Row", 1, HairGuide.Rows), column = Whole(args[2], "Column", 1, HairGuide.Columns);
                    float outward = Within("The distance", args[3], -7, 20) / 100;
                    (g.Guide.Dots ??= new float[HairGuide.Rows * HairGuide.Columns])[(row - 1) * HairGuide.Columns + column - 1] = MathF.Round(outward / HairEdit.Body(Rig).SkullRx, 3);
                });
                Say("Moved a dot of the hair guide.");
                break;
            case "widths":
                Need(3, 3, "draw-hair widths Fringe 2 0.8,1.4,1   (group, strand, shares of the width spread from root to tip)");
                Edit(hair =>
                {
                    var strand = Strand(Of(hair, args[0]), args[1]);
                    float[] at = [.. args[2].Split(',').Select(x => Within("A width share", x, .08f, 6))];
                    strand.Widths = [.. Enumerable.Range(0, strand.Count).Select(i =>
                    {
                        float t = (float)i / (strand.Count - 1) * (at.Length - 1);
                        int k = Math.Min((int)t, Math.Max(0, at.Length - 2));
                        return at.Length == 1 ? at[0] : MathF.Round(float.Lerp(at[k], at[k + 1], t - k), 3);
                    })];
                });
                Say("Changed the width along a strand.");
                break;
            case "hidegenerated":
            case "showgenerated":
            {
                bool hide = what == "hidegenerated";
                if (args.Length == 0) throw Problem($"Say which part: draw-hair {w[1]} fringe   (or sides, back, all)");
                foreach (string part in args) if (Simple(part) is not ("fringe" or "sides" or "back" or "all")) throw Problem($"The made hairstyle has a fringe, sides and a back. There is no \"{part}\".");
                if (HairEdit.Bald(Scene.Design!)) throw Problem("This character has no made hairstyle to hide.");
                Edit(hair =>
                {
                    foreach (string part in args)
                    {
                        if (Simple(part) is "fringe" or "all") hair.HideFringe = hide;
                        if (Simple(part) is "sides" or "all") hair.HideSides = hide;
                        if (Simple(part) is "back" or "all") hair.HideBack = hide;
                    }
                });
                Say(hide ? "Left that part of the made hairstyle out." : "Brought that part of the made hairstyle back.");
                break;
            }
            case "scalp":
                Need(1, 1, "draw-hair scalp on   (or off)");
                if (!HairEdit.Bald(Scene.Design!)) throw Problem("The scalp layer is for a character with no hairstyle. This one already has its scalp covered.");
                bool scalp = Switch(args[0]);
                Edit(hair => hair.Scalp = scalp);
                Say(scalp ? "Coloured the scalp like the hair." : "Took the hair colour off the scalp.");
                break;
            case "settle":
                Need(0, 0, "draw-hair settle");
                if (!SpringSolver.HasHair(Scene, Rig)) throw Problem("There is no hair that swings.");
                Remember();
                SpringSolver.SolveStatic(Scene, Rig, 24);
                Posed();
                Say("Let the hair hang for this pose.");
                break;
            case "save":
            {
                if (args.Length < 2) throw Problem("Say what to save and where: draw-hair save Fringe my-fringe.hair.json   (or: draw-hair save all my-hair.hair.json)");
                if (Scene.Design!.DrawnHair is not { Groups.Count: > 0 } now) throw Problem("There is no drawn hair to save yet.");
                string json = Same(args[0], "all") && now.Groups.All(g => !Same(g.Name, "all")) ? HairEdit.Write(now) : HairEdit.Write(Of(now, args[0]));
                string file = string.Join(' ', args.Skip(1));
                Directory.CreateDirectory(Path.GetDirectoryName(OutputPath(file))!);
                Scene.Write(OutputPath(file), System.Text.Encoding.UTF8.GetBytes(json));
                Say("Saved the hair as " + file);
                break;
            }
            case "load":
            {
                if (args.Length == 0) throw Problem("Say which file: draw-hair load my-hair.hair.json   (add replace at the end to take the drawn hair here off first)");
                bool replace = args.Length > 1 && Same(args[^1], "replace");
                string file = string.Join(' ', replace ? args[..^1] : args);
                if (!File.Exists(PathOf(file))) throw Problem($"There is no file called {file}.");
                var from = HairEdit.Read(File.ReadAllText(PathOf(file)));
                Edit(hair => HairEdit.Load(hair, from, replace));
                Say($"Added {from.Groups.Count} hair group{(from.Groups.Count == 1 ? "" : "s")} from {file}.");
                break;
            }
            case "clear":
                Need(0, 0, "draw-hair clear");
                if (Scene.Design!.DrawnHair == null) throw Problem("There is no drawn hair to take off.");
                Rig = HairEdit.Set(Scene, Rig, null, Remember);
                Say("Took all drawn hair off and brought the made hairstyle back.");
                break;
            case "list":
                Need(0, 0, "draw-hair list");
                if (Scene.Design!.DrawnHair is not { } drawn) { Say("No drawn hair."); break; }
                foreach (var g in drawn.Groups)
                    Say(FormattableString.Invariant($"Hair group \"{g.Name}\": {(g.Fill is { } f ? f.Count * f.Layers + " strands made from settings" : g.Strands.Count + (g.Strands.Count == 1 ? " drawn strand" : " drawn strands"))}{(g.Mirror ? ", mirrored" : "")}{(g.Visible ? "" : ", hidden")}, width {g.Shape.Width * 100:0.#} cm, {(g.Bounce.Joints == 0 ? "no bounce" : g.Bounce.Joints + " bounce joints")}"));
                if (drawn.Hides) Say("Left out of the made hairstyle: " + string.Join(", ", new[] { drawn.HideFringe ? "fringe" : "", drawn.HideSides ? "sides" : "", drawn.HideBack ? "back" : "" }.Where(x => x != "")) + ".");
                Say($"Drawn hair: {Rig.Parts.Where(p => DrawnHairBuilder.Owns(p.Name)).Sum(p => p.Indices.Length / 3)} triangles, {Rig.Springs.Count(DrawnHairBuilder.OwnsChain)} swinging chains.");
                break;
            default:
                throw Problem($"draw-hair does not know \"{w[1]}\". Use start, group, procedural, strand, set, move, widths, dot, smooth, flip, duplicate, delete, rename, show, hide, convert, hide-generated, show-generated, scalp, settle, save, load, clear or list.");
        }
    }

    static bool Switch(string word) => Simple(word) switch { "on" or "yes" or "true" => true, "off" or "no" or "false" => false, _ => throw Problem($"Say on or off, not \"{word}\".") };
    static void Pairs(string[] words, Action<string, string> set)
    {
        if (words.Length % 2 != 0) throw Problem($"Every setting needs a value. \"{words[^1]}\" has none.");
        for (int i = 0; i < words.Length; i += 2) set(Simple(words[i]), words[i + 1]);
    }
    const string ShapeNames = "width, thickness, section, root, tip, widest, twist, curl, wave, turns";
    // Sizes are written in centimetres, as people measure hair.
    static bool ShapeSetting(StrandShape s, string key, string raw)
    {
        float Value(float low, float high) => Within(key, raw, low, high);
        switch (key)
        {
            case "width": s.Width = Value(.2f, 15) / 100; break;
            case "thickness": s.Thickness = Value(.1f, 8) / 100; break;
            case "section": s.Section = StrandShape.Sections.FirstOrDefault(x => Same(x, raw)) ?? throw Problem($"A cross-section is one of: {string.Join(", ", StrandShape.Sections)}."); break;
            case "root": s.Root = Value(0, 1); break;
            case "tip": s.Tip = Value(0, 1); break;
            case "widest": s.Widest = Value(0, 1); break;
            case "twist": s.Twist = Value(-1080, 1080); break;
            case "curl": s.Curl = Value(0, 8) / 100; break;
            case "wave": s.Wave = Value(0, 8) / 100; break;
            case "turns": s.Turns = Value(0, 12); break;
            default: return false;
        }
        return true;
    }
    static void HairSettings(HairGroup g, string[] words) => Pairs(words, (key, raw) =>
    {
        float Value(float low, float high) => Within(key, raw, low, high);
        int Whole(int low, int high) => Value(low, high) is var v && v == (int)v ? (int)v : throw Problem($"{key} is a whole number.");
        string? Colour()
        {
            if (Same(raw, "own") || Same(raw, "default")) return null;
            string hex = raw.TrimStart('#');
            if (hex.Length != 6 || !hex.All(Uri.IsHexDigit)) throw Problem($"\"{raw}\" is not a colour. Write it like #7D3A2C, or own for the character's hair colour.");
            return "#" + hex.ToUpperInvariant();
        }
        if (ShapeSetting(g.Shape, key, raw)) return;
        switch (key)
        {
            case "mirror": g.Mirror = Switch(raw); return;
            case "color" or "colour": g.Color = Colour(); return;
            case "tipcolor" or "tipcolour": g.Tip = Colour(); return;
            case "guideheight": g.Guide.Height = Value(.5f, 2); return;
            case "guidefront": g.Guide.Front = Value(.5f, 2); return;
            case "guideback": g.Guide.Back = Value(.5f, 2); return;
            case "guideside": g.Guide.Side = Value(.5f, 2); return;
            case "guidelift": g.Guide.Lift = Value(0, 10) / 100; return;
            case "guidedrop": g.Guide.Drop = Value(.2f, 12); return;
            case "guideflare": g.Guide.Flare = Value(-.8f, 3); return;
            case "joints": g.Bounce.Joints = Whole(0, 8); return;
            case "stiffness": g.Bounce.Stiffness = Value(0, 1); return;
            case "drag": g.Bounce.Drag = Value(0, 1); return;
            case "gravity": g.Bounce.Gravity = Value(0, 1); return;
            case "held": g.Bounce.Held = Same(raw, "auto") ? null : Value(0, .95f); return;
            case "together": g.Bounce.Together = Switch(raw); return;
        }
        if (g.Fill is { } f)
            switch (key)
            {
                case "count": f.Count = Whole(1, 150); return;
                case "layers": f.Layers = Whole(1, 4); return;
                case "center" or "centre": f.Center = Value(-360, 360); return;
                case "spread": f.Spread = Value(0, 360); return;
                case "hairline": f.Hairline = Value(0, 1.6f); return;
                case "length": f.Length = Value(2, 160) / 100; return;
                case "vary": f.Vary = Value(0, 1); return;
                case "level": f.Level = Value(0, 1); return;
                case "flow": f.Flow = Value(-180, 180); return;
                case "part": f.Part = Value(-180, 180); return;
                case "parting": f.Parting = Value(0, 1); return;
                case "clump": f.Clump = Value(0, 1); return;
                case "clumpsize": f.ClumpSize = Whole(2, 12); return;
                case "arch": f.Arch = Value(-1, 1); return;
                case "random": f.Random = Value(0, 1); return;
                case "seed": f.Seed = Whole(0, 1000000); return;
            }
        throw Problem($"There is no hair setting called \"{key}\". Every group has {ShapeNames}, mirror, color, tip-color, guide-height, guide-front, guide-back, guide-side, guide-lift, guide-drop, guide-flare, joints, stiffness, drag, gravity, held and together." +
            (g.Fill == null ? "" : " A group made from settings also has count, layers, center, spread, hairline, length, vary, level, flow, part, parting, clump, clump-size, arch, random and seed."));
    });
}
