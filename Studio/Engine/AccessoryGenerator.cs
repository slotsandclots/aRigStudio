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
                case "rabbitears":
                    BuildRabbitEars(rig, spec, m);
                    break;
                case "rogueears":
                    BuildRogueEars(rig, spec, m);
                    break;
                case "pomtail":
                    BuildPomTail(rig, spec, m);
                    break;
                case "spadetail":
                    BuildSpadeTail(rig, spec, m);
                    break;
                case "neckbow":
                    BuildNeckBow(rig, spec, m);
                    break;
                case "spikedchoker":
                    BuildSpikedChoker(rig, spec, m);
                    break;
                case "thighgarter":
                    BuildThighGarter(rig, spec, m);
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
            float rx = m.SkullRx + 0.022f, ry = m.SkullRy + 0.020f;
            V c = bandCenter + new V(dir.X * rx, dir.Y * ry, 0f);
            outerMb.AddVertex(c + new V(0, 0, 0.008f), dir, new Vector2(t, 0), headB);
            outerMb.AddVertex(c - new V(0, 0, 0.008f), dir, new Vector2(t, 1), headB);
        }
        for (int i = 0; i < bSegs; i++)
        {
            int k = bBase + i * 2;
            outerMb.AddQuad(k, k + 2, k + 3, k + 1);
        }

        // Two sculpted rabbit ears with 2-bone spring chains each! Right ear tall, left ear playfully cocked!
        for (int side = -1; side <= 1; side += 2)
        {
            bool cocked = side > 0; // left ear (+X) playfully cocked outward/forward!
            string sideTag = side > 0 ? "L" : "R";

            V rootPos = new(side * 0.044f, m.CrownY + 0.012f, m.SkullCenter.Z + 0.012f);
            V midDir = V.Normalize(new V(side * (cocked ? 0.22f : 0.14f), 0.96f, cocked ? 0.06f : -0.04f));
            V midPos = rootPos + midDir * (earLen * 0.50f);

            V tipDir = cocked
                ? V.Normalize(new V(side * MathF.Sin(cockRad + 0.42f), MathF.Cos(cockRad + 0.42f), 0.34f))
                : V.Normalize(new V(side * 0.18f, 0.96f, -0.06f));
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
                    outerMb.AddQuad(r0 + j, r0 + (j + 1) % cs, r1 + (j + 1) % cs, r1 + j);
            }
            V tip = root + dir * (len + 0.005f);
            int tipV = outerMb.AddVertex(tip, dir, new Vector2(0.5f, 1f), headB);
            int lastR = eBase + rings * cs;
            for (int j = 0; j < cs; j++) outerMb.AddTri(lastR + j, lastR + (j + 1) % cs, tipV);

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

    static void BuildPomTail(Rig rig, AccessorySpec spec, BodyMetrics m)
    {
        int hipsB = m.BoneIdx("hips");
        V hipsP = m.Bone("hips");
        int rgb = RecipeColor.Parse(spec.Color, 0xFAF5F2);
        float r = Math.Clamp(spec.Radius, 0.040f, 0.095f);

        V tailRoot = new(0f, m.HipsY - 0.032f, m.BackSpineZ - 0.115f);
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

        // Sinuous S-curve tail launching cleanly BELOW & BEHIND the asymmetrical skirt hem (ZERO fabric piercing!)
        // Exits well beneath the back-left skirt fold and sweeps gracefully out past the right calf (-X)!
        V p0 = new(0f, m.HipsY - 0.175f, m.BackSpineZ - m.HipRadiusX - 0.082f);
        V p1 = new(-0.09f, m.HipsY - 0.43f, m.BackSpineZ - 0.41f);
        V p2 = new(-0.31f, m.HipsY - 0.48f, m.BackSpineZ - 0.24f);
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
                tubeMb.AddQuad(r0 + j, r0 + (j + 1) % sides, r1 + (j + 1) % sides, r1 + j);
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
        float r = m.NeckRadius + 0.0028f;
        V center = new(0f, cy, neckP.Z + 0.004f);

        // Velvet choker band
        var chokerMb = new MeshBuilder();
        AddCylinderBand(chokerMb, center, r, r, 0.016f, 0.0035f, 28, neckB);

        // 3D Sculpted Double-Loop Ribbon Bow + Two Flared Ribbon Tails at front throat
        var bowMb = new MeshBuilder();
        V front = center + new V(0f, -0.004f, r + 0.009f);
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
        float r = m.NeckRadius + 0.0030f;
        V center = new(0f, cy, neckP.Z + 0.004f);

        var bandMb = new MeshBuilder();
        AddCylinderBand(bandMb, center, r, r, 0.018f, 0.004f, 28, neckB);

        var metalMb = new MeshBuilder();
        int spikes = Math.Clamp(spec.Studs > 0 ? spec.Studs : 8, 6, 14);
        for (int i = 0; i < spikes; i++)
        {
            float a = MathF.Tau * i / spikes;
            if (MathF.Abs(MathF.Sin(a)) < 0.22f && MathF.Cos(a) > 0.8f) continue; // leave front center for O-ring
            V dir = new(MathF.Sin(a), 0f, MathF.Cos(a));
            V bPos = center + dir * (r + 0.003f);
            metalMb.AddCone(bPos, bPos + dir * 0.011f, 0.0038f, 6, neckB);
        }
        // Dangling front brass O-ring & stud mount
        V ringTop = center + new V(0f, -0.002f, r + 0.006f);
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
        V center = V.Lerp(hipP, kneeP, t);
        float r = m.ThighRadius * float.Lerp(1.06f, 0.84f, t) + 0.004f;

        int strapRgb = RecipeColor.Parse(spec.Color, 0x232734);
        int gemRgb = RecipeColor.Parse(spec.GemColor ?? spec.AccentColor, 0x2FB5B0);
        int metalRgb = RecipeColor.Parse(spec.MetalColor, 0xD9B566);

        var strapMb = new MeshBuilder();
        var gemMb = new MeshBuilder();
        var metalMb = new MeshBuilder();

        // Double sleek thigh garter straps
        AddCylinderBand(strapMb, center + new V(0, 0.010f, 0), r, r, 0.013f, 0.0035f, 28, legB);
        AddCylinderBand(strapMb, center - new V(0, 0.012f, 0), r * 0.985f, r * 0.985f, 0.009f, 0.0032f, 28, legB);

        // Diamond electric-teal gem studs around front/outer thigh
        float sideSign = left ? 1f : -1f;
        for (int i = -1; i <= 2; i++)
        {
            float a = sideSign * (0.25f + i * 0.55f);
            V dir = new(MathF.Sin(a), 0f, MathF.Cos(a));
            V perp = new(MathF.Cos(a), 0f, -MathF.Sin(a));
            V pos = center + new V(0, 0.010f, 0) + dir * (r + 0.0045f);
            AddFacetedDiamond(gemMb, pos, V.UnitY, perp, dir, 0.011f, 0.0075f, 0.0045f, legB);
            metalMb.AddTorus(pos - dir * 0.001f, perp, V.UnitY, 0.0085f, 0.0018f, 12, 6, legB);
        }

        float gemIrid = spec.Iridescence > 0f ? Math.Clamp(spec.Iridescence, 0f, 1f) : 0.68f;
        float gemCoat = spec.Clearcoat > 0f ? Math.Clamp(spec.Clearcoat, 0f, 1f) : 0.75f;
        var strapStyle = new MaterialStyle { Roughness = 0.25f, Specular = 0.80f, Clearcoat = 0.72f, ClearcoatRoughness = 0.09f, Rim = 0.40f };
        var gemStyle = new MaterialStyle { Roughness = 0.10f, Specular = 1.0f, Clearcoat = gemCoat, ClearcoatRoughness = 0.05f, Iridescence = gemIrid, Emissive = 0.40f, Rim = 0.60f, Outline = false };
        var metalStyle = new MaterialStyle { Roughness = 0.18f, Specular = 1.0f, Metallic = 0.92f, Anisotropy = Math.Clamp(spec.Anisotropy, 0f, 1f), Rim = 0.55f };

        rig.Parts.Add(strapMb.ToSurface("acc_thigh_garter", "Accessories", strapRgb, strapStyle, recomputeNormals: true));
        rig.Parts.Add(gemMb.ToSurface("acc_garter_gems", "Accessories", gemRgb, gemStyle));
        rig.Parts.Add(metalMb.ToSurface("acc_garter_metal", "Accessories", metalRgb, metalStyle));
    }

    static void BuildBandAccessory(Rig rig, AccessorySpec spec, BodyMetrics m, int idx)
    {
        int rgb = RecipeColor.Parse(spec.Color, 0x23242E);
        string on = (spec.On ?? "").ToLowerInvariant();
        var mb = new MeshBuilder();
        int bone;
        V center;
        float rx, rz;

        if (on == "neck")
        {
            bone = m.BoneIdx("neck");
            V np = m.Bone("neck");
            center = new(0, np.Y + 0.02f, np.Z + 0.006f);
            rx = rz = m.NeckRadius + 0.004f;
        }
        else if (on == "torso")
        {
            bone = m.BoneIdx("hips");
            float y = float.Lerp(m.HipsY - 0.02f, m.UpperChestY, Math.Clamp(spec.At, 0.1f, 0.9f));
            center = new(0, y, m.BackSpineZ);
            rx = float.Lerp(m.HipRadiusX, m.WaistRadiusX, Math.Clamp(spec.At, 0f, 1f)) + 0.012f;
            rz = rx * 0.82f;
        }
        else
        {
            bool left = !string.Equals(spec.Side, "right", StringComparison.OrdinalIgnoreCase);
            bone = m.BoneIdx(left ? "leftUpperLeg" : "rightUpperLeg");
            center = V.Lerp(m.Bone(left ? "leftUpperLeg" : "rightUpperLeg"), m.Bone(left ? "leftLowerLeg" : "rightLowerLeg"), Math.Clamp(spec.At, 0.1f, 0.9f));
            rx = rz = m.ThighRadius + 0.005f;
        }

        AddCylinderBand(mb, center, rx, rz, Math.Clamp(spec.Width, 0.006f, 0.04f), Math.Clamp(spec.Thickness, 0.003f, 0.015f), 28, bone);
        var style = new MaterialStyle { Roughness = 0.32f, Specular = 0.65f, Rim = 0.35f };
        rig.Parts.Add(mb.ToSurface($"acc_band_{idx}", "Accessories", rgb, style, recomputeNormals: true));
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
        const int uSegs = 10, vSegs = 8;
        int baseV = mb.Vertices.Count;
        for (int i = 0; i <= uSegs; i++)
        {
            float u = (float)i / uSegs; // 0 = knot, 1 = outer loop tip
            float x = sideSign * u * len;
            float hHalf = height * 0.5f * (0.28f + 0.72f * MathF.Sin(u * MathF.PI * 0.75f + 0.1f));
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
            V n = V.Normalize(V.Cross(b - a, c - a));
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
}
