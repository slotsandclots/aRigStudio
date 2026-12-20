namespace Studio.Tests;

public class AnatomyTests
{
    [Theory]
    [InlineData(.8f, 1.2f, false)]
    [InlineData(1.2f, .8f, false)]
    [InlineData(1.2f, 1.2f, false)]
    [InlineData(.8f, .8f, false)]
    [InlineData(.8f, 1.2f, true)]
    public void ProportionsKeepOneMirroredSurfaceAndBendAtTheHip(float hips, float limbs, bool shortest)
    {
        var basis = shortest ? new Figure(1.25f, .82f, .79f, .86f, .78f) : new Figure();
        var plan = basis with { Waist = limbs, Chest = hips, Hips = hips, Thighs = limbs, Arms = limbs };
        var body = plan.Create();
        Mesh.AssertWatertight(body);
        Assert.DoesNotContain(body.Pairs(), i => i < 0);
        var scene = new Scene { Model = "Empty", Props = [body], Joints = plan.Skeleton() };
        var rig = new Rig("Empty");
        rig.Update(scene);
        body.Skin = plan.Bind(body, rig);
        scene.Values["r/leftUpperLeg/x"] = 45;
        rig.Update(scene);
        var bent = rig.Posed[body.Id];
        foreach (var face in body.Faces)
            for (int i = 0; i < face.Length; i++)
            {
                int a = face[i], b = face[(i + 1) % face.Length];
                Assert.True(V.Distance(bent[a], bent[b]) <= 3 * V.Distance(body.Points[a], body.Points[b]));
            }
    }

    [Fact]
    public void SlidersChangeLocalWidthsWithoutMovingTheFace()
    {
        var plan = new Figure();
        var original = plan.Create();
        void Check(Figure changed, float height, bool arm = false)
        {
            var body = changed.Create();
            float Width(Prop p) => p.Points.Select(v => v / plan.Scale)
                .Where(v => arm ? Math.Abs(v.X - plan.Span - .13f) < .012f : Math.Abs(v.Y - height) < .012f)
                .Max(v => arm ? v.Y - plan.Bust + .018f : v.X);
            Assert.True(Width(body) > Width(original) * 1.05f);
            Assert.Equal(original.Points.Where(v => v.Y > 1.5f), body.Points.Where(v => v.Y > 1.5f));
        }
        Check(plan with { Waist = 1.2f }, plan.Hip + .157f);
        Check(plan with { Hips = 1.2f }, plan.Hip);
        Check(plan with { Chest = 1.2f }, plan.Bust - .1f);
        Check(plan with { Thighs = 1.2f }, plan.Hip - .15f);
        Check(plan with { Arms = 1.2f }, plan.Bust, true);
    }
}
