namespace Studio.Tests;

// How much room a prop takes up without starting Blender (Studio/Engine/PropBounds.cs). The numbers
// here are the smallest and largest positions in the GLBs that Blender 5.2 made from the same recipes.
public class PropBoundsTests
{
    static JsonObject Resolved(string json, Func<PropSetting, double>? pick = null)
    {
        var plan = PropRecipe.Open(json);
        return PropSettings.Resolve(plan.Recipe, PropSettings.Values(plan.Settings, pick == null ? null : plan.Settings.ToDictionary(s => s.Name, pick)));
    }

    static JsonObject Part(string part) => Resolved($$"""{ "format": "{{PropRecipe.NewFormat}}", "name": "One", "parts": [ {{part}} ] }""");

    static void Near(V expected, V actual, float tolerance)
    {
        Assert.Equal(expected.X, actual.X, tolerance);
        Assert.Equal(expected.Y, actual.Y, tolerance);
        Assert.Equal(expected.Z, actual.Z, tolerance);
    }

    [Theory]
    [InlineData("lantern-post", "default", -0.538, 0, -0.493, 0.538, 3.306, 0.493)]
    [InlineData("lantern-walk", "default", -1.5, 0, -1.5, 1.5, 1.579, 1.5)]
    [InlineData("luggage-cart", "default", -0.525, 0, -0.3, 0.525, 1.82, 0.3)]
    [InlineData("luggage-cart", "high", -0.675, 0, -0.375, 0.675, 2, 0.375)]
    [InlineData("luggage-cart", "low", -0.425, 0, -0.25, 0.425, 1.5, 0.25)]
    [InlineData("market-stall", "default", -1.21, 0, -0.743, 1.21, 2.374, 0.919)]
    [InlineData("market-stall", "high", -1.71, 0, -0.744, 1.71, 2.774, 0.92)]
    [InlineData("market-stall", "low", -0.91, 0, -0.744, 0.91, 2.224, 0.92)]
    [InlineData("motel-ice-machine", "default", -0.39, 0, -0.45, 0.39, 1.75, 0.383)]
    [InlineData("neon-sign", "default", -1.15, 0, -0.31, 1.707, 5.2, 0.31)]
    [InlineData("neon-sign", "high", -1.15, 0, -0.31, 1.707, 7, 0.31)]
    [InlineData("neon-sign", "low", -1.15, 0, -0.31, 1.15, 3.8, 0.31)]
    [InlineData("potion-bottle", "default", -0.068, 0, -0.068, 0.068, 0.2, 0.074)]
    [InlineData("potion-bottle", "high", -0.093, 0, -0.093, 0.093, 0.3, 0.099)]
    [InlineData("potion-bottle", "low", -0.053, 0, -0.053, 0.053, 0.16, 0.059)]
    [InlineData("treasure-chest", "default", -0.517, 0, -0.313, 0.517, 0.731, 0.336)]
    [InlineData("treasure-chest", "high", -0.717, 0, -0.864, 0.717, 1.174, 0.405)]
    [InlineData("treasure-chest", "low", -0.392, 0, -0.253, 0.392, 0.671, 0.276)]
    [InlineData("vending-machine", "default", -0.478, 0, -0.43, 0.478, 1.83, 0.442)]
    [InlineData("vending-machine", "high", -0.578, 0, -0.43, 0.578, 2, 0.442)]
    [InlineData("vending-machine", "low", -0.403, 0, -0.43, 0.403, 1.65, 0.442)]
    [InlineData("wishing-well", "default", -0.95, 0, -0.886, 0.96, 2.448, 0.886)]
    [InlineData("wishing-well", "high", -1.2, 0, -1.136, 1.21, 2.708, 1.136)]
    [InlineData("wishing-well", "low", -0.736, 0, -0.736, 0.81, 2.01, 0.736)]
    [InlineData("bedside-table", "default", -0.261, 0, -0.207, 0.261, 0.6, 0.218)]
    public void EveryRecipeTakesUpTheRoomBlenderSays(string recipe, string at, double x0, double y0, double z0, double x1, double y1, double z1)
    {
        var (low, high) = PropBounds.Of(Resolved(File.ReadAllText(PropRecipe.FindPath(recipe)), at == "low" ? s => s.Low : at == "high" ? s => s.High : null));
        // The table's feet are cut off level with the floor, and cuts are not counted.
        if (recipe == "bedside-table") Assert.Equal(-.02f, low.Y, .002f);
        else Assert.Equal(y0, low.Y, .01);
        Near(new((float)x0, low.Y, (float)z0), low, .01f);
        Near(new((float)x1, (float)y1, (float)z1), high, .01f);
    }

