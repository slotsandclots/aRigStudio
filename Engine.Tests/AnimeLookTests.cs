using System.Text.Json.Nodes;

namespace Studio.Tests;

// The anime shading that Unreal and Unity exports carry (Studio/Engine/AnimeLook.cs, GameKits/).
public class AnimeLookTests
{
    static (Scene Scene, Rig Rig) Character(string name)
    {
        if (char.IsUpper(name[0])) return (new Scene { Model = name }, new Rig(name));
        var rig = CharacterBuilder.BuildByName(name);
        return (new Scene { Model = "Empty", Recipe = name, Springs = rig.Springs, Colliders = rig.Colliders }, rig);
    }

    static byte[] Export(Scene scene, Rig rig, ExportProfile profile) => Studio.Export.Glb(scene, rig, profile, rig.Procedural && profile.MergeMaterials);

    static Vector2[] Pairs(byte[] glb, JsonNode g, JsonNode accessor)
    {
        var a = g["accessors"]![(int)accessor]!;
        var view = g["bufferViews"]![(int)a["bufferView"]!]!;
        int start = 28 + BitConverter.ToInt32(glb, 12) + ((int?)view["byteOffset"] ?? 0) + ((int?)a["byteOffset"] ?? 0);
        return System.Runtime.InteropServices.MemoryMarshal.Cast<byte, Vector2>(glb.AsSpan(start, (int)a["count"]! * 8)).ToArray();
    }

    [Theory]
    [InlineData("Mira", "unreal")]
    [InlineData("Mira", "unity")]
    [InlineData("celeste", "unreal")]
    [InlineData("celeste", "unity")]
    [InlineData("vesper", "unity")]
    public void EveryPointKnowsItsPartsLook(string name, string engine)
    {
        var (scene, rig) = Character(name);
        byte[] glb = Export(scene, rig, ExportProfiles.Find(engine));
        var g = Mesh.GltfJson(glb);
        var look = g["asset"]!["extras"]!["animeLook"]!;
        var rows = look["rows"]!.AsArray().Select(r => r!.ToString()).ToArray();
        Assert.All(rows, r => Assert.Equal(AnimeLook.Columns * 8, r.Length));
        Assert.Equal(rows.Length, rows.Distinct().Count());

        var used = new HashSet<string>();
        foreach (var part in g["meshes"]!.AsArray().SelectMany(m => m!["primitives"]!.AsArray()))
        {
            var where = Pairs(glb, g, part!["attributes"]!["TEXCOORD_1"]!);
            Assert.Equal((int)g["accessors"]![(int)part["attributes"]!["POSITION"]!]!["count"]!, where.Length);
            foreach (var row in where.Distinct())
            {
                Assert.Equal(MathF.Round(row.X), row.X);
                Assert.InRange((int)row.X, 0, rows.Length - 1);
                used.Add(rows[(int)row.X]);
            }
            Assert.InRange((int)g["materials"]![(int)part["material"]!]!["extras"]!["animeLook"]!["row"]!, 0, rows.Length - 1);
        }
        // Each part of the character is in there, whatever it was merged with.
        var wanted = rig.Parts.Where(p => p.Vertices.Length > 0 && p.Indices.Length >= 3).Select(p => Convert.ToHexString(AnimeLook.Encode(p))).ToHashSet();
        Assert.Equal(wanted.Order(), used.Order());
    }

    [Fact]
    public void OnlyGameCharactersCarryTheLook()
    {
        var (scene, rig) = Character("celeste");
        Assert.Null(Mesh.GltfJson(Export(scene, rig, ExportProfiles.Neutral))["asset"]!["extras"]?["animeLook"]);
        var crate = new Scene { Model = "Empty" };
        crate.Props.Add(Prop.Primitive("Cube"));
        var none = new Rig("Empty");
        var g = Mesh.GltfJson(Export(crate, none, ExportProfiles.Unreal));
        Assert.Null(g["asset"]!["extras"]?["animeLook"]);
        Assert.All(g["materials"]!.AsArray(), m => Assert.Null(m!["extras"]?["animeLook"]));
        Assert.Null(AnimeLook.WriteKit(Path.Combine(Path.GetTempPath(), "x.glb"), ExportProfiles.Unreal, none));
    }

