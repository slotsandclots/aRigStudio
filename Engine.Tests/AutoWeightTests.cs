namespace Studio.Tests;

// Automatic weights for the fitted figure (plan M5): shoulders, hips and neck should stretch
// smoothly when they bend instead of creasing or caving in.
public class AutoWeightTests
{
    sealed class Fitted
    {
        public Scene Scene = new() { Model = "Empty" };
        public Rig Rig = new("Empty");
        public Prop Mesh = null!;
        public V[] Rest = [];
        public List<(int a, int b)> Edges = [];
        public Fitted()
        {
            var plan = new Figure();
            Mesh = plan.Create();
            Scene.Props.Add(Mesh);
            Scene.Joints = plan.Skeleton();
            Rig.Update(Scene);
            Mesh.Skin = plan.Bind(Mesh, Rig);
            Rig.Update(Scene);
            Rest = Rig.Posed[Mesh.Id].ToArray();
            var seen = new HashSet<(int, int)>();
            foreach (var f in Mesh.Faces)
                for (int i = 0; i < f.Length; i++)
                {
                    int a = f[i], b = f[(i + 1) % f.Length];
                    // Edges under a millimetre are leftovers of meshing; their stretch says nothing.
                    if (seen.Add((Math.Min(a, b), Math.Max(a, b))) && V.Distance(Rest[a], Rest[b]) > .001f) Edges.Add((a, b));
                }
        }
        // How many edges at least double in length, and the worst stretch, when one joint turns.
        public (int doubled, float worst) Turn(string joint, char axis, float degrees)
        {
            Scene.Values.Clear();
            Scene.Values[$"r/{joint}/{axis}"] = degrees;
            Rig.Update(Scene);
            var posed = Rig.Posed[Mesh.Id];
            var stretch = Edges.Select(e => V.Distance(posed[e.a], posed[e.b]) / V.Distance(Rest[e.a], Rest[e.b])).ToArray();
            return (stretch.Count(s => s > 2), stretch.Max());
        }
        public float Share(int point, string joint) => Mesh.Skin!.Weights[point].ToMix().GetValueOrDefault(Array.IndexOf(Mesh.Skin.Names, joint));
    }

    [Fact]
    public void NeighbouringPointsNeverDisagreeSharplyAboutTheirJoints()
    {
        var f = new Fitted();
        var skin = f.Mesh.Skin!;
        Assert.All(skin.Weights, w => Assert.True(w.Valid(skin.Names.Length)));
        float worst = 0;
        foreach (var (a, b) in f.Edges)
        {
            var one = skin.Weights[a].ToMix(); var two = skin.Weights[b].ToMix();
            float step = one.Keys.Union(two.Keys).Sum(j => Math.Abs(one.GetValueOrDefault(j) - two.GetValueOrDefault(j))) / 2;
            worst = Math.Max(worst, step);
        }
        // Before the weights were evened out, some neighbours followed entirely different joints (a step of 1).
        Assert.True(worst < .45f, "Largest step between neighbours is " + worst);
        // Where regions meet, points now share three or more joints.
        Assert.True(skin.Weights.Count(w => w.ToMix().Count >= 3) > 300);
    }

    [Fact]
    public void ShouldersHipsAndNeckStretchWithoutTearing()
    {
        var f = new Fitted();
        // Numbers in the comments are what the same pose gave before this change.
        var armUp = f.Turn("leftUpperArm", 'z', 80);         // 10 edges doubled, worst 3.0
        Assert.True(armUp.doubled == 0 && armUp.worst < 2, $"Arm up: {armUp}");
        var armDown = f.Turn("leftUpperArm", 'z', -70);      // 7 edges doubled, worst 2.7
        Assert.True(armDown.doubled == 0, $"Arm down: {armDown}");
        var neckTilt = f.Turn("neck", 'z', 30);              // 30 edges doubled, worst 6.6
        Assert.True(neckTilt.doubled == 0, $"Neck tilt: {neckTilt}");
        var neckTurn = f.Turn("neck", 'y', 60);              // worst 13.4
        Assert.True(neckTurn.worst < 4, $"Neck turn: {neckTurn}");
        var legOut = f.Turn("leftUpperLeg", 'z', 60);        // 106 edges doubled
        Assert.True(legOut.doubled < 45, $"Leg out: {legOut}");
        var legUp = f.Turn("leftUpperLeg", 'x', -90);        // 120 edges doubled
        Assert.True(legUp.doubled < 60, $"Leg up: {legUp}");
        // Hinges that were already fine stay fine.
        Assert.Equal(0, f.Turn("leftLowerLeg", 'x', 90).doubled);
        Assert.Equal(0, f.Turn("leftLowerArm", 'y', 90).doubled);
    }

