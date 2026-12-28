using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json.Nodes;
using Xunit;

namespace Studio.Tests;

// Roofs over the rooms of a place and on their own (Studio/Engine/PlaceRoofs.cs).
[Trait("Category", "Slow")]
public sealed class PlaceRoofTests
{
    const string Look = """ "materials": { "slate": { "color": "#556070" }, "plaster": { "color": "#D8D2C4" }, "wood": { "color": "#8A6A52" } } """;
    const string Pieces = """
        "pieces": { "post": { "parts": [ { "shape": "box", "size": [0.2, 2.4, 0.2], "at": [0, 1.2, 0], "material": "wood" } ] },
                    "crate": { "parts": [ { "shape": "box", "size": [0.5, 0.5, 0.5], "at": [0, 0.25, 0], "material": "wood" } ] } }
        """;
    // Four posts under the corners of a 4 x 3 shelter.
    const string Posts = """
        { "piece": "post", "at": [1.9, 0, 1.4] }, { "piece": "post", "at": [-1.9, 0, 1.4] }, { "piece": "post", "at": [1.9, 0, -1.4] }, { "piece": "post", "at": [-1.9, 0, -1.4] }
        """;

    static PropPlan Open(string roofs, string rooms = "", string place = "", string more = "") => PlaceRecipe.Open(
        $$"""{ "format": "aRigStudio place 1", "name": "Test", {{Look}}, {{Pieces}}, {{(more == "" ? "" : more + ",")}} "rooms": [ {{rooms}} ], "place": [ {{place}} ], "roofs": [ {{roofs}} ] }""");
    static PlacePlan Plan(string roofs, string rooms = "", string place = "", string more = "") => PlaceBuilder.Plan(Open(roofs, rooms, place, more));
    static string Refused(string roofs, string rooms = "") => Assert.Throws<InvalidDataException>(() => Plan(roofs, rooms)).Message;

    static string Room(string name, string at = "0, 0, 0", string size = "4, 3", string more = "") =>
        $$"""{ "name": "{{name}}", "at": [{{at}}], "size": [{{size}}], "walls": "plaster", "floor": "wood"{{(more == "" ? "" : ", " + more)}} }""";
    static string Over(string kind, string more = "", string rooms = "\"A\"") => $$"""{ "kind": "{{kind}}", "over": [{{rooms}}], "material": "slate"{{(more == "" ? "" : ", " + more)}} }""";
    static string Shelter(string kind, string more = "", string at = "0, 2.4, 0", string size = "4, 3") =>
        $$"""{ "kind": "{{kind}}", "at": [{{at}}], "size": [{{size}}], "material": "slate"{{(more == "" ? "" : ", " + more)}} }""";

    // The hints about roofs. Test places leave the odd piece unused.
    static List<string> Said(PlacePlan plan) => [.. plan.Warnings.Where(w => !w.EndsWith("so it was left out."))];

    // ---------------------------------------------------------------- where the slabs are

    // The convex solids of the only roof, as flat sides (outward normal, distance) in the place.
    static List<(string Name, (V Normal, float Distance)[] Sides)> Solids(PlacePlan plan)
    {
        var piece = Assert.Single(plan.Pieces, p => p.Role == "roof");
        var stands = Assert.Single(plan.Instances, i => i.Piece == piece.Id);
        var turn = PlaceBuilder.Turned(stands.Turn);
        return [.. piece.Recipe["parts"]!.AsArray().Select(part =>
        {
            var points = part!["points"]!.AsArray().Select(p => stands.At + V.Transform(new((float)(double)p![0]!, (float)(double)p[1]!, (float)(double)p[2]!), turn)).ToArray();
            return ((string)part["name"]!, Sides(points));
        })];
    }

    static (V, float)[] Sides(V[] points)
    {
        var sides = new List<(V, float)>();
        foreach (V a in points) foreach (V b in points) foreach (V c in points)
        {
            V across = V.Cross(b - a, c - a);
            if (across.Length() < 1e-4f) continue;
            V normal = V.Normalize(across);
            if (points.All(p => V.Dot(p - a, normal) < 2e-4f)) sides.Add((normal, V.Dot(a, normal)));
        }
        return [.. sides];
    }
    static bool Holds((V Normal, float Distance)[] sides, V p, float slack = 0) => sides.All(s => V.Dot(p, s.Normal) < s.Distance + slack);