    [Theory]
    [InlineData("""{ "shape": "cylinder", "radius": 0.3, "length": 1, "sides": 5, "axis": "x", "at": [0.1, 0.2, 0.3], "turn": [10, 20, 30] }""", -0.456, -0.252, -0.12, 0.681, 0.7, 0.75)]
    [InlineData("""{ "shape": "cylinder", "radius": 0.3, "length": 1, "sides": 5, "axis": "z", "turn": [40, 0, 0] }""", -0.285, -0.507, -0.539, 0.285, 0.551, 0.576)]
    [InlineData("""{ "shape": "cone", "radius": 0.3, "topRadius": 0.1, "length": 1, "sides": 3, "axis": "x", "turn": [0, 33, 0] }""", -0.561, -0.15, -0.345, 0.467, 0.3, 0.49)]
    [InlineData("""{ "shape": "cone", "radius": 0.3, "length": 1, "sides": 5, "axis": "z", "mirror": "xz", "at": [1, 0, 2], "repeat": { "count": 3, "step": [0.7, -0.5, 1.3] } }""", -2.7, -1.285, -5.1, 2.7, 0.285, 5.1)]
    [InlineData("""{ "shape": "sphere", "radius": [0.5, 1, 0.3], "sides": 7, "turn": [0, 0, 50] }""", -0.766, -0.719, -0.27, 0.766, 0.719, 0.3)]
    [InlineData("""{ "shape": "spin", "smooth": true, "profile": [[0, 0], [0.6, 0.3], [0.2, 0.7], [0.9, 1.2], [0, 1.5]], "axis": "x", "sides": 9 }""", 0, -0.846, -0.887, 1.5, 0.9, 0.887)]
    [InlineData("""{ "shape": "spin", "smooth": true, "loop": true, "profile": [[0.5, 0], [1, 0.2], [0.8, 0.6], [0.4, 0.5]], "turn": [30, 40, 50] }""", -1.037, -0.454, -0.847, 0.797, 0.961, 1.043)]
    [InlineData("""{ "shape": "spin", "smooth": true, "profile": [[0, 0], [0.5, 0], [0.5, 0], [0.8, 0.6], [0.8, 0.6], [0.7, 0.6], [0.7, 0.6], [0.3, 0.1], [0, 0.1]] }""", -0.8, 0, -0.8, 0.8, 0.6, 0.8)]
    [InlineData("""{ "shape": "sweep", "smooth": true, "size": [0.2, 0.1], "path": [[0, 0, 0], [1, 0.5, 0], [1.5, 1.5, 1], [0, 2, 1.5]], "turn": [5, 40, 0] }""", -0.08, -0.054, -0.727, 1.945, 1.961, 1.328)]
    [InlineData("""{ "shape": "sweep", "smooth": true, "loop": true, "size": [0.1, 0.05], "path": [[0, 0, 0], [1, 0.5, 0], [1.5, 1.5, 1], [0, 1, 1.5]] }""", -0.244, -0.026, -0.168, 1.577, 1.57, 1.573)]
    [InlineData("""{ "shape": "sweep", "radius": 0.1, "sides": 4, "path": [[0, 0, 0], [0, 1, 0], [1, 1, 0], [1, 1, 1]] }""", -0.1, 0, -0.1, 1.1, 1.1, 1)]
    [InlineData("""{ "shape": "sweep", "radius": 0.1, "bend": 0.3, "path": [[0, 0, 0], [0, 1, 0], [1, 1.2, 0], [1.4, 1, 1]] }""", -0.1, 0, -0.1, 1.493, 1.277, 1.041)]
    [InlineData("""{ "shape": "sweep", "size": [0.3, 0.1], "loop": true, "path": [[0, 0, 0], [2, 0, 0], [2, 0, 1], [0, 1, 1]] }""", -0.15, -0.095, -0.157, 2.158, 1.218, 1.141)]
    [InlineData("""{ "shape": "text", "text": "VACANCY", "size": 1, "depth": 0.1 }""", -2.37, -0.309, -0.05, 2.37, 0.391, 0.05, 0.1)]
    [InlineData("""{ "shape": "text", "text": "Hello gy", "size": 1, "depth": 0 }""", -1.595, -0.53, 0, 1.671, 0.382, 0, 0.2)]
    [InlineData("""{ "shape": "text", "text": "A\nB\nC", "size": 1, "depth": 0 }""", -0.334, -1.309, 0, 0.334, 1.386, 0, 0.1)]
    public void EveryShapeTakesUpTheRoomBlenderSays(string part, double x0, double y0, double z0, double x1, double y1, double z1, double tolerance = .005)
    {
        var (low, high) = PropBounds.Of(Part(part));
        Near(new((float)x0, (float)y0, (float)z0), low, (float)tolerance);
        Near(new((float)x1, (float)y1, (float)z1), high, (float)tolerance);
    }

