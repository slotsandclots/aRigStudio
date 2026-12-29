namespace Studio;

public static class AccessoryGenerator
{
    public static void Generate(Rig rig, CharacterRecipe recipe, BodyMetrics m)
    {
        if (recipe.Accessories == null || recipe.Accessories.Count == 0) return;
        int idx = 0;
        foreach (var spec in recipe.Accessories)
        {
            idx++;
            string type = (spec.Type ?? "").Trim().ToLowerInvariant();
            switch (type)
            {
                case "halo":
                    BuildAstralHalo(rig, spec, m);
                    break;
                case "reticlehalo":
                    BuildReticleHalo(rig, spec, m);
                    break;
                case "rabbitears":
                    BuildRabbitEars(rig, spec, m);
                    break;
                case "rogueears":
                    BuildRogueEars(rig, spec, m);
                    break;
                case "elfears":
                    BuildElfEars(rig, recipe, spec, m);
                    break;
                case "blindfold":
                    BuildBlindfold(rig, spec, m);
                    break;
                case "laceheadband":
                    BuildLaceHeadband(rig, spec, m);
                    break;
                case "pomtail":
                    BuildPomTail(rig, spec, m, recipe);
                    break;
                case "spadetail":
                    BuildSpadeTail(rig, spec, m);
                    break;
                case "neckbow":
                    BuildNeckBow(rig, spec, m);
                    break;
                case "collarbow":
                    BuildCollarBow(rig, spec, m);
                    break;
                case "spikedchoker":
                    BuildSpikedChoker(rig, spec, m);
                    break;
                case "mothwings":
                    MothParts.BuildWings(rig, spec, m);
                    break;
                case "mothantennae":
                    MothParts.BuildAntennae(rig, spec, m);
                    break;
                case "fluffcollar":
                    MothParts.BuildFluffCollar(rig, spec, m);
                    break;
                case "sunpin":
                    MothParts.BuildSunPin(rig, spec, m);
                    break;
                case "lyre":
                    MothParts.BuildLyre(rig, spec, m);
                    break;
                case "moonpin":
                    MothParts.BuildMoonPin(rig, spec, m);
                    break;
                case "thighgarter":
                    BuildThighGarter(rig, spec, m);
                    break;
                case "featherwings":
                    BuildFeatherWings(rig, spec, m);
                    break;
                case "shouldercape":
                    BuildShoulderCape(rig, spec, m);
                    break;
                default:
                    if (!string.IsNullOrWhiteSpace(spec.On))
                        BuildBandAccessory(rig, spec, m, idx);
                    break;
            }
        }
    }

    static void BuildAstralHalo(Rig rig, AccessorySpec spec, BodyMetrics m)
    {
        int headB = m.BoneIdx("head");
        int goldRgb = RecipeColor.Parse(spec.Color, 0xFFE699);
        int cyanRgb = RecipeColor.Parse(spec.AccentColor, 0x8CF2FF);
        float radius = Math.Clamp(spec.Radius, 0.08f, 0.24f);
        float tiltRad = spec.Tilt * MathF.PI / 180f;

        // Float gracefully behind and slightly above the crown
        V center = new(0f, m.CrownY + spec.HeightOffset, m.SkullCenter.Z - m.SkullRz * 0.85f - 0.045f);
        V axisX = V.UnitX;
        V axisY = V.Normalize(new V(0f, MathF.Cos(tiltRad), MathF.Sin(tiltRad)));
        V axisZ = V.Normalize(V.Cross(axisX, axisY));

        var goldMb = new MeshBuilder();
        var cyanMb = new MeshBuilder();

        // Outer beveled astrolabe ring + inner offset ring
        goldMb.AddTorus(center, axisX, axisY, radius, 0.0042f, 40, 8, headB);
        goldMb.AddTorus(center + axisZ * 0.006f, axisX, axisY, radius * 0.72f, 0.0028f, 36, 8, headB);

        // 4 cardinal diamond spires + 4 diagonal astral pips
        for (int i = 0; i < 4; i++)
        {
            float a = i * MathF.PI * 0.5f;
            V dir = axisX * MathF.Cos(a) + axisY * MathF.Sin(a);
            V perp = -axisX * MathF.Sin(a) + axisY * MathF.Cos(a);
            V pBase = center + dir * (radius * 0.72f);
            V pOut = center + dir * (radius * 1.24f);
            AddFacetedDiamond(goldMb, center + dir * radius, dir, perp, axisZ, radius * 0.20f, 0.014f, 0.0055f, headB);
            // Delicate radial spoke connecting inner and outer ring
            goldMb.AddBox((pBase + center + dir * radius) * 0.5f, new V(radius * 0.14f, 0.0022f, 0.0022f), dir, perp, axisZ, headB);

            // Diagonal floating cyan orbital diamond crystals
            float da = a + MathF.PI * 0.25f;
            V dDir = axisX * MathF.Cos(da) + axisY * MathF.Sin(da);
            V dPerp = -axisX * MathF.Sin(da) + axisY * MathF.Cos(da);
            AddFacetedDiamond(cyanMb, center + dDir * (radius * 0.88f), dDir, dPerp, axisZ, 0.018f, 0.010f, 0.0055f, headB);
            // Tiny outer orbital spark
            cyanMb.AddSphere(center + dDir * (radius * 1.15f), 0.0045f, 0.0045f, 0.0045f, 6, 8, headB);
        }

        // Inner glowing cyan hairline ring
        cyanMb.AddTorus(center - axisZ * 0.005f, axisX, axisY, radius * 0.54f, 0.0022f, 32, 6, headB);

        float irid = spec.Iridescence > 0f ? Math.Clamp(spec.Iridescence, 0f, 1f) : 0.72f;
        var glowGold = new MaterialStyle
        {
            Roughness = 0.12f,
            Specular = 0.90f,
            Metallic = 0.90f,
            Anisotropy = Math.Clamp(spec.Anisotropy, 0f, 1f),
            Iridescence = irid,
            Emissive = Math.Clamp(spec.Emissive, 0.8f, 2.0f),
            Rim = 0.4f,
            Outline = false,
            ReceiveShadow = false
        };
        var glowCyan = new MaterialStyle
        {
            Roughness = 0.10f,
            Specular = 0.60f,
            Iridescence = irid,
            Emissive = Math.Clamp(spec.Emissive * 1.12f, 0.9f, 2.0f),
            Rim = 0.5f,
            Outline = false,
            ReceiveShadow = false
        };

        rig.Parts.Add(goldMb.ToSurface("acc_halo_gold", "Accessories", goldRgb, glowGold));
        rig.Parts.Add(cyanMb.ToSurface("acc_halo_cyan", "Accessories", cyanRgb, glowCyan));
    }

    static void BuildRabbitEars(Rig rig, AccessorySpec spec, BodyMetrics m)
    {
        int headB = m.BoneIdx("head");
        V headP = m.Bone("head");
        int outerRgb = RecipeColor.Parse(spec.Color, 0x3E245E);
        int innerRgb = RecipeColor.Parse(spec.InnerColor, 0xF4D5DF);
        float earLen = Math.Clamp(spec.Length, 0.16f, 0.34f);
        float earW = Math.Clamp(spec.Width, 0.024f, 0.055f);
        float cockRad = spec.CockAngle * MathF.PI / 180f;

        var outerMb = new MeshBuilder();
        var innerMb = new MeshBuilder();

        // Slim sculpted headband arching over crown
        V bandCenter = new(0f, m.SkullCenter.Y + 0.01f, m.SkullCenter.Z + 0.015f);
        int bSegs = 24;
        int bBase = outerMb.Vertices.Count;
        for (int i = 0; i <= bSegs; i++)
        {
            float t = (float)i / bSegs;
            float ang = float.Lerp(-MathF.PI * 0.48f, MathF.PI * 0.48f, t);
            V dir = new(MathF.Sin(ang), MathF.Cos(ang), 0f);
            // The ends dive under the hair instead of hanging loose beside it.
            float tuck = 0.034f * MathF.Pow(Math.Clamp((MathF.Abs(t - 0.5f) - 0.26f) / 0.24f, 0f, 1f), 1.5f);
            float rx = m.SkullRx + 0.022f - tuck, ry = m.SkullRy + 0.020f - tuck;
            V c = bandCenter + new V(dir.X * rx, dir.Y * ry, 0f);
            outerMb.AddVertex(c + new V(0, 0, 0.008f), dir, new Vector2(t, 0), headB);
            outerMb.AddVertex(c - new V(0, 0, 0.008f), dir, new Vector2(t, 1), headB);
        }
        for (int i = 0; i < bSegs; i++)
        {
            int k = bBase + i * 2;
            outerMb.AddQuad(k, k + 2, k + 3, k + 1);
        }

        // Two sculpted rabbit ears with 2-bone spring chains each!
        bool forwardSweep = spec.ForwardCurve > 0.02f;
        float fwdAmt = Math.Clamp(spec.ForwardCurve, 0f, 1.0f);
        for (int side = -1; side <= 1; side += 2)
        {
            bool cocked = side > 0; // left ear (+X) playfully cocked outward/forward!
            string sideTag = side > 0 ? "L" : "R";

            V rootPos = new(side * 0.044f, m.CrownY + 0.012f, m.SkullCenter.Z + 0.012f);
            V midDir, tipDir;
            if (forwardSweep)
            {
                // Sleek tall forward-sweeping twin bunny ears (Nyx — crisp asymmetric forward arch!)
                float sideFwd = cocked ? (0.48f + 0.25f * fwdAmt) : (0.34f + 0.22f * fwdAmt);
                midDir = V.Normalize(new V(side * 0.14f, 0.94f, sideFwd * 0.42f));
                tipDir = V.Normalize(new V(side * (cocked ? 0.16f : 0.08f), 0.72f - 0.18f * fwdAmt, sideFwd + 0.22f));
            }
            else
            {
                midDir = V.Normalize(new V(side * (cocked ? 0.22f : 0.14f), 0.96f, cocked ? 0.06f : -0.04f));
                tipDir = cocked
                    ? V.Normalize(new V(side * MathF.Sin(cockRad + 0.42f), MathF.Cos(cockRad + 0.42f), 0.34f))
                    : V.Normalize(new V(side * 0.18f, 0.96f, -0.06f));
            }
            V midPos = rootPos + midDir * (earLen * 0.50f);
            V tipPos = midPos + tipDir * (earLen * 0.52f);

            // Append 2-bone spring chain to rig.Base
            int b0 = rig.Base.Count;
            string n0 = $"ear_{sideTag}_0";
            rig.Base.Add(new Joint(n0, "head", rootPos - headP));
            rig.Rest[n0] = rootPos;

            int b1 = rig.Base.Count;
            string n1 = $"ear_{sideTag}_1";
            rig.Base.Add(new Joint(n1, n0, midPos - rootPos));
            rig.Rest[n1] = midPos;

            rig.Springs.Add(new SpringChain
            {
                Name = $"rabbit_ear_{sideTag}",
                Bones = [n0, n1],
                Stiffness = 0.48f,
                Drag = 0.30f,
                Gravity = 0.18f,
                Radius = 0.016f,
                MaxAngle = 24f
            });

            // Build sculpted 3D concave-front / convex-back tapered rabbit ear along quadratic spline
            const int rings = 12, cs = 10;
            int eBase = outerMb.Vertices.Count;
            int inBase = innerMb.Vertices.Count;

            for (int r = 0; r <= rings; r++)
            {
                float vf = (float)r / rings;
                float u = 1f - vf;
                V p = u * u * rootPos + 2f * u * vf * midPos + vf * vf * tipPos;
                V tang = V.Normalize(2f * u * (midPos - rootPos) + 2f * vf * (tipPos - midPos));
                V fwd = V.Normalize(new V(side * 0.25f, 0f, 1f) - tang * V.Dot(new V(side * 0.25f, 0f, 1f), tang));
                V right = V.Normalize(V.Cross(tang, fwd));

                float wProf = MathF.Sin(MathF.Pow(vf, 0.72f) * MathF.PI * 0.92f + 0.08f * MathF.PI);
                float hw = earW * (0.48f + 0.65f * wProf) * (1f - MathF.Pow(vf, 3.2f));
                float ht = 0.011f * (0.75f + 0.35f * wProf) * (1f - MathF.Pow(vf, 2.8f));

                int sb0 = vf < 0.5f ? b0 : b1;
                float sw1 = vf < 0.5f ? vf * 2f : 1f;
                int sbA = vf < 0.5f ? headB : b0;
                int sbB = vf < 0.5f ? b0 : b1;
                float wb = vf < 0.5f ? vf * 2f : (vf - 0.5f) * 2f;

                for (int j = 0; j < cs; j++)
                {
                    float a = MathF.Tau * j / cs;
                    float cx = MathF.Cos(a) * hw;
                    float cz = MathF.Sin(a) * ht;
                    // Concave scoop on front face (sin(a) > 0)
                    if (MathF.Sin(a) > 0.1f) cz *= 0.35f;
                    V pos = p + right * cx + fwd * cz;
                    V nrm = V.Normalize(right * MathF.Cos(a) + fwd * MathF.Sin(a));
                    outerMb.AddVertex(pos, nrm, new Vector2((float)j / cs, vf), sbA, 1f - wb, sbB, wb);
                }

                // Sculpted blush-ivory inner ear pad sitting cleanly in front of the outer ear scoop
                if (r >= 1 && r <= rings - 1)
                {
                    float inW = hw * 0.56f;
                    V iL = p - right * inW + fwd * (ht * 0.52f + 0.002f);
                    V iC = p + fwd * (ht * 0.48f + 0.0025f);
                    V iR = p + right * inW + fwd * (ht * 0.52f + 0.002f);
                    innerMb.AddVertex(iL, fwd, new Vector2(0f, vf), sbA, 1f - wb, sbB, wb);
                    innerMb.AddVertex(iC, fwd, new Vector2(0.5f, vf), sbA, 1f - wb, sbB, wb);
                    innerMb.AddVertex(iR, fwd, new Vector2(1f, vf), sbA, 1f - wb, sbB, wb);
                }
            }

            for (int r = 0; r < rings; r++)
            {
                int r0 = eBase + r * cs, r1 = r0 + cs;
                for (int j = 0; j < cs; j++)
                {
                    int jn = (j + 1) % cs;
                    outerMb.AddQuad(r0 + j, r0 + jn, r1 + jn, r1 + j);
                }
            }
            // Cap ear tip
            int tipIdx = outerMb.AddVertex(tipPos + tipDir * 0.005f, tipDir, new Vector2(0.5f, 1f), b1);
            int lastRing = eBase + rings * cs;
            for (int j = 0; j < cs; j++)
                outerMb.AddTri(lastRing + j, lastRing + (j + 1) % cs, tipIdx);

            // Stitch inner blush ear triangles
            int inRings = rings - 2;
            for (int r = 0; r < inRings; r++)
            {
                int k0 = inBase + r * 3, k1 = k0 + 3;
                innerMb.AddQuad(k0, k0 + 1, k1 + 1, k1);
                innerMb.AddQuad(k0 + 1, k0 + 2, k1 + 2, k1 + 1);
            }
        }

        float earSheen = spec.Sheen > 0f ? Math.Clamp(spec.Sheen, 0f, 1f) : 0.62f;
        int earSheenRgb = RecipeColor.Parse(spec.SheenColor, 0xD8C4F0);
        var outerStyle = new MaterialStyle { Roughness = 0.58f, Specular = 0.25f, Sheen = earSheen, SheenColor = earSheenRgb, Rim = 0.48f, ShadowTint = RecipeColor.Scale(outerRgb, 0.48f) };
        var innerStyle = new MaterialStyle { Roughness = 0.64f, Specular = 0.12f, Sheen = earSheen, SheenColor = 0xFFF5FA, Sss = 0.38f, SssColor = 0xE86C58, Rim = 0.32f, ShadowTint = RecipeColor.Scale(innerRgb, 0.72f) };
        rig.Parts.Add(outerMb.ToSurface("acc_rabbit_ears", "Accessories", outerRgb, outerStyle, twoSided: true, recomputeNormals: true));
        rig.Parts.Add(innerMb.ToSurface("acc_rabbit_ears_inner", "Accessories", innerRgb, innerStyle, twoSided: true));
    }

