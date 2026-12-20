namespace Studio;

public static class HairGenerator
{
    readonly record struct ChainInfo(string Name, float Azimuth, int[] BoneIndices, V[] BonePositions, float RootY, float TipY);

    public static void Generate(Rig rig, CharacterRecipe recipe, BodyMetrics m)
    {
        var spec = recipe.Hair ?? new HairSpec();
        var rng = new Random(spec.Seed);
        int headBone = m.BoneIdx("head");
        V headPos = m.Bone("head");

        int mainRgb = RecipeColor.Parse(spec.Color, 0xD8CCE8);
        int tipRgb = RecipeColor.Parse(spec.Tip, RecipeColor.Scale(mainRgb, 0.72f));
        int ringRgb = RecipeColor.Parse(spec.HighlightColor, 0xFFFFFF);
        int ringSecRgb = RecipeColor.Parse(spec.HighlightSecondary, 0);
        int shadowTint = RecipeColor.Scale(mainRgb, 0.56f);

        bool isWolfBob = spec.Style.Equals("wolfbob", StringComparison.OrdinalIgnoreCase)
            || spec.Style.Equals("bob", StringComparison.OrdinalIgnoreCase);

        // 1) Create Hair Bone Chains appended to rig.Base + register SpringChains
        var chains = BuildHairBoneChains(rig, spec, m, headBone, isWolfBob);

        // 2) Build main hair surface (scalp cap + bangs + side locks + layered back locks + flyaways)
        var mainMb = new MeshBuilder();
        AddScalpCap(mainMb, m, headBone, spec.Volume);

        // Asymmetric or choppy bangs over forehead/brows
        GenerateBangs(mainMb, spec, m, headBone, rng, isWolfBob);

        // Face-framing side locks (inward curl or wolf-cut flared)
        GenerateSideLocks(mainMb, spec, m, headBone, chains, rng, isWolfBob);

        // Layered cascading back locks
        GenerateBackLocks(mainMb, spec, m, headBone, chains, rng, isWolfBob, underLayer: false);

        // Subtle organic flyaways & crown wisps
        GenerateFlyaways(mainMb, spec, m, headBone, rng, isWolfBob);

        var (mainTex, tw, th) = BuildHairTexture(512, 512, mainRgb, tipRgb, ringRgb, spec.Seed);
        var mainStyle = new MaterialStyle
        {
            Roughness = 0.40f,
            Specular = 0.28f + spec.Gloss * 0.20f,
            Rim = 0.44f,
            RimColor = ringSecRgb != 0 ? ringSecRgb : 0xFFFFFF,
            ShadowTint = shadowTint,
            ShadowShift = 0.04f,
            HairRing = Math.Clamp(spec.HairRing, 0f, 1f),
            HairRingColor = ringRgb,
            HairRingSecondary = ringSecRgb,
            RenderLayer = 1,
            Outline = true,
            ReceiveShadow = true
        };

        var mainSurf = mainMb.ToSurface("hair", "Hair", 0xffffff, mainStyle, mainTex, tw, th, "OPAQUE", twoSided: false, recomputeNormals: true);
        rig.Parts.Add(mainSurf);

        // 3) Optional contrasting under-hair layer (e.g. Vesper electric-teal under-hair)
        if (!string.IsNullOrWhiteSpace(spec.UnderColor) && spec.Back.UnderCount > 0)
        {
            int underRgb = RecipeColor.Parse(spec.UnderColor, 0x2FB5B0);
            int underTip = RecipeColor.Scale(underRgb, 0.85f);
            var underMb = new MeshBuilder();
            GenerateBackLocks(underMb, spec, m, headBone, chains, new Random(spec.Seed + 97), isWolfBob, underLayer: true);

            var (underTex, uw, uh) = BuildHairTexture(512, 512, RecipeColor.Lerp(mainRgb, underRgb, 0.55f), underTip, ringRgb, spec.Seed + 31);
            var underStyle = new MaterialStyle
            {
                Roughness = 0.38f,
                Specular = 0.34f,
                Rim = 0.52f,
                RimColor = underRgb,
                ShadowTint = RecipeColor.Scale(underRgb, 0.55f),
                HairRing = Math.Clamp(spec.HairRing * 0.85f, 0f, 1f),
                HairRingColor = ringRgb,
                HairRingSecondary = underRgb,
                RenderLayer = 1,
                Outline = true,
                ReceiveShadow = true
            };
            var underSurf = underMb.ToSurface("hair_under", "Hair", 0xffffff, underStyle, underTex, uw, uh, "OPAQUE", twoSided: false, recomputeNormals: true);
            rig.Parts.Add(underSurf);
        }
    }

