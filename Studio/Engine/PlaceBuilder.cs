using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Studio;

// Everything Blender needs to build a place, worked out from its recipe: each different piece once,
// where every copy stands, the ground and the views.
public sealed record PlacePlan(string Name, List<PlacePiece> Pieces, List<PlaceInstance> Instances, Ground? Ground, List<PlaceView> Views, List<string> Warnings)
{
    // What the Ground record does not carry: how each of its materials looks.
    internal JsonObject Materials { get; init; } = [];

    // The plan file for Blender/build_place.py. The same recipe and settings always give the same text.
    public JsonObject ToJson() => new()
    {
        ["format"] = "aRigStudio place plan 1",
        ["name"] = Name,
        ["pieces"] = List(Pieces.Select(p => new JsonObject { ["id"] = p.Id, ["recipe"] = p.Recipe.DeepClone(), ["role"] = p.Role })),
        ["instances"] = List(Instances.Select(i =>
        {
            var one = new JsonObject { ["piece"] = i.Piece, ["name"] = i.Name, ["at"] = Point(i.At), ["turn"] = Point(i.Turn), ["scale"] = i.Scale };
            if (i.Level > 0) one["level"] = i.Level;
            return one;
        })),
        ["ground"] = Ground is not { } g ? null : new JsonObject
        {
            ["origin"] = new JsonArray(g.X, g.Z), ["step"] = g.Step, ["columns"] = g.Columns, ["rows"] = g.Rows,
            ["heights"] = List(g.Heights.Select(h => (JsonNode)h)), ["cells"] = List(g.Cells.Select(c => (JsonNode)c)),
            ["materials"] = List(g.Materials.Select(name =>
            {
                var look = new JsonObject { ["name"] = name };
                foreach (var (key, value) in (JsonObject)Materials[name]!) look[key] = value?.DeepClone();
                return look;
            }))
        },
        ["views"] = List(Views.Select(v => new JsonObject { ["name"] = v.Name, ["at"] = Point(v.At), ["look"] = Point(v.Look) }))
    };

    // The picture sheet shows the lowest few floors one by one, since the ones above hide them.
    internal int LowerFloors => Math.Min(3, Instances.Select(i => i.Level).DefaultIfEmpty().Max());

    static JsonArray List(IEnumerable<JsonNode> nodes) => new([.. nodes]);
    internal static JsonArray Point(V v) => new(v.X, v.Y, v.Z);
}

// Recipe is a prop recipe with only numbers in it. Low and High are its size, from PropBounds.
public sealed record PlacePiece(string Id, JsonObject Recipe, string Role, V Low, V High);
public sealed record PlaceInstance(string Piece, string Name, V At, V Turn, float Scale)
{
    // How many floors are under it. The pictures use it to look at one floor at a time.
    public int Level { get; init; }
}
public sealed record PlaceView(string Name, V At, V Look);

// What Blender reports about a place it built.
public sealed record PlaceReport(string Name, string Blender, PlacePieceReport[] Pieces, int Instances, long Triangles, float[] Size, string[]? Views, string[]? Notes = null);
// SeeThrough names those of its meshes that are glass.
public sealed record PlacePieceReport(string Id, int Points, int Triangles, float[] Low, float[] High, int Collision, PlaceLod[]? Lods = null, string[]? SeeThrough = null);
// A lighter version of a piece (Blender/lods.py). Error is how far, in metres, it is from the full one, and
// Screen how tall the piece is on the screen, as a share of the screen's height, where it takes over.
public sealed record PlaceLod(string File, int Triangles, double Error, double Screen);

public static class PlaceBuilder
{
    public const string LayoutFormat = "aRigStudio place layout 1";
    public const int MostPieces = 200, MostInstances = 5000, MostViews = 4;

    // ---------------------------------------------------------------- the plan

