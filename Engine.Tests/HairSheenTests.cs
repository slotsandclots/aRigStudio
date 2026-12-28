using System.Text.Json;

namespace Studio.Tests;

[Trait("Category", "Slow")]
public class HairSheenTests
{
    static readonly AnimeShader.PreparedMaterial Hair = AnimeShader.PrepareProp("hair");

    // Subtract the same pixel under the same light so ordinary gloss, the existing
    // crown ring and diffuse changes cannot make the movement test pass.
    static int AddedRgb(RenderLook look, AnimeShader.PreparedMaterial material, AnimeShader.LightRig light,
        V normal, Vector2 uv = default, float strength = 1f)
    {
        var settings = new RenderSettings { Look = look };
        int Sample() => AnimeShader.ShadePixel(look, new V(0.12f), normal, V.UnitZ,
            uv, material, light, settings, out _);
        int baseline = Sample();
        settings.HairSheen = strength;
        return Sample() - baseline;
    }

    [Fact]
    public void HairSheenIsOptInAndBounded()
    {
        var settings = new RenderSettings();
        Assert.Equal(0f, settings.HairSheen);
        Assert.DoesNotContain(nameof(RenderSettings.HairSheen), JsonSerializer.Serialize(settings));
        settings.HairSheen = 2f;
        Assert.Equal(1f, settings.HairSheen);
        settings.HairSheen = -1f;
        Assert.Equal(0f, settings.HairSheen);
        settings.HairSheen = float.NaN;
        Assert.Equal(0f, settings.HairSheen);
    }

    [Theory]
    [InlineData(RenderLook.Anime)]
    [InlineData(RenderLook.Soft)]
    public void RotatingKeyMovesTheBandBetweenLocksWithoutLiftingTheRest(RenderLook look)
    {
        var left = AnimeShader.GetLight(LightPreset.Studio, -35f);
        var right = AnimeShader.GetLight(LightPreset.Studio, 95f);
        V a = V.Normalize(left.KeyDir + V.UnitZ);
        V b = V.Normalize(right.KeyDir + V.UnitZ);
        Assert.True(AddedRgb(look, Hair, left, a) > 0);
        Assert.Equal(0, AddedRgb(look, Hair, left, b));
        Assert.Equal(0, AddedRgb(look, Hair, right, a));
        Assert.True(AddedRgb(look, Hair, right, b) > 0);
        Assert.Equal(0, AddedRgb(look, Hair, left, V.UnitZ));
        Assert.Equal(0, AddedRgb(look, Hair, right, V.UnitZ));
    }

    [Theory]
    [InlineData(RenderLook.Anime)]
    [InlineData(RenderLook.Soft)]
    public void UvShapesTheBandButMissingOrInvalidUvStillWorks(RenderLook look)
    {
        var light = AnimeShader.GetLight(LightPreset.Studio);
        V n = V.Normalize(light.KeyDir + V.UnitZ);
        int peak = AddedRgb(look, Hair, light, n);
        Assert.True(peak > 0);
        Assert.InRange(AddedRgb(look, Hair, light, n, strength: 0.5f), 1, peak - 1);
        Assert.Equal(peak, AddedRgb(look, Hair, light, n, new Vector2(float.NaN, 0.5f)));
        Assert.InRange(AddedRgb(look, Hair, light, n, new Vector2(0.25f, 0f)), 1, peak - 1);
    }

    [Theory]
    [InlineData(RenderLook.Anime)]
    [InlineData(RenderLook.Soft)]
    public void ExcludesSkinOtherMaterialsAndClassic(RenderLook look)
    {
        var light = AnimeShader.GetLight(LightPreset.Studio);
        V n = V.Normalize(light.KeyDir + V.UnitZ);
        foreach (string name in new[] { "face_skin", "body", "brow", "velvet", "metal" })
            Assert.Equal(0, AddedRgb(look, AnimeShader.PrepareProp(name), light, n));
        var mislabeledSkin = new AnimeShader.PreparedMaterial(new MaterialStyle { RenderLayer = 1 }, "skin");
        Assert.Equal(0, AddedRgb(look, mislabeledSkin, light, n));
        Assert.Equal(0, AddedRgb(RenderLook.Classic, Hair, light, n));
    }
}