    static void BuildRogueEars(Rig rig, AccessorySpec spec, BodyMetrics m)
    {
        int headB = m.BoneIdx("head");
        int outerRgb = RecipeColor.Parse(spec.Color, 0x232938);
        int innerRgb = RecipeColor.Parse(spec.InnerColor, 0x4C3244);
        int cuffRgb = RecipeColor.Parse(spec.MetalColor ?? spec.AccentColor, 0xD9B566);
        float len = Math.Clamp(spec.Length, 0.08f, 0.17f);
        float width = Math.Clamp(spec.Width, 0.026f, 0.055f);

        var outerMb = new MeshBuilder();
        var innerMb = new MeshBuilder();
        var cuffMb = new MeshBuilder();

        for (int side = -1; side <= 1; side += 2)
        {
            V root = new(side * (m.SkullRx * 0.64f), m.CrownY - 0.022f, m.SkullCenter.Z + 0.008f);
            V dir = V.Normalize(new V(side * 0.58f, 0.80f, 0.12f));
            V fwd = V.Normalize(new V(side * 0.25f, -0.10f, 0.96f));
            V right = V.Normalize(V.Cross(dir, fwd));

            // Sharp faceted pointed rogue ear (6 rings tapering to razor tip)
            const int rings = 6, cs = 8;
            int eBase = outerMb.Vertices.Count;
            for (int r = 0; r <= rings; r++)
            {
                float vf = (float)r / rings;
                V p = root + dir * (len * vf) + fwd * (0.008f * MathF.Sin(vf * MathF.PI));
                float hw = width * 0.5f * (1f - MathF.Pow(vf, 1.35f));
                float ht = 0.011f * (1f - MathF.Pow(vf, 1.45f));
                for (int j = 0; j < cs; j++)
                {
                    float a = MathF.Tau * j / cs;
                    float cx = MathF.Cos(a) * hw;
                    float cz = MathF.Sin(a) * ht * (MathF.Sin(a) > 0 ? 0.42f : 1.0f);
                    outerMb.AddVertex(p + right * cx + fwd * cz, V.Normalize(right * MathF.Cos(a) + fwd * MathF.Sin(a)), new Vector2((float)j / cs, vf), headB);
                }
            }
            for (int r = 0; r < rings; r++)
            {
                int r0 = eBase + r * cs, r1 = r0 + cs;
                for (int j = 0; j < cs; j++)
                    outerMb.AddQuad(r0 + j, r1 + j, r1 + (j + 1) % cs, r0 + (j + 1) % cs);
            }
            V tip = root + dir * (len + 0.005f);
            int tipV = outerMb.AddVertex(tip, dir, new Vector2(0.5f, 1f), headB);
            int lastR = eBase + rings * cs;
            for (int j = 0; j < cs; j++) outerMb.AddTri(lastR + j, tipV, lastR + (j + 1) % cs);

            // Recessed inner ear triangle
            V in0 = root + dir * (len * 0.14f) - right * (width * 0.28f) + fwd * 0.0055f;
            V in1 = root + dir * (len * 0.14f) + right * (width * 0.28f) + fwd * 0.0055f;
            V in2 = root + dir * (len * 0.78f) + fwd * 0.007f;
            int iv0 = innerMb.AddVertex(in0, fwd, new Vector2(0, 0), headB);
            int iv1 = innerMb.AddVertex(in1, fwd, new Vector2(1, 0), headB);
            int iv2 = innerMb.AddVertex(in2, fwd, new Vector2(0.5f, 1), headB);
            innerMb.AddTri(iv0, iv1, iv2);

            // Brass ear-cuff rings clasped on the outer ear edge!
            for (int c = 0; c < 2; c++)
            {
                float vf = 0.44f + c * 0.18f;
                float hw = width * 0.5f * (1f - MathF.Pow(vf, 1.35f));
                V cuffPos = root + dir * (len * vf) + right * (side > 0 ? hw : -hw);
                cuffMb.AddTorus(cuffPos, right, fwd, 0.0075f, 0.0022f, 16, 6, headB);
            }
        }

        float rSss = spec.Sss > 0f ? Math.Clamp(spec.Sss, 0f, 1f) : 0.52f;
        int rSssRgb = RecipeColor.Parse(spec.SssColor, 0xE5685A);
        var outerStyle = new MaterialStyle { Roughness = 0.48f, Specular = 0.28f, Sheen = 0.42f, SheenColor = 0x7A88A8, Sss = rSss * 0.5f, SssColor = rSssRgb, Rim = 0.48f, ShadowTint = RecipeColor.Scale(outerRgb, 0.45f) };
        var innerStyle = new MaterialStyle { Roughness = 0.65f, Specular = 0.10f, Sss = rSss, SssColor = rSssRgb, Rim = 0.20f };
        var brassStyle = new MaterialStyle { Roughness = 0.18f, Specular = 1.0f, Metallic = 0.92f, Anisotropy = Math.Clamp(spec.Anisotropy, 0f, 1f), Rim = 0.55f };

        rig.Parts.Add(outerMb.ToSurface("acc_rogue_ears", "Accessories", outerRgb, outerStyle, recomputeNormals: true));
        rig.Parts.Add(innerMb.ToSurface("acc_rogue_ears_inner", "Accessories", innerRgb, innerStyle, twoSided: true));
        rig.Parts.Add(cuffMb.ToSurface("acc_ear_cuffs", "Accessories", cuffRgb, brassStyle));
    }

    static void BuildPomTail(Rig rig, AccessorySpec spec, BodyMetrics m, CharacterRecipe recipe)
    {
        int hipsB = m.BoneIdx("hips");
        V hipsP = m.Bone("hips");
        int rgb = RecipeColor.Parse(spec.Color, 0xFAF5F2);
        float r = Math.Clamp(spec.Radius, 0.040f, 0.095f);

        V tailRoot = new(0f, m.HipsY - 0.032f, m.BackSpineZ - 0.115f);
        // On a shaped/curvy body, sit flush on the actual rear glute contour.
        if (recipe.Body.Curves > 0 || recipe.Body.Glutes > 1.15f)
        {
            var behind = rig.Parts.Where(p => p.Name == "skin_body").SelectMany(p => p.Vertices).Where(p => MathF.Abs(p.X) < .035f && MathF.Abs(p.Y - tailRoot.Y) < .025f).ToArray();
            if (behind.Length > 0) tailRoot.Z = behind.Min(p => p.Z) - .004f;
        }
        V tailCenter = tailRoot + new V(0f, 0.008f, -r * 0.72f);

        // Append spring bone for bouncy fluffy pom-pom tail
        int tailB = rig.Base.Count;
        rig.Base.Add(new Joint("pom_tail_0", "hips", tailRoot - hipsP));
        rig.Rest["pom_tail_0"] = tailRoot;
        rig.Springs.Add(new SpringChain
        {
            Name = "pom_tail",
            Bones = ["pom_tail_0"],
            Stiffness = 0.55f,
            Drag = 0.30f,
            Gravity = 0.25f,
            Radius = r,
            MaxAngle = 22f
        });

        // Multi-tuft fluffy cluster (central core + 10 soft overlapping tufts for genuine plush silhouette)
        var mb = new MeshBuilder();
        mb.AddSphere(tailCenter, r * 0.85f, r * 0.82f, r * 0.82f, 10, 14, tailB);
        for (int i = 0; i < 10; i++)
        {
            float phi = MathF.Acos(1f - 2f * (i + 0.5f) / 10f);
            float theta = i * 2.39996f; // golden angle
            V dir = new(MathF.Sin(phi) * MathF.Cos(theta), MathF.Cos(phi), MathF.Sin(phi) * MathF.Sin(theta));
            mb.AddSphere(tailCenter + dir * (r * 0.45f), r * 0.52f, r * 0.50f, r * 0.50f, 8, 10, tailB);
        }

        float pomSheen = spec.Sheen > 0f ? Math.Clamp(spec.Sheen, 0f, 1f) : 0.62f;
        var style = new MaterialStyle { Roughness = 0.85f, Specular = 0.08f, Sheen = pomSheen, SheenColor = RecipeColor.Parse(spec.SheenColor, 0xFFF5FA), Rim = 0.52f, ShadowTint = RecipeColor.Scale(rgb, 0.78f) };
        rig.Parts.Add(mb.ToSurface("acc_pom_tail", "Accessories", rgb, style));
    }

