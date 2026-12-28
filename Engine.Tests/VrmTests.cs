using System.Text.Json.Nodes;

namespace Studio.Tests;

// What a VTuber program needs to find in an avatar file.
[Trait("Category", "Slow")]
public class VrmTests
{
    static JsonNode Open(string name)
    {
        var rig = CharacterBuilder.BuildByName(name);
        var scene = new Scene { Model = "Empty", Recipe = name, Springs = rig.Springs, Colliders = rig.Colliders };
        int shapes = rig.Expressions.Length;
        byte[] file = Export.Vrm(scene, rig, new VrmInfo(name, "Tester"));
        Assert.Equal(shapes, rig.Expressions.Length); // Tracking shapes are only lent to the rig.
        return JsonNode.Parse(file.AsSpan(20, BitConverter.ToInt32(file, 12)))!;
    }

    [Theory]
    [InlineData("celeste")]
    [InlineData("vesper")]
    [InlineData("nyx")]
    [InlineData("lyra")]
    public void AvatarHasBonesFaceTrackingAndSwingingHair(string name)
    {
        var g = Open(name);
        int nodes = g["nodes"]!.AsArray().Count;
        var vrm = g["extensions"]!["VRM"]!;
        Assert.Equal("Tester", vrm["meta"]!["author"]!.ToString());

        var bones = vrm["humanoid"]!["humanBones"]!.AsArray();
        Assert.All(bones, b => Assert.InRange((int)b!["node"]!, 0, nodes - 1));
        Assert.Equal(bones.Count, bones.Select(b => b!["bone"]!.ToString()).Distinct().Count());
        foreach (string need in new[] { "hips", "spine", "chest", "neck", "head", "leftHand", "rightHand", "leftFoot", "rightFoot", "leftEye", "rightEye" })
            Assert.Contains(bones, b => b!["bone"]!.ToString() == need);

        var clips = vrm["blendShapeMaster"]!["blendShapeGroups"]!.AsArray();
        var names = clips.Select(c => c!["name"]!.ToString().ToLowerInvariant()).ToHashSet();
        foreach (string need in new[] { "jawopen", "mouthsmileleft", "eyeblinkleft", "eyeblinkright", "browinnerup", "tongueout", "cheekpuff" })
            Assert.Contains(need, names);
        Assert.True(names.Count >= 52);
        Assert.NotEmpty(clips.Single(c => c!["name"]!.ToString() == "TongueOut")!["binds"]!.AsArray());
        foreach (var bind in clips.SelectMany(c => c!["binds"]!.AsArray()))
        {
            var first = g["meshes"]![(int)bind!["mesh"]!]!["primitives"]![0]!;
            Assert.InRange((int)bind["index"]!, 0, first["targets"]!.AsArray().Count - 1);
        }

        var swing = vrm["secondaryAnimation"]!;
        int groups = swing["colliderGroups"]!.AsArray().Count;
        Assert.NotEmpty(swing["boneGroups"]!.AsArray());
        foreach (var chain in swing["boneGroups"]!.AsArray())
        {
            Assert.All(chain!["bones"]!.AsArray(), b => Assert.InRange((int)b!, 0, nodes - 1));
            Assert.All(chain["colliderGroups"]!.AsArray(), c => Assert.InRange((int)c!, 0, groups - 1));
        }
        Assert.Contains(g["nodes"]!.AsArray(), n => n!["name"]?.ToString().StartsWith("hair_side_L") == true);
    }

