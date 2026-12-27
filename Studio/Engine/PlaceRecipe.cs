using System.Runtime.CompilerServices;

namespace Studio;

// Place recipes (places/*.json, described in places/README.md): a room, a street or a clearing put
// together from reusable pieces. This file finds and reads them and checks every field, so a typing
// mistake is explained before Blender starts. PlaceBuilder.cs turns the result into a plan.
//
// A place shares its settings and formulas with "aRigStudio prop 2" recipes (PropSettings.cs).
// Unlike a prop, a field it does not know is an error: in a file this long, a misspelt "onGround"
// that is quietly skipped is much harder to find than one that is refused.
public static class PlaceRecipe
{
    public const string Format = "aRigStudio place 1";
    public static readonly string[] Walls = ["front", "back", "left", "right"];

    // The fields each kind of item may have.
    static readonly Dictionary<string, string[]> Fields = new()
    {
        ["place"] = ["format", "name", "about", "settings", "materials", "pieces", "rooms", "stairs", "roofs", "ground", "place", "scatter", "views"],
        ["material"] = ["color", "metal", "rough", "glow", "clear"],
        ["piece"] = ["recipe", "with", "parts", "when"],
        ["room"] = ["name", "on", "at", "size", "height", "wall", "module", "walls", "floor", "ceiling", "openings", "holes", "skip", "when"],
        ["opening"] = ["wall", "kind", "at", "width", "height", "sill", "glass", "when"],
        ["hole"] = ["in", "at", "size", "when"],
        ["stairs"] = ["name", "at", "turn", "width", "from", "to", "height", "steps", "tread", "landing", "material", "under", "rail", "guard", "when"],
        ["roof"] = ["name", "over", "at", "size", "kind", "pitch", "overhang", "thick", "ridge", "low", "material", "gable", "when"],
        ["ground"] = ["size", "at", "step", "material", "hills", "hillSize", "seed", "flat", "paths", "when"],
        ["flat"] = ["at", "size", "height", "blend", "when"],
        ["path"] = ["points", "width", "material", "blend", "when"],
        ["item"] = ["piece", "name", "on", "at", "turn", "scale", "onGround", "repeat", "when"],
        ["repeat"] = ["count", "step"],
        ["scatter"] = ["name", "pieces", "count", "seed", "at", "size", "spacing", "scale", "turn", "avoid", "maxSlope", "offPaths", "when"],
        ["view"] = ["name", "at", "look", "when"],
    };
    // What a part of an inline piece may have, whatever its shape, and what each shape adds.
    static readonly string[] PartFields = ["name", "shape", "material", "at", "turn", "bevel", "bevelSegments", "repeat", "mirror", "cuts", "collision", "when", "note", "about"];
    static readonly string[] CutFields = ["name", "shape", "at", "turn", "repeat", "mirror", "when", "note", "about"];
    static readonly Dictionary<string, string[]> ShapeFields = new()
    {
        ["box"] = ["size"],
        ["cylinder"] = ["radius", "length", "axis", "sides"],
        ["text"] = ["text", "size", "depth"],
        ["sphere"] = ["radius", "sides"],
        ["cone"] = ["radius", "topRadius", "length", "axis", "sides"],
        ["spin"] = ["profile", "smooth", "loop", "axis", "sides"],
        ["sweep"] = ["path", "radius", "size", "smooth", "loop", "bend", "sides"],
        ["hull"] = ["points"],
    };
    // Fields that hold words, which are never read as formulas.
    static readonly string[] Words = ["format", "name", "about", "color", "recipe", "piece", "pieces", "walls", "floor", "ceiling", "skip", "kind", "glass", "material",
        "on", "in", "from", "to", "landing", "under", "rail", "guard", "over", "ridge", "low", "gable"];

    public static string FindPath(string nameOrPath, string? baseDir = null)
    {
        string trimmed = nameOrPath.Trim().Trim('"');
        if (trimmed.Length == 0) throw new InvalidOperationException("Name a place recipe, such as: build-place my-room");
        string file = trimmed.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? trimmed : trimmed + ".json";
        var candidates = Path.IsPathRooted(trimmed) ? [trimmed, file]
            : CharacterRecipe.SearchRoots(baseDir).SelectMany(root => new[] { Path.Combine(root, file), Path.Combine(root, "places", file) });
        return candidates.Select(Path.GetFullPath).FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException($"Could not find the place recipe \"{nameOrPath}\". Place recipes live in the places folder.");
    }

