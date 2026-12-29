namespace Studio.Tests;

[Trait("Category", "Slow")]
public class HairFinishTests
{
    static CharacterRecipe Recipe(int finish)
    {
        var recipe = CharacterRecipe.Load(CharacterRecipe.FindPath("celeste"));
        recipe.Hair.Finish = finish;
        return recipe;
    }
    static Surface Hair(Rig rig) => rig.Parts.Single(p => p.Name == "hair");

    [Fact]
    public void WithoutTheSettingHairIsTheFirstBuild()
    {
        // The first build has the chains its recipe asks for, and none of the finished hair's.
        var rig = CharacterBuilder.Build(Recipe(0));
        Assert.False(HairFinish.Worn(rig));
        Assert.True(HairFinish.Worn(CharacterBuilder.BuildByName("celeste")));
        Assert.NotEqual(Hair(CharacterBuilder.BuildByName("celeste")).Indices.Length, Hair(rig).Indices.Length);
        Assert.Empty(HairFinish.Colliders(rig, BodyMetrics.Measure(rig)));
        // Long hair, ponytails and twin tails can be finished. The other styles keep the first build whatever the setting says.
        Assert.All(new[] { "long", "ponytail", "twintails" }, style => { Assert.True(HairFinish.Wanted(new HairSpec { Style = style, Finish = 1 })); Assert.False(HairFinish.Wanted(new HairSpec { Style = style })); });
        Assert.False(HairFinish.Wanted(new HairSpec { Style = "wolfbob", Finish = 1 }));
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

    [Fact]
    public void FinishedHairKeepsTheSameHairstyle()
    {
        var first = Hair(CharacterBuilder.Build(Recipe(0)));
        var rig = CharacterBuilder.Build(Recipe(1));
        var finished = Hair(rig);
        var m = BodyMetrics.Measure(rig);
        // The outline from the front and back, side locks included.
        // Measured where the edges cross the height, since the two builds have their rows at different places.
        float Wide(Surface s, float y)
        {
            float wide = 0;
            for (int i = 0; i < s.Indices.Length; i++)
            {
                V a = s.Vertices[s.Indices[i]], b = s.Vertices[s.Indices[i % 3 == 2 ? i - 2 : i + 1]];
                if (a.Y > y != b.Y > y) wide = MathF.Max(wide, MathF.Abs(V.Lerp(a, b, (y - a.Y) / (b.Y - a.Y)).X));
            }
            return wide;
        }
        foreach (float y in new[] { m.NeckY, m.UpperChestY, m.WaistY, m.HipsY })
            Assert.True(Wide(finished, y) / Wide(first, y) is > .90f and < 1.12f, $"{y:0.000}: {Wide(first, y):0.000} became {Wide(finished, y):0.000}");
        Assert.InRange(finished.Vertices.Min(v => v.Y) - first.Vertices.Min(v => v.Y), -.05f, .05f);
        // The fringe ends at the brows and leaves the eyes free.
        float Fringe(Surface s) => s.Vertices.Where(v => MathF.Abs(v.X) < .035f && v.Z > m.SkullCenter.Z + m.SkullRz * .6f).Min(v => v.Y);
        Assert.InRange(Fringe(finished) - Fringe(first), -.008f, .008f);
        Assert.True(Fringe(finished) > m.EyeY);
    }
}
