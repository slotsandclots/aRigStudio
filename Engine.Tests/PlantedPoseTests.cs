using System.Text.Json;

namespace Studio.Tests;

[Trait("Category", "Slow")]
public class PlantedPoseTests
{
    const float Tolerance = .001f;

    static void Near(V expected, V actual, string what) =>
        Assert.True(V.Distance(expected, actual) < Tolerance, $"{what}: expected {expected}, got {actual}");

    static void CheckLowering(Scene scene, Rig rig, float metres)
    {
        rig.Update(scene);
        var before = new Dictionary<string, M>(rig.World);
        var keys = JsonSerializer.Serialize(scene.Keys);
        int frame = scene.Playhead;

        PlantedPose.Lower(scene, rig, metres);
        rig.Update(scene);

        Assert.Equal(keys, JsonSerializer.Serialize(scene.Keys));
        Assert.Equal(frame, scene.Playhead);
        V drop = V.UnitY * metres;
        Near(before["hips"].Translation - drop, rig.World["hips"].Translation, "hips");
        V forward = V.TransformNormal(V.UnitZ, before["root"]);
        foreach (string side in new[] { "left", "right" })
        {
            string thigh = side + "UpperLeg", shin = side + "LowerLeg", foot = side + "Foot";
            V hip = rig.World[thigh].Translation, knee = rig.World[shin].Translation;
            V ankle = rig.World[foot].Translation;
            Near(before[thigh].Translation - drop, hip, thigh);
            Near(before[foot].Translation, ankle, foot);
            foreach (V axis in new[] { V.UnitX, V.UnitY, V.UnitZ })
                Near(V.TransformNormal(axis, before[foot]), V.TransformNormal(axis, rig.World[foot]), foot + " orientation");

            // Check the bend relative to the hip-to-ankle line, even with the character turned.
            V leg = V.Normalize(ankle - hip);
            V bend = knee - hip - leg * V.Dot(knee - hip, leg);
            Assert.True(V.Dot(bend, forward) > 0, $"{side} knee did not bend forward");
            Assert.Equal(V.Distance(before[thigh].Translation, before[shin].Translation), V.Distance(hip, knee), Tolerance);
            Assert.Equal(V.Distance(before[shin].Translation, before[foot].Translation), V.Distance(knee, ankle), Tolerance);
        }
    }

    [Theory]
    [InlineData("Mira", .01f)]
    [InlineData("Nova", .20f)]
    [InlineData("Aria", .08f)]
    [InlineData("Wren", .12f)]
    public void LowerFromRestPreservesBothFeetAndLegLengths(string model, float metres) =>
        CheckLowering(new Scene { Model = model }, new Rig(model), metres);

    [Fact]
    public void FittedFigureCanLowerAgainFromATurnedKeyedPose()
    {
        var figure = Figure.Iris;
        var body = figure.Create();
        var scene = new Scene { Model = "Empty", Joints = figure.Skeleton(), Props = [body] };
        var rig = new Rig(scene.Model);
        rig.Update(scene);
        body.Skin = figure.Bind(body, rig);
        scene.Key(0);
        scene.Values["r/root/y"] = 125;
        scene.Values["t/root/x"] = .6f;
        scene.Values["r/leftUpperLeg/x"] = -18;
        scene.Values["r/leftLowerLeg/x"] = 24;
        scene.Values["r/rightUpperLeg/z"] = -9;
        scene.Values["r/leftFoot/y"] = 17;
        scene.Values["r/rightFoot/z"] = -8;
        scene.Values["r/rightFoot/x"] = 12;
        scene.Values["r/head/y"] = -15;
        scene.Key(24);
        scene.Seek(24);

        CheckLowering(scene, rig, .06f);
        CheckLowering(scene, rig, .04f);
        Assert.Equal(-15f, scene.Get("r/head/y"));
    }

    static void RejectWithoutEdits<T>(Scene scene, float metres) where T : Exception
    {
        var rig = new Rig(scene.Model);
        rig.Update(scene);
        var before = scene.Pack();
        Assert.Throws<T>(() => PlantedPose.Lower(scene, rig, metres));
        rig.Update(scene);
        Assert.Equal(before, scene.Pack());
    }

