using System.Globalization;

namespace Studio;

// "build-place my-room" builds a place recipe in Blender and fills a folder next to the instructions
// with the whole place, its separate pieces, a picture sheet and a layout file. "place-settings"
// lists the recipes or one recipe's settings. The scene being edited is left alone.
public sealed partial class Session
{
    partial void RunPlaceCommand(string[] w, string rest, ref bool handled)
    {
        if (Same(w[0], "place-settings"))
        {
            handled = true;
            if (w.Length > 1) DescribePlace(rest); else ListPlaces();
            return;
        }
        if (!Same(w[0], "build-place")) return;
        handled = true;
        if (w.Length < 2) throw Problem("Write it like this: build-place my-room   (or: build-place my-room for unreal as motel-room)");
        w = TakeUnreal(w, name => FoundPlace(name, Folder), out bool unreal);
        const string example = "build-place my-room with width=5";
        var (name, changes, output) = ReadBuild(w, example);
        if (output.EndsWith(".glb", StringComparison.OrdinalIgnoreCase)) output = output[..^4];
        output = output.Trim().Trim('"').TrimEnd('/', '\\');
        // "." or ".." would scatter the files through a folder that holds other work.
        if (output.Length == 0 || output.Split('/', '\\')[^1].Trim('.', ' ').Length == 0)
            throw Problem("Name a folder for the place, like this: build-place my-room as motel-room");

        // Everything that can be wrong with the recipe is explained even where Blender is missing.
        string path = PlaceRecipe.FindPath(name, Folder);
        var place = PlaceRecipe.Open(File.ReadAllText(path));
        var asked = ReadChanges(place, changes, example);
        var plan = PlaceBuilder.Plan(place, asked, Folder, Path.GetDirectoryName(path));
        string folder = OutputPath(output);
        OutputPath(Path.Combine(folder, "pieces"));
        OutputPath(Path.Combine(folder, "layout.json"));
        PlaceBuilder.CheckOutput(folder, plan, unreal);
        string blender = BlenderBridge.Find() ?? throw Problem(BlenderBridge.Missing.Replace("props", "places"));
        foreach (string warning in plan.Warnings) Say("Check: " + warning);

        var made = PlaceBuilder.Build(plan, folder, blender, Folder, unreal);
        foreach (string note in made.Notes ?? []) Say("Check: " + note);
        string size = string.Join(" x ", made.Size.Select(s => s.ToString("0.##", CultureInfo.InvariantCulture)));
        string changed = asked.Count == 0 ? "" : " with " + string.Join(", ", asked.Select(a => $"{a.Key} {PropSettings.Named(place.Settings, a.Key).Show(a.Value)}"));
        string stem = Path.GetFileName(folder);
        Say($"Built \"{plan.Name}\"{changed} in Blender {made.Blender}: {Counted(plan)}, {made.Triangles.ToString("N0", CultureInfo.InvariantCulture)} triangles, " +
            $"{size} m (wide x tall x deep). Saved in the folder {output}: {stem}.glb, the separate pieces{(unreal ? " with collision for Unreal" : "")}{Lighter(made)}, the picture sheet {stem}-sheet.png and layout.json.{(unreal ? " Run place_in_unreal.py from that folder inside Unreal to put the place in a level." : "")}");
    }

    static bool FoundPlace(string name, string folder)
    {
        try { PlaceRecipe.FindPath(name, folder); return true; }
        catch (FileNotFoundException) { return false; }
    }

    static string Counted(PlacePlan plan)
    {
        static string Many(int n, string one, string more) => $"{n.ToString("N0", CultureInfo.InvariantCulture)} {(n == 1 ? one : more)}";
        return $"{Many(plan.Pieces.Count, "different piece", "different pieces")} used {Many(plan.Instances.Count, "time", "times")}{(plan.Ground == null ? "" : ", and ground")}";
    }

    // Detailed pieces also come lighter, for far away.
    static string Lighter(PlaceReport made)
    {
        int pieces = made.Pieces.Count(p => p.Lods is { Length: > 0 });
        return pieces == 0 ? "" : $" and lighter versions of {pieces} of them for far away";
    }

    void ListPlaces()
    {
        var paths = PlaceRecipe.Library(Folder);
        if (paths.Count == 0) { Say("There are no place recipes here yet. They live in the places folder."); return; }
        Say($"Place recipes ({paths.Count}). \"place-settings NAME\" shows what can be adjusted.");
        foreach (string path in paths)
        {
            string name = Path.GetFileNameWithoutExtension(path);
            try
            {
                var place = PlaceRecipe.Open(File.ReadAllText(path));
                Say($"  {name}: {place.Name}. " + (place.Settings.Count == 0 ? "No settings." : $"Settings: {string.Join(", ", place.Settings.Select(s => s.Name))}."));
            }
            // One bad file should not hide the others.
            catch (InvalidDataException e) { Say($"  {name}: can't be read. {e.Message}"); }
        }
    }

    void DescribePlace(string name)
    {
        string path = PlaceRecipe.FindPath(name, Folder), file = Path.GetFileNameWithoutExtension(path);
        var place = PlaceRecipe.Open(File.ReadAllText(path));
        var plan = PlaceBuilder.Plan(place, null, Folder, Path.GetDirectoryName(path));
        Say($"\"{place.Name}\": {Counted(plan)}{(place.Settings.Count == 0 ? "" : " at its starting settings")}.");
        foreach (string warning in plan.Warnings) Say("Check: " + warning);
        if (place.Settings.Count == 0) { Say($"It has no settings. Build it with: build-place {file}"); return; }
        foreach (var s in place.Settings) Say($"  {s.Name}: {s.Label}. {(s.IsChoice ? "Choose from" : "From")} {s.Range()}. Starts at {s.Show(s.Default)}.");
        var first = place.Settings[0];
        Say($"Build it with: build-place {file} with {first.Name}={first.Show(first.High).Replace(" ", "")}");
    }
}