    static List<ChainInfo> BuildHairBoneChains(Rig rig, HairSpec spec, BodyMetrics m, int headBone, bool isWolfBob)
    {
        int chainCount = Math.Clamp(spec.Springs.Chains, 4, 8);
        int segCount = Math.Clamp(spec.Springs.Segments, 3, 5);
        float backLen = Math.Clamp(spec.Back.Length, 0.18f, 1.25f);
        if (isWolfBob) backLen = Math.Clamp(backLen, 0.16f, 0.36f);

        var chains = new List<ChainInfo>(chainCount);
        V sc = m.SkullCenter;

        // Distribute hair bone chains around back and sides (-155 deg to +155 deg from +Z; PI is straight back)
        float[] azimuths = chainCount switch
        {
            4 => [MathF.PI * 0.58f, MathF.PI * 0.86f, -MathF.PI * 0.86f, -MathF.PI * 0.58f],
            5 => [MathF.PI * 0.56f, MathF.PI * 0.78f, MathF.PI, -MathF.PI * 0.78f, -MathF.PI * 0.56f],
            _ => [MathF.PI * 0.54f, MathF.PI * 0.74f, MathF.PI * 0.92f, -MathF.PI * 0.92f, -MathF.PI * 0.74f, -MathF.PI * 0.54f]
        };
        string[] names = chainCount switch
        {
            4 => ["hair_L", "hair_BL", "hair_BR", "hair_R"],
            5 => ["hair_L", "hair_BL", "hair_BC", "hair_BR", "hair_R"],
            _ => ["hair_L", "hair_BL1", "hair_BL2", "hair_BR2", "hair_BR1", "hair_R"]
        };

        for (int c = 0; c < azimuths.Length; c++)
        {
            float az = azimuths[c];
            bool isSide = MathF.Abs(az) < MathF.PI * 0.65f;
            float len = isSide ? MathF.Min(backLen * 0.72f, MathF.Max(spec.Sides.Length, 0.24f)) : backLen;
            V rootDir = new(MathF.Sin(az), 0f, MathF.Cos(az));
            V rootPos = new V(
                sc.X + rootDir.X * (m.SkullRx + 0.015f),
                sc.Y - 0.01f,
                sc.Z + rootDir.Z * (m.SkullRz + 0.018f));

            var bIndices = new int[segCount];
            var bPositions = new V[segCount];
            var bNames = new string[segCount];

            string parentName = "head";
            V parentWorld = m.Bone("head");

            for (int s = 0; s < segCount; s++)
            {
                float frac = (s + 1f) / segCount;
                float dropY = len * frac;
                // Gentle natural outward sweep past shoulders
                float pushOut = isSide ? 0.018f * MathF.Sin(frac * MathF.PI) : 0.032f * MathF.Sin(frac * MathF.PI * 0.85f);
                V pos = new(
                    rootPos.X + rootDir.X * pushOut,
                    rootPos.Y - dropY,
                    rootPos.Z + rootDir.Z * pushOut - (isSide ? 0f : 0.018f * frac));

                // Keep chain bones cleanly outside chest/hips
                pos = PushOutsideBody(pos, m, 0.022f);

                string bName = $"{names[c]}_{s}";
                int idx = rig.Base.Count;
                rig.Base.Add(new Joint(bName, parentName, pos - parentWorld));
                rig.Rest[bName] = pos;

                bIndices[s] = idx;
                bPositions[s] = pos;
                bNames[s] = bName;
                parentName = bName;
                parentWorld = pos;
            }

            chains.Add(new ChainInfo(names[c], az, bIndices, bPositions, rootPos.Y, bPositions[^1].Y));
            rig.Springs.Add(new SpringChain
            {
                Name = names[c],
                Bones = bNames,
                Stiffness = spec.Springs.Stiffness,
                Drag = spec.Springs.Drag,
                Gravity = spec.Springs.Gravity,
                Radius = 0.024f,
                MaxAngle = isWolfBob ? 28f : 42f
            });
        }

        return chains;
    }

    static void AddScalpCap(MeshBuilder mb, BodyMetrics m, int headBone, float volume)
    {
        V sc = m.SkullCenter;
        float vol = Math.Clamp(volume, 0.015f, 0.08f) * 0.30f;
        float rx = m.SkullRx + 0.010f + vol;
        float ry = m.SkullRy + 0.012f + vol * 0.85f;
        float rz = m.SkullRz + 0.013f + vol;

        const int rings = 16, segs = 32;
        int baseV = mb.Vertices.Count;

        for (int i = 0; i <= rings; i++)
        {
            float v = (float)i / rings;
            for (int j = 0; j <= segs; j++)
            {
                float u = (float)j / segs;
                float az = u * MathF.Tau; // 0 = +Z (front), PI = -Z (back)
                float frontFactor = MathF.Cos(az); // +1 front, -1 back
                // Tucked cleanly above forehead hairline in front, wrapping completely down to nape in back
                float maxPhi = frontFactor > 0
                    ? float.Lerp(1.62f, 0.98f, MathF.Pow(frontFactor, 1.25f))
                    : float.Lerp(1.62f, 2.38f, MathF.Pow(-frontFactor, 0.85f));
                float phi = v * maxPhi;
                float sp = MathF.Sin(phi), cp = MathF.Cos(phi);

                // Smooth crown loft tapering to snug nape fit at bottom
                float loft = 1f + 0.035f * MathF.Sin(v * MathF.PI);
                V dir = new(sp * MathF.Sin(az), cp, sp * MathF.Cos(az));
                V pos = sc + new V(dir.X * rx * loft, dir.Y * ry * loft, dir.Z * rz * loft);
                V nrm = V.Normalize(new V(dir.X / rx, dir.Y / ry, dir.Z / rz));

                mb.AddVertex(pos, nrm, new Vector2(u, v * 0.42f), headBone);
            }
        }

        int stride = segs + 1;
        for (int i = 0; i < rings; i++)
            for (int j = 0; j < segs; j++)
            {
                int a = baseV + i * stride + j;
                int b = a + stride;
                int c = b + 1;
                int d = a + 1;
                mb.AddQuad(a, b, c, d);
            }
    }

