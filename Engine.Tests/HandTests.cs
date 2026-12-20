namespace Studio.Tests;

// Finger curls and grip presets (plan M5) on a character whose hands have finger joints.
public class HandTests
{
    static Session Mira()
    {
        var session = new Session { Folder = Path.Combine(Path.GetTempPath(), "arig-" + Guid.NewGuid().ToString("N")) };
        session.Run("new Mira");
        session.Run("pose t");
        return session;
    }
    // Where a fingertip is: a little past the last joint, along the last segment.
    static V Tip(Session s, string side, string finger)
    {
        V last = s.Rig.World[side + finger + "Distal"].Translation, before = s.Rig.World[side + finger + "Intermediate"].Translation;
        return last + (last - before) * .9f;
    }
    static V Wrist(Session s, string side) => s.Rig.World[side + "Hand"].Translation;

    [Theory]
    [InlineData("left")]
    [InlineData("right")]
    public void AFistBringsEveryFingertipInToThePalm(string side)
    {
        var s = Mira();
        var open = Hands.Fingers.ToDictionary(f => f, f => V.Distance(Tip(s, side, f), Wrist(s, side)));
        s.Run($"grip {side} fist");
        foreach (string finger in Hands.Fingers)
        {
            float closed = V.Distance(Tip(s, side, finger), Wrist(s, side));
            Assert.True(closed < open[finger] * (finger == "Thumb" ? .9f : .62f), $"{finger} tip went from {open[finger]} to {closed} from the wrist");
            // Fingers close downward, toward the palm, not up through the back of the hand.
            if (finger != "Thumb") Assert.True(Tip(s, side, finger).Y < Wrist(s, side).Y - .01f, $"{finger} tip is not below the wrist");
        }
        s.Run($"grip {side} open");
        foreach (string finger in Hands.Fingers) Assert.Equal(open[finger], V.Distance(Tip(s, side, finger), Wrist(s, side)), .0001f);
        Assert.DoesNotContain(s.Scene.Values, v => v.Key.Contains(side + "Index") && v.Value != 0);
    }

    [Fact]
    public void BothHandsMirrorEachOther()
    {
        var s = Mira();
        foreach (string grip in Hands.Grips)
        {
            s.Run("grip left " + grip);
            s.Run("grip right " + grip);
            foreach (string finger in Hands.Fingers)
            {
                V l = Tip(s, "left", finger), r = Tip(s, "right", finger);
                Assert.True(V.Distance(l, new V(-r.X, r.Y, r.Z)) < .002f, $"{grip}: {finger} tips at {l} and {r}");
            }
        }
    }

    [Fact]
    public void APinchBringsThumbAndIndexTogether()
    {
        var s = Mira();
        float apart = V.Distance(Tip(s, "left", "Thumb"), Tip(s, "left", "Index"));
        s.Run("grip left pinch");
        float together = V.Distance(Tip(s, "left", "Thumb"), Tip(s, "left", "Index"));
        Assert.True(apart > .04f && together < .012f, $"Thumb and index tips were {apart} apart and are now {together}");
        // The other fingers stay clear of the pinch.
        Assert.True(V.Distance(Tip(s, "left", "Middle"), Tip(s, "left", "Thumb")) > .02f);
    }

    [Fact]
    public void ARelaxedHandIsBetweenOpenAndFist()
    {
        var s = Mira();
        float Reach() => Hands.Fingers.Sum(f => V.Distance(Tip(s, "left", f), Wrist(s, "left")));
        float open = Reach();
        s.Run("grip left relaxed");
        float relaxed = Reach();
        s.Run("grip left fist");
        Assert.True(open > relaxed && relaxed > Reach());
    }

    [Fact]
    public void OneFingerCurlsWithoutMovingTheOthers()
    {
        var s = Mira();
        var before = Hands.Fingers.ToDictionary(f => f, f => Tip(s, "left", f));
        s.Run("curl left index 0.5");
        Assert.Equal(.5f, Hands.Amount(s.Scene, s.Rig, true, "Index"), .001f);
        V half = Tip(s, "left", "Index");
        s.Run("curl left INDEX 1");
        Assert.True(V.Distance(Tip(s, "left", "Index"), before["Index"]) > V.Distance(half, before["Index"]) + .01f);
        foreach (string finger in Hands.Fingers.Where(f => f != "Index")) Assert.Equal(before[finger], Tip(s, "left", finger));
        Assert.True(V.Distance(before["Index"], Tip(s, "right", "Index") * new V(-1, 1, 1)) < .002f, "The right hand moved too");
        // The little finger answers to "pinky" too, and "all" curls the lot.
        s.Run("curl left pinky 1");
        Assert.Equal(1, Hands.Amount(s.Scene, s.Rig, true, "Little"), .001f);
        s.Run("curl right all 0.3");
        foreach (string finger in Hands.Fingers) Assert.Equal(.3f, Hands.Amount(s.Scene, s.Rig, false, finger), .001f);
        // The thumb reads back the same whichever grip set it.
        s.Run("grip left fist");
        Assert.Equal(.85f, Hands.Amount(s.Scene, s.Rig, true, "Thumb"), .001f);
        s.Run("undo");
        Assert.Equal(0, Hands.Amount(s.Scene, s.Rig, true, "Thumb"));
    }

    [Fact]
    public void MistakesAreExplainedAndChangeNothing()
    {
        var s = Mira();
        string before = s.Scene.Pack();
        foreach (string line in new[] { "curl left index 2", "curl left index -1", "curl left elbow 0.5", "curl both index 0.5", "curl left index", "curl left index lots", "grip left claw", "grip up fist", "grip left" })
            Assert.Throws<InvalidOperationException>(() => s.Run(line));
        Assert.Equal(before, s.Scene.Pack());
        // A mistake leaves no empty step behind for undo to trip over.
        s.Run("curl left index 1");
        Assert.Throws<InvalidOperationException>(() => s.Run("grip left claw"));
        s.Run("undo");
        Assert.Equal(before, s.Scene.Pack());
        // Characters whose hands are mittens say so instead of doing nothing.
        foreach (string starter in new[] { "Nova", "Aria", "Wren" })
        {
            s.Run("new " + starter);
            var problem = Assert.Throws<InvalidOperationException>(() => s.Run("grip left fist"));
            Assert.Contains("no finger joints", problem.Message);
        }
    }

    [Fact]
    public void AGripIsKeyedSavedAndExported()
    {
        var s = Mira();
        Directory.CreateDirectory(s.Folder);
        try
        {
            s.Run("wave");
            s.Run("frame 24");
            s.Run("grip right relaxed");
            s.Run("frame 0");
            Assert.Equal(0, Hands.Amount(s.Scene, s.Rig, false, "Ring"));
            s.Run("frame 24");
            Assert.Equal(.34f, Hands.Amount(s.Scene, s.Rig, false, "Ring"), .001f);
            s.Run("save hand.arig");
            s.Run("export hand.glb for unreal");
            s.Run("open hand.arig");
            s.Run("frame 24");
            Assert.Equal(.34f, Hands.Amount(s.Scene, s.Rig, false, "Ring"), .001f);
            s.Run("picture rightHand hand.png");
            Assert.True(new FileInfo(Path.Combine(s.Folder, "hand.png")).Length > 2000);
            Assert.Throws<InvalidOperationException>(() => s.Run("picture hand hand.png"));
        }
        finally { Directory.Delete(s.Folder, true); }
    }
}
