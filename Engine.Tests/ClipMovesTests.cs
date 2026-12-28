namespace Studio.Tests;

[Trait("Category", "Slow")]
public class ClipMovesTests
{
    static Session Run(params string[] lines)
    {
        var session = new Session();
        foreach (string line in lines) session.Run(line);
        return session;
    }
    static string Refused(Session session, string line) => Assert.Throws<InvalidOperationException>(() => session.Run(line)).Message;
    static void Key(Scene s, int frame, params (string Track, float Value)[] values)
    {
        foreach (var (track, value) in values) s.Values[track] = value;
        s.Key(frame);
    }
    // A step forward, a turning punch and a kick, each somewhere else and facing another way.
    static Session Fighter(string start, params string[] sliders)
    {
        var session = Run([start, .. sliders]);
        var s = session.Scene;
        s.RenameClip("Walk"); s.SetLength(30);
        Key(s, 0, ("t/hips/z", 0), ("t/hips/x", 0), ("r/hips/y", 0), ("r/hips/x", 4), ("r/leftUpperLeg/x", -20), ("r/leftUpperArm/z", -65), ("f/ALL_Joy", 0));
        Key(s, 15, ("t/hips/z", .6f), ("t/hips/y", .03f), ("r/hips/y", 20), ("r/leftUpperLeg/x", 25), ("f/ALL_Joy", .5f));
        s.SetEase(0, Easing.Smooth);
        Key(s, 30, ("t/hips/z", 1.2f), ("t/hips/y", 0), ("r/hips/y", 35), ("r/leftUpperLeg/x", -20));
        s.NewClip("Jab"); s.SetLength(20);
        Key(s, 0, ("t/hips/z", 0), ("t/hips/x", .4f), ("r/hips/y", 170), ("r/hips/z", 5), ("r/rightUpperArm/y", 0));
        Key(s, 10, ("t/hips/z", -.2f), ("r/hips/y", 200), ("r/rightUpperArm/y", 80));
        Key(s, 20, ("t/hips/z", -.25f), ("r/hips/y", 190), ("r/rightUpperArm/y", 0));
        s.NewClip("Kick"); s.SetLength(24);
        Key(s, 0, ("t/hips/z", 3), ("t/hips/x", -2), ("r/hips/y", -90), ("r/hips/z", 0), ("r/hips/x", 0));
        Key(s, 12, ("t/hips/x", -2.3f), ("r/hips/y", -120), ("r/rightUpperLeg/x", -90));
        Key(s, 24, ("t/hips/x", -2.5f), ("r/hips/y", -100), ("r/rightUpperLeg/x", 0));
        session.Rig.Update(s);
        return session;
    }
    // Where every joint is at each half frame.
    static List<Dictionary<string, M>> World(Session session)
    {
        var frames = new List<Dictionary<string, M>>();
        var s = Scene.Read(session.Scene.Pack());
        var rig = session.Rig.Skeleton();
        for (int i = 0; i <= s.End * 2; i++)
        {
            s.Seek(i / 2f);
            rig.Stand(s);
            frames.Add(rig.Bones.ToDictionary(b => b.Name, b => rig.World[b.Name]));
        }
        return frames;
    }
    static float Off(M a, M b)
    {
        float most = 0;
        for (int r = 0; r < 4; r++) for (int c = 0; c < 4; c++) most = Math.Max(most, Math.Abs(a[r, c] - b[r, c]));
        return most;
    }
    static float Facing(M hips) => MathF.Atan2(hips.M31, hips.M33) * (180 / MathF.PI);
    static float Between(float a, float b) => Math.Abs(MathF.IEEERemainder(a - b, 360));
    static float Turn(M a, M b) => 2 * MathF.Acos(Math.Min(1, Math.Abs(Quaternion.Dot(Turns.Of(a), Turns.Of(b))))) * (180 / MathF.PI);
    static V Flat(M m) => new(m.M41, 0, m.M43);

    public static TheoryData<string, string[]> Characters => new()
    {
        { "new Mira", [] }, { "new Mira", ["set height 1.2", "set build 1.3"] },
        { "recipe nyx", [] }, { "recipe nyx", ["set height 0.8", "set build 0.75"] }
    };

