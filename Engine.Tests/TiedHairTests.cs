namespace Studio.Tests;

[Trait("Category", "Slow")]
public class TiedHairTests
{
    [Fact]
    public void BluntFringeIsEvenAndAboveTheEyes()
    {
        var rig = CharacterBuilder.BuildByName("test-straps");
        var m = BodyMetrics.Measure(rig);
        var hair = rig.Parts.Single(p => p.Name == "hair");

        // Compare the lower edge in five strips across the central forehead.
        var edge = Enumerable.Range(-2, 5).Select(column =>
            hair.Vertices.Where(p => p.Z > m.SkullCenter.Z + 0.7f * m.SkullRz &&
                MathF.Abs(p.X - m.SkullCenter.X - column * 0.2f * m.SkullRx) <= 0.1f * m.SkullRx)
                .Min(p => p.Y)).ToArray();
        Assert.All(edge, y => Assert.InRange(y, m.EyeY, m.BrowY));
        Assert.True(edge.Max() - edge.Min() < 0.007f, "Blunt fringe varies by more than 7 mm");
    }

    [Theory]
    [InlineData("test-ponytail")]
    [InlineData("lyra")]
    public void TiedStylesKeepCrownCoverageAndEyeClearance(string name)
    {
        // Apply the same geometry checks as the loose styles to both tied cuts.
        var silhouette = new HairSilhouetteTests();
        silhouette.CrownIsContinuousAndCoversTheUnderlayer(name);
        silhouette.FrontLocksCoverTheCapFromCrownToHairline(name);
        silhouette.FringeLeavesBothIrisesClearFromTheFront(name);
    }

    [Theory]
    [InlineData("test-ponytail", "pony_")]
    [InlineData("lyra", "twintail_")]
    public void SideLocksSwingApartFromTheTailsAndLongEndsFollowTheirTails(string name, string prefix)
    {
        var rig = CharacterBuilder.BuildByName(name);
        var m = BodyMetrics.Measure(rig);
        var hair = rig.Parts.Single(p => p.Name == "hair");
        int head = m.BoneIdx("head");
        var tips = rig.Springs.Where(c => c.Name.StartsWith(prefix, StringComparison.Ordinal))
            .ToDictionary(c => m.BoneIdx(c.Bones[^1]), c => c.Name);
        var tailSides = new HashSet<int>();

        // Sample the hanging locks below the cheeks, away from the fringe and ties.
        var sides = new HashSet<int>();
        for (int i = 0; i < hair.Vertices.Length; i++)
        {
            V p = hair.Vertices[i] - m.SkullCenter;
            if (p.Y < -m.SkullRy && p.Z > 0.5f * m.SkullRz && MathF.Abs(p.X) < 1.5f * m.SkullRx)
            {
                sides.Add(Math.Sign(p.X));
                // They swing on their own joints, never on the tails'.
                for (int j = 4 * i; j < 4 * i + 4; j++)
                    Assert.True(hair.Weights[j] < 0.001f || hair.Bones[j] == head ||
                        rig.Base[hair.Bones[j]].Name.StartsWith(p.X > 0 ? "hair_side_L" : "hair_side_R", StringComparison.Ordinal));
            }

            // Only the long tails reach this far down. Check each strand tip
            // against the actual chain it follows, independent of strand count.
            if (p.Y >= -0.4f || hair.Uv[i].Y < 0.999f) continue;
            Assert.True(hair.Weights[4 * i] > 0.5f);
            Assert.True(tips.TryGetValue(hair.Bones[4 * i], out var chain));
            if (name == "lyra")
                Assert.StartsWith(p.X > 0 ? "twintail_l_" : "twintail_r_", chain);
            else
                Assert.True(p.Z < -m.SkullRz);
            tailSides.Add(Math.Sign(p.X));
        }
        Assert.Contains(-1, sides);
        Assert.Contains(1, sides);
        Assert.Contains(-1, tailSides);
        Assert.Contains(1, tailSides);
    }
}
