namespace Studio;

public static class GarmentGenerator
{
    public static void Generate(Rig rig, CharacterRecipe recipe, BodyMetrics m)
    {
        var outfit = recipe.Outfit;
        if (outfit == null) return;
        var skinBody = rig.Parts.Find(p => p.Name == "skin_body");
        if (skinBody == null) return;

        var fitted = FittedShoes.For(outfit.Shoes, m);
        fitted?.ShapeFeet(skinBody);

        int triCount = skinBody.Indices.Length / 3;
        var culledTris = new bool[triCount];
        var sets = new RegionSets(m);
        // Compute spatially-welded normals across VRoid UV seams so lifted shells (gloves, stockings,
        // bodysuit, corset) NEVER split open hairline cracks or trigger false UV-seam crease speckles!
        var weldedNormals = ComputeWeldedNormals(skinBody);

        // 1) Glossy Fitted Bunny Bodysuit (Celeste, Nyx, Lyra)
        if (outfit.Bodysuit is { } suit)
            BuildBodysuit(rig, skinBody, weldedNormals, culledTris, suit, recipe.Body, m, sets);

        // 1b) Form-Fitting Two-Piece Triangle Bikini
        if (outfit.Bikini is { } bikini)
            BuildBikini(rig, skinBody, weldedNormals, culledTris, bikini, recipe.Body, m, sets);

        // 2) Glossy Studded Corset Bodice (Vesper)
        if (outfit.Corset is { } corset)
            BuildCorset(rig, skinBody, weldedNormals, culledTris, corset, m, sets);

        // 3) Top (a blouse when worn with a corset) and jacket
        if (outfit.Top is { } top && outfit.Bodysuit == null)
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
            BuildStockings(rig, skinBody, weldedNormals, culledTris, legwear, m, sets, fitted);

        // 7) Patterned Asymmetrical Skirt / Pleated Skirt (+ modest dark under-shorts when no bodysuit!)
        if (outfit.Bottom is { } bottom)
        {
            bool shorts = bottom.Type.Equals("shorts", StringComparison.OrdinalIgnoreCase);
            if (outfit.Bodysuit == null || shorts)
                BuildUnderShorts(rig, skinBody, weldedNormals, culledTris, m, sets, shorts ? bottom : null);
            if (!shorts) BuildSkirt(rig, bottom, m, BodyFinish.Wanted(recipe.Body));
        }

        // 8) Sculpted Footwear (High-Heeled Pointed Pumps / Contoured Split-Wedge Platform Heels)
        if (outfit.Shoes is { } shoes)
            BuildShoes(rig, skinBody, weldedNormals, culledTris, shoes, m, sets, fitted);

        // 9) Apply geometric under-skin culling to skin_body (opaque garments only)
        GarmentClearance.Resolve(rig);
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
            if (m.BoneIndices.TryGetValue("leftBust", out int lBustB)) Torso.Add(lBustB);
            if (m.BoneIndices.TryGetValue("rightBust", out int rBustB)) Torso.Add(rBustB);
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

    static void BuildBodysuit(Rig rig, Surface skin, V[] weldedNormals, bool[] culledTris, BodysuitSpec spec, BodySpec body, BodyMetrics m, RegionSets sets)
    {
        int mainRgb = RecipeColor.Parse(spec.Color, 0x3E245E);
        int trimRgb = RecipeColor.Parse(spec.Trim, 0xF0C869);
        int accentRgb = RecipeColor.Parse(spec.Accent, 0xF6F2EE);

        float cleav = Math.Clamp(body.Cleavage, 0f, 1f);
        bool curvyBust = body.Bust >= 1.30f;
        // Deep anime plunge sweetheart neckline on curvy busts: reveals lush upper bust swell & center cleavage valley
        // while cradling the full curved lower & mid bust.
        float bustTop = curvyBust
            ? MathF.Min(m.UpperChestY + 0.056f, m.BustPeakY + 0.038f)
            : m.UpperChestY + 0.068f;
        float backTop = m.UpperChestY + 0.025f;
        float crotchY = m.CrotchY - 0.036f;

        // Never clip wide curvy hips with an X box! Filter strictly by Y & arm bone weight!
        bool Eligible(int i, V v, V n) =>
            v.Y < m.NeckY - 0.010f && v.Y > crotchY - 0.09f && BodyMetrics.BoneWeightSum(skin, i, sets.Arms) < 0.55f;

        // Smooth analytical SDF for plunge sweetheart neckline, curved armhole & high-cut bunny leg arch (zero sawtooth!)
        float SuitSdf(int i, V v, V n)
        {
            float armW = BodyMetrics.BoneWeightSum(skin, i, sets.Arms);
            float dArm = (0.24f - armW) * 0.16f;
            float xAbs = MathF.Abs(v.X);
            float dipDepth = curvyBust ? (0.030f + 0.034f * cleav) : 0.028f;
            float dipWidth = curvyBust ? 0.044f : 0.042f;
            float sweetheartDip = dipDepth * MathF.Exp(-(xAbs / dipWidth) * (xAbs / dipWidth));
            // Subtle upward cup crest right over each breast apex on curvy plunge leotards!
            float cupCrest = curvyBust ? 0.010f * MathF.Exp(-MathF.Pow((xAbs - m.BustPeakX) / 0.045f, 2f)) : 0f;
            float frontBoost = Math.Clamp((v.Z - m.BackSpineZ) / 0.06f, 0f, 1f);
            float yMax = float.Lerp(backTop, bustTop + cupCrest - sweetheartDip, frontBoost);

            float hipFrac = Math.Clamp(xAbs / MathF.Max(0.08f, m.HipRadiusX), 0f, 1.2f);
            float highCutRise = spec.HighCut ? (spec.CheekyBack ? 0.145f : 0.095f) * MathF.Pow(hipFrac, spec.CheekyBack ? 1.28f : 1.50f) : 0.04f * hipFrac;
            float backCover = v.Z < m.BackSpineZ
                ? (spec.CheekyBack ? 0.022f : -0.028f) * Math.Clamp((m.BackSpineZ - v.Z) / 0.08f, 0f, 1f)
                : 0f;
            float yMin = crotchY + highCutRise + backCover;

            float dMain = MathF.Min(dArm, MathF.Min(yMax - v.Y, v.Y - yMin));

            // Optional cute heart cutout window on lower front abdomen (e.g. Nesemine)
            if (spec.HeartCutout && v.Z > m.BackSpineZ + 0.02f)
            {
                float hCy = float.Lerp(crotchY, m.HipsY, 0.50f);
                float hx = MathF.Abs(v.X) / 0.032f;
                float hy = (v.Y - hCy) / 0.028f;
                float hyShifted = hy + 0.18f;
                float a = hx * hx + hyShifted * hyShifted - 0.85f;
                float heartVal = a * a * a - hx * hx * hyShifted * hyShifted * hyShifted;
                if (hx < 1.25f && MathF.Abs(hyShifted) < 1.25f)
                    dMain = MathF.Min(dMain, heartVal * 0.018f);
            }
            return dMain;
        }

        // Seam-free symmetric torso UV: u=0 dead front center, u=0.5 sides, u=1 dead back spine -> ZERO back seam!
        Vector2 SuitUv(V v, V n)
        {
            float u = MathF.Abs(MathF.Atan2(v.X, v.Z - m.BackSpineZ)) / MathF.PI;
            float vf = Math.Clamp((bustTop - v.Y) / MathF.Max(0.25f, bustTop - crotchY), 0f, 1f);
            return new Vector2(u, vf);
        }

        bool hasTrimPiping = !spec.ScallopedBustTrim && !spec.Harness && spec.BustPanelColor == null;
        int? bustPanelRgb = string.IsNullOrWhiteSpace(spec.BustPanelColor) ? null : RecipeColor.Parse(spec.BustPanelColor, 0xC41E32);
        int? bellyPanelRgb = string.IsNullOrWhiteSpace(spec.BellyPanelColor) ? null : RecipeColor.Parse(spec.BellyPanelColor, 0x5A3D6E);
        int skinBaseRgb = RecipeColor.Parse(body.Skin, 0xFFE4D8);
        var (tex, tw, th) = BuildBodysuitTexture(512, 512, mainRgb, trimRgb, accentRgb, bustPanelRgb, hasTrimPiping, bellyPanelRgb, skinBaseRgb);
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
        Surface? suitSurf = null;
        if (clipped is { } res) { suitSurf = res.Surface; rig.Parts.Add(suitSurf); }

        int uChestBone = m.BoneIdx("upperChest");
        int chestBone = m.BoneIdx("chest");

        bool hasCustomWaistBelt = !string.IsNullOrWhiteSpace(spec.WaistBeltColor);
        if (!spec.ScallopedBustTrim && !spec.Harness && !hasCustomWaistBelt && !spec.HeartCutout && bellyPanelRgb == null)
        {
            // Sculpted 3D Gold Star-Clasp Emblem & Waist Chevron Accents projected flush onto lifted bodysuit (Celeste)
            var trimMb = new MeshBuilder();
            float dipY = bustTop - (curvyBust ? (0.038f + 0.034f * cleav) : 0.036f);
            // A nearest point can jump to the underside of a cup from the waist.
            // Cast out through the fabric at the designed x and y instead.
            float FrontZ(float x, float y)
            {
                V start = new(x, y, m.BackSpineZ);
                return OuterSurface(suitSurf ?? skin, start, start + V.UnitZ * .14f, float.PositiveInfinity).Point.Z;
            }
            const float starRadius = .017f;
            V claspPos;
            if (body.ChestStrength > 0)
            {
                // Bridge the neckline at the two tips. A single nearest normal
                // would push the clasp off centre toward whichever cup wins.
                float z = Math.Max(FrontZ(0, dipY), Math.Max(FrontZ(-starRadius, dipY), FrontZ(starRadius, dipY)));
                claspPos = new V(0, dipY, z + .001f);
            }
            else
            {
                var claspHit = ProjectOntoSurface(suitSurf ?? skin, new V(0f, dipY, m.BustFrontZ + 0.04f));
                claspPos = new V(0f, claspHit.Point.Y, claspHit.Point.Z) + claspHit.Normal * 0.0045f;
            }
            var anchors = new List<(V Center, int First)> { (claspPos, trimMb.Vertices.Count) };
            AddStarClasp(trimMb, claspPos, starRadius, 0.005f, uChestBone);
            for (int s = -1; s <= 1; s += 2)
            {
                // Share a single centre pearl on the fitted chevron.
                for (int k = body.GarmentStrength > 0 && s > 0 ? 1 : 0; k < 5; k++)
                {
                    float f = k / 4f;
                    float ang = s * f * 0.44f;
                    float y = float.Lerp(m.WaistY - 0.030f, m.WaistY - 0.002f, f);
                    float x = MathF.Sin(ang) * (m.WaistRadiusX + 0.005f);
                    V pearl;
                    if (body.GarmentStrength > 0)
                        pearl = new V(x, y, FrontZ(x, y) + .003f);
                    else
                    {
                        var pHit = ProjectOntoSurface(suitSurf ?? skin, new V(x, y, m.BackSpineZ + 0.14f), sliceY: m.Finished ? true : null);
                        pearl = pHit.Point + pHit.Normal * .003f;
                    }
                    anchors.Add((pearl, trimMb.Vertices.Count));
                    trimMb.AddSphere(pearl, 0.0038f, 0.0038f, 0.0038f, 6, 8, chestBone);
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
            var trimSurf = trimMb.ToSurface("outfit_bodysuit_trim", "Outfit", trimRgb, metalStyle);
            if (body.GarmentStrength > 0)
            {
                // Each piece of hardware should follow one point on the suit.
                // Per-vertex nearest weights shear a bead across the waist crease.
                var mounts = new Surface { Vertices = anchors.Select(a => a.Center).ToArray() };
                WeightTransfer.Transfer(suitSurf ?? skin, mounts);
                for (int i = 0; i < anchors.Count; i++)
                {
                    int end = i + 1 < anchors.Count ? anchors[i + 1].First : trimSurf.Vertices.Length;
                    for (int v = anchors[i].First; v < end; v++)
                    {
                        Array.Copy(mounts.Bones, 4 * i, trimSurf.Bones, 4 * v, 4);
                        Array.Copy(mounts.Weights, 4 * i, trimSurf.Weights, 4 * v, 4);
                    }
                }
            }
            else CopyNearestSkinWeights(trimSurf, suitSurf ?? skin);
            rig.Parts.Add(trimSurf);
        }

        // Fitted cinched leather waist belt + metallic rectangular buckle (Momo / Nesemine)
        if (hasCustomWaistBelt)
        {
            int beltRgb = RecipeColor.Parse(spec.WaistBeltColor, 0x1A1B22);
            int buckleRgb = RecipeColor.Parse(spec.WaistBeltBuckleColor, 0xE8C264);
            float beltY = m.WaistY - 0.010f;
            float beltHalfH = 0.0145f;
            var beltStyle = new MaterialStyle
            {
                Roughness = 0.24f, Specular = 0.85f, Clearcoat = 0.65f,
                Rim = 0.42f, RimColor = RecipeColor.Lerp(beltRgb, 0xFFFFFF, 0.45f),
                ShadowTint = RecipeColor.Scale(beltRgb, 0.45f), Outline = true
            };
            var beltSurf = LiftSkinBand(
                skin, "outfit_waist_belt", "Outfit", 0.0068f,
                (i, v, n) => MathF.Abs(v.Y - beltY) < 0.055f && BodyMetrics.BoneWeightSum(skin, i, sets.Arms) < 0.25f,
                (i, v, n) => beltHalfH - MathF.Abs(v.Y - beltY),
                beltRgb, beltStyle);
            if (beltSurf != null) rig.Parts.Add(beltSurf);

            bool TorsoOnly(int vi) => BodyMetrics.BoneWeightSum(skin, vi, sets.Arms) < 0.25f;
            var bHit = ProjectOntoSurface(skin, new V(0f, beltY, m.BackSpineZ + 0.18f), sliceY: true, vertexFilter: TorsoOnly);
            V bCenter = bHit.Point + bHit.Normal * 0.0095f;
            var buckleMb = new MeshBuilder();
            V bn = bHit.Normal.LengthSquared() > 1e-6f ? V.Normalize(bHit.Normal) : V.UnitZ;
            V bxAxis = V.Normalize(V.Cross(V.UnitY, bn));
            V byAxis = V.Normalize(V.Cross(bn, bxAxis));
            float bw = 0.020f, bh = 0.016f, bt = 0.0036f;
            buckleMb.AddBox(bCenter + byAxis * bh, new V(bw, bt, bt), bxAxis, byAxis, bn, chestBone);
            buckleMb.AddBox(bCenter - byAxis * bh, new V(bw, bt, bt), bxAxis, byAxis, bn, chestBone);
            buckleMb.AddBox(bCenter - bxAxis * bw, new V(bt, bh, bt), bxAxis, byAxis, bn, chestBone);
            buckleMb.AddBox(bCenter + bxAxis * bw, new V(bt, bh, bt), bxAxis, byAxis, bn, chestBone);
            buckleMb.AddBox(bCenter, new V(bt * 0.7f, bh * 0.9f, bt * 0.8f), bxAxis, byAxis, bn, chestBone);
            var buckleStyle = new MaterialStyle
            {
                Roughness = 0.16f, Specular = 1.0f, Metallic = 0.95f,
                Rim = 0.55f, RimColor = 0xFFF4D0, ShadowTint = RecipeColor.Scale(buckleRgb, 0.55f), Outline = true
            };
            var buckleSurf = buckleMb.ToSurface("outfit_waist_buckle", "Outfit", buckleRgb, buckleStyle);
            CopyNearestSkinWeights(buckleSurf, skin);
            rig.Parts.Add(buckleSurf);
        }

        // 3D Sculpted White Scalloped Sweetheart Bust Lace Trim contoured directly onto lifted bodysuit (Nyx)
        if (spec.ScallopedBustTrim)
            BuildScallopedBustTrim(rig, suitSurf ?? skin, skin, m, bustTop, accentRgb, uChestBone, chestBone);

        // 3D Sculpted Side-Hip Crisscross Lacing projected flush onto lifted bodysuit triangles (Nyx — ZERO floating wires!)
        if (!string.IsNullOrWhiteSpace(spec.SideLacingColor))
            BuildSideHipLacing(rig, suitSurf ?? skin, skin, m, RecipeColor.Parse(spec.SideLacingColor, 0x58C4F2), RecipeColor.Parse(spec.Trim, 0xD8E0EA));

        // 3D Sculpted Crisscrossed Leather Torso/Waist/Arm Harness Straps + Silver Buckles & O-Rings (Lyra — 0mm air gap!)
        if (spec.Harness)
            BuildTacticalHarness(rig, suitSurf ?? skin, skin, weldedNormals, m, spec, sets, bustTop);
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
        Surface? corsetSurf = null;
        if (clipped is { } res) { corsetSurf = res.Surface; rig.Parts.Add(corsetSurf); }

        if (spec.Halter)
        {
            var halterMb = new MeshBuilder();
            int uChest = m.BoneIdx("upperChest");
            int neckB = m.BoneIdx("neck");
            for (int side = -1; side <= 1; side += 2)
            {
                var h0 = ProjectOntoSurface(corsetSurf ?? skin, new V(side * 0.048f, topY - 0.012f, m.BustFrontZ + 0.04f));
                V p0 = h0.Point + h0.Normal * 0.0025f;
                V p1 = new(side * 0.046f, m.NeckY + 0.006f, m.BackSpineZ + 0.046f);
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
                    var sHit = ProjectOntoSurface(corsetSurf ?? skin, new V(x, y, m.BustFrontZ + 0.05f));
                    int bone = f < 0.35f ? uChest : f < 0.70f ? chest : spine;
                    hardwareMb.AddSphere(sHit.Point + sHit.Normal * 0.0028f, 0.0040f, 0.0040f, 0.0040f, 6, 8, bone);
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
            var hwSurf = hardwareMb.ToSurface("outfit_corset_hardware", "Outfit", brassRgb, brassStyle);
            CopyNearestSkinWeights(hwSurf, corsetSurf ?? skin);
            rig.Parts.Add(hwSurf);
        }
    }

    static void BuildUnderShorts(Rig rig, Surface skin, V[] weldedNormals, bool[] culledTris, BodyMetrics m, RegionSets sets, BottomSpec? shorts = null)
    {
        // Worn alone they sit a little higher, clear of the fold a seated body makes.
        float yTop = m.HipsY + (shorts == null ? 0.012f : 0.034f);
        // Shorts worn on their own reach as far down the thigh as their length asks.
        float yBot = shorts == null ? m.CrotchY - 0.052f : m.CrotchY - Math.Clamp(shorts.Length, 0.08f, 0.40f) * m.ThighLength;
        int rgb = shorts == null ? 0x1A1B24 : RecipeColor.Parse(shorts.Color, 0x2C3140);
        bool Eligible(int i, V v, V n) =>
            BodyMetrics.BoneWeightSum(skin, i, sets.Arms) <= 0.15f &&
            v.Y <= yTop + 0.04f && v.Y >= yBot - (shorts == null ? 0.04f : 0.20f); // thigh triangles are long: drop none that cross the hem
        float ShortsSdf(int i, V v, V n) => MathF.Min(yTop - v.Y, v.Y - yBot);
        Vector2 ShortsUv(V v, V n) => new(MathF.Abs(MathF.Atan2(v.X, v.Z - m.BackSpineZ)) / MathF.PI, Math.Clamp((yTop - v.Y) / MathF.Max(0.12f, yTop - yBot), 0f, 1f));

        var style = new MaterialStyle { Roughness = 0.78f, Specular = 0.08f, Rim = 0.15f, ShadowTint = shorts == null ? 0x0E0F16 : RecipeColor.Scale(rgb, 0.6f), Outline = shorts != null };
        var clipped = ClipShellByContour(skin, weldedNormals, culledTris, "outfit_under_shorts", 0.0032f, Eligible, ShortsSdf, 0.008f, ShortsUv, rgb, style, addHemRim: true);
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
        if (clipped is { } res)
        {
            FixCylindricalUvSeam(res.Surface);
            rig.Parts.Add(res.Surface);
        }
    }

    static void BuildGloves(Rig rig, Surface skin, V[] weldedNormals, bool[] culledTris, GlovesSpec spec, BodyMetrics m, RegionSets sets)
    {
        int rgb = RecipeColor.Parse(spec.Color, 0xF6F2EE);
        int trimRgb = RecipeColor.Parse(spec.Trim, 0xE6BE68);
        int buckleRgb = RecipeColor.Parse(spec.BuckleColor, trimRgb);
        string gType = (spec.Type ?? "opera").Trim().ToLowerInvariant();
        bool isCuffs = gType is "cuffs" or "fingerless";
        bool isShortCuff = gType == "shortcuff";
        bool isForearmFingerless = gType == "forearmfingerless";
        bool isDarkLeather = isCuffs || isForearmFingerless;

        float armLen = MathF.Max(0.15f, m.WristX - m.ArmStartX);
        float xStart = isShortCuff
            ? m.WristX - 0.038f
            : isForearmFingerless
                ? m.WristX - armLen * 0.44f
                : isCuffs
                    ? m.WristX - armLen * 0.22f
                    : m.WristX - armLen * Math.Clamp(spec.Length, 0.35f, 0.86f);
        float xMax = (isCuffs || isForearmFingerless) ? m.WristX + (m.Finished ? 0.030f : 0.042f) : 10f;

        bool Eligible(int i, V v, V n) => BodyMetrics.BoneWeightSum(skin, i, sets.Arms) >= 0.72f;
        float GloveSdf(int i, V v, V n)
        {
            float ax = MathF.Abs(v.X);
            return (isCuffs || isForearmFingerless) ? MathF.Min(ax - xStart, xMax - ax) : ax - xStart;
        }

        Vector2 GloveUv(V v, V n)
        {
            float ax = MathF.Abs(v.X);
            float vf = Math.Clamp((ax - xStart) / MathF.Max(0.06f, ((isCuffs || isForearmFingerless) ? xMax : m.WristX + 0.14f) - xStart), 0f, 1f);
            float ang = MathF.Atan2(v.Y - m.ArmY, v.Z);
            return new Vector2(ang / MathF.Tau + 0.5f, vf);
        }

        var (tex, tw, th) = BuildGloveTexture(512, 512, rgb, (isShortCuff || isForearmFingerless) ? rgb : trimRgb, isCuffs);
        var style = new MaterialStyle
        {
            Roughness = isDarkLeather ? 0.22f : 0.48f,
            Specular = isDarkLeather ? 0.88f : 0.24f,
            Clearcoat = isDarkLeather ? Math.Clamp(spec.Clearcoat > 0 ? spec.Clearcoat : 0.84f, 0f, 1f) : 0f,
            ClearcoatRoughness = 0.08f,
            Sheen = isDarkLeather ? 0f : Math.Clamp(spec.Sheen > 0 ? spec.Sheen : 0.45f, 0f, 1f),
            SheenColor = RecipeColor.Parse(spec.SheenColor, 0xFFF5FA),
            Rim = 0.38f,
            ShadowTint = RecipeColor.Scale(rgb, isDarkLeather ? 0.45f : 0.74f),
            Outline = true
        };

        float offset = isDarkLeather ? 0.0040f : 0.0032f;
        string partName = isCuffs ? "outfit_cuffs" : "outfit_gloves";
        var clipped = ClipShellByContour(
            skin, weldedNormals, culledTris, partName, offset,
            Eligible, GloveSdf, cullMargin: 0.008f,
            GloveUv, 0xffffff, style, tex, tw, th, "OPAQUE", addHemRim: true);
        if (clipped == null) return;
        FixCylindricalUvSeam(clipped.Value.Surface);
        rig.Parts.Add(clipped.Value.Surface);

        // Measure EXACT arm cross-section center (cy, cz) & radius directly from the clipped boundary vertices!
        var cuffMb = new MeshBuilder();
        var studMb = new MeshBuilder();
        var bPts = clipped.Value.BoundaryPoints;
        for (int side = -1; side <= 1; side += 2)
        {
            int armBone = (isCuffs || isShortCuff || isForearmFingerless)
                ? m.BoneIdx(side > 0 ? "leftLowerArm" : "rightLowerArm")
                : m.BoneIdx(side > 0 ? "leftUpperArm" : "rightUpperArm");
            float targetX = side * xStart;

            var (cy, cz, avgR) = MeasureArmBoundary(bPts, skin, side, xStart, m.ArmY,
                m.Bone(side > 0 ? "leftLowerArm" : "rightLowerArm").Z,
                isDarkLeather || isShortCuff ? 0.023f : 0.036f);
            float r = Math.Clamp(avgR, 0.017f, isDarkLeather || isShortCuff ? 0.034f : 0.048f);

            if (isShortCuff)
            {
                // Sculpted flared folded crisp white wrist cuff + glossy cyan circular cuff stud (Nyx)
                AddFlaredWristCuff(cuffMb, new V(targetX, cy, cz), side, r + 0.0018f, 0.044f, 0.013f, armBone);
                if (!string.IsNullOrWhiteSpace(spec.StudColor))
                {
                    V studPos = new(targetX - side * 0.014f, cy + 0.002f, cz + r + 0.009f);
                    studMb.AddSphere(studPos, 0.0068f, 0.0068f, 0.0045f, 8, 10, armBone);
                }
            }
            else if (!isDarkLeather && spec.Scalloped)
            {
                // Snug, delicate sculpted gold/lace band hugging the exact clipped bicep opening (Celeste)
                AddSnugScallopedCuff(cuffMb, new V(targetX, cy, cz), side, r + 0.0015f, 0.014f, 12, armBone);
            }
            else if (isCuffs)
            {
                // Snug fitted brass wrist buckle strap hugging the tactical cuff tightly (Vesper)
                float strapX = targetX + side * 0.016f;
                cuffMb.AddTorus(new V(strapX, cy, cz), V.UnitY, V.UnitZ, r + 0.0018f, 0.0026f, 20, 8, armBone);
                cuffMb.AddBox(new V(strapX, cy + r + 0.0028f, cz + 0.002f), new V(0.0065f, 0.0025f, 0.0055f), V.UnitX, V.UnitY, V.UnitZ, armBone);
            }
        }
        if (cuffMb.Vertices.Count > 0)
        {
            var cuffStyle = isShortCuff
                ? new MaterialStyle { Roughness = 0.44f, Specular = 0.28f, Sheen = 0.52f, SheenColor = 0xFFFFFF, Rim = 0.45f, ShadowTint = RecipeColor.Scale(rgb, 0.74f), Outline = true }
                : isCuffs
                    ? new MaterialStyle { Roughness = 0.18f, Specular = 1.0f, Metallic = 0.92f, Anisotropy = Math.Clamp(spec.Anisotropy, 0f, 1f), Rim = 0.50f }
                    : new MaterialStyle { Roughness = 0.20f, Specular = 0.90f, Metallic = 0.90f, Anisotropy = Math.Clamp(spec.Anisotropy, 0f, 1f), Rim = 0.45f };
            rig.Parts.Add(cuffMb.ToSurface(isShortCuff ? "outfit_glove_cuff" : "outfit_glove_trim", "Outfit",
                isShortCuff ? rgb : (isCuffs ? buckleRgb : trimRgb), cuffStyle, twoSided: isShortCuff, recomputeNormals: true));
        }
        if (studMb.Vertices.Count > 0)
        {
            int studRgb = RecipeColor.Parse(spec.StudColor, 0x58C4F2);
            var studStyle = new MaterialStyle { Roughness = 0.14f, Specular = 0.95f, Clearcoat = 0.90f, ClearcoatRoughness = 0.05f, Rim = 0.55f, Outline = true };
            rig.Parts.Add(studMb.ToSurface("outfit_glove_studs", "Outfit", studRgb, studStyle));
        }

        // Crimson-and-Silver Cuffed Wrist Shackles (Lyra)
        if (spec.Shackles)
            BuildWristShackles(rig, skin, m, spec);
    }

    static void BuildStockings(Rig rig, Surface skin, V[] weldedNormals, bool[] culledTris, StockingsSpec spec, BodyMetrics m, RegionSets sets, FittedShoes? fitted)
    {
        bool sheer = spec.Type.Equals("sheer", StringComparison.OrdinalIgnoreCase);
        bool fishnet = spec.Type.Equals("fishnet", StringComparison.OrdinalIgnoreCase);
        bool preserveSkin = sheer || fishnet;
        bool fullTights = fishnet && spec.Height >= 0.90f;

        int rgb = RecipeColor.Parse(spec.Color, fishnet ? 0x16151E : 0x2E2238);
        int weltRgb = RecipeColor.Parse(spec.WeltColor, RecipeColor.Scale(rgb, 0.65f));
        int stripeRgb = RecipeColor.Parse(spec.StripeColor ?? spec.Trim, 0xE6BE68);

        float topY = fullTights
            ? m.HipsY + 0.015f
            : float.Lerp(m.AnkleY, m.HipsY - 0.04f, Math.Clamp(spec.Height, 0.12f, 0.85f));
        float ankleZ = m.Bone("leftFoot").Z;
        float botY = fishnet ? 0.044f : MathF.Max(0.030f, m.AnkleY - 0.068f);

        bool Eligible(int i, V v, V n) => fullTights
            ? (BodyMetrics.BoneWeightSum(skin, i, sets.Arms) < 0.25f && v.Y <= topY + 0.05f)
            : BodyMetrics.BoneWeightSum(skin, i, sets.Legs) >= 0.72f;
        float StockingSdf(int i, V v, V n)
        {
            float dTop = topY - v.Y;
            // Run down inside a fitted shoe, and stop once it is out of sight.
            if (fitted != null) return MathF.Min(dTop, 0.014f - fitted.Inside(v));
            if (fishnet)
            {
                // Tuck fishnet smoothly into the pump collar without piercing lower shoe side wall (ankle/foot ONLY — never clip thighs!)
                float dBot = v.Y - botY;
                float dToe = v.Y < m.AnkleY + 0.02f ? (ankleZ + 0.042f) - v.Z : 1f;
                return MathF.Min(dTop, MathF.Min(dBot, dToe));
            }
            float toeSlope = Math.Clamp((v.Z - (ankleZ + 0.022f)) * 0.42f, 0f, 0.036f);
            float dBotSheer = v.Y - (botY + toeSlope);
            return MathF.Min(dTop, dBotSheer);
        }

        Vector2 StockingUv(V v, V n)
        {
            float vf = Math.Clamp((topY - v.Y) / MathF.Max(0.10f, topY - botY), 0f, 1f);
            float legCenterX = v.X >= 0 ? m.Bone("leftLowerLeg").X : m.Bone("rightLowerLeg").X;
            if (fullTights && v.Y > m.CrotchY - 0.01f)
            {
                float blend = Math.Clamp((v.Y - (m.CrotchY - 0.01f)) / 0.09f, 0f, 1f);
                legCenterX *= 1f - blend;
            }
            if (fishnet)
            {
                // True 360-deg cylindrical azimuth UV with branch cut tucked cleanly along INNER leg (zero front shin glitch!).
                // FixCylindricalUvSeam duplicates seam-crossing triangles cleanly so EVERY diamond is uniform 360 deg around!
                float sign = v.X >= 0f ? 1f : -1f;
                float uCyl = MathF.Atan2(v.Z - ankleZ, sign * (v.X - legCenterX)) / MathF.Tau + 0.5f;
                return new Vector2(uCyl, vf);
            }
            float ang = MathF.Abs(MathF.Atan2(v.X - legCenterX, v.Z - ankleZ)) / MathF.PI;
            return new Vector2(ang, vf);
        }

        var (tex, tw, th) = fishnet
            ? BuildLegFishnetTexture(512, 512, rgb, weltRgb, spec.MeshScale, hasTopWelt: !fullTights, legSpan: MathF.Max(0.35f, topY - botY))
            : BuildStockingTexture(512, 512, rgb, weltRgb, stripeRgb, sheer);

        var style = new MaterialStyle
        {
            Roughness = fishnet ? 0.50f : sheer ? 0.54f : 0.68f,
            Specular = fishnet ? 0.20f : sheer ? 0.24f : 0.12f,
            Sheen = Math.Clamp(spec.Sheen, 0f, 1f),
            SheenColor = RecipeColor.Parse(spec.SheenColor, fishnet ? 0x5A5E72 : 0xD8C4F0),
            Rim = fishnet ? 0.26f : 0.36f,
            Opacity = fishnet ? Math.Clamp(spec.Opacity > 0.80f ? spec.Opacity : 0.94f, 0.55f, 1.0f)
                : sheer ? Math.Clamp(spec.Opacity, 0.35f, 0.85f) : 1.0f,
            Outline = !preserveSkin,
            ReceiveShadow = true
        };

        // CRITICAL: Sheer stockings & fishnet tights NEVER cull skin_body underneath so warm skin shines cleanly through!
        string partName = fishnet ? (fullTights ? "outfit_fishnet_tights" : "outfit_fishnet_stockings") : (sheer ? "outfit_stockings" : "outfit_socks");
        var clipped = ClipShellByContour(
            skin, weldedNormals, preserveSkin ? null : culledTris, partName, fishnet ? 0.0020f : 0.0018f,
            Eligible, StockingSdf, cullMargin: 0.008f,
            StockingUv, 0xffffff, style, tex, tw, th, preserveSkin ? "BLEND" : "OPAQUE", addHemRim: !preserveSkin);
        if (clipped == null) return;
        if (fishnet) FixCylindricalUvSeam(clipped.Value.Surface);
        rig.Parts.Add(clipped.Value.Surface);

        // 3D Sculpted White Ruffled Lace Top Welt around both thighs (Lyra)
        if (spec.RuffledTopLace && !fullTights)
        {
            int laceRgb = RecipeColor.Parse(spec.LaceColor, 0xF5F6FA);
            var laceMb = new MeshBuilder();
            var bPts = clipped.Value.BoundaryPoints;
            for (int side = -1; side <= 1; side += 2)
            {
                int legB = m.BoneIdx(side > 0 ? "leftUpperLeg" : "rightUpperLeg");
                float sumX = 0, sumZ = 0; int cnt = 0;
                foreach (var bp in bPts)
                {
                    if (MathF.Sign(bp.X) == side && MathF.Abs(bp.Y - topY) < 0.025f)
                    { sumX += bp.X; sumZ += bp.Z; cnt++; }
                }
                V defHip = m.Bone(side > 0 ? "leftUpperLeg" : "rightUpperLeg");
                float cx = cnt > 4 ? sumX / cnt : defHip.X;
                float cz = cnt > 4 ? sumZ / cnt : defHip.Z;
                float avgR = 0f;
                if (cnt > 4)
                {
                    foreach (var bp in bPts)
                        if (MathF.Sign(bp.X) == side && MathF.Abs(bp.Y - topY) < 0.025f)
                            avgR += MathF.Sqrt((bp.X - cx) * (bp.X - cx) + (bp.Z - cz) * (bp.Z - cz));
                    avgR /= cnt;
                }
                else avgR = m.ThighRadius;

                AddThighRuffledLaceRing(laceMb, new V(cx, topY + 0.002f, cz), Math.Clamp(avgR, 0.055f, 0.115f) + 0.0068f, 0.024f, 18, legB);
            }
            var laceStyle = new MaterialStyle { Roughness = 0.54f, Specular = 0.22f, Sheen = 0.62f, SheenColor = 0xFFFFFF, Rim = 0.45f, ShadowTint = RecipeColor.Scale(laceRgb, 0.74f), Outline = true };
            rig.Parts.Add(laceMb.ToSurface("outfit_stocking_lace", "Outfit", laceRgb, laceStyle, twoSided: true, recomputeNormals: true));
        }
    }

    static void BuildSkirt(Rig rig, BottomSpec spec, BodyMetrics m, bool finished)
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
        // Sample every tip and notch of the ten-tooth hem, including the pleat
        // crests between them. A 48-segment ring cuts off most of these points.
        const int teeth = 10, segmentsPerTooth = 8;
        bool jagged = spec.Jagged > 0.005f;
        int segs = jagged ? teeth * segmentsPerTooth : 48;
        int rings = SkirtRing.Rows;

        int hipsB = m.BoneIdx("hips");
        int lShinB = m.BoneIdx("leftLowerLeg"), rShinB = m.BoneIdx("rightLowerLeg");
        int lThighB = m.BoneIdx("leftUpperLeg"), rThighB = m.BoneIdx("rightUpperLeg");

        // Cinch skirt top waistband & red hip belt snugly onto the actual waist-to-upper-hip radius (NO floating hula-hoop!)
        float gluteBackExtent = MathF.Max(0.11f, m.BackSpineZ - m.GluteRearZ);
        float topRx = float.Lerp(m.WaistRadiusX, m.HipRadiusX, 0.40f) + 0.010f;
        float topRz = float.Lerp(m.WaistRadiusX * 0.84f, MathF.Max(0.115f, MathF.Max(m.HipRadiusX * 0.74f, gluteBackExtent * 0.88f)), 0.42f) + 0.010f;
        float hipRx = m.HipRadiusX + 0.018f;
        float hipRz = MathF.Max(MathF.Max(0.132f, m.HipRadiusX * 0.88f), gluteBackExtent + 0.008f) + 0.018f;
        if (finished)
        {
            // A finished body is rounder than its measurements. Let the waistband out until it clears everything worn under it.
            float grow = 1;
            foreach (var under in rig.Parts.Where(p => p.Name is "skin_body" or "outfit_under_shorts" or "outfit_corset" or "outfit_top"))
                foreach (int i in under.Indices.Distinct())
                {
                    V p = under.Vertices[i]; float drop = topY - p.Y;
                    if (drop < -.012f || drop > .12f || MathF.Abs(p.X) > m.HipRadiusX * 1.25f) continue;
                    float t = MathF.Sin(Math.Clamp(drop / .125f, 0, 1) * MathF.PI * .5f);
                    float x = p.X / float.Lerp(topRx, hipRx, t), z = (p.Z - m.BackSpineZ) / float.Lerp(topRz, hipRz, t);
                    grow = MathF.Max(grow, MathF.Sqrt(x * x + z * z) + .035f);
                }
            grow = MathF.Min(grow, 1.22f); topRx *= grow; topRz *= grow; hipRx *= grow; hipRz *= grow;
        }

        float HemDropAt(float az, int segment)
        {
            float len = baseLen;
            if (asym)
            {
                float leftExpose = MathF.Sin(az);
                float backDrop = MathF.Max(0f, -MathF.Cos(az));
                len *= 1f - spec.Asymmetry * 0.42f * leftExpose + spec.Asymmetry * 0.30f * backDrop;
            }
            if (jagged)
            {
                float phase = (segment % segmentsPerTooth) / (float)segmentsPerTooth;
                float tooth = MathF.Abs(phase * 2f - 1f);
                len += (tooth - 0.5f) * spec.Jagged * 0.14f;
            }
            return len;
        }

        var outerMb = new MeshBuilder();
        var innerMb = new MeshBuilder();
        V hipJoint = m.Bone("leftUpperLeg");
        // Only what is drawn: the base body still holds the points of its own hidden skirt.
        var body = rig.Parts.Single(p => p.Name == "skin_body");
        float lapTop = 0.72f * body.Indices.Distinct().Select(i => body.Vertices[i])
            .Where(p => MathF.Abs(p.X - hipJoint.X) < 0.05f && MathF.Abs(p.Y - hipJoint.Y + 0.16f) < 0.04f)
            .Select(p => p.Z - hipJoint.Z).DefaultIfEmpty(m.ThighRadius).Max() + 0.015f;

        SkirtRing? ring = null;
        void AddSkirtShell(MeshBuilder mb, float radOffset, bool flipWinding)
        {
            int baseV = mb.Vertices.Count;
            for (int r = 0; r <= rings; r++)
            {
                float vf = (float)r / rings;
                for (int s = 0; s <= segs; s++)
                {
                    float u = (float)s / segs;
                    // The texture wraps from 1 to 0, but position and pose must match exactly.
                    float az = s == segs ? 0f : u * MathF.Tau;
                    float hemLen = HemDropAt(az, s);
                    float y = topY - hemLen * vf;
                    if (flipWinding && r == rings) y -= 0.003f; // Expose the contrasting folded edge.

                    float hipProgress = Math.Clamp(vf * 1.4f, 0f, 1f);
                    if (asym && hipProgress < 1f)
                    {
                        // The long panels would otherwise stay waist-sized too far
                        // down the seat. Fit the upper 12.5 cm by actual drop, fading
                        // back to the original drape toward the front and lower skirt.
                        float drop = hemLen * vf;
                        float advance = MathF.Max(0f, drop / 0.125f - hipProgress);
                        float sideAndBack = 1f - MathF.Max(0f, MathF.Cos(az));
                        float taper = 1f - hipProgress;
                        hipProgress = MathF.Min(1f, hipProgress + advance * sideAndBack * taper * taper * taper);
                    }
                    float hipBlend = MathF.Sin(hipProgress * MathF.PI * 0.5f);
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

                    float sideX = MathF.Sin(az);
                    if (!spec.LapCover)
                    {
                        float legShare = Math.Clamp((vf - 0.18f) / 0.82f, 0f, 0.72f);
                        float lW = legShare * Math.Clamp(sideX * 0.9f + 0.15f, 0f, 1f);
                        float rW = legShare * Math.Clamp(-sideX * 0.9f + 0.15f, 0f, 1f);
                        mb.AddVertex(pos, nrm, new Vector2(u, vf), hipsB, MathF.Max(0.18f, 1f - lW - rW), lThighB, lW, rThighB, rW);
                        continue;
                    }
                    // The lap stays covered in a chair because the skirt is drawn along by the shins:
                    // sitting carries them forward and up without turning them, which lays the cloth
                    // along the thighs. Turning with the thigh alone would stand it up like a shelf;
                    // a little of it keeps the hem from shooting out past the knees.
                    float front = Math.Clamp((MathF.Cos(az) + 0.25f) / 0.9f, 0f, 1f);
                    front *= front * (3f - 2f * front);
                    float rise = 0.826f * m.ThighLength; // How far a shin lifts at 80 degrees.
                    float below = pos.Y - hipJoint.Y, ahead = pos.Z - hipJoint.Z;
                    float lap = Math.Clamp((lapTop - 0.03f * vf - below) / (rise + 1.2f * MathF.Max(0f, 0.985f * ahead - 0.826f * below)), 0f, 0.45f) * Math.Clamp((hemLen * vf - 0.02f) / 0.07f, 0f, 1f);
                    float rest = float.Lerp(0.34f, 0.38f, MathF.Abs(sideX)) * vf * vf;
                    float shin = float.Lerp(rest, lap, front), thigh = 1.2f * lap * front;
                    // The shins change over left of the middle and the thighs right of it, so no point needs five bones.
                    float shinLeft = Math.Clamp(sideX / 0.35f, 0f, 1f), thighLeft = Math.Clamp(1f + sideX / 0.35f, 0f, 1f);

                    mb.AddVertex(pos, nrm, new Vector2(u, vf), hipsB, 1f - shin - thigh);
                    var pulls = new List<(int Bone, float Weight)> { (hipsB, 1f - shin - thigh), (lShinB, shin * shinLeft), (rShinB, shin * (1f - shinLeft)), (lThighB, thigh * thighLeft), (rThighB, thigh * (1f - thighLeft)) };
                    pulls.RemoveAll(p => p.Weight <= 0f);
                    for (int k = 0; k < 4; k++)
                    {
                        mb.Bones[^(4 - k)] = (ushort)(k < pulls.Count ? pulls[k].Bone : hipsB);
                        mb.Weights[^(4 - k)] = k < pulls.Count ? pulls[k].Weight : 0f;
                    }
                }
            }
            // The outer cloth places the joints, and the lining follows the same ones so the two never part.
            ring ??= SkirtRing.Add(rig, hipsB, mb, rings, segs, spec.LapCover);
            ring.TakeHipsShare(mb, baseV);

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

        // Smooth across the texture seam only. Keep the fold's sharp edge separate.
        void SmoothWrap(Surface part, int first, int step = 1)
        {
            int last = first + segs * step;
            V sum = part.Normals[first] + part.Normals[last];
            part.Normals[first] = part.Normals[last] = sum.LengthSquared() > 1e-10f ? V.Normalize(sum) : part.Normals[first];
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
        var skirt = outerMb.ToSurface("outfit_skirt", "Outfit", 0xffffff, outerStyle, tex, tw, th, "OPAQUE", twoSided: false, recomputeNormals: true);
        for (int r = 0; r <= rings; r++) SmoothWrap(skirt, r * (segs + 1));
        rig.Parts.Add(skirt);

        if (!string.IsNullOrWhiteSpace(spec.Lining))
        {
            AddSkirtShell(innerMb, -0.0045f, flipWinding: true);
            int rimBase = innerMb.Vertices.Count;
            // Copy the actual cloth edges, including their exact joint weights, so
            // the fold stays closed as either leg moves.
            void AddRimVertex(MeshBuilder cloth, int i, float v)
            {
                innerMb.Vertices.Add(cloth.Vertices[i]);
                innerMb.Normals.Add(-V.UnitY);
                innerMb.Uvs.Add(new Vector2(cloth.Uvs[i].X, v));
                for (int k = i * 4; k < i * 4 + 4; k++)
                {
                    innerMb.Bones.Add(cloth.Bones[k]);
                    innerMb.Weights.Add(cloth.Weights[k]);
                }
            }
            for (int s = 0; s <= segs; s++)
            {
                int hem = rings * (segs + 1) + s;
                AddRimVertex(outerMb, hem, 1f);
                AddRimVertex(innerMb, hem, 0.95f);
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
            var lining = innerMb.ToSurface("outfit_skirt_lining", "Outfit", liningRgb, liningStyle, recomputeNormals: true);
            for (int r = 0; r <= rings; r++) SmoothWrap(lining, r * (segs + 1));
            SmoothWrap(lining, rimBase, 2);
            SmoothWrap(lining, rimBase + 1, 2);
            rig.Parts.Add(lining);
        }

        if (!string.IsNullOrWhiteSpace(spec.BeltColor) || !string.IsNullOrWhiteSpace(spec.Waistband))
        {
            var beltMb = new MeshBuilder();
            var studMb = new MeshBuilder();
            float beltH = 0.028f;
            float beltTilt = asym ? 0.022f : 0f;
            int bSegs = 40;
            var under = FittedBand.Torso(rig, m, topY - 0.010f);
            int bBase = beltMb.Vertices.Count;
            for (int s = 0; s <= bSegs; s++)
            {
                float u = (float)s / bSegs;
                float az = u * MathF.Tau;
                float yCenter = topY - 0.010f + MathF.Sin(az) * beltTilt;
                float rx = topRx + 0.008f;
                float rz = topRz + 0.008f;
                V dir = new(MathF.Sin(az), 0, MathF.Cos(az));
                // Never narrower than what the belt is worn over.
                float Worn(V p)
                {
                    V at = p - new V(0, 0, m.BackSpineZ);
                    return MathF.Sqrt(at.X * at.X / (rx * rx) + at.Z * at.Z / (rz * rz));
                }
                float grow = spec.FittedBelt && under.Found ? MathF.Max(1f, Worn(under.At(az)) + 0.03f) : 1f, growLow = grow;
                if (spec.FittedBelt) foreach (V p in outerMb.Vertices)
                {
                    if (p.Y < yCenter - beltH * 0.5f - 0.012f || MathF.Abs(MathF.IEEERemainder(MathF.Atan2(p.X / rx, (p.Z - m.BackSpineZ) / rz) - az, MathF.Tau)) > 0.14f) continue;
                    growLow = MathF.Max(growLow, Worn(p) + 0.025f);
                    if (p.Y > yCenter) grow = MathF.Max(grow, Worn(p) + 0.025f);
                }
                V pTop = new(dir.X * rx * grow, yCenter + beltH * 0.5f, m.BackSpineZ + dir.Z * rz * grow);
                V pBot = new(dir.X * (rx * growLow + 0.004f), yCenter - beltH * 0.5f, m.BackSpineZ + dir.Z * (rz * growLow + 0.004f));
                beltMb.AddVertex(pTop, dir, new Vector2(u, 0f), hipsB);
                beltMb.AddVertex(pBot, dir, new Vector2(u, 1f), hipsB);

                if (s < bSegs && s % 3 == 0)
                {
                    V sp = spec.FittedBelt ? (pTop + pBot) / 2 + dir * 0.0025f
                        : new(dir.X * (rx + 0.0055f), yCenter, m.BackSpineZ + dir.Z * (rz + 0.0055f));
                    studMb.AddSphere(sp, 0.0046f, 0.0046f, 0.0046f, 6, 8, hipsB);
                }
            }
            for (int s = 0; s < bSegs; s++)
            {
                int i0 = bBase + s * 2;
                beltMb.AddQuad(i0, i0 + 1, i0 + 3, i0 + 2);
            }
            V bucklePos = spec.FittedBelt ? (beltMb.Vertices[bBase] + beltMb.Vertices[bBase + 1]) / 2 + new V(0.012f, 0f, 0.004f)
                : new(0.015f, topY - 0.010f, m.BackSpineZ + topRz + 0.013f);
            studMb.AddBox(bucklePos, new V(0.015f, 0.017f, 0.005f), V.UnitX, V.UnitY, V.UnitZ, hipsB);

            var beltStyle = new MaterialStyle { Roughness = 0.24f, Specular = 0.80f, Clearcoat = 0.72f, ClearcoatRoughness = 0.10f, Rim = 0.42f, ShadowTint = RecipeColor.Scale(beltRgb, 0.45f) };
            rig.Parts.Add(beltMb.ToSurface("outfit_hip_belt", "Outfit", beltRgb, beltStyle, twoSided: true, recomputeNormals: true));

            var studStyle = new MaterialStyle { Roughness = 0.18f, Specular = 1.0f, Metallic = 0.92f, Anisotropy = Math.Clamp(spec.Anisotropy, 0f, 1f), Rim = 0.55f };
            rig.Parts.Add(studMb.ToSurface("outfit_belt_hardware", "Outfit", studRgb, studStyle));
        }
    }

    static void BuildShoes(Rig rig, Surface skin, V[] weldedNormals, bool[] culledTris, ShoesSpec spec, BodyMetrics m, RegionSets sets, FittedShoes? fitted)
    {
        int upperRgb = RecipeColor.Parse(spec.Color, 0x2D1848);
        int soleRgb = RecipeColor.Parse(spec.Sole, 0x1C1428);
        int accentRgb = RecipeColor.Parse(spec.Accent ?? spec.BuckleColor ?? spec.Trim, 0xF0C869);
        int strapRgb = RecipeColor.Parse(spec.StrapColor, upperRgb);

        bool isPlatform = spec.Type.Equals("platform", StringComparison.OrdinalIgnoreCase);
        bool isStraplessStiletto = spec.Type.Equals("stiletto", StringComparison.OrdinalIgnoreCase);

        var upperMb = new MeshBuilder();
        var soleMb = new MeshBuilder();
        var accentMb = new MeshBuilder();
        var shackleBandMb = new MeshBuilder();
        var shackleMetalMb = new MeshBuilder();
        bool isLoafer = spec.Type.Equals("loafer", StringComparison.OrdinalIgnoreCase);
        Surface? fittedUpper = null;
        if (fitted != null)
        {
            fittedUpper = ClipShellByContour(skin, weldedNormals, culledTris, "outfit_shoes", 0.0042f,
                (i, v, n) => v.Y < m.AnkleY + 0.06f, (i, v, n) => fitted.Inside(v), 0.010f,
                (v, n) => new Vector2(v.X, v.Z), upperRgb, new MaterialStyle())?.Surface;
            if (fittedUpper != null) fitted.ShapeToes(fittedUpper);
        }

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
                if (fittedUpper != null)
                {
                    fitted!.AddSole(soleMb, fittedUpper, left, footB, toesB, out V heel);
                    if (!isLoafer)
                        AddCurvedStilettoHeel(spec.AnkleShackles ? accentMb : soleMb, accentMb, heel, yFloor, 0.013f, 0.005f, footB);
                }
                if (spec.AnkleShackles)
                {
                    // Crimson-and-silver cuffed ankle shackles + dangling silver D-ring (Lyra)
                    AddCuffedShackle(shackleBandMb, shackleMetalMb, new V(cx, ankleP.Y + 0.016f, ankleP.Z),
                        V.UnitX, V.UnitZ, V.UnitY, ankleR + 0.0038f, 0.028f, side, footB);
                }
                else if (!isStraplessStiletto && !isLoafer)
                {
                    // Snug slim ankle strap hugging measured ankle radius + delicate gold clasp (Celeste)
                    float strapY = ankleP.Y + 0.014f;
                    var strap = FittedBand.Leg(rig, m, strapY, left);
                    FittedBand.AddStrap(upperMb, FittedBand.Leg(rig, m, strapY + 0.0045f, left), FittedBand.Leg(rig, m, strapY - 0.0045f, left), 0.0012f, 0.0022f, footB);
                    if (strap.Found)
                        accentMb.AddSphere(strap.At(side * 1.4f) + strap.Out(side * 1.4f) * 0.0035f, 0.0048f, 0.0048f, 0.0040f, 6, 8, footB);
                }
            }
        }

        // Cull enclosed lower-foot/toe skin triangles cleanly (leaving ankle & upper heel skin intact into the pump collar!)
        float cullMaxY = m.AnkleY - (isPlatform ? 0.012f : 0.046f);
        int tCount = skin.Indices.Length / 3;
        for (int t = 0; t < tCount; t++)
        {
            int ia = skin.Indices[t * 3], ib = skin.Indices[t * 3 + 1], ic = skin.Indices[t * 3 + 2];
            if (fitted == null && BodyMetrics.BoneWeightSum(skin, ia, sets.Feet) > 0.6f &&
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

        if (fittedUpper != null)
        {
            fittedUpper.Style = upperStyle;
            rig.Parts.Add(fittedUpper);
        }
        if (upperMb.Vertices.Count > 0)
        {
            var straps = upperMb.ToSurface(fittedUpper == null ? "outfit_shoes" : "outfit_shoe_straps", "Outfit", upperRgb, upperStyle, recomputeNormals: true);
            if (fittedUpper != null) CopyNearestSkinWeights(straps, skin);
            rig.Parts.Add(straps);
        }
        rig.Parts.Add(soleMb.ToSurface("outfit_shoes_sole", "Outfit", soleRgb, soleStyle, recomputeNormals: true));
        if (accentMb.Vertices.Count > 0)
            rig.Parts.Add(accentMb.ToSurface("outfit_shoes_accent", "Outfit", accentRgb, metalStyle, recomputeNormals: true));
        if (shackleBandMb.Vertices.Count > 0)
        {
            int shackleRgb = RecipeColor.Parse(spec.ShackleColor, 0xB81D32);
            var shackleBandStyle = new MaterialStyle { Roughness = 0.22f, Specular = 0.85f, Clearcoat = 0.82f, ClearcoatRoughness = 0.08f, Rim = 0.45f, ShadowTint = RecipeColor.Scale(shackleRgb, 0.45f), Outline = true };
            rig.Parts.Add(shackleBandMb.ToSurface("outfit_ankle_shackles", "Outfit", shackleRgb, shackleBandStyle, recomputeNormals: true));
            rig.Parts.Add(shackleMetalMb.ToSurface("outfit_ankle_shackles_metal", "Outfit", accentRgb, metalStyle, recomputeNormals: true));
        }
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
        // Cap front & back 6-vertex hexagonal ends cleanly (zero triangular corner holes!)
        int f0 = baseV, l0 = baseV + segs * 6;
        mb.AddTri(f0 + 0, f0 + 1, f0 + 2);
        mb.AddTri(f0 + 0, f0 + 2, f0 + 3);
        mb.AddTri(f0 + 0, f0 + 3, f0 + 4);
        mb.AddTri(f0 + 0, f0 + 4, f0 + 5);
        mb.AddTri(l0 + 0, l0 + 2, l0 + 1);
        mb.AddTri(l0 + 0, l0 + 3, l0 + 2);
        mb.AddTri(l0 + 0, l0 + 4, l0 + 3);
        mb.AddTri(l0 + 0, l0 + 5, l0 + 4);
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
                if (sideSign > 0) mb.AddQuad(a, d, c, b);
                else mb.AddQuad(a, b, c, d);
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
        int trimRgb = RecipeColor.Parse(spec.Trim, 0xFFF5FA);
        int? cuffRgb = string.IsNullOrWhiteSpace(spec.CuffColor) ? null : RecipeColor.Parse(spec.CuffColor, 0x1C1C26);

        float yTop = spec.OffShoulder ? m.UpperChestY + 0.032f : m.NeckY - 0.008f;
        float yBot = spec.OffShoulder
            ? float.Lerp(m.WaistY + 0.015f, m.ChestY + 0.010f, Math.Clamp(1f - spec.Hem, 0f, 1f))
            : float.Lerp(m.HipsY - 0.08f, m.WaistY, Math.Clamp(1f - spec.Hem, 0f, 1f));
        float armMaxX = m.ArmStartX + (m.WristX - m.ArmStartX) * Math.Clamp(spec.Sleeve, 0.1f, 0.98f);
        float gapHalf = Math.Clamp(spec.Gap, 10f, 130f) * MathF.PI / 180f;

        bool Eligible(int i, V v, V n) => true;
        float JacSdf(int i, V v, V n)
        {
            float armW = BodyMetrics.BoneWeightSum(skin, i, sets.Arms);
            float dSleeve = MathF.Min(armMaxX - MathF.Abs(v.X), (armW - 0.16f) * 0.16f);
            float dY = MathF.Min(yTop - v.Y, v.Y - yBot);
            float ang = MathF.Abs(MathF.Atan2(v.X, v.Z - m.BackSpineZ));
            float dGap = (ang - gapHalf * 0.5f) * 0.12f;
            float dTorso = MathF.Min(dY, dGap);
            return MathF.Max(dTorso, dSleeve);
        }
        Vector2 JacUv(V v, V n) => new(MathF.Abs(MathF.Atan2(v.X, v.Z)) / MathF.PI, Math.Clamp((yTop - v.Y) / MathF.Max(0.18f, yTop - yBot), 0f, 1f));
        var style = new MaterialStyle
        {
            Roughness = 0.52f, Specular = 0.28f, Sheen = 0.30f,
            SheenColor = RecipeColor.Lerp(rgb, 0xFFFFFF, 0.55f),
            Rim = 0.42f, RimColor = RecipeColor.Lerp(rgb, 0xFFFFFF, 0.55f),
            ShadowTint = RecipeColor.Scale(rgb, 0.58f), Outline = true
        };
        float offset = spec.OffShoulder ? 0.0125f : 0.0075f;
        var res = ClipShellByContour(skin, weldedNormals, null, "outfit_jacket", offset, Eligible, JacSdf, 1f, JacUv, rgb, style);
        if (res is { } c)
        {
            if (spec.OffShoulder)
            {
                var s = c.Surface;
                for (int i = 0; i < s.Vertices.Length; i++)
                {
                    if (BodyMetrics.BoneWeightSum(s, i, sets.Arms) < 0.45f) continue;
                    float ax = MathF.Abs(s.Vertices[i].X);
                    float tArm = Math.Clamp((ax - m.ArmStartX) / MathF.Max(0.05f, armMaxX - m.ArmStartX), 0f, 1f);
                    float puff = MathF.Sin(tArm * MathF.PI) * 0.014f * (0.75f + 0.25f * MathF.Sin(tArm * MathF.PI * 2f));
                    s.Vertices[i] += s.Normals[i] * puff;
                }
                VrmLoader.RecomputeWeldedSmoothNormals(s);
            }
            rig.Parts.Add(c.Surface);
        }

        if (cuffRgb is { } cRgb)
        {
            float cuffW = 0.036f;
            var cuffStyle = new MaterialStyle
            {
                Roughness = 0.62f, Specular = 0.16f, Rim = 0.32f,
                RimColor = RecipeColor.Lerp(cRgb, trimRgb, 0.45f),
                ShadowTint = RecipeColor.Scale(cRgb, 0.55f), Outline = true
            };
            var cuffSurf = LiftSkinBand(
                skin, "outfit_jacket_cuffs", "Outfit", offset * 0.85f,
                (i, v, n) => BodyMetrics.BoneWeightSum(skin, i, sets.Arms) > 0.45f && MathF.Abs(v.X) >= armMaxX - cuffW - 0.04f,
                (i, v, n) => MathF.Min(armMaxX + 0.004f - MathF.Abs(v.X), MathF.Abs(v.X) - (armMaxX - cuffW)),
                cRgb, cuffStyle);
            if (cuffSurf != null) rig.Parts.Add(cuffSurf);
        }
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

    static (int[] pixels, int w, int h) BuildBodysuitTexture(int w, int h, int mainRgb, int trimRgb, int accentRgb, int? bustPanelRgb = null, bool hasTrimPiping = true, int? bellyPanelRgb = null, int skinBaseRgb = 0xFFE4D8)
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

                if (bustPanelRgb is { } panelRgb)
                {
                    // Sculpted crimson paneled bustier cups + central chevron dart on front upper bust (Lyra)
                    float cupU = (u - 0.19f) / 0.145f;
                    float cupV = (v - 0.175f) / 0.145f;
                    float cupDist = cupU * cupU + cupV * cupV;
                    if (cupDist < 0.88f && u > 0.032f && v > 0.025f)
                    {
                        float rib = 0.90f + 0.14f * MathF.Cos(cupU * MathF.PI * 0.8f);
                        c = RecipeColor.Scale(panelRgb, rib);
                    }
                    else if (cupDist < 1.04f && u > 0.025f && v > 0.018f)
                    {
                        c = darkSeam;
                    }
                }

                // Translucent smoky-tinted sheer abdomen panel tapering toward crotch with trim piping (Momo Violetta)
                if (bellyPanelRgb is { } sheerRgb && v > 0.50f && v < 0.93f)
                {
                    float vt = (v - 0.50f) / 0.43f;
                    float halfU = float.Lerp(0.24f, 0.055f, MathF.Pow(vt, 1.35f));
                    if (u < halfU)
                    {
                        float edgeFade = Math.Clamp((halfU - u) / 0.035f, 0f, 1f);
                        int sheerTone = RecipeColor.Lerp(skinBaseRgb, sheerRgb, 0.56f);
                        float nd = MathF.Sqrt((u / 0.018f) * (u / 0.018f) + ((v - 0.68f) / 0.024f) * ((v - 0.68f) / 0.024f));
                        if (nd < 1f) sheerTone = RecipeColor.Lerp(sheerTone, RecipeColor.Scale(sheerTone, 0.72f), (1f - nd) * 0.65f);
                        c = RecipeColor.Lerp(darkSeam, sheerTone, edgeFade);
                    }
                    else if (u < halfU + 0.018f)
                    {
                        c = trimRgb;
                    }
                }

                if (seamL < 0.008f || seamR < 0.007f || backSeam < 0.007f)
                    c = RecipeColor.Lerp(c, darkSeam, 0.72f);
                if (MathF.Abs(seamL - 0.012f) < 0.004f)
                    c = RecipeColor.Lerp(c, highlight, 0.32f);
                // Crisp sweetheart piping along upper edge (Celeste / Momo / Nesemine)
                if (hasTrimPiping)
                {
                    if (v < 0.042f)
                        c = RecipeColor.Lerp(trimRgb, highlight, 0.22f);
                    else if (v < 0.056f)
                        c = darkSeam;
                }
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

    // ---- Phase 3 Sculpted Garment Details (Nyx & Lyra) ----

    static void BuildScallopedBustTrim(Rig rig, Surface suit, Surface skin, BodyMetrics m, float bustTop, int laceRgb, int uChestBone, int chestBone)
    {
        var mb = new MeshBuilder();
        int segs = 48;
        const int rings = 4;
        int baseV = mb.Vertices.Count;
        float spanX = MathF.Min(0.112f, m.ArmStartX * 0.68f);

        // Trace the EXACT upper front sweetheart rim of the lifted glossy bodysuit (maximum Y per X column on front bust)
        // so the white scalloped lace hugs the top neckline edge seamlessly (ZERO mid-bust drop, ZERO flat shelf!).
        var basePts = new V[segs + 1];
        var baseNrms = new V[segs + 1];
        for (int s = 0; s <= segs; s++)
        {
            float u = (float)s / segs;
            float x = float.Lerp(-spanX, spanX, u);
            float xAbs = MathF.Abs(x);
            float bestY = -10f;
            V bestP = new(x, bustTop - 0.015f, m.BustFrontZ);
            V bestN = V.UnitZ;
            for (int i = 0; i < suit.Vertices.Length; i++)
            {
                V v = suit.Vertices[i];
                if (v.Z < m.BackSpineZ + 0.025f) continue;
                if (MathF.Abs(v.X - x) > 0.014f) continue;
                if (v.Y > bestY)
                {
                    bestY = v.Y;
                    bestP = v;
                    bestN = suit.Normals[i];
                }
            }
            if (bestN.LengthSquared() < 1e-6f) bestN = V.UnitZ;
            else bestN = V.Normalize(bestN);
            basePts[s] = bestP + bestN * 0.0018f - new V(0f, 0.004f, 0f);
            baseNrms[s] = bestN;
        }
        // 2 passes of 3-tap smoothing for a silky sweetheart curve
        for (int pass = 0; pass < 2; pass++)
            for (int s = 1; s < segs; s++)
                basePts[s] = (basePts[s - 1] + basePts[s] * 2f + basePts[s + 1]) * 0.25f;

        for (int r = 0; r <= rings; r++)
        {
            float vf = (float)r / rings; // 0 = tucked cleanly onto top black neckline, 1 = curved scalloped lace crest
            for (int s = 0; s <= segs; s++)
            {
                float u = (float)s / segs;
                V bp = basePts[s];
                V bn = baseNrms[s];
                V upDir = V.Normalize(V.UnitY - bn * (V.Dot(V.UnitY, bn) * 0.35f));
                float scallop = MathF.Abs(MathF.Sin(u * 14f * MathF.PI));
                float pleat = MathF.Sin(u * 28f * MathF.PI);
                float frillH = (0.013f + 0.0075f * scallop) * vf;
                V pos = bp + upDir * frillH + bn * (0.0020f * vf + 0.0024f * pleat * vf * vf);
                mb.AddVertex(pos, bn, new Vector2(u, vf), uChestBone, 0.75f, chestBone, 0.25f);
            }
        }
        int stride = segs + 1;
        for (int r = 0; r < rings; r++)
            for (int s = 0; s < segs; s++)
            {
                int a = baseV + r * stride + s, b = a + stride;
                mb.AddQuad(a, a + 1, b + 1, b);
            }

        var style = new MaterialStyle
        {
            Roughness = 0.54f,
            Specular = 0.22f,
            Sheen = 0.62f,
            SheenColor = 0xFFFFFF,
            Rim = 0.48f,
            ShadowTint = RecipeColor.Scale(laceRgb, 0.74f),
            Outline = true
        };
        var surf = mb.ToSurface("outfit_bodysuit_lace", "Outfit", laceRgb, style, twoSided: true, recomputeNormals: true);
        CopyNearestSkinWeights(surf, suit);
        rig.Parts.Add(surf);
    }

    static void BuildSideHipLacing(Rig rig, Surface suit, Surface skin, BodyMetrics m, int laceRgb, int grommetRgb)
    {
        var laceMb = new MeshBuilder();
        var gromMb = new MeshBuilder();
        int hipsB = m.BoneIdx("hips");

        float yTop = m.WaistY - 0.012f;
        float yBot = m.HipsY - 0.022f;
        int pairs = 6;

        // Helper: project a curved cord from pA to pB in 5 sub-segments strictly onto the lifted bodysuit surface (+2.2mm)!
        void AddConformalCord(V pA, V pB, float rad)
        {
            const int sub = 5;
            var pts = new V[sub + 1];
            for (int k = 0; k <= sub; k++)
            {
                float t = (float)k / sub;
                V raw = V.Lerp(pA, pB, t);
                var hit = ProjectOntoSurface(suit, raw);
                pts[k] = hit.Point + hit.Normal * 0.0024f;
            }
            for (int k = 0; k < sub; k++)
                AddTubeSegment(laceMb, pts[k], pts[k + 1], rad, 6, hipsB, hipsB);
        }

        for (int side = -1; side <= 1; side += 2)
        {
            var frontPts = new V[pairs];
            var backPts = new V[pairs];
            for (int i = 0; i < pairs; i++)
            {
                float f = (float)i / (pairs - 1);
                float y = float.Lerp(yTop, yBot, f);
                // Query well outside side hip at front (+15mm Z) and back (-15mm Z), then project EXACTLY onto lifted bodysuit triangles!
                var hFront = ProjectOntoSurface(suit, new V(side * 0.24f, y, m.BackSpineZ + 0.024f));
                var hBack = ProjectOntoSurface(suit, new V(side * 0.24f, y, m.BackSpineZ - 0.010f));
                if (m.Finished)
                {
                    // On a curved side the nearest point is always the same ridge, higher or lower. Stay at this height
                    // and start close by, so the two rows keep their distance.
                    var ridge = ProjectOntoSurface(suit, new V(side * 0.24f, y, m.BackSpineZ + 0.007f), sliceY: true).Point;
                    hFront = ProjectOntoSurface(suit, new V(ridge.X + side * .004f, y, ridge.Z + .017f), sliceY: true);
                    hBack = ProjectOntoSurface(suit, new V(ridge.X + side * .004f, y, ridge.Z - .017f), sliceY: true);
                }
                frontPts[i] = hFront.Point + hFront.Normal * 0.0022f;
                backPts[i] = hBack.Point + hBack.Normal * 0.0022f;

                gromMb.AddSphere(frontPts[i], 0.0028f, 0.0028f, 0.0028f, 6, 8, hipsB);
                gromMb.AddSphere(backPts[i], 0.0028f, 0.0028f, 0.0028f, 6, 8, hipsB);
            }

            // Conformal surface-projected cyan X-lacing cords hugging the curved glossy black hip with 0.0mm air gap!
            for (int i = 0; i < pairs - 1; i++)
            {
                AddConformalCord(frontPts[i], backPts[i + 1], 0.0022f);
                AddConformalCord(backPts[i], frontPts[i + 1], 0.0022f);
            }
            AddConformalCord(frontPts[0], backPts[0], 0.0022f);

            // Dainty bottom cyan knot sitting flush on the lower hip side (no long sticking-out stray wires!)
            var hTie = ProjectOntoSurface(suit, (frontPts[^1] + backPts[^1]) * 0.5f + new V(side * 0.02f, -0.006f, 0f));
            V tieCenter = hTie.Point + hTie.Normal * 0.0032f;
            laceMb.AddSphere(tieCenter, 0.0044f, 0.0038f, 0.0048f, 6, 8, hipsB);
            AddConformalCord(tieCenter, tieCenter + new V(0f, -0.028f, 0.010f), 0.0019f);
            AddConformalCord(tieCenter, tieCenter + new V(0f, -0.030f, -0.010f), 0.0019f);
        }

        var laceStyle = new MaterialStyle { Roughness = 0.34f, Specular = 0.55f, Sheen = 0.45f, SheenColor = 0xD8F4FF, Rim = 0.52f, ShadowTint = RecipeColor.Scale(laceRgb, 0.52f), Outline = true };
        var gromStyle = new MaterialStyle { Roughness = 0.18f, Specular = 1.0f, Metallic = 0.90f, Rim = 0.50f };
        var laceSurf = laceMb.ToSurface("outfit_bodysuit_lacing", "Outfit", laceRgb, laceStyle, recomputeNormals: true);
        var gromSurf = gromMb.ToSurface("outfit_bodysuit_grommets", "Outfit", grommetRgb, gromStyle);
        CopyNearestSkinWeights(laceSurf, suit);
        CopyNearestSkinWeights(gromSurf, suit);
        rig.Parts.Add(laceSurf);
        rig.Parts.Add(gromSurf);
    }

    /// <summary>The outermost skin met on the way from a middle point toward another.</summary>
    static SurfaceHit OuterSurface(Surface mesh, V middle, V toward, float maxDistance = .15f)
    {
        V dir = V.Normalize(toward - middle);
        float best = 0;
        V normal = dir;
        for (int i = 0; i < mesh.Indices.Length; i += 3)
        {
            int ia = mesh.Indices[i], ib = mesh.Indices[i + 1], ic = mesh.Indices[i + 2];
            V a = mesh.Vertices[ia], ab = mesh.Vertices[ib] - a, ac = mesh.Vertices[ic] - a, h = V.Cross(dir, ac);
            float det = V.Dot(ab, h);
            if (MathF.Abs(det) < 1e-12f) continue;
            V s = middle - a, q = V.Cross(s, ab);
            float u = V.Dot(s, h) / det, v = V.Dot(dir, q) / det, t = V.Dot(ac, q) / det;
            if (u < 0 || v < 0 || u + v > 1 || t <= best || t > maxDistance) continue;
            best = t;
            normal = V.Normalize(mesh.Normals[ia] * (1 - u - v) + mesh.Normals[ib] * u + mesh.Normals[ic] * v);
        }
        return best > 0 ? new SurfaceHit(middle + dir * best, normal, 0) : ProjectOntoSurface(mesh, toward);
    }

    static void BuildTacticalHarness(Rig rig, Surface suit, Surface skin, V[] weldedNormals, BodyMetrics m, BodysuitSpec spec, RegionSets sets, float bustTop)
    {
        int strapRgb = RecipeColor.Parse(spec.HarnessColor, 0x161720);
        int metalRgb = RecipeColor.Parse(spec.HarnessMetalColor, 0xDCE4EE);
        var strapMb = new MeshBuilder();
        var metalMb = new MeshBuilder();

        int uChest = m.BoneIdx("upperChest");
        int chest = m.BoneIdx("chest");
        int spine = m.BoneIdx("spine");
        int hips = m.BoneIdx("hips");

        // Helper: project a strap curve tightly onto target surface (+offset) so straps NEVER hover in mid-air!
        void AddSurfaceStrap(Surface targetSurf, V[] guidePts, float width, float thick, float surfOffset, int bStart, int bEnd, V? over = null)
        {
            int segs = over == null ? 14 : 32;
            var pts = new V[segs + 1];
            var nrms = new V[segs + 1];
            for (int i = 0; i <= segs; i++)
            {
                float t = (float)i / segs;
                float f = t * (guidePts.Length - 1);
                int idx = Math.Min(guidePts.Length - 2, (int)MathF.Floor(f));
                V raw = V.Lerp(guidePts[idx], guidePts[idx + 1], f - idx);
                var hit = over is { } middle ? OuterSurface(targetSurf, middle with { X = raw.X }, raw) : ProjectOntoSurface(targetSurf, raw);
                pts[i] = hit.Point + hit.Normal * surfOffset;
                // A strap over the shoulder starts on its ring, which stands off the skin.
                if (over != null) pts[i] = V.Lerp(raw, pts[i], Math.Clamp(i / 4f, 0f, 1f));
                nrms[i] = hit.Normal;
            }
            for (int i = 1; i < segs; i++)
                pts[i] = (pts[i - 1] + pts[i] * 2f + pts[i + 1]) * 0.25f;

            int baseV = strapMb.Vertices.Count;
            for (int i = 0; i <= segs; i++)
            {
                float t = (float)i / segs;
                V p = pts[i];
                V tang = i == 0 ? pts[1] - pts[0] : i == segs ? pts[segs] - pts[segs - 1] : pts[i + 1] - pts[i - 1];
                tang = tang.LengthSquared() > 1e-8f ? V.Normalize(tang) : V.UnitY;
                V fwd = nrms[i] - tang * V.Dot(nrms[i], tang);
                fwd = fwd.LengthSquared() > 1e-6f ? V.Normalize(fwd) : V.UnitZ;
                V right = V.Normalize(V.Cross(fwd, tang));
                float hw = width * 0.5f, ht = thick * 0.5f;
                strapMb.AddVertex(p - right * hw + fwd * ht, fwd, new Vector2(0, t), bStart, 1f - t, bEnd, t);
                strapMb.AddVertex(p + right * hw + fwd * ht, fwd, new Vector2(1, t), bStart, 1f - t, bEnd, t);
                strapMb.AddVertex(p + right * hw - fwd * ht, -fwd, new Vector2(1, t), bStart, 1f - t, bEnd, t);
                strapMb.AddVertex(p - right * hw - fwd * ht, -fwd, new Vector2(0, t), bStart, 1f - t, bEnd, t);
            }
            for (int i = 0; i < segs; i++)
            {
                int r0 = baseV + i * 4, r1 = r0 + 4;
                for (int j = 0; j < 4; j++)
                {
                    int jn = (j + 1) % 4;
                    strapMb.AddQuad(r0 + j, r1 + j, r1 + jn, r0 + jn);
                }
            }
        }

        // Helper: add a sleek flat metallic rectangular frame buckle strictly oriented tangent to (tang, outNrm)!
        void AddSurfaceBuckle(V center, V tang, V outNrm, float halfW, float halfL, float thick, int bone)
        {
            V tAxis = V.Normalize(tang - outNrm * V.Dot(tang, outNrm));
            V rAxis = V.Normalize(V.Cross(outNrm, tAxis));
            float bar = 0.0022f;
            metalMb.AddBox(center - rAxis * (halfW - bar * 0.5f), new V(bar, halfL, thick), rAxis, tAxis, outNrm, bone);
            metalMb.AddBox(center + rAxis * (halfW - bar * 0.5f), new V(bar, halfL, thick), rAxis, tAxis, outNrm, bone);
            metalMb.AddBox(center + tAxis * (halfL - bar * 0.5f), new V(halfW, bar, thick), rAxis, tAxis, outNrm, bone);
            metalMb.AddBox(center - tAxis * (halfL - bar * 0.5f), new V(halfW, bar, thick), rAxis, tAxis, outNrm, bone);
        }

        // 1) Center Sternum Silver O-Ring + Surface-Conformal Collarbone & Under-Bust Harness Straps
        float ringY = MathF.Max(m.BustPeakY + 0.022f, m.UpperChestY + 0.044f);
        var sternumHit = ProjectOntoSurface(skin, new V(0f, ringY, m.BustFrontZ + 0.04f));
        V sternumN = V.Normalize(new V(0f, sternumHit.Normal.Y, MathF.Max(0.4f, sternumHit.Normal.Z)));
        V sternumRing = new V(0f, sternumHit.Point.Y, sternumHit.Point.Z) + sternumN * 0.0065f;
        V sUp = V.Normalize(V.UnitY - sternumN * V.Dot(V.UnitY, sternumN));
        V sRight = V.UnitX;
        metalMb.AddTorus(sternumRing, sRight, sUp, 0.013f, 0.0030f, 20, 8, uChest);

        for (int side = -1; side <= 1; side += 2)
        {
            // Upper collarbone halter strap projected cleanly onto skin_body over collarbone to upper back!
            float shX = side * (m.ArmStartX * 0.66f);
            V p0 = sternumRing + sRight * (side * 0.011f) + sUp * 0.008f;
            V p1 = new(shX * 0.80f, float.Lerp(ringY, m.NeckY, 0.55f), m.BustFrontZ + 0.02f);
            // Measured outward from the middle of the shoulder, so the strap goes over it and down
            // the back into the suit. The nearest skin to a point inside would jump front to back.
            V middle = new(0, m.UpperChestY + 0.030f, m.BackSpineZ + 0.010f);
            V p2 = new(shX, middle.Y + 0.20f, middle.Z + 0.03f);
            V p3 = new(side * 0.060f, middle.Y + 0.08f, middle.Z - 0.20f);
            V p4 = new(side * 0.046f, m.UpperChestY - 0.004f, middle.Z - 0.20f);
            AddSurfaceStrap(skin, [p0, p1, p2, p3, p4], 0.012f, 0.0034f, 0.0040f, uChest, chest, middle);

            // Sleek surface-tangent silver adjuster buckle flush on collarbone strap (NO horizontal sticking-up tab!)
            V bAt = V.Lerp(p0, p1, 0.56f);
            var bHit = OuterSurface(skin, middle with { X = bAt.X }, bAt);
            V bTang = V.Normalize(p1 - p0);
            AddSurfaceBuckle(bHit.Point + bHit.Normal * 0.0056f, bTang, bHit.Normal, 0.0085f, 0.0060f, 0.0022f, uChest);

            // Lower diagonal under-bust strap projected cleanly onto bodysuit surface
            V u0 = sternumRing + sRight * (side * 0.010f) - sUp * 0.009f;
            V u1 = new(side * 0.068f, m.ChestY - 0.010f, m.BustFrontZ + 0.03f);
            V u2 = new(side * 0.16f, m.WaistY + 0.040f, m.BackSpineZ + 0.01f);
            V u3 = new(side * 0.040f, m.WaistY + 0.032f, m.BackSpineZ - 0.11f);
            AddSurfaceStrap(suit, [u0, u1, u2, u3], 0.011f, 0.0032f, 0.0028f, uChest, chest);
        }

        // 2) Double Waist & High-Hip Leather Belts lifted DIRECTLY from skin_body via ClipShellByContour (0.0mm air gap!)
        var strapStyle = new MaterialStyle
        {
            Roughness = 0.16f,
            Specular = 0.96f,
            Clearcoat = 0.88f,
            ClearcoatRoughness = 0.06f,
            Rim = 0.45f,
            ShadowTint = RecipeColor.Scale(strapRgb, 0.45f),
            Outline = true
        };
        float[] beltYs = [m.WaistY + 0.006f, m.HipsY + 0.016f];
        float[] beltHalfHs = [0.009f, 0.011f];
        int[] beltBones = [spine, hips];
        for (int b = 0; b < beltYs.Length; b++)
        {
            float by = beltYs[b];
            float bh = beltHalfHs[b];
            int bBone = beltBones[b];
            var beltClip = ClipShellByContour(
                skin, weldedNormals, culledTris: null, $"outfit_harness_belt_{b}", 0.0062f,
                (i, v, n) => BodyMetrics.BoneWeightSum(skin, i, sets.Arms) < 0.20f && MathF.Abs(v.Y - by) < bh + 0.035f,
                (i, v, n) => bh - MathF.Abs(v.Y - by),
                cullMargin: 1f,
                (v, n) => new Vector2(MathF.Abs(MathF.Atan2(v.X, v.Z - m.BackSpineZ)) / MathF.PI, (v.Y - (by - bh)) / (2f * bh)),
                strapRgb, strapStyle, addHemRim: true);
            if (beltClip is { } bc)
            {
                rig.Parts.Add(bc.Surface);

                // Front silver rectangular harness buckle sitting flush on lifted belt surface!
                var fHit = ProjectOntoSurface(bc.Surface, new V(0f, by, m.BustFrontZ + 0.08f));
                AddSurfaceBuckle(fHit.Point + fHit.Normal * 0.0025f, V.UnitX, fHit.Normal, bh * 1.18f, 0.013f, 0.0026f, bBone);

                // Side silver O-rings on lower hip belt projected flush onto outer-hip lifted belt surface (ZERO floating O-rings!)
                if (b == 1)
                {
                    for (int side = -1; side <= 1; side += 2)
                    {
                        var sHit = ProjectOntoSurface(bc.Surface, new V(side * 0.25f, by, m.BackSpineZ + 0.012f));
                        V rUp = V.Normalize(V.UnitY - sHit.Normal * V.Dot(V.UnitY, sHit.Normal));
                        V rFwd = V.Normalize(V.Cross(rUp, sHit.Normal));
                        metalMb.AddTorus(sHit.Point + sHit.Normal * 0.0026f, rFwd, rUp, 0.0115f, 0.0026f, 18, 6, hips);
                    }
                }
            }
        }

        // 3) Diagonal Front Hip-to-Thigh Suspender Straps anchored cleanly onto dark stocking welt (below white ruffle!)
        float thighTopY = float.Lerp(m.AnkleY, m.HipsY - 0.04f, 0.72f);
        for (int side = -1; side <= 1; side += 2)
        {
            int legB = m.BoneIdx(side > 0 ? "leftUpperLeg" : "rightUpperLeg");
            V hipP = m.Bone(side > 0 ? "leftUpperLeg" : "rightUpperLeg");
            V s0 = new(side * 0.058f, beltYs[1], m.BustFrontZ + 0.04f);
            float lx = hipP.X + side * 0.008f;
            V s3 = new(lx, thighTopY - 0.014f, hipP.Z + m.ThighRadius + 0.03f);
            V s1 = V.Lerp(s0, s3, 0.35f);
            V s2 = V.Lerp(s0, s3, 0.70f);
            AddSurfaceStrap(skin, [s0, s1, s2, s3], 0.010f, 0.0030f, 0.0050f, hips, legB);

            // Small silver suspender clip anchored cleanly onto the dark stocking welt band!
            var cHit = ProjectOntoSurface(skin, s3);
            AddSurfaceBuckle(cHit.Point + cHit.Normal * 0.0062f, V.UnitY, cHit.Normal, 0.0068f, 0.0082f, 0.0022f, legB);
        }

        // 4) Upper-Arm Bicep Leather Harness Bands lifted DIRECTLY from skin_body via ClipShellByContour (0.0mm air gap!)
        float armLen = MathF.Max(0.15f, m.WristX - m.ArmStartX);
        float bicepX = m.ArmStartX + armLen * 0.25f;
        var armClip = ClipShellByContour(
            skin, weldedNormals, culledTris: null, "outfit_harness_arms", 0.0044f,
            (i, v, n) => BodyMetrics.BoneWeightSum(skin, i, sets.Arms) >= 0.72f && MathF.Abs(MathF.Abs(v.X) - bicepX) < 0.040f,
            (i, v, n) => 0.010f - MathF.Abs(MathF.Abs(v.X) - bicepX),
            cullMargin: 1f,
            (v, n) => new Vector2(MathF.Atan2(v.Y - m.ArmY, v.Z) / MathF.Tau + 0.5f, (MathF.Abs(v.X) - (bicepX - 0.010f)) / 0.020f),
            strapRgb, strapStyle, addHemRim: true);
        if (armClip is { } ac)
        {
            FixCylindricalUvSeam(ac.Surface);
            rig.Parts.Add(ac.Surface);
            for (int side = -1; side <= 1; side += 2)
            {
                int uArmB = m.BoneIdx(side > 0 ? "leftUpperArm" : "rightUpperArm");
                V armP = m.Bone(side > 0 ? "leftUpperArm" : "rightUpperArm");
                var aHit = ProjectOntoSurface(ac.Surface, new V(side * bicepX, armP.Y, armP.Z + 0.08f));
                AddSurfaceBuckle(aHit.Point + aHit.Normal * 0.0024f, V.UnitX, aHit.Normal, 0.0095f, 0.0090f, 0.0022f, uArmB);
            }
        }

        var metalStyle = new MaterialStyle
        {
            Roughness = 0.16f,
            Specular = 1.0f,
            Metallic = 0.95f,
            Anisotropy = 0.78f,
            Rim = 0.58f,
            Outline = true
        };
        var strapSurf = strapMb.ToSurface("outfit_harness", "Outfit", strapRgb, strapStyle, recomputeNormals: true);
        var metalSurf = metalMb.ToSurface("outfit_harness_metal", "Outfit", metalRgb, metalStyle);
        CopyNearestSkinWeights(strapSurf, skin);
        CopyNearestSkinWeights(metalSurf, skin);
        rig.Parts.Add(strapSurf);
        rig.Parts.Add(metalSurf);
    }

    static void BuildWristShackles(Rig rig, Surface skin, BodyMetrics m, GlovesSpec spec)
    {
        int bandRgb = RecipeColor.Parse(spec.ShackleColor, 0xB81D32);
        int metalRgb = RecipeColor.Parse(spec.ShackleMetalColor, 0xDCE4EE);
        var bandMb = new MeshBuilder();
        var metalMb = new MeshBuilder();
        float xPos = m.WristX - 0.022f;

        for (int side = -1; side <= 1; side += 2)
        {
            int armB = m.BoneIdx(side > 0 ? "leftLowerArm" : "rightLowerArm");
            var (cy, cz, avgR) = MeasureArmBoundary(null, skin, side, xPos, m.ArmY,
                m.Bone(side > 0 ? "leftLowerArm" : "rightLowerArm").Z, 0.023f);
            float r = Math.Clamp(avgR, 0.018f, 0.032f) + 0.0042f;
            AddCuffedShackle(bandMb, metalMb, new V(side * xPos, cy, cz),
                V.UnitY, V.UnitZ, V.UnitX, r, 0.026f, side, armB);
        }

        var bandStyle = new MaterialStyle { Roughness = 0.22f, Specular = 0.85f, Clearcoat = 0.82f, ClearcoatRoughness = 0.08f, Rim = 0.45f, ShadowTint = RecipeColor.Scale(bandRgb, 0.45f), Outline = true };
        var metalStyle = new MaterialStyle { Roughness = 0.16f, Specular = 1.0f, Metallic = 0.95f, Anisotropy = 0.80f, Rim = 0.58f, Outline = true };
        rig.Parts.Add(bandMb.ToSurface("outfit_wrist_shackles", "Outfit", bandRgb, bandStyle, recomputeNormals: true));
        rig.Parts.Add(metalMb.ToSurface("outfit_wrist_shackles_metal", "Outfit", metalRgb, metalStyle, recomputeNormals: true));
    }

    static void AddCuffedShackle(MeshBuilder bandMb, MeshBuilder metalMb, V center, V radA, V radB, V axis, float radius, float width, int sideSign, int bone)
    {
        // Wide crimson cuff cylinder aligned along `axis`
        const int segs = 24;
        float hw = width * 0.5f;
        float thick = 0.0052f;
        int baseV = bandMb.Vertices.Count;
        for (int i = 0; i <= segs; i++)
        {
            float u = (float)i / segs;
            float a = u * MathF.Tau;
            V rDir = radA * MathF.Cos(a) + radB * MathF.Sin(a);
            V p0 = center - axis * hw + rDir * (radius + thick);
            V p1 = center + axis * hw + rDir * (radius + thick);
            bandMb.AddVertex(p0, rDir, new Vector2(u, 0), bone);
            bandMb.AddVertex(p1, rDir, new Vector2(u, 1), bone);
        }
        bool flip = V.Dot(V.Cross(axis, radB), radA) < 0f;
        for (int i = 0; i < segs; i++)
        {
            int k = baseV + i * 2;
            if (flip) bandMb.AddQuad(k, k + 2, k + 3, k + 1);
            else bandMb.AddQuad(k, k + 1, k + 3, k + 2);
        }

        // Gleaming silver top & bottom bevel rims + side hinge bolts + dangling D-ring!
        metalMb.AddTorus(center - axis * (hw + 0.001f), radA, radB, radius + thick * 0.7f, 0.0036f, 24, 8, bone);
        metalMb.AddTorus(center + axis * (hw + 0.001f), radA, radB, radius + thick * 0.7f, 0.0036f, 24, 8, bone);
        // Side clasp mount & hanging silver ring
        V mountDir = V.Normalize(radA * sideSign + radB * 0.25f);
        V mountPos = center + mountDir * (radius + thick + 0.003f);
        metalMb.AddSphere(mountPos, 0.0046f, 0.0046f, 0.0046f, 6, 8, bone);
        metalMb.AddTorus(mountPos + new V(0f, -0.011f, 0f) + mountDir * 0.004f, V.UnitX, V.UnitY, 0.010f, 0.0024f, 18, 6, bone);
    }

    static void AddFlaredWristCuff(MeshBuilder mb, V center, float sideSign, float radius, float length, float flareAdd, int bone)
    {
        const int rings = 5, segs = 28;
        int baseV = mb.Vertices.Count;
        for (int r = 0; r <= rings; r++)
        {
            float vf = (float)r / rings; // 0 = snug wrist seam, 1 = flared outer forearm cuff opening
            float xOff = -sideSign * vf * length;
            float rad = radius + flareAdd * MathF.Pow(vf, 1.25f);
            for (int s = 0; s <= segs; s++)
            {
                float u = (float)s / segs;
                float a = u * MathF.Tau;
                V radial = new(0f, MathF.Cos(a), MathF.Sin(a));
                // Subtle crisp cuff turn-back flare lip at vf == 1
                V pos = center + new V(xOff, radial.Y * rad, radial.Z * rad);
                mb.AddVertex(pos, radial, new Vector2(u, vf), bone);
            }
        }
        int stride = segs + 1;
        for (int r = 0; r < rings; r++)
            for (int s = 0; s < segs; s++)
            {
                int a = baseV + r * stride + s, b = a + stride;
                if (sideSign > 0) mb.AddQuad(a, a + 1, b + 1, b);
                else mb.AddQuad(a, b, b + 1, a + 1);
            }
    }

    static void AddThighRuffledLaceRing(MeshBuilder mb, V center, float radius, float height, int scallops, int bone)
    {
        const int rings = 4;
        int segs = scallops * 4;
        int baseV = mb.Vertices.Count;
        for (int r = 0; r <= rings; r++)
        {
            float vf = (float)r / rings; // 0 = lower attached edge on fishnet welt, 1 = upper scalloped frill edge
            for (int s = 0; s <= segs; s++)
            {
                float u = (float)s / segs;
                float a = u * MathF.Tau;
                float wave = MathF.Abs(MathF.Sin(u * scallops * MathF.PI));
                float pleat = MathF.Sin(u * scallops * MathF.Tau);
                float y = center.Y + (vf - 0.35f) * height + 0.0045f * wave * vf;
                float rad = radius + (0.0065f + 0.0035f * pleat) * vf * vf;
                V radial = new(MathF.Sin(a), 0f, MathF.Cos(a));
                mb.AddVertex(new V(center.X + radial.X * rad, y, center.Z + radial.Z * rad), radial, new Vector2(u, vf), bone);
            }
        }
        int stride = segs + 1;
        for (int r = 0; r < rings; r++)
            for (int s = 0; s < segs; s++)
            {
                int a = baseV + r * stride + s, b = a + stride;
                mb.AddQuad(a, a + 1, b + 1, b);
            }
    }

    static void AddContouredTorsoBelt(MeshBuilder mb, Surface skin, BodyMetrics m, float yCenter, float height, float thick, int segs, int bone)
    {
        // Sample raw 360-degree contour then apply 3-tap circular smoothing so back-hip belt hugs curves seamlessly!
        var raw = new V[segs];
        for (int s = 0; s < segs; s++)
            raw[s] = SampleTorsoContour(skin, m, (float)s / segs * MathF.Tau, yCenter);
        var smooth = new V[segs];
        for (int s = 0; s < segs; s++)
            smooth[s] = (raw[(s + segs - 1) % segs] + raw[s] * 2f + raw[(s + 1) % segs]) * 0.25f;

        int baseV = mb.Vertices.Count;
        float hh = height * 0.5f;
        for (int s = 0; s <= segs; s++)
        {
            float u = (float)s / segs;
            float az = u * MathF.Tau;
            V pSurf = smooth[s % segs];
            V outDir = V.Normalize(new V(MathF.Sin(az), 0f, MathF.Cos(az)));
            V pOutTop = pSurf + outDir * thick + new V(0f, hh, 0f);
            V pOutBot = pSurf + outDir * thick - new V(0f, hh, 0f);
            V pInTop = pSurf + outDir * 0.0015f + new V(0f, hh, 0f);
            V pInBot = pSurf + outDir * 0.0015f - new V(0f, hh, 0f);
            mb.AddVertex(pOutTop, outDir, new Vector2(u, 0), bone);
            mb.AddVertex(pOutBot, outDir, new Vector2(u, 1), bone);
            mb.AddVertex(pInTop, V.UnitY, new Vector2(u, 0), bone);
            mb.AddVertex(pInBot, -V.UnitY, new Vector2(u, 1), bone);
        }
        for (int s = 0; s < segs; s++)
        {
            int a = baseV + s * 4, b = a + 4;
            mb.AddQuad(a, a + 1, b + 1, b);
            mb.AddQuad(a, b, b + 2, a + 2);
            mb.AddQuad(a + 1, a + 3, b + 3, b + 1);
        }
    }

    static void AddArmBand(MeshBuilder mb, V center, float radius, float width, float thick, int segs, int bone)
    {
        int baseV = mb.Vertices.Count;
        float hw = width * 0.5f;
        for (int i = 0; i <= segs; i++)
        {
            float u = (float)i / segs;
            float a = u * MathF.Tau;
            V radial = new(0f, MathF.Cos(a), MathF.Sin(a));
            mb.AddVertex(center + new V(-hw, radial.Y * (radius + thick), radial.Z * (radius + thick)), radial, new Vector2(u, 0), bone);
            mb.AddVertex(center + new V(hw, radial.Y * (radius + thick), radial.Z * (radius + thick)), radial, new Vector2(u, 1), bone);
            mb.AddVertex(center + new V(-hw, radial.Y * radius, radial.Z * radius), -V.UnitX, new Vector2(u, 0), bone);
            mb.AddVertex(center + new V(hw, radial.Y * radius, radial.Z * radius), V.UnitX, new Vector2(u, 1), bone);
        }
        for (int i = 0; i < segs; i++)
        {
            int k = baseV + i * 4, n = k + 4;
            mb.AddQuad(k, n, n + 1, k + 1);         // outward outer wall!
            mb.AddQuad(k, k + 2, n + 2, n);         // left bevel
            mb.AddQuad(k + 1, n + 1, n + 3, k + 3); // right bevel
        }
    }

    static void CopyNearestSkinWeights(Surface dst, Surface skin)
    {
        for (int i = 0; i < dst.Vertices.Length; i++)
        {
            V p = dst.Vertices[i];
            int best = 0;
            float bestD2 = float.MaxValue;
            for (int j = 0; j < skin.Vertices.Length; j++)
            {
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

    static void AddTubeSegment(MeshBuilder mb, V p0, V p1, float radius, int sides, int b0, int b1)
    {
        V d = p1 - p0;
        if (d.LengthSquared() < 1e-8f) return;
        V tang = V.Normalize(d);
        V refV = MathF.Abs(V.Dot(tang, V.UnitY)) > 0.9f ? V.UnitZ : V.UnitY;
        V u = V.Normalize(V.Cross(tang, refV));
        V v = V.Normalize(V.Cross(tang, u));
        int baseV = mb.Vertices.Count;
        for (int i = 0; i <= sides; i++)
        {
            float a = MathF.Tau * i / sides;
            V rDir = u * MathF.Cos(a) + v * MathF.Sin(a);
            mb.AddVertex(p0 + rDir * radius, rDir, new Vector2((float)i / sides, 0), b0);
            mb.AddVertex(p1 + rDir * radius, rDir, new Vector2((float)i / sides, 1), b1);
        }
        for (int i = 0; i < sides; i++)
        {
            int k = baseV + i * 2;
            mb.AddQuad(k, k + 2, k + 3, k + 1);
        }
    }

    static (float cy, float cz, float avgR) MeasureArmBoundary(List<V>? bPts, Surface skin, int side, float xAbsTarget, float defY, float defZ, float defR)
    {
        float sumY = 0, sumZ = 0; int cnt = 0;
        if (bPts != null)
        {
            foreach (var bp in bPts)
                if (MathF.Sign(bp.X) == side && MathF.Abs(MathF.Abs(bp.X) - xAbsTarget) < 0.015f)
                { sumY += bp.Y; sumZ += bp.Z; cnt++; }
        }
        if (cnt < 4)
        {
            sumY = 0; sumZ = 0; cnt = 0;
            foreach (var v in skin.Vertices)
                if (MathF.Sign(v.X) == side && MathF.Abs(MathF.Abs(v.X) - xAbsTarget) < 0.014f)
                { sumY += v.Y; sumZ += v.Z; cnt++; }
        }
        float cy = cnt > 0 ? sumY / cnt : defY;
        float cz = cnt > 0 ? sumZ / cnt : defZ;
        float avgR = 0f; int rCnt = 0;
        var src = (bPts != null && bPts.Count > 0) ? bPts : (IReadOnlyList<V>)skin.Vertices;
        foreach (var v in src)
            if (MathF.Sign(v.X) == side && MathF.Abs(MathF.Abs(v.X) - xAbsTarget) < 0.015f)
            { avgR += MathF.Sqrt((v.Y - cy) * (v.Y - cy) + (v.Z - cz) * (v.Z - cz)); rCnt++; }
        return (cy, cz, rCnt > 3 ? avgR / rCnt : defR);
    }

    static V SampleSidePoint(Surface skin, int side, float y, float fallbackX, float fallbackZ)
    {
        float bestX = -10f;
        float bestZ = fallbackZ;
        foreach (var v in skin.Vertices)
        {
            if (MathF.Abs(v.Y - y) > 0.018f || MathF.Abs(v.X) > 0.24f) continue;
            float sx = v.X * side;
            if (sx > bestX) { bestX = sx; bestZ = v.Z; }
        }
        return bestX > 0.04f ? new V(bestX * side, y, bestZ) : new V(fallbackX, y, fallbackZ);
    }

    static V SampleTorsoContour(Surface skin, BodyMetrics m, float az, float y)
    {
        float dx = MathF.Sin(az), dz = MathF.Cos(az);
        float bestProj = -10f;
        V bestP = new(dx * m.WaistRadiusX, y, m.BackSpineZ + dz * (m.WaistRadiusX * 0.82f));
        foreach (var v in skin.Vertices)
        {
            if (MathF.Abs(v.Y - y) > 0.018f || MathF.Abs(v.X) > m.ArmStartX + 0.02f) continue;
            float rx = v.X, rz = v.Z - m.BackSpineZ;
            float len = MathF.Sqrt(rx * rx + rz * rz);
            if (len < 0.03f) continue;
            float dot = (rx * dx + rz * dz) / len;
            if (dot > 0.93f && len > bestProj)
            {
                bestProj = len;
                bestP = new V(v.X, y, v.Z);
            }
        }
        return bestP;
    }

    static (int[] pixels, int w, int h) BuildLegFishnetTexture(int w, int h, int threadRgb, int weltRgb, float meshScale, bool hasTopWelt, float legSpan)
    {
        var pixels = new int[w * h];
        // Integer freqU for seamless 360-deg cylindrical UV after FixCylindricalUvSeam (zero front-shin warp!)
        float scale = Math.Clamp(meshScale, 0.6f, 2.0f);
        float freqU = MathF.Round(18f * scale);
        float freqV = MathF.Round(MathF.Max(14f, legSpan * 42f * scale));
        int knotRgb = RecipeColor.Scale(threadRgb, 0.72f);

        for (int y = 0; y < h; y++)
        {
            float v = (float)y / (h - 1);
            for (int x = 0; x < w; x++)
            {
                float u = (float)x / w;
                if (hasTopWelt && v < 0.062f)
                {
                    float rib = 0.90f + 0.10f * MathF.Sin(v * 340f);
                    pixels[y * w + x] = RecipeColor.WithAlpha(RecipeColor.Scale(weltRgb, rib), 248);
                    continue;
                }
                float d1 = MathF.Abs(((u * freqU + v * freqV) % 1f + 1f) % 1f - 0.5f);
                float d2 = MathF.Abs(((u * freqU - v * freqV) % 1f + 1f) % 1f - 0.5f);
                float dist = MathF.Min(d1, d2);
                const float halfThread = 0.072f;
                const float feather = 0.022f;

                if (dist < halfThread + feather)
                {
                    float a = 1f - Math.Clamp((dist - halfThread) / feather, 0f, 1f);
                    bool isKnot = d1 < halfThread * 1.18f && d2 < halfThread * 1.18f;
                    byte alpha = (byte)Math.Clamp((int)(a * (isKnot ? 248f : 232f)), 0, 255);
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

    // ---- Surface Projection & Seamless Cylindrical UV Helpers ----

    internal readonly record struct SurfaceHit(V Point, V Normal, float DistSq);

    internal static SurfaceHit ProjectOntoSurface(Surface surf, V query, bool? sliceY = null, Func<int, bool>? vertexFilter = null)
    {
        float bestD2 = float.MaxValue;
        V bestPt = query, bestN = V.UnitZ;
        var verts = surf.Vertices;
        var norms = surf.Normals;
        var idx = surf.Indices;

        bool sliceBiasY = sliceY ?? string.IsNullOrEmpty(surf.Name);
        for (int t = 0; t + 2 < idx.Length; t += 3)
        {
            int ia = idx[t], ib = idx[t + 1], ic = idx[t + 2];
            if (vertexFilter != null && (!vertexFilter(ia) || !vertexFilter(ib) || !vertexFilter(ic))) continue;
            V a = verts[ia], b = verts[ib], c = verts[ic];
            V cp; float wa, wb, wc;
            if (sliceBiasY)
            {
                // Exact horizontal plane y == query.Y intersection with triangle (0.0mm vertical error on curvy thigh slices!)
                float qy = query.Y;
                float minY = MathF.Min(a.Y, MathF.Min(b.Y, c.Y));
                float maxY = MathF.Max(a.Y, MathF.Max(b.Y, c.Y));
                if (qy < minY || qy > maxY) continue;
                V e0 = default, e1 = default; int hits = 0;
                void CrossEdge(V p0, V p1)
                {
                    if ((p0.Y <= qy && p1.Y >= qy) || (p1.Y <= qy && p0.Y >= qy))
                    {
                        float denom = p1.Y - p0.Y;
                        float f = MathF.Abs(denom) > 1e-7f ? Math.Clamp((qy - p0.Y) / denom, 0f, 1f) : 0.5f;
                        V pt = V.Lerp(p0, p1, f);
                        if (hits == 0) { e0 = pt; hits = 1; }
                        else if ((pt - e0).LengthSquared() > 1e-10f) { e1 = pt; hits = 2; }
                    }
                }
                CrossEdge(a, b); CrossEdge(b, c); if (hits < 2) CrossEdge(c, a);
                if (hits == 0) continue;
                if (hits == 1) cp = e0;
                else
                {
                    V seg = e1 - e0;
                    float segLen2 = seg.LengthSquared();
                    float s = segLen2 > 1e-10f ? Math.Clamp(V.Dot(query - e0, seg) / segLen2, 0f, 1f) : 0f;
                    cp = e0 + seg * s;
                }
                wa = wb = wc = 1f / 3f;
            }
            else
            {
                cp = ClosestPointOnTri(query, a, b, c, out wa, out wb, out wc);
            }
            float d2 = (cp - query).LengthSquared();
            if (d2 < bestD2)
            {
                bestD2 = d2;
                bestPt = cp;
                V n = norms[ia] * wa + norms[ib] * wb + norms[ic] * wc;
                if (n.LengthSquared() < 1e-8f) n = V.Cross(b - a, c - a);
                bestN = n.LengthSquared() > 1e-8f ? V.Normalize(n) : V.UnitZ;
            }
        }
        return new SurfaceHit(bestPt, bestN, bestD2);
    }

    static V ClosestPointOnTri(V p, V a, V b, V c, out float wa, out float wb, out float wc)
    {
        V ab = b - a, ac = c - a, ap = p - a;
        float d1 = V.Dot(ab, ap), d2 = V.Dot(ac, ap);
        if (d1 <= 0f && d2 <= 0f) { wa = 1f; wb = 0f; wc = 0f; return a; }

        V bp = p - b;
        float d3 = V.Dot(ab, bp), d4 = V.Dot(ac, bp);
        if (d3 >= 0f && d4 <= d3) { wa = 0f; wb = 1f; wc = 0f; return b; }

        float vc = d1 * d4 - d3 * d2;
        if (vc <= 0f && d1 >= 0f && d3 <= 0f)
        {
            float v = d1 / MathF.Max(1e-10f, d1 - d3);
            wa = 1f - v; wb = v; wc = 0f;
            return a + ab * v;
        }

        V cp = p - c;
        float d5 = V.Dot(ab, cp), d6 = V.Dot(ac, cp);
        if (d6 >= 0f && d5 <= d6) { wa = 0f; wb = 0f; wc = 1f; return c; }

        float vb = d5 * d2 - d1 * d6;
        if (vb <= 0f && d2 >= 0f && d6 <= 0f)
        {
            float w = d2 / MathF.Max(1e-10f, d2 - d6);
            wa = 1f - w; wb = 0f; wc = w;
            return a + ac * w;
        }

        float va = d3 * d6 - d5 * d4;
        if (va <= 0f && (d4 - d3) >= 0f && (d5 - d6) >= 0f)
        {
            float w = (d4 - d3) / MathF.Max(1e-10f, (d4 - d3) + (d5 - d6));
            wa = 0f; wb = 1f - w; wc = w;
            return b + (c - b) * w;
        }

        float denom = 1f / MathF.Max(1e-10f, va + vb + vc);
        float bv = vb * denom, bw = vc * denom;
        wa = 1f - bv - bw; wb = bv; wc = bw;
        return a + ab * bv + ac * bw;
    }

    // Duplicate vertices on any triangle crossing the cylindrical 0/1 UV branch cut (maxU - minU > 0.5),
    // shifting the low side by +1.0f so SampleBilinear wraps 100% seamlessly around all 360 deg!
    static void FixCylindricalUvSeam(Surface surf)
    {
        var verts = new List<V>(surf.Vertices);
        var norms = new List<V>(surf.Normals);
        var uvs = new List<Vector2>(surf.Uv);
        var bones = new List<ushort>(surf.Bones);
        var weights = new List<float>(surf.Weights);
        var idx = surf.Indices;
        var dupMap = new Dictionary<int, int>();

        int GetWrapped(int src)
        {
            if (dupMap.TryGetValue(src, out int dst)) return dst;
            dst = verts.Count;
            dupMap[src] = dst;
            verts.Add(verts[src]);
            norms.Add(norms[src]);
            uvs.Add(new Vector2(uvs[src].X + 1.0f, uvs[src].Y));
            for (int k = 0; k < 4; k++) { bones.Add(bones[src * 4 + k]); weights.Add(weights[src * 4 + k]); }
            return dst;
        }

        for (int t = 0; t + 2 < idx.Length; t += 3)
        {
            int i0 = idx[t], i1 = idx[t + 1], i2 = idx[t + 2];
            float u0 = uvs[i0].X, u1 = uvs[i1].X, u2 = uvs[i2].X;
            float minU = MathF.Min(u0, MathF.Min(u1, u2));
            float maxU = MathF.Max(u0, MathF.Max(u1, u2));
            if (maxU - minU > 0.5f)
            {
                if (u0 < 0.5f) idx[t] = GetWrapped(i0);
                if (u1 < 0.5f) idx[t + 1] = GetWrapped(i1);
                if (u2 < 0.5f) idx[t + 2] = GetWrapped(i2);
            }
        }

        if (dupMap.Count > 0)
        {
            surf.Vertices = verts.ToArray();
            surf.Normals = norms.ToArray();
            surf.Uv = uvs.ToArray();
            surf.Bones = bones.ToArray();
            surf.Weights = weights.ToArray();
        }
    }

    // Reusable clean SDF skin-band lifter for bone-conforming accessories (e.g. thigh garter straps with 0.0mm air gap!).
    internal static Surface? LiftSkinBand(
        Surface skin,
        string name,
        string materialGroup,
        float offset,
        Func<int, V, V, bool> eligible,
        Func<int, V, V, float> sdf,
        int color,
        MaterialStyle style)
    {
        var wn = ComputeWeldedNormals(skin);
        var clipped = ClipShellByContour(
            skin, wn, culledTris: null, name, offset,
            eligible, sdf, cullMargin: 1f,
            (v, n) => new Vector2(0.5f, 0.5f), color, style, addHemRim: true);
        if (clipped == null) return null;
        clipped.Value.Surface.MaterialGroup = materialGroup;
        return clipped.Value.Surface;
    }

    static void BuildBikini(Rig rig, Surface skin, V[] weldedNormals, bool[] culledTris, BikiniSpec spec, BodySpec body, BodyMetrics m, RegionSets sets)
    {
        int mainRgb = RecipeColor.Parse(spec.Color, 0xFF8EB4);
        int dotRgb = RecipeColor.Parse(spec.DotColor, 0xFFF8FA);
        int tieRgb = RecipeColor.Parse(spec.TieColor, 0xF2D16B);
        int trimRgb = RecipeColor.Parse(spec.TrimColor, tieRgb);
        float cov = Math.Clamp(spec.Coverage, 0.65f, 1.25f);
        float hRef = Math.Clamp(m.Height / 1.66f, 0.75f, 1.30f);

        var (tex, tw, th) = BuildBikiniTexture(512, 512, mainRgb, dotRgb, trimRgb, spec.Pattern);
        var fabricStyle = new MaterialStyle
        {
            Roughness = Math.Clamp(spec.Roughness, 0.15f, 0.90f),
            Specular = Math.Clamp(spec.Specular, 0f, 1.0f),
            Sheen = Math.Clamp(spec.Sheen, 0f, 1f),
            SheenColor = RecipeColor.Parse(spec.SheenColor, RecipeColor.Lerp(mainRgb, 0xFFFFFF, 0.55f)),
            Rim = 0.42f,
            RimColor = RecipeColor.Lerp(mainRgb, 0xFFFFFF, 0.60f),
            ShadowTint = RecipeColor.Scale(mainRgb, 0.64f),
            Outline = true
        };
        var tieStyle = new MaterialStyle
        {
            Roughness = 0.42f,
            Specular = 0.30f,
            Rim = 0.32f,
            RimColor = RecipeColor.Lerp(tieRgb, 0xFFFFFF, 0.55f),
            ShadowTint = RecipeColor.Scale(tieRgb, 0.68f),
            Outline = false
        };

        // 1) Triangle Bikini Top Cups (curved teardrop triangles hugging the bust contour, meeting cleanly at center bow & halter apex)
        float bx = Math.Clamp(m.BustPeakX, 0.048f * hRef, 0.095f * hRef);
        float by = m.BustPeakY;
        float cupBotY = by - (0.050f + 0.010f * MathF.Max(0f, body.Bust - 1f)) * cov * hRef;
        float cupApexY = by + (0.054f + 0.008f * MathF.Max(0f, body.Bust - 1f)) * cov * hRef;
        float cupHalfW = (0.058f + 0.015f * MathF.Max(0f, body.Bust - 1f)) * cov * hRef;
        float cupMinZ = m.BackSpineZ + 0.036f * hRef;

        bool TopEligible(int i, V v, V n) =>
            v.Y >= cupBotY - 0.05f && v.Y <= cupApexY + 0.05f &&
            v.Z >= m.BackSpineZ + 0.01f &&
            BodyMetrics.BoneWeightSum(skin, i, sets.Arms) < 0.45f;

        float TopSdf(int i, V v, V n)
        {
            float absX = MathF.Abs(v.X);
            float tY = Math.Clamp((v.Y - cupBotY) / MathF.Max(0.04f, cupApexY - cupBotY), 0f, 1.2f);
            float uY = Math.Clamp(tY, 0f, 1f);
            // Smooth curved teardrop triangle: broad across lower bust pole, tapering cleanly to halter apex
            float halfW = cupHalfW * (1f - 0.86f * MathF.Pow(uY, 1.06f)) + 0.0055f * hRef;
            float centerX = float.Lerp(bx * 0.96f, bx * 0.84f, uY);
            float dSide = halfW - MathF.Abs(absX - centerX);
            // Clean V cleavage neckline opening upward from the center drawstring
            float dCenter = absX - (0.005f + 0.022f * MathF.Pow(uY, 1.15f)) * hRef;
            float dBot = v.Y - (cupBotY - 0.004f * MathF.Cos(Math.Clamp((absX - bx) / MathF.Max(0.03f, cupHalfW), -1f, 1f) * MathF.PI * 0.5f));
            float dTop = cupApexY - v.Y;
            float dFront = v.Z - cupMinZ;
            return MathF.Min(MathF.Min(dSide, dCenter), MathF.Min(MathF.Min(dBot, dTop), dFront));
        }

        Vector2 TopUv(V v, V n)
        {
            float u = Math.Clamp((MathF.Abs(v.X) - (bx - cupHalfW)) / MathF.Max(0.04f, cupHalfW * 2f), 0f, 1f);
            float vf = Math.Clamp((cupApexY - v.Y) / MathF.Max(0.05f, cupApexY - cupBotY), 0f, 1f);
            return new Vector2(u, vf);
        }

        var topClip = ClipShellByContour(
            skin, weldedNormals, culledTris, "outfit_bikini_top", 0.0034f,
            TopEligible, TopSdf, cullMargin: 0.009f,
            TopUv, 0xffffff, fabricStyle, tex, tw, th, "OPAQUE", addHemRim: true);
        if (topClip is { } topRes) rig.Parts.Add(topRes.Surface);

        // 2) Sleek Low-Rise V-Cut String Bikini Bottom (classic V front + cheeky heart back, bare outer hips bridged by flush strings)
        float crotchY = m.CrotchY - 0.026f * hRef;
        float frontDipY = m.HipsY - 0.048f * hRef;
        float backDipY = m.HipsY - 0.024f * hRef;
        float hipTieY = m.HipsY - 0.004f * hRef;
        float hipHalfW = MathF.Max(0.11f, m.HipRadiusX);

        bool BotEligible(int i, V v, V n) =>
            v.Y >= crotchY - 0.06f && v.Y <= m.HipsY + 0.07f &&
            BodyMetrics.BoneWeightSum(skin, i, sets.Arms) < 0.30f;

        float BotSdf(int i, V v, V n)
        {
            float absX = MathF.Abs(v.X);
            float xFrac = Math.Clamp(absX / hipHalfW, 0f, 1.3f);
            float frontBlend = Math.Clamp((v.Z - (m.BackSpineZ - 0.026f)) / 0.048f, 0f, 1f);

            // Low V-shaped front & back waistband curving upward toward the side hip ties
            float yTopFront = float.Lerp(frontDipY, hipTieY, MathF.Pow(Math.Min(1f, xFrac / 0.72f), 1.40f));
            float yTopBack = float.Lerp(backDipY, hipTieY, MathF.Pow(Math.Min(1f, xFrac / 0.72f), 1.45f));
            float yTop = float.Lerp(yTopBack, yTopFront, frontBlend);

            // Steep triangular leg cut revealing the full outer hip-to-thigh curve and rounded lower glutes
            float legRiseFront = (spec.HighCut ? 0.165f : 0.130f) * hRef * MathF.Pow(xFrac / 0.68f, 1.18f) / cov;
            float legRiseBack = (spec.HighCut ? 0.145f : 0.112f) * hRef * MathF.Pow(xFrac / 0.68f, 1.25f) / cov;
            float yMin = crotchY + float.Lerp(legRiseBack, legRiseFront, frontBlend);

            // Keep fabric panels cleanly tapered to front/back triangles so thin hip cords show cleanly on the sides
            float maxPanelX = float.Lerp(0.56f, 0.58f, frontBlend) * hipHalfW * cov;
            float dSide = maxPanelX - absX;
            return MathF.Min(MathF.Min(yTop - v.Y, v.Y - yMin), dSide);
        }

        Vector2 BotUv(V v, V n)
        {
            float u = Math.Clamp(v.X / MathF.Max(0.10f, hipHalfW * 1.4f) + 0.5f, 0f, 1f);
            float vf = Math.Clamp((hipTieY - v.Y) / MathF.Max(0.10f, hipTieY - crotchY), 0f, 1f);
            return new Vector2(u, vf);
        }

        var botClip = ClipShellByContour(
            skin, weldedNormals, culledTris, "outfit_bikini_bottom", 0.0034f,
            BotEligible, BotSdf, cullMargin: 0.009f,
            BotUv, 0xffffff, fabricStyle, tex, tw, th, "OPAQUE", addHemRim: true);
        if (botClip is { } botRes) rig.Parts.Add(botRes.Surface);

        // 3) Taut Geodesic 3D String Ties (halter neck straps, back underbust band, flush center bow, high-hip cords)
        var tieMb = new MeshBuilder();
        int uChestB = m.BoneIdx("upperChest");
        int hipsB = m.BoneIdx("hips");
        float stringR = 0.0020f * hRef;
        bool TorsoOnly(int vi) => BodyMetrics.BoneWeightSum(skin, vi, sets.Arms) < 0.25f;
        bool TorsoNeckOnly(int vi) => TorsoOnly(vi) && skin.Vertices[vi].Y <= m.NeckY + 0.030f * hRef;

        // Helper: computes a smooth, kink-free geodesic polyline hugging `skin` by iterating
        // tangential Laplacian smoothing + 3D closest-point re-projection, then offsetting flush above skin.
        List<V> GeodesicOnSkin(List<V> rawGuide, float lift, bool closed, Func<int, bool> filter, int smoothIters = 4)
        {
            int count = closed ? rawGuide.Count - 1 : rawGuide.Count;
            var pts = new V[count];
            var norms = new V[count];
            for (int k = 0; k < count; k++)
            {
                var h = ProjectOntoSurface(skin, rawGuide[k], sliceY: false, vertexFilter: filter);
                pts[k] = h.Point;
                norms[k] = h.Normal;
            }
            var tmp = new V[count];
            for (int iter = 0; iter < smoothIters; iter++)
            {
                for (int k = 0; k < count; k++)
                {
                    if (!closed && (k == 0 || k == count - 1)) { tmp[k] = pts[k]; continue; }
                    V prev = pts[(k - 1 + count) % count];
                    V next = pts[(k + 1) % count];
                    V avg = prev * 0.28f + pts[k] * 0.44f + next * 0.28f;
                    var h = ProjectOntoSurface(skin, avg, sliceY: false, vertexFilter: filter);
                    tmp[k] = h.Point;
                    norms[k] = h.Normal;
                }
                Array.Copy(tmp, pts, count);
            }
            var result = new List<V>(rawGuide.Count);
            for (int k = 0; k < count; k++)
                result.Add(pts[k] + norms[k] * lift);
            if (closed) result.Add(result[0]);
            return result;
        }

        // Back & underbust strap wrapping smoothly and skin-tight below the bust and straight across mid-back
        var bandGuide = new List<V>();
        int bandSegs = 48;
        float bandY = cupBotY + 0.002f * hRef;
        for (int k = 0; k <= bandSegs; k++)
        {
            float ang = MathF.Tau * k / bandSegs;
            float qx = MathF.Sin(ang) * (m.ChestRadiusX + 0.04f);
            float qz = m.BackSpineZ + MathF.Cos(ang) * (m.BustFrontZ - m.BackSpineZ + 0.04f);
            var h = ProjectOntoSurface(skin, new V(qx, bandY, qz), sliceY: true, vertexFilter: TorsoOnly);
            bandGuide.Add(h.Point);
        }
        var bandPts = GeodesicOnSkin(bandGuide, 0.0018f + stringR * 0.55f, closed: true, TorsoOnly, smoothIters: 3);
        AddBikiniString(tieMb, bandPts, stringR, closed: true, skin, uChestB);

        // Single continuous halter neck strap: left cup apex -> up & back over inner-mid collarbone ->
        // wrapping smoothly around the nape at base of neck -> forward over right collarbone -> right cup apex.
        V neckBase = m.Bone("neck");
        float neckR = Math.Clamp(m.NeckRadius, 0.040f * hRef, 0.056f * hRef);
        float napeY = neckBase.Y - 0.006f * hRef;
        float clavY = float.Lerp(cupApexY, napeY, 0.55f);
        float apexX = bx * 0.84f;

        V CupApexOnSkin(int side)
        {
            var h = ProjectOntoSurface(skin, new V(side * apexX, cupApexY - 0.005f * hRef, m.BustPeakZ + 0.03f), sliceY: false, vertexFilter: TorsoNeckOnly);
            return h.Point;
        }
        V NapeCenterOnSkin()
        {
            var h = ProjectOntoSurface(skin, new V(0f, napeY, neckBase.Z - neckR - 0.04f), sliceY: false, vertexFilter: TorsoNeckOnly);
            return h.Point;
        }
        static V CubicBezier(V p0, V p1, V p2, V p3, float t)
        {
            float u = 1f - t;
            return p0 * (u * u * u) + p1 * (3f * u * u * t) + p2 * (3f * u * t * t) + p3 * (t * t * t);
        }

        V leftApex = CupApexOnSkin(1);
        V rightApex = CupApexOnSkin(-1);
        V napeCenter = NapeCenterOnSkin();

        List<V> BuildHalfHalterGuide(int side, V apexPt)
        {
            // Keep x wide across the clavicle (never pinching inward toward the throat!) and sweep smoothly back to nape.
            float clavX = side * float.Lerp(apexX, neckR * 1.12f, 0.50f);
            float sideNeckX = side * (neckR * 1.08f);
            V p1 = new(clavX, clavY, float.Lerp(apexPt.Z, neckBase.Z + neckR * 0.50f, 0.52f));
            V p2 = new(sideNeckX, napeY + 0.001f * hRef, neckBase.Z - neckR * 0.15f);
            var pts = new List<V>();
            const int halfSegs = 22;
            for (int k = 0; k <= halfSegs; k++)
            {
                float t = (float)k / halfSegs;
                pts.Add(CubicBezier(apexPt, p1, p2, napeCenter, t));
            }
            return pts;
        }

        var leftHalf = BuildHalfHalterGuide(1, leftApex);
        var rightHalf = BuildHalfHalterGuide(-1, rightApex);
        var fullHalterGuide = new List<V>(leftHalf.Count + rightHalf.Count - 1);
        fullHalterGuide.AddRange(leftHalf);
        for (int k = rightHalf.Count - 2; k >= 0; k--)
            fullHalterGuide.Add(rightHalf[k]);

        var halterPts = GeodesicOnSkin(fullHalterGuide, 0.0017f + stringR * 0.55f, closed: false, TorsoNeckOnly, smoothIters: 8);
        AddBikiniString(tieMb, halterPts, stringR, closed: false, skin, uChestB);

        // Delicate flush center sternum bow + short hanging tie tails resting directly against the skin
        var knotHit = ProjectOntoSurface(skin, new V(0f, bandY, m.SternumZ + 0.025f), sliceY: false, vertexFilter: TorsoOnly);
        V knotPos = knotHit.Point + knotHit.Normal * (0.0024f + stringR * 0.6f);
        tieMb.AddSphere(knotPos, 0.0040f * hRef, 0.0036f * hRef, 0.0030f * hRef, 6, 8, uChestB);
        for (int side = -1; side <= 1; side += 2)
        {
            V loopTarget = knotPos + new V(side * 0.0060f * hRef, -0.0020f * hRef, 0.001f * hRef);
            var lh = ProjectOntoSurface(skin, loopTarget, sliceY: false, vertexFilter: TorsoOnly);
            V loopC = lh.Point + lh.Normal * (0.0026f + stringR * 0.5f);
            tieMb.AddSphere(loopC, 0.0044f * hRef, 0.0025f * hRef, 0.0020f * hRef, 5, 8, uChestB);

            var tailGuide = new List<V>
            {
                knotPos,
                knotPos + new V(side * 0.0055f * hRef, -0.012f * hRef, 0f),
                knotPos + new V(side * 0.0090f * hRef, -0.024f * hRef, 0f)
            };
            var tailPts = GeodesicOnSkin(tailGuide, 0.0018f + stringR * 0.45f, closed: false, TorsoOnly, smoothIters: 2);
            AddBikiniString(tieMb, tailPts, stringR * 0.78f, closed: false, skin, uChestB);
        }

        // High-hip string cords following the V-cut waistband skin-tight over the iliac crest (zero floating gaps!)
        var hipGuide = new List<V>();
        int hipSegs = 64;
        for (int k = 0; k <= hipSegs; k++)
        {
            float ang = MathF.Tau * k / hipSegs;
            float sinA = MathF.Sin(ang), cosA = MathF.Cos(ang);
            float xFrac = MathF.Abs(sinA);
            float frontB = Math.Clamp(cosA * 0.5f + 0.5f, 0f, 1f);
            float yF = float.Lerp(frontDipY, hipTieY, MathF.Pow(Math.Min(1f, xFrac / 0.85f), 1.40f));
            float yB = float.Lerp(backDipY, hipTieY, MathF.Pow(Math.Min(1f, xFrac / 0.85f), 1.45f));
            float hy = float.Lerp(yB, yF, frontB);
            float qx = sinA * (hipHalfW + 0.03f);
            float qz = m.BackSpineZ + cosA * (MathF.Max(hipHalfW, m.BackSpineZ - m.GluteRearZ) + 0.03f);
            var h = ProjectOntoSurface(skin, new V(qx, hy, qz), sliceY: true, vertexFilter: TorsoOnly);
            hipGuide.Add(h.Point);
        }
        var hipPts = GeodesicOnSkin(hipGuide, 0.0016f + stringR * 0.45f, closed: true, TorsoOnly, smoothIters: 4);
        AddBikiniString(tieMb, hipPts, stringR * 0.90f, closed: true, skin, hipsB);

        var tieSurf = tieMb.ToSurface("outfit_bikini_ties", "Outfit", tieRgb, tieStyle, recomputeNormals: true);
        CopySmoothSkinWeights(tieSurf, skin, TorsoOnly);
        rig.Parts.Add(tieSurf);
    }

    // Distance-weighted K=4 nearest-vertex skin transfer (filtered to torso/body) so thin bikini straps
    // deform smoothly across hip/pelvis/chest seams without ever snapping to an isolated boundary vertex.
    static void CopySmoothSkinWeights(Surface dst, Surface skin, Func<int, bool>? filter = null)
    {
        const int K = 4;
        Span<int> bestIdx = stackalloc int[K];
        Span<float> bestD2 = stackalloc float[K];
        var acc = new Dictionary<ushort, float>(8);

        for (int i = 0; i < dst.Vertices.Length; i++)
        {
            V p = dst.Vertices[i];
            for (int k = 0; k < K; k++) { bestIdx[k] = -1; bestD2[k] = float.MaxValue; }

            for (int j = 0; j < skin.Vertices.Length; j++)
            {
                if (filter != null && !filter(j)) continue;
                float d2 = (skin.Vertices[j] - p).LengthSquared();
                if (d2 >= bestD2[K - 1]) continue;
                int slot = K - 1;
                while (slot > 0 && d2 < bestD2[slot - 1])
                {
                    bestD2[slot] = bestD2[slot - 1];
                    bestIdx[slot] = bestIdx[slot - 1];
                    slot--;
                }
                bestD2[slot] = d2;
                bestIdx[slot] = j;
            }

            acc.Clear();
            for (int k = 0; k < K; k++)
            {
                int j = bestIdx[k];
                if (j < 0) continue;
                float inv = 1f / (MathF.Sqrt(bestD2[k]) + 0.004f);
                for (int c = 0; c < 4; c++)
                {
                    float w = skin.Weights[j * 4 + c];
                    if (w <= 1e-5f) continue;
                    ushort b = skin.Bones[j * 4 + c];
                    acc[b] = acc.GetValueOrDefault(b) + w * inv;
                }
            }

            if (acc.Count == 0) continue;
            var top = acc.OrderByDescending(kv => kv.Value).Take(4).ToArray();
            float sum = top.Sum(kv => kv.Value);
            if (sum <= 1e-6f) continue;
            for (int c = 0; c < 4; c++)
            {
                if (c < top.Length)
                {
                    dst.Bones[i * 4 + c] = top[c].Key;
                    dst.Weights[i * 4 + c] = top[c].Value / sum;
                }
                else
                {
                    dst.Bones[i * 4 + c] = top[0].Key;
                    dst.Weights[i * 4 + c] = 0f;
                }
            }
        }
    }

    static void AddBikiniString(MeshBuilder mb, List<V> pts, float radius, bool closed, Surface skin, int defaultBone)
    {
        int n = pts.Count;
        if (n < 2) return;
        const int sides = 6;
        int ringStart = mb.Vertices.Count;
        V prevU = V.Zero;

        for (int i = 0; i < n; i++)
        {
            V tang;
            if (closed)
            {
                V prev = pts[(i - 1 + n - 1) % (n - 1)];
                V next = pts[(i + 1) % (n - 1)];
                tang = next - prev;
            }
            else if (i == 0) tang = pts[1] - pts[0];
            else if (i == n - 1) tang = pts[n - 1] - pts[n - 2];
            else tang = pts[i + 1] - pts[i - 1];

            if (tang.LengthSquared() < 1e-10f) tang = V.UnitX;
            tang = V.Normalize(tang);

            V u;
            if (prevU.LengthSquared() > 0.5f)
            {
                u = prevU - tang * V.Dot(prevU, tang);
                if (u.LengthSquared() < 1e-6f)
                    u = V.Cross(tang, MathF.Abs(tang.Y) < 0.85f ? V.UnitY : V.UnitZ);
            }
            else
                u = V.Cross(tang, MathF.Abs(tang.Y) < 0.85f ? V.UnitY : V.UnitZ);

            u = V.Normalize(u);
            V v = V.Normalize(V.Cross(tang, u));
            prevU = u;

            for (int j = 0; j < sides; j++)
            {
                float a = MathF.Tau * j / sides;
                V rad = u * MathF.Cos(a) + v * MathF.Sin(a);
                mb.AddVertex(pts[i] + rad * radius, rad, new Vector2((float)j / sides, (float)i / (n - 1)), defaultBone);
            }
        }

        // Outward-wound quads: Cross(v, tang) == +u (outward radial normal)
        for (int i = 0; i < n - 1; i++)
        {
            int r0 = ringStart + i * sides;
            int r1 = ringStart + (i + 1) * sides;
            for (int j = 0; j < sides; j++)
            {
                int jn = (j + 1) % sides;
                mb.AddQuad(r0 + j, r0 + jn, r1 + jn, r1 + j);
            }
        }
        _ = skin;
    }

    static (int[] pixels, int w, int h) BuildBikiniTexture(int w, int h, int mainRgb, int dotRgb, int trimRgb, string? pattern)
    {
        var pixels = new int[w * h];
        string pat = (pattern ?? "polka").Trim().ToLowerInvariant();
        int shadeRgb = RecipeColor.Scale(mainRgb, 0.92f);

        for (int y = 0; y < h; y++)
        {
            float vf = (y + 0.5f) / h;
            for (int x = 0; x < w; x++)
            {
                float uf = (x + 0.5f) / w;
                int c = RecipeColor.Lerp(mainRgb, shadeRgb, MathF.Abs(vf - 0.5f) * 0.25f);
                if (pat == "polka")
                {
                    float gx = uf * 12f, gy = vf * 12f;
                    int row = (int)MathF.Floor(gy);
                    if ((row & 1) == 1) gx += 0.5f;
                    float fx = gx - MathF.Floor(gx) - 0.5f;
                    float fy = gy - MathF.Floor(gy) - 0.5f;
                    float dist = MathF.Sqrt(fx * fx + fy * fy);
                    float dot = 1f - Math.Clamp((dist - 0.14f) / 0.04f, 0f, 1f);
                    if (dot > 0f) c = RecipeColor.Lerp(c, dotRgb, dot);
                }
                else if (pat == "stripe")
                {
                    float s = (vf * 16f) - MathF.Floor(vf * 16f);
                    if (s < 0.38f) c = dotRgb;
                }
                // Delicate edge hem piping at bottom/top of UV strip
                if (vf > 0.94f || vf < 0.04f)
                    c = RecipeColor.Lerp(c, trimRgb, 0.72f);

                pixels[y * w + x] = RecipeColor.WithAlpha(c, 255);
            }
        }
        return (pixels, w, h);
    }
}
