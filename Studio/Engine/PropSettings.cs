using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Studio;

// One adjustable setting of a prop recipe: a slider from Low to High, in whole steps when Step is
// set, or a pick from named Choices. Every value is a number the recipe's formulas can use.
public sealed record PropSetting(string Name, string Label, double Default, double Low, double High, int? Step, (string Name, double Value)[] Choices)
{
    public bool IsChoice => Choices.Length > 0;

    // The value as people read it: a choice's name, or a short number.
    public string Show(double value)
    {
        if (IsChoice)
            foreach (var c in Choices) if (c.Value == value) return c.Name;
        return PropSettings.Plain(value);
    }

    // Reads what someone asked for, such as "1.2" or the name of a choice.
    public double Read(string text)
    {
        text = text.Trim().Trim('"').TrimEnd(',');
        foreach (var c in Choices) if (Session.Same(c.Name, text)) return c.Value;
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v)) return Allow(v);
        throw new InvalidDataException(IsChoice ? $"{Name} can be {Range()}, not \"{text}\"." : $"{Name} should be a number, not \"{text}\". It goes from {Range()}.");
    }

    // Refuses a value the recipe was not made for, so a prop never comes out broken.
    public double Allow(double v)
    {
        if (IsChoice ? Choices.Any(c => c.Value == v) : v >= Low && v <= High && (Step is not { } step || (v - Low) % step == 0)) return v;
        throw new InvalidDataException(IsChoice ? $"{Name} can be {Range()}, not {PropSettings.Plain(v)}." : $"{Name} goes from {Range()}, so it can't be {PropSettings.Plain(v)}.");
    }

    public string Range() => IsChoice ? string.Join(", ", Choices.Select(c => c.Name))
        : $"{PropSettings.Plain(Low)} to {PropSettings.Plain(High)}" + (Step is not { } step ? "" : step == 1 ? " in whole numbers" : $" in steps of {step}");
}

// The adjustable settings of "aRigStudio prop 2" recipes. A number in a part or a material can be a
// short formula such as "=width / 2 - 0.02". Everything is worked out here, so Blender is handed a
// plain recipe with only numbers in it. Formulas do arithmetic and nothing else; no code is run.
public static class PropSettings
{
    static readonly string[] Functions = ["min", "max", "round"];
    // Fields that hold words. A sign may well say "=", so these are never read as formulas.
    static readonly string[] Words = ["name", "shape", "text", "material", "axis", "mirror", "collision", "color", "note", "about"];
    // Fields that count things, where 2.5 would quietly lose its half.
    static readonly string[] Counts = ["count", "sides", "bevelSegments"];

    internal static string Plain(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);
    internal static string? Text(JsonNode? node) => node is JsonValue v && v.TryGetValue(out string? s) ? s.Trim() : null;
    internal static double? Number(JsonNode? node) =>
        node is JsonValue v && v.GetValueKind() == JsonValueKind.Number && v.TryGetValue(out double d) && double.IsFinite(d) ? d : null;

