using System.Globalization;

namespace Studio.Tests;

// The ground of a place: hills, paths and level areas (Studio/Engine/PlaceGround.cs).
public class PlaceGroundTests
{
    static Ground Build(string fields) => PlaceGround.Build(JsonNode.Parse("{" + fields.TrimEnd(' ', ',') + "}")!.AsObject(), "Ground");
    static string Refused(string fields) => Assert.Throws<InvalidDataException>(() => Build(fields)).Message;

    const string Grass = "\"size\": [40, 30], \"material\": \"grass\", ";
    const string Everything = Grass + """
        "step": 0.5, "hills": 1.2, "hillSize": 12, "seed": 4,
        "flat": [ { "at": [0, 0], "size": [8, 8], "height": 0.3, "blend": 3 } ],
        "paths": [ { "points": [[-21, 6], [-8, -6], [4, 9], [21, 2]], "width": 3, "material": "dirt", "blend": 1.5 },
                   { "points": [[-12, -16], [-10, 16]], "width": 2, "material": "stone" } ]
        """;

    // The same sum on every computer, unlike GetHashCode.
    static uint Sum(IEnumerable<int> numbers) => numbers.Aggregate(2166136261u, (sum, n) => (sum ^ (uint)n) * 16777619u);

    [Fact]
    public void TheSameRecipeGivesTheSameGroundEverywhere()
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            foreach (string name in new[] { "", "de-DE", "ar-SA" })
            {
                CultureInfo.CurrentCulture = new CultureInfo(name);
                var g = Build(Everything);
                Assert.Equal((-20f, -15f, .5f, 81, 61), (g.X, g.Z, g.Step, g.Columns, g.Rows));
                Assert.Equal(["grass", "dirt", "stone"], g.Materials);
                Assert.Equal([0.939999998f, 0.882600009f, -0.201100007f, -0.525479972f], new[] { g.HeightAt(-20, -15), g.HeightAt(12, -9), g.HeightAt(-8, -6), g.HeightAt(17.3f, 11.1f) });
                Assert.Equal(1736837017u, Sum(g.Heights.Select(h => (int)MathF.Round(h * 10000))));
                Assert.Equal(650312915u, Sum(g.Cells));
            }
        }
        finally { CultureInfo.CurrentCulture = culture; }
        Assert.NotEqual(Build(Grass + "\"hills\": 1").Heights, Build(Grass + "\"hills\": 1, \"seed\": 2").Heights);
    }

    [Fact]
    public void WithoutHillsTheGroundIsLevelAndItsFieldsHaveDefaults()
    {
        var g = Build(Grass);
        Assert.Equal((-20f, -15f, .5f, 81, 61), (g.X, g.Z, g.Step, g.Columns, g.Rows));
        Assert.All(g.Heights, h => Assert.Equal(0, h));
        Assert.All(g.Cells, c => Assert.Equal(0, c));
        Assert.Equal(Build(Grass + "\"hills\": 1").Heights, Build(Grass + "\"hills\": 1, \"hillSize\": 12, \"seed\": 1, \"at\": [0, 0], \"step\": 0.5").Heights);
        Assert.Equal(Build(Grass + "\"paths\": [ { \"points\": [[-20, 0], [20, 5]], \"material\": \"dirt\" } ], \"flat\": [ { \"size\": [3, 3] } ], \"hills\": 1").Heights,
            Build(Grass + "\"paths\": [ { \"points\": [[-20, 0], [20, 5]], \"material\": \"dirt\", \"width\": 2, \"blend\": 1 } ], \"flat\": [ { \"size\": [3, 3], \"at\": [0, 0], \"height\": 0, \"blend\": 2 } ], \"hills\": 1, \"step\": 0.25").Heights);
    }

    [Theory]
    [InlineData("", .5)]
    // A narrow path and small hills get finer cells, a large ground coarser ones.
    [InlineData("\"paths\": [ { \"points\": [[-20, 0], [20, 0]], \"width\": 1.2, \"material\": \"dirt\" } ]", .2)]
    [InlineData("\"hills\": 0.2, \"hillSize\": 3", .25)]
    [InlineData("\"size\": [300, 200]", 2)]
    public void TheStepSuitsTheGround(string fields, double step) =>
        Assert.Equal((float)step, Build((fields.Contains("size\"") ? "\"material\": \"grass\", " : Grass) + fields).Step);

    [Fact]
    public void TheGridCoversTheWholeSize()
    {
        var g = Build("\"size\": [10.2, 5], \"at\": [3, -2], \"step\": 0.5, \"material\": \"sand\"");
        Assert.Equal((22, 11), (g.Columns, g.Rows));
        Assert.Equal((-2.25f, -4.5f), (g.X, g.Z));
        Assert.True(g.Contains(-2.1f, -4.5f) && g.Contains(8.1f, .5f) && !g.Contains(8.3f, 0) && !g.Contains(0, .6f));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(77)]
    public void HillsStayBelowTheirHeightAndAreAsWideAsAsked(int seed)
    {
        var g = Build($"\"size\": [120, 120], \"material\": \"grass\", \"hills\": 2.5, \"hillSize\": 10, \"seed\": {seed}");
        Assert.InRange(g.Heights.Max(), 1.9f, 2.4999f);
        Assert.InRange(g.Heights.Min(), -2.4999f, -1.9f);
        // Hills and hollows take turns: a line across the ground meets the middle height once a hill.
        int crossings = Enumerable.Range(0, g.Heights.Length).Count(i => i % g.Columns > 0 && g.Heights[i] * g.Heights[i - 1] < 0);
        Assert.InRange(120.0 * g.Rows / crossings, 8, 12);
    }

    [Fact]
    public void ALargerGroundShowsMoreOfTheSameHills()
    {
        Ground small = Build("\"size\": [20, 20], \"material\": \"g\", \"hills\": 2"), large = Build("\"size\": [40, 30], \"at\": [5, 0], \"material\": \"g\", \"hills\": 2");
        for (int i = -9; i < 10; i++) Assert.Equal(small.HeightAt(i, -i), large.HeightAt(i, -i), 1e-3f);
    }

    [Fact]
    public void HeightsFollowTheTrianglesBlenderDraws()
    {
        // One cell, 2 m wide, split from its low corner to its high corner.
        var g = new Ground(1, 2, 2, 2, 2, [0, 1, 4, 3], [1], ["grass", "dirt"]);
        Assert.Equal((0f, 1f, 4f, 3f), (g.HeightAt(1, 2), g.HeightAt(3, 2), g.HeightAt(1, 4), g.HeightAt(3, 4)));
        Assert.Equal(1.5f, g.HeightAt(2, 3), 1e-6f);
        Assert.Equal(.75f * 1 + .25f * 2, g.HeightAt(2.5f, 2.5f), 1e-6f);
        Assert.Equal(.75f * 4 - .25f, g.HeightAt(1.5f, 3.5f), 1e-6f);
        Assert.Equal(MathF.Atan(MathF.Sqrt(.25f + 1)) * 180 / MathF.PI, g.SlopeAt(2.5f, 2.5f), 1e-3f);
        Assert.Equal(MathF.Atan(MathF.Sqrt(4 + .25f)) * 180 / MathF.PI, g.SlopeAt(1.5f, 3.5f), 1e-3f);
        Assert.Equal((0f, 3f, 1f), (g.HeightAt(-50, -50), g.HeightAt(50, 50), g.HeightAt(50, 0)));
        Assert.Equal("dirt", g.MaterialAt(2, 2));

        var hills = Build(Everything);
        var random = new Random(3);
        for (int n = 0; n < 2000; n++)
        {
            float x = random.NextSingle() * 40 - 20, z = random.NextSingle() * 30 - 15;
            int c = Math.Min((int)((x + 20) / .5f), 79), r = Math.Min((int)((z + 15) / .5f), 59);
            V At(int i, int j) => new(-20 + (c + i) * .5f, hills.Heights[(r + j) * 81 + c + i], -15 + (r + j) * .5f);
            V a = At(0, 0), b = At(1, 1), side = x - a.X >= z - a.Z ? At(1, 0) : At(0, 1);
            V up = V.Cross(b - a, side - a);
            Assert.Equal(a.Y - (up.X * (x - a.X) + up.Z * (z - a.Z)) / up.Y, hills.HeightAt(x, z), 1e-4f);
        }
    }

    [Fact]
    public void LevelAreasAreLevelAndEaseOutWithoutAStep()
    {
        var g = Build(Grass + "\"step\": 0.25, \"hills\": 1, \"flat\": [ { \"at\": [2.1, 1.3], \"size\": [8.3, 6.2], \"height\": 2, \"blend\": 3 } ]");
        for (float x = 2.1f - 4.15f; x <= 2.1f + 4.15f; x += .1f)
            for (float z = 1.3f - 3.1f; z <= 1.3f + 3.1f; z += .1f) Assert.Equal(2, g.HeightAt(x, z), 1e-6f);
        // From 2 m high down to hills no lower than -1, over 3 m: never as steep as twice the average.
        Assert.InRange(Steepest(g), 0, 3.0 * 2 / 3);
        Assert.Equal(Build(Grass + "\"step\": 0.25, \"hills\": 1").HeightAt(-10, 5), g.HeightAt(-10, 5));
    }

    static double Steepest(Ground g) => Enumerable.Range(0, (g.Rows - 1) * (g.Columns - 1))
        .Max(i => Math.Max(g.Rise(i % (g.Columns - 1), i / (g.Columns - 1), true), g.Rise(i % (g.Columns - 1), i / (g.Columns - 1), false)));

    [Fact]
    public void LevelAreasWinOverPathsAndKeepTheirOwnHeight()
    {
        var g = Build(Everything);
        for (float x = -4; x <= 4; x += .2f) for (float z = -4; z <= 4; z += .2f) Assert.Equal(.3f, g.HeightAt(x, z), 1e-6f);
        // Two close together share the ground between them, whichever comes first.
        const string one = "{ \"at\": [-4, 0], \"size\": [4, 4], \"height\": 1, \"blend\": 5 }", two = "{ \"at\": [4, 0], \"size\": [4, 4], \"height\": -1, \"blend\": 5 }";
        Ground a = Build(Grass + $"\"flat\": [ {one}, {two} ]"), b = Build(Grass + $"\"flat\": [ {two}, {one} ]");
        Assert.Equal(a.Heights, b.Heights);
        Assert.Equal((1f, -1f), (a.HeightAt(-2, 1), a.HeightAt(2, 1)));
        Assert.Equal(0, a.HeightAt(0, 0), 1e-4f);
    }

    [Fact]
    public void PathsAreLevelAcrossAndGentleAlong()
    {
        // A straight path at an angle across hills, checked across its full width.
        var g = Build(Grass + """ "step": 0.25, "hills": 1.5, "hillSize": 8, "seed": 9, "paths": [ { "points": [[-20, -8], [20, 8]], "width": 3, "material": "dirt" } ] """);
        var bare = Build(Grass + "\"step\": 0.25, \"hills\": 1.5, \"hillSize\": 8, \"seed\": 9");
        Vector2 along = Vector2.Normalize(new(40, 16)), side = new(-along.Y, along.X);
        float worst = 0, steepest = 0, before = float.NaN, most = 0, least = 0;
        for (float s = -18; s <= 18; s += .25f)
        {
            float middle = g.HeightAt(along.X * s, along.Y * s);
            for (float d = -1.5f; d <= 1.5f; d += .1f)
            {
                Vector2 p = along * s + side * d;
                worst = MathF.Max(worst, MathF.Abs(middle - g.HeightAt(p.X, p.Y)));
                if (MathF.Abs(d) < 1.3f) Assert.Equal("dirt", g.MaterialAt(p.X, p.Y));
            }
            if (!float.IsNaN(before)) steepest = MathF.Max(steepest, MathF.Abs(middle - before) / .25f);
            (before, most, least) = (middle, MathF.Max(most, middle), MathF.Min(least, middle));
            Assert.InRange(MathF.Abs(middle - bare.HeightAt(along.X * s, along.Y * s)), 0, 1.5f);
        }
        Assert.InRange(worst, 0, .003);
        Assert.InRange(steepest, .01, .35);
        // It still climbs and falls with the land.
        Assert.InRange(most - least, .5, 3);
        Assert.Equal("grass", g.MaterialAt(0, 3));
        // Far from the path, nothing has changed.
        Assert.Equal(bare.HeightAt(0, 10), g.HeightAt(0, 10));
    }

    [Theory]
    [InlineData("{ \"points\": [[-8, 0], [6, 1], [-8, 2.5]], \"width\": 2, \"material\": \"dirt\" }")]
    [InlineData("{ \"points\": [[-8, -6], [6, 6], [6, -6], [-8, 6]], \"width\": 2, \"material\": \"dirt\" }")]
    [InlineData("{ \"points\": [[-5, 0], [0, -5], [5, 0], [0, 5], [-5, 0]], \"width\": 2, \"material\": \"dirt\" }")]
    [InlineData("{ \"points\": [[-15, 0], [15, 0]], \"width\": 2, \"material\": \"dirt\" }, { \"points\": [[0, -15], [1, 15]], \"width\": 4, \"material\": \"stone\" }")]
    public void HairpinsCrossingsAndLoopsLeaveNoStep(string paths)
    {
        double Slope(string step) => Steepest(Build($"\"size\": [18, 14], \"step\": {step}, \"material\": \"grass\", \"hills\": 1, \"hillSize\": 10, \"seed\": 5, \"paths\": [ {paths} ]"));
        // A jump would look twice as steep on cells half the size. A bank looks the same.
        double coarse = Slope("0.2"), fine = Slope("0.1");
        Assert.InRange(fine, .2, 2.5);
        Assert.InRange(fine / coarse, .8, 1.25);
    }

    [Fact]
    public void ThePathGoesThroughItsPointsAndTheLastOneIsOnTop()
    {
        var g = Build(Everything);
        Assert.Equal("dirt", g.MaterialAt(-8, -6));
        Assert.Equal("dirt", g.MaterialAt(4, 9));
        Assert.Equal("stone", g.MaterialAt(-11, 0));
        Assert.Equal("grass", g.MaterialAt(15, -10));
        var same = Build(Grass + "\"paths\": [ { \"points\": [[-20, 0], [20, 0]], \"material\": \"grass\" } ]");
        Assert.Equal(["grass"], same.Materials);
    }

    [Fact]
    public void TheLargestGroundIsQuick()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var g = Build(Everything.Replace("[40, 30]", "[150, 150]"));
        Assert.Equal(301 * 301, g.Heights.Length);
        Assert.True(watch.Elapsed.TotalSeconds < 5, $"It took {watch.Elapsed.TotalSeconds:0.0} s.");
    }

    [Fact]
    public void NumbersPutThereByCodeAreReadToo()
    {
        var g = PlaceGround.Build(new JsonObject { ["size"] = new JsonArray(4, 3.0f), ["step"] = 1, ["material"] = "grass" }, "Ground");
        Assert.Equal((5, 4), (g.Columns, g.Rows));
    }

    [Theory]
    [InlineData("\"material\": \"grass\"", "Ground needs a \"size\" in metres, such as [40, 30].")]
    [InlineData("\"size\": [40, 30]", "Ground needs a \"material\", such as \"grass\".")]
    [InlineData("\"size\": 40, \"material\": \"grass\"", "Ground size should be two numbers like [4, 3], not 40.")]
    [InlineData("\"size\": [0, 30], \"material\": \"grass\"", "Ground size is 0, but it has to be between 0.5 and 5000.")]
    [InlineData("\"size\": [40, 30], \"material\": 3", "Ground material should be a name in quotes, not 3.")]
    [InlineData(Grass + "\"hils\": 1", "Ground has a field \"hils\", which it does not know. It can have: size, at, step, material, hills, hillSize, seed, flat, paths.")]
    [InlineData(Grass + "\"hills\": \"high\"", "Ground hills should be a number, not \"high\".")]
    [InlineData(Grass + "\"hills\": -1", "Ground hills is -1, but it has to be between 0 and 100.")]
    [InlineData(Grass + "\"seed\": 1.5", "Ground seed should be a whole number, not 1.5.")]
    [InlineData(Grass + "\"step\": 0", "Ground step is 0, but it has to be between 0.05 and 20.")]
    [InlineData(Grass + "\"step\": 0.1", "Ground would be 400 x 300 cells, and the most is 300 x 300. Use a \"step\" of at least 0.14, or a smaller \"size\".")]
    [InlineData(Grass + "\"step\": 0.5, \"hills\": 1, \"hillSize\": 1", "Ground hillSize is 1, too small to draw with a step of 0.5. Use 2 or more, or a smaller \"step\".")]
    [InlineData(Grass + "\"flat\": {}", "Ground flat should be a list in [ ].")]
    [InlineData(Grass + "\"flat\": [ 3 ]", "Ground flat area 1 should be a group in { }.")]
    [InlineData(Grass + "\"flat\": [ { \"at\": [0, 0] } ]", "Ground flat area 1 needs a \"size\" in metres, such as [8, 8].")]
    [InlineData(Grass + "\"flat\": [ { \"size\": [2, 2], \"hight\": 1 } ]", "Ground flat area 1 has a field \"hight\", which it does not know. It can have: at, size, height, blend.")]
    [InlineData(Grass + "\"flat\": [ { \"size\": [2, 2], \"blend\": 0 } ]", "Ground flat area 1 blend is 0, which would leave a cliff at its edge. Use at least the ground's step, 0.5.")]
    [InlineData(Grass + "\"flat\": [ { \"size\": [2, 2], \"at\": [30, 0] } ]", "Ground flat area 1 is outside the ground. Its \"at\" is measured from the middle of the place.")]
    [InlineData(Grass + "\"flat\": [ { \"size\": [2, 2] }, { \"size\": [2, 2], \"at\": [2.5, 0], \"height\": 1 } ]", "Ground flat areas 1 and 2 have different heights but touch, or almost do. Leave more than 1 m between them, or give them the same \"height\".")]
    [InlineData(Grass + "\"paths\": [ { \"points\": [[0, 0], [5, 0]] } ]", "Ground path 1 needs a \"material\", such as \"dirt\".")]
    [InlineData(Grass + "\"paths\": [ { \"material\": \"dirt\" } ]", "Ground path 1: \"points\" should be a list of 2 to 200 points like [[-20, 0], [20, 2]].")]
    [InlineData(Grass + "\"paths\": [ { \"points\": [[0, 0], [5]], \"material\": \"dirt\" } ]", "Ground path 1 point 2 should be two numbers, x and z: \"points\" should be a list of 2 to 200 points like [[-20, 0], [20, 2]].")]
    [InlineData(Grass + "\"paths\": [ { \"points\": [[0, 0], [0, 0]], \"material\": \"dirt\" } ]", "Ground path 1 point 2 is in the same place as the one before it.")]
    [InlineData(Grass + "\"paths\": [ { \"points\": [[0, 0], [900, 0]], \"material\": \"dirt\" } ]", "Ground path 1 point 2 is far outside the ground. End the path just past the ground's edge instead.")]
    [InlineData(Grass + "\"paths\": [ { \"points\": [[30, 0], [30, 9]], \"material\": \"dirt\" } ]", "Ground path 1 never crosses the ground. Its points are measured from the middle of the place.")]
    [InlineData(Grass + "\"step\": 0.5, \"paths\": [ { \"points\": [[0, 0], [5, 0]], \"width\": 0.8, \"material\": \"dirt\" } ]", "Ground path 1 is 0.8 m wide, too narrow to draw with a step of 0.5. Make it 1 or wider, or give the ground a smaller \"step\".")]
    [InlineData(Grass + "\"step\": 0.5, \"paths\": [ { \"points\": [[0, 0], [5, 0]], \"blend\": 0.2, \"material\": \"dirt\" } ]", "Ground path 1 blend is 0.2, which would leave a cliff at its edge. Use at least the ground's step, 0.5.")]
    public void MistakesAreExplained(string fields, string expected) => Assert.Equal(expected, Refused(fields));

    [Fact]
    public void AnEndlessPathIsRefused() => Assert.Contains("m long, too long for a step of 0.2. Split it in two or use a larger \"step\".",
        Refused(Grass + $"\"step\": 0.2, \"paths\": [ {{ \"points\": [ {string.Join(",", Enumerable.Range(0, 200).Select(i => $"[{(i % 2 == 0 ? -20 : 20)}, {i % 30 - 15}]"))} ], \"width\": 1, \"material\": \"dirt\" }} ]"));

    [Fact]
    public void TooManyPathsAreRefused() => Assert.Equal("Ground paths lists 101, and the most is 100.",
        Refused(Grass + $"\"paths\": [ {string.Join(",", Enumerable.Repeat("{}", 101))} ]"));
}
