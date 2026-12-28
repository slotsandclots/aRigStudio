using System.Runtime.InteropServices;

namespace Studio.Tests;

[Trait("Category", "Slow")]
public class RigUpgradeTests
{
    static void ValidateGlbStructure(byte[] glb)
    {
        Assert.True(glb.Length >= 28);
        Assert.Equal("glTF", System.Text.Encoding.ASCII.GetString(glb, 0, 4));
        Assert.Equal(2, BitConverter.ToInt32(glb, 4));
        Assert.Equal(glb.Length, BitConverter.ToInt32(glb, 8));
        Assert.Equal(0, glb.Length % 4);

        int jsonLen = BitConverter.ToInt32(glb, 12);
        Assert.Equal(0x4e4f534a, BitConverter.ToInt32(glb, 16));
        Assert.Equal(0, jsonLen % 4);

        int binHeader = 20 + jsonLen;
        int binLen = BitConverter.ToInt32(glb, binHeader);
        Assert.Equal(0x004e4942, BitConverter.ToInt32(glb, binHeader + 4));
        Assert.Equal(glb.Length, binHeader + 8 + binLen);

        var g = JsonNode.Parse(glb.AsSpan(20, jsonLen))!;
        Assert.Equal("2.0", g["asset"]!["version"]!.ToString());
        Assert.Equal(binLen, Rig.Index(g["buffers"]![0]!["byteLength"]));

        var views = g["bufferViews"]!.AsArray();
        foreach (var v in views)
        {
            int off = Rig.Index(v!["byteOffset"]);
            int len = Rig.Index(v["byteLength"]);
            Assert.Equal(0, off % 4);
            Assert.True(off >= 0 && len >= 0 && off + len <= binLen, $"BufferView out of bounds: {off}+{len} > {binLen}");
        }

        // Verify every accessor (both dense and glTF 2.0 sparse morph accessors) has valid bounds.
        if (g["accessors"] is JsonArray accessors)
        {
            foreach (var acc in accessors)
            {
                if (acc!["bufferView"] is { } bvNode)
                {
                    int bv = Rig.Index(bvNode);
                    Assert.True(bv >= 0 && bv < views.Count);
                }
                if (acc["sparse"] is JsonObject sparse)
                {
                    int spCount = Rig.Index(sparse["count"]);
                    int accCount = Rig.Index(acc["count"]);
                    Assert.True(spCount > 0 && spCount <= accCount);
                    int idxBv = Rig.Index(sparse["indices"]!["bufferView"]);
                    int valBv = Rig.Index(sparse["values"]!["bufferView"]);
                    Assert.True(idxBv >= 0 && idxBv < views.Count);
                    Assert.True(valBv >= 0 && valBv < views.Count);
                }
            }
        }

        // Verify every embedded image is a valid PNG decodable by Png.Read.
        if (g["images"] is JsonArray images)
        {
            int binStart = binHeader + 8;
            foreach (var img in images)
            {
                var view = views[Rig.Index(img!["bufferView"])]!;
                var span = glb.AsSpan(binStart + Rig.Index(view["byteOffset"]), Rig.Index(view["byteLength"]));
                var (px, w, h) = Png.Read(span);
                Assert.True(w > 0 && h > 0 && px.Length == w * h);
            }
        }
    }