    // Works out a whole place and checks everything that can be checked without Blender. Props are
    // looked for from baseDir, then from the place recipe's own folder.
    public static PlacePlan Plan(PropPlan place, IReadOnlyDictionary<string, double>? asked = null, string? baseDir = null, string? recipeDir = null)
    {
        var source = PlaceRecipe.Resolve(place.Recipe, PropSettings.Values(place.Settings, asked));
        var materials = source.Recipe["materials"] as JsonObject ?? [];
        foreach (var (name, node) in materials) CheckMaterial(new((JsonObject)node!, $"Material \"{name}\""));

        var library = new Library();
        var named = new Dictionary<string, PlacePiece>();
        foreach (var (key, node) in source.Recipe["pieces"] as JsonObject ?? [])
            named[key] = library.Add(Slug(key), ReadPiece(key, (JsonObject)node!, source, materials, baseDir, recipeDir), "", $"Piece \"{key}\"");
        PlacePiece Find(string name, string what) => named.TryGetValue(name, out var piece) ? piece : throw new InvalidDataException(source.SwitchedOff.Contains(name)
            ? $"{what} uses piece \"{name}\", which its \"when\" switches off at these settings. Give this one the same \"when\"."
            : $"{what} uses piece \"{name}\", which the recipe does not list under \"pieces\"." +
              (named.Count == 0 ? "" : $" Pieces: {string.Join(", ", named.Keys)}.") +
              (FindProp(name, baseDir, recipeDir) != null ? $" There is a prop with that name: add \"{name}\": {{ \"recipe\": \"{name}\" }} to \"pieces\"." : ""));

        Ground? ground = null;
        if (source.Recipe["ground"] is JsonObject land)
        {
            foreach (var item in source.Items(land, "paths").Prepend(new(land, "Ground")))
                if (item.Word("material") is { } used)
                {
                    source.Material(used, item.What);
                    if (new PlaceItem((JsonObject)materials[used]!, "").Number("clear", 0, .95, 0) > 0)
                        throw new InvalidDataException($"{item.What} uses material \"{used}\", which is see-through. The ground has to be solid.");
                }
            ground = PlaceGround.Build((JsonObject)land.DeepClone(), "Ground");
        }

        var instances = new List<PlaceInstance>();
        var called = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        void Add(string piece, string name, V at, V turn, float scale, string what, int level = 0)
        {
            if (instances.Count == MostInstances)
                throw new InvalidDataException($"{what} brings the place past {MostInstances} pieces standing in it, which is the most one place can have. Use fewer, or longer wall modules, or split the place in two.");
            instances.Add(new(piece, Unique(called, name, " "), Clean(at), Clean(turn), scale) { Level = level });
        }

        var warnings = new List<string>();
        var rooms = new List<PlaceRooms.Room>();
        foreach (var item in source.Items("rooms")) rooms.Add(PlaceRooms.Build(item, source, rooms));
        // The stairs cut their openings before anything is made of the rooms.
        var stairs = PlaceStairs.Read(source, rooms);
        foreach (var room in rooms)
        {
            // A ceiling that the room above has for a floor belongs to that floor, so it stays in the pictures of it.
            bool floored = rooms.Any(r => r.On == room && !r.HasFloor);
            foreach (var module in room.Modules)
            {
                string id = $"{module.Kind}-{Slug(module.Material)}-{Slug(module.Title.Split(' ', 2)[1].Replace("wall ", "").Replace(" x ", "x").Replace(" cm", ""))}";
                var piece = library.Shared(id, Prop(module.Title, module.Parts, materials), module.Kind == "ceiling" && !floored ? "ceiling" : "", room.What);
                Add(piece.Id, module.Label, module.At, new(0, module.Turn, 0), 1, room.What, room.Level + (module.Kind == "ceiling" && floored ? 1 : 0));
            }
            if (room.HasFloor && ground != null && Highest(ground, room) > room.At.Y - .005f)
                warnings.Add($"{room.What}: the ground comes up to or through its floor and will show there. Raise the room a little with \"at\", or lower the ground there with a \"flat\".");
        }

        foreach (var stair in stairs)
        {
            var piece = library.Shared($"stairs-{Slug(stair.Material)}-{stair.Steps}x{PlaceRooms.Cm(stair.Width)}", Prop(stair.Title, stair.Parts, materials), "", stair.What);
            Add(piece.Id, stair.Name, stair.At, new(0, stair.Turn, 0), 1, stair.What, stair.Level);
        }
        int LevelAt(V p) => rooms.Where(r => r.Level > 0 && p.Y > r.At.Y - .3f && r.Inside.Holds(p.X, p.Z)).Select(r => r.Level).DefaultIfEmpty().Max();

        var roofs = new List<PlaceRoofs.Roof>();
        foreach (var item in source.Items("roofs"))
        {
            var roof = PlaceRoofs.Build(item, source, rooms);
            roofs.Add(roof);
            Add(library.Shared(roof.Id, Prop(roof.Title, roof.Parts, materials), "roof", roof.What).Id, roof.Name, roof.At, new(0, roof.Turn, 0), 1, roof.What);
        }

        // Where every hand-placed copy stands, to see what it runs into.
        var solids = new List<Standing>();
        foreach (var item in source.Items("place"))
        {
            string key = item.Word("piece") ?? throw new InvalidDataException($"{item.What} needs \"piece\", the name of one of the recipe's pieces.");
            var piece = Find(key, item.What);
            string name = item.Word("name") ?? key;
            V at = item.Point("at"), turn = item.Spec["turn"] is JsonArray ? item.Point("turn") : new(0, (float)item.Number("turn", -10000, 10000, 0), 0), step = default;
            float scale = (float)item.Number("scale", .01, 100, 1);
            bool onGround = item.Flag("onGround");
            if (item.Word("on") is { } floor)
            {
                if (onGround) throw new InvalidDataException($"{item.What} has both \"on\" and \"onGround\". Use one of them.");
                at.Y += PlaceRooms.Find(floor, $"{item.What} stands on", rooms, source).At.Y;
            }
            var feet = PropBounds.Feet(piece.Recipe);
            var parts = PropBounds.Parts(piece.Recipe);
            if (onGround && ground == null) throw new InvalidDataException($"{item.What} has \"onGround\", but the place has no \"ground\".");
            int count = 1;
            if (item.Has("repeat"))
            {
                if (item.Spec["repeat"] is not JsonObject given) throw new InvalidDataException($"{item.What} repeat should look like {{ \"count\": 4, \"step\": [2, 0, 0] }}.");
                var repeat = new PlaceItem(given, $"{item.What} repeat");
                double copies = repeat.Number("count", 1, MostInstances);
                if (copies % 1 != 0) throw new InvalidDataException($"{repeat.What} count comes to {PropSettings.Plain(copies)}, but it has to be a whole number. Use round( ) in its formula.");
                count = (int)copies;
                step = repeat.Point("step");
                V last = at + step * (count - 1);
                if (MathF.Max(MathF.Abs(last.X), MathF.Max(MathF.Abs(last.Y), MathF.Abs(last.Z))) > 10000)
                    throw new InvalidDataException($"{repeat.What} ends up more than 10 km away. Use a smaller \"step\" or \"count\".");
            }
            for (int i = 0; i < count; i++)
            {
                V spot = at + step * i;
                if (onGround)
                {
                    if (!ground!.Contains(spot.X, spot.Z)) throw new InvalidDataException($"{item.What}{(count > 1 ? $" copy {i + 1}" : "")} has \"onGround\", but [{PropSettings.Plain(spot.X)}, {PropSettings.Plain(spot.Z)}] is outside the ground. Move it, or make the ground larger.");
                    spot.Y += ground.HeightAt(spot.X, spot.Z);
                }
                Add(piece.Id, name, spot, turn, scale, item.What, LevelAt(spot));
                solids.Add(new(instances[^1].Name, Solid.Of(piece.Low, piece.High, spot, turn, scale), Solid.Of(feet.Low, feet.High, spot, turn, scale),
                    [.. parts.Select(p => Solid.Of(p.Low, p.High, spot, turn, scale))], onGround));
            }
        }
        PlaceChecks.Look(rooms, stairs, roofs, solids, ground, warnings);

        // Each scatter keeps clear of the rooms, of what was placed by hand and of the scatters before it.
        // It also leaves room to walk through each door and to get on the stairs. What stands upstairs is
        // not in its way, since it only ever puts things on the ground.
        var placed = solids.Where((_, i) => LevelAt(solids[i].Body.Centre) == 0).Select(s => s.Body.Footprint).ToList();
        var doorways = PlaceChecks.Doors(rooms).Where(d => d.Room.On == null).Select(d => d.Way.Footprint)
            .Concat(stairs.Where(s => s.Level == 0).SelectMany(s => s.Footprints())).ToList();
        foreach (var item in source.Items("scatter"))
        {
            var names = item.WordList("pieces");
            if (names.Length == 0) throw new InvalidDataException($"{item.What} needs \"pieces\", a list of the pieces to spread out, like [\"bush\", \"rock\"].");
            foreach (string name in names) Find(name, item.What);
            var keys = names.Distinct().ToList();
            var taken = rooms.Where(room => room.On == null).SelectMany(room => Taken(room, item)).Concat(doorways).Concat(placed)
                .Concat(roofs.Count == 0 ? [] : PlaceRoofs.Taken(roofs, item, ground, keys.Max(k => named[k].High.Y) * Largest(item))).ToList();
            var spots = PlaceScatter.Fill((JsonObject)item.Spec.DeepClone(), item.What, [.. keys.Select(k => (k, named[k].Low, named[k].High))], ground, taken,
                keys.ToDictionary(k => k, k => PropBounds.Feet(named[k].Recipe)));
            if (PropSettings.Number(item.Spec["count"]) is { } wanted && spots.Count < wanted)
                warnings.Add($"{item.What}: only {spots.Count} of {PropSettings.Plain(wanted)} fit. Give it more room, or less \"spacing\" or \"avoid\".");
            foreach (var spot in spots)
            {
                var piece = named[spot.Piece];
                V turn = new(0, spot.Turn, 0);
                Add(piece.Id, item.Word("name") ?? spot.Piece, spot.At, turn, spot.Scale, item.What);
                placed.Add(Solid.Of(piece.Low, piece.High, spot.At, turn, spot.Scale).Footprint);
            }
        }

        var views = new List<PlaceView>();
        foreach (var item in source.Items("views"))
        {
            if (views.Count == MostViews) throw new InvalidDataException($"The recipe has more than {MostViews} \"views\", which is the most the picture sheet has room for. Take some out.");
            V at = item.Point("at"), look = item.Point("look");
            if (V.Distance(at, look) < .01f) throw new InvalidDataException($"{item.What} looks at the spot it stands on. Move \"look\" to what it should show.");
            views.Add(new(item.Word("name") ?? $"View {views.Count + 1}", at, look));
        }

        if (instances.Count == 0 && ground == null) throw new InvalidDataException("There is nothing to build. Give the place \"rooms\", \"ground\" or something under \"place\".");
        var inUse = instances.Select(i => i.Piece).ToHashSet();
        foreach (var (key, piece) in named)
            if (!inUse.Contains(piece.Id)) warnings.Add($"Piece \"{key}\" is listed but not used, so it was left out.");
        var pieces = library.Pieces.Where(p => inUse.Contains(p.Id)).ToList();
        if (pieces.Count > MostPieces)
            throw new InvalidDataException($"The place uses {pieces.Count} different pieces, and {MostPieces} is the most one place can have. Rooms with the same height, wall and opening sizes share their pieces.");
        return new(place.Name, pieces, instances, ground, views, warnings) { Materials = (JsonObject)materials.DeepClone() };
    }

