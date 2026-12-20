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
        // Compute spatially-welded normals across VRoid UV seams so lifted shells (gloves, stockings,
        // bodysuit, corset) NEVER split open hairline cracks or trigger false UV-seam crease speckles!
        var weldedNormals = ComputeWeldedNormals(skinBody);

        // 1) Glossy Fitted Bunny Bodysuit (Celeste)
        if (outfit.Bodysuit is { } suit)
            BuildBodysuit(rig, skinBody, weldedNormals, culledTris, suit, m, sets);

        // 2) Glossy Studded Corset Bodice (Vesper)
        if (outfit.Corset is { } corset)
            BuildCorset(rig, skinBody, weldedNormals, culledTris, corset, m, sets);

        // 3) Legacy Top / Jacket (for mira.json, nova.json, aria.json)
        if (outfit.Top is { } top && outfit.Bodysuit == null && outfit.Corset == null)
            BuildSimpleTop(rig, skinBody, weldedNormals, culledTris, top, m, sets);
        if (outfit.Jacket is { } jacket)
            BuildSimpleJacket(rig, skinBody, weldedNormals, jacket, m, sets);

        // 4) Fishnet / Sheer Arm Sleeves (PRESERVES skin underneath!)
        if (outfit.Sleeves is { } sleeves)
            BuildFishnetSleeves(rig, skinBody, weldedNormals, sleeves, m, sets);

        // 5) Opera Gloves or Fingerless Tactical Cuffs
        if (outfit.Gloves is { } gloves)
            BuildGloves(rig, skinBody, weldedNormals, culledTris, gloves, m, sets);

        // 6) Sheer Thigh-High Stockings or Socks (sheer PRESERVES skin underneath!)
        var legwear = outfit.Stockings ?? outfit.Socks;
        if (legwear != null)
            BuildStockings(rig, skinBody, weldedNormals, culledTris, legwear, m, sets);

        // 7) Patterned Asymmetrical Skirt / Pleated Skirt (+ modest dark under-shorts when no bodysuit!)
        if (outfit.Bottom is { } bottom)
        {
            if (outfit.Bodysuit == null)
                BuildUnderShorts(rig, skinBody, weldedNormals, culledTris, m, sets);
            BuildSkirt(rig, bottom, m);
        }

        // 8) Sculpted Footwear (High-Heeled Pointed Pumps / Contoured Split-Wedge Platform Heels)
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

    static V[] ComputeWeldedNormals(Surface s)
    {
        var sums = new Dictionary<(int, int, int), V>(s.Vertices.Length);
        for (int i = 0; i < s.Vertices.Length; i++)
        {
            V v = s.Vertices[i];
            var key = ((int)MathF.Round(v.X * 10000f), (int)MathF.Round(v.Y * 10000f), (int)MathF.Round(v.Z * 10000f));
            V n = s.Normals[i];
            sums[key] = sums.TryGetValue(key, out var cur) ? cur + n : n;
        }
        var welded = new V[s.Vertices.Length];
        for (int i = 0; i < s.Vertices.Length; i++)
        {
            V v = s.Vertices[i];
            var key = ((int)MathF.Round(v.X * 10000f), (int)MathF.Round(v.Y * 10000f), (int)MathF.Round(v.Z * 10000f));
            V sum = sums[key];
            welded[i] = sum.LengthSquared() > 1e-10f ? V.Normalize(sum) : V.UnitZ;
        }
        return welded;
    }

    readonly record struct ClippedShell(Surface Surface, List<V> BoundaryPoints);

    // Analytical SDF triangle clipper: splits triangles crossing sdf(v)==0 directly onto the smooth contour curve,
    // using spatially-welded UV-seam normals so zero hairline cracks or seam speckles ever appear!
    static ClippedShell? ClipShellByContour(
        Surface skin,
        V[] weldedNormals,
        bool[]? culledTris,
        string name,
        float offset,
        Func<int, V, V, bool> eligibleVert,
        Func<int, V, V, float> sdf,
        float cullMargin,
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
        var elig = new bool[vCount];
        var dist = new float[vCount];
        for (int i = 0; i < vCount; i++)
        {
            V v = skin.Vertices[i], n = weldedNormals[i];
            elig[i] = eligibleVert(i, v, n);
            dist[i] = elig[i] ? sdf(i, v, n) : -1f;
        }

        var vMap = new Dictionary<int, int>();
        var edgeMap = new Dictionary<(int, int), int>();
        var verts = new List<V>();
        var norms = new List<V>();
        var uvs = new List<Vector2>();
        var bones = new List<ushort>();
        var weights = new List<float>();
        var indices = new List<int>();
        var boundaryEdges = new List<(int a, int b)>();
        var boundaryPts = new List<V>();

        int GetOrig(int srcIdx)
        {
            if (vMap.TryGetValue(srcIdx, out int dst)) return dst;
            dst = verts.Count;
            vMap[srcIdx] = dst;
            V p = skin.Vertices[srcIdx];
            V n = weldedNormals[srcIdx];
            verts.Add(p + n * offset);
            norms.Add(n);
            uvs.Add(uvMap(p, n));
            int o = srcIdx * 4;
            for (int k = 0; k < 4; k++) { bones.Add(skin.Bones[o + k]); weights.Add(skin.Weights[o + k]); }
            return dst;
        }

        int GetSplit(int iIn, int iOut, float sIn, float sOut)
        {
            var key = iIn < iOut ? (iIn, iOut) : (iOut, iIn);
            if (edgeMap.TryGetValue(key, out int existing)) return existing;

            float t = Math.Clamp(sIn / MathF.Max(1e-6f, sIn - sOut), 0.02f, 0.98f);
            V p = V.Lerp(skin.Vertices[iIn], skin.Vertices[iOut], t);
            V n = V.Lerp(weldedNormals[iIn], weldedNormals[iOut], t);
            n = n.LengthSquared() < 1e-8f ? V.UnitZ : V.Normalize(n);

            int dst = verts.Count;
            edgeMap[key] = dst;
            verts.Add(p + n * offset);
            norms.Add(n);
            uvs.Add(uvMap(p, n));
            boundaryPts.Add(p + n * offset);

            // Merge and renormalize 4-bone weights across both endpoints smoothly
            var mix = new (int b, float w)[8];
            int used = 0;
            for (int end = 0; end < 2; end++)
            {
                int src = end == 0 ? iIn : iOut;
                float scale = end == 0 ? 1f - t : t;
                int o = src * 4;
                for (int k = 0; k < 4; k++)
                {
                    float wt = skin.Weights[o + k] * scale;
                    if (wt <= 1e-6f) continue;
                    int bn = skin.Bones[o + k];
                    bool merged = false;
                    for (int m = 0; m < used; m++)
                        if (mix[m].b == bn) { mix[m].w += wt; merged = true; break; }
                    if (!merged && used < 8) mix[used++] = (bn, wt);
                }
            }
            for (int a = 0; a < used - 1; a++)
                for (int b = a + 1; b < used; b++)
                    if (mix[b].w > mix[a].w) (mix[a], mix[b]) = (mix[b], mix[a]);
            float sum = 0f;
            int keep = Math.Min(4, used);
            for (int k = 0; k < keep; k++) sum += mix[k].w;
            if (sum <= 1e-6f)
            {
                bones.Add(skin.Bones[iIn * 4]); bones.Add(0); bones.Add(0); bones.Add(0);
                weights.Add(1f); weights.Add(0f); weights.Add(0f); weights.Add(0f);
            }
            else
            {
                float inv = 1f / sum;
                for (int k = 0; k < 4; k++)
                {
                    bones.Add(k < keep ? (ushort)mix[k].b : (ushort)0);
                    weights.Add(k < keep ? mix[k].w * inv : 0f);
                }
            }
            return dst;
        }

        int tCount = skin.Indices.Length / 3;
        for (int t = 0; t < tCount; t++)
        {
            int ia = skin.Indices[t * 3], ib = skin.Indices[t * 3 + 1], ic = skin.Indices[t * 3 + 2];
            if (!(elig[ia] && elig[ib] && elig[ic])) continue;
            float sa = dist[ia], sb = dist[ib], sc = dist[ic];
            bool inA = sa >= 0f, inB = sb >= 0f, inC = sc >= 0f;
            int insideCount = (inA ? 1 : 0) + (inB ? 1 : 0) + (inC ? 1 : 0);
            if (insideCount == 0) continue;

            if (insideCount == 3)
            {
                indices.Add(GetOrig(ia)); indices.Add(GetOrig(ib)); indices.Add(GetOrig(ic));
                if (culledTris != null && sa >= cullMargin && sb >= cullMargin && sc >= cullMargin)
                    culledTris[t] = true;
            }
            else if (insideCount == 1)
            {
                // Rotate so i0 is inside, i1 and i2 are outside (preserving CCW winding!)
                int i0, i1, i2; float s0, s1, s2;
                if (inA) { i0 = ia; i1 = ib; i2 = ic; s0 = sa; s1 = sb; s2 = sc; }
                else if (inB) { i0 = ib; i1 = ic; i2 = ia; s0 = sb; s1 = sc; s2 = sa; }
                else { i0 = ic; i1 = ia; i2 = ib; s0 = sc; s1 = sa; s2 = sb; }
                int d0 = GetOrig(i0);
                int d01 = GetSplit(i0, i1, s0, s1);
                int d02 = GetSplit(i0, i2, s0, s2);
                indices.Add(d0); indices.Add(d01); indices.Add(d02);
                boundaryEdges.Add((d01, d02));
            }
            else
            {
                // 2 inside, 1 outside: rotate so i0, i1 inside and i2 outside (preserving CCW winding!)
                int i0, i1, i2; float s0, s1, s2;
                if (!inC) { i0 = ia; i1 = ib; i2 = ic; s0 = sa; s1 = sb; s2 = sc; }
                else if (!inA) { i0 = ib; i1 = ic; i2 = ia; s0 = sb; s1 = sc; s2 = sa; }
                else { i0 = ic; i1 = ia; i2 = ib; s0 = sc; s1 = sa; s2 = sb; }
                int d0 = GetOrig(i0), d1 = GetOrig(i1);
                int d12 = GetSplit(i1, i2, s1, s2);
                int d02 = GetSplit(i0, i2, s0, s2);
                indices.Add(d0); indices.Add(d1); indices.Add(d12);
                indices.Add(d0); indices.Add(d12); indices.Add(d02);
                boundaryEdges.Add((d12, d02));
            }
        }

        if (indices.Count == 0) return null;

        // Smooth 3D rolled hem rim directly along the exact clipped contour edges!
        if (addHemRim && offset > 0.001f && boundaryEdges.Count > 0)
        {
            var rimMap = new Dictionary<int, int>();
            int GetRim(int dstIdx)
            {
                if (rimMap.TryGetValue(dstIdx, out int r)) return r;
                r = verts.Count;
                rimMap[dstIdx] = r;
                V n = norms[dstIdx];
                verts.Add(verts[dstIdx] - n * (offset * 0.90f));
                norms.Add(n);
                uvs.Add(uvs[dstIdx]);
                int o = dstIdx * 4;
                for (int k = 0; k < 4; k++) { bones.Add(bones[o + k]); weights.Add(weights[o + k]); }
                return r;
            }
            foreach (var (a, b) in boundaryEdges)
            {
                int ra = GetRim(a), rb = GetRim(b);
                indices.Add(a); indices.Add(ra); indices.Add(rb);
                indices.Add(a); indices.Add(rb); indices.Add(b);
            }
        }

        var surf = new Surface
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
        return new ClippedShell(surf, boundaryPts);
    }

    static void BuildBodysuit(Rig rig, Surface skin, V[] weldedNormals, bool[] culledTris, BodysuitSpec spec, BodyMetrics m, RegionSets sets)
    {
        int mainRgb = RecipeColor.Parse(spec.Color, 0x3E245E);
        int trimRgb = RecipeColor.Parse(spec.Trim, 0xF0C869);
        int accentRgb = RecipeColor.Parse(spec.Accent, 0xF6F2EE);

        float bustTop = m.UpperChestY + 0.068f;
        float backTop = m.UpperChestY + 0.025f;
        float crotchY = m.CrotchY - 0.036f;

        bool Eligible(int i, V v, V n) =>
            v.Y < m.NeckY - 0.010f && v.Y > crotchY - 0.08f && MathF.Abs(v.X) < m.ArmStartX + 0.08f;

        // Smooth analytical SDF for sweetheart neckline, curved armhole & high-cut bunny leg arch (zero sawtooth!)
        float SuitSdf(int i, V v, V n)
        {
            float armW = BodyMetrics.BoneWeightSum(skin, i, sets.Arms);
            float dArm = (0.24f - armW) * 0.16f;
            float xAbs = MathF.Abs(v.X);
            float sweetheartDip = 0.028f * MathF.Exp(-(xAbs / 0.042f) * (xAbs / 0.042f));
            float frontBoost = Math.Clamp((v.Z - m.BackSpineZ) / 0.06f, 0f, 1f);
            float yMax = float.Lerp(backTop, bustTop - sweetheartDip, frontBoost);

            float hipFrac = Math.Clamp(xAbs / MathF.Max(0.08f, m.HipRadiusX), 0f, 1.2f);
            float highCutRise = spec.HighCut ? 0.095f * MathF.Pow(hipFrac, 1.50f) : 0.04f * hipFrac;
            float backCover = v.Z < m.BackSpineZ ? -0.028f * Math.Clamp((m.BackSpineZ - v.Z) / 0.08f, 0f, 1f) : 0f;
            float yMin = crotchY + highCutRise + backCover;

            return MathF.Min(dArm, MathF.Min(yMax - v.Y, v.Y - yMin));
        }

        // Seam-free symmetric torso UV: u=0 dead front center, u=0.5 sides, u=1 dead back spine -> ZERO back seam!
        Vector2 SuitUv(V v, V n)
        {
            float u = MathF.Abs(MathF.Atan2(v.X, v.Z - m.BackSpineZ)) / MathF.PI;
            float vf = Math.Clamp((bustTop - v.Y) / MathF.Max(0.25f, bustTop - crotchY), 0f, 1f);
            return new Vector2(u, vf);
        }

        var (tex, tw, th) = BuildBodysuitTexture(512, 512, mainRgb, trimRgb, accentRgb);
        var style = new MaterialStyle
        {
            Roughness = Math.Clamp(spec.Roughness, 0.08f, 0.9f),
            Specular = Math.Clamp(spec.Specular, 0f, 1.4f),
            Clearcoat = Math.Clamp(spec.Clearcoat, 0f, 1f),
            ClearcoatRoughness = Math.Clamp(spec.ClearcoatRoughness, 0.02f, 0.5f),
            Rim = 0.48f,
            RimColor = RecipeColor.Lerp(mainRgb, 0xFFFFFF, 0.65f),
            ShadowTint = RecipeColor.Scale(mainRgb, 0.45f),
            Outline = true
        };

        var clipped = ClipShellByContour(
            skin, weldedNormals, culledTris, "outfit_bodysuit", 0.0036f,
            Eligible, SuitSdf, cullMargin: 0.008f,
            SuitUv, 0xffffff, style, tex, tw, th, "OPAQUE", addHemRim: true);
        if (clipped is { } res) rig.Parts.Add(res.Surface);

        // Sculpted 3D Gold Star-Clasp Emblem & Waist Chevron Accents
        var trimMb = new MeshBuilder();
        int uChestBone = m.BoneIdx("upperChest");
        int chestBone = m.BoneIdx("chest");
        V claspPos = new(0f, bustTop - 0.036f, SampleFrontZ(skin, 0f, bustTop - 0.036f, m.BustFrontZ) + 0.006f);
        AddStarClasp(trimMb, claspPos, 0.017f, 0.005f, uChestBone);
        for (int s = -1; s <= 1; s += 2)
        {
            for (int k = 0; k < 5; k++)
            {
                float f = k / 4f;
                float ang = s * f * 0.48f;
                float y = float.Lerp(m.WaistY - 0.024f, m.WaistY + 0.012f, f);
                float x = MathF.Sin(ang) * (m.WaistRadiusX + 0.006f);
                float z = SampleFrontZ(skin, x, y, m.BustFrontZ * 0.78f) + 0.0055f;
                trimMb.AddSphere(new V(x, y, z), 0.0040f, 0.0040f, 0.0040f, 6, 8, chestBone);
            }
        }
        var metalStyle = new MaterialStyle
        {
            Roughness = 0.18f,
            Specular = 1.0f,
            Metallic = Math.Clamp(spec.Metallic, 0.7f, 1f),
            Anisotropy = Math.Clamp(spec.Anisotropy, 0f, 1f),
            Rim = 0.55f,
            RimColor = 0xFFF4D0,
            Outline = true
        };
        rig.Parts.Add(trimMb.ToSurface("outfit_bodysuit_trim", "Outfit", trimRgb, metalStyle));
    }

    static void BuildCorset(Rig rig, Surface skin, V[] weldedNormals, bool[] culledTris, CorsetSpec spec, BodyMetrics m, RegionSets sets)
    {
        int leatherRgb = RecipeColor.Parse(spec.Color, 0x1E202B);
        int panelRgb = RecipeColor.Parse(spec.PanelColor, 0xA62B38);
        int brassRgb = RecipeColor.Parse(spec.PipingColor, 0xD9B566);

        float topY = m.UpperChestY + 0.068f;
        float botY = m.HipsY + 0.005f;

        bool Eligible(int i, V v, V n) =>
            v.Y < m.NeckY - 0.008f && v.Y > m.HipsY - 0.06f && MathF.Abs(v.X) < m.ArmStartX + 0.08f;

        float CorsetSdf(int i, V v, V n)
        {
            float armW = BodyMetrics.BoneWeightSum(skin, i, sets.Arms);
            float dArm = (0.22f - armW) * 0.16f;
            float xAbs = MathF.Abs(v.X);
            float front = Math.Clamp((v.Z - m.BackSpineZ) / 0.05f, 0f, 1f);
            float yMax = float.Lerp(m.UpperChestY + 0.032f, topY - 0.016f * MathF.Exp(-(xAbs / 0.035f) * (xAbs / 0.035f)), front);
            float vDip = 0.032f * MathF.Exp(-(xAbs / 0.06f) * (xAbs / 0.06f)) * front;
            float yMin = botY - vDip;
            return MathF.Min(dArm, MathF.Min(yMax - v.Y, v.Y - yMin));
        }

        // Seam-free symmetric UV: u=0 dead front center (vermilion panel!), u=0.5 sides, u=1 dead back spine (obsidian leather!)
        // Completely eliminates the vertical red/skin seam crack down Vesper's back spine!
        Vector2 CorsetUv(V v, V n)
        {
            float u = MathF.Abs(MathF.Atan2(v.X, v.Z - m.BackSpineZ)) / MathF.PI;
            float vf = Math.Clamp((topY - v.Y) / MathF.Max(0.20f, topY - (botY - 0.032f)), 0f, 1f);
            return new Vector2(u, vf);
        }

        var (tex, tw, th) = BuildCorsetTexture(512, 512, leatherRgb, panelRgb, brassRgb);
        var style = new MaterialStyle
        {
            Roughness = Math.Clamp(spec.Roughness, 0.08f, 0.9f),
            Specular = Math.Clamp(spec.Specular, 0f, 1.4f),
            Clearcoat = Math.Clamp(spec.Clearcoat, 0f, 1f),
            ClearcoatRoughness = Math.Clamp(spec.ClearcoatRoughness, 0.02f, 0.5f),
            Rim = 0.52f,
            RimColor = 0xB8E8FF,
            ShadowTint = 0x10121A,
            Outline = true
        };

        var clipped = ClipShellByContour(
            skin, weldedNormals, culledTris, "outfit_corset", 0.0044f,
            Eligible, CorsetSdf, cullMargin: 0.008f,
            CorsetUv, 0xffffff, style, tex, tw, th, "OPAQUE", addHemRim: true);
        if (clipped is { } res) rig.Parts.Add(res.Surface);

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
                    float z = SampleFrontZ(skin, x, y, m.BustFrontZ * 0.85f) + 0.0068f;
                    int bone = f < 0.35f ? uChest : f < 0.70f ? chest : spine;
                    hardwareMb.AddSphere(new V(x, y, z), 0.0040f, 0.0040f, 0.0040f, 6, 8, bone);
                }
            }
            var brassStyle = new MaterialStyle
            {
                Roughness = 0.18f,
                Specular = 1.0f,
                Metallic = Math.Clamp(spec.Metallic, 0.7f, 1f),
                Anisotropy = Math.Clamp(spec.Anisotropy, 0f, 1f),
                Rim = 0.55f,
                RimColor = 0xFFEBC0,
                Outline = true
            };
            rig.Parts.Add(hardwareMb.ToSurface("outfit_corset_hardware", "Outfit", brassRgb, brassStyle));
        }
    }

    static void BuildUnderShorts(Rig rig, Surface skin, V[] weldedNormals, bool[] culledTris, BodyMetrics m, RegionSets sets)
    {
        float yTop = m.HipsY + 0.012f;
        float yBot = m.CrotchY - 0.052f;
        bool Eligible(int i, V v, V n) =>
            BodyMetrics.BoneWeightSum(skin, i, sets.Arms) <= 0.15f &&
            v.Y <= yTop + 0.04f && v.Y >= yBot - 0.04f;
        float ShortsSdf(int i, V v, V n) => MathF.Min(yTop - v.Y, v.Y - yBot);
        Vector2 ShortsUv(V v, V n) => new(MathF.Abs(MathF.Atan2(v.X, v.Z - m.BackSpineZ)) / MathF.PI, Math.Clamp((yTop - v.Y) / MathF.Max(0.12f, yTop - yBot), 0f, 1f));

        var style = new MaterialStyle { Roughness = 0.78f, Specular = 0.08f, Rim = 0.15f, ShadowTint = 0x0E0F16, Outline = false };
        var clipped = ClipShellByContour(skin, weldedNormals, culledTris, "outfit_under_shorts", 0.0032f, Eligible, ShortsSdf, 0.008f, ShortsUv, 0x1A1B24, style, addHemRim: true);
        if (clipped is { } res) rig.Parts.Add(res.Surface);
    }

    static void BuildFishnetSleeves(Rig rig, Surface skin, V[] weldedNormals, SleevesSpec spec, BodyMetrics m, RegionSets sets)
    {
        int rgb = RecipeColor.Parse(spec.Color, 0x1E222E);
        float armLen = MathF.Max(0.15f, m.WristX - m.ArmStartX);
        float xStart = m.ArmStartX + armLen * Math.Clamp(spec.Start, 0.05f, 0.45f);
        float xEnd = m.ArmStartX + armLen * Math.Clamp(spec.End, 0.55f, 0.99f);

        bool Eligible(int i, V v, V n) => BodyMetrics.BoneWeightSum(skin, i, sets.Arms) >= 0.65f;
        float SleeveSdf(int i, V v, V n)
        {
            float ax = MathF.Abs(v.X);
            return MathF.Min(ax - xStart, xEnd - ax);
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
            Sheen = Math.Clamp(spec.Sheen, 0f, 1f),
            SheenColor = RecipeColor.Parse(spec.SheenColor, 0x7A84A0),
            Rim = 0.25f,
            Opacity = Math.Clamp(spec.Opacity, 0.45f, 1.0f),
            Outline = false,
            ReceiveShadow = true
        };

        // Pass culledTris = null -> NEVER cull skin underneath fishnet sleeves!
        var clipped = ClipShellByContour(
            skin, weldedNormals, culledTris: null, "outfit_fishnet_sleeves", 0.0024f,
            Eligible, SleeveSdf, cullMargin: 1f,
            SleeveUv, 0xffffff, style, tex, tw, th, "BLEND", addHemRim: false);
        if (clipped is { } res) rig.Parts.Add(res.Surface);
    }

    static void BuildGloves(Rig rig, Surface skin, V[] weldedNormals, bool[] culledTris, GlovesSpec spec, BodyMetrics m, RegionSets sets)
    {
        int rgb = RecipeColor.Parse(spec.Color, 0xF6F2EE);
        int trimRgb = RecipeColor.Parse(spec.Trim, 0xE6BE68);
        int buckleRgb = RecipeColor.Parse(spec.BuckleColor, trimRgb);
        bool isCuffs = spec.Type.Equals("cuffs", StringComparison.OrdinalIgnoreCase)
            || spec.Type.Equals("fingerless", StringComparison.OrdinalIgnoreCase);

        float armLen = MathF.Max(0.15f, m.WristX - m.ArmStartX);
        float xStart = isCuffs
            ? m.WristX - armLen * 0.22f
            : m.WristX - armLen * Math.Clamp(spec.Length, 0.35f, 0.86f);
        float xMax = isCuffs ? m.WristX + 0.042f : 10f;

        bool Eligible(int i, V v, V n) => BodyMetrics.BoneWeightSum(skin, i, sets.Arms) >= 0.72f;
        float GloveSdf(int i, V v, V n)
        {
            float ax = MathF.Abs(v.X);
            return isCuffs ? MathF.Min(ax - xStart, xMax - ax) : ax - xStart;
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
            Roughness = isCuffs ? 0.24f : 0.48f,
            Specular = isCuffs ? 0.85f : 0.24f,
            Clearcoat = isCuffs ? Math.Clamp(spec.Clearcoat > 0 ? spec.Clearcoat : 0.84f, 0f, 1f) : 0f,
            ClearcoatRoughness = 0.08f,
            Sheen = isCuffs ? 0f : Math.Clamp(spec.Sheen, 0f, 1f),
            SheenColor = RecipeColor.Parse(spec.SheenColor, 0xFFF5FA),
            Rim = 0.38f,
            ShadowTint = RecipeColor.Scale(rgb, isCuffs ? 0.45f : 0.74f),
            Outline = true
        };

        float offset = isCuffs ? 0.0044f : 0.0032f;
        var clipped = ClipShellByContour(
            skin, weldedNormals, culledTris, isCuffs ? "outfit_cuffs" : "outfit_gloves", offset,
            Eligible, GloveSdf, cullMargin: 0.008f,
            GloveUv, 0xffffff, style, tex, tw, th, "OPAQUE", addHemRim: true);
        if (clipped == null) return;
        rig.Parts.Add(clipped.Value.Surface);

        // Measure EXACT arm cross-section center (cy, cz) & radius directly from the clipped boundary vertices!
        // Zero floating hoops, zero stray yellow fins!
        var cuffMb = new MeshBuilder();
        var bPts = clipped.Value.BoundaryPoints;
        for (int side = -1; side <= 1; side += 2)
        {
            int armBone = isCuffs
                ? m.BoneIdx(side > 0 ? "leftLowerArm" : "rightLowerArm")
                : m.BoneIdx(side > 0 ? "leftUpperArm" : "rightUpperArm");
            float targetX = side * xStart;

            // Collect boundary points on this side right at x == targetX
            float sumY = 0, sumZ = 0; int cnt = 0;
            foreach (var bp in bPts)
            {
                if (MathF.Sign(bp.X) == side && MathF.Abs(MathF.Abs(bp.X) - xStart) < 0.015f)
                { sumY += bp.Y; sumZ += bp.Z; cnt++; }
            }
            float cy = cnt > 0 ? sumY / cnt : m.ArmY;
            float cz = cnt > 0 ? sumZ / cnt : m.Bone(side > 0 ? "leftLowerArm" : "rightLowerArm").Z;
            float avgR = 0f;
            if (cnt > 0)
            {
                foreach (var bp in bPts)
                    if (MathF.Sign(bp.X) == side && MathF.Abs(MathF.Abs(bp.X) - xStart) < 0.015f)
                        avgR += MathF.Sqrt((bp.Y - cy) * (bp.Y - cy) + (bp.Z - cz) * (bp.Z - cz));
                avgR /= cnt;
            }
            else
            {
                avgR = isCuffs ? 0.023f : 0.036f;
            }
            float r = Math.Clamp(avgR, 0.018f, isCuffs ? 0.030f : 0.048f);

            if (!isCuffs && spec.Scalloped)
            {
                // Snug, delicate sculpted gold/lace band hugging the exact clipped bicep opening
                AddSnugScallopedCuff(cuffMb, new V(targetX, cy, cz), side, r + 0.0015f, 0.014f, 12, armBone);
            }
            else if (isCuffs)
            {
                // Snug fitted brass wrist buckle strap hugging the tactical cuff tightly (NO giant floating hula-hoop!)
                float strapX = targetX + side * 0.016f;
                cuffMb.AddTorus(new V(strapX, cy, cz), V.UnitY, V.UnitZ, r + 0.0018f, 0.0026f, 20, 8, armBone);
                cuffMb.AddBox(new V(strapX, cy + r + 0.0028f, cz + 0.002f), new V(0.0065f, 0.0025f, 0.0055f), V.UnitX, V.UnitY, V.UnitZ, armBone);
            }
        }
        if (cuffMb.Vertices.Count > 0)
        {
            var cuffStyle = isCuffs
                ? new MaterialStyle { Roughness = 0.18f, Specular = 1.0f, Metallic = 0.92f, Anisotropy = Math.Clamp(spec.Anisotropy, 0f, 1f), Rim = 0.50f }
                : new MaterialStyle { Roughness = 0.20f, Specular = 0.90f, Metallic = 0.90f, Anisotropy = Math.Clamp(spec.Anisotropy, 0f, 1f), Rim = 0.45f };
            rig.Parts.Add(cuffMb.ToSurface("outfit_glove_trim", "Outfit", isCuffs ? buckleRgb : trimRgb, cuffStyle, recomputeNormals: true));
        }
    }

    static void BuildStockings(Rig rig, Surface skin, V[] weldedNormals, bool[] culledTris, StockingsSpec spec, BodyMetrics m, RegionSets sets)
    {
        bool sheer = spec.Type.Equals("sheer", StringComparison.OrdinalIgnoreCase);
        int rgb = RecipeColor.Parse(spec.Color, 0x2E2238);
        int weltRgb = RecipeColor.Parse(spec.WeltColor, RecipeColor.Scale(rgb, 0.65f));
        int stripeRgb = RecipeColor.Parse(spec.StripeColor ?? spec.Trim, 0xE6BE68);

        float topY = float.Lerp(m.AnkleY, m.HipsY - 0.04f, Math.Clamp(spec.Height, 0.12f, 0.85f));
        // Terminate stockings smoothly inside the shoe collar & behind the pointed pump toe vamp so
        // ZERO sheer stocking overlaps or protrudes over the purple pump toe cap!
        float ankleZ = m.Bone("leftFoot").Z;
        float botY = MathF.Max(0.030f, m.AnkleY - 0.068f);

        bool Eligible(int i, V v, V n) => BodyMetrics.BoneWeightSum(skin, i, sets.Legs) >= 0.72f;
        float StockingSdf(int i, V v, V n)
        {
            float dTop = topY - v.Y;
            // Smooth sloped foot-cavity cutoff: covers entire ankle/instep seamlessly while tucking cleanly inside the pump vamp
            float toeSlope = Math.Clamp((v.Z - (ankleZ + 0.022f)) * 0.42f, 0f, 0.036f);
            float dBot = v.Y - (botY + toeSlope);
            return MathF.Min(dTop, dBot);
        }

        Vector2 StockingUv(V v, V n)
        {
            float vf = Math.Clamp((topY - v.Y) / MathF.Max(0.10f, topY - botY), 0f, 1f);
            float legCenterX = v.X >= 0 ? m.Bone("leftLowerLeg").X : m.Bone("rightLowerLeg").X;
            float ang = MathF.Abs(MathF.Atan2(v.X - legCenterX, v.Z)) / MathF.PI;
            return new Vector2(ang, vf);
        }

        var (tex, tw, th) = BuildStockingTexture(512, 512, rgb, weltRgb, stripeRgb, sheer);
        var style = new MaterialStyle
        {
            Roughness = sheer ? 0.54f : 0.68f,
            Specular = sheer ? 0.24f : 0.12f,
            Sheen = Math.Clamp(spec.Sheen, 0f, 1f),
            SheenColor = RecipeColor.Parse(spec.SheenColor, 0xD8C4F0),
            Rim = 0.36f,
            Opacity = sheer ? Math.Clamp(spec.Opacity, 0.35f, 0.85f) : 1.0f,
            Outline = !sheer,
            ReceiveShadow = true
        };

        // CRITICAL: Sheer stockings NEVER cull skin_body underneath so warm skin tone blends right through!
        var clipped = ClipShellByContour(
            skin, weldedNormals, sheer ? null : culledTris, sheer ? "outfit_stockings" : "outfit_socks", 0.0018f,
            Eligible, StockingSdf, cullMargin: 0.008f,
            StockingUv, 0xffffff, style, tex, tw, th, sheer ? "BLEND" : "OPAQUE", addHemRim: !sheer);
        if (clipped is { } res) rig.Parts.Add(res.Surface);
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
                float leftExpose = MathF.Sin(az);
                float backDrop = MathF.Max(0f, -MathF.Cos(az));
                len *= 1f - spec.Asymmetry * 0.42f * leftExpose + spec.Asymmetry * 0.30f * backDrop;
            }
            if (spec.Jagged > 0.005f)
            {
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
                    float az = u * MathF.Tau;
                    float hemLen = HemDropAt(az);
                    float y = topY - hemLen * vf;

                    float hipBlend = MathF.Sin(Math.Clamp(vf * 1.4f, 0f, 1f) * MathF.PI * 0.5f);
                    float rx = float.Lerp(topRx, hipRx, hipBlend) + flare * 0.14f * vf * vf + radOffset;
                    float rz = float.Lerp(topRz, hipRz, hipBlend) + flare * 0.14f * vf * vf + radOffset;

                    if (spec.Pleats > 0 && spec.PleatDepth > 0.001f)
                    {
                        float pleat = MathF.Sin(az * spec.Pleats) * spec.PleatDepth * 0.045f * vf;
                        rx += pleat; rz += pleat;
                    }

                    V pos = new(MathF.Sin(az) * rx, y, m.BackSpineZ + MathF.Cos(az) * rz);
                    V nrm = V.Normalize(new V(MathF.Sin(az) / rx, 0.15f, MathF.Cos(az) / rz));
                    if (flipWinding) nrm = -nrm;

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
            Roughness = 0.58f,
            Specular = 0.18f,
            Sheen = Math.Clamp(spec.Sheen, 0f, 1f),
            SheenColor = RecipeColor.Parse(spec.SheenColor, 0x8AA0B8),
            Rim = 0.42f,
            RimColor = accentRgb,
            ShadowTint = RecipeColor.Scale(mainRgb, 0.48f),
            Outline = true
        };
        rig.Parts.Add(outerMb.ToSurface("outfit_skirt", "Outfit", 0xffffff, outerStyle, tex, tw, th, "OPAQUE", twoSided: false, recomputeNormals: true));

        if (!string.IsNullOrWhiteSpace(spec.Lining))
        {
            AddSkirtShell(innerMb, -0.0045f, flipWinding: true);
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

                if (s < bSegs && s % 3 == 0)
                {
                    V sp = new(dir.X * (rx + 0.0055f), yCenter, m.BackSpineZ + dir.Z * (rz + 0.0055f));
                    studMb.AddSphere(sp, 0.0046f, 0.0046f, 0.0046f, 6, 8, hipsB);
                }
            }
            for (int s = 0; s < bSegs; s++)
            {
                int i0 = bBase + s * 2;
                beltMb.AddQuad(i0, i0 + 1, i0 + 3, i0 + 2);
            }
            V bucklePos = new(0.015f, topY - 0.010f, m.BackSpineZ + topRz + 0.013f);
            studMb.AddBox(bucklePos, new V(0.015f, 0.017f, 0.005f), V.UnitX, V.UnitY, V.UnitZ, hipsB);

            var beltStyle = new MaterialStyle { Roughness = 0.24f, Specular = 0.80f, Clearcoat = 0.72f, ClearcoatRoughness = 0.10f, Rim = 0.42f, ShadowTint = RecipeColor.Scale(beltRgb, 0.45f) };
            rig.Parts.Add(beltMb.ToSurface("outfit_hip_belt", "Outfit", beltRgb, beltStyle, twoSided: true, recomputeNormals: true));

            var studStyle = new MaterialStyle { Roughness = 0.18f, Specular = 1.0f, Metallic = 0.92f, Anisotropy = Math.Clamp(spec.Anisotropy, 0f, 1f), Rim = 0.55f };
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
            float halfW = MathF.Max(0.036f, (fMax.X - fMin.X) * 0.50f);
            float zHeel = fMin.Z - 0.004f;
            float zToe = fMax.Z + (isPlatform ? 0.006f : 0.022f);
            float zMid = (zHeel + zToe) * 0.50f;
            // Ground lowest shoe sole cleanly at y = 0.000f so reflection sits flush with ZERO air gap!
            float yFloor = 0f;
            float yInstep = MathF.Min(ankleP.Y - 0.012f, 0.064f);
            float ankleR = MeasureAnkleRadius(skin, ankleP, left, halfW * 0.72f);

            if (isPlatform)
            {
                // Sleek foot-contoured sculpted split-wedge platform sole (NO boxy gray cubes!)
                AddSculptedPlatformSole(soleMb, cx, halfW + 0.003f, zHeel, zToe, yFloor, 0.024f, 0.046f, footB, toesB);
                // Smooth contoured obsidian ankle bootie with clean flat top collar (NO triangle notch!)
                AddContouredShoeUpper(upperMb, cx, halfW + 0.002f, zHeel, zToe, yFloor + 0.022f, ankleP.Y + 0.008f, footB, toesB, pointed: false);
                // Snug foot-hugging crossed burnt-vermilion straps + dainty brass buckle
                BuildSnugCrossedStraps(rig, cx, halfW + 0.0035f, ankleR + 0.0025f, ankleP.Z, zHeel, zToe, ankleP.Y, yInstep, footB, strapRgb, accentMb, left);
            }
            else
            {
                // Sleek High-Heeled Pointed Pumps (Celeste) with sculpted arched sole & slender curved stiletto heel!
                AddArchedPumpSole(soleMb, cx, halfW, zHeel + 0.008f, zToe, yFloor, 0.009f, 0.044f, footB, toesB);
                // Slender curved stiletto heel post + gleaming metallic gold tip grounded cleanly at y = 0.000f!
                AddCurvedStilettoHeel(upperMb, accentMb, new V(cx, 0.050f, zHeel + 0.020f), yFloor, 0.011f, 0.005f, footB);
                // Sleek low-cut curved pointed vamp & contoured heel counter
                AddContouredShoeUpper(upperMb, cx, halfW + 0.002f, zHeel, zToe, yFloor + 0.007f, yInstep, footB, toesB, pointed: true);
                // Snug slim ankle strap hugging measured ankle radius + delicate gold clasp
                float strapY = ankleP.Y + 0.004f;
                upperMb.AddTorus(new V(cx, strapY, ankleP.Z), V.UnitX, V.UnitZ, ankleR + 0.003f, 0.0035f, 22, 8, footB);
                accentMb.AddSphere(new V(cx + side * (ankleR + 0.0055f), strapY, ankleP.Z + 0.004f), 0.0048f, 0.0048f, 0.0040f, 6, 8, footB);
            }
        }

        // Cull enclosed lower-foot/toe skin triangles cleanly so bare toes never poke through vamp
        float cullMaxY = m.AnkleY - (isPlatform ? 0.012f : 0.040f);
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
            Clearcoat = Math.Clamp(spec.Clearcoat, 0f, 1f),
            ClearcoatRoughness = Math.Clamp(spec.ClearcoatRoughness, 0.02f, 0.5f),
            Rim = 0.50f,
            ShadowTint = RecipeColor.Scale(upperRgb, 0.42f),
            Outline = true
        };
        var soleStyle = new MaterialStyle
        {
            Roughness = 0.34f,
            Specular = 0.55f,
            Clearcoat = Math.Clamp(spec.Clearcoat * 0.55f, 0f, 1f),
            ClearcoatRoughness = 0.14f,
            Rim = 0.38f,
            ShadowTint = RecipeColor.Scale(soleRgb, 0.45f),
            Outline = true
        };
        var metalStyle = new MaterialStyle
        {
            Roughness = 0.18f,
            Specular = 1.0f,
            Metallic = 0.92f,
            Anisotropy = Math.Clamp(spec.Anisotropy, 0f, 1f),
            Rim = 0.55f,
            Outline = true
        };

        rig.Parts.Add(upperMb.ToSurface("outfit_shoes", "Outfit", upperRgb, upperStyle, recomputeNormals: true));
        rig.Parts.Add(soleMb.ToSurface("outfit_shoes_sole", "Outfit", soleRgb, soleStyle, recomputeNormals: true));
        if (accentMb.Vertices.Count > 0)
            rig.Parts.Add(accentMb.ToSurface("outfit_shoes_accent", "Outfit", accentRgb, metalStyle));
    }

    static float MeasureAnkleRadius(Surface skin, V ankleP, bool left, float fallback)
    {
        float sumR = 0f; int cnt = 0;
        foreach (var v in skin.Vertices)
        {
            if ((left && v.X < 0) || (!left && v.X > 0)) continue;
            if (MathF.Abs(v.Y - ankleP.Y) < 0.015f)
            {
                float r = MathF.Sqrt((v.X - ankleP.X) * (v.X - ankleP.X) + (v.Z - ankleP.Z) * (v.Z - ankleP.Z));
                if (r > 0.015f && r < 0.06f) { sumR += r; cnt++; }
            }
        }
        return cnt > 4 ? sumR / cnt : fallback;
    }

    // Contoured rounded-almond beveled split-wedge platform sole for Vesper (ZERO blocky cubes!)
    static void AddSculptedPlatformSole(MeshBuilder mb, float cx, float halfW, float zHeel, float zToe, float yFloor, float frontH, float heelH, int footB, int toesB)
    {
        const int segs = 18;
        int baseV = mb.Vertices.Count;
        for (int i = 0; i <= segs; i++)
        {
            float f = (float)i / segs; // 0 = heel back, 1 = rounded toe tip
            float z = float.Lerp(zHeel, zToe, f);
            // Smooth contoured almond foot width profile (slim waist at arch, rounded toe, snug heel!)
            float wProf = f < 0.12f ? 0.58f + 0.30f * MathF.Sin((f / 0.12f) * MathF.PI * 0.5f)
                : f < 0.42f ? float.Lerp(0.88f, 0.72f, MathF.Sin(((f - 0.12f) / 0.30f) * MathF.PI))
                : f < 0.78f ? float.Lerp(0.88f, 1.00f, (f - 0.42f) / 0.36f)
                : MathF.Cos(((f - 0.78f) / 0.22f) * MathF.PI * 0.46f);
            float w = MathF.Max(0.008f, halfW * wProf);

            // Split-wedge cutout under mid-arch (f ~ 0.25..0.46) with flush y=0 floor contact under heel & forefoot!
            float archCut = (f > 0.24f && f < 0.48f) ? 0.018f * MathF.Sin(((f - 0.24f) / 0.24f) * MathF.PI) : 0f;
            float yBot = yFloor + archCut;
            float yTop = yFloor + float.Lerp(heelH, frontH, MathF.Pow(f, 0.75f)) + (f > 0.85f ? 0.004f * (f - 0.85f) / 0.15f : 0f);
            float bevel = 0.003f;
            float tw = Math.Clamp((f - 0.48f) / 0.42f, 0f, 1f);

            // 6-vertex beveled profile per cross-section: top-L, top-R, mid-R, bot-R, bot-L, mid-L
            mb.AddVertex(new V(cx - (w - bevel), yTop, z), V.UnitY, new Vector2(0.1f, f), footB, 1f - tw, toesB, tw);
            mb.AddVertex(new V(cx + (w - bevel), yTop, z), V.UnitY, new Vector2(0.9f, f), footB, 1f - tw, toesB, tw);
            mb.AddVertex(new V(cx + w, (yTop + yBot) * 0.5f, z), V.UnitX, new Vector2(1.0f, f), footB, 1f - tw, toesB, tw);
            mb.AddVertex(new V(cx + (w - bevel), yBot, z), -V.UnitY, new Vector2(0.9f, f), footB, 1f - tw, toesB, tw);
            mb.AddVertex(new V(cx - (w - bevel), yBot, z), -V.UnitY, new Vector2(0.1f, f), footB, 1f - tw, toesB, tw);
            mb.AddVertex(new V(cx - w, (yTop + yBot) * 0.5f, z), -V.UnitX, new Vector2(0.0f, f), footB, 1f - tw, toesB, tw);
        }
        for (int i = 0; i < segs; i++)
        {
            int r0 = baseV + i * 6, r1 = r0 + 6;
            for (int j = 0; j < 6; j++)
            {
                int jn = (j + 1) % 6;
                mb.AddQuad(r0 + j, r1 + j, r1 + jn, r0 + jn);
            }
        }
        // Cap front & back ends cleanly
        int f0 = baseV, l0 = baseV + segs * 6;
        mb.AddQuad(f0 + 0, f0 + 1, f0 + 3, f0 + 4);
        mb.AddQuad(l0 + 1, l0 + 0, l0 + 4, l0 + 3);
    }

    static void AddArchedPumpSole(MeshBuilder mb, float cx, float halfW, float zHeel, float zToe, float yFloor, float thick, float heelSeatY, int footB, int toesB)
    {
        const int segs = 16;
        int baseV = mb.Vertices.Count;
        for (int i = 0; i <= segs; i++)
        {
            float f = (float)i / segs;
            float z = float.Lerp(zHeel, zToe, f);
            // Sleek designer pointed pump silhouette
            float wProf = f < 0.20f ? 0.58f + 0.14f * (f / 0.20f)
                : f < 0.55f ? float.Lerp(0.72f, 0.96f, (f - 0.20f) / 0.35f)
                : MathF.Pow(1f - (f - 0.55f) / 0.45f, 0.72f) * 0.96f;
            float w = MathF.Max(0.004f, halfW * wProf);
            // Graceful arched sole rising from forefoot floor contact (f>=0.52) back up to heel seat!
            float arch = f < 0.52f ? heelSeatY * MathF.Pow(1f - f / 0.52f, 1.45f) : 0f;
            float yBot = yFloor + arch;
            float yTop = yBot + thick;
            float tw = Math.Clamp((f - 0.48f) / 0.44f, 0f, 1f);
            mb.AddVertex(new V(cx - w, yTop, z), V.UnitY, new Vector2(0, f), footB, 1f - tw, toesB, tw);
            mb.AddVertex(new V(cx + w, yTop, z), V.UnitY, new Vector2(1, f), footB, 1f - tw, toesB, tw);
            mb.AddVertex(new V(cx - w, yBot, z), -V.UnitY, new Vector2(0, f), footB, 1f - tw, toesB, tw);
            mb.AddVertex(new V(cx + w, yBot, z), -V.UnitY, new Vector2(1, f), footB, 1f - tw, toesB, tw);
        }
        for (int i = 0; i < segs; i++)
        {
            int a = baseV + i * 4, b = a + 4;
            mb.AddQuad(a, b, b + 1, a + 1);
            mb.AddQuad(a + 2, a + 3, b + 3, b + 2);
            mb.AddQuad(a, a + 2, b + 2, b);
            mb.AddQuad(a + 1, b + 1, b + 3, a + 3);
        }
    }

    static void AddCurvedStilettoHeel(MeshBuilder upperMb, MeshBuilder tipMb, V topCenter, float yFloor, float rTop, float rBot, int footB)
    {
        // Sculpted designer stiletto tapering gracefully with a slight forward arch curve, ending in a metallic gold tip at y=0
        const int segs = 6, sides = 12;
        float tipY = yFloor + 0.012f;
        int baseV = upperMb.Vertices.Count;
        for (int s = 0; s <= segs; s++)
        {
            float f = (float)s / segs;
            float y = float.Lerp(topCenter.Y, tipY, f);
            float zCurve = topCenter.Z - 0.005f * MathF.Sin(f * MathF.PI);
            float r = float.Lerp(rTop, rBot * 1.12f, MathF.Pow(f, 0.70f));
            for (int i = 0; i <= sides; i++)
            {
                float a = MathF.Tau * i / sides;
                V dir = new(MathF.Cos(a), 0, MathF.Sin(a));
                upperMb.AddVertex(new V(topCenter.X + dir.X * r, y, zCurve + dir.Z * r), dir, new Vector2((float)i / sides, f), footB);
            }
        }
        int stride = sides + 1;
        for (int s = 0; s < segs; s++)
            for (int i = 0; i < sides; i++)
            {
                int a = baseV + s * stride + i, b = a + stride;
                upperMb.AddQuad(a, a + 1, b + 1, b);
            }
        // Gleaming gold stiletto heel tip grounded at y = 0.000f
        AddTaperedCylinder(tipMb, new V(topCenter.X, tipY, topCenter.Z), new V(topCenter.X, yFloor, topCenter.Z), rBot * 1.12f, rBot, 12, footB);
    }

    static void AddContouredShoeUpper(MeshBuilder mb, float cx, float halfW, float zHeel, float zToe, float yBot, float yTop, int footB, int toesB, bool pointed)
    {
        const int rings = 12, segs = 22;
        int baseV = mb.Vertices.Count;
        float len = zToe - zHeel;
        for (int r = 0; r <= rings; r++)
        {
            float vf = (float)r / rings;
            float z = zHeel + len * vf;
            float wProfile = vf < 0.14f ? MathF.Sin((vf / 0.14f) * MathF.PI * 0.5f) * 0.82f + 0.18f
                : pointed ? MathF.Pow(1f - MathF.Pow((vf - 0.14f) / 0.86f, 1.75f), 0.70f)
                : MathF.Pow(1f - MathF.Pow((vf - 0.14f) / 0.86f, 2.7f), 0.54f);
            float w = MathF.Max(0.003f, halfW * wProfile);

            // Smooth curved vamp profile (NO jagged collar notch!)
            float hProfile = pointed
                ? (vf < 0.22f ? 0.92f : vf < 0.56f ? 0.42f + 0.18f * MathF.Cos((vf - 0.22f) / 0.34f * MathF.PI) : 0.46f * (1f - (vf - 0.56f) / 0.44f))
                : (vf < 0.38f ? 1.00f - 0.10f * (vf / 0.38f) : 0.88f * MathF.Pow(1f - (vf - 0.38f) / 0.62f, 0.78f));
            float archLift = pointed && vf < 0.50f ? 0.036f * MathF.Pow(1f - vf / 0.50f, 1.45f) : 0f;
            float h = MathF.Max(0.004f, (yTop - (yBot + archLift)) * MathF.Max(0.12f, hProfile));
            float toeWeight = Math.Clamp((vf - 0.50f) / 0.45f, 0f, 1f);

            for (int s = 0; s <= segs; s++)
            {
                float u = (float)s / segs;
                float ang = u * MathF.PI;
                float x = cx - MathF.Cos(ang) * w;
                float y = yBot + archLift + MathF.Sin(ang) * h;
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

    static void BuildSnugCrossedStraps(Rig rig, float cx, float halfW, float ankleR, float ankleZ, float zHeel, float zToe, float ankleY, float instepY, int footB, int strapRgb, MeshBuilder buckleMb, bool left)
    {
        var mb = new MeshBuilder();
        float side = left ? 1f : -1f;
        float zMid = (zHeel + zToe) * 0.52f;
        // Crisp crossed burnt-vermilion straps wrapping cleanly OVER the glossy obsidian vamp!
        V lBot = new(cx - halfW * 1.02f, instepY - 0.012f, zMid + 0.022f);
        V rBot = new(cx + halfW * 1.02f, instepY - 0.012f, zMid + 0.022f);
        V lTop = new(cx - ankleR - 0.004f, ankleY + 0.002f, ankleZ + 0.012f);
        V rTop = new(cx + ankleR + 0.004f, ankleY + 0.002f, ankleZ + 0.012f);
        V mid = new(cx, (instepY + ankleY) * 0.56f + 0.012f, zMid + 0.030f);

        AddStrapRibbon(mb, lBot, V.Lerp(lBot, mid, 0.55f) + new V(0, 0.010f, 0.012f), V.Lerp(mid, rTop, 0.55f) + new V(0, 0.008f, 0.010f), rTop, 0.011f, 0.0038f, footB, footB);
        AddStrapRibbon(mb, rBot, V.Lerp(rBot, mid, 0.55f) + new V(0, 0.012f, 0.014f), V.Lerp(mid, lTop, 0.55f) + new V(0, 0.010f, 0.012f), lTop, 0.011f, 0.0038f, footB, footB);
        // Snug ankle collar strap sized to exact measured ankleR!
        mb.AddTorus(new V(cx, ankleY + 0.004f, ankleZ), V.UnitX, V.UnitZ, ankleR + 0.003f, 0.0048f, 22, 8, footB);

        // Dainty brass side buckle sitting flush on ankle collar
        buckleMb.AddBox(new V(cx + side * (ankleR + 0.006f), ankleY + 0.004f, ankleZ + 0.005f),
            new V(0.0035f, 0.0065f, 0.0075f), V.UnitX, V.UnitY, V.UnitZ, footB);

        var style = new MaterialStyle { Roughness = 0.24f, Specular = 0.82f, Clearcoat = 0.78f, ClearcoatRoughness = 0.09f, Rim = 0.42f, ShadowTint = RecipeColor.Scale(strapRgb, 0.45f) };
        string name = left ? "outfit_shoe_straps_L" : "outfit_shoe_straps_R";
        rig.Parts.Add(mb.ToSurface(name, "Outfit", strapRgb, style, recomputeNormals: true));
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

    static void AddSnugScallopedCuff(MeshBuilder mb, V center, float sideSign, float radius, float length, int scallops, int bone)
    {
        const int rings = 4;
        int segs = scallops * 4;
        int baseV = mb.Vertices.Count;
        for (int r = 0; r <= rings; r++)
        {
            float vf = (float)r / rings;
            for (int s = 0; s <= segs; s++)
            {
                float u = (float)s / segs;
                float a = u * MathF.Tau;
                float wave = MathF.Abs(MathF.Sin(u * scallops * MathF.PI));
                // Snug fitted trim band hugging the arm axis cleanly (max +3.5mm flare, zero floating fins!)
                float xOff = sideSign * (vf - 0.35f) * length - sideSign * 0.003f * wave * (1f - vf);
                float flare = radius + 0.0032f * (1f - vf) * (0.6f + 0.45f * wave);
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
        int pts = 8;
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

    static void BuildSimpleTop(Rig rig, Surface skin, V[] weldedNormals, bool[] culledTris, TopSpec spec, BodyMetrics m, RegionSets sets)
    {
        int rgb = RecipeColor.Parse(spec.Color, 0xF6F3EE);
        float yTop = m.NeckY - 0.012f;
        float yBot = float.Lerp(m.HipsY, m.NeckY, Math.Clamp(spec.Hem, 0.15f, 0.65f)) - 0.06f;
        float armMaxX = m.ArmStartX + (m.WristX - m.ArmStartX) * Math.Clamp(spec.Sleeve, 0f, 0.95f);

        bool Eligible(int i, V v, V n) =>
            BodyMetrics.BoneWeightSum(skin, i, sets.Arms) <= 0.35f || spec.Sleeve >= 0.05f;
        float TopSdf(int i, V v, V n)
        {
            float d = MathF.Min(yTop - v.Y, v.Y - yBot);
            if (BodyMetrics.BoneWeightSum(skin, i, sets.Arms) > 0.35f) d = MathF.Min(d, armMaxX - MathF.Abs(v.X));
            return d;
        }
        Vector2 TopUv(V v, V n) => new(MathF.Abs(MathF.Atan2(v.X, v.Z)) / MathF.PI, Math.Clamp((yTop - v.Y) / MathF.Max(0.2f, yTop - yBot), 0f, 1f));
        var style = new MaterialStyle { Roughness = 0.65f, Specular = 0.14f, Rim = 0.34f, ShadowTint = RecipeColor.Scale(rgb, 0.65f) };
        var res = ClipShellByContour(skin, weldedNormals, culledTris, "outfit_top", 0.0038f, Eligible, TopSdf, 0.008f, TopUv, rgb, style);
        if (res is { } c) rig.Parts.Add(c.Surface);
    }

    static void BuildSimpleJacket(Rig rig, Surface skin, V[] weldedNormals, JacketSpec spec, BodyMetrics m, RegionSets sets)
    {
        int rgb = RecipeColor.Parse(spec.Color, 0xE86A7A);
        float yTop = m.NeckY - 0.008f;
        float yBot = float.Lerp(m.HipsY - 0.08f, m.WaistY, Math.Clamp(1f - spec.Hem, 0f, 1f));
        float armMaxX = m.ArmStartX + (m.WristX - m.ArmStartX) * Math.Clamp(spec.Sleeve, 0.1f, 0.98f);
        float gapHalf = Math.Clamp(spec.Gap, 10f, 60f) * MathF.PI / 180f;

        bool Eligible(int i, V v, V n) => true;
        float JacSdf(int i, V v, V n)
        {
            if (BodyMetrics.BoneWeightSum(skin, i, sets.Arms) > 0.4f) return armMaxX - MathF.Abs(v.X);
            float dY = MathF.Min(yTop - v.Y, v.Y - yBot);
            float ang = MathF.Abs(MathF.Atan2(v.X, v.Z - m.BackSpineZ));
            float dGap = (ang - gapHalf * 0.5f) * 0.12f;
            return MathF.Min(dY, dGap);
        }
        Vector2 JacUv(V v, V n) => new(MathF.Abs(MathF.Atan2(v.X, v.Z)) / MathF.PI, Math.Clamp((yTop - v.Y) / MathF.Max(0.2f, yTop - yBot), 0f, 1f));
        var style = new MaterialStyle { Roughness = 0.58f, Specular = 0.22f, Rim = 0.38f, ShadowTint = RecipeColor.Scale(rgb, 0.58f) };
        var res = ClipShellByContour(skin, weldedNormals, null, "outfit_jacket", 0.0075f, Eligible, JacSdf, 1f, JacUv, rgb, style);
        if (res is { } c) rig.Parts.Add(c.Surface);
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

    // ---- Procedural 512x512 Garment Textures (Seam-Free Symmetric Torso U: 0=front, 0.5=side, 1=back!) ----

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
                float u = (float)x / w; // 0 = front center, 0.5 = side, 1 = back spine
                float seamL = MathF.Abs(u - 0.16f);
                float seamR = MathF.Abs(u - 0.36f);
                float backSeam = MathF.Abs(u - 0.84f);
                int c = mainRgb;
                float sheen = 0.94f + 0.09f * MathF.Cos(u * MathF.Tau * 3f);
                c = RecipeColor.Scale(c, sheen);
                if (seamL < 0.008f || seamR < 0.007f || backSeam < 0.007f)
                    c = RecipeColor.Lerp(c, darkSeam, 0.72f);
                if (MathF.Abs(seamL - 0.012f) < 0.004f)
                    c = RecipeColor.Lerp(c, highlight, 0.32f);
                // Crisp gold sweetheart piping along upper edge
                if (v < 0.036f)
                    c = RecipeColor.Lerp(trimRgb, highlight, 0.22f);
                else if (v < 0.048f)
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
            float rib = 0.5f + 0.5f * MathF.Sin(v * MathF.Tau * 16f);
            for (int x = 0; x < w; x++)
            {
                float u = (float)x / w; // 0 = dead front center, 0.5 = side, 1 = dead back spine (ZERO wrap seam!)
                int c;
                if (u < 0.19f)
                {
                    // Burnt-vermilion ribbed center panel on front ONLY
                    c = RecipeColor.Lerp(panelDark, panelHi, 0.35f + 0.65f * rib);
                    if (u < 0.012f) c = leatherDark;
                }
                else if (u < 0.218f)
                {
                    // Metallic brass vertical boning piping flanking front center panel
                    c = brassRgb;
                }
                else
                {
                    // Glossy obsidian leather side & seamless back panels
                    c = leatherRgb;
                    float bone1 = MathF.Abs(u - 0.42f);
                    float bone2 = MathF.Abs(u - 0.72f);
                    if (bone1 < 0.012f) c = RecipeColor.Lerp(leatherRgb, brassRgb, 0.78f);
                    else if (bone2 < 0.010f) c = leatherDark;
                }
                if (v < 0.032f || v > 0.968f) c = brassRgb;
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
                if (v < 0.048f) c = trimRgb;
                else if (v < 0.068f) c = seamRgb;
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
                if (v < 0.062f)
                {
                    float rib = 0.92f + 0.08f * MathF.Sin(v * 260f);
                    pixels[y * w + x] = RecipeColor.WithAlpha(RecipeColor.Scale(weltRgb, rib), 245);
                }
                else if (v < 0.084f)
                {
                    pixels[y * w + x] = RecipeColor.WithAlpha(stripeRgb, 255);
                }
                else if (v < 0.096f)
                {
                    pixels[y * w + x] = RecipeColor.WithAlpha(weltRgb, 235);
                }
                else
                {
                    float sheen = 0.94f + 0.08f * MathF.Sin(u * MathF.PI);
                    byte alpha = sheer ? (byte)204 : (byte)255;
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
                    float cellU = ((u * 8f) % 1f + 1f) % 1f;
                    float tri = MathF.Abs(cellU * 2f - 1f);
                    float diag = ((v * 5f + tri * 0.65f) % 1f + 1f) % 1f;
                    if (diag > 0.18f && diag < 0.44f)
                        c = patRgb;
                    else if (diag > 0.48f && diag < 0.53f && (cellU > 0.20f && cellU < 0.80f))
                        c = accentRgb;
                    else if (diag > 0.72f && diag < 0.75f)
                        c = darkLine;
                    if (v > 0.90f && v < 0.945f) c = accentRgb;
                    else if (v >= 0.945f) c = darkLine;
                }
                else
                {
                    if (v > 0.86f && v < 0.91f) c = accentRgb;
                    else if (MathF.Abs(((u * 18f) % 1f) - 0.5f) < 0.04f) c = darkLine;
                }
                pixels[y * w + x] = RecipeColor.WithAlpha(c, 255);
            }
        }
        return (pixels, w, h);
    }
}