    static void GenerateBangs(MeshBuilder mb, HairSpec spec, BodyMetrics m, int headBone, Random rng, bool isWolfBob)
    {
        var b = spec.Bangs;
        int count = Math.Clamp(b.Count, 5, 16);
        float spreadRad = Math.Clamp(b.Spread, 35f, 95f) * MathF.PI / 180f;
        float partRad = b.Part * MathF.PI / 180f;
        float baseW = Math.Clamp(b.Width, 0.018f, 0.055f);
        float baseT = Math.Clamp(b.Thick, 0.007f, 0.020f);
        V sc = m.SkullCenter;

        // Anchor bang tips right across the brows (between BrowY and upper EyeY) for authentic anime proportions
        // and so RenderLayer=2 brows shine cleanly through the bangs while BOTH eyes stay crystal-clear!
        float browY = m.BrowY;
        float eyeY = m.EyeY;
        float midBrowEye = float.Lerp(eyeY, browY, 0.36f);
        float foreheadTopY = m.CrownY - (m.CrownY - browY) * 0.28f;

        for (int i = 0; i < count; i++)
        {
            float t = count == 1 ? 0.5f : (float)i / (count - 1);
            float az = (t * 2f - 1f) * spreadRad;
            float distFromPart = az - partRad;
            float edgeFactor = MathF.Abs(t * 2f - 1f);

            // Asymmetric parted sweep or choppy feathered wolf bangs
            float sweep = isWolfBob
                ? (distFromPart >= 0 ? 1f : -1f) * 0.006f + ((float)rng.NextDouble() - 0.5f) * 0.009f
                : (distFromPart >= 0 ? 1f : -1f) * 0.024f * (1f - edgeFactor * 0.45f);

            // Graceful parting window near part line revealing brow & eye cleanly
            float partGap = MathF.Exp(-distFromPart * distFromPart * 16f);
            float tipY;
            if (isWolfBob || b.Choppy)
            {
                // Choppy layered wolf bangs sweeping right over brows, framing outer eyes
                float choppyDelta = (i % 2 == 0 ? -0.007f : 0.009f) + ((float)rng.NextDouble() - 0.5f) * 0.007f;
                tipY = float.Lerp(midBrowEye, eyeY - 0.022f, edgeFactor * edgeFactor) + choppyDelta + 0.012f * partGap;
            }
            else
            {
                // Soft anime side-swept parted bangs grazing across brows and softly framing temples
                float softVar = ((float)rng.NextDouble() - 0.5f) * 0.006f;
                tipY = float.Lerp(midBrowEye + 0.003f, eyeY - 0.024f, edgeFactor * edgeFactor) + softVar + 0.018f * partGap;
            }

            float width = baseW * (1.28f - 0.18f * edgeFactor) * (isWolfBob ? 0.92f : 1.04f);
            float thick = baseT * (0.95f - 0.16f * edgeFactor);

            // Root emerges seamlessly from upper crown/part and arcs smoothly over scalp cap (zero forehead shelf!)
            float rootPhi = 0.24f + 0.12f * edgeFactor;
            V p0 = SkullPoint(sc, m.SkullRx + 0.013f, m.SkullRy + 0.017f, m.SkullRz + 0.015f, rootPhi, az * 0.55f + partRad * 0.45f);
            float midAz = az + sweep * 3.2f;
            V p1 = new(
                sc.X + MathF.Sin(midAz) * (m.SkullRx + 0.021f),
                foreheadTopY,
                sc.Z + MathF.Cos(midAz) * (m.SkullRz + 0.022f));
            V p2 = new(
                sc.X + MathF.Sin(az) * (m.SkullRx + 0.019f) + sweep * 0.70f,
                float.Lerp(foreheadTopY, tipY, 0.58f),
                sc.Z + MathF.Cos(az) * (m.SkullRz + 0.020f));
            V p3 = new(
                sc.X + MathF.Sin(az) * (m.SkullRx + 0.012f) + sweep * 1.15f,
                tipY,
                sc.Z + MathF.Cos(az) * (m.SkullRz + 0.015f));

            p1 = PushOutsideSkull(p1, m, 0.013f);
            p2 = PushOutsideSkull(p2, m, 0.012f);
            p3 = PushOutsideSkull(p3, m, 0.009f);

            const int segs = 10;
            var pts = SampleCubic(p0, p1, p2, p3, segs);
            var ws = new float[segs + 1];
            var ts = new float[segs + 1];
            var tws = new float[segs + 1];
            for (int k = 0; k <= segs; k++)
            {
                float vf = (float)k / segs;
                float profile = MathF.Sin(MathF.Pow(vf, 0.65f) * MathF.PI * 0.88f + 0.12f * MathF.PI);
                float tipTaper = 1f - MathF.Pow(vf, 2.1f);
                ws[k] = width * (0.45f + 0.65f * profile) * tipTaper;
                ts[k] = thick * (0.55f + 0.48f * MathF.Sin(vf * MathF.PI * 0.85f)) * (1f - MathF.Pow(vf, 2.5f));
                tws[k] = sweep * 2.0f * vf;
            }

            float u0 = (i % 4) * 0.25f;
            AddRibbonLock(mb, pts, ws, ts, tws, u0, u0 + 0.25f, sc, _ => (headBone, 1f, 0, 0f));
        }
    }

