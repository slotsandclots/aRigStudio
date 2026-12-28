namespace Studio.Tests;

[Trait("Category", "Slow")]
public class MaleHeadAndHandsTests
{
    static Rig Man(string build, bool head, bool hands)
    {
        var recipe = CharacterRecipe.Load(CharacterRecipe.FindPath("base-male-" + build));
        recipe.Face = recipe.Face with { MaleHead = head }; recipe.Body.MaleHands = hands;
        return CharacterBuilder.Build(recipe);
    }
    static Surface Part(Rig rig, string name) => rig.Parts.Single(p => p.Name == name);

    /// <summary>Edges that belong to one triangle only, after joining points that share a place.</summary>
    static List<(V, V)> Open(params Surface[] parts)
    {
        static (int, int, int) Key(V p) => ((int)MathF.Round(p.X * 20000), (int)MathF.Round(p.Y * 20000), (int)MathF.Round(p.Z * 20000));
        var edges = new Dictionary<((int, int, int), (int, int, int)), (int Count, V A, V B)>();
        foreach (var s in parts)
            for (int t = 0; t < s.Indices.Length; t += 3)
                for (int k = 0; k < 3; k++)
                {
                    V a = s.Vertices[s.Indices[t + k]], b = s.Vertices[s.Indices[t + (k + 1) % 3]]; var (ka, kb) = (Key(a), Key(b));
                    if (ka == kb) continue;
                    var key = ka.CompareTo(kb) < 0 ? (ka, kb) : (kb, ka);
                    edges[key] = (edges.GetValueOrDefault(key).Count + 1, a, b);
                }
        return edges.Values.Where(e => e.Count == 1).Select(e => (e.A, e.B)).ToList();
    }

    static void WellFormed(Surface s)
    {
        Assert.Equal(s.Vertices.Length, s.Normals.Length); Assert.Equal(s.Vertices.Length, s.Uv.Length); Assert.Equal(4 * s.Vertices.Length, s.Weights.Length);
        Assert.All(s.Indices, i => Assert.InRange(i, 0, s.Vertices.Length - 1));
        foreach (int i in s.Indices.Distinct())
        {
            Assert.True(float.IsFinite(s.Vertices[i].LengthSquared())); Assert.InRange(s.Normals[i].Length(), .98f, 1.02f);
            Assert.InRange(s.Weights[4 * i] + s.Weights[4 * i + 1] + s.Weights[4 * i + 2] + s.Weights[4 * i + 3], .98f, 1.02f);
        }
    }

    [Theory, InlineData("slim"), InlineData("average"), InlineData("broad")]
    public void HandsAreClosedAndSewnToTheForearm(string build)
    {
        var rig = Man(build, false, true); var skin = Part(rig, "skin_body"); WellFormed(skin); WellFormed(Part(rig, "skin_nails"));
        float wrist = rig.Rest["leftHand"].X - .03f;
        Assert.Empty(Open(skin).Where(e => MathF.Abs(e.Item1.X) > wrist));
        foreach (string side in new[] { "left", "right" })
            foreach (string finger in new[] { "Thumb", "Index", "Middle", "Ring", "Little" })
            {
                int bone = rig.Base.FindIndex(b => b.Name == side + finger + "Distal");
                Assert.Contains(skin.Indices, i => skin.Bones[4 * i] == bone && skin.Weights[4 * i] > .95f);
            }
    }

    [Theory, InlineData("slim"), InlineData("average"), InlineData("broad")]
    public void HeadMeetsTheNeckAndIsTheSameOnBothSides(string build)
    {
        var rig = Man(build, true, false); var face = Part(rig, "face_skin"); WellFormed(face); WellFormed(Part(rig, "skin_body"));
        float low = face.Vertices.Min(p => p.Y);
        Assert.Empty(Open(face, Part(rig, "skin_body")).Where(e => MathF.Abs(e.Item1.Y - low) < .004f && MathF.Abs(e.Item1.X) < .12f));
        Assert.InRange(face.Vertices.Max(p => p.X) + face.Vertices.Min(p => p.X), -.002f, .002f);
        Assert.Equal(rig.Expressions.Length, face.Morphs.Length);
    }

