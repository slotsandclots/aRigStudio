using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Studio;

// The link to a separately installed Blender (Docs/DesignPlan.md, "Props, worlds and Blender").
// aRigStudio never includes Blender: it starts the copy the user installed, with no window, hands
// it one of the scripts in the Blender folder and a recipe, and reads back the files it writes.
// Nothing else in the editor depends on this, so characters work without Blender.
public static class BlenderBridge
{
    // Set this to blender.exe (or the Blender program on a Mac or Linux) to pick a copy by hand.
    public const string Setting = "ARIGSTUDIO_BLENDER";
    public const string Missing = "Blender is not installed, so props can't be built yet. Install Blender 4.2 or newer from blender.org " +
        "(it is free), or set ARIGSTUDIO_BLENDER to where blender.exe is. Characters work without it.";

    // The Blender to use, or null when none is installed.
    public static string? Find() => Find(Environment.GetEnvironmentVariable(Setting), Places());

    internal static string? Find(string? chosen, IEnumerable<string> places)
    {
        if (!string.IsNullOrWhiteSpace(chosen))
        {
            string path = chosen.Trim().Trim('"');
            if (!File.Exists(path))
                throw new InvalidOperationException($"{Setting} says Blender is at {path}, but there is no file there. Fix that setting or remove it.");
            return Path.GetFullPath(path);
        }
        return places.FirstOrDefault(File.Exists);
    }

    // Where Blender's installers put it, newest version first, then anything on the PATH.
    static IEnumerable<string> Places()
    {
        if (OperatingSystem.IsWindows())
        {
            foreach (var root in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.LocalApplicationData })
            {
                string folder = Environment.GetFolderPath(root);
                if (folder.Length == 0) continue;
                if (root == Environment.SpecialFolder.LocalApplicationData) folder = Path.Combine(folder, "Programs");
                foreach (string exe in Installed(Path.Combine(folder, "Blender Foundation"))) yield return exe;
            }
            string x86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            if (x86.Length > 0) yield return Path.Combine(x86, "Steam", "steamapps", "common", "Blender", "blender.exe");
        }
        else if (OperatingSystem.IsMacOS()) yield return "/Applications/Blender.app/Contents/MacOS/Blender";
        string name = OperatingSystem.IsWindows() ? "blender.exe" : "blender";
        foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            yield return Path.Combine(dir.Trim('"'), name);
    }

    // Blender's Windows installer makes one "Blender 5.2" folder per version.
    internal static IEnumerable<string> Installed(string foundation)
    {
        if (!Directory.Exists(foundation)) return [];
        return Directory.GetDirectories(foundation, "Blender*")
            .Select(dir => (dir, version: Version.TryParse(Path.GetFileName(dir)["Blender".Length..].Trim(), out var v) ? v : new Version(0, 0)))
            .OrderByDescending(x => x.version)
            .Select(x => Path.Combine(x.dir, "blender.exe"));
    }

    // Keep the optional argument for existing callers. Project folders never supply executable code.
    public static string Script(string name, string? baseDir = null)
    {
        if (name is not ("build_place.py" or "build_prop.py" or "edit_mesh.py" or "drape_cape.py"))
            throw new InvalidOperationException("Choose a Blender script bundled with aRigStudio.");
        if (name is "build_place.py" or "build_prop.py") InstalledScript("Blender", "collision.py");
        if (name == "build_place.py")
        {
            InstalledScript("Blender", "build_prop.py");
            InstalledScript("Blender", "lods.py");
        }
        return InstalledScript("Blender", name);
    }

    internal static string InstalledScript(string folder, string name)
    {
        string directory = Path.Combine(AppContext.BaseDirectory, folder);
        string path = Path.Combine(directory, name);
        if (!File.Exists(path) || File.GetAttributes(directory).HasFlag(FileAttributes.ReparsePoint) ||
            File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new FileNotFoundException($"Missing or linked {folder}/{name} in the aRigStudio installation. Reinstall aRigStudio.");
        return path;
    }

    // Explains what went wrong when Blender did not finish the job it was given.
    internal static void Expect(int code, List<string> lines, string report, string job)
    {
        string? problem = lines.FirstOrDefault(l => l.StartsWith("ARIG-ERROR: "))?["ARIG-ERROR: ".Length..];
        if (problem != null) throw new InvalidOperationException($"Blender could not build the {job}: " + problem);
        if (code != 0 || !File.Exists(report))
            throw new InvalidOperationException($"Blender stopped (code {code}). Its last words: " + string.Join(" | ", lines.Where(l => l.Trim().Length > 0).TakeLast(6)));
    }

    // Runs Blender with no window and returns its exit code and everything it printed.
    public static (int Code, List<string> Lines) Run(string blender, string script, IEnumerable<string> settings, TimeSpan timeout)
    {
        if (script != Script(Path.GetFileName(script)))
            throw new InvalidOperationException("Only installed aRigStudio scripts can run in Blender.");
        var start = new ProcessStartInfo(blender)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (string a in new[] { "--background", "--factory-startup", "-noaudio", "--python-exit-code", "3", "--python", script, "--" }.Concat(settings))
            start.ArgumentList.Add(a);
        var lines = new List<string>();
        using var process = new Process { StartInfo = start };
        void Keep(object _, DataReceivedEventArgs e) { if (e.Data != null) lock (lines) lines.Add(e.Data); }
        process.OutputDataReceived += Keep;
        process.ErrorDataReceived += Keep;
        try { process.Start(); }
        catch (System.ComponentModel.Win32Exception e) { throw new InvalidOperationException($"Blender at {blender} would not start: {e.Message}"); }
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        if (!process.WaitForExit(timeout))
        {
            try { process.Kill(true); } catch (InvalidOperationException) { }
            throw new InvalidOperationException($"Blender took longer than {timeout.TotalMinutes:0} minutes and was stopped.");
        }
        process.WaitForExit();
        lock (lines) return (process.ExitCode, [.. lines]);
    }
}

