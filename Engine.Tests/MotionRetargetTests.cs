using System.Globalization;
using System.Text;

namespace Studio.Tests;

[Trait("Category", "Slow")]
public class MotionRetargetTests
{
    static readonly string Walk = Path.Combine(AppContext.BaseDirectory, "Fixtures", "walk-and-wave.bvh");
    static readonly (string, string)[] Limbs = [("UpperArm", "LowerArm"), ("LowerArm", "Hand"), ("UpperLeg", "LowerLeg"), ("LowerLeg", "Foot")];

    static Session Start(string character)
    {
        var s = new Session();
        s.Run((Scene.Starters.Contains(character) ? "new " : "recipe ") + character);
        return s;
    }
    static Session Figure()
    {
        var s = new Session();
        s.Run("figure height 1.4 legs 0.8 arms 1.2"); s.Run("fit");
        return s;
    }
    static V Way(Session s, string a, string b) => V.Normalize(s.Rig.World[b].Translation - s.Rig.World[a].Translation);
    static float Degrees(V a, V b) => MathF.Acos(Math.Clamp(V.Dot(V.Normalize(a), V.Normalize(b)), -1, 1)) * 180 / MathF.PI;
    static void Seek(Session s, float f) { s.Scene.Seek(f); s.Rig.Update(s.Scene); }
    static MotionReport Import(Session s, MotionFile file, MotionOptions? options = null) => Assert.Single(MotionRetarget.Import(s.Scene, s.Rig, file, options ?? new()));

    // The walk's own world already has left at +X, up at +Y and forward at +Z, so its directions compare straight away.
    static float WorstLimb(Session s, MotionFile file, Func<V, V>? turn = null, bool legs = true)
    {
        var at = MotionNames.Match(file);
        float worst = 0;
        for (int f = 0; f <= s.Scene.End; f++)
        {
            Seek(s, f);
            var pose = file.Takes[0].At(f / 24f);
            foreach (string side in new[] { "left", "right" })
                foreach (var (a, b) in Limbs.Take(legs ? 4 : 2))
                {
                    V theirs = pose[at[side + b]].Place - pose[at[side + a]].Place;
                    worst = Math.Max(worst, Degrees(turn == null ? theirs : turn(theirs), Way(s, side + a, side + b)));
                }
        }
        return worst;
    }

    [Theory]
    [InlineData("Mira"), InlineData("Nova"), InlineData("Aria"), InlineData("Wren"), InlineData("nyx"), InlineData("base-male-broad"), InlineData("figure")]
    public void EveryCharacterMovesLikeTheOriginal(string who)
    {
        var s = who == "figure" ? Figure() : Start(who);
        var file = MotionFile.Open(Walk);
        var report = Import(s, file, new() { Name = "Walk" });
        Assert.Equal(48, report.Frames);
        Assert.Empty(report.Notes);
        Assert.InRange(WorstLimb(s, file, legs: false), 0, 1);
        // Legs give a little so that the feet stay on the ground.
        Assert.InRange(WorstLimb(s, file), 0, 6);
        // It is recorded like any other clip and survives saving.
        var saved = Scene.Read(s.Scene.Pack());
        Assert.Equal("Walk", saved.Clip); Assert.Equal(49, saved.Keys.Count); Assert.Equal(1, saved.ClipCount);
    }

    [Theory, InlineData("Mira"), InlineData("Wren"), InlineData("base-male-slim"), InlineData("figure")]
    public void FeetStandStillWhileTheyAreOnTheGround(string who)
    {
        // The left foot stands from frame 0 to 14 of 24, going by how the walk was made.
        float Slide(bool loose)
        {
            var s = who == "figure" ? Figure() : Start(who);
            Import(s, MotionFile.Open(Walk), new() { LooseFeet = loose });
            float worst = 0;
            foreach (int start in new[] { 1, 25 })
            {
                Seek(s, start);
                V first = s.Rig.World["leftFoot"].Translation;
                for (int f = start + 1; f < start + 12; f++)
                {
                    Seek(s, f);
                    V now = s.Rig.World["leftFoot"].Translation;
                    worst = Math.Max(worst, new Vector2(now.X - first.X, now.Z - first.Z).Length());
                    if (!loose) Assert.Equal(first.Y, now.Y, .002f);
                }
            }
            return worst;
        }
        float held = Slide(false);
        Assert.InRange(held, 0, .002f);
        Assert.True(held <= Slide(true));
    }

    [Fact]
    public void DistanceFollowsTheLegsAndCanBeTakenOut()
    {
        float Leg(Session s) => V.Distance(s.Rig.Rest["leftUpperLeg"], s.Rig.Rest["leftLowerLeg"]) + V.Distance(s.Rig.Rest["leftLowerLeg"], s.Rig.Rest["leftFoot"]);
        foreach (string who in new[] { "Mira", "base-male-broad" })
        {
            var s = Start(who);
            float leg = Leg(s);
            Import(s, MotionFile.Open(Walk));
            Seek(s, 0); V from = s.Rig.World["hips"].Translation;
            Seek(s, 48); V to = s.Rig.World["hips"].Translation;
            Assert.Equal(1.2f / .91f * leg, to.Z - from.Z, .03f); // 120 cm on legs of 91 cm
            Import(s, MotionFile.Open(Walk), new() { InPlace = true, Name = "Stay" });
            for (int f = 0; f <= 48; f++) Assert.InRange(Math.Abs(s.Scene.Keys[f]["t/hips/z"]), 0, .03f);
        }
    }

