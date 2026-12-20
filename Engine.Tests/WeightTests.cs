using System.Runtime.InteropServices;
namespace Studio.Tests;

// Skin points that follow up to four joints (plan M2), and projects saved when they followed two.
public class WeightTests
{
    static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    // Three joints in a row with a small plane, so weights can be set by hand.
    static (Scene scene, Prop mesh, Rig rig) Strip()
    {
        var scene = new Scene { Model = "Empty" };
        scene.Joints.Add(new("One", "", default));
        scene.Joints.Add(new("Two", "One", new(0, .2f, 0)));
        scene.Joints.Add(new("Three", "Two", new(0, .2f, 0)));
        scene.Joints.Add(new("Four", "Three", new(0, .2f, 0)));
        var mesh = Prop.Primitive("Plane");
        scene.Props.Add(mesh);
        var rig = new Rig("Empty");
        rig.Update(scene);
        mesh.Skin = Skin.Bind(mesh, rig);
        rig.Update(scene);
        return (scene, mesh, rig);
    }

    static T[] Accessor<T>(byte[] glb, JsonNode gltf, int index) where T : struct
    {
        var a = gltf["accessors"]![index]!;
        var view = gltf["bufferViews"]![a["bufferView"]!.GetValue<int>()]!;
        int start = 28 + BitConverter.ToInt32(glb, 12) + view["byteOffset"]!.GetValue<int>();
        return MemoryMarshal.Cast<byte, T>(glb.AsSpan(start, view["byteLength"]!.GetValue<int>())).ToArray();
    }

    [Fact]
    public void ProjectFromBeforeFourJointSkinningOpensAndBendsTheSame()
    {
        // Saved by the editor as it was before this change (Format 1, two joints per point).
        string old = Fixture("format1-bound.arig");
        Assert.Contains("\"Format\":1", old);
        var scene = Scene.Read(old);
        Assert.Equal(Scene.StandardFormat, scene.Format);
        var mesh = scene.Props[0];
        Assert.All(mesh.Skin!.Weights, w => Assert.True(w.TwoJoints && w.Valid(2)));
        // The same weights the old file held, read straight from its text.
        var stored = JsonNode.Parse(old)!["Props"]![0]!["Skin"]!["Weights"]!.AsArray();
        Assert.Equal(stored.Count, mesh.Skin.Weights.Count);
        for (int i = 0; i < stored.Count; i++)
            Assert.Equal(new Influence(stored[i]!["A"]!.GetValue<int>(), stored[i]!["B"]!.GetValue<int>(), stored[i]!["Blend"]!.GetValue<float>()), mesh.Skin.Weights[i]);
        // Saving it again keeps every weight as the old file wrote it, with no new fields.
        string saved = scene.Pack();
        Assert.Contains("\"Format\":2", saved);
        Assert.Equal(stored.ToJsonString(), JsonNode.Parse(saved)!["Props"]![0]!["Skin"]!["Weights"]!.ToJsonString());
        Assert.Equal(saved, Scene.Read(saved).Pack());
        // It bends as two-joint skins always did: a straight blend of the two joints' movement.
        var rig = new Rig("Empty");
        scene.Seek(24);
        rig.Update(scene);
        M Move(int k) => mesh.Skin.Inverse[k] * rig.World[mesh.Skin.Names[k]];
        for (int i = 0; i < mesh.Points.Count; i++)
        {
            var w = mesh.Skin.Weights[i];
            Assert.Equal(V.Transform(mesh.Points[i], M.Lerp(Move(w.A), Move(w.B), w.Blend)), rig.Posed[mesh.Id][i]);
        }
        Assert.True(V.Distance(mesh.Points[^1], rig.Posed[mesh.Id][^1]) > .05f);
    }

    [Fact]
    public void FourJointWeightsSurviveSavingAndTwoJointOnesStayCompact()
    {
        var (scene, mesh, _) = Strip();
        Assert.DoesNotContain("WeightC", scene.Pack());
        mesh.Skin!.Weights[0] = new(0, 1, .3f, 2, .2f, 3, .1f);
        mesh.Skin.Weights[1] = new(1, 2, .25f, 3, .25f);
        var read = Scene.Read(scene.Pack());
        Assert.Equal(mesh.Skin.Weights, read.Props[0].Skin!.Weights);
        Assert.Equal(.4f, read.Props[0].Skin!.Weights[0].WeightA, .0001f);
        Assert.Equal(scene.Pack(), read.Pack());
    }