    static Rig BuildSyntheticProceduralRig(out Scene scene)
    {
        var rig = new Rig("Empty") { Model = "Synthetic", Procedural = true };
        rig.Base.AddRange([
            new("root", "", new(0, 0, 0)),
            new("hips", "root", new(0, 0.90f, 0)),
            new("spine", "hips", new(0, 0.14f, 0)),
            new("chest", "spine", new(0, 0.16f, 0)),
            new("upperChest", "chest", new(0, 0.14f, 0)),
            new("neck", "upperChest", new(0, 0.12f, 0)),
            new("head", "neck", new(0, 0.10f, 0)),
            new("leftShoulder", "upperChest", new(0.05f, 0.08f, 0)),
            new("leftUpperArm", "leftShoulder", new(0.11f, 0, 0)),
            new("leftLowerArm", "leftUpperArm", new(0.24f, 0, 0)),
            new("leftHand", "leftLowerArm", new(0.22f, 0, 0)),
            new("rightShoulder", "upperChest", new(-0.05f, 0.08f, 0)),
            new("rightUpperArm", "rightShoulder", new(-0.11f, 0, 0)),
            new("rightLowerArm", "rightUpperArm", new(-0.24f, 0, 0)),
            new("rightHand", "rightLowerArm", new(-0.22f, 0, 0)),
            new("leftUpperLeg", "hips", new(0.09f, -0.04f, 0)),
            new("leftLowerLeg", "leftUpperLeg", new(0, -0.42f, 0)),
            new("leftFoot", "leftLowerLeg", new(0, -0.40f, 0)),
            new("rightUpperLeg", "hips", new(-0.09f, -0.04f, 0)),
            new("rightLowerLeg", "rightUpperLeg", new(0, -0.42f, 0)),
            new("rightFoot", "rightLowerLeg", new(0, -0.40f, 0)),
            // Secondary procedural bones
            new("hair_back_0", "head", new(0, 0.08f, -0.10f)),
            new("hair_back_1", "hair_back_0", new(0, -0.18f, -0.02f)),
            new("hair_back_2", "hair_back_1", new(0, -0.18f, -0.01f)),
            new("tail_0", "hips", new(0, 0, -0.10f)),
            new("tail_1", "tail_0", new(0, 0, -0.14f)),
            new("tail_2", "tail_1", new(0, 0, -0.14f)),
            new("tail_3", "tail_2", new(0, 0, -0.14f)),
            new("tail_4", "tail_3", new(0, 0, -0.14f)),
            new("tail_5", "tail_4", new(0, 0, -0.14f)),
            new("ear_l_0", "head", new(0.07f, 0.14f, 0)),
            new("ear_l_1", "ear_l_0", new(0.02f, 0.10f, 0))
        ]);

        static Surface MakeQuad(string name, string group, V center, ushort bone, int color, bool textured, string alpha = "OPAQUE", bool hasMorphs = false, MaterialStyle? style = null)
        {
            V[] verts =
            [
                center + new V(-0.08f, -0.08f, 0),
                center + new V(0.08f, -0.08f, 0),
                center + new V(0.08f, 0.08f, 0),
                center + new V(-0.08f, 0.08f, 0)
            ];
            int[]? pixels = null;
            if (textured)
            {
                pixels = new int[16 * 16];
                for (int y = 0; y < 16; y++)
                for (int x = 0; x < 16; x++)
                {
                    int a = alpha == "MASK" && (x + y) % 2 == 0 ? 0 : alpha == "BLEND" ? 150 : 255;
                    pixels[y * 16 + x] = (a << 24) | (color & 0xffffff);
                }
            }
            var s = new Surface
            {
                Name = name,
                MaterialGroup = group,
                Color = color,
                Alpha = alpha,
                TwoSided = true,
                Style = style,
                Pixels = pixels,
                W = textured ? 16 : 0,
                H = textured ? 16 : 0,
                Vertices = verts,
                Normals = [V.UnitZ, V.UnitZ, V.UnitZ, V.UnitZ],
                Uv = [new(0, 0), new(1, 0), new(1, 1), new(0, 1)],
                Indices = [0, 1, 2, 0, 2, 3],
                Bones = [bone, 0, 0, 0, bone, 0, 0, 0, bone, 0, 0, 0, bone, 0, 0, 0],
                Weights = [1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0]
            };
            if (hasMorphs)
            {
                s.Morphs =
                [
                    [new(0, 0.01f, 0), new(0, 0.01f, 0), new(0, -0.01f, 0), new(0, -0.01f, 0)],
                    [new(0, 0, 0.02f), new(0, 0, 0.02f), new(0, 0, 0.02f), new(0, 0, 0.02f)]
                ];
            }
            return s;
        }

        rig.Expressions = ["EYE_Close", "ALL_Joy"];
        rig.Parts.AddRange([
            MakeQuad("skin_body", "Skin", new(0, 1.1f, 0), 2, 0xFFE5D9, true),
            MakeQuad("face_skin", "Face", new(0, 1.6f, 0.05f), 6, 0xFFE5D9, true, hasMorphs: true),
            MakeQuad("face_lash", "Face", new(0, 1.61f, 0.06f), 6, 0x201824, true, alpha: "MASK", hasMorphs: true),
            MakeQuad("hair_front", "Hair", new(0, 1.65f, 0.08f), 6, 0xD8CCE8, true),
            MakeQuad("hair_back", "Hair", new(0, 1.50f, -0.10f), 21, 0x8B7BB8, true),
            MakeQuad("bodysuit", "Outfit", new(0, 1.15f, 0.02f), 3, 0x3E245E, true, style: new MaterialStyle { Roughness = 0.2f, Specular = 0.9f }),
            MakeQuad("gloves", "Outfit", new(0.45f, 1.35f, 0), 10, 0xF6F2EE, false),
            MakeQuad("stockings", "Outfit", new(0.09f, 0.55f, 0), 15, 0x2E2238, true, alpha: "BLEND", style: new MaterialStyle { Opacity = 0.62f }),
            MakeQuad("halo", "Accessories", new(0, 1.85f, 0), 6, 0xF0C869, false, style: new MaterialStyle { Metallic = 0.85f, Emissive = 1.2f }),
            MakeQuad("tail_mesh", "Accessories", new(0, 0.9f, -0.3f), 24, 0x2A3244, false)
        ]);

        rig.Springs.Add(new SpringChain
        {
            Name = "hair_back",
            Bones = ["hair_back_0", "hair_back_1", "hair_back_2"],
            Stiffness = 0.35f,
            Drag = 0.22f,
            Gravity = 0.45f,
            Radius = 0.025f,
            MaxAngle = 50f
        });
        rig.Springs.Add(new SpringChain
        {
            Name = "tail",
            Bones = ["tail_0", "tail_1", "tail_2", "tail_3", "tail_4", "tail_5"],
            Stiffness = 0.30f,
            Drag = 0.20f,
            Gravity = 0.40f,
            Radius = 0.03f,
            MaxAngle = 45f
        });
        rig.Colliders.Add(new SpringCollider { Bone = "head", Offset = new(0, 0.06f, 0), Radius = 0.11f });
        rig.Colliders.Add(new SpringCollider { Bone = "hips", Offset = new(0, 0, 0), Radius = 0.13f });

        rig.InitProceduralShares();
        scene = new Scene { Model = "Empty" };
        rig.Update(scene);
        return rig;
    }

    [Fact]
    public void WeightTransferProducesNormalizedFourBoneWeightsAndSmoothsSeam()
    {
        // Build a 1D strip of quads along X from -0.5 to +0.5 split sharply across bone 1 (x < 0) and bone 2 (x >= 0).
        int cols = 10;
        var srcVerts = new List<V>();
        var srcBones = new List<ushort>();
        var srcWeights = new List<float>();
        var srcIndices = new List<int>();

        for (int i = 0; i <= cols; i++)
        {
            float x = -0.5f + (float)i / cols;
            for (int r = 0; r < 2; r++)
            {
                srcVerts.Add(new(x, r * 0.2f, 0));
                ushort b = x < 0 ? (ushort)1 : (ushort)2;
                srcBones.AddRange([b, 0, 0, 0]);
                srcWeights.AddRange([1f, 0f, 0f, 0f]);
            }
        }
        for (int i = 0; i < cols; i++)
        {
            int a = i * 2, b = a + 1, c = a + 2, d = a + 3;
            srcIndices.AddRange([a, c, b, b, c, d]);
        }

        var src = new Surface
        {
            Vertices = srcVerts.ToArray(),
            Indices = srcIndices.ToArray(),
            Bones = srcBones.ToArray(),
            Weights = srcWeights.ToArray()
        };

        // Target surface slightly offset in +Z (simulating a tight-fitting garment over skin).
        var dst = new Surface
        {
            Vertices = srcVerts.Select(v => v + new V(0, 0, 0.015f)).ToArray(),
            Indices = srcIndices.ToArray()
        };

        WeightTransfer.Transfer(src, dst, k: 6);

        Assert.Equal(dst.Vertices.Length * 4, dst.Bones.Length);
        Assert.Equal(dst.Vertices.Length * 4, dst.Weights.Length);

        // Every vertex's 4 weights must sum to 1.0f.
        for (int i = 0; i < dst.Vertices.Length; i++)
        {
            float sum = dst.Weights[i * 4] + dst.Weights[i * 4 + 1] + dst.Weights[i * 4 + 2] + dst.Weights[i * 4 + 3];
            Assert.Equal(1f, sum, 1e-4f);
            for (int s = 0; s < 4; s++) Assert.True(dst.Weights[i * 4 + s] >= 0f);
        }

        // Far-left vertices follow bone 1, far-right vertices follow bone 2.
        Assert.Equal(1, dst.Bones[0]);
        Assert.Equal(2, dst.Bones[(dst.Vertices.Length - 1) * 4]);

        // Measure max edge weight jump before vs after Laplacian smoothing.
        float MaxBone1Delta(Surface surf)
        {
            float Bone1Weight(int v)
            {
                float w = 0;
                for (int s = 0; s < 4; s++) if (surf.Bones[v * 4 + s] == 1) w += surf.Weights[v * 4 + s];
                return w;
            }
            float maxDelta = 0;
            for (int i = 0; i < cols; i++)
                maxDelta = MathF.Max(maxDelta, MathF.Abs(Bone1Weight(i * 2) - Bone1Weight((i + 1) * 2)));
            return maxDelta;
        }

        float beforeSmooth = MaxBone1Delta(dst);
        WeightTransfer.SmoothWeights(dst, iterations: 4, factor: 0.5f);
        float afterSmooth = MaxBone1Delta(dst);

        Assert.True(afterSmooth < beforeSmooth, $"Expected smoothing to reduce weight jump ({afterSmooth} < {beforeSmooth})");
        for (int i = 0; i < dst.Vertices.Length; i++)
        {
            float sum = dst.Weights[i * 4] + dst.Weights[i * 4 + 1] + dst.Weights[i * 4 + 2] + dst.Weights[i * 4 + 3];
            Assert.Equal(1f, sum, 1e-4f);
        }
    }

