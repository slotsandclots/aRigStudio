namespace Studio;

public static class GarmentGenerator
{
    public static void Generate(Rig rig, CharacterRecipe recipe, BodyMetrics m)
    {
        var outfit = recipe.Outfit;
        if (outfit == null) return;
        var skinBody = rig.Parts.Find(p => p.Name == "skin_body");
        if (skinBody == null) return;

        int triCount = skinBody.Indices.Length / 3;
        var culledTris = new bool[triCount];
        var sets = new RegionSets(m);

        // 1) Glossy Fitted Bunny Bodysuit (Celeste)
        if (outfit.Bodysuit is { } suit)
            BuildBodysuit(rig, skinBody, culledTris, suit, m, sets);

        // 2) Glossy Studded Corset Bodice (Vesper)
        if (outfit.Corset is { } corset)
            BuildCorset(rig, skinBody, culledTris, corset, m, sets);

        // 3) Legacy Top / Jacket (for mira.json, nova.json, aria.json)
        if (outfit.Top is { } top && outfit.Bodysuit == null && outfit.Corset == null)
            BuildSimpleTop(rig, skinBody, culledTris, top, m, sets);
        if (outfit.Jacket is { } jacket)
            BuildSimpleJacket(rig, skinBody, jacket, m, sets);

        // 4) Fishnet / Sheer Arm Sleeves (PRESERVES skin underneath!)
        if (outfit.Sleeves is { } sleeves)
            BuildFishnetSleeves(rig, skinBody, sleeves, m, sets);

        // 5) Opera Gloves or Fingerless Tactical Cuffs
        if (outfit.Gloves is { } gloves)
            BuildGloves(rig, skinBody, culledTris, gloves, m, sets);

        // 6) Sheer Thigh-High Stockings or Socks (sheer PRESERVES skin underneath!)
        var legwear = outfit.Stockings ?? outfit.Socks;
        if (legwear != null)
            BuildStockings(rig, skinBody, culledTris, legwear, m, sets);

        // 7) Patterned Asymmetrical Skirt / Pleated Skirt
        if (outfit.Bottom is { } bottom)
            BuildSkirt(rig, bottom, m);

        // 8) Sculpted Footwear (High-Heeled Pumps / Platform Heels / Boots)
        if (outfit.Shoes is { } shoes)
            BuildShoes(rig, skinBody, culledTris, shoes, m, sets);

        // 9) Apply geometric under-skin culling to skin_body (opaque garments only)
        ApplyUnderSkinCulling(skinBody, culledTris);
    }

    sealed class RegionSets
    {
        public readonly HashSet<int> Torso;
        public readonly HashSet<int> Arms;
        public readonly HashSet<int> LeftArm;
        public readonly HashSet<int> RightArm;
        public readonly HashSet<int> Legs;
        public readonly HashSet<int> Feet;

        public RegionSets(BodyMetrics m)
        {
            Torso = [m.BoneIdx("hips"), m.BoneIdx("spine"), m.BoneIdx("chest"), m.BoneIdx("upperChest")];
            LeftArm = [];
            RightArm = [];
            foreach (var (name, idx) in m.BoneIndices)
            {
                if (name.StartsWith("left") && (name.Contains("Arm") || name.Contains("Hand") || name.Contains("Thumb") || name.Contains("Index") || name.Contains("Middle") || name.Contains("Ring") || name.Contains("Little")))
                    LeftArm.Add(idx);
                if (name.StartsWith("right") && (name.Contains("Arm") || name.Contains("Hand") || name.Contains("Thumb") || name.Contains("Index") || name.Contains("Middle") || name.Contains("Ring") || name.Contains("Little")))
                    RightArm.Add(idx);
            }
            Arms = [.. LeftArm, .. RightArm];
            Legs = [m.BoneIdx("leftUpperLeg"), m.BoneIdx("leftLowerLeg"), m.BoneIdx("leftFoot"), m.BoneIdx("leftToes"),
                    m.BoneIdx("rightUpperLeg"), m.BoneIdx("rightLowerLeg"), m.BoneIdx("rightFoot"), m.BoneIdx("rightToes")];
            Feet = [m.BoneIdx("leftFoot"), m.BoneIdx("leftToes"), m.BoneIdx("rightFoot"), m.BoneIdx("rightToes")];
        }
    }

    static Surface? LiftShell(
        Surface skin,
        bool[]? culledTris,
        string name,
        float offset,
        Func<int, V, V, bool> includeVert,
        Func<int, V, V, bool>? cullVert,
        Func<V, V, Vector2> uvMap,
        int color,
        MaterialStyle style,
        int[]? pixels = null,
        int w = 0,
        int h = 0,
        string alpha = "OPAQUE",
        bool addHemRim = true)
    {
        int vCount = skin.Vertices.Length;
        var inc = new bool[vCount];
        var cull = cullVert != null ? new bool[vCount] : null;
        for (int i = 0; i < vCount; i++)
        {
            V v = skin.Vertices[i], n = skin.Normals[i];
            inc[i] = includeVert(i, v, n);
            if (cull != null) cull[i] = cullVert!(i, v, n);
        }

        var vMap = new Dictionary<int, int>();
        var verts = new List<V>();
        var norms = new List<V>();
        var uvs = new List<Vector2>();
        var bones = new List<ushort>();
        var weights = new List<float>();
        var indices = new List<int>();
        var edgeCounts = new Dictionary<(int a, int b), int>();

        int GetVert(int srcIdx)
        {
            if (vMap.TryGetValue(srcIdx, out int dst)) return dst;
            dst = verts.Count;
            vMap[srcIdx] = dst;
            V p = skin.Vertices[srcIdx];
            V n = skin.Normals[srcIdx];
            if (n.LengthSquared() < 1e-8f) n = V.UnitZ; else n = V.Normalize(n);
            verts.Add(p + n * offset);
            norms.Add(n);
            uvs.Add(uvMap(p, n));
            int o = srcIdx * 4;
            for (int k = 0; k < 4; k++) { bones.Add(skin.Bones[o + k]); weights.Add(skin.Weights[o + k]); }
            return dst;
        }

        void CountEdge(int a, int b)
        {
            var key = a < b ? (a, b) : (b, a);
            edgeCounts[key] = edgeCounts.GetValueOrDefault(key) + 1;
        }

        int tCount = skin.Indices.Length / 3;
        var triEdges = new List<(int a, int b)>();
        for (int t = 0; t < tCount; t++)
        {
            int ia = skin.Indices[t * 3], ib = skin.Indices[t * 3 + 1], ic = skin.Indices[t * 3 + 2];
            if (!(inc[ia] && inc[ib] && inc[ic])) continue;

            int da = GetVert(ia), db = GetVert(ib), dc = GetVert(ic);
            indices.Add(da); indices.Add(db); indices.Add(dc);
            if (addHemRim)
            {
                CountEdge(da, db); CountEdge(db, dc); CountEdge(dc, da);
                triEdges.Add((da, db)); triEdges.Add((db, dc)); triEdges.Add((dc, da));
            }
            if (culledTris != null && cull != null && cull[ia] && cull[ib] && cull[ic])
                culledTris[t] = true;
        }

        if (indices.Count == 0) return null;

        // Add rolled hem rim on boundary edges so opaque garment edges have real 3D thickness
        if (addHemRim && offset > 0.001f)
        {
            var rimMap = new Dictionary<int, int>();
            int GetRim(int dstIdx)
            {
                if (rimMap.TryGetValue(dstIdx, out int r)) return r;
                r = verts.Count;
                rimMap[dstIdx] = r;
                V n = norms[dstIdx];
                verts.Add(verts[dstIdx] - n * (offset * 0.92f));
                norms.Add(n);
                uvs.Add(uvs[dstIdx]);
                int o = dstIdx * 4;
                for (int k = 0; k < 4; k++) { bones.Add(bones[o + k]); weights.Add(weights[o + k]); }
                return r;
            }
            foreach (var (a, b) in triEdges)
            {
                var key = a < b ? (a, b) : (b, a);
                if (edgeCounts[key] == 1)
                {
                    int ra = GetRim(a), rb = GetRim(b);
                    // Outward side wall closing the lifted boundary edge down to skin
                    indices.Add(a); indices.Add(ra); indices.Add(rb);
                    indices.Add(a); indices.Add(rb); indices.Add(b);
                }
            }
        }

        return new Surface
        {
            Name = name,
            MaterialGroup = "Outfit",
            Color = color,
            Tint = color,
            Style = style,
            Pixels = pixels,
            W = w,
            H = h,
            Alpha = alpha,
            TwoSided = false,
            Vertices = verts.ToArray(),
            Normals = norms.ToArray(),
            Uv = uvs.ToArray(),
            Indices = indices.ToArray(),
            Bones = bones.ToArray(),
            Weights = weights.ToArray()
        };
    }