    [Theory]
    [InlineData(0, 1, .6f, 2, .3f, 3, .2f)]   // shares add up to more than 1
    [InlineData(0, 1, .2f, 9, .1f, 0, 0f)]    // third joint does not exist
    [InlineData(0, 1, .2f, 0, 0f, -1, 0f)]    // fourth joint does not exist
    [InlineData(0, 1, .2f, 2, -.1f, 0, 0f)]   // negative share
    [InlineData(0, 1, float.NaN, 0, 0f, 0, 0f)]
    public void BrokenWeightsAreRejected(int a, int b, float blend, int c, float wc, int d, float wd)
    {
        var (scene, mesh, _) = Strip();
        mesh.Skin!.Weights[0] = new(a, b, blend, c, wc, d, wd);
        Assert.Throws<InvalidDataException>(() => mesh.Check());
        if (!float.IsNaN(blend)) Assert.Throws<InvalidDataException>(() => Scene.Read(scene.Pack()));
    }

    [Fact]
    public void APointFollowsAllFourJointsByTheirShare()
    {
        var (scene, mesh, rig) = Strip();
        var weight = new Influence(0, 1, .3f, 2, .2f, 3, .1f);
        for (int i = 0; i < mesh.Points.Count; i++) mesh.Skin!.Weights[i] = weight;
        rig.Update(scene);
        Assert.All(rig.Posed[mesh.Id].Zip(mesh.Points), v => Assert.True(V.Distance(v.First, v.Second) < 1e-6f, "The rest pose moved"));
        // Slide each joint a different way; the point moves by the shares of those slides.
        string[] names = ["One", "Two", "Three", "Four"];
        V[] slides = [new(.1f, 0, 0), new(0, .1f, 0), new(0, 0, .1f), new(-.2f, 0, 0)];
        // Joints are chained, so a child also inherits its parents' slides.
        V[] total = new V[4];
        for (int k = 0; k < 4; k++)
        {
            scene.Values["t/" + names[k] + "/x"] = slides[k].X; scene.Values["t/" + names[k] + "/y"] = slides[k].Y; scene.Values["t/" + names[k] + "/z"] = slides[k].Z;
            total[k] = (k > 0 ? total[k - 1] : default) + slides[k];
        }
        rig.Update(scene);
        V expected = total[0] * .4f + total[1] * .3f + total[2] * .2f + total[3] * .1f;
        for (int i = 0; i < mesh.Points.Count; i++)
            Assert.True(V.Distance(mesh.Points[i] + expected, rig.Posed[mesh.Id][i]) < 1e-5f, "Point " + i + " did not follow its four joints");
    }

