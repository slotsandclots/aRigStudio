namespace Studio.Tests;

public class BodyFinishTests
{
    static CharacterRecipe Recipe(string name, bool on)
    {
        var recipe = CharacterRecipe.Load(CharacterRecipe.FindPath(name));
        if (!on) return recipe;
        recipe.Body.Finish = 1; recipe.Body.SkinGlow = .7f; recipe.Hair.Finish = 1; recipe.Hair.Sides.Frame = 1; recipe.Hair.Bangs.Strands = 3; recipe.Hair.Bangs.Center = .5f;
        recipe.Face.FemaleHead = true; recipe.Face.TidyFolds = false; recipe.Face.Design = new FaceDesign { CleanShade = 1, Jaw = -.4f, Wing = 1.3f, EyeShadow = .5f };
        return recipe;
    }
    static Surface Part(Rig rig, string name) => rig.Parts.Single(p => p.Name == name);

    [Fact]
    public void LeftOutNothingChangesAndNothingIsSaved()
    {
        string plain = System.Text.Json.JsonSerializer.Serialize(new CharacterRecipe(), Scene.Options);
        foreach (string word in new[] { "SkinGlow", "\"Design\"", "FringeTip", "ShadeColor", "Strands", "Frame\"" }) Assert.DoesNotContain(word, plain, StringComparison.OrdinalIgnoreCase);
    }

    [Theory, InlineData("celeste"), InlineData("nyx"), InlineData("vesper"), InlineData("lyra")]
    public void AFinishedCharacterIsSound(string name)
    {
        var rig = CharacterBuilder.Build(Recipe(name, true));
        foreach (var part in rig.Parts)
            foreach (int i in part.Indices.Distinct())
            {
                Assert.True(float.IsFinite(part.Vertices[i].LengthSquared()) && part.Vertices[i].Length() < 4, part.Name);
                Assert.InRange(part.Normals[i].Length(), .98f, 1.02f);
                if (part.Weights.Length > 0) Assert.InRange(part.Weights.Skip(i * 4).Take(4).Sum(), .998f, 1.002f);
            }
        // The hands are modelled, and gloves hide the nails.
        bool gloved = name is "celeste" or "nyx";
        Assert.Equal(!gloved, rig.Parts.Any(p => p.Name == "skin_nails"));
    }

    [Fact]
    public void TheBackOfTheLegIsOneLongCurve()
    {
        // How sharply the back of the leg turns between the thigh and the ankle, seen from the side.
        static float Bend(Rig rig)
        {
            var skin = Part(rig, "skin_body"); V knee = rig.Rest["leftLowerLeg"], ankle = rig.Rest["leftFoot"]; float shin = knee.Y - ankle.Y;
            var back = Enumerable.Range(0, 12).Select(k => knee.Y + shin * (.25f - .085f * k)).Select(y =>
            {
                float least = 9;
                for (int t = 0; t < skin.Indices.Length; t += 3) for (int e = 0; e < 3; e++)
                {
                    V a = skin.Vertices[skin.Indices[t + e]], b = skin.Vertices[skin.Indices[t + (e + 1) % 3]];
                    if (a.X < 0 || b.X < 0 || a.X > .25f || (a.Y - y) * (b.Y - y) > 0 || a.Y == b.Y) continue;
                    least = MathF.Min(least, float.Lerp(a.Z, b.Z, (y - a.Y) / (b.Y - a.Y)));
                }
                return least;
            }).ToArray();
            return Enumerable.Range(1, 10).Max(k => MathF.Abs(back[k - 1] - 2 * back[k] + back[k + 1]));
        }
        var plain = Recipe("vesper", false); var after = Recipe("vesper", false); plain.Body.Curves = after.Body.Curves = 1; after.Body.Finish = 1;
        float before = Bend(CharacterBuilder.Build(plain)), now = Bend(CharacterBuilder.Build(after));
        Assert.True(now < before * .8f, $"{now} against {before}");
    }

    [Fact]
    public void TheSkirtClearsWhatIsUnderIt()
    {
        var recipe = Recipe("vesper", true); recipe.Body.Waist = .9f; recipe.Body.Curves = .6f; var rig = CharacterBuilder.Build(recipe);
        var skirt = Part(rig, "outfit_skirt"); float top = skirt.Vertices.Max(p => p.Y), middle = (skirt.Vertices.Where(p => p.Y > top - .002f).Max(p => p.Z) + skirt.Vertices.Where(p => p.Y > top - .002f).Min(p => p.Z)) / 2;
        float wide = skirt.Vertices.Where(p => p.Y > top - .002f).Max(p => p.X), deep = skirt.Vertices.Where(p => p.Y > top - .002f).Max(p => p.Z) - middle;
        foreach (var under in rig.Parts.Where(p => p.Name is "skin_body" or "outfit_under_shorts" or "outfit_corset"))
            foreach (int i in under.Indices.Distinct())
            {
                V p = under.Vertices[i]; if (MathF.Abs(p.Y - top) > .004f || MathF.Abs(p.X) > .3f) continue;
                float x = p.X / wide, z = (p.Z - middle) / deep; Assert.True(x * x + z * z < 1.02f, under.Name + " comes through the skirt");
            }
    }

    [Fact]
    public void OlderEditorsAreToldAboutIt()
    {
        var scene = new Scene { Model = "Empty", Recipe = "study", Design = new CharacterRecipe() };
        Assert.True(Scene.Read(scene.Pack()).Format < Scene.FinishFormat);
        scene.Design.Body.Finish = 1; Assert.Equal(Scene.FinishFormat, Scene.Read(scene.Pack()).Format);
        Assert.Equal(1, Scene.Read(scene.Pack()).Design!.Body.Finish);
        scene.Design.Body.Finish = 0; scene.Design.Face.Design = new FaceDesign { Jaw = .5f };
        Assert.Equal(Scene.FinishFormat, Scene.Read(scene.Pack()).Format); Assert.Equal(.5f, Scene.Read(scene.Pack()).Design!.Face.Design!.Jaw);
    }
}