    static void BuildBodysuit(Rig rig, Surface skin, bool[] culledTris, BodysuitSpec spec, BodyMetrics m, RegionSets sets)
    {
        int mainRgb = RecipeColor.Parse(spec.Color, 0x3E245E);
        int trimRgb = RecipeColor.Parse(spec.Trim, 0xF0C869);
        int accentRgb = RecipeColor.Parse(spec.Accent, 0xF6F2EE);

        float bustTop = m.UpperChestY + 0.068f;
        float backTop = m.UpperChestY + 0.025f;
        float crotchY = m.CrotchY - 0.032f;

        bool InSuit(int i, V v, V n, float margin)
        {
            if (BodyMetrics.BoneWeightSum(skin, i, sets.Arms) > 0.25f) return false;
            if (v.Y > m.NeckY - 0.02f || v.Y < crotchY - 0.02f) return false;

            // Strapless sweetheart neckline in front, clean curved upper back
            float xAbs = MathF.Abs(v.X);
            float sweetheartDip = 0.028f * MathF.Exp(-(xAbs / 0.042f) * (xAbs / 0.042f));
            float frontBoost = Math.Clamp((v.Z - m.BackSpineZ) / 0.06f, 0f, 1f);
            float yMax = float.Lerp(backTop, bustTop - sweetheartDip, frontBoost) - margin;
            if (v.Y > yMax) return false;

            // High-cut bunny leg arch: rises gracefully over outer hip, stays full under crotch
            float hipFrac = Math.Clamp(xAbs / MathF.Max(0.08f, m.HipRadiusX), 0f, 1.2f);
            float highCutRise = spec.HighCut ? 0.095f * MathF.Pow(hipFrac, 1.55f) : 0.04f * hipFrac;
            float backCover = v.Z < m.BackSpineZ ? -0.028f * Math.Clamp((m.BackSpineZ - v.Z) / 0.08f, 0f, 1f) : 0f;
            float yMin = crotchY + highCutRise + backCover + margin;
            if (v.Y < yMin) return false;
            return true;
        }

        Vector2 SuitUv(V v, V n)
        {
            float ang = MathF.Atan2(v.X, v.Z - m.BackSpineZ); // 0 = front center, +-PI = back
            float u = ang / MathF.Tau + 0.5f;
            float vf = Math.Clamp((bustTop - v.Y) / MathF.Max(0.25f, bustTop - crotchY), 0f, 1f);
            return new Vector2(u, vf);
        }

        var (tex, tw, th) = BuildBodysuitTexture(512, 512, mainRgb, trimRgb, accentRgb);
        var style = new MaterialStyle
        {
            Roughness = Math.Clamp(spec.Roughness, 0.08f, 0.9f),
            Specular = Math.Clamp(spec.Specular, 0f, 1.4f),
            Rim = 0.48f,
            RimColor = RecipeColor.Lerp(mainRgb, 0xFFFFFF, 0.65f),
            ShadowTint = RecipeColor.Scale(mainRgb, 0.45f),
            Outline = true
        };

        var suitSurf = LiftShell(
            skin, culledTris, "outfit_bodysuit", 0.0034f,
            (i, v, n) => InSuit(i, v, n, 0f),
            (i, v, n) => InSuit(i, v, n, 0.011f),
            SuitUv, 0xffffff, style, tex, tw, th, "OPAQUE", addHemRim: true);
        if (suitSurf != null) rig.Parts.Add(suitSurf);

        // Sculpted 3D Gold Sweetheart Trim + Star-Clasp Emblem at front neckline
        var trimMb = new MeshBuilder();
        int uChestBone = m.BoneIdx("upperChest");
        int chestBone = m.BoneIdx("chest");
        // Gold star clasp centered at sweetheart dip
        V claspPos = new(0f, bustTop - 0.036f, m.BustFrontZ + 0.007f);
        AddStarClasp(trimMb, claspPos, 0.017f, 0.006f, uChestBone);
        // Sculpted waist gold V-trim chevron accent
        for (int s = -1; s <= 1; s += 2)
        {
            for (int k = 0; k < 5; k++)
            {
                float f = k / 4f;
                float ang = s * f * 0.52f;
                float y = float.Lerp(m.WaistY - 0.025f, m.WaistY + 0.012f, f);
                float rx = float.Lerp(m.WaistRadiusX, m.HipRadiusX * 0.88f, 0.25f) + 0.006f;
                float rz = 0.095f;
                V pos = new(MathF.Sin(ang) * rx, y, m.BackSpineZ + MathF.Cos(ang) * rz);
                trimMb.AddSphere(pos, 0.0045f, 0.0045f, 0.0045f, 6, 8, chestBone);
            }
        }
        var metalStyle = new MaterialStyle
        {
            Roughness = 0.18f,
            Specular = 1.0f,
            Metallic = spec.Metallic,
            Rim = 0.55f,
            RimColor = 0xFFF4D0,
            Outline = true
        };
        rig.Parts.Add(trimMb.ToSurface("outfit_bodysuit_trim", "Outfit", trimRgb, metalStyle));
    }

    static void BuildCorset(Rig rig, Surface skin, bool[] culledTris, CorsetSpec spec, BodyMetrics m, RegionSets sets)
    {
        int leatherRgb = RecipeColor.Parse(spec.Color, 0x1E202B);
        int panelRgb = RecipeColor.Parse(spec.PanelColor, 0xA62B38);
        int brassRgb = RecipeColor.Parse(spec.PipingColor, 0xD9B566);

        float topY = m.UpperChestY + 0.068f;
        float botY = m.HipsY + 0.005f;

        bool InCorset(int i, V v, V n, float margin)
        {
            if (BodyMetrics.BoneWeightSum(skin, i, sets.Arms) > 0.22f) return false;
            if (v.Y > m.NeckY - 0.015f) return false;

            float xAbs = MathF.Abs(v.X);
            float front = Math.Clamp((v.Z - m.BackSpineZ) / 0.05f, 0f, 1f);
            float yMax = float.Lerp(m.UpperChestY + 0.032f, topY - 0.016f * MathF.Exp(-(xAbs / 0.035f) * (xAbs / 0.035f)), front) - margin;
            // Pointed corset front hem dip
            float vDip = 0.032f * MathF.Exp(-(xAbs / 0.06f) * (xAbs / 0.06f)) * front;
            float yMin = botY - vDip + margin;
            return v.Y <= yMax && v.Y >= yMin;
        }

        Vector2 CorsetUv(V v, V n)
        {
            float ang = MathF.Atan2(v.X, v.Z - m.BackSpineZ);
            float u = ang / MathF.Tau + 0.5f;
            float vf = Math.Clamp((topY - v.Y) / MathF.Max(0.20f, topY - (botY - 0.032f)), 0f, 1f);
            return new Vector2(u, vf);
        }

        var (tex, tw, th) = BuildCorsetTexture(512, 512, leatherRgb, panelRgb, brassRgb);
        var style = new MaterialStyle
        {
            Roughness = Math.Clamp(spec.Roughness, 0.08f, 0.9f),
            Specular = Math.Clamp(spec.Specular, 0f, 1.4f),
            Rim = 0.52f,
            RimColor = 0xB8E8FF,
            ShadowTint = 0x10121A,
            Outline = true
        };

        var corsetSurf = LiftShell(
            skin, culledTris, "outfit_corset", 0.0038f,
            (i, v, n) => InCorset(i, v, n, 0f),
            (i, v, n) => InCorset(i, v, n, 0.011f),
            CorsetUv, 0xffffff, style, tex, tw, th, "OPAQUE", addHemRim: true);
        if (corsetSurf != null) rig.Parts.Add(corsetSurf);

        // Halter straps (glossy obsidian) looping from upper bust around neck
        if (spec.Halter)
        {
            var halterMb = new MeshBuilder();
            int uChest = m.BoneIdx("upperChest");
            int neckB = m.BoneIdx("neck");
            for (int side = -1; side <= 1; side += 2)
            {
                V p0 = new(side * 0.048f, topY - 0.012f, m.BustFrontZ - 0.006f);
                V p1 = new(side * 0.046f, m.NeckY + 0.006f, m.BackSpineZ + 0.042f);
                V p2 = new(side * (m.NeckRadius + 0.003f), m.NeckY + 0.032f, m.BackSpineZ + 0.012f);
                V p3 = new(0f, m.NeckY + 0.034f, m.BackSpineZ - m.NeckRadius - 0.002f);
                AddStrapRibbon(halterMb, p0, p1, p2, p3, 0.014f, 0.0035f, uChest, neckB);
            }
            rig.Parts.Add(halterMb.ToSurface("outfit_corset_halter", "Outfit", leatherRgb, style, recomputeNormals: true));
        }

        // 3D Brass Piping & Studs along the corset boning seams
        if (spec.Studs)
        {
            var hardwareMb = new MeshBuilder();
            int uChest = m.BoneIdx("upperChest");
            int chest = m.BoneIdx("chest");
            int spine = m.BoneIdx("spine");
            for (int side = -1; side <= 1; side += 2)
            {
                for (int row = 0; row < 7; row++)
                {
                    float f = row / 6f;
                    float y = float.Lerp(topY - 0.025f, botY + 0.012f, f);
                    float x = side * float.Lerp(0.052f, 0.036f, f);
                    // Sample actual front Z from skin_body near (x, y)
                    float z = SampleFrontZ(skin, x, y, m.BustFrontZ * 0.85f) + 0.0065f;
                    int bone = f < 0.35f ? uChest : f < 0.70f ? chest : spine;
                    hardwareMb.AddSphere(new V(x, y, z), 0.0042f, 0.0042f, 0.0042f, 6, 8, bone);
                }
            }
            var brassStyle = new MaterialStyle
            {
                Roughness = 0.18f,
                Specular = 1.0f,
                Metallic = spec.Metallic,
                Rim = 0.55f,
                RimColor = 0xFFEBC0,
                Outline = true
            };
            rig.Parts.Add(hardwareMb.ToSurface("outfit_corset_hardware", "Outfit", brassRgb, brassStyle));
        }
    }

