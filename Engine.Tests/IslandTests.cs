using System.Text.Json;

namespace Studio.Tests;

public class IslandTests
{
    [Theory]
    [InlineData(42, 7, 6)]
    [InlineData(0, 4, 12)]
    [InlineData(9999, 12, 0)]
    public void IslandHasEditableGeometryAndALevelClearing(int seed, int radius, int trees)
    {
        var scene = new Scene { Model = "Empty" };
        var added = IslandBuilder.Add(scene, seed, radius, trees);
        Assert.NotEmpty(added);
        Assert.Equal(scene.Props.Count, added.Count);
        Assert.Equal(added.Count, added.Select(p => p.Id).Distinct().Count());
        var rig = new Rig("Empty");
        rig.Update(scene);
        foreach (var prop in added)
        {
            Assert.Contains(prop, scene.Props);
            Assert.False(string.IsNullOrWhiteSpace(prop.Id));
            Assert.Null(prop.Skin);
            Assert.Matches("^[0-9a-fA-F]{6}$", scene.Colors[prop.Id]);
            prop.Check();
            foreach (var (a, b, c) in Triangles(prop, rig))
            {
                float areaSquared = V.Cross(b - a, c - a).LengthSquared();
                Assert.True(float.IsFinite(areaSquared) && areaSquared > 0, $"Invalid triangle in {prop.Name}");
            }
        }

        var ground = Triangles(added[0], rig).ToArray();
        // Probe the surface itself. The clearing need not have a vertex at its center.
        foreach (float distance in new[] { 0f, .625f, 1.25f })
        for (int i = 0; i < (distance == 0 ? 1 : 16); i++)
        {
            float angle = i * MathF.Tau / 16;
            var point = new V(distance * MathF.Cos(angle), 0, distance * MathF.Sin(angle));
            float top = float.NegativeInfinity;
            foreach (var (a, b, c) in ground)
            {
                float det = V.Cross(b - a, c - a).Y;
                if (MathF.Abs(det) < 1e-9f) continue;
                float u = V.Cross(point - a, c - a).Y / det;
                float v = V.Cross(b - a, point - a).Y / det;
                if (u >= -1e-5f && v >= -1e-5f && u + v <= 1.00001f)
                    top = MathF.Max(top, a.Y + u * (b.Y - a.Y) + v * (c.Y - a.Y));
            }
            Assert.True(MathF.Abs(top) < .0001f, $"Ground at {point} has height {top}");
        }
    }

    static IEnumerable<(V, V, V)> Triangles(Prop prop, Rig rig)
    {
        var points = rig.Posed[prop.Id];
        for (int i = 0; i < prop.Faces.Count; i++)
        {
            var face = prop.Faces[i];
            foreach (var (a, b, c) in Polygon.Triangles(prop, i))
                yield return (points[face[a]], points[face[b]], points[face[c]]);
        }
    }

    [Fact]
    public void SameInputsReproduceTheLayoutWithoutDependingOnObjectIds()
    {
        static string Layout(int seed, int radius, int trees)
        {
            var scene = new Scene { Model = "Empty" };
            var added = IslandBuilder.Add(scene, seed, radius, trees);
            return JsonSerializer.Serialize(added.Select(p => new
            {
                p.Name, p.Points, p.Faces, p.Smooth,
                Placement = scene.Local(p.Id, V.Zero),
                Color = scene.Colors[p.Id]
            }), Scene.Options);
        }

        var original = Layout(42, 7, 6);
        Assert.Equal(original, Layout(42, 7, 6));
        Assert.NotEqual(original, Layout(43, 7, 6));
        Assert.NotEqual(original, Layout(42, 12, 6));
        Assert.NotEqual(original, Layout(42, 7, 0));
    }

    static Scene PosedScene()
    {
        var cube = Prop.Primitive("Cube");
        var scene = new Scene { Model = "Mira", Props = [cube] };
        scene.Colors[cube.Id] = "1256AB";
        scene.Colors["hair"] = "643C77";
        scene.Values[$"t/{cube.Id}/x"] = 2;
        scene.Key(0);
        scene.Values["r/rightUpperArm/z"] = -60;
        scene.Key(24);
        scene.Seek(12);
        return scene;
    }

    [Theory]
    [InlineData(-1, 7, 6)]
    [InlineData(10000, 7, 6)]
    [InlineData(42, 3, 6)]
    [InlineData(42, 13, 6)]
    [InlineData(42, 7, -1)]
    [InlineData(42, 7, 13)]
    public void InvalidInputsLeaveTheEntireSceneUntouched(int seed, int radius, int trees)
    {
        var scene = PosedScene();
        string before = scene.Pack();
        Assert.Throws<ArgumentOutOfRangeException>(() => IslandBuilder.Add(scene, seed, radius, trees));
        Assert.Equal(before, scene.Pack());
    }

    [Fact]
    public void IslandKeepsExistingPropsCharacterAndAnimationThroughSaveAndExport()
    {
        var scene = PosedScene();
        var cube = scene.Props.Single();
        var keys = JsonSerializer.Serialize(scene.Keys);
        var added = IslandBuilder.Add(scene, 42, 7, 6);
        Assert.NotEmpty(added);
        Assert.Contains(cube, scene.Props);
        Assert.DoesNotContain(cube, added);
        Assert.Equal(scene.Props.Count - 1, added.Count);
        Assert.Equal(scene.Props.Count, scene.Props.Select(p => p.Id).Distinct().Count());
        foreach (var prop in added) Assert.Contains(prop, scene.Props);

        string file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".arig");
        Scene read;
        try
        {
            scene.Save(file);
            read = Scene.Read(File.ReadAllText(file));
        }
        finally { File.Delete(file); }

        Assert.Equal("Mira", read.Model);
        Assert.Equal("643C77", read.Colors["hair"]);
        Assert.Equal("1256AB", read.Colors[cube.Id]);
        Assert.Equal(2f, read.Move(cube.Id).X);
        Assert.Equal(keys, JsonSerializer.Serialize(read.Keys));
        Assert.Equal(12, read.Playhead);
        Assert.Equal(-30f, read.Get("r/rightUpperArm/z"));
        Assert.Equal(scene.Pack(), read.Pack());

        var rig = new Rig(read.Model);
        rig.Update(read);
        var gltf = Mesh.GltfJson(Export.Glb(read, rig));
        Assert.NotEmpty(gltf["skins"]!.AsArray());
        Assert.NotEmpty(gltf["animations"]!.AsArray());
        var meshes = gltf["meshes"]!.AsArray();
        var exported = gltf["nodes"]!.AsArray()
            .Where(n => n?["mesh"] != null && n["skin"] == null)
            .Select(n => meshes[n!["mesh"]!.GetValue<int>()]!)
            .Where(m => m["primitives"]!.AsArray().Count > 0)
            .Select(m => m["name"]?.ToString()).ToArray();
        foreach (var group in read.Props.GroupBy(p => p.Name))
            Assert.True(exported.Count(name => name == group.Key) >= group.Count(), $"Missing exported mesh for {group.Key}");
    }
}
