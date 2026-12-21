using System.Text.Json;

namespace Studio.Tests;

public class ClipTests
{
    static Scene Turning(string? ease = null)
    {
        var scene = new Scene { Model = "Empty", Joints = [new("Pivot", "", default)] };
        scene.Values["r/Pivot/y"] = 0; scene.Key(0);
        scene.Values["r/Pivot/y"] = 100; scene.Key(40);
        if (ease != null) scene.SetEase(0, ease);
        return scene;
    }
    static float At(Scene scene, float frame) { scene.Seek(frame); return scene.Get("r/Pivot/y"); }
    static string Poses(Scene s) => JsonSerializer.Serialize(new
    {
        s.Clip, s.End, s.Playhead, s.Keys, s.Eases, Values = new SortedDictionary<string, float>(s.Values, StringComparer.Ordinal), s.PhysicsOwned
    });
    static Session Run(params string[] lines)
    {
        var session = new Session();
        foreach (string line in lines) session.Run(line);
        return session;
    }
    static string Refused(Session session, string line) => Assert.Throws<InvalidOperationException>(() => session.Run(line)).Message;

    // Exactly what the last version with one clip per project saved.
    const string Old = """
        {"Format":2,"Model":"Mira","Props":[],"Joints":[],"Colors":{},"Values":{"r/leftUpperArm/z":-65,"r/rightUpperArm/z":65,"r/head/x":10,"r/head/y":-30,"r/head/z":5,"f/ALL_Joy":0.7,"f/EYE_Close":1},"Keys":{"0":{"r/leftUpperArm/z":-65,"r/rightUpperArm/z":65,"r/head/x":10,"r/head/y":-30,"r/head/z":5,"f/ALL_Joy":0.7},"30":{"r/leftUpperArm/z":-65,"r/rightUpperArm/z":65,"r/head/x":10,"r/head/y":-30,"r/head/z":5,"f/ALL_Joy":0.7,"f/EYE_Close":1},"72":{"r/leftUpperArm/z":-65,"r/rightUpperArm/z":65,"r/head/x":10,"r/head/y":-30,"r/head/z":5,"f/ALL_Joy":0.7,"f/EYE_Close":1}},"End":72,"Playhead":41,"AutoKey":true,"Pending":false,"BeforePose":null,"Clip":"Take 01"}
        """;