    // The settings a recipe lists, checked, in its own order. Most recipes have none.
    public static List<PropSetting> Read(JsonObject recipe)
    {
        var found = new List<PropSetting>();
        if (!recipe.ContainsKey("settings")) return found;
        if (recipe["settings"] is not JsonArray list) throw new InvalidDataException("\"settings\" should be a list in [ ].");
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i] is not JsonObject item) throw new InvalidDataException($"Setting {i + 1} should be a group in {{ }}.");
            string name = Text(item["name"]) ?? "";
            if (name.Length == 0 || !char.IsAsciiLetter(name[0]) || !name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
                throw new InvalidDataException($"Setting {i + 1} needs a one-word \"name\" of letters and digits, such as \"width\".");
            string what = $"Setting \"{name}\"";
            if (Functions.Any(f => Session.Same(f, name))) throw new InvalidDataException($"{what} can't use that name, because formulas use it already. Pick another.");
            if (found.Any(s => Session.Same(s.Name, name))) throw new InvalidDataException($"{what} is listed twice.");
            string label = Text(item["label"]) is { Length: > 0 } l ? l : name;
            double start = Number(item["default"]) ?? throw new InvalidDataException($"{what} needs a \"default\" number to start at.");
            PropSetting setting;
            if (item.ContainsKey("choices"))
            {
                var choices = new List<(string, double)>();
                if (item["choices"] is not JsonObject { Count: > 1 } named)
                    throw new InvalidDataException($"{what}: \"choices\" should name at least two numbers, like {{ \"Single\": 1, \"Double\": 2 }}.");
                foreach (var (key, node) in named)
                {
                    double value = Number(node) ?? throw new InvalidDataException($"{what}: the choice \"{key}\" should be a number.");
                    if (key.Trim().Length == 0 || choices.Any(c => Session.Same(c.Item1, key) || c.Item2 == value))
                        throw new InvalidDataException($"{what}: every choice needs its own name and its own number.");
                    choices.Add((key.Trim(), value));
                }
                if (!choices.Any(c => c.Item2 == start)) throw new InvalidDataException($"{what} starts at {Plain(start)}, which is not one of its choices.");
                setting = new(name, label, start, choices.Min(c => c.Item2), choices.Max(c => c.Item2), null, [.. choices]);
            }
            else
            {
                double low = Number(item["low"]) ?? throw new InvalidDataException($"{what} needs a \"low\" number, the smallest it can be.");
                double high = Number(item["high"]) ?? throw new InvalidDataException($"{what} needs a \"high\" number, the largest it can be.");
                if (low >= high) throw new InvalidDataException($"{what}: \"low\" should be smaller than \"high\".");
                int? step = null;
                if (item.ContainsKey("step"))
                {
                    double s = Number(item["step"]) ?? 0;
                    if (s < 1 || s > 1000 || s % 1 != 0) throw new InvalidDataException($"{what}: \"step\" should be a whole number, such as 1. Leave it out for a smooth slider.");
                    if (low % 1 != 0 || high % 1 != 0 || (high - low) % s != 0)
                        throw new InvalidDataException($"{what} moves in steps of {Plain(s)}, so \"low\" and \"high\" should be whole numbers that many steps apart.");
                    step = (int)s;
                }
                setting = new(name, label, start, low, high, step, []);
                try { setting.Allow(start); }
                catch (InvalidDataException) { throw new InvalidDataException($"{what} starts at {Plain(start)}, but it goes from {setting.Range()}."); }
            }
            found.Add(setting);
        }
        return found;
    }

    // Every setting's value: the ones asked for, checked, and the recipe's own for the rest.
    public static Dictionary<string, double> Values(IReadOnlyList<PropSetting> settings, IReadOnlyDictionary<string, double>? asked = null)
    {
        var values = settings.ToDictionary(s => s.Name, s => s.Default, StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in asked ?? new Dictionary<string, double>())
        {
            var setting = Named(settings, name);
            values[setting.Name] = setting.Allow(value);
        }
        return values;
    }

    public static PropSetting Named(IReadOnlyList<PropSetting> settings, string name) =>
        settings.FirstOrDefault(s => Session.Same(s.Name, name)) ?? throw new InvalidDataException(settings.Count == 0
            ? $"This recipe has no settings, so \"{name}\" can't be changed."
            : $"This recipe has no setting called \"{name}\". Its settings: {string.Join(", ", settings.Select(s => s.Name))}.");

    // The recipe with every formula worked out and switched-off parts left out: what Blender builds.
    public static JsonObject Resolve(JsonObject recipe, IReadOnlyDictionary<string, double> values)
    {
        var plain = (JsonObject)recipe.DeepClone();
        plain.Remove("settings");
        if (plain["materials"] is JsonObject materials)
            foreach (var (name, node) in materials.ToList()) WorkOut(node, $"Material \"{name}\"", "", values);
        if (plain["parts"] is JsonArray parts)
        {
            Keep(parts, i => PartName(parts[i], i), values);
            if (parts.Count == 0) throw new InvalidDataException("These settings switch off every part, so there is nothing to build.");
        }
        return plain;
    }

    // Where a recipe uses a formula or "when", which older recipes can't, or null when nowhere.
    internal static string? FirstFormula(JsonObject recipe)
    {
        static string? Look(JsonNode? node, string what)
        {
            if (Text(node) is { } text) return text.StartsWith('=') ? what + " uses a formula" : null;
            if (node is JsonArray list) return list.Select(n => Look(n, what)).FirstOrDefault(x => x != null);
            if (node is not JsonObject group) return null;
            return group.ContainsKey("when") ? what + " uses \"when\"" : group.Where(p => !Words.Contains(p.Key)).Select(p => Look(p.Value, what)).FirstOrDefault(x => x != null);
        }
        return (recipe["materials"] as JsonObject)?.Select(m => Look(m.Value, $"Material \"{m.Key}\"")).FirstOrDefault(x => x != null)
            ?? (recipe["parts"] as JsonArray)?.Select((p, i) => Look(p, PartName(p, i))).FirstOrDefault(x => x != null);
    }

    internal static string PartName(JsonNode? part, int i) =>
        part is JsonObject o && Text(o["name"]) is { Length: > 0 } called ? $"Part \"{called}\"" : $"Part {i + 1}";

    // Works out a list of parts or cuts, dropping those whose "when" comes to zero or less.
    static void Keep(JsonArray list, Func<int, string> name, IReadOnlyDictionary<string, double> values)
    {
        var labels = Enumerable.Range(0, list.Count).Select(name).ToArray();
        for (int i = list.Count - 1; i >= 0; i--)
        {
            if (list[i] is not JsonObject item) continue;
            if (item.ContainsKey("when"))
            {
                double on = Text(item["when"]) is { } formula ? Formula(formula, $"{labels[i]} when", values)
                    : Number(item["when"]) ?? throw new InvalidDataException($"{labels[i]} when should be a formula such as \"=shelves - 1\". The part is built when it comes to more than zero.");
                if (on <= 0) { list.RemoveAt(i); continue; }
                item.Remove("when");
            }
            WorkOut(item, labels[i], "", values);
        }
    }

    static void WorkOut(JsonNode? node, string what, string field, IReadOnlyDictionary<string, double> values)
    {
        if (node is JsonObject group)
            foreach (var (key, child) in group.ToList())
            {
                if (Words.Contains(key)) continue;
                string at = field.Length == 0 ? key : field + " " + key;
                if (key == "cuts" && child is JsonArray cuts) { Keep(cuts, i => $"{what} cut {i + 1}", values); continue; }
                if (Text(child) is { } text) group[key] = Formula(text, $"{what} {at}", values);
                else WorkOut(child, what, at, values);
                if (Counts.Contains(key) && Number(group[key]) is { } count && count % 1 != 0)
                    throw new InvalidDataException($"{what} {at} comes to {Plain(count)}, but it has to be a whole number. Use round( ) in its formula.");
            }
        else if (node is JsonArray list)
            for (int i = 0; i < list.Count; i++)
                if (Text(list[i]) is { } text) list[i] = Formula(text, $"{what} {field}", values);
                else WorkOut(list[i], what, field, values);
    }

    internal static double Formula(string text, string what, IReadOnlyDictionary<string, double> values)
    {
        if (!text.StartsWith('=')) throw new InvalidDataException($"{what} is \"{text}\", but it should be a number, or a formula starting with =.");
        try
        {
            // Trims the tail that decimals pick up, so 0.1 + 0.2 is 0.3 and a count stays whole.
            double v = Math.Round(new Sum(text[1..], values).Work(), 7);
            return v == 0 ? 0 : v;
        }
        catch (FormatException e) { throw new InvalidDataException($"{what} has a formula that can't be worked out: \"{text}\". {e.Message}"); }
    }

    // Works out arithmetic: numbers, setting names, + - * /, brackets, min( ), max( ) and round( ).
    sealed class Sum(string text, IReadOnlyDictionary<string, double> values)
    {
        int at, depth;

        public double Work()
        {
            if (text.Length > 300) throw new FormatException("It is too long.");
            double v = Add();
            if (Next() != '\0') throw new FormatException($"\"{text[at]}\" is not expected there.");
            return v;
        }

        char Next()
        {
            while (at < text.Length && char.IsWhiteSpace(text[at])) at++;
            return at < text.Length ? text[at] : '\0';
        }

        bool Take(char c)
        {
            if (Next() != c) return false;
            at++;
            return true;
        }

        static double Sane(double v) => double.IsFinite(v) ? v : throw new FormatException("The answer is too large.");

        double Add()
        {
            double v = Times();
            while (true)
                if (Take('+')) v = Sane(v + Times());
                else if (Take('-')) v = Sane(v - Times());
                else return v;
        }

        double Times()
        {
            double v = One();
            while (true)
                if (Take('*')) v = Sane(v * One());
                else if (Take('/'))
                {
                    double by = One();
                    if (by == 0) throw new FormatException("It divides by zero.");
                    v = Sane(v / by);
                }
                else return v;
        }

        double One()
        {
            if (++depth > 60) throw new FormatException("It has too many brackets inside each other.");
            try
            {
                if (Take('-')) return -One();
                if (Take('('))
                {
                    double v = Add();
                    if (!Take(')')) throw new FormatException("A closing bracket is missing.");
                    return v;
                }
                int start = Next() == '\0' ? throw new FormatException("It stops too early.") : at;
                if (char.IsAsciiDigit(text[at]) || text[at] == '.')
                {
                    while (at < text.Length && (char.IsAsciiDigit(text[at]) || text[at] == '.')) at++;
                    return double.TryParse(text[start..at], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double v)
                        ? Sane(v) : throw new FormatException($"\"{text[start..at]}\" is not a number.");
                }
                while (at < text.Length && (char.IsAsciiLetterOrDigit(text[at]) || text[at] == '_')) at++;
                if (at == start) throw new FormatException($"\"{text[at]}\" is not expected there.");
                string name = text[start..at];
                if (Take('(')) return Call(name);
                return values.TryGetValue(name, out double value) ? value
                    : throw new FormatException($"There is no setting called \"{name}\"." + (values.Count == 0 ? "" : $" Settings: {string.Join(", ", values.Keys)}."));
            }
            finally { depth--; }
        }

        double Call(string name)
        {
            if (!Functions.Contains(name)) throw new FormatException($"\"{name}\" is not something a formula can do. It knows {string.Join(", ", Functions)}.");
            var given = new List<double> { Add() };
            while (Take(',')) given.Add(Add());
            if (!Take(')')) throw new FormatException("A closing bracket is missing.");
            if (name == "round") return given.Count == 1 ? Math.Round(given[0], MidpointRounding.AwayFromZero) : throw new FormatException("round( ) takes one number.");
            if (given.Count < 2) throw new FormatException($"{name}( ) needs at least two numbers with a comma between them.");
            return name == "min" ? given.Min() : given.Max();
        }
    }
}