    // The avatar's colours are painted by the editor's own shader (AvatarPaint.cs).
    [Theory]
    [InlineData("celeste")]
    [InlineData("nyx")]
    public void AvatarKeepsTheEditorsShading(string name)
    {
        var g = Open(name);
        int textures = g["textures"]!.AsArray().Count;
        var made = g["extensions"]!["VRM"]!["materialProperties"]!.AsArray();
        Assert.Equal(g["materials"]!.AsArray().Count, made.Count);
        foreach (var m in made)
        {
            var pictures = m!["textureProperties"]!;
            Assert.All(pictures.AsObject(), p => Assert.InRange((int)p.Value!, 0, textures - 1));
            Assert.NotEqual((int)pictures["_MainTex"]!, (int)pictures["_ShadeTexture"]!);
            Assert.InRange((float)m["floatProperties"]!["_ShadeToony"]!, 0, 1);
        }
        // The band of light on hair is a reflection picture.
        Assert.NotNull(made.Single(m => m!["name"]!.ToString() == "Hair")!["textureProperties"]!["_SphereAdd"]);
        Assert.Null(made.Single(m => m!["name"]!.ToString() == "Face")!["textureProperties"]!["_SphereAdd"]);
        Assert.All(g["materials"]!.AsArray(), m => Assert.Null(m!["extras"]));
    }

    [Fact]
    public void AvatarShadeIsDarkerAndHairShineSitsInABand()
    {
        var rig = CharacterBuilder.BuildByName("nyx");
        var scene = new Scene { Model = "Empty", Recipe = "nyx" };
        var paint = new AvatarPaint(null);
        var skin = rig.Parts.Single(p => p.Name == "skin_body");
        int tone = unchecked((int)0x80ffe5d9), lit = paint.Lit(skin, [tone])[0], shade = paint.Shaded(skin, [tone])[0];
        Assert.Equal(0x80, lit >>> 24);
        for (int s = 0; s < 24; s += 8) Assert.True((lit >> s & 255) > (shade >> s & 255) + 10);

        int size = AvatarPaint.ShineSize;
        var ball = paint.Shine(rig.Parts.Single(p => p.Name == "hair"), scene);
        int Row(int y) => Enumerable.Range(size / 3, size / 3).Sum(x => ball[y * size + x] >> 8 & 255);
        int band = Enumerable.Range(0, size).MaxBy(Row);
        Assert.InRange(band, size / 4, size * 2 / 5); // Above the middle: normals leaning up by about a third.
        Assert.True(Row(band) > Row(size * 3 / 4) + size);

        // The step from shade to light sits where the editor has it, in both looks.
        foreach (var look in new[] { RenderLook.Anime, RenderLook.Soft })
        {
            var (shift, toony) = new AvatarPaint(new() { Look = look }).Step(skin: false, hair: false);
            Assert.InRange(toony, 0, 1);
            float end = shift + (1 - toony) * (1 - shift);
            Assert.Equal(look == RenderLook.Soft ? .56f : .045f, end, 3);
        }
    }

