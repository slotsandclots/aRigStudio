namespace Studio.Tests;

public class ExportProfileTests
{
    static JsonNode Exported(Scene scene, ExportProfile? profile)
    {
        var rig = new Rig(scene.Model);
        rig.Update(scene);
        return Mesh.GltfJson(Export.Glb(scene, rig, profile));
    }
    static string[] BoneNames(JsonNode gltf) =>
        gltf["skins"]![0]!["joints"]!.AsArray().Select(j => gltf["nodes"]![j!.GetValue<int>()]!["name"]!.ToString()).ToArray();
    static JsonNode Node(JsonNode gltf, string name) => gltf["nodes"]!.AsArray().Single(n => n!["name"]!.ToString() == name)!;
    static string[] Children(JsonNode gltf, string name) =>
        Node(gltf, name)["children"]!.AsArray().Select(c => gltf["nodes"]![c!.GetValue<int>()]!["name"]!.ToString()).ToArray();

    [Fact]
    public void NeutralIsTheDefaultAndKeepsTheEditorNames()
    {
        var scene = new Scene { Model = "Wren" };
        var rig = new Rig("Wren");
        rig.Update(scene);
        Assert.Equal(Export.Glb(scene, rig), Export.Glb(scene, rig, ExportProfiles.Neutral));
        var gltf = Exported(scene, ExportProfiles.Neutral);
        Assert.Equal(rig.Base.Select(b => b.Name), BoneNames(gltf));
        Assert.Null(gltf["asset"]!["extras"]);
    }

    [Fact]
    public void UnrealProfileUsesMannequinNames()
    {
        var gltf = Exported(new Scene { Model = "Mira" }, ExportProfiles.Unreal);
        var bones = BoneNames(gltf);
        foreach (string expected in new[] { "root", "pelvis", "spine_01", "spine_02", "spine_03", "neck_01", "head",
            "clavicle_l", "upperarm_l", "lowerarm_l", "hand_l", "thigh_r", "calf_r", "foot_r", "ball_r",
            "thumb_01_l", "index_02_l", "middle_03_r", "ring_01_r", "pinky_03_r", "eye_l", "eye_r" })
            Assert.Contains(expected, bones);
        Assert.DoesNotContain("hips", bones);
        Assert.DoesNotContain("leftUpperArm", bones);
        Assert.Equal("unreal", gltf["asset"]!["extras"]!["boneNames"]!.ToString());
        // The chain is unchanged: only the names differ.
        Assert.Equal(["pelvis"], Children(gltf, "root"));
        Assert.Contains("clavicle_l", Children(gltf, "spine_03"));
        Assert.Equal(["lowerarm_l"], Children(gltf, "upperarm_l"));
    }

    [Fact]
    public void UnityProfileUsesHumanoidNames()
    {
        var gltf = Exported(new Scene { Model = "Mira" }, ExportProfiles.Unity);
        var bones = BoneNames(gltf);
        foreach (string expected in new[] { "Root", "Hips", "Spine", "Chest", "UpperChest", "Neck", "Head", "LeftEye",
            "LeftShoulder", "LeftUpperArm", "RightLowerArm", "RightHand", "LeftUpperLeg", "RightLowerLeg", "LeftFoot", "RightToes",
            "LeftThumbProximal", "RightIndexIntermediate", "LeftLittleDistal" })
            Assert.Contains(expected, bones);
        Assert.DoesNotContain("hips", bones);
        Assert.Equal("unity", gltf["asset"]!["extras"]!["boneNames"]!.ToString());
        Assert.Equal(["LeftLowerArm"], Children(gltf, "LeftUpperArm"));
    }

    // A bone a profile forgot would keep its editor name and need fixing by hand in the engine.
    [Theory]
    [InlineData("Mira"), InlineData("Nova"), InlineData("Aria"), InlineData("Wren")]
    public void EveryStarterBoneHasAUniqueNameInEveryProfile(string model)
    {
        var rig = new Rig(model);
        foreach (var profile in new[] { ExportProfiles.Unreal, ExportProfiles.Unity })
        {
            foreach (var bone in rig.Base) Assert.True(profile.Bones.ContainsKey(bone.Name), profile.Id + " has no name for " + bone.Name);
            var bones = BoneNames(Exported(new Scene { Model = model }, profile));
            Assert.Equal(rig.Base.Count, bones.Length);
            Assert.Equal(bones.Length, bones.Distinct().Count());
        }
    }

    [Fact]
    public void ExportChangesOnlyBoneNames()
    {
        var scene = new Scene { Model = "Aria" };
        scene.Key(0);
        scene.Values["r/rightUpperArm/z"] = -60; scene.Key(24);
        var neutral = Exported(scene, null);
        var unreal = Exported(scene, ExportProfiles.Unreal);
        // The animation still turns the same bone, now under its Unreal name.
        int arm = Array.IndexOf(BoneNames(unreal), "upperarm_r");
        Assert.Equal(arm, Array.IndexOf(BoneNames(neutral), "rightUpperArm"));
        int node = unreal["skins"]![0]!["joints"]![arm]!.GetValue<int>();
        Assert.Contains(unreal["animations"]![0]!["channels"]!.AsArray(),
            c => c!["target"]!["node"]!.GetValue<int>() == node && c["target"]!["path"]!.ToString() == "rotation");
        // Apart from names, the two files describe the same scene.
        foreach (var gltf in new[] { neutral, unreal })
        {
            foreach (var n in gltf["nodes"]!.AsArray()) n!.AsObject().Remove("name");
            gltf["asset"]!.AsObject().Remove("extras");
        }
        Assert.Equal(neutral.ToJsonString(), unreal.ToJsonString());
    }

    [Fact]
    public void FigureSkeletonAndAddedJointsGetEngineNames()
    {
        var scene = new Scene { Model = "Empty" };
        var plan = new Figure();
        var figure = plan.Create();
        scene.Props.Add(figure);
        scene.Joints = plan.Skeleton();
        // Joints the user added keep their names, unless an engine name already uses it.
        scene.Joints.Add(new("Tail", "hips", new(0, 0, -.1f)));
        scene.Joints.Add(new("pelvis", "hips", new(0, 0, .1f)));
        var rig = new Rig("Empty");
        rig.Update(scene);
        figure.Skin = plan.Bind(figure, rig);
        rig.Update(scene);
        var gltf = Mesh.GltfJson(Export.Glb(scene, rig, ExportProfiles.Unreal));
        var names = gltf["nodes"]!.AsArray().Select(n => n!["name"]!.ToString()).ToArray();
        foreach (string expected in new[] { "pelvis", "spine_01", "upperarm_l", "calf_r", "Tail", "pelvis_2" })
            Assert.Single(names, expected);
        var bones = BoneNames(gltf);
        Assert.Equal(bones.Length, bones.Distinct().Count());
    }

    [Fact]
    public void ProfilesAreFoundById()
    {
        Assert.Same(ExportProfiles.Unreal, ExportProfiles.Find("unreal"));
        Assert.Same(ExportProfiles.Unity, ExportProfiles.Find("Unity"));
        Assert.Same(ExportProfiles.Neutral, ExportProfiles.Find("neutral"));
        Assert.Throws<ArgumentException>(() => ExportProfiles.Find("blender"));
        Assert.Equal(ExportProfiles.All.Length, ExportProfiles.All.Select(p => p.Id).Distinct().Count());
    }
}