    [Theory]
    [InlineData("flat", "")]
    [InlineData("shed", "")]
    [InlineData("shed", "\"low\": \"left\", \"pitch\": 20")]
    [InlineData("shed", "\"low\": \"right\", \"overhang\": 0")]
    [InlineData("shed", "\"low\": \"back\", \"overhang\": 1")]
    [InlineData("gable", "")]
    [InlineData("gable", "\"ridge\": \"z\", \"pitch\": 60, \"thick\": 0.3")]
    [InlineData("hip", "")]
    [InlineData("hip", "\"overhang\": 0.8, \"pitch\": 45")]
    public void SlabsCoverTheOutlineOnceAndLeaveTheRoomUnderThemFree(string kind, string more)
    {
        var fields = JsonNode.Parse("{" + more + "}")!;
        double hang = (double?)fields["overhang"] ?? .3, pitch = (double?)fields["pitch"] ?? (kind == "shed" ? 12 : 30), thick = (double?)fields["thick"] ?? .12;
        string low = (string?)fields["low"] ?? "front", ridge = (string?)fields["ridge"] ?? "x";
        foreach (bool turned in new[] { false, true })
        {
            if (turned && fields["ridge"] != null) continue;
            var (wide, deep) = turned ? (3f, 4f) : (4f, 3f);
            if (turned && kind == "gable") ridge = "z";
            var solids = Solids(Plan(Over(kind, more), Room("A", "5, 1, -2", turned ? "3, 4" : "4, 3")));
            // Half the outside of the room, and the top of its walls.
            double hx = wide / 2 + .12, hz = deep / 2 + .12, wall = 3.6, rise = kind == "flat" ? 0 : Math.Tan(pitch * Math.PI / 180), up = thick / Math.Cos(kind == "flat" ? 0 : pitch * Math.PI / 180);
            for (double x = -hx - hang + .013; x < hx + hang; x += .097)
                for (double z = -hz - hang + .011; z < hz + hang; z += .093)
                {
                    double under = wall + rise * (kind switch
                    {
                        "flat" => 0, "hip" => Math.Min(hx - Math.Abs(x), hz - Math.Abs(z)), "gable" => ridge == "x" ? hz - Math.Abs(z) : hx - Math.Abs(x),
                        _ => low switch { "front" => hz - z, "back" => hz + z, "left" => hx - x, _ => hx + x }
                    });
                    int At(double y) => solids.Count(s => Holds(s.Sides, new((float)(5 + x), (float)y, (float)(-2 + z)), -.0005f));
                    // Right at a mitre a point is in neither slab by a hair.
                    double seam = kind switch { "gable" => ridge == "x" ? Math.Abs(z) : Math.Abs(x), "hip" => Math.Min(Math.Min(Math.Abs(hx - Math.Abs(x) - hz + Math.Abs(z)), Math.Abs(x)), Math.Abs(z)), _ => 1 };
                    if (seam > .003) foreach (double part in new[] { .02, .5, .98 }) Assert.Equal(1, At(under + up * part));
                    Assert.Equal(0, At(under - .004));
                    Assert.Equal(0, At(under + up + .004));
                }
            Assert.All(solids, s => Assert.False(Holds(s.Sides, new((float)(5 + hx + hang + .01), 3.6f, -2))));
        }
    }