    static void GenerateSideLocks(MeshBuilder mb, HairSpec spec, BodyMetrics m, int headBone, List<ChainInfo> chains, Random rng, bool isWolfBob)
    {
        var s = spec.Sides;
        int total = Math.Max(2, s.Count);
        int perSide = Math.Max(1, total / 2);
        float len = Math.Clamp(s.Length, 0.16f, 0.60f);
        float width = Math.Clamp(s.Width, 0.022f, 0.060f);
        float thick = Math.Clamp(s.Thick, 0.010f, 0.022f);
        V sc = m.SkullCenter;

        for (int side = -1; side <= 1; side += 2)
        {
            for (int i = 0; i < perSide; i++)
            {
                float frac = perSide == 1 ? 0.5f : (float)i / (perSide - 1);
                float az = side * float.Lerp(0.98f, 1.56f, frac);
                float lockLen = len * (isWolfBob ? float.Lerp(0.78f, 1.12f, frac) : float.Lerp(0.92f, 1.18f, frac));
                float curlIn = s.Curl * (isWolfBob ? (i == 0 ? 0.022f : -0.028f) : 0.032f);
                float flareOut = s.Flare * (isWolfBob ? 0.035f * (i > 0 ? 1f : 0.2f) : 0f);

                V p0 = SkullPoint(sc, m.SkullRx + 0.010f, m.SkullRy + 0.012f, m.SkullRz + 0.010f, 0.75f + 0.15f * frac, az);
                V p1 = new(
                    sc.X + MathF.Sin(az) * (m.SkullRx + 0.026f + flareOut * 0.2f),
                    sc.Y - lockLen * 0.30f,
                    sc.Z + MathF.Cos(az) * (m.SkullRz + 0.020f) + 0.012f);
                V p2 = new(
                    sc.X + MathF.Sin(az) * (m.SkullRx + 0.022f + flareOut * 0.6f) - side * curlIn * 0.55f,
                    sc.Y - lockLen * 0.70f,
                    sc.Z + MathF.Cos(az) * (m.SkullRz + 0.018f) + 0.024f);
                V p3 = new(
                    sc.X + MathF.Sin(az) * (m.SkullRx + 0.012f + flareOut * 1.15f) - side * curlIn * 1.10f,
                    sc.Y - lockLen,
                    sc.Z + MathF.Cos(az) * (m.SkullRz + 0.012f) + (isWolfBob ? 0.016f : 0.034f));

                const int segs = 14;
                var pts = SampleCubic(p0, p1, p2, p3, segs);
                for (int k = 1; k <= segs; k++)
                {
                    pts[k] = PushOutsideSkull(pts[k], m, 0.014f);
                    pts[k] = PushOutsideBody(pts[k], m, 0.016f);
                }

                var ws = new float[segs + 1];
                var ts = new float[segs + 1];
                var tws = new float[segs + 1];
                for (int k = 0; k <= segs; k++)
                {
                    float vf = (float)k / segs;
                    float body = 0.58f + 0.52f * MathF.Sin(vf * MathF.PI * 0.85f);
                    float taper = 1f - MathF.Pow(vf, 2.4f);
                    ws[k] = width * body * taper;
                    ts[k] = thick * (0.65f + 0.42f * MathF.Sin(vf * MathF.PI * 0.8f)) * (1f - MathF.Pow(vf, 2.8f));
                    tws[k] = side * 0.18f * vf;
                }

                var chain = ClosestChain(chains, az);
                float u0 = ((i + (side > 0 ? 0 : 2)) % 4) * 0.25f;
                AddRibbonLock(mb, pts, ws, ts, tws, u0, u0 + 0.25f, sc, vf => SkinToChain(headBone, chain, vf, pts[(int)(vf * segs)].Y));
            }
        }
    }

