namespace Studio;

// Turns the rooms of a place into building modules, the way game levels are made: plain wall pieces
// a metre or so wide, one piece around each door or window, and floor and ceiling slabs. Modules
// that come out alike are one piece used many times, also between rooms.
//
// A room's "size" is its inside. Walls stand outside that. The front and back walls take in the
// corners and the left and right walls fit between them. Where a neighbour is skipped, the corner
// belongs to the room next door that builds that wall, so walls and floors meet without overlapping.
internal static class PlaceRooms
{
    // The solid wall beside an opening, when there is room for it, and the narrowest strip worth a piece of its own.
    const double Jamb = .1, Sliver = .1;
    // How far cuts reach past a surface they go through. A cut that ends exactly on a surface leaves a broken solid.
    const double Past = .05;
    const double Same = .001;

    // A solid block of a module in its own frame, used to see what runs into a wall.
    public readonly record struct Block(V Low, V High);
    // Kind is wall, door, window, floor or ceiling. Turn is about y.
    public sealed record Module(string Kind, string Material, string Title, string Label, string? Wall, JsonArray Parts, V At, float Turn, Block[] Solid)
    {
        // The hole of a door or window.
        public Block? Gap { get; init; }
    }
    public sealed record Room(string What, string Name, V At, double Width, double Depth, double Height, double Thick, List<Module> Modules, bool HasFloor)
    {
        // Half the outside size.
        public float HalfWidth => (float)(Width / 2 + Thick);
        public float HalfDepth => (float)(Depth / 2 + Thick);
        public string[] Skip { get; init; } = [];
        public bool Walled { get; init; }
        public bool HasCeiling { get; init; }
    }
    sealed record Opening(string What, bool Door, double From, double To, double Bottom, double Top, string? Glass)
    {
        public double Middle => (From + To) / 2;
    }

