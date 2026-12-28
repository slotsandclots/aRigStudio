namespace Studio.Tests;

public class RegionCurveTests
{
    [Fact]
    public void IndividualEditsPreserveOtherRegionsSpacingAndTimeline()
    {
        var s = new Session();
        s.Run("recipe celeste");
        s.Run("pose relax");
        s.Run("key 0");
        s.Run("shape-body hip-spacing 105% hourglass 50%");
        var soft = s.Rig;
        string before = s.Scene.Pack();
        s.Run("shape-body chest-curve 100% waist-curve 25%");
        var mixed = s.Rig;
        Assert.True(mixed.Rest["leftBust"].Z > soft.Rest["leftBust"].Z);
        Assert.Equal(soft.Rest["leftUpperLeg"], mixed.Rest["leftUpperLeg"]);
        var saved = Scene.Read(s.Scene.Pack());
        Assert.Equal(Scene.RegionCurveFormat, saved.Format);
        var b = saved.Design!.Body;
        Assert.Equal((1f, .25f, .5f, .5f), (b.ChestStrength, b.WaistStrength, b.HipStrength, b.ThighStrength));
        Assert.Contains(0, saved.Keys.Keys);
        Assert.Equal(mixed.Rest["leftBust"], saved.BuildRig().Rest["leftBust"]);
        s.Run("shape-body waist-curve .25 chest-curve 1");
        Assert.Same(mixed, s.Rig);
        s.Run("undo");
        Assert.Equal(before, s.Scene.Pack());

        s.Run("shape-body thigh-curve 1 hip-curve 0 hourglass .5");
        var legs = s.Scene.Design!.Body;
        Assert.Equal((.5f, .5f, 0f, 1f), (legs.ChestStrength, legs.WaistStrength, legs.HipStrength, legs.ThighStrength));
        Assert.Equal(1.05f, legs.SocketSpacing);
        Assert.True(s.Rig.Rest["leftUpperLeg"].X < soft.Rest["leftUpperLeg"].X);
        Assert.Equal(soft.Rest["leftBust"], s.Rig.Rest["leftBust"]);
        s.Run("shape-body hourglass 50%");
        Assert.False(s.Scene.Design!.Body.SplitCurves);
        Assert.Equal(Scene.HourglassFormat, Scene.Read(s.Scene.Pack()).Format);
        s.Run("shape-body hourglass 0");
        Assert.Equal(Scene.HipSpacingFormat, Scene.Read(s.Scene.Pack()).Format);
    }

    [Fact]
    public void HipAndThighCurvesCanBeUsedWithoutChangingTheChest()
    {
        var body = CharacterRecipe.Load(CharacterRecipe.FindPath("celeste")).Body;
        var baseline = VrmLoader.LoadBase(body);
        body.ThighCurve = 1;
        var thigh = VrmLoader.LoadBase(body);
        Assert.Equal(baseline.Rest["leftUpperLeg"], thigh.Rest["leftUpperLeg"]);
        Assert.Equal(BodyMetrics.Measure(baseline).BustPeakZ, BodyMetrics.Measure(thigh).BustPeakZ);
        float y = float.Lerp(baseline.Rest["leftUpperLeg"].Y, baseline.Rest["leftLowerLeg"].Y, .3f);
        float Width(Rig r) => r.Parts.Single(p => p.Name == "skin_body").Vertices
            .Where(v => Math.Abs(v.Y - y) < .02f).Max(v => v.X);
        Assert.True(Width(thigh) > Width(baseline) + .01f);
        body.HipCurve = 1;
        var hip = VrmLoader.LoadBase(body);
        Assert.True(hip.Rest["leftUpperLeg"].X > thigh.Rest["leftUpperLeg"].X);
        Assert.Equal(BodyMetrics.Measure(thigh).BustPeakZ, BodyMetrics.Measure(hip).BustPeakZ);
    }

    [Fact]
    public void InvalidChannelsCannotPartiallyApplyOrEnterAProject()
    {
        var s = new Session();
        s.Run("recipe nyx");
        var original = s.Rig;
        foreach (string edit in new[] { "hourglass 50% thigh-curve 101%", "chest-curve -1", "hip-curve 0 hipCurve 1", "waist-curve NaN" })
            Assert.Throws<InvalidOperationException>(() => s.Run("shape-body " + edit));
        Assert.Same(original, s.Rig);
        var scene = JsonNode.Parse(s.Scene.Pack())!;
        scene["Design"]!["Body"]!["WaistCurve"] = 1.2;
        Assert.Throws<InvalidDataException>(() => Scene.Read(scene.ToJsonString()));
        s.Run("recipe base-male-average");
        Assert.Throws<InvalidOperationException>(() => s.Run("shape-body chest-curve .5"));
    }
}
