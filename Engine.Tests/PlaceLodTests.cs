using System.Text.Json;

namespace Studio.Tests;

// The lighter versions of a place's pieces (Blender/lods.py), from Blender's report to the finished
// folder. These run without Blender; Blender/check_lods.py checks the shapes themselves.
public class PlaceLodTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "arig-" + Guid.NewGuid().ToString("N"));
    public PlaceLodTests() => Directory.CreateDirectory(folder);
    public void Dispose() => Directory.Delete(folder, true);

    string Home => Path.Combine(folder, "yard");

    // A place with one box for each name.
    PlacePlan Plan(params string[] names) => PlaceBuilder.Plan(PlaceRecipe.Open(new JsonObject
    {
        ["format"] = "aRigStudio place 1", ["name"] = "Yard", ["materials"] = new JsonObject { ["wood"] = new JsonObject { ["color"] = "#886644" } },
        ["pieces"] = new JsonObject(names.Select(n => KeyValuePair.Create(n, (JsonNode?)JsonNode.Parse("""{ "parts": [ { "shape": "box", "size": [1, 1, 1], "material": "wood" } ] }""")))),
        ["place"] = new JsonArray([.. names.Select((n, i) => new JsonObject { ["piece"] = n, ["at"] = new JsonArray(i * 3, 0.5, 0) })])
    }.ToJsonString()), null, folder);

    static PlaceLod Lod(string name, int triangles = 300, double error = .01, double screen = .3) => new($"pieces/{name}.glb", triangles, error, screen);

    // Stands in for Blender: every file has its own name in it, so a mix-up shows.
    static Func<IEnumerable<string>, (int, List<string>)> Blender(PlacePlan plan, Dictionary<string, PlaceLod[]> lods, string? missing = null) => settings =>
    {
        var a = settings.ToList();
        string After(string name) => a[a.IndexOf(name) + 1];
        string made = After("--out"), views = After("--views");
        Directory.CreateDirectory(Path.Combine(made, "pieces"));
        Directory.CreateDirectory(views);
        foreach (string file in plan.Pieces.Select(p => $"pieces/{p.Id}.glb").Append("place.glb").Concat(lods.Values.SelectMany(l => l).Select(l => l.File)))
            if (file != missing && !file.Contains("..")) File.WriteAllBytes(Path.Combine(made, file), Glb(Path.GetFileNameWithoutExtension(file)));
        foreach (string picture in new[] { "overview", "plan" }) File.WriteAllBytes(Path.Combine(views, picture + ".png"), Png.Write(new int[90 * 60], 90, 60));
        var report = new PlaceReport(plan.Name, "9.9", [.. plan.Pieces.Select(p => new PlacePieceReport(p.Id, 8, 900, [0, 0, 0], [1, 1, 1], 1, lods.GetValueOrDefault(p.Id)))], plan.Instances.Count, 900, [1, 1, 1], []);
        File.WriteAllText(After("--report"), JsonSerializer.Serialize(report, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull }));
        return (0, []);
    };

    static byte[] Glb(string mesh)
    {
        byte[] json = System.Text.Encoding.UTF8.GetBytes($$"""{"meshes":[{"name":"{{mesh}}"}]}""");
        return [.. "glTF"u8, 2, 0, 0, 0, .. BitConverter.GetBytes(20 + json.Length), .. BitConverter.GetBytes(json.Length), .. "JSON"u8, .. json];
    }

    PlaceReport Build(PlacePlan plan, Dictionary<string, PlaceLod[]> lods, bool unreal = true, string? missing = null) => PlaceBuilder.Build(plan, Home, unreal, 90, 60, Blender(plan, lods, missing));
    string[] Pieces() => [.. Directory.GetFiles(Path.Combine(Home, "pieces")).Select(f => Path.GetFileNameWithoutExtension(f)).Order(StringComparer.Ordinal)];
    JsonNode Layout() => JsonNode.Parse(File.ReadAllText(Path.Combine(Home, "layout.json")))!;
    bool Holds(string piece) => File.ReadAllBytes(Path.Combine(Home, "pieces", piece + ".glb")).AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes($"\"{piece}\"")) >= 0;

    [Fact]
    public void LighterVersionsAreInstalledAndListedNextToTheirPiece()
    {
        Build(Plan("cart", "wall"), new() { ["cart"] = [Lod("cart-lod1"), Lod("cart-lod2", 120, .04, .08)] });
        Assert.Equal(["cart", "cart-lod1", "cart-lod2", "wall"], Pieces());
        var layout = Layout();
        Assert.Equal(PlaceBuilder.LayoutFormat, (string?)layout["format"]);
        Assert.Equal("""[{"file":"pieces/cart-lod1.glb","triangles":300,"error":0.01,"screen":0.3},{"file":"pieces/cart-lod2.glb","triangles":120,"error":0.04,"screen":0.08}]""", layout["pieces"]![0]!["lods"]!.ToJsonString());
        // A piece without any says nothing about them, as before.
        Assert.Equal(["id", "file", "mesh", "low", "high", "collision"], layout["pieces"]![1]!.AsObject().Select(p => p.Key));
        Assert.Contains("pieces/cart-lod2.glb", layout["files"]!.AsArray().Select(f => (string?)f));
        Assert.Equal("layout.json", (string?)layout["files"]!.AsArray()[^1]);
    }

    [Fact]
    public void GlassMeshesAreNamedInTheLayout()
    {
        var plan = Plan("bowl", "wall");
        var made = Build(plan, []);
        var layout = PlaceBuilder.Layout(plan, made with { Pieces = [made.Pieces[0] with { SeeThrough = ["bowl"] }, made.Pieces[1]] }, id => id, []);
        Assert.Equal("""["bowl"]""", layout["pieces"]![0]!["seeThrough"]!.ToJsonString());
        Assert.False(layout["pieces"]![1]!.AsObject().ContainsKey("seeThrough"));
    }

    [Fact]
    public void ARebuildRemovesTheVersionsItNoLongerMakes()
    {
        var plan = Plan("cart");
        Build(plan, new() { ["cart"] = [Lod("cart-lod1"), Lod("cart-lod2", 100, .04, .1)] });
        File.WriteAllText(Path.Combine(Home, "pieces", "cart-lod9.glb"), "mine");
        Build(plan, new() { ["cart"] = [Lod("cart-lod1")] });
        Assert.Equal(["cart", "cart-lod1", "cart-lod9"], Pieces());
        // Without "for unreal" there are none at all.
        Build(plan, [], unreal: false);
        Assert.Equal(["cart", "cart-lod9"], Pieces());
        Assert.Null(Layout()["pieces"]![0]!["lods"]);
        Assert.Equal("mine", File.ReadAllText(Path.Combine(Home, "pieces", "cart-lod9.glb")));
    }

    [Fact]
    public void APieceMayBeCalledLikeALighterVersion()
    {
        // lods.py steps aside for a piece that has the name already.
        Build(Plan("cart", "cart lod1"), new() { ["cart"] = [Lod("cart-lod1-far")], ["cart-lod1"] = [Lod("cart-lod1-lod1")] });
        Assert.Equal(["cart", "cart-lod1", "cart-lod1-far", "cart-lod1-lod1"], Pieces());
        Assert.All(Pieces(), p => Assert.True(Holds(p)));
        // A name that was a lighter version may become a piece, and the other way round.
        Build(Plan("cart"), new() { ["cart"] = [Lod("cart-lod1")] });
        Assert.Equal(["cart", "cart-lod1"], Pieces());
        Build(Plan("cart", "cart lod1"), []);
        Assert.Equal(["cart", "cart-lod1"], Pieces());
        Assert.All(Pieces(), p => Assert.True(Holds(p)));
    }

    [Fact]
    public void SomeoneElsesFileWithThatNameIsNeverReplaced()
    {
        var plan = Plan("cart");
        Directory.CreateDirectory(Path.Combine(Home, "pieces"));
        string theirs = Path.Combine(Home, "pieces", "cart-lod2.glb");
        File.WriteAllText(theirs, "mine");
        // It only matters when the build turns out to need the name.
        PlaceBuilder.CheckOutput(Home, plan, true);
        var two = new Dictionary<string, PlaceLod[]> { ["cart"] = [Lod("cart-lod1"), Lod("cart-lod2", 100, .04, .1)] };
        Assert.Contains("already has a file called pieces/cart-lod2.glb that aRigStudio did not make", Assert.Throws<InvalidDataException>(() => Build(plan, two)).Message);
        Assert.Equal(["cart-lod2"], Pieces());
        Assert.False(File.Exists(Path.Combine(Home, "layout.json")));
        Build(plan, new() { ["cart"] = [Lod("cart-lod1")] });
        Assert.Equal(["cart", "cart-lod1", "cart-lod2"], Pieces());
        Assert.Equal("mine", File.ReadAllText(theirs));
    }

    [Fact]
    public void AMissingOrOddVersionChangesNothing()
    {
        var plan = Plan("cart", "wall");
        Build(plan, new() { ["cart"] = [Lod("cart-lod1")] });
        string before = Layout().ToJsonString();
        Assert.Contains("without saving pieces/cart-lod1.glb", Assert.Throws<InvalidOperationException>(() => Build(plan, new() { ["cart"] = [Lod("cart-lod1")] }, missing: "pieces/cart-lod1.glb")).Message);
        foreach (string name in new[] { "../../elsewhere", "wall", "Cart" })
            Assert.Contains("can't be used", Assert.Throws<InvalidOperationException>(() => Build(plan, new() { ["cart"] = [Lod(name)] })).Message);
        Assert.Contains("can't be used", Assert.Throws<InvalidOperationException>(() => Build(plan, new() { ["cart"] = [Lod("a"), Lod("a")] })).Message);
        Assert.Equal(before, Layout().ToJsonString());
        Assert.Equal(["cart", "cart-lod1", "wall"], Pieces());
    }
}
