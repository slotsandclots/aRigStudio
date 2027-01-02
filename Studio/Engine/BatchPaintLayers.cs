namespace Studio;

// "layer ..." instructions: painting on the character's own surfaces without a mouse.
public sealed partial class Session
{
    const string LayerHelp = "surfaces, where, add, list, dab, stroke, fill, gradient, pattern, decal, import, export, pick, show, hide, opacity, blend, lock, clip, rename, up, down, duplicate, merge, delete, clear, detail, unwrap, save, load";
    partial void RunPaintLayerCommand(string[] w, string rest, ref bool handled)
    {
        if (!Same(w[0], "layer")) return;
        handled = true;
        if (w.Length < 2) throw Problem($"Write what to do after \"layer\": {LayerHelp}. For example: layer add face_skin Blush");
        if (Rig.Parts.Count == 0) throw Problem("Painted layers need a character. Start one first, such as: new Mira   (or: recipe celeste)");
        void Need(int least, int most, string usage) { if (w.Length < least || w.Length > most) throw Problem("Write it like this: " + usage); }
        switch (w[1].ToLowerInvariant())
        {
            case "surfaces": ListPaintable(); break;
            case "where": Need(3, 3, "layer where face_skin"); DescribePlace(PaintPart(w[2])); break;
            case "list": Need(2, 3, "layer list   (or: layer list face_skin)"); ListLayers(w.Length > 2 ? PaintPart(w[2]).Name : null); break;
            case "add":
            {
                Need(4, 99, "layer add face_skin Blush");
                string surface = PaintPart(w[2]).Name;
                PaintChange(() =>
                {
                    bool first = Scene.PaintOn(surface) == null;
                    var layer = PaintDesk.Add(Scene, Rig, surface, string.Join(' ', w.Skip(3)));
                    var paint = Scene.PaintOn(surface)!;
                    Say($"Added the layer \"{layer.Name}\" on {surface}" + (first ? $", with a picture of {paint.W} x {paint.H} pixels{(paint.Unwrap != null ? " and a new flat layout, so that every place on it can be painted separately" : "")}." : "."));
                });
                break;
            }
            case "dab": case "stroke": PaintByWords(w); break;
            case "fill":
            {
                Need(5, 99, "layer fill hair Tint #3355AA opacity 0.5   (add a place, such as: front 0 1.2, to fill just the piece there)");
                var (paint, layer) = LayerAt(w[2], w[3]); var o = PaintWords(w, 4, ["opacity"]);
                PaintChange(() =>
                {
                    var (_, state) = PaintDesk.Ready(Scene, Rig, paint.Surface); state.Map.Pose();
                    PaintDesk.Fill(paint, state, layer, o.NeedColor(), o.Opacity, o.Spots.Count > 0 ? Meet(state, o.Spots[0]) : null);
                    Say($"Filled {(o.Spots.Count > 0 ? "one piece of " : "")}\"{layer.Name}\" on {paint.Surface} with #{o.Color:X6}.");
                });
                break;
            }
            case "gradient":
            {
                const string usage = "layer gradient hair Tips from clear to #66CCFF top 1.5 bottom 1.2   (the first colour is at the top; heights in metres on the unposed character)";
                Need(8, 99, usage);
                var (paint, layer) = LayerAt(w[2], w[3]);
                if (!Same(w[4], "from") || !Same(w[6], "to")) throw Problem("Write it like this: " + usage);
                int? End(string word) => Same(word, "clear") ? null : ReadColor(word);
                int? from = End(w[5]), to = End(w[7]);
                var o = PaintWords(w, 8, ["opacity", "top", "bottom"]);
                PaintChange(() =>
                {
                    var (_, state) = PaintDesk.Ready(Scene, Rig, paint.Surface); var (low, high) = PaintDesk.Heights(state.Part);
                    float top = o.Top ?? high, bottom = o.Bottom ?? low;
                    PaintDesk.Gradient(paint, state, layer, from, to, top, bottom, o.Opacity);
                    Say($"Painted a gradient on \"{layer.Name}\" from {top.ToString("0.00", Plain)} m down to {bottom.ToString("0.00", Plain)} m.");
                });
                break;
            }
            case "pattern":
            {
                Need(6, 99, "layer pattern top Print dots #FFFFFF size 0.03   (patterns: " + string.Join(", ", PaintDesk.Patterns) + ")");
                var (paint, layer) = LayerAt(w[2], w[3]); var o = PaintWords(w, 5, ["opacity", "size"]);
                PaintChange(() =>
                {
                    var (_, state) = PaintDesk.Ready(Scene, Rig, paint.Surface);
                    PaintDesk.Pattern(paint, state, layer, w[4].ToLowerInvariant(), o.NeedColor(), o.Size ?? .04f, o.Opacity);
                    Say($"Painted {w[4].ToLowerInvariant()} on \"{layer.Name}\" ({paint.Surface}).");
                });
                break;
            }
            case "decal": PlaceDecal(w); break;
            case "import":
            {
                Need(5, 99, "layer import face_skin Makeup my-makeup.png   (a picture of the whole flat layout)");
                string surface = PaintPart(w[2]).Name, file = string.Join(' ', w.Skip(4)); var (picture, pw, ph) = ReadPicture(file);
                PaintChange(() =>
                {
                    var layer = LayerOrNew(surface, w[3]); var paint = Scene.PaintOn(surface)!;
                    PaintDesk.Import(paint, layer, picture, pw, ph);
                    Say($"Put {file} on \"{layer.Name}\" ({surface})" + (pw != paint.W || ph != paint.H ? $", resized from {pw} x {ph} to {paint.W} x {paint.H} pixels." : "."));
                });
                break;
            }
            case "export":
            {
                Need(5, 99, "layer export face_skin all face.png   (instead of all: a layer's name, base for the bare surface, or guide for the flat layout as lines)");
                var paint = Scene.PaintOn(PaintPart(w[2]).Name); string file = string.Join(' ', w.Skip(4));
                if (!file.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) throw Problem("Give the picture a name that ends in .png.");
                if (paint == null) throw Problem($"{PaintPart(w[2]).Name} has no layers yet, so its paint size and layout are not set. Add one first: layer add {PaintPart(w[2]).Name} Paint");
                var (_, state) = PaintDesk.Ready(Scene, Rig, paint.Surface);
                var picture = paint.Layers.Any(l => Same(l.Name, w[3])) ? null : Same(w[3], "all") ? state.Shown : Same(w[3], "base") ? state.Under : Same(w[3], "guide") ? PaintDesk.Guide(state) : null;
                picture ??= LayerAt(w[2], w[3]).Layer.Pixels(paint.W, paint.H) ?? new int[paint.W * paint.H];
                Directory.CreateDirectory(Path.GetDirectoryName(OutputPath(file))!);
                Scene.Write(OutputPath(file), Png.Write(picture, paint.W, paint.H, picture.Any(c => c >>> 24 != 255)));
                Say($"Saved {file} ({paint.W} x {paint.H}).");
                break;
            }
            case "pick":
            {
                Need(5, 99, "layer pick face_skin front 0.03 1.45");
                var part = PaintPart(w[2]); var o = PaintWords(w, 3, []);
                if (o.Spots.Count != 1) throw Problem("Give one place, such as: front 0.03 1.45");
                var (_, state) = PaintDesk.Ready(Scene, Rig, part.Name); state.Map.Pose();
                var at = state.Map.Flat(Meet(state, o.Spots[0]));
                int c = state.Shown[Math.Clamp((int)at.Y, 0, state.H - 1) * state.W + Math.Clamp((int)at.X, 0, state.W - 1)];
                Say($"The colour there is #{c & 0xffffff:X6}" + (c >>> 24 < 255 && !state.Solid ? $" at {(c >>> 24) / 2.55f:0}% opacity." : "."));
                break;
            }
            case "show": case "hide":
                Need(4, 4, $"layer {w[1]} face_skin Blush");
                Adjust(l => l.Visible = Same(w[1], "show"), l => $"\"{l.Name}\" is {(l.Visible ? "showing" : "hidden")}.");
                break;
            case "opacity":
            {
                Need(5, 5, "layer opacity face_skin Blush 0.5");
                float value = Within("Opacity", w[4], 0, 1);
                Adjust(l => l.Opacity = value, l => $"\"{l.Name}\" is at {l.Opacity * 100:0}% opacity.");
                break;
            }
            case "blend":
            {
                Need(5, 5, "layer blend face_skin Blush multiply");
                string blend = w[4].ToLowerInvariant();
                if (!PaintLayer.Blends.Contains(blend)) throw Problem($"There is no blend called \"{w[4]}\". Blends: {string.Join(", ", PaintLayer.Blends)}.");
                Adjust(l => l.Blend = blend, l => $"\"{l.Name}\" blends as {blend}.");
                break;
            }
            case "lock": case "clip":
            {
                bool locks = Same(w[1], "lock");
                Need(5, 5, $"layer {w[1]} face_skin Blush on");
                bool on = OnOff(w[4]);
                Adjust(l => { if (locks) l.Lock = on; else l.Clip = on; }, l => locks ? on ? $"The clear parts of \"{l.Name}\" are locked: painting only recolours what is there." : $"\"{l.Name}\" can be painted anywhere."
                    : on ? $"\"{l.Name}\" shows only where {(Scene.PaintOn(PaintPart(w[2]).Name)!.Layers[0] == l ? "the surface itself does" : "the layer below has paint")}." : $"\"{l.Name}\" is no longer clipped.");
                break;
            }
            case "rename":
            {
                Need(5, 99, "layer rename face_skin Blush Rosy cheeks");
                var (paint, layer) = LayerAt(w[2], w[3]);
                PaintChange(() => { PaintDesk.Rename(paint, layer, string.Join(' ', w.Skip(4))); Say($"The layer is now called \"{layer.Name}\"."); });
                break;
            }
            case "up": case "down":
            {
                Need(4, 4, $"layer {w[1]} face_skin Blush");
                var (paint, layer) = LayerAt(w[2], w[3]);
                PaintChange(() =>
                {
                    if (!PaintDesk.Move(paint, layer, Same(w[1], "up") ? 1 : -1)) throw Problem($"\"{layer.Name}\" is already at the {(Same(w[1], "up") ? "top" : "bottom")}.");
                    Say($"\"{layer.Name}\" is now layer {paint.Layers.IndexOf(layer) + 1} of {paint.Layers.Count}, counted from the bottom.");
                });
                break;
            }
            case "duplicate":
            {
                Need(4, 4, "layer duplicate face_skin Blush");
                var (paint, layer) = LayerAt(w[2], w[3]);
                PaintChange(() => Say($"Added \"{PaintDesk.Duplicate(paint, layer).Name}\"."));
                break;
            }
            case "merge":
            {
                Need(4, 4, "layer merge face_skin Blush   (joins it with the layer below)");
                var (paint, layer) = LayerAt(w[2], w[3]);
                PaintChange(() => { string name = layer.Name; Say($"Merged \"{name}\" into \"{PaintDesk.MergeDown(paint, layer).Name}\"."); });
                break;
            }
            case "delete":
            {
                Need(4, 4, "layer delete face_skin Blush");
                var (paint, layer) = LayerAt(w[2], w[3]);
                PaintChange(() => { PaintDesk.Delete(Scene, paint, layer); Say($"Deleted \"{layer.Name}\"."); });
                break;
            }
            case "clear":
            {
                Need(3, 3, "layer clear face_skin   (removes every layer on it)");
                var paint = PaintIn(w[2]);
                PaintChange(() => { PaintDesk.Clear(Scene, paint); Say($"{paint.Surface} is back to how it was made."); });
                break;
            }
            case "detail":
            {
                Need(4, 4, "layer detail outfit_bodysuit 2048");
                var paint = PaintIn(w[2]); float size = Number(w[3]);
                PaintChange(() => { PaintDesk.Detail(paint, size is >= 1 and <= 1e6f && size == (int)size ? (int)size : 0); Say($"{paint.Surface} now has {paint.W} x {paint.H} pixels."); });
                break;
            }
            case "unwrap":
            {
                Need(4, 4, "layer unwrap hair on   (every place gets pixels of its own; off goes back to the layout it was made with)");
                var paint = PaintIn(w[2]); bool own = OnOff(w[3]);
                PaintChange(() => { PaintDesk.Unwrap(Scene, Rig, paint, own); Say(own ? $"{paint.Surface} has a new flat layout where nothing repeats." : $"{paint.Surface} uses the layout it was made with. Paint may repeat on parts that share pixels."); });
                break;
            }
            case "save":
            {
                Need(4, 99, "layer save face_skin my-makeup.paint");
                var paint = PaintIn(w[2]); string file = string.Join(' ', w.Skip(3));
                Directory.CreateDirectory(Path.GetDirectoryName(OutputPath(file))!);
                Scene.Write(OutputPath(file), System.Text.Encoding.UTF8.GetBytes(paint.Pack()));
                Say($"Saved the {Several(paint.Layers.Count, "layer")} on {paint.Surface} as {file}.");
                break;
            }
            case "load":
            {
                Need(4, 99, "layer load face_skin my-makeup.paint");
                string surface = PaintPart(w[2]).Name; var saved = SurfacePaint.Read(File.ReadAllText(PathOf(string.Join(' ', w.Skip(3)))));
                PaintChange(() => Say($"Added {Several(PaintDesk.Load(Scene, Rig, surface, saved).Count, "layer")} to {surface}."));
                break;
            }
            default: throw Problem($"There is no layer instruction called \"{w[1]}\". Use one of: {LayerHelp}.");
        }

        void Adjust(Action<PaintLayer> set, Func<PaintLayer, string> say)
        {
            var (_, layer) = LayerAt(w[2], w[3]);
            PaintChange(() => { set(layer); Say(say(layer)); });
        }
    }