    [Theory, MemberData(nameof(Characters))]
    public void JoinedClipsCarryOnWhereTheLastOneStopped(string start, string[] sliders)
    {
        foreach (int blend in new[] { 0, 1, 5, 6, 10 })
        {
            var session = Fighter(start, sliders);
            var s = session.Scene;
            var parts = new[] { "Walk", "Jab", "Kick", "Jab" };
            var alone = new Dictionary<string, List<Dictionary<string, M>>>();
            foreach (string name in new[] { "Walk", "Jab", "Kick" }) { s.UseClip(name); alone[name] = World(session); }
            session.Run("clip join Fight from Walk, Jab, Kick, jab blend " + blend);
            Assert.Equal("Fight", s.Clip);
            Assert.Equal(30 + 20 + 24 + 20 - 3 * blend, s.End);
            Assert.Equal(Enumerable.Range(0, s.End + 1), s.Keys.Keys);
            var joined = World(session);

            // Outside the blends each clip is the original after one turn around up and one shift.
            int at = 0;
            for (int p = 0; p < parts.Length; at += alone[parts[p]].Count / 2 - blend, p++)
            {
                var own = alone[parts[p]];
                int from = p == 0 ? 0 : 2 * blend, to = own.Count - 1 - (p == parts.Length - 1 ? 0 : 2 * Math.Max(blend, 1));
                M.Invert(own[from]["hips"], out M back);
                M moved = back * joined[2 * at + from]["hips"];
                Assert.Equal(0, moved.M42, .0002f); Assert.Equal(1, moved.M22, .0002f);
                for (int i = from; i <= to; i += 2)
                    foreach (var (joint, m) in own[i]) if (joint != "root") Assert.True(Off(m * moved, joined[2 * at + i][joint]) < 1e-3f, $"{parts[p]} {joint} at {i / 2}, blend {blend}: {Off(m * moved, joined[2 * at + i][joint])}");
            }
            // No step at a join is larger than the clips' own.
            float Steps(List<Dictionary<string, M>> w, Func<M, M, float> of) => Enumerable.Range(1, w.Count - 1).Max(i => of(w[i - 1]["hips"], w[i]["hips"]));
            float far = alone.Values.Max(w => Steps(w, (a, b) => V.Distance(Flat(a), Flat(b)))), turned = alone.Values.Max(w => Steps(w, (a, b) => Between(Facing(a), Facing(b))));
            Assert.InRange(Steps(joined, (a, b) => V.Distance(Flat(a), Flat(b))), 0, far * 1.3f + 1e-4f);
            Assert.InRange(Steps(joined, (a, b) => Between(Facing(a), Facing(b))), 0, turned * 1.3f + .01f);

            foreach (string name in new[] { "Walk", "Jab", "Kick" })
            {
                s.UseClip(name);
                Assert.Equal(3, s.Keys.Count);
                Assert.Equal(0, World(session).Zip(alone[name]).Max(z => z.First.Max(j => Off(j.Value, z.Second[j.Key]))));
            }
        }
    }

    [Theory, MemberData(nameof(Characters))]
    public void AMovingRootBecomesMovementOfTheHips(string start, string[] sliders)
    {
        var session = Run([start, .. sliders]);
        var s = session.Scene;
        Assert.Contains(session.Rig.Bones, b => b.Name == "root");
        s.SetLength(20);
        session.Run("object add cube as Cloak");
        var cloak = s.Props[^1]; cloak.Parent = "root";
        Key(s, 0, ("t/root/x", 1), ("r/root/y", 30), ("t/hips/y", .02f), ("r/hips/x", 10), ($"t/{cloak.Id}/z", -.3f));
        Key(s, 20, ("t/root/z", 2), ("r/root/y", 130), ("r/hips/z", -8));
        s.CopyClip("Again");
        foreach (var key in s.Keys.Values) { key["t/root/x"] -= 5; key["r/root/y"] -= 75; }
        s.UseClip("Take 01");
        var before = World(session);
        Assert.Equal(1, s.Keys[0]["t/root/x"]);
        var rig = session.Rig.Skeleton();
        s.Seek(13); rig.Stand(s);
        M wanted = rig.World[cloak.Id];

        session.Run("clip join Both from Take 01, Again blend 4");
        Assert.All(s.Keys.Values, k => { Assert.Equal(1, k["t/root/x"]); Assert.Equal(30, k["r/root/y"]); });
        var after = World(session);
        for (int i = 0; i <= 32; i += 2)
            foreach (var (joint, m) in before[i]) if (joint != "root") Assert.True(Off(m, after[i][joint]) < 2e-4f, joint + " at " + i / 2);
        s.Seek(13); rig.Stand(s);
        Assert.True(Off(wanted, rig.World[cloak.Id]) < 2e-4f);
        // The second time round starts where, and the way, the first one ended.
        // Between the two the lean is mixed, so only the place and the direction are the same.
        Assert.InRange(V.Distance(Flat(before[36]["hips"]), Flat(after[36]["hips"])), 0, 1e-3f);
        Assert.InRange(Between(Facing(before[36]["hips"]), Facing(after[36]["hips"])), 0, 1);
        Assert.InRange(V.Distance(Flat(after[72]["hips"]), Flat(before[36]["hips"])), 1.7f, 2.1f);

        session.Run("clip join Placed from Take 01, Again blend 0 as-placed");
        s.Seek(20); rig.Stand(s);
        s.UseClip("Again"); s.Seek(0); var own = session.Rig.Skeleton(); own.Stand(s);
        Assert.True(Off(own.World["hips"], rig.World["hips"]) < 2e-4f);
    }