    // Our own export, brought back in, has to give the movement we started with.
    [Theory]
    [InlineData("Mira", "neutral"), InlineData("Mira", "unreal"), InlineData("Mira", "unity"), InlineData("nyx", "unreal")]
    public void OurOwnExportsComeBackTheSame(string who, string engine)
    {
        var s = Start(who);
        s.Run("wave");
        s.Scene.Values["r/hips/y"] = 30; s.Scene.Values["r/spine/x"] = 12; s.Scene.Values["r/chest/z"] = 8; s.Scene.Values["r/upperChest/y"] = -9;
        s.Scene.Values["r/leftUpperLeg/x"] = -35; s.Scene.Values["r/leftLowerLeg/x"] = 50; s.Scene.Values["r/leftIndexProximal/z"] = -40;
        s.Scene.Key(24);
        s.Rig.Update(s.Scene);
        var wanted = Turns(s);
        var glb = Export.Glb(s.Scene, s.Rig, ExportProfiles.Find(engine), groupMaterials: who == "nyx");
        s.Rig.Update(s.Scene);
        var file = MotionGltf.Read(glb, null); file.Check();
        Import(s, file, new() { Name = "Back", LooseFeet = true });
        Assert.Equal(2, s.Scene.ClipCount);
        var got = Turns(s);
        foreach (var (key, turn) in wanted)
            Assert.True(MathF.Abs(Quaternion.Dot(turn, got[key])) > MathF.Cos(.4f * MathF.PI / 360), $"{key} is off");

        static Dictionary<(int, string), Quaternion> Turns(Session s)
        {
            var all = new Dictionary<(int, string), Quaternion>();
            foreach (int f in new[] { 0, 10, 24, 33, 60 })
            {
                Seek(s, f);
                foreach (string j in MotionNames.Ours.Where(s.Rig.World.ContainsKey)) all[(f, j)] = Quaternion.CreateFromRotationMatrix(s.Rig.World[j]);
            }
            return all;
        }
    }

    // The same movement written with other axes, units and facing has to arrive the same.
    [Theory]
    [InlineData(1, 0, 0, 90, 1), InlineData(1, 0, 0, -90, .01f), InlineData(0, 1, 0, 180, 1), InlineData(0, 1, 0, 90, 39.37f), InlineData(0, 0, 1, 90, 1)]
    public void AxesUnitsAndFacingDoNotMatter(float x, float y, float z, float degrees, float size)
    {
        var plain = MotionFile.Open(Walk);
        var q = Quaternion.CreateFromAxisAngle(new(x, y, z), degrees * MathF.PI / 180);
        Placed[] Other(Placed[] pose) => [.. pose.Select(p => new Placed(q * p.Turn, V.Transform(p.Place, q) * size))];
        var other = new MotionFile { Joints = plain.Joints, Rest = Other(plain.Rest), SureRest = true, Takes = [new("Walk", plain.Takes[0].Seconds, t => Other(plain.Takes[0].At(t)))] };
        var a = Start("Wren"); var b = Start("Wren");
        Import(a, plain); Import(b, other);
        foreach (int f in new[] { 0, 11, 30, 48 })
        {
            Seek(a, f); Seek(b, f);
            foreach (string j in new[] { "head", "leftHand", "rightHand", "leftFoot", "rightFoot" })
                Assert.InRange(V.Distance(a.Rig.World[j].Translation, b.Rig.World[j].Translation), 0, .004f);
        }
    }

    [Fact]
    public void FacingForwardTurnsTheWholeMovement()
    {
        var plain = MotionFile.Open(Walk);
        var q = Quaternion.CreateFromAxisAngle(V.UnitY, 2);
        // Only the movement is turned here, not the skeleton it was built on.
        var turned = new MotionFile { Joints = plain.Joints, Rest = plain.Rest, SureRest = true,
            Takes = [new("Walk", 2, t => [.. plain.Takes[0].At(t).Select(p => new Placed(q * p.Turn, V.Transform(p.Place, q)))])] };
        var s = Start("Mira");
        Import(s, turned);
        Assert.InRange(WorstLimb(s, turned, legs: false), 0, 1);
        Import(s, turned, new() { FaceFront = true });
        Seek(s, 0); V front = V.TransformNormal(V.UnitZ, s.Rig.World["hips"]);
        Assert.InRange(Degrees(front with { Y = 0 }, V.UnitZ), 0, .1f);
        Seek(s, 48);
        Assert.True(s.Rig.World["hips"].Translation.Z > .9f && Math.Abs(s.Rig.World["hips"].Translation.X) < .05f);
    }

