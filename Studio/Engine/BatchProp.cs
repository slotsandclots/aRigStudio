using System.Globalization;
using System.Text.RegularExpressions;

namespace Studio;

// "build-prop motel-ice-machine" builds a prop recipe in Blender and saves its GLB and turnaround
// sheet next to the instructions. "with width=0.6 drawers=3" changes the recipe's settings, and
// "prop-settings" lists the recipes or one recipe's settings. "for unreal" adds collision to the GLB.
// The scene being edited is left alone.
public sealed partial class Session
{
    partial void RunPropCommand(string[] w, string rest, ref bool handled)
    {
        if (Same(w[0], "prop-settings"))
        {
            handled = true;
            if (w.Length > 1) DescribeProp(rest); else ListProps();
            return;
        }
        if (!Same(w[0], "build-prop")) return;
        handled = true;
        if (w.Length < 2) throw Problem("Write it like this: build-prop motel-ice-machine   (or: build-prop motel-ice-machine as lobby-ice)");
        w = TakeUnreal(w, name => FoundProp(name, Folder), out bool unreal);
        var (name, changes, output) = ReadBuild(w, "build-prop bedside-table with width=0.6");
        if (output.EndsWith(".glb", StringComparison.OrdinalIgnoreCase)) output = output[..^4];

        string recipe = PropRecipe.FindPath(name, Folder);
        // A wrong setting is explained even where Blender is missing.
        var plan = PropRecipe.Open(File.ReadAllText(recipe));
        var asked = ReadChanges(plan, changes);
        var values = PropSettings.Values(plan.Settings, asked);
        PropSettings.Resolve(plan.Recipe, values);
        string blender = BlenderBridge.Find() ?? throw Problem(BlenderBridge.Missing);
        string glb = output + ".glb", sheet = output + "-sheet.png";
        var made = PropBuilder.Build(recipe, OutputPath(glb), OutputPath(sheet), blender, Folder, settings: values, collision: unreal);
        string size = string.Join(" x ", made.Size.Select(s => s.ToString("0.##", CultureInfo.InvariantCulture)));
        string changed = asked.Count == 0 ? "" : " with " + string.Join(", ", asked.Select(a => $"{a.Key} {PropSettings.Named(plan.Settings, a.Key).Show(a.Value)}"));
        Say($"Built \"{made.Name}\"{changed} in Blender {made.Blender}: {made.Points.ToString("N0", CultureInfo.InvariantCulture)} points, {made.Triangles.ToString("N0", CultureInfo.InvariantCulture)} triangles, " +
            $"{size} m (wide x tall x deep), {made.Materials.Length} materials{(unreal ? ", with collision for Unreal" : "")}. Saved {glb} and its turnaround sheet {sheet}.");
    }

    static bool FoundProp(string name, string folder)
    {
        try { PropRecipe.FindPath(name, folder); return true; }
        catch (FileNotFoundException) { return false; }
    }

    // Takes "for unreal" out of a build instruction. It counts at the end or right before "as" or
    // "with", and not when a recipe is really called that, since a file name may hold the words too.
    internal static string[] TakeUnreal(string[] w, Func<string, bool> exists, out bool unreal)
    {
        static bool Is(string word, string wanted) => word.Equals(wanted, StringComparison.OrdinalIgnoreCase);
        unreal = false;
        for (int i = w.Length - 2; i > 1; i--)
        {
            if (!Is(w[i], "for") || !Is(w[i + 1], "unreal")) continue;
            if (i + 2 < w.Length && !Is(w[i + 2], "as") && !StartsSettings(w, i + 2)) continue;
            bool inName = !w.Take(i).Where((word, k) => k > 1 && (Is(word, "as") || StartsSettings(w, k))).Any();
            if (inName && exists(string.Join(' ', w[1..(i + 2)]))) continue;
            unreal = true;
            return [.. w[..i], .. w[(i + 2)..]];
        }
        // "as room for unreal engine" would do the same.
        int named = Array.FindIndex(w, 1, word => Is(word, "as"));
        for (int i = named + 1; named > 0 && i < w.Length - 2; i++)
            if (Is(w[i], "for") && Is(w[i + 1], "unreal"))
                throw Problem($"Write \"for unreal\" with nothing after it, such as: {w[0]} {w[1]} for unreal as my-name");
        // A misspelt one would quietly become part of the file name and leave collision out.
        if (w.Length > 3 && Is(w[^2], "for") && !exists(string.Join(' ', w[1..])))
        {
            string engine = w[^1].ToLowerInvariant();
            if (engine.StartsWith("unr") || engine.StartsWith("une") || engine.StartsWith("unity") || engine is "ue" or "ue4" or "ue5" or "urneal")
                throw Problem($"\"for {w[^1]}\" is not something {w[0]} can do. Write \"for unreal\" to add collision for Unreal, or leave it out for other programs.");
        }
        return w;
    }