    [Theory]
    [InlineData("gable", "", 2)]
    [InlineData("gable", "\"ridge\": \"z\"", 2)]
    [InlineData("shed", "\"low\": \"left\"", 3)]
    public void EndWallsStandOnTheWallsAndReachTheSlabs(string kind, string more, int walls)
    {
        var solids = Solids(Plan(Over(kind, (more == "" ? "" : more + ", ") + "\"gable\": \"plaster\""), Room("A")));
        var ends = solids.Where(s => !s.Name.EndsWith("slope")).Select(s => s.Sides).ToList();
        var slopes = solids.Where(s => s.Name.EndsWith("slope")).Select(s => s.Sides).ToList();
        Assert.Equal(walls, ends.Count);
        const float hx = 2.12f, hz = 1.62f;
        // Going up from anywhere on the wall under an end there is solid all the way into the slab.
        IEnumerable<(float, float)> line = kind == "shed"
            ? Enumerable.Range(-15, 31).Select(i => (-hx + .06f, i * .1f)).Concat(Enumerable.Range(-20, 40).SelectMany(i => new[] { (i * .1f, hz - .06f), (i * .1f, -hz + .06f) }))
            : more == "" ? Enumerable.Range(-15, 31).SelectMany(i => new[] { (hx - .06f, i * .1f + .003f), (-hx + .06f, i * .1f + .003f) })
            : Enumerable.Range(-20, 41).SelectMany(i => new[] { (i * .1f + .003f, hz - .06f), (i * .1f + .003f, -hz + .06f) });
        foreach (var (x, z) in line)
        {
            float y = 2.601f;
            while (!slopes.Any(s => Holds(s, new(x, y, z)))) { Assert.True(ends.Any(e => Holds(e, new(x, y, z), .002f)), $"a hole at {x}, {y}, {z}"); y += .01f; }
            Assert.True(ends.All(e => !Holds(e, new(x, 2.599f, z))));
        }
        // The attic stays empty, and nothing sticks out of the walls below.
        Assert.False(solids.Any(s => Holds(s.Sides, new(0, 2.7f, 0))));
        Assert.False(ends.Any(e => Holds(e, new(0, 2.62f, hz + .005f)) || Holds(e, new(hx + .005f, 2.62f, 0)) || Holds(e, new(-hx - .005f, 2.62f, 0))));
    }

    [Fact]
    public void ARoofRestsOnTheTallestRoomAndItsCeiling()
    {
        static float Height(string rooms, string names) => Plan(Over("flat", rooms: names), rooms).Instances[^1].At.Y;
        Assert.Equal(2.6f, Height(Room("A"), "\"A\""), 1e-4);
        Assert.Equal(2.72f, Height(Room("A", more: "\"ceiling\": \"plaster\""), "\"A\""), 1e-4);
        Assert.Equal(6.1f, Height(Room("A") + "," + Room("B", "0, 3, 0", more: "\"height\": 3.1"), "\"A\", \"B\""), 1e-4);
        // The box goes round both rooms.
        var roof = Assert.Single(Plan(Over("flat", "\"overhang\": 0", "\"A\", \"B\""), Room("A") + "," + Room("B", "4.12, 0, 1", more: "\"skip\": [\"right\"]")).Pieces, p => p.Role == "roof");
        Assert.Equal(8.36f, roof.High.X - roof.Low.X, 1e-3);
        Assert.Equal(4.24f, roof.High.Z - roof.Low.Z, 1e-3);
    }

    [Fact]
    public void RoofsThatOnlyFaceAnotherWayAreOnePiece()
    {
        static int Pieces(string roofs) => Plan(roofs, place: "").Pieces.Count(p => p.Role == "roof");
        Assert.Equal(1, Pieces(string.Join(",", PlaceRecipe.Walls.Select((w, i) => Shelter("shed", $"\"low\": \"{w}\"", $"{i * 10}, 2.4, 0", w is "left" or "right" ? "3, 4" : "4, 3")))));
        Assert.Equal(1, Pieces(Shelter("gable") + "," + Shelter("gable", at: "10, 5, 0", size: "3, 4")));
        Assert.Equal(1, Pieces(Shelter("hip") + "," + Shelter("hip", at: "10, 5, 0", size: "3, 4")));
        Assert.Equal(2, Pieces(Shelter("hip") + "," + Shelter("hip", "\"pitch\": 31", "10, 5, 0")));
    }

    [Fact]
    public void ALeanToEndsAtTheTallerRoomBesideIt()
    {
        string house = Room("House", "0, 0, 0", "4, 4", "\"height\": 4"), shed = Room("A", "3.12, 0, 0", "2, 4", "\"skip\": [\"right\"]");
        var plan = Plan(Over("shed", "\"low\": \"left\", \"gable\": \"plaster\""), house + "," + shed);
        Assert.Empty(Said(plan));
        var solids = Solids(plan);
        // It starts at the house's outer face, 2.12, and the house's wall is its high side.
        Assert.False(solids.Any(s => Holds(s.Sides, new(2.115f, 3.1f, 0))));
        Assert.True(solids.Any(s => Holds(s.Sides, new(2.13f, 2.6f + (4.24f - 2.13f) * MathF.Tan(12 * MathF.PI / 180) + .06f, 0))));
        Assert.DoesNotContain(solids, s => s.Name == "High wall");
        Assert.Equal(3, solids.Count);
        // A house too low to meet the high side can't take its place.
        Assert.Contains(Said(Plan(Over("shed", "\"low\": \"left\""), Room("House", "0, 0, 0", "4, 4", "\"height\": 3.15") + "," + shed)), w => w.Contains("Room \"House\" pokes through roof 1"));
    }

