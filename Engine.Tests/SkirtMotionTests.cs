namespace Studio.Tests;

[Trait("Category", "Slow")]
public class SkirtMotionTests
{
    static Session Fight(string name)
    {
        var editor = new Session { Folder = Path.Combine(AppContext.BaseDirectory, "Fixtures") };
        editor.Run("recipe " + name);
        editor.Run("motion import fight-moves.bvh as Fight");
        return editor;
    }

    static string[] SkirtTracks(Rig rig) => rig.Base.Where(b => SkirtRing.Owns(b.Name))
        .SelectMany(b => "xyz".Select(axis => $"r/{b.Name}/{axis}")).ToArray();

    static bool Skirt(string track) => track.StartsWith("r/skirt_", StringComparison.Ordinal);

    // Points of the thighs and seat that lie outside the skirt: the straight line to them from the
    // middle of their own bone comes out through the cloth.
    static int Poking(Rig rig)
    {
        var skirt = rig.Parts.Single(p => p.Name == "outfit_skirt");
        int found = 0;
        foreach (var part in rig.Parts.Where(p => p.Name is "skin_body" or "outfit_under_shorts"))
            foreach (int v in part.Indices.Distinct())
            {
                int k = Enumerable.Range(v * 4, 4).MaxBy(i => part.Weights[i]);
                string bone = rig.Base[part.Bones[k]].Name;
                if (!bone.EndsWith("UpperLeg") && bone != "hips") continue;
                V a = rig.World[bone == "hips" ? "spine" : bone].Translation;
                V b = bone == "hips" ? (rig.World["leftUpperLeg"].Translation + rig.World["rightUpperLeg"].Translation) / 2
                    : rig.World[bone.Replace("Upper", "Lower")].Translation;
                V p = part.World[v], from = a + (b - a) * Math.Clamp(V.Dot(p - a, b - a) / (b - a).LengthSquared(), 0, 1), ray = p - from;
                for (int t = 0; t < skirt.Indices.Length; t += 3)
                {
                    V o = skirt.World[skirt.Indices[t]], e = skirt.World[skirt.Indices[t + 1]] - o, f = skirt.World[skirt.Indices[t + 2]] - o;
                    V q = V.Cross(ray, f), s = from - o, r = V.Cross(s, e);
                    float det = V.Dot(e, q);
                    if (MathF.Abs(det) < 1e-12f) continue;
                    float x = V.Dot(s, q) / det, y = V.Dot(ray, r) / det, along = V.Dot(f, r) / det;
                    if (x < 0 || y < 0 || x + y > 1 || along is < 0 or > 1 || (1 - along) * ray.Length() < .001f) continue;
                    found++;
                    break;
                }
            }
        return found;
    }

    [Theory]
    [InlineData("vesper")]
    [InlineData("test-lyre")] // Drawn along by the shins, so its points have the fewest joints to spare.
    [InlineData("test-moth")]
    public void JointsOnlyTakeOverWhatFollowedTheHips(string name)
    {
        var rig = CharacterBuilder.BuildByName(name);
        var scene = new Scene { Model = "Empty", Recipe = name };
        scene.Values["r/hips/x"] = 25; scene.Values["r/hips/y"] = 70; scene.Values["t/hips/y"] = -.2f;
        scene.Values["r/leftUpperLeg/x"] = -80; scene.Values["r/rightLowerLeg/x"] = 60;
        rig.Update(scene);
        int hips = rig.Base.FindIndex(b => b.Name == "hips");
        foreach (var part in rig.Parts.Where(p => p.Name.StartsWith("outfit_skirt")))
        {
            var posed = part.World.ToArray();
            Assert.Contains(part.Bones, b => SkirtRing.Owns(rig.Base[b].Name));
            for (int k = 0; k < part.Bones.Length; k++)
                if (SkirtRing.Owns(rig.Base[part.Bones[k]].Name)) part.Bones[k] = (ushort)hips;
            rig.Update(scene);
            Assert.InRange(posed.Zip(part.World, V.Distance).Max(), 0, 2e-6f);
        }
        Assert.Equal(24, rig.Base.Count(b => SkirtRing.Owns(b.Name)));
        Assert.DoesNotContain(rig.Springs, c => c.Bones.Any(SkirtRing.Owns));
    }

    [Fact]
    public void CharactersWithoutASkirtGetNoJointsAndAPlainRefusal()
    {
        var editor = Fight("nyx");
        Assert.DoesNotContain(editor.Rig.Base, b => SkirtRing.Owns(b.Name));
        string before = editor.Scene.Pack();
        var error = Assert.Throws<InvalidOperationException>(() => editor.Run("physics skirt"));
        Assert.Contains("no skirt", error.Message);
        Assert.Equal(before, editor.Scene.Pack());
        editor.Run("physics bake");
    }

