using System.Diagnostics;
using System.Text.Json.Nodes;
using Xunit;

namespace Studio.Tests;

// What a plan points out before anything is built, and what a build refuses to overwrite.
public sealed class PlaceChecksTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "arig-checks-" + Guid.NewGuid().ToString("N"));
    public PlaceChecksTests() => Directory.CreateDirectory(folder);
    public void Dispose() => Directory.Delete(folder, true);

    const string Box = """ "crate": { "parts": [ { "shape": "box", "size": [1, 1, 1], "at": [0, 0.5, 0], "material": "wood" } ] } """;

    static PlacePlan Plan(string rooms, string place = "", string ground = "", string extra = "") => PlaceBuilder.Plan(PlaceRecipe.Open($$"""
        { "format": "aRigStudio place 1", "name": "Test",
          "materials": { "wood": { "color": "#8A6A52" }, "plaster": { "color": "#D8D2C4" } },
          "pieces": { {{(place == "" && extra == "" ? "" : Box)}} }, {{(ground == "" ? "" : $"\"ground\": {ground},")}} {{extra}}
          "rooms": [ {{rooms}} ], "place": [ {{place}} ] }
        """));

    static string Room(string name, string at, string more = "", string size = "4, 4", string openings = "") =>
        $$"""{ "name": "{{name}}", "at": [{{at}}], "size": [{{size}}], "walls": "plaster", "floor": "wood", {{(more == "" ? "" : more + ",")}} "openings": [ {{openings}} ] }""";
    const string Door = """{ "wall": "left", "kind": "door", "width": 0.9, "height": 2.05 }""";

    [Theory]
    [InlineData("\"skip\": [\"right\"]", "4.12, 0, 0", "4, 4", null)]
    [InlineData("\"skip\": [\"right\"]", "4.12, 0, 0", "4, 3", null)]
    [InlineData("", "4.12, 0, 0", "4, 4", "also closes the door in the left wall of room \"A\"")]
    [InlineData("\"skip\": [\"right\"]", "3, 0, 0", "4, 4", "run into each other")]
    [InlineData("\"skip\": [\"right\"]", "4.3, 0, 0", "4, 4", "stands too far away")]
    [InlineData("\"skip\": [\"right\"]", "4.12, 0, 0", "4, 6", "does not cover all of it")]
    [InlineData("\"skip\": [\"right\"], \"height\": 3.4", "4.12, 0, 0", "4, 4", "a gap above it")]
    [InlineData("", "20, 0, 0", "4, 4", null)]
    public void RoomsThatDoNotFitTogetherArePointedOut(string second, string at, string size, string? said)
    {
        var plan = Plan(Room("A", "0, 0, 0", openings: Door) + "," + Room("B", at, second, size));
        if (said == null) Assert.Empty(plan.Warnings); else Assert.Contains(said, Assert.Single(plan.Warnings));
    }

    [Fact]
    public void AnOpenPlanAndAPorchAreFine()
    {
        Assert.Empty(Plan(Room("A", "0, 0, 0", "\"skip\": [\"left\"]") + "," + Room("B", "4.12, 0, 0", "\"skip\": [\"right\"]")).Warnings);
        Assert.Empty(Plan(Room("A", "0, 0, 0", "\"skip\": [\"front\"]")).Warnings);
    }

    [Fact]
    public void DoorsNeedRoomToWalkThroughAndNoHighStep()
    {
        static List<string> With(string door, string at = "0, 0, 0") => Plan(Room("A", at, openings: door), ground: """{ "size": [20, 20], "material": "wood" }""").Warnings;
        Assert.Empty(With(Door, "0, 0.05, 0"));
        Assert.Contains("too small for most players", Assert.Single(With("""{ "wall": "left", "kind": "door", "width": 0.6, "height": 2.05 }""", "0, 0.05, 0")));
        Assert.Contains("a step of 0.8 m", Assert.Single(With(Door, "0, 0.8, 0")));
        Assert.Contains("Sizes are in metres, so 90 cm is 0.9.", Assert.Throws<InvalidDataException>(() => With("""{ "wall": "left", "kind": "door", "width": 90, "height": 2.05 }""")).Message);
    }

    [Fact]
    public void PiecesInTheAirOrTheGroundArePointedOut()
    {
        const string hill = """{ "size": [20, 20], "material": "wood", "flat": [ { "size": [20, 20], "height": 2 } ] }""";
        static string At(string at, string more = "") => $$"""{ "piece": "crate", "name": "C", "at": [{{at}}]{{more}} }""";
        Assert.Contains("2 m into the ground. Give it \"onGround\"", Assert.Single(Plan("", At("0, 0, 0"), hill).Warnings));
        Assert.Contains("floats 1 m above the ground", Assert.Single(Plan("", At("0, 3, 0"), hill).Warnings));
        Assert.Empty(Plan("", At("0, 0, 0", ", \"onGround\": true"), hill).Warnings);
        // On top of another piece, against a wall and under a ceiling are all fine.
        Assert.Empty(Plan("", At("0, 2, 0") + "," + At("0.2, 3, 0"), hill).Warnings);
        Assert.Empty(Plan(Room("A", "0, 0, 0"), At("1.5, 1, 0")).Warnings);
        Assert.Empty(Plan(Room("A", "0, 0, 0"), At("0, 1.6, 0")).Warnings);
        Assert.Contains("floats 1 m above the floor", Assert.Single(Plan(Room("A", "0, 0, 0"), At("0, 1, 0")).Warnings));
        Assert.Contains("stands on a slope", string.Join("\n", Plan("", At("4, 0, 0", ", \"onGround\": true, \"scale\": 3"),
            """{ "size": [20, 20], "material": "wood", "flat": [ { "at": [8, 0], "size": [4, 20], "height": 2 } ] }""").Warnings));
    }

    [Fact]
    public void PathsThatCrossOnHillsStayWalkable()
    {
        for (int seed = 1; seed <= 12; seed++)
        {
            var plan = Plan("", ground: $$"""
                { "size": [60, 60], "material": "wood", "hills": 5, "hillSize": 20, "seed": {{seed}}, "paths": [
                  { "points": [[-30, 0], [30, 0]], "material": "plaster", "width": 3, "blend": 4 },
                  { "points": [[0, -30], [0, 30]], "material": "plaster", "width": 3, "blend": 4 } ] }
                """);
            Assert.True(plan.Ground!.SteepestPath().Degrees < 40, $"seed {seed}: {plan.Ground.SteepestPath()}");
            Assert.Empty(plan.Warnings);
        }
    }

    static double Steepest(int seed, params string[] paths) => Plan("", ground: $$"""
        { "size": [60, 60], "material": "wood", "hills": 5, "hillSize": 20, "seed": {{seed}}, "paths": [
          {{string.Join(",", paths.Select(p => $$"""{ "points": {{p}}, "material": "plaster", "width": 3, "blend": 4 }"""))}} ] }
        """).Ground!.SteepestPath().Degrees;

    [Fact]
    public void ARingRoadIsNoSteeperWhereItCloses()
    {
        static string Ring(int start) => "[" + string.Join(",", Enumerable.Range(0, 17).Select(i => (i % 16 + start) * MathF.PI / 8).Select(a =>
            string.Create(System.Globalization.CultureInfo.InvariantCulture, $"[{15 * MathF.Cos(a):0.###}, {15 * MathF.Sin(a):0.###}]"))) + "]";
        for (int seed = 1; seed <= 6; seed++)
            Assert.Equal(Steepest(seed, Ring(8), "[[15, 0], [30, 0]]"), Steepest(seed, Ring(0), "[[15, 0], [30, 0]]"), 1.0);
    }

    [Fact]
    public void ManyCrossingsSettleAndNearMissesStayWalkable()
    {
        string[] grid = [.. new[] { -20, -8, 4, 16 }.SelectMany(k => new[] { $"[[-30, {k}], [30, {k + 3}]]", $"[[{k}, -30], [{k - 3}, 30]]" })];
        for (int seed = 1; seed <= 4; seed++)
        {
            Assert.InRange(Steepest(seed, grid), 0, 40);
            Assert.InRange(Steepest(seed, "[[-30, 0], [30, 0]]", "[[0, 3.2], [0, 30]]"), 0, 40);
        }
    }

    [Fact]
    public void DoorsThatOpenOntoAWallAreMentionedButADoorInTheFrameIsNot()
    {
        Assert.Contains("the left wall of room \"A\" opens onto a wall of room \"B\"", Assert.Single(Plan(Room("A", "0, 0, 0", openings: Door) + "," + Room("B", "4.54, 0, 0")).Warnings));
        // A closed door: thin, and in the opening.
        Assert.Empty(PlaceBuilder.Plan(PlaceRecipe.Open($$"""
            { "format": "aRigStudio place 1", "name": "Test", "materials": { "wood": { "color": "#8A6A52" }, "plaster": { "color": "#D8D2C4" } },
              "pieces": { "leaf": { "parts": [ { "shape": "box", "size": [0.04, 2, 0.86], "at": [0, 1, 0], "material": "wood" } ] } },
              "rooms": [ {{Room("A", "0, 0, 0", openings: Door)}} ], "place": [ { "piece": "leaf", "at": [2.06, 0, 0] } ] }
            """)).Warnings);
    }

    [Fact]
    public void RoofsAndRaisedRoomsAreFloorsToo()
    {
        static string At(string at) => $$"""{ "piece": "crate", "at": [{{at}}] }""";
        const string level = """{ "size": [20, 20], "material": "wood" }""";
        Assert.Empty(Plan(Room("A", "0, 0, 0", "\"ceiling\": \"wood\""), At("0, 2.72, 0")).Warnings);
        Assert.Empty(Plan(Room("A", "0, 2.5, 0"), At("0, 0, 0"), level).Warnings);
        // Two that only hold each other up are both in the air.
        Assert.Equal(2, Plan("", At("0, 2, 0") + "," + At("0.9, 2.9, 0"), level).Warnings.Count(w => w.Contains("floats")));
    }

    [Fact]
    public void APatioIsOpenAndHugeRoomsAreCheckedQuickly()
    {
        Assert.Empty(Plan(Room("House", "0, 0, 0", "\"skip\": [\"left\"]") + """, { "name": "Patio", "at": [4.12, 0, 0], "size": [4, 4], "floor": "wood" }""").Warnings);
        var clock = Stopwatch.StartNew();
        Plan(string.Join(",", Enumerable.Range(0, 100).Select(i => Room("R" + i, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{i % 10 * 40.12f}, 0, {i / 10 * 40.12f}"), "\"skip\": [\"right\", \"back\"], \"height\": 20, \"module\": 10", "40, 40"))));
        Assert.True(clock.Elapsed.TotalSeconds < 5, clock.Elapsed.ToString());
    }

    [Fact]
    public void ScatterKeepsDoorwaysClear()
    {
        var plan = Plan(Room("A", "0, 0, 0", openings: Door), ground: """{ "size": [12, 12], "material": "wood" }""",
            extra: """ "scatter": [ { "pieces": ["crate"], "count": 400, "spacing": 0, "avoid": 0, "scale": 0.3 } ], """);
        Assert.NotEmpty(plan.Instances);
        Assert.DoesNotContain(plan.Instances, i => i.Piece == "crate" && i.At.X is > 2 and < 2.9f && MathF.Abs(i.At.Z) < .4f);
    }

    [Fact]
    public void ThousandsOfOverlapsAreCountedQuickly()
    {
        var clock = Stopwatch.StartNew();
        var plan = Plan("", """{ "piece": "crate", "at": [0, 0, 0], "repeat": { "count": 4000, "step": [0.0001, 0, 0] } }""");
        Assert.True(clock.Elapsed.TotalSeconds < 5, clock.Elapsed.ToString());
        Assert.Contains("Hundreds more overlaps", plan.Warnings[^1]);
    }

    [Fact]
    public void ASweepThatDoublesBackAndAFarRepeatAreRefused()
    {
        Assert.Contains("10 km", Assert.Throws<InvalidDataException>(() => Plan("", """{ "piece": "crate", "at": [0, 0, 0], "repeat": { "count": 100, "step": [900, 0, 0] } }""")).Message);
        Assert.NotNull(Plan("", ground: """{ "size": [5000, 5000], "material": "wood" }""").Ground);
    }

    [Theory]
    [InlineData("motel.glb")]
    [InlineData("motel-sheet.png")]
    [InlineData("pieces/crate.glb")]
    [InlineData("place_in_unreal.py")]
    public void SomeoneElsesFilesAreNeverReplaced(string file)
    {
        string home = Path.Combine(folder, "motel");
        var plan = Plan("", """{ "piece": "crate", "at": [0, 0, 0] }""");
        Directory.CreateDirectory(Path.Combine(home, "pieces"));
        PlaceBuilder.CheckOutput(home, plan, true);
        File.WriteAllText(Path.Combine(home, file), "mine");
        void Refused() => Assert.Contains(file + " that aRigStudio did not make", Assert.Throws<InvalidDataException>(() => PlaceBuilder.CheckOutput(home, plan, true)).Message);
        Refused();
        // A layout that doesn't mention the file makes no difference; one that does means an earlier build made it.
        string With(string files) => $$"""{ "format": "aRigStudio place layout 1", "files": [{{files}}] }""";
        File.WriteAllText(Path.Combine(home, "layout.json"), With("\"layout.json\""));
        Refused();
        File.WriteAllText(Path.Combine(home, "layout.json"), With($"\"layout.json\", \"{file}\""));
        PlaceBuilder.CheckOutput(home, plan, true);
    }

    [Fact]
    public void AMisspeltUnrealIsNotTakenForAName()
    {
        Assert.Contains("nothing after it", Assert.ThrowsAny<Exception>(() => Session.TakeUnreal(["build-place", "hall", "as", "x", "for", "unreal", "engine"], _ => false, out bool _)).Message);
        foreach (string word in new[] { "unreel", "Unrael", "unity", "UE5" })
            Assert.Contains("Write \"for unreal\"", Assert.ThrowsAny<Exception>(() => Session.TakeUnreal(["build-place", "hall", "for", word], _ => false, out bool _)).Message);
    }
}