    [Fact]
    public void JoiningASkeletonWithHipsOnTopAndOneWithoutHips()
    {
        var s = new Scene { Model = "Empty", Joints = [new("hips", "", new(0, 1, 0)), new("spine", "hips", new(0, .2f, 0))], End = 10 };
        var rig = new Rig("Empty");
        Key(s, 0, ("r/hips/y", 0), ("t/hips/z", 0)); Key(s, 10, ("t/hips/z", 1), ("r/hips/y", 90));
        ClipMoves.Join(s, rig, "Twice", ["Take 01", "Take 01"], 0);
        Assert.Equal(20, s.End);
        Assert.Equal(1, s.Keys[20]["t/hips/x"], 4); Assert.Equal(1, s.Keys[20]["t/hips/z"], 4);
        Assert.Equal(180, Math.Abs(s.Keys[20]["r/hips/y"]), 2);
        Assert.Equal(-90f, ClipMoves.Place(s, rig, 2, 3, -90), 2);
        s.Seek(0); rig.Stand(s);
        Assert.True(V.Distance(new(2, 1, 3), rig.World["hips"].Translation) < 1e-4f);

        s = new Scene { Model = "Empty", Joints = [new("Pivot", "", default)], End = 10, PhysicsOwned = ["Pivot"] };
        Key(s, 0, ("r/Pivot/y", 170)); Key(s, 10, ("r/Pivot/y", 170));
        s.NewClip("B"); s.SetLength(10); s.PhysicsOwned = null;
        Key(s, 0, ("r/Pivot/y", -170)); Key(s, 10, ("r/Pivot/y", -170));
        ClipMoves.Join(s, rig, "Short way", ["Take 01", "B"], 4);
        Assert.Equal(180, s.Keys[8]["r/Pivot/y"], 2); Assert.Equal(190, s.Keys[16]["r/Pivot/y"], 2);
        Assert.Contains("Pivot", s.PhysicsOwned!);
        Assert.Throws<InvalidOperationException>(() => ClipMoves.Place(s, rig, 0, 0));
    }

    [Fact]
    public void HeldPosesStillJumpInAJoinedClip()
    {
        var s = Run("new Mira").Scene; s.SetLength(12);
        Key(s, 0, ("r/head/y", 0)); Key(s, 8, ("r/head/y", 60)); s.SetEase(0, Easing.Hold);
        ClipMoves.Join(s, new Rig("Mira"), "J", ["Take 01", "Take 01"], 2);
        foreach (float f in new[] { 7.9f, 17.9f }) { s.Seek(f); Assert.Equal(0, s.Get("r/head/y"), 3); s.Seek(f + .1f); Assert.Equal(60, s.Get("r/head/y"), 3); }
    }

