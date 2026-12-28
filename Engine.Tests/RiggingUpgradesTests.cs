namespace Studio.Tests;

public class RiggingUpgradesTests
{
    static Rig BuildHumanoidRig(out Scene scene, bool largeIris = false)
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
            new("leftEye", "head", new(0.032f, 0.06f, 0.08f)),
            new("rightEye", "head", new(-0.032f, 0.06f, 0.08f)),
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
            new("rightFoot", "rightLowerLeg", new(0, -0.40f, 0))
        ]);

        // Add a skinned torso cylinder as skin_body and a small face_skin surface carrying LargeIris style.
        rig.Parts.Add(MakeTorsoCylinderSurface());
        rig.Parts.Add(new Surface
        {
            Name = "face_skin",
            Style = new MaterialStyle { LargeIris = largeIris },
            Vertices = [new(-0.05f, 1.56f, 0.08f), new(0.05f, 1.56f, 0.08f), new(0f, 1.66f, 0.08f)],
            Normals = [V.UnitZ, V.UnitZ, V.UnitZ],
            Indices = [0, 1, 2],
            Bones = [6, 0, 0, 0, 6, 0, 0, 0, 6, 0, 0, 0],
            Weights = [1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0]
        });

        rig.InitProceduralShares();
        scene = new Scene { Model = "Empty" };
        rig.Update(scene);
        return rig;
    }

    static Surface MakeTorsoCylinderSurface()
    {
        const int segs = 12;
        const int rings = 5;
        float y0 = 0.88f, y1 = 1.38f, r = 0.14f;
        int nVerts = segs * rings;
        var verts = new V[nVerts];
        var norms = new V[nVerts];
        var bones = new ushort[nVerts * 4];
        var weights = new float[nVerts * 4];
        var indices = new List<int>((rings - 1) * segs * 6);

        for (int iy = 0; iy < rings; iy++)
        {
            float t = (float)iy / (rings - 1);
            float y = y0 + (y1 - y0) * t;
            // Blend smoothly across hips(1), spine(2), chest(3), upperChest(4)
            ushort b0 = (ushort)(1 + Math.Min(2, (int)(t * 3f)));
            ushort b1 = (ushort)(b0 + 1);
            float localT = Math.Clamp(t * 3f - (b0 - 1), 0f, 1f);
            for (int iseg = 0; iseg < segs; iseg++)
            {
                float a = iseg * MathF.Tau / segs;
                V dir = new(MathF.Cos(a), 0f, MathF.Sin(a));
                int idx = iy * segs + iseg;
                verts[idx] = new(dir.X * r, y, dir.Z * r);
                norms[idx] = dir;
                bones[idx * 4] = b0;
                bones[idx * 4 + 1] = b1;
                weights[idx * 4] = 1f - localT;
                weights[idx * 4 + 1] = localT;
            }
        }

        for (int iy = 0; iy < rings - 1; iy++)
        {
            for (int iseg = 0; iseg < segs; iseg++)
            {
                int next = (iseg + 1) % segs;
                int a = iy * segs + iseg;
                int b = iy * segs + next;
                int c = (iy + 1) * segs + next;
                int d = (iy + 1) * segs + iseg;
                indices.Add(a); indices.Add(b); indices.Add(c);
                indices.Add(a); indices.Add(c); indices.Add(d);
            }
        }

        return new Surface
        {
            Name = "skin_body",
            Vertices = verts,
            Normals = norms,
            Indices = indices.ToArray(),
            Bones = bones,
            Weights = weights
        };
    }

    static Rig BuildTwoBoneArmCylinder(out Scene scene, out int midRingStart, out int segs, float radius = 0.05f, float jointX = 0.24f)
    {
        segs = 16;
        const int rings = 5;
        midRingStart = 2 * segs;

        var rig = new Rig("Empty") { Model = "ArmTube", Procedural = true };
        rig.Base.AddRange([
            new("upper", "", V.Zero),
            new("lower", "upper", new(jointX, 0f, 0f))
        ]);

        int nVerts = rings * segs;
        var verts = new V[nVerts];
        var norms = new V[nVerts];
        var bones = new ushort[nVerts * 4];
        var weights = new float[nVerts * 4];
        float[] xs = [0f, jointX * 0.5f, jointX, jointX * 1.5f, jointX * 2f];
        float[] w1s = [0f, 0.25f, 0.50f, 0.75f, 1f];

        for (int r = 0; r < rings; r++)
        {
            float w1 = w1s[r], w0 = 1f - w1;
            for (int s = 0; s < segs; s++)
            {
                float a = s * MathF.Tau / segs;
                int idx = r * segs + s;
                verts[idx] = new(xs[r], MathF.Cos(a) * radius, MathF.Sin(a) * radius);
                norms[idx] = new(0f, MathF.Cos(a), MathF.Sin(a));
                bones[idx * 4] = 0;
                bones[idx * 4 + 1] = 1;
                weights[idx * 4] = w0;
                weights[idx * 4 + 1] = w1;
            }
        }

        rig.Parts.Add(new Surface
        {
            Name = "arm",
            Vertices = verts,
            Normals = norms,
            Bones = bones,
            Weights = weights
        });
        rig.InitProceduralShares();
        scene = new Scene { Model = "Empty", Render = new RenderSettings() };
        rig.Update(scene);
        return rig;
    }

    [Fact]
    public void DqsPreservesCrossSectionVolumeUnder150DegTwistAnd90DegBend()
    {
        const float radius = 0.05f;
        const float jointX = 0.24f;
        var rig = BuildTwoBoneArmCylinder(out var scene, out int midStart, out int segs, radius, jointX);
        var arm = rig.Parts[0];

        // 1. Identity / rest pose is exact across Lbs, Hybrid, and Dqs.
        foreach (var mode in new[] { SkinningMode.Lbs, SkinningMode.Hybrid, SkinningMode.Dqs })
        {
            scene.Render!.Skinning = mode;
            rig.Update(scene);
            for (int i = 0; i < arm.Vertices.Length; i++)
            {
                Assert.True(V.Distance(arm.Original[i], arm.World[i]) < 1e-6f, $"Rest vertex {i} drifted in {mode}");
                Assert.True(V.Distance(arm.OriginalNormals[i], arm.Directions[i]) < 1e-6f, $"Rest normal {i} drifted in {mode}");
            }
        }

        // 2. 150° forearm twist around X: LBS collapses cross-section radius, DQS preserves exact radius.
        scene.Values["r/lower/x"] = 150f;

        scene.Render!.Skinning = SkinningMode.Lbs;
        rig.Update(scene);
        float lbsTwistMinR = Enumerable.Range(midStart, segs).Min(i => MathF.Sqrt(arm.World[i].Y * arm.World[i].Y + arm.World[i].Z * arm.World[i].Z));

        scene.Render.Skinning = SkinningMode.Dqs;
        rig.Update(scene);
        float dqsTwistMinR = Enumerable.Range(midStart, segs).Min(i => MathF.Sqrt(arm.World[i].Y * arm.World[i].Y + arm.World[i].Z * arm.World[i].Z));
        float dqsTwistMaxR = Enumerable.Range(midStart, segs).Max(i => MathF.Sqrt(arm.World[i].Y * arm.World[i].Y + arm.World[i].Z * arm.World[i].Z));

        scene.Render.Skinning = SkinningMode.Hybrid;
        scene.Render.SkinningBlend = 0f; // default 0.80f
        rig.Update(scene);
        float hybridTwistMinR = Enumerable.Range(midStart, segs).Min(i => MathF.Sqrt(arm.World[i].Y * arm.World[i].Y + arm.World[i].Z * arm.World[i].Z));

        Assert.True(lbsTwistMinR < radius * 0.35f, $"Expected LBS candy-wrapper collapse (<35% radius), got {lbsTwistMinR:F5}");
        Assert.InRange(dqsTwistMinR, radius - 1e-4f, radius + 1e-4f);
        Assert.InRange(dqsTwistMaxR, radius - 1e-4f, radius + 1e-4f);
        Assert.True(hybridTwistMinR > lbsTwistMinR + 0.02f && hybridTwistMinR < dqsTwistMinR,
            $"Expected Hybrid radius ({hybridTwistMinR:F5}) strictly between LBS ({lbsTwistMinR:F5}) and DQS ({dqsTwistMinR:F5})");

        // 3. 90° elbow bend around Z: DQS preserves exact distance to pivot P, LBS shrinks ~29%.
        scene.Values["r/lower/x"] = 0f;
        scene.Values["r/lower/z"] = 90f;
        V pivot = new(jointX, 0f, 0f);

        scene.Render.Skinning = SkinningMode.Lbs;
        rig.Update(scene);
        float lbsBendMinD = Enumerable.Range(midStart, segs).Min(i => V.Distance(arm.World[i], pivot));

        scene.Render.Skinning = SkinningMode.Dqs;
        rig.Update(scene);
        float dqsBendMinD = Enumerable.Range(midStart, segs).Min(i => V.Distance(arm.World[i], pivot));

        Assert.True(lbsBendMinD < radius * 0.75f, $"Expected LBS bend collapse (<75% radius), got {lbsBendMinD:F5}");
        Assert.InRange(dqsBendMinD, radius - 1e-4f, radius + 1e-4f);
    }

    [Fact]
    public void DqsFallsBackCleanlyOnScaledBonesAndMatchesParallelLargeSurface()
    {
        var rig = BuildTwoBoneArmCylinder(out var scene, out _, out _);
        var arm = rig.Parts[0];

        // Scale the lower bone non-uniformly and rotate it.
        scene.Values["s/lower/x"] = 1.4f;
        scene.Values["s/lower/y"] = 1.25f;
        scene.Values["r/lower/x"] = 60f;
        rig.Stand(scene);

        var mats = new M[rig.Base.Count];
        for (int i = 0; i < rig.Base.Count; i++) mats[i] = rig.Inverse[i] * rig.World[rig.Base[i].Name];
        DualQuaternionSkinning.BuildBoneDualQuaternions(mats, out _, out var rigid);
        Assert.True(rigid[0]);
        Assert.False(rigid[1]);

        scene.Render!.Skinning = SkinningMode.Lbs;
        rig.Update(scene);
        var lbsWorld = (V[])arm.World.Clone();

        scene.Render.Skinning = SkinningMode.Dqs;
        rig.Update(scene);
        for (int i = 0; i < arm.Vertices.Length; i++)
        {
            Assert.True(float.IsFinite(arm.World[i].X + arm.World[i].Y + arm.World[i].Z));
            Assert.True(V.Distance(lbsWorld[i], arm.World[i]) < 1e-5f, $"Scaled bone vertex {i} did not fall back cleanly to LBS");
        }

        // Verify >= 1024 parallel path + active morph + single-influence fast path.
        const int bigCount = 1536;
        var big = new Surface
        {
            Name = "big_mesh",
            Vertices = new V[bigCount],
            Normals = new V[bigCount],
            World = new V[bigCount],
            Directions = new V[bigCount],
            Bones = new ushort[bigCount * 4],
            Weights = new float[bigCount * 4],
            Morphs = [new V[bigCount]]
        };
        for (int i = 0; i < bigCount; i++)
        {
            big.Vertices[i] = new(0.24f, 0.05f * MathF.Cos(i), 0.05f * MathF.Sin(i));
            big.Normals[i] = V.Normalize(new V(0f, MathF.Cos(i), MathF.Sin(i)));
            big.Morphs[0][i] = new(0.01f, 0f, 0f);
            if (i % 2 == 0)
            {
                big.Bones[i * 4] = 0;
                big.Weights[i * 4] = 1f;
            }
            else
            {
                big.Bones[i * 4] = 0;
                big.Bones[i * 4 + 1] = 1;
                big.Weights[i * 4] = 0.5f;
                big.Weights[i * 4 + 1] = 0.5f;
            }
        }
        var rigidMats = new[]
        {
            M.Identity,
            M.CreateTranslation(-0.24f, 0f, 0f) * M.CreateRotationX(MathF.PI * 0.75f) * M.CreateTranslation(0.24f, 0f, 0f)
        };
        DualQuaternionSkinning.BuildBoneDualQuaternions(rigidMats, out var dqs, out var isRigid);
        Assert.All(isRigid, r => Assert.True(r));

        big.Pose(rigidMats, [0.5f], dqs, isRigid, 1f);
        for (int i = 0; i < bigCount; i++)
        {
            Assert.True(float.IsFinite(big.World[i].X + big.World[i].Y + big.World[i].Z));
            Assert.InRange(big.World[i].X, 0.24f + 0.0049f, 0.24f + 0.0051f);
            Assert.InRange(MathF.Sqrt(big.World[i].Y * big.World[i].Y + big.World[i].Z * big.World[i].Z), 0.05f - 1e-4f, 0.05f + 1e-4f);
            Assert.InRange(big.Directions[i].Length(), 0.999f, 1.001f);
        }
    }

    [Fact]
    public void IkSolverReachesTargetsWithAliasesPoleSteeringSwivelEndLockAndClavicleAssist()
    {
        var rig = BuildHumanoidRig(out var scene);

        // 1. Reach accuracy across all 4 limbs (including short aliases).
        var cases = new (string Alias, string Canonical, V Offset)[]
        {
            ("leftHand", "leftHand", new(0.16f, -0.08f, 0.24f)),
            ("rightArm", "rightHand", new(-0.16f, -0.06f, 0.24f)),
            ("leftFoot", "leftFoot", new(0.02f, -0.58f, 0.28f)),
            ("rightLeg", "rightFoot", new(-0.02f, -0.56f, 0.25f))
        };

        foreach (var (alias, canonical, offset) in cases)
        {
            scene.Values.Clear();
            scene.PhysicsOwned = ["leftUpperArm", "leftLowerArm", "rightUpperArm", "rightLowerArm"];
            rig.Stand(scene);

            string upper = Contacts.Carriers(rig, canonical)!.Value.Upper;
            V target = rig.World[upper].Translation + offset;
            var res = IkSolver.SolveTwoBone(scene, rig, new IkTarget(alias, target));

            Assert.True(res.Reached, $"{alias} failed to reach target (miss={res.MissMeters:F5}m)");
            Assert.True(res.MissMeters < 0.005f, $"{alias} miss {res.MissMeters:F5}m >= 0.005m");
            Assert.True(V.Distance(rig.World[canonical].Translation, target) < 0.005f);
            if (alias == "leftHand")
                Assert.True(scene.PhysicsOwned == null || !scene.PhysicsOwned.Contains("leftUpperArm"));
        }

        // 2. Pole vector steering + 180° swivel rotation.
        scene.Values.Clear();
        rig.Stand(scene);
        V shoulder = rig.World["leftUpperArm"].Translation;
        V bendTarget = shoulder + new V(0.20f, 0f, 0.22f);

        var resUp = IkSolver.SolveTwoBone(scene, rig, new IkTarget("leftHand", bendTarget, PoleWorld: shoulder + new V(0f, 0.5f, 0f)));
        Assert.True(resUp.Reached);

        scene.Values.Clear();
        rig.Stand(scene);
        var resDown = IkSolver.SolveTwoBone(scene, rig, new IkTarget("leftHand", bendTarget, PoleWorld: shoulder + new V(0f, -0.5f, 0f)));
        Assert.True(resDown.Reached);
        Assert.True(resUp.MidWorld.Y > resDown.MidWorld.Y + 0.10f,
            $"Pole UP elbow Y ({resUp.MidWorld.Y:F4}) should be well above pole DOWN ({resDown.MidWorld.Y:F4})");

        scene.Values.Clear();
        rig.Stand(scene);
        var resSwivel = IkSolver.SolveTwoBone(scene, rig, new IkTarget("leftHand", bendTarget, PoleWorld: shoulder + new V(0f, 0.5f, 0f), SwivelDeg: 180f));
        Assert.True(resSwivel.Reached);
        Assert.True(resSwivel.MidWorld.Y < resUp.MidWorld.Y - 0.10f,
            $"180° swivel should invert elbow direction (up={resUp.MidWorld.Y:F4}, swivel={resSwivel.MidWorld.Y:F4})");

        // 3. KeepEndRotation & explicit EndRotationWorld.
        scene.Values.Clear();
        scene.Values["r/leftHand/y"] = 35f;
        scene.Values["r/leftHand/z"] = -20f;
        rig.Stand(scene);
        var keptRot = Turns.Of(rig.World["leftHand"]);

        var resKeep = IkSolver.SolveTwoBone(scene, rig, new IkTarget("leftHand", bendTarget, KeepEndRotation: true));
        Assert.True(resKeep.Reached);
        Assert.True(MathF.Abs(Quaternion.Dot(keptRot, Turns.Of(rig.World["leftHand"]))) > 0.999f,
            "KeepEndRotation must preserve world-space hand orientation");

        var wantedRot = Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(0.4f, -0.3f, 0.2f));
        var resLock = IkSolver.SolveTwoBone(scene, rig, new IkTarget("leftHand", bendTarget, EndRotationWorld: wantedRot));
        Assert.True(resLock.Reached);
        Assert.True(MathF.Abs(Quaternion.Dot(wantedRot, Turns.Of(rig.World["leftHand"]))) > 0.999f,
            "EndRotationWorld must match requested world-space hand orientation");

        // 4. ClavicleAssist pre-rotates leftShoulder toward overhead target.
        scene.Values.Clear();
        rig.Stand(scene);
        V overheadTarget = rig.World["leftShoulder"].Translation + new V(0.10f, 0.50f, 0.12f);

        var resNoClav = IkSolver.SolveTwoBone(scene, rig, new IkTarget("leftHand", overheadTarget, ClavicleAssist: 0f));
        V shoulderNoClav = rig.World["leftUpperArm"].Translation;
        Assert.Equal(V.Zero, Turns.Read(scene.Values, "r/", "leftShoulder"));

        scene.Values.Clear();
        rig.Stand(scene);
        var resClav = IkSolver.SolveTwoBone(scene, rig, new IkTarget("leftHand", overheadTarget, ClavicleAssist: 0.8f));
        V shoulderWithClav = rig.World["leftUpperArm"].Translation;
        Assert.True(Turns.Read(scene.Values, "r/", "leftShoulder").Length() > 5f, "ClavicleAssist should rotate leftShoulder");
        Assert.True(shoulderWithClav.Y > shoulderNoClav.Y + 0.01f, "ClavicleAssist should elevate shoulder toward overhead target");
        Assert.True(resClav.MissMeters <= resNoClav.MissMeters + 1e-4f);

        // 5. SolveRange layers cleanly via MotionLayer.Apply.
        scene.Values.Clear();
        scene.Keys.Clear();
        scene.End = 20;
        scene.Key(0);
        scene.Key(20);
        var rangeRes = IkSolver.SolveRange(scene, rig, new IkTarget("leftHand", bendTarget), from: 4, to: 10, ease: 2);
        Assert.True(rangeRes.Reached);
        scene.Seek(7);
        rig.Stand(scene);
        Assert.True(V.Distance(rig.World["leftHand"].Translation, bendTarget) < 0.005f);
    }

    [Fact]
    public void LookAtSolverConvergesOffAxisAndCloseTargetsHonorsLargeIrisAndClears()
    {
        var rig = BuildHumanoidRig(out var scene, largeIris: false);
        V eyeMid = (rig.World["leftEye"].Translation + rig.World["rightEye"].Translation) * 0.5f;

        // 1. Off-axis target (left + slightly up): upperChest, neck, head, and both eyes converge.
        V offAxis = eyeMid + new V(0.35f, 0.12f, 1.0f);
        LookAtSolver.Apply(scene, rig, new LookAtSpec(offAxis));

        Assert.True(scene.Get("r/upperChest/y") > 0.5f);
        Assert.True(scene.Get("r/neck/y") > 1f);
        Assert.True(scene.Get("r/head/y") > 2f);
        Assert.True(scene.Get("r/leftEye/y") > 1f);
        Assert.True(scene.Get("r/rightEye/y") > 1f);
        Assert.True(scene.Get("r/head/x") < -0.5f); // upward pitch is negative X

        foreach (string eye in new[] { "leftEye", "rightEye" })
        {
            V gaze = V.Normalize(V.Transform(V.UnitZ, Turns.Of(rig.World[eye])));
            V toTarget = V.Normalize(offAxis - rig.World[eye].Translation);
            Assert.True(V.Dot(gaze, toTarget) > 0.999f, $"{eye} did not converge on off-axis target (dot={V.Dot(gaze, toTarget):F5})");
        }

        // 2. Close target between eyes: stereoscopic inward convergence (leftEye negative yaw, rightEye positive yaw).
        V closeTarget = eyeMid + new V(0f, 0f, 0.25f);
        LookAtSolver.Apply(scene, rig, new LookAtSpec(closeTarget));

        Assert.True(MathF.Abs(scene.Get("r/head/y")) < 0.5f, "Centered close target should keep head straight");
        Assert.True(scene.Get("r/leftEye/y") < -3f, $"Left eye should converge inward (< -3°), got {scene.Get("r/leftEye/y"):F2}°");
        Assert.True(scene.Get("r/rightEye/y") > 3f, $"Right eye should converge inward (> +3°), got {scene.Get("r/rightEye/y"):F2}°");

        // 3. LargeIris tightens eye yaw/pitch clamps compared to standard iris.
        V extremeLeftDown = eyeMid + new V(3.0f, -1.5f, 0.1f);
        var eyesOnly = new LookAtSpec(extremeLeftDown, EyesWeight: 1f, HeadWeight: 0f, NeckWeight: 0f, ChestWeight: 0f);
        LookAtSolver.Apply(scene, rig, eyesOnly);
        float normalLeftOuter = scene.Get("r/leftEye/y");
        float normalRightInner = scene.Get("r/rightEye/y");
        float normalDownPitch = scene.Get("r/leftEye/x");
        Assert.InRange(normalLeftOuter, 11.5f, 12.01f);
        Assert.InRange(normalRightInner, 7.5f, 8.01f);
        Assert.InRange(normalDownPitch, 9.5f, 10.01f);

        var largeRig = BuildHumanoidRig(out var largeScene, largeIris: true);
        LookAtSolver.Apply(largeScene, largeRig, eyesOnly);
        Assert.InRange(largeScene.Get("r/leftEye/y"), 9.5f, 10.01f);
        Assert.InRange(largeScene.Get("r/rightEye/y"), 5.0f, 5.51f);
        Assert.InRange(largeScene.Get("r/leftEye/x"), 5.5f, 6.01f);

        // 4. Clear resets look-at bones back to neutral.
        LookAtSolver.Apply(scene, rig, new LookAtSpec(offAxis));
        LookAtSolver.Clear(scene, rig);
        foreach (string bone in new[] { "upperChest", "neck", "head", "leftEye", "rightEye" })
            Assert.Equal(V.Zero, Turns.Read(scene.Values, "r/", bone));

        // 5. ApplyRange writes smooth gaze keys.
        scene.Keys.Clear();
        scene.End = 16;
        scene.Key(0);
        scene.Key(16);
        LookAtSolver.ApplyRange(scene, rig, new LookAtSpec(offAxis), from: 4, to: 10, ease: 2);
        scene.Seek(7);
        rig.Stand(scene);
        Assert.True(scene.Get("r/head/y") > 2f);
        Assert.True(scene.Get("r/leftEye/y") > 1f);
    }

    [Fact]
    public void WeightPaintTransferFromCharacterAndSkinRefineSplitPreserveInvariants()
    {
        var rig = BuildHumanoidRig(out var scene);

        // Pose the torso before weight transfer to verify posed worldPts transfer + re-transfer stability.
        scene.Values["r/spine/z"] = 15f;
        var vest = Prop.Primitive("Cylinder");
        vest.Name = "TestVest";
        vest.Subdivide();
        scene.Props.Add(vest);
        scene.Values["t/" + vest.Id + "/y"] = 1.12f;
        scene.Values["s/" + vest.Id + "/x"] = 0.16f;
        scene.Values["s/" + vest.Id + "/y"] = 0.22f;
        scene.Values["s/" + vest.Id + "/z"] = 0.16f;
        rig.Update(scene);

        int count = WeightPaint.TransferFromCharacter(vest, rig, rig.World[vest.Id]);
        Assert.Equal(vest.Points.Count, count);
        Assert.NotNull(vest.Skin);
        Assert.Equal(vest.Points.Count, vest.Skin!.Weights.Count);
        Assert.All(vest.Skin.Weights, w => Assert.True(w.Valid(vest.Skin.Names.Length)));

        // Re-transfer on already-skinned prop in the same pose must keep vertices stationary and weights valid.
        rig.Update(scene);
        var beforeRetransfer = vest.Points.ToArray();
        int count2 = WeightPaint.TransferFromCharacter(vest, rig, M.Identity);
        Assert.Equal(beforeRetransfer.Length, count2);
        Assert.All(vest.Skin.Weights, w => Assert.True(w.Valid(vest.Skin.Names.Length)));
        for (int i = 0; i < beforeRetransfer.Length; i++)
            Assert.True(V.Distance(beforeRetransfer[i], vest.Points[i]) < 1e-4f);

        // Verify SkinRefine.Split zero-alloc stackalloc top-4 selection + exact tie-breaking.
        var refineRig = BuildHumanoidRig(out _);
        var body = refineRig.Parts.Single(p => p.Name == "skin_body");
        // Put 6 distinct bone influences across vertices 0 and 1 with equal-weight ties across different bone IDs.
        body.Bones[0] = 5; body.Weights[0] = 0.5f;
        body.Bones[1] = 3; body.Weights[1] = 0.5f;
        body.Bones[2] = 0; body.Weights[2] = 0f;
        body.Bones[3] = 0; body.Weights[3] = 0f;

        body.Bones[4] = 4; body.Weights[4] = 0.5f;
        body.Bones[5] = 2; body.Weights[5] = 0.25f;
        body.Bones[6] = 1; body.Weights[6] = 0.25f;
        body.Bones[7] = 0; body.Weights[7] = 0f;

        int vertsBefore = body.Vertices.Length;
        int trisBefore = body.Indices.Length / 3;
        SkinRefine.Apply(refineRig);

        Assert.True(body.Vertices.Length > vertsBefore);
        Assert.True(body.Indices.Length / 3 > trisBefore);

        for (int i = 0; i < body.Vertices.Length; i++)
        {
            float sum = 0f;
            for (int k = 0; k < 4; k++)
            {
                float w = body.Weights[i * 4 + k];
                Assert.True(w >= 0f && float.IsFinite(w));
                Assert.True(body.Bones[i * 4 + k] < refineRig.Base.Count);
                sum += w;
            }
            Assert.InRange(sum, 0.999f, 1.001f);
        }

        // Locate the midpoint vertex created between original vertices 0 and 1:
        // Combined weights are bone 5 (0.5), bone 4 (0.5), bone 3 (0.5), bone 2 (0.25), bone 1 (0.25).
        // Exact top-4 tie-breaking (descending weight, then ascending bone ID): bones [3, 4, 5, 1] with weights [2/7, 2/7, 2/7, 1/7].
        V expectedMid = (body.Vertices[0] + body.Vertices[1]) * 0.5f;
        int midIdx = Enumerable.Range(2, body.Vertices.Length - 2)
            .OrderBy(i => V.DistanceSquared(body.Vertices[i], expectedMid))
            .First();
        Assert.Equal((ushort)3, body.Bones[midIdx * 4 + 0]);
        Assert.Equal((ushort)4, body.Bones[midIdx * 4 + 1]);
        Assert.Equal((ushort)5, body.Bones[midIdx * 4 + 2]);
        Assert.Equal((ushort)1, body.Bones[midIdx * 4 + 3]);
        Assert.InRange(body.Weights[midIdx * 4 + 0], 2f / 7f - 1e-4f, 2f / 7f + 1e-4f);
        Assert.InRange(body.Weights[midIdx * 4 + 3], 1f / 7f - 1e-4f, 1f / 7f + 1e-4f);
    }
}
