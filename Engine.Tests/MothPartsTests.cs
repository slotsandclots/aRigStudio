using System.Numerics;

namespace Studio.Tests;

[Trait("Category", "Slow")]
public class MothPartsTests
{
    [Fact]
    public void WingsStartAtTheBackAndSwing()
    {
        var rig = CharacterBuilder.BuildByName("test-moth");
        var skin = rig.Parts.Single(p => p.Name == "skin_body");
        foreach (string root in new[] { "wing_fore_L_0", "wing_fore_R_0", "wing_hind_L_0", "wing_hind_R_0" })
            Assert.True(skin.Vertices.Min(v => V.Distance(v, rig.Rest[root])) < .03f, root);
        Assert.Equal(4, rig.Springs.Count(s => s.Name.StartsWith("wing_")));
        Assert.Equal(2, rig.Springs.Count(s => s.Name.StartsWith("antenna_")));
        var wings = rig.Parts.Single(p => p.Name == "acc_moth_wings");
        Assert.Equal(wings.Vertices.Max(v => v.X), -wings.Vertices.Min(v => v.X), .002f);
        Assert.Contains(rig.Parts, p => p.Name == "acc_fluff_collar");
    }

    [Fact]
    public void LyreSitsClearOfTheBack()
    {
        var rig = CharacterBuilder.BuildByName("test-lyre");
        var lyre = rig.Parts.Single(p => p.Name == "acc_lyre");
        var back = rig.Parts.Single(p => p.Name == "outfit_corset");
        float behind = back.Vertices.Where(v => MathF.Abs(v.X) < .05f).Min(v => v.Z);
        Assert.InRange(behind - lyre.Vertices.Max(v => v.Z), -.03f, .03f);
        Assert.Contains(rig.Parts, p => p.Name == "outfit_top");
    }

    [Theory]
    [InlineData("test-moonpin", "acc_moon_pin")]
    [InlineData("test-lyre", "acc_sun_pin")]
    public void HairPinsRestOnTheHair(string name, string part)
    {
        var rig = CharacterBuilder.BuildByName(name);
        var pin = rig.Parts.Single(p => p.Name == part);
        var hair = rig.Parts.Single(p => p.Name == "hair");
        Assert.True(pin.Vertices.Min(p => hair.Vertices.Min(h => V.Distance(p, h))) < .012f);
        Assert.DoesNotContain(rig.Parts, p => p.Name.Contains("halo") || p.Name == "acc_blindfold");
    }

    [Theory]
    [InlineData("test-moth")]
    [InlineData("test-lyre")]
    [InlineData("test-fitted-belt")]
    public void SkirtCoversTheLapWhenSitting(string name)
    {
        var rig = CharacterBuilder.BuildByName(name);
        var scene = new Scene { Model = "Empty", Recipe = name };
        scene.Values["r/leftUpperLeg/x"] = scene.Values["r/rightUpperLeg/x"] = -80;
        scene.Values["r/leftLowerLeg/x"] = scene.Values["r/rightLowerLeg/x"] = 80;
        rig.Update(scene);
        var skin = rig.Parts.Single(p => p.Name == "skin_body");
        var skirt = rig.Parts.Single(p => p.Name == "outfit_skirt");
        V hip = rig.Rest["leftUpperLeg"];
        foreach (float ahead in new[] { .16f, .20f, .25f, .30f })
        {
            float Top(Surface s) => s.Indices.Distinct().Select(i => s.World[i]).Where(p => MathF.Abs(p.X - hip.X) < .035f && MathF.Abs(p.Z - hip.Z - ahead) < .02f && p.Y < hip.Y + .20f).Max(p => p.Y);
            Assert.True(Top(skirt) > Top(skin), $"{name} thigh shows through {ahead * 100:0} cm along");
            Assert.True(Top(skirt) < Top(skin) + .10f, $"{name} skirt stands up {ahead * 100:0} cm along");
        }
    }

    [Fact]
    public void FittedBeltAndInnerCapOnlyApplyWhenAskedFor()
    {
        Rig Build(bool on)
        {
            var recipe = CharacterRecipe.Load(CharacterRecipe.FindPath("test-fitted-belt"));
            recipe.Hair.InnerCap = recipe.Outfit.Bottom!.FittedBelt = on;
            return CharacterBuilder.Build(recipe);
        }
        Rig on = Build(true), off = Build(false);
        V[] Points(Rig rig, string part) => rig.Parts.Single(p => p.Name == part).Vertices;
        Assert.True(Points(on, "hair").Length > Points(off, "hair").Length);
        Assert.True(Points(on, "outfit_hip_belt").Max(v => MathF.Abs(v.X)) > Points(off, "outfit_hip_belt").Max(v => MathF.Abs(v.X)) + .002f);
    }
}
