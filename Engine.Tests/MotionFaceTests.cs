using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

namespace Studio.Tests;

// Face movement in outside files. Every file is built here in memory, with answers worked out by hand.
[Trait("Category", "Slow")]
public class MotionFaceTests
{
    static Session Start(string character)
    {
        var s = new Session();
        s.Run((Scene.Starters.Contains(character) ? "new " : "recipe ") + character);
        return s;
    }
    static MotionReport Import(Session s, MotionFile file, MotionOptions? options = null) => Assert.Single(MotionRetarget.Import(s.Scene, s.Rig, file, options ?? new()));
    static float Face(Session s, int frame, string shape) => s.Scene.Keys[frame].GetValueOrDefault("f/" + shape);
    static string[] Faces(Session s) => [.. s.Scene.Keys.Values.SelectMany(k => k.Keys).Where(k => k.StartsWith("f/")).Distinct().Order()];

    // A standing body: just enough joints to be fitted, all with names the reader knows.
    static readonly (string Name, int Parent, V At)[] Body =
    [
        ("Hips", -1, new(0, .9f, 0)), ("Spine", 0, new(0, .2f, 0)), ("Neck", 1, new(0, .3f, 0)), ("Head", 2, new(0, .1f, 0)),
        ("LeftUpperLeg", 0, new(.1f, 0, 0)), ("LeftLowerLeg", 4, new(0, -.4f, 0)), ("LeftFoot", 5, new(0, -.4f, 0)),
        ("RightUpperLeg", 0, new(-.1f, 0, 0)), ("RightLowerLeg", 7, new(0, -.4f, 0)), ("RightFoot", 8, new(0, -.4f, 0)),
        ("LeftUpperArm", 1, new(.2f, .25f, 0)), ("LeftLowerArm", 10, new(.25f, 0, 0)), ("LeftHand", 11, new(.25f, 0, 0)),
        ("RightUpperArm", 1, new(-.2f, .25f, 0)), ("RightLowerArm", 13, new(-.25f, 0, 0)), ("RightHand", 14, new(-.25f, 0, 0))
    ];
    static string Ours(string name) => char.ToLowerInvariant(name[0]) + name[1..];