    [Fact]
    public void ExportWritesUpToFourJointsPerPoint()
    {
        var (scene, mesh, rig) = Strip();
        mesh.Smooth = true;
        mesh.Skin!.Weights[0] = new(0, 1, .3f, 2, .2f, 3, .1f);
        mesh.Skin.Weights[1] = new(2, 2, .5f);              // the same joint twice
        mesh.Skin.Weights[2] = new(1, 3, 1);                // all on the second slot
        mesh.Skin.Weights[3] = new(3, 0, 0, 1, .25f);       // first and third slot only
        rig.Update(scene);
        byte[] glb = Export.Glb(scene, rig);
        var gltf = Mesh.GltfJson(glb);
        var attributes = gltf["meshes"]![0]!["primitives"]![0]!["attributes"]!;
        var joints = Accessor<ushort>(glb, gltf, attributes["JOINTS_0"]!.GetValue<int>());
        var weights = Accessor<float>(glb, gltf, attributes["WEIGHTS_0"]!.GetValue<int>());
        Assert.Equal(16, joints.Length);
        Assert.Equal(16, weights.Length);
        Assert.Equal(new ushort[] { 0, 1, 2, 3 }, joints[..4]);
        Assert.Equal(new[] { .4f, .3f, .2f, .1f }, weights[..4].Select(w => MathF.Round(w, 4)));
        Assert.Equal(new ushort[] { 2, 0, 0, 0 }, joints[4..8]);
        Assert.Equal(new float[] { 1, 0, 0, 0 }, weights[4..8]);
        Assert.Equal(new ushort[] { 3, 0, 0, 0 }, joints[8..12]);
        Assert.Equal(new float[] { 1, 0, 0, 0 }, weights[8..12]);
        Assert.Equal(new ushort[] { 3, 1, 0, 0 }, joints[12..16]);
        Assert.Equal(new[] { .75f, .25f, 0, 0 }, weights[12..16]);
        Check(joints, weights);
        // The same on a flat-shaded mesh, which writes its points face by face.
        mesh.Smooth = false;
        glb = Export.Glb(scene, rig);
        gltf = Mesh.GltfJson(glb);
        attributes = gltf["meshes"]![0]!["primitives"]![0]!["attributes"]!;
        Check(Accessor<ushort>(glb, gltf, attributes["JOINTS_0"]!.GetValue<int>()), Accessor<float>(glb, gltf, attributes["WEIGHTS_0"]!.GetValue<int>()));
        // Shares a hand-edited project may hold: a hair over 1 in total, and a leftover too small to matter.
        mesh.Skin.Weights[0] = new(0, 1, .5f, 2, .30005f, 3, .20005f);
        mesh.Skin.Weights[1] = new(0, 1, .5f, 2, .3f, 3, .19999997f);
        Scene.Read(scene.Pack());
        glb = Export.Glb(scene, rig);
        gltf = Mesh.GltfJson(glb);
        attributes = gltf["meshes"]![0]!["primitives"]![0]!["attributes"]!;
        weights = Accessor<float>(glb, gltf, attributes["WEIGHTS_0"]!.GetValue<int>());
        Check(Accessor<ushort>(glb, gltf, attributes["JOINTS_0"]!.GetValue<int>()), weights);
        Assert.Equal(0, weights[7]);
    }

    // What every engine expects: shares add up to 1 strongest first, an unused slot names joint 0, no joint twice.
    static void Check(ushort[] joints, float[] weights)
    {
        for (int i = 0; i < 4; i++)
        {
            Assert.Equal(1, weights[(i * 4)..(i * 4 + 4)].Sum(), .000001f);
            for (int k = 1; k < 4; k++) Assert.True(weights[i * 4 + k] <= weights[i * 4 + k - 1], "Weights are not strongest first");
            var used = Enumerable.Range(i * 4, 4).Where(k => weights[k] > 0).Select(k => joints[k]).ToArray();
            Assert.Equal(used.Length, used.Distinct().Count());
            Assert.All(Enumerable.Range(i * 4, 4).Where(k => weights[k] == 0), k => Assert.Equal(0, joints[k]));
        }
    }

    [Fact]
    public void SubdividingKeepsMoreThanTwoJointsWhereNeighboursDiffer()
    {
        var (scene, mesh, rig) = Strip();
        // Each corner of the plane follows a different joint, so the new centre point sits between four.
        for (int i = 0; i < 4; i++) mesh.Skin!.Weights[i] = new(i, i, 0);
        mesh.Subdivide();
        mesh.Check();
        Assert.Equal(mesh.Points.Count, mesh.Skin!.Weights.Count);
        Assert.All(mesh.Skin.Weights, w => Assert.True(w.Valid(4)));
        Assert.Contains(mesh.Skin.Weights, w => w.Shares().Count(s => s.Weight > 0) == 4);
        foreach (var w in mesh.Skin.Weights) Assert.Equal(1, w.Shares().Sum(s => s.Weight), .0001f);
        rig.Update(scene);
        Scene.Read(scene.Pack());
    }