    // The recipes an instruction can name without a folder, in the order FindPath looks for them.
    public static List<string> Library(string? baseDir = null)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return CharacterRecipe.SearchRoots(baseDir).Select(root => Path.Combine(root, "places")).Where(Directory.Exists)
            .SelectMany(folder => Directory.GetFiles(folder, "*.json").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            .Where(path => seen.Add(Path.GetFileName(path))).ToList();
    }

    // Reads a recipe's outline and settings. PlaceBuilder.Plan checks everything else, because most
    // of it depends on the settings' values.
    public static PropPlan Open(string json)
    {
        var recipe = PropRecipe.Parse(json, "place recipe");
        string format = PropSettings.Text(recipe["format"]) ?? "";
        if (format != Format)
            throw new InvalidDataException(format.Length == 0 ? $"The place recipe needs \"format\": \"{Format}\" at the top."
                : $"This recipe is \"{format}\"; a place needs \"{Format}\"." + (format.StartsWith("aRigStudio prop") ? " Build a prop with build-prop." : ""));
        CheckFields(recipe, "place", "The place recipe");
        string name = PropSettings.Text(recipe["name"]) is { Length: > 0 } n ? n : throw new InvalidDataException("The place recipe needs a \"name\", such as \"Motel room\".");
        return new(name, recipe, PropSettings.Read(recipe), true);
    }

