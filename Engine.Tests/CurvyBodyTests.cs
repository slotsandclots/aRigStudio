namespace Studio.Tests;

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
}
