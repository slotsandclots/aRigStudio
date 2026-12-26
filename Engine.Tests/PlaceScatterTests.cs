using System.Globalization;

namespace Studio.Tests;

// Scattering pieces over a place (Studio/Engine/PlaceScatter.cs).
public class PlaceScatterTests
{
    static readonly (string Id, V Low, V High)[] Kinds =
    [
        ("bush", new(-.4f, 0, -.4f), new(.4f, .8f, .4f)),
        // Longer than it is deep, and its origin is not in its middle.
        ("log", new(-.2f, 0, -.2f), new(1.4f, .4f, .2f))
    ];

    static JsonObject Spec(string fields) => JsonNode.Parse("{" + fields.TrimEnd(' ', ',') + "}")!.AsObject();
    static List<Spot> Fill(string fields, Ground? ground = null, params Footprint[] taken) => PlaceScatter.Fill(Spec(fields), "Scatter \"Bushes\"", Kinds, ground, taken);
    static string Refused(string fields, Ground? ground = null) => Assert.Throws<InvalidDataException>(() => Fill(fields, ground)).Message;
    static Ground Land(string fields) => PlaceGround.Build(Spec("\"size\": [40, 30], \"material\": \"grass\", " + fields), "Ground");
    static Footprint Foot(Spot s)
    {
        var kind = Kinds.First(k => k.Id == s.Piece);
        return PlaceScatter.Foot(kind.Low, kind.High, s.At.X, s.At.Z, s.Turn, s.Scale);
    }

