namespace Studio.Tests;

[Trait("Category", "Slow")]
public class CurvyBodyTests
{
    [Fact]
    public void AnimeShaderDoesNotClassifyBodysuitsOrBikinisAsSkin()
    {
        var style = new MaterialStyle { Specular = 0.95f };
        Assert.True(new AnimeShader.PreparedMaterial(style, "skin_body").IsSkin);
        Assert.True(new AnimeShader.PreparedMaterial(style, "face_skin").IsSkin);
        Assert.True(new AnimeShader.PreparedMaterial(style, "acc_elf_ears_skin").IsSkin);
        Assert.True(new AnimeShader.PreparedMaterial(style, "body").IsSkin);
        Assert.False(new AnimeShader.PreparedMaterial(style, "outfit_bodysuit").IsSkin);
        Assert.False(new AnimeShader.PreparedMaterial(style, "outfit_bodysuit_trim").IsSkin);
        Assert.False(new AnimeShader.PreparedMaterial(style, "outfit_bikini_top").IsSkin);
        Assert.False(new AnimeShader.PreparedMaterial(style, "outfit_bikini_bottom").IsSkin);
        Assert.False(new AnimeShader.PreparedMaterial(style, "face_eye_iris").IsSkin);
    }

    [Fact]
    public void CurvyEliseRecipeBuildsCleanHourglassSilhouetteAndBikini()
    {
        var rig = CharacterBuilder.BuildByName("elise");
        var scene = new Scene { Model = "Empty", Recipe = "elise" };
        rig.Update(scene);

        var skin = rig.Parts.Single(p => p.Name == "skin_body");
        var top = rig.Parts.Single(p => p.Name == "outfit_bikini_top");
        var bottom = rig.Parts.Single(p => p.Name == "outfit_bikini_bottom");
        var ties = rig.Parts.Single(p => p.Name == "outfit_bikini_ties");

        Assert.True(top.Indices.Length > 30);
        Assert.True(bottom.Indices.Length > 30);
        Assert.True(ties.Indices.Length > 60);

        // All vertices, normals, and normalized skin weights are finite and valid
        foreach (var part in rig.Parts)
        {
            Assert.All(part.World, v => Assert.True(float.IsFinite(v.X + v.Y + v.Z)));
            Assert.All(part.Directions, n => Assert.True(float.IsFinite(n.X + n.Y + n.Z)));
            for (int i = 0; i < part.Vertices.Length; i++)
            {
                float sum = part.Weights[i * 4] + part.Weights[i * 4 + 1] + part.Weights[i * 4 + 2] + part.Weights[i * 4 + 3];
                Assert.Equal(1f, sum, 0.005f);
            }
        }

        // Natural curvy hourglass proportions (healthy non-pinched waist, full hips & glutes)
        var m = BodyMetrics.Measure(rig);
        Assert.True(m.WaistRadiusX >= 0.095f, $"Expected natural non-pinched waist radius >= 9.5cm, got {m.WaistRadiusX * 100f:F1}cm");
        Assert.True(m.HipRadiusX > m.WaistRadiusX * 1.25f, $"Expected hourglass hip/waist ratio > 1.25, got {m.HipRadiusX / m.WaistRadiusX:F2}");
        Assert.True(m.BackSpineZ - m.GluteRearZ > 0.130f, $"Expected full glute rear depth > 13.0cm, got {(m.BackSpineZ - m.GluteRearZ) * 100f:F1}cm");

        // Live chest/waist sliders deform bust bones together with torso (no caving-in)
        Assert.Contains(rig.Base, b => b.Name == "leftBust");
        int lBustIdx = rig.Base.FindIndex(b => b.Name == "leftBust");
        int bustVert = Enumerable.Range(0, skin.Vertices.Length)
            .First(i => Enumerable.Range(0, 4).Any(k => skin.Bones[i * 4 + k] == lBustIdx && skin.Weights[i * 4 + k] > 0.25f));
        Assert.True(skin.Torso[bustVert] > 0.80f, $"Bust vertex torso share should include leftBust, got {skin.Torso[bustVert]:F2}");
    }

    [Fact]
    public void HairFinishHandlesNullAccessoryTypeWithoutThrowing()
    {
        var recipe = CharacterRecipe.Load(CharacterRecipe.FindPath("celeste"));
        recipe.Accessories.Add(new AccessorySpec { Type = null });
        var rig = CharacterBuilder.Build(recipe);
        Assert.Contains(rig.Parts, p => p.Name == "hair");
    }