    [Fact]
    public void OldProjectsOpenPlayAndSaveUnchanged()
    {
        Assert.Equal(Old, Scene.Read(Old).Pack());
        var scene = new Scene { Model = "Mira" };
        Posing.Wave(scene, true);
        string packed = scene.Pack();
        Assert.StartsWith("{\"Format\":2,", packed);
        foreach (string added in new[] { "Eases", "OtherClips", "ClipSlot", "ClipCount" }) Assert.DoesNotContain(added, packed);
        Assert.Equal(packed, Scene.Read(packed).Pack());

        string fixture = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "format1-bound.arig"));
        var old = Scene.Read(fixture);
        Assert.Equal(1, old.ClipCount);
        Assert.Contains("\"Format\":2", old.Pack());
        // Steady motion is the same arithmetic as before, to the last bit.
        for (int f = 0; f <= 40; f++) Assert.Equal(float.Lerp(0, 100, f / 40f), At(Turning(), f));
    }

    [Fact]
    public void EachEasingStartsAndEndsOnTheKeys()
    {
        foreach (var (kind, _) in Easing.All)
        {
            Assert.Equal(0, At(Turning(kind), 0));
            Assert.Equal(100, At(Turning(kind), 40));
        }
        Assert.Equal(50, At(Turning(Easing.Smooth), 20), .001f);
        Assert.True(At(Turning(Easing.Smooth), 10) < 25 && At(Turning(Easing.Smooth), 30) > 75);
        Assert.Equal(25, At(Turning(Easing.In), 20), .001f);
        Assert.Equal(75, At(Turning(Easing.Out), 20), .001f);
        Assert.Equal(0, At(Turning(Easing.Hold), 39));
        float peak = Enumerable.Range(0, 41).Max(f => At(Turning(Easing.Overshoot), f));
        Assert.InRange(peak, 105, 112);
    }

    [Fact]
    public void FaceAndMeshShapesNeverOvershoot()
    {
        var scene = new Scene { Model = "Empty" };
        scene.Values["f/Smile"] = 0; scene.Values["m/a/Big"] = 1; scene.Key(0);
        scene.Values["f/Smile"] = 1; scene.Values["m/a/Big"] = 0; scene.Key(24);
        scene.SetEase(0, Easing.Overshoot);
        for (int f = 0; f <= 24; f++)
        {
            scene.Seek(f);
            Assert.InRange(scene.Get("f/Smile"), 0, 1);
            Assert.InRange(scene.Get("m/a/Big"), 0, 1);
        }
    }

    [Fact]
    public void EasingFollowsItsKey()
    {
        var scene = Turning(Easing.Hold);
        scene.MoveKey(0, 10);
        Assert.Equal(Easing.Hold, scene.EaseAt(10)); Assert.Equal(Easing.Linear, scene.EaseAt(0));
        Assert.Throws<InvalidOperationException>(() => scene.MoveKey(10, 40));
        Assert.Equal(2, scene.Keys.Count);

        scene.Key(10);
        Assert.Equal(Easing.Hold, scene.EaseAt(10)); // recording over a key keeps its easing
        scene.PasteKey(20, scene.Keys[10], scene.EaseAt(10));
        Assert.Equal(Easing.Hold, scene.EaseAt(20)); // a copied key brings its easing
        scene.PasteKey(20, scene.Keys[40], null);
        Assert.Equal(Easing.Hold, scene.EaseAt(20)); // a copied pose leaves it alone
        scene.PasteKey(20, scene.Keys[40], Easing.Linear);
        Assert.Equal(Easing.Linear, scene.EaseAt(20));

        scene.RemoveKey(10); scene.Key(10);
        Assert.Null(scene.Eases);
        Assert.DoesNotContain("Eases", scene.Pack());
    }

    [Fact]
    public void LoadingAnExampleDropsOldEasingAndRepeatedNames()
    {
        var session = Run("new Mira", "wave", "ease all hold", "clip new Second", "wave");
        Assert.Null(session.Scene.Eases);
        var saved = Scene.Read(session.Scene.Pack());
        Assert.Equal(["Wave", "Wave 2"], saved.ClipNames());

        session = Run("new Mira", "key 5", "ease 5 hold", "wave");
        Assert.Equal(2, JsonNode.Parse(session.Scene.Pack())!["Format"]!.GetValue<int>());
    }

    [Fact]
    public void BakingPhysicsKeepsEasedMotionAndClearsTheEasing()
    {
        var recipe = CharacterRecipe.Load(CharacterRecipe.FindPath("nyx"));
        var rig = CharacterBuilder.Build(recipe);
        var scene = new Scene { Model = "Empty", Recipe = "nyx", Design = recipe, Springs = rig.Springs, Colliders = rig.Colliders, End = 24 };
        scene.Values["r/head/y"] = 0; scene.Key(0);
        scene.Values["r/head/y"] = 40; scene.Key(24);
        scene.SetEase(0, Easing.Smooth);
        var wanted = Enumerable.Range(0, 25).Select(f => { scene.Seek(f); return scene.Get("r/head/y"); }).ToArray();
        SpringSolver.BakeHair(scene, rig);
        Assert.Null(scene.Eases);
        Assert.Equal(wanted, scene.Keys.Values.Select(k => k["r/head/y"]));
    }

    [Fact]
    public void SwitchingAwayAndBackLosesNothing()
    {
        var scene = Turning(Easing.Smooth);
        scene.PhysicsOwned = ["Pivot"];
        scene.Values["t/Pivot/x"] = .3f; // posed, never keyed
        scene.Values["hairLength"] = 1.4f;
        scene.End = 50; scene.Seek(13);
        string first = Poses(scene);

        scene.NewClip("Second");
        Assert.Empty(scene.Keys); Assert.Null(scene.Eases); Assert.Equal(0, scene.Playhead);
        Assert.Equal(.3f, scene.Get("t/Pivot/x"));
        scene.Values["r/Pivot/y"] = -9; scene.Values["r/Pivot/z"] = 5; scene.Values["t/Pivot/x"] = 0;
        SpringSolver.MarkAuthored(scene, ["Pivot"]);
        scene.Key(7); scene.Values["hairLength"] = 1.2f;
        string second = Poses(scene);

        scene.UseClip("Take 01");
        Assert.Equal(first.Replace("1.4", "1.2"), Poses(scene)); // styling belongs to the whole project
        scene = Scene.Read(scene.Pack());
        scene.UseClip("second");
        Assert.Equal(second, Poses(scene));
        scene.UseClip("Take 01");
        Assert.Equal(first.Replace("1.4", "1.2"), Poses(scene));
        Assert.Equal(["Take 01", "Second"], scene.ClipNames());
    }

    [Fact]
    public void ACopyIsIndependent()
    {
        var scene = Turning(Easing.In);
        scene.CopyClip("Copy");
        scene.Keys[0]["r/Pivot/y"] = 77; scene.SetEase(0, Easing.Out); scene.SetLength(60);
        scene.UseClip("Take 01");
        Assert.Equal(0, scene.Keys[0]["r/Pivot/y"]); Assert.Equal(Easing.In, scene.EaseAt(0)); Assert.Equal(72, scene.End);
        scene.UseClip("Copy");
        Assert.Equal(77, scene.Keys[0]["r/Pivot/y"]); Assert.Equal(60, scene.End);
    }

    [Fact]
    public void DeletingAnyClipKeepsTheOthersInOrder()
    {
        var scene = Turning();
        scene.NewClip("B"); scene.NewClip("C"); scene.NewClip("D");
        scene.UseClip("C");
        scene.DeleteClip("Take 01");
        Assert.Equal(["B", "C", "D"], scene.ClipNames()); Assert.Equal("C", scene.Clip);
        scene.DeleteClip("C");
        Assert.Equal(["B", "D"], scene.ClipNames()); Assert.Equal("D", scene.Clip);
        scene.DeleteClip("D");
        Assert.Equal("B", scene.Clip);
        Assert.Null(scene.OtherClips);
        Assert.Throws<InvalidOperationException>(() => scene.DeleteClip("B"));
        Assert.Contains("\"Format\":2", scene.Pack());
    }

    [Fact]
    public void AnUnrecordedPoseIsNeverSilentlyDropped()
    {
        var scene = Turning();
        scene.NewClip("B");
        scene.Pending = true;
        string before = Poses(scene);
        Assert.Throws<InvalidOperationException>(() => scene.UseClip("Take 01"));
        Assert.Throws<InvalidOperationException>(() => scene.NewClip("C"));
        Assert.Throws<InvalidOperationException>(() => scene.CopyClip("C"));
        Assert.Throws<InvalidOperationException>(() => scene.DeleteClip("B"));
        Assert.Equal(before, Poses(scene)); Assert.Equal(2, scene.ClipCount);
        scene.DeleteClip("Take 01");
        Assert.True(scene.Pending);
    }

    [Fact]
    public void ObjectsAreAddedToAndRemovedFromEveryClip()
    {
        var scene = Turning();
        var old = Prop.Primitive("Cube"); scene.Props.Add(old);
        scene.Values["t/" + old.Id + "/x"] = 1; scene.Key(0); scene.Key(40);
        scene.NewClip("B");
        scene.BeforePose = new() { ["t/" + old.Id + "/x"] = 4 };
        // Added while the first clip is put away, the way every existing tool adds things.
        var added = Prop.Primitive("Cube"); scene.Props.Add(added);
        scene.Joints.Add(new("New", "", default));
        scene.Values["t/" + added.Id + "/x"] = 2; scene.Values["r/New/y"] = 30;
        Assert.Contains(scene.Values, scene.AllPoses());
        Assert.Equal(1 + 1 + 1 + 2, scene.AllPoses().Count());

        scene.UseClip("Take 01");
        Assert.Equal(2, scene.Get("t/" + added.Id + "/x"));
        Assert.Equal(30, scene.Get("r/New/y"));
        // Once a clip knows an object, its own placement wins.
        scene.Values["t/" + added.Id + "/x"] = 9;
        scene.UseClip("B");
        Assert.Equal(2, scene.Get("t/" + added.Id + "/x"));

        scene.BeforePose = new() { ["t/" + old.Id + "/x"] = 4 };
        scene.Props.Remove(old); scene.Drop(old.Id);
        Assert.DoesNotContain(scene.AllPoses(), d => d.Keys.Any(k => k.Contains(old.Id)));
        Assert.DoesNotContain(old.Id, scene.Pack());
    }

    [Theory]
    [InlineData("\"Eases\":{\"0\":\"bouncy\"}"), InlineData("\"Eases\":{\"0\":null}"), InlineData("\"Eases\":{\"3\":\"hold\"}")]
    [InlineData("\"OtherClips\":[null]"), InlineData("\"OtherClips\":[{\"Name\":\"\"}]"), InlineData("\"OtherClips\":[{\"Name\":\"take-01\"}]")]
    [InlineData("\"OtherClips\":[{\"Name\":\"A\"},{\"Name\":\"a\"}]"), InlineData("\"OtherClips\":[{\"Name\":\"A\",\"End\":0}]")]
    [InlineData("\"OtherClips\":[{\"Name\":\"A\",\"End\":2401}]"), InlineData("\"OtherClips\":[{\"Name\":\"A\",\"Playhead\":73}]")]
    [InlineData("\"OtherClips\":[{\"Name\":\"A\",\"Keys\":{\"73\":{}}}]"), InlineData("\"OtherClips\":[{\"Name\":\"A\",\"Keys\":{\"1\":null}}]")]
    [InlineData("\"OtherClips\":[{\"Name\":\"A\",\"Keys\":null}]"), InlineData("\"OtherClips\":[{\"Name\":\"A\",\"Keys\":{\"1\":{\"hairLength\":1}}}]")]
    [InlineData("\"OtherClips\":[{\"Name\":\"A\",\"Pose\":{\"s/head/x\":1}}]"), InlineData("\"OtherClips\":[{\"Name\":\"A\",\"Known\":null}]")]
    [InlineData("\"OtherClips\":[{\"Name\":\"A\",\"Eases\":{\"1\":\"hold\"}}]"), InlineData("\"ClipSlot\":2,\"OtherClips\":[{\"Name\":\"A\"}]")]
    public void DamagedClipsAreRefused(string part)
    {
        Scene Read(string extra) => Scene.Read("{\"Format\":5,\"Model\":\"Empty\",\"Keys\":{\"0\":{}}," + extra + "}");
        Assert.Equal(2, Read("\"Eases\":{\"0\":\"hold\"},\"OtherClips\":[{\"Name\":\"A\"}]").ClipCount);
        Assert.Throws<InvalidDataException>(() => Read(part));
    }

    static float[] Floats(byte[] glb, JsonNode g, int accessor)
    {
        var a = g["accessors"]![accessor]!;
        var view = g["bufferViews"]![a["bufferView"]!.GetValue<int>()]!;
        int start = 28 + BitConverter.ToInt32(glb, 12) + view["byteOffset"]!.GetValue<int>(), length = view["byteLength"]!.GetValue<int>();
        return System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(glb.AsSpan(start, length)).ToArray();
    }
    // What one animation does to one node: its times and values, or null when it has no channel.
    static (float[] Times, float[] Values)? Channel(byte[] glb, string clip, string node, string path)
    {
        var g = Mesh.GltfJson(glb);
        var animation = g["animations"]!.AsArray().Single(a => a!["name"]!.ToString() == clip)!;
        var channel = animation["channels"]!.AsArray().SingleOrDefault(c => c!["target"]!["path"]!.ToString() == path &&
            g["nodes"]![c["target"]!["node"]!.GetValue<int>()]!["name"]!.ToString() == node);
        if (channel == null) return null;
        var sampler = animation["samplers"]![channel["sampler"]!.GetValue<int>()]!;
        return (Floats(glb, g, sampler["input"]!.GetValue<int>()), Floats(glb, g, sampler["output"]!.GetValue<int>()));
    }

    [Theory]
    [InlineData(false), InlineData(true)]
    public void ExportHoldsEveryClipUnderItsOwnName(bool grouped)
    {
        var scene = new Scene { Model = "Wren" };
        scene.Values["r/head/y"] = 10; scene.Key(0);
        scene.Values["r/head/y"] = 50; scene.Key(48);
        scene.End = 48;
        scene.SetEase(0, Easing.Hold);
        scene.NewClip("Nod"); scene.SetLength(24);
        scene.Values["r/head/y"] = 0; scene.Values["r/leftUpperArm/z"] = -65; scene.Key(0);
        scene.Values["r/head/x"] = 20; scene.Key(24);
        scene.NewClip("Never keyed");
        scene.UseClip("Take 01");
        scene.Seek(20);
        var rig = new Rig("Wren"); rig.Update(scene);
        string before = scene.Pack();
        byte[] glb = Export.Glb(scene, rig, null, grouped);
        Assert.Equal(before, scene.Pack());

        var names = Mesh.GltfJson(glb)["animations"]!.AsArray().Select(a => a!["name"]!.ToString());
        Assert.Equal(["Take 01", "Nod"], names);
        var turn = Channel(glb, "Take 01", "head", "rotation")!.Value;
        Assert.Equal(49, turn.Times.Length); Assert.Equal(2, turn.Times[^1]); Assert.Equal(49 * 4, turn.Values.Length);
        Assert.Equal(turn.Values[..4], turn.Values[(47 * 4)..(48 * 4)]); // held until the last frame
        Assert.NotEqual(turn.Values[..4], turn.Values[(48 * 4)..]);
        Assert.Equal(25, Channel(glb, "Nod", "head", "rotation")!.Value.Times.Length);
        // The file rests in the edited clip, so the other one has to say where its still arm is.
        var arm = Channel(glb, "Nod", "leftUpperArm", "rotation")!.Value.Values;
        Assert.Equal(MathF.Sin(-65 * MathF.PI / 360), arm[2], .0001f);
        Assert.Null(Channel(glb, "Take 01", "leftUpperArm", "rotation"));

        // Whichever clip is open, each animation plays the same.
        scene.UseClip("Nod");
        byte[] other = Export.Glb(scene, rig, null, grouped);
        Assert.Equal(turn.Values, Channel(other, "Take 01", "head", "rotation")!.Value.Values);
        Assert.Equal(new float[] { 0, 0, 0, 1 }, Channel(other, "Take 01", "leftUpperArm", "rotation")!.Value.Values[..4]);
    }

    [Fact]
    public void AHeldPoseIsStillExportedNextToOtherClips()
    {
        var scene = Turning(); scene.Props.Add(Prop.Primitive("Cube"));
        var rig = new Rig("Empty"); rig.Update(scene);
        scene.NewClip("Still"); scene.Key(0);
        var names = Mesh.GltfJson(Export.Glb(scene, rig))["animations"]!.AsArray().Select(a => a!["name"]!.ToString());
        Assert.Equal(["Take 01", "Still"], names);
        scene.DeleteClip("Take 01");
        Assert.Null(Mesh.GltfJson(Export.Glb(scene, rig))["animations"]); // as a one-clip project always did
    }

    [Theory]
    [InlineData("unreal"), InlineData("unity")]
    public void EngineExportsKeepEveryClip(string target)
    {
        var session = Run("new Mira", "wave", "clip new Look", "key 0", "turn head 0 30 0", "key 24");
        var rig = session.Rig;
        var g = Mesh.GltfJson(Export.Glb(session.Scene, rig, ExportProfiles.Find(target)));
        Assert.Equal(["Wave", "Look"], g["animations"]!.AsArray().Select(a => a!["name"]!.ToString()));
        int accessors = g["accessors"]!.AsArray().Count, nodes = g["nodes"]!.AsArray().Count;
        foreach (var animation in g["animations"]!.AsArray())
        {
            foreach (var s in animation!["samplers"]!.AsArray())
                Assert.True(s!["input"]!.GetValue<int>() < accessors && s["output"]!.GetValue<int>() < accessors);
            var targets = animation["channels"]!.AsArray().Select(c => c!["target"]!.ToJsonString()).ToArray();
            Assert.Equal(targets.Length, targets.Distinct().Count());
        }
    }

    [Fact]
    public void InstructionsWorkClipsAndUndo()
    {
        var session = Run("new Mira", "wave", "clip copy Big Wave", "ease all smooth", "clip length 96", "clip new Walk", "key 0");
        Assert.Equal(["Wave", "Big Wave", "Walk"], session.Scene.ClipNames());
        session.Run("clip list");
        Assert.Contains("Big Wave (96 frames, 7 keys)", session.Log[^1]);
        Assert.Contains("Walk (in use, 72 frames, 1 key)", session.Log[^1]);
        session.Run("clip use bigwave");
        Assert.Equal("Big Wave", session.Scene.Clip);
        Assert.All(session.Scene.Keys.Keys, f => Assert.Equal(Easing.Smooth, session.Scene.EaseAt(f)));
        session.Run("list");
        Assert.Contains(session.Log, l => l.StartsWith("Easing: frame 0 smooth"));
        session.Run("clip rename Greeting"); session.Run("clip delete Wave");
        Assert.Equal(["Greeting", "Walk"], session.Scene.ClipNames());
        session.Run("undo 2");
        Assert.Equal(["Wave", "Big Wave", "Walk"], session.Scene.ClipNames());
        session.Run("ease 0 ease in"); Assert.Equal(Easing.In, session.Scene.EaseAt(0));
    }

    [Fact]
    public void RefusedInstructionsChangeNothing()
    {
        var session = Run("new Mira", "wave", "clip new Walk", "clip use Wave");
        string before = session.Scene.Pack();
        Assert.Contains("already a clip", Refused(session, "clip new WALK"));
        Assert.Contains("already a clip", Refused(session, "clip rename walk"));
        Assert.Contains("no clip called", Refused(session, "clip use Run"));
        Assert.Contains("no clip called", Refused(session, "clip delete Run"));
        Assert.Contains("key at frame 72", Refused(session, "clip length 40"));
        Assert.Contains("1 to 2400", Refused(session, "clip length 2401"));
        Assert.Contains("whole number", Refused(session, "clip length 4.5"));
        Assert.Contains("No key at frame 3".ToLowerInvariant(), Refused(session, "ease 3 hold").ToLowerInvariant());
        Assert.Contains("no easing called", Refused(session, "ease 0 bouncy"));
        Refused(session, "clip"); Refused(session, "clip new"); Refused(session, "clip dance x"); Refused(session, "ease 0");
        Assert.Equal(before, session.Scene.Pack());
        session.Run("undo");
        Assert.Equal("Walk", session.Scene.Clip); // the last thing that worked, not a refused line
        session = Run("new Mira"); int lines = session.Log.Count;
        session.Run("list");
        Assert.DoesNotContain(session.Log.Skip(lines), l => l.StartsWith("Clips:"));
    }

    [Fact]
    public void AnObjectMadeInAnotherClipStaysPutWhenThisClipIsKeyed()
    {
        var s = Run("new Empty", "object add cube as A", "key 0", "key 24", "clip new B", "object add sphere as Ball", "object move Ball 2 0 0", "clip use Take 01", "frame 24", "object move A 1 0 0");
        var ball = s.Scene.Props[1];
        foreach (int f in new[] { 0, 12, 24 }) { s.Run("frame " + f); Assert.Equal(2, s.Scene.Move(ball.Id).X, 4); }
    }

    [Fact]
    public void AKeyInsideAHoldKeepsHolding()
    {
        var s = Run("new Empty", "object add cube as A", "object add cube as B", "key 0", "frame 24", "object move A 4 0 0", "ease 0 hold", "frame 12", "object move B 0 1 0");
        string a = s.Scene.Props[0].Id;
        Assert.Equal(Easing.Hold, s.Scene.EaseAt(12));
        foreach (int f in new[] { 6, 12, 18, 23 }) { s.Run("frame " + f); Assert.Equal(0, s.Scene.Move(a).X, 4); }
        s.Run("frame 24"); Assert.Equal(4, s.Scene.Move(a).X, 4);
        // After the last key nothing is waiting, so a new key starts steady.
        s.Run("ease 24 hold"); s.Run("key 48");
        Assert.Equal(Easing.Linear, s.Scene.EaseAt(48));
    }

    [Fact]
    public void ARemovedShapeKeyIsGoneFromEveryClip()
    {
        var s = Run("new Empty", "object add cube as A", "shapekey-add Puff", "key 0", "clip new B", "shapekey-remove Puff");
        string track = Prop.ShapeKeyParam(s.Scene.Props[0].Id, "Puff");
        Assert.DoesNotContain(s.Scene.AllPoses(), d => d.ContainsKey(track));
    }
}