    static void GenerateBackLocks(MeshBuilder mb, HairSpec spec, BodyMetrics m, int headBone, List<ChainInfo> chains, Random rng, bool isWolfBob, bool underLayer)
    {
        var bk = spec.Back;
        int count = underLayer ? Math.Clamp(bk.UnderCount, 4, 10) : Math.Clamp(bk.Count, 8, 22);
        float baseLen = Math.Clamp(bk.Length, 0.18f, 1.25f);
        if (underLayer) baseLen *= isWolfBob ? 1.18f : 1.06f;
        float baseW = Math.Clamp(bk.Width, 0.032f, 0.085f) * (underLayer ? 0.82f : 1.0f);
        float baseT = Math.Clamp(bk.Thick, 0.012f, 0.026f);
        V sc = m.SkullCenter;

        int layers = underLayer ? 1 : (isWolfBob ? 2 : 2);
        for (int layer = 0; layer < layers; layer++)
        {
            int layerCount = layer == 0 ? count : Math.Max(6, count * 2 / 3);
            bool inner = layer == 1 || underLayer;
            float layerLenScale = underLayer ? 1.0f : (inner ? Math.Clamp(bk.InnerLength, 0.95f, 1.22f) : 0.92f);
            float radiusBoost = underLayer ? 0.008f : (inner ? 0.012f : 0.022f);

            for (int i = 0; i < layerCount; i++)
            {
                float t = layerCount == 1 ? 0.5f : (float)i / (layerCount - 1);
                // Span across back from right-side temple around nape to left-side temple
                float spreadHalf = underLayer ? 1.65f : (inner ? 1.72f : 1.85f);
                float offsetAngle = (t * 2f - 1f) * spreadHalf;
                float az = MathF.PI + offsetAngle;
                float centerBias = MathF.Cos(offsetAngle * 0.55f); // 1 at dead back, smaller at sides

                float vary = 1f + ((float)rng.NextDouble() - 0.5f) * Math.Clamp(bk.Vary, 0.05f, 0.40f);
                float len = baseLen * layerLenScale * (0.86f + 0.18f * centerBias) * vary;
                if (isWolfBob && !underLayer)
                    len *= (layer == 0 ? 0.78f : 1.02f);

                float rootPhi = inner ? 1.05f : 0.42f;
                V dirXZ = new(MathF.Sin(az), 0f, MathF.Cos(az));
                V sideXZ = new(MathF.Cos(az), 0f, -MathF.Sin(az));

                V p0 = SkullPoint(sc, m.SkullRx + radiusBoost * 0.6f, m.SkullRy + 0.014f, m.SkullRz + radiusBoost * 0.6f, rootPhi, az);
                float volOut = Math.Clamp(spec.Volume, 0.02f, 0.08f) * (isWolfBob ? 0.62f : 0.55f);

                // Smooth S-curve wave for long cascading hair, or rounded crown + jagged wolf flick for bob
                float waveSign = (i % 2 == 0 ? 1f : -1f);
                float sWave = isWolfBob ? 0.012f * waveSign : 0.028f * bk.Curl * waveSign;
                float tipFlick = isWolfBob
                    ? (underLayer ? 0.036f : 0.026f) // iconic wolf-cut outward flick
                    : -0.016f * bk.Curl; // soft inward/S-curl tip for long hair

                V p1 = new(
                    sc.X + dirXZ.X * (m.SkullRx + radiusBoost + volOut),
                    sc.Y - len * 0.25f,
                    sc.Z + dirXZ.Z * (m.SkullRz + radiusBoost + volOut) - 0.012f);

                V p2 = new(
                    sc.X + dirXZ.X * (m.SkullRx + radiusBoost + volOut * (isWolfBob ? 1.1f : 1.35f)) + sideXZ.X * sWave,
                    sc.Y - len * 0.66f,
                    sc.Z + dirXZ.Z * (m.SkullRz + radiusBoost + volOut * (isWolfBob ? 0.9f : 1.25f)) - 0.022f + sideXZ.Z * sWave);

                V p3 = new(
                    sc.X + dirXZ.X * (m.SkullRx + radiusBoost + volOut * 1.15f + tipFlick) - sideXZ.X * sWave * 0.85f,
                    sc.Y - len,
                    sc.Z + dirXZ.Z * (m.SkullRz + radiusBoost + volOut * 1.10f + tipFlick) - 0.015f - sideXZ.Z * sWave * 0.85f);

                int segs = isWolfBob ? 14 : 22;
                var pts = SampleCubic(p0, p1, p2, p3, segs);
                for (int k = 1; k <= segs; k++)
                {
                    float vf = (float)k / segs;
                    // Add gentle natural S-wave ripple along long locks
                    if (!isWolfBob)
                    {
                        float ripple = MathF.Sin(vf * MathF.Tau * 1.25f + i * 0.7f) * 0.012f * vf * bk.Curl;
                        pts[k] += sideXZ * ripple + dirXZ * (MathF.Cos(vf * MathF.Tau + i * 0.5f) * 0.008f * vf);
                    }
                    pts[k] = PushOutsideSkull(pts[k], m, 0.012f + radiusBoost * 0.4f);
                    pts[k] = PushOutsideBody(pts[k], m, 0.018f + (inner ? 0f : 0.010f));
                }

                float width = baseW * (0.88f + 0.24f * centerBias) * (inner ? 0.92f : 1.0f);
                var ws = new float[segs + 1];
                var ts = new float[segs + 1];
                var tws = new float[segs + 1];
                for (int k = 0; k <= segs; k++)
                {
                    float vf = (float)k / segs;
                    float swell = 0.62f + 0.48f * MathF.Sin(MathF.Pow(vf, 0.7f) * MathF.PI * 0.88f);
                    float taper = 1f - MathF.Pow(vf, isWolfBob ? 2.1f : 2.8f);
                    ws[k] = width * swell * taper;
                    ts[k] = baseT * (0.65f + 0.40f * MathF.Sin(vf * MathF.PI * 0.82f)) * (1f - MathF.Pow(vf, 2.8f));
                    tws[k] = MathF.Sin(vf * MathF.PI) * 0.16f * waveSign;
                }

                var chain = ClosestChain(chains, WrapAngle(az));
                float u0 = (i % 4) * 0.25f;
                AddRibbonLock(mb, pts, ws, ts, tws, u0, u0 + 0.25f, sc, vf => SkinToChain(headBone, chain, vf, pts[(int)(vf * segs)].Y));
            }
        }
    }