    static void BuildSpadeTail(Rig rig, AccessorySpec spec, BodyMetrics m)
    {
        int hipsB = m.BoneIdx("hips");
        V hipsP = m.Bone("hips");
        int tailRgb = RecipeColor.Parse(spec.Color, 0x2A3244);
        int tipRgb = RecipeColor.Parse(spec.AccentColor, 0xB82D3D);
        int brassRgb = RecipeColor.Parse(spec.TrimColor ?? spec.MetalColor, 0xD9B566);

        int segs = Math.Clamp(spec.Segments, 5, 8); // default 6 -> tail_0..tail_5
        float totalLen = Math.Clamp(spec.Length, 0.55f, 1.15f);
        float baseR = Math.Clamp(spec.Radius, 0.011f, 0.024f);

        // The tail grows from the base of the spine, out through the back of the skirt near its
        // waist, then drops behind the hem and curls round past the right calf (-X).
        V p0 = new(0f, m.HipsY + 0.005f, m.BackSpineZ - 0.085f);
        V p1 = new(-0.05f, m.HipsY - 0.02f, m.BackSpineZ - 0.62f);
        V p2 = new(-0.36f, m.HipsY - 0.74f, m.BackSpineZ - 0.34f);
        V p3 = new(-0.40f, m.HipsY - 0.28f, m.BackSpineZ + 0.06f);

        // Scale curve span gently toward totalLen
        var bonePos = new V[segs];
        var boneIds = new int[segs];
        var boneNames = new string[segs];
        string parentName = "hips";
        V parentWorld = hipsP;

        for (int i = 0; i < segs; i++)
        {
            float t = (float)i / (segs - 1);
            float u = 1f - t;
            V pos = u * u * u * p0 + 3f * u * u * t * p1 + 3f * u * t * t * p2 + t * t * t * p3;
            string bName = $"tail_{i}";
            int id = rig.Base.Count;
            rig.Base.Add(new Joint(bName, parentName, pos - parentWorld));
            rig.Rest[bName] = pos;

            bonePos[i] = pos;
            boneIds[i] = id;
            boneNames[i] = bName;
            parentName = bName;
            parentWorld = pos;
        }

        rig.Springs.Add(new SpringChain
        {
            Name = "spade_tail",
            Bones = boneNames,
            Stiffness = 0.30f,
            Drag = 0.28f,
            Gravity = 0.22f,
            Radius = 0.020f,
            MaxAngle = 35f
        });

        // Build smooth 12-sided sinuous tapered tail tube skinned along tail_0..tail_5
        var tubeMb = new MeshBuilder();
        const int rings = 30, sides = 12;
        int baseV = tubeMb.Vertices.Count;
        V prevN = V.UnitY;

        for (int r = 0; r <= rings; r++)
        {
            float t = (float)r / rings;
            float u = 1f - t;
            V pos = u * u * u * p0 + 3f * u * u * t * p1 + 3f * u * t * t * p2 + t * t * t * p3;
            V dp = 3f * u * u * (p1 - p0) + 6f * u * t * (p2 - p1) + 3f * t * t * (p3 - p2);
            V tang = dp.LengthSquared() > 1e-8f ? V.Normalize(dp) : -V.UnitZ;

            V nUp = prevN - tang * V.Dot(prevN, tang);
            if (nUp.LengthSquared() < 1e-6f) nUp = V.Cross(tang, V.UnitX);
            nUp = V.Normalize(nUp);
            prevN = nUp;
            V right = V.Normalize(V.Cross(tang, nUp));

            float rad = baseR * float.Lerp(1.0f, 0.34f, MathF.Pow(t, 0.85f));
            // Smooth 2-bone interpolation along tail_0..tail_{segs-1}
            float bf = t * (segs - 1);
            int bi = Math.Min(segs - 2, (int)MathF.Floor(bf));
            float bw = Math.Clamp(bf - bi, 0f, 1f);
            int bA = boneIds[bi], bB = boneIds[bi + 1];

            for (int j = 0; j < sides; j++)
            {
                float a = MathF.Tau * j / sides;
                V dir = right * MathF.Cos(a) + nUp * MathF.Sin(a);
                tubeMb.AddVertex(pos + dir * rad, dir, new Vector2((float)j / sides, t), bA, 1f - bw, bB, bw);
            }
        }
        for (int r = 0; r < rings; r++)
        {
            int r0 = baseV + r * sides, r1 = r0 + sides;
            for (int j = 0; j < sides; j++)
                tubeMb.AddQuad(r0 + j, r1 + j, r1 + (j + 1) % sides, r0 + (j + 1) % sides);
        }

        // Faceted 3D Vermilion & Brass Spade Arrowhead Tip at tail_5!
        var tipMb = new MeshBuilder();
        var trimMb = new MeshBuilder();
        int tipB = boneIds[^1];
        V tipBase = bonePos[^1];
        V tipTang = V.Normalize(bonePos[^1] - bonePos[^2]);
        V tipUp = V.Normalize(V.UnitY - tipTang * V.Dot(V.UnitY, tipTang));
        V tipRight = V.Normalize(V.Cross(tipTang, tipUp));

        // Metallic brass collar ring at spade neck
        trimMb.AddTorus(tipBase, tipRight, tipUp, baseR * 0.56f, 0.0042f, 16, 8, tipB);
        // Sculpted faceted vermilion spade blade (sharp spearhead + two recurved barbs!)
        AddSpadeBlade(tipMb, tipBase, tipTang, tipRight, tipUp, 0.088f, 0.044f, 0.011f, tipB);
        // Metallic brass central spine ridge along spade blade
        AddFacetedDiamond(trimMb, tipBase + tipTang * 0.036f, tipTang, tipRight, tipUp, 0.032f, 0.007f, 0.013f, tipB);

        float bladeIrid = spec.Iridescence > 0f ? Math.Clamp(spec.Iridescence, 0f, 1f) : 0.68f;
        float bladeCoat = spec.Clearcoat > 0f ? Math.Clamp(spec.Clearcoat, 0f, 1f) : 0.75f;
        var tubeStyle = new MaterialStyle { Roughness = 0.26f, Specular = 0.75f, Clearcoat = 0.70f, ClearcoatRoughness = 0.09f, Rim = 0.48f, ShadowTint = 0x121622 };
        var tipStyle = new MaterialStyle { Roughness = 0.18f, Specular = 0.92f, Clearcoat = bladeCoat, ClearcoatRoughness = 0.06f, Iridescence = bladeIrid, Rim = 0.55f, Emissive = 0.12f, ShadowTint = RecipeColor.Scale(tipRgb, 0.48f) };
        var brassStyle = new MaterialStyle { Roughness = 0.18f, Specular = 1.0f, Metallic = 0.92f, Anisotropy = Math.Clamp(spec.Anisotropy, 0f, 1f), Rim = 0.55f };

        rig.Parts.Add(tubeMb.ToSurface("acc_spade_tail", "Accessories", tailRgb, tubeStyle, recomputeNormals: true));
        rig.Parts.Add(tipMb.ToSurface("acc_spade_tail_tip", "Accessories", tipRgb, tipStyle));
        rig.Parts.Add(trimMb.ToSurface("acc_spade_tail_trim", "Accessories", brassRgb, brassStyle));
    }

    static void BuildNeckBow(Rig rig, AccessorySpec spec, BodyMetrics m)
    {
        int neckB = m.BoneIdx("neck");
        V neckP = m.Bone("neck");
        int chokerRgb = RecipeColor.Parse(spec.Color, 0x2D1848);
        int bowRgb = RecipeColor.Parse(spec.AccentColor, 0xF6F2EE);
        int goldRgb = RecipeColor.Parse(spec.MetalColor ?? spec.TrimColor, 0xF0C869);

        float cy = neckP.Y + 0.032f;
        var ring = FittedBand.Neck(rig, m, cy);

        // Velvet choker band
        var chokerMb = new MeshBuilder();
        AddNeckStrap(chokerMb, rig, m, cy, 0.016f, 0.0026f, neckB);

        // 3D Sculpted Double-Loop Ribbon Bow + Two Flared Ribbon Tails at front throat
        var bowMb = new MeshBuilder();
        V front = ring.At(0) + new V(0f, -0.004f, 0.011f);
        for (int side = -1; side <= 1; side += 2)
        {
            // Sculpted puffed bow wing (tapered ribbon loop)
            AddBowLoop(bowMb, front, side, 0.044f, 0.024f, 0.012f, neckB);
            // Graceful hanging ribbon tail
            V t0 = front + new V(side * 0.008f, -0.006f, 0.002f);
            V t1 = front + new V(side * 0.024f, -0.048f, 0.012f);
            bowMb.AddBox((t0 + t1) * 0.5f, new V(0.010f, 0.024f, 0.0025f),
                V.Normalize(new V(1f, side * 0.25f, 0f)),
                V.Normalize(t1 - t0),
                V.UnitZ, neckB);
        }

        // Gold pinched center knot clasp
        var goldMb = new MeshBuilder();
        goldMb.AddBox(front + new V(0, 0, 0.003f), new V(0.008f, 0.010f, 0.007f), V.UnitX, V.UnitY, V.UnitZ, neckB);

        float bowSheen = spec.Sheen > 0f ? Math.Clamp(spec.Sheen, 0f, 1f) : 0.62f;
        var chokerStyle = new MaterialStyle { Roughness = 0.64f, Specular = 0.18f, Sheen = bowSheen, SheenColor = RecipeColor.Parse(spec.SheenColor, 0xD8C4F0), Rim = 0.35f, ShadowTint = RecipeColor.Scale(chokerRgb, 0.5f) };
        var bowStyle = new MaterialStyle { Roughness = 0.46f, Specular = 0.26f, Sheen = bowSheen, SheenColor = 0xFFF5FA, Rim = 0.45f, ShadowTint = RecipeColor.Scale(bowRgb, 0.72f) };
        var goldStyle = new MaterialStyle { Roughness = 0.18f, Specular = 1.0f, Metallic = 0.90f, Anisotropy = Math.Clamp(spec.Anisotropy, 0f, 1f), Rim = 0.55f };

        rig.Parts.Add(chokerMb.ToSurface("acc_choker", "Accessories", chokerRgb, chokerStyle, recomputeNormals: true));
        rig.Parts.Add(bowMb.ToSurface("acc_neck_bow", "Accessories", bowRgb, bowStyle, recomputeNormals: true));
        rig.Parts.Add(goldMb.ToSurface("acc_neck_bow_clasp", "Accessories", goldRgb, goldStyle));
    }

    static void BuildSpikedChoker(Rig rig, AccessorySpec spec, BodyMetrics m)
    {
        int neckB = m.BoneIdx("neck");
        V neckP = m.Bone("neck");
        int bandRgb = RecipeColor.Parse(spec.Color, 0x1E202B);
        int metalRgb = RecipeColor.Parse(spec.MetalColor ?? spec.AccentColor, 0xD9B566);

        float cy = neckP.Y + 0.032f;
        var ring = FittedBand.Neck(rig, m, cy);

        var bandMb = new MeshBuilder();
        AddNeckStrap(bandMb, rig, m, cy, 0.018f, 0.0028f, neckB);

        var metalMb = new MeshBuilder();
        int spikes = Math.Clamp(spec.Studs > 0 ? spec.Studs : 8, 6, 14);
        for (int i = 0; i < spikes; i++)
        {
            float a = MathF.Tau * i / spikes;
            if (MathF.Abs(MathF.Sin(a)) < 0.22f && MathF.Cos(a) > 0.8f) continue; // leave front center for O-ring
            V dir = ring.Out(a);
            V bPos = ring.At(a) + dir * 0.003f;
            metalMb.AddCone(bPos, bPos + dir * 0.011f, 0.0038f, 6, neckB);
        }
        // Dangling front brass O-ring & stud mount
        V ringTop = ring.At(0) + new V(0f, -0.002f, 0.007f);
        metalMb.AddSphere(ringTop, 0.0045f, 0.0045f, 0.0045f, 6, 8, neckB);
        metalMb.AddTorus(ringTop + new V(0f, -0.014f, 0.005f), V.UnitX, V.UnitY, 0.013f, 0.0028f, 20, 8, neckB);

        var bandStyle = new MaterialStyle { Roughness = 0.20f, Specular = 0.90f, Clearcoat = 0.86f, ClearcoatRoughness = 0.08f, Rim = 0.42f };
        var metalStyle = new MaterialStyle { Roughness = 0.18f, Specular = 1.0f, Metallic = 0.92f, Anisotropy = Math.Clamp(spec.Anisotropy, 0f, 1f), Rim = 0.55f };

        rig.Parts.Add(bandMb.ToSurface("acc_spiked_choker", "Accessories", bandRgb, bandStyle, recomputeNormals: true));
        rig.Parts.Add(metalMb.ToSurface("acc_choker_hardware", "Accessories", metalRgb, metalStyle));
    }