    static void BuildFishnetSleeves(Rig rig, Surface skin, SleevesSpec spec, BodyMetrics m, RegionSets sets)
    {
        int rgb = RecipeColor.Parse(spec.Color, 0x1E222E);
        float armLen = MathF.Max(0.15f, m.WristX - m.ArmStartX);
        float xStart = m.ArmStartX + armLen * Math.Clamp(spec.Start, 0.05f, 0.45f);
        float xEnd = m.ArmStartX + armLen * Math.Clamp(spec.End, 0.55f, 0.99f);

        bool InSleeve(int i, V v, V n)
        {
            if (BodyMetrics.BoneWeightSum(skin, i, sets.Arms) < 0.65f) return false;
            float ax = MathF.Abs(v.X);
            return ax >= xStart && ax <= xEnd;
        }

        Vector2 SleeveUv(V v, V n)
        {
            float ax = MathF.Abs(v.X);
            float uLen = Math.Clamp((ax - xStart) / MathF.Max(0.05f, xEnd - xStart), 0f, 1f);
            float ang = MathF.Atan2(v.Y - m.ArmY, v.Z);
            float vWrap = ang / MathF.Tau + 0.5f;
            return new Vector2(vWrap, uLen);
        }

        var (tex, tw, th) = BuildFishnetTexture(512, 512, rgb, spec.MeshScale);
        var style = new MaterialStyle
        {
            Roughness = 0.58f,
            Specular = 0.16f,
            Rim = 0.25f,
            Opacity = Math.Clamp(spec.Opacity, 0.45f, 1.0f),
            Outline = false,
            ReceiveShadow = true
        };

        // Pass culledTris = null -> NEVER cull skin underneath fishnet sleeves!
        var surf = LiftShell(
            skin, culledTris: null, "outfit_fishnet_sleeves", 0.0024f,
            InSleeve, cullVert: null,
            SleeveUv, 0xffffff, style, tex, tw, th, "BLEND", addHemRim: false);
        if (surf != null) rig.Parts.Add(surf);
    }

    static void BuildGloves(Rig rig, Surface skin, bool[] culledTris, GlovesSpec spec, BodyMetrics m, RegionSets sets)
    {
        int rgb = RecipeColor.Parse(spec.Color, 0xF6F2EE);
        int trimRgb = RecipeColor.Parse(spec.Trim, 0xE6BE68);
        int buckleRgb = RecipeColor.Parse(spec.BuckleColor, trimRgb);
        bool isCuffs = spec.Type.Equals("cuffs", StringComparison.OrdinalIgnoreCase)
            || spec.Type.Equals("fingerless", StringComparison.OrdinalIgnoreCase);

        float armLen = MathF.Max(0.15f, m.WristX - m.ArmStartX);
        float xStart = isCuffs
            ? m.WristX - armLen * 0.26f
            : m.WristX - armLen * Math.Clamp(spec.Length, 0.35f, 0.88f);
        float xMax = isCuffs ? m.WristX + 0.045f : 10f; // cuffs leave fingertips bare; opera gloves cover entire hands

        bool InGlove(int i, V v, V n, float margin)
        {
            if (BodyMetrics.BoneWeightSum(skin, i, sets.Arms) < 0.72f) return false;
            float ax = MathF.Abs(v.X);
            return ax >= xStart + margin && ax <= xMax - margin;
        }

        Vector2 GloveUv(V v, V n)
        {
            float ax = MathF.Abs(v.X);
            float vf = Math.Clamp((ax - xStart) / MathF.Max(0.06f, (isCuffs ? xMax : m.WristX + 0.14f) - xStart), 0f, 1f);
            float ang = MathF.Atan2(v.Y - m.ArmY, v.Z);
            return new Vector2(ang / MathF.Tau + 0.5f, vf);
        }

        var (tex, tw, th) = BuildGloveTexture(512, 512, rgb, trimRgb, isCuffs);
        var style = new MaterialStyle
        {
            Roughness = isCuffs ? 0.24f : 0.42f,
            Specular = isCuffs ? 0.85f : 0.32f,
            Rim = 0.42f,
            ShadowTint = RecipeColor.Scale(rgb, isCuffs ? 0.45f : 0.72f),
            Outline = true
        };

        float offset = isCuffs ? 0.0044f : 0.0028f; // cuffs sit cleanly over fishnet sleeves!
        var gloveSurf = LiftShell(
            skin, culledTris, isCuffs ? "outfit_cuffs" : "outfit_gloves", offset,
            (i, v, n) => InGlove(i, v, n, 0f),
            (i, v, n) => InGlove(i, v, n, 0.010f),
            GloveUv, 0xffffff, style, tex, tw, th, "OPAQUE", addHemRim: true);
        if (gloveSurf != null) rig.Parts.Add(gloveSurf);

        // 3D Sculpted Scalloped Lace Cuffs (Celeste) OR Brass Buckle Rings (Vesper)
        var cuffMb = new MeshBuilder();
        for (int side = -1; side <= 1; side += 2)
        {
            int armBone = isCuffs
                ? m.BoneIdx(side > 0 ? "leftLowerArm" : "rightLowerArm")
                : m.BoneIdx(side > 0 ? "leftUpperArm" : "rightUpperArm");
            float cx = side * xStart;
            float cy = m.ArmY - 0.004f;
            float cz = m.Bone(side > 0 ? "leftLowerArm" : "rightLowerArm").Z;
            float r = SampleArmRadius(skin, cx, cy, cz, m.ArmRadius) + offset + 0.002f;

            if (!isCuffs && spec.Scalloped)
            {
                // Sculpted 3D scalloped lace cuff ring + delicate gold beading
                AddScallopedCuff(cuffMb, new V(cx, cy, cz), side, r, 0.022f, 12, armBone);
            }
            else if (isCuffs)
            {
                // Tactical cuff brass buckle ring & strap clasp near wrist
                cuffMb.AddTorus(new V(cx + side * 0.018f, cy, cz), V.UnitY, V.UnitZ, r + 0.002f, 0.0032f, 20, 8, armBone);
                cuffMb.AddBox(new V(cx + side * 0.018f, cy + r + 0.004f, cz + 0.004f), new V(0.008f, 0.003f, 0.007f), V.UnitX, V.UnitY, V.UnitZ, armBone);
            }
        }
        if (cuffMb.Vertices.Count > 0)
        {
            var cuffStyle = isCuffs
                ? new MaterialStyle { Roughness = 0.18f, Specular = 1.0f, Metallic = 0.90f, Rim = 0.50f }
                : new MaterialStyle { Roughness = 0.45f, Specular = 0.35f, Metallic = 0.45f, Rim = 0.45f };
            rig.Parts.Add(cuffMb.ToSurface("outfit_glove_trim", "Outfit", isCuffs ? buckleRgb : trimRgb, cuffStyle, recomputeNormals: true));
        }
    }

    static void BuildStockings(Rig rig, Surface skin, bool[] culledTris, StockingsSpec spec, BodyMetrics m, RegionSets sets)
    {
        bool sheer = spec.Type.Equals("sheer", StringComparison.OrdinalIgnoreCase);
        int rgb = RecipeColor.Parse(spec.Color, 0x2E2238);
        int weltRgb = RecipeColor.Parse(spec.WeltColor, RecipeColor.Scale(rgb, 0.65f));
        int stripeRgb = RecipeColor.Parse(spec.StripeColor ?? spec.Trim, 0xE6BE68);

        float topY = float.Lerp(m.AnkleY, m.HipsY - 0.04f, Math.Clamp(spec.Height, 0.12f, 0.85f));
        float botY = m.AnkleY - 0.045f;

        bool InStocking(int i, V v, V n, float margin)
        {
            if (BodyMetrics.BoneWeightSum(skin, i, sets.Legs) < 0.72f) return false;
            return v.Y <= topY - margin && v.Y >= botY + margin;
        }

        Vector2 StockingUv(V v, V n)
        {
            float vf = Math.Clamp((topY - v.Y) / MathF.Max(0.10f, topY - botY), 0f, 1f);
            float legCenterX = v.X >= 0 ? m.Bone("leftLowerLeg").X : m.Bone("rightLowerLeg").X;
            float ang = MathF.Atan2(v.X - legCenterX, v.Z);
            return new Vector2(ang / MathF.Tau + 0.5f, vf);
        }

        var (tex, tw, th) = BuildStockingTexture(512, 512, rgb, weltRgb, stripeRgb, sheer);
        var style = new MaterialStyle
        {
            Roughness = sheer ? 0.54f : 0.68f,
            Specular = sheer ? 0.24f : 0.12f,
            Rim = 0.36f,
            Opacity = sheer ? Math.Clamp(spec.Opacity, 0.35f, 0.85f) : 1.0f,
            Outline = !sheer,
            ReceiveShadow = true
        };

        // CRITICAL: Sheer stockings NEVER cull skin_body underneath so warm skin tone blends right through!
        var surf = LiftShell(
            skin, sheer ? null : culledTris, sheer ? "outfit_stockings" : "outfit_socks", 0.0022f,
            (i, v, n) => InStocking(i, v, n, 0f),
            sheer ? null : (i, v, n) => InStocking(i, v, n, 0.010f),
            StockingUv, 0xffffff, style, tex, tw, th, sheer ? "BLEND" : "OPAQUE", addHemRim: !sheer);
        if (surf != null) rig.Parts.Add(surf);
    }