    public static Room Build(PlaceItem item, PlaceSource source, int number)
    {
        string what = item.What, name = item.Word("name") ?? $"Room {number}";
        V at = item.Point("at", V.Zero);
        var size = item.Numbers("size", 2, .5, 200);
        double width = size[0], depth = size[1];
        double height = item.Number("height", .5, 50, 2.6), thick = item.Number("wall", .02, 2, .12), module = item.Number("module", .25, 50, 1);
        string? Material(string key) => item.Word(key) is { } used ? source.Material(used, $"{what} {key}") : null;
        string? walls = Material("walls"), floor = Material("floor"), ceiling = Material("ceiling");
        if (walls == null && floor == null && ceiling == null)
            throw new InvalidDataException($"{what} has nothing to build. Give it a material for \"walls\", \"floor\" or \"ceiling\".");
        var skip = item.WordList("skip");
        foreach (string wall in skip)
            if (!PlaceRecipe.Walls.Contains(wall)) throw new InvalidDataException($"{what} skip has \"{wall}\". Walls: {string.Join(", ", PlaceRecipe.Walls)}.");

        var openings = PlaceRecipe.Walls.ToDictionary(w => w, _ => new List<Opening>());
        foreach (var spec in source.Items(item.Spec, "openings"))
        {
            string wall = spec.OneOf("wall", PlaceRecipe.Walls);
            if (walls == null) throw new InvalidDataException($"{spec.What} needs a wall, but the room has no \"walls\" material, so none are built.");
            if (skip.Contains(wall)) throw new InvalidDataException($"{spec.What} is in the {wall} wall, which the room skips. Put it in the room that builds that wall.");
            openings[wall].Add(ReadOpening(spec, source, wall, wall is "front" or "back" ? width : depth, height, openings[wall]));
        }

        var modules = new List<Module>();
        // How far walls and slabs reach past the inside on each side.
        double Reach(string wall) => walls == null || skip.Contains(wall) ? 0 : thick;
        double x0 = -width / 2 - Reach("right"), x1 = width / 2 + Reach("left"), z0 = -depth / 2 - Reach("back"), z1 = depth / 2 + Reach("front");

        void Slab(string kind, string material, double y, double from)
        {
            double w = Round(x1 - x0), d = Round(z1 - z0), t = Round(thick);
            var parts = new JsonArray(Box(Capital(kind), [w, t, d], [0, Round(from + t / 2), 0], material));
            modules.Add(new(kind, material, $"{Capital(kind)} {Cm(w)} x {Cm(d)} cm", $"{name} {kind}", null, parts,
                at + Point((x0 + x1) / 2, y, (z0 + z1) / 2), 0, []));
        }
        if (floor != null) Slab("floor", floor, 0, -thick);
        if (walls != null)
            foreach (string wall in PlaceRecipe.Walls.Except(skip))
            {
                bool across = wall is "front" or "back";
                var (from, to) = across ? (x0, x1) : (-depth / 2, depth / 2);
                double line = (across ? depth : width) / 2 + thick / 2;
                if (wall is "back" or "right") line = -line;
                // Turned -90 degrees, a module's own +X runs along the room's +Z.
                foreach (var made in Along(wall, from, to, openings[wall].OrderBy(o => o.From).ToList()))
                    modules.Add(made.Module with { At = at + (across ? Point(made.Along, 0, line) : Point(line, 0, made.Along)), Turn = across ? 0 : -90 });
            }
        if (ceiling != null) Slab("ceiling", ceiling, height, 0);
        return new(what, name, at, width, depth, height, thick, modules, floor != null) { Skip = walls == null ? [] : skip, Walled = walls != null, HasCeiling = ceiling != null };

        // One wall from end to end: what stands around each opening, and plain modules between them.
        IEnumerable<(Module Module, double Along)> Along(string wall, double from, double to, List<Opening> gaps)
        {
            // The spaces before, between and after the openings. A jamb is set aside next to each opening.
            var spaces = Enumerable.Range(0, gaps.Count + 1).Select(i =>
            {
                double start = i == 0 ? from : gaps[i - 1].To, end = i == gaps.Count ? to : gaps[i].From;
                int beside = (i > 0 ? 1 : 0) + (i < gaps.Count ? 1 : 0);
                double free = Math.Max(0, end - start), jamb = beside == 0 ? 0 : Math.Min(Jamb, free / beside);
                if (beside > 0 && free - jamb * beside < Sliver) jamb = free / beside;
                return (Jamb: jamb, From: start + (i > 0 ? jamb : 0), To: end - (i < gaps.Count ? jamb : 0));
            }).ToArray();
            for (int i = 0; i < spaces.Length; i++)
            {
                if (i > 0 && Around(wall, gaps[i - 1], spaces[i - 1].Jamb, spaces[i].Jamb) is { Module.Parts.Count: > 0 } around) yield return around;
                foreach (var plain in Run(wall, spaces[i].From, spaces[i].To)) yield return plain;
            }
        }

        IEnumerable<(Module Module, double Along)> Run(string wall, double from, double to)
        {
            double length = to - from;
            if (length < Same) yield break;
            int whole = (int)Math.Floor(length / module + 1e-9);
            double rest = length - whole * module;
            // A leftover too thin to see goes into the last whole module.
            bool stretch = whole > 0 && rest < Same;
            for (int i = 0; i < whole + (stretch ? 0 : 1); i++)
            {
                double w = i == whole ? rest : stretch && i == whole - 1 && rest > 1e-5 ? module + rest : module;
                double wide = Round(w), h = Round(height), t = Round(thick);
                var parts = new JsonArray(Box("Wall", [wide, h, t], [0, Round(h / 2), 0], walls!));
                yield return (new("wall", walls!, $"Wall {Cm(wide)} x {Cm(h)} cm", $"{name} {wall} wall", wall, parts, default, 0,
                    [new(Point(-wide / 2, 0, -t / 2), Point(wide / 2, h, t / 2))]), from + i * module + w / 2);
            }
        }

        // The wall around one opening, centred on the opening.
        (Module Module, double Along) Around(string wall, Opening gap, double before, double after)
        {
            before = before < Same ? 0 : before; after = after < Same ? 0 : after;
            double w = Round(gap.To - gap.From), h = Round(height), t = Round(thick), l = Round(before), r = Round(after);
            double bottom = Round(gap.Bottom), top = Round(gap.Top), wide = Round(w + l + r);
            string kind = gap.Door ? "door" : "window";
            var blocks = new List<Block>();
            void Solid(double x0, double x1, double y0, double y1) { if (x1 - x0 > 0 && y1 - y0 > 0) blocks.Add(new(Point(x0, y0, -t / 2), Point(x1, y1, t / 2))); }
            Solid(-w / 2 - l, -w / 2, 0, h);
            Solid(w / 2, w / 2 + r, 0, h);
            Solid(-w / 2, w / 2, 0, bottom);
            Solid(-w / 2, w / 2, top, h);
            var parts = new JsonArray();
            if (blocks.Count > 0)
            {
                double x0 = -w / 2 - (l == 0 ? Past : 0), x1 = w / 2 + (r == 0 ? Past : 0), y0 = bottom == 0 ? -Past : bottom, y1 = top == h ? h + Past : top;
                var body = Box("Wall", [wide, h, t], [Round((r - l) / 2), Round(h / 2), 0], walls!);
                body["cuts"] = new JsonArray(Box(null, [Round(x1 - x0), Round(y1 - y0), Round(t + 2 * Past)], [Round((x0 + x1) / 2), Round((y0 + y1) / 2), 0], null));
                parts.Add(body);
            }
            if (gap.Glass is { } glass)
            {
                // The pane sits a centimetre into the wall around it, so no light shows at its edge.
                double Into(double side) => side > .01 ? .01 : 0;
                double x0 = -w / 2 - Into(l), x1 = w / 2 + Into(r), y0 = bottom - Into(bottom), y1 = top + Into(h - top);
                parts.Add(Box("Glass", [Round(x1 - x0), Round(y1 - y0), Round(Math.Min(.012, t / 2))], [Round((x0 + x1) / 2), Round((y0 + y1) / 2), 0], glass));
            }
            return (new(kind, walls!, $"{Capital(kind)} wall {Cm(wide)} x {Cm(h)} cm", $"{name} {wall} {kind}", wall, parts, default, 0, [.. blocks])
                { Gap = new(Point(-w / 2, bottom, -t / 2), Point(w / 2, top, t / 2)) }, gap.Middle);
        }
    }