    // The place's own materials are checked here. A prop from the library brings its own.
    static void CheckMaterial(PlaceItem look)
    {
        string colour = look.Word("color") ?? "";
        if (!Regex.IsMatch(colour, "^#[0-9A-Fa-f]{6}$")) throw new InvalidDataException($"{look.What} color should be a colour like #B9BEC2.");
        look.Number("metal", 0, 1, 0);
        look.Number("rough", 0, 1, 0);
        look.Number("glow", 0, 100, 0);
        look.Number("clear", 0, .95, 0);
    }

    static JsonObject ReadPiece(string key, JsonObject spec, PlaceSource source, JsonObject materials, string? baseDir, string? recipeDir)
    {
        string what = $"Piece \"{key}\"";
        if (key.Trim().Length == 0) throw new InvalidDataException("A piece has an empty name. Give each piece under \"pieces\" a name.");
        if (!spec.ContainsKey("recipe"))
        {
            if (spec.ContainsKey("with")) throw new InvalidDataException($"{what} has \"with\", which changes the settings of a \"recipe\". Its own parts can use the place's settings instead.");
            PlaceRecipe.CheckParts(spec, what);
            try
            {
                // The formulas in its parts use the place's settings.
                var whole = Prop(key.Trim(), (JsonArray)spec["parts"]!.DeepClone(), materials);
                foreach (var part in (JsonArray)whole["parts"]!)
                    if (PropSettings.Text(part!["material"]) is { } used) source.Material(used, "One of its parts");
                return PropRecipe.Open(PropSettings.Resolve(whole, source.Values).ToJsonString()).Recipe;
            }
            catch (InvalidDataException e) { throw new InvalidDataException($"{what}: {e.Message}"); }
        }
        if (spec.ContainsKey("parts")) throw new InvalidDataException($"{what} has both \"recipe\" and \"parts\". Use one of them.");
        string name = new PlaceItem(spec, what).Word("recipe")!;
        string path;
        try { path = PropRecipe.FindPath(name, baseDir); }
        catch (FileNotFoundException) when (FindProp(name, null, recipeDir) is { } beside) { path = beside; }
        catch (FileNotFoundException e) { throw new InvalidDataException($"{what}: {e.Message}"); }
        try
        {
            var prop = PropRecipe.Open(File.ReadAllText(path));
            var asked = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var (called, node) in spec["with"] as JsonObject ?? [])
            {
                var setting = PropSettings.Named(prop.Settings, called);
                double value = PropSettings.Number(node) is { } number ? setting.Allow(number)
                    : PropSettings.Text(node) is { } text ? setting.Read(text) : throw new InvalidDataException($"{setting.Name} should be a number or the name of a choice.");
                if (!asked.TryAdd(setting.Name, value)) throw new InvalidDataException($"{setting.Name} is given twice.");
            }
            return PropSettings.Resolve(prop.Recipe, PropSettings.Values(prop.Settings, asked));
        }
        catch (InvalidDataException e) { throw new InvalidDataException($"{what} ({name}): {e.Message}"); }
    }

    static string? FindProp(string name, params string?[] folders)
    {
        foreach (string? folder in folders)
            try { if (folder != null) return PropRecipe.FindPath(name, folder); } catch (Exception e) when (e is FileNotFoundException or ArgumentException) { }
        return null;
    }

    // A prop recipe with these parts and only the materials they use.
    static JsonObject Prop(string name, JsonArray parts, JsonObject materials)
    {
        var used = parts.Select(p => PropSettings.Text(p!["material"])).ToHashSet();
        var looks = new JsonObject();
        foreach (var (key, look) in materials) if (used.Contains(key)) looks[key] = look!.DeepClone();
        return new() { ["format"] = PropRecipe.NewFormat, ["name"] = name, ["materials"] = looks, ["parts"] = parts };
    }

    // The pieces of one place. An id becomes a file name and a mesh name, so each has to be different.
    sealed class Library
    {
        public readonly List<PlacePiece> Pieces = [];
        readonly Dictionary<string, PlacePiece> alike = [];
        // The ground has a file of its own.
        readonly Dictionary<string, int> ids = new(StringComparer.OrdinalIgnoreCase) { ["ground"] = 1 };

        public PlacePiece Add(string id, JsonObject recipe, string role, string what)
        {
            (V Low, V High) size;
            try { size = PropBounds.Of(recipe); }
            catch (InvalidDataException e) { throw new InvalidDataException($"{what}: {e.Message}"); }
            var piece = new PlacePiece(Unique(ids, id, "-"), recipe, role, size.Low, size.High);
            Pieces.Add(piece);
            return piece;
        }

        // A module that is the same as an earlier one is that piece again.
        public PlacePiece Shared(string id, JsonObject recipe, string role, string what)
        {
            string key = role + recipe.ToJsonString();
            return alike.TryGetValue(key, out var piece) ? piece : alike[key] = Add(id, recipe, role, what);
        }
    }

    // The name itself the first time, then "name 2", "name 3".
    static string Unique(Dictionary<string, int> taken, string name, string between)
    {
        if (taken.TryAdd(name, 1)) return name;
        string made;
        do made = name + between + ++taken[name]; while (!taken.TryAdd(made, 1));
        return made;
    }

    // Lower-case letters, digits and dashes: safe in a file name on every system.
    internal static string Slug(string name)
    {
        string slug = Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        if (slug.Length > 48) slug = slug[..48].Trim('-');
        // Windows keeps these names for itself.
        return slug.Length == 0 || Regex.IsMatch(slug, "^(con|prn|aux|nul|com[0-9]|lpt[0-9])$") ? ("piece-" + slug).Trim('-') : slug;
    }

    // Tidies the last digits, which differ between computers, and never writes -0.
    static V Clean(V v) => new(Clean(v.X), Clean(v.Y), Clean(v.Z));
    static float Clean(float v) => (float)Math.Round((double)v, 5) + 0f;

    // ---------------------------------------------------------------- what stands where

    // A piece's bounding box where it stands: its centre, half its size and the way its sides point.
    internal readonly record struct Solid(V Centre, V Half, V X, V Y, V Z)
    {
        public static Solid Of(V low, V high, V at, V turn, float scale)
        {
            var q = Turned(turn);
            return new(at + V.Transform((low + high) / 2 * scale, q), (high - low) / 2 * scale, V.Transform(V.UnitX, q), V.Transform(V.UnitY, q), V.Transform(V.UnitZ, q));
        }

        float Reach(V along) => Half.X * MathF.Abs(V.Dot(X, along)) + Half.Y * MathF.Abs(V.Dot(Y, along)) + Half.Z * MathF.Abs(V.Dot(Z, along));

        // How far two boxes would have to move to come apart, or zero when they already are.
        public float Overlap(Solid other)
        {
            V between = other.Centre - Centre;
            float least = float.MaxValue;
            V[] mine = [X, Y, Z], theirs = [other.X, other.Y, other.Z];
            foreach (V axis in mine.Concat(theirs).Concat(mine.SelectMany(a => theirs.Select(b => V.Cross(a, b)))))
            {
                float length = axis.Length();
                if (length < 1e-3f) continue;
                V along = axis / length;
                least = MathF.Min(least, Reach(along) + other.Reach(along) - MathF.Abs(V.Dot(between, along)));
                if (least <= 0) return 0;
            }
            return least;
        }

        // The ground it covers. A piece that leans gets the upright box around it.
        public Footprint Footprint => MathF.Abs(Y.Y) > .9999f
            ? new(Centre.X, Centre.Z, Half.X, Half.Z, MathF.Atan2(-X.Z, X.X) * 180 / MathF.PI)
            : new(Centre.X, Centre.Z, Reach(V.UnitX), Reach(V.UnitZ), 0);
        public float Radius => Half.Length();
    }

    // The same turn as build_prop.py's turn_matrix: about x first, then y, then z.
    internal static Quaternion Turned(V degrees)
    {
        static Quaternion About(V axis, double turn)
        {
            double half = turn * Math.PI / 360;
            return new(axis * (float)Math.Sin(half), (float)Math.Cos(half));
        }
        return Quaternion.Normalize(About(V.UnitZ, degrees.Z) * About(V.UnitY, degrees.Y) * About(V.UnitX, degrees.X));
    }

    // The ground a room takes up for a scatter. One spread inside the room only keeps off its walls.
    static IEnumerable<Footprint> Taken(PlaceRooms.Room room, PlaceItem scatter)
    {
        var at = scatter.Numbers("at", 2, -10000, 10000, [0, 0]);
        // Without a size of its own a scatter covers the whole ground, which is never inside a room.
        var size = scatter.Has("size") ? scatter.Numbers("size", 2, 0, 10000) : [10000, 10000];
        bool inside = Math.Abs(at[0] - room.At.X) + size[0] / 2 <= room.HalfWidth + .001 && Math.Abs(at[1] - room.At.Z) + size[1] / 2 <= room.HalfDepth + .001;
        if (!inside) return [new(room.At.X, room.At.Z, room.HalfWidth, room.HalfDepth, 0)];
        return room.Modules.Where(m => m.Wall != null).Select(m =>
        {
            var (low, high) = PropBounds.Of(new JsonObject { ["parts"] = m.Parts.DeepClone() });
            return Solid.Of(low, high, m.At, new(0, m.Turn, 0), 1).Footprint;
        });
    }

    // The largest scale a scatter may give a piece. PlaceScatter explains one it can't use.
    static float Largest(PlaceItem scatter) =>
        (float)(PropSettings.Number(scatter.Spec["scale"] is JsonArray { Count: > 0 } range ? range[^1] : scatter.Spec["scale"]) ?? 1);

    static float Highest(Ground ground, PlaceRooms.Room room)
    {
        float highest = float.MinValue, wide = (float)room.Width / 2, deep = (float)room.Depth / 2;
        int nx = Math.Clamp((int)(room.Width / ground.Step) + 1, 2, 200), nz = Math.Clamp((int)(room.Depth / ground.Step) + 1, 2, 200);
        for (int i = 0; i <= nx; i++)
            for (int k = 0; k <= nz; k++)
            {
                float x = room.At.X - wide + 2 * wide * i / nx, z = room.At.Z - deep + 2 * deep * k / nz;
                if (ground.Contains(x, z)) highest = MathF.Max(highest, ground.HeightAt(x, z));
            }
        return highest;
    }

    // ---------------------------------------------------------------- building it

    // Builds a planned place in Blender and fills the output folder with the whole place, its pieces,
    // the picture sheet and the layout. The folder is only touched once everything is finished.
    public static PlaceReport Build(PlacePlan plan, string folder, string blender, string? baseDir = null, bool unreal = false, int panelWidth = 960, int panelHeight = 640) =>
        Build(plan, folder, unreal, panelWidth, panelHeight, settings =>
            BlenderBridge.Run(blender, BlenderBridge.Script("build_place.py", baseDir), settings, TimeSpan.FromMinutes(45)), baseDir);

    internal static PlaceReport Build(PlacePlan plan, string folder, bool unreal, int panelWidth, int panelHeight, Func<IEnumerable<string>, (int Code, List<string> Lines)> run, string? baseDir = null)
    {
        string stem = CheckOutput(folder, plan, unreal);
        string work = Path.Combine(Path.GetTempPath(), "arig-place-" + Guid.NewGuid().ToString("N"));
        string built = Path.Combine(work, "built"), report = Path.Combine(work, "report.json"), views = Path.Combine(work, "views"), planned = Path.Combine(work, "plan.json");
        Directory.CreateDirectory(built);
        try
        {
            File.WriteAllText(planned, plan.ToJson().ToJsonString());
            // Blender works under a plain name, since a folder called -x would read as an option.
            var (code, lines) = run(["--plan", planned, "--out", built, "--name", "place", "--views", views,
                "--panel", panelWidth.ToString(CultureInfo.InvariantCulture), panelHeight.ToString(CultureInfo.InvariantCulture),
                "--report", report, .. unreal ? ["--unreal"] : Array.Empty<string>()]);
            BlenderBridge.Expect(code, lines, report, "place");
            var made = JsonSerializer.Deserialize<PlaceReport>(File.ReadAllText(report), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? throw new InvalidDataException("Blender's report was empty.");

            string whole = Path.Combine(built, stem + ".glb"), blenders = Path.Combine(built, "place.glb");
            // Only Blender knows how many lighter versions each piece has, so their names could not be checked before.
            var targets = Targets(stem, plan, unreal, made);
            Refuse(targets, folder, stem);
            foreach (string file in PieceFiles(plan).Concat(LodFiles(plan, made)).Prepend("place.glb"))
                if (!File.Exists(Path.Combine(built, file))) throw new InvalidOperationException($"Blender finished without saving {file}. Nothing was changed; try again.");
            if (whole != blenders) File.Move(blenders, whole);

            (int[], int, int) Picture(string name) => Png.Read(File.ReadAllBytes(Path.Combine(views, name + ".png")));
            var (sheet, w, h) = Compose(Picture("overview"), Picture("plan"), [.. Enumerable.Range(1, plan.LowerFloors).Select(n => ($"FLOOR {n} FROM THE BOTTOM", Picture($"floor{n}"))), .. plan.Views.Select((v, i) => (v.Name, Picture($"view{i + 1}")))]);
            Scene.Write(Path.Combine(built, stem + "-sheet.png"), Png.Write(sheet, w, h));
            var layout = Layout(plan, made, id => MeshIn(Path.Combine(built, PieceFile(id))), targets.Concat(Kept(folder)).Distinct());
            // Preserve identity across rebuilds and folder renames, independently of the recipe name.
            string previous = Path.Combine(folder, LayoutFile);
            string? savedId = File.Exists(previous) ? JsonNode.Parse(File.ReadAllText(previous))?["placeId"]?.ToString() : null;
            layout["placeId"] = (Guid.TryParseExact(savedId, "N", out var placeId) && placeId != Guid.Empty ? placeId : Guid.NewGuid()).ToString("N");
            File.WriteAllText(Path.Combine(built, LayoutFile), layout.ToJsonString(new() { WriteIndented = true }));
            // Puts the pieces together in Unreal. It travels with the place, since it reads the layout next to it.
            if (unreal) File.Copy(BlenderBridge.InstalledScript("Unreal", InUnreal), Path.Combine(built, InUnreal));
            Install(built, folder, targets);
            return made;
        }
        finally { Remove(work); }
    }

    const string LayoutFile = "layout.json", InUnreal = "place_in_unreal.py";
    static string PieceFile(string id) => $"pieces/{id}.glb";

    static List<string> PieceFiles(PlacePlan plan) => [.. plan.Pieces.Select(p => PieceFile(p.Id)), .. plan.Ground == null ? Array.Empty<string>() : [PieceFile("ground")]];
    // The lighter versions Blender made. A name it could not have given would be written outside "pieces" or over a piece.
    static List<string> LodFiles(PlacePlan plan, PlaceReport made)
    {
        var taken = PieceFiles(plan).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var files = made.Pieces.SelectMany(p => p.Lods ?? []).Select(l => l.File).ToList();
        if (files.Find(f => !Regex.IsMatch(f, @"^pieces/[a-z0-9-]+\.glb\z") || !taken.Add(f)) is { } odd)
            throw new InvalidOperationException($"Blender's report gives a lighter version the name \"{odd}\", which can't be used. Nothing was changed.");
        return files;
    }
    // Every file a build leaves in the folder. The layout goes last, so it never lists a file that isn't there yet.
    // Without a report, the lighter versions are missing, since only Blender knows which there are.
    static List<string> Targets(string stem, PlacePlan plan, bool unreal, PlaceReport? made = null) =>
        [stem + ".glb", stem + "-sheet.png", .. unreal ? [InUnreal] : Array.Empty<string>(), .. PieceFiles(plan), .. made == null ? [] : LodFiles(plan, made), LayoutFile];

    // Refuses a folder the place can't go in, before any time is spent. Returns what to call its files.
    internal static string CheckOutput(string folder, PlacePlan plan, bool unreal)
    {
        string stem = Path.GetFileName(folder);
        if (stem.Length == 0) throw new InvalidDataException("Name a folder for the place, like this: build-place my-room as motel-room");
        if (File.Exists(folder)) throw new InvalidDataException($"The place needs a folder called {stem}, but there is a file with that name. Pick another with \"as\".");
        if (File.Exists(Path.Combine(folder, "pieces"))) throw new InvalidDataException($"{stem} has a file called \"pieces\", where the place needs a folder. Move it or pick another folder with \"as\".");
        Refuse(Targets(stem, plan, unreal), folder, stem);
        return stem;
    }

    // Only files an earlier build made may be replaced. Anything else there is someone's own work.
    static void Refuse(List<string> targets, string folder, string stem)
    {
        var ours = ReadLayout(folder).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (targets.Find(file => !ours.Contains(file) && Path.Exists(Path.Combine(folder, file))) is { } theirs)
            throw new InvalidDataException($"{stem} already has a file called {theirs} that aRigStudio did not make for this place. Move it, or pick another folder with \"as\".");
    }

    // What an earlier build made under another name, before the folder was renamed. It stays, and stays listed.
    static IEnumerable<string> Kept(string folder) =>
        ReadLayout(folder).Where(f => !f.StartsWith("pieces/") && f != InUnreal && File.Exists(Path.Combine(folder, f)));

    // The files an earlier build left in a folder, as its layout.json lists them.
    static List<string> ReadLayout(string folder)
    {
        string path = Path.Combine(folder, LayoutFile);
        if (!File.Exists(path)) return [];
        JsonObject? old = null;
        try { old = JsonNode.Parse(File.ReadAllText(path), null, new JsonDocumentOptions { AllowDuplicateProperties = false }) as JsonObject; } catch (JsonException) { }
        if (PropSettings.Text(old?["format"]) != LayoutFormat)
            throw new InvalidDataException($"{Path.GetFileName(folder)} already has a layout.json that aRigStudio did not write. Move it or pick another folder with \"as\".");
        var files = (old!["files"] as JsonArray ?? []).Select(PropSettings.Text).OfType<string>().ToList();
        // Only names in this folder count, so an edited layout can never point somewhere else.
        return [.. files.Where(f => Regex.IsMatch(f, @"^(pieces/[a-z0-9-]+\.glb|[^/\\:]+)\z"))];
    }

    // Swaps the finished files into place, and removes pieces only the earlier build had. If one can't
    // be replaced, say because a program has it open, everything goes back to how it was.
    internal static void Install(string built, string folder, IReadOnlyList<string> files)
    {
        // A folder that was renamed still has the whole place under its old name, which is left alone. The
        // Unreal script goes, or it would place new pieces that were built without collision.
        var stale = ReadLayout(folder).Where(f => f.StartsWith("pieces/") || f == InUnreal).Except(files, StringComparer.OrdinalIgnoreCase).ToList();
        bool fresh = !Directory.Exists(folder);
        Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
        // Next to the output, so the last step is only renames on the same drive.
        string stage = folder + "." + Guid.NewGuid().ToString("N") + ".tmp", next = Path.Combine(stage, "new"), before = Path.Combine(stage, "old");
        var moved = new List<(string Path, string? Old)>();
        // The stage holds the earlier files until the swap is done or undone, so it is only removed then.
        bool settled = true;
        try
        {
            foreach (string file in files)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(next, file))!);
                File.Copy(Path.Combine(built, file), Path.Combine(next, file));
            }
            Directory.CreateDirectory(Path.Combine(before, "pieces"));
            Directory.CreateDirectory(Path.Combine(folder, "pieces"));
            settled = false;
            foreach (string file in files.Concat(stale))
            {
                string to = Path.Combine(folder, file), old = Path.Combine(before, file);
                bool had = File.Exists(to);
                if (had) File.Move(to, old);
                moved.Add((to, had ? old : null));
                if (File.Exists(Path.Combine(next, file))) File.Move(Path.Combine(next, file), to);
            }
            settled = true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try
            {
                foreach (var (path, old) in Enumerable.Reverse(moved))
                {
                    if (File.Exists(path)) File.Delete(path);
                    if (old != null) File.Move(old, path);
                }
            }
            catch (Exception stuck) when (stuck is IOException or UnauthorizedAccessException)
            {
                throw new IOException($"Could not save the place in {Path.GetFileName(folder)} or put all its earlier files back. The missing ones are safe in {before}. ({stuck.Message})");
            }
            settled = true;
            if (fresh) Remove(folder);
            throw new IOException($"Could not save the place in {Path.GetFileName(folder)}, so it was left as it was. Close any program that has its files open. ({e.Message})");
        }
        finally { if (settled) Remove(stage); }
    }

    static void Remove(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // ---------------------------------------------------------------- the layout file

    // What a saved piece calls its mesh, read from the file so the layout is never wrong about it.
    // Collision shapes and the see-through half of a piece are meshes too, but not the main one.
    static string MeshIn(string path)
    {
        var file = File.ReadAllBytes(path);
        int length = file.Length < 20 ? 0 : BitConverter.ToInt32(file, 12);
        if (length <= 0 || length > file.Length - 20) throw new InvalidDataException($"Blender saved a damaged file for {Path.GetFileName(path)}. Try again.");
        var names = (JsonNode.Parse(file.AsSpan(20, length))?["meshes"] as JsonArray ?? []).Select(m => PropSettings.Text(m?["name"]) ?? "").Where(n => !n.StartsWith("UCX_")).ToList();
        return names.Where(n => !names.Any(other => other + "_glass" == n)).FirstOrDefault() ?? throw new InvalidDataException($"Blender saved {Path.GetFileName(path)} without a mesh. Try again.");
    }

    // Where every piece goes, for putting the place together from its separate files in an engine.
    internal static JsonObject Layout(PlacePlan plan, PlaceReport made, Func<string, string> mesh, IEnumerable<string> files)
    {
        var sizes = made.Pieces.ToDictionary(p => p.Id);
        return new()
        {
            ["format"] = LayoutFormat,
            ["name"] = plan.Name,
            ["units"] = "metres, Y up, front +Z",
            ["pieces"] = new JsonArray([.. plan.Pieces.Select(p =>
            {
                var size = sizes.GetValueOrDefault(p.Id) ?? throw new InvalidOperationException($"Blender's report leaves out piece \"{p.Id}\".");
                var piece = new JsonObject
                {
                    ["id"] = p.Id, ["file"] = PieceFile(p.Id), ["mesh"] = mesh(p.Id),
                    ["low"] = new JsonArray([.. size.Low.Select(v => (JsonNode)v)]), ["high"] = new JsonArray([.. size.High.Select(v => (JsonNode)v)]),
                    ["collision"] = size.Collision
                };
                if (size.SeeThrough is { Length: > 0 } clear) piece["seeThrough"] = new JsonArray([.. clear.Select(m => (JsonNode)m)]);
                if (size.Lods is { Length: > 0 } lods)
                    piece["lods"] = new JsonArray([.. lods.Select(l => new JsonObject { ["file"] = l.File, ["triangles"] = l.Triangles, ["error"] = l.Error, ["screen"] = l.Screen })]);
                return piece;
            })]),
            ["instances"] = new JsonArray([.. plan.Instances.Select(i =>
            {
                var q = Turned(i.Turn);
                return new JsonObject
                {
                    ["piece"] = i.Piece, ["name"] = i.Name, ["at"] = PlacePlan.Point(i.At), ["turn"] = PlacePlan.Point(i.Turn),
                    ["quaternion"] = new JsonArray([.. new[] { q.X, q.Y, q.Z, q.W }.Select(v => (JsonNode)(Math.Round((double)v, 6) + 0.0))]), ["scale"] = i.Scale
                };
            })]),
            ["ground"] = plan.Ground == null ? null : new JsonObject { ["file"] = PieceFile("ground") },
            // What this build may replace next time.
            ["files"] = new JsonArray([.. files.Select(f => (JsonNode)f)])
        };
    }

    // ---------------------------------------------------------------- the picture sheet

    // The overview with the plan beside it, and the eye-level views in a row below, on the same
    // backdrop as a prop's turnaround sheet. Pictures are only ever made smaller, never larger.
    internal static (int[] rgb, int w, int h) Compose((int[] pixels, int w, int h) overview, (int[] pixels, int w, int h) plan, (string Name, (int[] pixels, int w, int h) Picture)[] views)
    {
        const int bar = PropBuilder.Label;
        int side = Math.Max(1, overview.w * 2 / 3), w = overview.w + side, top = overview.h + bar;
        int each = views.Length == 0 ? 0 : w / views.Length;
        int below = views.Length == 0 ? 0 : bar + views.Max(v => Fit(v.Picture, each, overview.h).h);
        int h = top + below;
        var sheet = new int[w * h];
        Panel("OVERVIEW", overview, 0, 0, overview.w, top);
        Panel("PLAN FROM ABOVE", plan, overview.w, 0, side, top);
        for (int i = 0; i < views.Length; i++) Panel(views[i].Name, views[i].Picture, i * each, top, i == views.Length - 1 ? w - i * each : each, below);
        return (sheet, w, h);

        void Panel(string label, (int[] pixels, int w, int h) picture, int left, int above, int pw, int ph)
        {
            var (pixels, iw, ih) = Shrink(picture, Fit(picture, pw, ph - bar));
            int px = (pw - iw) / 2, py = bar + (ph - bar - ih) / 2;
            for (int y = 0; y < ph; y++)
            {
                int c = 37 + (int)(15f * y / ph), back = (c << 16) + ((c + 4) << 8) + c + 13;
                for (int x = 0; x < pw; x++)
                {
                    bool on = x >= px && x < px + iw && y >= py && y < py + ih;
                    int p = on ? pixels[(y - py) * iw + x - px] : 0;
                    sheet[(above + y) * w + left + x] = on ? PropBuilder.Mix(back, p, (p >>> 24) & 255) : back;
                }
            }
            var strip = new int[pw * bar];
            for (int y = 0; y < bar; y++) Array.Copy(sheet, (above + y) * w + left, strip, y * pw, pw);
            Letters.Draw(strip, pw, label, 12, 10, 2, 0xdfe6f2);
            for (int y = 0; y < bar; y++) Array.Copy(strip, y * pw, sheet, (above + y) * w + left, pw);
            if (left > 0) for (int y = 0; y < ph; y++) sheet[(above + y) * w + left] = 0x161623;
            if (above > 0) Array.Fill(sheet, 0x161623, above * w + left, pw);
        }

        static (int w, int h) Fit((int[] pixels, int w, int h) picture, int wide, int tall)
        {
            double scale = Math.Min(1, Math.Min(wide / (double)picture.w, tall / (double)picture.h));
            return (Math.Max(1, (int)Math.Round(picture.w * scale)), Math.Max(1, (int)Math.Round(picture.h * scale)));
        }
    }

    // Each new pixel is the average of the ones it covers, so thin lines stay smooth.
    static (int[] pixels, int w, int h) Shrink((int[] pixels, int w, int h) from, (int w, int h) to)
    {
        if (to == (from.w, from.h)) return from;
        var made = new int[to.w * to.h];
        for (int y = 0; y < to.h; y++)
            for (int x = 0; x < to.w; x++)
            {
                double x0 = (double)x * from.w / to.w, x1 = (x + 1.0) * from.w / to.w, y0 = (double)y * from.h / to.h, y1 = (y + 1.0) * from.h / to.h;
                double all = 0, a = 0, r = 0, g = 0, b = 0;
                for (int v = (int)y0; v < from.h && v < y1; v++)
                    for (int u = (int)x0; u < from.w && u < x1; u++)
                    {
                        double share = (Math.Min(x1, u + 1) - Math.Max(x0, u)) * (Math.Min(y1, v + 1) - Math.Max(y0, v));
                        int p = from.pixels[v * from.w + u];
                        double solid = share * ((p >>> 24) & 255);
                        all += share; a += solid; r += solid * ((p >> 16) & 255); g += solid * ((p >> 8) & 255); b += solid * (p & 255);
                    }
                int Channel(double sum) => a <= 0 ? 0 : Math.Clamp((int)Math.Round(sum / a), 0, 255);
                made[y * to.w + x] = Math.Clamp((int)Math.Round(a / all), 0, 255) << 24 | Channel(r) << 16 | Channel(g) << 8 | Channel(b);
            }
        return (made, to.w, to.h);
    }
}