    [Fact]
    public void StraightPartsOfLimbsStayRigidAndSidesDoNotMix()
    {
        var f = new Fitted();
        var skin = f.Mesh.Skin!;
        Assert.True(skin.Weights.Count(w => w.ToMix().Count == 1) > skin.Weights.Count * 2 / 5, "Too few points follow a single joint");
        // Halfway between knee and ankle, and between elbow and wrist.
        float shin = (f.Rig.World["leftLowerLeg"].Translation.Y + f.Rig.World["leftFoot"].Translation.Y) / 2;
        float forearm = (f.Rig.World["leftLowerArm"].Translation.X + f.Rig.World["leftHand"].Translation.X) / 2;
        for (int i = 0; i < f.Rest.Length; i++)
        {
            var v = f.Rest[i];
            var mix = skin.Weights[i].ToMix();
            // A leg never follows the other leg's joints, and an arm never the other arm's.
            string other = v.X > 0 ? "right" : "left";
            if (Math.Abs(v.X) > .03f)
                Assert.DoesNotContain(mix.Keys, j => skin.Names[j].StartsWith(other));
            // The middle of the shin and of the forearm follow one joint alone.
            if (Math.Abs(v.Y - shin) < .02f) Assert.Equal([Array.IndexOf(skin.Names, v.X > 0 ? "leftLowerLeg" : "rightLowerLeg")], mix.Keys);
            if (Math.Abs(Math.Abs(v.X) - forearm) < .02f) Assert.Equal([Array.IndexOf(skin.Names, v.X > 0 ? "leftLowerArm" : "rightLowerArm")], mix.Keys);
        }
    }

    [Fact]
    public void RelaxEvensOutAStepAndLeavesAgreeingPointsAlone()
    {
        // A strip of quads along X, bound to two joints with an abrupt step in the middle.
        var mesh = new Prop();
        for (int i = 0; i <= 10; i++) { mesh.Points.Add(new(i * .1f, 0, 0)); mesh.Points.Add(new(i * .1f, .1f, 0)); }
        for (int i = 0; i < 10; i++) mesh.Faces.Add([2 * i, 2 * i + 2, 2 * i + 3, 2 * i + 1]);
        var skin = new Skin { Names = ["a", "b"], Inverse = [M.Identity, M.Identity] };
        for (int i = 0; i <= 10; i++) { var w = new Influence(i <= 5 ? 0 : 1, i <= 5 ? 0 : 1, 0); skin.Weights.Add(w); skin.Weights.Add(w); }
        mesh.Skin = skin;
        var before = skin.Weights.ToList();
        skin.Relax(mesh, 0);
        Assert.Equal(before, skin.Weights);
        skin.Relax(mesh, 2);
        mesh.Check();
        float B(int column) => skin.Weights[2 * column].ToMix().GetValueOrDefault(1);
        // Far from the step nothing changed; across it the share of joint b now climbs gradually.
        Assert.Equal(before[0], skin.Weights[0]);
        Assert.Equal(before[^1], skin.Weights[^1]);
        Assert.Equal(0, B(2));
        Assert.Equal(1, B(9));
        Assert.True(B(4) > 0 && B(4) < B(5) && B(5) < B(6) && B(6) < B(7) && B(7) < 1, $"{B(4)} {B(5)} {B(6)} {B(7)}");
        foreach (var w in skin.Weights) Assert.Equal(1, w.Shares().Sum(s => s.Weight), .0001f);
        // Both rows of the strip get the same weights.
        for (int i = 0; i <= 10; i++) Assert.Equal(skin.Weights[2 * i], skin.Weights[2 * i + 1]);
        skin.Weights.RemoveAt(0);
        Assert.Throws<InvalidDataException>(() => skin.Relax(mesh, 1));
    }

    [Fact]
    public void RelaxNeverGivesAPointMoreThanFourJoints()
    {
        // A fan: one centre point whose six neighbours each follow a different joint.
        var mesh = new Prop();
        mesh.Points.Add(default);
        for (int i = 0; i < 6; i++) mesh.Points.Add(new(MathF.Cos(i), MathF.Sin(i), 0));
        for (int i = 0; i < 6; i++) mesh.Faces.Add([0, 1 + i, 1 + (i + 1) % 6]);
        var skin = new Skin { Names = ["c", "1", "2", "3", "4", "5", "6"], Inverse = Enumerable.Repeat(M.Identity, 7).ToArray() };
        for (int i = 0; i < 7; i++) skin.Weights.Add(new(i, i, 0));
        mesh.Skin = skin;
        skin.Relax(mesh, 3);
        mesh.Check();
        Assert.All(skin.Weights, w => Assert.True(w.ToMix().Count <= 4 && w.Valid(7) && w.ToMix().Values.All(s => s >= .009f)));
    }
}
