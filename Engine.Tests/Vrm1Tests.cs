using System.Numerics;
using System.Text.Json.Nodes;

namespace Studio.Tests;

// Objects on avatars, and the newer kind of avatar file.
[Trait("Category", "Slow")]
public class Vrm1Tests
{
    static Session Character(string name, params string[] lines)
    {
        var s = new Session();
        s.Run("recipe " + name);
        foreach (string line in lines) s.Run(line);
        return s;
    }
    static byte[] File(Session s, VrmVersion version) => Export.Vrm(s.Scene, s.Rig, new VrmInfo("Test", "Tester"), version);
    static JsonNode Json(Session s, VrmVersion version) => Mesh.GltfJson(File(s, version));
    static int Named(JsonNode g, string name) => Enumerable.Range(0, g["nodes"]!.AsArray().Count).Single(i => g["nodes"]![i]!["name"]!.ToString() == name);
    static JsonNode Mood(JsonNode g, string name) => g["extensions"]!["VRMC_vrm"]!["expressions"]!["preset"]![name]!;

    [Theory]
    [InlineData(VrmVersion.Old), InlineData(VrmVersion.New)]
    public void PlainObjectsComeAlongWhateverTheyAreCalled(VrmVersion version)
    {
        var s = Character("celeste", "object add cube as Skin at 0.3 1.2 0.2", "object attach Skin to rightHand", "object add sphere as Face_Glow at 0 1.9 0", "object attach Face_Glow to head");
        var g = Json(s, version);
        var materials = g["materials"]!.AsArray();
        for (int i = materials.Count - 2; i < materials.Count; i++)
        {
            Assert.Null(materials[i]!["pbrMetallicRoughness"]!["baseColorTexture"]);
            if (version == VrmVersion.New)
            {
                Assert.Equal("worldCoordinates", materials[i]!["extensions"]!["VRMC_materials_mtoon"]!["outlineWidthMode"]!.ToString());
                continue;
            }
            var made = g["extensions"]!["VRM"]!["materialProperties"]![i]!;
            Assert.Null(made["textureProperties"]!["_MainTex"]);
            // The shade is darker than the light side, and neither is white.
            float Sum(string color) => made["vectorProperties"]![color]!.AsArray().Take(3).Sum(v => (float)v!);
            Assert.InRange(Sum("_Color"), Sum("_ShadeColor") + .05f, 2.9f);
        }
        Assert.Contains(Named(g, "Face_Glow"), g["nodes"]![Named(g, "head")]!["children"]!.AsArray().Select(c => (int)c!));
    }

