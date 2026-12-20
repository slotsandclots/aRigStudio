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
            Assert.True(closed < open[finger] * (finger == "Thumb" ? .97f : .62f), $"{finger} tip went from {open[finger]} to {closed} from the wrist");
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
    public void TheFistsThumbStaysClearOfTheFingers()
    {
        var s = Mira();
        s.Run("grip left fist");
        // Closest approach between the thumb's bones and each finger's bones: bones closer than
        // about a centimetre would mean the thumb is passing through a finger.
        static float Apart(V a, V b, V c, V d)
        {
            float best = float.MaxValue;
            for (int i = 0; i <= 10; i++) for (int j = 0; j <= 10; j++) best = Math.Min(best, V.Distance(V.Lerp(a, b, i / 10f), V.Lerp(c, d, j / 10f)));
            return best;
        }
        V[] Chain(string finger) => [.. Hands.Segments.Select(g => s.Rig.World["left" + finger + g].Translation), Tip(s, "left", finger)];
        var thumb = Chain("Thumb");
        foreach (string finger in Hands.Fingers.Skip(1))
        {
            var chain = Chain(finger);
            // The thumb's last two bones against the finger's bones (the first thumb bone starts inside the palm beside the index knuckle).
            for (int i = 1; i < 3; i++) for (int j = 0; j < 3; j++)
                Assert.True(Apart(thumb[i], thumb[i + 1], chain[j], chain[j + 1]) > .009f, $"Thumb bone {i} is {Apart(thumb[i], thumb[i + 1], chain[j], chain[j + 1])} from {finger} bone {j}");
        }
    }

    [Fact]
    public void NudgingTheThumbKeepsTheGrip()
    {
        var s = Mira();
        s.Run("grip left pinch");
        float swing = s.Scene.Get("r/leftThumbProximal/y"), under = s.Scene.Get("r/leftThumbProximal/x");
        s.Run("curl left thumb 0.1");   // the amount the pinch already uses
        Assert.Equal(swing, s.Scene.Get("r/leftThumbProximal/y"), .001f);
        Assert.Equal(under, s.Scene.Get("r/leftThumbProximal/x"), .001f);
        Assert.True(V.Distance(Tip(s, "left", "Thumb"), Tip(s, "left", "Index")) < .012f);
        // Curling it further and back returns to the same pinch, on the right hand too.
        s.Run("grip right pinch");
        float mirrored = s.Scene.Get("r/rightThumbProximal/y");
        foreach (string hand in new[] { "left", "right" }) { s.Run($"curl {hand} thumb 0.6"); s.Run($"curl {hand} thumb 0.1"); }
        Assert.Equal(swing, s.Scene.Get("r/leftThumbProximal/y"), .001f);
        Assert.Equal(mirrored, s.Scene.Get("r/rightThumbProximal/y"), .001f);
        Assert.Equal(-swing, mirrored, .001f);
        // Open clears the swing again.
        s.Run("grip left open");
        Assert.DoesNotContain(s.Scene.Values, v => v.Key.Contains("leftThumb") && v.Value != 0);
    }

    [Fact]
    public void TheCloseUpShowsTheHandWhateverThePose()
    {
        var s = Mira();
        s.Run("grip left fist");
        var straight = Hands.Picture(s.Scene, true, 300, 450);
        string before = s.Scene.Pack();
        s.Run("pose relax");
        s.Run("grip left fist");
        s.Run("raise right 90");
        var lowered = Hands.Picture(s.Scene, true, 300, 450);
        Assert.Equal(straight, lowered);
        // Skin-coloured pixels fill a fair part of every one of the three views.
        for (int k = 0; k < 3; k++)
        {
            int skin = 0;
            for (int i = k * 150 * 300; i < (k + 1) * 150 * 300; i++)
            {
                int r = straight[i] >> 16 & 255, g = straight[i] >> 8 & 255, b = straight[i] & 255;
                if (r > 200 && g > 150 && b > 120 && r > b + 20) skin++;
            }
            Assert.True(skin > 2500, $"View {k} shows only {skin} skin pixels");
        }
        // Taking the picture changes nothing, and a fist looks different from an open hand.
        Assert.NotEqual(before, s.Scene.Pack());
        string posed = s.Scene.Pack();
        Hands.Picture(s.Scene, true, 300, 450);
        Assert.Equal(posed, s.Scene.Pack());
        s.Run("grip left open");
        Assert.NotEqual(straight, Hands.Picture(s.Scene, true, 300, 450));
        // A mitten hand can still be looked at; a scene with no hand says so and leaves no folder behind.
        s.Run("new Nova");
        Hands.Picture(s.Scene, false, 300, 450);
        s.Run("figure");
        Assert.Throws<InvalidOperationException>(() => s.Run("picture leftHand sub/hand.png"));
        Assert.False(Directory.Exists(Path.Combine(s.Folder, "sub")));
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
        Assert.Equal(.55f, Hands.Amount(s.Scene, s.Rig, true, "Thumb"), .001f);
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
            // The export carries the fingers' motion under the engine's own joint names.
            var gltf = Mesh.GltfJson(File.ReadAllBytes(Path.Combine(s.Folder, "hand.glb")));
            var nodes = gltf["nodes"]!.AsArray();
            var moved = gltf["animations"]![0]!["channels"]!.AsArray().Select(c => nodes[(int)c!["target"]!["node"]!]!["name"]!.ToString()).ToHashSet();
            Assert.Contains("ring_01_r", moved);
            Assert.Contains("thumb_02_r", moved);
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