    // A GLB of that body, turning its head for a second, with whatever a test adds.
    sealed class Glb
    {
        readonly List<byte> bytes = [];
        public readonly JsonObject Json;
        readonly JsonArray nodes = [], meshes = [], views = [], accessors = [];
        JsonArray samplers = [], channels = [];
        public Glb(float seconds = 1, bool body = true)
        {
            foreach (var (name, _, at) in Body) nodes.Add(new JsonObject { ["name"] = name, ["translation"] = new JsonArray(at.X, at.Y, at.Z) });
            for (int i = 0; i < Body.Length; i++)
                if (Enumerable.Range(0, Body.Length).Where(c => Body[c].Parent == i).ToArray() is { Length: > 0 } below) nodes[i]!["children"] = new JsonArray([.. below.Select(c => (JsonNode)c)]);
            Json = new()
            {
                ["asset"] = new JsonObject { ["version"] = "2.0" }, ["nodes"] = nodes, ["meshes"] = meshes, ["bufferViews"] = views, ["accessors"] = accessors,
                ["animations"] = new JsonArray(new JsonObject { ["name"] = "Talk", ["samplers"] = samplers, ["channels"] = channels })
            };
            // The skin says which nodes are joints and how they stand at ease.
            var stands = new V[Body.Length];
            for (int i = 0; i < Body.Length; i++) stands[i] = Body[i].At + (Body[i].Parent < 0 ? V.Zero : stands[Body[i].Parent]);
            Json["skins"] = new JsonArray(new JsonObject
            {
                ["joints"] = new JsonArray([.. Body.Select((_, i) => (JsonNode)i)]),
                ["inverseBindMatrices"] = Put("MAT4", Body.Length, 5126, Raw([.. stands.SelectMany(p => new[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, -p.X, -p.Y, -p.Z, 1 })]))
            });
            if (body) Track(3, "rotation", [0, seconds], "VEC4", [0, 0, 0, 1, 0, .1f, 0, .995f]);
        }
        // Everything after this goes into another animation of the same file.
        public Glb Another(string name)
        {
            Json["animations"]!.AsArray().Add(new JsonObject { ["name"] = name, ["samplers"] = samplers = [], ["channels"] = channels = [] });
            return this;
        }
        public int View(byte[] data)
        {
            while (bytes.Count % 4 != 0) bytes.Add(0);
            views.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = bytes.Count, ["byteLength"] = data.Length });
            bytes.AddRange(data);
            return views.Count - 1;
        }
        public int Put(string type, int count, int kind, byte[] data)
        {
            accessors.Add(new JsonObject { ["bufferView"] = View(data), ["componentType"] = kind, ["count"] = count, ["type"] = type });
            return accessors.Count - 1;
        }
        static byte[] Raw(float[] v) => MemoryMarshal.AsBytes<float>(v).ToArray();
        public void Track(int node, string path, float[] times, string type, float[] values, string way = "LINEAR") =>
            Channel(node, path, times, Put(type, type == "SCALAR" ? values.Length : values.Length / (type == "VEC4" ? 4 : 3), 5126, Raw(values)), way);
        public void Channel(int node, string path, float[] times, int output, string way = "LINEAR")
        {
            samplers.Add(new JsonObject { ["input"] = Put("SCALAR", times.Length, 5126, Raw(times)), ["output"] = output, ["interpolation"] = way });
            channels.Add(new JsonObject { ["sampler"] = samplers.Count - 1, ["target"] = new JsonObject { ["node"] = node, ["path"] = path } });
        }
        public int Accessor(JsonObject a) { accessors.Add(a); return accessors.Count - 1; }
        // A mesh with face shapes, and the node that shows it.
        public int Mesh(string[]? names, float[]? standing = null, bool onPart = false)
        {
            var part = new JsonObject { ["attributes"] = new JsonObject() };
            var mesh = new JsonObject { ["primitives"] = new JsonArray(part) };
            if (names != null) (onPart ? part : mesh)["extras"] = new JsonObject { ["targetNames"] = new JsonArray([.. names.Select(n => (JsonNode)n)]) };
            if (standing != null) mesh["weights"] = new JsonArray([.. standing.Select(n => (JsonNode)n)]);
            meshes.Add(mesh);
            return Node(new() { ["name"] = "face", ["mesh"] = meshes.Count - 1 });
        }
        public int Node(JsonObject node) { nodes.Add(node); return nodes.Count - 1; }
        // Shapes that all go in straight lines through the same times, a row of values for each time.
        public Glb Says(string[] names, float[] times, params float[] values) { Track(Mesh(names), "weights", times, "SCALAR", values); return this; }
        public byte[] Bytes()
        {
            Json["buffers"] = new JsonArray(new JsonObject { ["byteLength"] = bytes.Count });
            var text = Encoding.UTF8.GetBytes(Json.ToJsonString());
            text = [.. text, .. Enumerable.Repeat((byte)' ', (4 - text.Length % 4) % 4)];
            byte[] binary = [.. bytes, .. new byte[(4 - bytes.Count % 4) % 4]];
            var stream = new MemoryStream(); var w = new BinaryWriter(stream);
            w.Write(0x46546C67); w.Write(2); w.Write(28 + text.Length + binary.Length);
            w.Write(text.Length); w.Write(0x4E4F534A); w.Write(text);
            w.Write(binary.Length); w.Write(0x004E4942); w.Write(binary);
            return stream.ToArray();
        }
        public MotionFile Read() { var f = MotionGltf.Read(Bytes(), null); f.Check(); return f; }
    }

    // ---- glTF ---------------------------------------------------------------------------

    [Theory, InlineData("Mira"), InlineData("nyx"), InlineData("base-male-broad")]
    public void GltfFaceShapesComeInOnTheirOwnFrames(string who)
    {
        var s = Start(who);
        var report = Import(s, new Glb().Says(["MTH_A", "EYE_Close"], [0, .5f, 1], 0, 0, 1, .5f, 0, 1).Read());
        Assert.Equal(24, report.Frames);
        Assert.Equal(0, Face(s, 0, "MTH_A")); Assert.Equal(.5f, Face(s, 6, "MTH_A"), 1e-3f); Assert.Equal(1, Face(s, 12, "MTH_A"), 1e-3f); Assert.Equal(.25f, Face(s, 21, "MTH_A"), 1e-3f);
        Assert.Equal(.25f, Face(s, 6, "EYE_Close"), 1e-3f); Assert.Equal(1, Face(s, 24, "EYE_Close"), 1e-3f);
        Assert.Equal(["f/EYE_Close", "f/MTH_A"], Faces(s));
        Assert.All(s.Scene.Keys.Values, k => Assert.True(k.ContainsKey("f/MTH_A") && k.ContainsKey("f/EYE_Close")));
        Assert.Contains("The face came in too (2 movements).", report.Notes);
        // It is recorded like any other clip and survives saving.
        Assert.Equal(1, Scene.Read(s.Scene.Pack()).Keys[12]["f/MTH_A"], 1e-3f);
    }

    [Fact]
    public void GltfStepsAndCurvesAreFollowed()
    {
        var g = new Glb();
        g.Track(g.Mesh(["MTH_A"]), "weights", [0, .5f, 1], "SCALAR", [.2f, .8f, .4f], "STEP");
        // Slope in, value, slope out for each key. Halfway: half of each value, an eighth of the first slope less an eighth of the second.
        g.Track(g.Mesh(["MTH_O", "MTH_U"], onPart: true), "weights", [0, 1], "SCALAR", [9, 9, 0, .2f, 2, 0, 0, 0, 1, .4f, 9, 9], "CUBICSPLINE");
        var s = Start("Mira");
        Import(s, g.Read());
        Assert.Equal(.2f, Face(s, 11, "MTH_A"), 1e-3f); Assert.Equal(.8f, Face(s, 12, "MTH_A"), 1e-3f); Assert.Equal(.4f, Face(s, 24, "MTH_A"), 1e-3f);
        Assert.Equal(.5f + .25f, Face(s, 12, "MTH_O"), 1e-3f); Assert.Equal(.3f, Face(s, 12, "MTH_U"), 1e-3f);
    }

    [Theory, InlineData(5121), InlineData(5123), InlineData(0)]
    public void GltfValuesCanBePackedSmallOrLeftOut(int kind)
    {
        var g = new Glb();
        float[] values = [0, 1, 0, .2f]; // two shapes at two times
        int output = kind switch
        {
            5121 => g.Put("SCALAR", 4, kind, [.. values.Select(v => (byte)MathF.Round(v * 255))]),
            5123 => g.Put("SCALAR", 4, kind, MemoryMarshal.AsBytes<ushort>(values.Select(v => (ushort)MathF.Round(v * 65535)).ToArray()).ToArray()),
            _ => g.Accessor(new()
            {
                ["componentType"] = 5126, ["count"] = 4, ["type"] = "SCALAR",
                ["sparse"] = new JsonObject
                {
                    ["count"] = 2, ["indices"] = new JsonObject { ["bufferView"] = g.View([1, 3]), ["componentType"] = 5121 },
                    ["values"] = new JsonObject { ["bufferView"] = g.View(MemoryMarshal.AsBytes<float>(new[] { 1, .2f }).ToArray()) }
                }
            })
        };
        g.Channel(g.Mesh(["MTH_A", "MTH_O"]), "weights", [0, 1], output);
        var s = Start("Mira");
        Import(s, g.Read());
        Assert.Equal(1, Face(s, 0, "MTH_O"), 1e-3f); Assert.Equal(.6f, Face(s, 12, "MTH_O"), 1e-3f); Assert.Equal(.2f, Face(s, 24, "MTH_O"), 1e-3f);
        Assert.Equal(["f/MTH_O"], Faces(s)); // the other never moves
    }

    [Fact]
    public void AShapeHeldByAMeshThatDoesNotMoveCounts()
    {
        var g = new Glb().Says(["MTH_A"], [0, 1], 0, 1);
        g.Mesh(["BRW_Angry", "MTH_A"], [.7f, .3f]);
        var s = Start("Mira");
        var report = Import(s, g.Read());
        Assert.Equal(.7f, Face(s, 12, "BRW_Angry"), 1e-3f);
        // Two meshes with the same shape: the one that says more counts.
        Assert.Equal(.3f, Face(s, 0, "MTH_A"), 1e-3f); Assert.Equal(1, Face(s, 24, "MTH_A"), 1e-3f);
        Assert.Contains("The face came in too (1 movement).", report.Notes);
    }

    [Theory, InlineData("Mira"), InlineData("nyx")]
    public void OurOwnExportComesBackWithItsFace(string who)
    {
        var s = Start(who);
        s.Run("wave");
        foreach (var (frame, joy, a) in new[] { (0, 0f, .5f), (12, .6f, 0f), (24, .25f, 1f) })
        {
            s.Scene.Seek(frame);
            s.Scene.Values["f/ALL_Joy"] = joy; s.Scene.Values["f/MTH_A"] = a; s.Scene.Values["f/EYE_Close"] = joy;
            s.Scene.Key(frame);
        }
        var wanted = new Dictionary<int, float[]>();
        foreach (int f in new[] { 0, 5, 12, 20, 24 }) { s.Scene.Seek(f); wanted[f] = s.Rig.Face(s.Scene); }
        s.Rig.Update(s.Scene);
        var file = MotionGltf.Read(Export.Glb(s.Scene, s.Rig), null); file.Check();
        s.Scene.Values["f/" + LipSync.Speech[2..]] = 1; // must not mix the mouth a second time
        Import(s, file, new() { Name = "Back" });
        foreach (var (f, face) in wanted)
        {
            s.Scene.Seek(f);
            var got = s.Rig.Face(s.Scene);
            for (int i = 0; i < face.Length; i++) Assert.True(Math.Abs(face[i] - got[i]) < 2e-3f, $"{s.Rig.Expressions[i]} at {f}: {face[i]} became {got[i]}");
        }
    }

    // ---- VRMA ---------------------------------------------------------------------------

    static Glb Vrma(params (string Kind, string Name, float[] Side)[] says) => Vrma(true, says);
    static Glb Vrma(bool body, params (string Kind, string Name, float[] Side)[] says)
    {
        var g = new Glb(body: body);
        var expressions = new JsonObject { ["preset"] = new JsonObject(), ["custom"] = new JsonObject() };
        foreach (var (kind, name, side) in says)
        {
            int node = g.Node(new() { ["name"] = name });
            expressions[kind]![name] = new JsonObject { ["node"] = node };
            g.Track(node, "translation", [.. side.Select((_, i) => i / (side.Length - 1f))], "VEC3", [.. side.SelectMany(x => new[] { x, 5, 5 })]);
        }
        g.Json["extensions"] = new JsonObject
        {
            ["VRMC_vrm_animation"] = new JsonObject
            {
                ["humanoid"] = new JsonObject { ["humanBones"] = new JsonObject(Body.Select((b, i) => KeyValuePair.Create<string, JsonNode?>(Ours(b.Name), new JsonObject { ["node"] = i }))) },
                ["expressions"] = expressions
            }
        };
        return g;
    }

    [Fact]
    public void VrmaPresetsAndCustomExpressionsComeIn()
    {
        var s = Start("Mira");
        s.Scene.OwnExpressions = [new() { Name = "Smirk", Mix = [new("MTH_Up", 1)] }];
        s.Rig.Update(s.Scene);
        var report = Import(s, Vrma(("preset", "happy", [0, 1]), ("preset", "aa", [1, 0]), ("custom", "Smirk", [0, .5f]), ("custom", "JawOpen", [.25f, .25f]), ("custom", "Wings", [0, 1]), ("preset", "lookUp", [0, 1])).Read());
        // A mood leaves most of the mouth to speech, as it does in our own avatar files.
        Assert.Equal(1, Face(s, 24, "EYE_Joy"), 1e-3f); Assert.Equal(1, Face(s, 24, "BRW_Joy"), 1e-3f); Assert.Equal(.4f, Face(s, 24, "MTH_Joy"), 1e-3f);
        Assert.Equal(.5f, Face(s, 24, "Smirk"), 1e-3f);
        // aa and JawOpen both open the mouth. The stronger one counts, not the two together.
        Assert.Equal(1, Face(s, 0, "MTH_A"), 1e-3f); Assert.Equal(.5f, Face(s, 12, "MTH_A"), 1e-3f); Assert.Equal(.25f, Face(s, 24, "MTH_A"), 1e-3f);
        Assert.Contains("4 of the 6 face movements in the file came in.", report.Notes);
        Assert.Contains(report.Notes, n => n.Contains("no shape for: where the eyes look."));
        Assert.Contains(report.Notes, n => n.Contains("not recognised: Wings."));
    }

    [Fact]
    public void AnOwnExpressionStandsInForThePresetItWasGiven()
    {
        var s = Start("Mira");
        s.Scene.OwnExpressions = [new() { Name = "Grin", Mix = [new("MTH_Up", 1)], VrmSlot = "Joy" }];
        s.Rig.Update(s.Scene);
        Import(s, Vrma(("preset", "happy", [0, 1])).Read());
        Assert.Equal(["f/Grin"], Faces(s));
        Assert.Equal(1, Face(s, 24, "Grin"), 1e-3f);
    }

    // ---- Names --------------------------------------------------------------------------

    [Theory]
    [InlineData("eyeBlinkLeft", "EYE_Close_L", 1), InlineData("eyeBlink_R", "EYE_Close_R", 1), InlineData("Face.EyeBlinkLeft", "EYE_Close_L", 1), InlineData("blink", "EYE_Close", 1), InlineData("Blink_Left", "EYE_Close_L", 1)]
    [InlineData("M_F00_000_00_Fcl_MTH_O", "MTH_O", 1), InlineData("mth_a", "MTH_A", 1), InlineData("ou", "MTH_U", 1), InlineData("viseme_E", "MTH_E", 1), InlineData("vrc.v_ih", "MTH_I", 1), InlineData("viseme_SS", "MTH_I", .4f)]
    [InlineData("jawOpen", "MTH_A", 1), InlineData("mouthFunnel", "MTH_O", .75f), InlineData("browInnerUp", "BRW_Sorrow", 1), InlineData("blendShape1.mouthPucker", "MTH_U", 1), InlineData("Fcl_EYE_Fun", "Eye_Fun", 1), InlineData("mouthSmileLeft", "MTH_Fun", .5f)]
    [InlineData("jawOpen.001", "MTH_A", 1), InlineData("Face.eyeBlink_L.012", "EYE_Close_L", 1), InlineData("jawOpen_L", "MTH_A", .5f), InlineData("mouthPucker_R.001", "MTH_U", .5f), InlineData("browInnerUpLeft", "BRW_Sorrow", .5f)]
    public void NamesFromOtherProgramsAreRecognised(string theirs, string ours, float amount)
    {
        var s = Start("Mira");
        var report = Import(s, new Glb().Says([theirs], [0, 1], 0, 1).Read());
        Assert.Equal(["f/" + ours], Faces(s));
        Assert.Equal(amount, Face(s, 24, ours), 1e-3f);
        Assert.Contains("The face came in too (1 movement).", report.Notes);
    }

    [Fact]
    public void EveryTrackingShapeIsKnownAndEveryTargetExists()
    {
        var s = Start("Mira");
        var names = FaceTracking.Names;
        var report = Import(s, new Glb().Says(names, [0, 1], [.. names.Select(_ => 0f), .. names.Select(_ => 1f)]).Read());
        Assert.DoesNotContain(report.Notes, n => n.Contains("not recognised"));
        Assert.All(Faces(s), f => Assert.Contains(f[2..], s.Rig.Expressions));
        Assert.All(s.Scene.Keys.Values.SelectMany(k => k).Where(k => k.Key.StartsWith("f/")), k => Assert.InRange(k.Value, 0, 1));
    }

    [Fact]
    public void BothSidesAddUpAndMeetingLipsCloseTheMouth()
    {
        var s = Start("Mira");
        Import(s, new Glb().Says(["mouthSmileLeft", "mouthSmileRight", "jawOpen", "mouthClose"], [0, 1], 1, 0, .8f, 0, 1, 1, .8f, .8f).Read());
        Assert.Equal(.5f, Face(s, 0, "MTH_Fun"), 1e-3f); Assert.Equal(1, Face(s, 24, "MTH_Fun"), 1e-3f);
        Assert.Equal(.8f, Face(s, 0, "MTH_A"), 1e-3f); Assert.Equal(0, Face(s, 24, "MTH_A"), 1e-3f);
    }

    [Fact]
    public void TwoHalvesMakeAWholeButNotOnTopOfTheWhole()
    {
        var s = Start("Mira");
        Import(s, new Glb().Says(["jawOpen_L", "jawOpen_R"], [0, 1], 0, .6f, 1, 1).Read());
        Assert.Equal(.3f, Face(s, 0, "MTH_A"), 1e-3f); Assert.Equal(1, Face(s, 24, "MTH_A"), 1e-3f);
        s = Start("Mira");
        Import(s, new Glb().Says(["jawOpen", "jawOpen.001", "jawOpen_L", "jawOpen_R"], [0, 1], 0, 0, 0, 0, .5f, .5f, .5f, .5f).Read());
        Assert.Equal(.5f, Face(s, 24, "MTH_A"), 1e-3f);
    }

    [Fact]
    public void ValuesStayBetweenNothingAndAllOfIt()
    {
        var s = Start("Mira");
        Import(s, new Glb().Says(["MTH_A", "MTH_O", "jawOpen", "mouthLowerDownLeft"], [0, 1], -3, 7, 0, 0, .5f, -.5f, 1, 1).Read());
        Assert.All(s.Scene.Keys.Values, k => { Assert.InRange(k["f/MTH_A"], 0, 1); Assert.InRange(k["f/MTH_O"], 0, 1); });
        Assert.Equal(1, Face(s, 0, "MTH_O"), 1e-3f); Assert.Equal(1, Face(s, 24, "MTH_A"), 1e-3f);
    }

    [Fact]
    public void ABlinkDuringASmileClosesTheEyesOnlyOnce()
    {
        var s = Start("Mira");
        Import(s, Vrma(("preset", "happy", [1, 1]), ("preset", "blink", [0, 1]), ("preset", "blinkLeft", [0, 1])).Read());
        Assert.Equal(1, Face(s, 0, "EYE_Joy"), 1e-3f);
        Assert.Equal((1, 0, 0), (Face(s, 24, "EYE_Close"), Face(s, 24, "EYE_Close_L"), Face(s, 24, "EYE_Joy")));
    }

    // ---- Settings and what stays the same -----------------------------------------------

    [Fact]
    public void PartOfAnAnimationTakesThatPartOfTheFace()
    {
        var s = Start("Mira");
        var file = new Glb(2).Says(["MTH_A"], [0, 2], 0, 1).Read();
        Assert.Equal(12, Import(s, file, new() { From = 1, To = 1.5f }).Frames);
        Assert.Equal(.5f, Face(s, 0, "MTH_A"), 1e-3f); Assert.Equal(.75f, Face(s, 12, "MTH_A"), 1e-3f);
    }

    [Fact]
    public void TheFaceStaysInStepWhenTheFirstFrameIsLeftOut()
    {
        // The arms are down but for the very first frame, which is the neutral pose.
        var g = new Glb().Says(["MTH_A"], [0, 1], 0, 1);
        float half = MathF.Sqrt(.5f);
        foreach (var (arm, way) in new[] { (10, -half), (13, half) })
            g.Track(arm, "rotation", [0, 1 / 24f, 1], "VEC4", [0, 0, 0, 1, 0, 0, way, half, 0, 0, way, half]);
        var s = Start("Mira");
        var report = Import(s, g.Read());
        Assert.Contains(report.Notes, n => n.Contains("first frame"));
        Assert.Equal(23, report.Frames);
        Assert.Equal(1 / 24f, Face(s, 0, "MTH_A"), 1e-3f); Assert.Equal(1, Face(s, 23, "MTH_A"), 1e-3f);
    }

    [Fact]
    public void AFaceThatGoesOnAfterTheBodyIsNotCutOff()
    {
        var file = new Glb().Says(["MTH_A"], [0, 2, 9], 0, 1, 1).Read();
        var s = Start("Mira");
        Assert.Equal(48, Import(s, file).Frames); // and no longer than it moves
        Assert.Equal(.75f, Face(s, 36, "MTH_A"), 1e-3f);
        Assert.Equal(24, Import(s, file, new() { NoFace = true, Name = "Body" }).Frames);
        Assert.Equal(24, Import(Start("Wren"), file).Frames);
        Assert.Contains(Import(s, file, new() { Name = "Again" }).Notes, n => n.Contains("after the body stops at 1 seconds"));
        Assert.DoesNotContain(Import(s, file, new() { To = 1, Name = "Short" }).Notes, n => n.Contains("after the body stops"));
    }

    [Fact]
    public void AVeryLongFaceDoesNotKeepAShortBodyOut()
    {
        var file = new Glb().Says(["MTH_A"], [0, 200], 0, 1).Read();
        var s = Start("Mira");
        var report = Import(s, file);
        Assert.Equal(2400, report.Frames);
        Assert.Equal(.5f, Face(s, 2400, "MTH_A"), 1e-3f);
        Assert.Contains(report.Notes, n => n.Contains("until 200 seconds") && n.Contains("cut off at 100."));
        Assert.Contains(report.Notes, n => n.Contains("after the body stops"));
        Assert.Equal(2400, Import(s, file, new() { From = 50, Name = "Later" }).Frames);
        Assert.Equal(1, Face(s, 2400, "MTH_A") + .25f, 1e-3f);
        // What was asked for in so many words is still refused, and so is a body that is too long.
        Assert.Contains("can hold 100", Assert.Throws<InvalidOperationException>(() => Import(s, file, new() { To = 150 })).Message);
        Assert.Contains("can hold 100", Assert.Throws<InvalidOperationException>(() => Import(s, new Glb(120).Says(["MTH_A"], [0, 200], 0, 1).Read())).Message);
    }

    // ---- A face kept apart from the body ------------------------------------------------

    static void PairsUp(MotionFile file)
    {
        var s = Start("Mira");
        var report = Import(s, file);
        Assert.Equal(24, report.Frames); Assert.Empty(Faces(s));
        Assert.Contains(report.Notes, n => n.Contains("only moves the face: KeyAction.") && n.Contains("face \"KeyAction\""));
        report = Import(s, file.WithFace("keyaction"), new() { Name = "Both" });
        // The face starts together with the body, whatever time its own first key has.
        Assert.Equal(0, Face(s, 0, "MTH_A")); Assert.Equal(.5f, Face(s, 12, "MTH_A"), 1e-3f); Assert.Equal(1, Face(s, 24, "MTH_A"), 1e-3f);
        Assert.Contains("The face came in too (1 movement).", report.Notes);
        Assert.DoesNotContain(report.Notes, n => n.Contains("import again"));
        Assert.Contains("It has: KeyAction.", Assert.Throws<InvalidOperationException>(() => file.WithFace("Nope")).Message);
    }
    [Fact]
    public void AFaceInAnAnimationOfItsOwnCanBeLaidOverTheBody()
    {
        PairsUp(new Glb().Another("KeyAction").Says(["MTH_A"], [2, 3], 0, 1).Read());
        PairsUp(ReadFbx(Fbx(false, [("jawOpen", 0, [2, 3], [0, 100])], apart: "KeyAction")));
        // Where both move the same shape, the one asked for counts, and the rest stays.
        var s = Start("Mira");
        Import(s, new Glb().Says(["MTH_A", "MTH_O"], [0, 1], 1, 1, 1, 1).Another("KeyAction").Says(["MTH_A"], [0, 1], 0, .5f).Read().WithFace("KeyAction"));
        Assert.Equal((0, 1), (Face(s, 0, "MTH_A"), Face(s, 0, "MTH_O")));
    }

    [Fact]
    public void TheInstructionLaysAFaceOverABody()
    {
        string folder = Directory.CreateTempSubdirectory("arig-face").FullName;
        try
        {
            File.WriteAllBytes(Path.Combine(folder, "talk.glb"), new Glb().Another("KeyAction").Says(["MTH_A"], [0, 1], 0, 1).Bytes());
            File.WriteAllBytes(Path.Combine(folder, "bad.glb"), new Glb().Says(["MTH_A"], [0, 1], 0, float.NaN).Bytes());
            var s = Start("Mira"); s.Folder = folder;
            s.Run("motion list talk.glb"); Assert.Contains("Talk (1 seconds)", s.Log[^1]); Assert.Contains("only move the face", s.Log[^1]); Assert.Contains("KeyAction", s.Log[^1]);
            s.Run("motion list bad.glb"); Assert.Contains("Talk (1 seconds)", s.Log[^1]);
            string No(string line) => Assert.Throws<InvalidOperationException>(() => s.Run(line)).Message;
            Assert.Contains("\"KeyAction\" only moves the face", No("motion import talk.glb take KeyAction"));
            Assert.Contains("either face or no-face", No("motion import talk.glb face KeyAction no-face"));
            Assert.Contains("needs something after it", No("motion import talk.glb face"));
            s.Run("motion import talk.glb as Sad face take Talk"); Assert.Equal("Sad face", s.Scene.Clip); Assert.Empty(Faces(s));
            s.Run("motion import talk.glb take Talk face KeyAction as Loud"); Assert.Equal("Loud", s.Scene.Clip); Assert.Equal(["f/MTH_A"], Faces(s));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void AVrmaWithOnlyExpressionsComesInWithAStillBody()
    {
        var s = Start("Mira");
        Assert.Equal(24, Import(s, Vrma(body: false, ("preset", "aa", [0, 1])).Read()).Frames);
        Assert.Equal(1, Face(s, 24, "MTH_A"), 1e-3f);
        static IEnumerable<KeyValuePair<string, float>> Body(Dictionary<string, float> key) => key.Where(k => k.Key[0] != 'f').OrderBy(k => k.Key);
        Assert.All(s.Scene.Keys.Values, k => Assert.Equal(Body(s.Scene.Keys[0]), Body(k)));
    }

    [Fact]
    public void WithoutAFaceInTheFileTheExpressionStays()
    {
        static string Body(Session s) => System.Text.Json.JsonSerializer.Serialize(s.Scene.Keys.Select(k => k.Value.Where(v => v.Key[0] != 'f').OrderBy(v => v.Key)));
        var plain = Start("Mira"); var off = Start("Mira"); var on = Start("Mira"); var still = Start("Mira"); var strange = Start("Mira");
        foreach (var s in new[] { plain, off, on, still, strange }) s.Run("face ALL_Joy 0.5");
        Assert.Empty(Import(plain, new Glb().Read()).Notes);
        // Many programs write every shape even when none of them moves.
        Assert.Empty(Import(still, new Glb().Says(["MTH_A", "MTH_O"], [0, 1], 0, 0, 0, 0).Read()).Notes);
        var talk = new Glb().Says(["MTH_A"], [0, 1], 0, 1).Read();
        Assert.Empty(Import(off, talk, new() { NoFace = true }).Notes);
        Assert.Contains(Import(strange, new Glb().Says(["Belly", "cheekPuff"], [0, 1], 0, 0, 1, 1).Read()).Notes, n => n.Contains("stays as it was"));
        Import(on, talk);
        foreach (var s in new[] { plain, off, still, strange })
        {
            Assert.Equal(["f/ALL_Joy"], Faces(s));
            Assert.All(s.Scene.Keys.Values, k => Assert.Equal(.5f, k["f/ALL_Joy"]));
            Assert.Equal(Body(plain), Body(s));
        }
        // The file's own face takes the place of the whole expression, and the body does not notice.
        Assert.Equal(["f/MTH_A"], Faces(on));
        Assert.Equal(0, on.Scene.Get("f/ALL_Joy"));
        Assert.Equal(Body(plain), Body(on));
    }

    [Fact]
    public void ACharacterWithoutFaceShapesGetsTheBodyAndANote()
    {
        var s = Start("Wren");
        var report = Import(s, new Glb().Says(["MTH_A"], [0, 1], 0, 1).Read());
        Assert.Equal(24, report.Frames);
        Assert.Empty(Faces(s));
        Assert.Contains(report.Notes, n => n.Contains("no shapes that can move"));
    }

    [Fact]
    public void TheInstructionHasASettingForTheFace()
    {
        string folder = Directory.CreateTempSubdirectory("arig-face").FullName;
        try
        {
            File.WriteAllBytes(Path.Combine(folder, "talk.glb"), new Glb().Says(["MTH_A", ""], [0, 1], 0, 0, 1, 1).Bytes());
            var s = Start("Mira"); s.Folder = folder;
            s.Run("motion import talk.glb as Quiet no-face");
            Assert.Equal("Quiet", s.Scene.Clip); Assert.Empty(Faces(s));
            s.Run("motion import talk.glb as Loud");
            Assert.Equal(["f/MTH_A"], Faces(s));
            Assert.Contains(s.Log, l => l.Contains("1 of the 2 face movements")); Assert.Contains(s.Log, l => l.Contains("1 face shape has no name"));
            s.Run("undo"); Assert.Equal("Quiet", s.Scene.Clip);
        }
        finally { Directory.Delete(folder, true); }
    }

    // ---- FBX ----------------------------------------------------------------------------

    const long Second = 46186158000;
    sealed class Item(string name, params object[] values)
    {
        public readonly string Name = name;
        public readonly object[] Values = values;
        public List<Item> Items = [];
        public Item With(params Item[] items) { Items.AddRange(items); return this; }
    }
    // The body, turning its head for a second, and face shapes that go in straight lines.
    static byte[] Fbx(bool text, (string Name, double Still, double[] Times, float[] Percent)[] shapes, double? stop = null, bool body = true, string? apart = null)
    {
        Item objects = new("Objects"), links = new("Connections");
        long next = 100;
        long Add(string kind, string name, string type, params Item[] inside) { objects.With(new Item(kind, ++next, name, type).With(inside)); return next; }
        void Link(long from, long to, string? property = null) => links.With(property == null ? new Item("C", "OO", from, to) : new Item("C", "OP", from, to, property));
        static Item P(string name, params object[] values) => new("P", [name, "", "", "A", .. values]);
        long stack = Add("AnimationStack", "AnimStack::Talk", "", new Item("Properties70").With(stop is { } s ? [P("LocalStop", (long)(s * Second))] : [])), layer = Add("AnimationLayer", "AnimLayer::Base", "");
        Link(layer, stack);
        var shared = new Dictionary<float[], long>(); // shapes given the very same list share one curve
        void Curve(long target, string property, string axis, double[] times, float[] values)
        {
            long node = Add("AnimationCurveNode", "AnimCurveNode::N", "");
            if (!shared.TryGetValue(values, out long curve)) shared[values] = curve = Add("AnimationCurve", "AnimCurve::", "",
                new Item("KeyTime", times.Select(t => (long)(t * Second)).ToArray()), new Item("KeyValueFloat", values), new Item("KeyAttrFlags", new[] { 4 }), new Item("KeyAttrDataFloat", new float[4]), new Item("KeyAttrRefCount", new[] { times.Length }));
            Link(node, layer); Link(node, target, property); Link(curve, node, axis);
        }
        var ids = new List<long>();
        foreach (var (name, parent, at) in Body)
        {
            ids.Add(Add("Model", "Model::" + name, "LimbNode", new Item("Properties70").With(P("Lcl Translation", (double)at.X, (double)at.Y, (double)at.Z))));
            Link(ids[^1], parent < 0 ? 0 : ids[parent]);
        }
        if (body) Curve(ids[3], "Lcl Rotation", "d|Y", [0, 1], [0, 10]);
        if (apart != null) Link(layer = Add("AnimationLayer", "AnimLayer::Base", ""), Add("AnimationStack", "AnimStack::" + apart, "", new Item("Properties70")));
        long face = Add("Deformer", "Deformer::Face", "BlendShape");
        foreach (var (name, still, times, percent) in shapes)
        {
            long channel = Add("Deformer", "SubDeformer::" + name, "BlendShapeChannel", new Item("DeformPercent", still));
            Link(channel, face);
            if (times.Length > 0) Curve(channel, "DeformPercent", "d|DeformPercent", times, percent);
        }
        Item[] all = [new Item("FBXHeaderExtension").With(new Item("FBXHeaderVersion", 1003), new Item("FBXVersion", 7400)), objects, links];
        return text ? Written(all) : Packed(all);
    }
    static byte[] Packed(Item[] all)
    {
        var stream = new MemoryStream(); var w = new BinaryWriter(stream);
        w.Write("Kaydara FBX Binary  \0\x1a\0"u8); w.Write(7400);
        void Many<T>(char kind, T[] a) where T : unmanaged
        {
            var bytes = new MemoryStream();
            using (var z = new ZLibStream(bytes, CompressionLevel.Optimal, true)) z.Write(MemoryMarshal.AsBytes<T>(a));
            w.Write((byte)kind); w.Write(a.Length); w.Write(1); w.Write((int)bytes.Length); w.Write(bytes.ToArray());
        }
        void Write(Item item)
        {
            long start = stream.Position;
            w.Write(new byte[12]); w.Write((byte)item.Name.Length); w.Write(Encoding.ASCII.GetBytes(item.Name));
            long from = stream.Position;
            foreach (object value in item.Values)
                switch (value)
                {
                    case int i: w.Write((byte)'I'); w.Write(i); break;
                    case long l: w.Write((byte)'L'); w.Write(l); break;
                    case double d: w.Write((byte)'D'); w.Write(d); break;
                    case float[] a: Many('f', a); break;
                    case long[] a: Many('l', a); break;
                    case int[] a: Many('i', a); break;
                    case string s:
                        int mark = s.IndexOf("::", StringComparison.Ordinal);
                        var text = Encoding.UTF8.GetBytes(mark < 0 ? s : s[(mark + 2)..] + "\0\u0001" + s[..mark]);
                        w.Write((byte)'S'); w.Write(text.Length); w.Write(text); break;
                }
            long to = stream.Position;
            if (item.Items.Count > 0) { foreach (var child in item.Items) Write(child); w.Write(new byte[13]); }
            long end = stream.Position;
            stream.Position = start; w.Write((uint)end); w.Write(item.Values.Length); w.Write((uint)(to - from)); stream.Position = end;
        }
        foreach (var item in all) Write(item);
        w.Write(new byte[13]);
        return stream.ToArray();
    }
    static byte[] Written(Item[] all)
    {
        var text = new StringBuilder("; FBX 7.4.0 project file\n");
        static string Number(object n) => ((IFormattable)n).ToString(null, System.Globalization.CultureInfo.InvariantCulture);
        void Write(Item item)
        {
            text.Append(item.Name).Append(": ").AppendJoin(", ", item.Values.Select(v => v switch { string s => $"\"{s}\"", Array a => $"*{a.Length} {{\na: {string.Join(",", a.Cast<object>().Select(Number))}\n}}", _ => Number(v) }));
            if (item.Items.Count > 0) { text.Append(" {\n"); foreach (var child in item.Items) Write(child); text.Append('}'); }
            text.Append('\n');
        }
        foreach (var item in all) Write(item);
        return Encoding.UTF8.GetBytes(text.ToString());
    }
    static MotionFile ReadFbx(byte[] data) { var f = MotionFbx.Read(data); f.Check(); return f; }

    [Theory, InlineData(false), InlineData(true)]
    public void FbxFaceShapesComeIn(bool text)
    {
        var s = Start("Mira");
        var report = Import(s, ReadFbx(Fbx(text, [("head.jawOpen", 0, [0, .5, 1], [0, 100, 50]), ("eyeBlink_L", 0, [0, 1], [150, -20]), ("BRW_Angry", 30, [], []), ("Tail", 0, [0, 1], [0, 100])])));
        Assert.Equal(24, report.Frames);
        Assert.Equal(.5f, Face(s, 6, "MTH_A"), 1e-3f); Assert.Equal(1, Face(s, 12, "MTH_A"), 1e-3f); Assert.Equal(.5f, Face(s, 24, "MTH_A"), 1e-3f);
        Assert.Equal(1, Face(s, 0, "EYE_Close_L"), 1e-3f); Assert.Equal(0, Face(s, 24, "EYE_Close_L"));
        Assert.Equal(.3f, Face(s, 12, "BRW_Angry"), 1e-3f);
        Assert.Contains("2 of the 3 face movements in the file came in.", report.Notes);
        Assert.Contains(report.Notes, n => n.Contains("not recognised: Tail."));
    }

    [Fact]
    public void FbxFaceStopsWhereTheFileSaysTheAnimationStops()
    {
        (string, double, double[], float[])[] longer = [("jawOpen", 0, [0, 2], [0, 100])];
        Assert.Equal(48, Import(Start("Mira"), ReadFbx(Fbx(false, longer))).Frames);
        Assert.Equal(24, Import(Start("Mira"), ReadFbx(Fbx(false, longer, stop: 1))).Frames);
    }

    [Fact]
    public void ManyFbxShapesOnOneLongCurveAreReadOnce()
    {
        // Looking through all of it for every shape would take minutes.
        const int long_ = 3_000_000;
        double[] times = [.. Enumerable.Range(0, long_).Select(i => i * 1e-6)];
        var (zeros, same) = (new float[long_], new float[long_]);
        Array.Fill(same, 50);
        var data = Fbx(false, [.. Enumerable.Range(0, 20_000).Select(i => ("Shape" + i, 0d, times, i % 2 == 0 ? zeros : same)), ("jawOpen", 0, [0, 1], [0, 100])]);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(10_001, ReadFbx(data).Takes[0].Face.Length);
        Assert.True(clock.Elapsed.TotalSeconds < 10, $"{clock.Elapsed.TotalSeconds} seconds");
    }

    // ---- Damaged files ------------------------------------------------------------------

    [Fact]
    public void AFileThatOnlyMovesTheFaceSaysSo()
    {
        Assert.Contains("only moves the face", Assert.Throws<InvalidDataException>(() => new Glb(body: false).Says(["MTH_A"], [0, 1], 0, 1).Read()).Message);
        Assert.Contains("only moves the face", Assert.Throws<InvalidDataException>(() => ReadFbx(Fbx(false, [("jawOpen", 0, [0, 1], [0, 100])], body: false))).Message);
    }

    [Fact]
    public void ADamagedFaceIsLeftOutAndTheRestComesIn()
    {
        // The body and the face shape that is fine come in whatever is wrong with the other one.
        void LeftOut(Action<Glb> harm)
        {
            var g = new Glb().Says(["MTH_O"], [0, 1], 0, 1); harm(g);
            var s = Start("Mira");
            var report = Import(s, g.Read());
            Assert.Equal(24, report.Frames);
            Assert.Equal(1, Face(s, 24, "MTH_O"), 1e-3f);
            Assert.Single(report.Notes, n => n == MotionFace.Damaged);
        }
        LeftOut(g => g.Says(["A", "E"], [0, 1], 0, 0, 1)); // three numbers for two times
        LeftOut(g => g.Says(["A"], [1, 0], 0, 1)); // time runs backwards
        LeftOut(g => g.Says(["A"], [0, 1], 0, float.NaN));
        LeftOut(g => g.Track(999, "weights", [0, 1], "SCALAR", [0, 1]));
        LeftOut(g => g.Channel(3, "weights", [0, 1], 999));
        LeftOut(g => g.Channel(g.Node(new() { ["mesh"] = 50 }), "weights", [0, 1], g.Put("SCALAR", 2, 5121, [0, 255])));
        LeftOut(g => g.Channel(3, "weights", [0, 1], g.Put("SCALAR", 200, 5126, [0, 0, 0, 0]))); // more numbers than there are
        LeftOut(g => g.Json["extensions"] = new JsonObject { ["VRMC_vrm_animation"] = new JsonObject { ["expressions"] = new JsonObject { ["preset"] = new JsonArray(1) } } });
        LeftOut(g => g.Channel(3, "weights", [0], g.Put("SCALAR", 150_000, 5121, [.. Enumerable.Repeat((byte)255, 150_000)])));
        // One long list used again and again costs a file nothing to write.
        LeftOut(g => { int all = g.Put("SCALAR", 5_000_000, 5121, new byte[5_000_000]); for (int i = 0; i < 12; i++) g.Channel(i, "weights", [0], all); });
        // A damaged expression node harms no joint, and a mesh that only stands there harms nothing.
        LeftOut(g =>
        {
            int node = g.Node(new() { ["name"] = "aa" });
            g.Track(node, "translation", [0, 1], "VEC3", [0, 0, 0, float.NaN, 0, 0]);
            g.Json["extensions"] = new JsonObject { ["VRMC_vrm_animation"] = new JsonObject { ["expressions"] = new JsonObject { ["preset"] = new JsonObject { ["aa"] = new JsonObject { ["node"] = node } } } } };
        });
        LeftOut(g => g.Node(new() { ["mesh"] = 70 }));
        // A face too long to read leaves room for the body after it.
        LeftOut(g =>
        {
            for (int i = 0; i < 2; i++) g.Channel(i, "weights", [0], g.Put("SCALAR", 25_000_000, 5121, new byte[25_000_000]));
            g.Track(2, "rotation", [0, 1], "VEC4", [0, 0, 0, 1, 0, 0, 0, 1]);
        });
        // The body itself is another matter.
        void Refused(Action<Glb> harm)
        {
            var g = new Glb().Says(["MTH_O"], [0, 1], 0, 1); harm(g);
            Assert.Contains("damaged", Assert.Throws<InvalidDataException>(() => g.Read()).Message);
        }
        Refused(g => g.Track(2, "rotation", [0, 1], "VEC4", [0, 0, 0, 1, 0, 0, 0, float.NaN]));
        Refused(g => g.Track(2, "rotation", [1, 1], "VEC4", [0, 0, 0, 1, 0, 0, 0, 1]));
        Refused(g => g.Track(2, "translation", [0, 1], "VEC3", [0, 0, 0]));
        // Two keys at one time are a jump, not damage.
        var jump = Start("Mira");
        Assert.DoesNotContain(MotionFace.Damaged, Import(jump, new Glb().Says(["MTH_A"], [0, .5f, .5f, 1], .2f, .2f, .8f, .8f).Read()).Notes);
        Assert.Equal((.2f, .8f), (Face(jump, 11, "MTH_A"), Face(jump, 12, "MTH_A")));
        // Notes about the model that are not names of shapes do no harm.
        var odd = new Glb(); int node = odd.Mesh(null); odd.Json["meshes"]![0]!["extras"] = "made by hand"; odd.Track(node, "weights", [0, 1], "SCALAR", [0, 1]);
        Assert.Contains(Import(Start("Mira"), odd.Read()).Notes, n => n.Contains("no name"));
    }

    [Fact]
    public void ADamagedFbxFaceIsLeftOutAndTheRestComesIn()
    {
        void LeftOut((string, double, double[], float[]) bad)
        {
            var s = Start("Mira");
            var file = ReadFbx(Fbx(false, [bad, ("jawOpen", 0, [0, 1], [0, 100])]));
            var report = Import(s, file);
            Assert.Equal(["f/MTH_A"], Faces(s)); Assert.Equal(1, Face(s, 24, "MTH_A"), 1e-3f);
            Assert.Contains(MotionFace.Damaged, report.Notes);
        }
        LeftOut(("MTH_O", 0, [0, 1], [0, float.NaN]));
        LeftOut(("MTH_O", 0, [0, 1], [0, 1, 2]));
        LeftOut(("MTH_O", 0, [1, 0], [0, 1]));
        LeftOut(("MTH_O", double.NaN, [], []));
        LeftOut(("MTH_O", double.NaN, [0, 1], [0, 100]));
    }

    [Fact]
    public void AScrambledFileNeverFailsInAnyOtherWay()
    {
        var random = new Random(11);
        var s = Start("Mira");
        var gltf = Vrma(("preset", "happy", [0, 1, .5f]), ("custom", "JawOpen", [.25f, .5f])).Says(["MTH_A", "eyeBlinkLeft"], [0, 1], 0, 0, 1, 1).Another("Key").Says(["MTH_O"], [0, 1], 0, 1).Bytes();
        var fbx = Fbx(false, [("jawOpen", 0, [0, .5, 1], [0, 100, 50]), ("BRW_Angry", 30, [], [])]);
        foreach (var (whole, read) in new (byte[], Func<byte[], MotionFile>)[] { (gltf, d => MotionGltf.Read(d, null)), (fbx, MotionFbx.Read), (Fbx(true, [("jawOpen", 0, [0, 1], [0, 100])]), MotionFbx.Read) })
            for (int n = 0; n < 1500; n++)
            {
                var data = (byte[])whole.Clone();
                if (n % 5 == 0) data = data[..random.Next(data.Length)];
                else for (int k = random.Next(1, 8); k > 0; k--) data[random.Next(data.Length)] = (byte)random.Next(256);
                try
                {
                    var file = read(data);
                    if (file.FaceTakes.Count > 0) file = file.WithFace(file.FaceTakes[0].Name);
                    foreach (var take in file.Takes)
                    {
                        var notes = new List<string>();
                        var plan = new MotionFace.Plan(s.Scene, s.Rig, take, new(), notes);
                        var keys = new SortedDictionary<int, Dictionary<string, float>> { [0] = [], [1] = [] };
                        plan.Apply(keys, f => f * .5f);
                        Assert.All(keys.Values.SelectMany(k => k.Values), v => Assert.InRange(v, 0, 1));
                    }
                }
                catch (InvalidDataException) { }
            }
    }
}
