namespace Studio.Tests;

[Trait("Category", "Slow")]
public class HairMotionTests
{
    [Theory]
    [InlineData("celeste", false)]
    [InlineData("lyra", true)]
    public void ContinuousTurnClosesWithMotionFromThePreviousCycle(string name, bool soft)
    {
        var editor = new Session();
        editor.Run("recipe " + name);
        editor.Run("showcase-anim");
        var scene = editor.Scene;
        int end = scene.End;
        // Three uninterrupted turns followed by a different pose make an open reference clip. Long hair
        // needs two of them to forget that it started at rest.
        var reference = Scene.Read(scene.Pack());
        reference.End = 3 * end + 1;
        foreach (var (frame, key) in scene.Keys) (reference.Keys[end + frame], reference.Keys[2 * end + frame]) = (new(key), new(key));
        reference.Keys[reference.End] = new(reference.Keys[0]) { ["r/head/y"] = 30 };
        SpringSolver.BakeHair(reference, editor.Rig, soft);
        SpringSolver.BakeHair(scene, editor.Rig, soft);

        var tracks = scene.Keys[0].Keys.Where(k => k.StartsWith("r/hair_") || k.StartsWith("r/twintail_")).ToArray();
        float Gap(int frame, Scene other, int otherFrame) =>
            tracks.Max(k => MathF.Abs(scene.Keys[frame][k] - other.Keys[otherFrame][k]));
        Assert.Equal(0f, Gap(0, scene, end));
        Assert.True(Gap(0, reference, 0) > .05f); // The open clip still starts at rest.
        for (int i = 0; i <= 3; i++)
            Assert.InRange(Gap(i, reference, 2 * end + i), 0f, .05f);
    }

    [Fact]
    public void RestoringABakePreservesHowHairSettles()
    {
        var editor = new Session();
        editor.Run("recipe celeste");
        editor.Run("showcase-anim");
        editor.Scene.Seek(24);
        string before = editor.Scene.Pack();
        editor.Run("physics hair flow");
        var baked = editor.Scene;
        string redo = baked.Pack();
        editor.Run("undo");
        Assert.Equal(before, editor.Scene.Pack());
        var restored = Scene.Read(redo);
        Assert.NotEmpty(restored.PhysicsOwned!);
        Assert.All(restored.PhysicsOwned!, bone => Assert.StartsWith("hair_", bone));
        SpringSolver.SolveStatic(baked, editor.Rig);
        SpringSolver.SolveStatic(restored, editor.Rig);
        foreach (var (key, value) in baked.Values.Where(kv => kv.Key.StartsWith("r/hair_")))
            Assert.Equal(value, restored.Values[key]);
    }

    [Fact]
    public void NeutralAndClearedProjectsOmitSimulationOwnership()
    {
        var neutral = Scene.Read("""{"Format":2,"Model":"Mira"}""");
        Assert.DoesNotContain("PhysicsOwned", neutral.Pack());
        Assert.Equal(2, neutral.Format);

        var editor = new Session();
        editor.Run("recipe nyx");
        editor.Run("physics settle");
        string settled = editor.Scene.Pack();
        editor.Run("physics clear");
        Assert.DoesNotContain("PhysicsOwned", editor.Scene.Pack());
        editor.Run("undo");
        Assert.Equal(settled, editor.Scene.Pack());
        Assert.NotEmpty(editor.Scene.PhysicsOwned!);
        Poses.APose(editor.Scene, editor.Rig);
        Assert.DoesNotContain("PhysicsOwned", editor.Scene.Pack());
    }