    static string Several(int n, string what) => n == 1 ? "1 " + what : n + " " + what + "s";
    static bool OnOff(string word) => Same(word, "on") || (Same(word, "off") ? false : throw Problem($"Write on or off instead of \"{word}\"."));

    // One undo step. If something goes wrong half way, the scene is put back, so a failed line changes nothing.
    void PaintChange(Action edit)
    {
        var room = PaintDesk.Room(Scene);
        string before = Scene.Pack(); int said = Log.Count;
        try { edit(); PaintDesk.NeedRoom(Scene, room); Rig.Update(Scene); }
        catch { Log.RemoveRange(said, Log.Count - said); Scene = Scene.Read(before); Rig.Update(Scene); throw; }
        undo.Push(before);
    }

    Surface PaintPart(string word) => Rig.Parts.Find(p => Same(p.Name, word))
        ?? throw Problem(Scene.Props.Exists(p => Same(p.Name, word)) ? $"\"{word}\" is an object, and layers are for the character's own surfaces. Paint objects in the editor under Materials."
            : $"This character has no surface called \"{word}\". Surfaces: {string.Join(", ", Rig.Parts.Select(p => p.Name))}.");
    SurfacePaint PaintIn(string word) => PaintPart(word).Name is var name && Scene.PaintOn(name) is { } paint ? paint : throw Problem($"{name} has no layers yet. Add one first: layer add {name} Paint");
    (SurfacePaint Paint, PaintLayer Layer) LayerAt(string surface, string word)
    {
        var paint = PaintIn(surface);
        var layer = paint.Layers.Find(l => Same(l.Name, word)) ?? (int.TryParse(word, out int n) && n >= 1 && n <= paint.Layers.Count ? paint.Layers[n - 1] : null);
        return (paint, layer ?? throw Problem($"{paint.Surface} has no layer called \"{word}\". Layers from the bottom up: {string.Join(", ", paint.Layers.Select(l => l.Name))}."));
    }
    PaintLayer LayerOrNew(string surface, string word)
    {
        var layer = Scene.PaintOn(surface)?.Layers.Find(l => Same(l.Name, word)) ?? PaintDesk.Add(Scene, Rig, surface, word.Replace('_', ' '));
        Rig.Update(Scene);
        return layer;
    }
    (int[] Pixels, int W, int H) ReadPicture(string file)
    {
        if (!File.Exists(PathOf(file))) throw Problem($"There is no picture called \"{file}\" next to the instructions.");
        return Png.Read(File.ReadAllBytes(PathOf(file)));
    }

