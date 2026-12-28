using System.Text.Json;

namespace Studio.Tests;

public class PhysicsUpgradesTests
{
    static float ClosestDistToSegment(V p, V a, V b)
    {
        V ab = b - a;
        float lenSq = ab.LengthSquared();
        if (lenSq < 1e-10f) return V.Distance(p, a);
        float t = Math.Clamp(V.Dot(p - a, ab) / lenSq, 0f, 1f);
        return V.Distance(p, a + ab * t);
    }

    static float RotationAngleDeg(Quaternion q) =>
        2f * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Normalize(q).W), 0f, 1f)) * (180f / MathF.PI);

    [Fact]
    public void CapsuleColliderClearsMidpointAndTipInSolveStaticWhereEndpointSphereFails()
    {
        static (Rig rig, Scene scene) MakeRig()
        {
            var rig = new Rig("Empty") { Procedural = true };
            rig.Base.AddRange([
                new("root", "", new(0f, 1.0f, 0f)),
                new("tail_0", "root", new(0f, 0f, -0.05f)),
                new("tail_1", "tail_0", new(0f, -0.24f, 0f))
            ]);
            rig.Springs.Add(new SpringChain
            {
                Name = "tail",
                Bones = ["tail_0"],
                Stiffness = 0.30f,
                Drag = 0.35f,
                Gravity = 0.20f,
                Radius = 0.02f,
                MaxAngle = 60f
            });
            rig.InitProceduralShares();
            return (rig, new Scene { Model = "Empty" });
        }

        // Horizontal bar at Y = 0.86, Z = -0.05 spanning X = -0.30 .. +0.30 (crosses tail_0 mid-segment at Y = 0.868).
        V capA = new(-0.30f, -0.14f, -0.05f);
        V capB = new(0.30f, -0.14f, -0.05f);
        const float colR = 0.06f;
        const float minDist = colR + 0.02f;

        // 1. Isolated endpoint sphere misses the midpoint completely.
        var (sphereRig, sphereScene) = MakeRig();
        sphereRig.Colliders.Add(new SpringCollider { Bone = "root", Offset = capA, Radius = colR });
        SpringSolver.SolveStatic(sphereScene, sphereRig, settleSteps: 28);
        V sphereHead = sphereRig.World["tail_0"].Translation;
        V sphereTip = sphereRig.World["tail_1"].Translation;
        V sphereMid = V.Lerp(sphereHead, sphereTip, 0.55f);
        V worldA = V.Transform(capA, sphereRig.World["root"]);
        V worldB = V.Transform(capB, sphereRig.World["root"]);
        Assert.True(ClosestDistToSegment(sphereMid, worldA, worldB) < 0.02f,
            "Isolated endpoint sphere should fail to protect the capsule midpoint.");

        // 2. True capsule pushes tail_0 mid-segment cleanly outside the bar midpoint.
        var (capRig, capScene) = MakeRig();
        capRig.Colliders.Add(new SpringCollider { Bone = "root", Offset = capA, Tail = capB, Radius = colR });
        SpringSolver.SolveStatic(capScene, capRig, settleSteps: 32);
        V capHead = capRig.World["tail_0"].Translation;
        V capTip = capRig.World["tail_1"].Translation;
        V capMid = V.Lerp(capHead, capTip, 0.55f);
        float midClear = ClosestDistToSegment(capMid, worldA, worldB);
        Assert.True(midClear >= minDist - 0.005f,
            $"Capsule mid-segment push-out failed: dist={midClear:0.000} < {minDist:0.000}");
        Assert.True(RotationAngleDeg(capScene.Rotation("tail_0")) > 15f);

        // 3. True capsule also pushes tip cleanly outside when bar crosses the tip (Y = 0.76).
        var (tipRig, tipScene) = MakeRig();
        V tipA = new(-0.30f, -0.24f, -0.05f);
        V tipB = new(0.30f, -0.24f, -0.05f);
        tipRig.Colliders.Add(new SpringCollider { Bone = "root", Offset = tipA, Tail = tipB, Radius = colR });
        SpringSolver.SolveStatic(tipScene, tipRig, settleSteps: 32);
        float tipClear = ClosestDistToSegment(
            tipRig.World["tail_1"].Translation,
            V.Transform(tipA, tipRig.World["root"]),
            V.Transform(tipB, tipRig.World["root"]));
        Assert.True(tipClear >= minDist - 0.005f,
            $"Capsule tip push-out failed: dist={tipClear:0.000} < {minDist:0.000}");

        // 4. AllColliders deduplication preserves distinct capsules sharing bone & offset with different tails.
        capRig.Colliders.Add(new SpringCollider { Bone = "root", Offset = capA, Tail = new(0.30f, -0.20f, -0.05f), Radius = colR });
        capRig.Colliders.Add(new SpringCollider { Bone = "root", Offset = capA, Tail = capB, Radius = colR }); // exact duplicate
        Assert.Equal(2, SpringSolver.AllColliders(capScene, capRig).Count);
    }

    [Fact]
    public void CapsuleColliderClearsMidpointInBakeToScene()
    {
        static (Rig rig, Scene scene) MakeAnimatedRig(bool useCapsule)
        {
            var rig = new Rig("Empty") { Procedural = true };
            rig.Base.AddRange([
                new("root", "", new(0f, 1.0f, 0f)),
                new("bar", "root", V.Zero),
                new("tail_0", "root", V.Zero),
                new("tail_1", "tail_0", new(0f, -0.22f, 0f))
            ]);
            rig.Springs.Add(new SpringChain
            {
                Name = "tail",
                Bones = ["tail_0"],
                Stiffness = 0.35f,
                Drag = 0.35f,
                Gravity = 0.30f,
                Radius = 0.02f,
                MaxAngle = 55f
            });
            rig.Colliders.Add(new SpringCollider
            {
                Bone = "bar",
                Offset = new(-0.30f, -0.14f, -0.12f),
                Tail = useCapsule ? new V(0.30f, -0.14f, -0.12f) : null,
                Radius = 0.055f
            });
            rig.InitProceduralShares();

            var scene = new Scene { Model = "Empty", End = 24 };
            scene.Key(0);
            scene.Values["t/bar/z"] = 0.10f;
            scene.Key(12);
            scene.Values["t/bar/z"] = 0f;
            scene.Key(24);
            return (rig, scene);
        }

        var (sphereRig, sphereScene) = MakeAnimatedRig(useCapsule: false);
        SpringSolver.BakeToScene(sphereScene, sphereRig, warmupFrames: 4);
        sphereScene.Seek(12);
        float sphereAngle = RotationAngleDeg(sphereScene.Rotation("tail_0"));
        Assert.True(sphereAngle < 1f, $"Endpoint sphere should not hit strand midpoint, got {sphereAngle:0.2} deg");

        var (capRig, capScene) = MakeAnimatedRig(useCapsule: true);
        SpringSolver.BakeToScene(capScene, capRig, warmupFrames: 4);
        capScene.Seek(12);
        capRig.Update(capScene);
        float capAngle = RotationAngleDeg(capScene.Rotation("tail_0"));
        Assert.True(capAngle > 10f, $"Expected capsule midpoint sweep to deflect strand, got {capAngle:0.2} deg");

        V head = capRig.World["tail_0"].Translation;
        V tip = capRig.World["tail_1"].Translation;
        V checkPt = V.Lerp(head, tip, 0.67f);
        V worldA = V.Transform(new(-0.30f, -0.14f, -0.12f), capRig.World["bar"]);
        V worldB = V.Transform(new(0.30f, -0.14f, -0.12f), capRig.World["bar"]);
        float dist = ClosestDistToSegment(checkPt, worldA, worldB);
        Assert.True(dist >= 0.065f, $"Strand failed to clear sweeping capsule midpoint: dist={dist:0.000}");
    }

    [Fact]
    public void PopulateAndDefaultCollidersEmitAnatomicalCapsulesAndSideHairSkipsArms()
    {
        var rig = CharacterBuilder.BuildByName("vesper");

        SpringCollider ByBone(IEnumerable<SpringCollider> list, string bone) =>
            Assert.Single(list, c => c.Bone == bone);

        Assert.False(ByBone(rig.Colliders, "head").IsCapsule);
        Assert.False(ByBone(rig.Colliders, "hips").IsCapsule);
        foreach (string bone in new[]
        {
            "chest", "leftUpperLeg", "rightUpperLeg", "leftLowerLeg", "rightLowerLeg",
            "leftUpperArm", "rightUpperArm", "leftLowerArm", "rightLowerArm"
        })
        {
            Assert.True(ByBone(rig.Colliders, bone).IsCapsule, $"Expected {bone} collider to be a capsule.");
        }

        var defaults = SpringSolver.BuildDefaultColliders(rig);
        foreach (string bone in new[]
        {
            "leftUpperLeg", "rightUpperLeg", "leftLowerLeg", "rightLowerLeg",
            "leftUpperArm", "rightUpperArm", "leftLowerArm", "rightLowerArm"
        })
        {
            Assert.True(ByBone(defaults, bone).IsCapsule, $"Expected default {bone} collider to be a capsule.");
        }

        // Verify hair_side* skips arm capsules in BakeToScene so raised hands never snag face-framing locks.
        var sideRig = new Rig("Empty") { Procedural = true };
        sideRig.Base.AddRange([
            new("root", "", new(0f, 1.0f, 0f)),
            new("leftLowerArm", "root", V.Zero),
            new("hair_side_l_0", "root", V.Zero),
            new("hair_side_l_1", "hair_side_l_0", new(0f, -0.20f, 0f))
        ]);
        sideRig.Springs.Add(new SpringChain
        {
            Name = "hair_side_l",
            Bones = ["hair_side_l_0"],
            Stiffness = 0.45f,
            Drag = 0.40f,
            Gravity = 0.40f,
            Radius = 0.015f,
            MaxAngle = 30f
        });
        sideRig.Colliders.Add(new SpringCollider
        {
            Bone = "leftLowerArm",
            Offset = new(-0.20f, -0.12f, -0.10f),
            Tail = new(0.20f, -0.12f, -0.10f),
            Radius = 0.045f
        });
        sideRig.InitProceduralShares();

        var sideScene = new Scene { Model = "Empty", End = 16 };
        sideScene.Key(0);
        sideScene.Values["t/leftLowerArm/z"] = 0.10f;
        sideScene.Key(8);
        sideScene.Values["t/leftLowerArm/z"] = 0f;
        sideScene.Key(16);
        SpringSolver.BakeToScene(sideScene, sideRig, warmupFrames: 4);
        sideScene.Seek(8);
        Assert.True(RotationAngleDeg(sideScene.Rotation("hair_side_l_0")) < 0.5f,
            "Face-framing hair_side* should ignore arm capsules.");
    }

    [Fact]
    public void WindFieldEvaluationIsDeterministicAndPeriodicForLoops()
    {
        var zero = new WindField { Direction = V.UnitX, Strength = 0f };
        Assert.Equal(V.Zero, zero.Evaluate(new(0.2f, 1.1f, -0.1f), 0.5f));

        var noDir = new WindField { Direction = V.Zero, Strength = 2.0f };
        Assert.Equal(V.Zero, noDir.Evaluate(new(0.2f, 1.1f, -0.1f), 0.5f));

        var wind = new WindField
        {
            Direction = new(1f, 0.15f, -0.3f),
            Strength = 2.0f,
            Gust = 0.6f,
            GustHz = 0.7f,
            Turbulence = 0.5f,
            Scale = 2.0f
        };

        V p1 = new(0.15f, 1.25f, -0.10f);
        V p2 = new(-0.25f, 0.85f, 0.20f);
        V fA = wind.Evaluate(p1, 0.37f);
        V fB = wind.Evaluate(p1, 0.37f);
        Assert.Equal(fA, fB);
        Assert.True(fA.Length() > 0.2f);
        Assert.NotEqual(fA, wind.Evaluate(p2, 0.37f));

        const float period = 1.5f;
        V loop0 = wind.Evaluate(p1, 0.25f, period);
        V loopPlus = wind.Evaluate(p1, 0.25f + period, period);
        V loopMinus = wind.Evaluate(p1, 0.25f - 2f * period, period);
        Assert.True(V.Distance(loop0, loopPlus) < 1e-5f, $"Loop +T mismatch: {loop0} vs {loopPlus}");
        Assert.True(V.Distance(loop0, loopMinus) < 1e-5f, $"Loop -2T mismatch: {loop0} vs {loopMinus}");
    }

    [Fact]
    public void WindDeflectsChainsInSolveStaticAndGustsAnimateAndLoopInBakeToScene()
    {
        static (Rig rig, Scene scene) MakeHairRig()
        {
            var rig = new Rig("Empty") { Procedural = true };
            rig.Base.AddRange([
                new("head", "", new(0f, 1.5f, 0f)),
                new("hair_0", "head", new(0f, -0.05f, -0.05f)),
                new("hair_1", "hair_0", new(0f, -0.14f, 0f)),
                new("hair_2", "hair_1", new(0f, -0.14f, 0f)),
                new("hair_tip", "hair_2", new(0f, -0.14f, 0f))
            ]);
            rig.Springs.Add(new SpringChain
            {
                Name = "hair_back",
                Bones = ["hair_0", "hair_1", "hair_2"],
                Stiffness = 0.45f,
                Drag = 0.35f,
                Gravity = 0.40f,
                Radius = 0.018f,
                MaxAngle = 35f
            });
            rig.InitProceduralShares();
            return (rig, new Scene { Model = "Empty" });
        }

        // 1. Static wind deflection in SolveStatic (+X vs neutral vs -X).
        var (rig, scene) = MakeHairRig();
        SpringSolver.SolveStatic(scene, rig, settleSteps: 30);
        float neutralX = rig.World["hair_tip"].Translation.X;
        Assert.InRange(neutralX, -0.005f, 0.005f);

        scene.Wind = new WindField { Direction = V.UnitX, Strength = 1.6f };
        SpringSolver.SolveStatic(scene, rig, settleSteps: 30);
        float posWindX = rig.World["hair_tip"].Translation.X;
        Assert.True(posWindX > 0.02f, $"Expected +X static wind deflection, got {posWindX:0.000}");

        scene.Wind = new WindField { Direction = -V.UnitX, Strength = 1.6f };
        SpringSolver.SolveStatic(scene, rig, settleSteps: 30);
        float negWindX = rig.World["hair_tip"].Translation.X;
        Assert.True(negWindX < -0.02f, $"Expected -X static wind deflection, got {negWindX:0.000}");

        // 2. Animated gusting wind in BakeToScene with clean loop closure.
        var (animRig, animScene) = MakeHairRig();
        animScene.End = 48;
        animScene.Wind = new WindField
        {
            Direction = V.UnitX,
            Strength = 1.0f,
            Gust = 0.75f,
            GustHz = 1.0f,
            Turbulence = 0.30f
        };
        animScene.Key(0);
        animScene.Key(48);
        SpringSolver.BakeToScene(animScene, animRig, warmupFrames: 6);

        float[] tipAngles = Enumerable.Range(0, animScene.End + 1)
            .Select(f => animScene.Keys[f]["r/hair_2/z"])
            .ToArray();
        Assert.True(tipAngles.Max() - tipAngles.Min() > 1.0f,
            $"Expected gust modulation over clip, range was {tipAngles.Min():0.2}..{tipAngles.Max():0.2}");

        foreach (string b in new[] { "hair_0", "hair_1", "hair_2" })
            foreach (char axis in "xyz")
            {
                string key = $"r/{b}/{axis}";
                Assert.Equal(animScene.Keys[0][key], animScene.Keys[animScene.End][key]);
                Assert.True(float.IsFinite(animScene.Keys[0][key]));
            }

        animScene.Seek(12);
        animRig.Update(animScene);
        Assert.True(animRig.World["hair_tip"].Translation.X > 0.02f,
            "Expected animated hair tip to billow in +X wind direction.");
    }

    [Fact]
    public void SkirtMotionWindBillowsHemAndClosesLoop()
    {
        var rig = CharacterBuilder.BuildByName("vesper");
        var scene = new Scene { Model = "Empty", Recipe = "vesper", End = 24 };
        scene.Key(0);
        scene.Key(24);
        rig.Update(scene);

        var skirt = rig.Parts.Single(p => p.Name == "outfit_skirt");
        int hemStart = skirt.Vertices.Length / (SkirtRing.Rows + 1) * SkirtRing.Rows;
        float RestHemX() => Enumerable.Range(hemStart, skirt.Vertices.Length - hemStart).Average(i => skirt.World[i].X);
        float restHemX = RestHemX();

        scene.Wind = new WindField
        {
            Direction = V.UnitX,
            Strength = 2.0f,
            Gust = 0.50f,
            GustHz = 1.0f,
            Turbulence = 0.25f
        };
        SkirtMotion.Bake(scene, rig);

        var skirtTracks = rig.Base.Where(b => SkirtRing.Owns(b.Name))
            .SelectMany(b => "xyz".Select(a => $"r/{b.Name}/{a}"))
            .ToArray();
        Assert.All(skirtTracks, t => Assert.Equal(scene.Keys[0][t], scene.Keys[24][t]));
        Assert.All(scene.Keys.Values.SelectMany(k => k.Values), v => Assert.True(float.IsFinite(v)));

        float maxHemShift = Enumerable.Range(0, 24).Max(f =>
        {
            scene.Seek(f);
            rig.Update(scene);
            return RestHemX() - restHemX;
        });
        Assert.True(maxHemShift > 0.015f, $"Expected skirt hem to billow in +X wind, shift={maxHemShift:0.000}");
    }

    [Fact]
    public void CapeMotionForwardsWindPayloadWhenActiveAndOmitsWhenAbsent()
    {
        static string FakeCloth(int count)
        {
            var frames = Enumerable.Range(0, count).Select(i => Enumerable.Range(0, 117).Select(j =>
                new[] { (j % 9 - 4) * .05f, -(j / 9) * .05f, -(j / 9) * (.01f + .001f * (i % 16)) }));
            return JsonSerializer.Serialize(new { frames });
        }

        // 1. Null wind -> wind is null in request JSON.
        var noWindScene = new Scene { End = 4 };
        var rig = new Rig("Empty") { Base = [new Joint("chest", "", V.UnitY)] };
        rig.InitProceduralShares();
        JsonNode? noWindReq = null;
        CapeMotion.Bake(noWindScene, rig, req => { noWindReq = JsonNode.Parse(req); return FakeCloth(5); });
        Assert.Null(noWindReq!["wind"]);

        // 2. Active wind -> direction, strength, gust, turbulence forwarded cleanly.
        var windScene = new Scene
        {
            End = 4,
            Wind = new WindField
            {
                Direction = new(0.6f, 0.2f, -0.8f),
                Strength = 2.5f,
                Gust = 0.4f,
                Turbulence = 0.35f
            }
        };
        JsonNode? windReq = null;
        CapeMotion.Bake(windScene, rig, req => { windReq = JsonNode.Parse(req); return FakeCloth(5); });
        var wNode = windReq!["wind"];
        Assert.NotNull(wNode);
        var dir = wNode!["direction"]!.AsArray().Select(n => (float)n!).ToArray();
        Assert.Equal([0.6f, 0.2f, -0.8f], dir);
        Assert.Equal(2.5f, (float)wNode["strength"]!, 4);
        Assert.Equal(0.4f, (float)wNode["gust"]!, 4);
        Assert.Equal(0.35f, (float)wNode["turbulence"]!, 4);
    }

    [Fact]
    public void TailCapeWingCurvatureFloorClearanceAndSoftBodyBustAntiCollapse()
    {
        // 1. Progressive stiffness, smooth curvature, and floor clearance for tail/cape/wing chains.
        var rig = new Rig("Empty") { Procedural = true };
        rig.Base.AddRange([
            new("root", "", new(0f, 1.0f, 0f)),
            new("tail_0", "root", new(0f, -0.90f, -0.05f)), // head at Y = 0.10 (above radius = 0.03)
            new("tail_1", "tail_0", new(0f, 0f, -0.14f)),
            new("tail_2", "tail_1", new(0f, 0f, -0.14f)),
            new("tail_3", "tail_2", new(0f, 0f, -0.14f)),
            new("cape_0", "root", new(0f, 0.20f, -0.12f)),
            new("cape_1", "cape_0", new(0f, -0.16f, -0.03f)),
            new("cape_2", "cape_1", new(0f, -0.16f, -0.03f)),
            new("cape_tip", "cape_2", new(0f, -0.16f, -0.03f)),
            new("wing_l_0", "root", new(0.12f, 0.25f, -0.10f)),
            new("wing_l_1", "wing_l_0", new(0.18f, 0.04f, -0.04f)),
            new("wing_l_2", "wing_l_1", new(0.18f, -0.02f, -0.04f)),
            new("wing_l_tip", "wing_l_2", new(0.16f, -0.06f, -0.04f))
        ]);
        rig.Springs.Add(new SpringChain
        {
            Name = "spade_tail",
            Bones = ["tail_0", "tail_1", "tail_2"],
            Stiffness = 0.22f,
            Drag = 0.30f,
            Gravity = 1.20f,
            Radius = 0.03f,
            MaxAngle = 70f
        });
        rig.Springs.Add(new SpringChain
        {
            Name = "shoulder_cape_spring",
            Bones = ["cape_0", "cape_1", "cape_2"],
            Stiffness = 0.38f,
            Drag = 0.32f,
            Gravity = 0.46f,
            Radius = 0.04f,
            MaxAngle = 22f
        });
        rig.Springs.Add(new SpringChain
        {
            Name = "wing_l_spring",
            Bones = ["wing_l_0", "wing_l_1", "wing_l_2"],
            Stiffness = 0.70f,
            Drag = 0.45f,
            Gravity = 0.25f,
            Radius = 0.03f,
            MaxAngle = 14f
        });
        rig.InitProceduralShares();

        var scene = new Scene
        {
            Model = "Empty",
            Wind = new WindField { Direction = V.UnitX, Strength = 0.9f }
        };
        SpringSolver.SolveStatic(scene, rig, settleSteps: 36);

        // Floor clearance keeps low tail tip at or above chain radius (0.03m) without sinking underground.
        Assert.True(rig.World["tail_1"].Translation.Y >= 0.025f,
            $"Low tail penetrated floor: Y={rig.World["tail_1"].Translation.Y:0.000}");
        Assert.True(rig.World["tail_2"].Translation.Y >= 0.025f,
            $"Low tail penetrated floor: Y={rig.World["tail_2"].Translation.Y:0.000}");

        // Progressive root-to-tip stiffness on wing & cape keeps roots calmer while letting the hem billow outward.
        float wingRootDeg = RotationAngleDeg(scene.Rotation("wing_l_0"));
        float wingTipDeg = RotationAngleDeg(scene.Rotation("wing_l_2"));
        Assert.True(wingRootDeg <= wingTipDeg + 1.5f && wingTipDeg <= 10f,
            $"Unexpected wing root/tip curve: root={wingRootDeg:0.00}, tip={wingTipDeg:0.00}");

        float capeRootDeg = RotationAngleDeg(scene.Rotation("cape_0"));
        V capeCollarSeg = V.Normalize(rig.World["cape_1"].Translation - rig.World["cape_0"].Translation);
        V capeHemSeg = V.Normalize(rig.World["cape_tip"].Translation - rig.World["cape_2"].Translation);
        float collarTiltDeg = MathF.Acos(Math.Clamp(V.Dot(capeCollarSeg, -V.UnitY), -1f, 1f)) * (180f / MathF.PI);
        float hemTiltDeg = MathF.Acos(Math.Clamp(V.Dot(capeHemSeg, -V.UnitY), -1f, 1f)) * (180f / MathF.PI);
        Assert.True(capeRootDeg <= 9.0f && hemTiltDeg > collarTiltDeg + 3.0f && rig.World["cape_tip"].Translation.X > rig.World["cape_1"].Translation.X,
            $"Expected anchored cape collar and wider hem billow: root={capeRootDeg:0.00}, collarTilt={collarTiltDeg:0.00}, hemTilt={hemTiltDeg:0.00}");

        // 2. Soft-body bust inward-chest anti-collapse limits rearward (-Z) compression to ~0.30x of forward cone.
        static float MaxBustDeflection(float chestMoveZ)
        {
            var bustRig = new Rig("Empty") { Procedural = true };
            bustRig.Base.AddRange([
                new("upperChest", "", new(0f, 1.2f, 0f)),
                new("leftBust", "upperChest", new(0f, -0.08f, 0.04f))
            ]);
            bustRig.Springs.Add(new SpringChain
            {
                Name = "leftBust_spring",
                Bones = ["leftBust"],
                Stiffness = 0.35f,
                Drag = 0.45f,
                Gravity = 0.10f,
                Radius = 0.04f,
                MaxAngle = 8f
            });
            bustRig.InitProceduralShares();

            var bustScene = new Scene { Model = "Empty", End = 6 };
            bustScene.Key(0);
            bustScene.Values["t/upperChest/z"] = chestMoveZ;
            bustScene.Key(6);
            SpringSolver.BakeToScene(bustScene, bustRig, warmupFrames: 4);

            float peak = 0f;
            for (int f = 0; f <= bustScene.End; f++)
            {
                bustScene.Seek(f);
                peak = MathF.Max(peak, RotationAngleDeg(bustScene.Rotation("leftBust")));
            }
            return peak;
        }

        // Chest accelerating +Z pushes bust rearward (-Z) into chest; accelerating -Z swings bust forward (+Z) away from chest.
        float maxInwardDeg = MaxBustDeflection(+0.36f);
        float maxOutwardDeg = MaxBustDeflection(-0.36f);
        Assert.InRange(maxInwardDeg, 0.2f, 2.3f);
        Assert.InRange(maxOutwardDeg, 3.5f, 6.15f);
        Assert.True(maxOutwardDeg > maxInwardDeg * 1.8f,
            $"Expected inward-chest anti-collapse clamp (inward={maxInwardDeg:0.2}, outward={maxOutwardDeg:0.2})");
    }
}