// Prop recipes (props/*.json, described in props/README.md): a prop built from simple parts that
// Blender bevels, cuts and joins. aRigStudio checks the outline here so a typing mistake is
// explained before Blender starts; the Blender script checks every value again as it builds.
// "aRigStudio prop 2" adds the newer shapes and adjustable settings (PropSettings.cs). Recipes that
// use them have to say so, because an aRigStudio from before them would build something else.
public static class PropRecipe
{
    public const string Format = "aRigStudio prop 1", NewFormat = "aRigStudio prop 2";
    public static readonly string[] Shapes = ["box", "cylinder", "text"], NewShapes = ["sphere", "cone", "spin", "sweep", "hull"];

    public static string FindPath(string nameOrPath, string? baseDir = null)
    {
        string trimmed = nameOrPath.Trim().Trim('"');
        if (trimmed.Length == 0) throw new InvalidOperationException("Name a prop recipe, such as: prop motel-ice-machine");
        string file = trimmed.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? trimmed : trimmed + ".json";
        var candidates = Path.IsPathRooted(trimmed) ? [trimmed, file]
            : CharacterRecipe.SearchRoots(baseDir).SelectMany(root => new[] { Path.Combine(root, file), Path.Combine(root, "props", file) });
        return candidates.Select(Path.GetFullPath).FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException($"Could not find the prop recipe \"{nameOrPath}\". Prop recipes live in the props folder.");
    }

    // The recipes an instruction can name without a folder, in the order FindPath looks for them.
    public static List<string> Library(string? baseDir = null)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return CharacterRecipe.SearchRoots(baseDir).Select(root => Path.Combine(root, "props")).Where(Directory.Exists)
            .SelectMany(folder => Directory.GetFiles(folder, "*.json").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            .Where(path => seen.Add(Path.GetFileName(path))).ToList();
    }

    // The prop's name and how many parts it has, or a plain explanation of what is wrong.
    public static (string Name, int Parts) Check(string json)
    {
        var plan = Open(json);
        return (plan.Name, ((JsonArray)plan.Recipe["parts"]!).Count);
    }