    // "with" only starts the settings when a name=value follows it, since a file name may hold the word too.
    static bool StartsSettings(string[] w, int i) => Same(w[i], "with") &&
        (i + 1 < w.Length && w[i + 1].Contains('=') || i + 2 < w.Length && w[i + 2].StartsWith('='));

    // "NAME with a=1 b=2 as OUTPUT", with the last two parts in either order or left out.
    internal static (string Name, string Changes, string Output) ReadBuild(string[] w, string example)
    {
        string changes = "";
        int with = Array.FindIndex(w, 1, word => Same(word, "with"));
        while (with > 0 && !StartsSettings(w, with))
            with = with + 1 < w.Length ? Array.FindIndex(w, with + 1, word => Same(word, "with")) : -1;
        if (with > 0)
        {
            if (with == 1) throw Problem($"Name the {(Same(w[0], "build-place") ? "place" : "prop")} first, like this: {example}");
            int end = Array.FindIndex(w, with + 1, word => Same(word, "as"));
            if (end < 0) end = w.Length;
            changes = string.Join(' ', w[(with + 1)..end]);
            w = [.. w[..with], .. w[end..]];
        }
        else if (Same(w[^1], "with")) throw Problem($"Say what to change after \"with\", like this: {example}");
        int split = Array.FindLastIndex(w, word => Same(word, "as"));
        if (split > 1 && split < w.Length - 1)
            return (string.Join(' ', w[1..split]), changes, string.Join(' ', w[(split + 1)..]));
        string name = string.Join(' ', w.Skip(1));
        return (name, changes, Path.GetFileNameWithoutExtension(name.Trim('"')));
    }

    // "width=1.2 size=Extra large shelves = 4": a value runs up to the next name=.
    internal static Dictionary<string, double> ReadChanges(PropPlan plan, string text, string example = "build-prop bedside-table with width=0.6 drawers=3")
    {
        var asked = new Dictionary<string, double>();
        if (text.Length == 0) return asked;
        var found = Regex.Matches(text, @"([A-Za-z][\w-]*)\s*=\s*([^=]*?)(?=\s+[A-Za-z][\w-]*\s*=|$)");
        if (found.Count == 0 || found[0].Index > 0 || found.Sum(m => m.Value.Length) + found.Count - 1 != text.Length)
            throw Problem($"Could not read \"{text}\". Write each setting as name=value, like this: {example}");
        foreach (Match m in found)
        {
            var setting = PropSettings.Named(plan.Settings, m.Groups[1].Value);
            if (m.Groups[2].Length == 0) throw Problem($"Give {setting.Name} a value, like this: {setting.Name}={setting.Show(setting.Default).Replace(" ", "")}");
            if (!asked.TryAdd(setting.Name, setting.Read(m.Groups[2].Value))) throw Problem($"{setting.Name} is given twice.");
        }
        return asked;
    }

    void ListProps()
    {
        var paths = PropRecipe.Library(Folder);
        if (paths.Count == 0) throw Problem("There are no prop recipes here. They live in the props folder.");
        Say($"Prop recipes ({paths.Count}). \"prop-settings NAME\" shows what can be adjusted.");
        foreach (string path in paths)
        {
            string name = Path.GetFileNameWithoutExtension(path);
            try
            {
                var plan = PropRecipe.Open(File.ReadAllText(path));
                Say($"  {name}: {plan.Name}. " + (plan.Settings.Count == 0 ? "No settings." : $"Settings: {string.Join(", ", plan.Settings.Select(s => s.Name))}."));
            }
            // One bad file should not hide the others.
            catch (InvalidDataException e) { Say($"  {name}: can't be read. {e.Message}"); }
        }
    }

    void DescribeProp(string name)
    {
        string path = PropRecipe.FindPath(name, Folder), file = Path.GetFileNameWithoutExtension(path);
        var plan = PropRecipe.Open(File.ReadAllText(path));
        if (plan.Settings.Count == 0) { Say($"\"{plan.Name}\" has no settings. Build it with: build-prop {file}"); return; }
        Say($"Settings of \"{plan.Name}\":");
        foreach (var s in plan.Settings) Say($"  {s.Name}: {s.Label}. {(s.IsChoice ? "Choose from" : "From")} {s.Range()}. Starts at {s.Show(s.Default)}.");
        var first = plan.Settings[0];
        Say($"Build it with: build-prop {file} with {first.Name}={first.Show(first.High).Replace(" ", "")}");
    }
}
