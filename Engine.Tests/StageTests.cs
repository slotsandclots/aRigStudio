namespace Studio.Tests;

// Two characters in one picture, and films (Stage.cs and BatchStage.cs).
public class StageTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "arig-" + Guid.NewGuid().ToString("N"));
    public StageTests() => Directory.CreateDirectory(folder);
    public void Dispose() => Directory.Delete(folder, true);
    Session Start(params string[] lines)
    {
        var session = new Session { Folder = folder };
        foreach (string line in lines) session.Run(line);
        return session;
    }
    string In(string name) => Path.Combine(folder, name);
    static bool Red(int c) => (c >> 16 & 255) > 100 && (c & 255) < 60;
    static bool Blue(int c) => (c & 255) > 100 && (c >> 16 & 255) < 60;
    static bool Green(int c) => (c >> 8 & 255) > 100 && (c & 255) < 60 && (c >> 16 & 255) < 60;
    static (int[] Rgb, int W, int H) Open(string file) { var p = Png.Read(File.ReadAllBytes(file)); return (p.pixels, p.w, p.h); }
    // Left, top, right and bottom of the pixels that pass, or null when there are none.
    static (int L, int T, int R, int B)? Box((int[] Rgb, int W, int H) p, Func<int, bool> is_)
    {
        var at = Enumerable.Range(0, p.Rgb.Length).Where(i => is_(p.Rgb[i])).ToArray();
        return at.Length == 0 ? null : (at.Min(i => i % p.W), at.Min(i => i / p.W), at.Max(i => i % p.W), at.Max(i => i / p.W));
    }
    // A red cube here and a blue copy of it, from the same project, over there.
    Session Cubes(string mine, string theirs, params string[] more) => Start(["new Empty", "object add cube as Crate at " + theirs, "color Crate #2020FF", .. more, "save my rival.arig",
        "object move Crate " + mine, "color Crate #FF2020"]);

    [Fact]
    public void CopiesOfOneProjectShareIdsAndBothShow()
    {
        var s = Cubes("-1 0 0", "1 0 0");
        s.Run("partner \"my rival.arig\""); Assert.Equal("my rival.arig", s.Partner!.File);
        s.Run("partner \"my rival.arig\" clip \"" + s.Partner.Clip + "\""); Assert.Equal("my rival.arig", s.Partner!.File);
        s.Run("partner my rival.arig");
        Assert.Equal(s.Scene.Props[0].Id, s.Partner!.Scene.Props[0].Id);
        s.Run("render front both.png 200 100");
        var p = Open(In("both.png"));
        var red = Box(p, Red)!.Value; var blue = Box(p, Blue)!.Value;
        Assert.True(red.R < 100 && blue.L > 100);
        Assert.InRange(blue.R - blue.L, red.R - red.L - 1, red.R - red.L + 1);
        s.Run("partner off"); s.Run("render front one.png 200 100");
        Assert.Null(Box(Open(In("one.png")), Blue));
        Assert.Null(s.Partner);
    }

    [Theory]
    [InlineData("0 0 1", "0 0 -1", true), InlineData("0 0 -1", "0 0 1", false)]
    public void TheNearerOneHidesTheFartherOne(string mine, string theirs, bool mineShows)
    {
        var s = Cubes(mine, theirs);
        s.Run("partner my rival.arig");
        foreach (string look in new[] { "classic", "anime" })
        {
            s.Run("look " + look); s.Run("render front a.png 100 100");
            var p = Open(In("a.png"));
            Assert.Equal(mineShows, Box(p, Red) != null);
            Assert.Equal(!mineShows, Box(p, Blue) != null);
        }
    }

    [Fact]
    public void NeitherCharacterIsChangedByBeingDrawnTogether()
    {
        var s = Start("new Mira", "color hair #3366FF", "prop cube", "object attach Cube to leftHand", "save rival.arig", "turn root 0 90 0", "partner rival.arig");
        string mine = s.Scene.Pack(), theirs = s.Partner!.Scene.Pack();
        static object[] State(Rig r) => [r.World.ToArray(), r.Posed.SelectMany(p => p.Value).ToArray(), r.Parts.SelectMany(p => p.World).ToArray(), r.Parts.SelectMany(p => p.Directions).ToArray(), r.Parts.Select(p => (p.Name, p.Tint)).ToArray()];
        var before = State(s.Rig).Concat(State(s.Partner.Rig)).ToArray();
        var (both, rig) = Stage.Together(s.Scene, s.Rig, s.Partner);
        Sheet.Picture(both, rig, "front", 90, 120);
        s.Run("render bust b.png 90 120"); s.Run("render silhouette s.png 90 120");
        Assert.Equal(before, State(s.Rig).Concat(State(s.Partner.Rig)).ToArray());
        Assert.Equal(mine, s.Scene.Pack()); Assert.Equal(theirs, s.Partner.Scene.Pack());
        Assert.Equal(s.Rig.Parts.Count * 2, rig.Parts.Count);
        Assert.Equal(2, both.Props.Select(p => p.Id).Distinct().Count());
        Assert.Same(s.Scene, Stage.Together(s.Scene, s.Rig, null).Item1);
        Assert.Same(s.Rig, Stage.Together(s.Scene, s.Rig, null).Item2);
    }

    [Fact]
    public void ExportsHoldOnlyTheCurrentCharacter()
    {
        var s = Start("new Mira", "save rival.arig", "export alone.glb", "partner rival.arig", "export with.glb");
        Assert.Equal(File.ReadAllBytes(In("alone.glb")), File.ReadAllBytes(In("with.glb")));
    }

    [Fact]
    public void HiddenObjectsAndGroupsOfThePartnerStayHidden()
    {
        var s = Start("new Empty", "object add cube as Seen at 1 0 0", "object add cube as Gone at 2 0 0", "object add cube as Also at 3 0 0", "object add cube as Rider at 4 0 0",
            "object attach Rider to Gone", "object group Also into Set", "object hide Gone", "object hide group Set", "save rival.arig", "new Empty", "prop cube", "partner rival.arig");
        var (both, rig) = Stage.Together(s.Scene, s.Rig, s.Partner);
        Assert.Equal(["Cube", "Seen"], both.Shown().Select(p => p.Name));
        Assert.All(both.Shown(), p => Assert.True(rig.Posed.ContainsKey(p.Id)));
    }

    [Fact]
    public void PortraitHairFollowsItsOwnFigure()
    {
        var s = Start("figure", "fit", "hair color #FF2020 tips #FF2020", "save rival.arig");
        string root = s.Rig.Bones.First(b => b.Parent == "").Name;
        s.Run($"reach {root} by 1 0 0"); s.Run("hair color #2020FF tips #2020FF"); s.Run("partner rival.arig");
        var (both, rig) = Stage.Together(s.Scene, s.Rig, s.Partner);
        Assert.Equal(s.Scene.Props[0].HairTransform(s.Rig), both.Props[0].HairTransform(rig));
        Assert.Equal(s.Partner!.Scene.Props[0].HairTransform(s.Partner.Rig), both.Props[1].HairTransform(rig));
        Assert.Equal(1, both.Props[0].HairTransform(rig).M41 - both.Props[1].HairTransform(rig).M41, 3);
        Assert.Equal(0xFF2020, both.Props[1].Hair!.Color);
        // Drawing again uses the hair already made.
        Assert.Same(both.Props[1].BuildHair()!.Value.Mesh, Stage.Together(s.Scene, s.Rig, s.Partner).Item1.Props[1].BuildHair()!.Value.Mesh);
        var p = Sheet.Picture(both, rig, "back", 160, 120);
        Assert.Contains(p, Red); Assert.Contains(p, Blue);
    }

    [Fact]
    public void DrawnHairOfBothRecipeCharactersShows()
    {
        File.WriteAllText(In("somebody.json"), System.Text.Json.JsonSerializer.Serialize(new CharacterRecipe()));
        var s = Start("recipe somebody", "draw-hair start bob", "color hair #2020FF", "reach root 1 0 0", "save rival.arig", "reach root -1 0 0", "color hair #FF2020", "partner rival.arig");
        var (both, rig) = Stage.Together(s.Scene, s.Rig, s.Partner);
        Assert.Equal(2, rig.Parts.Count(p => p.Name.StartsWith("hair_drawn")));
        var p = (Sheet.Picture(both, rig, "back", 200, 150), 200, 150);
        // Seen from behind, the current character is on the right.
        Assert.True(Box(p, Red)!.Value.L > 100 && Box(p, Blue)!.Value.R < 100);
    }

    [Theory]
    [InlineData("new Mira", "new Nova"), InlineData("new Mira", "figure"), InlineData("figure", "new Mira")]
    public void TheFaceCloseUpStaysOnTheCurrentCharacter(string mine, string theirs)
    {
        // Far off to the side, the partner cannot be in the close-up, so it must look the same as alone.
        var s = Start(theirs);
        s.Run(theirs == "figure" ? "object move number 1 9 0 0" : "reach root 9 0 0");
        s.Run("save rival.arig"); s.Run(mine);
        var alone = Sheet.Picture(s.Scene, s.Rig, "face", 90, 90);
        s.Run("render bust a.png 90 90"); s.Run("partner rival.arig");
        var (both, rig) = Stage.Together(s.Scene, s.Rig, s.Partner);
        Assert.Equal(alone, Sheet.Picture(both, rig, "face", 90, 90));
        s.Run("render bust b.png 90 90");
        Assert.Equal(File.ReadAllBytes(In("a.png")), File.ReadAllBytes(In("b.png")));
    }

    [Fact]
    public void ThePartnerUsesTheRightClip()
    {
        var s = Start("new Mira", "clip rename Idle", "clip new Fight", "clip length 40", "clip new Fall", "save rival.arig", "new Mira");
        s.Run("partner rival.arig"); Assert.Equal("Fall", s.Partner!.Clip);
        s.Run("clip rename fight"); s.Run("partner rival.arig"); Assert.Equal("Fight", s.Partner!.Clip);
        s.Run("partner rival.arig clip idle"); Assert.Equal("Idle", s.Partner!.Clip);
        s.Run("partner"); Assert.Contains("rival.arig", s.Log[^1]); Assert.Contains("\"Idle\"", s.Log[^1]);
        // Starting or opening another character keeps the one loaded.
        var kept = s.Partner;
        File.WriteAllText(In("somebody.json"), System.Text.Json.JsonSerializer.Serialize(new CharacterRecipe()));
        s.Run("new Nova"); s.Run("open rival.arig"); s.Run("recipe somebody");
        Assert.Same(kept, s.Partner);
    }

    [Fact]
    public void ThePartnerIsMovedOnlyWhenItHasTo()
    {
        var s = Start("new Mira", "key 0", "frame 10", "reach root 1 0 0", "clip length 20", "save rival.arig");
        var p = Studio.Partner.Open(In("rival.arig"));
        p.At(5); Assert.Equal(.5f, p.Rig.World["root"].M41, 3);
        var skin = p.Rig.Parts[0].World[0];
        p.Rig.World["root"] = M.Identity;
        p.At(5); p.Stand(5); Assert.Equal(M.Identity, p.Rig.World["root"]);
        p.Stand(10); Assert.Equal(1, p.Rig.World["root"].M41, 3); Assert.Equal(skin, p.Rig.Parts[0].World[0]);
        p.At(10); Assert.Equal(.5f, p.Rig.Parts[0].World[0].X - skin.X, 3);
        p.Stand(99); Assert.Equal(20, p.Frame);
    }

    [Fact]
    public void AFilmIsNumberedWithOneFixedCamera()
    {
        // The red cube darts up between two keys that are close together; the blue one, the partner, slides.
        var s = Start("new Empty", "object add cube as Crate at 1 0 0", "color Crate #2020FF", "key 0", "frame 72", "object move Crate 2 0 0", "save my rival.arig",
            "new Empty", "object add cube as Post at 0 0 0", "color Post #20FF20", "object add cube as Crate at -1 0 0", "color Crate #FF2020", "key 0", "key 36", "key 38", "frame 37", "object move Crate -3 2 0", "frame 5");
        s.Run("partner my rival.arig");
        // A pose that has not been recorded has to survive too.
        s.Scene.Values["t/" + s.Scene.Props[0].Id + "/z"] = .25f;
        string before = s.Scene.Pack();
        s.Run("film frames/the fight from 1 to 72 size 160 90 every 4");
        Assert.Equal(before, s.Scene.Pack()); Assert.Equal(5, s.Scene.Playhead);
        Assert.Contains("18 frames", s.Log[^1]); Assert.Contains("6 frames a second", s.Log[^1]);
        string to = In("frames/the fight");
        Assert.Equal(Enumerable.Range(0, 18).Select(i => i.ToString("0000") + ".png").Append("film.txt"), Directory.GetFiles(to).Select(f => Path.GetFileName(f)!).Order());
        var film = Directory.GetFiles(to, "*.png").Order().Select(Open).ToArray();
        Assert.All(film, f => Assert.Equal((160, 90), (f.W, f.H)));
        Assert.Single(film.Select(f => Box(f, Green)).Distinct());
        Assert.All(film, f => { foreach (var is_ in new Func<int, bool>[] { Red, Blue, Green }) { var b = Box(f, is_)!.Value; Assert.True(b.L > 0 && b.T > 0 && b.R < 159 && b.B < 89); } });
        // Frame 37 is the tenth picture, and the only one where the red cube is up.
        Assert.Equal(9, Array.IndexOf(film, film.MinBy(f => Box(f, Red)!.Value.T)));
        Assert.True(Box(film[17], Blue)!.Value.L > Box(film[0], Blue)!.Value.L + 10);

        // A shorter film takes the longer one's place, and leaves none of its frames behind.
        File.WriteAllText(Path.Combine(to, ".DS_Store"), "x");
        s.Run("film frames/the fight from 0 to 1 size 64 64 view above");
        Assert.Contains("replaced the 18 frames", s.Log[^1]);
        Assert.Equal([".DS_Store", "0000.png", "0001.png", "film.txt"], Directory.GetFiles(to).Select(f => Path.GetFileName(f)!).Order());
    }

    [Fact]
    public void OnlyAFilmOfOursIsEverReplaced()
    {
        var s = Start("new Empty", "object add cube as Crate at 0 0 0");
        string to = In("shots");
        Directory.CreateDirectory(to); File.WriteAllText(Path.Combine(to, "Thumbs.db"), "x");
        string film = "film shots from 0 to 2 size 64 64";
        s.Run(film); Assert.DoesNotContain("replaced", s.Log[^1]);
        void Refused(string says)
        {
            var before = Directory.GetFiles(to).Order().Select(f => (f, Convert.ToHexString(File.ReadAllBytes(f)))).ToArray();
            Assert.Contains(says, Assert.Throws<InvalidOperationException>(() => s.Run(film)).Message);
            Assert.Equal(before, Directory.GetFiles(to).Order().Select(f => (f, Convert.ToHexString(File.ReadAllBytes(f)))));
        }
        // A picture past the end of the film came from somewhere else.
        File.WriteAllText(Path.Combine(to, "0003.png"), "x"); Refused("0003.png");
        File.Delete(Path.Combine(to, "0003.png"));
        s.Run(film); Assert.Contains("replaced the 3 frames", s.Log[^1]);
        // Blender names its pictures the same way, but without our note.
        string note = File.ReadAllText(Path.Combine(to, "film.txt"));
        File.Delete(Path.Combine(to, "film.txt")); Refused("already holds numbered pictures");
        File.WriteAllText(Path.Combine(to, "film.txt"), "Films to watch"); Refused("film.txt");
        File.WriteAllText(Path.Combine(to, "film.txt"), note); s.Run(film);
        Assert.Equal([to], Directory.GetDirectories(folder));
    }

    [Fact]
    public void AFilmThatFailsLeavesTheOldOne()
    {
        var s = Start("new Empty", "object add cube as Crate at 0 0 0", "film shots from 0 to 2 size 64 64");
        string to = In("shots");
        var old = Directory.GetFiles(to).Order().ToDictionary(f => f, File.ReadAllBytes);
        // A folder where the note should go makes the very last step before the swap fail.
        // A thread of its own looks for the folder being made. A FileSystemWatcher hears of it through the
        // shared pool of threads, which is too late when many tests are running: the film was done first.
        bool done = false, blocked = false;
        var block = new Thread(() =>
        {
            while (!Volatile.Read(ref done) && !blocked)
                foreach (string making in Directory.GetDirectories(folder, "*.making-*"))
                    try { Directory.CreateDirectory(Path.Combine(making, "film.txt")); blocked = true; } catch (IOException) { }
        }) { IsBackground = true };
        block.Start();
        try { Assert.ThrowsAny<Exception>(() => s.Run("film shots from 0 to 72 size 640 360")); }
        finally { Volatile.Write(ref done, true); block.Join(); }
        Assert.True(blocked);
        Assert.Equal(old.Keys, Directory.GetFiles(to).Order());
        Assert.All(old, f => Assert.Equal(f.Value, File.ReadAllBytes(f.Key)));
        Assert.Equal([to], Directory.GetDirectories(folder));
        Assert.Equal(0, s.Scene.Playhead);

        // A picture that cannot be moved into place, after others already were: all of them go back.
        Directory.CreateDirectory(In("next"));
        foreach (string name in new[] { "0000.png", "0001.png", "film.txt" }) File.WriteAllText(In("next/" + name), "new");
        bool keep = false;
        Assert.Throws<IOException>(() => Session.SwapFilm(In("next"), to, [.. old.Keys.Where(f => !f.EndsWith("0001.png"))], ref keep));
        Assert.False(keep);
        Assert.Equal(old.Keys, Directory.GetFiles(to).Order());
        Assert.All(old, f => Assert.Equal(f.Value, File.ReadAllBytes(f.Key)));
        Assert.Equal(3, Directory.GetFiles(In("next")).Length);
    }

    [Fact]
    public void AMoveBetweenTheMeasuredFramesStaysInThePicture()
    {
        var s = Start("new Empty", "object add cube as Post at 0 0 0", "object add cube as Crate at 0 0 0", "color Crate #FF2020", "clip length 400", "key 0", "key 200", "key 202", "frame 201", "object move Crate 3 0 0", "camera perspective 60");
        s.Run("film f from 201 to 201 size 64 64"); // Fitted to that one frame alone.
        s.Run("frame 0");
        var frames = Enumerable.Range(0, 401).ToArray();
        var canvas = Stage.Camera(s.Scene, s.Rig, null, frames, 0, 0, 160, 90);
        s.Scene.Seek(201); s.Rig.Update(s.Scene); canvas.Draw(s.Scene, s.Rig, 160, 90);
        var b = Box((canvas.Rgb, 160, 90), Red)!.Value;
        Assert.True(b.L > 80 && b.R < 159);
    }

    [Fact]
    public void WrongUseIsRefusedAndChangesNothing()
    {
        var s = Start("new Mira", "save rival.arig", "partner rival.arig");
        Directory.CreateDirectory(In("mine")); File.WriteAllText(In("mine/0000.png"), "x"); File.WriteAllText(In("mine/notes.txt"), "x");
        File.WriteAllText(In("bad.arig"), "not a project");
        var partner = s.Partner; string before = s.Scene.Pack(); int log = s.Log.Count;
        void No(string line, string says)
        {
            Assert.Contains(says, Assert.Throws<InvalidOperationException>(() => s.Run(line)).Message);
            Assert.Same(partner, s.Partner); Assert.Equal(before, s.Scene.Pack()); Assert.Equal(log, s.Log.Count);
        }
        No("partner nobody.arig", "no project called \"nobody.arig\"");
        No("partner bad.arig", "could not be opened");
        No("partner rival.arig clip Fight", "no clip called \"Fight\"");
        No("partner rival.arig clip", "Say which clip");
        No("film", "which folder"); No("film from 0 to 3", "which folder");
        No("film f from 5 to 2", "earlier frame first"); No("film f to 73", "goes from 0 to 72"); No("film f from x", "not a whole number");
        No("film f every 0", "goes from 1"); No("film f size 10 10", "goes from 64 to 4096"); No("film f size 100", "missing its value");
        No("film f view face", "cannot use the view"); No("film f view sideways", "cannot use the view");
        No("film f every 2 every 3", "twice"); No("film f every 2 quickly", "Unknown film setting");
        No("film mine", "notes.txt"); No("film rival.arig", "is a file");
        Assert.Equal(["0000.png", "notes.txt"], Directory.GetFiles(In("mine")).Select(f => Path.GetFileName(f)!).Order());
        Assert.False(Directory.Exists(In("f")));
        s.Run("clip length 2400"); before = s.Scene.Pack(); log = s.Log.Count;
        No("film f", "2401 frames");
        s.Run("partner off");
        s.Run("new Empty"); before = s.Scene.Pack(); log = s.Log.Count; partner = null;
        No("film f to 2", "nothing to film"); Assert.False(Directory.Exists(In("f")));
    }
}