    // The corners, worked out through a matrix like the one that places the piece.
    static V[] Corners(Footprint f)
    {
        var turn = M.CreateRotationY(f.Turn * MathF.PI / 180) * M.CreateTranslation(f.X, 0, f.Z);
        return [.. new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) }.Select(c => V.Transform(new(c.Item1 * f.HalfWidth, 0, c.Item2 * f.HalfDepth), turn))];
    }

    const string Both = "\"pieces\": [\"bush\", \"log\"], \"turn\": \"any\", ", Area = "\"size\": [30, 20], ";

    [Fact]
    public void TheSameSeedGivesTheSameSpotsEverywhere()
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            foreach (string name in new[] { "", "de-DE", "ar-SA" })
            {
                CultureInfo.CurrentCulture = new CultureInfo(name);
                var spots = Fill(Both + Area + "\"count\": 60, \"seed\": 7, \"scale\": [0.8, 1.2]");
                Assert.Equal(60, spots.Count);
                Assert.Equal(new Spot("log", new(0.73f, 0, -3.957f), 238.9f, 1.153f), spots[0]);
                Assert.Equal(new Spot("bush", new(6.956f, 0, -3.326f), 212f, 1.141f), spots[59]);
                Assert.Equal(-211001, spots.Sum(s => (long)MathF.Round(s.At.X * 1000) * 31 + (long)MathF.Round(s.At.Z * 1000) * 17 + (long)MathF.Round(s.Turn * 10) + (long)MathF.Round(s.Scale * 1000)));
            }
        }
        finally { CultureInfo.CurrentCulture = culture; }
        Assert.NotEqual(Fill(Both + Area + "\"count\": 5"), Fill(Both + Area + "\"count\": 5, \"seed\": 2"));
        Assert.Equal(Fill(Both + Area + "\"count\": 5"), Fill(Both + Area + "\"count\": 5, \"seed\": 1, \"at\": [0, 0], \"scale\": 1, \"spacing\": 0.5, \"avoid\": 0.25, \"maxSlope\": 90, \"offPaths\": false, \"name\": \"Bushes\""));
    }

    [Fact]
    public void AskingForMoreKeepsTheSpotsThereWere()
    {
        var many = Fill(Both + Area + "\"count\": 200, \"spacing\": 0.2");
        foreach (int count in new[] { 1, 10, 90 }) Assert.Equal(many.Take(count), Fill(Both + Area + $"\"count\": {count}, \"spacing\": 0.2"));
    }

    [Theory]
    [InlineData(20)]
    [InlineData(400)]
    public void SpotsAreSpreadEvenly(int count)
    {
        var spots = Fill($"\"pieces\": [\"bush\"], \"size\": [60, 60], \"spacing\": 0, \"avoid\": 0, \"count\": {count}");
        // The widest that `count` spots could ever stand apart is a honeycomb. Plain random spots come within a tenth of that.
        double honeycomb = Math.Sqrt(2 / Math.Sqrt(3) * 60 * 60 / count);
        Assert.True(spots.Min(a => spots.Where(b => b != a).Min(b => V.Distance(a.At, b.At))) > honeycomb * .55);
        Assert.All(new[] { -1, 1 }, x => Assert.All(new[] { -1, 1 }, z => Assert.InRange(spots.Count(s => s.At.X * x > 0 && s.At.Z * z > 0), count / 4 * .6, count / 4 * 1.4)));
    }

    [Fact]
    public void PiecesKeepTheirDistanceAndStayInTheArea()
    {
        Footprint[] taken = [new(2, 1, 3, 1, 30), new(-8, -4, 1, 1, 45)];
        var spots = Fill(Both + "\"size\": [24, 16], \"at\": [1, 0], \"count\": 5000, \"spacing\": 0.6, \"avoid\": 0.9, \"scale\": [0.5, 1.5]", null, taken);
        Assert.InRange(spots.Count, 60, 200);
        var feet = spots.Select(Foot).ToArray();
        for (int i = 0; i < feet.Length; i++)
        {
            Assert.All(Corners(feet[i]), c => Assert.True(c.X >= -11.001 && c.X <= 13.001 && MathF.Abs(c.Z) <= 8.001));
            Assert.All(taken, t => Assert.True(PlaceScatter.Gap(feet[i], t) >= .899));
            // `avoid` is larger than `spacing` here, so it holds between the spots as well.
            for (int j = 0; j < i; j++) Assert.True(PlaceScatter.Gap(feet[i], feet[j]) >= .899);
        }
        Assert.All(spots, s => Assert.True(s.Scale is >= .5f and <= 1.5f && s.At.Y == 0 && s.Turn is >= 0 and < 360));
        Assert.True(spots.Min(s => s.Scale) < .7f && spots.Max(s => s.Turn) > 300);
        Assert.Contains(spots, s => s.Piece == "bush");
        Assert.Contains(spots, s => s.Piece == "log");
    }

    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(3, 0, 0, 1)]
    [InlineData(3, 4, 0, 2.2360680)]
    // A square on its corner reaches 1.4142 sideways.
    [InlineData(3, 0, 45, 0.5857864)]
    [InlineData(2.4, 0, 45, 0)]
    // Their upright boxes overlap here, but they do not.
    [InlineData(2.2, 1.6, 45, 0.2727922)]
    public void TheGapIsExact(double x, double z, double turn, double expected)
    {
        Footprint a = new(0, 0, 1, 1, 0), b = new((float)x, (float)z, 1, 1, (float)turn);
        Assert.Equal(expected, PlaceScatter.Gap(a, b), 1e-5);
        Assert.Equal(expected, PlaceScatter.Gap(b, a), 1e-5);
    }

    [Fact]
    public void TheFloorSpaceMatchesThePlacedPiece()
    {
        // The log's far end, placed by the same turn that Blender uses.
        var place = M.CreateScale(2) * M.CreateRotationY(70 * MathF.PI / 180) * M.CreateTranslation(5, 0, -3);
        V[] corners = Corners(PlaceScatter.Foot(Kinds[1].Low, Kinds[1].High, 5, -3, 70, 2));
        V end = V.Transform(new(1.4f, 0, .2f), place);
        Assert.Contains(corners, c => V.Distance(c, end) < 1e-4f);
    }

    [Fact]
    public void PiecesRestOnTheLowestGroundUnderThem()
    {
        var g = Land("\"hills\": 2, \"hillSize\": 10, \"step\": 0.5");
        var spots = Fill(Both + "\"count\": 150", g);
        Assert.Equal(150, spots.Count);
        Assert.Contains(spots, s => MathF.Abs(s.At.X) > 15);
        foreach (var s in spots)
        {
            V[] c = Corners(Foot(s));
            float lowest = float.PositiveInfinity, middle = g.HeightAt(s.At.X, s.At.Z), half = Kinds.First(k => k.Id == s.Piece).High.Y * s.Scale / 2;
            for (int i = 0; i <= 20; i++) for (int j = 0; j <= 20; j++)
            {
                V p = V.Lerp(V.Lerp(c[0], c[1], i / 20f), V.Lerp(c[3], c[2], i / 20f), j / 20f);
                Assert.True(g.Contains(p.X, p.Z));
                lowest = MathF.Min(lowest, g.HeightAt(p.X, p.Z));
            }
            // Nothing hangs in the air, unless that would bury more than half of the piece.
            Assert.Equal(MathF.Max(lowest, middle - half), s.At.Y, .02f);
        }
    }

    [Fact]
    public void ALowWidePieceOnASteepSlopeIsNotSwallowed()
    {
        // 45 degrees, falling along x: the log's far end is 1.4 m lower, and it is 0.4 m tall.
        var slope = new Ground(-10, -10, 20, 2, 2, [10, -10, 10, -10], [0], ["grass"]);
        var spot = Assert.Single(PlaceScatter.Fill(Spec("\"pieces\": [\"log\"], \"count\": 1"), "S", Kinds, slope, []));
        Assert.Equal(-spot.At.X - .2f, spot.At.Y, .001f);
        Assert.Empty(PlaceScatter.Fill(Spec("\"pieces\": [\"log\"], \"count\": 1, \"maxSlope\": 44"), "S", Kinds, slope, []));
        Assert.Single(PlaceScatter.Fill(Spec("\"pieces\": [\"log\"], \"count\": 1, \"maxSlope\": 45"), "S", Kinds, slope, []));
    }

    [Fact]
    public void PathsAndSteepGroundAreLeftAlone()
    {
        var g = Land("\"step\": 0.25, \"hills\": 2, \"hillSize\": 8, \"paths\": [ { \"points\": [[-20, -5], [0, 5], [20, -5]], \"width\": 4, \"material\": \"dirt\" } ]");
        var spots = Fill(Both + "\"count\": 5000, \"spacing\": 0.1, \"avoid\": 0, \"offPaths\": true, \"maxSlope\": 20", g);
        Assert.InRange(spots.Count, 50, 1000);
        foreach (var s in spots)
        {
            V[] c = Corners(Foot(s));
            for (int i = 0; i <= 12; i++) for (int j = 0; j <= 12; j++)
            {
                V p = V.Lerp(V.Lerp(c[0], c[1], i / 12f), V.Lerp(c[3], c[2], i / 12f), j / 12f) * .999f + new V(s.At.X, 0, s.At.Z) * .001f;
                Assert.Equal("grass", g.MaterialAt(p.X, p.Z));
                Assert.InRange(g.SlopeAt(p.X, p.Z), 0, 20.01f);
            }
        }
        Assert.Contains(Fill(Both + "\"count\": 300", g), s => g.MaterialAt(s.At.X, s.At.Z) == "dirt");
    }

    [Fact]
    public void AreasAreCutOffAtTheGroundsEdge()
    {
        var g = Land("");
        Assert.All(Fill(Both + "\"count\": 60, \"at\": [20, 15], \"size\": [20, 20]", g), s => Assert.True(s.At.X is >= 10 and <= 20 && s.At.Z is >= 5 and <= 15));
        Assert.Contains("is outside the ground", Refused(Both + "\"count\": 5, \"at\": [40, 0], \"size\": [10, 10]", g));
    }

    [Fact]
    public void FewerComeBackWhenNoMoreFit()
    {
        Assert.InRange(Fill("\"pieces\": [\"bush\"], \"count\": 50, \"size\": [2, 2], \"spacing\": 0, \"avoid\": 0").Count, 2, 4);
        Assert.Empty(Fill("\"pieces\": [\"bush\"], \"count\": 50, \"size\": [0.5, 2]"));
        Assert.Empty(Fill("\"pieces\": [\"bush\"], \"count\": 50, \"size\": [5, 5]", null, new Footprint(0, 0, 9, 9, 10)));
    }

    [Fact]
    public void TurnsAndScalesAreAsAsked()
    {
        Assert.All(Fill("\"pieces\": [\"log\"], \"size\": [30, 20], \"count\": 20"), s => Assert.Equal((0f, 1f), (s.Turn, s.Scale)));
        Assert.All(Fill("\"pieces\": [\"log\"], \"size\": [30, 20], \"count\": 20, \"turn\": -45, \"scale\": 2"), s => Assert.Equal((-45f, 2f), (s.Turn, s.Scale)));
    }

    [Fact]
    public void PiecesGoByNameOrInTheOrderGiven()
    {
        Assert.All(Fill("\"pieces\": [\"log\"], \"size\": [30, 20], \"count\": 20"), s => Assert.Equal("log", s.Piece));
        // The caller may use other names for the same pieces, such as file names.
        Assert.Contains(Fill("\"pieces\": [\"Oak bush\", \"Old log\"], \"size\": [30, 20], \"count\": 20"), s => s.Piece == "log");
        Assert.InRange(Fill("\"pieces\": [\"bush\", \"bush\", \"bush\", \"log\"], \"size\": [100, 100], \"count\": 400").Count(s => s.Piece == "bush"), 260, 340);
    }

    [Fact]
    public void FiveThousandAreQuick()
    {
        var g = PlaceGround.Build(Spec("\"size\": [150, 150], \"material\": \"grass\", \"hills\": 1"), "Ground");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(5000, PlaceScatter.Fill(Spec(Both + "\"count\": 5000, \"scale\": [0.4, 0.6]"), "S", Kinds, g, []).Count);
        // About half a second; the limit is generous because test computers are often busy.
        Assert.True(watch.Elapsed.TotalSeconds < 6, $"It took {watch.Elapsed.TotalSeconds:0.0} s.");
    }

    const string Good = "\"pieces\": [\"bush\"], \"count\": 5, \"size\": [9, 9], ";

    [Theory]
    [InlineData("\"count\": 5, \"size\": [9, 9]", "needs a list of \"pieces\" to scatter, such as [\"bush\"].")]
    [InlineData("\"pieces\": [], \"count\": 5, \"size\": [9, 9]", "needs a list of \"pieces\" to scatter, such as [\"bush\"].")]
    [InlineData("\"pieces\": [4], \"count\": 5, \"size\": [9, 9]", "pieces should be names in quotes, not 4.")]
    [InlineData("\"pieces\": [\"tree\"], \"count\": 5, \"size\": [9, 9]", "uses the piece \"tree\", which the place does not list under \"pieces\".")]
    [InlineData("\"pieces\": [\"bush\"], \"size\": [9, 9]", "needs a \"count\", how many to scatter, such as 30.")]
    [InlineData("\"pieces\": [\"bush\"], \"count\": 5", "needs a \"size\" in metres, such as [10, 10], because the place has no ground to cover.")]
    [InlineData("\"pieces\": [\"bush\"], \"count\": 6000, \"size\": [9, 9]", "count is 6000, but it has to be between 1 and 5000.")]
    [InlineData("\"pieces\": [\"bush\"], \"count\": 2.5, \"size\": [9, 9]", "count should be a whole number, not 2.5.")]
    [InlineData(Good + "\"spaceing\": 1", "has a field \"spaceing\", which it does not know. It can have: name, pieces, count, seed, at, size, spacing, scale, turn, avoid, maxSlope, offPaths.")]
    [InlineData(Good + "\"name\": 4", "name should be a name in quotes, not 4.")]
    [InlineData(Good + "\"spacing\": -1", "spacing is -1, but it has to be between 0 and 1000.")]
    [InlineData(Good + "\"avoid\": null", "avoid should be a number, not empty.")]
    [InlineData(Good + "\"maxSlope\": 91", "maxSlope is 91, but it has to be between 0 and 90.")]
    [InlineData(Good + "\"offPaths\": \"yes\"", "offPaths can be true or false.")]
    [InlineData(Good + "\"turn\": \"random\"", "turn should be \"any\" or a number of degrees, not \"random\".")]
    [InlineData(Good + "\"turn\": [0, 1, 2]", "turn should be \"any\" or a number of degrees, not [0,1,2].")]
    [InlineData(Good + "\"scale\": 0", "scale is 0, but it has to be between 0.01 and 100.")]
    [InlineData(Good + "\"scale\": [1]", "scale should be two numbers like [4, 3], not [1].")]
    [InlineData(Good + "\"scale\": [2, 1]", "scale should be [smallest, largest], so its first number can't be the larger one.")]
    public void MistakesAreExplained(string fields, string expected) => Assert.Equal("Scatter \"Bushes\" " + expected, Refused(fields));
}