    // The recipe with every field name checked, every formula worked out and every switched-off item
    // left out. Items are labelled first, so "Place 3" is still the third one in the file.
    internal static PlaceSource Resolve(JsonObject recipe, IReadOnlyDictionary<string, double> values)
    {
        var plain = (JsonObject)recipe.DeepClone();
        var labels = new ConditionalWeakTable<JsonObject, string>();
        var off = new HashSet<string>();
        CheckFields(plain, "place", "The place recipe");
        plain.Remove("settings");

        foreach (var (name, node) in Group(plain, "materials"))
            Item(node, "material", $"Material \"{name}\"");
        foreach (var (name, node) in Group(plain, "pieces").ToList())
            if (!Item(node, "piece", $"Piece \"{name}\"")) { off.Add(name); ((JsonObject)plain["pieces"]!).Remove(name); }
        List<string> Names() => [.. (plain["rooms"] as JsonArray ?? []).Select(r => PropSettings.Text((r as JsonObject)?["name"])).OfType<string>()];
        var listed = Names();
        Each(plain, "rooms", "", (_, i, item) => Named("Room", item, i), "room", (room, what) =>
        {
            Each(room, "openings", what, (owner, i, item) => $"{owner} opening {i + 1}" + (PropSettings.Text(item["kind"]) is { Length: > 0 } kind ? $" ({kind})" : ""), "opening");
            Each(room, "holes", what, (owner, i, _) => $"{owner} hole {i + 1}", "hole");
        });
        Each(plain, "stairs", "", (_, i, item) => Named("Stairs", item, i), "stairs");
        Each(plain, "roofs", "", (_, i, item) => Named("Roof", item, i), "roof");
        if (plain.ContainsKey("ground"))
        {
            if (!Item(plain["ground"], "ground", "Ground")) plain.Remove("ground");
            else
            {
                var ground = (JsonObject)plain["ground"]!;
                Each(ground, "flat", "Ground", (_, i, _) => $"Ground flat {i + 1}", "flat");
                Each(ground, "paths", "Ground", (_, i, _) => $"Ground path {i + 1}", "path");
            }
        }
        Each(plain, "place", "", (_, i, item) => PropSettings.Text(item["name"]) is { Length: > 0 } called ? $"Placed piece \"{called}\""
            : PropSettings.Text(item["piece"]) is { Length: > 0 } piece ? $"Placed piece {i + 1} (\"{piece}\")" : $"Placed piece {i + 1}", "item");
        Each(plain, "scatter", "", (_, i, item) => Named("Scatter", item, i), "scatter");
        Each(plain, "views", "", (_, i, item) => Named("View", item, i), "view");
        return new(plain, labels, off, values) { RoomsOff = [.. listed.Except(Names())] };

        // Checks one item and works out its own numbers. False means its "when" switches it off.
        bool Item(JsonNode? node, string kind, string what)
        {
            if (node is not JsonObject item) throw new InvalidDataException($"{what} should be a group in {{ }}.");
            CheckFields(item, kind, what);
            labels.Add(item, what);
            if (item.ContainsKey("when"))
            {
                double on = PropSettings.Text(item["when"]) is { } formula ? PropSettings.Formula(formula, $"{what} when", values)
                    : PropSettings.Number(item["when"]) ?? throw new InvalidDataException($"{what} when should be a formula such as \"=shelves - 1\". It is built when that comes to more than zero.");
                item.Remove("when");
                if (on <= 0) return false;
            }
            foreach (var (key, child) in item.ToList())
            {
                // These hold items of their own, or parts, which PropSettings works out.
                if (key is "openings" or "holes" or "flat" or "paths" or "parts" || Words.Contains(key)) continue;
                if (key == "repeat" && child is JsonObject repeat) CheckFields(repeat, "repeat", $"{what} repeat");
                if (key == "with" && child is not JsonObject) throw new InvalidDataException($"{what}: \"with\" should be a group such as {{ \"width\": 0.6 }}.");
                WorkOut(item, key, $"{what} {key}");
            }
            return true;
        }

        void WorkOut(JsonObject group, string key, string what)
        {
            if (PropSettings.Text(group[key]) is { } text) { if (text.StartsWith('=')) group[key] = PropSettings.Formula(text, what, values); }
            else if (group[key] is JsonObject inner) foreach (string k in inner.Select(p => p.Key).ToList()) WorkOut(inner, k, $"{what} {k}");
            else if (group[key] is JsonArray list) WorkOutList(list, what);
        }

        void WorkOutList(JsonArray list, string what)
        {
            for (int i = 0; i < list.Count; i++)
                if (PropSettings.Text(list[i]) is { } text) { if (text.StartsWith('=')) list[i] = PropSettings.Formula(text, what, values); }
                else if (list[i] is JsonArray inner) WorkOutList(inner, what);
        }

        void Each(JsonObject owner, string key, string ownerName, Func<string, int, JsonObject, string> label, string kind, Action<JsonObject, string>? then = null)
        {
            if (!owner.ContainsKey(key)) return;
            string field = ownerName.Length == 0 ? $"\"{key}\"" : $"{ownerName} \"{key}\"";
            if (owner[key] is not JsonArray list) throw new InvalidDataException($"{field} should be a list in [ ].");
            var keep = new List<JsonNode?>();
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] is not JsonObject item) throw new InvalidDataException($"{field} item {i + 1} should be a group in {{ }}.");
                string what = label(ownerName, i, item);
                // A roof can name a room, so say when one is only switched off.
                if (!Item(item, kind, what)) { if (kind == "room") off.Add(what); continue; }
                then?.Invoke(item, what);
                keep.Add(item);
            }
            for (int i = list.Count - 1; i >= 0; i--) if (!keep.Contains(list[i])) list.RemoveAt(i);
        }
    }

    static string Named(string kind, JsonObject item, int i) =>
        PropSettings.Text(item["name"]) is { Length: > 0 } called ? $"{kind} \"{called}\"" : $"{kind} {i + 1}";

    static JsonObject Group(JsonObject recipe, string key) =>
        !recipe.ContainsKey(key) ? [] : recipe[key] as JsonObject ?? throw new InvalidDataException($"\"{key}\" should be a group in {{ }}, with a name for each.");

    static void CheckFields(JsonObject item, string kind, string what) => CheckFields(item, Fields[kind], what);

    static void CheckFields(JsonObject item, IEnumerable<string> allowed, string what)
    {
        foreach (var (key, _) in item)
            if (!allowed.Contains(key))
                throw new InvalidDataException($"{what} has \"{key}\", which is not something it can have. It can have: {string.Join(", ", allowed)}.");
    }

    // Field names in an inline piece's parts. Library props are not held to this, because recipes
    // written before places existed may carry notes of their own.
    internal static void CheckParts(JsonObject piece, string what)
    {
        if (piece["parts"] is not JsonArray { Count: > 0 } parts) throw new InvalidDataException($"{what} needs either \"recipe\", the name of a prop, or a list of \"parts\".");
        for (int i = 0; i < parts.Count; i++)
        {
            string part = $"{what} {char.ToLowerInvariant(PropSettings.PartName(parts[i], i)[0])}{PropSettings.PartName(parts[i], i)[1..]}";
            Shape(parts[i], PartFields, part);
            var cuts = (parts[i] as JsonObject)?["cuts"];
            if (cuts is JsonArray list) for (int k = 0; k < list.Count; k++) Shape(list[k], CutFields, $"{part} cut {k + 1}");
            else if (cuts != null) throw new InvalidDataException($"{part}: \"cuts\" should be a list in [ ].");
        }

        static void Shape(JsonNode? node, string[] common, string what)
        {
            if (node is not JsonObject item) throw new InvalidDataException($"{what} should be a group in {{ }}.");
            string shape = PropSettings.Text(item["shape"]) ?? "";
            bool cut = common == CutFields;
            var shapes = ShapeFields.Keys.Where(s => !cut || s != "text").ToArray();
            if (!shapes.Contains(shape)) throw new InvalidDataException($"{what} has shape \"{shape}\". Shapes: {string.Join(", ", shapes)}.");
            CheckFields(item, common.Concat(ShapeFields[shape]), $"{what}, a {shape},");
            if (item["repeat"] is JsonObject repeat) CheckFields(repeat, "repeat", $"{what} repeat");
        }
    }
}

