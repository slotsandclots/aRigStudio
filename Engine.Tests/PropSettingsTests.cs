using System.Text.Json.Nodes;

namespace Studio.Tests;

// Adjustable prop recipes (Studio/Engine/PropSettings.cs) and the instructions that use them.
// All but the last test run without Blender.
public class PropSettingsTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "arig-" + Guid.NewGuid().ToString("N"));
    public PropSettingsTests() => Directory.CreateDirectory(folder);
    public void Dispose() => Directory.Delete(folder, true);

    const string Settings = """
        [ { "name": "width", "label": "Width", "default": 1.2, "low": 0.6, "high": 2 },
          { "name": "shelves", "label": "Shelves", "default": 3, "low": 0, "high": 6, "step": 1 },
          { "name": "size", "label": "Size", "default": 1, "choices": { "Small": 1, "Extra large": 2.5 } } ]
        """;

    static string Recipe(string part, string settings = Settings, string format = PropRecipe.NewFormat) => $$"""
        { "format": "{{format}}", "name": "Shelf", "settings": {{settings}}, "materials": { "oak": { "color": "#AA8855" } },
          "parts": [ { "name": "Side", "shape": "box", "size": [1, 1, 1], "material": "oak" }, {{part}} ] }
        """;

    static JsonObject Built(string json, params (string, double)[] asked)
    {
        var plan = PropRecipe.Open(json);
        return PropSettings.Resolve(plan.Recipe, PropSettings.Values(plan.Settings, asked.ToDictionary(a => a.Item1, a => a.Item2)));
    }

    static string Refused(string json) => Assert.Throws<InvalidDataException>(() => PropRecipe.Open(json)).Message;

    [Theory]
    [InlineData("=width", 1.2)]
    [InlineData("=width / 2 - 0.02", .58)]
    [InlineData("= 2 + 3 * 4 - 6 / 3", 12.0)]
    [InlineData("=(2 + 3) * -(4 - 6)", 10.0)]
    [InlineData("=10 - 4 - 3", 3.0)]
    [InlineData("=12 / 3 / 2", 2.0)]
    [InlineData("=min(width, 5, shelves) + max(1, shelves)", 4.2)]
    [InlineData("=round(2.5) + round(-1.4) + round(width)", 3.0)]
    [InlineData("=0.1 + 0.2", .3)]
    [InlineData("=Width * .5", .6)]
    [InlineData("=size", 1.0)]
    [InlineData("0.4", null)]
    public void FormulasDoSmallArithmetic(string formula, double? expected)
    {
        string json = Recipe($$"""{ "name": "Shelf", "shape": "box", "size": [1, "{{formula}}", 1] }""");
        if (expected == null) Assert.Contains("a formula starting with =", Refused(json));
        else Assert.Equal(expected.Value, (double)Built(json)["parts"]![1]!["size"]![1]!);
    }

    [Theory]
    [InlineData("=width +", "stops too early")]
    [InlineData("=(width", "closing bracket is missing")]
    [InlineData("=width)", "\")\" is not expected")]
    [InlineData("=1 / (shelves - 3)", "divides by zero")]
    [InlineData("=depth * 2", "no setting called \"depth\". Settings: width, shelves, size.")]
    [InlineData("=1.2.3", "\"1.2.3\" is not a number")]
    [InlineData("=sqrt(4)", "\"sqrt\" is not something a formula can do")]
    [InlineData("=min(1)", "at least two numbers")]
    [InlineData("=round(1, 2)", "takes one number")]
    [InlineData("=width; exit", "\";\" is not expected")]
    [InlineData("=", "stops too early")]
    public void AWrongFormulaNamesThePartAndField(string formula, string expected)
    {
        string message = Refused(Recipe($$"""{ "name": "Top", "shape": "box", "size": [1, "{{formula}}", 1] }"""));
        Assert.StartsWith("Part \"Top\" size has a formula that can't be worked out: \"" + formula + "\".", message);
        Assert.Contains(expected, message);
    }

    [Fact]
    public void AnEndlessFormulaIsRefusedInsteadOfCrashing()
    {
        foreach (string formula in new[] { new string('(', 250), new string('-', 250) + "1", "=" + new string('1', 400) })
            Assert.Contains("can't be worked out", Refused(Recipe($$"""{ "shape": "box", "size": [1, "={{formula.TrimStart('=')}}", 1] }""")));
    }

    [Fact]
    public void FormulasWorkEverywhereANumberDoesAndLeaveWordsAlone()
    {
        string json = Recipe("""
            { "name": "=Sign", "shape": "text", "text": "=5", "at": ["=width", 0, 0], "repeat": { "count": "=shelves", "step": [0, "=width / 4", 0] },
              "cuts": [ { "shape": "box", "size": ["=width", 1, 1], "when": "=shelves - 3" }, { "shape": "sphere", "radius": "=width" } ] }
            """).Replace("\"#AA8855\"", "\"#AA8855\", \"glow\": \"=width * 2\"");
        var plain = Built(json);
        var part = plain["parts"]![1]!;
        Assert.Equal("=5", (string)part["text"]!);
        Assert.Equal("=Sign", (string)part["name"]!);
        Assert.Equal(1.2, (double)part["at"]![0]!);
        Assert.Equal(3, (double)part["repeat"]!["count"]!);
        Assert.Equal(.3, (double)part["repeat"]!["step"]![1]!);
        Assert.Equal(2.4, (double)plain["materials"]!["oak"]!["glow"]!);
        // The first cut only appears from four shelves up.
        Assert.Equal("sphere", (string)Assert.Single(part["cuts"]!.AsArray())!["shape"]!);
        Assert.Equal(2, Built(json, ("shelves", 4))["parts"]![1]!["cuts"]!.AsArray().Count);
        Assert.False(plain.ContainsKey("settings"));
        // Working out a recipe leaves the original ready for other values.
        var plan = PropRecipe.Open(json);
        string untouched = plan.Recipe.ToJsonString();
        PropSettings.Resolve(plan.Recipe, PropSettings.Values(plan.Settings));
        Assert.Equal(untouched, plan.Recipe.ToJsonString());
    }

    [Fact]
    public void ASettingCanSwitchAPartOff()
    {
        string json = Recipe("""{ "name": "Shelf", "shape": "box", "when": "=shelves", "size": [1, 1, 1], "repeat": { "count": "=max(1, shelves)", "step": [0, 1, 0] } }""");
        Assert.Equal(2, Built(json)["parts"]!.AsArray().Count);
        Assert.False(((JsonObject)Built(json)["parts"]![1]!).ContainsKey("when"));
        Assert.Equal("Side", (string)Assert.Single(Built(json, ("shelves", 0))["parts"]!.AsArray())!["name"]!);
        string all = json.Replace("\"name\": \"Side\",", "\"name\": \"Side\", \"when\": \"=shelves\",");
        Assert.Contains("switch off every part", Assert.Throws<InvalidDataException>(() => Built(all, ("shelves", 0))).Message);
    }

    [Fact]
    public void AHalfCountIsExplained()
    {
        string message = Refused(Recipe("""{ "name": "Slat", "shape": "box", "size": [1, 1, 1], "repeat": { "count": "=shelves / 2", "step": [0, 1, 0] } }"""));
        Assert.Contains("Part \"Slat\" repeat count comes to 1.5, but it has to be a whole number", message);
    }

    [Theory]
    [InlineData("""{ "width": 1 }""", "should be a list")]
    [InlineData("""[ { "name": "my width", "default": 1, "low": 0, "high": 2 } ]""", "one-word \"name\"")]
    [InlineData("""[ { "name": "max", "default": 1, "low": 0, "high": 2 } ]""", "can't use that name")]
    [InlineData("""[ { "name": "w", "low": 0, "high": 2 } ]""", "needs a \"default\"")]
    [InlineData("""[ { "name": "w", "default": 1, "high": 2 } ]""", "needs a \"low\"")]
    [InlineData("""[ { "name": "w", "default": 1, "low": 2, "high": 2 } ]""", "\"low\" should be smaller")]
    [InlineData("""[ { "name": "w", "default": 3, "low": 0, "high": 2 } ]""", "starts at 3, but it goes from 0 to 2")]
    [InlineData("""[ { "name": "w", "default": 1, "low": 0, "high": 2, "step": 0.5 } ]""", "\"step\" should be a whole number")]
    [InlineData("""[ { "name": "w", "default": 1, "low": 0, "high": 3, "step": 2 } ]""", "that many steps apart")]
    [InlineData("""[ { "name": "w", "default": 1.5, "low": 0, "high": 2, "step": 1 } ]""", "starts at 1.5")]
    [InlineData("""[ { "name": "w", "default": 1, "low": 0, "high": 2 }, { "name": "W", "default": 1, "low": 0, "high": 2 } ]""", "listed twice")]
    [InlineData("""[ { "name": "w", "default": 1, "choices": ["Red", "Blue"] } ]""", "should name at least two numbers")]
    [InlineData("""[ { "name": "w", "default": 3, "choices": { "Red": 1, "Blue": 2 } } ]""", "not one of its choices")]
    [InlineData("""[ { "name": "w", "default": 1, "choices": { "Red": 1, "Blue": 1 } } ]""", "its own number")]
    public void SettingMistakesAreExplained(string settings, string expected) =>
        Assert.Contains(expected, Refused(Recipe("""{ "shape": "box", "size": [1, 1, 1] }""", settings)));

    [Fact]
    public void NewFeaturesNeedTheNewerFormatAndSaySo()
    {
        const string old = PropRecipe.Format, box = """{ "name": "Lid", "shape": "box", "size": [1, 1, 1] }""";
        string Old(string part) => Recipe(part, "[]", old).Replace("\"settings\": [],", "");
        PropRecipe.Open(Old(box));
        foreach (string shape in PropRecipe.NewShapes)
        {
            Assert.Contains($"Part \"Lid\" has shape \"{shape}\", which needs \"format\": \"aRigStudio prop 2\"", Refused(Old(box.Replace("box", shape))));
            Assert.Contains($"has shape \"{shape}\", which needs", Refused(Old($$"""{ "name": "Lid", "shape": "box", "size": [1, 1, 1], "cuts": [ { "shape": "{{shape}}" } ] }""")));
            PropRecipe.Open(Recipe(box.Replace("box", shape)));
        }
        Assert.Contains("has \"settings\", which needs", Refused(Recipe(box, Settings, old)));
        Assert.Contains("Part \"Lid\" uses a formula, which needs", Refused(Old(box.Replace("[1, 1, 1]", "[1, \"=2\", 1]"))));
        Assert.Contains("Part \"Lid\" uses \"when\", which needs", Refused(Old(box.Replace("\"box\"", "\"box\", \"when\": 1"))));
        // A sign that happens to start with = is still just words.
        PropRecipe.Open(Old("""{ "shape": "text", "text": "=5" }"""));
    }

    [Fact]
    public void AFieldGivenTwiceIsExplained() =>
        Assert.Contains("same field twice", Refused(Recipe("""{ "shape": "box", "size": [1, 1, 1], "size": [2, 2, 2] }""")));

    [Fact]
    public void AskedValuesHaveToFitTheSetting()
    {
        var plan = PropRecipe.Open(Recipe("""{ "shape": "box", "size": [1, 1, 1] }"""));
        Dictionary<string, double> Read(string text) => Session.ReadChanges(plan, text);
        Assert.Equal(new() { ["width"] = .8, ["size"] = 2.5, ["shelves"] = 4 }, Read("width=0.8 size=extra large shelves = 4"));
        Assert.Equal(2.5, Read("size=2.5")["size"]);
        Assert.Equal(1.5, Read("WIDTH=1.5")["width"]);
        Assert.Empty(Read(""));
        void Wrong(string text, string expected) => Assert.Contains(expected, Assert.ThrowsAny<Exception>(() => Read(text)).Message);
        Wrong("width=9", "width goes from 0.6 to 2, so it can't be 9");
        Wrong("shelves=2.5", "shelves goes from 0 to 6 in whole numbers");
        Wrong("size=huge", "size can be Small, Extra large, not \"huge\"");
        Wrong("width=wide", "width should be a number");
        Wrong("width=NaN", "width should be a number");
        Wrong("height=1", "no setting called \"height\". Its settings: width, shelves, size.");
        Wrong("width=1 width=2", "given twice");
        Wrong("width=", "Give width a value");
        Wrong("wide width=1", "Could not read");
    }

    [Fact]
    public void BuildPropChecksSettingsBeforeItLooksForBlender()
    {
        File.WriteAllText(Path.Combine(folder, "shelf.json"), Recipe("""{ "name": "Shelf", "shape": "box", "size": ["=width", 1, 1] }"""));
        File.WriteAllText(Path.Combine(folder, "box with lid.json"), """{ "name": "Box", "parts": [ { "shape": "box", "size": [1, 1, 1] } ] }""");
        string? before = Environment.GetEnvironmentVariable(BlenderBridge.Setting);
        try
        {
            Environment.SetEnvironmentVariable(BlenderBridge.Setting, Path.Combine(folder, "no-blender.exe"));
            var session = new Session { Folder = folder };
            string Says(string line) => Assert.ThrowsAny<Exception>(() => session.Run(line)).Message;
            Assert.Contains("width goes from 0.6 to 2", Says("build-prop shelf with width=5"));
            Assert.Contains("width goes from 0.6 to 2", Says("build-prop shelf with width=5 as wide-shelf"));
            Assert.Contains("width goes from 0.6 to 2", Says("build-prop shelf as wide-shelf with width=5"));
            Assert.Contains("no settings, so \"width\"", Says("build-prop motel-ice-machine with width=5"));
            Assert.Contains("Say what to change", Says("build-prop shelf with"));
            Assert.Contains("Name the prop first", Says("build-prop with width=1"));
            // These get as far as Blender, so their names and settings were understood.
            foreach (string line in new[] { "build-prop shelf", "build-prop shelf as other", "build-prop shelf with width=1 size=extra large as other", "build-prop shelf with width = 1",
                "build-prop box with lid", "build-prop box with lid as crate", "build-prop shelf.json", "build-prop motel-ice-machine as lobby-ice" })
                Assert.Contains("there is no file there", Says(line));
        }
        finally { Environment.SetEnvironmentVariable(BlenderBridge.Setting, before); }
    }

    [Fact]
    public void PropSettingsListsRecipesAndWhatTheyOffer()
    {
        Directory.CreateDirectory(Path.Combine(folder, "props"));
        File.WriteAllText(Path.Combine(folder, "props", "shelf.json"), Recipe("""{ "shape": "box", "size": [1, 1, 1] }"""));
        File.WriteAllText(Path.Combine(folder, "props", "broken.json"), "{ \"name\": ");
        var session = new Session { Folder = folder };
        string start = session.Scene.Pack();
        session.Run("prop-settings");
        string said = string.Join("\n", session.Log);
        Assert.Contains("shelf: Shelf. Settings: width, shelves, size.", said);
        Assert.Contains("broken: can't be read.", said);
        Assert.Contains("bedside-table: Motel bedside table. Settings: width, height, depth, drawers.", said);
        Assert.Contains("motel-ice-machine: Motel ice machine. No settings.", said);
        session.Log.Clear();
        session.Run("prop-settings shelf");
        said = string.Join("\n", session.Log);
        Assert.Contains("width: Width. From 0.6 to 2. Starts at 1.2.", said);
        Assert.Contains("shelves: Shelves. From 0 to 6 in whole numbers. Starts at 3.", said);
        Assert.Contains("size: Size. Choose from Small, Extra large. Starts at Small.", said);
        Assert.Contains("build-prop shelf with width=2", said);
        session.Run("prop-settings lantern-post");
        Assert.Contains("has no settings", session.Log[^1]);
        Assert.Equal(start, session.Scene.Pack());
    }

    public static TheoryData<string> Shipped => ["bedside-table", "luggage-cart", "vending-machine", "neon-sign", "treasure-chest", "potion-bottle", "wishing-well", "market-stall"];

    // Without Blender this proves every formula works out at both ends of every setting.
    [Theory, MemberData(nameof(Shipped))]
    public void EveryLibraryRecipeWorksOutAcrossItsSettings(string name)
    {
        var plan = PropRecipe.Open(File.ReadAllText(PropRecipe.FindPath(name)));
        Assert.True(plan.Settings.Count >= 3, "Too few settings");
        static double[] Ends(PropSetting s) => s.IsChoice ? [.. s.Choices.Select(c => c.Value)]
            : s.Step is { } step ? [.. Enumerable.Range(0, (int)(s.High - s.Low) / step + 1).Select(i => s.Low + i * step)] : [s.Low, s.High];
        IEnumerable<Dictionary<string, double>> mixes = [new()];
        foreach (var s in plan.Settings) mixes = mixes.SelectMany(m => Ends(s).Select(v => new Dictionary<string, double>(m) { [s.Name] = v })).ToList();
        foreach (var mix in mixes)
        {
            var plain = PropSettings.Resolve(plan.Recipe, PropSettings.Values(plan.Settings, mix));
            foreach (var part in plain["parts"]!.AsArray())
            {
                string where = $"{part!["name"]} at {string.Join(" ", mix)}";
                foreach (string key in new[] { "size", "radius", "length", "topRadius" })
                    foreach (var v in part[key] is JsonArray list ? list.ToArray() : part[key] is { } one ? [one] : [])
                        Assert.True((double)v! > 0, $"{where}: {key} is {v}");
                if (part["repeat"] is { } repeat) Assert.InRange((double)repeat["count"]!, 1, 200);
            }
        }
    }

    // The new shapes themselves are made in Blender, so this only runs where it is installed.
    [Fact]
    public void BlenderBuildsTheNewShapesAsAskedAndRefusesBadOnes()
    {
        if (BlenderBridge.Find() is not { } blender) return;
        string path = Path.Combine(folder, "shapes.json"), glb = Path.Combine(folder, "shapes.glb"), sheet = Path.Combine(folder, "shapes.png");
        const string settings = """[ { "name": "height", "label": "Height", "default": 1, "low": 0.5, "high": 2 } ]""";
        File.WriteAllText(path, Recipe("""
            { "name": "Ball", "shape": "sphere", "radius": [0.2, 0.1, 0.1], "at": [0, 0.6, 0] },
            { "name": "Cone", "shape": "cone", "radius": 0.2, "length": "=height", "at": [0, "=0.5 + height / 2", 0], "bevel": 0.01 },
            { "name": "Bowl", "shape": "spin", "smooth": true, "profile": [[0, 0], [0.1, 0], [0.1, 0], [0.2, 0.1], [0.18, 0.1], [0, 0.03]], "at": [0, 0.5, 0] },
            { "name": "Pipe", "shape": "sweep", "radius": 0.02, "bend": 0.05, "path": [[0, 0, 0], [0.8, 0, 0], [0.8, 0.3, 0]], "cuts": [ { "shape": "cone", "radius": 0.05, "length": 0.2, "at": [0.8, 0.3, 0] } ] }
            """, settings));
        var made = PropBuilder.Build(path, glb, sheet, blender, panelHeight: 200, settings: new Dictionary<string, double> { ["height"] = 2 });
        // The side box runs from -0.5 to 0.5; the cone stands on it, 2 m tall, and the pipe reaches 0.82.
        Assert.Equal(1.32f, made.Size[0], .001f);
        Assert.Equal(3, made.Size[1], .001f);
        Assert.True(File.Exists(glb) && File.Exists(sheet));

        File.WriteAllText(path, Recipe("""{ "name": "Knot", "shape": "sweep", "radius": 0.2, "path": [[0, 0, 0], [0, 0.1, 0], [0.1, 0.1, 0]] }"""));
        Assert.Contains("Part \"Knot\" is too thick for the turn", Assert.Throws<InvalidOperationException>(() => PropBuilder.Build(path, glb, sheet, blender, panelHeight: 200)).Message);
        File.WriteAllText(path, Recipe("""{ "name": "Vase", "shape": "spin", "profile": [[0.1, 0], [0.3, 0.2], [0.3, 0], [0.1, 0.2]] }"""));
        Assert.Contains("Part \"Vase\" profile crosses or touches itself", Assert.Throws<InvalidOperationException>(() => PropBuilder.Build(path, glb, sheet, blender, panelHeight: 200)).Message);
    }

    [Fact]
    public void BlenderKeepsSeeThroughPartsInAMeshOfTheirOwn()
    {
        if (BlenderBridge.Find() is not { } blender) return;
        string path = Path.Combine(folder, "jar.json"), glb = Path.Combine(folder, "jar.glb"), sheet = Path.Combine(folder, "jar.png");
        string Jar(string clear) => $$"""
            { "format": "{{PropRecipe.NewFormat}}", "name": "Jam jar", "settings": [ { "name": "clear", "label": "Clear", "default": 0.75, "low": 0, "high": 0.9 } ],
              "materials": { "glass": { "color": "#CCEEEE", "clear": {{clear}} }, "jam": { "color": "#AA2233" } },
              "parts": [ { "name": "Glass", "shape": "cylinder", "radius": 0.05, "length": 0.12, "material": "glass" },
                         { "name": "Jam", "shape": "cylinder", "radius": 0.045, "length": 0.08, "material": "jam" } ] }
            """;
        File.WriteAllText(path, Jar("\"=clear\""));
        var made = PropBuilder.Build(path, glb, sheet, blender, panelHeight: 200);
        Assert.Equal(.12f, made.Size[1], .001f);
        Assert.Equal(["jam", "glass"], made.Materials);
        var g = Mesh.GltfJson(File.ReadAllBytes(glb));
        Assert.Equal(["Jam_jar", "Jam_jar_glass"], g["meshes"]!.AsArray().Select(m => m!["name"]!.ToString()).Order());
        var nodes = g["nodes"]!.AsArray();
        int child = Assert.Single(nodes.Single(n => n!["name"]!.ToString() == "Jam_jar")!["children"]!.AsArray())!.GetValue<int>();
        Assert.Equal("Jam_jar_glass", nodes[child]!["name"]!.ToString());
        var glass = g["materials"]!.AsArray().Single(m => m!["name"]!.ToString() == "glass")!;
        Assert.Equal("BLEND", glass["alphaMode"]!.ToString());
        Assert.Equal(.25f, glass["pbrMetallicRoughness"]!["baseColorFactor"]![3]!.GetValue<float>(), .001f);
        Assert.Null(g["materials"]!.AsArray().Single(m => m!["name"]!.ToString() == "jam")!["alphaMode"]);

        // Turned all the way down it is an ordinary solid prop, in one mesh.
        PropBuilder.Build(path, glb, sheet, blender, panelHeight: 200, settings: new Dictionary<string, double> { ["clear"] = 0 });
        Assert.Single(Mesh.GltfJson(File.ReadAllBytes(glb))["meshes"]!.AsArray());
        File.WriteAllText(path, Jar("1"));
        Assert.Contains("Material \"glass\" clear", Assert.Throws<InvalidOperationException>(() => PropBuilder.Build(path, glb, sheet, blender, panelHeight: 200)).Message);
    }
}