    [Theory]
    [InlineData("nyx", false)]
    [InlineData("vesper", false)]
    [InlineData("test-ponytail", false)]
    [InlineData("test-ponytail", true)]
    [InlineData("nyx", true)]
    [InlineData("lyra", false)]
    [InlineData("lyra", true)]
    public void HairSettlesAfterAQuickTurn(string name, bool soft)
    {
        var session = new Session();
        session.Run("recipe " + name);
        var scene = session.Scene;
        scene.End = 60;
        scene.Key(0);
        scene.Values["r/head/y"] = 42;
        scene.Key(6);
        scene.Values["r/head/y"] = 0;
        scene.Key(12);
        scene.Key(60);
        SpringSolver.BakeHair(scene, session.Rig, soft);
        float Difference(int a, int b) => scene.Keys[a].Keys.Max(k => MathF.Abs(scene.Keys[a][k] - scene.Keys[b][k]));
        string worst = scene.Keys[59].Keys.MaxBy(k => MathF.Abs(scene.Keys[59][k] - scene.Keys[60][k]))!;
        Assert.True(Difference(59, 60) <= .1f, $"{worst} still moves: {string.Join(" ", Enumerable.Range(50, 11).Select(f => scene.Keys[f][worst].ToString("0.00")))}");
        Assert.InRange(Difference(0, 60), 0, .5f);
    }

