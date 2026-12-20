namespace Studio.Tests;

public class ExportTests
{
    [Fact]
    public void ShapesExportKeepsPlacement()
    {
        var scene = new Scene { Model = "Empty" };
        foreach (string shape in new[] { "Cube", "Cylinder", "Cone", "Plane", "Sphere" })
        {
            var p = Prop.Primitive(shape);
            scene.Props.Add(p);
            scene.Values["t/" + p.Id + "/x"] = scene.Props.Count * .45f;
        }
        var rig = new Rig("Empty");
        rig.Update(scene);
        var gltf = Mesh.GltfJson(Export.Glb(scene, rig));
        Assert.Equal("2.0", gltf["asset"]!["version"]!.ToString());
        foreach (var p in scene.Props)
        {
            var node = gltf["nodes"]!.AsArray().First(n => n!["name"]!.ToString() == p.Name)!;
            Assert.Equal(scene.Move(p.Id).X, node["translation"]![0]!.GetValue<float>(), .0001f);
        }
    }

    [Theory]
    [InlineData("Mira"), InlineData("Nova"), InlineData("Aria"), InlineData("Wren")]
    public void AnimatedCharacterExportsValidGlb(string model)
    {
        var scene = new Scene { Model = model };
        scene.Key(0);
        scene.Values["r/rightUpperArm/z"] = -60; scene.Key(24);
        var rig = new Rig(model);
        rig.Update(scene);
        var gltf = Mesh.GltfJson(Export.Glb(scene, rig));
        Assert.NotEmpty(gltf["meshes"]!.AsArray());
        Assert.NotEmpty(gltf["skins"]!.AsArray());
        Assert.NotEmpty(gltf["animations"]!.AsArray());
    }
}
