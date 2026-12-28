using System.Text.Json.Nodes;

namespace Studio.Tests;

// What importing into Unreal 5.9 on Dec 21 showed the export has to get right (Docs/ImportTests.md).
[Trait("Category", "Slow")]
public class UnrealExportTests
{
    static (Scene Scene, Rig Rig) Character(string name)
    {
        if (name != "celeste")
        {
            var scene = new Scene { Model = name };
            var starter = new Rig(name);
            scene.Key(0);
            scene.Values["r/head/y"] = 5;
            scene.Values["f/" + starter.Expressions[0]] = 1;
            scene.Key(12);
            return (scene, starter);
        }
        var rig = CharacterBuilder.BuildByName(name);
        return (new Scene { Model = "Empty", Recipe = name, Springs = rig.Springs, Colliders = rig.Colliders }, rig);
    }

    static JsonNode[] Skinned(JsonNode g) => [.. g["nodes"]!.AsArray().Where(n => n!["skin"] != null).Select(n => n!)];

    [Theory]
    [InlineData("Mira")]
    [InlineData("celeste")]
    public void UnrealGetsOneMeshWithTheFaceInIt(string name)
    {
        var (scene, rig) = Character(name);
        var plain = Mesh.GltfJson(Export.Glb(scene, rig, ExportProfiles.Unity));
        var g = Mesh.GltfJson(Export.Glb(scene, rig, ExportProfiles.Unreal));
        Assert.Equal(2, Skinned(plain).Length);
        var node = Assert.Single(Skinned(g));
        var mesh = Assert.Single(g["meshes"]!.AsArray())!;
        Assert.Equal(0, node["mesh"]!.GetValue<int>());

        // Every part has the whole list of shapes, and nothing was lost on the way.
        Assert.Equal(rig.Expressions, mesh["extras"]!["targetNames"]!.AsArray().Select(n => n!.ToString()));
        Assert.Equal(rig.Expressions.Length, mesh["weights"]!.AsArray().Count);
        Assert.All(mesh["primitives"]!.AsArray(), p => Assert.Equal(rig.Expressions.Length, p!["targets"]!.AsArray().Count));
        static int Corners(JsonNode file) => file["meshes"]!.AsArray().SelectMany(m => m!["primitives"]!.AsArray())
            .Sum(p => file["accessors"]![p!["indices"]!.GetValue<int>()]!["count"]!.GetValue<int>());
        Assert.Equal(Corners(plain), Corners(g));

        // The bones the skin and the spring chains point at are still the right ones.
        static string[] Joints(JsonNode file, ExportProfile profile, Rig rig)
        {
            var editor = rig.Base.ToDictionary(b => profile.Name(b.Name), b => b.Name);
            return [.. file["skins"]![0]!["joints"]!.AsArray().Select(j => editor[file["nodes"]![j!.GetValue<int>()]!["name"]!.ToString()])];
        }
        Assert.Equal(Joints(plain, ExportProfiles.Unity, rig), Joints(g, ExportProfiles.Unreal, rig));
        var nodes = g["nodes"]!.AsArray();
        var reached = new List<int>();
        void Walk(int i) { reached.Add(i); foreach (var c in nodes[i]!["children"]?.AsArray() ?? []) Walk(c!.GetValue<int>()); }
        foreach (var root in g["scenes"]![0]!["nodes"]!.AsArray()) Walk(root!.GetValue<int>());
        Assert.Equal(Enumerable.Range(0, nodes.Count), reached.Order());
        foreach (var chain in g["asset"]!["extras"]!["springBones"]?["chains"]?.AsArray() ?? [])
            Assert.Equal(chain!["bones"]!.AsArray().Select(b => b!.ToString()), chain["nodes"]!.AsArray().Select(n => nodes[n!.GetValue<int>()]!["name"]!.ToString()));
        if (name == "celeste") return;
        var channels = g["animations"]![0]!["channels"]!.AsArray();
        var shapes = Assert.Single(channels, c => c!["target"]!["path"]!.ToString() == "weights")!;
        Assert.Same(node, nodes[shapes["target"]!["node"]!.GetValue<int>()]);
        Assert.Equal(plain["animations"]![0]!["channels"]!.AsArray().Count, channels.Count);
    }