    [Fact]
    public void AnObjectOnSwingingHairFollowsItWithoutSwingingByItself()
    {
        var s = Character("celeste");
        string bone = s.Rig.Springs.First(c => c.Name.StartsWith("hair", StringComparison.Ordinal) && c.Bones.Length > 3).Bones[2];
        s.Run("object add cube as Bow at 0.1 1.2 -0.3"); s.Run("object attach Bow to " + bone);
        s.Run("object add cube as Bell at 0.1 1.1 -0.3"); s.Run("object attach Bell to Bow");
        // A joint added by hand below the hair swings too, and so does what hangs on it.
        s.Scene.Joints.Add(new("Extra", bone, new(0, -.05f, 0)));
        s.Scene.Props.Add(Prop.Primitive("Sphere")); s.Scene.Props[^1].Name = "Charm"; s.Scene.Props[^1].Parent = "Extra";
        // Squashed, so its normals only stay right if they are not simply scaled along.
        s.Scene.Values["s/" + s.Scene.Props[^1].Id + "/y"] = .2f;
        s.Rig.Update(s.Scene);
        byte[] file = File(s, VrmVersion.Old);
        var g = Mesh.GltfJson(file);
        var nodes = g["nodes"]!.AsArray();
        var parents = new Dictionary<int, int>();
        for (int i = 0; i < nodes.Count; i++) foreach (var c in nodes[i]!["children"]?.AsArray() ?? []) parents[(int)c!] = i;
        int start = 28 + BitConverter.ToInt32(file, 12);
        foreach (string name in new[] { "Bow", "Bell", "Charm" })
        {
            int at = Named(g, name);
            Assert.False(parents.ContainsKey(at));
            var skin = g["skins"]![(int)nodes[at]!["skin"]!]!;
            int joint = Assert.Single(skin["joints"]!.AsArray().Select(j => (int)j!));
            Assert.Equal(name == "Charm" ? "Extra" : bone, nodes[joint]!["name"]!.ToString());
            // Where the file puts the object's middle: its place on the bone, then up the skeleton.
            var box = g["accessors"]![(int)g["meshes"]![(int)nodes[at]!["mesh"]!]!["primitives"]![0]!["attributes"]!["POSITION"]!]!;
            float Middle(int k) => ((float)box["min"]![k]! + (float)box["max"]![k]!) / 2;
            Vector3 place = new(Middle(0), Middle(1), Middle(2));
            for (int n = joint; ; n = parents[n])
            {
                var t = nodes[n]!["translation"]!.AsArray().Select(v => (float)v!).ToArray();
                place += new Vector3(t[0], t[1], t[2]);
                if (!parents.ContainsKey(n)) break;
            }
            // The bones in an avatar stand unturned, so the object keeps its distance from the resting bone.
            var kept = s.Scene.Props.Single(p => p.Name == name);
            Vector3 want = s.Rig.Rest[bone] + (name == "Charm" ? new Vector3(0, -.05f, 0) : default);
            for (var p = kept; p != null; p = s.Scene.Props.Find(q => q.Id == p.Parent)) want += s.Scene.Move(p.Id);
            Assert.True(Vector3.Distance(new(-want.X, want.Y, -want.Z), place) < 1e-3f, $"{name}: {place} instead of {want}");
        }
        // The squashed ball's normals stand square on its triangles.
        var whole = g["meshes"]![(int)nodes[Named(g, "Charm")]!["mesh"]!]!["primitives"]![0]!;
        var ball = whole["attributes"]!;
        Vector3[] Read(string kind)
        {
            var a = g["accessors"]![(int)ball[kind]!]!; int at = start + (int)g["bufferViews"]![(int)a["bufferView"]!]!["byteOffset"]!;
            return [.. Enumerable.Range(0, (int)a["count"]!).Select(i => new Vector3(BitConverter.ToSingle(file, at + 12 * i), BitConverter.ToSingle(file, at + 12 * i + 4), BitConverter.ToSingle(file, at + 12 * i + 8)))];
        }
        var order = g["accessors"]![(int)whole["indices"]!]!;
        int from = start + (int)g["bufferViews"]![(int)order["bufferView"]!]!["byteOffset"]!;
        Vector3[] points = Read("POSITION"), normals = Read("NORMAL");
        for (int i = 0; i < (int)order["count"]!; i += 3)
        {
            int[] c = [.. Enumerable.Range(i, 3).Select(k => BitConverter.ToInt32(file, from + 4 * k))];
            var across = Vector3.Cross(points[c[1]] - points[c[0]], points[c[2]] - points[c[0]]);
            if (across.Length() < 1e-9f) continue;
            Assert.All(c, k => Assert.True(Vector3.Dot(Vector3.Normalize(across), normals[k]) > .8f, $"{Vector3.Dot(Vector3.Normalize(across), normals[k])}"));
        }
        // In 1.0 only the listed joints swing, and the object is not one of them.
        var newer = Json(s, VrmVersion.New);
        var joints = newer["extensions"]!["VRMC_springBone"]!["springs"]!.AsArray().SelectMany(c => c!["joints"]!.AsArray()).Select(j => (int)j!["node"]!).ToList();
        Assert.Equal(joints.Count, joints.Distinct().Count());
        Assert.DoesNotContain(Named(newer, "Bow"), joints);
    }