    // Adds the pictures up the way MToon does and compares that with the editor, for every shiny
    // part and with the reflection its material really uses.
    [Theory]
    [InlineData("celeste"), InlineData("nyx"), InlineData("lyra"), InlineData("vesper")]
    public void LeatherAndMetalShineLikeInTheEditor(string name)
    {
        var rig = CharacterBuilder.BuildByName(name);
        var scene = new Scene { Model = "Empty", Recipe = name };
        rig.Update(scene);
        var paint = new AvatarPaint(null);
        var light = AnimeShader.GetLight(LightPreset.Studio);
        var rs = new RenderSettings { BounceStrength = 0, EnvironmentIntensity = 0, HairSheen = 0, Sss = 0 };
        static float Light(float v) => v < .04045f ? v / 12.92f : MathF.Pow((v + .055f) / 1.055f, 2.4f);
        static float Stored(float v) => 255 * Math.Clamp(v <= .0031308f ? 12.92f * v : 1.055f * MathF.Pow(v, 1 / 2.4f) - .055f, 0, 1);
        static float[] Three(int rgb) => [Light((rgb >> 16 & 255) / 255f), Light((rgb >> 8 & 255) / 255f), Light((rgb & 255) / 255f)];
        int checkedParts = 0, size = AvatarPaint.ShineSize;
        var plain = rig.Parts.Where(p => p.Alpha == "OPAQUE" && p.Pixels == null && (p.Name.StartsWith("outfit") || p.Name.StartsWith("acc_"))).ToList();
        var groups = paint.SplitByShine(plain, scene);
        Assert.Equal(plain.Count, groups.Sum(g => g.Count));
        foreach (var group in groups)
        {
            var shine = paint.Shine(group[0], scene);
            foreach (var part in group)
            {
                float[] lit = Three(paint.Lit(part, [part.Color])[0]), shade = Three(paint.Shaded(part, [part.Color])[0]);
                var (shift, toony) = paint.Step(false, false);
                float end = shift + (1 - toony) * (1 - shift), sum = 0; int count = 0;
                for (int y = 8; y < size; y += 16)
                    for (int x = 8; x < size; x += 16)
                    {
                        float nx = (x + .5f) / size * 2 - 1, ny = 1 - (y + .5f) / size * 2;
                        if (nx * nx + ny * ny > .9f) continue;
                        V n = new(nx, ny, MathF.Sqrt(1 - nx * nx - ny * ny));
                        float t = Math.Clamp((V.Dot(n, light.KeyDir) - shift) / (end - shift), 0, 1);
                        int want = AnimeShader.ShadePixel(RenderLook.Anime, AnimeShader.UnpackRgb(part.Color), n, V.UnitZ, default, AnimeShader.Prepare(part), light, rs, out _);
                        float[] added = Three(shine[y * size + x]);
                        for (int k = 0; k < 3; k++) { sum += Math.Abs(Stored(float.Lerp(shade[k], lit[k], t) + added[k]) - (want >> (16 - 8 * k) & 255)); count++; }
                    }
                Assert.True(sum / count < 15, $"{name} {part.Name} is off by {sum / count:F1} of 255 on average");
                checkedParts++;
            }
        }
        Assert.True(checkedParts > 3);
    }

    [Fact]
    public void FaceResetReturnsToTheCharactersOwnFace()
    {
        var editor = new Session();
        editor.Run("recipe vesper");
        V[] Face() => [.. editor.Rig.Parts.Single(p => p.Name == "face_skin").Vertices];
        var own = Face();
        Assert.NotEqual(own, VrmLoader.LoadBase(CharacterRecipe.Load(CharacterRecipe.FindPath("vesper")).Body, new FaceSpec()).Parts.Single(p => p.Name == "face_skin").Vertices);
        editor.Run("sculpt-face chinLength 1");
        Assert.NotEqual(own, Face());
        editor.Run("sculpt-face reset");
        var back = Face();
        for (int i = 0; i < own.Length; i++) Assert.True(V.Distance(own[i], back[i]) < 1e-5f);
    }

    [Fact]
    public void OpenMouthKeepsItsTeethInsideTheFace()
    {
        var rig = CharacterBuilder.BuildByName("celeste");
        var mouth = rig.Parts.Single(p => p.Name == "face_mouth");
        var skin = rig.Parts.Single(p => p.Name == "face_skin");
        foreach (string shape in new[] { "MTH_A", "MTH_O", "MTH_Surprised" })
        {
            int k = Array.IndexOf(rig.Expressions, shape);
            float inside = mouth.Indices.Distinct().Min(i => mouth.Vertices[i].Y + mouth.Morphs[k][i].Y);
            float chin = skin.Indices.Distinct().Where(i => skin.Vertices[i].Z > .04f).Min(i => skin.Vertices[i].Y + skin.Morphs[k][i].Y);
            Assert.True(inside > chin, shape);
        }
    }

    [Fact]
    public void SpadeTailGrowsFromTheBody()
    {
        var rig = CharacterBuilder.BuildByName("vesper");
        var root = rig.Rest["tail_0"];
        float gap = rig.Parts.Single(p => p.Name == "skin_body").Vertices.Min(v => V.Distance(v, root));
        Assert.True(gap < .05f, $"Tail starts {gap * 100:0.0} cm from the body");
    }

    [Fact]
    public void OnlyDressedCharactersBecomeAvatars() =>
        Assert.Throws<InvalidOperationException>(() => Export.Vrm(new Scene { Model = "Mira" }, new Rig("Mira"), new VrmInfo("x", "y")));
}
