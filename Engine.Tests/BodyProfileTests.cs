namespace Studio.Tests;

public class BodyProfileTests
{
    [Theory]
    [InlineData(.79f, .82f, .78f)]
    [InlineData(.95f, .88f, 1.08f)]
    [InlineData(1f, 1f, 1f)]
    [InlineData(1.18f, 1.4f, 1.18f)]
    public void HeelAndForefootMeetTheFloorOnBothSides(float build, float size, float legs)
    {
        var plan = new Figure(Head: size, Build: build, Legs: legs);
        var body = plan.Create();
        Mesh.AssertWatertight(body);
        var feet = body.Points.Select(p => p / plan.Scale).Where(v => v.Y < .11f).ToArray();
        Assert.DoesNotContain(feet, v => v.Y < -.0001f);
        foreach (int sign in new[] { -1, 1 })
        {
            var foot = feet.Where(v => sign * v.X > 0).ToArray();
            Assert.Contains(foot, v => v.Z < 0 && v.Y < .002f);
            Assert.Contains(foot, v => v.Z > .1f && v.Y < .002f);
            Assert.True(foot.Where(v => v.Z > .13f).Max(v => v.Y) < .055f);
            Assert.True(foot.Where(v => v.Z > .035f && v.Z < .055f).Min(v => v.Y) > .002f);
        }
    }

    [Fact]
    public void ProfileControlsAreLocalAndIndependentOfFrameWidth()
    {
        var plan = new Figure();
        var original = plan.Create();
        void Check(Figure next, float low, float high, int direction)
        {
            var changed = next.Create();
            Assert.Equal(original.Points.Count, changed.Points.Count);
            float largest = 0;
            for (int i = 0; i < changed.Points.Count; i++)
            {
                var p = original.Points[i] / plan.Scale;
                var delta = (changed.Points[i] - original.Points[i]) / plan.Scale;
                Assert.Equal(0, delta.Y);
                if (p.Y < low || p.Y > high) Assert.Equal(V.Zero, delta);
                if (direction != 0)
                {
                    Assert.Equal(0, delta.X);
                    if (direction * p.Z <= 0) Assert.Equal(V.Zero, delta);
                    Assert.True(direction * delta.Z >= 0);
                }
                largest = Math.Max(largest, delta.Length());
            }
            Assert.True(largest > .009f);
        }
        Check(plan with { BustDepth = 2 }, plan.Hip + .16f, plan.Hip + .38f, 1);
        Check(plan with { SeatDepth = 2 }, plan.Hip - .23f, plan.Hip + .13f, -1);
        Check(plan with { Calves = 1.2f }, .085f, plan.Hip * .51f, 0);
    }

    [Theory]
    [InlineData(0, .8f)]
    [InlineData(2, 1.2f)]
    public void ProfileLimitsSurviveFitAndReload(float depth, float calves)
    {
        var session = new Session();
        session.Run(FormattableString.Invariant($"figure bust-depth {depth} seat-depth {depth} calves {calves}"));
        var source = session.Scene.Props.Single();
        Mesh.AssertWatertight(source);
        Assert.DoesNotContain(source.Pairs(), i => i < 0);
        session.Run("fit");
        var body = Scene.Read(session.Scene.Pack()).Props.Single();
        Assert.Equal(new Figure { BustDepth = depth, SeatDepth = depth, Calves = calves }, body.Blueprint);
        Assert.Equal(source.Points, body.Points);
        Assert.Equal(body.Points.Count, body.Skin!.Weights.Count);
        foreach (string bad in new[] { "calves 1.21", "bustDepth 2.1", "seatDepth -0.1" })
            Assert.Throws<InvalidOperationException>(() => session.Run("figure " + bad));
    }
}