    // Reads and checks a recipe. Its formulas are tried with every setting at its starting value.
    public static PropPlan Open(string json)
    {
        var recipe = Parse(json, "prop recipe");
        string format = Text(recipe["format"]) ?? Format;
        if (format != Format && format != NewFormat) throw new InvalidDataException($"This recipe is \"{format}\"; this aRigStudio reads \"{Format}\" and \"{NewFormat}\".");
        bool newer = format == NewFormat;
        const string change = "which needs \"format\": \"" + NewFormat + "\" at the top of the recipe.";
        string name = Text(recipe["name"]) is { Length: > 0 } n ? n : throw new InvalidDataException("The prop recipe needs a \"name\", such as \"Motel ice machine\".");
        var materials = recipe["materials"] as JsonObject ?? [];
        if (recipe["parts"] is not JsonArray { Count: > 0 } parts) throw new InvalidDataException("The prop recipe needs a list of \"parts\".");
        for (int i = 0; i < parts.Count; i++)
        {
            if (parts[i] is not JsonObject part) throw new InvalidDataException($"Part {i + 1} should be a group in {{ }}.");
            string label = PropSettings.PartName(part, i);
            string shape = Text(part["shape"]) ?? "";
            if (!Shapes.Contains(shape) && !NewShapes.Contains(shape)) throw new InvalidDataException($"{label} has shape \"{shape}\". Shapes: {string.Join(", ", Shapes.Concat(NewShapes))}.");
            if (!newer)
                foreach (string used in (part["cuts"] as JsonArray ?? []).Select(cut => Text((cut as JsonObject)?["shape"]) ?? "").Prepend(shape))
                    if (NewShapes.Contains(used)) throw new InvalidDataException($"{label} has shape \"{used}\", {change}");
            if (Text(part["material"]) is { } material && !materials.ContainsKey(material))
                throw new InvalidDataException($"{label} uses material \"{material}\", which the recipe does not list under \"materials\".");
        }
        if (!newer)
        {
            foreach (var (called, node) in materials)
                if (node is JsonObject look && look.ContainsKey("clear")) throw new InvalidDataException($"Material \"{called}\" has \"clear\", {change}");
            if (recipe.ContainsKey("settings")) throw new InvalidDataException($"This recipe has \"settings\", {change}");
            if (PropSettings.FirstFormula(recipe) is { } where) throw new InvalidDataException($"{where}, {change}");
            return new(name, recipe, [], false);
        }
        var settings = PropSettings.Read(recipe);
        PropSettings.Resolve(recipe, PropSettings.Values(settings));
        return new(name, recipe, settings, true);
    }

    // Reads the text of a recipe of any kind. Place recipes (PlaceRecipe.cs) use this too.
    internal static JsonObject Parse(string json, string kind)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(json, null, new JsonDocumentOptions { AllowDuplicateProperties = false }); }
        catch (JsonException e) when (e.LineNumber == null || e.Message.Contains("uplicate"))
        {
            throw new InvalidDataException($"The {kind} gives the same field twice in one group. " + e.Message);
        }
        catch (JsonException e) { throw new InvalidDataException($"The {kind} is not valid JSON (line {e.LineNumber + 1}). Look for a missing comma or bracket there."); }
        return root as JsonObject ?? throw new InvalidDataException($"A {kind} should be one group in {{ }}.");
    }

    static string? Text(JsonNode? node) => node is JsonValue v && v.TryGetValue(out string? s) ? s.Trim() : null;
}

// A checked recipe and the settings it offers.
public sealed record PropPlan(string Name, JsonObject Recipe, List<PropSetting> Settings, bool Newer);

// What Blender reports about a prop it built.
public sealed record PropReport(string Name, string Blender, string? Renderer, int Points, int Triangles, float[] Size, string[] Materials, string[] Views);

public static class PropBuilder
{
    // The views Blender renders, in sheet order: the four sides on top at one shared scale,
    // then from above, from below and the two three-quarter views.
    public static readonly (string Name, string Label)[] Views =
    [
        ("front", "FRONT"), ("left", "LEFT SIDE"), ("back", "BACK"), ("right", "RIGHT SIDE"),
        ("above", "FROM ABOVE"), ("below", "FROM BELOW"), ("backthreequarter", "BACK THREE-QUARTER"), ("threequarter", "THREE-QUARTER")
    ];
    internal const int Label = 34;