    [Theory]
    [InlineData("celeste"), InlineData("vesper"), InlineData("nyx"), InlineData("lyra")]
    public void ASmileThatShutsTheEyesHoldsBackTheBlink(string name)
    {
        var g = Json(Character(name), VrmVersion.New);
        Assert.Equal("blend", Mood(g, "happy")["overrideBlink"]!.ToString());
        // These leave the eyes open, so the character must still be able to blink.
        foreach (string open in new[] { "relaxed", "angry", "sad", "surprised", "neutral", "aa", "blink", "blinkLeft" }) Assert.Null(Mood(g, open)["overrideBlink"]);
        Assert.All(g["extensions"]!["VRMC_vrm"]!["expressions"]!["custom"]!.AsObject(), e => Assert.Null(e.Value!["overrideBlink"]));
    }

    [Fact]
    public void OwnExpressionsKeepTheirNamesUnlessTheNewFormatHasTakenThem()
    {
        var g = Json(Character("celeste", "expression new Happy from MTH_Fun", "expression new Asleep from EYE_Close", "expression new Drowsy", "expression mix Drowsy EYE_Close 0.5"), VrmVersion.New);
        var custom = g["extensions"]!["VRMC_vrm"]!["expressions"]!["custom"]!.AsObject();
        Assert.True(custom.ContainsKey("Happy_own")); Assert.False(custom.ContainsKey("Happy"));
        Assert.Equal("blend", custom["Asleep"]!["overrideBlink"]!.ToString());
        Assert.Null(custom["Drowsy"]!["overrideBlink"]);
    }

    [Theory]
    [InlineData("celeste"), InlineData("vesper")]
    public void TheNewerFileFacesForwardAndHoldsNoEmptyLists(string name)
    {
        var g = Json(Character(name), VrmVersion.New);
        Assert.Null(g["extensions"]!["VRM"]);
        Assert.True((float)g["nodes"]![Named(g, "leftUpperArm")]!["translation"]![0]! > 0);
        var bones = g["extensions"]!["VRMC_vrm"]!["humanoid"]!["humanBones"]!.AsObject();
        Assert.Equal("leftThumbProximal", g["nodes"]![(int)bones["leftThumbMetacarpal"]!["node"]!]!["name"]!.ToString());
        Assert.Equal("leftThumbIntermediate", g["nodes"]![(int)bones["leftThumbProximal"]!["node"]!]!["name"]!.ToString());
        Assert.False(bones.ContainsKey("leftThumbIntermediate"));
        void Look(JsonNode? n)
        {
            if (n is JsonArray list) { Assert.NotEmpty(list); foreach (var x in list) Look(x); }
            else if (n is JsonObject o) foreach (var (_, x) in o) Look(x);
        }
        Look(g["extensions"]);
    }

    [Fact]
    public void AnOrdinaryExportMayHaveVrmInItsName()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string script = Path.Combine(folder, "go.txt");
            System.IO.File.WriteAllText(script, "recipe nyx\nexport old.vrm copy.glb");
            Assert.Equal(0, Session.RunAndReport(script, _ => { }));
            Assert.True(System.IO.File.Exists(Path.Combine(folder, "old.vrm copy.glb")));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Theory]
    [InlineData("export made by me.vrm 1.0 by Studio", "made by me.vrm", true, "Studio")]
    [InlineData("export hero.vrm by foo.vrm 1.0", "hero.vrm", false, "foo.vrm 1.0")]
    [InlineData("export hero.vrm 1.0", "hero.vrm", true, "aRigStudio")]
    [InlineData("export hero.vrm by A by B", "hero.vrm", false, "A by B")]
    public void TheExportLineSaysWhichKindAndWhoMadeIt(string line, string file, bool newer, string author)
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string script = Path.Combine(folder, "go.txt");
            System.IO.File.WriteAllText(script, "recipe nyx\n" + line);
            Assert.Equal(0, Session.RunAndReport(script, _ => { }));
            var made = Mesh.GltfJson(System.IO.File.ReadAllBytes(Path.Combine(folder, file)))["extensions"]!;
            Assert.Equal(author, newer ? made["VRMC_vrm"]!["meta"]!["authors"]![0]!.ToString() : made["VRM"]!["meta"]!["author"]!.ToString());
        }
        finally { Directory.Delete(folder, true); }
    }
}