    static void BuildSkirt(Rig rig, BottomSpec spec, BodyMetrics m)
    {
        int mainRgb = RecipeColor.Parse(spec.Color, 0x2C3140);
        int patRgb = RecipeColor.Parse(spec.PatternColor, 0x535D75);
        int accentRgb = RecipeColor.Parse(spec.AccentColor ?? spec.Trim, 0x2FB5B0);
        int liningRgb = RecipeColor.Parse(spec.Lining, 0xB82D3D);
        int beltRgb = RecipeColor.Parse(spec.BeltColor ?? spec.Waistband, 0x9E2836);
        int studRgb = RecipeColor.Parse(spec.BeltStudColor, 0xD9B566);

        bool asym = spec.Type.Equals("asymSkirt", StringComparison.OrdinalIgnoreCase) || spec.Asymmetry > 0.01f;
        float topY = m.HipsY + 0.032f;
        float baseLen = Math.Clamp(spec.Length, 0.14f, 0.55f);
        float flare = Math.Clamp(spec.Flare, 0.12f, 0.70f);
        int segs = 48;
        int rings = 10;

        int hipsB = m.BoneIdx("hips");
        int lLegB = m.BoneIdx("leftUpperLeg");
        int rLegB = m.BoneIdx("rightUpperLeg");

        float topRx = m.HipRadiusX * 0.86f + 0.010f;
        float topRz = 0.098f + 0.010f;
        float hipRx = m.HipRadiusX + 0.018f;
        float hipRz = 0.118f + 0.016f;

        float HemDropAt(float az)
        {
            float len = baseLen;
            if (asym)
            {
                // Shorter on left thigh (+X, az ~ PI/2) to showcase left-thigh diamond garter,
                // longer dramatic diagonal drape on right & back (-X, -Z)!
                float leftExpose = MathF.Sin(az); // +1 on left (+X), -1 on right (-X)
                float backDrop = MathF.Max(0f, -MathF.Cos(az)); // +1 at back (-Z)
                len *= 1f - spec.Asymmetry * 0.42f * leftExpose + spec.Asymmetry * 0.34f * backDrop;
            }
            if (spec.Jagged > 0.005f)
            {
                // Sharp triangular shard-cut hem teeth
                float tooth = MathF.Abs(((az / MathF.Tau * 10f) % 1f + 1f) % 1f * 2f - 1f);
                len += (tooth - 0.5f) * spec.Jagged * 0.14f;
            }
            return len;
        }

        var outerMb = new MeshBuilder();
        var innerMb = new MeshBuilder();

        void AddSkirtShell(MeshBuilder mb, float radOffset, bool flipWinding)
        {
            int baseV = mb.Vertices.Count;
            for (int r = 0; r <= rings; r++)
            {
                float vf = (float)r / rings;
                for (int s = 0; s <= segs; s++)
                {
                    float u = (float)s / segs;
                    float az = u * MathF.Tau; // 0 = +Z front, PI/2 = +X left, PI = -Z back
                    float hemLen = HemDropAt(az);
                    float y = topY - hemLen * vf;

                    // Smooth curve hugging upper hips then flaring outward
                    float hipBlend = MathF.Sin(Math.Clamp(vf * 1.4f, 0f, 1f) * MathF.PI * 0.5f);
                    float rx = float.Lerp(topRx, hipRx, hipBlend) + flare * 0.14f * vf * vf + radOffset;
                    float rz = float.Lerp(topRz, hipRz, hipBlend) + flare * 0.14f * vf * vf + radOffset;

                    // Subtle pleats/folds
                    if (spec.Pleats > 0 && spec.PleatDepth > 0.001f)
                    {
                        float pleat = MathF.Sin(az * spec.Pleats) * spec.PleatDepth * 0.045f * vf;
                        rx += pleat; rz += pleat;
                    }

                    V pos = new(MathF.Sin(az) * rx, y, m.BackSpineZ + MathF.Cos(az) * rz);
                    V nrm = V.Normalize(new V(MathF.Sin(az) / rx, 0.15f, MathF.Cos(az) / rz));
                    if (flipWinding) nrm = -nrm;

                    // Smooth 3-bone skinning: hips at top, blending smoothly into left/right thighs below
                    float legShare = Math.Clamp((vf - 0.18f) / 0.82f, 0f, 0.72f);
                    float sideX = MathF.Sin(az);
                    float lW = legShare * Math.Clamp(sideX * 0.9f + 0.15f, 0f, 1f);
                    float rW = legShare * Math.Clamp(-sideX * 0.9f + 0.15f, 0f, 1f);
                    float hW = MathF.Max(0.18f, 1f - lW - rW);

                    mb.AddVertex(pos, nrm, new Vector2(u, vf), hipsB, hW, lLegB, lW, rLegB, rW);
                }
            }

            int stride = segs + 1;
            for (int r = 0; r < rings; r++)
                for (int s = 0; s < segs; s++)
                {
                    int a = baseV + r * stride + s;
                    int b = a + stride;
                    int c = b + 1;
                    int d = a + 1;
                    if (!flipWinding) mb.AddQuad(a, b, c, d);
                    else mb.AddQuad(a, d, c, b);
                }
        }

        AddSkirtShell(outerMb, 0f, flipWinding: false);
        var (tex, tw, th) = BuildSkirtTexture(512, 512, mainRgb, patRgb, accentRgb, spec.Pattern ?? "chevron");
        var outerStyle = new MaterialStyle
        {
            Roughness = 0.56f,
            Specular = 0.20f,
            Rim = 0.42f,
            RimColor = accentRgb,
            ShadowTint = RecipeColor.Scale(mainRgb, 0.48f),
            Outline = true
        };
        rig.Parts.Add(outerMb.ToSurface("outfit_skirt", "Outfit", 0xffffff, outerStyle, tex, tw, th, "OPAQUE", twoSided: false, recomputeNormals: true));

        // Contrasting Bright Inner Lining (e.g. Vesper bright vermilion #B82D3D)
        if (!string.IsNullOrWhiteSpace(spec.Lining))
        {
            AddSkirtShell(innerMb, -0.0045f, flipWinding: true);
            // Also add a crisp thick vermilion hem edge strip visible right at the jagged hem
            int rimBase = innerMb.Vertices.Count;
            for (int s = 0; s <= segs; s++)
            {
                float u = (float)s / segs;
                float az = u * MathF.Tau;
                float hemLen = HemDropAt(az);
                float y = topY - hemLen;
                float rxOut = hipRx + flare * 0.14f;
                float rzOut = hipRz + flare * 0.14f;
                if (spec.Pleats > 0 && spec.PleatDepth > 0.001f)
                {
                    float pleat = MathF.Sin(az * spec.Pleats) * spec.PleatDepth * 0.045f;
                    rxOut += pleat; rzOut += pleat;
                }
                V pOut = new(MathF.Sin(az) * rxOut, y, m.BackSpineZ + MathF.Cos(az) * rzOut);
                V pIn = new(MathF.Sin(az) * (rxOut - 0.0055f), y - 0.003f, m.BackSpineZ + MathF.Cos(az) * (rzOut - 0.0055f));
                float sideX = MathF.Sin(az);
                float lW = 0.72f * Math.Clamp(sideX * 0.9f + 0.15f, 0f, 1f);
                float rW = 0.72f * Math.Clamp(-sideX * 0.9f + 0.15f, 0f, 1f);
                float hW = MathF.Max(0.18f, 1f - lW - rW);
                innerMb.AddVertex(pOut, -V.UnitY, new Vector2(u, 1f), hipsB, hW, lLegB, lW, rLegB, rW);
                innerMb.AddVertex(pIn, -V.UnitY, new Vector2(u, 0.95f), hipsB, hW, lLegB, lW, rLegB, rW);
            }
            for (int s = 0; s < segs; s++)
            {
                int i0 = rimBase + s * 2;
                innerMb.AddQuad(i0, i0 + 1, i0 + 3, i0 + 2);
            }

            var liningStyle = new MaterialStyle
            {
                Roughness = 0.42f,
                Specular = 0.35f,
                Rim = 0.48f,
                Emissive = 0.08f,
                ShadowTint = RecipeColor.Scale(liningRgb, 0.55f),
                Outline = true
            };
            rig.Parts.Add(innerMb.ToSurface("outfit_skirt_lining", "Outfit", liningRgb, liningStyle, recomputeNormals: true));
        }

        // Studded Hip Belt (angled jauntily around waist/hips)
        if (!string.IsNullOrWhiteSpace(spec.BeltColor) || !string.IsNullOrWhiteSpace(spec.Waistband))
        {
            var beltMb = new MeshBuilder();
            var studMb = new MeshBuilder();
            float beltH = 0.028f;
            float beltTilt = asym ? 0.022f : 0f;
            int bSegs = 40;
            int bBase = beltMb.Vertices.Count;
            for (int s = 0; s <= bSegs; s++)
            {
                float u = (float)s / bSegs;
                float az = u * MathF.Tau;
                float yCenter = topY - 0.010f + MathF.Sin(az) * beltTilt;
                float rx = topRx + 0.008f;
                float rz = topRz + 0.008f;
                V dir = new(MathF.Sin(az), 0, MathF.Cos(az));
                V pTop = new(dir.X * rx, yCenter + beltH * 0.5f, m.BackSpineZ + dir.Z * rz);
                V pBot = new(dir.X * (rx + 0.004f), yCenter - beltH * 0.5f, m.BackSpineZ + dir.Z * (rz + 0.004f));
                beltMb.AddVertex(pTop, dir, new Vector2(u, 0f), hipsB);
                beltMb.AddVertex(pBot, dir, new Vector2(u, 1f), hipsB);

                // Brass studs around belt
                if (s < bSegs && s % 3 == 0)
                {
                    V sp = new(dir.X * (rx + 0.0055f), yCenter, m.BackSpineZ + dir.Z * (rz + 0.0055f));
                    studMb.AddSphere(sp, 0.0048f, 0.0048f, 0.0048f, 6, 8, hipsB);
                }
            }
            for (int s = 0; s < bSegs; s++)
            {
                int i0 = bBase + s * 2;
                beltMb.AddQuad(i0, i0 + 1, i0 + 3, i0 + 2);
            }
            // Front belt buckle
            V bucklePos = new(0.015f, topY - 0.010f, m.BackSpineZ + topRz + 0.013f);
            studMb.AddBox(bucklePos, new V(0.016f, 0.018f, 0.005f), V.UnitX, V.UnitY, V.UnitZ, hipsB);

            var beltStyle = new MaterialStyle { Roughness = 0.24f, Specular = 0.80f, Rim = 0.42f, ShadowTint = RecipeColor.Scale(beltRgb, 0.45f) };
            rig.Parts.Add(beltMb.ToSurface("outfit_hip_belt", "Outfit", beltRgb, beltStyle, twoSided: true, recomputeNormals: true));

            var studStyle = new MaterialStyle { Roughness = 0.18f, Specular = 1.0f, Metallic = 0.90f, Rim = 0.55f };
            rig.Parts.Add(studMb.ToSurface("outfit_belt_hardware", "Outfit", studRgb, studStyle));
        }
    }

