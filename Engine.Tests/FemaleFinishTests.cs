namespace Studio.Tests;

[Trait("Category", "Slow")]
public class FemaleFinishTests
{
    static Rig Nyx(Action<CharacterRecipe>? change = null)
    {
        var recipe = CharacterRecipe.Load(CharacterRecipe.FindPath("nyx"));
        change?.Invoke(recipe);
        return CharacterBuilder.Build(recipe);
    }
    static Surface Part(Rig rig, string name) => rig.Parts.Single(p => p.Name == name);

    [Fact]
    public void CurvesSlimTheAnkleAndKeepTheLegsApart()
    {
        Rig plain = Nyx(), shaped = Nyx(r => r.Body.Curves = 1);
        static float Wide(Rig rig, float t)
        {
            V knee = rig.Rest["leftLowerLeg"], ankle = rig.Rest["leftFoot"], at = V.Lerp(knee, ankle, t);
            var ring = Part(rig, "skin_body").Vertices.Where(p => p.X > 0 && MathF.Abs(p.Y - at.Y) < .012f && V.Distance(p, at) < .12f).ToArray();
            return ring.Max(p => p.X) - ring.Min(p => p.X);
        }
        Assert.True(Wide(shaped, .84f) < Wide(plain, .84f));
        Assert.True(Wide(shaped, .35f) / Wide(shaped, .84f) > Wide(plain, .35f) / Wide(plain, .84f));
        Assert.All(Part(shaped, "skin_body").Vertices, p => Assert.True(float.IsFinite(p.X + p.Y + p.Z)));
        Assert.Equal(plain.Rest["leftFoot"], shaped.Rest["leftFoot"]);
    }

    [Fact]
    public void LidShadowKeepsTheIrisBorderSeeThrough()
    {
        Rig plain = Nyx(), shaded = Nyx(r => r.Face.Eyes.LidShadow = 1);
        int[] before = Part(plain, "face_eye_iris").Pixels!, after = Part(shaded, "face_eye_iris").Pixels!;
        Assert.NotEqual(before, after);
        Assert.Equal(before.Select(c => c >>> 24), after.Select(c => c >>> 24));
    }

    [Fact]
    public void LipLineOnlyPaintsAFewPixelsOfTheFace()
    {
        Rig plain = Nyx(), drawn = Nyx(r => r.Face = r.Face with { LipLine = 1 });
        int[] before = Part(plain, "face_skin").Pixels!, after = Part(drawn, "face_skin").Pixels!;
        int changed = before.Zip(after).Count(p => p.First != p.Second);
        Assert.InRange(changed, 50, before.Length / 50);
        Assert.Equal(Part(plain, "face_skin").Vertices, Part(drawn, "face_skin").Vertices);
    }
}