    [Fact]
    public void WeightTransferToPropBindsCleanlyToMiraAndDeforms()
    {
        var rig = new Rig("Mira");
        var scene = new Scene { Model = "Mira" };
        rig.Update(scene);

        // Place a cube near Mira's left upper arm.
        var prop = Prop.Primitive("Cube");
        V armPos = rig.World["leftUpperArm"].Translation;
        prop.Points = prop.Points.Select(v => v * 0.25f + armPos).ToList();
        scene.Props.Add(prop);
        rig.Update(scene);

        // Pick a surface on Mira that actually covers the left upper arm.
        int armBone = rig.Base.FindIndex(b => b.Name == "leftUpperArm");
        var armPart = rig.Parts.First(p => Enumerable.Range(0, p.Weights.Length)
            .Any(k => p.Bones[k] == armBone && p.Weights[k] > 0.25f));
        prop.Skin = WeightTransfer.TransferToProp(armPart, prop, rig);
        prop.Check();

        rig.Update(scene);
        var restPosed = rig.Posed[prop.Id].ToArray();

        // Lower left arm and verify prop follows smoothly.
        scene.Values["r/leftUpperArm/z"] = -65f;
        rig.Update(scene);
        var moved = rig.Posed[prop.Id];
        float avgDisp = restPosed.Zip(moved, V.Distance).Average();
        Assert.True(avgDisp > 0.01f, $"Prop did not follow transferred skin weights (avgDisp={avgDisp})");
    }

    [Fact]
    public void SpringSolverEulerRoundTripIsExact()
    {
        var rng = new Random(42);
        for (int i = 0; i < 64; i++)
        {
            float rx = (float)(rng.NextDouble() * 140 - 70);
            float ry = (float)(rng.NextDouble() * 320 - 160);
            float rz = (float)(rng.NextDouble() * 320 - 160);
            var q1 = Quaternion.CreateFromYawPitchRoll(ry * MathF.PI / 180f, rx * MathF.PI / 180f, rz * MathF.PI / 180f);
            var e = SpringSolver.QuaternionToEulerDegrees(q1);
            var q2 = Quaternion.CreateFromYawPitchRoll(e.Y * MathF.PI / 180f, e.X * MathF.PI / 180f, e.Z * MathF.PI / 180f);
            float dot = MathF.Abs(Quaternion.Dot(q1, q2));
            Assert.True(dot > 0.9999f, $"Euler round-trip failed for ({rx},{ry},{rz}): dot={dot}");
        }
    }

    [Fact]
    public void SpringSolverDrapesUnderGravityRespectsMaxAngleAndPushesOutsideColliders()
    {
        // Horizontal 3-bone tail extending along -Z from root.
        var rig = new Rig("Empty") { Procedural = true };
        rig.Base.AddRange([
            new("root", "", new(0, 1f, 0)),
            new("tail_0", "root", new(0, 0, -0.10f)),
            new("tail_1", "tail_0", new(0, 0, -0.15f)),
            new("tail_2", "tail_1", new(0, 0, -0.15f))
        ]);
        rig.Springs.Add(new SpringChain
        {
            Name = "tail",
            Bones = ["tail_0", "tail_1", "tail_2"],
            Stiffness = 0.25f,
            Drag = 0.30f,
            Gravity = 0.65f,
            Radius = 0.02f,
            MaxAngle = 35f
        });
        rig.InitProceduralShares();

        var scene = new Scene { Model = "Empty" };
        rig.Update(scene);
        float restTipY = rig.World["tail_2"].Translation.Y;

        SpringSolver.SolveStatic(scene, rig, settleSteps: 32);
        float drapedTipY = rig.World["tail_2"].Translation.Y;
        Assert.True(drapedTipY < restTipY - 0.04f, $"Expected tail to drape under gravity (rest={restTipY}, draped={drapedTipY})");

        // Verify MaxAngle is respected on each bone.
        foreach (string b in new[] { "tail_0", "tail_1", "tail_2" })
        {
            var q = scene.Rotation(b);
            float angleDeg = 2f * MathF.Acos(Math.Clamp(MathF.Abs(q.W), 0f, 1f)) * (180f / MathF.PI);
            Assert.True(angleDeg <= 36.5f, $"Bone {b} exceeded MaxAngle: {angleDeg}");
        }

        // Now place a sphere collider right where tail_1 drapes and verify it pushes the tip cleanly outside!
        V blockerOffset = new(0, -0.12f, -0.25f);
        float blockerRadius = 0.14f;
        rig.Colliders.Add(new SpringCollider { Bone = "root", Offset = blockerOffset, Radius = blockerRadius });
        SpringSolver.SolveStatic(scene, rig, settleSteps: 36);

        V colCenter = V.Transform(blockerOffset, rig.World["root"]);
        V tip1 = rig.World["tail_1"].Translation;
        V tip2 = rig.World["tail_2"].Translation;
        float minDist = blockerRadius + 0.02f;
        Assert.True(V.Distance(tip1, colCenter) >= minDist - 0.005f, $"tail_1 penetrated collider: {V.Distance(tip1, colCenter)} < {minDist}");
        Assert.True(V.Distance(tip2, colCenter) >= minDist - 0.005f, $"tail_2 penetrated collider: {V.Distance(tip2, colCenter)} < {minDist}");

        // Clear zeroes out all spring rotations.
        SpringSolver.Clear(scene, rig);
        Assert.Equal(0f, scene.Get("r/tail_0/x"));
        Assert.Equal(0f, scene.Get("r/tail_1/x"));
        Assert.Equal(0f, scene.Get("r/tail_2/x"));
    }