    [Fact]
    public void BodySlidersDoNotUpsetTheFit()
    {
        var s = Start("Mira");
        foreach (string line in new[] { "set height 1.2", "set build 0.8", "set armLength 1.25" }) s.Run(line);
        Import(s, MotionFile.Open(Walk));
        for (int f = 0; f <= 48; f++) { Seek(s, f); Assert.InRange(Math.Min(s.Rig.World["leftFoot"].Translation.Y, s.Rig.World["rightFoot"].Translation.Y), .07f, .14f); }
        s = Start("Mira");
        s.Run("set legWidth 1.2");
        var report = Import(s, MotionFile.Open(Walk));
        Assert.Contains(report.Notes, n => n.Contains("not held"));
    }

    [Fact]
    public void AFrameOfTheNeutralPoseAtTheStartIsLeftOut()
    {
        var walk = MotionFile.Open(Walk);
        var shown = new MotionFile { Joints = walk.Joints, Rest = walk.Rest, SureRest = true, Takes = [new("Late", 1, t => t < .02f ? walk.Rest : walk.Takes[0].At(1 + t))] };
        var report = Import(Start("Wren"), shown);
        Assert.Equal(23, report.Frames);
        Assert.Contains(report.Notes, n => n.Contains("first frame"));
    }

    [Fact]
    public void ASkeletonStoredFoldedStillWorks()
    {
        var walk = MotionFile.Open(Walk);
        var file = new MotionFile { Joints = walk.Joints, Rest = [.. walk.Joints.Select((_, i) => new Placed(Quaternion.Identity, new(i, 0, 0)))], SureRest = true, Takes = walk.Takes };
        var s = Start("Mira");
        Assert.Contains(Import(s, file).Notes, n => n.Contains("straightest moment"));
        Assert.InRange(WorstLimb(s, file, legs: false), 0, 1);
    }

    [Fact]
    public void OtherClipsObjectsAndHairStayAsTheyWere()
    {
        var s = Start("nyx");
        s.Run("object add cube as Crate at 1 0 2");
        s.Run("face ALL_Joy 0.5");
        s.Run("wave"); s.Run("physics hair");
        string wave = System.Text.Json.JsonSerializer.Serialize(s.Scene.Keys);
        string crate = s.Scene.Props.Single().Id;
        s.Folder = Path.GetDirectoryName(Walk)!;
        s.Run("motion import walk-and-wave.bvh as My walk from 0.5 to 1.5 in-place");
        Assert.Equal(["Wave", "My walk"], s.Scene.ClipNames());
        Assert.Equal(24, s.Scene.End);
        Assert.All(s.Scene.Keys.Values, k => Assert.Equal(2, k["t/" + crate + "/z"]));
        Assert.Null(s.Scene.PhysicsOwned);
        s.Run("physics hair");
        s.Run("clip use Wave");
        Assert.Equal(wave, System.Text.Json.JsonSerializer.Serialize(s.Scene.Keys));
        // Both leave in one file.
        var names = Mesh.GltfJson(Export.Glb(s.Scene, s.Rig))["animations"]!.AsArray().Select(a => a!["name"]!.ToString());
        Assert.Equal(["Wave", "My walk"], names);
    }

    [Fact]
    public void ARefusedImportChangesNothing()
    {
        var s = Start("Mira");
        s.Folder = Path.GetDirectoryName(Walk)!;
        string before = s.Scene.Pack();
        foreach (string line in new[]
        {
            "motion", "motion import", "motion import nothing.fbx", "motion import notes.txt", "motion import walk-and-wave.bvh sideways", "motion import walk-and-wave.bvh from 9",
            "motion import walk-and-wave.bvh from 1 to 0.5", "motion import walk-and-wave.bvh take Jump", "motion import walk-and-wave.bvh as", "motion list walk-and-wave.bvh now"
        }) Assert.Throws<InvalidOperationException>(() => s.Run(line));
        Assert.Equal(before, s.Scene.Pack());
        s.Run("motion import walk-and-wave.bvh");
        s.Run("undo");
        Assert.Equal(before, s.Scene.Pack());
        s.Run("motion list walk-and-wave.bvh");
        Assert.Contains("Motion (2 seconds)", s.Log[^1]);
        Assert.Contains("skeleton", Assert.Throws<InvalidOperationException>(() => MotionRetarget.Import(new() { Model = "Empty" }, new("Empty"), MotionFile.Open(Walk), new())).Message);
    }

    [Fact]
    public void EveryAnimationInAFileCanComeInAtOnce()
    {
        var walk = MotionFile.Open(Walk);
        var file = new MotionFile { Joints = walk.Joints, Rest = walk.Rest, SureRest = true, Takes = [walk.Takes[0] with { Name = "Rig|Walk" }, walk.Takes[0] with { Name = "Rig|Run", Seconds = 1 }] };
        var s = Start("Wren");
        Assert.Contains("Rig|Run", Assert.Throws<InvalidOperationException>(() => MotionRetarget.Import(s.Scene, s.Rig, file, new())).Message);
        MotionRetarget.Import(s.Scene, s.Rig, file, new() { All = true });
        Assert.Equal(["Walk", "Run"], s.Scene.ClipNames());
        MotionRetarget.Import(s.Scene, s.Rig, file, new() { Take = "run" });
        Assert.Equal("Run 2", s.Scene.Clip); Assert.Equal(24, s.Scene.End);
    }