    [Fact]
    public void TheScenesLookAndLightGoAlong()
    {
        var (scene, rig) = Character("nyx");
        scene.Render = new() { Look = RenderLook.Soft, Light = LightPreset.GoldenHour, Sss = .35f, OutlineWidth = 1.5f, OutlineColor = 0x336699 };
        var look = Mesh.GltfJson(Export(scene, rig, ExportProfiles.Unity))["asset"]!["extras"]!["animeLook"]!;
        Assert.Equal("soft", look["look"]!.ToString());
        Assert.Equal(.35f, (float)look["sss"]!);
        Assert.Equal(1.5f, (float)look["outline"]!["width"]!);
        Assert.Equal(AnimeShader.GetLight(LightPreset.GoldenHour).RimColor.X, (float)look["light"]!["rimColor"]![0]!);
        Assert.Equal(.4f, (float)look["outline"]!["color"]![1]!, 3);
    }

    [Theory]
    [InlineData("unreal")]
    [InlineData("unity")]
    public void TheKitLandsBesideTheFileAndKeepsYourChanges(string engine)
    {
        var (_, rig) = Character("Mira");
        string folder = Directory.CreateTempSubdirectory("arig-kit-").FullName;
        try
        {
            var profile = ExportProfiles.Find(engine);
            string kit = AnimeLook.WriteKit(Path.Combine(folder, "a.glb"), profile, rig)!;
            string shader = Path.Combine(kit, "aRigAnime.hlsl");
            Assert.True(File.Exists(shader));
            Assert.True(Directory.GetFiles(kit, "*", SearchOption.AllDirectories).Length > 2);
            File.WriteAllText(shader, "mine");
            AnimeLook.WriteKit(Path.Combine(folder, "a.glb"), profile, rig);
            Assert.Contains("ARigShade", File.ReadAllText(shader));
            Assert.Equal("mine", File.ReadAllText(shader + ".bak"));
            File.WriteAllText(shader, "mine again");
            AnimeLook.WriteKit(Path.Combine(folder, "a.glb"), profile, rig);
            Assert.Equal("mine", File.ReadAllText(shader + ".bak"));
            Assert.Equal("mine again", File.ReadAllText(shader + ".bak2"));
        }
        finally { Directory.Delete(folder, true); }
    }

    // White hiding in clear pixels came out as a pale fringe round lashes in game engines.
    [Fact]
    public void ClearPixelsTakeTheColourBesideThem()
    {
        int clear = 0xffffff, ink = unchecked((int)0xff201018);
        var picture = Enumerable.Repeat(clear, 40 * 40).ToArray();
        picture[20 * 40 + 20] = ink;
        var done = Png.Bleed(picture, 40, 40);
        Assert.Equal(ink, done[20 * 40 + 20]);
        Assert.All(done.Where((_, i) => i != 20 * 40 + 20), p => Assert.Equal(ink & 0xffffff, p));
        Assert.Equal(clear, picture[0]);
        int[] full = [ink, ink];
        Assert.Same(full, Png.Bleed(full, 2, 1));
    }