    static void GenerateFlyaways(MeshBuilder mb, HairSpec spec, BodyMetrics m, int headBone, Random rng, bool isWolfBob)
    {
        int count = Math.Clamp(spec.Flyaways, 0, 10);
        if (count == 0) return;
        V sc = m.SkullCenter;

        for (int i = 0; i < count; i++)
        {
            bool ahoge = i == 0;
            float side = (i % 2 == 0) ? 1f : -1f;
            V p0, p1, p2, p3;
            if (ahoge)
            {
                // Graceful curved crown ahoge wisp
                p0 = new(sc.X - 0.005f, m.CrownY + 0.008f, sc.Z + 0.01f);
                p1 = new(sc.X + 0.015f, m.CrownY + 0.058f, sc.Z + 0.015f);
                p2 = new(sc.X + 0.052f, m.CrownY + 0.052f, sc.Z + 0.005f);
                p3 = new(sc.X + 0.068f, m.CrownY + 0.015f, sc.Z - 0.008f);
            }
            else
            {
                float az = side * float.Lerp(0.85f, 2.35f, (float)i / count);
                float len = isWolfBob ? 0.12f : 0.22f;
                p0 = SkullPoint(sc, m.SkullRx + 0.015f, m.SkullRy + 0.014f, m.SkullRz + 0.014f, 0.72f, az);
                V dir = new(MathF.Sin(az), 0, MathF.Cos(az));
                p1 = p0 + dir * 0.025f - new V(0, len * 0.25f, 0);
                p2 = p0 + dir * 0.042f - new V(0, len * 0.68f, 0);
                p3 = p0 + dir * 0.032f - new V(0, len, 0);
            }

            const int segs = 10;
            var pts = SampleCubic(p0, p1, p2, p3, segs);
            var ws = new float[segs + 1];
            var ts = new float[segs + 1];
            var tws = new float[segs + 1];
            for (int k = 0; k <= segs; k++)
            {
                float vf = (float)k / segs;
                float taper = 1f - MathF.Pow(vf, 1.8f);
                ws[k] = 0.010f * (0.6f + 0.5f * MathF.Sin(vf * MathF.PI)) * taper;
                ts[k] = 0.0055f * taper;
                tws[k] = 0.2f * vf * side;
            }
            AddRibbonLock(mb, pts, ws, ts, tws, 0.25f, 0.50f, sc, _ => (headBone, 1f, 0, 0f));
        }
    }