    static MotionFile Named(params string[] names) => new() { Joints = [.. names.Select((n, i) => (n, i - 1))] };

    [Theory]
    [InlineData("mixamorig:LeftArm", "mixamorig:LeftForeArm", "mixamorig:LeftUpLeg", "mixamorig:LeftLeg", "mixamorig:LeftFoot", "mixamorig:LeftToeBase", "mixamorig:LeftHandIndex1")]
    [InlineData("upperarm_l", "lowerarm_l", "thigh_l", "calf_l", "foot_l", "ball_l", "index_01_l")]
    [InlineData("LeftUpperArm", "LeftLowerArm", "LeftUpperLeg", "LeftLowerLeg", "LeftFoot", "LeftToes", "Left Index Proximal")]
    [InlineData("DEF-upper_arm.L", "DEF-forearm.L", "DEF-thigh.L", "DEF-shin.L", "DEF-foot.L", "DEF-toe.L", "DEF-f_index.01.L")]
    [InlineData("Bip01 L UpperArm", "Bip01 L Forearm", "Bip01 L Thigh", "Bip01 L Calf", "Bip01 L Foot", "Bip01 L Toe0", "Bip01 L Finger1")]
    [InlineData("J_Bip_L_UpperArm", "J_Bip_L_LowerArm", "J_Bip_L_UpperLeg", "J_Bip_L_LowerLeg", "J_Bip_L_Foot", "J_Bip_L_ToeBase", "J_Bip_L_Index1")]
    [InlineData("lShldrBend", "lForearmBend", "lThighBend", "lShin", "lFoot", "lToe", "lIndex1")]
    [InlineData("LeftShoulder", "LeftElbow", "LeftHip", "LeftKnee", "LeftAnkle", "LeftToe", "LeftIndex1")]
    [InlineData("L_Shoulder", "L_Elbow", "L_Hip", "L_Knee", "L_Ankle", "L_Foot", "L_Index1")]
    [InlineData("ValveBiped.Bip01_L_UpperArm", "ValveBiped.Bip01_L_Forearm", "ValveBiped.Bip01_L_Thigh", "ValveBiped.Bip01_L_Calf", "ValveBiped.Bip01_L_Foot", "ValveBiped.Bip01_L_Toe0", "ValveBiped.Bip01_L_Finger1")]
    [InlineData("l_shoulder_jnt", "l_elbow_jnt", "l_hip_jnt", "l_knee_jnt", "l_ankle_jnt", "l_ball_jnt", "l_index_01_jnt")]
    [InlineData("arm_stretch.l", "forearm_stretch.l", "thigh_stretch.l", "leg_stretch.l", "foot.l", "toes_01.l", "index1.l")]
    [InlineData("CC_Base_L_Upperarm", "CC_Base_L_Forearm", "CC_Base_L_Thigh", "CC_Base_L_Calf", "CC_Base_L_Foot", "CC_Base_L_ToeBase", "CC_Base_L_Index1")]
    public void CommonJointNamesAreRecognised(params string[] left)
    {
        string Right(string n) => n.Replace("Left", "Right").Replace("_L_", "_R_").Replace("L_", n.StartsWith("L_") ? "R_" : "L_").Replace(" L ", " R ").Replace(".L", ".R").Replace(".l", ".r")
            is var r && r != n ? r : n.EndsWith("_l") ? n[..^1] + "r" : "r" + n[1..];
        string[] ours = ["UpperArm", "LowerArm", "UpperLeg", "LowerLeg", "Foot", "Toes", "IndexProximal"];
        var found = MotionNames.Match(Named([.. left.Prepend("Hips"), .. left.Select(Right), "ik_foot_l", "upperarm_twist_01_l"]));
        for (int i = 0; i < ours.Length; i++)
        {
            Assert.Equal(1 + i, found["left" + ours[i]]);
            Assert.Equal(1 + left.Length + i, found["right" + ours[i]]);
        }
    }

    [Fact]
    public void ABoneCalledHipJointIsNotTheThigh()
    {
        // The Carnegie Mellon library has a short bone from the hips to each thigh.
        var at = MotionNames.Match(Named("Hips", "LHipJoint", "LeftUpLeg", "LeftLeg", "LeftFoot", "RHipJoint", "RightUpLeg", "RightLeg", "RightFoot"));
        Assert.Equal((2, 6), (at["leftUpperLeg"], at["rightUpperLeg"]));
    }