    [Fact]
    public void SpringSolverBakeToSceneProducesFollowThroughInertiaAcrossFrames()
    {
        var rig = BuildSyntheticProceduralRig(out var scene);
        Poses.ShowcaseAnim(scene, rig);

        SpringSolver.BakeToScene(scene, rig, warmupFrames: 8);

        Assert.Equal(scene.End + 1, scene.Keys.Count);
        // Verify scene serializes & passes Scene.Read validation cleanly.
        var roundTripped = Scene.Read(scene.Pack());
        Assert.Equal(scene.Keys.Count, roundTripped.Keys.Count);

        // Collect tail_2 yaw/pitch across frames and verify non-trivial dynamic variation.
        var angles = Enumerable.Range(0, scene.End + 1)
            .Select(f => new V(
                scene.Keys[f].GetValueOrDefault("r/tail_2/x"),
                scene.Keys[f].GetValueOrDefault("r/tail_2/y"),
                scene.Keys[f].GetValueOrDefault("r/tail_2/z")))
            .ToArray();

        float rangeY = angles.Max(v => v.Y) - angles.Min(v => v.Y);
        float rangeX = angles.Max(v => v.X) - angles.Min(v => v.X);
        Assert.True(rangeY > 2f || rangeX > 2f, $"Expected non-trivial spring follow-through (rangeX={rangeX}, rangeY={rangeY})");
    }

    [Fact]
    public void AnimePosesAndShowcaseAnimWorkOnFullAndMinimalRigs()
    {
        var mira = new Rig("Mira");
        var scene = new Scene { Model = "Mira" };
        mira.Update(scene);
        float headYRest = mira.World["head"].Translation.Y;

        foreach (string preset in Poses.Presets)
        {
            Assert.True(Poses.Apply(scene, mira, preset));
            mira.Update(scene);
            Assert.All(mira.Parts, part => Assert.All(part.World, v =>
                Assert.True(float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z))));
        }

        // Overhead lifts both hands above head.
        Poses.Overhead(scene, mira);
        mira.Update(scene);
        Assert.True(mira.World["leftHand"].Translation.Y > headYRest);
        Assert.True(mira.World["rightHand"].Translation.Y > headYRest);

        // Contrapposto shifts pelvis and curls fingers on Mira.
        Poses.Contrapposto(scene, mira);
        mira.Update(scene);
        Assert.NotEqual(0f, scene.Get("t/hips/x"));
        Assert.NotEqual(0f, scene.Get("r/leftIndexProximal/z"));

        // Contrapposto on procedural rig with tail_0..tail_5 curves tail and gracefully skips absent fingers.
        var synth = BuildSyntheticProceduralRig(out var synthScene);
        Poses.Contrapposto(synthScene, synth);
        synth.Update(synthScene);
        Assert.NotEqual(0f, synthScene.Get("r/tail_0/y"));
        Assert.NotEqual(0f, synthScene.Get("r/tail_3/x"));

