namespace Studio.Tests;

[Trait("Category", "Slow")]
public class MaleBodyTests
{
    static Rig Base(string build) => CharacterBuilder.BuildByName("base-male-" + build);
    static Surface Skin(Rig rig) => rig.Parts.Single(p => p.Name == "skin_body");
    static float Width(Rig rig) => rig.Rest["leftUpperArm"].X - rig.Rest["rightUpperArm"].X;

    [Theory]
    [InlineData("slim")]
    [InlineData("average")]
    [InlineData("broad")]
    public void BodiesKeepTheSharedSkeletonAndStayWhole(string build)
    {
        var rig = Base(build);
        var female = CharacterBuilder.BuildByName("aria");
        foreach (string joint in new[] { "hips", "chest", "head", "leftHand", "rightFoot", "leftIndexDistal" }) Assert.True(rig.Rest.ContainsKey(joint), joint);
        Assert.Equal(female.Expressions, rig.Expressions);
        var skin = Skin(rig);
        Assert.All(skin.Vertices, v => Assert.True(float.IsFinite(v.X + v.Y + v.Z)));
        Assert.InRange(skin.Vertices.Min(v => v.Y), -.022f, .022f);
        Assert.InRange(Width(rig) / 2 + rig.Rest["rightUpperArm"].X, -.001f, .001f);
        Assert.DoesNotContain(rig.Parts, p => p.Name is "hair" or "outfit_skirt" or "face_eyelash");
        Assert.Contains(rig.Parts, p => p.Name == "outfit_under_shorts");
    }

    [Fact]
    public void BuildWidensTheWholeBody()
    {
        Rig slim = Base("slim"), average = Base("average"), broad = Base("broad");
        Assert.True(Width(slim) < Width(average) && Width(average) < Width(broad));
        static float Girth(Rig rig, string from, string to)
        {
            V middle = (rig.Rest[from] + rig.Rest[to]) / 2;
            return Skin(rig).Vertices.Where(v => MathF.Abs(v.X - middle.X) < .03f && V.Distance(v, middle) < .16f).Max(v => MathF.Abs(v.Z - middle.Z));
        }
        Assert.True(Girth(slim, "leftUpperArm", "leftLowerArm") < Girth(average, "leftUpperArm", "leftLowerArm"));
        Assert.True(Girth(average, "leftUpperArm", "leftLowerArm") < Girth(broad, "leftUpperArm", "leftLowerArm"));
    }

    [Fact]
    public void FemaleBodiesIgnoreTheMaleSettings()
    {
        var recipe = CharacterRecipe.Load(CharacterRecipe.FindPath("aria"));
        var plain = Skin(CharacterBuilder.Build(recipe));
        recipe.Body.Build = 1; recipe.Body.Muscle = 1;
        var changed = Skin(CharacterBuilder.Build(recipe));
        Assert.Equal(plain.Vertices, changed.Vertices);
        Assert.Equal(plain.Pixels, changed.Pixels);
    }

    [Fact]
    public void ShapeBodyRefitsAndUndoes()
    {
        var session = new Session();
        session.Run("recipe base-male-slim");
        float before = Width(session.Rig);
        session.Run("shape-body build 1 muscle 0.8");
        Assert.True(Width(session.Rig) > before * 1.2f);
        session.Run("undo");
        Assert.Equal(before, Width(session.Rig), .0001f);
        session.Run("recipe aria");
        Assert.ThrowsAny<Exception>(() => session.Run("shape-body build 1"));
    }

    [Theory]
    [InlineData("slim")]
    [InlineData("average")]
    [InlineData("broad")]
    public void Low_brows_do_not_cross_the_eyes_in_any_expression(string build)
    {
        var rig = CharacterBuilder.Build(CharacterRecipe.Load(CharacterRecipe.FindPath("base-male-" + build)));
        var brow = rig.Parts.Single(p => p.Name == "face_brow");
        // They rest low over the eyes, so a frown has to bring them down far less than it does on the base face.
        var recipe = CharacterRecipe.Load(CharacterRecipe.FindPath("base-male-" + build));
        var plain = VrmLoader.LoadBase(recipe.Body, recipe.Face).Parts.Single(p => p.Name == "face_brow");
        static float Deepest(Surface s) => s.Indices.Min(i => s.Morphs.Min(m => m[i].Y));
        Assert.True(Deepest(brow) > .7f * Deepest(plain), $"{Deepest(brow)} against {Deepest(plain)}");
    }