    static void BuildThighGarter(Rig rig, AccessorySpec spec, BodyMetrics m)
    {
        bool left = !string.Equals(spec.Side, "right", StringComparison.OrdinalIgnoreCase);
        int legB = m.BoneIdx(left ? "leftUpperLeg" : "rightUpperLeg");
        V hipP = m.Bone(left ? "leftUpperLeg" : "rightUpperLeg");
        V kneeP = m.Bone(left ? "leftLowerLeg" : "rightLowerLeg");

        float t = Math.Clamp(spec.At, 0.18f, 0.75f);
        float centerY = float.Lerp(hipP.Y, kneeP.Y, t);
        float yUpper = centerY + 0.011f;
        float yLower = centerY - 0.011f;

        int strapRgb = RecipeColor.Parse(spec.Color, 0x232734);
        int gemRgb = RecipeColor.Parse(spec.GemColor ?? spec.AccentColor, 0x2FB5B0);
        int metalRgb = RecipeColor.Parse(spec.MetalColor, 0xD9B566);

        float gemIrid = spec.Iridescence > 0f ? Math.Clamp(spec.Iridescence, 0f, 1f) : 0.68f;
        float gemCoat = spec.Clearcoat > 0f ? Math.Clamp(spec.Clearcoat, 0f, 1f) : 0.75f;
        var strapStyle = new MaterialStyle { Roughness = 0.22f, Specular = 0.85f, Clearcoat = 0.78f, ClearcoatRoughness = 0.08f, Rim = 0.42f, Outline = true };
        var gemStyle = new MaterialStyle { Roughness = 0.10f, Specular = 1.0f, Clearcoat = gemCoat, ClearcoatRoughness = 0.05f, Iridescence = gemIrid, Emissive = 0.40f, Rim = 0.60f, Outline = false };
        var metalStyle = new MaterialStyle { Roughness = 0.18f, Specular = 1.0f, Metallic = 0.92f, Anisotropy = Math.Clamp(spec.Anisotropy, 0f, 1f), Rim = 0.55f };

        var skinPart = rig.Parts.Find(p => p.Name == "skin_body");
        var strapMb = new MeshBuilder();
        var gemMb = new MeshBuilder();
        var metalMb = new MeshBuilder();
        float sideSign = left ? 1f : -1f;

        if (skinPart != null && skinPart.Indices.Length > 0)
        {
            // Project 32-segment conformal thigh garter rings DIRECTLY onto actual skin_body thigh triangles
            // at exact yUpper & yLower (works at ANY height regardless of VRoid mesh ring spacing — 0.0mm air gap!).
            V boneCenter = V.Lerp(hipP, kneeP, t);
            var legSet = new HashSet<int> { legB, m.BoneIdx(left ? "leftLowerLeg" : "rightLowerLeg") };
            // Collect only triangles on the target leg near centerY so inner/opposite thigh can never be hit!
            var legTris = new List<int>();
            for (int ti = 0; ti + 2 < skinPart.Indices.Length; ti += 3)
            {
                int ia = skinPart.Indices[ti], ib = skinPart.Indices[ti + 1], ic = skinPart.Indices[ti + 2];
                float midY = (skinPart.Vertices[ia].Y + skinPart.Vertices[ib].Y + skinPart.Vertices[ic].Y) * (1f / 3f);
                float midX = (skinPart.Vertices[ia].X + skinPart.Vertices[ib].X + skinPart.Vertices[ic].X) * (1f / 3f);
                if (MathF.Abs(midY - centerY) > 0.08f) continue;
                // Full thighs meet in the middle, where the weights still tell which leg a triangle belongs to.
                float past = m.Finished ? -0.030f : 0.002f;
                if ((left && midX <= past) || (!left && midX >= -past)) continue;
                if (BodyMetrics.BoneWeightSum(skinPart, ia, legSet) < 0.45f) continue;
                legTris.Add(ia); legTris.Add(ib); legTris.Add(ic);
            }

            if (legTris.Count >= 9)
            {
                var legSub = new Surface
                {
                    Vertices = skinPart.Vertices,
                    Normals = skinPart.Normals,
                    Indices = legTris.ToArray()
                };
                // Compute true centroid of the target thigh slice at centerY
                V cSum = V.Zero; int cCnt = 0;
                for (int k = 0; k < legTris.Count; k++)
                {
                    V v = skinPart.Vertices[legTris[k]];
                    if (MathF.Abs(v.Y - centerY) < 0.04f) { cSum += v; cCnt++; }
                }
                V sliceCenter = cCnt > 0 ? new V(cSum.X / cCnt, centerY, cSum.Z / cCnt) : boneCenter;

                void AddConformalThighStrap(float bandY, float height, float thick)
                {
                    const int segs = 32;
                    var ringP = new V[segs];
                    var ringN = new V[segs];
                    for (int s = 0; s < segs; s++)
                    {
                        float a = (float)s / segs * MathF.Tau;
                        V ray = new(MathF.Sin(a), 0f, MathF.Cos(a));
                        var hit = GarmentGenerator.ProjectOntoSurface(legSub, new V(sliceCenter.X + ray.X * 0.22f, bandY, sliceCenter.Z + ray.Z * 0.22f));
                        ringP[s] = new V(hit.Point.X, bandY, hit.Point.Z);
                        ringN[s] = V.Normalize(new V(hit.Normal.X, 0f, hit.Normal.Z).LengthSquared() > 1e-4f
                            ? new V(hit.Normal.X, 0f, hit.Normal.Z) : ray);
                    }
                    // Smooth 3-tap around ring
                    var smP = new V[segs];
                    for (int s = 0; s < segs; s++)
                        smP[s] = (ringP[(s + segs - 1) % segs] + ringP[s] * 2f + ringP[(s + 1) % segs]) * 0.25f;

                    int baseV = strapMb.Vertices.Count;
                    float hh = height * 0.5f;
                    for (int s = 0; s <= segs; s++)
                    {
                        int si = s % segs;
                        float u = (float)s / segs;
                        V p = smP[si], n = ringN[si];
                        strapMb.AddVertex(p + n * (0.0022f + thick) + new V(0, hh, 0), n, new Vector2(u, 0), legB);
                        strapMb.AddVertex(p + n * (0.0022f + thick) - new V(0, hh, 0), n, new Vector2(u, 1), legB);
                        strapMb.AddVertex(p + n * 0.0012f + new V(0, hh, 0), V.UnitY, new Vector2(u, 0), legB);
                        strapMb.AddVertex(p + n * 0.0012f - new V(0, hh, 0), -V.UnitY, new Vector2(u, 1), legB);
                    }
                    for (int s = 0; s < segs; s++)
                    {
                        int a = baseV + s * 4, b = a + 4;
                        strapMb.AddQuad(a, a + 1, b + 1, b);
                        strapMb.AddQuad(a, b, b + 2, a + 2);
                        strapMb.AddQuad(a + 1, a + 3, b + 3, b + 1);
                    }
                }

                AddConformalThighStrap(yUpper, 0.012f, 0.0032f);
                AddConformalThighStrap(yLower, 0.009f, 0.0028f);

                // Place 4 faceted diamond gems + silver bezels flush on the upper conformal garter strap!
                for (int i = -1; i <= 2; i++)
                {
                    float a = sideSign * (0.20f + i * 0.56f);
                    V dir = new(MathF.Sin(a), 0f, MathF.Cos(a));
                    var hit = GarmentGenerator.ProjectOntoSurface(legSub, new V(sliceCenter.X + dir.X * 0.22f, yUpper, sliceCenter.Z + dir.Z * 0.22f));
                    V outN = V.Normalize(new V(hit.Normal.X, 0f, hit.Normal.Z).LengthSquared() > 1e-4f
                        ? new V(hit.Normal.X, 0f, hit.Normal.Z) : dir);
                    V perp = V.Normalize(V.Cross(outN, V.UnitY));
                    V pos = new V(hit.Point.X, yUpper, hit.Point.Z) + outN * 0.0068f;
                    AddFacetedDiamond(gemMb, pos, V.UnitY, perp, outN, 0.010f, 0.0070f, 0.0038f, legB);
                    metalMb.AddTorus(pos - outN * 0.0008f, perp, V.UnitY, 0.0080f, 0.0018f, 12, 6, legB);
                }

                var strapSurf = strapMb.ToSurface("acc_thigh_garter", "Accessories", strapRgb, strapStyle, recomputeNormals: true);
                var gemSurf = gemMb.ToSurface("acc_garter_gems", "Accessories", gemRgb, gemStyle);
                var metalSurf = metalMb.ToSurface("acc_garter_metal", "Accessories", metalRgb, metalStyle);
                // Where full thighs touch, the nearest skin can be the other leg, which would pull the strap apart.
                int other = m.BoneIdx(left ? "rightUpperLeg" : "leftUpperLeg");
                var own = m.Finished ? legTris.Distinct().Where(i => BodyMetrics.BoneWeightSum(skinPart, i, [other]) < .02f).ToArray() : null;
                CopyNearestWeights(strapSurf, skinPart, own);
                CopyNearestWeights(gemSurf, skinPart, own);
                CopyNearestWeights(metalSurf, skinPart, own);
                rig.Parts.Add(strapSurf);
                rig.Parts.Add(gemSurf);
                rig.Parts.Add(metalSurf);
                return;
            }
        }

        // Fallback if skin_body missing
        V center = V.Lerp(hipP, kneeP, t);
        float r = Math.Clamp(m.ThighRadius * float.Lerp(1.00f, 0.82f, t), 0.050f, 0.082f) + 0.0025f;
        AddCylinderBand(strapMb, center + new V(0, 0.010f, 0), r, r, 0.013f, 0.0035f, 28, legB);
        AddCylinderBand(strapMb, center - new V(0, 0.012f, 0), r * 0.985f, r * 0.985f, 0.009f, 0.0032f, 28, legB);
        for (int i = -1; i <= 2; i++)
        {
            float a = sideSign * (0.25f + i * 0.55f);
            V dir = new(MathF.Sin(a), 0f, MathF.Cos(a));
            V perp = new(MathF.Cos(a), 0f, -MathF.Sin(a));
            V pos = center + new V(0, 0.010f, 0) + dir * (r + 0.0045f);
            AddFacetedDiamond(gemMb, pos, V.UnitY, perp, dir, 0.011f, 0.0075f, 0.0045f, legB);
            metalMb.AddTorus(pos - dir * 0.001f, perp, V.UnitY, 0.0085f, 0.0018f, 12, 6, legB);
        }
        rig.Parts.Add(strapMb.ToSurface("acc_thigh_garter", "Accessories", strapRgb, strapStyle, recomputeNormals: true));
        rig.Parts.Add(gemMb.ToSurface("acc_garter_gems", "Accessories", gemRgb, gemStyle));
        rig.Parts.Add(metalMb.ToSurface("acc_garter_metal", "Accessories", metalRgb, metalStyle));
    }

    static void CopyNearestWeights(Surface dst, Surface skin, int[]? from = null)
    {
        for (int i = 0; i < dst.Vertices.Length; i++)
        {
            V p = dst.Vertices[i];
            int best = 0;
            float bestD2 = float.MaxValue;
            for (int c = 0; c < (from?.Length ?? skin.Vertices.Length); c++)
            {
                int j = from?[c] ?? c;
                float d2 = (skin.Vertices[j] - p).LengthSquared();
                if (d2 < bestD2) { bestD2 = d2; best = j; }
            }
            for (int k = 0; k < 4; k++)
            {
                dst.Bones[i * 4 + k] = skin.Bones[best * 4 + k];
                dst.Weights[i * 4 + k] = skin.Weights[best * 4 + k];
            }
        }
    }

    static void AddNeckStrap(MeshBuilder mb, Rig rig, BodyMetrics m, float y, float height, float thick, int bone) =>
        FittedBand.AddStrap(mb, FittedBand.Neck(rig, m, y + height / 2), FittedBand.Neck(rig, m, y - height / 2), 0.0008f, thick, bone);

