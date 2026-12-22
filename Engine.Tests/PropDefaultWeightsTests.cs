using System.Runtime.InteropServices;
using System.Text.Json;

namespace Studio.Tests;

public class PropDefaultWeightsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MidMotionExportUsesActiveClipStartAndPreservesHeldShape(bool grouped)
    {
        var scene = new Scene { Model = "Empty", Clip = "Held", End = 2 };
        var prop = Prop.Primitive("Cube");
        scene.Props.Add(prop);
        prop.AddShapeKey("Lift")[0] = .1f * V.UnitY;
        string track = Prop.ShapeKeyParam(prop.Id, "Lift");
        scene.Values[track] = .5f;
        scene.Key(0);
        scene.NewClip("Moving");
        scene.End = 2;
        scene.Values[track] = .25f;
        scene.Key(0);
        scene.Values[track] = .75f;
        scene.Key(2);
        scene.Seek(1); // Same as Held, but different from the file's rest pose.

        var bytes = Export.Glb(scene, new Rig("Empty"), groupMaterials: grouped);
        var gltf = Mesh.GltfJson(bytes);
        Assert.Equal(.25f, (float)gltf["meshes"]![0]!["weights"]![0]!);
        Assert.Equal(.5f, scene.Get(track));
        Assert.Equal(1, scene.Playhead);

        float[] Samples(string clip)
        {
            var animation = gltf["animations"]!.AsArray().Single(a => (string?)a!["name"] == clip)!;
            var channel = animation["channels"]!.AsArray().Single(c => (string?)c!["target"]!["path"] == "weights")!;
            var sampler = animation["samplers"]![(int)channel["sampler"]!]!;
            return Read<float>(bytes, gltf, (int)sampler["output"]!);
        }
        Assert.Equal(new[] { .25f, .5f, .75f }, Samples("Moving"));
        Assert.Equal(new[] { .5f, .5f, .5f }, Samples("Held"));
    }

    [Fact]
    public void BakedCapeStartsAtBasisAndNormalsFollowTheFold()
    {
        var scene = new Scene { Model = "Mira", End = 2 };
        var rig = scene.BuildRig();
        var frames = Enumerable.Range(0, 3).Select(i => Enumerable.Range(0, 117).Select(j =>
            new[] { (j % 9 - 4) * .05f, -(j / 9) * .05f, -Math.Max(0, j / 9 - 6) * .02f * i }));
        CapeMotion.Bake(scene, rig, _ => JsonSerializer.Serialize(new { frames }));
        scene.Seek(1);
        var cape = Assert.Single(scene.Props);
        var expected = cape.Normals(cape.EvaluateShapeKeys(scene));
        var bytes = Export.Glb(scene, rig);
        var gltf = Mesh.GltfJson(bytes);
        var mesh = gltf["meshes"]!.AsArray().Single(m => (string?)m!["name"] == cape.Name)!;
        Assert.Equal(new[] { 0f, 0f }, Rig.ArrayOf(mesh["weights"]));
        var primitive = mesh["primitives"]![0]!;
        var basis = Read<V>(bytes, gltf, (int)primitive["attributes"]!["NORMAL"]!);
        var delta = Read<V>(bytes, gltf, (int)primitive["targets"]![0]!["NORMAL"]!);
        Assert.Equal(expected.Length, delta.Length);
        Assert.True(delta[^1].Length() > .1f);
        for (int i = 0; i < expected.Length; i++)
            Assert.True(V.Distance(expected[i], basis[i] + delta[i]) < 1e-5f);
    }

    static T[] Read<T>(byte[] bytes, JsonNode gltf, int index) where T : struct
    {
        var accessor = gltf["accessors"]![index]!;
        var view = gltf["bufferViews"]![(int)accessor["bufferView"]!]!;
        int start = 28 + BitConverter.ToInt32(bytes, 12) + (int)view["byteOffset"]!;
        return MemoryMarshal.Cast<byte, T>(bytes.AsSpan(start, (int)view["byteLength"]!)).ToArray();
    }
}