    [Theory]
    [InlineData(-.1f)]
    [InlineData(0f)]
    [InlineData(.0099f)]
    [InlineData(.2001f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void InvalidDistanceLeavesPoseAndKeysUntouched(float metres)
    {
        var scene = new Scene { Model = "Empty", Joints = Figure.Iris.Skeleton() };
        scene.Values["t/hips/y"] = .02f;
        scene.Key(0);
        RejectWithoutEdits<ArgumentOutOfRangeException>(scene, metres);
    }

    [Fact]
    public void MissingFootLeavesTheOtherLegUntouched()
    {
        var scene = new Scene { Model = "Empty", Joints = Figure.Iris.Skeleton() };
        scene.Joints.RemoveAll(j => j.Name == "rightFoot");
        RejectWithoutEdits<InvalidOperationException>(scene, .05f);
    }

    [Fact]
    public void OneUnreachableFootPreventsAnyPoseChange()
    {
        var scene = new Scene { Model = "Empty", Joints = Figure.Iris.Skeleton() };
        // The raised right leg is nearly straight. Lowering its hip would require stretching it.
        scene.Values["r/rightUpperLeg/x"] = -110;
        scene.Key(0);
        RejectWithoutEdits<InvalidOperationException>(scene, .1f);
    }

    static (Scene scene, Rig rig) KneeBendClip(int first, bool turnFeet = false)
    {
        var scene = new Scene { Model = "Empty", Joints = Figure.Iris.Skeleton(), End = 48 };
        var rig = new Rig(scene.Model);
        scene.Values["r/leftFoot/y"] = 12;
        scene.Values["r/rightFoot/y"] = -9;
        scene.Key(first);
        rig.Update(scene);
        PlantedPose.Lower(scene, rig, .12f);
        rig.Update(scene);
        scene.Values["r/leftUpperArm/z"] = 45;
        scene.Values["r/head/y"] = -18;
        if (turnFeet)
        {
            // Correct orientation even when the ankles are already in the right place.
            scene.Values["r/leftFoot/x"] = scene.Get("r/leftFoot/x") + 15;
            scene.Values["r/rightFoot/z"] = scene.Get("r/rightFoot/z") - 10;
        }
        scene.Key(first + 12);
        scene.Seek(first);
        scene.Key(first + 24);
        // Start the command between keys, where the interpolated feet have drifted.
        scene.Seek(first + 6);
        rig.Update(scene);
        return (scene, rig);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(5, true)]
    public void HoldPlantsBothFeetOnEveryFrameAndPreservesTheRestOfTheMotion(int first, bool turnFeet)
    {
        var (scene, rig) = KneeBendClip(first, turnFeet);
        string before = scene.Pack();
        var original = Scene.Read(before);
        var reference = new Rig(original.Model);
        original.Seek(first);
        reference.Update(original);
        var feet = new[] { "leftFoot", "rightFoot" }.ToDictionary(id => id, id => reference.World[id]);
        foreach (var (id, target) in feet)
            Assert.True(V.Distance(target.Translation, rig.World[id].Translation) > Tolerance,
                $"The source clip must have visible drift at {id} before baking");

        int undoRecords = 0;
        PlantedPose.Hold(scene, rig, () =>
        {
            Assert.Equal(before, scene.Pack());
            undoRecords++;
        });
        rig.Update(scene);
        Assert.Equal(1, undoRecords);
        Assert.Equal(first + 6, scene.Playhead);
        foreach (var (id, target) in feet)
            Near(target.Translation, rig.World[id].Translation, $"{id} at the current frame");
        Assert.Equal(original.End, scene.End);
        Assert.Equal(Enumerable.Range(first, 25), scene.Keys.Keys);

        for (int frame = first; frame <= first + 24; frame++)
        {
            original.Seek(frame);
            reference.Update(original);
            scene.Seek(frame);
            rig.Update(scene);
            foreach (var (id, target) in feet)
            {
                var actual = rig.World[id];
                Near(target.Translation, actual.Translation, $"{id} position at frame {frame}");
                foreach (var axis in new[] { V.UnitX, V.UnitY, V.UnitZ })
                    Near(V.TransformNormal(axis, target), V.TransformNormal(axis, actual), $"{id} orientation at frame {frame}");
            }
            Near(reference.World["hips"].Translation, rig.World["hips"].Translation, $"hips at frame {frame}");
            Near(reference.World["leftHand"].Translation, rig.World["leftHand"].Translation, $"arm at frame {frame}");
            Assert.Equal(original.Get("r/head/y"), scene.Get("r/head/y"), Tolerance);
        }
    }

    [Fact]
    public void HoldRejectsAnUnreachableFinalFrameWithoutPartialKeysOrUndo()
    {
        var (scene, rig) = KneeBendClip(0);
        // Keep the entire bend reachable through frame 24, then jump three metres.
        scene.Seek(24);
        scene.Values["t/hips/x"] = 3;
        scene.Key(25);
        scene.Seek(6);
        rig.Update(scene);
        string before = scene.Pack();
        int undoRecords = 0;

        Assert.Throws<InvalidOperationException>(() => PlantedPose.Hold(scene, rig, () => undoRecords++));

        Assert.Equal(0, undoRecords);
        Assert.Equal(before, scene.Pack());
    }
}
