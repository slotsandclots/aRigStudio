namespace Studio.Tests;

[Trait("Category", "Slow")]
public class SkirtFabricTests
{
    [Fact]
    public void LighterClothCatchesMoreWindOnTheSameRig()
    {
        var editor = new Session();
        editor.Run("recipe vesper-studio");
        var scene = editor.Scene;
        var rig = editor.Rig;
        var cloth = rig.Parts.Single(p => p.Name == "outfit_skirt");
        int stride = cloth.Vertices.Length / (SkirtRing.Rows + 1);
        float HemX() => cloth.World.TakeLast(stride).Average(p => p.X);
        float rest = HemX();
        scene.End = 12;
        scene.Wind = new WindField { Direction = V.UnitX, Strength = 2 };
        scene.Key(0);
        scene.Key(scene.End);
        scene.Seek(5);
        string before = scene.Pack();
        Assert.Throws<InvalidOperationException>(() => editor.Run("physics skirt silk"));
        Assert.Equal(before, scene.Pack());

        float Measure(string command)
        {
            editor.Run(command);
            Assert.Equal(5, scene.Playhead);
            Assert.All(scene.PhysicsOwned!, name =>
            {
                Assert.True(SkirtRing.Owns(name));
                foreach (char axis in "xyz")
                {
                    string key = $"r/{name}/{axis}";
                    Assert.Equal(scene.Keys[0][key], scene.Keys[scene.End][key]);
                    Assert.All(scene.Keys.Values, pose => Assert.True(float.IsFinite(pose[key])));
                }
            });
            float offset = Enumerable.Range(0, scene.End).Average(f =>
            {
                scene.Seek(f);
                rig.Update(scene);
                return HemX() - rest;
            });
            scene.Seek(5);
            return offset;
        }

        float regular = Measure("physics skirt");
        string defaultClip = scene.Pack();
        float light = Measure("physics skirt light");
        float stiff = Measure("physics skirt stiff");
        Measure("physics skirt regular");
        Assert.Equal(defaultClip, scene.Pack());
        Assert.True(light > regular && regular > stiff && stiff > 0,
            $"Mean hem movement in metres: light {light}, regular {regular}, stiff {stiff}.");
        editor.Run("undo 4");
        Assert.Equal(before, editor.Scene.Pack());
    }
}
