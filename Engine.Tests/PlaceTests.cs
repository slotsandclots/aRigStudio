using System.Globalization;

namespace Studio.Tests;

// Places put together from rooms, props and ground (Studio/Engine/Place*.cs). These run without
// Blender: they check the plan it would be handed and what is done with the files it gives back.
[Trait("Category", "Slow")]
public class PlaceTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "arig-" + Guid.NewGuid().ToString("N"));
    public PlaceTests() => Directory.CreateDirectory(folder);
    public void Dispose() => Directory.Delete(folder, true);

    const string Head = """
        "format": "aRigStudio place 1", "name": "Test place",
        "materials": { "plaster": { "color": "#DDDDCC" }, "wood": { "color": "#886644", "rough": 0.6 }, "glass": { "color": "#CCEEEE", "clear": 0.8 } }
        """;
    const string Box = """ "pieces": { "box": { "parts": [ { "shape": "box", "size": [1, 1, 1], "at": [0, 0.5, 0], "material": "wood" } ] } } """;
    const string Land = """ "ground": { "size": [20, 20], "step": 1, "material": "wood", "flat": [ { "at": [0, 0], "size": [20, 20], "height": 0.5 } ] } """;

    static string Recipe(params string[] fields) => "{" + string.Join(",", fields.Prepend(Head)) + "}";
    static string Room(string more = "", string start = """ "name": "Hall", "size": [4, 5], "walls": "plaster" """) =>
        $$""" "rooms": [ { {{start}}{{(more.Length == 0 ? "" : ", " + more)}} } ] """;
    static string Placed(string item) => $$""" "place": [ {{item}} ] """;

    PlacePlan Plan(string json, params (string, double)[] asked)
    {
        var place = PlaceRecipe.Open(json);
        return PlaceBuilder.Plan(place, asked.ToDictionary(a => a.Item1, a => a.Item2), folder);
    }
    string Refused(string json) => Assert.Throws<InvalidDataException>(() => Plan(json)).Message;

    // ---------------------------------------------------------------- mistakes

    [Theory]
    [InlineData("{", "not valid JSON")]
    [InlineData("[]", "should be one group")]
    [InlineData("""{ "name": "A" }""", "needs \"format\": \"aRigStudio place 1\"")]
    [InlineData("""{ "format": "aRigStudio prop 2", "name": "A" }""", "Build a prop with build-prop")]
    [InlineData("""{ "format": "aRigStudio place 1" }""", "needs a \"name\"")]
    [InlineData("""{ "format": "aRigStudio place 1", "name": "A" }""", "nothing to build")]
    [InlineData("""{ "format": "aRigStudio place 1", "name": "A", "name": "B" }""", "same field twice")]
    [InlineData("""{ "format": "aRigStudio place 1", "name": "A", "room": [] }""", "has \"room\", which is not something it can have. It can have: format, name")]
    [InlineData("""{ "format": "aRigStudio place 1", "name": "A", "rooms": {} }""", "\"rooms\" should be a list")]
    [InlineData("""{ "format": "aRigStudio place 1", "name": "A", "rooms": [ 3 ] }""", "\"rooms\" item 1 should be a group")]
    [InlineData("""{ "format": "aRigStudio place 1", "name": "A", "materials": { "m": { "color": "red" } } }""", "Material \"m\" color should be a colour")]
    [InlineData("""{ "format": "aRigStudio place 1", "name": "A", "materials": { "m": { "color": "#112233", "rough": 2 } } }""", "Material \"m\" rough is 2, but it has to be from 0 to 1")]
    [InlineData("""{ "format": "aRigStudio place 1", "name": "A", "materials": { "m": { "colour": "#112233" } } }""", "Material \"m\" has \"colour\"")]
    public void OutlineMistakesAreExplained(string json, string expected) => Assert.Contains(expected, Refused(json));

    [Theory]
    [InlineData("\"heigth\": 2", "Room \"Hall\" has \"heigth\"")]
    [InlineData("\"height\": \"tall\"", "Room \"Hall\" height should be a number")]
    [InlineData("\"height\": 0", "Room \"Hall\" height is 0, but it has to be from")]
    [InlineData("\"wall\": 0", "Room \"Hall\" wall is 0")]
    [InlineData("\"module\": 0.1", "Room \"Hall\" module is 0.1")]
    [InlineData("\"at\": [1, 2]", "Room \"Hall\" at should be three numbers")]
    [InlineData("\"floor\": \"moss\"", "Room \"Hall\" floor uses material \"moss\", which the recipe does not list")]
    [InlineData("\"skip\": [\"top\"]", "skip has \"top\". Walls: front, back, left, right")]
    [InlineData("\"skip\": \"left\"", "skip should be a list of words")]
    [InlineData("\"openings\": [ { \"wall\": \"up\", \"kind\": \"door\", \"width\": 1, \"height\": 2 } ]", "opening 1 (door) wall can be front, back, left, right, not \"up\"")]
    [InlineData("\"openings\": [ { \"wall\": \"front\", \"kind\": \"hatch\", \"width\": 1, \"height\": 2 } ]", "kind can be door, window")]
    [InlineData("\"openings\": [ { \"wall\": \"front\", \"width\": 1, \"height\": 2 } ]", "Room \"Hall\" opening 1 needs \"kind\"")]
    [InlineData("\"openings\": [ { \"wall\": \"front\", \"kind\": \"door\", \"height\": 2 } ]", "needs \"width\"")]
    [InlineData("\"openings\": [ { \"wall\": \"front\", \"kind\": \"door\", \"width\": 1, \"height\": 2, \"swing\": 1 } ]", "has \"swing\"")]
    [InlineData("\"openings\": [ { \"wall\": \"front\", \"kind\": \"door\", \"width\": 1, \"height\": 2, \"sill\": 1 } ]", "\"sill\", which only windows have")]
    [InlineData("\"openings\": [ { \"wall\": \"front\", \"kind\": \"door\", \"width\": 1, \"height\": 2, \"at\": 1.6 } ]", "runs past the end of the front wall")]
    [InlineData("\"openings\": [ { \"wall\": \"left\", \"kind\": \"door\", \"width\": 1, \"height\": 2, \"at\": -2.1 } ]", "runs past the end of the left wall")]
    [InlineData("\"openings\": [ { \"wall\": \"front\", \"kind\": \"window\", \"width\": 1, \"height\": 2, \"sill\": 1 } ]", "reaches 3 m up, but the room is 2.6 m high")]
    [InlineData("\"openings\": [ { \"wall\": \"back\", \"kind\": \"door\", \"width\": 1, \"height\": 2 }, { \"wall\": \"back\", \"kind\": \"window\", \"width\": 1, \"height\": 1, \"at\": 0.9 } ]", "opening 2 (window) overlaps Room \"Hall\" opening 1 (door) in the back wall")]
    [InlineData("\"skip\": [\"left\"], \"openings\": [ { \"wall\": \"left\", \"kind\": \"door\", \"width\": 1, \"height\": 2 } ]", "is in the left wall, which the room skips")]
    [InlineData("\"openings\": [ { \"wall\": \"front\", \"kind\": \"window\", \"width\": 1, \"height\": 1, \"glass\": \"ice\" } ]", "glass uses material \"ice\"")]
    [InlineData("\"height\": \"=tall\"", "Room \"Hall\" height has a formula that can't be worked out")]
    [InlineData("\"when\": \"yes\"", "Room \"Hall\" when is \"yes\"")]
    [InlineData("\"when\": 0, \"heigth\": 1", "has \"heigth\"")]
    public void RoomMistakesAreExplained(string more, string expected) => Assert.Contains(expected, Refused(Recipe(Room(more))));

    [Theory]
    [InlineData("""{ "at": [0, 0, 0] }""", "Placed piece 1 needs \"piece\"")]
    [InlineData("""{ "piece": "chair", "at": [0, 0, 0] }""", "uses piece \"chair\", which the recipe does not list under \"pieces\". Pieces: box.")]
    [InlineData("""{ "piece": "box" }""", "Placed piece 1 (\"box\") needs \"at\"")]
    [InlineData("""{ "piece": "box", "name": "Seat", "at": [0, 0, 0], "onground": true }""", "Placed piece \"Seat\" has \"onground\"")]
    [InlineData("""{ "piece": "box", "at": [0, 0, 0], "onGround": true }""", "has \"onGround\", but the place has no \"ground\"")]
    [InlineData("""{ "piece": "box", "at": [0, 0, 0], "onGround": 1 }""", "onGround can be true or false")]
    [InlineData("""{ "piece": "box", "at": [0, 0, 0], "scale": 0 }""", "scale is 0")]
    [InlineData("""{ "piece": "box", "at": [0, 0, 0], "turn": "left" }""", "turn should be a number")]
    [InlineData("""{ "piece": "box", "at": [0, 0, 0], "turn": [0, 90] }""", "turn should be three numbers")]
    [InlineData("""{ "piece": "box", "at": [0, 0, 0], "repeat": 4 }""", "repeat should look like")]
    [InlineData("""{ "piece": "box", "at": [0, 0, 0], "repeat": { "count": 2 } }""", "repeat needs \"step\"")]
    [InlineData("""{ "piece": "box", "at": [0, 0, 0], "repeat": { "count": 2.5, "step": [1, 0, 0] } }""", "count comes to 2.5, but it has to be a whole number")]
    [InlineData("""{ "piece": "box", "at": [0, 0, 0], "repeat": { "count": 2, "steps": [1, 0, 0] } }""", "repeat has \"steps\"")]
    public void PlacingMistakesAreExplained(string item, string expected) => Assert.Contains(expected, Refused(Recipe(Box, Placed(item))));

    [Theory]
    [InlineData("""{ }""", "Piece \"seat\" needs either \"recipe\"")]
    [InlineData("""{ "recipe": "bedside-table", "parts": [] }""", "has both \"recipe\" and \"parts\"")]
    [InlineData("""{ "recipe": "no-such-prop" }""", "Piece \"seat\": Could not find the prop recipe")]
    [InlineData("""{ "recipe": "shelf", "with": { "depth": 1 } }""", "Piece \"seat\" (shelf): This recipe has no setting called \"depth\"")]
    [InlineData("""{ "recipe": "shelf", "with": { "width": 9 } }""", "width goes from 0.5 to 2, so it can't be 9")]
    [InlineData("""{ "recipe": "shelf", "with": { "width": 1, "Width": 1 } }""", "width is given twice")]
    [InlineData("""{ "recipe": "shelf", "with": [1] }""", "\"with\" should be a group")]
    [InlineData("""{ "parts": [ { "shape": "box", "size": [1, 1, 1] } ], "with": { "a": 1 } }""", "changes the settings of a \"recipe\"")]
    [InlineData("""{ "parts": [ { "shape": "blob" } ] }""", "Piece \"seat\" part 1 has shape \"blob\"")]
    [InlineData("""{ "parts": [ { "name": "Top", "shape": "box", "size": [1, 1, 1], "radius": 1 } ] }""", "Piece \"seat\" part \"Top\", a box, has \"radius\"")]
    [InlineData("""{ "parts": [ { "shape": "box", "size": [1, 1, 1], "cuts": [ { "shape": "box", "size": [1, 1, 1], "bevel": 1 } ] } ] }""", "part 1 cut 1, a box, has \"bevel\"")]
    [InlineData("""{ "parts": [ { "shape": "box", "size": [1, 1, 1], "material": "oak" } ] }""", "Piece \"seat\": One of its parts uses material \"oak\"")]
    [InlineData("""{ "parts": [ { "shape": "box", "size": [1, "=high", 1] } ] }""", "Piece \"seat\": Part 1 size has a formula")]
    public void PieceMistakesAreExplained(string piece, string expected)
    {
        WriteShelf();
        Assert.Contains(expected, Refused(Recipe($$""" "pieces": { "seat": {{piece}} } """, Room())));
    }

    [Fact]
    public void ScatterViewAndGroundMistakesAreExplained()
    {
        string scatter = """ "scatter": [ { "name": "Rocks", "pieces": ["rock"], "count": 3, "size": [5, 5] } ] """;
        Assert.Contains("Scatter \"Rocks\" uses piece \"rock\"", Refused(Recipe(Box, scatter)));
        Assert.Contains("Scatter \"Rocks\" has \"amount\"", Refused(Recipe(Box, scatter.Replace("\"count\"", "\"amount\""))));
        Assert.Contains("Scatter \"Rocks\" needs \"pieces\"", Refused(Recipe(Box, scatter.Replace("\"rock\"", ""))));
        Assert.Contains("Ground uses material \"mud\"", Refused(Recipe(Land.Replace("wood", "mud"))));
        Assert.Contains("Ground uses material \"glass\", which is see-through", Refused(Recipe(Land.Replace("wood", "glass"))));
        Assert.Contains("Ground flat 1 has \"hight\"", Refused(Recipe(Land.Replace("height", "hight"))));
        Assert.Contains("is outside the ground", Refused(Recipe(Land, Box, Placed("""{ "piece": "box", "at": [90, 0, 0], "onGround": true }"""))));
        static string Views(int n, string look = "[0, 1, 0]") => "\"views\": [" + string.Join(",", Enumerable.Repeat($$"""{ "at": [0, 1, 3], "look": {{look}} }""", n)) + "]";
        Assert.Equal(4, Plan(Recipe(Room(), Views(4))).Views.Count);
        Assert.Contains("more than 4 \"views\"", Refused(Recipe(Room(), Views(5))));
        Assert.Contains("View 1 looks at the spot it stands on", Refused(Recipe(Room(), Views(1, "[0, 1, 3]"))));
    }

    [Fact]
    public void LimitsAreExplained()
    {
        const string row = """{ "piece": "box", "name": "Row", "at": [0, 0, 0], "repeat": { "count": COUNT, "step": [2, 0, 0] } }""";
        Assert.Equal(5000, Plan(Recipe(Box, Placed(row.Replace("COUNT", "5000")))).Instances.Count);
        Assert.Contains("Placed piece \"Row\" brings the place past 5000", Refused(Recipe(Box, Placed(row.Replace("COUNT", "5000") + "," + row.Replace("COUNT", "1")))));
        string many = string.Join(",", Enumerable.Range(0, 201).Select(i => $$""" "p{{i}}": { "parts": [ { "shape": "box", "size": [1, 1, {{i + 1}}] } ] } """));
        string all = string.Join(",", Enumerable.Range(0, 201).Select(i => $$"""{ "piece": "p{{i}}", "at": [{{i * 2}}, 0, 0] }"""));
        Assert.Contains("uses 201 different pieces, and 200 is the most", Refused(Recipe($$""" "pieces": { {{many}} } """, Placed(all))));
    }

    // ---------------------------------------------------------------- rooms

    // Whether a point is inside something solid, read from the plan as Blender would build it.
    static int Solids(PlacePlan plan, V point, string kind = "")
    {
        int inside = 0;
        foreach (var i in plan.Instances.Where(i => i.Piece.StartsWith(kind)))
        {
            V local = V.Transform((point - i.At) / i.Scale, Quaternion.Inverse(Turn(i.Turn)));
            foreach (var part in plan.Pieces.Single(p => p.Id == i.Piece).Recipe["parts"]!.AsArray())
                if (In(part!, local) && !(part!["cuts"]?.AsArray() ?? []).Any(c => In(c!, local))) inside++;
        }
        return inside;
        static bool In(JsonNode box, V p)
        {
            V away = V.Abs(p - Read(box["at"]!)), half = Read(box["size"]!) / 2;
            return away.X < half.X && away.Y < half.Y && away.Z < half.Z;
        }
    }
    static V Read(JsonNode three) => new((float)(double)three[0]!, (float)(double)three[1]!, (float)(double)three[2]!);
    static Quaternion Turn(V t) => Quaternion.CreateFromAxisAngle(V.UnitY, t.Y * MathF.PI / 180);

    [Theory]
    [InlineData(1, "")]
    [InlineData(1.3, """ "openings": [ { "wall": "front", "kind": "door", "at": 0.5, "width": 0.9, "height": 2.05 }, { "wall": "back", "kind": "window", "at": 0, "width": 1.4, "height": 1.1, "sill": 0.9 } ] """)]
    // Openings side by side, against the end of the wall, up to the ceiling and wider than a module.
    [InlineData(.7, """ "openings": [ { "wall": "left", "kind": "window", "at": -2, "width": 1, "height": 1, "sill": 0 }, { "wall": "left", "kind": "door", "at": -1, "width": 1, "height": 2.6 }, { "wall": "left", "kind": "window", "at": 1.2, "width": 2.6, "height": 1 }, { "wall": "right", "kind": "door", "at": 1.95, "width": 1, "height": 2 }, { "wall": "right", "kind": "window", "at": 0.8, "width": 0.9, "height": 1.7, "sill": 0.9 } ] """)]
    [InlineData(10, """ "skip": ["right"], "openings": [ { "wall": "front", "kind": "door", "at": 0, "width": 4, "height": 2.6 } ] """)]
    public void WallsCoverExactlyTheWallAreaMinusTheOpenings(double module, string more)
    {
        string json = Recipe(Room($"\"at\": [3, 1, -2], \"floor\": \"wood\", \"ceiling\": \"plaster\", \"module\": {module.ToString(CultureInfo.InvariantCulture)}{(more.Length > 0 ? "," : "")} {more}"));
        var plan = Plan(json);
        var room = JsonNode.Parse(json)!["rooms"]![0]!;
        var skip = (room["skip"]?.AsArray() ?? []).Select(s => (string)s!).ToArray();
        var openings = (room["openings"]?.AsArray() ?? []).Select(o => (Wall: (string)o!["wall"]!, At: (double)(o["at"] ?? 0)!, Width: (double)o["width"]!, Height: (double)o["height"]!,
            Sill: (string)o["kind"]! == "door" ? 0 : (double)(o["sill"] ?? .9)!)).ToArray();
        V origin = new(3, 1, -2);
        int walls = 0, holes = 0;
        // Odd steps, so no sample falls on the edge of a box.
        for (double u = -2.6437; u < 2.7; u += .0531)
            for (double y = -.1; y < 2.8; y += .0617)
                foreach (string wall in PlaceRecipe.Walls)
                {
                    bool across = wall is "front" or "back", up = wall is "front" or "left";
                    double line = ((across ? 5 : 4) / 2.0 + .06) * (up ? 1 : -1);
                    double low = across ? -2 - (skip.Contains("right") ? 0 : .12) : -2.5, high = across ? 2.12 : 2.5;
                    if (u < low - .001 || u > high + .001) continue;
                    bool wanted = !skip.Contains(wall) && y > 0 && y < 2.6 && !openings.Any(o => o.Wall == wall && Math.Abs(u - o.At) < o.Width / 2 && y > o.Sill && y < o.Sill + o.Height);
                    V at = origin + (across ? new V((float)u, (float)y, (float)line) : new((float)line, (float)y, (float)u));
                    int found = plan.Instances.Where(i => i.Piece.Split('-')[0] is "wall" or "door" or "window").Select(i => i.Piece.Split('-')[0]).Distinct().Sum(kind => Solids(plan, at, kind));
                    Assert.True(found == (wanted ? 1 : 0), $"{wall} at {u:0.###}, {y:0.###}: {found} solids");
                    if (wanted) walls++; else holes++;
                }
        Assert.True(walls > 1000 && holes > 100);
        // The slabs meet the walls and lie under them.
        foreach (float x in new[] { -1.99f, 0, 2.11f })
        {
            Assert.Equal(1, Solids(plan, origin + new V(x, -.01f, 2.6f), "floor"));
            Assert.Equal(0, Solids(plan, origin + new V(x, .01f, 0), "floor"));
            Assert.Equal(1, Solids(plan, origin + new V(x, 2.61f, -2.6f), "ceiling"));
        }
        Assert.Equal("ceiling", plan.Pieces.Single(p => p.Id.StartsWith("ceiling")).Role);
        Assert.All(plan.Pieces.Where(p => !p.Id.StartsWith("ceiling")), p => Assert.Equal("", p.Role));
    }

    [Fact]
    public void LikeModulesAreOnePieceUsedManyTimes()
    {
        const string door = """ "openings": [ { "wall": "front", "kind": "door", "width": 0.9, "height": 2 }, { "wall": "left", "kind": "door", "width": 0.9, "height": 2, "at": 1 } ] """;
        string room = $$"""{ "size": [4, 5], "walls": "plaster", "floor": "plaster", "ceiling": "plaster", {{door}} }""";
        var plan = Plan(Recipe($$""" "rooms": [ {{room}}, {{room.Replace("\"size\"", "\"at\": [20, 0, 0], \"size\"")}} ] """));
        Assert.Single(plan.Pieces, p => p.Id.StartsWith("door"));
        Assert.Equal(4, plan.Instances.Count(i => i.Piece.StartsWith("door")));
        // The floor and the ceiling are the same slab, but only one is hidden from above, and one hangs under its origin.
        Assert.Single(plan.Pieces, p => p.Id.StartsWith("floor"));
        Assert.Single(plan.Pieces, p => p.Id.StartsWith("ceiling"));
        var plain = plan.Pieces.Single(p => p.Id == "wall-plaster-100x260");
        Assert.True(plan.Instances.Count(i => i.Piece == plain.Id) >= 20);
        Assert.Equal(plan.Pieces.Count, plan.Pieces.Select(p => p.Recipe["parts"]!.ToJsonString() + p.Role).Distinct().Count());
        // A different material is a different piece.
        Assert.True(Plan(Recipe($$""" "rooms": [ {{room}}, {{room.Replace("\"walls\": \"plaster\"", "\"at\": [20, 0, 0], \"walls\": \"wood\"")}} ] """)).Pieces.Count > plan.Pieces.Count);
        Assert.Equal(plan.Instances.Count, plan.Instances.Select(i => i.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void TwoRoomsShareAWallWithoutOverlapOrGap()
    {
        const string shared = """ "walls": "plaster", "floor": "wood", "ceiling": "wood" """;
        var plan = Plan(Recipe($$"""
            "rooms": [ { "name": "A", "size": [4, 5], {{shared}}, "openings": [ { "wall": "left", "kind": "door", "width": 1, "height": 2 } ] },
                       { "name": "B", "at": [3.62, 0, 0], "size": [3, 5], {{shared}}, "skip": ["right"] } ]
            """));
        // From room A's right wall to room B's left one, at every height.
        for (float x = -2.1137f; x < 5.23f; x += .0531f)
            for (float z = -2.6137f; z < 2.62f; z += .0831f)
            {
                Assert.True(Solids(plan, new(x, -.05f, z)) == 1, $"floor at {x}, {z}");
                Assert.True(Solids(plan, new(x, 2.65f, z)) == 1, $"ceiling at {x}, {z}");
                bool wall = x < -2 || x > 5.12f || MathF.Abs(z) > 2.5f || x > 2 && x < 2.12f && MathF.Abs(z) > .5f;
                Assert.True(Solids(plan, new(x, 1.0001f, z)) == (wall ? 1 : 0), $"wall at {x}, {z}");
            }
    }

    [Fact]
    public void AWindowPaneFillsItsOpening()
    {
        var plan = Plan(Recipe(Room(""" "openings": [ { "wall": "front", "kind": "window", "width": 1.4, "height": 1.1, "sill": 0.9, "glass": "glass" } ] """)));
        var window = plan.Pieces.Single(p => p.Id.StartsWith("window"));
        Assert.Equal(["plaster", "glass"], window.Recipe["parts"]!.AsArray().Select(p => (string)p!["material"]!));
        Assert.Equal(["plaster", "glass"], window.Recipe["materials"]!.AsObject().Select(m => m.Key));
        for (float x = -.699f; x < .7f; x += .05f) for (float y = .901f; y < 2; y += .05f) Assert.Equal(1, Solids(plan, new(x, y, 2.56f), "window"));
        PropRecipe.Check(window.Recipe.ToJsonString());
    }

    // ---------------------------------------------------------------- settings and pieces

    void WriteShelf(string name = "shelf") => File.WriteAllText(Path.Combine(folder, name + ".json"), """
        { "format": "aRigStudio prop 2", "name": "Shelf", "settings": [ { "name": "width", "default": 1, "low": 0.5, "high": 2 }, { "name": "size", "default": 1, "choices": { "Small": 1, "Extra large": 3 } } ],
          "materials": { "oak": { "color": "#AA8855" } }, "parts": [ { "shape": "box", "size": ["=width", "=size", 0.5], "material": "oak" } ] }
        """);

    [Fact]
    public void SettingsFormulasAndWhenWorkEverywhere()
    {
        WriteShelf();
        string json = Recipe("""
            "settings": [ { "name": "width", "default": 4, "low": 3, "high": 8 }, { "name": "door", "default": 1, "choices": { "No": 0, "Yes": 1 } }, { "name": "seats", "default": 2, "low": 0, "high": 9, "step": 1 } ],
            "pieces": { "shelf": { "recipe": "shelf", "with": { "width": "=width / 4", "SIZE": "Extra large" } },
                        "seat": { "when": "=seats", "parts": [ { "name": "Seat", "shape": "box", "size": ["=width / 8", 0.4, 0.4], "at": [0, 0.2, 0], "material": "wood" }, { "shape": "box", "size": [1, 1, 1], "when": 0 } ] } },
            "rooms": [ { "size": ["=width", 5], "walls": "plaster", "openings": [ { "wall": "front", "kind": "door", "width": 1, "height": 2, "when": "=door" } ] } ],
            "place": [ { "piece": "shelf", "at": ["=width / 2 - 1", 0, 0], "turn": "=width * 10" },
                       { "piece": "seat", "at": [0, 0, 1], "when": "=seats", "repeat": { "count": "=max(1, seats)", "step": [0, 0, "=width / 4"] } } ],
            "views": [ { "at": [0, 1.6, "=width / 2"], "look": [0, 1, 0] }, { "at": [0, 1, 1], "look": [0, 0, 0], "when": 0 } ]
            """);
        var plan = Plan(json);
        Assert.Contains(plan.Pieces, p => p.Id.StartsWith("door"));
        Assert.Equal((1f, 3f), (plan.Pieces.Single(p => p.Id == "shelf").High.X * 2, plan.Pieces.Single(p => p.Id == "shelf").High.Y * 2));
        var seat = plan.Pieces.Single(p => p.Id == "seat");
        Assert.Equal(.5, (double)Assert.Single(seat.Recipe["parts"]!.AsArray())!["size"]![0]!);
        Assert.Equal([(new V(0, 0, 1), "seat"), (new V(0, 0, 2), "seat 2")], plan.Instances.Where(i => i.Piece == "seat").Select(i => (i.At, i.Name)));
        Assert.Equal((new V(1, 0, 0), new V(0, 40, 0)), plan.Instances.Where(i => i.Piece == "shelf").Select(i => (i.At, i.Turn)).Single());
        Assert.Equal(2, Assert.Single(plan.Views).At.Z);
        Assert.False(plan.Pieces.Any(p => p.Recipe.ContainsKey("settings")) || plan.ToJson().ToJsonString().Contains("\"="));

        var other = Plan(json, ("width", 6), ("door", 0), ("seats", 0));
        Assert.DoesNotContain(other.Pieces, p => p.Id.StartsWith("door") || p.Id == "seat");
        Assert.Equal(3, other.Views[0].At.Z);
        Assert.Contains("which its \"when\" switches off at these settings",
            Assert.Throws<InvalidDataException>(() => Plan(json.Replace("\"at\": [0, 0, 1], \"when\": \"=seats\"", "\"at\": [0, 0, 1]"), ("seats", 0))).Message);
        Assert.Contains("width goes from 3 to 8", Assert.Throws<InvalidDataException>(() => Plan(json, ("width", 20))).Message);
        // Later items keep their number in messages when an earlier one is switched off.
        Assert.Contains("Room 2 height", Refused(Recipe(""" "rooms": [ { "when": 0, "size": [1, 1] }, { "size": [4, 4], "walls": "wood", "height": 99 } ] """)));
    }

    [Fact]
    public void IdsAreSafeFileNamesAndUnique()
    {
        WriteShelf();
        const string parts = """ "parts": [ { "shape": "box", "size": [1, 1, 1] } ] """;
        string[] names = ["Oak Table", "oak-table", "ground", "CON", "日本", "shelf A", "shelf B", new string('x', 80), new string('é', 40)];
        string pieces = string.Join(",", names.Select(n => $"\"{n}\": {{ {(n.StartsWith("shelf") ? "\"recipe\": \"shelf\"" : parts)} }}"));
        var plan = Plan(Recipe($$""" "pieces": { {{pieces}} } """, Placed(string.Join(",", names.Select((n, i) => $$"""{ "piece": "{{n}}", "at": [{{i * 3}}, 0, 0] }""")))));
        Assert.Equal(["oak-table", "oak-table-2", "ground-2", "piece-con", "piece", "shelf-a", "shelf-b"], plan.Pieces.Take(7).Select(p => p.Id));
        Assert.All(plan.Pieces, p => Assert.Matches("^[a-z0-9-]{1,60}$", p.Id));
        Assert.Equal(plan.Pieces.Count, plan.Pieces.Select(p => p.Id).Distinct().Count());
    }

    [Fact]
    public void GroundCarriesPlacedPiecesAndTheirLook()
    {
        var plan = Plan(Recipe(Land, Box, Placed("""{ "piece": "box", "name": "Post", "at": [1, 0.25, 0], "onGround": true, "repeat": { "count": 3, "step": [2, 0, 0] } }, { "piece": "box", "at": [-5, 0, 0] }"""),
            """ "scatter": [ { "name": "Rocks", "pieces": ["box"], "count": 4, "size": [18, 18] } ] """));
        Assert.Equal([.75f, .75f, .75f, 0], plan.Instances.Take(4).Select(i => i.At.Y));
        Assert.Equal(["Post", "Post 2", "Post 3", "box"], plan.Instances.Take(4).Select(i => i.Name));
        Assert.Equal(["Rocks", "Rocks 2", "Rocks 3", "Rocks 4"], plan.Instances.Skip(4).Select(i => i.Name));
        var ground = plan.ToJson()["ground"]!;
        Assert.Equal((21, 21, 441, 400), ((int)ground["columns"]!, (int)ground["rows"]!, ground["heights"]!.AsArray().Count, ground["cells"]!.AsArray().Count));
        Assert.Equal((-10f, -10f), ((float)ground["origin"]![0]!, (float)ground["origin"]![1]!));
        Assert.Equal("""{"name":"wood","color":"#886644","rough":0.6}""", ground["materials"]![0]!.ToJsonString());
        Assert.Null(Plan(Recipe(Room())).ToJson()["ground"]);
        // A room standing in the ground is worth a warning; one lifted clear of it is not.
        Assert.Contains("the ground comes up to or through its floor", Assert.Single(Plan(Recipe(Land, Room("\"floor\": \"wood\""))).Warnings));
        Assert.Empty(Plan(Recipe(Land, Room("\"floor\": \"wood\", \"at\": [0, 0.52, 0]"))).Warnings);
    }

    // ---------------------------------------------------------------- turning and overlaps

    [Fact]
    public void QuaternionsTurnTheWayBuildPropDoes()
    {
        foreach (V turn in new V[] { new(0, 0, 0), new(90, 0, 0), new(0, 90, 0), new(0, 0, 90), new(30, -45, 110), new(-170, 80, 25), new(0, 720, 0) })
        {
            // build_prop.turn_matrix: Rz * Ry * Rx for column vectors, written out by hand.
            double x = turn.X * Math.PI / 180, y = turn.Y * Math.PI / 180, z = turn.Z * Math.PI / 180;
            V Expected(V p)
            {
                (double px, double py, double pz) = (p.X, p.Y * Math.Cos(x) - p.Z * Math.Sin(x), p.Y * Math.Sin(x) + p.Z * Math.Cos(x));
                (px, pz) = (px * Math.Cos(y) + pz * Math.Sin(y), -px * Math.Sin(y) + pz * Math.Cos(y));
                return new((float)(px * Math.Cos(z) - py * Math.Sin(z)), (float)(px * Math.Sin(z) + py * Math.Cos(z)), (float)pz);
            }
            var plan = Plan(Recipe(Box, Placed(string.Create(CultureInfo.InvariantCulture, $$"""{ "piece": "box", "at": [0, 0, 0], "turn": [{{turn.X}}, {{turn.Y}}, {{turn.Z}}] }"""))));
            var q = PlaceBuilder.Layout(plan, Report(plan), id => id, [])["instances"]![0]!["quaternion"]!.AsArray().Select(v => (double)v!).ToArray();
            Assert.Equal(1, q.Sum(v => v * v), 1e-5);
            foreach (V p in new[] { V.UnitX, V.UnitY, V.UnitZ, new V(1, 2, 3) })
            {
                // p' = p + 2w(u x p) + 2u x (u x p), glTF's own rule.
                V u = new((float)q[0], (float)q[1], (float)q[2]), t = 2 * V.Cross(u, p);
                Assert.True(V.Distance(Expected(p), p + (float)q[3] * t + V.Cross(u, t)) < 1e-4f, $"{turn}");
            }
        }
    }

    [Fact]
    public void ClearOverlapsAreMentionedButNotRefused()
    {
        string At(string name, string at, string more = "") => $$"""{ "piece": "box", "name": "{{name}}", "at": [{{at}}]{{more}} }""";
        List<string> Said(params string[] items) => Plan(Recipe(Box, Room(""" "openings": [ { "wall": "front", "kind": "door", "width": 1.4, "height": 2 } ] """), Placed(string.Join(",", items)))).Warnings;
        // Touching, just brushing, standing in a doorway, and corners that only meet when the turn is ignored.
        Assert.Empty(Said(At("A", "0, 0, 0"), At("B", "1, 0, 0"), At("C", "0, 0.97, 0"), At("D", "1.4, 0, 3.3"), At("E", "1.25, 0, 1.25", ", \"turn\": 45"), At("F", "-1, 0, -1", ", \"turn\": 45")));
        Assert.Contains("\"D\" stands in the way of the door in the front wall of room \"Hall\"", Assert.Single(Said(At("D", "0, 0, 2.5"))));
        string one = Assert.Single(Said(At("Bed", "0, 0, 0"), At("Lamp", "0.8, 0, 0")));
        Assert.Contains("\"Bed\" runs 0.20 m into \"Lamp\"", one);
        Assert.Contains("\"Bed\" runs 0.30 m into the right wall of room \"Hall\"", Assert.Single(Said(At("Bed", "-1.8, 0, 0"))));
        // A long list is cut short, at eight lines in all.
        var many = Said([.. Enumerable.Range(0, 12).Select(i => At("Crate", $"0, 0, {(i * .1).ToString(CultureInfo.InvariantCulture)}"))]);
        Assert.Equal(8, many.Count);
        Assert.Contains("more overlaps", many[^1]);
        Assert.Contains("\"box\" is listed but not used", Assert.Single(Plan(Recipe(Box, Room())).Warnings));
    }

    // ---------------------------------------------------------------- the same everywhere

    [Fact]
    public void ThePlanIsTheSameEveryTimeAndInEveryLanguage()
    {
        WriteShelf();
        string json = Recipe(Land, """ "pieces": { "shelf": { "recipe": "shelf", "with": { "width": 0.75 } } } """,
            Room(""" "module": 0.7, "floor": "wood", "openings": [ { "wall": "left", "kind": "window", "width": 1.25, "height": 1.1, "at": 0.3 } ] """),
            Placed("""{ "piece": "shelf", "at": [0.1, 0.2, 0.3], "turn": [12.5, 33.3, 1], "scale": 1.15, "onGround": true }"""),
            """ "scatter": [ { "pieces": ["shelf"], "count": 5, "size": [18, 18], "turn": "any", "scale": [0.8, 1.2] } ] """);
        string first = Plan(json).ToJson().ToJsonString();
        Assert.Equal(first, Plan(json).ToJson().ToJsonString());
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new("de-DE");
            var plan = Plan(json);
            Assert.Equal(first, plan.ToJson().ToJsonString());
            Assert.Contains(plan.Pieces, p => p.Id == "wall-plaster-70x260");
            Assert.Contains("height is 0.25,", Refused(Recipe(Room("\"height\": 0.25"))));
            Assert.Contains("\"turn\":[12.5,33.3,1]", PlaceBuilder.Layout(plan, Report(plan), id => id, []).ToJsonString());
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    // ---------------------------------------------------------------- files

    static PlaceReport Report(PlacePlan plan) => new(plan.Name, "9.9",
        [.. plan.Pieces.Select(p => new PlacePieceReport(p.Id, 8, 12, [p.Low.X, p.Low.Y, p.Low.Z], [p.High.X, p.High.Y, p.High.Z], 1))], plan.Instances.Count, 12, [1, 2, 3], []);

    // The start of a GLB, as far as the names of its meshes.
    static byte[] Glb(params string[] meshes)
    {
        byte[] json = System.Text.Encoding.UTF8.GetBytes(new JsonObject { ["meshes"] = new JsonArray([.. meshes.Select(m => new JsonObject { ["name"] = m })]) }.ToJsonString());
        return [.. "glTF"u8, 2, 0, 0, 0, .. BitConverter.GetBytes(20 + json.Length), .. BitConverter.GetBytes(json.Length), .. "JSON"u8, .. json];
    }

    // Stands in for Blender: writes the files build_place.py would, except those a test holds back.
    static Func<IEnumerable<string>, (int, List<string>)> FakeBlender(PlacePlan plan, List<string>? seen = null, string? missing = null, string? error = null) => settings =>
    {
        var a = settings.ToList();
        seen?.AddRange(a);
        string After(string name) => a[a.IndexOf(name) + 1];
        string made = After("--out"), views = After("--views");
        Assert.Equal(plan.ToJson().ToJsonString(), File.ReadAllText(After("--plan")));
        Directory.CreateDirectory(Path.Combine(made, "pieces"));
        Directory.CreateDirectory(views);
        foreach (string file in plan.Pieces.Select(p => $"pieces/{p.Id}.glb").Append(plan.Ground == null ? "" : "pieces/ground.glb").Append(After("--name") + ".glb"))
            if (file.Length > 0 && file != missing) File.WriteAllBytes(Path.Combine(made, file), Glb($"UCX_{Path.GetFileNameWithoutExtension(file)}_01", "Solid_glass", "Solid"));
        if (error != null) return (3, ["noise", "ARIG-ERROR: " + error]);
        int w = int.Parse(a[a.IndexOf("--panel") + 1]), h = int.Parse(a[a.IndexOf("--panel") + 2]);
        foreach (string picture in new[] { "overview", "plan" }.Concat(plan.Views.Select((_, i) => $"view{i + 1}")))
            File.WriteAllBytes(Path.Combine(views, picture + ".png"), Png.Write(new int[w * h], w, h));
        File.WriteAllText(After("--report"), System.Text.Json.JsonSerializer.Serialize(Report(plan), new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase }));
        return (0, []);
    };

    static string[] Files(string folder) => [.. Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(folder, f).Replace('\\', '/')).Order(StringComparer.Ordinal)];

    [Fact]
    public void AFinishedPlaceFillsItsFolderAndClearsOnlyItsOwnOldPieces()
    {
        string home = Path.Combine(folder, "out", "motel");
        var first = Plan(Recipe(Box, Land, Placed("""{ "piece": "box", "at": [1, 0, 2], "turn": 90, "scale": 2 }"""), """ "views": [ { "at": [0, 1, 3], "look": [0, 1, 0] } ] """));
        var seen = new List<string>();
        PlaceBuilder.Build(first, home, true, 90, 60, FakeBlender(first, seen));
        // The script that puts the place in an Unreal level comes along, next to the layout it reads.
        Assert.Contains(PlaceBuilder.LayoutFormat, File.ReadAllText(Path.Combine(home, "place_in_unreal.py")));
        Assert.Contains("--unreal", seen);
        Assert.Equal(["layout.json", "motel-sheet.png", "motel.glb", "pieces/box.glb", "pieces/ground.glb", "place_in_unreal.py"], Files(home));
        var layout = JsonNode.Parse(File.ReadAllText(Path.Combine(home, "layout.json")))!;
        Assert.Equal(["format", "name", "units", "pieces", "instances", "ground", "files", "placeId"], layout.AsObject().Select(p => p.Key));
        string id = layout["placeId"]!.ToString();
        Assert.True(Guid.TryParseExact(id, "N", out _));
        string other = Path.Combine(folder, "another");
        PlaceBuilder.Build(first, other, true, 90, 60, FakeBlender(first));
        Assert.NotEqual(id, JsonNode.Parse(File.ReadAllText(Path.Combine(other, "layout.json")))!["placeId"]!.ToString());
        Assert.Equal("""{"id":"box","file":"pieces/box.glb","mesh":"Solid","low":[-0.5,0,-0.5],"high":[0.5,1,0.5],"collision":1}""", layout["pieces"]![0]!.ToJsonString());
        Assert.Equal("""{"piece":"box","name":"box","at":[1,0,2],"turn":[0,90,0],"quaternion":[0,0.707107,0,0.707107],"scale":2}""", layout["instances"]![0]!.ToJsonString());
        Assert.Equal("""{"file":"pieces/ground.glb"}""", layout["ground"]!.ToJsonString());

        // Files of the user's own stay, and so does one that an edited layout points at.
        File.WriteAllText(Path.Combine(home, "notes.txt"), "mine");
        File.WriteAllText(Path.Combine(home, "pieces", "mine.glb"), "mine");
        File.WriteAllText(Path.Combine(folder, "out", "precious.glb"), "mine");
        layout["files"]!.AsArray().Add("pieces/../../precious.glb");
        File.WriteAllText(Path.Combine(home, "layout.json"), layout.ToJsonString());
        var second = Plan(Recipe(Room()));
        seen.Clear();
        PlaceBuilder.Build(second, home, false, 90, 60, FakeBlender(second, seen));
        Assert.Equal(id, JsonNode.Parse(File.ReadAllText(Path.Combine(home, "layout.json")))!["placeId"]!.ToString());
        Assert.DoesNotContain("--unreal", seen);
        Assert.Equal(new[] { "layout.json", "motel-sheet.png", "motel.glb", "notes.txt", "pieces/mine.glb" }.Concat(second.Pieces.Select(p => $"pieces/{p.Id}.glb")).Order(StringComparer.Ordinal), Files(home));
        Assert.True(File.Exists(Path.Combine(folder, "out", "precious.glb")));
        Assert.Null(JsonNode.Parse(File.ReadAllText(Path.Combine(home, "layout.json")))!["ground"]);
        // Nothing half-done is left beside it.
        Assert.Equal(["motel"], Directory.GetDirectories(Path.Combine(folder, "out")).Select(Path.GetFileName));
    }

    [Fact]
    public void AFailedBuildLeavesTheOldOneAlone()
    {
        string home = Path.Combine(folder, "motel");
        var plan = Plan(Recipe(Box, Placed("""{ "piece": "box", "at": [0, 0, 0] }""")));
        Assert.Contains("could not build the place: too thin", Assert.Throws<InvalidOperationException>(() => PlaceBuilder.Build(plan, home, false, 90, 60, FakeBlender(plan, error: "too thin"))).Message);
        Assert.False(Directory.Exists(home));
        PlaceBuilder.Build(plan, home, false, 90, 60, FakeBlender(plan));
        foreach (string file in Files(home).Where(f => f != "layout.json")) File.WriteAllText(Path.Combine(home, file), "old");
        string layout = File.ReadAllText(Path.Combine(home, "layout.json"));
        void Untouched()
        {
            Assert.Equal(["layout.json", "motel-sheet.png", "motel.glb", "pieces/box.glb"], Files(home));
            Assert.All(Files(home).Where(f => f != "layout.json"), f => Assert.Equal("old", File.ReadAllText(Path.Combine(home, f))));
            Assert.Equal(layout, File.ReadAllText(Path.Combine(home, "layout.json")));
            Assert.Equal([home], Directory.GetDirectories(folder));
        }
        Assert.Throws<InvalidOperationException>(() => PlaceBuilder.Build(plan, home, false, 90, 60, FakeBlender(plan, error: "too thin")));
        Untouched();
        Assert.Contains("without saving pieces/box.glb", Assert.Throws<InvalidOperationException>(() => PlaceBuilder.Build(plan, home, false, 90, 60, FakeBlender(plan, missing: "pieces/box.glb"))).Message);
        Untouched();

        // One file that can't be replaced puts back the ones that already were.
        string built = Path.Combine(folder, "..", Path.GetFileName(folder) + "-built");
        Directory.CreateDirectory(Path.Combine(built, "pieces"));
        try
        {
            foreach (string file in new[] { "motel.glb", "pieces/box.glb", "layout.json" }) File.WriteAllText(Path.Combine(built, file), "new");
            Directory.CreateDirectory(Path.Combine(home, "pieces", "new.glb"));
            File.WriteAllText(Path.Combine(built, "pieces", "new.glb"), "new");
            Assert.Contains("left as it was", Assert.Throws<IOException>(() => PlaceBuilder.Install(built, home, ["motel.glb", "pieces/box.glb", "pieces/new.glb", "layout.json"])).Message);
            Directory.Delete(Path.Combine(home, "pieces", "new.glb"));
            Untouched();
        }
        finally { Directory.Delete(built, true); }

        File.WriteAllText(Path.Combine(home, "layout.json"), "{ \"mine\": 1 }");
        Assert.Contains("layout.json that aRigStudio did not write", Assert.Throws<InvalidDataException>(() => PlaceBuilder.CheckOutput(home, plan, false)).Message);
        File.WriteAllText(Path.Combine(folder, "taken"), "");
        Assert.Contains("there is a file with that name", Assert.Throws<InvalidDataException>(() => PlaceBuilder.CheckOutput(Path.Combine(folder, "taken"), plan, false)).Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4)]
    public void TheSheetShowsEveryPictureWithItsLabel(int count)
    {
        static (int[], int, int) Filled(int colour) => (Enumerable.Repeat(unchecked((int)0xff000000) | colour, 300 * 200).ToArray(), 300, 200);
        var views = Enumerable.Range(0, count).Select(i => ($"Door {i + 1}", Filled(0x0000f0 + i))).ToArray();
        var (sheet, w, h) = PlaceBuilder.Compose(Filled(0xff0000), Filled(0x00ff00), views);
        Assert.Equal(500, w);
        Assert.Equal(sheet.Length, w * h);
        Assert.Equal(300 * 200, sheet.Count(p => p == 0xff0000));
        // The plan keeps its shape at two thirds the size, less the dividing line.
        Assert.InRange(sheet.Count(p => p == 0x00ff00), 199 * 133, 200 * 133);
        if (count == 0) Assert.Equal(234, h); else Assert.True(h > 234 + 34);
        for (int i = 0; i < count; i++)
        {
            Assert.InRange(sheet.Count(p => p == 0xf0 + i), 1000, 300 * 200);
            Assert.Contains(0xdfe6f2, Enumerable.Range(0, 34 * w).Where(k => k % w / (w / count) == i).Select(k => sheet[234 * w + k]));
        }
        // A see-through picture shows the backdrop.
        var clear = PlaceBuilder.Compose((new int[300 * 200], 300, 200), Filled(0), []);
        int y = 34 + 100, c = 37 + (int)(15f * y / 234);
        Assert.Equal((c << 16) + ((c + 4) << 8) + c + 13, clear.rgb[y * 500 + 150]);
    }

    // ---------------------------------------------------------------- instructions

    [Theory]
    [InlineData("hall", "hall", "", "hall", false)]
    [InlineData("hall as big", "hall", "", "big", false)]
    [InlineData("hall for unreal", "hall", "", "hall", true)]
    [InlineData("hall for Unreal as big", "hall", "", "big", true)]
    [InlineData("hall as big for unreal", "hall", "", "big", true)]
    [InlineData("hall with a=1 b=2 for unreal as big hall", "hall", "a=1 b=2", "big hall", true)]
    [InlineData("hall for unreal with a=1 as big", "hall", "a=1", "big", true)]
    [InlineData("hall as big with a=1 for unreal", "hall", "a=1", "big", true)]
    [InlineData("hall with a = 1 for unreal", "hall", "a = 1", "hall", true)]
    [InlineData("house for sale", "house for sale", "", "house for sale", false)]
    [InlineData("house for sale for unreal", "house for sale", "", "house for sale", true)]
    [InlineData("house for unreal estate", "house for unreal estate", "", "house for unreal estate", false)]
    [InlineData("map for unreal", "map for unreal", "", "map for unreal", false)]
    [InlineData("map for unreal as m", "map for unreal", "", "m", false)]
    [InlineData("map for unreal for unreal", "map for unreal", "", "map for unreal", true)]
    [InlineData("hall for sale as sign for shop", "hall for sale", "", "sign for shop", false)]
    [InlineData("room with view for unreal", "room with view", "", "room with view", true)]
    public void NamesSettingsUnrealAndOutputCombine(string words, string name, string changes, string output, bool unreal)
    {
        foreach (string verb in new[] { "build-place", "build-prop" })
        {
            var w = Session.TakeUnreal([verb, .. words.Split(' ')], n => n == "map for unreal", out bool asked);
            Assert.Equal((name, changes, output), Session.ReadBuild(w, "example"));
            Assert.Equal(unreal, asked);
        }
    }

    // Finding no Blender where the setting points is the last thing checked, so it proves the rest was understood.
    void WithoutBlender(Action<Func<string, string>, Session> check)
    {
        string? before = Environment.GetEnvironmentVariable(BlenderBridge.Setting);
        try
        {
            Environment.SetEnvironmentVariable(BlenderBridge.Setting, Path.Combine(folder, "no-blender.exe"));
            var session = new Session { Folder = folder };
            check(line => Assert.ThrowsAny<Exception>(() => session.Run(line)).Message, session);
        }
        finally { Environment.SetEnvironmentVariable(BlenderBridge.Setting, before); }
    }

    [Fact]
    public void BuildPlaceChecksEverythingBeforeItLooksForBlender()
    {
        Directory.CreateDirectory(Path.Combine(folder, "places"));
        string sized = Recipe(""" "settings": [ { "name": "width", "default": 4, "low": 3, "high": 8 } ] """, Room().Replace("[4, 5]", "[\"=width\", 5]"));
        File.WriteAllText(Path.Combine(folder, "places", "hall.json"), sized);
        File.WriteAllText(Path.Combine(folder, "places", "map for unreal.json"), sized);
        File.WriteAllText(Path.Combine(folder, "places", "bad.json"), Recipe(Room("\"wide\": 1")));
        File.WriteAllText(Path.Combine(folder, "taken"), "");
        WithoutBlender((says, session) =>
        {
            string start = session.Scene.Pack();
            Assert.Contains("Write it like this: build-place", says("build-place"));
            Assert.Contains("Could not find the place recipe \"cellar\"", says("build-place cellar"));
            Assert.Contains("has \"wide\"", says("build-place bad for unreal"));
            Assert.Contains("width goes from 3 to 8", says("build-place hall with width=99 for unreal as big"));
            Assert.Contains("no setting called \"height\"", says("build-place hall with height=2"));
            Assert.Contains("Say what to change", says("build-place hall with"));
            Assert.Contains("Name the place first", says("build-place with width=4"));
            Assert.Contains("there is a file with that name", says("build-place hall as taken"));
            foreach (string output in new[] { ".", "..", "out/..", "/" }) Assert.Contains("Name a folder", says("build-place hall as " + output));
            foreach (string line in new[] { "hall", "hall as big hall", "hall with width=5 for unreal as big", "hall for unreal", "map for unreal", "map for unreal for unreal", "hall as out/big/", "places/hall.json" })
                Assert.Contains("there is no file there", says("build-place " + line));
            Assert.Equal(start, session.Scene.Pack());
            Assert.Contains("build-place, place-settings", says("nonsense"));
        });
        Assert.Equal(["places", "taken"], Directory.GetFileSystemEntries(folder).Select(Path.GetFileName).Order());
    }

    [Fact]
    public void BuildPropTakesForUnrealWithoutLosingOldNames()
    {
        WriteShelf();
        WriteShelf("sign for sale");
        WriteShelf("sign for unreal");
        WithoutBlender((says, _) =>
        {
            foreach (string line in new[] { "shelf for unreal", "shelf with width=1 for unreal as big", "shelf for unreal as big", "sign for sale", "sign for sale for unreal", "sign for unreal", "sign for unreal as big" })
                Assert.Contains("there is no file there", says("build-prop " + line));
            Assert.Contains("width goes from 0.5 to 2", says("build-prop shelf with width=5 for unreal"));
        });
    }

    [Fact]
    public void PlaceSettingsListsRecipesAndWhatTheyOffer()
    {
        // The search also looks above the working folder, so other places may be listed too.
        Assert.DoesNotContain(PlaceRecipe.Library(folder), p => p.StartsWith(folder));
        Directory.CreateDirectory(Path.Combine(folder, "places"));
        Assert.DoesNotContain(PlaceRecipe.Library(folder), p => p.StartsWith(folder));
        var session = new Session { Folder = folder };
        session.Run("place-settings");
        Assert.Contains("lace recipes", session.Log[0]);

        File.WriteAllText(Path.Combine(folder, "places", "hall.json"), Recipe(""" "settings": [ { "name": "width", "label": "Width in metres", "default": 4, "low": 3, "high": 8 } ] """, Room().Replace("[4, 5]", "[\"=width\", 5]")));
        File.WriteAllText(Path.Combine(folder, "places", "yard.json"), Recipe(Land));
        File.WriteAllText(Path.Combine(folder, "places", "broken.json"), "{ \"name\": ");
        session.Log.Clear();
        session.Run("place-settings");
        Assert.Contains(session.Log, l => l.Contains("hall: Test place. Settings: width."));
        Assert.Contains(session.Log, l => l.Contains("yard: Test place. No settings."));
        Assert.Contains(session.Log, l => l.Contains("broken: can't be read."));
        session.Log.Clear();
        session.Run("place-settings hall");
        var plan = Plan(File.ReadAllText(Path.Combine(folder, "places", "hall.json")));
        Assert.Contains($"{plan.Pieces.Count} different pieces used {plan.Instances.Count} times at its starting settings", session.Log[0]);
        Assert.Contains("width: Width in metres. From 3 to 8. Starts at 4.", session.Log[1]);
        Assert.Equal("Build it with: build-place hall with width=8", session.Log[2]);
        session.Log.Clear();
        session.Run("place-settings yard");
        Assert.Contains("0 different pieces used 0 times, and ground", session.Log[0]);
        Assert.Contains("no settings", session.Log[1]);
    }

    // The places that ship, with every setting at both ends: they read cleanly, everything scattered
    // fits and nothing runs into anything else.
    [Theory]
    [InlineData("motel-room")]
    [InlineData("two-storey-house")]
    [InlineData("market-lane")]
    public void ThePlacesThatShipWorkAcrossTheirSettings(string name)
    {
        string path = PlaceRecipe.FindPath(name);
        Assert.Equal("places", Path.GetFileName(Path.GetDirectoryName(path)));
        var place = PlaceRecipe.Open(File.ReadAllText(path));
        var tries = new List<Dictionary<string, double>> { new() };
        foreach (var setting in place.Settings) tries = [.. tries.SelectMany(t => new[] { setting.Low, setting.High }.Select(v => new Dictionary<string, double>(t) { [setting.Name] = v }))];
        foreach (var asked in tries.Append([]))
        {
            var plan = PlaceBuilder.Plan(place, asked);
            Assert.True(plan.Warnings.Count == 0, string.Join(", ", asked) + ": " + string.Join("\n", plan.Warnings));
            Assert.True(plan.Pieces.Count < plan.Instances.Count);
        }
    }
}