    static void BuildShoes(Rig rig, Surface skin, bool[] culledTris, ShoesSpec spec, BodyMetrics m, RegionSets sets)
    {
        int upperRgb = RecipeColor.Parse(spec.Color, 0x2D1848);
        int soleRgb = RecipeColor.Parse(spec.Sole, 0x1C1428);
        int accentRgb = RecipeColor.Parse(spec.Accent ?? spec.BuckleColor ?? spec.Trim, 0xF0C869);
        int strapRgb = RecipeColor.Parse(spec.StrapColor, upperRgb);

        bool isPlatform = spec.Type.Equals("platform", StringComparison.OrdinalIgnoreCase);
        bool isPumps = spec.Type.Equals("pumps", StringComparison.OrdinalIgnoreCase) || !isPlatform;

        var upperMb = new MeshBuilder();
        var soleMb = new MeshBuilder();
        var accentMb = new MeshBuilder();

        for (int side = -1; side <= 1; side += 2)
        {
            bool left = side > 0;
            V fMin = left ? m.LeftFootMin : m.RightFootMin;
            V fMax = left ? m.LeftFootMax : m.RightFootMax;
            int footB = m.BoneIdx(left ? "leftFoot" : "rightFoot");
            int toesB = m.BoneIdx(left ? "leftToes" : "rightToes");
            V ankleP = m.Bone(left ? "leftFoot" : "rightFoot");

            float cx = (fMin.X + fMax.X) * 0.5f;
            float halfW = MathF.Max(0.038f, (fMax.X - fMin.X) * 0.52f);
            float zHeel = fMin.Z - 0.006f;
            float zToe = fMax.Z + (isPumps ? 0.024f : 0.012f); // sleek pointed pump toe!
            float zMid = (zHeel + zToe) * 0.52f;
            float yFloor = MathF.Max(0f, fMin.Y);
            float yInstep = MathF.Min(ankleP.Y - 0.015f, yFloor + 0.062f);

            if (isPlatform)
            {
                // Chunky ZZZ split-wedge platform sole (#343A4A)
                float platH = 0.036f;
                // Forefoot platform block
                soleMb.AddBox(new V(cx, yFloor + platH * 0.5f, (zMid + zToe) * 0.52f),
                    new V(halfW + 0.005f, platH * 0.5f, (zToe - zMid) * 0.54f), V.UnitX, V.UnitY, V.UnitZ, toesB);
                // Heel wedge block (chunky architectural split heel)
                soleMb.AddBox(new V(cx, yFloor + platH * 0.62f, zHeel + 0.024f),
                    new V(halfW * 0.84f, platH * 0.62f, 0.028f), V.UnitX, V.UnitY, V.UnitZ, footB);
                // Connecting arch bridge
                soleMb.AddBox(new V(cx, yFloor + platH * 0.85f, zMid - 0.012f),
                    new V(halfW * 0.72f, 0.009f, 0.032f), V.UnitX, V.UnitY, V.UnitZ, footB);

                // Glossy obsidian bootie upper
                AddShoeUpperShell(upperMb, cx, halfW + 0.003f, zHeel, zToe, yFloor + platH * 0.75f, ankleP.Y + 0.018f, footB, toesB, pointed: false);

                // Crossed vermilion straps over instep & ankle
                var strapMb = upperMb; // use separate strap color via soleMb/accentMb? Build clean vermilion straps!
                // Add crossed straps directly to a dedicated strap builder
                BuildCrossedStraps(rig, cx, halfW + 0.006f, zMid, ankleP.Y, yInstep, footB, strapRgb, accentRgb, accentMb, left);
            }
            else
            {
                // Sleek High-Heeled Pointed Pumps (Celeste)
                float soleThick = 0.009f;
                // Pointed forefoot sole
                AddTaperedSole(soleMb, cx, halfW, zHeel + 0.01f, zToe, yFloor, soleThick, footB, toesB);
                // Slender stiletto heel column + metallic gold heel tip
                float heelTopY = yFloor + 0.056f;
                AddStilettoHeel(upperMb, accentMb, new V(cx, heelTopY, zHeel + 0.018f), yFloor, 0.011f, 0.0055f, footB);
                // Sleek pointed glossy vamp & contoured heel counter
                AddShoeUpperShell(upperMb, cx, halfW + 0.002f, zHeel, zToe, yFloor + soleThick * 0.5f, yInstep, footB, toesB, pointed: true);
                // Delicate ankle strap + gold clasp
                float strapY = ankleP.Y + 0.005f;
                float ankleR = MathF.Max(0.034f, halfW * 0.86f);
                upperMb.AddTorus(new V(cx, strapY, ankleP.Z), V.UnitX, V.UnitZ, ankleR, 0.0042f, 20, 8, footB);
                accentMb.AddSphere(new V(cx + side * (ankleR + 0.003f), strapY, ankleP.Z + 0.004f), 0.0055f, 0.0055f, 0.0045f, 6, 8, footB);
            }
        }

        // Cull enclosed lower-foot/toe skin triangles so bare toes never poke through pointed pumps or platform boots!
        float cullMaxY = m.AnkleY - (isPlatform ? 0.005f : 0.038f);
        int tCount = skin.Indices.Length / 3;
        for (int t = 0; t < tCount; t++)
        {
            int ia = skin.Indices[t * 3], ib = skin.Indices[t * 3 + 1], ic = skin.Indices[t * 3 + 2];
            if (BodyMetrics.BoneWeightSum(skin, ia, sets.Feet) > 0.6f &&
                BodyMetrics.BoneWeightSum(skin, ib, sets.Feet) > 0.6f &&
                BodyMetrics.BoneWeightSum(skin, ic, sets.Feet) > 0.6f &&
                skin.Vertices[ia].Y < cullMaxY && skin.Vertices[ib].Y < cullMaxY && skin.Vertices[ic].Y < cullMaxY)
            {
                culledTris[t] = true;
            }
        }

        var upperStyle = new MaterialStyle
        {
            Roughness = Math.Clamp(spec.Roughness, 0.10f, 0.85f),
            Specular = Math.Clamp(spec.Specular, 0.2f, 1.4f),
            Rim = 0.50f,
            ShadowTint = RecipeColor.Scale(upperRgb, 0.42f),
            Outline = true
        };
        var soleStyle = new MaterialStyle
        {
            Roughness = 0.34f,
            Specular = 0.55f,
            Rim = 0.38f,
            ShadowTint = RecipeColor.Scale(soleRgb, 0.45f),
            Outline = true
        };
        var metalStyle = new MaterialStyle
        {
            Roughness = 0.18f,
            Specular = 1.0f,
            Metallic = 0.90f,
            Rim = 0.55f,
            Outline = true
        };

        rig.Parts.Add(upperMb.ToSurface("outfit_shoes", "Outfit", upperRgb, upperStyle, recomputeNormals: true));
        rig.Parts.Add(soleMb.ToSurface("outfit_shoes_sole", "Outfit", soleRgb, soleStyle, recomputeNormals: true));
        if (accentMb.Vertices.Count > 0)
            rig.Parts.Add(accentMb.ToSurface("outfit_shoes_accent", "Outfit", accentRgb, metalStyle));
    }

