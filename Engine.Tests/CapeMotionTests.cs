using System.Text.Json;

namespace Studio.Tests;

[Trait("Category", "Slow")]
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

    // The points of the request's body in one of its moves, posed as the Blender script poses them.
    static V[] Body(JsonNode input, int move)
    {
        var body = input["body"]!;
        var points = body["points"].Deserialize<float[][]>()!;
        var joints = body["joints"].Deserialize<int[][]>()!;
        var weights = body["weights"].Deserialize<float[][]>()!;
        var m = body["moves"]![move].Deserialize<float[]>()!;
        return points.Select((p, i) =>
        {
            V sum = default;
            for (int k = 0; k < 4; k++)
            {
                int o = joints[i][k] * 12;
                sum += weights[i][k] * V.Transform(new V(p[0], p[1], p[2]), new M(m[o], m[o + 1], m[o + 2], 0, m[o + 3], m[o + 4], m[o + 5], 0,
                    m[o + 6], m[o + 7], m[o + 8], 0, m[o + 9], m[o + 10], m[o + 11], 1));
            }
            return sum;
        }).ToArray();
    }

    static JsonNode Request(Scene scene, Rig rig)
    {
        JsonNode? input = null;
        CapeMotion.Bake(scene, rig, json => { input = JsonNode.Parse(json); return Cloth(scene.End + 1); });
        return input!;
    }

    [Fact]
    public void TheBodySentToBlenderIsClosedAndFollowsThePosedSkin()
    {
        var scene = new Scene { Recipe = "vesper", Model = "Empty", End = 4 };
        var rig = scene.BuildRig();
        scene.Key(0);
        scene.Values["r/leftUpperArm/z"] = -70;
        scene.Values["r/leftUpperArm/x"] = 50;
        scene.Values["r/chest/x"] = 25;
        // Joints below the chest inherit its size.
        scene.Values["s/chest/x"] = 1.2f;
        scene.Key(4);
        var input = Request(scene, rig);
        var body = input["body"]!;
        int steps = (int)input["steps"]!, lead = (int)body["lead"]!;
        Assert.Equal(4 * steps + 1, input["path"]!.AsArray().Count);
        Assert.Equal(lead + 4 * steps + 1, body["moves"]!.AsArray().Count);

        // Closed: every edge is walked once each way.
        var edges = new HashSet<(int, int)>();
        foreach (var f in body["faces"].Deserialize<int[][]>()!)
            for (int i = 0; i < f.Length; i++) Assert.True(edges.Add((f[i], f[(i + 1) % f.Length])));
        Assert.All(edges, e => Assert.Contains((e.Item2, e.Item1), edges));

        // Facing out: the shapes hold a person's volume, not a negative one.
        var rest = body["points"].Deserialize<float[][]>()!.Select(p => new V(p[0], p[1], p[2])).ToArray();
        float volume = body["faces"].Deserialize<int[][]>()!.Sum(f => Enumerable.Range(1, f.Length - 2).Sum(i => V.Dot(rest[f[0]], V.Cross(rest[f[i]], rest[f[i + 1]])) / 6));
        Assert.InRange(volume, .02f, .12f);

        // The arms start straight out and are in the first pose when the lead-in ends.
        scene.Seek(4);
        rig.Update(scene);
        // Triangles only: this skin has loose points that are never drawn.
        var skin = rig.Parts.Where(p => p.Name is "skin_body" or "face_skin" || p.Name.StartsWith("outfit_")).SelectMany(p => p.Indices.Select(i => p.World[i])).Distinct().ToArray();
        // Where a thigh joins the hips there is no skin between them, so points there sit deeper.
        var posed = Body(input, lead + 4 * steps);
        Assert.All(posed.Where((_, i) => i % 7 == 0), p => Assert.True(skin.Min(s => V.Distance(s, p)) < .07f));
        // The arm that moved behind the back is there too.
        var arm = posed.MaxBy(p => -p.Z);
        Assert.True(arm.Z < -.2f);
    }

    [Fact]
    public void StepsBetweenFramesTurnTheShortWayWhenAnglesWrap()
    {
        var scene = new Scene { End = 2 };
        var rig = scene.BuildRig();
        scene.Values["r/hips/y"] = 170;
        scene.Key(0);
        scene.Values["r/hips/y"] = -170;
        scene.Key(1);
        scene.Key(2);
        var input = Request(scene, rig);
        int steps = (int)input["steps"]!;
        var path = input["path"].Deserialize<float[][]>()!;
        var frames = input["frames"].Deserialize<float[][]>()!;
        for (int i = 0; i < frames.Length; i++) Assert.Equal(frames[i], path[i * steps]);
        for (int i = 1; i < path.Length; i++)
        {
            Quaternion a = new(path[i - 1][3], path[i - 1][4], path[i - 1][5], path[i - 1][6]), b = new(path[i][3], path[i][4], path[i][5], path[i][6]);
            float turned = 2 * MathF.Acos(Math.Min(1, Math.Abs(Quaternion.Dot(a, b)))) * 180 / MathF.PI;
            Assert.InRange(turned, 0, 20f / steps + .1f);
        }
    }

    [Fact]
    public void ArmsThatEndElsewhereDoNotPullTheClothBackToItsStart()
    {
        var scene = new Scene { End = 24 };
        var rig = scene.BuildRig();
        scene.Key(0);
        scene.Values["r/leftUpperArm/x"] = 60;
        scene.Key(24);
        CapeMotion.Bake(scene, rig, _ => Cloth(25));
        var cape = Assert.Single(scene.Props);
        // Frames 0 and 24 of the reply differ, and the last one is kept as it was simulated.
        scene.Seek(24);
        Assert.NotEqual(cape.Points[^1], cape.EvaluateShapeKeys(scene)[^1]);
    }
}
