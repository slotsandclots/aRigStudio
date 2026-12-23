namespace Studio.Tests;

public class MaleExpressionTests
{
    static CharacterRecipe Recipe(string build)
    {
        var recipe = CharacterRecipe.Load(CharacterRecipe.FindPath("base-male-" + build));
        recipe.Face = recipe.Face with { MaleHead = true }; return recipe;
    }
    static Surface Part(Rig rig, string name) => rig.Parts.Single(p => p.Name == name);
    static V[] Shaped(Rig rig, string part, params string[] shapes)
    {
        var s = Part(rig, part); var at = (V[])s.Vertices.Clone();
        foreach (string shape in shapes) { int m = Array.IndexOf(rig.Expressions, shape); Assert.True(m >= 0, shape); for (int i = 0; i < at.Length; i++) at[i] += s.Morphs[m][i]; }
        return at;
    }
    /// <summary>The height between the two lips, in the middle of the mouth.</summary>
    static float Gap(Rig rig, params string[] shapes)
    {
        V[] up = Shaped(rig, "face_mouth_line", shapes), down = Shaped(rig, "face_mouth_line_lower", shapes); float middle = up.Average(p => p.X);
        return up.Where(p => MathF.Abs(p.X - middle) < .004f).Min(p => p.Y) - down.Where(p => MathF.Abs(p.X - middle) < .004f).Max(p => p.Y);
    }
    static float Width(Rig rig, string shape) { var p = Shaped(rig, "face_mouth_line", shape); return p.Max(v => v.X) - p.Min(v => v.X); }

    [Theory, InlineData("slim"), InlineData("average"), InlineData("broad")]
    public void VowelsOpenTheMouthEachInItsOwnWay(string build)
    {
        var rig = CharacterBuilder.Build(Recipe(build));
        Assert.InRange(Gap(rig), -.002f, .0005f);
        float a = Gap(rig, "MTH_A"), i = Gap(rig, "MTH_I"), u = Gap(rig, "MTH_U"), e = Gap(rig, "MTH_E"), o = Gap(rig, "MTH_O");
        Assert.True(a > e && e > i && o > u && u > .001f && a > .009f, $"{a} {i} {u} {e} {o}");
        Assert.True(Width(rig, "MTH_I") > Width(rig, "MTH_A") && Width(rig, "MTH_A") > Width(rig, "MTH_O") && Width(rig, "MTH_O") > Width(rig, "MTH_U"));
        // The chin goes down with the jaw while the crown and the neck stay.
        var skin = Part(rig, "face_skin"); var open = Shaped(rig, "face_skin", "MTH_A"); int m = Array.IndexOf(rig.Expressions, "MTH_A");
        float front = skin.Vertices.Max(p => p.Z), low = skin.Vertices.Min(p => p.Y), high = skin.Vertices.Max(p => p.Y);
        Assert.True(skin.Morphs[m].Min(d => d.Y) < -.010f);
        Assert.All(Enumerable.Range(0, open.Length).Where(k => skin.Vertices[k].Y < low + .003f || skin.Vertices[k].Y > low + .55f * (high - low)), k => Assert.InRange(skin.Morphs[m][k].Length(), 0, .0002f));
    }

    [Theory, InlineData("slim"), InlineData("average"), InlineData("broad")]
    public void SmilesLiftTheCornersAndFrownsDropThem(string build)
    {
        var rig = CharacterBuilder.Build(Recipe(build));
        float Corner(string shape)
        {
            var p = Shaped(rig, "face_mouth_line", shape); float middle = p.Average(v => v.X), half = p.Max(v => v.X) - middle;
            return p.Where(v => MathF.Abs(v.X - middle) > .9f * half).Average(v => v.Y) - p.Where(v => MathF.Abs(v.X - middle) < .1f * half).Average(v => v.Y);
        }
        foreach (string s in new[] { "MTH_Up", "MTH_Fun", "MTH_Joy" }) Assert.True(Corner(s) > .003f, s + Corner(s));
        foreach (string s in new[] { "MTH_Down", "MTH_Sorrow", "MTH_Angry" }) Assert.True(Corner(s) < -.0015f, s + Corner(s));
        Assert.True(Gap(rig, "MTH_Joy") > .008f);
        Assert.InRange(Gap(rig, "MTH_Up"), -.002f, .001f); Assert.InRange(Gap(rig, "MTH_Fun"), -.002f, .001f);
    }

