namespace Studio.Tests;

public class BodySculptTests
{
    static CharacterRecipe Recipe(string name) => CharacterRecipe.Load(CharacterRecipe.FindPath(name));
    static Surface Skin(Rig rig) => rig.Parts.Single(p => p.Name == "skin_body");

    [Theory, InlineData("celeste"), InlineData("base-male-average")]
    public void RingsOfOneChangeNothing(string name)
    {
        var after = Recipe(name); after.Body.Sculpt = new() { Body = [new() { At = 0 }, new() { At = 4 }], Arm = [new() { At = 1 }] };
        var a = Skin(CharacterBuilder.Build(Recipe(name))); var b = Skin(CharacterBuilder.Build(after));
        Assert.Equal(a.Vertices.Length, b.Vertices.Length);
        Assert.All(a.Vertices.Zip(b.Vertices), p => Assert.True(V.Distance(p.First, p.Second) < .0002f));
    }

    [Theory, InlineData("vesper"), InlineData("base-male-broad")]
    public void ANarrowerWaistStaysAtTheWaistAndLeavesFaceAndFeet(string name)
    {
        var plain = Recipe(name); var after = Recipe(name);
        after.Body.Sculpt = new() { Body = [new() { At = 3 }, new() { At = 4, Width = .85f }, new() { At = 5 }] };
        Rig a = CharacterBuilder.Build(plain), b = CharacterBuilder.Build(after);
        float waist = a.Rest["spine"].Y + .35f * (a.Rest["chest"].Y - a.Rest["spine"].Y), foot = a.Rest["leftFoot"].Y;
        static float Wide(Rig rig, float y) => Skin(rig).Vertices.Where(p => MathF.Abs(p.Y - y) < .015f && MathF.Abs(p.X) < .22f).Max(p => p.X);
        Assert.InRange(Wide(b, waist) / Wide(a, waist), .82f, .92f);
        // Hair and tail bones hang on the measured body, so only the skeleton itself has to stay.
        Assert.All(new[] { "hips", "spine", "chest", "neck", "head", "leftUpperArm", "leftHand", "leftUpperLeg", "leftLowerLeg", "leftFoot" }, k => Assert.Equal(a.Rest[k], b.Rest[k]));
        var face = a.Parts.Single(p => p.Name == "face_skin"); var same = b.Parts.Single(p => p.Name == "face_skin");
        Assert.Equal(face.Indices.Where(i => face.Vertices[i].Y > a.Rest["head"].Y).Select(i => face.Vertices[i]).ToHashSet(), same.Indices.Where(i => same.Vertices[i].Y > b.Rest["head"].Y).Select(i => same.Vertices[i]).ToHashSet());
        Assert.Equal(Skin(a).Vertices.Where(p => p.Y < foot - .03f).ToHashSet(), Skin(b).Vertices.Where(p => p.Y < foot - .03f).ToHashSet());
    }

    [Fact]
    public void ASculptedCharacterSavesAndOpensAgain()
    {
        Assert.DoesNotContain("culpt", System.Text.Json.JsonSerializer.Serialize(new CharacterRecipe(), Scene.Options));
        var recipe = Recipe("nyx"); recipe.Body.Sculpt = new() { Body = [new() { At = 2.5f, Back = 1.04f }] };
        string text = System.Text.Json.JsonSerializer.Serialize(recipe, Scene.Options);
        var back = System.Text.Json.JsonSerializer.Deserialize<CharacterRecipe>(text, Scene.Options)!;
        Assert.Equal(1.04f, Assert.Single(back.Body.Sculpt!.Body).Back);
    }
}