    [Theory, MemberData(nameof(Characters))]
    public void PlacingMovesTheWholeMovementAndOnlyOnce(string start, string[] sliders)
    {
        foreach (bool rooted in new[] { false, true })
            foreach (string ease in Easing.All.Select(e => e.Kind))
            {
                var session = Fighter(start, sliders);
                var s = session.Scene;
                s.UseClip("Walk");
                if (rooted)
                {
                    // Leaning and turning together, with a full spin that must stay one.
                    s.Keys[0]["r/root/x"] = 25; s.Keys[0]["r/root/z"] = -10; s.Keys[15]["r/root/y"] = 80; s.Keys[30]["r/root/y"] = 400; s.Keys[30]["t/root/x"] = 1;
                    s.Seek(0);
                }
                foreach (int f in s.Keys.Keys) s.SetEase(f, ease);
                var before = World(session);
                session.Run("clip place 0.5 1.2 facing 180");
                Assert.Equal([0, 15, 30], s.Keys.Keys); Assert.Equal(ease, s.EaseAt(15));
                var after = World(session);
                Assert.InRange(V.Distance(new(.5f, 0, 1.2f), Flat(after[0]["hips"])), 0, 1e-4f);
                Assert.InRange(Between(180, Facing(after[0]["hips"])), 0, .01f);
                float turn = (180 - Facing(before[0]["hips"])) * (MathF.PI / 180);
                M rigid = M.CreateTranslation(-Flat(before[0]["hips"])) * M.CreateRotationY(turn) * M.CreateTranslation(.5f, 0, 1.2f);
                for (int i = 0; i < before.Count; i++)
                    foreach (var (joint, m) in before[i]) Assert.True(Off(m * rigid, after[i][joint]) < 5e-4f, $"{joint} at {i / 2f}: {Off(m * rigid, after[i][joint])}");
                string once = s.Pack();
                session.Run("clip place 0.5 1.2 facing 180"); Assert.Equal(once, s.Pack());
                session.Run("clip place 0.5 1.2"); Assert.Equal(once, s.Pack());
                session.Run("clip place -3 0"); // without facing the heading stays
                Assert.InRange(Between(180, Facing(World(session)[0]["hips"])), 0, .01f);
            }
    }

    [Fact]
    public void PlacingAClipWithoutKeysMovesThePose()
    {
        var session = Run("new Mira", "set height 1.1", "turn hips 0 20 0", "clip place 2 -1 facing 90");
        Assert.Empty(session.Scene.Keys);
        var hips = session.Rig.World["hips"];
        Assert.InRange(V.Distance(new(2, 0, -1), Flat(hips)), 0, 1e-4f); Assert.Equal(90, Facing(hips), 2);
        string once = session.Scene.Pack();
        session.Run("clip place 2 -1 facing 90"); Assert.Equal(once, session.Scene.Pack());
        session.Run("undo 2"); Assert.Equal(0, session.Rig.World["hips"].M41, 3);
    }

    [Fact]
    public void AnotherSpeedKeepsTheEndsAndMovesTheRest()
    {
        foreach (string setting in new[] { "30%", "5%", "150%", "800%", "50% smooth", "400% smooth", "5% smooth" })
        {
            var session = Fighter("new Mira", "set height 1.2");
            var s = session.Scene; s.UseClip("Walk"); s.SetLength(40);
            s.SetEase(15, Easing.Out);
            var before = World(session);
            session.Run("frame 24"); session.Run("time 4 to 24 at " + setting);
            int length = s.End - 20, more = length - 20;
            float speed = float.Parse(setting.Split('%')[0]) / 100;
            if (!setting.Contains("smooth")) Assert.Equal((int)MathF.Round(20 / speed, MidpointRounding.AwayFromZero), length);
            Assert.Equal(24 + more, s.Playhead);
            var after = World(session);
            void Same(int old, int now) { foreach (var (j, m) in before[2 * old]) Assert.True(Off(m, after[2 * now][j]) < 2e-4f, $"{setting}: {j}, {old} against {now}"); }
            for (int f = 0; f <= 4; f++) Same(f, f);
            for (int f = 24; f <= 40; f++) Same(f, f + more);
            Assert.Contains(30 + more, s.Keys.Keys); Assert.Equal(30 + more, s.Keys.Keys.Last());
            // The hips only ever go forward here, so time must never run backwards.
            for (int i = 1; i < after.Count; i++) Assert.True(after[i]["hips"].M43 >= after[i - 1]["hips"].M43 - 1e-5f);
            string saved = s.Pack(); Assert.Equal(saved, Scene.Read(saved).Pack());
            session.Run("undo"); Assert.Equal(40, session.Scene.End); Assert.Equal(3, session.Scene.Keys.Count);
        }
    }

