using System.Runtime.InteropServices;

namespace Studio.Tests;

[Trait("Category", "Slow")]
public class HairExportTests
{
    // Read the actual GLB references, including the skin's local joint numbering.
    sealed class FileData(byte[] bytes)
    {
        public readonly JsonNode Json = Mesh.GltfJson(bytes);
        public JsonNode Node(int mesh) => Json["nodes"]!.AsArray()
            .Single(n => n!["mesh"]?.GetValue<int>() == mesh)!;
        public JsonNode Primitive(int mesh) => Json["meshes"]![mesh]!["primitives"]![0]!;

        public ReadOnlySpan<byte> View(JsonNode? index)
        {
            var view = Json["bufferViews"]![Rig.Index(index)]!;
            int offset = Rig.Index(view["byteOffset"]);
            Assert.Equal(0, offset % 4);
            return bytes.AsSpan(28 + BitConverter.ToInt32(bytes, 12) + offset, Rig.Index(view["byteLength"]));
        }

        public T[] Read<T>(JsonNode? index) where T : unmanaged =>
            MemoryMarshal.Cast<byte, T>(View(Json["accessors"]![Rig.Index(index)]!["bufferView"])).ToArray();
    }

    [Theory]
    [InlineData("neutral")]
    [InlineData("unreal")]
    [InlineData("unity")]
    public void FittedHairFollowsTheAnimatedHead(string profileId)
    {
        var profile = ExportProfiles.Find(profileId);
        var plan = new Figure(Head: 1.15f);
        var body = plan.Create();
        body.Hair = new HairStyle(Length: .66f, Sweep: -1);
        var scene = new Scene { Model = "Empty", Props = [body], Joints = plan.Skeleton(), End = 12 };
        var rig = new Rig("Empty");
        rig.Update(scene);
        var pivot = rig.World["head"].Translation;
        body.Skin = plan.Bind(body, rig);
        scene.Key(0);
        scene.Values["r/head/y"] = 45;
        scene.Key(scene.End);
        rig.Update(scene);
        var before = scene.Pack();
        var file = new FileData(Export.Glb(scene, rig, profile));
        Assert.Equal(before, scene.Pack());
        var g = file.Json;
        Assert.Equal(2, g["meshes"]!.AsArray().Count);
        Assert.Equal(2, g["images"]!.AsArray().Count);
        var hair = file.Node(1);
        Assert.Contains(g["scenes"]![0]!["nodes"]!.AsArray(), n => g["nodes"]![Rig.Index(n)] == hair);
        int Texture(int mesh) => Rig.Index(g["materials"]![Rig.Index(file.Primitive(mesh)["material"])]!
            ["pbrMetallicRoughness"]!["baseColorTexture"]!["index"]);
        Assert.NotEqual(Texture(0), Texture(1));
        var skin = g["skins"]![Rig.Index(hair["skin"])]!;
        var attrs = file.Primitive(1)["attributes"]!;
        var positions = file.Read<V>(attrs["POSITION"]);
        var joints = file.Read<ushort>(attrs["JOINTS_0"]);
        var weights = file.Read<Vector4>(attrs["WEIGHTS_0"]);
        Assert.NotEmpty(positions);
        Assert.True(body.BuildHair()!.Value.Mesh.Points.SequenceEqual(positions));
        Assert.Equal(positions.Length, weights.Length);
        Assert.Equal(positions.Length * 4, joints.Length);
        int slot = joints[0];
        int head = Rig.Index(skin["joints"]![slot]);
        Assert.Equal(profile.Name("head"), g["nodes"]![head]!["name"]!.ToString());
        for (int i = 0; i < positions.Length; i++)
        {
            Assert.Equal(Vector4.UnitX, weights[i]);
            Assert.Equal(slot, (int)joints[4 * i]);
        }

        var animation = g["animations"]![0]!;
        var turn = animation["channels"]!.AsArray().Single(c =>
            Rig.Index(c!["target"]!["node"]) == head && c["target"]!["path"]!.ToString() == "rotation")!;
        var sampler = animation["samplers"]![Rig.Index(turn["sampler"])]!;
        var rotations = file.Read<Quaternion>(sampler["output"]);
        Assert.Equal(Quaternion.Identity, rotations[0]);
        Assert.Equal(scene.Rotation("head"), rotations[^1]);
        // A correct joint number alone won't prevent hair rotating around the wrong pivot.
        var inverse = file.Read<M>(skin["inverseBindMatrices"])[slot];
        var rest = body.Skin.Inverse[Array.IndexOf(body.Skin.Names, "head")];
        Assert.Equal(rest, inverse);
        var point = positions.MaxBy(v => Math.Abs(v.X));
        var expected = pivot + V.Transform(point - pivot, rotations[^1]);
        Assert.True(V.Distance(expected, V.Transform(point, inverse * rig.World["head"])) < .00001f);
    }