    // Where to paint. "front 0.03 1.45" looks at the character from the front, 3 cm to its left at a height of
    // 1.45 m, and takes the first place it sees; "at" is a point in space; "flat" is a spot on the flat layout, 0 to 1.
    sealed record Spot(string From, float A, float B, float C = 0);
    static readonly string[] Looks = ["front", "back", "left", "right", "above", "below"];
    sealed class PaintAsk
    {
        public int? Color; public float Opacity = 1; public float? Size, Hardness, Turn, Top, Bottom; public string Brush = "brush"; public bool Mirror, Taper;
        public readonly List<Spot> Spots = [];
        public int NeedColor() => Color ?? throw Problem("Give a colour, such as #E87A90.");
    }
    PaintAsk PaintWords(string[] w, int at, string[] allowed)
    {
        var ask = new PaintAsk();
        bool IsNumber(int i) => i < w.Length && float.TryParse(w[i], System.Globalization.NumberStyles.Float, Plain, out _);
        Dictionary<string, V>? face = null;
        V? PlaceOf(string name)
        {
            if (Looks.Contains(Simple(name)) || name.StartsWith('#')) return null;
            Rig.Update(Scene);
            if (Rig.Bones.Exists(b => Same(b.Name, name))) return Rig.World[Joint(name)].Translation;
            face ??= Rig.BuiltInShapes.Length == 0 || !Rig.FaceParts.Any() ? [] : new FaceBrush(Rig, new() { Name = "Plain" }, false).Spots(Rig);
            return face.Where(s => Same(s.Key, name)).Select(s => (V?)s.Value).FirstOrDefault();
        }
        while (at < w.Length)
        {
            string word = w[at++], key = Simple(word);
            if (word.StartsWith('#')) { ask.Color = ReadColor(word); continue; }
            if (Looks.Contains(key) || key is "at" or "flat")
            {
                int each = key == "at" ? 3 : 2, first = ask.Spots.Count;
                // A name stands for the place of that joint or part of the face, which saves measuring where it is.
                while (IsNumber(at) || key != "flat" && at < w.Length && !allowed.Contains(Simple(w[at])) && PlaceOf(w[at]) != null)
                {
                    if (!IsNumber(at))
                    {
                        V p = PlaceOf(w[at++])!.Value;
                        ask.Spots.Add(key switch { "at" => new("joint", p.X, p.Y, p.Z), "front" or "back" => new(key, p.X, p.Y), "left" or "right" => new(key, p.Z, p.Y), _ => new(key, p.X, p.Z) });
                        continue;
                    }
                    if (!Enumerable.Range(at, each).All(IsNumber)) throw Problem($"Each place after \"{key}\" needs {each} numbers.");
                    ask.Spots.Add(new(key, Number(w[at]), Number(w[at + 1]), each == 3 ? Number(w[at + 2]) : 0)); at += each;
                }
                if (ask.Spots.Count == first) throw Problem(key == "at" ? "Write a point after \"at\", in metres: at 0.03 1.45 0.1" : key == "flat" ? "Write a spot after \"flat\", from 0 to 1: flat 0.5 0.25" : $"Write where to look after \"{key}\", in metres: {key} 0.03 1.45");
                if (key == "flat" && ask.Spots.Skip(first).Any(s => s.A is < 0 or > 1 || s.B is < 0 or > 1)) throw Problem("A spot on the flat layout goes from 0 to 1 both ways.");
                continue;
            }
            if (!allowed.Contains(key)) throw Problem($"\"{word}\" does not belong here. " + (allowed.Length == 0 ? "Give a place, such as: front 0.03 1.45" : $"You can use: a colour, {string.Join(", ", allowed)}."));
            if (at >= w.Length) throw Problem($"Give {key} a value.");
            string value = w[at++];
            switch (key)
            {
                case "opacity": ask.Opacity = Within("Opacity", value, 0, 1); break;
                case "size": ask.Size = Within("Size", value, .001f, 3); break;
                case "hardness": ask.Hardness = Within("Hardness", value, 0, 1); break;
                case "turn": ask.Turn = Within("Turn", value, -360, 360); break;
                case "top": ask.Top = Within("Top", value, -1, 5); break;
                case "bottom": ask.Bottom = Within("Bottom", value, -1, 5); break;
                case "mirror": ask.Mirror = OnOff(value); break;
                case "taper": ask.Taper = OnOff(value); break;
                case "brush": ask.Brush = PaintBrush.Kinds.FirstOrDefault(k => Same(k, value)) ?? throw Problem($"There is no brush called \"{value}\". Brushes: {string.Join(", ", PaintBrush.Kinds)}."); break;
            }
        }
        return ask;
    }
    static (V From, V Along) Look(Spot s) => s.From switch
    {
        "front" => (new(s.A, s.B, 20), -V.UnitZ), "back" => (new(s.A, s.B, -20), V.UnitZ),
        "left" => (new(20, s.B, s.A), -V.UnitX), "right" => (new(-20, s.B, s.A), V.UnitX),
        "above" => (new(s.A, 20, s.B), -V.UnitY), _ => (new(s.A, -20, s.B), V.UnitY)
    };
    PaintHit? Find(PaintState state, Spot s) => s.From switch
    {
        "at" => state.Map.Nearest(new(s.A, s.B, s.C), .05f), "joint" => state.Map.Nearest(new(s.A, s.B, s.C), .25f),
        "flat" => state.Map.AtFlat(s.A * state.W, s.B * state.H),
        _ => Look(s) is var (from, along) ? state.Map.Look(from, along) : null
    };
    PaintHit Meet(PaintState state, Spot s)
    {
        if (Find(state, s) is { } hit) return hit;
        var (low, high) = Span(state.Part);
        throw Problem(s.From switch
        {
            "at" => $"That point is more than 5 cm away from {state.Part.Name}. ", "joint" => $"That joint is nowhere near {state.Part.Name}. ", "flat" => $"Nothing of {state.Part.Name} lies at that spot of the flat layout. ",
            _ => FormattableString.Invariant($"{state.Part.Name} cannot be seen at {s.A} {s.B} from") + $" {(s.From is "above" or "below" ? s.From : "the " + s.From)}. "
        } + $"In this pose it lies {Range3(low, high)}.");
    }
    static (V, V) Span(Surface part) => (part.World.Aggregate(V.Min), part.World.Aggregate(V.Max));
    static string Range3(V low, V high) => FormattableString.Invariant($"from x {low.X:0.00} to {high.X:0.00}, y {low.Y:0.00} to {high.Y:0.00}, z {low.Z:0.00} to {high.Z:0.00}");