    static void BuildBandAccessory(Rig rig, AccessorySpec spec, BodyMetrics m, int idx)
    {
        string on = (spec.On ?? "").ToLowerInvariant();
        float width = Math.Clamp(spec.Width, 0.006f, 0.04f), thick = Math.Clamp(spec.Thickness * 0.5f, 0.002f, 0.005f);
        // Accept the older recipes, where a leg band could name no side and meant both.
        bool?[] sides = on == "leg" && string.IsNullOrWhiteSpace(spec.Side) ? [true, false]
            : [!string.Equals(spec.Side, "right", StringComparison.OrdinalIgnoreCase)];
        var skin = rig.Parts.Find(p => p.Name == "skin_body");
        var mb = new MeshBuilder();
        var metal = new MeshBuilder();
        foreach (bool? side in sides)
        {
            bool left = side == true;
            int bone;
            float y;
            FittedBand Ring(float at) => on switch
            {
                "neck" => FittedBand.Neck(rig, m, at),
                "torso" => FittedBand.Torso(rig, m, at),
                _ => FittedBand.Leg(rig, m, at, left)
            };
            if (on == "neck") (bone, y) = (m.BoneIdx("neck"), m.Bone("neck").Y + 0.026f);
            else if (on == "torso") (bone, y) = (m.BoneIdx("hips"), float.Lerp(m.HipsY - 0.02f, m.UpperChestY, Math.Clamp(spec.At, 0.1f, 0.9f)));
            else
            {
                bone = m.BoneIdx(left ? "leftUpperLeg" : "rightUpperLeg");
                float hip = m.Bone("leftUpperLeg").Y - 0.06f;
                y = float.Lerp(hip, m.AnkleY + 0.03f, Math.Clamp(spec.At, 0.02f, 1f));
            }
            if (!FittedBand.AddStrap(mb, Ring(y + width / 2), Ring(y - width / 2), 0.0012f, thick, bone)) continue;

            var ring = Ring(y);
            float lift = 0.0012f + thick;
            for (int s = 0; s < spec.Studs; s++)
            {
                float a = MathF.Tau * (s + 0.5f) / spec.Studs;
                metal.AddSphere(ring.At(a) + ring.Out(a) * lift, 0.0036f, 0.0036f, 0.0036f, 6, 8, bone);
            }
            if (spec.Buckle != null)
            {
                V c = ring.At(0) + ring.Out(0) * (lift + 0.0015f);
                float h = width * 0.5f + 0.004f, w = h * 1.15f;
                foreach (int e in new[] { -1, 1 })
                {
                    metal.AddBox(c + new V(0, e * h, 0), new V(w + 0.0015f, 0.0018f, 0.002f), V.UnitX, V.UnitY, V.UnitZ, bone);
                    metal.AddBox(c + new V(e * w, 0, 0), new V(0.0018f, h, 0.002f), V.UnitX, V.UnitY, V.UnitZ, bone);
                }
                metal.AddBox(c + new V(w * 0.45f, 0, 0.001f), new V(w * 0.6f, 0.0014f, 0.0014f), V.UnitX, V.UnitY, V.UnitZ, bone);
            }
        }
        if (mb.Vertices.Count == 0) return;
        Add(mb, $"acc_band_{idx}", RecipeColor.Parse(spec.Color, 0x23242E), new MaterialStyle { Roughness = 0.32f, Specular = 0.65f, Rim = 0.35f }, true);
        if (metal.Vertices.Count > 0)
            Add(metal, $"acc_band_{idx}_metal", RecipeColor.Parse(spec.Buckle ?? spec.StudColor, 0xE9C46A),
                new MaterialStyle { Roughness = 0.18f, Specular = 1f, Metallic = 0.92f, Rim = 0.55f }, false);

        void Add(MeshBuilder part, string name, int rgb, MaterialStyle style, bool smooth)
        {
            var surface = part.ToSurface(name, "Accessories", rgb, style, recomputeNormals: smooth);
            if (skin != null) CopyNearestWeights(surface, skin);
            rig.Parts.Add(surface);
        }
    }

    // ---- Sculpted Geometry Primitives ----

    static void AddCylinderBand(MeshBuilder mb, V center, float rx, float rz, float height, float thick, int segs, int bone)
    {
        int baseV = mb.Vertices.Count;
        float hh = height * 0.5f;
        for (int i = 0; i <= segs; i++)
        {
            float u = (float)i / segs;
            float a = u * MathF.Tau;
            float sa = MathF.Sin(a), ca = MathF.Cos(a);
            V outN = V.Normalize(new V(sa / MathF.Max(0.01f, rx), 0, ca / MathF.Max(0.01f, rz)));
            V pOutTop = center + new V(sa * (rx + thick), hh, ca * (rz + thick));
            V pOutBot = center + new V(sa * (rx + thick), -hh, ca * (rz + thick));
            V pInTop = center + new V(sa * rx, hh, ca * rz);
            V pInBot = center + new V(sa * rx, -hh, ca * rz);
            mb.AddVertex(pOutTop, outN, new Vector2(u, 0), bone);
            mb.AddVertex(pOutBot, outN, new Vector2(u, 1), bone);
            mb.AddVertex(pInTop, V.UnitY, new Vector2(u, 0), bone);
            mb.AddVertex(pInBot, -V.UnitY, new Vector2(u, 1), bone);
        }
        for (int i = 0; i < segs; i++)
        {
            int a = baseV + i * 4, b = a + 4;
            mb.AddQuad(a, a + 1, b + 1, b);         // outer wall
            mb.AddQuad(a, b, b + 2, a + 2);         // top bevel
            mb.AddQuad(a + 1, a + 3, b + 3, b + 1); // bottom bevel
        }
    }

    static void AddBowLoop(MeshBuilder mb, V center, float sideSign, float len, float height, float depth, int bone)
    {
        const int uSegs = 16, vSegs = 10;
        int baseV = mb.Vertices.Count;
        for (int i = 0; i <= uSegs; i++)
        {
            float u = (float)i / uSegs; // 0 = knot, 1 = outer loop tip
            float x = sideSign * u * len;
            float hHalf = height * 0.5f * (0.28f + 0.72f * MathF.Sin(u * MathF.PI * 0.75f + 0.1f))
                * MathF.Sqrt(MathF.Max(0.0025f, 1f - MathF.Pow(u, 7f))); // Close the end in a soft curve.
            float zOff = depth * MathF.Sin(u * MathF.PI);
            for (int j = 0; j <= vSegs; j++)
            {
                float v = (float)j / vSegs;
                float a = v * MathF.Tau;
                float y = MathF.Sin(a) * hHalf;
                float z = zOff + MathF.Cos(a) * (depth * 0.45f * (0.35f + 0.65f * MathF.Sin(u * MathF.PI)));
                V pos = center + new V(x, y, z);
                V nrm = V.Normalize(new V(sideSign * 0.2f, MathF.Sin(a), MathF.Cos(a)));
                mb.AddVertex(pos, nrm, new Vector2(u, v), bone);
            }
        }
        int stride = vSegs + 1;
        for (int i = 0; i < uSegs; i++)
            for (int j = 0; j < vSegs; j++)
            {
                int a = baseV + i * stride + j, b = a + stride, c = b + 1, d = a + 1;
                if (sideSign > 0) mb.AddQuad(a, d, c, b);
                else mb.AddQuad(a, b, c, d);
            }
    }

    static void AddFacetedDiamond(MeshBuilder mb, V center, V axisL, V axisW, V axisT, float halfL, float halfW, float halfT, int bone)
    {
        V pTop = center + axisL * halfL;
        V pBot = center - axisL * halfL;
        V pLeft = center - axisW * halfW;
        V pRight = center + axisW * halfW;
        V pFront = center + axisT * halfT;
        V pBack = center - axisT * halfT;

        void Facet(V a, V b, V c)
        {
            V n = V.Cross(b - a, c - a);
            V outDir = (a + b + c) * (1f / 3f) - center;
            if (V.Dot(n, outDir) < 0f) { (b, c) = (c, b); n = -n; }
            n = n.LengthSquared() > 1e-10f ? V.Normalize(n) : V.UnitZ;
            int i0 = mb.AddVertex(a, n, new Vector2(0, 0), bone);
            int i1 = mb.AddVertex(b, n, new Vector2(1, 0), bone);
            int i2 = mb.AddVertex(c, n, new Vector2(0.5f, 1), bone);
            mb.AddTri(i0, i1, i2);
        }
        Facet(pFront, pRight, pTop);
        Facet(pFront, pTop, pLeft);
        Facet(pFront, pLeft, pBot);
        Facet(pFront, pBot, pRight);
        Facet(pBack, pTop, pRight);
        Facet(pBack, pLeft, pTop);
        Facet(pBack, pBot, pLeft);
        Facet(pBack, pRight, pBot);
    }

    static void AddSpadeBlade(MeshBuilder mb, V basePos, V fwd, V right, V up, float len, float halfW, float halfT, int bone)
    {
        V pBase = basePos;
        V pTip = basePos + fwd * len;
        V pLBarb = basePos + fwd * (len * 0.22f) - right * halfW;
        V pRBarb = basePos + fwd * (len * 0.22f) + right * halfW;
        V pLShoulder = basePos + fwd * (len * 0.44f) - right * (halfW * 0.72f);
        V pRShoulder = basePos + fwd * (len * 0.44f) + right * (halfW * 0.72f);
        V pMidUp = basePos + fwd * (len * 0.36f) + up * halfT;
        V pMidDn = basePos + fwd * (len * 0.36f) - up * halfT;

        void Facet(V a, V b, V c)
        {
            V n = V.Normalize(V.Cross(b - a, c - a));
            int i0 = mb.AddVertex(a, n, new Vector2(0, 0), bone);
            int i1 = mb.AddVertex(b, n, new Vector2(1, 0), bone);
            int i2 = mb.AddVertex(c, n, new Vector2(0.5f, 1), bone);
            mb.AddTri(i0, i1, i2);
        }
        // Top facets (+up)
        Facet(pMidUp, pBase, pRBarb);
        Facet(pMidUp, pRBarb, pRShoulder);
        Facet(pMidUp, pRShoulder, pTip);
        Facet(pMidUp, pTip, pLShoulder);
        Facet(pMidUp, pLShoulder, pLBarb);
        Facet(pMidUp, pLBarb, pBase);
        // Bottom facets (-up)
        Facet(pMidDn, pRBarb, pBase);
        Facet(pMidDn, pRShoulder, pRBarb);
        Facet(pMidDn, pTip, pRShoulder);
        Facet(pMidDn, pLShoulder, pTip);
        Facet(pMidDn, pLBarb, pLShoulder);
        Facet(pMidDn, pBase, pLBarb);
    }

    // ---- Phase 3 Sculpted Accessories (Nyx & Lyra) ----

    static void BuildReticleHalo(Rig rig, AccessorySpec spec, BodyMetrics m)
    {
        int headB = m.BoneIdx("head");
        int ringRgb = RecipeColor.Parse(spec.Color, 0xD8CCFF);
        int accentRgb = RecipeColor.Parse(spec.AccentColor, 0xA888FF);
        float radius = Math.Clamp(spec.Radius, 0.09f, 0.22f);
        float tiltRad = (spec.Tilt != 0f ? spec.Tilt : 24f) * MathF.PI / 180f;

        // Angled crosshair/reticle halo hovering cleanly above upper-right crown (Nyx)
        V center = new(-0.028f, m.CrownY + MathF.Max(0.11f, spec.HeightOffset), m.SkullCenter.Z - 0.018f);
        // Plane tilted sideways by tiltRad around Z and gently pitched ~14 deg backward so it reads in front, 3/4, and back views!
        V axisX = V.Normalize(new V(MathF.Cos(tiltRad), MathF.Sin(tiltRad), 0f));
        V upRaw = V.Normalize(new V(-MathF.Sin(tiltRad), MathF.Cos(tiltRad), 0f));
        float pitchRad = 72f * MathF.PI / 180f; // mostly horizontal halo tilted ~24 deg off-horizontal
        V axisY = V.Normalize(upRaw * MathF.Cos(pitchRad) + V.UnitZ * MathF.Sin(pitchRad));
        V axisZ = V.Normalize(V.Cross(axisX, axisY));

        var mainMb = new MeshBuilder();
        var accentMb = new MeshBuilder();

        // Sleek outer beveled reticle ring + inner hairline ring
        mainMb.AddTorus(center, axisX, axisY, radius, 0.0040f, 44, 8, headB);
        accentMb.AddTorus(center, axisX, axisY, radius * 0.56f, 0.0024f, 36, 8, headB);

        // 4 crisp protruding radial crosshair bars (N/S/E/W) + 4 diagonal rangefinder tick pips
        for (int i = 0; i < 4; i++)
        {
            float a = i * MathF.PI * 0.5f;
            V dir = axisX * MathF.Cos(a) + axisY * MathF.Sin(a);
            V perp = -axisX * MathF.Sin(a) + axisY * MathF.Cos(a);
            // Crosshair bar piercing outer ring cleanly with inner center gap
            V barCenter = center + dir * (radius * 0.84f);
            mainMb.AddBox(barCenter, new V(radius * 0.42f, 0.0032f, 0.0028f), dir, perp, axisZ, headB);
            // Small outer diamond reticle tip
            AddFacetedDiamond(accentMb, center + dir * (radius * 1.26f), dir, perp, axisZ, 0.012f, 0.0065f, 0.0032f, headB);

            // Diagonal tick marks on outer ring
            float da = a + MathF.PI * 0.25f;
            V dDir = axisX * MathF.Cos(da) + axisY * MathF.Sin(da);
            V dPerp = -axisX * MathF.Sin(da) + axisY * MathF.Cos(da);
            accentMb.AddBox(center + dDir * (radius * 1.06f), new V(0.014f, 0.0024f, 0.0024f), dDir, dPerp, axisZ, headB);
        }

        float irid = spec.Iridescence > 0f ? Math.Clamp(spec.Iridescence, 0f, 1f) : 0.58f;
        float emiss = Math.Clamp(spec.Emissive > 0f ? spec.Emissive : 0.88f, 0.55f, 1.8f);
        var mainStyle = new MaterialStyle
        {
            Roughness = 0.14f, Specular = 0.95f, Metallic = 0.78f, Iridescence = irid,
            Emissive = emiss, Rim = 0.55f, Outline = true, ReceiveShadow = false
        };
        var accentStyle = new MaterialStyle
        {
            Roughness = 0.12f, Specular = 0.85f, Iridescence = irid,
            Emissive = Math.Clamp(emiss * 1.15f, 0.65f, 1.8f), Rim = 0.55f, Outline = false, ReceiveShadow = false
        };
        rig.Parts.Add(mainMb.ToSurface("acc_reticle_halo", "Accessories", ringRgb, mainStyle));
        rig.Parts.Add(accentMb.ToSurface("acc_reticle_halo_accent", "Accessories", accentRgb, accentStyle));
    }

