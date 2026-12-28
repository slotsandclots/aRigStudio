namespace Studio.Tests;

[Trait("Category", "Slow")]
public class MirrorPoseTests
{
    [Theory]
    [InlineData("Mira", true)]
    [InlineData("Nova", false)]
    [InlineData("Aria", false)]
    [InlineData("Wren", false)]
    [InlineData("vesper", true)]
    public void LeftCopiesEverySupportedPairBeforeFirstUpdate(string model, bool fingers)
    {
        var rig = model == "vesper" ? CharacterBuilder.BuildByName(model) : new Rig(model);
        var scene = new Scene();
        Assert.True(MirrorPose.Available(rig));
        var parts = new List<string> { "Shoulder", "UpperArm", "LowerArm", "Hand", "UpperLeg", "LowerLeg", "Foot", "Toes" };
        if (fingers)
            foreach (string finger in Hands.Fingers)
                foreach (string segment in Hands.Segments) parts.Add(finger + segment);

        for (int i = 0; i < parts.Count; i++)
        {
            scene.Values[$"r/left{parts[i]}/x"] = i + 1;
            scene.Values[$"r/left{parts[i]}/y"] = -23;
            scene.Values[$"r/left{parts[i]}/z"] = 31;
            scene.Values[$"t/left{parts[i]}/x"] = .01f;
            scene.Values[$"t/left{parts[i]}/y"] = -.02f;
            scene.Values[$"t/left{parts[i]}/z"] = .03f;
        }
        var source = scene.Values.ToArray();
        MirrorPose.Apply(scene, rig, "left");
        foreach (var (key, value) in source) Assert.Equal(value, scene.Values[key]);
        for (int i = 0; i < parts.Count; i++)
        {
            Assert.Equal(new V(i + 1, 23, -31), scene.Vector($"r/right{parts[i]}/"));
            Assert.Equal(new V(-.01f, -.02f, .03f), scene.Move("right" + parts[i]));
        }
        Assert.Equal(source.Length * 2, scene.Values.Count);
    }

    [Fact]
    public void RightReflectsFittedLimbsInSpaceAndClearsMissingAxes()
    {
        var scene = new Scene { Model = "Empty", Joints = new Figure().Skeleton() };
        var rig = new Rig("Empty");
        rig.Update(scene);
        Assert.True(MirrorPose.Available(rig));
        scene.RaiseArm(false, 70, "rightUpperArm", "rightShoulder");
        scene.Values["r/rightLowerArm/y"] = 25;
        scene.Values["r/rightLowerArm/x"] = -17;
        scene.Values["t/rightHand/x"] = -.04f;
        scene.Values["r/rightUpperLeg/z"] = 12;
        scene.Values["r/rightLowerLeg/x"] = 40;
        scene.Values["r/leftUpperArm/y"] = 99;
        scene.Values["t/leftHand/z"] = .12f;
        scene.Values["r/leftFoot/x"] = 35;
        MirrorPose.Apply(scene, rig, "right");
        Assert.DoesNotContain("r/leftUpperArm/y", scene.Values.Keys);
        Assert.DoesNotContain("t/leftHand/z", scene.Values.Keys);
        Assert.DoesNotContain("r/leftFoot/x", scene.Values.Keys);
        rig.Update(scene);
        foreach (string part in new[] { "UpperArm", "LowerArm", "Hand", "LowerLeg", "Foot" })
        {
            var right = rig.World["right" + part].Translation;
            var left = rig.World["left" + part].Translation;
            Assert.True(V.Distance(left, new V(-right.X, right.Y, right.Z)) < .00001f, part);
        }
    }

    [Fact]
    public void SwapUsesBothOriginalSidesAndTwiceRestoresSparsePose()
    {
        var rig = new Rig("Mira");
        var scene = new Scene();
        scene.Values["r/leftThumbProximal/y"] = 18;
        scene.Values["r/rightThumbProximal/y"] = -47;
        scene.Values["t/rightToes/x"] = .05f;
        scene.Values["r/leftHand/z"] = 0;
        var original = scene.Values.ToDictionary();
        MirrorPose.Apply(scene, rig, "swap");
        Assert.Equal(47f, scene.Values["r/leftThumbProximal/y"]);
        Assert.Equal(-18f, scene.Values["r/rightThumbProximal/y"]);
        Assert.Equal(-.05f, scene.Values["t/leftToes/x"]);
        Assert.DoesNotContain("t/rightToes/x", scene.Values.Keys);
        Assert.Contains("r/rightHand/z", scene.Values.Keys);
        MirrorPose.Apply(scene, rig, "swap");
        Assert.Equal(original.Count, scene.Values.Count);
        foreach (var (key, value) in original) Assert.Equal(value, scene.Values[key]);
    }

    [Fact]
    public void OnlyCompleteLimbPairsChangeAndRecordedPosesStayIntact()
    {
        var scene = new Scene { Model = "Empty", Playhead = 12 };
        var rig = new Rig("Empty");
        Assert.False(MirrorPose.Available(rig));
        foreach (string name in new[] { "leftEye", "rightEye", "leftHair", "rightHair", "leftHand", "leftUpperArm" })
            scene.Joints.Add(new Joint(name, "", V.Zero));
        var prop = Prop.Primitive("Cube");
        prop.Id = "rightUpperArm"; // A prop in rig.World cannot complete a bone pair.
        scene.Props.Add(prop);
        scene.Values["r/leftUpperArm/y"] = 18;
        scene.Values[$"t/{prop.Id}/x"] = .2f;
        rig.Update(scene);
        Assert.False(MirrorPose.Available(rig));
        var unpaired = scene.Pack();
        MirrorPose.Apply(scene, rig, "swap");
        Assert.Equal(unpaired, scene.Pack());
        scene.Joints.Add(new Joint("rightHand", "", V.Zero));
        rig.Update(scene);
        Assert.True(MirrorPose.Available(rig));
        foreach (string key in new[] { "r/leftEye/y", "t/rightHair/x", "r/head/z",
            "s/leftHand/x", "hips", "f/ALL_Joy", "r/leftHand/z" })
            scene.Values[key] = .5f;
        scene.PhysicsOwned = ["rightHair"];
        scene.Key(12);
        var before = scene.Pack();
        MirrorPose.Apply(scene, rig, "left");
        Assert.Equal(-.5f, scene.Values["r/rightHand/z"]);
        scene.Values.Remove("r/rightHand/z");
        Assert.Equal(before, scene.Pack());
    }

    [Fact]
    public void InvalidDirectionFailsBeforeEditing()
    {
        var scene = new Scene();
        scene.Values["r/leftHand/x"] = 10;
        var rig = new Rig("Mira");
        var before = scene.Pack();
        Assert.Throws<ArgumentException>(() => MirrorPose.Apply(scene, rig, "both"));
        Assert.Equal(before, scene.Pack());
    }
}
