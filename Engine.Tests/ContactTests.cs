namespace Studio.Tests;

[Trait("Category", "Slow")]
public class ContactTests : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("arig-contact-").FullName;
    public void Dispose() => Directory.Delete(folder, true);

    Session Start(string character, params string[] lines)
    {
        var s = new Session { Folder = folder };
        s.Run((Scene.Starters.Contains(character) ? "new " : "recipe ") + character);
        foreach (string line in lines) s.Run(line);
        return s;
    }
    static void Seek(Session s, int f) { s.Scene.Seek(f); s.Rig.Update(s.Scene); }
    static M Between(Session s, string joint, string target)
    {
        M.Invert(s.Rig.World[target], out var back);
        return s.Rig.World[joint] * back;
    }
    // A swing of the right arm with the left hand near what the right one carries.
    static readonly string[] Swing =
    [
        "clip length 24", "object add cube as Long sword at 0 0 0", "object scale Long sword 0.1", "object attach Long sword to rightHand",
        "reach rightHand -0.05 1.15 0.22", "reach leftHand 0.02 1.1 0.22", "key 0",
        "frame 12", "reach rightHand -0.08 1.25 0.2", "turn chest 0 -5 0", "frame 24", "reach rightHand -0.02 1.08 0.22", "turn chest 3 5 0"
    ];

    [Theory, InlineData("Mira"), InlineData("nyx"), InlineData("base-male-broad")]
    public void TheOtherHandStaysOnTheWeapon(string who)
    {
        var s = Start(who, Swing);
        string id = s.Scene.Props[0].Id;
        Seek(s, 0); V start = Between(s, "leftHand", "rightHand").Translation;
        Seek(s, 12); float before = V.Distance(start, Between(s, "leftHand", "rightHand").Translation);
        Assert.True(before > .02f, "The hand never left the weapon, so this test proves nothing.");
        Seek(s, 0); var held = s.Rig.World["leftHand"].Translation; var sword = s.Rig.World[id];
        V local = V.Transform(held - sword.Translation, Quaternion.Inverse(Turns.Of(sword)));
        var turn = Quaternion.Normalize(Quaternion.Inverse(Turns.Of(sword)) * Turns.Of(s.Rig.World["leftHand"]));
        s.Run("hold leftHand on Long sword from 0 to 24");
        Assert.DoesNotContain(s.Log, l => l.Contains("cannot quite reach"));
        for (int f = 0; f <= 24; f++)
        {
            Seek(s, f);
            var now = s.Rig.World[id];
            Assert.InRange(V.Distance(now.Translation + V.Transform(local, Turns.Of(now)), s.Rig.World["leftHand"].Translation), 0, .003f);
            Assert.InRange(Math.Abs(Quaternion.Dot(Turns.Of(s.Rig.World["leftHand"]), Quaternion.Normalize(Turns.Of(now) * turn))), .9999f, 1.001f);
        }
        // Nothing but that arm changed, and it is an ordinary clip that can be saved.
        Assert.Equal(25, Scene.Read(s.Scene.Pack()).Keys.Count);
        s.Run("undo");
        Assert.Equal(3, s.Scene.Keys.Count);
    }

    [Fact]
    public void OnlyThatArmMovesAndOnlyNearTheHold()
    {
        var s = Start("Mira", Swing);
        var before = Enumerable.Range(0, 25).Select(f => { Seek(s, f); return new Dictionary<string, M>(s.Rig.World); }).ToArray();
        s.Run("hold leftHand on Long sword from 12 to 14 ease 3");
        for (int f = 0; f <= 24; f++)
        {
            Seek(s, f);
            foreach (var (name, was) in before[f])
                if (f < 9 || f > 17 || !name.StartsWith("left") || name.EndsWith("Leg") || name.EndsWith("Foot"))
                    Assert.True(V.Distance(was.Translation, s.Rig.World[name].Translation) < 1e-4f, $"{name} moved at frame {f}");
        }
    }

    [Fact]
    public void APunchLandsOnAPartnerThatMoves()
    {
        var rival = Start("nyx", "clip place 0 0.5 facing 180", "key 0", "key 24", "turn spine 15 10 0");
        rival.Run("save rival fighter.arig");
        var s = Start("Mira", "set armLength 0.9", "turn head 0 0 0", "key 0", "reach rightHand -0.1 1.3 0.4", "key 24", "partner rival fighter.arig");
        s.Run("hold rightHand on head of partner at 0 0.05 0.1 from 14 to 18 ease 4");
        Assert.DoesNotContain(s.Log, l => l.Contains("cannot quite reach"));
        V last = default; float step = 0;
        for (int f = 0; f <= 24; f++)
        {
            Seek(s, f); s.Partner!.Stand(f);
            V hand = s.Rig.World["rightHand"].Translation;
            if (f > 0) step = Math.Max(step, V.Distance(hand, last));
            last = hand;
            if (f is < 14 or > 18) continue;
            var head = s.Partner.Rig.World["head"];
            V spot = head.Translation + V.Transform(new(0, .05f, .1f), Turns.Of(head));
            Assert.InRange(V.Distance(spot, s.Rig.World["rightMiddleProximal"].Translation), 0, .003f);
        }
        // It travels there over the easing frames instead of jumping.
        Assert.InRange(step, 0, .25f);
    }

    [Fact]
    public void AFootStaysOnItsSpotAndAFarTargetIsReported()
    {
        var s = Start("Mira", "key 0", "frame 24", "turn hips 0 20 0", "hold leftFoot on here");
        Seek(s, 0); V spot = s.Rig.World["leftFoot"].Translation, hip = s.Rig.World["leftUpperLeg"].Translation;
        Seek(s, 24); Assert.True(V.Distance(hip, s.Rig.World["leftUpperLeg"].Translation) > .01f, "The body has to move for this to mean something.");
        for (int f = 1; f <= 24; f += 3) { Seek(s, f); Assert.InRange(V.Distance(spot, s.Rig.World["leftFoot"].Translation), 0, .01f); }
        s.Run("object add cube as Far at 5 1 0");
        s.Run("hold leftHand on Far at 0 0 0 from 5 to 10");
        Assert.Contains(s.Log, l => l.Contains("cannot quite reach") && l.Contains("cm short"));
        // The arm stretches towards it but keeps its length.
        Seek(s, 7);
        float Length(string a, string b) => V.Distance(s.Rig.World[a].Translation, s.Rig.World[b].Translation);
        float arm = Length("leftUpperArm", "leftHand"), full = Length("leftUpperArm", "leftLowerArm") + Length("leftLowerArm", "leftHand");
        Assert.InRange(arm, full - .002f, full + .0001f);
    }

    // How far in front of the line from hip to ankle the knee is, or behind it when negative, and
    // the most the middle joint of a limb moves within one frame.
    static (float Front, float Step) Bending(Session s, string limb)
    {
        var (upper, middle) = Contacts.Carriers(s.Rig, limb)!.Value;
        float front = float.MaxValue, step = 0; V last = default;
        for (int f = 0; f <= s.Scene.End; f++)
        {
            Seek(s, f);
            V a = s.Rig.World[upper].Translation, b = s.Rig.World[middle].Translation, c = s.Rig.World[limb].Translation;
            V axis = V.Normalize(c - a), ahead = V.Cross(V.UnitX, axis); // the front of a leg: forward when standing, up in a kick
            front = Math.Min(front, V.Dot(b - a, -ahead));
            if (f > 0) step = Math.Max(step, V.Distance(b, last));
            last = b;
        }
        return (front, step);
    }

    [Theory]
    [InlineData("Mira", false), InlineData("Mira", true), InlineData("nyx", false), InlineData("nyx", true), InlineData("base-male-broad", false), InlineData("base-male-broad", true)]
    public void AKickBendsTheKneeForward(string who, bool raised)
    {
        var s = Start(who, "clip length 24", "object add cube as Pad at 0.1 0.9 0.6", "object scale Pad 0.1");
        if (raised) { s.Run("turn leftUpperLeg -40 0 0"); s.Run("turn leftLowerLeg 80 0 0"); }
        foreach (string line in new[] { "key 0", "key 24", "hold leftFoot on Pad at 0 0 0 from 12 to 14" }) s.Run(line);
        var (front, step) = Bending(s, "leftFoot");
        Assert.True(front > -.01f, $"The knee is {-front * 100:0} cm behind the leg.");
        Assert.InRange(step, 0, .25f);
        // Reaching by hand goes the same way.
        s.Run("undo"); s.Run("clip new Reach"); s.Run("reach leftFoot 0.1 0.9 0.6"); s.Run("key 0");
        Assert.True(Bending(s, "leftFoot").Front > -.01f);
    }

    [Theory, InlineData("Mira"), InlineData("base-male-broad")]
    public void APlantedKneeDoesNotPopWhenTheBodyLeansBack(string who)
    {
        var s = Start(who, "clip length 24", "key 0", "key 24", "reach hips 0 0.75 -0.15", "hold leftFoot on here");
        var (front, step) = Bending(s, "leftFoot");
        Assert.True(front > -.01f, $"The knee is {-front * 100:0} cm behind the leg.");
        Assert.InRange(step, 0, .06f);
    }

    [Theory, InlineData("Mira"), InlineData("nyx"), InlineData("base-male-broad")]
    public void AnOverheadSwingKeepsTheOtherElbowSmooth(string who)
    {
        var s = Start(who, "clip length 24", "reach rightHand -0.05 1.0 0.3", "reach leftHand 0.03 0.95 0.3", "key 0",
            "frame 12", "reach rightHand -0.05 1.6 0.1", "frame 24", "reach rightHand 0 0.8 0.35");
        float sword = Bending(s, "rightHand").Step;
        s.Run("hold leftHand on rightHand");
        float step = Bending(s, "leftHand").Step;
        Assert.True(step < sword + .12f, $"The elbow jumps {step * 100:0} cm in a frame; the arm it follows moves {sword * 100:0} cm.");
    }

    [Theory, InlineData("Mira"), InlineData("nyx"), InlineData("base-male-broad")]
    public void AHangingHandGoesOverheadWithoutFoldingThroughTheShoulder(string who)
    {
        var s = Start(who, "clip length 48", "key 0", "key 48", "hold leftHand on head at 0 0.25 0 from 12 to 30 ease 5");
        float nearest = float.MaxValue;
        for (int f = 0; f <= 48; f++) { Seek(s, f); nearest = Math.Min(nearest, V.Distance(s.Rig.World["leftUpperArm"].Translation, s.Rig.World["leftHand"].Translation)); }
        Assert.True(nearest > .15f, $"The wrist comes within {nearest * 100:0} cm of the shoulder.");
        Assert.InRange(Bending(s, "leftHand").Step, 0, .2f);
    }

    [Fact]
    public void ReachingAgainLeavesTheKneeAlone()
    {
        var s = Start("Mira", "reach leftFoot 0.1 0.9 0.6");
        V knee = s.Rig.World["leftLowerLeg"].Translation;
        for (int i = 0; i < 50; i++) s.Run("reach leftFoot 0.1 0.9 0.6");
        Assert.InRange(V.Distance(knee, s.Rig.World["leftLowerLeg"].Translation), 0, .01f);
    }

    [Theory]
    [InlineData("hold head on Long sword"), InlineData("hold leftHand on leftLowerArm"), InlineData("hold rightHand on Long sword")]
    [InlineData("hold leftHand on Nothing"), InlineData("hold leftHand on head of partner"), InlineData("hold leftHand on hips from 20 to 10")]
    [InlineData("hold leftHand on hips to 900"), InlineData("hold leftHand on hips ease 99"), InlineData("hold leftHand on here at 0 0 0")]
    [InlineData("hold leftHand"), InlineData("hold leftHand on hips from 1.5"), InlineData("hold leftHand on hips from 1 from 2")]
    public void WhatCannotBeHeldChangesNothing(string line)
    {
        var s = Start("Mira", Swing);
        string before = s.Scene.Pack();
        Assert.Throws<InvalidOperationException>(() => s.Run(line));
        Assert.Equal(before, s.Scene.Pack());
        s.Run("undo"); Assert.NotEqual(before, s.Scene.Pack());
    }

    // The movement of one of our characters, handed over as if it came from another program.
    static MotionFile Recorded(Session s)
    {
        var bones = s.Rig.Bones;
        Placed[] At(int f) { Seek(s, f); return [.. bones.Select(b => new Placed(Turns.Of(s.Rig.World[b.Name]), s.Rig.World[b.Name].Translation))]; }
        var frames = Enumerable.Range(0, s.Scene.End + 1).Select(At).ToArray();
        s.Scene.Keys.Clear(); s.Run("pose t"); s.Rig.Update(s.Scene);
        return new()
        {
            Joints = [.. bones.Select(b => (b.Name, bones.FindIndex(x => x.Name == b.Parent)))],
            Rest = [.. bones.Select(b => new Placed(Quaternion.Identity, s.Rig.World[b.Name].Translation))], SureRest = true,
            Known = bones.Select((b, i) => (b.Name, i)).Where(x => MotionNames.Ours.Contains(x.Name)).ToDictionary(x => x.Name, x => x.i),
            Takes = [new("Swing", s.Scene.End / 24f, t => frames[Math.Clamp((int)MathF.Round(t * 24), 0, frames.Length - 1)])]
        };
    }

    [Theory, InlineData("Mira"), InlineData("celeste"), InlineData("base-male-broad")]
    public void ImportedHandsKeepWorkingTogether(string who)
    {
        var from = new Session();
        foreach (string line in new[] { "figure height 1.8 shoulders 1.2 arms 1.2", "fit", "clip length 24",
            "reach leftHand 0.03 1.2 0.35", "reach rightHand -0.03 1.1 0.35", "key 0", "frame 24", "turn spine 0 30 0" }) from.Run(line);
        var file = Recorded(from);
        float arm = V.Distance(file.Rest[file.Known!["leftUpperArm"]].Place, file.Rest[file.Known["leftHand"]].Place);
        // How far the distance and direction between the hands is from the original's, at worst.
        float Off(bool loose)
        {
            var s = Start(who);
            MotionRetarget.Import(s.Scene, s.Rig, file, new() { LooseHands = loose });
            float ours = V.Distance(s.Rig.Rest["leftUpperArm"], s.Rig.Rest["leftLowerArm"]) + V.Distance(s.Rig.Rest["leftLowerArm"], s.Rig.Rest["leftHand"]), worst = 0;
            for (int f = 0; f <= 24; f++)
            {
                Seek(s, f);
                var pose = file.Takes[0].At(f / 24f);
                V theirs = pose[file.Known["leftHand"]].Place - pose[file.Known["rightHand"]].Place;
                worst = Math.Max(worst, V.Distance(theirs * (ours / arm), s.Rig.World["leftHand"].Translation - s.Rig.World["rightHand"].Translation));
            }
            return worst;
        }
        float loose = Off(true), kept = Off(false);
        Assert.True(kept < .005f && loose > kept * 3, $"{who}: {kept * 100:0.0} cm off, {loose * 100:0.0} cm without the fix");
    }
}