    [Theory]
    [InlineData("momo", "acc_cape_outer", "outfit_waist_belt")]
    [InlineData("nesemine", "acc_wings", "outfit_jacket")]
    public void VoluptuousReferenceRecipesBuildCleanlyWithAccessoriesAndSprings(string name, string expectedAccessory, string expectedGarment)
    {
        var rig = CharacterBuilder.BuildByName(name);
        var scene = new Scene { Model = "Empty", Recipe = name };
        rig.Update(scene);

        Assert.Contains(rig.Parts, p => p.Name == expectedAccessory);
        Assert.Contains(rig.Parts, p => p.Name == expectedGarment);
        Assert.Contains(rig.Parts, p => p.Name == "outfit_waist_buckle");
        Assert.Contains(rig.Base, b => b.Name == "leftBust");
        Assert.True(rig.Springs.Count >= 6);

        foreach (var part in rig.Parts)
        {
            Assert.All(part.World, v => Assert.True(float.IsFinite(v.X + v.Y + v.Z)));
            Assert.All(part.Directions, n => Assert.True(float.IsFinite(n.X + n.Y + n.Z)));
            for (int i = 0; i < part.Vertices.Length; i++)
            {
                float sum = part.Weights[i * 4] + part.Weights[i * 4 + 1] + part.Weights[i * 4 + 2] + part.Weights[i * 4 + 3];
                Assert.Equal(1f, sum, 0.005f);
            }
        }

        var m = BodyMetrics.Measure(rig);
        Assert.True(m.WaistRadiusX >= 0.095f, $"{name}: expected natural non-pinched waist radius >= 9.5cm, got {m.WaistRadiusX * 100f:F1}cm");
        Assert.True(m.HipRadiusX > m.WaistRadiusX * 1.25f, $"{name}: expected curvy hip/waist ratio > 1.25, got {m.HipRadiusX / m.WaistRadiusX:F2}");
        Assert.True(m.BackSpineZ - m.GluteRearZ > 0.130f, $"{name}: expected glute rear depth > 13cm, got {(m.BackSpineZ - m.GluteRearZ) * 100f:F1}cm");
    }

    [Fact]
    public void SkeletalProportionControlsProduceDistinctBodyArchetypes()
    {
        var momoRig = CharacterBuilder.BuildByName("momo");
        var neseRig = CharacterBuilder.BuildByName("nesemine");
        var mm = BodyMetrics.Measure(momoRig);
        var nm = BodyMetrics.Measure(neseRig);

        // Nesemine is genuinely more compact with a shorter torso and larger head-to-height ratio than Momo
        float momoTorso = mm.NeckY - mm.HipsY;
        float neseTorso = nm.NeckY - nm.HipsY;
        Assert.True(neseTorso < momoTorso - 0.04f, $"Expected Nesemine torso ({neseTorso:F3}m) shorter than Momo ({momoTorso:F3}m)");
        float momoHeadRatio = (mm.CrownY - mm.ChinY) / mm.Height;
        float neseHeadRatio = (nm.CrownY - nm.ChinY) / nm.Height;
        Assert.True(neseHeadRatio > momoHeadRatio + 0.015f, $"Expected Nesemine head/height ratio ({neseHeadRatio:F3}) > Momo ({momoHeadRatio:F3})");

        // Direct skeletal control verification: PelvisWidth, Stomach, ArmThickness
        var baseRecipe = CharacterRecipe.Load(CharacterRecipe.FindPath("elise"));
        baseRecipe.Body.PelvisWidth = 1.0f;
        baseRecipe.Body.Stomach = 0.0f;
        baseRecipe.Body.ArmThickness = 1.0f;
        var baseRig = CharacterBuilder.Build(baseRecipe);
        var bm = BodyMetrics.Measure(baseRig);

        var fullRecipe = CharacterRecipe.Load(CharacterRecipe.FindPath("elise"));
        fullRecipe.Body.PelvisWidth = 1.20f;
        fullRecipe.Body.Stomach = 0.60f;
        fullRecipe.Body.ArmThickness = 1.30f;
        var fullRig = CharacterBuilder.Build(fullRecipe);
        var fm = BodyMetrics.Measure(fullRig);

        Assert.True(fm.Bone("leftUpperLeg").X > bm.Bone("leftUpperLeg").X + 0.010f, "PelvisWidth should widen hip sockets");
        Assert.True(fm.Bone("leftLowerLeg").X > bm.Bone("leftLowerLeg").X + 0.005f, "PelvisWidth should widen knees along leg chain");
        Assert.True(fm.Bone("leftFoot").X > bm.Bone("leftFoot").X + 0.004f, "PelvisWidth should widen ankle/foot stance");
        Assert.True(fm.WaistRadiusX > bm.WaistRadiusX + 0.008f, "Stomach control should widen midsection naturally");
        Assert.True(fm.ArmRadius > bm.ArmRadius + 0.004f, "ArmThickness should increase arm radius");
    }