    static void AddRibbonLock(
        MeshBuilder mb,
        V[] pts,
        float[] widths,
        float[] thicknesses,
        float[] twists,
        float uMin,
        float uMax,
        V refCenter,
        Func<float, (int b0, float w0, int b1, float w1)> skinAtV)
    {
        int n = pts.Length - 1;
        if (n < 2) return;

        // 6-vertex closed lenticular cross-section per ring (smooth front ridge, crisp bevels, solid back thickness)
        const int cs = 6;
        int baseV = mb.Vertices.Count;
        float[] uFrac = [0f, 0.26f, 0.50f, 0.74f, 1.0f, 0.50f];

        V prevFwd = V.Zero;
        for (int i = 0; i <= n; i++)
        {
            float vf = (float)i / n;
            V p = pts[i];
            V tang = i == 0 ? pts[1] - pts[0]
                : i == n ? pts[n] - pts[n - 1]
                : pts[i + 1] - pts[i - 1];
            tang = tang.LengthSquared() > 1e-10f ? V.Normalize(tang) : -V.UnitY;

            V outDir = new(p.X - refCenter.X, (p.Y - refCenter.Y) * 0.25f, p.Z - refCenter.Z);
            if (outDir.LengthSquared() < 1e-5f) outDir = V.UnitZ;
            outDir = V.Normalize(outDir);

            // Orthogonalize outward normal against tangent & keep frame continuous
            V fwd = outDir - tang * V.Dot(outDir, tang);
            if (fwd.LengthSquared() < 1e-6f) fwd = prevFwd.LengthSquared() > 1e-6f ? prevFwd : V.UnitZ;
            fwd = V.Normalize(fwd);
            if (prevFwd.LengthSquared() > 1e-6f && V.Dot(fwd, prevFwd) < 0) fwd = -fwd;
            prevFwd = fwd;

            V right = V.Normalize(V.Cross(fwd, tang));
            // Apply twist around tangent
            float tw = twists[i];
            if (MathF.Abs(tw) > 1e-4f)
            {
                float c = MathF.Cos(tw), s = MathF.Sin(tw);
                V r2 = right * c + fwd * s;
                V f2 = fwd * c - right * s;
                right = r2; fwd = f2;
            }

            float hw = MathF.Max(0.0004f, widths[i] * 0.5f);
            float ht = MathF.Max(0.0003f, thicknesses[i] * 0.5f);
            var (b0, w0, b1, w1) = skinAtV(vf);

            V[] ringOffsets =
            [
                -right * hw,
                -right * (hw * 0.48f) + fwd * (ht * 0.84f),
                fwd * ht,
                right * (hw * 0.48f) + fwd * (ht * 0.84f),
                right * hw,
                -fwd * (ht * 0.62f)
            ];
            V[] ringNormals =
            [
                V.Normalize(-right * 0.9f + fwd * 0.2f),
                V.Normalize(-right * 0.45f + fwd * 0.90f),
                fwd,
                V.Normalize(right * 0.45f + fwd * 0.90f),
                V.Normalize(right * 0.9f + fwd * 0.2f),
                -fwd
            ];

            for (int j = 0; j < cs; j++)
            {
                float u = uMin + (uMax - uMin) * uFrac[j];
                mb.AddVertex(p + ringOffsets[j], ringNormals[j], new Vector2(u, vf), b0, w0, b1, w1);
            }
        }

        // Stitch side quads (outward CCW: right X tang = -fwd, so ring-order 0->1->2->3->4->5 goes from -right over +fwd to +right, which is CCW when paired with next ring!)
        for (int i = 0; i < n; i++)
        {
            int r0 = baseV + i * cs;
            int r1 = baseV + (i + 1) * cs;
            for (int j = 0; j < cs; j++)
            {
                int jn = (j + 1) % cs;
                mb.AddQuad(r0 + j, r1 + j, r1 + jn, r0 + jn);
            }
        }

        // Cap tip cleanly at sharp point
        int tipRing = baseV + n * cs;
        var (tb0, tw0, tb1, tw1) = skinAtV(1f);
        V tipTan = V.Normalize(pts[n] - pts[n - 1]);
        int tipIdx = mb.AddVertex(pts[n] + tipTan * 0.003f, tipTan, new Vector2((uMin + uMax) * 0.5f, 1f), tb0, tw0, tb1, tw1);
        for (int j = 0; j < cs; j++)
        {
            int jn = (j + 1) % cs;
            mb.AddTri(tipRing + j, tipIdx, tipRing + jn);
        }
    }

    static ChainInfo ClosestChain(List<ChainInfo> chains, float az)
    {
        ChainInfo best = chains[0];
        float bestDiff = float.MaxValue;
        foreach (var c in chains)
        {
            float d = MathF.Abs(WrapAngle(az - c.Azimuth));
            if (d < bestDiff) { bestDiff = d; best = c; }
        }
        return best;
    }

    static (int b0, float w0, int b1, float w1) SkinToChain(int headBone, ChainInfo chain, float vf, float y)
    {
        if (vf <= 0.14f) return (headBone, 1f, 0, 0f);
        float t = Math.Clamp((vf - 0.14f) / 0.86f, 0f, 1f);
        int segs = chain.BoneIndices.Length;
        float pos = t * segs;
        int idx = (int)MathF.Floor(pos);
        float frac = pos - idx;
        if (idx <= 0) return (headBone, 1f - frac, chain.BoneIndices[0], frac);
        if (idx >= segs) return (chain.BoneIndices[segs - 1], 1f, 0, 0f);
        return (chain.BoneIndices[idx - 1], 1f - frac, chain.BoneIndices[idx], frac);
    }

    static V SkullPoint(V center, float rx, float ry, float rz, float phi, float az) =>
        center + new V(MathF.Sin(phi) * MathF.Sin(az) * rx, MathF.Cos(phi) * ry, MathF.Sin(phi) * MathF.Cos(az) * rz);

    static V[] SampleCubic(V p0, V p1, V p2, V p3, int segs)
    {
        var pts = new V[segs + 1];
        for (int i = 0; i <= segs; i++)
        {
            float t = (float)i / segs, u = 1f - t;
            pts[i] = u * u * u * p0 + 3f * u * u * t * p1 + 3f * u * t * t * p2 + t * t * t * p3;
        }
        return pts;
    }

    static V PushOutsideSkull(V p, BodyMetrics m, float margin)
    {
        V d = p - m.SkullCenter;
        float rx = m.SkullRx + margin, ry = m.SkullRy + margin, rz = m.SkullRz + margin;
        float q = (d.X * d.X) / (rx * rx) + (d.Y * d.Y) / (ry * ry) + (d.Z * d.Z) / (rz * rz);
        if (q < 1f && q > 1e-6f)
        {
            float s = 1f / MathF.Sqrt(q);
            return m.SkullCenter + d * s;
        }
        return p;
    }