    static void BuildCollarBow(Rig rig, AccessorySpec spec, BodyMetrics m)
    {
        int neckB = m.BoneIdx("neck");
        V neckP = m.Bone("neck");
        int collarRgb = RecipeColor.Parse(spec.Color, 0xF6F7FA);
        int bowRgb = RecipeColor.Parse(spec.AccentColor, 0x58C4F2);
        int pinRgb = RecipeColor.Parse(spec.MetalColor ?? spec.TrimColor, 0xDCE4EE);

        float cy = neckP.Y + 0.028f;
        var ring = FittedBand.Neck(rig, m, cy + 0.005f);

        // Crisp detached white shirt collar band + two turned-down pointed collar wings!
        var collarMb = new MeshBuilder();
        AddNeckStrap(collarMb, rig, m, cy + 0.005f, 0.022f, 0.003f, neckB);

        for (int side = -1; side <= 1; side += 2)
        {
            // Sculpted pointed folded white collar flap flaring outward & down over collarbone
            int baseV = collarMb.Vertices.Count;
            const int segs = 10;
            for (int i = 0; i <= segs; i++)
            {
                float t = (float)i / segs; // 0 = front notch, 1 = side/back neck
                float ang = side * float.Lerp(0.18f, 2.25f, t);
                V rad = ring.Out(ang), edge = ring.At(ang) + rad * 0.0055f;
                edge.Y = cy;
                float drop = float.Lerp(0.026f, 0.014f, MathF.Pow(t, 0.75f));
                float flare = float.Lerp(0.015f, 0.007f, t);
                V pTop = edge + new V(0f, 0.0165f, 0f);
                V pBot = edge + new V(0f, 0.0165f - drop, 0f) + rad * flare;
                V nrm = V.Normalize(rad + new V(0f, 0.25f, 0f));
                collarMb.AddVertex(pTop, nrm, new Vector2(t, 0f), neckB);
                collarMb.AddVertex(pBot, nrm, new Vector2(t, 1f), neckB);
            }
            for (int i = 0; i < segs; i++)
            {
                int k = baseV + i * 2;
                if (side > 0) collarMb.AddQuad(k, k + 1, k + 3, k + 2);
                else collarMb.AddQuad(k, k + 2, k + 3, k + 1);
            }
        }

        // Crisp 3D cyan bow tie centered cleanly at throat notch
        var bowMb = new MeshBuilder();
        V front = ring.At(0) + new V(0f, -0.007f, 0.017f);
        for (int side = -1; side <= 1; side += 2)
        {
            AddBowLoop(bowMb, front, side, 0.042f, 0.022f, 0.011f, neckB);
            V t0 = front + new V(side * 0.007f, -0.006f, 0.003f);
            V t1 = front + new V(side * 0.020f, -0.044f, 0.011f);
            bowMb.AddBox((t0 + t1) * 0.5f, new V(0.009f, 0.022f, 0.0025f),
                V.Normalize(new V(1f, side * 0.22f, 0f)), V.Normalize(t1 - t0), V.UnitZ, neckB);
        }
        bowMb.AddBox(front + new V(0, 0, 0.003f), new V(0.0085f, 0.010f, 0.0075f), V.UnitX, V.UnitY, V.UnitZ, neckB);

        var pinMb = new MeshBuilder();
        pinMb.AddSphere(front + new V(0f, 0f, 0.011f), 0.0045f, 0.0045f, 0.0035f, 8, 8, neckB);

        var collarStyle = new MaterialStyle { Roughness = 0.46f, Specular = 0.24f, Sheen = 0.48f, SheenColor = 0xFFFFFF, Rim = 0.42f, ShadowTint = RecipeColor.Scale(collarRgb, 0.74f), Outline = true };
        var bowStyle = new MaterialStyle { Roughness = 0.40f, Specular = 0.34f, Sheen = 0.58f, SheenColor = 0xD8F4FF, Rim = 0.48f, ShadowTint = RecipeColor.Scale(bowRgb, 0.55f), Outline = true };
        var pinStyle = new MaterialStyle { Roughness = 0.16f, Specular = 1.0f, Metallic = 0.92f, Rim = 0.55f };

        rig.Parts.Add(collarMb.ToSurface("acc_collar", "Accessories", collarRgb, collarStyle, twoSided: true, recomputeNormals: true));
        rig.Parts.Add(bowMb.ToSurface("acc_neck_bow", "Accessories", bowRgb, bowStyle, recomputeNormals: true));
        rig.Parts.Add(pinMb.ToSurface("acc_neck_bow_clasp", "Accessories", pinRgb, pinStyle));
    }

    static void BuildElfEars(Rig rig, CharacterRecipe recipe, AccessorySpec spec, BodyMetrics m)
    {
        int headB = m.BoneIdx("head");
        // AccessorySpec.Color defaults to "#23242E" in Recipe.cs; inherit body skin color unless explicitly overridden!
        bool useBodySkin = string.IsNullOrWhiteSpace(spec.Color) || spec.Color.Equals("#23242E", StringComparison.OrdinalIgnoreCase);
        int skinRgb = RecipeColor.Parse(useBodySkin ? recipe.Body?.Skin : spec.Color, 0xBA8262);
        int shadowRgb = RecipeColor.Parse(recipe.Body?.SkinShadow, RecipeColor.Scale(skinRgb, 0.62f));
        float len = Math.Clamp(spec.Length > 0f ? spec.Length : 0.105f, 0.075f, 0.145f);
        float baseH = Math.Clamp(spec.Width > 0f ? spec.Width : 0.036f, 0.024f, 0.050f);

        var earMb = new MeshBuilder();
        var cuffMb = new MeshBuilder();

        for (int side = -1; side <= 1; side += 2)
        {
            V root = new(side * (m.SkullRx * 0.92f), m.EyeY - 0.012f, m.SkullCenter.Z + 0.008f);
            // Sweep gracefully outward, slightly upward and slightly back like a classic high-elf silhouette
            V p1 = root + new V(side * (len * 0.45f), len * 0.14f, -len * 0.14f);
            V p2 = root + new V(side * (len * 1.00f), len * 0.36f, -len * 0.28f);

            const int rings = 12, cs = 10;
            int eBase = earMb.Vertices.Count;
            for (int r = 0; r <= rings; r++)
            {
                float vf = (float)r / rings;
                float u = 1f - vf;
                V p = u * u * root + 2f * u * vf * p1 + vf * vf * p2;
                V tang = V.Normalize(2f * u * (p1 - root) + 2f * vf * (p2 - p1));
                V up = V.Normalize(V.UnitY - tang * V.Dot(V.UnitY, tang));
                V fwd = V.Normalize(V.Cross(tang, up)) * side; // points generally +Z

                // Refined tapered leaf cross-section with soft front pinna hollow and sharp upturned tip
                float hHalf = baseH * 0.5f * (0.85f + 0.25f * MathF.Sin(vf * MathF.PI)) * (1f - MathF.Pow(vf, 1.45f));
                float tHalf = 0.0085f * (1f - MathF.Pow(vf, 1.55f));
                for (int j = 0; j < cs; j++)
                {
                    float a = MathF.Tau * j / cs;
                    float cy = MathF.Sin(a) * hHalf;
                    float cz = MathF.Cos(a) * tHalf;
                    // Subtle concave scoop on front face (cos(a) > 0)
                    if (MathF.Cos(a) > 0.15f) cz *= 0.42f;
                    V pos = p + up * cy + fwd * cz;
                    V nrm = V.Normalize(up * MathF.Sin(a) + fwd * MathF.Cos(a));
                    earMb.AddVertex(pos, nrm, new Vector2((float)j / cs, vf), headB);
                }
            }
            for (int r = 0; r < rings; r++)
            {
                int r0 = eBase + r * cs, r1 = r0 + cs;
                for (int j = 0; j < cs; j++)
                {
                    int jn = (j + 1) % cs;
                    if (side > 0) earMb.AddQuad(r0 + j, r1 + j, r1 + jn, r0 + jn);
                    else earMb.AddQuad(r0 + j, r0 + jn, r1 + jn, r1 + j);
                }
            }
            // Razor-refined pointed elf ear tip cap
            V tipDir = V.Normalize(p2 - p1);
            int tipV = earMb.AddVertex(p2 + tipDir * 0.007f, tipDir, new Vector2(0.5f, 1f), headB);
            int lastR = eBase + rings * cs;
            for (int j = 0; j < cs; j++)
            {
                if (side > 0) earMb.AddTri(lastR + j, tipV, lastR + (j + 1) % cs);
                else earMb.AddTri(lastR + j, lastR + (j + 1) % cs, tipV);
            }

            // Optional dainty metallic silver elf ear-cuffs near mid-helix
            if (!string.IsNullOrWhiteSpace(spec.MetalColor))
            {
                for (int c = 0; c < 2; c++)
                {
                    float vf = 0.46f + c * 0.15f;
                    float u = 1f - vf;
                    V p = u * u * root + 2f * u * vf * p1 + vf * vf * p2;
                    V tang = V.Normalize(2f * u * (p1 - root) + 2f * vf * (p2 - p1));
                    V up = V.Normalize(V.UnitY - tang * V.Dot(V.UnitY, tang));
                    V fwd = V.Normalize(V.Cross(tang, up)) * side;
                    float hHalf = baseH * 0.5f * (0.85f + 0.25f * MathF.Sin(vf * MathF.PI)) * (1f - MathF.Pow(vf, 1.45f));
                    cuffMb.AddTorus(p + up * (hHalf * 0.72f), up, fwd, 0.0058f, 0.0018f, 14, 6, headB);
                }
            }
        }

        // Named "acc_elf_ears_skin" so AnimeShader.IsSkin matches face_skin/skin_body seamlessly!
        float sss = spec.Sss > 0f ? Math.Clamp(spec.Sss, 0f, 1f) : 0.70f;
        var earStyle = new MaterialStyle
        {
            Roughness = Math.Clamp(recipe.Body?.SkinRoughness ?? 0.30f, 0.14f, 0.90f),
            Specular = Math.Clamp(recipe.Body?.SkinSpecular ?? 0.65f, 0f, 1.2f),
            Emissive = .2f * Math.Clamp(recipe.Body?.SkinGlow ?? 0f, 0f, 1f),
            Clearcoat = Math.Clamp(recipe.Body?.SkinClearcoat ?? 0.28f, 0f, 0.8f),
            ClearcoatRoughness = 0.24f,
            Sss = sss,
            SssColor = RecipeColor.Parse(spec.SssColor, 0xE86C58),
            Rim = 0.38f,
            ShadowTint = shadowRgb,
            Outline = true
        };
        rig.Parts.Add(earMb.ToSurface("acc_elf_ears_skin", "Accessories", skinRgb, earStyle, recomputeNormals: true));
        if (cuffMb.Vertices.Count > 0)
        {
            int metalRgb = RecipeColor.Parse(spec.MetalColor, 0xDCE4EE);
            var metalStyle = new MaterialStyle { Roughness = 0.16f, Specular = 1.0f, Metallic = 0.94f, Anisotropy = 0.78f, Rim = 0.55f };
            rig.Parts.Add(cuffMb.ToSurface("acc_elf_ear_cuffs", "Accessories", metalRgb, metalStyle));
        }
    }