    [Fact]
    public void ASmoothChangeStartsAndEndsAtNormalSpeed()
    {
        var s = Run("new Mira").Scene; s.SetLength(60);
        Key(s, 0, ("t/hips/z", 0)); Key(s, 60, ("t/hips/z", 60));
        int length = ClipMoves.Retime(s, new Rig("Mira"), 10, 50, .25f, smooth: true);
        float[] at = [.. Enumerable.Range(0, s.End + 1).Select(f => { s.Seek(f); return s.Get("t/hips/z"); })];
        Assert.Equal(1, at[11] - at[10], .02f); Assert.Equal(1, at[10 + length] - at[9 + length], .02f);
        Assert.Equal(.25f, at[11 + length / 2] - at[10 + length / 2], .01f);
        Assert.Equal(10, at[10]); Assert.Equal(50, at[10 + length]); Assert.Equal(60, at[^1]);
    }

    [Fact]
    public void SparseKeysOutsideStayAsTheyAre()
    {
        var s = Run("new Mira").Scene; s.SetLength(72);
        foreach (int f in new[] { 0, 10, 20, 30, 40, 50 }) Key(s, f, ("r/head/y", f * 2));
        s.SetEase(0, Easing.Overshoot); s.SetEase(10, Easing.Hold); s.SetEase(40, Easing.In);
        var old = s.Keys.ToDictionary(k => k.Key, k => k.Value);
        var rig = new Rig("Mira");
        ClipMoves.Retime(s, rig, 20, 30, .5f);
        Assert.Equal([0, 10, .. Enumerable.Range(20, 21), 50, 60], s.Keys.Keys);
        Assert.Equal(82, s.End);
        Assert.Equal([(0, Easing.Overshoot), (10, Easing.Hold), (50, Easing.In)], s.Eases!.Select(e => (e.Key, e.Value)));
        foreach (var (was, now) in new[] { (0, 0), (10, 10), (40, 50), (50, 60) }) Assert.Equal(old[was], s.Keys[now]);
        // Nothing moves after the last key, so only the length changes there.
        ClipMoves.Retime(s, rig, 62, 82, 2);
        Assert.Equal(72, s.End); Assert.Equal(60, s.Keys.Keys.Last());
        string before = s.Pack();
        Assert.Throws<InvalidOperationException>(() => ClipMoves.Retime(s, rig, 5, 30, 1)); Assert.Equal(before, s.Pack());
    }

    // Seen from above, the hips' heading turns right round as a flip passes the vertical.
    [Theory, InlineData(0), InlineData(2), InlineData(4), InlineData(6)]
    public void AFlipCutInTheMiddleJoinsWithoutARoll(int blend)
    {
        var s = Run("new Mira", "clip rename A", "clip length 6", "key 0", "frame 6", "turn hips -89 0 0", "clip new B", "clip length 6",
            "turn hips -91 0 0", "key 0", "frame 6", "turn hips -180 0 0", "clip join J from A, B blend " + blend);
        for (int f = 0; f <= s.Scene.End; f++)
        {
            s.Scene.Seek(f); s.Rig.Stand(s.Scene);
            V side = V.Normalize(V.TransformNormal(V.UnitX, s.Rig.World["hips"]));
            Assert.True(side.X > .99f, $"The body rolled sideways at frame {f}: {side}");
        }
    }

    [Fact]
    public void FreezingHoldsOneFrame()
    {
        foreach (string? ease in new[] { null, Easing.Smooth, Easing.Hold, Easing.Overshoot })
            foreach (int frame in new[] { 0, 1, 15, 26, 30, 36, 40 })
            {
                var session = Fighter("new Mira");
                var s = session.Scene; s.UseClip("Walk"); s.SetLength(40);
                if (ease != null) foreach (int f in s.Keys.Keys) s.SetEase(f, ease);
                var before = World(session);
                session.Run($"time freeze {frame} for 4");
                Assert.Equal(44, s.End);
                var after = World(session);
                for (int f = 0; f <= 44; f++)
                    Assert.True(before[2 * (f <= frame ? f : Math.Max(frame, f - 4))].Max(j => Off(j.Value, after[2 * f][j.Key])) < 1e-4f, $"{ease} {frame} at {f}");
                for (int i = 2 * frame; i <= 2 * frame + 8; i++) Assert.Equal(0, after[i].Max(j => Off(j.Value, after[2 * frame][j.Key])), 5);
            }
    }

