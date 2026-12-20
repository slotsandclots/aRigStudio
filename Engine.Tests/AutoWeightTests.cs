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
        public Figure Plan;
        public Fitted(Figure? figure = null)
        {
            var plan = Plan = figure ?? new Figure();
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
    public void ShouldersHipsAndNeckStretchLessThanBefore()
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
        Assert.True(legOut.doubled < 70 && legOut.worst < 3, $"Leg out: {legOut}");
        var legUp = f.Turn("leftUpperLeg", 'x', -90);        // 120 edges doubled, worst 3.75
        Assert.True(legUp.doubled < 90 && legUp.worst < 3, $"Leg up: {legUp}");
        // The pose the in-app check uses, on every edge however short: nothing triples.
        f.Turn("leftUpperLeg", 'x', 45);
        var posed = f.Rig.Posed[f.Mesh.Id];
        foreach (var face in f.Mesh.Faces)
            for (int i = 0; i < face.Length; i++)
            {
                int a = face[i], b = face[(i + 1) % face.Length];
                Assert.True(V.Distance(posed[a], posed[b]) <= 3 * V.Distance(f.Rest[a], f.Rest[b]));
            }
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
            if (Math.Abs(v.X) > .05f)
                Assert.DoesNotContain(mix.Keys, j => skin.Names[j].StartsWith(other));
            // Elbows, knees, wrists and ankles keep their simple two-joint blends.
            if (Math.Abs(v.X) > (f.Plan.Span + .15f) * f.Plan.Scale || v.Y < .6f * f.Plan.Hip * f.Plan.Scale) Assert.True(mix.Count <= 2);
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

    [Theory]
    [InlineData(1f, 1f, 1f), InlineData(.8f, .8f, 1f), InlineData(1.2f, 1.2f, 1f), InlineData(.8f, 1.2f, .86f), InlineData(1.2f, .8f, 1.15f)]
    public void OtherProportionsBendCleanlyAndStayMirrored(float hips, float thighs, float shoulders)
    {
        var f = new Fitted(new Figure(Shoulders: shoulders) with { Hips = hips, Thighs = thighs, Waist = thighs, Chest = hips, Arms = thighs });
        var skin = f.Mesh.Skin!;
        // Left and right are mirror images: a point and its partner across the body share their
        // joints in the same proportions, with left and right swapped.
        var pairs = f.Mesh.Pairs();
        string Mirror(string joint) => joint.StartsWith("left") ? "right" + joint[4..] : joint.StartsWith("right") ? "left" + joint[5..] : joint;
        for (int i = 0; i < pairs.Length; i++)
        {
            if (pairs[i] < 0) continue;
            var mine = skin.Weights[i].ToMix().ToDictionary(x => Mirror(skin.Names[x.Key]), x => x.Value);
            var theirs = skin.Weights[pairs[i]].ToMix().ToDictionary(x => skin.Names[x.Key], x => x.Value);
            foreach (string joint in mine.Keys.Union(theirs.Keys))
                Assert.True(Math.Abs(mine.GetValueOrDefault(joint) - theirs.GetValueOrDefault(joint)) < .011f, $"{joint} differs between the two sides at {f.Rest[i]}");
        }
        for (int i = 0; i < f.Rest.Length; i++)
            if (Math.Abs(f.Rest[i].X) > .05f)
                Assert.DoesNotContain(skin.Weights[i].ToMix().Keys, j => skin.Names[j].StartsWith(f.Rest[i].X > 0 ? "right" : "left"));
        // Guards against going backwards, not proof of a perfect bend: narrow shoulders with a
        // heavy build stretched ten times over at the arm before the weights were evened out.
        var arm = f.Turn("leftUpperArm", 'z', 80);
        Assert.True(arm.doubled <= 10 && arm.worst < 3.5f, $"Arm up: {arm}");
        Assert.True(f.Turn("neck", 'z', 30).doubled <= 2);
        var leg = f.Turn("leftUpperLeg", 'x', -90);
        Assert.True(leg.worst < 4, $"Leg forward: {leg}");
    }

    [Fact]
    public void BendingKeepsMostOfTheBodysVolume()
    {
        var f = new Fitted();
        double Volume(IReadOnlyList<V> at)
        {
            double sum = 0;
            foreach (var face in f.Mesh.Faces)
                for (int j = 2; j < face.Length; j++) sum += V.Dot(at[face[0]], V.Cross(at[face[j - 1]], at[face[j]])) / 6.0;
            return sum;
        }
        double rest = Volume(f.Rest);
        double Lost(string joint, char axis, float degrees)
        {
            f.Turn(joint, axis, degrees);
            return (rest - Volume(f.Rig.Posed[f.Mesh.Id])) / rest * 100;
        }
        // Smoother blends thin a joint a little when it bends; these bounds stop that going far.
        // Before this change the same poses lost 0.92, 0.20, 0.36 and 0.38 percent of the body.
        Assert.True(Lost("leftUpperLeg", 'x', -90) < 1.6, "Leg forward loses too much volume");
        Assert.True(Lost("leftUpperArm", 'z', 80) < .3, "Arm up loses too much volume");
        Assert.True(Lost("neck", 'y', 60) < .8, "Neck turn loses too much volume");
        Assert.True(Lost("leftLowerLeg", 'x', 90) < .4, "Knee loses too much volume");
    }

    [Fact]
    public void SmoothingASmallOrFineMeshDoesNotFlattenItsWeights()
    {
        // A two-centimetre ball: nearly every edge is shorter than half a millimetre.
        var mesh = Prop.Primitive("Sphere");
        mesh.Subdivide(); mesh.Subdivide();
        mesh.Points = mesh.Points.Select(v => v * .02f / .18f).ToList();
        var skin = new Skin { Names = ["low", "high"], Inverse = [M.Identity, M.Identity] };
        float top = mesh.Points.Max(v => v.Y);
        foreach (var v in mesh.Points) skin.Weights.Add(new(0, 1, Math.Clamp(.5f + v.Y / top * .25f, 0, 1)));
        mesh.Skin = skin;
        var before = skin.Weights.Select(w => w.Blend).ToArray();
        skin.Relax(mesh, 0);
        Assert.Equal(before, skin.Weights.Select(w => w.ToMix().GetValueOrDefault(1)));
        skin.Relax(mesh, 2);
        mesh.Check();
        var after = skin.Weights.Select(w => w.ToMix().GetValueOrDefault(1)).ToArray();
        // The gradient from bottom to top is still there.
        Assert.True(after.Max() - after.Min() > .4f, $"Weights now span only {after.Min()} to {after.Max()}");
        for (int i = 0; i < after.Length; i++) Assert.True(Math.Abs(after[i] - before[i]) < .05f);
    }

    [Fact]
    public void SmoothingOnlyRewritesThePointsItTouchesAndRespectsItsLimits()
    {
        var mesh = Prop.Primitive("Plane");
        mesh.Subdivide(); mesh.Subdivide();
        var skin = new Skin { Names = ["a", "b", "c"], Inverse = [M.Identity, M.Identity, M.Identity] };
        // Every point agrees with its neighbours, with a hand-set half-percent share on a third joint.
        foreach (var _ in mesh.Points) skin.Weights.Add(new(1, 0, .6f, 2, .005f));
        mesh.Skin = skin;
        var before = skin.Weights.ToList();
        skin.Relax(mesh, 5);
        Assert.Equal(before, skin.Weights);
        // A masked point keeps its weight even next to a different neighbour.
        skin.Weights[0] = new(2, 2, 0);
        skin.Relax(mesh, 3, only: i => i != 0);
        Assert.Equal(new Influence(2, 2, 0), skin.Weights[0]);
        Assert.Contains(skin.Weights.Skip(1), w => w.ToMix().GetValueOrDefault(2) > .05f);
        // Out-of-range strengths are pulled back into range instead of producing nonsense.
        skin.Relax(mesh, 1, 7);
        skin.Relax(mesh, 1, -3);
        skin.Relax(mesh, 1, float.NaN);
        skin.Relax(mesh, -4);
        mesh.Check();
    }
}