    [Theory]
    [InlineData("slim")]
    [InlineData("average")]
    [InlineData("broad")]
    public void No_gap_opens_in_the_rounded_head_or_where_the_face_meets_the_neck(string build)
    {
        var recipe = CharacterRecipe.Load(CharacterRecipe.FindPath("base-male-" + build));
        var rig = CharacterBuilder.Build(recipe);
        var plain = VrmLoader.LoadBase(recipe.Body, recipe.Face);
        // The head is split twice, so each free edge becomes four. A crack would add more.
        Assert.InRange(Free(rig), 1, Free(plain) * 4);
        Assert.InRange(ArmHoles(rig), 0, 0);
        var skin = rig.Parts.Single(p => p.Name == "skin_body");
        for (int i = 0; i < skin.Vertices.Length; i++)
            Assert.Equal(1f, skin.Weights.Skip(i * 4).Take(4).Sum(), .001f);

        static int ArmHoles(Rig rig) => Count(rig, (a, b) => MathF.Min(MathF.Abs(a.X), MathF.Abs(b.X)) > .25f);
        static int Free(Rig rig) => Count(rig, (a, b) => MathF.Min(a.Y, b.Y) >= rig.Rest["neck"].Y);
        static int Count(Rig rig, Func<V, V, bool> wanted)
        {
            var known = new List<V>();
            var cells = new Dictionary<(int, int, int), List<int>>();
            int Near(V p)
            {
                var c = ((int)MathF.Floor(p.X * 1000), (int)MathF.Floor(p.Y * 1000), (int)MathF.Floor(p.Z * 1000));
                for (int x = -1; x <= 1; x++) for (int y = -1; y <= 1; y++) for (int z = -1; z <= 1; z++)
                    foreach (int i in cells.GetValueOrDefault((c.Item1 + x, c.Item2 + y, c.Item3 + z), []))
                        if (V.Distance(known[i], p) < .00005f) return i;
                if (!cells.TryGetValue(c, out var list)) cells[c] = list = [];
                list.Add(known.Count); known.Add(p);
                return known.Count - 1;
            }
            var uses = new Dictionary<(int, int), int>();
            foreach (var part in rig.Parts.Where(p => p.Name is "skin_body" or "face_skin"))
                for (int t = 0; t + 2 < part.Indices.Length; t += 3)
                    for (int k = 0; k < 3; k++)
                    {
                        int a = Near(part.Vertices[part.Indices[t + k]]), b = Near(part.Vertices[part.Indices[t + (k + 1) % 3]]);
                        var edge = (Math.Min(a, b), Math.Max(a, b));
                        // The skin under the shorts is cut away on purpose, so look at the head and the arms.
                        if (a == b || !wanted(known[a], known[b])) continue;
                        uses[edge] = uses.GetValueOrDefault(edge) + 1;
                    }
            return uses.Values.Count(n => n == 1);
        }
    }


    [Theory]
    [InlineData("slim")]
    [InlineData("average")]
    [InlineData("broad")]
    public void No_patch_of_skin_is_folded_over(string build)
    {
        // A patch that faces inwards is not drawn, and leaves a hole.
        var skin = Skin(Base(build));
        var folded = new List<string>();
        for (int t = 0; t + 2 < skin.Indices.Length; t += 3)
        {
            int a = skin.Indices[t], b = skin.Indices[t + 1], c = skin.Indices[t + 2];
            V face = V.Cross(skin.Vertices[b] - skin.Vertices[a], skin.Vertices[c] - skin.Vertices[a]), around = skin.Normals[a] + skin.Normals[b] + skin.Normals[c];
            if (face.Length() > 2e-6f && V.Dot(V.Normalize(face), V.Normalize(around)) < -.3f) folded.Add(((skin.Vertices[a] + skin.Vertices[b] + skin.Vertices[c]) / 3).ToString("0.000"));
        }
        Assert.True(folded.Count == 0, "Actual: " + folded.Count + " " + string.Join(" ", folded.Take(12)));
    }

}