    [Fact]
    public void FromKeepsTheFourStrongestAndRescales()
    {
        var w = Influence.From(new Dictionary<int, float> { [5] = 1, [6] = 4, [7] = 2, [8] = 3, [9] = .5f });
        Assert.Equal((6, 8, 7, 5), (w.A, w.B, w.C, w.D));
        Assert.Equal(.4f, w.WeightA, .0001f);
        Assert.Equal(.3f, w.Blend, .0001f);
        Assert.Equal(.2f, w.WeightC, .0001f);
        Assert.Equal(.1f, w.WeightD, .0001f);
        Assert.Equal(new Influence(3, 3, 0), Influence.From(new Dictionary<int, float> { [3] = 2 }));
        Assert.Equal(new Influence(1, 2, .25f), Influence.From(new Dictionary<int, float> { [1] = 3, [2] = 1 }));
        Assert.Throws<InvalidDataException>(() => Influence.From(new Dictionary<int, float>()));
    }

    [Fact]
    public void AShareStopsWhereTheOthersLeaveNoRoom()
    {
        var w = new Influence(0, 1, .3f, 2, .2f, 3, .1f);
        Assert.Equal(new Influence(0, 1, .5f, 2, .2f, 3, .1f), w.WithShare(1, .5f));
        // Asking for more than is free stops at the limit and leaves the other joints alone,
        // so dragging a slider too far and back loses nothing.
        var full = w.WithShare(1, 1);
        Assert.Equal(new Influence(0, 1, .7f, 2, .2f, 3, .1f), full);
        Assert.Equal(0, full.WeightA);
        Assert.False(new Skin { Names = ["a", "b", "c", "d"], Weights = [full] }.Uses("a"));
        Assert.Equal(w, full.WithShare(1, .3f));
        Assert.Equal(.5f, w.Room(3), .0001f);
        Assert.Equal(0, w.WithShare(2, -5).WeightC);
        Assert.Equal(0, w.WithShare(2, float.NaN).WeightC);
        Assert.Throws<ArgumentOutOfRangeException>(() => w.WithShare(0, .5f));
        Assert.Throws<ArgumentOutOfRangeException>(() => w.WithShare(4, .5f));
        // A joint that fills two slots counts once in the mix.
        Assert.Equal(new Dictionary<int, float> { [2] = 1 }, new Influence(2, 2, .5f).ToMix());
    }

    [Fact]
    public void ExtrudingCopiesAFourJointWeightAndAnUnusedSlotDoesNotBlockRemovingAJoint()
    {
        var (_, mesh, _) = Strip();
        var skin = mesh.Skin!;
        for (int i = 0; i < 4; i++) skin.Weights[i] = new(0, 1, .3f, 2, .2f, 3, .1f);
        mesh.Extrude(0, .1f);
        mesh.Check();
        Assert.All(skin.Weights, w => Assert.Equal(skin.Weights[0], w));
        // Slot D names joint "Three" but gives it no weight: it is not in use and can go.
        for (int i = 0; i < skin.Weights.Count; i++) skin.Weights[i] = new(0, 1, .3f, 3, .2f, 2, 0);
        Assert.False(skin.Uses("Three"));
        skin.Forget("Three");
        mesh.Check();
        Assert.All(skin.Weights, w => Assert.Equal(new Influence(0, 1, .3f, 2, .2f, 0, 0), w));
    }

    [Fact]
    public void AJointInTheThirdOrFourthSlotCountsAsUsed()
    {
        var (_, mesh, _) = Strip();
        var skin = mesh.Skin!;
        for (int i = 0; i < 4; i++) skin.Weights[i] = new(0, 1, .5f);
        Assert.False(skin.Uses("Three"));
        skin.Weights[0] = new(0, 1, .3f, 3, .2f, 2, .1f);
        Assert.True(skin.Uses("Three"));
        Assert.True(skin.Uses("Four"));
        Assert.Throws<InvalidOperationException>(() => skin.Forget("Three"));
        skin.Weights[0] = new(0, 1, .3f, 3, .2f);
        skin.Forget("Three");
        Assert.Equal(new[] { "One", "Two", "Four" }, skin.Names);
        Assert.Equal(new Influence(0, 1, .3f, 2, .2f), skin.Weights[0]);
        mesh.Check();
    }
}
