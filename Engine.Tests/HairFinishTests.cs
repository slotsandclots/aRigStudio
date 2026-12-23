namespace Studio.Tests;

public class HairFinishTests
{
    static CharacterRecipe Recipe(int finish)
    {
        var recipe = CharacterRecipe.Load(CharacterRecipe.FindPath("celeste-next"));
        recipe.Hair.Finish = finish;
        return recipe;
    }
    static Surface Hair(Rig rig) => rig.Parts.Single(p => p.Name == "hair");

    [Fact]
    public void WithoutTheSettingHairIsTheFirstBuild()
    {
        // Celeste is the same design without the setting.
        var expected = CharacterBuilder.BuildByName("celeste");
        var rig = CharacterBuilder.Build(Recipe(0));
        Assert.Equal(Hair(expected).Indices, Hair(rig).Indices);
        Assert.Equal(Hair(expected).Uv, Hair(rig).Uv);
        Assert.Equal(Hair(expected).Pixels, Hair(rig).Pixels);
        Assert.Equal(expected.Springs.Select(s => s.Name), rig.Springs.Select(s => s.Name));
        Assert.Empty(HairFinish.Colliders(rig, BodyMetrics.Measure(rig)));
        Assert.False(HairFinish.Wanted(new HairSpec { Style = "ponytail", Finish = 1 }));
        Assert.False(HairFinish.Wanted(new HairSpec()));
    }

    [Fact]
    public void FinishedHairIsSoundAndWithinBudget()
    {
        var rig = CharacterBuilder.Build(Recipe(1));
        var hair = Hair(rig);
        Assert.InRange(hair.Indices.Length / 3, 10_000, 45_000);
        Assert.All(hair.Indices, i => Assert.InRange(i, 0, hair.Vertices.Length - 1));
        Assert.All(hair.Vertices, v => Assert.True(float.IsFinite(v.X + v.Y + v.Z)));
        Assert.All(hair.Normals, n => Assert.InRange(n.Length(), .999f, 1.001f));
        Assert.All(hair.Uv, u => Assert.True(u.X is >= 0 and <= 1 && u.Y is >= 0 and <= 1));
        for (int i = 0; i < hair.Vertices.Length; i++)
        {
            Assert.InRange(hair.Weights.Skip(i * 4).Take(4).Sum(), .999f, 1.001f);
            for (int k = i * 4; k < i * 4 + 4; k++)
            {
                Assert.True(hair.Weights[k] >= 0);
                Assert.InRange(hair.Bones[k], 0, rig.Base.Count - 1);
            }
        }
    }

    [Fact]
    public void ChainsHangFromTheHeadWithoutSharpBends()
    {
        var rig = CharacterBuilder.Build(Recipe(1));
        var chains = rig.Springs.Where(s => s.Name.StartsWith("hair")).ToArray();
        Assert.InRange(chains.Length, 6, 14);
        var parents = rig.Base.ToDictionary(b => b.Name, b => b.Parent);
        foreach (var chain in chains)
        {
            Assert.InRange(chain.Bones.Length, 5, 14);
            Assert.Equal("head", parents[chain.Bones[0]]);
            for (int i = 1; i < chain.Bones.Length; i++) Assert.Equal(chain.Bones[i - 1], parents[chain.Bones[i]]);
            for (int i = 2; i < chain.Bones.Length; i++)
            {
                V a = V.Normalize(rig.Rest[chain.Bones[i - 1]] - rig.Rest[chain.Bones[i - 2]]), b = V.Normalize(rig.Rest[chain.Bones[i]] - rig.Rest[chain.Bones[i - 1]]);
                Assert.True(V.Dot(a, b) > MathF.Cos(25 * MathF.PI / 180), $"{chain.Name} bends sharply at joint {i - 1}");
            }
        }
    }
}