    [Fact]
    public void BipedCountsItsFingersFromTheThumb()
    {
        string[] legs = ["Bip01 Pelvis", "Bip01 L Thigh", "Bip01 L Calf", "Bip01 L Foot", "Bip01 R Thigh", "Bip01 R Calf", "Bip01 R Foot"];
        var at = MotionNames.Match(Named([.. legs, "Bip01 L Finger0", "Bip01 L Finger01", "Bip01 L Finger02", "Bip01 L Finger1", "Bip01 L Finger11", "Bip01 L Finger4", "Bip01 L Finger42"]));
        Assert.Equal([7, 8, 9, 10, 11, 12, 13], new[] { "ThumbProximal", "ThumbIntermediate", "ThumbDistal", "IndexProximal", "IndexIntermediate", "LittleProximal", "LittleDistal" }.Select(f => at["left" + f]));
    }

    [Fact]
    public void ASkeletonWithoutAHeadStillBendsItsBack()
    {
        var walk = MotionFile.Open(Walk);
        var plain = Start("Mira"); var headless = Start("Mira");
        Assert.Empty(Import(plain, walk).Notes);
        var file = new MotionFile { Joints = [.. walk.Joints.Select(j => (j.Name.StartsWith("Head") ? "Thing" : j.Name, j.Parent))], Rest = walk.Rest, SureRest = true, Takes = walk.Takes };
        Assert.Contains(Import(headless, file).Notes, n => n.Contains("the head"));
        foreach (int f in new[] { 6, 18, 30 })
        {
            Seek(plain, f); Seek(headless, f);
            Assert.InRange(Degrees(Way(plain, "hips", "neck"), Way(headless, "hips", "neck")), 0, 1);
            Assert.True(MathF.Abs(Quaternion.Dot(Quaternion.CreateFromRotationMatrix(plain.Rig.World["upperChest"]), Quaternion.CreateFromRotationMatrix(headless.Rig.World["upperChest"]))) > .9999f);
        }
    }

    [Fact]
    public void AnimationsWithOneNameCanBeToldApart()
    {
        var walk = MotionFile.Open(Walk);
        var file = new MotionFile { Joints = walk.Joints, Rest = walk.Rest, SureRest = true, Takes = [walk.Takes[0] with { Name = "all" }, walk.Takes[0] with { Name = "Go" }, walk.Takes[0] with { Name = "Go", Seconds = 1 }] };
        file.Check();
        Assert.Equal(["all", "Go", "Go (2)"], file.Takes.Select(t => t.Name));
        var s = Start("Wren");
        Assert.Equal(24, Import(s, file, new() { Take = "Go (2)" }).Frames);
        Assert.Equal("all", Import(s, file, new() { Take = "all" }).Clip);
        Assert.Equal(2, s.Scene.ClipCount);
    }

    [Fact]
    public void APoseMadeByHandIsNotLost()
    {
        var s = Start("Mira");
        s.Run("turn leftUpperArm 0 0 -50");
        float posed = s.Scene.Values["r/leftUpperArm/z"];
        Import(s, MotionFile.Open(Walk));
        Assert.Equal(2, s.Scene.ClipCount);
        s.Scene.UseClip(s.Scene.ClipNames().First());
        Assert.Equal(posed, s.Scene.Get("r/leftUpperArm/z"));
    }

    // A skeleton that stands still in its neutral pose, apart from what the test moves.
    static MotionFile Standing(float seconds, Func<float, string, (Quaternion Turn, V Move)?> change)
    {
        var walk = MotionFile.Open(Walk);
        return new()
        {
            Joints = walk.Joints, Rest = walk.Rest, SureRest = true, Takes = [new("Test", seconds, t =>
            {
                var pose = new Placed[walk.Joints.Length];
                for (int i = 0; i < pose.Length; i++)
                {
                    int up = walk.Joints[i].Parent;
                    var c = change(t, walk.Joints[i].Name) ?? (Quaternion.Identity, default);
                    var from = up < 0 ? new Placed(Quaternion.Identity, default) : pose[up];
                    V local = walk.Rest[i].Place - (up < 0 ? default : walk.Rest[up].Place);
                    pose[i] = new(Quaternion.Normalize(from.Turn * c.Turn), from.Place + V.Transform(local + c.Move, from.Turn));
                }
                return pose;
            })]
        };
    }
    static Quaternion Around(V axis, float degrees) => Quaternion.CreateFromAxisAngle(axis, degrees * MathF.PI / 180);

    [Theory, InlineData("Mira"), InlineData("base-male-broad")]
    public void ATremblingFootStaysDownAndNothingJumps(string who)
    {
        // Standing with bent knees while the tracking of one leg shakes by half a degree, as real recordings do.
        var chance = new Random(3);
        var shake = Enumerable.Range(0, 80).Select(_ => (chance.NextSingle() - .5f) * (chance.Next(9) == 0 ? 2.5f : .6f)).ToArray();
        var file = Standing(3, (t, joint) => joint switch
        {
            "Hips" => (Quaternion.Identity, new(0, 91 * MathF.Cos(20 * MathF.PI / 180) - 91, 0)),
            "LeftHip" => (Around(V.UnitX, -20 + shake[(int)(t * 24 + .5f)]), default), "RightHip" => (Around(V.UnitX, -20), default),
            "LeftKnee" or "RightKnee" => (Around(V.UnitX, 40), default), "LeftAnkle" or "RightAnkle" => (Around(V.UnitX, -20), default), _ => null
        });
        var s = Start(who);
        Import(s, file);
        var feet = new List<V>(); var knees = new List<float>();
        for (int f = 0; f <= s.Scene.End; f++)
        {
            Seek(s, f);
            feet.Add(s.Rig.World["leftFoot"].Translation);
            knees.Add(Degrees(Way(s, "leftUpperLeg", "leftLowerLeg"), Way(s, "leftLowerLeg", "leftFoot")));
        }
        for (int f = 1; f < feet.Count; f++)
        {
            Assert.InRange(V.Distance(feet[f], feet[f - 1]), 0, .002f);
            Assert.InRange(Math.Abs(knees[f] - knees[f - 1]), 0, 2);
        }
        // The knees stay as bent as they were.
        Assert.InRange(knees.Min(), 33, 45);
        Assert.InRange(feet[0].Y - s.Rig.Rest["leftFoot"].Y, -.01f, .01f);
    }

