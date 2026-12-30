namespace Studio.Tests;

[Trait("Category", "Slow")]
public class HairSweepTests
{
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void ForearmCanSwingBehindAForwardElbow(int joints)
    {
        var rig = new Rig("Empty");
        rig.Base.AddRange([new("chest", "", V.UnitY), new("leftUpperArm", "chest", new(.16f, 0, 0)),
            new("leftLowerArm", "leftUpperArm", new(0, -.2f, .04f)), new("lock0", "chest", new(.16f, 0, -.14f))]);
        for (int i = 1; i < joints; i++) rig.Base.Add(new($"lock{i}", $"lock{i - 1}", new(0, -.075f, 0)));
        rig.Springs.Add(new() { Name = "loose hair", Bones = Enumerable.Range(0, joints).Select(i => $"lock{i}").ToArray() });
        rig.Colliders.Add(new() { Bone = "leftLowerArm", Tail = new V(0, -.2f, 0), Radius = .035f });
        rig.Parts.Add(new Surface
        {
            Name = "hair", Indices = [0, 1, 2],
            Vertices = [new(.16f, .8f, -.14f), new(.17f, .8f, -.14f), new(.16f, .79f, -.14f)],
            Normals = [V.UnitZ, V.UnitZ, V.UnitZ],
            Bones = [5, 0, 0, 0, 5, 0, 0, 0, 5, 0, 0, 0], Weights = [1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0]
        });
        rig.InitProceduralShares();
        var scene = new Scene { Model = "Empty", End = 12 };
        scene.Key(0);
        scene.Values["r/leftLowerArm/x"] = 90;
        scene.Key(12);
        SpringSolver.BakeHair(scene, rig);
        Assert.InRange(Math.Abs(scene.Keys[0]["r/lock0/x"]), 0, .01f);
        scene.Seek(12);
        rig.Update(scene);
        Assert.All(rig.Parts.Single().World, p => Assert.True(p.Z < -.235f));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(180)]
    public void RunningClearsBothArmsWithoutSnapping(float facing)
    {
        var session = new Session();
        session.Run("recipe celeste-studio");
        session.Run("shape-body bend-support 1 twist-support 1 joint-volume 1");
        session.Run("motion-check");
        var (scene, rig) = (session.Scene, session.Rig);
        var back = rig.Springs.Where(c => c.Name.StartsWith("hair_") && !c.Name.StartsWith("hair_side")).ToArray();
        foreach (var key in scene.Keys.Values) key["r/root/y"] = facing;
        // Regular flow replaces hand poses. Its first pass must do the same
        // clearance work as every later pass, even with a hand-keyed joint.
        if (facing == 0) scene.Keys[56][$"r/{back.First().Bones[1]}/x"] = -12;
        scene.Seek(0);
        session.Run("physics hair flow");

        var bones = back.SelectMany(c => c.Bones).ToHashSet();
        var hair = rig.Parts.Single(p => p.Name == "hair");
        var points = hair.Indices.Distinct().Where(i =>
        {
            int main = Enumerable.Range(4 * i, 4).MaxBy(k => hair.Weights[k]);
            return bones.Contains(rig.Base[hair.Bones[main]].Name);
        }).ToArray();
        var arms = SpringSolver.AllColliders(scene, rig).Where(c => c.IsCapsule && c.Bone.EndsWith("Arm")).ToArray();
        Assert.NotEmpty(points);
        Assert.Equal(4, arms.Length);
        var tracks = scene.Tracks();
        if (facing == 0)
        {
            var rotations = tracks.Where(k => k.StartsWith("r/hair_")).ToArray();
            float[] Read() => scene.Keys.Values.SelectMany(key => rotations.Select(k => key[k])).ToArray();
            var first = Read();
            session.Run("physics hair flow");
            Assert.Equal(first, Read());
        }
        var last = new Dictionary<string, V>();
        // Include both transitions. Direct pushes against the arms can fling
        // the ends by 19 cm in one frame even when a single pose looks clear.
        for (int frame = 32; frame <= 96; frame++)
        {
            scene.Seek(frame, tracks);
            rig.Update(scene);
            foreach (var chain in back)
            {
                V tip = rig.World[chain.Bones[^1]].Translation;
                if (last.TryGetValue(chain.Name, out var before))
                    Assert.True(V.Distance(tip, before) < .09f, $"{chain.Name} jumped at {frame}");
                last[chain.Name] = tip;
            }
            foreach (var c in arms)
            {
                var w = rig.World[c.Bone];
                V a = V.Transform(c.Offset, w), span = V.Transform(c.Tail!.Value, w) - a;
                float nearest = float.MaxValue;
                foreach (int i in points)
                {
                    V d = hair.World[i] - a;
                    float t = Math.Clamp(V.Dot(d, span) / span.LengthSquared(), 0, 1);
                    nearest = Math.Min(nearest, (d - span * t).LengthSquared());
                }
                // Allow 2 mm inside the padded arm, well below the 42 mm failure.
                Assert.True(c.Radius - MathF.Sqrt(nearest) < .002f, $"{c.Bone} crossed the hair at {frame}");
            }
        }
    }
}