    // Builds the prop in Blender, saves the GLB and a turnaround sheet, and returns Blender's report.
    // Settings that are not named keep the recipe's own values. With collision, the GLB also carries
    // the simple solid shapes that Unreal uses to stop a player.
    public static PropReport Build(string recipePath, string glbPath, string sheetPath, string blender, string? baseDir = null, int panelHeight = 720,
        IReadOnlyDictionary<string, double>? settings = null, bool collision = false)
    {
        var plan = PropRecipe.Open(File.ReadAllText(recipePath));
        var values = PropSettings.Values(plan.Settings, settings);
        int ph = Math.Clamp(panelHeight, 200, 2000), pw = ph * 3 / 5;
        string work = Path.Combine(Path.GetTempPath(), "arig-prop-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            string report = Path.Combine(work, "report.json"), views = Path.Combine(work, "views");
            // Blender gets a copy with the formulas worked out. Recipes without them go as they are.
            if (plan.Newer)
            {
                recipePath = Path.Combine(work, "recipe.json");
                File.WriteAllText(recipePath, PropSettings.Resolve(plan.Recipe, values).ToJsonString());
            }
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(glbPath))!);
            var (code, lines) = BlenderBridge.Run(blender, BlenderBridge.Script("build_prop.py", baseDir),
                ["--recipe", recipePath, "--glb", Path.GetFullPath(glbPath), "--views", views, "--report", report,
                 "--panel", pw.ToString(CultureInfo.InvariantCulture), (ph - Label).ToString(CultureInfo.InvariantCulture), .. collision ? ["--collision"] : Array.Empty<string>()],
                TimeSpan.FromMinutes(10));
            BlenderBridge.Expect(code, lines, report, "prop");
            var result = JsonSerializer.Deserialize<PropReport>(File.ReadAllText(report), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? throw new InvalidDataException("Blender's report was empty.");
            var (sheet, w, h) = Compose(Views.Select(v => Png.Read(File.ReadAllBytes(Path.Combine(views, v.Name + ".png")))).ToArray(), pw, ph);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(sheetPath))!);
            Scene.Write(sheetPath, Png.Write(sheet, w, h));
            return result;
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    // Lays Blender's pictures (with see-through backgrounds) on the same backdrop, labels and
    // dividers as a character's turnaround sheet.
    internal static (int[] rgb, int w, int h) Compose((int[] pixels, int w, int h)[] panels, int pw, int ph)
    {
        if (panels.Length != Views.Length) throw new ArgumentException("A sheet needs one picture per view.");
        int w = pw * 4, h = ph * 2;
        var sheet = new int[w * h];
        for (int i = 0; i < panels.Length; i++)
        {
            int left = i % 4 * pw, top = i / 4 * ph;
            var (pixels, iw, ih) = panels[i];
            for (int y = 0; y < ph; y++)
            {
                int c = 37 + (int)(15f * y / ph), back = (c << 16) + ((c + 4) << 8) + c + 13;
                for (int x = 0; x < pw; x++)
                {
                    int py = y - Label, colour = back;
                    if (py >= 0 && py < ih && x < iw)
                    {
                        int p = pixels[py * iw + x], a = (p >>> 24) & 255;
                        colour = Mix(back, p, a);
                    }
                    sheet[(top + y) * w + left + x] = colour;
                }
            }
            var label = new int[pw * Label];
            for (int y = 0; y < Label; y++) Array.Copy(sheet, (top + y) * w + left, label, y * pw, pw);
            Letters.Draw(label, pw, Views[i].Label, 12, 10, 2, 0xdfe6f2);
            for (int y = 0; y < Label; y++) Array.Copy(label, y * pw, sheet, (top + y) * w + left, pw);
            if (left > 0) for (int y = 0; y < ph; y++) sheet[(top + y) * w + left] = 0x161623;
            if (top > 0) Array.Fill(sheet, 0x161623, top * w + left, pw);
        }
        return (sheet, w, h);
    }

    internal static int Mix(int under, int over, int alpha)
    {
        int Channel(int shift) => (((under >> shift) & 255) * (255 - alpha) + ((over >> shift) & 255) * alpha + 127) / 255;
        return Channel(16) << 16 | Channel(8) << 8 | Channel(0);
    }
}