    [Fact]
    public void HoldsInsideAnotherSpeedStayJumps()
    {
        foreach (float speed in new[] { .3f, .07f, .5f, 1.7f, 3 })
        {
            var s = Run("new Mira").Scene; s.SetLength(40);
            foreach (int f in new[] { 0, 7, 8, 9, 21, 40 }) { Key(s, f, ("r/head/y", f)); s.SetEase(f, Easing.Hold); }
            int length = ClipMoves.Retime(s, new Rig("Mira"), 3, 25, speed);
            Assert.Equal(18 + length, s.End);
            var seen = new HashSet<float>();
            for (float f = 0; f <= s.End; f += .25f) { s.Seek(f); seen.Add(s.Get("r/head/y")); }
            Assert.True(seen.IsSubsetOf([0f, 7, 8, 9, 21, 40]) && seen.IsSupersetOf([0f, 21, 40]), string.Join(" ", seen));
            s.Seek(s.End - .01f); Assert.Equal(21, s.Get("r/head/y"));
        }
    }

    [Fact]
    public void AnglesACircleApartDoNotSpin()
    {
        var s = Run("new Mira").Scene; s.SetLength(24);
        // The same steady turn, written three different ways from frame to frame.
        for (int f = 0; f <= 24; f++)
        {
            V v = new(10, 170 + f * 2, 5);
            if (f >= 6) v.Y -= 360;
            if (f >= 12) v = new(180 - v.X, v.Y + 180, v.Z + 180);
            if (f >= 18) v = new(10, 170 + f * 2, 365);
            Key(s, f, ("r/hips/x", v.X), ("r/hips/y", v.Y), ("r/hips/z", v.Z));
        }
        ClipMoves.Retime(s, new Rig("Mira"), 3, 20, .3f);
        int length = s.End - 7;
        for (int i = 0; i <= length * 2; i++)
        {
            float f = 3 + i / 2f; s.Seek(f);
            var wanted = Turns.Of(new V(10, 170 + 2 * (3 + 17f * i / 2 / length), 5));
            Assert.InRange(Math.Abs(Quaternion.Dot(wanted, s.Rotation("hips"))), .99999f, 1.00001f);
        }
        // An odd blend is matched between two frames, right where the numbers jump.
        s.SetLength(s.End);
        s = Run("new Mira").Scene; s.SetLength(10);
        for (int f = 0; f <= 10; f++) Key(s, f, ("r/hips/y", f < 8 ? 178 : -178));
        ClipMoves.Join(s, new Rig("Mira"), "J", ["Take 01", "Take 01"], 5);
        for (float f = 0; f <= 15; f += .5f) { s.Seek(f); Assert.InRange(Between(180, s.Get("r/hips/y")), 0, 8.1f); }
    }

    [Fact]
    public void AFullSpinBetweenSparseKeysIsKept()
    {
        foreach (float speed in new[] { .5f, 4 })
        {
            var s = Run("new Mira").Scene; s.SetLength(24);
            Key(s, 0, ("r/hips/y", 0)); Key(s, 24, ("r/hips/y", 1080));
            ClipMoves.Retime(s, new Rig("Mira"), 0, 24, speed);
            s.Seek(s.End / 4f); Assert.Equal(270, s.Get("r/hips/y"), 1);
            s.Seek(s.End); Assert.Equal(1080, s.Get("r/hips/y"));
        }
    }