        // ShowcaseAnim produces 72-frame clip with blink & smile on Mira.
        Poses.ShowcaseAnim(scene, mira);
        Assert.Equal(72, scene.End);
        Assert.True(scene.Keys.Count >= 7);
        Assert.Contains(scene.Keys.Values, k => k.GetValueOrDefault("f/EYE_Close") > 0.5f);
        Assert.Contains(scene.Keys.Values, k => k.GetValueOrDefault("f/ALL_Joy") > 0.5f);
    }

    [Theory]
    [InlineData("Mira"), InlineData("Nova"), InlineData("Aria"), InlineData("Wren")]
    public void GroupedExportReducesStarterToSixOrFewerMaterialsAndPreservesRigAndMorphs(string model)
    {
        var rig = new Rig(model);
        var scene = new Scene { Model = model };
        Poses.ShowcaseAnim(scene, rig);

        byte[] ungrouped = Export.Glb(scene, rig);
        byte[] grouped = Export.Glb(scene, rig, groupMaterials: true);

        ValidateGlbStructure(grouped);

        var gOld = Mesh.GltfJson(ungrouped);
        var gNew = Mesh.GltfJson(grouped);

        int oldMats = gOld["materials"]!.AsArray().Count;
        int newMats = gNew["materials"]!.AsArray().Count;
        Assert.True(oldMats >= 6, $"Expected baseline {model} to have >=6 materials, got {oldMats}");
        Assert.True(newMats <= 6, $"Expected grouped {model} to have <= 6 materials, got {newMats}");

        // Preserves all joints, morph targets, and animation channels.
        Assert.Equal(rig.Base.Count, gNew["skins"]![0]!["joints"]!.AsArray().Count);
        if (rig.Expressions.Length > 0)
        {
            var faceMesh = gNew["meshes"]!.AsArray().Single(m => m!["extras"]?["targetNames"] != null)!;
            Assert.Equal(rig.Expressions.Length, faceMesh["extras"]!["targetNames"]!.AsArray().Count);
        }
        Assert.NotEmpty(gNew["animations"]![0]!["channels"]!.AsArray());
    }

    [Fact]
    public void ProceduralGlbExportSupportsMorphsSpringExtrasGroupedMaterialsAndEngineProfiles()
    {
        var rig = BuildSyntheticProceduralRig(out var scene);
        Poses.ShowcaseAnim(scene, rig);
        SpringSolver.BakeToScene(scene, rig, warmupFrames: 4);

        // 1. Ungrouped procedural export
        byte[] rawGlb = Export.Glb(scene, rig);
        ValidateGlbStructure(rawGlb);
        var gRaw = Mesh.GltfJson(rawGlb);
        Assert.Equal(rig.Parts.Count, gRaw["materials"]!.AsArray().Count);
        Assert.Equal(rig.Base.Count, gRaw["skins"]![0]!["joints"]!.AsArray().Count);

        // Dynamic morph target mesh/node present and animated.
        var morphMesh = gRaw["meshes"]!.AsArray().Single(m => m!["extras"]?["targetNames"] != null)!;
        Assert.Equal(2, morphMesh["extras"]!["targetNames"]!.AsArray().Count);
        Assert.NotNull(gRaw["extras"]?["springBones"]);
        Assert.Equal(2, gRaw["extras"]!["springBones"]!["chains"]!.AsArray().Count);
        Assert.Equal(2, gRaw["extras"]!["springBones"]!["colliders"]!.AsArray().Count);

        // 2. Grouped procedural export -> <= 10 finish-faithful materials (no emissive/clearcoat cross-leak)
        byte[] groupedGlb = Export.Glb(scene, rig, groupMaterials: true);
        ValidateGlbStructure(groupedGlb);
        var gGrouped = Mesh.GltfJson(groupedGlb);
        int groupedMatCount = gGrouped["materials"]!.AsArray().Count;
        Assert.True(groupedMatCount <= 10, $"Expected <= 10 materials on grouped procedural rig, got {groupedMatCount}");

        // 3. Unreal & Unity profiles rename humanoid bones while preserving secondary procedural bones without collision.
        foreach (var (profile, expectedHips, expectedArm) in new[]
        {
            (ExportProfiles.Unreal, "pelvis", "upperarm_l"),
            (ExportProfiles.Unity, "Hips", "LeftUpperArm")
        })
        {
            byte[] engineGlb = Export.Glb(scene, rig, profile, groupMaterials: true);
            ValidateGlbStructure(engineGlb);
            var gEng = Mesh.GltfJson(engineGlb);
            var nodeNames = gEng["nodes"]!.AsArray().Select(n => n!["name"]!.ToString()).ToArray();

            Assert.Equal(nodeNames.Length, nodeNames.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.Contains(expectedHips, nodeNames);
            Assert.Contains(expectedArm, nodeNames);
            // Secondary procedural bones preserved intact!
            Assert.Contains("hair_back_0", nodeNames);
            Assert.Contains("tail_0", nodeNames);
            Assert.Contains("ear_l_0", nodeNames);

            // extras.springBones (both root and asset.extras) reflect renamed engine bone names.
            var colliderBones = gEng["extras"]!["springBones"]!["colliders"]!.AsArray()
                .Select(c => c!["bone"]!.ToString()).ToArray();
            Assert.Contains(expectedHips, colliderBones);
            var assetColliderBones = gEng["asset"]!["extras"]!["springBones"]!["colliders"]!.AsArray()
                .Select(c => c!["bone"]!.ToString()).ToArray();
            Assert.Contains(expectedHips, assetColliderBones);
        }
    }

    [Fact]
    public void ShowcaseRecipesExportLeanSparseGlbAndSettleSmoothlyWithoutHairKinks()
    {
        // Celeste: silky hair settle (no >16 deg single-bone kink) + lean <= 4.5 MB Unreal GLB with 9 deduplicated spring chains.
        var celesteRig = CharacterBuilder.BuildByName("test-halo");
        var celesteScene = new Scene { Model = "Empty", Recipe = "test-halo", Springs = celesteRig.Springs, Colliders = celesteRig.Colliders };
        Poses.APose(celesteScene, celesteRig);
        SpringSolver.SolveStatic(celesteScene, celesteRig, settleSteps: 24);

        foreach (var chain in celesteRig.Springs.Where(c => c.Name.Contains("hair", StringComparison.OrdinalIgnoreCase)))
        {
            foreach (string b in chain.Bones)
            {
                var q = celesteScene.Rotation(b);
                float deg = 2f * MathF.Acos(Math.Clamp(MathF.Abs(q.W), 0f, 1f)) * (180f / MathF.PI);
                Assert.True(deg <= 17f, $"Hair bone {b} kinked at {deg:0.1} deg in static settle");
            }
        }

        Poses.ShowcaseAnim(celesteScene, celesteRig);
        SpringSolver.BakeToScene(celesteScene, celesteRig, warmupFrames: 6);
        byte[] celesteGlb = Export.Glb(celesteScene, celesteRig, ExportProfiles.Unreal, groupMaterials: true);
        ValidateGlbStructure(celesteGlb);
        Assert.True(celesteGlb.Length < 4_500_000, $"Expected lean Celeste GLB < 4.5 MB, got {celesteGlb.Length / 1048576.0:0.2} MB");
        var gCel = Mesh.GltfJson(celesteGlb);
        var celMats = gCel["materials"]!.AsArray();
        Assert.True(celMats.Count <= 10, $"Expected <= 10 finish-faithful materials on Celeste, got {celMats.Count}");
        Assert.Null(celMats.First(m => m!["name"]!.ToString() == "Face")!["emissiveFactor"]);
        Assert.Contains(celMats, m => m!["name"]!.ToString() == "Accessories_Glow" && m["emissiveFactor"] != null && m["extensions"]?["KHR_materials_emissive_strength"] != null);
        Assert.DoesNotContain(celMats, m => m!["name"]!.ToString() != "Accessories_Glow" && m["emissiveFactor"] != null);
        Assert.Equal(celesteRig.Springs.Count, gCel["asset"]!["extras"]!["springBones"]!["chains"]!.AsArray().Count);
        Assert.Contains(gCel["accessors"]!.AsArray(), a => a?["sparse"] != null);

        // Vesper: contrapposto + SolveStatic preserves authored S-curved spade tail + lean <= 4.5 MB Unity GLB.
        var vesperRig = CharacterBuilder.BuildByName("vesper");
        var vesperScene = new Scene { Model = "Empty", Recipe = "vesper", Springs = vesperRig.Springs, Colliders = vesperRig.Colliders };
        Poses.Contrapposto(vesperScene, vesperRig);
        float authoredTailYaw = vesperScene.Get("r/tail_0/y");
        Assert.NotEqual(0f, authoredTailYaw);
        SpringSolver.SolveStatic(vesperScene, vesperRig, settleSteps: 24);
        Assert.True(MathF.Sign(vesperScene.Get("r/tail_0/y")) == MathF.Sign(authoredTailYaw), "SolveStatic lost authored tail S-curve direction");

        byte[] vesperGlb = Export.Glb(vesperScene, vesperRig, ExportProfiles.Unity, groupMaterials: true);
        ValidateGlbStructure(vesperGlb);
        Assert.True(vesperGlb.Length < 4_500_000, $"Expected lean Vesper GLB < 4.5 MB, got {vesperGlb.Length / 1048576.0:0.2} MB");
        var gVes = Mesh.GltfJson(vesperGlb);
        Assert.True(gVes["materials"]!.AsArray().Count <= 10);
        Assert.Equal(vesperRig.Springs.Count, gVes["asset"]!["extras"]!["springBones"]!["chains"]!.AsArray().Count);
    }

    [Fact]
    public void ProceduralAndGroupedGlbExportWritesKhrTactileExtensionsAndMaterialStyleExtras()
    {
        var rig = BuildSyntheticProceduralRig(out var scene);
        // Author explicit tactile finishes on synthetic surfaces
        rig.Parts.First(p => p.Name == "bodysuit").Style = new MaterialStyle
        {
            Roughness = 0.2f, Specular = 0.9f, Clearcoat = 0.90f, ClearcoatRoughness = 0.06f
        };
        rig.Parts.First(p => p.Name == "gloves").Style = new MaterialStyle
        {
            Roughness = 0.72f, Sheen = 0.62f, SheenColor = 0xFFF5FA
        };
        rig.Parts.First(p => p.Name == "halo").Style = new MaterialStyle
        {
            Roughness = 0.15f, Metallic = 0.88f, Iridescence = 0.72f, Anisotropy = 0.75f, Emissive = 1.2f
        };
        rig.Parts.First(p => p.Name == "skin_body").Style = new MaterialStyle
        {
            Roughness = 0.72f, Sss = 0.65f, ShadowTint = 0xDBA4A4
        };
        rig.Parts.First(p => p.Name == "hair_front").Style = new MaterialStyle
        {
            Roughness = 0.40f, HairRing = 0.72f
        };

        foreach (bool grouped in new[] { false, true })
        {
            byte[] glb = Export.Glb(scene, rig, ExportProfiles.Neutral, groupMaterials: grouped);
            ValidateGlbStructure(glb);
            var g = Mesh.GltfJson(glb);

            var extUsed = g["extensionsUsed"]!.AsArray().Select(e => e!.ToString()).ToArray();
            Assert.Contains("KHR_materials_clearcoat", extUsed);
            Assert.Contains("KHR_materials_sheen", extUsed);
            Assert.Contains("KHR_materials_iridescence", extUsed);
            Assert.Contains("KHR_materials_anisotropy", extUsed);
            Assert.Contains("KHR_materials_emissive_strength", extUsed);

            var mats = g["materials"]!.AsArray();
            var clearcoatMat = mats.FirstOrDefault(m => m?["extensions"]?["KHR_materials_clearcoat"] != null);
            Assert.NotNull(clearcoatMat);
            Assert.Equal(0.90f, clearcoatMat!["extensions"]!["KHR_materials_clearcoat"]!["clearcoatFactor"]!.GetValue<float>(), 1e-3f);
            Assert.Equal(0.06f, clearcoatMat["extensions"]!["KHR_materials_clearcoat"]!["clearcoatRoughnessFactor"]!.GetValue<float>(), 1e-3f);

            var sheenMat = mats.FirstOrDefault(m => m?["extensions"]?["KHR_materials_sheen"] != null);
            Assert.NotNull(sheenMat);
            Assert.Equal(3, sheenMat!["extensions"]!["KHR_materials_sheen"]!["sheenColorFactor"]!.AsArray().Count);

            var iridMat = mats.FirstOrDefault(m => m?["extensions"]?["KHR_materials_iridescence"] != null);
            Assert.NotNull(iridMat);
            Assert.Equal(0.72f, iridMat!["extensions"]!["KHR_materials_iridescence"]!["iridescenceFactor"]!.GetValue<float>(), 1e-3f);

            // extras.materialStyle preserves sss, anisotropy, hairRing, shadowTint
            Assert.Contains(mats, m => m?["extras"]?["materialStyle"]?["sss"]?.GetValue<float>() > 0.5f);
            Assert.Contains(mats, m => m?["extras"]?["materialStyle"]?["anisotropy"]?.GetValue<float>() > 0.5f);
            Assert.Contains(mats, m => m?["extras"]?["materialStyle"]?["hairRing"]?.GetValue<float>() > 0.5f);
            Assert.Contains(mats, m => m?["extras"]?["materialStyle"]?["shadowTint"]?.ToString() == "#DBA4A4");
        }

        // Verify extensionsUsed is omitted when no KHR extensions are active.
        var plainRig = new Rig("Empty") { Procedural = true };
        plainRig.Base.Add(new("root", "", default));
        plainRig.Parts.Add(new Surface
        {
            Name = "matte_box",
            Style = new MaterialStyle { Roughness = 0.8f },
            Vertices = [new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)],
            Normals = [V.UnitZ, V.UnitZ, V.UnitZ],
            Indices = [0, 1, 2],
            Bones = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0],
            Weights = [1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0]
        });
        plainRig.InitProceduralShares();
        var plainGlb = Export.Glb(new Scene { Model = "Empty" }, plainRig);
        ValidateGlbStructure(plainGlb);
        Assert.Null(Mesh.GltfJson(plainGlb)["extensionsUsed"]);
    }

    [Fact]
    public void PonytailAndTwintailSpringPhysicsPreserveWideArchesAndDrapeSmoothlyWithoutKinks()
    {
        var rig = BuildSyntheticProceduralRig(out var scene);

        // Add a high ponytail chain (pony_0_0..pony_0_3) sweeping behind neck/back/hips
        rig.Base.AddRange([
            new("pony_0_0", "head", new(0f, 0.14f, -0.10f)),
            new("pony_0_1", "pony_0_0", new(0f, -0.16f, -0.09f)),
            new("pony_0_2", "pony_0_1", new(0f, -0.22f, -0.04f)),
            new("pony_0_3", "pony_0_2", new(0f, -0.24f, -0.02f)),
            // Add wide sweeping left & right twin-tail chains (twintail_l_0..3 / twintail_r_0..3)
            new("twintail_l_0", "head", new(0.11f, 0.12f, -0.04f)),
            new("twintail_l_1", "twintail_l_0", new(0.16f, 0.04f, -0.04f)),
            new("twintail_l_2", "twintail_l_1", new(0.10f, -0.18f, -0.03f)),
            new("twintail_l_3", "twintail_l_2", new(0.04f, -0.22f, -0.02f)),
            new("twintail_r_0", "head", new(-0.11f, 0.12f, -0.04f)),
            new("twintail_r_1", "twintail_r_0", new(-0.16f, 0.04f, -0.04f)),
            new("twintail_r_2", "twintail_r_1", new(-0.10f, -0.18f, -0.03f)),
            new("twintail_r_3", "twintail_r_2", new(-0.04f, -0.22f, -0.02f))
        ]);
        rig.Springs.Add(new SpringChain
        {
            Name = "pony_0",
            Bones = ["pony_0_0", "pony_0_1", "pony_0_2", "pony_0_3"],
            Stiffness = 0.35f, Drag = 0.25f, Gravity = 0.45f, Radius = 0.025f, MaxAngle = 45f
        });
        rig.Springs.Add(new SpringChain
        {
            Name = "twintail_l",
            Bones = ["twintail_l_0", "twintail_l_1", "twintail_l_2", "twintail_l_3"],
            Stiffness = 0.35f, Drag = 0.25f, Gravity = 0.45f, Radius = 0.025f, MaxAngle = 45f
        });
        rig.Springs.Add(new SpringChain
        {
            Name = "twintail_r",
            Bones = ["twintail_r_0", "twintail_r_1", "twintail_r_2", "twintail_r_3"],
            Stiffness = 0.35f, Drag = 0.25f, Gravity = 0.45f, Radius = 0.025f, MaxAngle = 45f
        });
        rig.Colliders.Add(new SpringCollider { Bone = "upperChest", Offset = new(0, 0.01f, 0.01f), Radius = 0.11f });
        rig.InitProceduralShares();
        rig.Update(scene);

        float restArchSpan = rig.World["twintail_l_1"].Translation.X - rig.World["twintail_r_1"].Translation.X;
        float restTipSpan = rig.World["twintail_l_3"].Translation.X - rig.World["twintail_r_3"].Translation.X;

        // 1. Static settle in A-pose preserves wide twin-tail arch + outward billowing tip sweep and prevents kinks.
        Poses.APose(scene, rig);
        SpringSolver.SolveStatic(scene, rig, settleSteps: 24);
        float settledArchSpan = rig.World["twintail_l_1"].Translation.X - rig.World["twintail_r_1"].Translation.X;
        float settledTipSpan = rig.World["twintail_l_3"].Translation.X - rig.World["twintail_r_3"].Translation.X;
        Assert.True(settledArchSpan >= restArchSpan * 0.90f,
            $"Twin-tail arch collapsed in static settle (rest={restArchSpan:0.000}, settled={settledArchSpan:0.000})");
        Assert.True(settledTipSpan >= restTipSpan * 0.85f,
            $"Twin-tail outward tip sweep collapsed in static settle (rest={restTipSpan:0.000}, settled={settledTipSpan:0.000})");

        foreach (string b in new[] { "pony_0_0", "pony_0_1", "pony_0_2", "pony_0_3",
            "twintail_l_0", "twintail_l_1", "twintail_l_2", "twintail_l_3",
            "twintail_r_0", "twintail_r_1", "twintail_r_2", "twintail_r_3" })
        {
            var q = scene.Rotation(b);
            float deg = 2f * MathF.Acos(Math.Clamp(MathF.Abs(q.W), 0f, 1f)) * (180f / MathF.PI);
            Assert.True(deg <= 13f, $"Chain bone {b} exceeded smooth static cap: {deg:0.1} deg");
        }
        // Ponytail stays cleanly behind torso (negative Z).
        Assert.True(rig.World["pony_0_2"].Translation.Z < rig.World["upperChest"].Translation.Z - 0.08f);

        // 2. Contrapposto and Hero poses also settle cleanly with finite transforms.
        foreach (string pose in new[] { "contrapposto", "hero" })
        {
            Assert.True(Poses.Apply(scene, rig, pose));
            SpringSolver.SolveStatic(scene, rig, settleSteps: 16);
            Assert.All(rig.World.Values, m => Assert.True(float.IsFinite(m.Translation.X + m.Translation.Y + m.Translation.Z)));
        }

        // 3. ShowcaseAnim + BakeToScene produces dynamic sway on ponytail & twin-tail tips.
        Poses.ShowcaseAnim(scene, rig);
        SpringSolver.BakeToScene(scene, rig, warmupFrames: 6);
        var tipAngles = Enumerable.Range(0, scene.End + 1)
            .Select(f => scene.Keys[f].GetValueOrDefault("r/twintail_l_3/z") + scene.Keys[f].GetValueOrDefault("r/pony_0_3/x"))
            .ToArray();
        Assert.True(tipAngles.Max() - tipAngles.Min() > 1f, "Expected dynamic follow-through on ponytail/twintail tips");
    }

    [Theory]
    [InlineData("nyx", "unreal")]
    [InlineData("lyra", "unity")]
    public void Phase3ShowcaseRecipesSettleAndExportCleanKhrGlbWhenPresent(string recipeName, string targetEngine)
    {
        // Automatically validates nyx & lyra once characters/nyx.json and characters/lyra.json are present.
        string? recipePath = null;
        try { recipePath = CharacterRecipe.FindPath(recipeName); } catch { return; }
        if (recipePath == null || !File.Exists(recipePath)) return;

        var rig = CharacterBuilder.BuildFromFile(recipePath);
        var scene = new Scene { Model = "Empty", Recipe = recipeName, Springs = rig.Springs, Colliders = rig.Colliders };

        foreach (string pose in new[] { "apose", "contrapposto", "hero" })
        {
            Assert.True(Poses.Apply(scene, rig, pose));
            SpringSolver.SolveStatic(scene, rig, settleSteps: 24);
            foreach (var chain in rig.Springs.Where(c =>
                c.Name.Contains("hair", StringComparison.OrdinalIgnoreCase) ||
                c.Name.Contains("pony", StringComparison.OrdinalIgnoreCase) ||
                c.Name.Contains("twintail", StringComparison.OrdinalIgnoreCase)))
            {
                foreach (string b in chain.Bones)
                {
                    var q = scene.Rotation(b);
                    float deg = 2f * MathF.Acos(Math.Clamp(MathF.Abs(q.W), 0f, 1f)) * (180f / MathF.PI);
                    Assert.True(deg <= 15f, $"{recipeName} {pose} bone {b} kinked at {deg:0.1} deg");
                }
            }
        }

        Poses.APose(scene, rig);
        SpringSolver.SolveStatic(scene, rig, settleSteps: 24);
        var profile = ExportProfiles.Find(targetEngine);
        byte[] glb = Export.Glb(scene, rig, profile, groupMaterials: true);
        ValidateGlbStructure(glb);
        Assert.True(glb.Length < 4_500_000, $"Expected lean {recipeName} GLB < 4.5 MB, got {glb.Length / 1048576.0:0.2} MB");
        var g = Mesh.GltfJson(glb);
        var mats = g["materials"]!.AsArray();
        Assert.True(mats.Count <= 12, $"Expected <= 12 finish-grouped materials on {recipeName}, got {mats.Count}");
        Assert.Contains(g["accessors"]!.AsArray(), a => a?["sparse"] != null);
        foreach (var mat in mats)
        {
            string mName = mat!["name"]!.ToString();
            if (!mName.EndsWith("_Glow", StringComparison.Ordinal))
                Assert.Null(mat["emissiveFactor"]);
        }
    }

    [Fact]
    public void SoftBodyBustSpringPhysicsIsDampedCappedAndExportsCleanlyForUnrealAndUnity()
    {
        var rig = BuildSyntheticProceduralRig(out var scene);

        // Append leftBust & rightBust parented to upperChest right inside an overlapping upperChest collider.
        rig.Base.AddRange([
            new("leftBust", "upperChest", new(0.065f, -0.015f, 0.085f)),
            new("rightBust", "upperChest", new(-0.065f, -0.015f, 0.085f))
        ]);
        rig.Springs.Add(new SpringChain
        {
            Name = "leftBust_spring",
            Bones = ["leftBust"],
            Stiffness = 0.72f, Drag = 0.45f, Gravity = 0.45f, Radius = 0.03f, MaxAngle = 8f
        });
        rig.Springs.Add(new SpringChain
        {
            Name = "rightBust_spring",
            Bones = ["rightBust"],
            Stiffness = 0.72f, Drag = 0.45f, Gravity = 0.45f, Radius = 0.03f, MaxAngle = 8f
        });
        rig.Colliders.Add(new SpringCollider { Bone = "upperChest", Offset = new(0f, 0f, 0.01f), Radius = 0.14f });
        rig.InitProceduralShares();
        rig.Update(scene);

        // 1. Static settle: subtle natural droop <= 2.5 deg, immune to internal chest collider push-out!
        Poses.APose(scene, rig);
        SpringSolver.SolveStatic(scene, rig, settleSteps: 24);
        foreach (string b in new[] { "leftBust", "rightBust" })
        {
            var q = scene.Rotation(b);
            float deg = 2f * MathF.Acos(Math.Clamp(MathF.Abs(q.W), 0f, 1f)) * (180f / MathF.PI);
            Assert.True(deg <= 2.6f, $"Soft-body bone {b} exceeded 2.5 deg static cap: {deg:0.2} deg");
        }

        // 2. Dynamic animation: subtle damped follow-through <= 6.0 deg on every frame!
        Poses.ShowcaseAnim(scene, rig);
        SpringSolver.BakeToScene(scene, rig, warmupFrames: 6);
        float maxDynDeg = 0f;
        float minPitch = float.MaxValue, maxPitch = float.MinValue;
        for (int f = 0; f <= scene.End; f++)
        {
            scene.Seek(f);
            foreach (string b in new[] { "leftBust", "rightBust" })
            {
                var q = scene.Rotation(b);
                float deg = 2f * MathF.Acos(Math.Clamp(MathF.Abs(q.W), 0f, 1f)) * (180f / MathF.PI);
                maxDynDeg = MathF.Max(maxDynDeg, deg);
            }
            float p = scene.Get("r/leftBust/x");
            minPitch = MathF.Min(minPitch, p);
            maxPitch = MathF.Max(maxPitch, p);
        }
        Assert.True(maxDynDeg <= 6.15f, $"Soft-body bust exceeded 6.0 deg dynamic cap: {maxDynDeg:0.2} deg");
        Assert.True(maxPitch - minPitch > 0.05f, "Expected subtle non-zero soft-body bust follow-through during showcase animation");

        // 3. Unreal & Unity grouped GLB export preserves leftBust/rightBust cleanly with zero collisions & zero emissive leak!
        foreach (var (profile, expectedHips) in new[]
        {
            (ExportProfiles.Unreal, "pelvis"),
            (ExportProfiles.Unity, "Hips")
        })
        {
            byte[] glb = Export.Glb(scene, rig, profile, groupMaterials: true);
            ValidateGlbStructure(glb);
            Assert.True(glb.Length < 4_500_000, $"Expected lean GLB < 4.5 MB, got {glb.Length / 1048576.0:0.2} MB");
            var g = Mesh.GltfJson(glb);
            var nodeNames = g["nodes"]!.AsArray().Select(n => n!["name"]!.ToString()).ToArray();
            Assert.Equal(nodeNames.Length, nodeNames.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.Contains(expectedHips, nodeNames);
            Assert.Contains("leftBust", nodeNames);
            Assert.Contains("rightBust", nodeNames);

            var springNames = g["asset"]!["extras"]!["springBones"]!["chains"]!.AsArray()
                .Select(c => c!["name"]!.ToString()).ToArray();
            Assert.Contains("leftBust_spring", springNames);
            Assert.Contains("rightBust_spring", springNames);

            foreach (var mat in g["materials"]!.AsArray())
            {
                if (!mat!["name"]!.ToString().EndsWith("_Glow", StringComparison.Ordinal))
                    Assert.Null(mat["emissiveFactor"]);
            }
        }
    }

    [Fact]
    public void BatchRigCommandsExecuteEndToEnd()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "arig-batch-rig-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var session = new Session { Folder = tempDir };
            session.Run("new Mira");
            session.Run("pose apose");
            session.Run("pose contrapposto");
            session.Run("pose overhead");
            session.Run("pose hero");
            session.Run("pose idle");
            session.Run("showcase-anim");
            session.Run("physics settle 8");
            session.Run("physics bake 4");
            session.Run("physics clear");
            session.Run("export-grouped mira_grouped.glb");
            session.Run("export-grouped mira_unreal.glb for unreal");
            session.Run("export-grouped mira_unity.glb for unity");

            foreach (string f in new[] { "mira_grouped.glb", "mira_unreal.glb", "mira_unity.glb" })
            {
                string path = Path.Combine(tempDir, f);
                Assert.True(File.Exists(path), $"Missing exported file {f}");
                byte[] glb = File.ReadAllBytes(path);
                ValidateGlbStructure(glb);
                var g = Mesh.GltfJson(glb);
                Assert.True(g["materials"]!.AsArray().Count <= 6);
            }
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }
}