    // ---------------------------------------------------------------- mistakes and hints

    [Theory]
    [InlineData("""{ "over": ["A"], "material": "slate" }""", "Roof 1 needs \"kind\": flat, shed, gable, hip")]
    [InlineData("""{ "name": "Top", "kind": "dome", "over": ["A"], "material": "slate" }""", "Roof \"Top\" kind can be flat, shed, gable, hip, not \"dome\"")]
    [InlineData("""{ "kind": "flat", "over": ["A"] }""", "needs \"material\"")]
    [InlineData("""{ "kind": "flat", "over": ["A"], "material": "tin" }""", "material uses material \"tin\"")]
    [InlineData("""{ "kind": "flat", "material": "slate" }""", "needs \"over\"")]
    [InlineData("""{ "kind": "flat", "at": [0, 3, 0], "material": "slate" }""", "needs \"size\"")]
    [InlineData("""{ "kind": "flat", "over": ["A"], "size": [2, 2], "material": "slate" }""", "both \"over\" and")]
    [InlineData("""{ "kind": "flat", "over": [], "material": "slate" }""", "empty \"over\"")]
    [InlineData("""{ "kind": "flat", "over": ["Attic"], "material": "slate" }""", "no room with that name. Rooms: A, Twin, Twin.")]
    [InlineData("""{ "kind": "flat", "over": ["Off"], "material": "slate" }""", "\"when\" switches off")]
    [InlineData("""{ "kind": "flat", "over": ["Twin"], "material": "slate" }""", "2 rooms are called that")]
    [InlineData("""{ "kind": "flat", "over": ["A"], "material": "slate", "pitch": 10 }""", "a flat roof has no slope")]
    [InlineData("""{ "kind": "shed", "over": ["A"], "material": "slate", "ridge": "x" }""", "a shed roof has no ridge")]
    [InlineData("""{ "kind": "gable", "over": ["A"], "material": "slate", "low": "back" }""", "only a shed roof has one low side")]
    [InlineData("""{ "kind": "hip", "over": ["A"], "material": "slate", "gable": "slate" }""", "no open ends")]
    [InlineData("""{ "kind": "hip", "over": ["A"], "material": "slate", "ridge": "z" }""", "along the shorter side")]
    [InlineData("""{ "kind": "gable", "over": ["A"], "material": "slate", "pitch": 80 }""", "pitch is 80, but it has to be from 5 to 75")]
    [InlineData("""{ "kind": "gable", "at": [0, 3, 0], "size": [150, 150], "material": "slate", "pitch": 60 }""", "Use several roofs")]
    [InlineData("""{ "kind": "gable", "over": ["A"], "material": "slate", "slope": 80 }""", "has \"slope\"")]
    public void RoofMistakesAreExplained(string roof, string expected) => Assert.Contains(expected,
        Refused(roof, Room("A") + "," + Room("Off", "10, 0, 0", more: "\"when\": 0") + "," + Room("Twin", "20, 0, 0") + "," + Room("Twin", "30, 0, 0")));

    [Fact]
    public void ARoofSwitchedOffIsLeftOut() => Assert.DoesNotContain(Plan(Over("flat", "\"when\": 0"), Room("A")).Pieces, p => p.Role == "roof");

    [Fact]
    public void RoofsThatFitSayNothing()
    {
        foreach (string kind in new[] { "flat", "shed", "gable", "hip" })
        {
            Assert.Empty(Said(Plan(Over(kind), Room("A"))));
            Assert.Empty(Said(Plan(Shelter(kind), place: Posts)));
        }
        // Stacked floors: only the upper one meets the roof.
        Assert.Empty(Said(Plan(Over("gable", rooms: "\"A\", \"B\""), Room("A") + "," + Room("B", "0, 2.72, 0"))));
    }

