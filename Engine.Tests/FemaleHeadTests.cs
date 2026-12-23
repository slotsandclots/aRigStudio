namespace Studio.Tests;

public class FemaleHeadTests
{
    static CharacterRecipe Recipe(bool on)
    {
        var recipe = CharacterRecipe.Load(CharacterRecipe.FindPath("celeste-next"));
        recipe.Face.FemaleHead = on;
        return recipe;
    }
    static Surface Part(Rig rig, string name) => rig.Parts.Single(p => p.Name == name);

    [Fact]
    public void WithoutTheSettingTheFaceIsUntouched()
    {
        Assert.False(new FaceSpec().FemaleHead);
        // Celeste is the same design without the setting.
        var expected = Part(CharacterBuilder.BuildByName("celeste"), "face_skin");
        var rig = CharacterBuilder.Build(Recipe(false));
        Assert.Equal(expected.Vertices, Part(rig, "face_skin").Vertices);
        Assert.Equal(expected.Pixels, Part(rig, "face_skin").Pixels);
        Assert.NotEqual(true, Part(rig, "face_skin").Style?.QuietFolds);
        Assert.Null(FemaleHead.OutlineMask(rig, [], []));
    }

    [Fact]
    public void NewFaceIsSoundInEveryShape()
    {
        var rig = CharacterBuilder.Build(Recipe(true));
        foreach (var part in rig.Parts.Where(p => p.Name.StartsWith("face_")))
        {
            Assert.Equal(rig.Expressions.Length, part.Morphs.Length);
            foreach (int i in part.Indices.Distinct())
            {
                Assert.True(float.IsFinite(part.Vertices[i].LengthSquared()), part.Name);
                Assert.InRange(part.Weights.Skip(i * 4).Take(4).Sum(), .999f, 1.001f);
                // The base has shapes that put the teeth away, far behind the face.
                for (int m = 0; m < part.Morphs.Length; m++)
                    if (!rig.Expressions[m].Contains("Hide"))
                        Assert.True(part.Morphs[m][i].Length() < .06f, $"{part.Name} jumps in {rig.Expressions[m]}");
            }
        }
    }

    [Fact]
    public void BlinkClosesTheEyesAndVowelsOpenTheMouth()
    {
        var rig = CharacterBuilder.Build(Recipe(true));
        var skin = Part(rig, "face_skin");
        // The height of an opening is measured on the skin's own edge, which it shares with the part behind it.
        float Height(string inside, string? shape, Func<V, bool> where)
        {
            var shared = Part(rig, inside).Indices.Select(i => Part(rig, inside).Vertices[i]).ToHashSet();
            int m = shape == null ? -1 : Array.IndexOf(rig.Expressions, shape);
            Assert.True(shape == null || m >= 0, shape);
            var y = skin.Indices.Distinct().Where(i => shared.Contains(skin.Vertices[i]) && where(skin.Vertices[i])).Select(i => skin.Vertices[i].Y + (m < 0 ? 0 : skin.Morphs[m][i].Y)).ToArray();
            Assert.NotEmpty(y);
            return y.Max() - y.Min();
        }
        bool Middle(V v) => MathF.Abs(MathF.Abs(v.X) - .034f) < .004f;
        bool Lips(V v) => MathF.Abs(v.X) < .003f;
        Assert.True(Height("face_eye_white", "EYE_Close", Middle) < .3f * Height("face_eye_white", null, Middle));
        Assert.True(Height("face_mouth", "MTH_A", Lips) > Height("face_mouth", null, Lips) + .008f);
    }

    [Fact]
    public void OlderEditorsAreToldTheyCannotOpenIt()
    {
        var scene = new Scene { Model = "Empty", Recipe = "study", Design = new CharacterRecipe() };
        Assert.True(Scene.Read(scene.Pack()).Format < Scene.FinishFormat);
        scene.Design.Face.FemaleHead = true;
        Assert.Equal(Scene.FinishFormat, Scene.Read(scene.Pack()).Format);
        Assert.True(Scene.Read(scene.Pack()).Design!.Face.FemaleHead);
    }
}