    [Fact]
    public void AFaceShapeThatLeavesAPartAloneStillPointsAtData()
    {
        var (scene, rig) = Character("celeste");
        foreach (var profile in ExportProfiles.All)
        {
            var g = Mesh.GltfJson(Export.Glb(scene, rig, profile));
            Assert.All(g["accessors"]!.AsArray(), a => Assert.True(a!["bufferView"] != null || a["sparse"] != null, profile.Id + ": an accessor has no data"));
        }
    }

    [Fact]
    public void AnObjectWornByTheCharacterStaysItsOwnMesh()
    {
        var (scene, rig) = Character("Mira");
        var made = Prop.Primitive("Cube");
        made.Name = "Crate";
        scene.Props.Add(made);
        var g = Mesh.GltfJson(Export.Glb(scene, rig, ExportProfiles.Unreal));
        Assert.Equal(2, g["meshes"]!.AsArray().Count);
        var crate = Assert.Single(g["nodes"]!.AsArray(), n => n!["name"]!.ToString() == "Crate")!;
        Assert.Equal(1, crate["mesh"]!.GetValue<int>());
    }

    // The face's node comes before the user's own joints and objects, so taking it out moves their numbers.
    [Fact]
    public void ThingsAddedAfterTheFaceKeepPointingAtTheRightNodes()
    {
        var (scene, rig) = Character("Mira");
        scene.Joints.Add(new("Tail", "hips", new(0, 0, -.1f)));
        rig.Update(scene);
        Prop Add(string name)
        {
            var p = Prop.Primitive("Cube");
            p.Name = name;
            p.ShapeKeys = new() { ["Squash"] = [.. p.Points.Select(x => new V(0, x.Y * .2f, 0))] };
            scene.Props.Add(p);
            rig.Update(scene);
            return p;
        }
        Add("Shirt").Skin = Skin.Bind(scene.Props[0], rig);
        Add("Loose");
        scene.Values["r/Tail/x"] = 0; scene.Key(0);
        scene.Values["r/Tail/x"] = 40; scene.Key(12);

        // The same file with the face left on its own is the one to match.
        var plain = Mesh.GltfJson(Export.Glb(scene, rig, ExportProfiles.Unreal with { OneMesh = false }));
        var g = Mesh.GltfJson(Export.Glb(scene, rig, ExportProfiles.Unreal));
        Assert.Equal(plain["nodes"]!.AsArray().Count - 1, g["nodes"]!.AsArray().Count);
        static string Name(JsonNode file, JsonNode? node) => file["nodes"]![node!.GetValue<int>()]!["name"]!.ToString();
        string face = plain["nodes"]!.AsArray().Single(n => n!["mesh"] is { } m && plain["meshes"]![m.GetValue<int>()]!["extras"]?["targetNames"]?.AsArray().Count > 1)!["name"]!.ToString();
        string body = Skinned(g).Single(n => n["mesh"]!.GetValue<int>() == 0)["name"]!.ToString();
        int faceNode = plain["nodes"]!.AsArray().ToList().FindIndex(n => n!["name"]!.ToString() == face);
        Assert.True(faceNode < plain["nodes"]!.AsArray().ToList().FindIndex(n => n!["name"]!.ToString() == "Tail"), "This test needs the joint to come after the face");

        static string[][] Joints(JsonNode file) => [.. file["skins"]!.AsArray().Select(s => s!["joints"]!.AsArray().Select(j => Name(file, j)).ToArray())];
        Assert.Equal(Joints(plain), Joints(g));
        Assert.Contains(Joints(g), joints => joints.Contains("Tail"));
        static string[] Moves(JsonNode file) => [.. file["animations"]!.AsArray().SelectMany(a => a!["channels"]!.AsArray()).Select(c => Name(file, c!["target"]!["node"]) + " " + c["target"]!["path"])];
        Assert.Equal(Moves(plain).Select(m => m == face + " weights" ? body + " weights" : m), Moves(g));
        static string[] Tree(JsonNode file) => [.. file["nodes"]!.AsArray().SelectMany(n => (n!["children"]?.AsArray() ?? []).Select(c => n["name"] + " > " + Name(file, c)))];
        Assert.Equal(Tree(plain).Where(t => !t.EndsWith("> " + face)), Tree(g));
        static string[] Shapes(JsonNode file) => [.. file["nodes"]!.AsArray().Where(n => n!["mesh"] != null).Select(n => n!["name"] + ": " + file["meshes"]![n["mesh"]!.GetValue<int>()]!["name"])];
        Assert.Equal(Shapes(plain).Where(m => !m.StartsWith(face + ":")), Shapes(g));
    }
}