    [Theory]
    [InlineData("momo")]
    [InlineData("nesemine")]
    [InlineData("elise")]
    public void ContrappostoPoseDeformsCurvyRigsCleanly(string name)
    {
        var rig = CharacterBuilder.BuildByName(name);
        var scene = new Scene { Model = "Empty", Recipe = name };
        Poses.Apply(scene, rig, "contrapposto");
        SpringSolver.SolveStatic(scene, rig, 40);
        rig.Update(scene);

        foreach (var part in rig.Parts)
        {
            Assert.All(part.World, v => Assert.True(float.IsFinite(v.X + v.Y + v.Z)));
            Assert.All(part.Directions, n => Assert.True(float.IsFinite(n.X + n.Y + n.Z)));
        }
    }

    [Fact]
    public void ShapeBodyPresetsAndOutfitSwapWorkViaSession()
    {
        var session = new Session();
        session.Run("recipe celeste");
        float beforeTorso = BodyMetrics.Measure(session.Rig).NeckY - BodyMetrics.Measure(session.Rig).HipsY;

        session.Run("shape-body preset petite-curvy");
        var afterPreset = BodyMetrics.Measure(session.Rig);
        Assert.True(afterPreset.NeckY - afterPreset.HipsY < beforeTorso - 0.04f, "petite-curvy preset should shorten torso skeleton");
        Assert.Equal(1.08f, session.Scene.Design!.Body.Head, 0.001f);

        session.Run("shape-body stomach 0.65 pelvis 1.20 arms 1.25");
        Assert.Equal(0.65f, session.Scene.Design!.Body.Stomach, 0.001f);
        Assert.Equal(1.20f, session.Scene.Design!.Body.PelvisWidth, 0.001f);
        Assert.Equal(1.25f, session.Scene.Design!.Body.ArmThickness, 0.001f);

        session.Run("outfit-from elise");
        Assert.Contains(session.Rig.Parts, p => p.Name == "outfit_bikini_top");
        Assert.Contains(session.Rig.Parts, p => p.Name == "outfit_bikini_bottom");

        session.Run("outfit-from momo");
        Assert.Contains(session.Rig.Parts, p => p.Name == "acc_cape_outer");
        Assert.Contains(session.Rig.Parts, p => p.Name == "outfit_waist_belt");

        session.Run("base-vrm default");
        Assert.Null(session.Scene.Design!.BaseVrmPath);
    }

    [Fact]
    public void WingSpringChainsStaySpreadAfterPhysicsSettle()
    {
        var recipe = CharacterRecipe.Load(CharacterRecipe.FindPath("nesemine"));
        var rig = CharacterBuilder.Build(recipe);

        var leftChain = Assert.Single(rig.Springs, c => c.Name == "wing_left_spring");
        var rightChain = Assert.Single(rig.Springs, c => c.Name == "wing_right_spring");
        Assert.Equal(["wing_left_0", "wing_left_1", "wing_left_2"], leftChain.Bones);
        Assert.Equal(["wing_right_0", "wing_right_1", "wing_right_2"], rightChain.Bones);

        var wings = Assert.Single(rig.Parts, p => p.Name == "acc_wings");
        float restMinX = wings.Vertices.Min(v => v.X);
        float restMaxX = wings.Vertices.Max(v => v.X);
        float restSpan = restMaxX - restMinX;
        float restAvgY = wings.Vertices.Average(v => v.Y);

        var scene = new Scene { Design = recipe };
        Poses.Apply(scene, rig, "contrapposto");
        SpringSolver.SolveStatic(scene, rig, 40);
        rig.Update(scene);

        float settledSpan = wings.World.Max(v => v.X) - wings.World.Min(v => v.X);
        float settledAvgY = wings.World.Average(v => v.Y);

        Assert.True(settledSpan >= restSpan * 0.85f,
            $"Settled wings should stay spread (>=85% of rest span {restSpan:F3}m), got {settledSpan:F3}m");
        Assert.True(MathF.Abs(settledAvgY - restAvgY) < 0.12f,
            $"Settled wings should stay lifted near rest height {restAvgY:F3}m, got {settledAvgY:F3}m");
        Assert.All(wings.World, v => Assert.True(float.IsFinite(v.X + v.Y + v.Z)));
    }