    // The shader in GameKits is a copy of AnimeShader.ShadePixel in another language, which this
    // machine may not be able to run. So its answers were checked once against the samples in
    // Fixtures/anime-look-samples.json (scripts/look-parity), and this test checks the editor
    // still gives those same answers. If it fails you changed the editor's shading: make the same
    // change in GameKits/Shared/aRigAnime.hlsl, then follow scripts/look-parity/README.md.
    [Fact]
    public void TheGameShaderStillMatchesTheEditor()
    {
        string file = Path.Combine(AppContext.BaseDirectory, "Fixtures", "anime-look-samples.json");
        if (Environment.GetEnvironmentVariable("ARIG_WRITE_LOOK_SAMPLES") is { Length: > 0 } to) { File.WriteAllText(to, Samples().ToJsonString()); return; }
        var kept = JsonNode.Parse(File.ReadAllText(file))!["samples"]!.AsArray();
        Assert.True(kept.Count >= 1000);
        int wrong = 0;
        foreach (var sample in kept)
        {
            int want = (int)sample!["rgb"]!, got = Shade(sample);
            for (int shift = 0; shift < 24; shift += 8) if (Math.Abs((want >> shift & 255) - (got >> shift & 255)) > 1) { wrong++; break; }
        }
        Assert.True(wrong == 0, wrong + " of " + kept.Count + " samples changed. See the note above this test.");
    }

