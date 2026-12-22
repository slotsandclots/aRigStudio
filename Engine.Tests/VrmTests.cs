using System.Text.Json.Nodes;

namespace Studio.Tests;

// What a VTuber program needs to find in an avatar file.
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
