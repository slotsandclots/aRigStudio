using System.Numerics;

namespace Studio.Tests;

public class MothPartsTests
{
    [Fact]
    public void NyxWearsWingsThatStartAtHerBackAndSwing()
    {
        var rig = CharacterBuilder.BuildByName("nyx");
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
    public void LyraCarriesHerLyreClearOfHerBack()
    {
        var rig = CharacterBuilder.BuildByName("lyra");
        var lyre = rig.Parts.Single(p => p.Name == "acc_lyre");
        var back = rig.Parts.Single(p => p.Name == "outfit_corset");
        float behind = back.Vertices.Where(v => MathF.Abs(v.X) < .05f).Min(v => v.Z);
        Assert.InRange(behind - lyre.Vertices.Max(v => v.Z), -.03f, .03f);
        Assert.Contains(rig.Parts, p => p.Name == "outfit_top");
    }

    [Theory]
    [InlineData("celeste", "acc_moon_pin")]
    [InlineData("lyra", "acc_sun_pin")]
    public void HairPinsRestOnTheHair(string name, string part)
    {
        var rig = CharacterBuilder.BuildByName(name);
        var pin = rig.Parts.Single(p => p.Name == part);
        var hair = rig.Parts.Single(p => p.Name == "hair");
        Assert.True(pin.Vertices.Min(p => hair.Vertices.Min(h => V.Distance(p, h))) < .012f);
        Assert.DoesNotContain(rig.Parts, p => p.Name.Contains("halo") || p.Name == "acc_blindfold");
    }

    [Theory]
    [InlineData("nyx")]
    [InlineData("lyra")]
    [InlineData("vesper")]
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
            // The surface itself, not its corners: a long thigh has rows of corners farther apart than any window.
            float Top(Surface s)
            {
                float top = float.MinValue;
                for (int i = 0; i < s.Indices.Length; i += 3)
                {
                    V a = s.World[s.Indices[i]], b = s.World[s.Indices[i + 1]], c = s.World[s.Indices[i + 2]];
                    float x = hip.X, z = hip.Z + ahead, area = (b.X - a.X) * (c.Z - a.Z) - (c.X - a.X) * (b.Z - a.Z);
                    if (MathF.Abs(area) < 1e-9f) continue;
                    float v = ((x - a.X) * (c.Z - a.Z) - (c.X - a.X) * (z - a.Z)) / area, w = ((b.X - a.X) * (z - a.Z) - (x - a.X) * (b.Z - a.Z)) / area;
                    if (v < 0 || w < 0 || v + w > 1) continue;
                    float y = a.Y + v * (b.Y - a.Y) + w * (c.Y - a.Y);
                    if (y < hip.Y + .20f) top = MathF.Max(top, y);
                }
                Assert.True(top > float.MinValue, $"{name} {s.Name} is missing {ahead * 100:0} cm along");
                return top;
            }
            Assert.True(Top(skirt) > Top(skin), $"{name} thigh shows through {ahead * 100:0} cm along");
            Assert.True(Top(skirt) < Top(skin) + .07f, $"{name} skirt stands up {ahead * 100:0} cm along");
        }
    }
}