    static V PushOutsideBody(V p, BodyMetrics m, float margin)
    {
        // Keep hair smoothly outside neck, upper torso, waist, and hips
        if (p.Y < m.HipsY - 0.16f || p.Y > m.NeckY + 0.04f) return p;

        float rx, rz, cz = m.BackSpineZ;
        if (p.Y > m.UpperChestY + 0.05f)
        {
            float t = Math.Clamp((p.Y - (m.UpperChestY + 0.05f)) / MathF.Max(0.03f, m.NeckY - m.UpperChestY), 0f, 1f);
            rx = float.Lerp(m.ChestRadiusX * 1.05f, m.NeckRadius * 1.15f, t) + margin;
            rz = float.Lerp(0.105f, m.NeckRadius * 1.15f, t) + margin;
        }
        else if (p.Y > m.WaistY)
        {
            float t = Math.Clamp((p.Y - m.WaistY) / MathF.Max(0.04f, m.UpperChestY - m.WaistY), 0f, 1f);
            rx = float.Lerp(m.WaistRadiusX, m.ChestRadiusX * 1.06f, t) + margin;
            rz = float.Lerp(0.088f, MathF.Max(0.105f, m.BustFrontZ), t) + margin;
        }
        else
        {
            float t = Math.Clamp((m.WaistY - p.Y) / MathF.Max(0.05f, m.WaistY - (m.HipsY - 0.08f)), 0f, 1f);
            rx = float.Lerp(m.WaistRadiusX, m.HipRadiusX * 1.02f, t) + margin;
            rz = float.Lerp(0.088f, 0.115f, t) + margin;
        }

        float dx = p.X, dz = p.Z - cz;
        float q = (dx * dx) / (rx * rx) + (dz * dz) / (rz * rz);
        if (q < 1f && q > 1e-6f)
        {
            float s = 1f / MathF.Sqrt(q);
            return new V(dx * s, p.Y, cz + dz * s);
        }
        return p;
    }

    static float WrapAngle(float a)
    {
        while (a > MathF.PI) a -= MathF.Tau;
        while (a < -MathF.PI) a += MathF.Tau;
        return a;
    }

    static (int[] pixels, int w, int h) BuildHairTexture(int w, int h, int baseRgb, int tipRgb, int ringRgb, int seed)
    {
        var pixels = new int[w * h];
        var rng = new Random(seed + 409);
        // Precompute multi-frequency vertical strand profile (silky smooth vertical fibers)
        var strandFine = new float[w];
        var strandMed = new float[w];
        for (int x = 0; x < w; x++)
        {
            float u = (float)x / w;
            float s1 = MathF.Sin(u * MathF.Tau * 32f) * 0.35f + MathF.Sin(u * MathF.Tau * 76f + 1.3f) * 0.25f;
            float s2 = MathF.Sin(u * MathF.Tau * 144f + 2.7f) * 0.22f + ((float)rng.NextDouble() - 0.5f) * 0.18f;
            // Subtle lock-edge ambient darkening at u = 0, 0.25, 0.5, 0.75, 1.0
            float cell = (u * 4f) % 1f;
            float edge = MathF.Sin(cell * MathF.PI); // 0 at edges, 1 in center
            strandFine[x] = 0.88f + 0.12f * edge + 0.06f * (s1 + s2);
            strandMed[x] = 0.5f + 0.5f * MathF.Sin(u * MathF.Tau * 16f + 0.4f);
        }

        for (int y = 0; y < h; y++)
        {
            float v = (float)y / (h - 1);
            // Smooth root shadow -> luminous mid -> two-tone tip gradient
            float tipBlend = Math.Clamp((v - 0.42f) / 0.56f, 0f, 1f);
            tipBlend = tipBlend * tipBlend * (3f - 2f * tipBlend);
            int rowBase = RecipeColor.Lerp(baseRgb, tipRgb, tipBlend);
            float rootShade = 0.86f + 0.14f * Math.Clamp(v / 0.16f, 0f, 1f);

            for (int x = 0; x < w; x++)
            {
                float strand = strandFine[x] * rootShade;
                // Subtle anime jagged shine band near v ~ 0.27 (complements dynamic shader HairRing)
                float jag = 0.025f * MathF.Sin((float)x / w * MathF.Tau * 24f) + 0.014f * MathF.Cos((float)x / w * MathF.Tau * 40f);
                float ringDist = MathF.Abs(v - (0.27f + jag));
                float ringAmt = Math.Clamp(1f - ringDist / 0.042f, 0f, 1f);
                ringAmt = ringAmt * ringAmt * (0.20f + 0.14f * strandMed[x]);

                int c = RecipeColor.Scale(rowBase, strand);
                if (ringAmt > 0.005f) c = RecipeColor.Lerp(c, ringRgb, ringAmt);
                pixels[y * w + x] = RecipeColor.WithAlpha(c, 255);
            }
        }
        return (pixels, w, h);
    }
}
