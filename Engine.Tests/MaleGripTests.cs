namespace Studio.Tests;

/// <summary>How the new male hands close, measured on the posed skin itself, and proof that every other hand closes as it always did.</summary>
[Trait("Category", "Slow")]
public class MaleGripTests
{
    static (Rig Rig, Scene Scene) Man(string build, string grip, bool hands = true)
    {
        var recipe = CharacterRecipe.Load(CharacterRecipe.FindPath("base-male-" + build)); recipe.Body.MaleHands = hands;
        var rig = CharacterBuilder.Build(recipe); var scene = new Scene { Design = recipe, Recipe = "man" };
        rig.Update(scene);
        foreach (bool left in new[] { true, false }) Assert.True(Hands.Grip(scene, rig, left, grip));
        rig.Update(scene);
        return (rig, scene);
    }

    /// <summary>The posed skin points held by the given joints, with the way each one faces.</summary>
    static (V P, V N)[] Skin(Rig rig, bool left, params string[] joints)
    {
        var skin = rig.Parts.Single(p => p.Name == "skin_body");
        var bones = joints.Select(j => rig.Base.FindIndex(b => b.Name == Hands.Side(left) + j)).ToHashSet();
        return [.. skin.Indices.Distinct().Where(i => Enumerable.Range(4 * i, 4).Sum(k => bones.Contains(skin.Bones[k]) ? skin.Weights[k] : 0) > .9f).Select(i => (skin.World[i], skin.Directions[i]))];
    }
    /// <summary>The smallest gap between two pieces of skin. Points are a few millimetres apart, so it is measured to the surface at the nearest one.</summary>
    static float Apart((V P, V N)[] a, (V P, V N)[] b) => a.Min(p => { var near = b.MinBy(q => V.DistanceSquared(q.P, p.P)); V d = p.P - near.P; float off = V.Dot(d, near.N), aside = (d - near.N * off).Length(); return MathF.Sqrt(off * off + MathF.Pow(MathF.Max(0, aside - .002f), 2)); });
    /// <summary>How deep the first set of points gets under the skin of the second.</summary>
    static float Depth((V P, V N)[] a, (V P, V N)[] b)
    {
        float deep = 0;
        foreach (var (p, _) in a) { var near = b.MinBy(q => V.DistanceSquared(q.P, p)); if (V.Distance(near.P, p) < .010f) deep = MathF.Max(deep, -V.Dot(p - near.P, near.N)); }
        return deep;
    }

    public static TheoryData<string, bool> EveryHand => new() { { "slim", true }, { "slim", false }, { "average", true }, { "average", false }, { "broad", true }, { "broad", false } };

    [Theory, MemberData(nameof(EveryHand))]
    public void TheFistsThumbLiesAcrossTheCurledFingers(string build, bool left)
    {
        var (rig, _) = Man(build, "fist");
        var tip = Skin(rig, left, "ThumbDistal"); var thumb = Skin(rig, left, "ThumbIntermediate", "ThumbDistal");
        Assert.InRange(Apart(tip, Skin(rig, left, "MiddleIntermediate")), 0, .003f);
        Assert.InRange(Apart(thumb, Skin(rig, left, "IndexIntermediate")), 0, .003f);
        foreach (string finger in Hands.Fingers.Skip(1))
        {
            var other = Skin(rig, left, finger + "Proximal", finger + "Intermediate", finger + "Distal");
            Assert.InRange(MathF.Max(Depth(thumb, other), Depth(other, thumb)), 0, .0025f);
        }
    }

    [Theory, MemberData(nameof(EveryHand))]
    public void TheFistsFingersCloseOntoThePalmSideBySide(string build, bool left)
    {
        var (rig, _) = Man(build, "fist"); var palm = Skin(rig, left, "Hand");
        foreach (string finger in Hands.Fingers.Skip(1)) Assert.InRange(Apart(Skin(rig, left, finger + "Distal"), palm), 0, .004f);
        for (int f = 1; f < 4; f++)
        {
            (V, V)[] a = Skin(rig, left, Hands.Fingers[f] + "Intermediate"), b = Skin(rig, left, Hands.Fingers[f + 1] + "Intermediate");
            Assert.InRange(Apart(a, b), 0, .004f); Assert.InRange(MathF.Max(Depth(a, b), Depth(b, a)), 0, .0025f);
        }
    }