    [Fact]
    public void AFootThatIsLiftedLeavesTheGroundGently()
    {
        var file = Standing(2, (t, joint) =>
        {
            float lift = MathF.Max(0, MathF.Sin((t - .5f) * MathF.PI)) * (t > .5f ? 1 : 0) * 50;
            return joint switch { "LeftHip" => (Around(V.UnitX, -lift), default), "LeftKnee" => (Around(V.UnitX, 2 * lift), default), "LeftAnkle" => (Around(V.UnitX, -lift), default), _ => null };
        });
        Session held = Start("Mira"), loose = Start("Mira");
        Import(held, file); Import(loose, file, new() { LooseFeet = true });
        V before = default, other = default;
        for (int f = 0; f <= 48; f++)
        {
            Seek(held, f); Seek(loose, f);
            V now = held.Rig.World["leftFoot"].Translation;
            // High in the step nothing holds the foot any more.
            if (f is > 22 and < 26) Assert.InRange(V.Distance(now, loose.Rig.World["leftFoot"].Translation), 0, .03f);
            if (f > 0) Assert.InRange(V.Distance(now, before), 0, .06f);
            V stands = held.Rig.World["rightFoot"].Translation;
            if (f == 0) other = stands;
            Assert.InRange(V.Distance(stands, other), 0, .005f); // The other foot never leaves its place.
            before = now;
        }
    }

    [Theory, InlineData(false), InlineData(true)]
    public void WalkingDownstairsIsNotLyingDown(bool loose)
    {
        var walk = MotionFile.Open(Walk);
        var file = new MotionFile { Joints = walk.Joints, Rest = walk.Rest, SureRest = true, Takes = [walk.Takes[0] with { At = t => [.. walk.Takes[0].At(t).Select(p => p with { Place = p.Place - new V(0, 60 * t, 0) })] }] };
        var s = Start("Mira");
        Import(s, file, new() { LooseFeet = loose });
        float before = 0, first = 0;
        for (int f = 0; f <= 48; f++)
        {
            Seek(s, f);
            float hips = s.Rig.World["hips"].Translation.Y;
            if (f == 0) first = hips; else Assert.InRange(before - hips, -.02f, .07f);
            before = hips;
        }
        float leg = V.Distance(s.Rig.Rest["leftUpperLeg"], s.Rig.Rest["leftLowerLeg"]) + V.Distance(s.Rig.Rest["leftLowerLeg"], s.Rig.Rest["leftFoot"]);
        Assert.Equal(1.2f / .91f * leg, first - before, .1f);
    }

    [Theory, InlineData(25, 0), InlineData(40, 0), InlineData(25, 1), InlineData(40, 1)]
    public void TiptoeStaysOnTheToes(float degrees, float from)
    {
        // The toes stay where they are while the heels come up.
        var walk = MotionFile.Open(Walk);
        V foot = walk.Rest[Array.FindIndex(walk.Joints, j => j.Name == "LeftToe")].Place - walk.Rest[Array.FindIndex(walk.Joints, j => j.Name == "LeftAnkle")].Place;
        var up = Around(V.UnitX, degrees);
        float rise = foot.Y - V.Transform(foot, up).Y;
        var file = Standing(2, (t, joint) => t < from ? null : joint switch { "Hips" => (Quaternion.Identity, new(0, rise, 0)), "LeftAnkle" or "RightAnkle" => (up, default), _ => null });
        var s = Start("Mira");
        Import(s, file);
        Seek(s, 40);
        V ours = Way(s, "leftFoot", "leftToes"), flat = V.Normalize(s.Rig.Rest["leftToes"] - s.Rig.Rest["leftFoot"]);
        Assert.Equal(degrees, (MathF.Asin(flat.Y) - MathF.Asin(ours.Y)) * 180 / MathF.PI, 1f);
        Assert.Equal(s.Rig.Rest["leftToes"].Y, s.Rig.World["leftToes"].Translation.Y, .015f);
    }