    static void BuildBlindfold(Rig rig, AccessorySpec spec, BodyMetrics m)
    {
        int headB = m.BoneIdx("head");
        int clothRgb = RecipeColor.Parse(spec.Color, 0x161720);
        float bandHalfH = Math.Clamp(spec.Width > 0f ? spec.Width * 0.5f : 0.023f, 0.016f, 0.034f);

        // Disable over-hair ghosting on covered face eyelash/brow layers so eyes/lashes NEVER bleed through the silk blindfold!
        foreach (var p in rig.Parts)
        {
            if (p.MaterialGroup == "Face" && p.Style != null && p.Style.RenderLayer >= 2)
            {
                p.Style.RenderLayer = 0;
                p.Style.OverHairAlpha = 0f;
            }
        }

        // Sample actual face/skull contour at eye level so the silk band hugs nose bridge & cheeks snugly with zero clipping!
        var facePart = rig.Parts.Find(p => p.Name == "face_skin");
        float SampleHeadRadiusAtAz(float az, float y)
        {
            float dx = MathF.Sin(az), dz = MathF.Cos(az);
            float best = 0f;
            if (facePart != null)
            {
                foreach (var v in facePart.Vertices)
                {
                    if (MathF.Abs(v.Y - y) > 0.016f) continue;
                    float rx = v.X - m.SkullCenter.X, rz = v.Z - m.SkullCenter.Z;
                    float len = MathF.Sqrt(rx * rx + rz * rz);
                    if (len < 0.03f) continue;
                    float dot = (rx * dx + rz * dz) / len;
                    if (dot > 0.94f && len > best) best = len;
                }
            }
            float ellipR = 1f / MathF.Sqrt((dx * dx) / (m.SkullRx * m.SkullRx) + (dz * dz) / (m.SkullRz * m.SkullRz));
            return MathF.Max(best, ellipR);
        }

        var mb = new MeshBuilder();
        const int segs = 48, rings = 6;
        int baseV = mb.Vertices.Count;
        float eyeY = m.EyeY - 0.005f; // The lower lid needs more cover than the brow, which the fringe hides.

        for (int r = 0; r <= rings; r++)
        {
            float vf = (float)r / rings; // 0 = bottom edge, 1 = top edge
            float vOff = (vf - 0.5f) * 2f; // -1..+1
            for (int s = 0; s <= segs; s++)
            {
                float u = (float)s / segs;
                float az = u * MathF.Tau; // 0 = dead front nose bridge, PI = back of head
                float frontness = Math.Clamp(MathF.Cos(az), 0f, 1f);
                // Taper slightly narrower toward the back knot while staying plush & wide across the eyes!
                float localHalfH = bandHalfH * float.Lerp(0.58f, 1.06f, MathF.Pow(frontness, 0.7f));
                // Subtle nose-bridge arch contour at dead front bottom edge
                float noseBridgeLift = (r == 0 ? 0.0055f : 0.0025f * (1f - vf)) * MathF.Exp(-MathF.Pow(MathF.Sin(az) / 0.20f, 2f)) * frontness;
                float y = eyeY + vOff * localHalfH + noseBridgeLift;

                float rad = SampleHeadRadiusAtAz(az, y) + float.Lerp(0.0055f, 0.0085f, frontness);
                // Subtle horizontal silk gather folds across front
                float silkFold = 0.0014f * MathF.Sin(vf * MathF.Tau * 2.0f) * frontness;
                float x = m.SkullCenter.X + MathF.Sin(az) * (rad + silkFold);
                float z = m.SkullCenter.Z + MathF.Cos(az) * (rad + silkFold);
                V nrm = V.Normalize(new V(MathF.Sin(az), vOff * 0.22f, MathF.Cos(az)));
                mb.AddVertex(new V(x, y, z), nrm, new Vector2(u, vf), headB);
            }
        }
        int stride = segs + 1;
        for (int r = 0; r < rings; r++)
            for (int s = 0; s < segs; s++)
            {
                int a = baseV + r * stride + s, b = a + stride;
                mb.AddQuad(a, a + 1, b + 1, b);
            }

        // Sculpted silk knot + two graceful trailing ribbon tails at the back of the head (-Z)
        V knotPos = new(m.SkullCenter.X, eyeY, m.SkullCenter.Z - m.SkullRz - 0.014f);
        mb.AddSphere(knotPos, 0.012f, 0.010f, 0.009f, 8, 10, headB);
        for (int side = -1; side <= 1; side += 2)
        {
            V t0 = knotPos + new V(side * 0.008f, -0.004f, -0.004f);
            V t1 = knotPos + new V(side * 0.032f, -0.085f, -0.032f);
            mb.AddBox((t0 + t1) * 0.5f, new V(0.011f, 0.044f, 0.0028f),
                V.Normalize(new V(1f, side * 0.25f, 0f)), V.Normalize(t1 - t0), V.UnitZ, headB);
        }

        var style = new MaterialStyle
        {
            Roughness = 0.34f,
            Specular = 0.42f,
            Sheen = 0.72f,
            SheenColor = 0x5C6480,
            Clearcoat = 0.28f,
            ClearcoatRoughness = 0.20f,
            Rim = 0.45f,
            ShadowTint = 0x0A0A10,
            Outline = true
        };
        rig.Parts.Add(mb.ToSurface("acc_blindfold", "Accessories", clothRgb, style, twoSided: true, recomputeNormals: true));
    }

    static void BuildLaceHeadband(Rig rig, AccessorySpec spec, BodyMetrics m)
    {
        int headB = m.BoneIdx("head");
        int laceRgb = RecipeColor.Parse(spec.Color, 0xF6F7FA);
        int ribbonRgb = RecipeColor.Parse(spec.AccentColor, 0xC41E32);

        V bandCenter = new(0f, m.SkullCenter.Y + 0.016f, m.SkullCenter.Z + 0.022f);
        float rx = m.SkullRx + 0.023f;
        float ry = m.SkullRy + 0.021f;

        // 1) Crimson satin headband arch + dainty side bows
        var ribbonMb = new MeshBuilder();
        int bSegs = 32;
        int rBase = ribbonMb.Vertices.Count;
        for (int i = 0; i <= bSegs; i++)
        {
            float t = (float)i / bSegs;
            float ang = float.Lerp(-MathF.PI * 0.48f, MathF.PI * 0.48f, t);
            V dir = new(MathF.Sin(ang), MathF.Cos(ang), 0f);
            V c = bandCenter + new V(dir.X * rx, dir.Y * ry, 0f);
            ribbonMb.AddVertex(c + new V(0, 0, 0.009f), dir, new Vector2(t, 0), headB);
            ribbonMb.AddVertex(c - new V(0, 0, 0.009f), dir, new Vector2(t, 1), headB);
        }
        for (int i = 0; i < bSegs; i++)
        {
            int k = rBase + i * 2;
            ribbonMb.AddQuad(k, k + 2, k + 3, k + 1);
        }
        // Dainty crimson accent bows flanking the upper sides of the maid headband!
        for (int side = -1; side <= 1; side += 2)
        {
            float ang = side * 0.88f;
            V bPos = bandCenter + new V(MathF.Sin(ang) * (rx + 0.008f), MathF.Cos(ang) * (ry + 0.008f), 0.008f);
            AddBowLoop(ribbonMb, bPos, 1, 0.022f, 0.013f, 0.007f, headB);
            AddBowLoop(ribbonMb, bPos, -1, 0.022f, 0.013f, 0.007f, headB);
        }

        // 2) Crisp white scalloped ruffled maid-style lace crest arching behind the bangs!
        var laceMb = new MeshBuilder();
        int lSegs = 240; // Eight samples to each pleat, so frills curve instead of spiking.
        const int lRings = 4;
        int lBase = laceMb.Vertices.Count;
        for (int r = 0; r <= lRings; r++)
        {
            float vf = (float)r / lRings; // 0 = sewn onto ribbon, 1 = outer scalloped lace crown crest
            for (int i = 0; i <= lSegs; i++)
            {
                float u = (float)i / lSegs;
                float ang = float.Lerp(-MathF.PI * 0.44f, MathF.PI * 0.44f, u);
                float env = MathF.Sin(u * MathF.PI); // tapers gracefully at ear tips, tallest over crown!
                float scallop = MathF.Abs(MathF.Sin(u * 15f * MathF.PI));
                float pleat = MathF.Sin(u * 30f * MathF.PI);
                V dir = new(MathF.Sin(ang), MathF.Cos(ang), 0f);
                float rise = (0.012f + 0.022f * env + 0.007f * scallop * env) * vf;
                float zOff = 0.004f + 0.006f * pleat * vf * vf + 0.008f * vf;
                V pos = bandCenter + new V(dir.X * (rx + rise), dir.Y * (ry + rise), zOff);
                V nrm = V.Normalize(new V(dir.X * 0.35f, dir.Y * 0.35f, 0.90f));
                laceMb.AddVertex(pos, nrm, new Vector2(u, vf), headB);
            }
        }
        int lStride = lSegs + 1;
        for (int r = 0; r < lRings; r++)
            for (int i = 0; i < lSegs; i++)
            {
                int a = lBase + r * lStride + i, b = a + lStride;
                laceMb.AddQuad(a, a + 1, b + 1, b);
            }

        var ribbonStyle = new MaterialStyle { Roughness = 0.36f, Specular = 0.38f, Sheen = 0.62f, SheenColor = 0xFF8898, Rim = 0.45f, ShadowTint = RecipeColor.Scale(ribbonRgb, 0.50f), Outline = true };
        var laceStyle = new MaterialStyle { Roughness = 0.52f, Specular = 0.22f, Sheen = 0.65f, SheenColor = 0xFFFFFF, Rim = 0.48f, ShadowTint = RecipeColor.Scale(laceRgb, 0.74f), Outline = true };

        rig.Parts.Add(ribbonMb.ToSurface("acc_headband_ribbon", "Accessories", ribbonRgb, ribbonStyle, twoSided: true, recomputeNormals: true));
        rig.Parts.Add(laceMb.ToSurface("acc_headband_lace", "Accessories", laceRgb, laceStyle, twoSided: true, recomputeNormals: true));
    }

