namespace Studio.Tests;

[Trait("Category", "Slow")]
public class RecipeCharacterTests
{
    [Fact]
    public void VrmBaseLoadsWith55Bones56MorphsPlusZFacingAndZeroHoles()
    {
        var rig = VrmLoader.LoadBase(new BodySpec { Height = 1.66f });
        var scene = new Scene { Model = "Empty" };
        rig.Update(scene);

        // Exact 55-bone humanoid hierarchy (root + 54 VRM humanoid bones)
        Assert.Equal(55, rig.Base.Count);
        Assert.Equal("root", rig.Base[0].Name);
        Assert.Contains(rig.Base, b => b.Name == "upperChest");
        Assert.Contains(rig.Base, b => b.Name == "leftEye");
        Assert.Contains(rig.Base, b => b.Name == "leftIndexDistal");
        Assert.Contains(rig.Base, b => b.Name == "rightToes");

        // All 56 facial morph targets preserved with stripped prefix
        Assert.Equal(56, rig.Expressions.Length);
        Assert.Contains("ALL_Joy", rig.Expressions);
        Assert.Contains("EYE_Close", rig.Expressions);
        Assert.Contains("MTH_A", rig.Expressions);

        // Faces +Z (eyes are forward of head center, left side is +X)
        Assert.True(rig.Rest["leftEye"].Z > rig.Rest["head"].Z, "Eyes should face +Z");
        Assert.True(rig.Rest["leftEye"].X > 0f, "Left eye should be on +X");
        Assert.True(rig.Rest["rightEye"].X < 0f, "Right eye should be on -X");

        // Body skin merged, OPAQUE, zero transparent cutout pixels (holes eliminated!)
        var skin = rig.Parts.Single(p => p.Name == "skin_body");
        Assert.Equal("OPAQUE", skin.Alpha);
        Assert.Equal("Skin", skin.MaterialGroup);
        Assert.NotNull(skin.Pixels);
        Assert.All(skin.Pixels!, px => Assert.Equal(255, (px >>> 24) & 255));

        // Brow/eyeline/eyelash tagged with RenderLayer == 2 and OverHairAlpha >= 0.55
        var brow = rig.Parts.Single(p => p.Name == "face_brow");
        Assert.Equal(2, brow.Style?.RenderLayer);
        Assert.True(brow.Style!.OverHairAlpha >= 0.55f);

        // Zero NaN/Infinity vertices or normals & every vertex weight sums to 1
        foreach (var part in rig.Parts)
        {
            Assert.All(part.World, v => Assert.True(float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z)));
            Assert.All(part.Directions, n => Assert.True(float.IsFinite(n.X) && float.IsFinite(n.Y) && float.IsFinite(n.Z)));
            for (int i = 0; i < part.Vertices.Length; i++)
            {
                float sum = part.Weights[i * 4] + part.Weights[i * 4 + 1] + part.Weights[i * 4 + 2] + part.Weights[i * 4 + 3];
                Assert.Equal(1f, sum, 0.005f);
            }
        }
    }

    [Theory]
    [InlineData("test-halo", 6, 4, true)]
    [InlineData("vesper", 4, 3, false)]
    public void ShowcaseRecipesBuildWithSpringBonesMaterialGroupsAndCleanSkinCulling(string name, int minHairChains, int minSpringBonesPerHair, bool expectHalo)
    {
        var baseRig = VrmLoader.LoadBase();
        int baseSkinTris = baseRig.Parts.Single(p => p.Name == "skin_body").Indices.Length / 3;

        var rig = CharacterBuilder.BuildByName(name);
        var scene = new Scene { Model = "Empty", Recipe = name };
        rig.Update(scene);

        Assert.True(rig.Procedural);
        Assert.Equal(56, rig.Expressions.Length);

        // 55 humanoid bones + hair chains + accessory spring bones (rabbit ears / pom tail / 6-bone spade tail)
        int expectedExtraMin = minHairChains * minSpringBonesPerHair + (expectHalo ? 5 : 6);
        Assert.True(rig.Base.Count >= 55 + expectedExtraMin, $"{name} bone count {rig.Base.Count} too low");
        Assert.True(rig.Springs.Count >= minHairChains + 1, $"{name} spring chain count {rig.Springs.Count} too low");
        Assert.True(rig.Colliders.Count >= 5, $"{name} colliders missing");

        // All SpringChain bone names must exist in rig.Base
        var boneSet = rig.Base.Select(b => b.Name).ToHashSet();
        foreach (var sc in rig.Springs)
        {
            Assert.NotEmpty(sc.Bones);
            Assert.All(sc.Bones, bn => Assert.Contains(bn, boneSet));
        }

        // MaterialGroup budget <= 5 groups (Skin, Face, Hair, Outfit, Accessories)
        var groups = rig.Parts.Select(p => p.MaterialGroup).Distinct().ToArray();
        Assert.True(groups.Length <= 5, $"Expected <= 5 MaterialGroups, got: {string.Join(", ", groups)}");
        Assert.DoesNotContain("", groups);

        // Geometric under-skin culling removed interior triangles under opaque garments
        var skin = rig.Parts.Single(p => p.Name == "skin_body");
        int culledSkinTris = skin.Indices.Length / 3;
        Assert.True(culledSkinTris < baseSkinTris - 100, $"Expected opaque garment under-skin culling ({culledSkinTris} vs {baseSkinTris})");

        if (expectHalo)
        {
            // Celeste: emissive halo, sheer stockings (BLEND, skin preserved under legs!), rabbit ear springs, pom tail
            var halo = rig.Parts.Single(p => p.Name == "acc_halo_gold");
            Assert.True(halo.Style!.Emissive >= 1.2f);
            Assert.False(halo.Style.Outline);
            var stockings = rig.Parts.Single(p => p.Name == "outfit_stockings");
            Assert.Equal("BLEND", stockings.Alpha);
            Assert.InRange(stockings.Style!.Opacity, 0.50f, 0.75f);
            // Verify skin triangles remain underneath stockings on thighs/shins
            float kneeY = rig.Rest["leftLowerLeg"].Y;
            int legSkinTris = CountTrisInYBand(skin, kneeY - 0.10f, kneeY + 0.15f);
            Assert.True(legSkinTris > 50, "Skin under sheer stockings must be preserved!");
        }
        else
        {
            // Vesper: contrasting under-hair, fishnet sleeves (BLEND, skin preserved on arms!), vermilion lining, modest under-shorts, 6-bone spade tail
            Assert.Contains(rig.Parts, p => p.Name == "hair_under");
            Assert.Contains(rig.Parts, p => p.Name == "outfit_skirt_lining");
            Assert.Contains(rig.Parts, p => p.Name == "outfit_under_shorts");
            var fishnet = rig.Parts.Single(p => p.Name == "outfit_fishnet_sleeves");
            Assert.Equal("BLEND", fishnet.Alpha);
            Assert.Contains(rig.Base, b => b.Name == "tail_0");
            Assert.Contains(rig.Base, b => b.Name == "tail_5");
            // Verify skin triangles remain on upper arm under fishnet sleeves
            float armX = MathF.Abs(rig.Rest["leftLowerArm"].X);
            int armSkinTris = CountTrisInAbsXBand(skin, armX - 0.12f, armX - 0.02f);
            Assert.True(armSkinTris > 30, "Skin under fishnet sleeves must be preserved!");
        }

        // Shoe soles must sit flush on floor y == 0 (within 5mm) for clean floor reflection & shadow contact
        var sole = rig.Parts.Single(p => p.Name == "outfit_shoes_sole");
        float soleMinY = sole.Vertices.Min(v => v.Y);
        Assert.InRange(soleMinY, -0.005f, 0.005f);

        // Body skin texture must have zero chalk-white/dark VRoid knee-sock pixels (all pixels warm skin tone)
        Assert.NotNull(skin.Pixels);
        Assert.All(skin.Pixels!, px =>
        {
            int r = (px >> 16) & 255, g = (px >> 8) & 255, b = px & 255;
            Assert.True(r >= 150 && r >= g && g >= b - 4, $"Unexpected non-skin pixel RGB({r},{g},{b}) in skin_body");
        });

        // Verify all vertices & normals finite and all weights valid after posing
        scene.Values["r/leftUpperArm/z"] = -50f;
        scene.Values["r/rightUpperArm/z"] = 50f;
        scene.Values["f/ALL_Joy"] = 0.65f;
        rig.Update(scene);
        foreach (var part in rig.Parts)
        {
            Assert.All(part.World, v => Assert.True(float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z)));
            Assert.All(part.Directions, n => Assert.True(float.IsFinite(n.X) && float.IsFinite(n.Y) && float.IsFinite(n.Z)));
            for (int i = 0; i < part.Bones.Length; i++)
                Assert.True(part.Bones[i] < rig.Base.Count, $"{part.Name} bone index {part.Bones[i]} out of range {rig.Base.Count}");
        }
    }

    [Theory]
    [InlineData("celeste")]
    [InlineData("vesper")]
    [InlineData("nyx")]
    [InlineData("lyra")]
    public void SessionRecipeCommandBuildsPosesSavesAndRendersTurnaround(string name)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "arig-recipe-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var session = new Session { Folder = tempDir };
            session.Run($"recipe {name}");
            Assert.Equal("Empty", session.Scene.Model);
            Assert.Equal(name, session.Scene.Recipe);
            Assert.True(session.Rig.Procedural);
            Assert.NotEmpty(session.Rig.Springs);

            session.Run("face Joy 0.6");
            session.Run("save test.arig");
            session.Run("open test.arig");
            Assert.Equal(name, session.Scene.Recipe);
            Assert.True(session.Rig.Base.Count > 55);

            session.Run("sheet turnaround.png");
            string sheetPath = Path.Combine(tempDir, "turnaround.png");
            Assert.True(File.Exists(sheetPath));
            var (pixels, w, h) = Png.Read(File.ReadAllBytes(sheetPath));
            Assert.True(w > 500 && h > 400);
            Assert.True(pixels.Distinct().Count() > 50);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void ShowcaseRecipesPopulateTactileMaterialFinishes()
    {
        var celeste = CharacterBuilder.BuildByName("test-halo");
        var cSkin = celeste.Parts.Single(p => p.Name == "skin_body").Style!;
        var cFace = celeste.Parts.Single(p => p.Name == "face_skin").Style!;
        var cSuit = celeste.Parts.Single(p => p.Name == "outfit_bodysuit").Style!;
        var cPumps = celeste.Parts.Single(p => p.Name == "outfit_shoes").Style!;
        var cGloves = celeste.Parts.Single(p => p.Name == "outfit_gloves").Style!;
        var cChoker = celeste.Parts.Single(p => p.Name == "acc_choker").Style!;
        var cHalo = celeste.Parts.Single(p => p.Name == "acc_halo_gold").Style!;
        var cTrim = celeste.Parts.Single(p => p.Name == "outfit_bodysuit_trim").Style!;

        Assert.InRange(cSkin.Sss, 0.55f, 0.75f);
        Assert.Equal(cSkin.Sss, cFace.Sss, 0.001f);
        Assert.True(cSuit.Clearcoat >= 0.85f && cSuit.ClearcoatRoughness <= 0.08f);
        Assert.True(cPumps.Clearcoat >= 0.85f);
        Assert.True(cGloves.Sheen >= 0.55f);
        Assert.True(cChoker.Sheen >= 0.55f);
        Assert.True(cHalo.Iridescence >= 0.65f);
        Assert.True(cTrim.Anisotropy >= 0.65f && cTrim.Metallic >= 0.85f);

        var vesper = CharacterBuilder.BuildByName("vesper");
        var vSkin = vesper.Parts.Single(p => p.Name == "skin_body").Style!;
        var vCorset = vesper.Parts.Single(p => p.Name == "outfit_corset").Style!;
        var vShoes = vesper.Parts.Single(p => p.Name == "outfit_shoes").Style!;
        var vSkirt = vesper.Parts.Single(p => p.Name == "outfit_skirt").Style!;
        var vFishnet = vesper.Parts.Single(p => p.Name == "outfit_fishnet_sleeves").Style!;
        var vHardware = vesper.Parts.Single(p => p.Name == "outfit_corset_hardware").Style!;
        var vGems = vesper.Parts.Single(p => p.Name == "acc_garter_gems").Style!;
        var vBlade = vesper.Parts.Single(p => p.Name == "acc_spade_tail_tip").Style!;
        var vEars = vesper.Parts.Single(p => p.Name == "acc_rogue_ears_inner").Style!;

        Assert.InRange(vSkin.Sss, 0.45f, 0.65f);
        Assert.InRange(vEars.Sss, 0.45f, 0.65f);
        Assert.True(vCorset.Clearcoat >= 0.88f && vCorset.ClearcoatRoughness <= 0.08f);
        Assert.True(vShoes.Clearcoat >= 0.88f);
        Assert.True(vSkirt.Sheen >= 0.35f);
        Assert.True(vFishnet.Sheen >= 0.30f);
        Assert.True(vHardware.Anisotropy >= 0.70f && vHardware.Metallic >= 0.90f);
        Assert.True(vGems.Iridescence >= 0.60f && vGems.Clearcoat >= 0.70f);
        Assert.True(vBlade.Iridescence >= 0.60f && vBlade.Clearcoat >= 0.70f);
    }

    [Fact]
    public void PonytailFixtureBuildsPonytailTanSkinDecalFishnetTightsAndReticleHalo()
    {
        var rig = CharacterBuilder.BuildByName("test-ponytail");
        var scene = new Scene { Model = "Empty", Recipe = "test-ponytail" };
        rig.Update(scene);

        Assert.True(rig.Procedural);
        Assert.Equal(56, rig.Expressions.Length);
        // 55 humanoid + 6x4 pony_* + 4 bunny ear + 1 pom tail = 84 bones
        Assert.True(rig.Base.Count >= 84, $"Expected >= 84 bones for Nyx, got {rig.Base.Count}");
        Assert.True(rig.Base.Count(b => b.Name.StartsWith("pony_")) >= 24, "Expected 6x4 pony_* bone chains");
        Assert.True(rig.Springs.Count(s => s.Name.StartsWith("pony_")) >= 6, "Expected 6 pony_* SpringChains");

        var groups = rig.Parts.Select(p => p.MaterialGroup).Distinct().ToArray();
        Assert.True(groups.Length <= 5, $"Expected <= 5 MaterialGroups, got: {string.Join(", ", groups)}");

        // Warm tan anime skin (clearly darker than porcelain Celeste) + dark stencil "12" decal pixels stamped on left deltoid
        var skin = rig.Parts.Single(p => p.Name == "skin_body");
        Assert.NotNull(skin.Pixels);
        double meanLuma = skin.Pixels!.Average(px => 0.299 * ((px >> 16) & 255) + 0.587 * ((px >> 8) & 255) + 0.114 * (px & 255));
        Assert.InRange(meanLuma, 95.0, 165.0);
        int darkDecalPixels = skin.Pixels!.Count(px => ((px >> 16) & 255) < 95 && ((px >> 8) & 255) < 80);
        Assert.True(darkDecalPixels >= 15, $"Expected stamped '12' arm decal pixels on Nyx skin_body, found {darkDecalPixels}");

        // Full-leg fishnet tights (BLEND, skin preserved underneath on legs!)
        var fishnet = rig.Parts.Single(p => p.Name == "outfit_fishnet_tights");
        Assert.Equal("BLEND", fishnet.Alpha);
        float kneeY = rig.Rest["leftLowerLeg"].Y;
        Assert.True(CountTrisInYBand(skin, kneeY - 0.12f, kneeY + 0.18f) > 50, "Skin under full-leg fishnet tights must be preserved!");

        // Signature Nyx sculpted parts
        Assert.Contains(rig.Parts, p => p.Name == "outfit_bodysuit_lace");
        Assert.Contains(rig.Parts, p => p.Name == "outfit_bodysuit_lacing");
        Assert.Contains(rig.Parts, p => p.Name == "outfit_glove_cuff");
        Assert.Contains(rig.Parts, p => p.Name == "outfit_glove_studs");
        Assert.Contains(rig.Parts, p => p.Name == "acc_reticle_halo");
        Assert.Contains(rig.Parts, p => p.Name == "acc_collar");
        Assert.Contains(rig.Parts, p => p.Name == "acc_rabbit_ears");
        Assert.Contains(rig.Parts, p => p.Name == "acc_pom_tail");

        // Shoe soles flush at y == 0
        var sole = rig.Parts.Single(p => p.Name == "outfit_shoes_sole");
        Assert.InRange(sole.Vertices.Min(v => v.Y), -0.005f, 0.005f);

        // Phase 3 Iter 2: ZERO cylindrical UV-wrap seam glitches on fishnet tights (every tri maxU-minU <= 0.50)!
        AssertZeroCylindricalUvSeamWrap(fishnet);
        // Phase 3 Iter 2: Nyx side-hip cyan lacing hugs bodysuit tightly (zero floating wires > 1.8cm off suit!)
        var suit = rig.Parts.Single(p => p.Name == "outfit_bodysuit");
        var lacing = rig.Parts.Single(p => p.Name == "outfit_bodysuit_lacing");
        AssertMaxDistanceToSurface(lacing, suit, 0.018f);
    }

    [Fact]
    public void StrapsFixtureBuildsTwintailsGlossyBronzeSkinElfEarsBlindfoldHarnessAndShackles()
    {
        var rig = CharacterBuilder.BuildByName("test-straps");
        var scene = new Scene { Model = "Empty", Recipe = "test-straps" };
        rig.Update(scene);

        Assert.True(rig.Procedural);
        Assert.Equal(56, rig.Expressions.Length);
        // 55 humanoid + 2 x (3x4) twintail_l/r_* = 79 bones
        Assert.True(rig.Base.Count >= 79, $"Expected >= 79 bones for Lyra, got {rig.Base.Count}");
        Assert.True(rig.Base.Count(b => b.Name.StartsWith("twintail_l_")) >= 12);
        Assert.True(rig.Base.Count(b => b.Name.StartsWith("twintail_r_")) >= 12);
        Assert.True(rig.Springs.Count(s => s.Name.StartsWith("twintail_")) >= 6);

        var groups = rig.Parts.Select(p => p.MaterialGroup).Distinct().ToArray();
        Assert.True(groups.Length <= 5, $"Expected <= 5 MaterialGroups, got: {string.Join(", ", groups)}");

        // Glossy satin bronze skin finish
        var skin = rig.Parts.Single(p => p.Name == "skin_body");
        Assert.NotNull(skin.Style);
        Assert.True(skin.Style!.Roughness <= 0.35f && skin.Style.Specular >= 0.60f && skin.Style.Clearcoat >= 0.25f);
        double meanLuma = skin.Pixels!.Average(px => 0.299 * ((px >> 16) & 255) + 0.587 * ((px >> 8) & 255) + 0.114 * (px & 255));
        Assert.InRange(meanLuma, 105.0, 178.0);

        // Long bronze elf ears matched to warm bronze skin + SSS
        var elfEars = rig.Parts.Single(p => p.Name == "acc_elf_ears_skin");
        Assert.True(elfEars.Style!.Sss >= 0.65f);
        int er = (elfEars.Color >> 16) & 255, eg = (elfEars.Color >> 8) & 255, eb = elfEars.Color & 255;
        Assert.True(er > 140 && er > eg && eg > eb, $"Elf ears should match warm bronze skin, got RGB({er},{eg},{eb})");

        // Blindfold present & disables over-hair brow/eyeline ghosting
        Assert.Contains(rig.Parts, p => p.Name == "acc_blindfold");
        var brow = rig.Parts.Single(p => p.Name == "face_brow");
        Assert.Equal(0, brow.Style!.RenderLayer);

        // Thigh-high fishnet stockings (BLEND, skin preserved underneath!) + 3D white ruffled top lace
        var fishnet = rig.Parts.Single(p => p.Name == "outfit_fishnet_stockings");
        Assert.Equal("BLEND", fishnet.Alpha);
        float kneeY = rig.Rest["leftLowerLeg"].Y;
        Assert.True(CountTrisInYBand(skin, kneeY - 0.12f, kneeY + 0.18f) > 50, "Skin under thigh-high fishnet stockings must be preserved!");
        Assert.Contains(rig.Parts, p => p.Name == "outfit_stocking_lace");

        // Signature Lyra sculpted parts
        Assert.Contains(rig.Parts, p => p.Name == "acc_twintail_scrunchie_red");
        Assert.Contains(rig.Parts, p => p.Name == "acc_twintail_scrunchie_lace");
        Assert.Contains(rig.Parts, p => p.Name == "acc_headband_lace");
        Assert.Contains(rig.Parts, p => p.Name == "outfit_harness");
        Assert.Contains(rig.Parts, p => p.Name == "outfit_harness_metal");
        Assert.Contains(rig.Parts, p => p.Name == "outfit_wrist_shackles");
        Assert.Contains(rig.Parts, p => p.Name == "outfit_ankle_shackles");
        Assert.Contains(rig.Parts, p => p.Name == "acc_thigh_garter");

        // Shoe soles flush at y == 0
        var sole = rig.Parts.Single(p => p.Name == "outfit_shoes_sole");
        Assert.InRange(sole.Vertices.Min(v => v.Y), -0.005f, 0.005f);

        // Phase 3 Iter 2: ZERO cylindrical UV-wrap seam glitches on fishnet stockings!
        AssertZeroCylindricalUvSeamWrap(fishnet);
        // Phase 3 Iter 2: Lyra thigh garter, hip belt & arm harness hug skin_body tightly (ZERO floating hardware!)
        var garter = rig.Parts.Single(p => p.Name == "acc_thigh_garter");
        AssertMaxDistanceToSurface(garter, skin, 0.014f);
        var armHarness = rig.Parts.Single(p => p.Name == "outfit_harness_arms");
        AssertMaxDistanceToSurface(armHarness, skin, 0.014f);
    }

    [Theory]
    [InlineData("celeste", 0.025f, true)]
    [InlineData("test-ponytail", 0.025f, true)]
    [InlineData("test-straps", 0.028f, true)]
    [InlineData("vesper", 0.012f, false)]
    public void Phase4CurvyAnatomyBuildsDualLobeBustCleavageHourglassHipsTaperedThighsAndBustBones(string name, float minCleavageDepth, bool expectLargeBust)
    {
        var slimBase = VrmLoader.LoadBase(new BodySpec { Height = 1.67f, Bust = 1.0f, Waist = 1.0f, Hips = 1.0f, Thighs = 1.0f, Glutes = 1.0f });
        var slimM = BodyMetrics.Measure(slimBase);

        var recipe = CharacterRecipe.Load(CharacterRecipe.FindPath(name));
        var shapedBodyRig = VrmLoader.LoadBase(recipe.Body, recipe.Face);
        var shapedM = BodyMetrics.Measure(shapedBodyRig);

        // 1. Measurable dual-lobe bust projection & TRUE 3D cleavage recess (sternumZ strictly recessed behind bustPeakZ!)
        if (expectLargeBust)
            Assert.True(shapedM.BustPeakZ > slimM.BustPeakZ + 0.022f, $"{name} bust projection too small ({shapedM.BustPeakZ:F3} vs slim {slimM.BustPeakZ:F3})");
        float cleavageDepth = shapedM.BustPeakZ - shapedM.SternumZ;
        Assert.True(cleavageDepth >= minCleavageDepth, $"{name} cleavage depth {cleavageDepth * 1000f:F1}mm < {minCleavageDepth * 1000f:F1}mm");

        // Keep a moderate taper in new starting designs. Hip and thigh sliders
        // overlap at the pelvis, so check the resulting geometry together.
        Assert.InRange(shapedM.HipRadiusX / shapedM.WaistRadiusX, 1.50f, 1.72f);
        Assert.True(shapedM.ThighRadius > slimM.ThighRadius);

        // Exercise the previous, wider sculpt separately. Artists must still
        // be able to build that shape and reopen existing recipe snapshots.
        (recipe.Body.Hips, recipe.Body.Thighs, recipe.Body.Glutes, recipe.Body.Waist) = name switch
        {
            "test-straps" => (1.28f, 1.30f, 1.28f, .89f),
            "test-ponytail" => (1.22f, 1.26f, 1.24f, .90f),
            "celeste" => (1.24f, 1.26f, 1.24f, .90f),
            "vesper" => (1.24f, 1.20f, 1.24f, .92f),
            _ => throw new ArgumentException(name)
        };
        var wide = BodyMetrics.Measure(VrmLoader.LoadBase(recipe.Body, recipe.Face));
        float curvyRatio = wide.HipRadiusX / MathF.Max(0.05f, wide.WaistRadiusX);
        float slimRatio = slimM.HipRadiusX / MathF.Max(0.05f, slimM.WaistRadiusX);
        Assert.True(curvyRatio > slimRatio + 0.25f, $"{name} hip/waist ratio {curvyRatio:F2} not curvier than slim {slimRatio:F2}");

        // 3. Tapered plush thighs: upper/mid thigh fuller than slim base while ankles remain slender!
        Assert.True(wide.ThighRadius > slimM.ThighRadius + 0.008f, $"{name} thigh radius {wide.ThighRadius:F3} not plusher than slim {slimM.ThighRadius:F3}");

        // 4. Full character build includes leftBust & rightBust soft-body bones + damped SpringChains + valid normalized weights
        var rig = CharacterBuilder.BuildByName(name);
        Assert.Contains(rig.Base, b => b.Name == "leftBust" && b.Parent == "upperChest");
        Assert.Contains(rig.Base, b => b.Name == "rightBust" && b.Parent == "upperChest");
        Assert.Contains(rig.Springs, s => s.Name == "leftBust_spring");
        Assert.Contains(rig.Springs, s => s.Name == "rightBust_spring");

        var scene = new Scene { Model = "Empty", Recipe = name };
        Poses.Apply(scene, rig, "apose");
        rig.Update(scene);
        foreach (var part in rig.Parts)
        {
            Assert.All(part.World, v => Assert.True(float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z)));
            for (int i = 0; i < part.Vertices.Length; i++)
            {
                float sum = part.Weights[i * 4] + part.Weights[i * 4 + 1] + part.Weights[i * 4 + 2] + part.Weights[i * 4 + 3];
                Assert.Equal(1f, sum, 0.006f);
            }
        }
    }

    static void AssertZeroCylindricalUvSeamWrap(Surface s)
    {
        for (int t = 0; t + 2 < s.Indices.Length; t += 3)
        {
            float u0 = s.Uv[s.Indices[t]].X, u1 = s.Uv[s.Indices[t + 1]].X, u2 = s.Uv[s.Indices[t + 2]].X;
            float span = MathF.Max(u0, MathF.Max(u1, u2)) - MathF.Min(u0, MathF.Min(u1, u2));
            Assert.True(span <= 0.501f, $"{s.Name} has UV-wrap seam triangle spanning {span:F3}!");
        }
    }

    static void AssertMaxDistanceToSurface(Surface part, Surface target, float maxMeters)
    {
        float maxD = 0f;
        foreach (var v in part.Vertices)
        {
            var hit = GarmentGenerator.ProjectOntoSurface(target, v);
            maxD = MathF.Max(maxD, MathF.Sqrt(hit.DistSq));
        }
        Assert.True(maxD <= maxMeters, $"{part.Name} floats {maxD * 1000f:F1}mm off {target.Name} (limit {maxMeters * 1000f:F1}mm)");
    }

    static int CountTrisInYBand(Surface s, float yMin, float yMax)
    {
        int c = 0;
        for (int i = 0; i < s.Indices.Length; i += 3)
        {
            float y = (s.Vertices[s.Indices[i]].Y + s.Vertices[s.Indices[i + 1]].Y + s.Vertices[s.Indices[i + 2]].Y) / 3f;
            if (y >= yMin && y <= yMax) c++;
        }
        return c;
    }

    static int CountTrisInAbsXBand(Surface s, float xMin, float xMax)
    {
        int c = 0;
        for (int i = 0; i < s.Indices.Length; i += 3)
        {
            float x = (MathF.Abs(s.Vertices[s.Indices[i]].X) + MathF.Abs(s.Vertices[s.Indices[i + 1]].X) + MathF.Abs(s.Vertices[s.Indices[i + 2]].X)) / 3f;
            if (x >= xMin && x <= xMax) c++;
        }
        return c;
    }
}