// A place recipe with its formulas worked out, and what to call each item in a message.
internal sealed record PlaceSource(JsonObject Recipe, ConditionalWeakTable<JsonObject, string> Labels, HashSet<string> SwitchedOff, IReadOnlyDictionary<string, double> Values)
{
    // The names of rooms that their "when" switches off.
    public HashSet<string> RoomsOff { get; init; } = [];
    public IEnumerable<PlaceItem> Items(string key) => Items(Recipe, key);
    public IEnumerable<PlaceItem> Items(JsonObject owner, string key) =>
        (owner[key] as JsonArray ?? []).Select(node => new PlaceItem((JsonObject)node!, Labels.TryGetValue((JsonObject)node!, out var what) ? what : key));

    // A material that has to be on the recipe's list.
    public string Material(string name, string what) => Recipe["materials"] is JsonObject all && all.ContainsKey(name) ? name
        : throw new InvalidDataException($"{what} uses material \"{name}\", which the recipe does not list under \"materials\".");
}

// One item of a place recipe, read a field at a time with its range checked.
internal sealed record PlaceItem(JsonObject Spec, string What)
{
    static string Plain(double v) => PropSettings.Plain(v);
    static string Shown(JsonNode? node) => node?.ToJsonString() ?? "null";
    public bool Has(string key) => Spec.ContainsKey(key);

    public double Number(string key, double low, double high, double? start = null)
    {
        if (!Has(key)) return start ?? throw new InvalidDataException($"{What} needs \"{key}\", a number from {Plain(low)} to {Plain(high)}.");
        double v = PropSettings.Number(Spec[key]) ?? throw new InvalidDataException($"{What} {key} should be a number, or a formula starting with =, not {Shown(Spec[key])}.");
        return v >= low && v <= high ? v : throw new InvalidDataException($"{What} {key} is {Plain(v)}, but it has to be from {Plain(low)} to {Plain(high)}.");
    }

    public double[] Numbers(string key, int count, double low, double high, double[]? start = null)
    {
        string example = count == 2 ? "two numbers like [4, 5]" : "three numbers like [1, 0, -2]";
        if (!Has(key)) return start ?? throw new InvalidDataException($"{What} needs \"{key}\", {example}.");
        if (Spec[key] is not JsonArray list || list.Count != count || list.Any(n => PropSettings.Number(n) == null)) throw new InvalidDataException($"{What} {key} should be {example}, not {Shown(Spec[key])}.");
        var found = list.Select(n => PropSettings.Number(n)!.Value).ToArray();
        foreach (double v in found)
            if (v < low || v > high) throw new InvalidDataException($"{What} {key} has {Plain(v)} in it, but each number has to be from {Plain(low)} to {Plain(high)}.");
        return found;
    }

    public V Point(string key, V? start = null)
    {
        var v = Numbers(key, 3, -10000, 10000, start is { } s ? [s.X, s.Y, s.Z] : null);
        return new((float)v[0], (float)v[1], (float)v[2]);
    }

    public string? Word(string key)
    {
        if (!Has(key)) return null;
        return PropSettings.Text(Spec[key]) is { Length: > 0 } text ? text : throw new InvalidDataException($"{What} {key} should be a word in quotes, not {Shown(Spec[key])}.");
    }

    public bool Flag(string key) => !Has(key) ? false
        : Spec[key] is JsonValue v && v.TryGetValue(out bool on) ? on : throw new InvalidDataException($"{What} {key} can be true or false, not {Shown(Spec[key])}.");

    public string OneOf(string key, string[] choices)
    {
        string? word = Has(key) ? PropSettings.Text(Spec[key]) : null;
        return word != null && choices.Contains(word) ? word
            : throw new InvalidDataException(Has(key) ? $"{What} {key} can be {string.Join(", ", choices)}, not {Shown(Spec[key])}." : $"{What} needs \"{key}\": {string.Join(", ", choices)}.");
    }

    public string[] WordList(string key)
    {
        if (!Has(key)) return [];
        if (Spec[key] is not JsonArray list || list.Any(n => PropSettings.Text(n) is not { Length: > 0 })) throw new InvalidDataException($"{What} {key} should be a list of words like [\"{(PropSettings.Text(Spec[key]) is { Length: > 0 } one ? one : key == "skip" ? "left" : "rock")}\"], not {Shown(Spec[key])}.");
        return [.. list.Select(n => PropSettings.Text(n)!)];
    }
}
