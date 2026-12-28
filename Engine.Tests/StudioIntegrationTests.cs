namespace Studio.Tests;

public class StudioIntegrationTests
{
    [Fact]
    public void PresetsAndIndividualEditsRoundTripAndUndoTogether()
    {
        var s = new Session();
        s.Run("recipe vesper");
        s.Run("shape-body upper-arm 1.1 shoulder-blend 0.6 hip-spacing 1.15 thigh-curve 0.5");
        var before = s.Scene.Pack();
        s.Run("shape-body forearm 1.05 chest-curve 0.8 preset tall-slender");
        var copy = Scene.Read(s.Scene.Pack());
        var body = copy.Design!.Body;
        Assert.Equal(1, body.HipSpacing);
        Assert.Equal(1, body.UpperArmLength);
        Assert.Equal(0, body.ShoulderBlend);
        Assert.Equal(1.05f, body.ForearmLength);
        Assert.Equal(.8f, body.ChestStrength);
        Assert.Equal(0, body.ThighStrength);
        var rebuilt = copy.BuildRig();
        foreach (var side in new[] { "left", "right" })
        {
            Assert.Contains(rebuilt.Colliders, c => c.Bone == side + "Bust" && c.Radius > 0);
            Assert.Contains(copy.Colliders!, c => c.Bone == side + "UpperLeg" && c.IsCapsule);
        }
        s.Run("undo");
        Assert.Equal(before, s.Scene.Pack());
    }

    [Fact]
    public void PartialEditsRetainUnrelatedAdjustmentsAndCustomCapsules()
    {
        var s = new Session();
        s.Run("recipe vesper");
        var thigh = s.Rig.Colliders.Single(c => c.Bone == "leftUpperLeg");
        var custom = new SpringCollider { Bone = thigh.Bone, Offset = thigh.Offset,
            Tail = thigh.Tail + V.UnitZ * .01f, Radius = thigh.Radius };
        s.Scene.Colliders!.Add(custom);
        s.Scene.Values["chest"] = 1.04f;
        s.Scene.Values["waist"] = 1.07f;
        s.Run("shape-body waist 0.93 hip-curve 0.5 arms 1.1");
        Assert.Equal(1.04f, s.Scene.Values["chest"]);
        Assert.False(s.Scene.Values.ContainsKey("waist"));
        Assert.Contains(custom, s.Scene.Colliders!);
        var state = s.Scene.Pack();
        Assert.Throws<InvalidOperationException>(() => s.Run("shape-body arms 1 arm-thickness 1.2"));
        Assert.Equal(state, s.Scene.Pack());
    }

    [Fact]
    public void MissingCustomBaseCannotSilentlyChangeTheModel()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".vrm");
        var error = Assert.Throws<FileNotFoundException>(() => VrmLoader.FindBaseVrm(path));
        Assert.Equal(path, error.FileName);
    }
}