    [Fact]
    public void RoofsThatDoNotFitArePointedOut()
    {
        static string Only(PlacePlan plan) => Assert.Single(Said(plan));
        string second = Room("B", "4.12, 0, 0", more: "\"skip\": [\"right\"], \"height\": 2.2");
        Assert.Contains("a gap of 0.4 m above room \"B\"", Only(Plan(Over("flat", rooms: "\"A\", \"B\""), Room("A") + "," + second)));
        // A taller room in the middle of the covered area.
        Assert.Contains("Room \"Tower\" pokes through roof 1", Only(Plan(Shelter("flat", at: "0, 2.4, 0", size: "10, 10"), Room("Tower"))));
        Assert.Contains("run through each other", Only(Plan(Shelter("gable") + "," + Shelter("gable", "\"ridge\": \"z\""), place: Posts)));
        Assert.Contains("hangs in the air", Only(Plan(Shelter("flat"))));
        Assert.Contains("hangs in the air", Only(Plan(Shelter("flat", at: "0, 3, 0"), place: Posts)));
        string door = Room("A", more: """ "openings": [ { "wall": "front", "kind": "door", "width": 0.9, "height": 2.05 } ] """);
        Assert.Contains("too low to walk under", Only(Plan(Over("gable", "\"pitch\": 60, \"overhang\": 0.8"), door)));
        Assert.Empty(Said(Plan(Over("gable"), door)));
    }

    [Fact]
    public void ThingsOnThroughAndUnderARoofAreHeldUp()
    {
        static List<string> With(string at, string kind = "gable") => Said(Plan(Over(kind), Room("A"), $$"""{ "piece": "crate", "at": [{{at}}] }"""));
        Assert.Empty(With("0, 2.72, 0", "flat"));
        Assert.Empty(With("0, 3.4, 0.4"));
        Assert.Contains("floats", Assert.Single(With("0, 4.4, 0")));
        Assert.Contains("floats", Assert.Single(With("0, 1, 0")));
    }

    [Fact]
    public void ScatterKeepsOffRoofedRoomsButGoesUnderAShelter()
    {
        const string bits = """ "scatter": [ { "pieces": ["crate"], "count": 60, "size": [9, 9], "spacing": 0.1 } ] """;
        static int Under(PlacePlan plan, float x, float z) => plan.Instances.Count(i => i.Name.StartsWith("crate") && MathF.Abs(i.At.X) < x && MathF.Abs(i.At.Z) < z);
        Assert.True(Under(Plan(Shelter("gable"), place: Posts, more: bits), 1.5f, 1) > 0);
        Assert.Equal(0, Under(Plan(Shelter("flat", at: "0, 1, 0"), more: bits), 2.3f, 1.8f));
        Assert.Equal(0, Under(Plan(Over("flat", "\"overhang\": 1"), Room("A"), more: bits), 3.1f, 2.6f));
        // Inside the room there is room for it.
        Assert.True(Under(Plan(Over("flat"), Room("A"), more: bits.Replace("9, 9", "3, 2")), 1.5f, 1) > 0);
    }

    // ---------------------------------------------------------------- in Blender

    // ---------------------------------------------------------------- beside and on top of stacked floors

    const string Two = """{ "name": "A", "size": [4, 4], "walls": "plaster", "floor": "plaster", "ceiling": "plaster" }, { "name": "B", "on": "A", "size": [4, 4], "walls": "plaster", "floor": "plaster", "ceiling": "plaster" }""";

    // The least and most any slab of a roof reaches along x or z, in the place.
    static (float Low, float High) Reach(PlacePlan plan, V way)
    {
        var roof = plan.Instances.Single(i => plan.Pieces.Single(p => p.Id == i.Piece).Role == "roof");
        var q = PlaceBuilder.Turned(roof.Turn);
        var along = plan.Pieces.Single(p => p.Id == roof.Piece).Recipe["parts"]!.AsArray().SelectMany(p => p!["points"]!.AsArray())
            .Select(p => V.Dot(roof.At + V.Transform(new((float)(double)p![0]!, (float)(double)p[1]!, (float)(double)p[2]!), q), way)).ToList();
        return (along.Min(), along.Max());
    }

