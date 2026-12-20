namespace Studio.Tests;

// Collarbone joints on the fitted figure and the shared arm lift (plan M5): raising an arm
// carries the top of the shoulder up with it instead of leaving it to sink.
public class CollarboneTests
{
    static (Scene scene, Rig rig, Prop mesh, Figure plan) Fitted()
    {
        var plan = new Figure();
        var mesh = plan.Create();
        var scene = new Scene { Model = "Empty", Props = [mesh], Joints = plan.Skeleton() };
        var rig = new Rig("Empty");
        rig.Update(scene);
        mesh.Skin = plan.Bind(mesh, rig);
        rig.Update(scene);
        return (scene, rig, mesh, plan);
    }

    [Fact]
    public void TheFigureHasACollarboneBetweenChestAndEachArm()
    {
        var joints = new Figure().Skeleton();
        Assert.Equal(20, joints.Count);
        foreach (string side in new[] { "left", "right" })
        {
            Assert.Equal("chest", joints.Single(j => j.Name == side + "Shoulder").Parent);
            Assert.Equal(side + "Shoulder", joints.Single(j => j.Name == side + "UpperArm").Parent);
        }
        // The arm joint itself has not moved, so arms still hinge where they did.
        var (_, rig, _, plan) = Fitted();
        Assert.Equal(plan.Span * plan.Scale, rig.World["leftUpperArm"].Translation.X, .0001f);
        Assert.Equal((plan.Bust - .018f) * plan.Scale, rig.World["leftUpperArm"].Translation.Y, .0001f);
        Assert.Equal(-rig.World["leftShoulder"].Translation.X, rig.World["rightShoulder"].Translation.X, .0001f);
        // Engines get their own names for it.
        var names = Mesh.GltfJson(Export.Glb(Fitted().scene, rig, ExportProfiles.Unreal))["nodes"]!.AsArray().Select(n => n!["name"]!.ToString()).ToArray();
        Assert.Contains("clavicle_l", names);
        Assert.Contains("clavicle_r", names);
    }

    [Fact]
    public void TurningACollarboneLiftsThatShoulderAndNothingElse()
    {
        var (scene, rig, mesh, plan) = Fitted();
        var rest = rig.Posed[mesh.Id].ToArray();
        scene.Values["r/leftShoulder/z"] = 30;
        rig.Update(scene);
        var posed = rig.Posed[mesh.Id];
        float armX = plan.Span * plan.Scale, armY = (plan.Bust - .018f) * plan.Scale, neck = (plan.Bust + .12f) * plan.Scale;
        int cap = 0;
        for (int i = 0; i < rest.Length; i++)
        {
            var v = rest[i];
            float moved = V.Distance(v, posed[i]);
            // The top of the left shoulder rises by centimetres.
            if (Math.Abs(v.X - armX) < .02f && v.Y > armY + .02f && v.Y < armY + .08f) { cap++; Assert.True(posed[i].Y > v.Y + .03f, $"Shoulder top at {v} only moved to {posed[i]}"); }
            // The head, the other side, the belly and the legs stay where they are.
            if (v.Y > neck || v.X < -.02f || v.Y < (plan.Hip + .1f) * plan.Scale) Assert.True(moved < .0005f, $"{v} moved {moved}");
        }
        Assert.True(cap > 10);
        // The breastbone barely moves: the collarbone's pull fades out toward the middle.
        Assert.All(Enumerable.Range(0, rest.Length).Where(i => Math.Abs(rest[i].X) < .015f), i => Assert.True(V.Distance(rest[i], posed[i]) < .004f));
    }

    [Theory]
    [InlineData(true, 90f, 30f, 60f)]      // straight up: the collarbone gives all it has
    [InlineData(true, 40f, 14f, 26f)]      // part way: about a third
    [InlineData(true, -70f, 0f, -70f)]     // lowering is the arm alone
    [InlineData(false, 90f, -30f, -60f)]   // the right side mirrors the left
    [InlineData(true, 400f, 30f, 150f)]    // out-of-range lifts are capped at 180
    public void ARaisedArmSharesTheLiftWithTheCollarbone(bool left, float degrees, float shoulder, float arm)
    {
        var scene = new Scene { Model = "Empty" };
        string side = left ? "left" : "right";
        scene.Values[$"r/{side}UpperArm/x"] = 20;   // an earlier turn of the arm is replaced, not added to
        scene.RaiseArm(left, degrees, true);
        Assert.Equal(shoulder, scene.Get($"r/{side}Shoulder/z"), .001f);
        Assert.Equal(arm, scene.Get($"r/{side}UpperArm/z"), .001f);
        Assert.Equal(0, scene.Get($"r/{side}UpperArm/x"));
        // Without a collarbone joint the arm does it all.
        scene.RaiseArm(left, 90, false);
        Assert.Equal(left ? 90 : -90, scene.Get($"r/{side}UpperArm/z"));
        Assert.False(scene.Values.ContainsKey($"r/{side}Shoulder/z"));
    }

    [Fact]
    public void AnArmRaisedOverheadKeepsItsShoulder()
    {
        var (scene, rig, mesh, plan) = Fitted();
        var rest = rig.Posed[mesh.Id].ToArray();
        float armX = plan.Span * plan.Scale, armY = (plan.Bust - .018f) * plan.Scale;
        var top = Enumerable.Range(0, rest.Length).Where(i => Math.Abs(rest[i].X - armX) < .03f && rest[i].Y > armY + .02f).ToArray();
        float Height() => top.Average(i => rig.Posed[mesh.Id][i].Y);
        float before = Height();
        // The arm alone: the top of the shoulder swings inward and ends up no higher than it started.
        scene.Values["r/leftUpperArm/z"] = 90;
        rig.Update(scene);
        float alone = Height() - before;
        // With the shared lift it rises with the arm.
        scene.RaiseArm(true, 90, true);
        rig.Update(scene);
        float shared = Height() - before;
        Assert.True(shared > alone + .03f && shared > .04f, $"Shoulder top rose {shared} with the shared lift and {alone} without");
        // And the surface around it holds together.
        var posed = rig.Posed[mesh.Id];
        int doubled = 0;
        foreach (var face in mesh.Faces)
            for (int i = 0; i < face.Length; i++)
            {
                int a = face[i], b = face[(i + 1) % face.Length];
                float was = V.Distance(rest[a], rest[b]);
                if (was > .001f && V.Distance(posed[a], posed[b]) > 2 * was) doubled++;
            }
        Assert.True(doubled <= 12, doubled + " edges doubled in length");
    }

    [Fact]
    public void TheNoMouseModeCanRaiseAnArm()
    {
        string folder = Path.Combine(Path.GetTempPath(), "arig-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var session = new Session { Folder = folder };
            session.Run("figure");
            session.Run("fit");
            session.Run("raise left 90");
            Assert.Equal(30, session.Scene.Get("r/leftShoulder/z"));
            Assert.Equal(60, session.Scene.Get("r/leftUpperArm/z"));
            session.Run("raise RIGHT -40");
            Assert.Equal(40, session.Scene.Get("r/rightUpperArm/z"));
            session.Run("undo");
            Assert.Equal(0, session.Scene.Get("r/rightUpperArm/z"));
            Assert.Throws<InvalidOperationException>(() => session.Run("raise both 90"));
            Assert.Throws<InvalidOperationException>(() => session.Run("raise left"));
            // The starters have collarbones too, so the same instruction works on them.
            session.Run("new Mira");
            session.Run("raise left 90");
            Assert.Equal(30, session.Scene.Get("r/leftShoulder/z"));
        }
        finally { Directory.Delete(folder, true); }
    }
}
