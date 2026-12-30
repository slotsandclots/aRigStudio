using System.Text.Json;

namespace Studio.Tests;

public class IrisDetailTests
{
    [Fact]
    public void DetailIsOptionalBoundedAndSurvivesProjectSave()
    {
        var scene = new Scene { Model = "Empty", Recipe = "study", Design = new() };
        string original = scene.Pack();
        Assert.DoesNotContain("detail", original, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(Scene.RecipeFormat, scene.Format);
        var eyes = JsonSerializer.Deserialize<EyeSpec>("""{"detail":0.7}""")!;
        scene.Design.Face.Eyes = eyes;
        var saved = Scene.Read(scene.Pack());
        Assert.Equal(Scene.PortraitFormat, saved.Format);
        Assert.Equal(.7f, saved.Design!.Face.Eyes.Detail);
        eyes.Detail = 2;
        Assert.Equal(1f, eyes.Detail);
        eyes.Detail = -1;
        Assert.Equal(original, scene.Pack());
        scene.Design.Hair.Style = "layered-bob";
        Assert.Equal(Scene.PortraitFormat, Scene.Read(scene.Pack()).Format);
        Assert.Throws<InvalidDataException>(() => Scene.Read("""{"Format":15,"Model":"Empty"}"""));
    }

    [Fact]
    public void PortraitAndMotionFitSurviveTogetherAndDowngradeIndependently()
    {
        var scene = new Scene { Model = "Empty", Recipe = "study", Design = new() };
        scene.Design.Body.TwistSupport = .7f;
        var motion = Scene.Read(scene.Pack());
        Assert.Equal(14, motion.Format);
        motion.Design!.Face.Eyes.Detail = .8f;
        var both = Scene.Read(motion.Pack());
        Assert.Equal(15, both.Format);
        Assert.Equal(.7f, both.Design!.Body.TwistSupport);
        Assert.Equal(.8f, both.Design.Face.Eyes.Detail);
        both.Design.Face.Eyes.Detail = 0;
        Assert.Equal(Scene.MotionFitFormat, Scene.Read(both.Pack()).Format);
        both.Design.Body.TwistSupport = 0;
        Assert.Equal(Scene.RecipeFormat, Scene.Read(both.Pack()).Format);
    }

    const int Width = 1024, Height = 512;

    static int[] Paint(float detail, float depth = 0, int? glow = null)
    {
        int[] pixels = new int[Width * Height];
        Array.Fill(pixels, -1);
        FaceFinish.PaintIris(pixels, Width, Height, 0x3aa0c8, glow, depth, detail);
        return pixels;
    }

    [Fact]
    public void ZeroKeepsTheOriginalPupilFibresPoolShadowAndRim()
    {
        var pixels = Paint(0);
        int At(int x, int y) => pixels[y * Width + x] & 0xffffff;
        Assert.Equal(0x0f1925, At(255, 256));
        Assert.Equal(0x3da1c9, At(334, 265));
        Assert.Equal(0x8cc7de, At(255, 347));
        Assert.Equal(0x265a75, At(209, 188));
        Assert.Equal(0x1f425b, At(365, 265));
    }

    [Fact]
    public void BothEyesGainContrastWithoutBrighteningTheWholeIrisOrMovingThePupil()
    {
        var plain = Paint(0, 1, 0xffffff);
        var full = Paint(1, 1, 0xffffff);
        var half = Paint(.5f, 1, 0xffffff);
        foreach (int start in new[] { 0, Width / 2 })
        {
            float centre = start == 0 ? .2495f : .7505f;
            int lighter = 0, darker = 0, sum = 0;
            for (int y = 0; y < Height; y++)
            for (int x = start; x < start + Width / 2; x++)
            {
                int i = y * Width + x;
                if (plain[i] == full[i]) continue;
                float dx = ((x + .5f) / Width - centre) / .1165f;
                float dy = ((y + .5f) / Height - .5f) / .26f;
                float px = dx / .30f, py = (dy + .04f) / .36f;
                Assert.True(px * px + py * py > 1.10f * 1.10f);
                Assert.True(dx * dx + dy * dy < .95f * .95f);
                // Fractional coverage at the inner and outer edges can round by one level.
                int delta = 0;
                for (int shift = 0; shift <= 16; shift += 8)
                {
                    int a = plain[i] >> shift & 255, b = full[i] >> shift & 255;
                    Assert.InRange(Math.Abs((half[i] >> shift & 255) - (a + b) * .5f), 0, 1);
                    delta += b - a;
                }
                sum += delta;
                if (delta > 5) lighter++;
                if (delta < -5) darker++;
            }
            Assert.True(lighter > 100 && darker > 100);
            Assert.True(sum < 0);
        }
    }

    [Fact]
    [Trait("Category", "Slow")]
    public void StandardVrmKeepsAlphaAndCatchlightsAtCustomSize()
    {
        var face = new FaceSpec { Eyes = new() { IrisSize = 1.26f, Depth = .4f, Glow = "#9ee3ff", LidShadow = .35f } };
        var original = VrmLoader.LoadBase(face: face);
        face.Eyes.Detail = .8f;
        var detailed = VrmLoader.LoadBase(face: face);
        foreach (string name in new[] { "face_eye_iris", "face_eye_highlight" })
        {
            var before = original.Parts.Single(p => p.Name == name);
            var after = detailed.Parts.Single(p => p.Name == name);
            Assert.Equal(before.Vertices, after.Vertices);
            Assert.Equal(before.Uv, after.Uv);
            if (name == "face_eye_highlight") Assert.Equal(before.Pixels, after.Pixels);
            else
            {
                Assert.NotEqual(before.Pixels, after.Pixels);
                Assert.Equal(before.Pixels!.Select(c => c >>> 24), after.Pixels!.Select(c => c >>> 24));
            }
        }
    }
}