    [Fact]
    public void TheGameShaderIsTheOneThatWasChecked()
    {
        string text = System.Text.Encoding.UTF8.GetString(AnimeLook.KitFiles(ExportProfiles.Unity).Single(f => f.Name == "aRigAnime.hlsl").Bytes).Replace("\r", "");
        string now = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));
        string kept = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "anime-look-checked.txt")).Trim();
        Assert.True(now.Equals(kept, StringComparison.OrdinalIgnoreCase), "aRigAnime.hlsl changed since it was last compared with the editor. Run scripts/look-parity/check.mjs.");
    }

    // Two copies of the kit's script in one Unity project stop the whole project from compiling.
    [Fact]
    public void AUnityProjectKeepsOneKit()
    {
        string project = Path.Combine(Path.GetTempPath(), "arig-" + Guid.NewGuid().ToString("N"));
        try
        {
            var rig = new Rig("Mira");
            string a = Path.Combine(project, "Assets", "A"), b = Path.Combine(project, "Assets", "B");
            foreach (string d in new[] { a, b, Path.Combine(project, "ProjectSettings") }) Directory.CreateDirectory(d);
            string first = AnimeLook.WriteKit(Path.Combine(a, "a.glb"), ExportProfiles.Unity, rig)!;
            Assert.Equal(first, AnimeLook.WriteKit(Path.Combine(b, "b.glb"), ExportProfiles.Unity, rig));
            Assert.Single(Directory.GetFiles(project, "aRigAnimeSetup.cs", SearchOption.AllDirectories));

            // Moved apart by hand: nothing of theirs is touched, and they are told.
            string assets = Path.Combine(project, "Assets"), readme = Path.Combine(assets, "README.txt");
            Directory.CreateDirectory(Path.Combine(assets, "Editor"));
            File.Move(Path.Combine(first, "Editor", "aRigAnimeSetup.cs"), Path.Combine(assets, "Editor", "aRigAnimeSetup.cs"));
            File.WriteAllText(readme, "theirs");
            Assert.Contains("already has parts", AnimeLook.WriteKitAndTell(Path.Combine(b, "b.glb"), ExportProfiles.Unity, rig));
            Assert.Equal("theirs", File.ReadAllText(readme));
        }
        finally { Directory.Delete(project, true); }
    }

    // The character is saved before the kit, so trouble with the kit is told, not thrown.
    [Fact]
    public void TroubleWithTheKitDoesNotFailTheExport()
    {
        string folder = Path.Combine(Path.GetTempPath(), "arig-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, AnimeLook.KitFolder(ExportProfiles.Unreal)), "in the way");
            Assert.Contains("could not be written", AnimeLook.WriteKitAndTell(Path.Combine(folder, "a.glb"), ExportProfiles.Unreal, new Rig("Mira")));
        }
        finally { Directory.Delete(folder, true); }
    }

    static V Three(JsonNode n) => new((float)n[0]!, (float)n[1]!, (float)n[2]!);

    static int Shade(JsonNode s)
    {
        byte[] row = Convert.FromHexString(s["row"]!.ToString());
        var (style, skin) = Decode(row);
        var mat = new AnimeShader.PreparedMaterial(style, skin ? "skin" : "cloth");
        Assert.Equal(row, AnimeLook.Encode(mat));
        var rs = new RenderSettings { HairSheen = (float)s["hairSheen"]!, Sss = (float)s["sss"]!, BounceStrength = (float)s["bounce"]!, EnvironmentIntensity = (float)s["environment"]! };
        return AnimeShader.ShadePixel((bool)s["soft"]! ? RenderLook.Soft : RenderLook.Anime, Three(s["albedo"]!), Three(s["n"]!), Three(s["view"]!),
            new((float)s["uv"]![0]!, (float)s["uv"]![1]!), mat, AnimeShader.GetLight(Enum.Parse<LightPreset>(s["light"]!.ToString())), rs, out _);
    }

    static (MaterialStyle, bool Skin) Decode(byte[] r)
    {
        int Rgb(int c) => r[c * 4] << 16 | r[c * 4 + 1] << 8 | r[c * 4 + 2];
        float F(int i) => r[i] / 255f;
        return (new()
        {
            Roughness = F(0), Specular = F(1) * 2, Metallic = F(2), Rim = F(3) * 1.5f, RimColor = Rgb(1), ShadowShift = (r[7] - 128) / 250f,
            ShadowTint = Rgb(2), HairRing = F(12) * 1.5f, Emissive = F(13) * 3, Clearcoat = F(14), ClearcoatRoughness = F(15),
            HairRingColor = Rgb(4), Sheen = F(19), HairRingSecondary = Rgb(5), SheenColor = Rgb(6), Iridescence = F(27), SssColor = Rgb(7), Sss = F(31),
            Anisotropy = F(32), RenderLayer = r[34] > 0 ? 1 : r[36] > 0 ? 2 : 0, ReceiveShadow = r[35] > 0, OverHairAlpha = F(36), Outline = r[37] > 0
        }, r[33] > 0);
    }

    // Every part of four characters, seen from many sides in every light, both looks.
    static JsonObject Samples()
    {
        var random = new Random(7);
        float R(float low = 0, float high = 1) => MathF.Round(low + (high - low) * random.NextSingle(), 4);
        V Unit(float minZ) { while (true) { V v = new(R(-1), R(-1), R(minZ)); if (v.Length() is > .2f and < 1) return V.Normalize(v); } }
        static JsonArray A(params float[] v) => new([.. v.Select(x => (JsonNode)x)]);
        var rows = new[] { "celeste", "nyx", "lyra", "vesper" }.SelectMany(n => CharacterBuilder.BuildByName(n).Parts).Select(p => Convert.ToHexString(AnimeLook.Encode(AnimeShader.Prepare(p)))).Distinct().ToArray();
        var list = new JsonArray();
        var lights = Enum.GetNames<LightPreset>();
        foreach (string row in rows)
            for (int i = 0; i < 12; i++)
            {
                V n = Unit(-.1f), view = V.Normalize(new V(R(-.2f, .2f), R(-.2f, .2f), 1));
                var s = new JsonObject
                {
                    ["row"] = row, ["soft"] = i % 2 == 1, ["light"] = lights[random.Next(lights.Length)], ["albedo"] = A(R(), R(), R()), ["n"] = A(n.X, n.Y, n.Z), ["view"] = A(view.X, view.Y, view.Z),
                    ["uv"] = A(R(), R()), ["hairSheen"] = i % 3 == 0 ? R() : 0f, ["sss"] = R(), ["bounce"] = R(), ["environment"] = R()
                };
                s["rgb"] = Shade(s);
                list.Add(s);
            }
        var table = new JsonObject();
        foreach (string name in lights)
        {
            var l = AnimeShader.GetLight(Enum.Parse<LightPreset>(name));
            table[name] = A([.. new[] { l.KeyDir, l.KeyColor, l.RimDir, l.RimColor, l.Ambient, l.SkyColor, l.BounceColor }.SelectMany(v => new[] { v.X, v.Y, v.Z }), l.RimStrength, l.ShadowDepth]);
        }
        return new() { ["lights"] = table, ["samples"] = list };
    }
}