    [Theory, InlineData("Mira"), InlineData("base-male-broad")]
    public void SomeoneLyingDownRestsOnTheGround(string who)
    {
        // Flat on the back, with the hips 12 cm up as they were on the person recorded.
        var file = Standing(1, (_, joint) => joint == "Hips" ? (Around(V.UnitX, -90), new(0, -91 + 12, 0)) : null);
        var s = Start(who);
        Import(s, file);
        foreach (int f in new[] { 0, 10, 24 })
        {
            Seek(s, f);
            float low = s.Rig.Parts.Where(p => !p.Name.StartsWith("hair", StringComparison.OrdinalIgnoreCase) && !p.Name.StartsWith("bottom", StringComparison.OrdinalIgnoreCase)).SelectMany(p => p.World).Min(v => v.Y);
            Assert.InRange(low, -.06f, .02f); // hair and loose clothes may sink in a little
            Assert.InRange(s.Rig.World["hips"].Translation.Y, .03f, .3f);
        }
    }

    [Fact]
    public void ThePalmFacesTheWayTheOriginalsDoes()
    {
        // The walk's skeleton has no fingers, so give it hands: arms straight out, palms facing forward.
        var walk = MotionFile.Open(Walk);
        var joints = walk.Joints.ToList(); var rest = walk.Rest.ToList();
        foreach (string side in new[] { "Left", "Right" })
        {
            int wrist = joints.FindIndex(j => j.Name == side + "Wrist"), elbow = joints[wrist].Parent;
            V along = V.Normalize(rest[wrist].Place - rest[elbow].Place);
            foreach (var (finger, across) in new[] { ("Index", 3f), ("Middle", 1f), ("Pinky", -3f) })
            {
                joints.Add((side + "Hand" + finger + "1", wrist));
                // Index finger on top of the little one: the palm looks forward or back, not down.
                rest.Add(new(Quaternion.Identity, rest[wrist].Place + along * 9 + V.Normalize(V.UnitY - along * along.Y) * across));
            }
        }
        var file = new MotionFile { Joints = [.. joints], Rest = [.. rest], SureRest = true, Takes = [new("Still", 1, _ => [.. rest])] };
        var s = Start("Mira");
        Import(s, file);
        Seek(s, 0);
        foreach (string side in new[] { "left", "right" })
        {
            V ours = s.Rig.World[side + "IndexProximal"].Translation - s.Rig.World[side + "LittleProximal"].Translation;
            V theirs = rest[joints.FindIndex(j => j.Name.Equals(side + "HandIndex1", StringComparison.OrdinalIgnoreCase))].Place - rest[joints.FindIndex(j => j.Name.Equals(side + "HandPinky1", StringComparison.OrdinalIgnoreCase))].Place;
            Assert.InRange(Degrees(ours, theirs), 0, 12);
        }
    }