    [Fact]
    public void TheBoxGoesRoundEveryPartAndLeavesCutsOut()
    {
        var (low, high) = PropBounds.Of(Resolved($$"""
            { "format": "{{PropRecipe.NewFormat}}", "name": "Two", "parts": [
              { "shape": "box", "size": [1, 2, 3], "at": [0, 1, 0], "cuts": [ { "shape": "box", "size": [9, 1, 9], "at": [0, 2, 0] } ] },
              { "shape": "box", "size": [0.2, 0.2, 0.2], "at": [3, 0.1, 0], "mirror": "x" } ] }
            """));
        Near(new(-3.1f, 0, -1.5f), low, 1e-5f);
        Near(new(3.1f, 2, 1.5f), high, 1e-5f);
    }

    [Theory]
    [InlineData("""{ "name": "Lid", "shape": "box", "size": [1, 1] }""", "Part \"Lid\" size should be three numbers like [0.5, 1, 0.2].")]
    [InlineData("""{ "name": "Lid", "shape": "box", "size": [1, 0, 1] }""", "Part \"Lid\" size needs three sizes above zero.")]
    [InlineData("""{ "name": "Lid", "shape": "box", "size": [1, true, 1] }""", "Part \"Lid\" size should be a number, not true.")]
    [InlineData("""{ "shape": "sphere", "radius": [1, 0, 1] }""", "Part 1 radius needs three sizes above zero.")]
    [InlineData("""{ "shape": "cylinder", "length": 1 }""", "Part 1 radius should be a number, not empty.")]
    [InlineData("""{ "shape": "cylinder", "radius": 60, "length": 1 }""", "Part 1 radius is 60, but it has to be between 0.0005 and 50.")]
    [InlineData("""{ "shape": "cone", "radius": 1, "length": 1, "axis": "up" }""", "Part 1: \"axis\" can be \"x\", \"y\" or \"z\".")]
    [InlineData("""{ "shape": "box", "size": [1, 1, 1], "mirror": "y" }""", "Part 1: \"mirror\" can be \"x\", \"z\" or \"xz\".")]
    [InlineData("""{ "shape": "box", "size": [1, 1, 1], "repeat": 3 }""", "Part 1: \"repeat\" should look like {\"count\": 4, \"step\": [0, 0.1, 0]}.")]
    [InlineData("""{ "shape": "spin", "profile": [[0, 0]] }""", "Part 1 profile should be a list of at least 2 points.")]
    [InlineData("""{ "shape": "spin", "profile": [[0, 0], [1]] }""", "Part 1 profile point 2 should be two numbers.")]
    [InlineData("""{ "shape": "spin", "profile": [[1, 0], [1, 1]], "smooth": 1 }""", "Part 1: \"smooth\" can be true or false.")]
    [InlineData("""{ "shape": "sweep", "radius": 0.1, "path": [[0, 0, 0], [0, 0, 0]] }""", "Part 1 path needs at least two different points.")]
    [InlineData("""{ "shape": "sweep", "path": [[0, 0, 0], [0, 0, 1]] }""", "Part 1 needs either a \"radius\" (round) or a \"size\" of [width, height] (rectangular), and not both.")]
    [InlineData("""{ "shape": "sweep", "size": 1, "path": [[0, 0, 0], [0, 0, 1]] }""", "Part 1 size should be two numbers like [0.04, 0.02].")]
    [InlineData("""{ "shape": "text", "text": " " }""", "Part 1: a text part needs \"text\", such as \"ICE\".")]
    public void MistakesNameThePart(string part, string expected) =>
        Assert.Equal(expected, Assert.Throws<InvalidDataException>(() => PropBounds.Of(Part(part))).Message);

    [Theory]
    [InlineData("""{ }""", "The prop recipe needs a list of \"parts\".")]
    [InlineData("""{ "parts": [ 3 ] }""", "Part 1 should be a group in { }.")]
    [InlineData("""{ "parts": [ { "shape": "blob" } ] }""", "Part 1 has shape \"blob\". Shapes: box, cylinder, text, sphere, cone, spin, sweep, hull.")]
    public void MistakesInTheRecipeAreExplained(string recipe, string expected) =>
        Assert.Equal(expected, Assert.Throws<InvalidDataException>(() => PropBounds.Of(JsonNode.Parse(recipe)!.AsObject())).Message);
}