    static void BuildCrossedStraps(Rig rig, float cx, float halfW, float zMid, float ankleY, float instepY, int footB, int strapRgb, int buckleRgb, MeshBuilder buckleMb, bool left)
    {
        var mb = new MeshBuilder();
        float side = left ? 1f : -1f;
        // Two X-crossed straps across front instep + ankle collar strap
        V lBot = new(cx - halfW, instepY - 0.012f, zMid + 0.022f);
        V rBot = new(cx + halfW, instepY - 0.012f, zMid + 0.022f);
        V lTop = new(cx - halfW * 0.88f, ankleY + 0.008f, zMid - 0.018f);
        V rTop = new(cx + halfW * 0.88f, ankleY + 0.008f, zMid - 0.018f);
        V mid = new(cx, (instepY + ankleY) * 0.52f + 0.004f, zMid + 0.026f);

        AddStrapRibbon(mb, lBot, V.Lerp(lBot, mid, 0.55f) + new V(0, 0.006f, 0.010f), V.Lerp(mid, rTop, 0.55f) + new V(0, 0.004f, 0.008f), rTop, 0.013f, 0.0035f, footB, footB);
        AddStrapRibbon(mb, rBot, V.Lerp(rBot, mid, 0.55f) + new V(0, 0.006f, 0.012f), V.Lerp(mid, lTop, 0.55f) + new V(0, 0.004f, 0.010f), lTop, 0.013f, 0.0035f, footB, footB);
        mb.AddTorus(new V(cx, ankleY + 0.012f, zMid - 0.025f), V.UnitX, V.UnitZ, halfW * 0.90f, 0.0065f, 20, 8, footB);

        // Outer side brass buckle
        buckleMb.AddBox(new V(cx + side * (halfW * 0.94f), ankleY + 0.012f, zMid - 0.010f),
            new V(0.004f, 0.008f, 0.009f), V.UnitX, V.UnitY, V.UnitZ, footB);

        var style = new MaterialStyle { Roughness = 0.25f, Specular = 0.80f, Rim = 0.42f, ShadowTint = RecipeColor.Scale(strapRgb, 0.45f) };
        string name = left ? "outfit_shoe_straps_L" : "outfit_shoe_straps_R";
        rig.Parts.Add(mb.ToSurface(name, "Outfit", strapRgb, style, recomputeNormals: true));
    }

    static void AddShoeUpperShell(MeshBuilder mb, float cx, float halfW, float zHeel, float zToe, float yBot, float yTop, int footB, int toesB, bool pointed)
    {
        const int rings = 10, segs = 20;
        int baseV = mb.Vertices.Count;
        float len = zToe - zHeel;
        for (int r = 0; r <= rings; r++)
        {
            float vf = (float)r / rings; // 0 = heel, 1 = pointed toe tip
            float z = zHeel + len * vf;
            // Taper sharply at pointed pump toe, fuller at platform boot toe
            float wProfile = vf < 0.15f ? MathF.Sin((vf / 0.15f) * MathF.PI * 0.5f) * 0.85f + 0.15f
                : pointed ? MathF.Pow(1f - MathF.Pow((vf - 0.15f) / 0.85f, 1.75f), 0.72f)
                : MathF.Pow(1f - MathF.Pow((vf - 0.15f) / 0.85f, 2.8f), 0.55f);
            float w = MathF.Max(0.003f, halfW * wProfile);
            // Low-cut curved pump vamp opening vs higher bootie instep
            float hProfile = pointed
                ? (vf < 0.25f ? 0.90f : vf < 0.58f ? 0.44f : 0.48f * (1f - (vf - 0.58f) / 0.42f))
                : (vf < 0.40f ? 1.0f : 0.65f * (1f - (vf - 0.40f) / 0.60f));
            float h = MathF.Max(0.004f, (yTop - yBot) * hProfile);
            float toeWeight = Math.Clamp((vf - 0.50f) / 0.45f, 0f, 1f);

            for (int s = 0; s <= segs; s++)
            {
                float u = (float)s / segs;
                float ang = u * MathF.PI; // arch over top from -X to +X
                float x = cx - MathF.Cos(ang) * w;
                float y = yBot + MathF.Sin(ang) * h;
                V nrm = V.Normalize(new V(-MathF.Cos(ang) / MathF.Max(0.01f, w), MathF.Sin(ang) / MathF.Max(0.01f, h), (vf - 0.4f) * 0.35f));
                mb.AddVertex(new V(x, y, z), nrm, new Vector2(u, vf), footB, 1f - toeWeight, toesB, toeWeight);
            }
        }
        int stride = segs + 1;
        for (int r = 0; r < rings; r++)
            for (int s = 0; s < segs; s++)
            {
                int a = baseV + r * stride + s;
                int b = a + stride;
                int c = b + 1;
                int d = a + 1;
                mb.AddQuad(a, b, c, d);
            }
    }

    static void AddTaperedSole(MeshBuilder mb, float cx, float halfW, float zHeel, float zToe, float yFloor, float thick, int footB, int toesB)
    {
        const int segs = 12;
        int baseV = mb.Vertices.Count;
        for (int i = 0; i <= segs; i++)
        {
            float f = (float)i / segs;
            float z = float.Lerp(zHeel, zToe, f);
            float w = MathF.Max(0.004f, halfW * (0.65f + 0.35f * MathF.Sin(f * MathF.PI * 0.85f)) * (1f - MathF.Pow(f, 2.2f)));
            float tw = Math.Clamp((f - 0.45f) / 0.45f, 0f, 1f);
            mb.AddVertex(new V(cx - w, yFloor + thick, z), V.UnitY, new Vector2(0, f), footB, 1f - tw, toesB, tw);
            mb.AddVertex(new V(cx + w, yFloor + thick, z), V.UnitY, new Vector2(1, f), footB, 1f - tw, toesB, tw);
            mb.AddVertex(new V(cx - w, yFloor, z), -V.UnitY, new Vector2(0, f), footB, 1f - tw, toesB, tw);
            mb.AddVertex(new V(cx + w, yFloor, z), -V.UnitY, new Vector2(1, f), footB, 1f - tw, toesB, tw);
        }
        for (int i = 0; i < segs; i++)
        {
            int a = baseV + i * 4, b = a + 4;
            mb.AddQuad(a, b, b + 1, a + 1); // top
            mb.AddQuad(a + 2, a + 3, b + 3, b + 2); // bottom
            mb.AddQuad(a, a + 2, b + 2, b); // left edge
            mb.AddQuad(a + 1, b + 1, b + 3, a + 3); // right edge
        }
    }

    static void AddStilettoHeel(MeshBuilder upperMb, MeshBuilder tipMb, V topCenter, float yFloor, float rTop, float rBot, int footB)
    {
        float tipY = yFloor + 0.014f;
        AddTaperedCylinder(upperMb, topCenter, new V(topCenter.X, tipY, topCenter.Z), rTop, rBot * 1.15f, 12, footB);
        AddTaperedCylinder(tipMb, new V(topCenter.X, tipY, topCenter.Z), new V(topCenter.X, yFloor, topCenter.Z), rBot * 1.15f, rBot, 12, footB);
    }

    static void AddTaperedCylinder(MeshBuilder mb, V pTop, V pBot, float rTop, float rBot, int sides, int bone)
    {
        int baseV = mb.Vertices.Count;
        for (int i = 0; i <= sides; i++)
        {
            float a = MathF.Tau * i / sides;
            V dir = new(MathF.Cos(a), 0, MathF.Sin(a));
            mb.AddVertex(pTop + dir * rTop, dir, new Vector2((float)i / sides, 0), bone);
            mb.AddVertex(pBot + dir * rBot, dir, new Vector2((float)i / sides, 1), bone);
        }
        for (int i = 0; i < sides; i++)
        {
            int k = baseV + i * 2;
            mb.AddQuad(k, k + 2, k + 3, k + 1);
        }
    }

    static void AddScallopedCuff(MeshBuilder mb, V center, float sideSign, float radius, float length, int scallops, int bone)
    {
        const int rings = 5;
        int segs = scallops * 4;
        int baseV = mb.Vertices.Count;
        for (int r = 0; r <= rings; r++)
        {
            float vf = (float)r / rings; // 0 = arm opening edge (scalloped), 1 = stitched seam
            for (int s = 0; s <= segs; s++)
            {
                float u = (float)s / segs;
                float a = u * MathF.Tau;
                float wave = MathF.Abs(MathF.Sin(u * scallops * MathF.PI));
                float xOff = -sideSign * (length * (1f - vf) + 0.007f * wave * (1f - vf));
                float flare = radius + 0.009f * (1f - vf) * (0.7f + 0.45f * wave);
                V radial = new(0, MathF.Cos(a), MathF.Sin(a));
                V pos = center + new V(xOff, radial.Y * flare, radial.Z * flare);
                mb.AddVertex(pos, radial, new Vector2(u, vf), bone);
            }
        }
        int stride = segs + 1;
        for (int r = 0; r < rings; r++)
            for (int s = 0; s < segs; s++)
            {
                int a = baseV + r * stride + s;
                int b = a + stride;
                int c = b + 1;
                int d = a + 1;
                if (sideSign > 0) mb.AddQuad(a, b, c, d);
                else mb.AddQuad(a, d, c, b);
            }
    }

