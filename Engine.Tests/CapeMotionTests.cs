using System.Text.Json;

namespace Studio.Tests;

public class CapeMotionTests
{
    // Exercise the exact script boundary on machines without Blender.
    static string Cloth(int count)
    {
        var frames = Enumerable.Range(0, count).Select(i => Enumerable.Range(0, 117).Select(j =>
            new[] { (j % 9 - 4) * .05f, -(j / 9) * .05f, -(j / 9) * (.01f + .001f * (i % 16)) }));
        return JsonSerializer.Serialize(new { frames });
    }

    [Fact]
    public void MovingShouldersDriveLocalClothAndKeepTheOriginalPerformance()
    {
        var scene = new Scene { Model = "Mira", End = 6 };
        var rig = scene.BuildRig();
        scene.Key(0);
        scene.Values["t/hips/x"] = .34f;
        scene.Values["r/chest/y"] = 30;
        scene.Values["r/upperChest/x"] = -15;
        scene.Values["f/EYE_Close"] = .8f;
        scene.Key(6);
        scene.SetEase(0, Easing.Smooth);
        scene.Seek(3);
        scene.CopyClip("With cape");
        rig.Update(scene);
        string before = scene.Pack();
        var original = Scene.Read(before);
        int undo = 0;
        float[][]? anchors = null;
        CapeMotion.Bake(scene, rig, json =>
        {
            Assert.Equal(0, undo);
            var input = JsonNode.Parse(json)!;
            Assert.Equal(9, (int)input["cols"]!);
            Assert.Equal(13, (int)input["rows"]!);
            Assert.Equal(.30f, (float)input["width"]!);
            Assert.Equal(.29f, (float)input["length"]!);
            anchors = input["frames"]!.Deserialize<float[][]>()!;
            Assert.Equal(7, anchors.Length);
            Assert.All(anchors, a => Assert.Equal(7, a.Length));
            return Cloth(7);
        }, () =>
        {
            Assert.NotNull(anchors);
            Assert.Equal(before, scene.Pack());
            undo++;
        });

        Assert.Equal(1, undo);
        Assert.Equal(3, scene.Playhead);
        Assert.Single(original.OtherClips!).Known.Add(Assert.Single(scene.Props).Id);
        Assert.Equal(JsonSerializer.Serialize(original.OtherClips), JsonSerializer.Serialize(scene.OtherClips));
        var saved = Scene.Read(scene.Pack());
        var cape = Assert.Single(saved.Props);
        Assert.Equal("upperChest", cape.Parent);
        Assert.Null(cape.Skin);
        Assert.Equal(117, cape.Points.Count);
        Assert.Equal(96, cape.Faces.Count);
        Assert.True(cape.Normal(0).Z < 0);
        Assert.Equal(6, cape.ShapeKeyNames().Length);
        for (int i = 0; i <= saved.End; i++)
        {
            original.Seek(i);
            saved.Seek(i);
            foreach (string key in original.Tracks()) Assert.Equal(original.Get(key), saved.Get(key), 5);
            rig.Update(saved);
            var a = anchors![i];
            V p = new(a[0], a[1], a[2]);
            var q = new Quaternion(a[3], a[4], a[5], a[6]);
            Assert.InRange(q.Length(), .99999f, 1.00001f);
            var points = rig.Posed[cape.Id];
            Assert.True(V.Distance(p, points[4]) < 1e-5f);
            V hem = new(.2f, -.6f, -12 * (.01f + .001f * i));
            Assert.True(V.Distance(p + V.Transform(hem, q), points[^1]) < 1e-5f);
        }

        var glb = Mesh.GltfJson(Export.Glb(saved, rig, ExportProfiles.Unreal));
        var nodes = glb["nodes"]!.AsArray();
        var node = nodes.Single(n => n!["name"]!.ToString() == cape.Name)!;
        var chest = nodes.Single(n => n!["name"]!.ToString() == ExportProfiles.Unreal.Name(cape.Parent))!;
        Assert.Contains(chest["children"]!.AsArray(), child => nodes[(int)child!] == node);
        var clip = glb["animations"]!.AsArray().Single(a => a!["name"]!.ToString() == saved.Clip)!;
        Assert.Contains(clip["channels"]!.AsArray(), c => c!["target"]!["path"]!.ToString() == "weights"
            && nodes[(int)c["target"]!["node"]!] == node);
    }

    [Fact]
    public void ChestFallbackWorksAtTheLengthLimit()
    {
        var scene = new Scene { End = 240 };
        var rig = new Rig("Empty") { Base = [new Joint("chest", "", V.UnitY)] };
        rig.InitProceduralShares();
        CapeMotion.Bake(scene, rig, request =>
        {
            Assert.Equal(241, JsonNode.Parse(request)!["frames"]!.AsArray().Count);
            return Cloth(241);
        });
        Assert.Equal("chest", Assert.Single(scene.Props).Parent);
        Assert.Equal(241, scene.Keys.Count);
    }

    [Fact]
    public void MatchingShouldersCloseTheLoopAndOtherClipsKeepTheRestingFabric()
    {
        var scene = new Scene { End = 24 };
        var rig = scene.BuildRig();
        scene.Key(0);
        scene.Key(24);
        scene.CopyClip("Drape");
        CapeMotion.Bake(scene, rig, _ => Cloth(25));
        var cape = Assert.Single(scene.Props);
        scene.Seek(24);
        Assert.Equal(cape.Points.ToArray(), cape.EvaluateShapeKeys(scene));
        scene.Seek(10);
        Assert.NotEqual(cape.Points[^1], cape.EvaluateShapeKeys(scene)[^1]);
        scene.UseClip(Assert.Single(scene.OtherClips!).Name);
        Assert.Equal(cape.Points.ToArray(), cape.EvaluateShapeKeys(scene));
        Assert.Throws<InvalidOperationException>(() => CapeMotion.Add(scene, rig));
    }

    [Fact]
    public void InvalidRequestsAndFailedSimulationsNeverEditTheSceneOrCreateUndo()
    {
        var scene = new Scene { End = 2 };
        var rig = new Rig("Empty");
        int undo = 0;
        void Remember() => undo++;
        Assert.Throws<InvalidOperationException>(() => CapeMotion.Add(scene, rig, Remember));
        rig.Base.Add(new Joint("chest", "", V.UnitY));
        rig.InitProceduralShares();
        scene.End = 241;
        Assert.Throws<InvalidOperationException>(() => CapeMotion.Add(scene, rig, Remember));
        scene.End = 2;
        scene.Pending = true;
        Assert.Throws<InvalidOperationException>(() => CapeMotion.Add(scene, rig, Remember));
        scene.Pending = false;
        string before = scene.Pack();
        Assert.Throws<InvalidOperationException>(() => CapeMotion.Bake(scene, rig,
            _ => throw new InvalidOperationException(BlenderBridge.Missing), Remember));
        foreach (string reply in new[] { "bad", "{}", Cloth(2), """{"frames":[[],[],[]]}""" })
            Assert.Throws<InvalidDataException>(() => CapeMotion.Bake(scene, rig, _ => reply, Remember));
        Assert.Equal(0, undo);
        Assert.Equal(before, scene.Pack());
    }
}