    [Fact]
    public void ALeanToStopsAtTheWallOfAHouseWithTwoFloors()
    {
        var plan = Plan("""{ "kind": "shed", "over": ["L"], "low": "left", "material": "slate" }""",
            Two + """, { "name": "L", "at": [3.12, 0, 0], "size": [2, 4], "height": 2.2, "skip": ["right"], "walls": "plaster", "floor": "plaster", "ceiling": "plaster" }""");
        // The outside of the house's left wall.
        Assert.True(Reach(plan, V.UnitX).Low > 2.1f - .01f, Reach(plan, V.UnitX).ToString());
        Assert.Empty(Said(plan));
    }

    [Fact]
    public void APorchRoofLevelWithTheUpperFloorStopsAtTheWall()
    {
        const string porch = """{ "kind": "flat", "at": [0, 2.72, 3.12], "size": [2.4, 2], "material": "slate" }""";
        var plan = Plan(porch, Two);
        Assert.Equal(2.12f, Reach(plan, V.UnitZ).Low, .001f);
        Assert.Empty(Said(plan));
        // Where it can't stop at the wall, the floor it runs into is mentioned.
        Assert.Contains(Said(Plan(porch.Replace("3.12", "2.9"), Two)), w => w.Contains("Room \"B\" pokes through roof 1"));
    }

    [Fact]
    public void ThickerWallsDownstairsDoNotWidenTheRoof()
    {
        var plan = Plan("""{ "kind": "gable", "over": ["A", "B"], "overhang": 0, "gable": "plaster", "material": "slate" }""", Two.Replace("\"name\": \"A\"", "\"name\": \"A\", \"wall\": 0.3"));
        Assert.Equal((-2.12f, 2.12f), Reach(plan, V.UnitX));
        Assert.Empty(Said(plan));
    }

    // Two rooms side by side upstairs count as one, for the size of the roof and for one that leans on them.
    const string Split = """
        { "name": "A", "size": [8.12, 4], "wall": 0.3, "walls": "plaster", "floor": "plaster", "ceiling": "plaster" },
        { "name": "B1", "on": "A", "at": [-2.06, 0, 0], "size": [4, 4], "walls": "plaster", "floor": "plaster", "ceiling": "plaster" },
        { "name": "B2", "on": "A", "at": [2.06, 0, 0], "size": [4, 4], "skip": ["right"], "walls": "plaster", "floor": "plaster", "ceiling": "plaster" }
        """;

    [Fact]
    public void TwoRoomsUpstairsHoldTheRoofTogether()
    {
        var plan = Plan("""{ "kind": "gable", "over": ["A", "B1", "B2"], "overhang": 0, "gable": "plaster", "material": "slate" }""", Split);
        Assert.Equal(-4.18f, Reach(plan, V.UnitX).Low, .001f);
        Assert.Equal(4.18f, Reach(plan, V.UnitX).High, .001f);
        Assert.Empty(Said(plan));
    }

    [Fact]
    public void ALeanToStopsAtTwoRoomsUpstairs()
    {
        var plan = Plan("""{ "kind": "shed", "over": ["L"], "low": "front", "material": "slate" }""",
            Split.Replace("\"wall\": 0.3, ", "") + """, { "name": "L", "at": [0, 0, 3.12], "size": [8.12, 2], "height": 2.2, "skip": ["back"], "walls": "plaster", "ceiling": "plaster" }""");
        Assert.Equal(2.12f, Reach(plan, V.UnitZ).Low, .001f);
        Assert.Empty(Said(plan));
    }

    [Fact]
    public void ATerraceInTheSamePlaceAsARoofIsMentioned() =>
        Assert.Contains(Said(Plan(Over("flat"), Room("A", more: """ "ceiling": "plaster" """) + """, { "name": "T", "on": "A", "size": [4, 3], "floor": "plaster" }""")),
            w => w.Contains("The floor of room \"T\" runs through roof 1"));

    [Fact]
    public void ARoofCanNameARoomTheWayOtherThingsDo()
    {
        const string plain = """{ "size": [4, 3], "walls": "plaster" }""";
        Assert.Single(Plan(Over("flat", rooms: "\"Room 1\""), plain).Pieces, p => p.Role == "roof");
        string Placed(string rooms, string name) => Assert.Throws<InvalidDataException>(() => Plan("", rooms, $$"""{ "piece": "crate", "on": "{{name}}", "at": [0, 0, 0] }""")).Message;
        Assert.Contains("2 rooms have that name", Placed(Room("A") + "," + Room("A", "9, 0, 0"), "A"));
        Assert.Contains("\"when\" switches off", Placed(Room("A") + "," + Room("B", "9, 0, 0", more: "\"when\": 0"), "B"));
    }