    static void AddStarClasp(MeshBuilder mb, V center, float outerR, float thick, int bone)
    {
        float innerR = outerR * 0.42f;
        int pts = 8; // 4-point astral star (8 alternating vertices)
        int fCenter = mb.AddVertex(center + new V(0, 0, thick), V.UnitZ, new Vector2(0.5f, 0.5f), bone);
        int bCenter = mb.AddVertex(center - new V(0, 0, thick * 0.4f), -V.UnitZ, new Vector2(0.5f, 0.5f), bone);
        int ring = mb.Vertices.Count;
        for (int i = 0; i < pts; i++)
        {
            float a = MathF.Tau * i / pts + MathF.PI * 0.5f;
            float r = (i % 2 == 0) ? outerR : innerR;
            V p = center + new V(MathF.Cos(a) * r, MathF.Sin(a) * r, 0);
            mb.AddVertex(p, V.Normalize(new V(MathF.Cos(a), MathF.Sin(a), 0.6f)), new Vector2(0.5f + 0.5f * MathF.Cos(a), 0.5f + 0.5f * MathF.Sin(a)), bone);
        }
        for (int i = 0; i < pts; i++)
        {
            int next = (i + 1) % pts;
            mb.AddTri(fCenter, ring + i, ring + next);
            mb.AddTri(bCenter, ring + next, ring + i);
        }
    }

    static void AddStrapRibbon(MeshBuilder mb, V p0, V p1, V p2, V p3, float width, float thick, int bStart, int bEnd)
    {
        const int segs = 12;
        int baseV = mb.Vertices.Count;
        for (int i = 0; i <= segs; i++)
        {
            float t = (float)i / segs, u = 1f - t;
            V p = u * u * u * p0 + 3f * u * u * t * p1 + 3f * u * t * t * p2 + t * t * t * p3;
            V dp = 3f * u * u * (p1 - p0) + 6f * u * t * (p2 - p1) + 3f * t * t * (p3 - p2);
            V tang = dp.LengthSquared() > 1e-8f ? V.Normalize(dp) : V.UnitY;
            V outD = new(p.X, 0.1f, p.Z);
            if (outD.LengthSquared() < 1e-6f) outD = V.UnitZ;
            V fwd = V.Normalize(outD - tang * V.Dot(outD, tang));
            V right = V.Normalize(V.Cross(fwd, tang));
            float hw = width * 0.5f, ht = thick * 0.5f;
            mb.AddVertex(p - right * hw + fwd * ht, fwd, new Vector2(0, t), bStart, 1f - t, bEnd, t);
            mb.AddVertex(p + right * hw + fwd * ht, fwd, new Vector2(1, t), bStart, 1f - t, bEnd, t);
            mb.AddVertex(p + right * hw - fwd * ht, -fwd, new Vector2(1, t), bStart, 1f - t, bEnd, t);
            mb.AddVertex(p - right * hw - fwd * ht, -fwd, new Vector2(0, t), bStart, 1f - t, bEnd, t);
        }
        for (int i = 0; i < segs; i++)
        {
            int r0 = baseV + i * 4, r1 = r0 + 4;
            for (int j = 0; j < 4; j++)
            {
                int jn = (j + 1) % 4;
                mb.AddQuad(r0 + j, r1 + j, r1 + jn, r0 + jn);
            }
        }
    }

    static void BuildSimpleTop(Rig rig, Surface skin, bool[] culledTris, TopSpec spec, BodyMetrics m, RegionSets sets)
    {
        int rgb = RecipeColor.Parse(spec.Color, 0xF6F3EE);
        float yTop = m.NeckY - 0.012f;
        float yBot = float.Lerp(m.HipsY, m.NeckY, Math.Clamp(spec.Hem, 0.15f, 0.65f)) - 0.06f;
        float armMaxX = m.ArmStartX + (m.WristX - m.ArmStartX) * Math.Clamp(spec.Sleeve, 0f, 0.95f);

        bool InTop(int i, V v, V n, float margin)
        {
            bool isArm = BodyMetrics.BoneWeightSum(skin, i, sets.Arms) > 0.35f;
            if (isArm && (spec.Sleeve < 0.05f || MathF.Abs(v.X) > armMaxX - margin)) return false;
            return v.Y <= yTop - margin && v.Y >= yBot + margin;
        }
        Vector2 TopUv(V v, V n) => new(MathF.Atan2(v.X, v.Z) / MathF.Tau + 0.5f, Math.Clamp((yTop - v.Y) / MathF.Max(0.2f, yTop - yBot), 0f, 1f));
        var style = new MaterialStyle { Roughness = 0.65f, Specular = 0.14f, Rim = 0.34f, ShadowTint = RecipeColor.Scale(rgb, 0.65f) };
        var surf = LiftShell(skin, culledTris, "outfit_top", 0.0038f, (i, v, n) => InTop(i, v, n, 0f), (i, v, n) => InTop(i, v, n, 0.011f), TopUv, rgb, style);
        if (surf != null) rig.Parts.Add(surf);
    }

    static void BuildSimpleJacket(Rig rig, Surface skin, JacketSpec spec, BodyMetrics m, RegionSets sets)
    {
        int rgb = RecipeColor.Parse(spec.Color, 0xE86A7A);
        float yTop = m.NeckY - 0.008f;
        float yBot = float.Lerp(m.HipsY - 0.08f, m.WaistY, Math.Clamp(1f - spec.Hem, 0f, 1f));
        float armMaxX = m.ArmStartX + (m.WristX - m.ArmStartX) * Math.Clamp(spec.Sleeve, 0.1f, 0.98f);
        float gapHalf = Math.Clamp(spec.Gap, 10f, 60f) * MathF.PI / 180f;

        bool InJacket(int i, V v, V n)
        {
            bool isArm = BodyMetrics.BoneWeightSum(skin, i, sets.Arms) > 0.4f;
            if (isArm) return MathF.Abs(v.X) <= armMaxX;
            if (v.Y > yTop || v.Y < yBot) return false;
            float ang = MathF.Abs(MathF.Atan2(v.X, v.Z - m.BackSpineZ));
            return ang > gapHalf * 0.5f;
        }
        Vector2 JacUv(V v, V n) => new(MathF.Atan2(v.X, v.Z) / MathF.Tau + 0.5f, Math.Clamp((yTop - v.Y) / MathF.Max(0.2f, yTop - yBot), 0f, 1f));
        var style = new MaterialStyle { Roughness = 0.58f, Specular = 0.22f, Rim = 0.38f, ShadowTint = RecipeColor.Scale(rgb, 0.58f) };
        var surf = LiftShell(skin, null, "outfit_jacket", 0.0075f, InJacket, null, JacUv, rgb, style);
        if (surf != null) rig.Parts.Add(surf);
    }

    static void ApplyUnderSkinCulling(Surface skin, bool[] culledTris)
    {
        int keepCount = 0;
        for (int t = 0; t < culledTris.Length; t++) if (!culledTris[t]) keepCount++;
        if (keepCount == culledTris.Length || keepCount == 0) return;

        var kept = new int[keepCount * 3];
        int dst = 0;
        for (int t = 0; t < culledTris.Length; t++)
        {
            if (culledTris[t]) continue;
            kept[dst++] = skin.Indices[t * 3];
            kept[dst++] = skin.Indices[t * 3 + 1];
            kept[dst++] = skin.Indices[t * 3 + 2];
        }
        skin.Indices = kept;
    }

    static float SampleFrontZ(Surface skin, float x, float y, float fallback)
    {
        float bestZ = -10f;
        foreach (var v in skin.Vertices)
            if (v.Z > 0 && MathF.Abs(v.X - x) < 0.018f && MathF.Abs(v.Y - y) < 0.018f && v.Z > bestZ)
                bestZ = v.Z;
        return bestZ > -5f ? bestZ : fallback;
    }

    static float SampleArmRadius(Surface skin, float x, float cy, float cz, float fallback)
    {
        float maxR = 0f;
        foreach (var v in skin.Vertices)
            if (MathF.Abs(v.X - x) < 0.018f && MathF.Abs(v.Y - cy) < 0.09f)
            {
                float r = MathF.Sqrt((v.Y - cy) * (v.Y - cy) + (v.Z - cz) * (v.Z - cz));
                if (r > maxR) maxR = r;
            }
        return maxR > 0.018f ? maxR : fallback;
    }

    // ---- Procedural 512x512 Garment Textures ----

