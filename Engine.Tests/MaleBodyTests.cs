namespace Studio.Tests;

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
        Assert.InRange(skin.Vertices.Min(v => v.Y), -.02f, .02f);
        Assert.InRange(Width(rig) / 2 + rig.Rest["rightUpperArm"].X, -.001f, .001f);
        Assert.DoesNotContain(rig.Parts, p => p.Name is "hair" or "outfit_skirt" or "face_eyelash");
        Assert.Contains(rig.Parts, p => p.Name == "outfit_under_shorts");
    }

    [Theory]
    [InlineData("slim")]
    [InlineData("average")]
    [InlineData("broad")]
    public void NoGapOpensWhereTheFaceMeetsTheNeck(string build)
    {
        static HashSet<(int, int)> Joined(Rig rig, float within)
        {
            var skin = Skin(rig); var face = rig.Parts.Single(p => p.Name == "face_skin");
            var used = face.Indices.Distinct().ToArray();
            var near = skin.Indices.Distinct().Where(i => skin.Vertices[i].Y > rig.Rest["neck"].Y).ToArray();
            return [.. used.SelectMany(f => near.Where(b => V.Distance(face.Vertices[f], skin.Vertices[b]) < within).Select(b => (f, b)))];
        }
        // Points that touch on the untouched head must still touch on the male one.
        var recipe = CharacterRecipe.Load(CharacterRecipe.FindPath("base-male-" + build));
        var after = Joined(CharacterBuilder.Build(recipe), .0006f);
        recipe.Body.Form = "female";
        var before = Joined(CharacterBuilder.Build(recipe), .0001f);
        Assert.NotEmpty(before);
        Assert.Empty(before.Except(after));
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
}
