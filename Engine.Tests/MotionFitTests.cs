namespace Studio.Tests;

public class MotionFitTests
{
    [Theory]
    [InlineData("celeste")]
    [InlineData("base-male-average")]
    public void CheckIsAnIndependentTakeWithPlantedFeetAndUndo(string recipe)
    {
        var s = new Session();
        s.Run("recipe " + recipe);
        s.Run("shape-body bend-support 100% twist-support 70% joint-volume 1");
        s.Run("pose relax");
        s.Run("key 0");
        string before = s.Scene.Pack();
        s.Run("motion-check");
        var scene = Scene.Read(s.Scene.Pack());
        Assert.Equal(Scene.MotionFitFormat, scene.Format);
        Assert.Equal("Motion check", scene.Clip);
        Assert.Equal(217, scene.Keys.Count);
        Assert.Equal(2, scene.ClipCount);
        Assert.Single(scene.OtherClips!.Single().Keys);
        Assert.Equal(.7f, scene.Design!.Body.TwistSupport, .0001f);
        var rig = scene.BuildRig();
        rig.Update(scene);
        var start = new Dictionary<string, M>(rig.World);
        var previous = new Dictionary<string, V>();
        var tracks = scene.Tracks();
        for (int f = 0; f <= scene.End; f++)
        {
            scene.Seek(f, tracks);
            rig.Stand(scene);
            foreach (var side in new[] { "left", "right" })
            {
                string foot = side + "Foot", knee = side + "LowerLeg";
                V position = rig.World[knee].Translation;
                if (previous.TryGetValue(knee, out V last))
                    Assert.True(V.Distance(position, last) < .15f, $"Knee jump at frame {f}");
                previous[knee] = position;
                if (f >= 88)
                {
                    Assert.InRange(V.Distance(start[foot].Translation, rig.World[foot].Translation), 0, .001f);
                    Assert.InRange(V.Distance(V.TransformNormal(V.UnitZ, start[foot]),
                        V.TransformNormal(V.UnitZ, rig.World[foot])), 0, .001f);
                }
                if (f == 176) Assert.True(rig.World[side + "Hand"].Translation.Y > rig.World["head"].Translation.Y);
            }
            if (f == 140) Assert.True(scene.Move("hips").Z < -.2f);
            if (f == 198) Assert.Equal(80, scene.Get("r/leftHand/x"));
            if (f == 210) Assert.Equal(-80, scene.Get("r/leftHand/x"));
        }
        s.Run("undo");
        Assert.Equal(before, s.Scene.Pack());
    }

    [Fact]
    public void InvalidCheckAndRemovingAttachedHelpersLeaveProjectIntact()
    {
        var s = new Session();
        s.Run("recipe celeste");
        s.Run("shape-body joint-volume 1");
        var scene = s.Scene;
        void Reject()
        {
            string before = scene.Pack();
            Assert.Throws<InvalidOperationException>(() => MotionCheck.Create(scene, s.Rig, () => Assert.Fail("Unexpected edit")));
            Assert.Equal(before, scene.Pack());
        }
        scene.Pending = true;
        Reject();
        scene.Pending = false;
        scene.Values["s/leftUpperLeg/x"] = 1.1f;
        Reject();
        scene.Values.Remove("s/leftUpperLeg/x");
        scene.Joints.Add(new("Attachment", "leftKneeVolume", V.Zero));
        var off = LegShape.Copy(scene.Design!, null, null);
        off.Body.JointVolume = 0;
        Assert.Throws<InvalidOperationException>(() =>
            LegShape.Refit(scene, s.Rig, off, () => Assert.Fail("Unexpected edit")));
        scene.Joints.Clear();
        s.Run("shape-body joint-volume 0");
        Assert.DoesNotContain(s.Rig.Base, j => j.HalfTurnOf != null);
        Assert.True(Scene.Read(s.Scene.Pack()).Format < Scene.MotionFitFormat);
    }

    [Fact]
    public void HalfAngleHelpersReduceRadiusLossAndExportToBothProfiles()
    {
        var s = new Session();
        s.Run("recipe celeste");
        var baseline = s.Rig;
        s.Run("shape-body joint-volume 1");
        var rig = s.Rig;
        var scene = s.Scene;
        scene.Key(0);
        foreach (string side in new[] { "left", "right" })
        {
            scene.Values["r/" + side + "LowerLeg/x"] = 90;
            scene.Values["r/" + side + "LowerArm/y"] = side == "left" ? -90 : 90;
        }
        scene.Key(24);
        baseline.Update(scene);
        rig.Update(scene);
        var skin = rig.Parts.Single(p => p.Name == "skin_body");
        var original = baseline.Parts.Single(p => p.Name == skin.Name);
        Assert.Equal(original.Vertices, skin.Vertices);
        var helpers = rig.Base.Where(j => j.HalfTurnOf != null).ToArray();
        Assert.Equal(4, helpers.Length);
        foreach (var joint in helpers)
        {
            int index = rig.Base.IndexOf(joint);
            Assert.Equal(MathF.Cos(MathF.PI / 8), joint.Turn(scene).W, .0001f);
            V pivot = rig.Rest[joint.Name];
            V posed = rig.World[joint.Name].Translation;
            Assert.Equal(baseline.World[joint.HalfTurnOf!].Translation, posed);
            var points = Enumerable.Range(0, skin.Weights.Length)
                .Where(k => skin.Bones[k] == index && skin.Weights[k] > .1f).Select(k => k / 4).ToArray();
            Assert.True(points.Length > 0, joint.Name);
            float Loss(Surface surface) => points.Average(i =>
                Math.Abs(V.Distance(surface.Vertices[i], pivot) - V.Distance(surface.World[i], posed)));
            Assert.True(Loss(skin) < Loss(original), $"{joint.Name} loss {Loss(original)} to {Loss(skin)}");
            foreach (int i in points)
                Assert.Equal(1, skin.Weights.AsSpan(i * 4, 4).ToArray().Sum(), .00001f);
        }
        foreach (var profile in new[] { ExportProfiles.Unreal, ExportProfiles.Unity })
        {
            var gltf = Mesh.GltfJson(Export.Glb(scene, rig, profile));
            var targets = gltf["animations"]![0]!["channels"]!.AsArray().Select(c => c!["target"]!);
            var rotations = targets.Where(t => t["path"]!.ToString() == "rotation")
                .Select(t => gltf["nodes"]![t["node"]!.GetValue<int>()]!["name"]!.ToString()).ToHashSet();
            foreach (var helper in helpers) Assert.Contains(helper.Name, rotations);
        }
    }
}
