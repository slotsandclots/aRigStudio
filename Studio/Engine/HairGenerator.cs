namespace Studio;

public static class HairGenerator
{
    readonly record struct ChainInfo(string Name, float Azimuth, int[] BoneIndices, V[] BonePositions, float RootY, float TipY);
    readonly record struct Skin4(int B0, float W0, int B1, float W1, int B2, float W2, int B3, float W3);

    public static void Generate(Rig rig, CharacterRecipe recipe, BodyMetrics m)
    {
        var spec = recipe.Hair ?? new HairSpec();
        var rng = new Random(spec.Seed);
        int headBone = m.BoneIdx("head");

        int mainRgb = RecipeColor.Parse(spec.Color, 0xD8CCE8);
        int tipRgb = RecipeColor.Parse(spec.Tip, RecipeColor.Scale(mainRgb, 0.72f));
        int ringRgb = RecipeColor.Parse(spec.HighlightColor, 0xFFFFFF);
        int ringSecRgb = RecipeColor.Parse(spec.HighlightSecondary, 0);
        int shadowTint = RecipeColor.Scale(mainRgb, 0.56f);

        bool isWolfBob = spec.Style.Equals("wolfbob", StringComparison.OrdinalIgnoreCase)
            || spec.Style.Equals("bob", StringComparison.OrdinalIgnoreCase)
            // Hair that ends above the shoulder blades hangs as a bob. The long curtain
            // folds up on itself when it is squeezed into so short a drop.
            || spec.Style.Equals("long", StringComparison.OrdinalIgnoreCase) && spec.Back.Length < 0.36f;
        bool isPonytail = spec.Style.Equals("ponytail", StringComparison.OrdinalIgnoreCase);
        bool isTwintails = spec.Style.Equals("twintails", StringComparison.OrdinalIgnoreCase);

        // 1) Create smooth, well-placed Hair Bone Chains appended to rig.Base + register SpringChains
        var chains = isPonytail
            ? BuildPonytailChains(rig, spec, m)
            : isTwintails
                ? BuildTwintailChains(rig, spec, m)
                : BuildHairBoneChains(rig, spec, m, headBone, isWolfBob);

        // 2) Build main hair surface (recessed scalp under-cap + radiating crown/back curtains + bangs + side locks)
        var mainMb = new MeshBuilder();
        AddScalpCap(mainMb, m, headBone, spec);

        // The cap, fringe, and upper locks share the same skull measurements.
        GenerateBangs(mainMb, spec, m, headBone, rng, isWolfBob);

        // Face-framing side locks (clearing ears cleanly)
        GenerateSideLocks(rig, mainMb, spec, m, headBone, rng, isWolfBob, isPonytail || isTwintails);

        // Main back hair / ponytail / voluminous arched twin-tails
        if (isPonytail)
            GeneratePonytail(rig, mainMb, spec, m, headBone, chains, rng);
        else if (isTwintails)
            GenerateTwintails(rig, mainMb, spec, m, headBone, chains, rng);
        else
            GenerateBackLocks(mainMb, spec, m, headBone, chains, rng, isWolfBob, underLayer: false);

        // Leave the headband clear on twin tails.
        if (!isTwintails)
            GenerateFlyaways(mainMb, spec, m, headBone, isWolfBob);

        var (mainTex, tw, th) = BuildHairTexture(512, 512, mainRgb, tipRgb, ringRgb, spec.Seed);
        var mainStyle = new MaterialStyle
        {
            Roughness = 0.42f,
            Specular = 0.24f + spec.Gloss * 0.16f,
            Anisotropy = Math.Clamp(spec.Anisotropy, 0f, 1f),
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

        // 3) Optional contrasting under-hair layer (e.g. Vesper electric-teal #2FB5B0 under-hair)
        if (!string.IsNullOrWhiteSpace(spec.UnderColor) && spec.Back.UnderCount > 0)
        {
            int underRgb = RecipeColor.Parse(spec.UnderColor, 0x2FB5B0);
            int underTip = RecipeColor.Scale(underRgb, 0.85f);
            var underMb = new MeshBuilder();
            GenerateBackLocks(underMb, spec, m, headBone, chains, new Random(spec.Seed + 97), isWolfBob, underLayer: true);

            var (underTex, uw, uh) = BuildHairTexture(512, 512, RecipeColor.Lerp(mainRgb, underRgb, 0.55f), underTip, ringRgb, spec.Seed + 31);
            var underStyle = new MaterialStyle
            {
                Roughness = 0.40f,
                Specular = 0.30f,
                Anisotropy = Math.Clamp(spec.Anisotropy, 0f, 1f),
                Rim = 0.50f,
                RimColor = underRgb,
                ShadowTint = RecipeColor.Scale(underRgb, 0.55f),
                HairRing = Math.Clamp(spec.HairRing * 0.80f, 0f, 1f),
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
        int chainCount = Math.Clamp(spec.Springs.Chains, 4, 6);
        int segCount = Math.Clamp(spec.Springs.Segments, 3, 5);
        float backLen = Math.Clamp(spec.Back.Length, 0.20f, 1.15f);
        if (isWolfBob) backLen = Math.Clamp(backLen, 0.18f, 0.34f);

        var chains = new List<ChainInfo>(chainCount);
        V sc = m.SkullCenter;

        // Keep ALL hair bone chains cleanly distributed around the back curtain (clear of arms & front chest!)
        float[] azimuths = chainCount switch
        {
            4 => [MathF.PI * 0.64f, MathF.PI * 0.88f, -MathF.PI * 0.88f, -MathF.PI * 0.64f],
            5 => [MathF.PI * 0.64f, MathF.PI * 0.82f, MathF.PI, -MathF.PI * 0.82f, -MathF.PI * 0.64f],
            _ => [MathF.PI * 0.65f, MathF.PI * 0.78f, MathF.PI * 0.93f, -MathF.PI * 0.93f, -MathF.PI * 0.78f, -MathF.PI * 0.65f]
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
            bool outerSide = MathF.Abs(az) < MathF.PI * 0.72f;
            float len = outerSide ? backLen * 0.88f : backLen;
            V rootDir = new(MathF.Sin(az), 0f, MathF.Cos(az));
            // Anchor chain roots behind the nape/occiput so the upper crown stays locked solidly to head!
            V rootPos = new(
                sc.X + rootDir.X * (m.SkullRx + 0.020f),
                m.NeckY + 0.03f,
                sc.Z + rootDir.Z * (m.SkullRz + 0.025f) - 0.015f);
            rootPos = PushOutsideBody(rootPos, m, 0.030f);

            var bIndices = new int[segCount];
            var bPositions = new V[segCount];
            var bNames = new string[segCount];

            string parentName = "head";
            V parentWorld = m.Bone("head");

            for (int s = 0; s < segCount; s++)
            {
                float frac = (s + 1f) / segCount;
                float dropY = len * 0.86f * frac;
                // Gentle vertical drape cleanly behind upper back & hips (NO outward flare!)
                V pos = new(
                    rootPos.X + rootDir.X * (0.016f * frac),
                    rootPos.Y - dropY,
                    rootPos.Z - 0.025f - 0.018f * MathF.Sin(frac * MathF.PI * 0.75f));
                pos = PushOutsideBody(pos, m, 0.032f);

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
                Stiffness = Math.Clamp(spec.Springs.Stiffness, 0.35f, 0.65f),
                Drag = Math.Clamp(spec.Springs.Drag, 0.28f, 0.50f),
                Gravity = Math.Clamp(spec.Springs.Gravity, 0.35f, 0.65f),
                Radius = 0.018f,
                MaxAngle = isWolfBob ? 26f : 32f
            });
        }

        return chains;
    }

    static float Smooth(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    // All crown layers use the same ellipsoid. Distances are offsets in metres
    // from the measured skull, with the cap inside the swept locks.
    static float CapLift(HairSpec spec) => 0.006f + Math.Clamp(spec.Volume, 0.01f, 0.07f) * 0.085f;

    static V CrownPoint(BodyMetrics m, float lift, float phi, float az) =>
        SkullPoint(m.SkullCenter, m.SkullRx + lift, m.SkullRy + lift + 0.008f * (1f - Smooth(phi / 1.35f)), m.SkullRz + lift, phi, az);

    static void AddScalpCap(MeshBuilder mb, BodyMetrics m, int headBone, HairSpec spec)
    {
        float lift = CapLift(spec);
        const int rings = 16, segs = 48;
        // The inside needs a surface of its own: seen past the fringe, an open shell shows
        // only the dark back of its outline.
        foreach (bool inside in new[] { false, true })
        {
        if (inside) lift -= 0.002f;
        int pole = mb.AddVertex(CrownPoint(m, lift, 0f, 0f), inside ? -V.UnitY : V.UnitY, new Vector2(0.5f, 0f), headBone);
        for (int i = 1; i <= rings; i++)
        {
            float v = (float)i / rings;
            for (int j = 0; j <= segs; j++)
            {
                float u = (float)j / segs;
                float az = (u - 0.5f) * MathF.Tau;
                float front = MathF.Cos(az);
                float maxPhi = front > 0
                    ? float.Lerp(1.64f, 1.04f, front * front)
                    : float.Lerp(1.64f, 2.34f, -front);
                // Roll the hairline inward under the fringe and temples.
                float inset = 0.009f * Smooth((v - 0.78f) / 0.22f);
                V pos = CrownPoint(m, lift - inset, v * maxPhi, az);
                int c = mb.AddVertex(pos, inside ? m.SkullCenter - pos : pos - m.SkullCenter, new Vector2(u, v * 0.36f), headBone);
                if (j == 0) continue;
                if (inside)
                {
                    if (i == 1) mb.AddTri(pole, c, c - 1);
                    else mb.AddQuad(c - segs - 2, c - segs - 1, c, c - 1);
                    continue;
                }
                if (i == 1) mb.AddTri(pole, c - 1, c);
                else mb.AddQuad(c - segs - 2, c - 1, c, c - segs - 1);
            }
        }
        }
    }

    static void GenerateBangs(MeshBuilder mb, HairSpec spec, BodyMetrics m, int headBone, Random rng, bool isWolfBob)
    {
        var b = spec.Bangs;
        int count = Math.Clamp(b.Count, 6, 16);
        float spread = Math.Clamp(b.Spread, 42f, 92f) * MathF.PI / 180f;
        float part = b.Part * MathF.PI / 180f;
        float width = Math.Clamp(b.Width, 0.020f, 0.055f);
        float thick = Math.Clamp(b.Thick, 0.008f, 0.020f);
        bool choppy = isWolfBob || b.Choppy;
        float lift = CapLift(spec);

        for (int i = 0; i < count; i++)
        {
            float t = 2f * i / (count - 1) - 1f;
            float az = t * spread;
            float side = az >= part ? 1f : -1f;
            float variation = (float)rng.NextDouble() - 0.5f;
            float sweep = side * (choppy ? 0.075f : 0.16f) + variation * 0.14f;
            if (b.Blunt) sweep *= 0.14f;
            float layer = (i % 3) switch { 0 => 0.5f, 1 => 0f, _ => 1f };
            AddFringeLock(false);
            if (!b.Blunt && i > 0 && i < count - 1 && i % 3 == 2)
                AddFringeLock(true);

            void AddFringeLock(bool accent)
            {
                // Stagger tips near the brows, leaving the eye openings clear.
                // Only the locks outside the eye corners fall towards the cheeks.
                float temple = Smooth((MathF.Abs(az + sweep) - 0.62f) / 0.54f);
                float tipY;
                if (b.Blunt)
                {
                    // Keep a nearly level cut with a slight drop at the temples.
                    float midBrowEye = float.Lerp(m.EyeY, m.BrowY, 0.5f);
                    tipY = float.Lerp(midBrowEye + 0.002f, m.EyeY - 0.007f, t * t * 0.60f)
                        + (i % 2 == 0 ? 0.0022f : -0.0022f);
                }
                else
                {
                    float partLift = MathF.Exp(-22f * (az - part) * (az - part));
                    tipY = m.EyeY + (m.BrowY - m.EyeY) * (choppy ? 0.65f : 0.70f)
                        + (layer - 0.5f) * (choppy ? 0.018f : 0.010f)
                        + variation * 0.013f + partLift * 0.010f - temple * 0.051f;
                    if (accent) tipY -= 0.009f;
                }
                tipY = MathF.Max(tipY, m.EyeY + 0.013f - temple * 0.055f);
                float endPhi = MathF.Acos(Math.Clamp((tipY - m.SkullCenter.Y) / (m.SkullRy + lift), -1f, 1f));

                const int segs = 22;
                var pts = new V[segs + 1];
                var ws = new float[segs + 1];
                var ts = new float[segs + 1];
                var tws = new float[segs + 1];
                for (int k = 0; k <= segs; k++)
                {
                    float v = (float)k / segs;
                    float phi = float.Lerp(0.045f, endPhi, v);
                    float fan = Smooth((v - 0.25f) / 0.75f);
                    float arch = MathF.Sin(v * MathF.PI);
                    float angle = az + part * 0.52f * (1f - fan) + sweep * v * v * v;
                    angle -= side * (choppy ? 0.055f : 0.08f) * arch;
                    if (accent) angle += side * float.Lerp(0.06f, 0.135f, fan);
                    // Give every other lock its own depth from just below the crown, so
                    // neighbours lie over one another instead of cutting through.
                    float radius = lift + 0.006f * arch + (accent ? 0.0125f : layer * 0.0095f) * Smooth(v / 0.22f) - 0.002f;
                    radius -= 0.005f * (1f - temple) * Smooth((v - 0.77f) / 0.23f);
                    pts[k] = CrownPoint(m, radius, phi, angle);

                    // Blunt locks retain some width at the cut edge.
                    float taper = 1f - MathF.Pow(v, accent ? 2.5f : (choppy ? 3.4f : 4.6f));
                    float widthTaper = b.Blunt ? 1f - 0.78f * MathF.Pow(v, 3.4f) : taper;
                    float body = MathF.Sin(phi) * widthTaper;
                    ws[k] = width * (b.Blunt ? 1.18f : 1f) * (accent ? 0.66f : (choppy ? 1.46f : 1.55f) + variation * 0.49f) * body;
                    ts[k] = thick * (0.30f + 0.42f * arch) * taper * (accent ? 0.60f : 1f);
                    tws[k] = -side * 0.13f * v;
                }
                float u0 = (i % 4) * 0.25f;
                AddRibbonLock(mb, pts, ws, ts, tws, u0, u0 + 0.25f, m.SkullCenter,
                    _ => new Skin4(headBone, 1f, 0, 0, 0, 0, 0, 0), vScale: b.Blunt ? 0.52f : 1f, curl: _ => 1.35f / (m.SkullRx + lift));
            }
        }
    }

    static void GenerateSideLocks(Rig rig, MeshBuilder mb, HairSpec spec, BodyMetrics m, int headBone, Random rng, bool isWolfBob, bool tiedStyle)
    {
        var s = spec.Sides;
        int total = Math.Max(2, s.Count);
        int perSide = Math.Max(1, total / 2);
        float len = Math.Clamp(s.Length, 0.16f, 0.48f);
        float width = Math.Clamp(s.Width, 0.020f, 0.062f);
        float thick = Math.Clamp(s.Thick, 0.009f, 0.020f);
        V sc = m.SkullCenter;

        for (int side = -1; side <= 1; side += 2)
        {
            var swing = AddSideChain(rig, spec, m, side, tiedStyle ? 0.99f : 1.30f, len * (isWolfBob ? 0.96f : 0.97f), isWolfBob);
            for (int i = 0; i < perSide; i++)
            {
                float frac = perSide == 1 ? 0.5f : (float)i / (perSide - 1);
                // Keep the shorter tendrils on tied styles in front of the ears.
                float az = side * (tiedStyle ? float.Lerp(0.86f, 1.12f, frac) : float.Lerp(1.12f, 1.49f, frac));
                float lockLen = len * (isWolfBob ? float.Lerp(0.84f, 1.08f, frac) : float.Lerp(0.82f, 1.12f, frac));
                float curlIn = s.Curl * (isWolfBob ? (i == 0 ? 0.018f : -0.012f) : 0.026f);
                const float earClear = 0.024f;

                float lift = CapLift(spec);
                V p0 = CrownPoint(m, lift - 0.002f, 0.09f, az);
                V p1 = CrownPoint(m, lift + (tiedStyle ? 0.017f : 0.011f), 0.78f, az + side * 0.07f); // Clear of the fringe it crosses.
                V p2 = new(
                    sc.X + MathF.Sin(az) * (m.SkullRx + earClear + 0.004f),
                    m.EyeY - 0.03f,
                    sc.Z + MathF.Cos(az) * (m.SkullRz + 0.016f) + 0.014f);
                V p3 = new(
                    sc.X + MathF.Sin(az) * (m.SkullRx + 0.022f) - side * curlIn * 0.55f,
                    sc.Y - lockLen * 0.68f,
                    sc.Z + MathF.Cos(az) * (m.SkullRz + 0.015f) + 0.026f);
                V p4 = new(
                    sc.X + MathF.Sin(az) * (m.SkullRx + 0.010f) - side * curlIn * 1.05f,
                    sc.Y - lockLen,
                    sc.Z + MathF.Cos(az) * (m.SkullRz + 0.010f) + (isWolfBob ? 0.018f : 0.036f));

                const int segs = 28;
                var pts = SampleCatmullRom([p0, p1, p2, p3, p4], segs);
                for (int k = 1; k <= segs; k++)
                {
                    float v = (float)k / segs;
                    float bow = MathF.Sin(v * MathF.Tau) * Smooth(v / 0.4f);
                    pts[k].X += side * bow * (isWolfBob ? 0.009f : 0.005f);
                    pts[k].Z += (0.014f - 0.008f * frac) * Smooth((v - 0.36f) / 0.26f);
                    pts[k] = PushOutsideSkull(pts[k], m, lift + 0.012f * Smooth(k / 4f));
                    pts[k] = PushOutsideBody(pts[k], m, 0.020f);
                }
                // Clearing the shoulder point by point leaves an elbow in the strand. Ease it out.
                for (int pass = 0; pass < 24; pass++)
                    for (int k = segs / 2; k < segs; k++)
                        pts[k] = V.Lerp(pts[k], (pts[k - 1] + pts[k + 1]) / 2, .5f);

                // A sudden change in shoulder clearance can push a single ring
                // sideways. Smooth the lower curve while retaining body clearance.
                for (int pass = 0; pass < 6; pass++)
                    for (int k = segs / 2; k < segs; k++)
                    {
                        V mid = (pts[k - 1] + pts[k + 1]) * 0.5f;
                        mid.Y = pts[k].Y;
                        pts[k] = PushOutsideBody(V.Lerp(pts[k], mid, 0.8f), m, 0.020f);
                    }

                var ws = new float[segs + 1];
                var ts = new float[segs + 1];
                var tws = new float[segs + 1];
                for (int k = 0; k <= segs; k++)
                {
                    float vf = (float)k / segs;
                    float body = 0.62f + 0.48f * MathF.Sin(vf * MathF.PI * 0.85f);
                    float taper = 1f - MathF.Pow(vf, 2.3f);
                    ws[k] = width * body * taper * float.Lerp(0.08f, 1f, Smooth(vf / 0.32f));
                    ts[k] = thick * (0.65f + 0.40f * MathF.Sin(vf * MathF.PI * 0.8f)) * (1f - MathF.Pow(vf, 2.8f));
                    tws[k] = side * 0.14f * vf;
                }

                float u0 = ((i + (side > 0 ? 0 : 2)) % 4) * 0.25f;
                AddRibbonLock(mb, pts, ws, ts, tws, u0, u0 + 0.25f, sc, vf =>
                {
                    // Pass from the head through each joint of the strand in turn, by height.
                    int n = swing.BoneIndices.Length;
                    float at = Math.Clamp((swing.RootY - pts[(int)MathF.Round(vf * segs)].Y) / MathF.Max(0.02f, swing.RootY - swing.TipY) * n, 0f, n);
                    int k = Math.Min(n - 1, (int)at);
                    float w = at - k;
                    return new Skin4(k == 0 ? headBone : swing.BoneIndices[k - 1], 1f - w, swing.BoneIndices[k], w, 0, 0, 0, 0);
                });
            }
        }
    }

    // The strands beside the face hang from their own joints. Fixed to the head
    // they stick out like wire as soon as it nods.
    static ChainInfo AddSideChain(Rig rig, HairSpec spec, BodyMetrics m, int side, float azimuth, float length, bool isWolfBob)
    {
        const int joints = 3;
        string name = side > 0 ? "hair_side_L" : "hair_side_R";
        V sc = m.SkullCenter;
        float x = MathF.Abs(MathF.Sin(azimuth)), z = MathF.Cos(azimuth);
        V root = new(sc.X + side * x * (m.SkullRx + 0.028f), m.EyeY - 0.025f, sc.Z + z * (m.SkullRz + 0.016f) + 0.018f);
        V tip = new(sc.X + side * x * (m.SkullRx + 0.010f), sc.Y - length, sc.Z + z * (m.SkullRz + 0.010f) + (isWolfBob ? 0.030f : 0.046f));
        var names = new string[joints];
        var ids = new int[joints];
        var at = new V[joints];
        string parent = "head";
        V from = m.Bone("head");
        for (int k = 0; k < joints; k++)
        {
            names[k] = $"{name}_{k}";
            ids[k] = rig.Base.Count;
            at[k] = V.Lerp(root, tip, (float)k / joints);
            rig.Base.Add(new Joint(names[k], parent, at[k] - from));
            rig.Rest[names[k]] = at[k];
            (parent, from) = (names[k], at[k]);
        }
        rig.Springs.Add(new SpringChain
        {
            Name = name, Bones = names, Radius = 0.012f, MaxAngle = 30f,
            Stiffness = Math.Clamp(spec.Springs.Stiffness, 0.35f, 0.60f),
            Drag = Math.Clamp(spec.Springs.Drag, 0.30f, 0.50f),
            Gravity = Math.Clamp(spec.Springs.Gravity, 0.40f, 0.65f)
        });
        return new ChainInfo(name, side * azimuth, ids, at, root.Y, tip.Y);
    }

    static List<ChainInfo> BuildPonytailChains(Rig rig, HairSpec spec, BodyMetrics m)
    {
        // 6x4 high cascading ponytail bone chains erupting from high back crown down past mid-thigh
        int segCount = Math.Clamp(spec.Springs.Segments, 3, 5);
        float len = Math.Clamp(spec.Back.Length, 0.65f, 1.25f);
        V sc = m.SkullCenter;
        V tiePos = new(0f, m.CrownY - 0.016f, sc.Z - m.SkullRz * 0.78f - 0.015f);

        string[] names = ["pony_L0", "pony_L1", "pony_CL", "pony_CR", "pony_R1", "pony_R0"];
        float[] fanX = [0.22f, 0.13f, 0.045f, -0.045f, -0.13f, -0.22f];
        float[] fanAz = [0.65f, 0.38f, 0.12f, -0.12f, -0.38f, -0.65f];
        var chains = new List<ChainInfo>(names.Length);

        for (int c = 0; c < names.Length; c++)
        {
            var bIndices = new int[segCount];
            var bPositions = new V[segCount];
            var bNames = new string[segCount];
            string parentName = "head";
            V parentWorld = m.Bone("head");

            for (int s = 0; s < segCount; s++)
            {
                float frac = (s + 1f) / segCount;
                float archLift = 0.055f * MathF.Sin(frac * MathF.PI * 0.55f) * (1f - frac);
                float dropY = len * 0.90f * MathF.Pow(frac, 1.10f) - archLift;
                float spreadX = fanX[c] * MathF.Pow(frac, 0.85f);
                float sweepZ = -0.095f - 0.165f * MathF.Sin(Math.Clamp(frac * 1.15f, 0f, 1f) * MathF.PI * 0.55f) - 0.045f * frac;
                V pos = new(tiePos.X + spreadX, tiePos.Y - dropY, tiePos.Z + sweepZ);
                pos = PushOutsideBody(pos, m, 0.036f);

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

            chains.Add(new ChainInfo(names[c], fanAz[c], bIndices, bPositions, tiePos.Y, bPositions[^1].Y));
            rig.Springs.Add(new SpringChain
            {
                Name = names[c],
                Bones = bNames,
                Stiffness = Math.Clamp(spec.Springs.Stiffness, 0.35f, 0.65f),
                Drag = Math.Clamp(spec.Springs.Drag, 0.28f, 0.48f),
                Gravity = Math.Clamp(spec.Springs.Gravity, 0.35f, 0.62f),
                Radius = 0.018f,
                MaxAngle = 32f
            });
        }
        return chains;
    }

    static void GeneratePonytail(Rig rig, MeshBuilder mainMb, HairSpec spec, BodyMetrics m, int headBone, List<ChainInfo> chains, Random rng)
    {
        var bk = spec.Back;
        int lockCount = Math.Clamp(bk.Count, 12, 20);
        float baseLen = Math.Clamp(bk.Length, 0.72f, 1.22f);
        float baseW = Math.Clamp(bk.Width, 0.038f, 0.075f);
        float baseT = Math.Clamp(bk.Thick, 0.012f, 0.022f);
        V sc = m.SkullCenter;
        V tiePos = new(0f, m.CrownY - 0.016f, sc.Z - m.SkullRz * 0.78f - 0.015f);

        // Sculpted high hair-gather wrap bun & hair tie band at crown ponytail root
        mainMb.AddSphere(tiePos + new V(0f, 0.006f, -0.012f), 0.032f, 0.028f, 0.030f, 8, 12, headBone, new Vector2(0.5f, 0.08f));
        var tieMb = new MeshBuilder();
        int tieRgb = RecipeColor.Parse(spec.TieColor ?? spec.Band, 0x262234);
        V tieAxisX = V.UnitX;
        V tieAxisY = V.Normalize(new V(0f, 0.78f, 0.62f));
        tieMb.AddTorus(tiePos + new V(0f, 0.002f, -0.010f), tieAxisX, tieAxisY, 0.029f, 0.0085f, 22, 8, headBone);
        var tieStyle = new MaterialStyle { Roughness = 0.42f, Specular = 0.40f, Sheen = 0.50f, SheenColor = 0xD8C4F0, Rim = 0.42f };
        rig.Parts.Add(tieMb.ToSurface("acc_ponytail_tie", "Accessories", tieRgb, tieStyle));

        // Pulled-back crown strands smoothly sweeping from temples & nape into the high ponytail tie!
        for (int k = 0; k < 8; k++)
        {
            float frac = (float)k / 7f;
            float az = MathF.PI + (frac * 2f - 1f) * 1.45f;
            V r0 = SkullPoint(sc, m.SkullRx + 0.010f, m.SkullRy + 0.010f, m.SkullRz + 0.011f, 1.55f, az);
            V r1 = SkullPoint(sc, m.SkullRx + 0.013f, m.SkullRy + 0.013f, m.SkullRz + 0.014f, 0.95f, az);
            V r2 = V.Lerp(r1, tiePos, 0.58f) + new V(0f, 0.010f, -0.008f);
            var pullPts = SampleCatmullRom([r0, r1, r2, tiePos], 8);
            var pw = Enumerable.Range(0, 9).Select(i => 0.036f * (1f - 0.55f * (i / 8f))).ToArray();
            var pt = Enumerable.Range(0, 9).Select(i => 0.010f * (1f - 0.45f * (i / 8f))).ToArray();
            var ptw = new float[9];
            AddRibbonLock(mainMb, pullPts, pw, pt, ptw, (k % 4) * 0.25f, (k % 4) * 0.25f + 0.25f, sc, _ => new Skin4(headBone, 1f, 0, 0, 0, 0, 0, 0));
        }

        // 16 sculpted cascading ponytail ribbon locks arranged in a 3D rounded teardrop cylindrical bundle
        // (~22cm lush rounded mid-width, ZERO 50cm flat fan wall!) + 4 airy sweeping accent wisps past mid-thigh!
        int outerRingCount = Math.Max(8, lockCount * 5 / 8); // 10 locks in rounded outer teardrop shell
        int innerCoreCount = lockCount - outerRingCount;      // 6 locks in lush inner volume core
        for (int i = 0; i < lockCount; i++)
        {
            bool outerRing = i < outerRingCount;
            float ringA = outerRing
                ? MathF.Tau * i / outerRingCount
                : MathF.Tau * (i - outerRingCount + 0.5f) / Math.Max(1, innerCoreCount);
            float cosA = MathF.Cos(ringA); // +/- X around cylindrical teardrop
            float sinA = MathF.Sin(ringA); // +/- Z depth around cylindrical teardrop
            bool wispyAccent = outerRing && (i % 3 == 0);

            float vary = 1f + ((float)rng.NextDouble() - 0.5f) * Math.Clamp(bk.Vary, 0.08f, 0.22f);
            float len = baseLen * (wispyAccent ? 1.09f : outerRing ? 0.96f : 0.90f) * vary;
            float tipY = tiePos.Y - len;

            // Sculpted rounded teardrop radius profile: tight at high tie -> lush rounded fullness at shoulder/mid-back -> graceful airy tapered tips!
            float radScale = outerRing ? 1.0f : 0.52f;
            float rxArch = 0.036f * radScale;
            float rxUpper = 0.095f * radScale;
            float rxMid = (wispyAccent ? 0.132f : 0.110f) * radScale;
            float rxTip = (wispyAccent ? 0.155f : 0.088f) * radScale;

            float rzArch = 0.030f * radScale;
            float rzUpper = 0.064f * radScale;
            float rzMid = 0.072f * radScale;
            float rzTip = 0.056f * radScale;

            // Flowing centerline arching back from high crown tie & draping gracefully clear of torso & bunny pom-tail
            float zC0 = tiePos.Z - 0.012f;
            float zC1 = tiePos.Z - 0.082f;
            float zC2 = tiePos.Z - 0.165f;
            float zC3 = tiePos.Z - 0.215f;
            float zC4 = tiePos.Z - 0.195f;
            float zC5 = tiePos.Z - 0.165f;

            V p0 = tiePos + new V(cosA * 0.014f, 0.005f, sinA * 0.012f - 0.006f);
            V p1 = new(cosA * rxArch, tiePos.Y + 0.044f * (0.65f + 0.35f * MathF.Max(0f, -sinA)), zC1 + sinA * rzArch);
            V p2 = new(cosA * rxUpper, float.Lerp(tiePos.Y, tipY, 0.22f), zC2 + sinA * rzUpper);
            V p3 = new(cosA * rxMid, float.Lerp(tiePos.Y, tipY, 0.52f), zC3 + sinA * rzMid);
            V p4 = new(cosA * (rxMid * 0.96f), float.Lerp(tiePos.Y, tipY, 0.78f), zC4 + sinA * rzTip);
            V p5 = new(cosA * rxTip, tipY, zC5 + sinA * rzTip + (wispyAccent ? 0.025f : 0f));

            const int segs = 26;
            var pts = SampleCatmullRom([p0, p1, p2, p3, p4, p5], segs);
            for (int k = 1; k <= segs; k++)
            {
                float vf = (float)k / segs;
                float wave = MathF.Sin(vf * MathF.Tau * 1.2f + i * 0.8f) * (wispyAccent ? 0.016f : 0.009f) * vf;
                pts[k] += new V(wave, 0f, MathF.Cos(vf * MathF.Tau + i * 0.5f) * 0.007f * vf);
                pts[k] = PushOutsideSkull(pts[k], m, 0.016f);
                pts[k] = PushOutsideBody(pts[k], m, 0.036f);
            }

            float lockW = baseW * (wispyAccent ? 0.86f : outerRing ? 1.06f : 0.95f);
            var ws = new float[segs + 1];
            var ts = new float[segs + 1];
            var tws = new float[segs + 1];
            for (int k = 0; k <= segs; k++)
            {
                float vf = (float)k / segs;
                float rootRamp = Math.Clamp(0.32f + vf * 3.0f, 0.32f, 1.06f);
                float taper = 1f - MathF.Pow(Math.Clamp((vf - 0.14f) / 0.86f, 0f, 1f), wispyAccent ? 2.4f : 3.2f);
                ws[k] = lockW * rootRamp * taper;
                ts[k] = baseT * (0.58f + 0.42f * MathF.Sin(vf * MathF.PI * 0.85f)) * (1f - MathF.Pow(vf, 2.8f));
                tws[k] = cosA * 0.22f * vf;
            }

            var chain = ClosestChain(chains, cosA * 0.65f);
            float u0 = (i % 4) * 0.25f;
            V bundleCenter = new(0f, float.Lerp(tiePos.Y, tipY, 0.45f), zC3 + 0.04f);
            AddRibbonLock(mainMb, pts, ws, ts, tws, u0, u0 + 0.25f, bundleCenter, vf => SmoothSkinToChain(headBone, chain, vf));
        }
    }

    static List<ChainInfo> BuildTwintailChains(Rig rig, HairSpec spec, BodyMetrics m)
    {
        // 2 x (3 x 4) voluminous arched sweeping twin-tail bone chains: twintail_l_0..2 & twintail_r_0..2
        int segCount = Math.Clamp(spec.Springs.Segments, 3, 5);
        float len = Math.Clamp(spec.Back.Length, 0.55f, 1.05f);
        V sc = m.SkullCenter;
        var chains = new List<ChainInfo>(6);

        for (int side = 1; side >= -1; side -= 2)
        {
            string tag = side > 0 ? "l" : "r";
            V tiePos = new(side * (m.SkullRx + 0.022f), m.CrownY - 0.022f, sc.Z - 0.018f);

            float[] zOffs = [0.032f, -0.022f, -0.080f];
            float[] xBoosts = [0.055f, 0.095f, 0.035f];

            for (int c = 0; c < 3; c++)
            {
                string cName = $"twintail_{tag}_{c}";
                var bIndices = new int[segCount];
                var bPositions = new V[segCount];
                var bNames = new string[segCount];
                string parentName = "head";
                V parentWorld = m.Bone("head");

                for (int s = 0; s < segCount; s++)
                {
                    float frac = (s + 1f) / segCount;
                    float archUp = 0.080f * MathF.Sin(Math.Clamp(frac * 1.45f, 0f, 1f) * MathF.PI) * (1f - frac * 0.68f);
                    // Lush billowing S-wave outward sweep (widest around elbow/waist with graceful outward flare at tips!)
                    float sWave = 0.090f * MathF.Sin(frac * MathF.PI * 1.15f) + 0.125f * frac * frac;
                    float outX = side * ((0.140f + xBoosts[c]) * MathF.Sin(MathF.Pow(frac, 0.62f) * MathF.PI * 0.58f) + sWave);
                    float dropY = len * 0.86f * MathF.Pow(frac, 1.24f) - archUp;
                    float sweepZ = -0.055f * MathF.Sin(frac * MathF.PI * 0.85f) + zOffs[c] * MathF.Pow(frac, 0.72f);

                    V pos = Fall(new(tiePos.X + outX, tiePos.Y - dropY, tiePos.Z + sweepZ), tiePos, spec);
                    string bName = $"{cName}_{s}";
                    int idx = rig.Base.Count;
                    rig.Base.Add(new Joint(bName, parentName, pos - parentWorld));
                    rig.Rest[bName] = pos;

                    bIndices[s] = idx;
                    bPositions[s] = pos;
                    bNames[s] = bName;
                    parentName = bName;
                    parentWorld = pos;
                }

                float keyAz = side * (0.4f + c * 0.6f);
                chains.Add(new ChainInfo(cName, keyAz, bIndices, bPositions, tiePos.Y, bPositions[^1].Y));
                rig.Springs.Add(new SpringChain
                {
                    Name = cName,
                    Bones = bNames,
                    Stiffness = Math.Clamp(spec.Springs.Stiffness, 0.50f, 0.75f),
                    Drag = Math.Clamp(spec.Springs.Drag, 0.30f, 0.50f),
                    Gravity = Math.Clamp(spec.Springs.Gravity, 0.22f, 0.42f),
                    Radius = 0.022f,
                    MaxAngle = 26f
                });
            }
        }
        return chains;
    }

    // Draw in whatever reaches past the arch over the ear, and let it hang behind the shoulder.
    static V Fall(V p, V tie, HairSpec spec)
    {
        float sweep = Math.Clamp(spec.TailSweep, 0f, 1f), side = MathF.Sign(tie.X), reach = (p.X - tie.X) * side;
        // Slow down gradually. A hard stop would press every strand into one flat wall.
        const float room = 0.17f;
        if (reach > 0f) reach = float.Lerp(room * MathF.Tanh(reach / room), reach, sweep);
        p.X = tie.X + side * reach;
        if (p.Y > tie.Y) p.Y = tie.Y + (p.Y - tie.Y) * (0.5f + 0.5f * sweep);
        p.Z -= 0.05f * (1f - sweep) * Smooth((tie.Y - p.Y) / 0.18f);
        return p;
    }

    static void GenerateTwintails(Rig rig, MeshBuilder mainMb, HairSpec spec, BodyMetrics m, int headBone, List<ChainInfo> chains, Random rng)
    {
        var bk = spec.Back;
        int locksPerTail = Math.Clamp(bk.Count, 10, 14);
        float baseLen = Math.Clamp(bk.Length, 0.58f, 1.02f);
        float baseW = Math.Clamp(bk.Width, 0.048f, 0.088f);
        float baseT = Math.Clamp(bk.Thick, 0.015f, 0.026f);
        V sc = m.SkullCenter;

        // Sculpted crimson-and-white ruffled scrunchies at both high crown twin-tail ties!
        var scrunRedMb = new MeshBuilder();
        var scrunWhiteMb = new MeshBuilder();
        int redRgb = RecipeColor.Parse(spec.TieColor, 0xB81D32);
        int whiteRgb = RecipeColor.Parse(spec.TieAccentColor, 0xF5F6FA);

        for (int side = 1; side >= -1; side -= 2)
        {
            V tiePos = new(side * (m.SkullRx + 0.022f), m.CrownY - 0.022f, sc.Z - 0.018f);
            V tieDir = V.Normalize(new V(side * 0.85f, 0.52f, -0.10f));
            V tieUp = V.Normalize(V.Cross(V.UnitZ, tieDir));
            V tieFwd = V.Normalize(V.Cross(tieDir, tieUp));

            scrunRedMb.AddTorus(tiePos, tieUp, tieFwd, 0.032f, 0.013f, 24, 10, headBone);
            if (spec.RuffledTie)
            {
                AddRuffledRing(scrunWhiteMb, tiePos + tieDir * 0.012f, tieDir, tieUp, tieFwd, 0.034f, 0.020f, 14, headBone);
                AddRuffledRing(scrunWhiteMb, tiePos - tieDir * 0.008f, tieDir, tieUp, tieFwd, 0.030f, 0.015f, 14, headBone);
            }
            else // A plain tie: two smooth cords either side of the band.
                foreach (float along in new[] { 0.013f, -0.013f })
                    scrunWhiteMb.AddTorus(tiePos + tieDir * along, tieUp, tieFwd, 0.036f, 0.0045f, 28, 8, headBone);

            mainMb.AddSphere(tiePos + tieDir * 0.022f, 0.034f, 0.034f, 0.034f, 8, 10, headBone, new Vector2(0.5f, 0.05f));

            // 14 huge billowing outward S-wave twin-tail plumes per side (cloud-like volume + dramatic flared curved tips!)
            int countPerTail = Math.Max(14, locksPerTail);
            for (int i = 0; i < countPerTail; i++)
            {
                float ringA = MathF.Tau * i / countPerTail;
                float cosA = MathF.Cos(ringA);
                float sinA = MathF.Sin(ringA);
                bool outerSweep = i % 2 == 0;
                float vary = 1f + ((float)rng.NextDouble() - 0.5f) * Math.Clamp(bk.Vary, 0.10f, 0.24f);
                float len = baseLen * (outerSweep ? 1.04f : 0.86f) * vary;

                // Dramatic lush S-curve plume: graceful rounded arch -> billowing wide waist fullness -> flared sweeping curled tips!
                float archH = 0.072f + 0.028f * sinA + (outerSweep ? 0.020f : 0f);
                float upperOutX = 0.165f + 0.048f * (0.5f + 0.5f * sinA) + (outerSweep ? 0.032f : 0f);
                float waistBillowX = upperOutX + 0.115f + (outerSweep ? 0.065f : 0.018f) + 0.035f * sinA;
                float tipFlareX = waistBillowX + (outerSweep ? 0.115f : 0.042f) + 0.040f * MathF.Max(0f, sinA);
                float zSpread = cosA * 0.095f - 0.030f;
                float tipCurlZ = cosA * 0.115f + (outerSweep ? 0.035f : -0.025f);

                V p0 = tiePos + tieFwd * (cosA * 0.015f) + tieUp * (sinA * 0.015f);
                V p0b = tiePos + new V(side * (upperOutX * 0.24f), archH * 0.74f, zSpread * 0.20f - 0.010f);
                V p1 = tiePos + new V(side * (upperOutX * 0.58f), archH, zSpread * 0.42f - 0.018f);
                V p2 = tiePos + new V(side * (upperOutX * 1.04f), -len * 0.16f + archH * 0.30f, zSpread * 0.76f - 0.034f);
                V p3 = tiePos + new V(side * (waistBillowX * 0.94f), -len * 0.52f, zSpread * 1.08f - 0.046f);
                V p4 = tiePos + new V(side * (waistBillowX * 1.12f), -len * 0.80f, tipCurlZ * 0.88f - 0.024f);
                V p5 = tiePos + new V(side * tipFlareX, -len * 0.98f + (outerSweep ? 0.028f : 0f), tipCurlZ);

                const int segs = 30;
                var pts = SampleCatmullRom([p0, p0b, p1, p2, p3, p4, p5], segs);
                for (int k = 1; k <= segs; k++)
                {
                    float vf = (float)k / segs;
                    // Flowing billowing S-wave ribbon curl across mid-to-tip!
                    float sRipple = MathF.Sin(vf * MathF.Tau * 1.15f + i * 0.75f) * 0.024f * MathF.Pow(vf, 1.15f);
                    pts[k] += new V(side * sRipple * 0.85f, 0f, MathF.Cos(vf * MathF.Tau + i * 0.6f) * 0.018f * vf);
                    pts[k] = Fall(pts[k], tiePos, spec);
                }

                float lockW = baseW * (outerSweep ? 1.24f : 1.06f);
                var ws = new float[segs + 1];
                var ts = new float[segs + 1];
                var tws = new float[segs + 1];
                for (int k = 0; k <= segs; k++)
                {
                    float vf = (float)k / segs;
                    // Lush voluminous mid-body plume swelling around elbow/waist before tapering into graceful anime tips!
                    float swell = Math.Clamp(0.38f + MathF.Sin(MathF.Pow(vf, 0.78f) * MathF.PI * 0.86f) * 0.95f, 0.38f, 1.32f);
                    float taper = 1f - MathF.Pow(Math.Clamp((vf - 0.18f) / 0.82f, 0f, 1f), 2.8f);
                    ws[k] = lockW * swell * taper;
                    ts[k] = baseT * (0.62f + 0.45f * MathF.Sin(vf * MathF.PI * 0.82f)) * (1f - MathF.Pow(vf, 2.7f));
                    tws[k] = side * 0.42f * vf;
                }

                int chainSub = cosA > 0.33f ? 0 : cosA < -0.33f ? 2 : 1;
                int chainIdx = (side > 0 ? 0 : 3) + chainSub;
                var chain = chains[Math.Clamp(chainIdx, 0, chains.Count - 1)];
                float u0 = (i % 4) * 0.25f;
                // The middle of the tail, which every strand faces away from. A narrow tail hangs closer in.
                float narrow = 1f - Math.Clamp(spec.TailSweep, 0f, 1f);
                V refC = tiePos + new V(side * (0.22f - 0.11f * narrow), -len * 0.42f, 0.02f - 0.07f * narrow);
                AddRibbonLock(mainMb, pts, ws, ts, tws, u0, u0 + 0.25f, refC, vf => SmoothSkinToChain(headBone, chain, vf));
            }
        }

        var redStyle = new MaterialStyle { Roughness = 0.42f, Specular = 0.35f, Sheen = 0.60f, SheenColor = 0xFF889A, Rim = 0.45f, ShadowTint = RecipeColor.Scale(redRgb, 0.50f) };
        var whiteStyle = new MaterialStyle { Roughness = 0.55f, Specular = 0.18f, Sheen = 0.62f, SheenColor = 0xFFFFFF, Rim = 0.40f, ShadowTint = 0xB8C0D0 };
        rig.Parts.Add(scrunRedMb.ToSurface("acc_twintail_scrunchie_red", "Accessories", redRgb, redStyle, recomputeNormals: true));
        rig.Parts.Add(scrunWhiteMb.ToSurface("acc_twintail_scrunchie_lace", "Accessories", whiteRgb, whiteStyle, twoSided: true, recomputeNormals: true));
    }

    static void AddRuffledRing(MeshBuilder mb, V center, V axisDir, V axisU, V axisV, float innerR, float frillW, int ruffles, int bone)
    {
        int segs = ruffles * 10;
        int baseV = mb.Vertices.Count;
        for (int i = 0; i <= segs; i++)
        {
            float u = (float)i / segs;
            float a = u * MathF.Tau;
            float wave = MathF.Sin(u * ruffles * MathF.Tau);
            V rad = axisU * MathF.Cos(a) + axisV * MathF.Sin(a);
            V pIn = center + rad * innerR;
            V pOut = center + rad * (innerR + frillW * (0.78f + 0.25f * wave * wave)) + axisDir * (wave * 0.009f);
            mb.AddVertex(pIn, rad, new Vector2(u, 0f), bone);
            mb.AddVertex(pOut, V.Normalize(rad + axisDir * (wave * 0.5f)), new Vector2(u, 1f), bone);
        }
        for (int i = 0; i < segs; i++)
        {
            int k = baseV + i * 2;
            mb.AddQuad(k, k + 1, k + 3, k + 2);
        }
    }

    static void GenerateBackLocks(MeshBuilder mb, HairSpec spec, BodyMetrics m, int headBone, List<ChainInfo> chains, Random rng, bool isWolfBob, bool underLayer)
    {
        var bk = spec.Back;
        int count = underLayer ? Math.Clamp(bk.UnderCount, 6, 12) : Math.Clamp(bk.Count, 10, 20);
        float baseLen = Math.Clamp(bk.Length, 0.22f, 1.12f);
        if (underLayer) baseLen *= isWolfBob ? 1.16f : 1.05f;
        // Wide lush overlapping ribbon curtains
        float baseW = Math.Clamp(bk.Width, 0.048f, 0.095f) * (underLayer ? 0.86f : (isWolfBob ? 1.08f : 1.28f));
        float baseT = Math.Clamp(bk.Thick, 0.012f, 0.024f);
        V sc = m.SkullCenter;

        int layers = underLayer ? 1 : 2;
        for (int layer = 0; layer < layers; layer++)
        {
            bool outer = layer == 0 && !underLayer;
            int layerCount = outer ? count : Math.Max(8, count * 3 / 4);
            float layerLenScale = underLayer ? 1.0f : (outer ? 0.94f : Math.Clamp(bk.InnerLength, 1.00f, 1.14f));
            float lift = CapLift(spec);

            for (int i = 0; i < layerCount; i++)
            {
                float t = layerCount == 1 ? 0.5f : (float)i / (layerCount - 1);
                float spreadHalf = underLayer ? 1.50f : (outer ? 1.66f : 1.56f);
                float offsetAngle = (t * 2f - 1f) * spreadHalf;
                float az = MathF.PI + offsetAngle;
                float centerBias = MathF.Cos(offsetAngle * 0.52f);

                float vary = 1f + ((float)rng.NextDouble() - 0.5f) * Math.Clamp(bk.Vary, 0.04f, 0.22f);
                float len = baseLen * layerLenScale * (0.86f + 0.16f * centerBias) * vary;
                if (isWolfBob && !underLayer)
                    len *= outer ? 0.82f : 1.02f;

                V dirXZ = new(MathF.Sin(az), 0f, MathF.Cos(az));
                V sideXZ = new(MathF.Cos(az), 0f, -MathF.Sin(az));

                // Bury the shorter layers farther down the head. Keep the outer
                // roots narrow and turn them behind the face-framing locks.
                float rootAz = MathF.PI + offsetAngle * (outer ? 0.93f : 1f);
                float startPhi = underLayer ? 1.05f : (outer ? 0.04f : 0.48f);
                float clearance = outer ? 0.013f + (i % 2) * 0.003f : (underLayer ? -0.004f : 0.003f);
                V p0 = CrownPoint(m, lift - 0.003f, startPhi, rootAz);
                V p1 = CrownPoint(m, lift + clearance, float.Lerp(startPhi, 1.52f, 0.5f), rootAz);
                V p2 = CrownPoint(m, lift + clearance + 0.005f, 1.52f, rootAz);

                float dropStartY = m.NeckY + 0.015f;
                float tipY = sc.Y - len;
                // Short locks can end above the nape. Start their drop higher so the
                // curve keeps falling and the tip does not fold back on itself.
                if (isWolfBob) dropStartY = MathF.Max(dropStartY, float.Lerp(p2.Y, tipY, 0.14f));
                float curtainWidthX = isWolfBob ? (m.SkullRx + 0.042f) : (m.ChestRadiusX * 1.15f + 0.022f);
                // Route long central back curtain cleanly ~2cm behind bunny pom-pom tail (zero white dot peeking through!)
                float pomClear = (!isWolfBob && MathF.Abs(offsetAngle) < 0.75f) ? 0.032f * MathF.Cos(offsetAngle / 0.75f * MathF.PI * 0.5f) : 0f;
                float backZ = m.BackSpineZ - (isWolfBob ? 0.115f : 0.155f + pomClear) - (outer ? 0.012f : 0f);

                // Smooth gentle vertical curtain behind shoulders & back (NO wide horizontal wings!)
                float waveSign = (i % 2 == 0 ? 1f : -1f);
                float gentleWave = isWolfBob ? 0.008f * waveSign : 0.011f * bk.Curl * waveSign;
                float tipFlick = isWolfBob ? (underLayer ? 0.024f : 0.016f) : -0.008f;

                float xMid = MathF.Sin(az) * curtainWidthX * (isWolfBob ? 0.96f : 1.00f);
                float zMid = backZ + MathF.Cos(az) * 0.032f;

                // Rule 41 silhouette parting for long cascading hair: flare outer locks gracefully below waist
                // so the waist, hips, right arm, and bunny tail breathe in solid-black silhouette.
                float sideDir = offsetAngle >= 0f ? 1f : -1f;
                float absOff = MathF.Abs(offsetAngle);
                float partFlare = !isWolfBob ? sideDir * MathF.Pow(Math.Clamp(absOff / 1.55f, 0f, 1f), 1.35f) * 0.085f : 0f;
                float waistTuck = !isWolfBob ? (absOff < 0.55f ? 0.82f : 1.04f) : 1.0f;

                V p3 = new(xMid * waistTuck + partFlare * 0.35f + sideXZ.X * gentleWave, float.Lerp(dropStartY, tipY, 0.34f), zMid);
                V p4 = new(xMid * (isWolfBob ? 1.04f : 0.98f) + partFlare * 0.82f - sideXZ.X * gentleWave * 0.8f, float.Lerp(dropStartY, tipY, 0.70f), zMid - (isWolfBob ? 0.005f : 0.014f));
                V p5 = new(xMid * (isWolfBob ? 1.10f : 0.94f) + partFlare * 1.15f + dirXZ.X * tipFlick + sideXZ.X * gentleWave * 0.5f, tipY, zMid + dirXZ.Z * tipFlick - (isWolfBob ? 0f : 0.010f));

                int segs = isWolfBob ? 25 : 30;
                var pts = SampleCatmullRom([p0, p1, p2, p3, p4, p5], segs);
                for (int k = 1; k <= segs; k++)
                {
                    float vf = (float)k / segs;
                    if (!isWolfBob && vf > 0.30f)
                    {
                        float wv = (vf - 0.30f) / 0.70f;
                        float ripple = MathF.Sin(wv * MathF.Tau * 1.15f + i * 0.65f) * 0.009f * wv * bk.Curl;
                        pts[k] += sideXZ * ripple;
                    }
                    if (vf <= 0.4f)
                    {
                        float phi = float.Lerp(startPhi, 1.52f, vf / 0.4f);
                        float rise = Smooth(vf / 0.19f);
                        float offset = float.Lerp(-0.003f, clearance, rise) + 0.005f * Smooth((vf - 0.2f) / 0.2f);
                        V crown = CrownPoint(m, lift + offset, phi, rootAz);
                        float blend = Smooth((vf - 0.22f) / 0.18f);
                        pts[k] = V.Lerp(crown, PushOutsideSkull(pts[k], m, lift + offset), blend);
                    }
                    else pts[k] = PushOutsideSkull(pts[k], m, 0.016f);
                    pts[k] = PushOutsideBody(pts[k], m, 0.024f + (outer ? 0.008f : 0f));
                    // Extra spherical clearance behind bunny pom-pom tail on long cascading hair
                    if (!isWolfBob)
                    {
                        V pomC = new(0f, m.HipsY - 0.024f, m.BackSpineZ - 0.160f);
                        V dp = pts[k] - pomC;
                        float dLen = dp.Length();
                        const float minPomR = 0.078f;
                        if (dLen < minPomR && dLen > 1e-5f)
                            pts[k] = pomC + new V(dp.X, dp.Y, MathF.Min(dp.Z, -0.02f)) * (minPomR / dLen);
                    }
                    // Keep neighbouring locks at their own depth all the way down.
                    pts[k] += dirXZ * ((outer ? 0.009f + (i % 2) * 0.010f : (i % 2) * 0.004f) * Smooth((vf - 0.30f) / 0.25f));
                }

                float crownWidth = (m.SkullRx + lift + clearance) * 2f * spreadHalf / (layerCount - 1);
                float width = baseW * (0.90f + 0.22f * centerBias) * (outer ? 1.0f : 0.92f);
                var ws = new float[segs + 1];
                var ts = new float[segs + 1];
                var tws = new float[segs + 1];
                for (int k = 0; k <= segs; k++)
                {
                    float vf = (float)k / segs;
                    // Limit width to the spacing at the crown before opening into the curtain.
                    float rootRamp = outer ? 0.025f + 1.025f * Smooth(vf / 0.37f) : 1.05f * Smooth(vf / 0.23f);
                    float taper = 1f - MathF.Pow(Math.Clamp((vf - 0.15f) / 0.85f, 0f, 1f), isWolfBob ? 2.2f : 3.4f);
                    float breadth = float.Lerp(MathF.Min(width, crownWidth * 1.45f), width, Smooth((vf - 0.40f) / 0.24f));
                    ws[k] = breadth * rootRamp * taper;
                    ts[k] = baseT * (0.65f + 0.38f * MathF.Sin(vf * MathF.PI * 0.85f)) * (1f - MathF.Pow(vf, 3.0f));
                    tws[k] = MathF.Sin(vf * MathF.PI) * 0.08f * waveSign;
                }

                var chain = ClosestChain(chains, WrapAngle(az));
                float u0 = (i % 4) * 0.25f;
                // The inner layer stays broad and closes the gaps between the outer strands.
                if (!isWolfBob && outer)
                    for (int k = 0; k <= segs; k++) ws[k] *= 1f - 0.38f * Smooth(((float)k / segs - 0.42f) / 0.40f);
                AddRibbonLock(mb, pts, ws, ts, tws, u0, u0 + 0.25f, sc, vf => SmoothSkinToChain(headBone, chain, vf),
                    curl: vf => 1.35f / (m.SkullRx + lift) * (1f - 0.75f * Smooth((vf - 0.35f) / 0.30f)));

                // Long hair parts into finer strands on its way down. Without them it hangs like a cape.
                if (!isWolfBob && outer)
                    for (int fine = -1; fine <= 1; fine += 2)
                    {
                        int from = 9 + (i * 3 + fine + layer) % 4, to = segs - (i * 5 + fine * 2 + layer * 3 + 9) % 7;
                        int n = to - from;
                        var strand = new V[n + 1];
                        var sw = new float[n + 1];
                        var st = new float[n + 1];
                        for (int k = 0; k <= n; k++)
                        {
                            float q = (float)k / n, wave = MathF.Sin(q * MathF.Tau * 1.3f + i * 1.7f + fine);
                            float apart = fine * width * float.Lerp(0.30f, 0.52f, Smooth(q)) + wave * 0.010f * q * (0.5f + bk.Curl);
                            strand[k] = pts[from + k] + sideXZ * apart + dirXZ * (0.0045f * Smooth(q / 0.25f));
                            sw[k] = width * (0.27f + 0.08f * ((i + fine) % 3)) * (0.15f + 0.85f * Smooth(q / 0.22f)) * (1f - MathF.Pow(q, 3f));
                            st[k] = baseT * 0.55f * (1f - MathF.Pow(q, 2.4f));
                        }
                        float start = (float)from / segs, end = (float)to / segs;
                        AddRibbonLock(mb, strand, sw, st, new float[n + 1], u0 + 0.06f, u0 + 0.19f, sc, vf => SmoothSkinToChain(headBone, chain, float.Lerp(start, end, vf)));
                    }
            }
        }
    }

    static void GenerateFlyaways(MeshBuilder mb, HairSpec spec, BodyMetrics m, int headBone, bool isWolfBob)
    {
        if (spec.Flyaways <= 0) return;
        V sc = m.SkullCenter;
        // One graceful sculpted anime crown ahoge wisp (NO long sideways wire tendrils!)
        V p0 = new(sc.X - 0.004f, m.CrownY + 0.010f, sc.Z + 0.010f);
        V p1 = new(sc.X + 0.014f, m.CrownY + 0.052f, sc.Z + 0.014f);
        V p2 = new(sc.X + 0.046f, m.CrownY + 0.046f, sc.Z + 0.004f);
        V p3 = new(sc.X + 0.058f, m.CrownY + 0.016f, sc.Z - 0.006f);

        const int segs = 10;
        var pts = SampleCatmullRom([p0, p1, p2, p3], segs);
        var ws = new float[segs + 1];
        var ts = new float[segs + 1];
        var tws = new float[segs + 1];
        for (int k = 0; k <= segs; k++)
        {
            float vf = (float)k / segs;
            float taper = 1f - MathF.Pow(vf, 1.8f);
            ws[k] = 0.009f * (0.6f + 0.5f * MathF.Sin(vf * MathF.PI)) * taper;
            ts[k] = 0.005f * taper;
            tws[k] = 0.15f * vf;
        }
        AddRibbonLock(mb, pts, ws, ts, tws, 0.25f, 0.50f, sc, _ => new Skin4(headBone, 1f, 0, 0, 0, 0, 0, 0));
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
        Func<float, Skin4> skinAtV,
        float vScale = 1f,
        Func<float, float>? curl = null)
    {
        int n = pts.Length - 1;
        if (n < 2) return;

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

            // Keep the full vertical component on the dome so the ribbon
            // faces outward as it turns from the crown down to the temple.
            V outDir = p - refCenter;
            if (outDir.Y < 0) outDir.Y *= 0.25f;
            if (outDir.LengthSquared() < 1e-5f) outDir = V.UnitZ;
            outDir = V.Normalize(outDir);

            V fwd = outDir - tang * V.Dot(outDir, tang);
            if (fwd.LengthSquared() < 1e-6f) fwd = prevFwd.LengthSquared() > 1e-6f ? prevFwd : V.UnitZ;
            fwd = V.Normalize(fwd);
            if (prevFwd.LengthSquared() > 1e-6f && V.Dot(fwd, prevFwd) < 0) fwd = -fwd;
            prevFwd = fwd;

            V right = V.Normalize(V.Cross(fwd, tang));
            float tw = twists[i];
            if (MathF.Abs(tw) > 1e-4f)
            {
                float c = MathF.Cos(tw), s = MathF.Sin(tw);
                V r2 = right * c + fwd * s;
                V f2 = fwd * c - right * s;
                right = r2; fwd = f2;
            }

            float hw = MathF.Max(0.0005f, widths[i] * 0.5f);
            float ht = MathF.Max(0.0003f, thicknesses[i] * 0.5f);
            var sk = skinAtV(vf);
            // A flat ribbon on a round head lifts at both edges and cuts through
            // its neighbours. Bend the section around the head so edges tuck under.
            float bend = 0.5f * (curl?.Invoke(vf) ?? 0f);
            V edge = fwd * MathF.Min(hw * hw * bend, hw * 0.6f), half = edge * (0.48f * 0.48f);

            V[] ringOffsets =
            [
                -right * hw - edge,
                -right * (hw * 0.48f) + fwd * (ht * 0.84f) - half,
                fwd * ht,
                right * (hw * 0.48f) + fwd * (ht * 0.84f) - half,
                right * hw - edge,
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
                mb.AddVertex(p + ringOffsets[j], ringNormals[j], new Vector2(u, vf * vScale),
                    sk.B0, sk.W0, sk.B1, sk.W1, sk.B2, sk.W2, sk.B3, sk.W3);
            }
        }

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

        int tipRing = baseV + n * cs;
        var tsk = skinAtV(1f);
        V tipTan = V.Normalize(pts[n] - pts[n - 1]);
        int tipIdx = mb.AddVertex(pts[n] + tipTan * 0.003f, tipTan, new Vector2((uMin + uMax) * 0.5f, vScale),
            tsk.B0, tsk.W0, tsk.B1, tsk.W1, tsk.B2, tsk.W2, tsk.B3, tsk.W3);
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

    // Blend the four strongest influences from the head and the spring chain.
    static Skin4 SmoothSkinToChain(int headBone, ChainInfo chain, float vf)
    {
        if (vf <= 0.24f) return new Skin4(headBone, 1f, 0, 0, 0, 0, 0, 0);
        int segs = chain.BoneIndices.Length;
        int total = segs + 1; // index 0 = headBone, 1..segs = chain.BoneIndices[0..segs-1]
        float t = Math.Clamp((vf - 0.24f) / 0.76f, 0f, 1f);
        float pos = t * segs;

        // The first Gaussian already pulls at the attachment point. Ease into
        // the chain so a moving bone cannot lift a whole row off the crown.
        float release = Smooth((vf - 0.33f) / 0.34f);
        Span<(int bone, float w)> raw = stackalloc (int, float)[total];
        const float sigma = 0.85f;
        for (int j = 0; j < total; j++)
        {
            float d = (pos - j) / sigma;
            float w = MathF.Exp(-0.5f * d * d);
            w = j == 0 ? float.Lerp(1f, w, release) : w * release;
            int bone = j == 0 ? headBone : chain.BoneIndices[j - 1];
            raw[j] = (bone, w);
        }
        // Sort descending (small array <= 6)
        for (int i = 0; i < total - 1; i++)
            for (int j = i + 1; j < total; j++)
                if (raw[j].w > raw[i].w) (raw[i], raw[j]) = (raw[j], raw[i]);

        int b0 = raw[0].bone; float w0 = raw[0].w;
        int b1 = total > 1 ? raw[1].bone : 0; float w1 = total > 1 ? raw[1].w : 0;
        int b2 = total > 2 ? raw[2].bone : 0; float w2 = total > 2 ? raw[2].w : 0;
        int b3 = total > 3 ? raw[3].bone : 0; float w3 = total > 3 ? raw[3].w : 0;
        float sum = w0 + w1 + w2 + w3;
        if (sum <= 1e-6f) return new Skin4(headBone, 1f, 0, 0, 0, 0, 0, 0);
        float inv = 1f / sum;
        return new Skin4(b0, w0 * inv, b1, w1 * inv, b2, w2 * inv, b3, w3 * inv);
    }

    static V SkullPoint(V center, float rx, float ry, float rz, float phi, float az) =>
        center + new V(MathF.Sin(phi) * MathF.Sin(az) * rx, MathF.Cos(phi) * ry, MathF.Sin(phi) * MathF.Cos(az) * rz);

    static V[] SampleCatmullRom(V[] ctrl, int segs)
    {
        int n = ctrl.Length;
        var pts = new V[segs + 1];
        for (int i = 0; i <= segs; i++)
        {
            float u = (float)i / segs * (n - 1);
            int idx = Math.Min(n - 2, (int)MathF.Floor(u));
            float t = u - idx;
            V p0 = ctrl[Math.Max(0, idx - 1)];
            V p1 = ctrl[idx];
            V p2 = ctrl[idx + 1];
            V p3 = ctrl[Math.Min(n - 1, idx + 2)];
            float t2 = t * t, t3 = t2 * t;
            pts[i] = 0.5f * (
                (2f * p1) +
                (-p0 + p2) * t +
                (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 +
                (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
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
        if (p.Y < m.HipsY - 0.18f || p.Y > m.NeckY + 0.04f) return p;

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
            rz = float.Lerp(0.090f, MathF.Max(0.108f, m.BustFrontZ), t) + margin;
        }
        else
        {
            float t = Math.Clamp((m.WaistY - p.Y) / MathF.Max(0.05f, m.WaistY - (m.HipsY - 0.08f)), 0f, 1f);
            rx = float.Lerp(m.WaistRadiusX, m.HipRadiusX * 1.04f, t) + margin;
            rz = float.Lerp(0.090f, 0.118f, t) + margin;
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
        var strandFine = new float[w];
        for (int x = 0; x < w; x++)
        {
            float u = (float)x / w;
            float s1 = MathF.Sin(u * MathF.Tau * 32f) * 0.35f + MathF.Sin(u * MathF.Tau * 76f + 1.3f) * 0.25f;
            float s2 = MathF.Sin(u * MathF.Tau * 144f + 2.7f) * 0.20f + ((float)rng.NextDouble() - 0.5f) * 0.14f;
            float cell = (u * 4f) % 1f;
            float edge = MathF.Sin(cell * MathF.PI);
            strandFine[x] = 0.88f + 0.12f * edge + 0.055f * (s1 + s2);
        }

        for (int y = 0; y < h; y++)
        {
            float v = (float)y / (h - 1);
            float tipBlend = Math.Clamp((v - 0.42f) / 0.56f, 0f, 1f);
            tipBlend = tipBlend * tipBlend * (3f - 2f * tipBlend);
            int rowBase = RecipeColor.Lerp(baseRgb, tipRgb, tipBlend);
            float rootShade = 0.88f + 0.12f * Math.Clamp(v / 0.15f, 0f, 1f);

            for (int x = 0; x < w; x++)
            {
                // Keep texture smooth and clean (let dynamic AnimeShader HairRing provide the crisp single angel-ring!)
                int c = RecipeColor.Scale(rowBase, strandFine[x] * rootShade);
                pixels[y * w + x] = RecipeColor.WithAlpha(c, 255);
            }
        }
        return (pixels, w, h);
    }
}