    [Theory, MemberData(nameof(EveryHand))]
    public void APinchBringsThePadsTogether(string build, bool left)
    {
        var (rig, _) = Man(build, "pinch"); (V, V)[] thumb = Skin(rig, left, "ThumbDistal"), index = Skin(rig, left, "IndexDistal");
        Assert.InRange(Apart(thumb, index), 0, .003f); Assert.InRange(MathF.Max(Depth(thumb, index), Depth(index, thumb)), 0, .0025f);
        Assert.True(Apart(thumb, Skin(rig, left, "MiddleDistal")) > .008f);
    }

    [Fact]
    public void CurlsReadBackAndBothHandsMirror()
    {
        var (rig, scene) = Man("average", "open");
        Assert.DoesNotContain(scene.Values, v => v.Key.StartsWith("r/left") && Hands.Fingers.Any(v.Key.Contains) && v.Value != 0);
        foreach (bool left in new[] { true, false })
            foreach (string finger in Hands.Fingers)
                foreach (float amount in new[] { 0, .25f, .7f, 1 }) { Hands.Curl(scene, rig, left, finger, amount); Assert.Equal(amount, Hands.Amount(scene, rig, left, finger), .001f); }
        foreach (string grip in Hands.Grips)
        {
            foreach (bool left in new[] { true, false }) Hands.Grip(scene, rig, left, grip);
            rig.Update(scene);
            foreach (string joint in Hands.Fingers.SelectMany(f => Hands.Segments.Select(s => f + s)))
            {
                V l = rig.World["left" + joint].Translation, r = rig.World["right" + joint].Translation;
                Assert.True(V.Distance(l, r with { X = -r.X }) < .002f, $"{grip}: {joint} is at {l} and {r}");
            }
            // Moving the thumb's slider away and back returns to the same grip.
            foreach (bool left in new[] { true, false })
            {
                var before = scene.Vector($"r/{Hands.Side(left)}ThumbProximal/"); float was = Hands.Amount(scene, rig, left, "Thumb");
                Hands.Curl(scene, rig, left, "Thumb", .8f); Hands.Curl(scene, rig, left, "Thumb", was);
                Assert.True(V.Distance(before, scene.Vector($"r/{Hands.Side(left)}ThumbProximal/")) < .001f);
            }
        }
    }

    [Theory, InlineData(true), InlineData(false)]
    public void OtherHandsCloseAsTheyAlwaysDid(bool mira)
    {
        var (rig, scene) = mira ? (new Rig("Mira"), new Scene { Model = "Mira" }) : Man("average", "open", false);
        rig.Update(scene);
        (string Grip, float[] Curl, float Across, float Under)[] grips = [("open", [0, 0, 0, 0, 0], 0, 0), ("relaxed", [.2f, .22f, .28f, .34f, .4f], 0, 6), ("fist", [.55f, 1, 1, 1, 1], 25, 35), ("pinch", [.1f, .5f, .3f, .36f, .42f], 20, 35.5f)];
        foreach (var (grip, curl, across, under) in grips)
            foreach (bool left in new[] { true, false })
            {
                Hands.Grip(scene, rig, left, grip); int sign = left ? 1 : -1; string side = Hands.Side(left);
                void Is(string joint, float x, float y, float z) => Assert.True(V.Distance(new(x, sign * y, sign * z), scene.Vector($"r/{side}{joint}/")) < .0002f, $"{grip}: {side}{joint} turns by {scene.Vector($"r/{side}{joint}/")}");
                Is("ThumbProximal", 45 * curl[0] + under, 35 * curl[0] + across, 0); Is("ThumbIntermediate", 0, 40 * curl[0], 0); Is("ThumbDistal", 0, 45 * curl[0], 0);
                for (int f = 1; f < 5; f++) { Is(Hands.Fingers[f] + "Proximal", 0, 0, -80 * curl[f]); Is(Hands.Fingers[f] + "Intermediate", 0, 0, -95 * curl[f]); Is(Hands.Fingers[f] + "Distal", 0, 0, -60 * curl[f]); }
            }
    }
}