    static (int[] pixels, int w, int h) BuildBodysuitTexture(int w, int h, int mainRgb, int trimRgb, int accentRgb)
    {
        var pixels = new int[w * h];
        int darkSeam = RecipeColor.Scale(mainRgb, 0.62f);
        int highlight = RecipeColor.Lerp(mainRgb, accentRgb, 0.22f);

        for (int y = 0; y < h; y++)
        {
            float v = (float)y / (h - 1);
            for (int x = 0; x < w; x++)
            {
                float u = (float)x / w;
                float distCenter = MathF.Abs(u - 0.5f);
                // Vertical tailored princess seams & subtle satin sheen ribs
                float seamL = MathF.Abs(distCenter - 0.085f);
                float seamR = MathF.Abs(distCenter - 0.185f);
                int c = mainRgb;
                float sheen = 0.94f + 0.10f * MathF.Cos(distCenter * MathF.Tau * 6f);
                c = RecipeColor.Scale(c, sheen);
                if (seamL < 0.0045f || seamR < 0.0040f)
                    c = RecipeColor.Lerp(c, darkSeam, 0.72f);
                if (MathF.Abs(seamL - 0.007f) < 0.002f)
                    c = RecipeColor.Lerp(c, highlight, 0.35f);
                // Gold piping trim right along upper neckline & subtle waist corset line
                if (v < 0.038f)
                    c = RecipeColor.Lerp(trimRgb, highlight, 0.25f);
                else if (v < 0.052f)
                    c = darkSeam;
                pixels[y * w + x] = RecipeColor.WithAlpha(c, 255);
            }
        }
        return (pixels, w, h);
    }

    static (int[] pixels, int w, int h) BuildCorsetTexture(int w, int h, int leatherRgb, int panelRgb, int brassRgb)
    {
        var pixels = new int[w * h];
        int panelDark = RecipeColor.Scale(panelRgb, 0.58f);
        int panelHi = RecipeColor.Lerp(panelRgb, 0xFFE0D0, 0.18f);
        int leatherDark = RecipeColor.Scale(leatherRgb, 0.65f);

        for (int y = 0; y < h; y++)
        {
            float v = (float)y / (h - 1);
            // Horizontal corset ribbing along vermilion center panel
            float rib = 0.5f + 0.5f * MathF.Sin(v * MathF.Tau * 16f);
            for (int x = 0; x < w; x++)
            {
                float u = (float)x / w;
                float dc = MathF.Abs(u - 0.5f);
                int c;
                if (dc < 0.095f)
                {
                    // Burnt-vermilion ribbed center panel
                    c = RecipeColor.Lerp(panelDark, panelHi, 0.35f + 0.65f * rib);
                    // Crisp dark center lacing seam
                    if (dc < 0.006f) c = leatherDark;
                }
                else if (dc < 0.109f)
                {
                    // Metallic brass vertical boning piping flanking center panel
                    c = brassRgb;
                }
                else
                {
                    // Glossy obsidian leather side/back panels with subtle vertical boning seams
                    c = leatherRgb;
                    float bone1 = MathF.Abs(dc - 0.21f);
                    float bone2 = MathF.Abs(dc - 0.36f);
                    if (bone1 < 0.007f) c = RecipeColor.Lerp(leatherRgb, brassRgb, 0.78f);
                    else if (bone2 < 0.005f) c = leatherDark;
                }
                // Top and bottom brass edge trim
                if (v < 0.035f || v > 0.965f) c = brassRgb;
                pixels[y * w + x] = RecipeColor.WithAlpha(c, 255);
            }
        }
        return (pixels, w, h);
    }

    static (int[] pixels, int w, int h) BuildFishnetTexture(int w, int h, int threadRgb, float meshScale)
    {
        var pixels = new int[w * h];
        float freqU = 14f * Math.Clamp(meshScale, 0.6f, 1.8f);
        float freqV = 20f * Math.Clamp(meshScale, 0.6f, 1.8f);
        int knotRgb = RecipeColor.Scale(threadRgb, 0.72f);

        for (int y = 0; y < h; y++)
        {
            float v = (float)y / h;
            for (int x = 0; x < w; x++)
            {
                float u = (float)x / w;
                // Diagonal 45-deg diamond lattice coordinates
                float d1 = MathF.Abs(((u * freqU + v * freqV) % 1f + 1f) % 1f - 0.5f);
                float d2 = MathF.Abs(((u * freqU - v * freqV) % 1f + 1f) % 1f - 0.5f);
                float dist = MathF.Min(d1, d2);
                const float halfThread = 0.078f;
                const float feather = 0.025f;

                if (dist < halfThread + feather)
                {
                    float a = 1f - Math.Clamp((dist - halfThread) / feather, 0f, 1f);
                    bool isKnot = d1 < halfThread * 1.15f && d2 < halfThread * 1.15f;
                    byte alpha = (byte)Math.Clamp((int)(a * (isKnot ? 245f : 230f)), 0, 255);
                    pixels[y * w + x] = RecipeColor.WithAlpha(isKnot ? knotRgb : threadRgb, alpha);
                }
                else
                {
                    // Transparent diamond opening -> shows warm skin cleanly underneath!
                    pixels[y * w + x] = 0;
                }
            }
        }
        return (pixels, w, h);
    }

    static (int[] pixels, int w, int h) BuildGloveTexture(int w, int h, int rgb, int trimRgb, bool isCuffs)
    {
        var pixels = new int[w * h];
        int seamRgb = RecipeColor.Scale(rgb, isCuffs ? 0.65f : 0.85f);
        for (int y = 0; y < h; y++)
        {
            float v = (float)y / (h - 1);
            for (int x = 0; x < w; x++)
            {
                float u = (float)x / w;
                int c = rgb;
                if (v < 0.055f) c = trimRgb;
                else if (v < 0.075f) c = seamRgb;
                else if (MathF.Abs(u - 0.25f) < 0.006f || MathF.Abs(u - 0.75f) < 0.006f) c = seamRgb;
                if (isCuffs && v > 0.92f) c = trimRgb;
                pixels[y * w + x] = RecipeColor.WithAlpha(c, 255);
            }
        }
        return (pixels, w, h);
    }

    static (int[] pixels, int w, int h) BuildStockingTexture(int w, int h, int nylonRgb, int weltRgb, int stripeRgb, bool sheer)
    {
        var pixels = new int[w * h];
        for (int y = 0; y < h; y++)
        {
            float v = (float)y / (h - 1);
            for (int x = 0; x < w; x++)
            {
                float u = (float)x / w;
                if (v < 0.072f)
                {
                    // Opaque dark top welt band with subtle ribbing
                    float rib = 0.92f + 0.08f * MathF.Sin(v * 260f);
                    pixels[y * w + x] = RecipeColor.WithAlpha(RecipeColor.Scale(weltRgb, rib), 245);
                }
                else if (v < 0.098f)
                {
                    // Crisp shimmering gold/accent garter stripe
                    pixels[y * w + x] = RecipeColor.WithAlpha(stripeRgb, 255);
                }
                else if (v < 0.112f)
                {
                    pixels[y * w + x] = RecipeColor.WithAlpha(weltRgb, 235);
                }
                else
                {
                    // Sheer nylon leg fabric with subtle grazing denier sheen
                    float sheen = 0.93f + 0.10f * MathF.Sin(u * MathF.Tau * 2f);
                    byte alpha = sheer ? (byte)204 : (byte)255; // combines cleanly with Style.Opacity = 0.62
                    pixels[y * w + x] = RecipeColor.WithAlpha(RecipeColor.Scale(nylonRgb, sheen), alpha);
                }
            }
        }
        return (pixels, w, h);
    }

    static (int[] pixels, int w, int h) BuildSkirtTexture(int w, int h, int baseRgb, int patRgb, int accentRgb, string pattern)
    {
        var pixels = new int[w * h];
        int darkLine = RecipeColor.Scale(baseRgb, 0.58f);
        bool chevron = pattern.Equals("chevron", StringComparison.OrdinalIgnoreCase) || pattern.Equals("shard", StringComparison.OrdinalIgnoreCase);

        for (int y = 0; y < h; y++)
        {
            float v = (float)y / (h - 1);
            for (int x = 0; x < w; x++)
            {
                float u = (float)x / w;
                int c = baseRgb;
                if (chevron)
                {
                    // Crisp ZZZ-style geometric diagonal chevron/shard print + electric-teal accent dashes
                    float cellU = ((u * 8f) % 1f + 1f) % 1f;
                    float tri = MathF.Abs(cellU * 2f - 1f);
                    float diag = ((v * 5f + tri * 0.65f) % 1f + 1f) % 1f;
                    if (diag > 0.18f && diag < 0.44f)
                        c = patRgb;
                    else if (diag > 0.48f && diag < 0.53f && (cellU > 0.20f && cellU < 0.80f))
                        c = accentRgb; // crisp electric-teal shard dashes
                    else if (diag > 0.72f && diag < 0.75f)
                        c = darkLine;
                    // Bold hem accent border near bottom
                    if (v > 0.90f && v < 0.945f) c = accentRgb;
                    else if (v >= 0.945f) c = darkLine;
                }
                else
                {
                    // Clean pleated skirt hem trim
                    if (v > 0.86f && v < 0.91f) c = accentRgb;
                    else if (MathF.Abs(((u * 18f) % 1f) - 0.5f) < 0.04f) c = darkLine;
                }
                pixels[y * w + x] = RecipeColor.WithAlpha(c, 255);
            }
        }
        return (pixels, w, h);
    }
}