    void PaintByWords(string[] w)
    {
        bool dab = Same(w[1], "dab");
        string usage = dab ? "layer dab face_skin Blush #F08A98 front leftCheek size 0.04 brush soft opacity 0.6 mirror on" : "layer stroke face_skin Mark #A02030 front leftCheek 0.05 1.52 size 0.004 taper on";
        if (w.Length < 6) throw Problem("Write it like this: " + usage);
        var (paint, layer) = LayerAt(w[2], w[3]);
        var o = PaintWords(w, 4, ["size", "opacity", "hardness", "brush", "mirror", "taper"]);
        if (o.Spots.Count == 0 || !dab && o.Spots.Count < 2) throw Problem((dab ? "Say where to paint. " : "A stroke needs at least two places. ") + "Write it like this: " + usage);
        if (!dab && o.Spots.Any(s => s.From != o.Spots[0].From)) throw Problem("Give all the places of a stroke in the same way, such as all from the front.");
        if (o.Brush is "smudge" or "blur" or "eraser" && layer.Version == 0) throw Problem($"\"{layer.Name}\" is empty, so there is nothing to {(o.Brush == "eraser" ? "rub out" : o.Brush)}. These brushes work on the layer you name.");
        if (o.Brush is not ("smudge" or "blur" or "eraser")) o.NeedColor();
        if (layer.Lock && (o.Brush == "eraser" || layer.Version == 0)) throw Problem($"The clear parts of \"{layer.Name}\" are locked, so this would change nothing. Unlock it first: layer lock {paint.Surface} {w[3]} off");
        if (!dab && o.Brush == "smudge" && o.Size == null) o.Size = .02f;
        PaintChange(() =>
        {
            var (_, state) = PaintDesk.Ready(Scene, Rig, paint.Surface);
            var brush = new PaintBrush { Kind = o.Brush, Color = o.Color ?? 0, Size = o.Size ?? .02f, Hardness = o.Hardness ?? .7f, Opacity = o.Opacity, Mirror = o.Mirror, PressureSize = o.Taper };
            var stroke = new PaintStroke(Scene, Rig, paint, layer, brush);
            // Every place given has to be on the surface; between them the brush may cross a gap.
            var hits = o.Spots.Select(s => Meet(state, s)).ToArray();
            if (dab) foreach (var hit in hits) { stroke.Lift(); stroke.Dab(hit); }
            else
            {
                const float fine = 10000;
                bool space = o.Spots[0].From is "at" or "joint"; float spacing = MathF.Max(.0003f, brush.Size * .1f);
                float along = 0;
                float Pressure(float t) => o.Taper ? MathF.Min(1, MathF.Sin(MathF.PI * Math.Clamp(t, 0, 1)) * 1.3f) : 1;
                if (space)
                {
                    for (int i = 1; i < hits.Length; i++)
                    {
                        V from = hits[i - 1].Point, to = hits[i].Point; int steps = Math.Max(1, (int)(V.Distance(from, to) / spacing));
                        for (int k = i == 1 ? 0 : 1; k <= steps; k++) stroke.Dab(V.Lerp(from, to, (float)k / steps), Pressure((i - 1 + (float)k / steps) / (hits.Length - 1)));
                    }
                }
                else
                {
                    bool flat = o.Spots[0].From == "flat"; if (flat) spacing = .002f;
                    var path = new PaintPath(); Vector2 last = default; var dabs = new List<(Vector2 At, float P)>();
                    for (int i = 0; i < o.Spots.Count; i++)
                    {
                        var at = new Vector2(o.Spots[i].A, o.Spots[i].B) * fine;
                        dabs.AddRange(i == 0 ? path.Start(at, 1) : path.Move(at, 1, spacing * fine));
                        last = at;
                    }
                    dabs.AddRange(path.Finish(last, 1, spacing * fine));
                    float total = dabs.Zip(dabs.Skip(1)).Sum(p => Vector2.Distance(p.First.At, p.Second.At)); var before = dabs[0].At;
                    foreach (var (at, _) in dabs)
                    {
                        along += Vector2.Distance(before, at); before = at;
                        if (Find(state, new(o.Spots[0].From, at.X / fine, at.Y / fine)) is { } hit) stroke.Dab(hit, Pressure(total > 0 ? along / total : 1)); else stroke.Lift();
                    }
                }
            }
            if (!stroke.Changed) { stroke.Cancel(); throw Problem("That did not change anything on the layer."); }
            stroke.End();
            Say($"Painted {(dab ? Several(o.Spots.Count, "dab") : "a stroke")} on \"{layer.Name}\" ({paint.Surface}).");
        });
    }