    [Fact]
    public void HeadStudyOwnsItsHairAndUsesTheEntireTextureEvenWithPortraitHidden()
    {
        var owner = new Figure().Create(true);
        owner.Paint = owner.Paint with { Visible = false };
        owner.Hair = new HairStyle(Length: .14f, Color: 0x812140, Tips: 0xfabc12);
        var scene = new Scene { Model = "Empty", Props = [owner] };
        scene.Values[$"t/{owner.Id}/x"] = .37f;
        scene.Values[$"r/{owner.Id}/y"] = 32;
        var rig = new Rig("Empty");
        rig.Update(scene);
        var file = new FileData(Export.Glb(scene, rig));
        Assert.Single(scene.Props);
        var g = file.Json;
        var parent = file.Node(0);
        var hair = file.Node(1);
        Assert.Same(hair, g["nodes"]![Rig.Index(Assert.Single(parent["children"]!.AsArray()))]);
        Assert.Single(g["scenes"]![0]!["nodes"]!.AsArray());
        Assert.Equal(.37f, Rig.ArrayOf(parent["translation"])[0]);
        Assert.Equal(new float[] { 0, 0, 0 }, Rig.ArrayOf(hair["translation"]));
        Assert.Equal(new float[] { 0, 0, 0, 1 }, Rig.ArrayOf(hair["rotation"]));
        Assert.Null(hair["skin"]);
        var primitive = file.Primitive(1);
        var attrs = primitive["attributes"]!;
        Assert.Null(attrs["JOINTS_0"]);
        Assert.Null(attrs["WEIGHTS_0"]);
        AssertHairMesh(file, primitive, owner);
    }

    [Theory]
    [InlineData("unreal")]
    [InlineData("unity")]
    public void MergingMirasMaterialsKeepsAddedHairAndFingerAnimation(string profileId)
    {
        // Empty scenes skip material merging. Keep both the portrait and hair textures
        // here so a wrong image reference can still point to a valid PNG.
        var profile = ExportProfiles.Find(profileId);
        var owner = new Figure().Create(true);
        owner.Parent = "head";
        owner.Hair = new HairStyle(Color: 0x123456, Tips: 0xffab22);
        var scene = new Scene { Model = "Mira", Props = [owner], End = 12 };
        var rig = new Rig(scene.Model);
        rig.Update(scene);
        scene.Key(0);
        Assert.True(Hands.Grip(scene, rig, true, "fist"));
        scene.Key(scene.End);
        rig.Update(scene);

        var file = new FileData(Export.Glb(scene, rig, profile));
        var g = file.Json;
        Assert.Equal("merged", g["asset"]!["extras"]!["materials"]!.ToString());
        var nodes = g["nodes"]!.AsArray();
        var head = nodes.Single(n => n!["name"]!.ToString() == profile.Name("head"))!;
        var study = head["children"]!.AsArray().Select(i => nodes[Rig.Index(i)])
            .Single(n => n!["name"]!.ToString() == owner.Name)!;
        var hair = nodes[Rig.Index(Assert.Single(study["children"]!.AsArray()))]!;
        AssertHairMesh(file, file.Primitive(Rig.Index(hair["mesh"])), owner);

        const string finger = "leftIndexProximal";
        var animation = g["animations"]![0]!;
        var curl = animation["channels"]!.AsArray().Single(c =>
            c!["target"]!["path"]!.ToString() == "rotation" &&
            nodes[Rig.Index(c["target"]!["node"])]!["name"]!.ToString() == profile.Name(finger))!;
        var sampler = animation["samplers"]![Rig.Index(curl["sampler"])]!;
        var rotations = file.Read<Quaternion>(sampler["output"]);
        Assert.Equal(Quaternion.Identity, rotations[0]);
        Assert.Equal(scene.Rotation(finger), rotations[^1]);
    }

    static void AssertHairMesh(FileData file, JsonNode primitive, Prop owner)
    {
        var g = file.Json;
        var attrs = primitive["attributes"]!;
        var (mesh, map) = owner.BuildHair()!.Value;
        Assert.True(mesh.Points.SequenceEqual(file.Read<V>(attrs["POSITION"])));
        Assert.Equal(map.Uv, file.Read<Vector2>(attrs["TEXCOORD_0"]));
        var indices = file.Read<int>(primitive["indices"]);
        Assert.Equal(mesh.Faces.Sum(f => (f.Length - 2) * 3), indices.Length);
        Assert.All(indices, i => Assert.InRange(i, 0, map.Uv.Length - 1));
        var material = g["materials"]![Rig.Index(primitive["material"])]!["pbrMetallicRoughness"]!;
        Assert.Equal(new float[] { 1, 1, 1, 1 }, Rig.ArrayOf(material["baseColorFactor"]));
        var texture = g["textures"]![Rig.Index(material["baseColorTexture"]!["index"])]!;
        var sampler = g["samplers"]![Rig.Index(texture["sampler"])]!;
        Assert.Equal(33071, Rig.Index(sampler["wrapS"]));
        Assert.Equal(33071, Rig.Index(sampler["wrapT"]));
        var image = g["images"]![Rig.Index(texture["source"])]!;
        Assert.Equal("image/png", image["mimeType"]!.ToString());
        var (pixels, w, h) = Png.Read(file.View(image["bufferView"]));
        Assert.Equal((map.W, map.H), (w, h));
        Assert.True(pixels.Select(rgb => rgb & 0xffffff).SequenceEqual(map.Pixels!));
    }

    [Fact]
    public void HiddenHairExportsExactlyLikeAnUneditedFigure()
    {
        var figure = new Figure().Create();
        Assert.Null(figure.Hair);
        var scene = new Scene { Model = "Empty", Props = [figure] };
        var rig = new Rig("Empty");
        rig.Update(scene);
        var original = Export.Glb(scene, rig);
        Assert.Single(Mesh.GltfJson(original)["meshes"]!.AsArray());
        figure.Hair = new HairStyle(Visible: false);
        Assert.True(original.AsSpan().SequenceEqual(Export.Glb(scene, rig)));
    }
}