    [Theory]
    [InlineData("vesper")]
    [InlineData("test-lyre")]
    public void ASpinningKickSwingsTheSkirtAndLeavesTheLegsInsideIt(string name)
    {
        var editor = Fight(name);
        int Count()
        {
            int sum = 0;
            for (int frame = 28; frame <= 50; frame++) { editor.Scene.Seek(frame); editor.Rig.Update(editor.Scene); sum += Poking(editor.Rig); }
            return sum;
        }
        int before = Count();
        Assert.True(before > 100, $"The bare clip should show the fault, but only {before} points poke out.");
        editor.Run("physics skirt");
        Assert.InRange(Count(), 0, before / 20);
    }

    [Fact]
    public void OtherTracksUndoAndASecondRunAreUntouched()
    {
        var editor = Fight("vesper");
        editor.Scene.Seek(41);
        editor.Scene.Eases = new() { [30] = Easing.Smooth, [60] = Easing.Hold };
        string original = editor.Scene.Pack();
        editor.Run("physics skirt");
        string once = editor.Scene.Pack();
        Assert.Equal(41, editor.Scene.Playhead);
        var before = Scene.Read(original);
        for (int frame = 0; frame <= before.End; frame++)
        {
            before.Seek(frame); editor.Scene.Seek(frame);
            foreach (var (track, value) in before.Values) Assert.Equal(value, editor.Scene.Values[track]);
            Assert.All(editor.Scene.Values.Keys.Except(before.Values.Keys), track => Assert.True(Skirt(track)));
            Assert.All(editor.Scene.Values.Values, value => Assert.True(float.IsFinite(value)));
        }
        editor.Scene.Seek(41);
        editor.Run("physics skirt");
        Assert.Equal(once, editor.Scene.Pack());
        editor.Run("undo 2");
        Assert.Equal(original, editor.Scene.Pack());

        editor.Run("physics skirt");
        editor.Run("physics clear");
        Assert.DoesNotContain(editor.Scene.Keys.Values.SelectMany(k => k.Keys).Concat(editor.Scene.Values.Keys), Skirt);
        Assert.Null(editor.Scene.PhysicsOwned);
    }

    [Theory]
    [InlineData("vesper")]
    [InlineData("test-lyre")]
    public void StillCharactersKeepTheDesignedShapeAndQuickTurnsSettleBackToIt(string name)
    {
        var editor = new Session();
        editor.Run("recipe " + name);
        var scene = editor.Scene;
        var tracks = SkirtTracks(editor.Rig);
        scene.End = 84;
        scene.Key(0); scene.Key(84);
        SkirtMotion.Bake(scene, editor.Rig);
        Assert.InRange(scene.Keys.Values.Max(k => tracks.Max(t => MathF.Abs(k[t]))), 0, .01f);

        SkirtMotion.Clear(scene, editor.Rig);
        scene.Keys.Clear();
        foreach (var (frame, yaw) in new[] { (0, 0), (6, 60), (12, 0), (84, 0) })
        {
            scene.Values["r/hips/y"] = yaw;
            scene.Key(frame);
        }
        SkirtMotion.Bake(scene, editor.Rig);
        float Turned(int frame) => tracks.Max(t => MathF.Abs(scene.Keys[frame][t]));
        Assert.True(Turned(8) > 5, $"Only {Turned(8)} degrees in the turn");
        Assert.InRange(Turned(60), 0, 1);
        Assert.InRange(Turned(84), 0, .2f);
    }

    [Theory]
    [InlineData("vesper")]
    [InlineData("test-lyre")]
    public void ASpinOpensTheHem(string name)
    {
        var editor = new Session();
        editor.Run("recipe " + name);
        var scene = editor.Scene;
        scene.End = 60;
        scene.Key(0);
        scene.Values["r/hips/y"] = 360;
        scene.Key(12); scene.Key(60);
        SkirtMotion.Bake(scene, editor.Rig);
        float Hem(int frame)
        {
            scene.Seek(frame); editor.Rig.Update(scene);
            var skirt = editor.Rig.Parts.Single(p => p.Name == "outfit_skirt");
            V waist = editor.Rig.World["hips"].Translation;
            return skirt.World.TakeLast(skirt.World.Length / 11).Average(p => new Vector2(p.X - waist.X, p.Z - waist.Z).Length());
        }
        Assert.True(Hem(10) > Hem(0) + .03f, $"Hem {Hem(10)} in the spin, {Hem(0)} standing");
        Assert.InRange(Hem(60), Hem(0) - .001f, Hem(0) + .001f);
    }