    [Fact]
    public void AWallBesideAStackedHouseCarriesOnBetweenItsFloors()
    {
        string house = Two + """, { "name": "H", "at": [4.12, 0, 0], "size": [4, 4], "height": HIGH, "skip": ["right"], "walls": "plaster", "floor": "plaster" }""";
        Assert.Empty(Said(Plan("", house.Replace("HIGH", "5.44"))));
        Assert.Contains(Said(Plan("", house.Replace("HIGH", "7"))), w => w.Contains("leaves a gap above it"));
    }

    // The collision shapes in a piece's file, as flat sides in the piece's own frame.
    static List<(V, float)[]> Collision(string file)
    {
        byte[] data = File.ReadAllBytes(file);
        int length = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(12));
        var gltf = JsonNode.Parse(data.AsSpan(20, length))!;
        return [.. gltf["meshes"]!.AsArray().Where(m => ((string)m!["name"]!).StartsWith("UCX_")).Select(m =>
        {
            var accessor = gltf["accessors"]![(int)m!["primitives"]![0]!["attributes"]!["POSITION"]!]!;
            var view = gltf["bufferViews"]![(int)accessor["bufferView"]!]!;
            int start = 28 + length + ((int?)view["byteOffset"] ?? 0) + ((int?)accessor["byteOffset"] ?? 0);
            float At(int i) => BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(start + i * 4));
            return Sides([.. Enumerable.Range(0, (int)accessor["count"]!).Select(i => new V(At(i * 3), At(i * 3 + 1), At(i * 3 + 2)))]);
        })];
    }

    [Fact]
    public void BlenderBuildsEveryKindWithCollisionThatFollowsIt()
    {
        if (BlenderBridge.Find() is not { } blender) return;
        string folder = Path.Combine(Path.GetTempPath(), "arig-roofs-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var plan = Plan(string.Join(",", Shelter("flat"), Shelter("shed", "\"gable\": \"plaster\"", "10, 2.4, 0"), Shelter("gable", "\"gable\": \"plaster\"", "20, 2.4, 0"),
                Shelter("hip", at: "30, 2.4, 0"), Shelter("hip", "\"overhang\": 0", "40, 2.4, 0", "3, 3")));
            var made = PlaceBuilder.Build(plan, Path.Combine(folder, "roofs"), blender, unreal: true, panelWidth: 90, panelHeight: 60);
            Assert.Equal(new[] { 1, 4, 4, 4, 4 }, made.Pieces.Select(p => p.Collision));
            const float hx = 2, hz = 1.5f;
            foreach (var piece in plan.Pieces)
            {
                var hulls = Collision(Path.Combine(folder, "roofs", "pieces", piece.Id + ".glb"));
                string kind = piece.Id.Split('-')[1];
                float x1 = piece.High.X, z1 = piece.High.Z, own = x1 < 1.6f ? 1.5f : hx;
                double pitch = (kind == "flat" ? 0 : kind == "shed" ? 12 : 30) * Math.PI / 180, up = .12 / Math.Cos(pitch);
                for (float x = -x1 + .03f; x < x1; x += .19f)
                    for (float z = -z1 + .03f; z < z1; z += .17f)
                    {
                        double under = Math.Tan(pitch) * (kind switch { "shed" => hz - z, "gable" => hz - Math.Abs(z), "hip" => Math.Min(own - Math.Abs(x), hz - Math.Abs(z)), _ => 0 });
                        bool Solid(double y) => hulls.Any(h => Holds(h, new(x, (float)y, z), .001f));
                        string where = string.Create(CultureInfo.InvariantCulture, $"{piece.Id} at {x:0.00}, {z:0.00}");
                        Assert.True(Solid(under + up / 2) && Solid(under + .01) && Solid(under + up - .01), where + " is not solid");
                        Assert.False(Solid(under + up + .02), where + " is solid above the roof");
                        // Inside the end walls and under the eaves it stays open.
                        if (MathF.Abs(x) < hx - .13f && z > -hz + .13f || MathF.Abs(x) > hx + .01f || MathF.Abs(z) > hz + .01f)
                            Assert.False(Solid(under - .02), where + " is solid below the roof");
                    }
            }
        }
        finally { Directory.Delete(folder, true); }
    }
}