    [Fact]
    public void CurvyAwarePosesAdaptToBodyProportions()
    {
        var slimRecipe = CharacterRecipe.Load(CharacterRecipe.FindPath("celeste"));
        BodyPresets.ApplyPreset(slimRecipe.Body, "tall-slender");
        var curvyRecipe = CharacterRecipe.Load(CharacterRecipe.FindPath("momo"));
        var slimRig = CharacterBuilder.Build(slimRecipe);
        var curvyRig = CharacterBuilder.Build(curvyRecipe);

        string[] poses = ["hands-on-hips", "pinup", "seated", "walk"];
        foreach (string pose in poses)
        {
            Assert.True(Poses.IsPreset(pose), $"Expected {pose} to be a registered pose preset");
            var s = new Scene { Design = curvyRecipe };
            Assert.True(Poses.Apply(s, curvyRig, pose));
            SpringSolver.SolveStatic(s, curvyRig, 12);
            curvyRig.Update(s);
            foreach (var part in curvyRig.Parts)
                Assert.All(part.World, v => Assert.True(float.IsFinite(v.X + v.Y + v.Z)));
        }

        // Verify curvy clearance actually adapts: Momo's fuller hips/thighs produce wider abduction than a slender base.
        var slimM = BodyMetrics.Measure(slimRig);
        var curvyM = BodyMetrics.Measure(curvyRig);
        var slimScene = new Scene { Design = slimRecipe };
        var curvyScene = new Scene { Design = curvyRecipe };
        Poses.Apply(slimScene, slimRig, "hands-on-hips");
        Poses.Apply(curvyScene, curvyRig, "hands-on-hips");
        Assert.True(curvyScene.Values["r/leftUpperArm/z"] > slimScene.Values["r/leftUpperArm/z"] + 1f,
            $"Curvy hands-on-hips should raise upper arm angle more to clear wider hips (slim={slimScene.Values["r/leftUpperArm/z"]:F2}, curvy={curvyScene.Values["r/leftUpperArm/z"]:F2}, hipR={slimM.HipRadiusX:F3}->{curvyM.HipRadiusX:F3})");

        Poses.Apply(slimScene, slimRig, "seated");
        Poses.Apply(curvyScene, curvyRig, "seated");
        Assert.True(curvyScene.Values["r/leftUpperLeg/z"] > slimScene.Values["r/leftUpperLeg/z"] + 1f,
            $"Curvy seated pose should abduct thighs wider (slim={slimScene.Values["r/leftUpperLeg/z"]:F2}, curvy={curvyScene.Values["r/leftUpperLeg/z"]:F2}, thighR={slimM.ThighRadius:F3}->{curvyM.ThighRadius:F3}, hipR={slimM.HipRadiusX:F3}->{curvyM.HipRadiusX:F3}, h={slimM.Height:F3}->{curvyM.Height:F3})");
    }

    [Fact]
    public void EliseBikiniStrapsHugClavicleAndProfileIsBalanced()
    {
        var recipe = CharacterRecipe.Load(CharacterRecipe.FindPath("elise"));
        var rig = CharacterBuilder.Build(recipe);
        var m = BodyMetrics.Measure(rig);
        var ties = Assert.Single(rig.Parts, p => p.Name == "outfit_bikini_ties");
        var skin = Assert.Single(rig.Parts, p => p.Name == "skin_body");

        // Halter straps rising from the cups across the front collarbones must stay wide over the clavicles
        // (never pinching inward to x < 0.030m in front of the throat like a coat-hanger kink).
        var frontClavicleVerts = ties.Vertices
            .Where(v => v.Y > m.UpperChestY + 0.06f && v.Y < m.NeckY - 0.015f && v.Z > m.BackSpineZ + 0.02f)
            .ToArray();
        Assert.NotEmpty(frontClavicleVerts);
        float minFrontClavX = frontClavicleVerts.Min(v => MathF.Abs(v.X));
        Assert.True(minFrontClavX >= 0.032f,
            $"Front halter straps should sweep smoothly across the collarbones without pinching into the throat (min |x|={minFrontClavX:F3}m)");

        // Waist-to-hip ratio should stay in a natural athletic-curvy hourglass range (no extreme pinched shelf).
        float ratio = m.HipRadiusX / MathF.Max(0.01f, m.WaistRadiusX);
        Assert.InRange(ratio, 1.30f, 1.85f);

        // Front mid-abdomen should remain sleek and not protrude heavily past the front lower pelvis.
        var bikiniBot = Assert.Single(rig.Parts, p => p.Name == "outfit_bikini_bottom");
        float midBellyY = (m.HipsY + m.WaistY) * 0.5f;
        float bellyMaxZ = skin.Vertices.Where(v => MathF.Abs(v.Y - midBellyY) < 0.025f && MathF.Abs(v.X) < 0.10f).Max(v => v.Z);
        float pelvisMaxZ = skin.Vertices.Concat(bikiniBot.Vertices)
            .Where(v => MathF.Abs(v.Y - (m.HipsY - 0.03f)) < 0.025f && MathF.Abs(v.X) < 0.10f)
            .Max(v => v.Z);
        Assert.True(bellyMaxZ <= pelvisMaxZ + 0.025f,
            $"Elise abdomen should remain sleek and natural (bellyZ={bellyMaxZ:F3}m vs pelvisZ={pelvisMaxZ:F3}m)");
    }
}