    [Fact]
    public void UnknownNamesCanBeSpelledOut()
    {
        string folder = Directory.CreateTempSubdirectory("arig-motion").FullName;
        try
        {
            string text = File.ReadAllText(Walk).Replace("LeftKnee", "Bob").Replace("Hips", "Middle");
            File.WriteAllText(Path.Combine(folder, "odd walk.bvh"), text);
            File.WriteAllText(Path.Combine(folder, "names.txt"), "# which is which\nleftLowerLeg = Bob\n");
            var s = Start("Mira"); s.Folder = folder;
            string message = Assert.Throws<InvalidOperationException>(() => s.Run("motion import odd walk.bvh")).Message;
            Assert.Contains("leftLowerLeg", message); Assert.Contains("Bob", message);
            s.Run("motion import odd walk.bvh joints names.txt as \"To the shop\"");
            Assert.Equal("To the shop", s.Scene.Clip);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void BvhTurnsAreAppliedInTheOrderTheFileGives()
    {
        const string text = "HIERARCHY\nROOT a b\n{\nOFFSET 0 1 0\nCHANNELS 6 Xposition Yposition Zposition Zrotation Xrotation Yrotation\nJOINT c\n{\nOFFSET 0 2 0\nCHANNELS 3 Yrotation Xrotation Zrotation\nEnd Site\n{\nOFFSET 1 0 0\n}\n}\n}\nMOTION\nFrames: 2\nFrame Time: 0.5\n0 0 0 0 0 0 0 0 0\n3 4 5 90 90 0 90 0 0\n";
        var file = MotionBvh.Read(text); file.Check();
        Assert.Equal(["a b", "c", "c End"], file.Joints.Select(j => j.Name));
        var last = file.Takes[0].At(.5f);
        // The child's (0,2,0) turns around X first to (0,0,2), and the later turn around Z leaves that alone.
        Assert.InRange(V.Distance(new(3, 4, 7), last[1].Place), 0, 1e-4f);
        // (1,0,0): around Y to (0,0,-1), around X to (0,1,0), around Z to (-1,0,0).
        Assert.InRange(V.Distance(new(2, 4, 7), last[2].Place), 0, 1e-4f);
        Assert.InRange(V.Distance(new(1.5f, 2, 2.5f), file.Takes[0].At(.25f)[0].Place), 0, 1e-4f);
    }

    [Fact]
    public void DamagedFilesAreRefusedInPlainWords()
    {
        string bvh = File.ReadAllText(Walk);
        var s = Start("Mira"); s.Run("wave");
        byte[] glb = Export.Glb(s.Scene, s.Rig);
        int json = 20 + BitConverter.ToInt32(glb, 12);
        var chance = new Random(5);
        for (int i = 0; i < 400; i++)
        {
            string text = i % 2 == 0 ? bvh[..chance.Next(bvh.Length)] : Swap(bvh);
            Try(() => { var f = MotionBvh.Read(text); f.Check(); f.Takes[0].At(.5f); });
            if (i % 4 != 0) continue;
            var bytes = i % 8 == 0 ? glb[..chance.Next(glb.Length)] : (byte[])glb.Clone();
            for (int k = 0; k < 3 && bytes.Length > json; k++) bytes[chance.Next(20, json)] = (byte)"0123456789-[]{},:\"x"[chance.Next(19)];
            Try(() => { var f = MotionGltf.Read(bytes, null); f.Check(); f.Takes[0].At(.5f); });
        }
        foreach (string text in new[] { "", "hello", "HIERARCHY MOTION Frames: 1 Frame Time: 1", bvh.Replace("Frames: 61", "Frames: 2000000000") })
            Assert.Throws<InvalidDataException>(() => MotionBvh.Read(text));
        // A file must not be able to make us read others.
        string outside = """{"asset":{"version":"2.0"},"nodes":[{"name":"a"}],"buffers":[{"uri":"../secret.bin","byteLength":4}],"bufferViews":[{"buffer":0,"byteLength":4}],"accessors":[{"bufferView":0,"componentType":5126,"count":1,"type":"SCALAR"}],"animations":[{"samplers":[{"input":0,"output":0}],"channels":[{"sampler":0,"target":{"node":0,"path":"rotation"}}]}]}""";
        Assert.Contains("one GLB", Assert.Throws<InvalidDataException>(() => MotionGltf.Read(Encoding.UTF8.GetBytes(outside), Path.GetTempPath())).Message);

        string Swap(string t)
        {
            var all = t.ToCharArray();
            for (int k = 0; k < 3; k++) all[chance.Next(all.Length)] = "0-{}\n .eX"[chance.Next(9)];
            return new(all);
        }
        static void Try(Action read) { try { read(); } catch (InvalidDataException) { } }
    }

    [Fact]
    public void AVrmAnimationSaysWhichJointIsWhich()
    {
        var s = Start("Mira"); s.Run("wave");
        byte[] glb = Export.Glb(s.Scene, s.Rig);
        var g = Mesh.GltfJson(glb);
        var bones = new JsonObject();
        var nodes = g["nodes"]!.AsArray();
        for (int i = 0; i < nodes.Count; i++)
        {
            string name = nodes[i]!["name"]?.ToString() ?? "";
            if (!MotionNames.Ours.Contains(name)) continue;
            bones[name.Replace("ThumbProximal", "ThumbMetacarpal").Replace("ThumbIntermediate", "ThumbProximal")] = new JsonObject { ["node"] = i };
            nodes[i]!["name"] = "node" + i; // names say nothing here
        }
        g["extensions"] = new JsonObject { ["VRMC_vrm_animation"] = new JsonObject { ["humanoid"] = new JsonObject { ["humanBones"] = bones } } };
        g["buffers"]![0]!["uri"] = "data:application/octet-stream;base64," + Convert.ToBase64String(glb.AsSpan(28 + BitConverter.ToInt32(glb, 12)));
        var file = MotionGltf.Read(Encoding.UTF8.GetBytes(g.ToJsonString()), null); file.Check();
        Assert.True(file.Known!.ContainsKey("leftThumbProximal") && file.Known.ContainsKey("leftThumbIntermediate"));
        float arm = s.Scene.Keys[24]["r/rightLowerArm/z"];
        Import(s, file);
        Assert.Equal(arm, s.Scene.Keys[24]["r/rightLowerArm/z"], .1f);
    }

    [Fact]
    public void AnglesNeverSpinTheLongWayRound()
    {
        var walk = MotionFile.Open(Walk);
        // A steady pirouette passes every angle, including the ones where the numbers wrap.
        var spin = new MotionFile { Joints = walk.Joints, Rest = walk.Rest, SureRest = true, Takes = [new("Spin", 2, t =>
        {
            var q = Quaternion.CreateFromAxisAngle(V.UnitY, t * 6) * Quaternion.CreateFromAxisAngle(V.UnitX, t * 5);
            return [.. walk.Rest.Select(p => new Placed(q * p.Turn, V.Transform(p.Place, q)))];
        })] };
        var s = Start("Wren");
        Import(s, spin, new() { LooseFeet = true });
        for (int f = 0; f < 48; f++)
        {
            Seek(s, f); var a = Quaternion.CreateFromRotationMatrix(s.Rig.World["hips"]);
            Seek(s, f + 1); var b = Quaternion.CreateFromRotationMatrix(s.Rig.World["hips"]);
            Assert.True(MathF.Abs(Quaternion.Dot(a, b)) > .97f, $"jump at {f}");
        }
    }
}