    [Fact]
    public void AShortSkirtIsNotBlownUpToTheWaistByAQuickCrouch()
    {
        var recipe = CharacterRecipe.Load(CharacterRecipe.FindPath("vesper", null));
        recipe.Outfit!.Bottom!.Length = .17f;
        var rig = CharacterBuilder.Build(recipe);
        var scene = new Scene { Model = "Empty", Recipe = "vesper", End = 30 };
        scene.Key(0);
        scene.Values["t/hips/y"] = -.4f;
        scene.Key(5); scene.Key(30);
        SkirtMotion.Bake(scene, rig);
        var skirt = rig.Parts.Single(p => p.Name == "outfit_skirt");
        int hem = skirt.Vertices.Length / 11 * 10;
        float Lift(int frame)
        {
            scene.Seek(frame); rig.Update(scene);
            float down = scene.Get("t/hips/y");
            return Enumerable.Range(hem, skirt.Vertices.Length - hem).Average(i => skirt.World[i].Y - down - skirt.Vertices[i].Y);
        }
        Assert.InRange(Enumerable.Range(0, 31).Max(Lift), .01f, .045f);
        Assert.InRange(Lift(30), -.003f, .003f);
    }

    [Fact]
    public void OlderProjectsOpenAndExportsCarryTheJoints()
    {
        // A project saved before the skirt had joints says nothing about them; its character is built again.
        var editor = Fight("vesper");
        string folder = Directory.CreateTempSubdirectory("arig-skirt-").FullName;
        try
        {
            Assert.DoesNotContain("skirt_", editor.Scene.Pack());
            editor.Folder = folder;
            editor.Run("save old.arig");
            var opened = new Session { Folder = folder };
            opened.Run("open old.arig");
            opened.Run("physics skirt");
            foreach (var profile in new[] { ExportProfiles.Neutral, ExportProfiles.Find("unreal") })
            {
                byte[] glb = Export.Glb(opened.Scene, opened.Rig, profile);
                var root = JsonNode.Parse(glb.AsSpan(20, BitConverter.ToInt32(glb, 12)))!;
                var names = root["nodes"]!.AsArray().Select(n => n!["name"]?.ToString()).ToArray();
                Assert.All(opened.Rig.Base.Select(b => b.Name).Where(SkirtRing.Owns), name => Assert.Single(names, name));
                int turned = Array.IndexOf(names, "skirt_09_0");
                Assert.Contains(root["animations"]![0]!["channels"]!.AsArray(), c => c!["target"]!["node"]?.GetValue<int>() == turned);
            }
            opened.Run("export moved.glb");
            var again = new Session { Folder = folder };
            again.Run("recipe vesper");
            again.Run("motion import moved.glb as Back");
            Assert.DoesNotContain(again.Scene.Keys.Values.SelectMany(k => k.Keys), Skirt);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void LoopsCloseWithoutAJump()
    {
        var editor = new Session();
        editor.Run("recipe vesper");
        var scene = editor.Scene;
        scene.End = 24;
        foreach (int frame in new[] { 0, 6, 12, 18, 24 })
        {
            scene.Values["r/hips/y"] = 35 * MathF.Sin(frame / 24f * MathF.Tau);
            scene.Values["t/hips/x"] = .1f * MathF.Cos(frame / 24f * MathF.Tau);
            scene.Key(frame);
        }
        foreach (string track in new[] { "r/hips/y", "t/hips/x" }) scene.Keys[24][track] = scene.Keys[0][track];
        SkirtMotion.Bake(scene, editor.Rig);
        var tracks = SkirtTracks(editor.Rig);
        Assert.All(tracks, t => Assert.Equal(scene.Keys[0][t], scene.Keys[24][t]));
        Assert.True(tracks.Max(t => MathF.Abs(scene.Keys[0][t])) > 1); // It is still swinging at the seam.
        float Step(int a, int b) => tracks.Max(t => MathF.Abs(scene.Keys[a][t] - scene.Keys[b][t]));
        Assert.InRange(Step(0, 1), 0, 1.5f * Enumerable.Range(1, 23).Max(f => Step(f, f + 1)));
    }

    [Fact]
    public void HandPosedPartsKeepTheirPose()
    {
        var editor = Fight("vesper");
        editor.Run("frame 20");
        editor.Run("turn skirt_03_0 0 0 25");
        string[] mine = ["r/skirt_03_0/x", "r/skirt_03_0/y", "r/skirt_03_0/z", "r/skirt_03_1/z"];
        var before = Scene.Read(editor.Scene.Pack());
        editor.Run("physics skirt");
        for (int frame = 0; frame <= before.End; frame++)
        {
            before.Seek(frame); editor.Scene.Seek(frame);
            Assert.All(mine, t => Assert.Equal(before.Get(t), editor.Scene.Get(t)));
        }
        Assert.DoesNotContain("skirt_03_0", editor.Scene.PhysicsOwned!);
        Assert.Contains("skirt_04_0", editor.Scene.PhysicsOwned!);
        Assert.Contains(editor.Scene.Keys.Values, k => MathF.Abs(k["r/skirt_04_0/z"]) > 3);

        foreach (string joint in editor.Rig.Base.Select(b => b.Name).Where(SkirtRing.Owns).ToArray()) editor.Run($"turn {joint} 5 0 0");
        string posed = editor.Scene.Pack();
        Assert.Throws<InvalidOperationException>(() => editor.Run("physics skirt"));
        Assert.Equal(posed, editor.Scene.Pack());
    }

    [Fact]
    public void BakeCoversTheSkirtAndEmptyClipsAreRefused()
    {
        var editor = new Session();
        editor.Run("recipe vesper");
        string empty = editor.Scene.Pack();
        Assert.Throws<InvalidOperationException>(() => editor.Run("physics skirt"));
        Assert.Throws<InvalidOperationException>(() => editor.Run("physics skirt soft"));
        Assert.Equal(empty, editor.Scene.Pack());

        editor = Fight("vesper");
        string original = editor.Scene.Pack();
        editor.Run("physics bake");
        Assert.Contains(editor.Scene.Keys.Values, k => MathF.Abs(k["r/skirt_09_0/z"]) > 5);
        editor.Run("undo");
        Assert.Equal(original, editor.Scene.Pack());
    }

    [Fact]
    public void ReshapedHipsStillWidenTheWholeSkirt()
    {
        var rig = CharacterBuilder.BuildByName("vesper");
        var skirt = rig.Parts.Single(p => p.Name == "outfit_skirt");
        Assert.All(Enumerable.Range(0, skirt.Vertices.Length), i => Assert.InRange(skirt.Seat[i], .999f, 1.001f));
    }

    [Theory]
    [InlineData("nova")] // Very short.
    [InlineData("test-moth")]
    public void ACrouchDoesNotTurnTheSkirtInsideOut(string name)
    {
        var editor = Fight(name);
        var outer = editor.Rig.Parts.Single(p => p.Name == "outfit_skirt");
        var lining = editor.Rig.Parts.Single(p => p.Name == "outfit_skirt_lining");
        int segs = outer.Vertices.Length / 11 - 1, hips = editor.Rig.Base.FindIndex(b => b.Name == "hips");
        // Points whose lining lies on the outside, and the furthest the back of the hem comes above the waistband.
        (int Out, float Above) Look(V[] cloth, V[] under, V[] rest, V[] restUnder, M space)
        {
            M.Invert(space, out var back);
            int found = 0;
            float above = 0;
            for (int r = 2; r < 10; r++)
                for (int c = 0; c < segs; c++)
                {
                    int i = r * (segs + 1) + c, left = r * (segs + 1) + (c + segs - 1) % segs;
                    V Normal(V[] p) => V.Cross(p[i + 1] - p[left], p[i + segs + 1] - p[i - segs - 1]);
                    float side = MathF.Sign(V.Dot(Normal(rest), rest[i] - restUnder[i]));
                    if (V.Dot(Normal(cloth), cloth[i] - under[i]) * side < 0) found++;
                    if (rest[i].Z < -.05f) above = MathF.Max(above, V.Transform(cloth[i], back).Y - rest[c].Y);
                }
            return (found, above);
        }
        (int Out, float Above) Clip()
        {
            var worst = (Out: 0, Above: 0f);
            for (int frame = 26; frame <= 60; frame += 2)
            {
                editor.Scene.Seek(frame); editor.Rig.Update(editor.Scene);
                var now = Look(outer.World, lining.World, outer.Vertices, lining.Vertices, editor.Rig.Inverse[hips] * editor.Rig.World["hips"]);
                worst = (worst.Out + now.Out, MathF.Max(worst.Above, now.Above));
            }
            return worst;
        }
        var bare = Clip();
        editor.Run("physics skirt");
        var moved = Clip();
        Assert.InRange(moved.Above, 0, MathF.Max(bare.Above, 0) + .012f);
        Assert.InRange(moved.Out, 0, bare.Out * 1.7f);
    }
}