    [Theory]
    [InlineData("lyra", "twintail")]
    [InlineData("test-ponytail", "pony")]
    [InlineData("celeste", "hair")]
    [InlineData("vesper", "hair")]
    public void HairFollowsMotionWithoutReplacingOtherTracks(string name, string prefix)
    {
        var editor = new Session();
        editor.Run("recipe " + name);
        var scene = editor.Scene;
        scene.End = 40;
        var chain = editor.Rig.Springs.First(c => c.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        var other = editor.Rig.Springs.First(c => !c.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        var keep = "r/" + other.Bones[0] + "/z";
        foreach (var (frame, yaw) in new[] { (0, 0), (8, 32), (17, -25), (23, 0), (40, 0) })
        {
            scene.Values["r/head/y"] = yaw;
            scene.Values[keep] = yaw * .1f;
            scene.Values["f/EYE_Joy_L"] = frame == 8 ? 1 : 0;
            scene.Key(frame);
        }
        scene.Seek(13);
        string original = scene.Pack();
        editor.Run("physics hair flow");
        Assert.Equal(13, scene.Playhead);
        Assert.Equal(41, scene.Keys.Count);
        var before = Scene.Read(original);
        foreach (var (frame, key) in scene.Keys)
        {
            before.Seek(frame);
            foreach (string track in new[] { keep, "r/head/y", "f/EYE_Joy_L" })
                Assert.Equal(before.Values[track], key[track]);
            Assert.All(key.Values, value => Assert.True(float.IsFinite(value)));
        }
        var tracks = chain.Bones.SelectMany(b => "xyz".Select(a => $"r/{b}/{a}")).ToArray();
        float[] Sample() => scene.Keys.Values.SelectMany(k => tracks.Select(t => k[t])).ToArray();
        var flow = Sample();
        Assert.Contains(tracks, t => Math.Abs(scene.Keys[23][t] - scene.Keys[26][t]) > .05f);
        editor.Run("physics hair flow");
        Assert.Equal(flow, Sample());
        editor.Run("physics hair soft");
        Assert.NotEqual(flow, Sample());
        editor.Run("undo 3");
        Assert.Equal(original, editor.Scene.Pack());
    }

    [Fact]
    public void RejectsEmptyAnimationAndInvalidModesWithoutChangingTheProject()
    {
        var editor = new Session();
        editor.Run("recipe nyx");
        string original = editor.Scene.Pack();
        Assert.Throws<InvalidOperationException>(() => editor.Run("physics hair soft"));
        Assert.Throws<InvalidOperationException>(() => editor.Run("physics hair unknown"));
        Assert.Equal(original, editor.Scene.Pack());
    }

    static Session Fight(string name)
    {
        var editor = new Session { Folder = Path.Combine(AppContext.BaseDirectory, "Fixtures") };
        editor.Run("recipe " + name);
        editor.Run("motion import fight-moves.bvh as Fight");
        return editor;
    }

    static bool Swings(string track) => track.StartsWith("r/hair_") || track.StartsWith("r/twintail_");

    // Hair points more than 15 mm under the skin or clothes of the trunk and legs. Points that already
    // start inside, such as the roots and hair styled into a collar, do not count.
    static int Buried(Rig rig, Scene scene)
    {
        const float cell = .03f;
        var hair = rig.Parts.Where(p => p.Name.StartsWith("hair") && p.Weights.Length > 0).ToArray();
        var body = rig.Parts.Where(p => p.Name.StartsWith("skin") || p.Name.Contains("suit") || p.Name.Contains("corset") || p.Name.Contains("top"))
            .Where(p => p.Weights.Length > 0).ToArray();
        string Main(Surface p, int v) => rig.Base[p.Bones[Enumerable.Range(v * 4, 4).MaxBy(k => p.Weights[k])]].Name;
        bool Counts(string bone) => bone is "hips" or "spine" or "chest" or "upperChest" || bone.EndsWith("Leg");
        var skin = body.SelectMany(p => p.Indices.Distinct().Select(v => (Part: p, V: v, Bone: Main(p, v)))).ToArray();
        static (int, int, int) At(V p) => ((int)MathF.Floor(p.X / cell), (int)MathF.Floor(p.Y / cell), (int)MathF.Floor(p.Z / cell));

        float[][] Depths()
        {
            var grid = new Dictionary<(int, int, int), List<(V Point, V Normal, bool Counts)>>();
            foreach (var (part, v, bone) in skin)
            {
                V n = V.TransformNormal(part.Normals[v], rig.Inverse[rig.Base.FindIndex(b => b.Name == bone)] * rig.World[bone]);
                var at = At(part.World[v]);
                if (!grid.TryGetValue(at, out var list)) grid[at] = list = [];
                list.Add((part.World[v], V.Normalize(n), Counts(bone)));
            }
            return hair.Select(h => h.World.Where((_, i) => i % 5 == 0).Select(p =>
            {
                var (x, y, z) = At(p);
                float best = float.MaxValue, depth = 0;
                for (int a = -1; a < 2; a++) for (int b = -1; b < 2; b++) for (int c = -1; c < 2; c++)
                    if (grid.TryGetValue((x + a, y + b, z + c), out var list))
                        foreach (var (point, normal, counts) in list)
                            if (V.DistanceSquared(point, p) is var d && d < best) (best, depth) = (d, counts ? V.Dot(point - p, normal) : 0);
                return depth;
            }).ToArray()).ToArray();
        }

        rig.Update(new Scene { Model = scene.Model });
        var rest = Depths();
        int found = 0;
        for (int frame = 0; frame <= scene.End; frame += 2)
        {
            scene.Seek(frame);
            rig.Update(scene);
            var now = Depths();
            for (int h = 0; h < now.Length; h++)
                for (int i = 0; i < now[h].Length; i++) if (rest[h][i] < -.004f && now[h][i] > .015f) found++;
        }
        return found;
    }

    [Theory]
    [InlineData("celeste", 0, 0)]
    [InlineData("celeste", 180, 0)]
    [InlineData("vesper", 0, 6)]
    [InlineData("vesper", 180, 6)]
    public void HairStaysOutOfTheBodyInAFightWhicheverWayItFaces(string name, float facing, int allowed)
    {
        var editor = Fight(name);
        foreach (var key in editor.Scene.Keys.Values) key["r/root/y"] = key.GetValueOrDefault("r/root/y") + facing;
        editor.Scene.Seek(0);
        editor.Run("physics hair flow");
        Assert.InRange(Buried(editor.Rig, editor.Scene), 0, allowed);
    }

    [Fact]
    public void HairMovesTheSameWhicheverWayTheCharacterFaces()
    {
        Dictionary<int, Dictionary<string, float>> Bake(float facing)
        {
            var editor = Fight("nyx");
            foreach (var key in editor.Scene.Keys.Values) key["r/root/y"] = key.GetValueOrDefault("r/root/y") + facing;
            editor.Scene.Seek(0);
            editor.Run("physics hair flow");
            return new(editor.Scene.Keys);
        }
        var (front, back) = (Bake(0), Bake(180));
        // Rounding grows a little in a long swing, so only the first second is compared.
        for (int frame = 0; frame <= 24; frame++)
            foreach (var (track, value) in front[frame])
                if (Swings(track)) Assert.InRange(back[frame][track], value - 1f, value + 1f);
    }

    [Theory]
    [InlineData("celeste")]
    [InlineData("nyx")]
    [InlineData("vesper")] // Has a curled tail.
    [InlineData("test-moth")] // Has wings.
    public void StandingStillKeepsTheDesignedShape(string name)
    {
        var editor = new Session();
        editor.Run("recipe " + name);
        editor.Scene.End = 24;
        editor.Scene.Key(0);
        editor.Scene.Key(24);
        editor.Rig.Update(editor.Scene);
        var designed = editor.Rig.Parts.Select(p => p.World.ToArray()).ToArray();
        editor.Run("physics bake");
        editor.Scene.Seek(24);
        editor.Rig.Update(editor.Scene);
        for (int p = 0; p < designed.Length; p++)
            for (int i = 0; i < designed[p].Length; i++)
                Assert.True(V.Distance(designed[p][i], editor.Rig.Parts[p].World[i]) < .003f, $"{editor.Rig.Parts[p].Name} {i} moved");
    }

    [Fact]
    public void LongHairComesToRest()
    {
        var editor = new Session();
        editor.Run("recipe celeste");
        var scene = editor.Scene;
        scene.End = 120;
        scene.Key(0);
        scene.Values["r/head/y"] = 42;
        scene.Key(6);
        scene.Values["r/head/y"] = 0;
        scene.Key(12);
        scene.Key(120);
        editor.Run("physics hair flow");
        Assert.All(scene.Keys[120].Where(k => Swings(k.Key)), k => Assert.InRange(k.Value - scene.Keys[119][k.Key], -.2f, .2f));
        Assert.All(scene.Keys[120].Where(k => Swings(k.Key)), k => Assert.InRange(k.Value - scene.Keys[0][k.Key], -2f, 2f));
    }

    [Fact]
    public void HairThatTouchesTheBackDoesNotTwitch()
    {
        var editor = new Session();
        editor.Run("recipe celeste");
        editor.Run("showcase-anim");
        editor.Run("physics hair flow");
        var keys = editor.Scene.Keys;
        int sudden = 0;
        for (int frame = 2; frame <= editor.Scene.End; frame++)
            foreach (string track in keys[0].Keys.Where(Swings))
            {
                float change = MathF.Abs(keys[frame][track] - 2 * keys[frame - 1][track] + keys[frame - 2][track]);
                Assert.True(change < 22, $"{track} jumps {change} degrees at {frame}");
                if (change > 10) sudden++;
            }
        Assert.InRange(sudden, 0, 25);
    }

    [Theory]
    [InlineData("hips", .5f)]
    [InlineData("head", 1.5f)]
    public void AResizedCharacterKeepsItsStyleAtRest(string bone, float size)
    {
        var editor = new Session();
        editor.Run("recipe celeste");
        foreach (char axis in "xyz") editor.Scene.Values[$"s/{bone}/{axis}"] = size;
        editor.Scene.End = 24;
        editor.Scene.Key(0);
        editor.Scene.Key(24);
        editor.Run("physics bake");
        Assert.All(editor.Scene.Keys[24].Where(k => Swings(k.Key)), k => Assert.InRange(k.Value, -2f, 2f));
    }

    [Theory]
    [InlineData("celeste")]
    [InlineData("vesper")] // Also has a tail and a skirt.
    public void ACutToAnotherPlaceDoesNotFlingAnything(string name)
    {
        var editor = new Session();
        editor.Run("recipe " + name);
        var scene = editor.Scene;
        scene.End = 30;
        scene.Key(0);
        scene.Key(10);
        scene.Values["t/hips/x"] = 3;
        scene.Key(11);
        scene.Key(30);
        editor.Run("physics bake");
        Assert.All(scene.Keys.Values.SelectMany(k => k).Where(k => Swings(k.Key) || k.Key.StartsWith("r/skirt_")), k => Assert.InRange(k.Value, -2f, 2f));
    }

    [Fact]
    public void ALoopingClipStillLoopsAfterBakingEverything()
    {
        var editor = new Session();
        editor.Run("recipe vesper");
        var scene = editor.Scene;
        scene.End = 30;
        scene.Key(0);
        scene.Values["r/hips/y"] = 360;
        scene.Key(30);
        editor.Run("physics bake");
        foreach (var (track, value) in scene.Keys[0])
            if (track != "r/hips/y") Assert.InRange(scene.Keys[30][track] - value, -.1f, .1f);
    }
}