    void PlaceDecal(string[] w)
    {
        const string usage = "layer decal skin_body Tattoo rose.png front 0.4 1.35 size 0.08 turn 15";
        int end = Array.FindIndex(w, Math.Min(4, w.Length), x => x.EndsWith(".png", StringComparison.OrdinalIgnoreCase));
        if (end < 0) throw Problem("Write it like this: " + usage);
        string surface = PaintPart(w[2]).Name, file = string.Join(' ', w[4..(end + 1)]);
        var o = PaintWords(w, end + 1, ["size", "turn", "opacity", "mirror"]);
        if (o.Spots.Count != 1) throw Problem("Say where the picture goes, once. Write it like this: " + usage);
        var (picture, pw, ph) = ReadPicture(file);
        PaintChange(() =>
        {
            var layer = LayerOrNew(surface, w[3]); var (paint, state) = PaintDesk.Ready(Scene, Rig, surface);
            state.Map.Pose();
            PaintDesk.Decal(paint, state, layer, Meet(state, o.Spots[0]), picture, pw, ph, o.Size ?? .06f, o.Turn ?? 0, o.Opacity, o.Mirror);
            Say($"Placed {file} on \"{layer.Name}\" ({surface}).");
        });
    }

    void DescribePlace(Surface part)
    {
        Rig.Update(Scene);
        var (low, high) = Span(part);
        Say($"{part.Name} lies {Range3(low, high)} in this pose. x is to the character's left, y is up and z is forward, in metres.");
    }
    void ListPaintable()
    {
        foreach (var part in Rig.Parts)
        {
            var paint = Scene.PaintOn(part.Name); var made = Rig.AsMade(part); var look = PaintUnwrap.Look(made);
            Say($"{part.Name}: " + (paint != null ? $"{Several(paint.Layers.Count, "layer")}, {paint.W} x {paint.H} pixels" : made.Pixels != null ? $"own picture, {made.W} x {made.H} pixels" : "plain colour") +
                (paint?.Unwrap != null ? ", laid out so nothing repeats" : look.Missing ? ", gets a flat layout when painted" : look.Repeats ? paint == null && !DrawnHairBuilder.Owns(part.Name) ? ", parts share pixels, so it gets a new flat layout when painted" : ", parts share pixels, so paint repeats" : "") + ".");
        }
    }
    void ListLayers(string? surface)
    {
        var shown = (Scene.Painted ?? []).Where(p => surface == null || p.Surface == surface).ToArray();
        if (shown.Length == 0) { Say(surface == null ? "Nothing is painted yet. Start with: layer add face_skin Blush" : $"{surface} has no layers."); return; }
        Rig.Update(Scene);
        foreach (var paint in shown)
        {
            Say($"{paint.Surface}, {paint.W} x {paint.H} pixels, {(paint.Layers.Sum(l => (long)(l.Png?.Length ?? 0)) * .75 / 1000).ToString("0", Plain)} KB. From the bottom up:");
            foreach (var (l, i) in paint.Layers.Select((l, i) => (l, i + 1)))
                Say($"  {i}. {l.Name}: {l.Blend}, {l.Opacity * 100:0}%" + (l.Visible ? "" : ", hidden") + (l.Lock ? ", clear parts locked" : "") + (l.Clip ? ", clipped" : "") + (l.Version == 0 ? ", empty" : ""));
            if (Rig.PaintProblems.GetValueOrDefault(paint.Surface) is { } problem) Say("  " + problem);
        }
    }
}