    [Fact]
    public void RefusedMovesChangeNothing()
    {
        var session = Fighter("new Mira");
        session.Scene.NewClip("Empty one"); session.Scene.NewClip("Long"); session.Scene.SetLength(2390); session.Scene.Key(0); session.Scene.UseClip("Walk");
        string before = session.Scene.Pack();
        void No(string line, string why)
        {
            string said = Refused(session, line);
            Assert.True(said.Contains(why, StringComparison.OrdinalIgnoreCase), line + ": " + said);
            Assert.Equal(before, session.Scene.Pack());
        }
        No("clip join", "Write it like this"); No("clip join Fight", "Write it like this"); No("clip join from Walk, Jab", "Write it like this");
        No("clip join Fight from Walk", "at least two"); No("clip join Fight from Walk,, Jab", "Write it like this");
        No("clip join Fight from Walk, Punch", "no clip called \"Punch\""); No("clip join JAB from Walk, Jab", "already a clip");
        No("clip join Fight from Walk, Empty one", "no keys");
        No("clip join Fight from Walk, Jab blend 21", "too long for \"Jab\""); No("clip join Fight from Walk, Jab, Kick blend 11", "10 or less");
        No("clip join Fight from Walk, Jab blend lots", "whole number"); No("clip join Fight from Walk, Jab blend -2", "whole number");
        No("clip join Fight from Walk, Long blend 0", "2420 frames");
        No("clip place 1", "Write it like this"); No("clip place 1 two", "not a number"); No("clip place 1 2 facing", "Write it like this"); No("clip place 5000 0", "1000 metres");
        No("time", "Write it like this"); No("time 4 to 40 at 30%", "between frame 0 and 30"); No("time 9 to 9 at 30%", "earlier frame first");
        No("time 4 to 10 at 4%", "5% to 800%"); No("time 4 to 10 at 801%", "5% to 800%"); No("time 4 to 10 at 0.3", "percentage"); No("time 4 to 10 at 30% slowly", "Write it like this");
        No("time 4.5 to 10 at 30%", "whole number"); No("time freeze 31 for 2", "0 to 30"); No("time freeze 3 for 0", "1 frame or more"); No("time freeze 3 for 2400", "2430 frames");
        session.Run("clip use Empty one"); before = session.Scene.Pack();
        No("time 4 to 10 at 30%", "no keys"); No("time freeze 4 for 2", "no keys");
        session.Run("clip use Long"); before = session.Scene.Pack();
        No("time 0 to 20 at 50%", "2410 frames");
        session.Run("undo"); Assert.Equal("Empty one", session.Scene.Clip); // the last thing that worked, not a refused line
        session.Scene.Pending = true; before = session.Scene.Pack();
        No("clip join Fight from Walk, Jab", "not been recorded");
        session = Run("new Empty"); before = session.Scene.Pack();
        No("clip place 0 0", "skeleton");
    }

    // Doing something again can list the same tracks in another order.
    static string Sorted(string json)
    {
        static JsonNode? Sort(JsonNode? n) => n is JsonObject o ? new JsonObject(o.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => KeyValuePair.Create(p.Key, Sort(p.Value)))) :
            n is JsonArray a ? new JsonArray([.. a.Select(Sort)]) : n?.DeepClone();
        return Sort(JsonNode.Parse(json))!.ToJsonString();
    }

    [Fact]
    public void EachMoveIsOneStepAndSurvivesSaving()
    {
        var session = Fighter("recipe nyx");
        foreach (string line in new[] { "clip join \"Far from home\" from Walk, Jab, Kick as-placed blend 4", "clip place 0 1.2 facing 180", "time 24 to 40 at 30% smooth", "time freeze 26 for 4", "clip join Again from Far from home, Walk" })
        {
            string before = session.Scene.Pack();
            session.Run(line);
            string after = session.Scene.Pack();
            Assert.NotEqual(before, after);
            Assert.Equal(after, Scene.Read(after).Pack());
            session.Run("undo"); Assert.Equal(before, session.Scene.Pack());
            session.Run(line); Assert.Equal(Sorted(after), Sorted(session.Scene.Pack()));
        }
        Assert.Equal(["Walk", "Jab", "Kick", "Far from home", "Again"], session.Scene.ClipNames());
    }

    [Fact]
    public void RecordedMotionWithSimulatedHairJoinsAndSlowsDown()
    {
        var session = new Session { Folder = Path.Combine(AppContext.BaseDirectory, "Fixtures") };
        foreach (string line in new[] { "recipe nyx", "set height 1.15", "motion import walk-and-wave.bvh as Walk", "physics hair flow" }) session.Run(line);
        var s = session.Scene;
        Assert.NotEmpty(s.PhysicsOwned!);
        var owned = s.PhysicsOwned!.ToHashSet();
        var alone = World(session);
        session.Run("clip join Twice from Walk, Walk blend 7");
        Assert.Equal(owned, s.PhysicsOwned);
        // Half frames too: nothing may spin between two keys.
        float Fastest(List<Dictionary<string, M>> w) => Enumerable.Range(1, w.Count - 1).Max(i => w[i].Max(j => Turn(w[i - 1][j.Key], j.Value)));
        float own = Fastest(alone);
        Assert.InRange(Fastest(World(session)), 0, own * 1.5f);
        int end = s.End;
        session.Run("time 10 to 40 at 35%"); session.Run("time freeze 20 for 5");
        Assert.Equal(end - 30 + 86 + 5, s.End);
        Assert.InRange(Fastest(World(session)), 0, own * 1.5f);
        Assert.Equal(owned, s.PhysicsOwned);
    }
}