    static void BuildFeatherWings(Rig rig, AccessorySpec spec, BodyMetrics m)
    {
        int chestB = m.BoneIdx("chest");
        V chestP = m.Bone("chest");
        int mainRgb = RecipeColor.Parse(spec.Color, 0x28233A);
        int tipRgb = RecipeColor.Parse(spec.AccentColor, 0x4A3A6A);
        float span = Math.Clamp(spec.Length > 0.30f ? spec.Length : 0.62f, 0.36f, 0.95f);
        float hRef = Math.Clamp(m.Height / 1.66f, 0.75f, 1.30f);
        span *= hRef;

        var mb = new MeshBuilder();
        V baseCenter = new(0f, float.Lerp(m.ChestY, m.UpperChestY, 0.45f), m.BackSpineZ - 0.088f * hRef);

        // Two-tone feather gradient texture (dark indigo/charcoal base to plum-tinted feathered tips)
        const int tw = 64, th = 128;
        var tex = new int[tw * th];
        for (int y = 0; y < th; y++)
        {
            float vf = (float)y / (th - 1);
            int rowC = RecipeColor.Lerp(mainRgb, tipRgb, MathF.Pow(vf, 1.4f));
            for (int x = 0; x < tw; x++)
            {
                float uf = (float)x / (tw - 1);
                float quill = MathF.Abs(uf - 0.5f) < 0.045f ? 0.78f : 1.0f;
                float barb = 0.94f + 0.08f * MathF.Sin((vf * 26f + MathF.Abs(uf - 0.5f) * 8f) * MathF.PI);
                tex[y * tw + x] = RecipeColor.WithAlpha(RecipeColor.Scale(rowC, quill * barb), 255);
            }
        }

        for (int side = -1; side <= 1; side += 2)
        {
            string sName = side > 0 ? "left" : "right";
            V rootPos = baseCenter + new V(side * 0.042f * hRef, 0.012f * hRef, -0.008f * hRef);

            // Sculpted curved wing arch spine (leading edge extending outward & gently downward)
            V ArchPoint(float u)
            {
                float x = side * (0.042f * hRef + span * u);
                float y = rootPos.Y + (0.075f * MathF.Sin(u * MathF.PI * 0.62f) - 0.14f * u * u) * hRef;
                float z = rootPos.Z - (0.055f + 0.14f * MathF.Pow(u, 0.85f)) * hRef;
                return new V(x, y, z);
            }

            // 3-bone directional wing chain along the leading arch so SpringSolver computes exact
            // outward LocalDir vectors for root, mid-span, and wingtip instead of falling back to -Z.
            V p0 = rootPos;
            V p1 = ArchPoint(0.45f);
            V p2 = ArchPoint(0.88f);
            string bName0 = $"wing_{sName}_0";
            string bName1 = $"wing_{sName}_1";
            string bName2 = $"wing_{sName}_2";

            int wingB0 = rig.Base.Count;
            rig.Base.Add(new Joint(bName0, "chest", p0 - chestP));
            rig.Rest[bName0] = p0;

            int wingB1 = rig.Base.Count;
            rig.Base.Add(new Joint(bName1, bName0, p1 - p0));
            rig.Rest[bName1] = p1;

            int wingB2 = rig.Base.Count;
            rig.Base.Add(new Joint(bName2, bName1, p2 - p1));
            rig.Rest[bName2] = p2;

            rig.Springs.Add(new SpringChain
            {
                Name = $"wing_{sName}_spring",
                Bones = [bName0, bName1, bName2],
                Stiffness = 0.90f,
                Drag = 0.48f,
                Gravity = 0.03f,
                Radius = 0.04f,
                MaxAngle = 8f
            });

            // Two overlapping rows of pointed stylized anime feathers (primary flight + upper coverts)
            for (int row = 0; row < 2; row++)
            {
                int featherCount = row == 0 ? 11 : 8;
                for (int f = 0; f < featherCount; f++)
                {
                    float u = (float)f / (featherCount - 1);
                    float uArch = float.Lerp(row == 0 ? 0.06f : 0.04f, row == 0 ? 0.96f : 0.80f, u);
                    V fRoot = ArchPoint(uArch);
                    fRoot += new V(0f, row == 0 ? 0f : 0.014f * hRef, row == 0 ? -0.004f * f : 0.014f * hRef);

                    // Feather length fans out long at outer wingtips and shorter near the back
                    float fLen = span * (row == 0 ? float.Lerp(0.30f, 0.56f, MathF.Pow(u, 0.72f)) : float.Lerp(0.18f, 0.30f, u));
                    float fWidth = (row == 0 ? 0.046f : 0.040f) * hRef * (0.85f + 0.25f * u);
                    float fThick = 0.0055f * hRef;

                    // Sweep outward and downward like sweeping fallen-angel wings
                    V fDir = V.Normalize(new V(
                        side * float.Lerp(0.28f, 0.95f, u),
                        float.Lerp(-0.88f, -0.34f, u),
                        -0.22f - 0.12f * u));
                    V fNorm = V.Normalize(new V(-side * 0.14f, 0.18f, -0.96f));
                    V fSide = V.Normalize(V.Cross(fDir, fNorm));
                    fNorm = V.Normalize(V.Cross(fSide, fDir));

                    // Build sleek curved tapered feather blade (6 lengthwise rings, diamond cross-section)
                    const int segs = 6;
                    int b0 = mb.Vertices.Count;
                    for (int k = 0; k <= segs; k++)
                    {
                        float t = (float)k / segs;
                        float env = MathF.Sin(MathF.Pow(t, 0.65f) * MathF.PI);
                        float hw = fWidth * (0.35f + 0.65f * env) * (1f - 0.78f * t * t);
                        float ht = fThick * (1f - 0.70f * t);
                        // Graceful slight backward curl toward the feather tip
                        V c = fRoot + fDir * (fLen * t) + fNorm * (0.022f * hRef * t * t);
                        // Smooth 2-bone skinning along the 3-bone span chain: chest -> wing_0 -> wing_1 -> wing_2
                        float s = Math.Clamp(uArch + t * 0.12f, 0f, 1f);
                        int skinA, skinB;
                        float wA, wB;
                        if (s < 0.14f)
                        {
                            wA = Math.Clamp(0.45f + (s / 0.14f) * 0.55f, 0.45f, 1f);
                            skinA = wingB0; skinB = chestB; wB = 1f - wA;
                        }
                        else if (s < 0.48f)
                        {
                            float blend = (s - 0.14f) / 0.34f;
                            skinA = wingB0; wA = 1f - blend; skinB = wingB1; wB = blend;
                        }
                        else
                        {
                            float blend = Math.Clamp((s - 0.48f) / 0.40f, 0f, 1f);
                            skinA = wingB1; wA = 1f - blend; skinB = wingB2; wB = blend;
                        }
                        mb.AddVertex(c - fSide * hw, -fSide, new Vector2(0f, t), skinA, wA, skinB, wB);
                        mb.AddVertex(c + fNorm * ht, fNorm, new Vector2(0.5f, t), skinA, wA, skinB, wB);
                        mb.AddVertex(c + fSide * hw, fSide, new Vector2(1f, t), skinA, wA, skinB, wB);
                        mb.AddVertex(c - fNorm * ht, -fNorm, new Vector2(0.5f, t), skinA, wA, skinB, wB);
                    }
                    for (int k = 0; k < segs; k++)
                    {
                        int r0 = b0 + k * 4, r1 = b0 + (k + 1) * 4;
                        for (int j = 0; j < 4; j++)
                        {
                            int jn = (j + 1) % 4;
                            mb.AddQuad(r0 + j, r0 + jn, r1 + jn, r1 + j);
                        }
                    }
                }
            }
        }

        var wingStyle = new MaterialStyle
        {
            Roughness = 0.56f, Specular = 0.24f, Sheen = 0.45f,
            SheenColor = RecipeColor.Lerp(tipRgb, 0xFFFFFF, 0.45f),
            Rim = 0.48f, RimColor = RecipeColor.Lerp(tipRgb, 0xE8D8FF, 0.50f),
            ShadowTint = RecipeColor.Scale(mainRgb, 0.52f), Outline = true
        };
        rig.Parts.Add(mb.ToSurface("acc_wings", "Accessories", 0xffffff, wingStyle, tex, tw, th, twoSided: true, recomputeNormals: true));
    }

    static void BuildShoulderCape(Rig rig, AccessorySpec spec, BodyMetrics m)
    {
        int uChestB = m.BoneIdx("upperChest");
        V uChestP = m.Bone("upperChest");
        int outerRgb = RecipeColor.Parse(spec.Color, 0x1A1822);
        int innerRgb = RecipeColor.Parse(spec.InnerColor ?? spec.AccentColor, 0x6E32B8);
        float hRef = Math.Clamp(m.Height / 1.66f, 0.75f, 1.30f);
        float capeLen = Math.Clamp(spec.Length > 0.35f ? spec.Length : 0.78f, 0.45f, 1.15f) * hRef;

        // Append a 3-bone damped cape chain behind the shoulders so the mantle sways cleanly
        const int cBones = 3;
        int[] boneIds = new int[cBones];
        string[] boneNames = new string[cBones];
        string parent = "upperChest";
        V prevP = uChestP;
        float topY = m.NeckY - 0.015f * hRef;
        float gluteClearZ = MathF.Min(m.BackSpineZ - 0.135f * hRef, m.GluteRearZ - 0.045f * hRef);

        for (int b = 0; b < cBones; b++)
        {
            float vf = (float)b / cBones;
            float drape = 1f - MathF.Pow(1f - vf, 2.2f);
            V p = new(0f, topY - capeLen * vf, float.Lerp(m.BackSpineZ - 0.088f * hRef, gluteClearZ - 0.055f * hRef, drape));
            boneNames[b] = $"cape_{b}";
            boneIds[b] = rig.Base.Count;
            rig.Base.Add(new Joint(boneNames[b], parent, p - prevP));
            rig.Rest[boneNames[b]] = p;
            parent = boneNames[b];
            prevP = p;
        }
        rig.Springs.Add(new SpringChain
        {
            Name = "shoulder_cape_spring",
            Bones = boneNames,
            Stiffness = 0.38f,
            Drag = 0.32f,
            Gravity = 0.46f,
            Radius = 0.06f,
            MaxAngle = 18f
        });

        // Two-tone inner purple gradient texture (dark plum near shoulders -> bright glowing violet at hem!)
        const int tw = 64, th = 128;
        var innerTex = new int[tw * th];
        int deepInner = RecipeColor.Scale(innerRgb, 0.32f);
        for (int y = 0; y < th; y++)
        {
            float vf = (float)y / (th - 1);
            int c = RecipeColor.Lerp(deepInner, innerRgb, MathF.Pow(vf, 1.25f));
            for (int x = 0; x < tw; x++)
                innerTex[y * tw + x] = RecipeColor.WithAlpha(c, 255);
        }

        const int rows = 16, cols = 20;
        var outerMb = new MeshBuilder();
        var innerMb = new MeshBuilder();
        float topHalfW = m.ShoulderX * 1.10f;
        float botHalfW = MathF.Max(m.HipRadiusX * 1.80f, topHalfW * 2.08f);

        for (int r = 0; r <= rows; r++)
        {
            float vf = (float)r / rows;
            float y = topY - capeLen * vf;
            float halfW = float.Lerp(topHalfW, botHalfW, MathF.Pow(vf, 0.85f));
            // Natural gravity drape: sweeps softly out over shoulders & glutes, then hangs gracefully downward
            float drapeZ = 1f - MathF.Pow(1f - vf, 2.3f);
            float baseZ = float.Lerp(m.BackSpineZ - 0.086f * hRef, gluteClearZ - 0.062f * hRef, drapeZ);

            // Smooth bone blending along cape vertical chain
            float bf = vf * (cBones - 1);
            int b0 = Math.Clamp((int)MathF.Floor(bf), 0, cBones - 1);
            int b1 = Math.Clamp(b0 + 1, 0, cBones - 1);
            float bt = bf - b0;
            int id0 = vf < 0.14f ? uChestB : boneIds[b0];
            int id1 = boneIds[b1];
            float w1 = vf < 0.14f ? vf / 0.14f : bt;
            float w0 = 1f - w1;

            for (int c = 0; c <= cols; c++)
            {
                float u = (float)c / cols; // 0 = right edge (-X), 1 = left edge (+X)
                float s = u * 2f - 1f;     // -1 .. +1
                float arch = MathF.Cos(s * MathF.PI * 0.5f);
                float ripple = MathF.Sin(s * MathF.PI * 4f) * 0.014f * vf * hRef;
                float x = s * halfW;
                // Wrap gently forward over the shoulders at top, fall into soft folds behind glutes & hips below
                float zWrap = float.Lerp(0.064f * (1f - arch), -0.036f * arch, MathF.Pow(vf, 0.60f)) * hRef;
                V pos = new(x, y - 0.014f * arch * vf * hRef, baseZ + zWrap + ripple);
                V outN = V.Normalize(new V(s * 0.35f, 0.05f, -0.93f));

                outerMb.AddVertex(pos + outN * 0.0022f, outN, new Vector2(u, vf), id0, w0, id1, w1);
                innerMb.AddVertex(pos - outN * 0.0022f, -outN, new Vector2(u, vf), id0, w0, id1, w1);
            }
        }

        int stride = cols + 1;
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                int a = r * stride + c, b = a + stride;
                // Outer faces backward (-Z); inner faces forward (+Z)
                outerMb.AddQuad(a, a + 1, b + 1, b);
                innerMb.AddQuad(a, b, b + 1, a + 1);
            }

        var outerStyle = new MaterialStyle
        {
            Roughness = 0.62f, Specular = 0.18f, Sheen = 0.35f, SheenColor = innerRgb,
            Rim = 0.42f, RimColor = RecipeColor.Lerp(innerRgb, 0xFFFFFF, 0.45f),
            ShadowTint = RecipeColor.Scale(outerRgb, 0.45f), Outline = true
        };
        var innerStyle = new MaterialStyle
        {
            Roughness = 0.48f, Specular = 0.28f, Sheen = 0.52f, SheenColor = RecipeColor.Lerp(innerRgb, 0xFFFFFF, 0.50f),
            Rim = 0.45f, RimColor = RecipeColor.Lerp(innerRgb, 0xFFFFFF, 0.55f),
            ShadowTint = RecipeColor.Scale(innerRgb, 0.52f), Outline = true
        };

        rig.Parts.Add(outerMb.ToSurface("acc_cape_outer", "Accessories", outerRgb, outerStyle, recomputeNormals: true));
        rig.Parts.Add(innerMb.ToSurface("acc_cape_inner", "Accessories", 0xffffff, innerStyle, innerTex, tw, th, recomputeNormals: true));
    }
}