    [Theory, InlineData("slim"), InlineData("average"), InlineData("broad")]
    public void BlinksCloseOverTheEye(string build)
    {
        var rig = CharacterBuilder.Build(Recipe(build)); var iris = Part(rig, "face_eye_iris"); var skin = Part(rig, "face_skin");
        foreach (var (shape, left, right) in new[] { ("EYE_Close", true, true), ("EYE_Close_L", true, false), ("EYE_Close_R", false, true), ("EYE_Joy", true, true) })
        {
            var closed = Shaped(rig, "face_skin", shape);
            // Whatever is drawn on the eye must lie behind closed skin, and be seen where the eye stays open.
            foreach (bool side in new[] { true, false })
            {
                var points = iris.Vertices.Where(p => p.X > 0 == side).ToArray(); int hidden = 0, all = 0;
                foreach (var p in points.Where((_, i) => i % 5 == 0))
                {
                    all++; float best = float.NegativeInfinity;
                    for (int t = 0; t < skin.Indices.Length; t += 3)
                    {
                        V a = closed[skin.Indices[t]], b = closed[skin.Indices[t + 1]], c = closed[skin.Indices[t + 2]];
                        float d = (b.Y - c.Y) * (a.X - c.X) + (c.X - b.X) * (a.Y - c.Y); if (MathF.Abs(d) < 1e-12f) continue;
                        float u = ((b.Y - c.Y) * (p.X - c.X) + (c.X - b.X) * (p.Y - c.Y)) / d, v = ((c.Y - a.Y) * (p.X - c.X) + (a.X - c.X) * (p.Y - c.Y)) / d, w = 1 - u - v;
                        if (u >= -.01f && v >= -.01f && w >= -.01f) best = MathF.Max(best, u * a.Z + v * b.Z + w * c.Z);
                    }
                    if (best > p.Z) hidden++;
                }
                if (side ? left : right) Assert.True(hidden >= all * .97f, $"{shape}: {hidden} of {all}"); else Assert.True(hidden < all * .4f, $"{shape}: {hidden} of {all}");
            }
        }
    }

    [Fact]
    public void WholeFaceMoodsAreTheirPartsTogether()
    {
        var rig = CharacterBuilder.Build(Recipe("average"));
        foreach (string mood in new[] { "Angry", "Fun", "Joy", "Sorrow", "Surprised" })
            foreach (string part in new[] { "face_skin", "face_brow", "face_eyeline", "face_mouth" })
            {
                V[] whole = Shaped(rig, part, "ALL_" + mood), split = Shaped(rig, part, "BRW_" + mood, mood == "Fun" ? "Eye_Fun" : "EYE_" + mood, "MTH_" + mood);
                Assert.All(whole.Zip(split), p => Assert.InRange(V.Distance(p.First, p.Second), 0, 1e-5f));
            }
        Assert.All(rig.Parts.Where(p => p.Morphs.Length > 0), p => Assert.All(p.Morphs, m => Assert.All(m, v => Assert.True(float.IsFinite(v.LengthSquared())))));
    }

    [Fact]
    public void AvatarFilesCarryTheirBlinksSpeechAndFaceTracking()
    {
        var recipe = Recipe("average"); recipe.Body.MaleHands = true; var rig = CharacterBuilder.Build(recipe);
        var (names, _) = FaceTracking.Build(rig);
        Assert.Contains("TongueOut", names); Assert.Contains("JawOpen", names); Assert.Contains("EyeBlinkLeft", names); Assert.Contains("MouthSmileRight", names);
        byte[] file = Export.Vrm(new Scene { Design = recipe, Recipe = "man" }, rig, new VrmInfo("Man", "Studio"));
        var groups = Mesh.GltfJson(file)["extensions"]!["VRM"]!["blendShapeMaster"]!["blendShapeGroups"]!.AsArray();
        foreach (string preset in new[] { "a", "i", "u", "e", "o", "blink", "blink_l", "blink_r", "joy", "angry", "sorrow", "fun" })
            Assert.NotEmpty(groups.Single(g => g!["presetName"]!.ToString() == preset)!["binds"]!.AsArray());
    }
}
