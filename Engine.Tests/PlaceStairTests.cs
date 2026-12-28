using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Studio.Tests;

// Floors above each other, the openings between them, and stairs a player can walk up.
[Trait("Category", "Slow")]
public sealed class PlaceStairTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "arig-stairs-" + Guid.NewGuid().ToString("N"));
    public PlaceStairTests() => Directory.CreateDirectory(folder);
    public void Dispose() => Directory.Delete(folder, true);

    const string Crate = """ "crate": { "parts": [ { "shape": "box", "size": [0.4, 0.4, 0.4], "at": [0, 0.2, 0], "material": "wood" } ] } """;

    static PlacePlan Plan(string rooms, string stairs = "", string place = "", string extra = "") => PlaceBuilder.Plan(PlaceRecipe.Open($$"""
        { "format": "aRigStudio place 1", "name": "House",
          "materials": { "wood": { "color": "#8A6A52" }, "plaster": { "color": "#D8D2C4" }, "metal": { "color": "#556677" } },
          "pieces": { {{(place == "" && !extra.Contains("scatter") ? "" : Crate)}} }, {{(extra == "" ? "" : extra + ",")}}
          "rooms": [ {{rooms}} ], "stairs": [ {{stairs}} ], "place": [ {{place}} ] }
        """));
    static string Refused(string rooms, string stairs = "") => Assert.Throws<InvalidDataException>(() => Plan(rooms, stairs)).Message;

    const string Slabs = "\"floor\": \"wood\", \"ceiling\": \"plaster\"";
    static string Room(string name, string more = Slabs) => $$"""{ "name": "{{name}}", "size": [7, 7], "walls": "plaster", {{more}} }""";
    static string Upper(string more = Slabs) => Room("Up", "\"on\": \"Down\", " + more);
    static readonly string House = Room("Down") + "," + Upper();
    static string Stairs(string more, string at = "0, 0, 2") => $$"""{ "name": "Main", "at": [{{at}}], "from": "Down", "to": "Up", "material": "wood"{{(more == "" ? "" : ", " + more)}} }""";
    static string Placed(string at) => $$"""{ "piece": "crate", "name": "C", "at": [{{at}}] }""";

    // The boxes of the rooms, where they stand.
    static List<(string Name, V Low, V High)> Boxes(PlacePlan plan, string kinds = "wall door window floor ceiling") =>
    [
        .. from i in plan.Instances
           where kinds.Split(' ').Contains(i.Piece.Split('-')[0])
           from part in plan.Pieces.Single(p => p.Id == i.Piece).Recipe["parts"]!.AsArray()
           let turned = i.Turn.Y != 0
           let at = Read(part!["at"]!)
           let size = Read(part["size"]!) / 2
           let middle = i.At + (turned ? new V(-at.Z, at.Y, at.X) : at)
           let half = turned ? new V(size.Z, size.Y, size.X) : size
           select (i.Name, middle - half, middle + half)
    ];
    static V Read(JsonNode three) => new((float)(double)three[0]!, (float)(double)three[1]!, (float)(double)three[2]!);
    static bool In((string, V Low, V High) box, V p) => p.X > box.Low.X && p.X < box.High.X && p.Y > box.Low.Y && p.Y < box.High.Y && p.Z > box.Low.Z && p.Z < box.High.Z;

    // ---------------------------------------------------------------- floors above each other

    [Fact]
    public void AThingCanCountItsHeightFromAnUpperFloor()
    {
        string On(string more) => $$"""{ "piece": "crate", "name": "C", "at": [2, 0.1, 1], {{more}} }""";
        var plan = Plan(House, place: On("\"on\": \"Up\""));
        Assert.Equal(2.94f, plan.Instances.Single(i => i.Name == "C").At.Y, .001f);
        Assert.Contains("\"Attic\", but no room has that name", Assert.Throws<InvalidDataException>(() => Plan(House, place: On("\"on\": \"Attic\""))).Message);
        Assert.Contains("both \"on\" and \"onGround\"", Assert.Throws<InvalidDataException>(() => Plan(House, place: On("\"on\": \"Up\", \"onGround\": true"))).Message);
    }

    static string Three(string stairs) => """
        { "format": "aRigStudio place 1", "name": "Tower", "materials": { "m": { "color": "#8A6A52" } },
          "rooms": [ { "name": "A", "size": [6, 8], "walls": "m", "floor": "m", "ceiling": "m" }, { "name": "B", "on": "A", "size": [6, 8], "walls": "m", "floor": "m", "ceiling": "m" },
            { "name": "C", "on": "B", "size": [6, 8], "walls": "m", "floor": "m", "ceiling": "m" } ],
          "stairs": [ { "from": "A", "to": "B", REST }, { "from": "B", "to": "C", REST } ] }
        """.Replace("REST", "\"material\": \"m\", \"guard\": \"m\", " + stairs);

    [Theory]
    [InlineData("\"under\": \"open\", \"at\": [-2.4, 0, 2.8]")]
    [InlineData("\"under\": \"open\", \"at\": [1, 0, 1], \"landing\": \"back\"")]
    public void ARailingLeavesTheNextStairsUpFree(string stairs)
    {
        var plan = PlaceBuilder.Plan(PlaceRecipe.Open(Three(stairs)));
        Assert.Empty(plan.Warnings);
        var made = plan.Instances.Where(i => i.Piece.StartsWith("stairs")).ToList();
        Assert.Equal(2, made.Count);
        var barriers = plan.Pieces.Single(p => p.Id == made[0].Piece).Recipe["parts"]!.AsArray().Where(p => (string?)p!["name"] == "Barrier").ToList();
        // Something is left of it at the sides, and nothing where the second stairs go up: their first
        // flight runs right over the first one's.
        Assert.NotEmpty(barriers);
        Assert.DoesNotContain(barriers, b =>
        {
            V at = Read(b!["at"]!), half = Read(b["size"]!) / 2;
            return at.X - half.X < .3f && at.X + half.X > -.3f && at.Z + half.Z > -1.2f && at.Z - half.Z < .8f;
        });
    }

    // The second stairs begin or end beside the opening of the first, 14 x 12 m rooms.
    static PlacePlan Beside(string second, string first = "\"at\": [0, 0, 2.5]") => PlaceBuilder.Plan(PlaceRecipe.Open(Three("\"at\": [0, 0, 2.5]").Replace("[6, 8]", "[14, 12]")
        .Replace("""{ "from": "A", "to": "B", "material": "m", "guard": "m", "at": [0, 0, 2.5] }""", $$"""{ "from": "A", "to": "B", "material": "m", "guard": "m", {{first}} }""")
        .Replace("""{ "from": "B", "to": "C", "material": "m", "guard": "m", "at": [0, 0, 2.5] }""", $$"""{ "material": "m", "guard": "m", "under": "open", {{second}} }""")));

    [Theory]
    [InlineData("\"from\": \"B\", \"to\": \"C\", \"at\": [1.2, 0, 0], \"turn\": 270")]
    [InlineData("\"from\": \"A\", \"to\": \"B\", \"at\": [5.3, 0, 0], \"turn\": 90")]
    public void ARailingStaysWhereOtherStairsOnlyStartOrEndBesideIt(string second)
    {
        static List<string> Bars(PlacePlan plan) => [.. plan.Pieces.Single(p => p.Id == plan.Instances.First(i => i.Piece.StartsWith("stairs")).Piece).Recipe["parts"]!.AsArray()
            .Where(p => (string?)p!["name"] == "Barrier").Select(p => p!.ToJsonString())];
        var plan = Beside(second);
        Assert.Equal(Bars(Beside("\"from\": \"B\", \"to\": \"C\", \"at\": [5, 0, 2.5]")), Bars(plan));
        Assert.Contains(plan.Warnings, w => w.Contains("railing of stairs"));
    }

    [Theory]
    [InlineData(1.6, .9)]
    [InlineData(1, 1.6)]
    public void StairsOfOtherWidthsAboveARailingAreNotInItsWay(double below, double above) =>
        Assert.Empty(Beside(FormattableString.Invariant($"\"from\": \"B\", \"to\": \"C\", \"at\": [-2.4, 0, 2.8], \"width\": {above}"), FormattableString.Invariant($"\"at\": [-2.4, 0, 2.8], \"width\": {below}")).Warnings);

    [Fact]
    public void SolidStairsOverOthersAreToldToBeOpen() =>
        Assert.Contains(PlaceBuilder.Plan(PlaceRecipe.Open(Three("\"at\": [-2.4, 0, 2.8]"))).Warnings, w => w.Contains("give the upper ones \"under\": \"open\""));

    [Fact]
    public void ARailingInTheWayIsMentioned()
    {
        const string guard = "\"guard\": \"metal\"";
        string table = """{ "piece": "crate", "name": "C", "on": "Up", "at": [0.55, 0, -0.5] }""";
        Assert.Contains(Plan(House, Stairs(guard), table).Warnings, w => w.Contains("\"C\" runs") && w.Contains("the railing of stairs \"Main\""));
        Assert.Empty(Plan(House, Stairs(""), table.Replace("0.55", "0.8")).Warnings);
        // Between the stairs and the wall there is too little room to get through a door.
        string house = Room("Down") + "," + Room("Up", "\"on\": \"Down\", " + Slabs + ", \"openings\": [ { \"wall\": \"left\", \"kind\": \"door\", \"at\": 0, \"width\": 1, \"height\": 2.1 } ]");
        Assert.Contains(Plan(house, Stairs(guard, "2.5, 0, 2")).Warnings, w => w.Contains("The railing of stairs \"Main\" is in the way of the door in the left wall"));
        Assert.DoesNotContain(Plan(house, Stairs(guard)).Warnings, w => w.Contains("railing"));
    }

    [Fact]
    public void ARoofTooLowOverTheStairsIsMentioned()
    {
        const string flat = "\"roofs\": [ { \"kind\": \"flat\", \"over\": [\"Down\"], \"material\": \"wood\" } ]";
        const string up = "{ \"from\": \"Down\", \"height\": 2.72, \"at\": [0, 0, 2], \"material\": \"wood\" }";
        Assert.Contains(Plan(Room("Down", "\"floor\": \"wood\""), up, extra: flat).Warnings, w => w.Contains("m of headroom under roof 1") && w.Contains("can't have openings"));
        // Outside stairs up to the edge of the same roof are fine.
        Assert.DoesNotContain(Plan(Room("Down", "\"floor\": \"wood\""), up.Replace("\"from\": \"Down\", ", "").Replace("[0, 0, 2]", "[0, 0, 8.12]"), extra: flat).Warnings, w => w.Contains("headroom"));
        // A slope over the place where the stairs come out.
        const string gable = "\"roofs\": [ { \"kind\": \"gable\", \"over\": [\"Up\"], \"pitch\": 40, \"material\": \"wood\" } ]";
        Assert.Contains(Plan(Room("Down") + "," + Upper("\"floor\": \"wood\", \"height\": 0.5"), Stairs("", "-2.9, 0, 2"), extra: gable).Warnings, w => w.Contains("headroom under roof 1"));
    }

    [Fact]
    public void AnUpperFloorThatSticksOutOverADoorIsNotAStep()
    {
        string down = Room("Down", Slabs + ", \"openings\": [ { \"wall\": \"front\", \"kind\": \"door\", \"width\": 1, \"height\": 2.1 } ]");
        Assert.Empty(Plan(down + "," + Upper().Replace("[7, 7]", "[7, 9]")).Warnings);
    }

    [Fact]
    public void APartCanBeOnlySeenOrOnlyFelt()
    {
        var plan = PlaceBuilder.Plan(PlaceRecipe.Open("""
            { "format": "aRigStudio place 1", "name": "Ramp", "materials": { "wood": { "color": "#8A6A52" } },
              "pieces": { "ramp": { "parts": [ { "shape": "box", "size": [1, 0.2, 1], "at": [0, 0.1, 0], "material": "wood", "collision": "none" },
                { "shape": "hull", "points": [[0, 0, 0], [1, 0, 0], [0, 0, 3], [0, 2, 0]], "collision": "only" } ] } },
              "place": [ { "piece": "ramp", "at": [0, 0, 0] } ] }
            """));
        // What is only felt does not count towards the size.
        Assert.Equal(new V(.5f, .2f, .5f), plan.Pieces.Single().High);
        Assert.Equal("only", (string?)plan.Pieces.Single().Recipe["parts"]![1]!["collision"]);
    }

    [Theory]
    [InlineData(true, true, 2.84)]
    [InlineData(false, true, 2.72)]
    [InlineData(true, false, 2.72)]
    [InlineData(false, false, 2.6)]
    public void ARoomStandsExactlyOnTheOneBelow(bool ceiling, bool floor, double height)
    {
        var plan = Plan(Room("Down", ceiling ? Slabs : "\"floor\": \"wood\"") + "," + Upper(floor ? Slabs : "\"ceiling\": \"plaster\""));
        Assert.All(plan.Instances.Where(i => i.Name.StartsWith("Up") && i.Name.Contains("wall")), i => Assert.Equal((float)height, i.At.Y, 1e-5f));
        var boxes = Boxes(plan);
        // Nothing overlaps, and at the sides nothing is left open between the two.
        for (int i = 0; i < boxes.Count; i++)
            for (int k = i + 1; k < boxes.Count; k++)
            {
                V both = V.Min(boxes[i].High, boxes[k].High) - V.Max(boxes[i].Low, boxes[k].Low);
                Assert.False(both is { X: > .0001f, Y: > .0001f, Z: > .0001f }, $"{boxes[i].Name} and {boxes[k].Name}");
            }
        for (float y = .013f; y < height + 2.6; y += .02f) Assert.Contains(boxes, b => In(b, new(.51f, y, 3.56f)));
        Assert.Empty(plan.Warnings);
    }

    [Fact]
    public void AtMovesAnUpperRoomAndLiftsIt()
    {
        static V Of(string down, string up) => Plan($$"""{ "name": "Down", "at": [{{down}}], "size": [7, 7], "walls": "plaster", {{Slabs}} }, """ + Upper(Slabs + up)).Instances.Single(i => i.Name == "Up floor").At;
        // Straight above the lower room unless it says otherwise.
        Assert.Equal(new V(10, 3.34f, 4), Of("10, 0.5, 4", ""));
        Assert.Equal(new V(9, 3.54f, 4), Of("10, 0.5, 4", ", \"at\": [9, 0.2, 4]"));
        // A third floor stands on the second.
        var plan = Plan(House + "," + Room("Top", "\"on\": \"Up\", " + Slabs));
        Assert.Equal(5.68f, plan.Instances.Single(i => i.Name == "Top floor").At.Y, 1e-5f);
        Assert.Equal([0, 1, 2], plan.Instances.Where(i => i.Name.EndsWith(" floor")).Select(i => i.Level));
        Assert.Empty(plan.Warnings);
    }

    [Fact]
    public void AnUpperRoomNeedsALowerOne()
    {
        Assert.Contains("Room \"Up\" stands on room \"Down\", but no room has that name. Rooms: Hall.", Refused(Room("Hall") + "," + Upper()));
        Assert.Contains("does not come before it. List the lower room first", Refused(Upper() + "," + Room("Down")));
        Assert.Contains("does not come before it", Refused(Room("Up", "\"on\": \"Up\", " + Slabs)));
        Assert.Contains("switches off at these settings. Give this one the same \"when\"", Refused(Room("Down", Slabs + ", \"when\": 0") + "," + Upper()));
        Assert.Contains("2 rooms have that name", Refused(Room("Down") + "," + Room("Down") + "," + Upper()));
    }

    [Theory]
    [InlineData("""{ "in": "floor", "at": [1, -1], "size": [1, 2] }""", 1, 4)]
    // Two that touch, two that overlap and one against the wall.
    [InlineData("""{ "in": "floor", "at": [1, -1], "size": [1, 2] }, { "in": "floor", "at": [2, -1], "size": [1, 1] }""", 2, 6)]
    [InlineData("""{ "in": "floor", "at": [1, -1], "size": [1, 2] }, { "in": "floor", "at": [1.3, -1.5], "size": [2, 1] }""", 2, 6)]
    [InlineData("""{ "in": "floor", "at": [3, 0], "size": [1, 7] }""", 1, 4)]
    public void HolesAreOpenAndTheRestOfTheSlabIsWhole(string holes, int count, int most)
    {
        var plan = Plan(Room("Down", Slabs + $", \"holes\": [ {holes} ]"));
        var open = JsonNode.Parse($"[{holes}]")!.AsArray();
        Assert.Equal(count, open.Count);
        var floor = Boxes(plan, "floor");
        Assert.InRange(floor.Count, 1, most);
        for (float x = -3.5951f; x < 3.62f; x += .0713f)
            for (float z = -3.5951f; z < 3.62f; z += .0713f)
                Assert.Equal(open.Any(h => Math.Abs(x - (double)h!["at"]![0]!) < (double)h["size"]![0]! / 2 && Math.Abs(z - (double)h["at"]![1]!) < (double)h["size"]![1]! / 2) ? 0 : 1,
                    floor.Count(b => In(b, new(x, -.06f, z))));
        Assert.Single(Boxes(plan, "ceiling"));
    }

    [Theory]
    [InlineData("""{ "in": "roof", "size": [1, 1] }""", "Room \"Down\" hole 1 in can be floor, ceiling, not \"roof\"")]
    [InlineData("""{ "in": "floor", "at": [3.1, 0], "size": [1, 1] }""", "Room \"Down\" hole 1 reaches past the inside of the room, which goes 3.5 m each way")]
    [InlineData("""{ "in": "floor", "size": [6, 6] }, { "in": "floor", "size": [1, 1], "wide": 2 }""", "has \"wide\"")]
    public void HoleMistakesAreExplained(string holes, string expected) => Assert.Contains(expected, Refused(Room("Down", Slabs + $", \"holes\": [ {holes} ]")));

    [Fact]
    public void AHoleNeedsSomethingToCut()
    {
        Assert.Contains("is in the ceiling, but the room has no \"ceiling\" material", Refused(Room("Down", "\"floor\": \"wood\", \"holes\": [ { \"in\": \"ceiling\", \"size\": [1, 1] } ]")));
        Assert.Contains("taken up entirely by its openings", Refused("""{ "name": "Pad", "size": [2, 2], "floor": "wood", "holes": [ { "in": "floor", "size": [2, 2] } ] }"""));
    }

    // ---------------------------------------------------------------- stairs

    [Theory]
    [InlineData("\"height\": 2", "have both \"to\" and \"height\"")]
    [InlineData("\"steps\": 8", "climb 2.84 m at 51.74 degrees, and players can't walk up 44 or more. Give it at least 11 \"steps\", or a \"tread\" of 0.37 m or deeper")]
    [InlineData("\"steps\": 16.5", "has to be a whole number")]
    [InlineData("\"turn\": 30", "turn them by 0, 90, 180 or 270")]
    [InlineData("\"landing\": \"up\"", "landing can be left, right, back")]
    [InlineData("\"under\": \"air\"", "under can be solid, open")]
    [InlineData("\"rail\": \"gold\"", "Stairs \"Main\" rail uses material \"gold\"")]
    [InlineData("\"colour\": \"wood\"", "has \"colour\", which is not something it can have")]
    public void StairMistakesAreExplained(string more, string expected) => Assert.Contains(expected, Refused(House, Stairs(more)));

    [Fact]
    public void StairsNeedTwoFloorsOrAHeight()
    {
        static string Of(string fields) => $$"""{ "at": [0, 0, 1.5], {{fields}} }""";
        Assert.Contains("Stairs 1 need a \"material\"", Refused(House, Of("\"height\": 1")));
        Assert.Contains("need either \"to\"", Refused(House, Of("\"from\": \"Down\", \"material\": \"wood\"")));
        Assert.Contains("only stairs with \"to\" cut one", Refused(House, Of("\"height\": 1, \"guard\": \"wood\", \"material\": \"wood\"")));
        Assert.Contains("Stairs 1 lead to room \"Attic\", but no room has that name. Rooms: Down, Up.", Refused(House, Of("\"to\": \"Attic\", \"material\": \"wood\"")));
        Assert.Contains("whose floor is lower. Stairs lead up", Refused(House, Of("\"from\": \"Up\", \"to\": \"Down\", \"material\": \"wood\"")));
        Assert.Contains("\"from\" already sets the height", Refused(House, """{ "at": [0, 1, 0], "from": "Down", "to": "Up", "material": "wood" }"""));
        Assert.Contains("no floor to arrive on", Refused(Room("Down", "\"floor\": \"wood\"") + "," + Upper("\"ceiling\": \"wood\""), Stairs("")));
        // A room without a floor stands on the ceiling below, which is then what is cut.
        var plan = Plan(Room("Down") + "," + Upper("\"ceiling\": \"wood\""), Stairs(""));
        Assert.Contains(plan.Pieces, p => p.Id.StartsWith("ceiling") && p.Id.EndsWith("with-openings"));
        Assert.Empty(plan.Warnings);
    }

    public static TheoryData<string, string> Shapes => new()
    {
        { "", "0, 0, 2" }, { "\"turn\": 90", "2, 0, 0" }, { "\"landing\": \"left\"", "1.5, 0, 1.5" }, { "\"landing\": \"right\", \"turn\": 180", "1, 0, -1" },
        { "\"landing\": \"back\", \"under\": \"open\"", "1, 0, 1" }, { "\"landing\": \"back\", \"turn\": 270, \"width\": 1.4", "-0.5, 0, 0" }, { "\"tread\": 0.18, \"steps\": 17", "0, 0, 1" }
    };

    [Theory]
    [MemberData(nameof(Shapes))]
    public void NobodyHitsTheirHeadAndTheRampEndsOnTheFloor(string more, string at)
    {
        var recipe = PlaceRecipe.Resolve((JsonObject)JsonNode.Parse($$"""
            { "materials": { "wood": { "color": "#8A6A52" }, "plaster": { "color": "#D8D2C4" } }, "rooms": [ {{House}} ], "stairs": [ {{Stairs(more, at)}} ] }
            """)!, new Dictionary<string, double>());
        var rooms = new List<PlaceRooms.Room>();
        foreach (var item in recipe.Items("rooms")) rooms.Add(PlaceRooms.Build(item, recipe, rooms));
        var stair = Assert.Single(PlaceStairs.Read(recipe, rooms));
        Assert.Equal(2.84, stair.Flights[^1].Top, 1e-6);
        Assert.InRange(stair.Flights[0].Rise, .16, .18);

        var plan = Plan(House, Stairs(more, at));
        Assert.Empty(plan.Warnings);
        var slabs = Boxes(plan, "floor ceiling");
        int bends = 0;
        foreach (V feet in stair.Walk())
        {
            for (float up = .05f; up < 1.95f; up += .05f) Assert.DoesNotContain(slabs, b => In(b, feet + new V(0, up, 0)));
            bends++;
        }
        Assert.True(bends > 50);
        // The upper floor starts right where the last flight ends, over its whole width.
        var last = stair.Flights[^1];
        foreach (double q in new[] { .05 - stair.Width / 2, 0, stair.Width / 2 - .05 })
        {
            Assert.Contains(slabs, b => In(b, stair.Place(last.Spot(last.Length + .002, q, 2.83))));
            Assert.DoesNotContain(slabs, b => In(b, stair.Place(last.Spot(last.Length - .002, q, 2.83))));
        }
        // The opening is no larger than it has to be: at the foot there is still a floor overhead.
        Assert.Contains(slabs, b => In(b, stair.Place(new(0, 2.8f, .5f))));
    }

    [Fact]
    public void StairsCanJustClimbAHeight()
    {
        var plan = Plan("""{ "name": "Yard", "size": [10, 10], "floor": "wood" }, { "name": "Stage", "at": [0, 1, -6.62], "size": [3, 3], "floor": "wood" }""",
            """{ "at": [0, 0, -3.44], "height": 1, "material": "wood", "steps": 7 }""");
        Assert.Empty(plan.Warnings);
        Assert.DoesNotContain(plan.Pieces, p => p.Id.Contains("openings"));
        var stairs = plan.Pieces.Single(p => p.Id == "stairs-wood-7x100");
        // Six steps, the ramp, and the stage is the seventh.
        Assert.Equal(7, stairs.Recipe["parts"]!.AsArray().Count);
        Assert.Equal(-1.68f, stairs.Low.Z, 1e-4f);
        Assert.Equal(6 / 7f, stairs.High.Y, 1e-4f);
    }

    // ---------------------------------------------------------------- what it points out

    static string One(PlacePlan plan) => Assert.Single(plan.Warnings);

    [Fact]
    public void StairsThatDoNotWorkArePointedOut()
    {
        Assert.Contains("Stairs \"Main\" leave 0.5 m to walk on, which is too narrow", One(Plan(House, Stairs("\"width\": 0.6, \"rail\": \"metal\"", "0, 0, 2"))));
        Assert.Contains("the front wall of room \"Down\" is right in front of the first step", One(Plan(House, Stairs("", "0, 0, 3.2"))));
        Assert.Contains("the back wall of room \"Up\" is right where they come out", One(Plan(House, Stairs("", "0, 0, 1.6"))));
        Assert.Contains("run into the back wall of room \"Down\"", string.Join("\n", Plan(House, Stairs("", "0, 0, 0.8")).Warnings));
        Assert.Contains("start outside room \"Down\"", string.Join("\n", Plan(House, Stairs("", "8, 0, 2")).Warnings));
        // Up through a ceiling that nothing opened.
        Assert.Contains("of headroom under the ceiling of room \"Down\"", string.Join("\n", Plan(Room("Down"), """{ "at": [0, 0, 2], "height": 2.72, "material": "wood" }""").Warnings));
        Assert.Contains("end at a height of 2, but the floor beyond the last step is at 0", One(Plan(Room("Down", "\"height\": 5, \"floor\": \"wood\""), """{ "at": [0, 0, 2], "height": 2, "material": "wood" }""")));
        Assert.Contains("end in the air at a height of 1", One(Plan("""{ "name": "Pad", "size": [2, 2], "floor": "wood" }""", """{ "at": [0, 0, 0], "height": 1, "material": "wood" }""")));
        Assert.Contains("\"C\" stands in the way of stairs \"Main\"", One(Plan(House, Stairs("", "0, 0, 2"), Placed("0, 0, 2.5"))));
        Assert.Contains("\"C\" runs", One(Plan(House, Stairs("", "0, 0, 2"), Placed("0, 0, 0"))));
    }

    [Fact]
    public void FloorsInTheWrongPlaceArePointedOut()
    {
        Assert.Contains("Room \"Up\" runs 0.24 m into room \"Down\" below it. Give it \"on\": \"Down\"", One(Plan(Room("Down") + "," + Room("Up", "\"at\": [0, 2.6, 0], " + Slabs))));
        Assert.Contains("Its \"at\" pulls it down", One(Plan(Room("Down") + "," + Upper("\"at\": [0, -0.5, 0], " + Slabs))));
        const string door = Slabs + ", \"openings\": [ { \"wall\": \"left\", \"kind\": \"door\", \"width\": 0.9, \"height\": 2.05 } ]";
        Assert.Contains("The door in the left wall of room \"Up\" opens onto a drop with nothing below", One(Plan(Room("Down") + "," + Upper(door))));
        Assert.Contains("opens onto a drop of 2.89 m", One(Plan(Room("Down", "\"at\": [0, 0.05, 0], " + Slabs) + "," + Upper(door), extra: """ "ground": { "size": [30, 30], "material": "wood" } """)));
        // Stairs up the outside of the house make it a way in.
        Assert.Empty(Plan(Room("Down", "\"at\": [0, 0.05, 0], " + Slabs) + "," + Upper(door), """{ "at": [8.1, 0, 0], "turn": 90, "to": "Up", "material": "wood" }""", extra: """ "ground": { "size": [30, 30], "material": "wood" } """).Warnings);
        // Another room next door does too.
        Assert.Empty(Plan(House.Replace(Upper(), Upper(door)) + "," + Room("Side", "\"at\": [7.12, 0, 0], \"skip\": [\"right\"], " + Slabs) + "," + Room("Side up", "\"on\": \"Side\", \"skip\": [\"right\"], " + Slabs)).Warnings);
    }

    [Fact]
    public void ThingsUpstairsAndOnLandingsAreNotFloating()
    {
        Assert.Empty(Plan(House, Stairs("\"landing\": \"left\"", "1.5, 0, 1.5"), Placed("-2, 2.84, 2") + "," + Placed("1.5, 1.336471, -0.96")).Warnings.Where(w => !w.Contains("in the way")));
        Assert.Contains("floats 0.5 m above the floor. The floor there is at a height of 2.84", One(Plan(House, "", Placed("-1, 3.34, 1"))));
        // Over the opening there is nothing to stand on before the steps.
        Assert.Contains("floats", string.Join("\n", Plan(House, Stairs("", "0, 0, 2"), Placed("0, 2.84, 0")).Warnings));
    }

    [Fact]
    public void AScatterKeepsOffTheStairsAndIgnoresTheFloorAbove()
    {
        const string scatter = """ "scatter": [ { "pieces": ["crate"], "count": 60, "size": [6.8, 6.8], "spacing": 0.1 } ] """;
        var plan = Plan(Room("Down") + "," + Room("Up", "\"on\": \"Down\", \"module\": 2, " + Slabs), Stairs("\"under\": \"open\"", "0, 0, 2"), extra: scatter);
        var crates = plan.Instances.Where(i => i.Piece == "crate").ToList();
        Assert.True(crates.Count > 25);
        Assert.All(crates, c => Assert.True(c.At.Y == 0 && c.Level == 0 && !(MathF.Abs(c.At.X) < .7f && c.At.Z > -2.6f), $"{c.At}"));
        // A smaller room above takes no room downstairs.
        string small = """{ "name": "Up", "on": "Down", "size": [2, 2], "walls": "plaster", "floor": "wood" }""";
        Assert.Contains(Plan(Room("Down") + "," + small, extra: scatter).Instances, i => i.Piece == "crate" && MathF.Abs(i.At.X) < .8f && MathF.Abs(i.At.Z) < .8f);
    }

    // ---------------------------------------------------------------- the real thing

    // Builds a house in Blender and walks a player through the collision in its files: from the ground
    // floor to the one above, on every kind of stair.
    [Fact]
    public void APlayerWalksUpstairsInWhatBlenderBuilds()
    {
        if (BlenderBridge.Find() is not { } blender) return;
        string[] kinds =
        [
            Stairs("\"rail\": \"metal\", \"guard\": \"metal\"", "-2, 0, 2"),
            Stairs("\"landing\": \"left\", \"guard\": \"metal\", \"rail\": \"metal\"", "1.5, 0, 1.5"),
            Stairs("\"landing\": \"back\", \"under\": \"open\", \"rail\": \"metal\", \"guard\": \"metal\"", "1, 0, 1"),
            Stairs("\"landing\": \"right\", \"under\": \"open\", \"turn\": 180", "1, 0, -1"),
        ];
        string rooms = "", stairs = "";
        for (int i = 0; i < kinds.Length; i++)
        {
            string end = i == kinds.Length - 1 ? "" : ",", at = (10 * i).ToString(CultureInfo.InvariantCulture);
            rooms += Room($"Down {i}", $"\"at\": [{at}, 0, 0], " + Slabs) + "," + Room($"Up {i}", $"\"on\": \"Down {i}\", " + Slabs) + end;
            var one = (JsonObject)JsonNode.Parse(kinds[i])!;
            one["from"] = $"Down {i}"; one["to"] = $"Up {i}"; one["name"] = $"Main {i}";
            one["at"]![0] = (double)one["at"]![0]! + 10 * i;
            stairs += one.ToJsonString() + end;
        }
        var plan = Plan(rooms, stairs);
        Assert.Empty(plan.Warnings);
        string home = Path.Combine(folder, "house");
        PlaceBuilder.Build(plan, home, blender, unreal: true, panelWidth: 90, panelHeight: 60);
        var hulls = Collision(home);

        bool Solid(V p) => hulls.Any(h => h.Holds(p));
        for (int i = 0; i < kinds.Length; i++)
        {
            // The same walk as the stairs describe, worked out again from the recipe.
            var spec = (JsonObject)JsonNode.Parse($"[{stairs}]")![i]!;
            string landing = (string?)spec["landing"] ?? "";
            double turn = (double)(spec["turn"] ?? 0.0)! * Math.PI / 180, rise = 2.84 / 17, tread = .28;
            V at = Read(spec["at"]!);
            V World(double x, double y, double z) => at + new V((float)(x * Math.Cos(turn) + z * Math.Sin(turn)), (float)y, (float)(z * Math.Cos(turn) - x * Math.Sin(turn)));
            int first = landing == "" ? 17 : 8;
            double run = (first - 1) * tread, rest = (17 - first - 1) * tread;
            List<(double X, double Z)> corners = landing switch
            {
                "" => [(0, .7), (0, -run - .6)],
                "back" => [(0, .7), (0, -run - .5), (-1, -run - .5), (-1, -run + rest + .7)],
                _ => [(0, .7), (0, -run - .5), ((landing == "left" ? -1 : 1) * (.5 + rest + .7), -run - .5)],
            };
            double feet = 0;
            int steps = 0;
            for (int c = 0; c + 1 < corners.Count; c++)
                for (double t = 0, length = Math.Abs(corners[c + 1].X - corners[c].X) + Math.Abs(corners[c + 1].Z - corners[c].Z); t < length; t += .02, steps++)
                {
                    double x = corners[c].X + (corners[c + 1].X - corners[c].X) * t / length, z = corners[c].Z + (corners[c + 1].Z - corners[c].Z) * t / length;
                    // What is underfoot, felt for from just above where the feet were.
                    double here = feet + .06;
                    while (here > feet - .1 && !Solid(World(x, here, z))) here -= .002;
                    Assert.True(here > feet - .1 && here < feet + .05, $"stairs {i}: from {feet:0.###} to {here:0.###} at {x:0.##}, {z:0.##}");
                    feet = here;
                    // The capsule: 0.34 m round and 1.76 m tall, resting on a slope of up to 31 degrees.
                    double low = feet + .34 / Math.Cos(31 * Math.PI / 180) + .01, high = low + 1.76 - .68;
                    foreach (double turned in new[] { 0, .25, .5, .75, 1, 1.25, 1.5, 1.75 })
                        foreach (double lean in new[] { -60, -30, 0, 30, 60, 90 })
                        {
                            double up = lean * Math.PI / 180, wide = .34 * Math.Cos(up);
                            V p = World(x + wide * Math.Cos(turned * Math.PI), (lean < 0 ? low : high) + .34 * Math.Sin(up), z + wide * Math.Sin(turned * Math.PI));
                            Assert.False(Solid(p), $"stairs {i}: something is in the way at {p}");
                        }
                }
            Assert.True(steps > 100);
            Assert.Equal(2.84, feet, .01);
            if (landing == "") { Assert.True(Solid(World(0, .3, -4)), "it is filled underneath"); Assert.True(Solid(World(.55, 3.4, -2.5)), "the railing upstairs"); Assert.True(Solid(World(.47, 2.2, -3)), "the handrail"); }
            // Under the second flight of an open stair there is room to stand.
            if (landing == "back") for (double y = .02; y < 1.85; y += .05) Assert.False(Solid(World(-1, y, -.5)), $"under the open stairs at {y:0.##}");
            if (landing == "back") Assert.True(Solid(World(-1, 2.3, -.5)));
        }
    }

    sealed record Hull((V Normal, float Reach)[] Sides, V Low, V High)
    {
        // A hair more than the hull, or a point on the seam between two would be in neither.
        const float Hair = 2e-4f;
        public bool Holds(V p) => p.X > Low.X - Hair && p.X < High.X + Hair && p.Y > Low.Y - Hair && p.Y < High.Y + Hair && p.Z > Low.Z - Hair && p.Z < High.Z + Hair && Sides.All(s => V.Dot(s.Normal, p) < s.Reach + Hair);
    }

    // Every collision hull of a built place, where it stands.
    static List<Hull> Collision(string home)
    {
        var layout = JsonNode.Parse(File.ReadAllText(Path.Combine(home, "layout.json")))!;
        var pieces = layout["pieces"]!.AsArray().ToDictionary(p => (string)p!["id"]!, p => Meshes(File.ReadAllBytes(Path.Combine(home, (string)p!["file"]!))));
        var hulls = new List<Hull>();
        foreach (var one in layout["instances"]!.AsArray())
        {
            var q = one!["quaternion"]!.AsArray().Select(v => (float)(double)v!).ToArray();
            foreach (var hull in pieces[(string)one["piece"]!])
            {
                V[] at = [.. hull.Select(p => Read(one["at"]!) + V.Transform(p, new Quaternion(q[0], q[1], q[2], q[3])))];
                V middle = at.Aggregate(V.Zero, (a, b) => a + b) / at.Length;
                var sides = new List<(V, float)>();
                for (int i = 0; i < at.Length; i += 3)
                {
                    V n = V.Cross(at[i + 1] - at[i], at[i + 2] - at[i]);
                    if (n.Length() < 1e-7f) continue;
                    n = V.Normalize(n);
                    if (V.Dot(n, at[i] - middle) < 0) n = -n;
                    sides.Add((n, V.Dot(n, at[i])));
                }
                hulls.Add(new([.. sides], at.Aggregate(V.Min), at.Aggregate(V.Max)));
            }
        }
        return hulls;

        // The triangles of each UCX_ mesh in a GLB.
        static List<V[]> Meshes(byte[] glb)
        {
            int length = BitConverter.ToInt32(glb, 12), data = 20 + length + 8;
            var json = JsonNode.Parse(glb.AsSpan(20, length).ToArray())!;
            (int Start, int Count, int Type) Accessor(int i)
            {
                var a = json["accessors"]![i]!;
                var view = json["bufferViews"]![(int)a["bufferView"]!]!;
                return (data + (int)(view["byteOffset"] ?? 0)! + (int)(a["byteOffset"] ?? 0)!, (int)a["count"]!, (int)a["componentType"]!);
            }
            var found = new List<V[]>();
            foreach (var mesh in json["meshes"]!.AsArray().Where(m => ((string)m!["name"]!).StartsWith("UCX_")))
            {
                var part = mesh!["primitives"]![0]!;
                var points = Accessor((int)part["attributes"]!["POSITION"]!);
                var corners = Accessor((int)part["indices"]!);
                found.Add([.. Enumerable.Range(0, corners.Count).Select(i =>
                {
                    int k = corners.Type == 5123 ? BitConverter.ToUInt16(glb, corners.Start + i * 2) : corners.Type == 5121 ? glb[corners.Start + i] : BitConverter.ToInt32(glb, corners.Start + i * 4);
                    int at = points.Start + k * 12;
                    return new V(BitConverter.ToSingle(glb, at), BitConverter.ToSingle(glb, at + 4), BitConverter.ToSingle(glb, at + 8));
                })]);
            }
            Assert.NotEmpty(found);
            return found;
        }
    }
}