    [Theory, InlineData("slim"), InlineData("average"), InlineData("broad")]
    public void NeckDoesNotSplitWhenTheHeadMoves(string build)
    {
        var rig = Man(build, true, false); Surface face = Part(rig, "face_skin"), skin = Part(rig, "skin_body");
        static Dictionary<int, float> Held(Surface s, int i) => Enumerable.Range(4 * i, 4).Where(k => s.Weights[k] > 0).GroupBy(k => (int)s.Bones[k]).ToDictionary(g => g.Key, g => g.Sum(k => s.Weights[k]));
        float low = face.Vertices.Min(p => p.Y); int joined = 0;
        var body = skin.Indices.Distinct().Where(i => MathF.Abs(skin.Vertices[i].Y - low) < .0002f && MathF.Abs(skin.Vertices[i].X) < .15f).ToArray();
        foreach (int i in Enumerable.Range(0, face.Vertices.Length).Where(i => face.Vertices[i].Y < low + .0002f))
        {
            int o = body.MinBy(b => V.DistanceSquared(skin.Vertices[b], face.Vertices[i]));
            Assert.InRange(V.Distance(skin.Vertices[o], face.Vertices[i]), 0, .0003f);
            var (a, b) = (Held(face, i), Held(skin, o));
            Assert.All(a.Keys.Union(b.Keys), k => Assert.InRange(a.GetValueOrDefault(k) - b.GetValueOrDefault(k), -.03f, .03f)); joined++;
        }
        Assert.InRange(joined, 12, 1000);
    }

    static void FacesOutward(Surface s, Func<V, bool> where)
    {
        int right = 0, wrong = 0;
        for (int t = 0; t < s.Indices.Length; t += 3)
        {
            V a = s.Vertices[s.Indices[t]], n = V.Cross(s.Vertices[s.Indices[t + 1]] - a, s.Vertices[s.Indices[t + 2]] - a);
            if (!where(a) || n.LengthSquared() < 1e-16f) continue;
            if (V.Dot(n, s.Normals[s.Indices[t]] + s.Normals[s.Indices[t + 1]] + s.Normals[s.Indices[t + 2]]) > 0) right++; else wrong++;
        }
        Assert.True(right > 500 && wrong < right / 50, $"{right} triangles face outward and {wrong} inward.");
    }

    [Fact]
    public void DressedManLooksAroundAndExports()
    {
        var recipe = CharacterRecipe.Load(CharacterRecipe.FindPath("base-male-average"));
        recipe.Face = recipe.Face with { MaleHead = true }; recipe.Body.MaleHands = true;
        recipe.Hair = CharacterRecipe.Load(CharacterRecipe.FindPath("vesper")).Hair;
        var rig = CharacterBuilder.Build(recipe); var skin = Part(rig, "skin_body"); float wrist = rig.Rest["leftHand"].X;
        FacesOutward(skin, p => p.X > wrist); FacesOutward(skin, p => p.X < -wrist); FacesOutward(Part(rig, "face_skin"), _ => true);
        // Nothing is left of the old skull for the hair to be measured from.
        Assert.True(skin.Vertices.Max(p => p.Y) < rig.Rest["head"].Y);
        var iris = Part(rig, "face_eye_iris");
        foreach (string name in new[] { "leftEye", "rightEye" })
        {
            int bone = rig.Base.FindIndex(b => b.Name == name); var mine = Enumerable.Range(0, iris.Vertices.Length).Where(i => iris.Bones[4 * i] == bone).ToArray();
            Assert.Equal(iris.Vertices.Length / 2, mine.Length); Assert.All(mine, i => Assert.Equal(1, iris.Weights[4 * i]));
            Assert.InRange(mine.Average(i => iris.Vertices[i].X) - rig.Rest[name].X, -.002f, .002f);
        }
        Assert.Empty(Part(rig, "skin_nails").Morphs);
        Assert.True(Export.Glb(new Scene { Design = recipe, Recipe = "man" }, rig).Length > 100_000);
    }

    [Fact]
    public void NewSettingsRaiseTheProjectFormat()
    {
        static int Saved(string name, Action<CharacterRecipe>? change = null)
        {
            var recipe = CharacterRecipe.Load(CharacterRecipe.FindPath(name)); change?.Invoke(recipe);
            return Scene.Read(new Scene { Design = recipe, Recipe = name }.Pack()).Format;
        }
        Assert.True(Saved("aria") < Scene.FinishFormat);
        Assert.Equal(Scene.FinishFormat, Saved("base-male-slim"));
        Assert.Equal(Scene.FinishFormat, Saved("aria", r => r.Body.Curves = .5f));
        Assert.Equal(Scene.FinishFormat, Saved("aria", r => r.Face.Eyes.LidShadow = .5f));
        Assert.Equal(Scene.FinishFormat, Saved("aria", r => r.Face = r.Face with { BrowTilt = .5f }));
    }

    [Fact]
    public void NothingChangesUnlessAskedFor()
    {
        Rig plain = Man("average", false, false), hands = Man("average", false, true);
        Assert.DoesNotContain(plain.Parts, p => p.Name == "skin_nails");
        Assert.Equal(Part(plain, "face_skin").Vertices, Part(hands, "face_skin").Vertices);
        Assert.Equal(plain.Rest, hands.Rest);
    }
}
