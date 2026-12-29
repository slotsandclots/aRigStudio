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

    [Fact]
    public void ALoweredArmPullsEvenlyOnTheBackOfAFinishedShoulder()
    {
        var plain = Recipe("base-male-broad"); var after = Recipe("base-male-broad"); plain.Body.Finish = 0; after.Body.Finish = 1;
        // How much the pull of the arm jumps between neighbours behind the shoulder.
        static float Step(Rig rig)
        {
            var skin = Skin(rig); int arm = rig.Base.FindIndex(b => b.Name == "leftUpperArm"); V top = rig.Rest["leftUpperArm"]; float worst = 0;
            float Pull(int i) => Enumerable.Range(4 * i, 4).Where(k => skin.Bones[k] == arm).Sum(k => skin.Weights[k]);
            bool Behind(int i) => V.Distance(skin.Vertices[i], top) < .07f && skin.Vertices[i].Z < top.Z - .03f;
            for (int t = 0; t < skin.Indices.Length; t += 3) for (int e = 0; e < 3; e++)
            {
                int a = skin.Indices[t + e], b = skin.Indices[t + (e + 1) % 3];
                if (Behind(a) && Behind(b)) worst = MathF.Max(worst, MathF.Abs(Pull(a) - Pull(b)));
            }
            Assert.All(Enumerable.Range(0, skin.Vertices.Length), i => Assert.InRange(skin.Weights[4 * i] + skin.Weights[4 * i + 1] + skin.Weights[4 * i + 2] + skin.Weights[4 * i + 3], .999f, 1.001f));
            return worst;
        }
        float before = Step(CharacterBuilder.Build(plain)), now = Step(CharacterBuilder.Build(after));
        Assert.True(now < before * .8f, $"{before} -> {now}");
    }

    [Fact]
    public void SoftHairLinesAndAWiderCurtainAreOffUntilAskedFor()
    {
        var plain = Recipe("celeste"); var after = Recipe("celeste"); plain.Hair.Finish = after.Hair.Finish = 1; after.Hair.SoftLines = true; after.Hair.Back.Open = .3f;
        static Surface Hair(CharacterRecipe r) => CharacterBuilder.Build(r).Parts.Single(p => p.Name == "hair");
        var a = Hair(plain); var b = Hair(after);
        Assert.False(a.Style!.SoftLines); Assert.True(b.Style!.SoftLines);
        Assert.True(b.Vertices.Max(p => p.X) > a.Vertices.Max(p => p.X) + .01f);
        Assert.DoesNotContain("softLines", System.Text.Json.JsonSerializer.Serialize(new HairSpec()), StringComparison.OrdinalIgnoreCase);
    }
}