    static Opening ReadOpening(PlaceItem spec, PlaceSource source, string wall, double inside, double height, List<Opening> others)
    {
        bool door = spec.OneOf("kind", ["door", "window"]) == "door";
        if (door)
            foreach (string key in new[] { "sill", "glass" })
                if (spec.Has(key)) throw new InvalidDataException($"{spec.What} has \"{key}\", which only windows have. A door goes down to the floor and stays open.");
        double at = spec.Number("at", -200, 200, 0), wide = spec.Number("width", .1, 200), tall = spec.Number("height", .1, 50);
        double sill = door ? 0 : spec.Number("sill", 0, 50, .9);
        string? glass = spec.Word("glass") is { } used ? source.Material(used, $"{spec.What} glass") : null;
        if (Math.Abs(at) + wide / 2 > inside / 2 + 1e-6)
            throw new InvalidDataException($"{spec.What} runs past the end of the {wall} wall. It reaches {Plain(Math.Abs(at) + wide / 2)} m from the wall's middle, and the wall is {Plain(inside / 2)} m long each way inside the room.{Metres(wide)}");
        if (sill + tall > height + 1e-6)
            throw new InvalidDataException($"{spec.What} reaches {Plain(sill + tall)} m up, but the room is {Plain(height)} m high.{Metres(tall)}");
        double top = sill + tall > height - Same ? height : sill + tall;
        var made = new Opening(spec.What, door, at - wide / 2, at + wide / 2, sill < Same ? 0 : sill, top, glass);
        foreach (var other in others)
            if (made.From < other.To - 1e-6 && other.From < made.To - 1e-6)
                throw new InvalidDataException($"{spec.What} overlaps {other.What} in the {wall} wall. Move them apart with \"at\" or make one narrower.");
        return made;
    }

    // 90 for a door is nearly always centimetres.
    static string Metres(double size) => size >= 20 ? $" Sizes are in metres, so {Plain(size)} cm is {Plain(size / 100)}." : "";

    static JsonObject Box(string? name, double[] size, double[] at, string? material)
    {
        var box = new JsonObject();
        if (name != null) box["name"] = name;
        box["shape"] = "box";
        box["size"] = new JsonArray([.. size.Select(v => (JsonNode)v)]);
        box["at"] = new JsonArray([.. at.Select(v => (JsonNode)v)]);
        if (material != null) box["material"] = material;
        return box;
    }

    // Hundredths of a millimetre, so modules that should be alike are not kept apart by rounding.
    static double Round(double v) => Math.Round(v, 5) + 0.0;
    static string Plain(double v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
    // Titles become file and mesh names, which are better off without a decimal point.
    static string Cm(double v) => Math.Round(v * 100).ToString("0", System.Globalization.CultureInfo.InvariantCulture);
    static string Capital(string word) => char.ToUpperInvariant(word[0]) + word[1..];
    static V Point(double x, double y, double z) => new((float)Round(x), (float)Round(y), (float)Round(z));
}
