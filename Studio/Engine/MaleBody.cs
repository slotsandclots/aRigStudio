namespace Studio;

/// <summary>
/// Reshapes the base body into a male one. The mesh, joints, weights and expressions stay the
/// same ones, so clothes, poses and exports work on it as they do on every other character.
/// </summary>
static class MaleBody
{
    public static bool Wanted(BodySpec spec) => "male".Equals(spec.Form?.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>The warm colour of shadows drawn onto the skin.</summary>
    public static int Drawn(int skin)
    {
        var (r, g, b) = RecipeColor.Unpack(skin);
        return RecipeColor.Pack((int)(r * .84f), (int)(g * .61f), (int)(b * .58f), 0) & 0xffffff;
    }

    // How far the shared sliders reach on a male body. The panel and shape-body offer the same.
    public const float WaistLow = .78f, WaistHigh = 1.06f, HipsLow = .90f, HipsHigh = 1.25f, ThighsLow = .80f, ThighsHigh = 1.25f, ShouldersLow = .82f, ShouldersHigh = 1.15f;

    /// <summary>What the shared scaling step should do first: height, head and leg length only.</summary>
    public static BodySpec Neutral(BodySpec spec) => new()
    {
        Height = spec.Height, Head = spec.Head, LegLength = spec.LegLength,
        Waist = 1f, Bust = 1f, Hips = 1f, Thighs = 1f, Calves = 1f, Glutes = 1f, LegThickness = 1f, Shoulders = 1f
    };

    // Every table runs slim, average, broad.
    readonly record struct Trio(float Slim, float Average, float Broad)
    {
        public float At(float build) => build < .5f ? float.Lerp(Slim, Average, build * 2) : float.Lerp(Average, Broad, build * 2 - 1);
    }

    // Torso cross-sections on a body whose hips sit at 1.066 and whose neck starts at 1.506:
    // half width, then how far the front and back stand from the origin.
    static readonly (float Y, Trio Width, Trio Front, Trio Back)[] Torso =
    [
        (0.94f, new(.133f, .143f, .165f), new(.078f, .086f, .104f), new(.084f, .090f, .106f)),
        (1.00f, new(.131f, .141f, .161f), new(.082f, .089f, .108f), new(.084f, .090f, .106f)),
        (1.07f, new(.120f, .131f, .157f), new(.086f, .093f, .113f), new(.074f, .080f, .098f)),
        (1.15f, new(.108f, .118f, .152f), new(.086f, .093f, .115f), new(.053f, .059f, .080f)),
        (1.22f, new(.115f, .128f, .170f), new(.087f, .097f, .121f), new(.044f, .052f, .078f)),
        (1.30f, new(.134f, .151f, .197f), new(.092f, .102f, .119f), new(.055f, .066f, .096f)),
        (1.38f, new(.153f, .176f, .226f), new(.092f, .104f, .122f), new(.067f, .080f, .113f)),
        (1.44f, new(.154f, .175f, .226f), new(.080f, .094f, .120f), new(.069f, .081f, .106f)),
        (1.50f, new(.140f, .165f, .210f), new(.060f, .070f, .090f), new(.062f, .072f, .088f)),
    ];
    const float KneeDrop = .058f;
    const float HipsAt = 1.066f, NeckAt = 1.506f, Axis = .018f;

    public static void Shape(Rig rig, V[] joints, Dictionary<string, int> index, BodySpec spec)
    {
        if (rig.Parts.Find(p => p.Name == "skin_body") is not { } skin) return;
        float build = Math.Clamp(spec.Build, 0f, 1f), muscle = Math.Clamp(spec.Muscle, 0f, 1f);
        // The other sliders keep their meaning around their usual resting values.
        float shoulders = Math.Clamp(spec.Shoulders, ShouldersLow, ShouldersHigh) / .96f, waist = Math.Clamp(spec.Waist, WaistLow, WaistHigh) / .90f;
        float hips = Math.Clamp(spec.Hips, HipsLow, HipsHigh) / 1.05f, thighs = Math.Clamp(spec.Thighs * spec.LegThickness, ThighsLow, ThighsHigh), calves = Math.Clamp(spec.Calves, .8f, 1.2f);
        float s = (joints[index["neck"]].Y - joints[index["hips"]].Y) / (NeckAt - HipsAt);
        float hipsY = joints[index["hips"]].Y;
        float Level(float y) => HipsAt + (y - hipsY) / s;

        var rest = (V[])joints.Clone();
        MoveJoints(joints, index, s, build, shoulders);
        var shift = joints.Zip(rest, (a, b) => a - b).ToArray();
        foreach (var part in rig.Parts)
            if (part.MaterialGroup != "Face")
                for (int i = 0; i < part.Vertices.Length; i++)
                    for (int k = i * 4; k < i * 4 + 4; k++)
                        part.Vertices[i] += shift[part.Bones[k]] * part.Weights[k];

        // The base has a girl's high knees. Slide the middle of the leg down between the hip and the ankle.
        float kneeY = joints[index["leftLowerLeg"]].Y, hipY = joints[index["leftUpperLeg"]].Y, ankleY = joints[index["leftFoot"]].Y;
        float Lower(float y) => KneeDrop * s * (y > kneeY ? Smooth(hipY, kneeY, y) : Smooth(ankleY, kneeY, y));
        foreach (var part in rig.Parts)
            if (part.MaterialGroup != "Face")
                for (int i = 0; i < part.Vertices.Length; i++)
                    if (part.Vertices[i].Y < hipY) part.Vertices[i].Y -= Lower(part.Vertices[i].Y);
        joints[index["leftLowerLeg"]].Y -= KneeDrop * s; joints[index["rightLowerLeg"]].Y -= KneeDrop * s;

        var weld = new Weld(skin);
        // Let go of the old chest first: the points there are bunched up and folded under.
        weld.Smooth(skin, p => Level(p.Y) is > 1.16f and < 1.48f && p.Z > .02f * s && MathF.Abs(p.X) < .15f * s ? .6f : 0f, 40);

        float shoulderX = joints[index["leftUpperArm"]].X;
        var arm = new HashSet<int>(index.Where(b => b.Key.Contains("Arm") || b.Key.Contains("Hand") || Fingers.Any(b.Key.Contains)).Select(b => b.Value));
        int upperL = index["leftUpperLeg"], upperR = index["rightUpperLeg"];
        for (int i = 0; i < skin.Vertices.Length; i++)
        {
            V p = skin.Vertices[i];
            float y = Level(p.Y), armWeight = Weight(skin, i, arm.Contains), legWeight = Weight(skin, i, b => b == upperL || b == upperR);
            float mask = Smooth(.93f, 1.02f, y) * Smooth(1.49f, 1.42f, y) * Smooth(.45f, .02f, armWeight) * Smooth(.75f, .15f, legWeight);
            // Above the armpit the chest runs on into the arm: leave that bridge to the smoothing.
            mask *= 1f - Smooth(1.36f, 1.42f, y) * Smooth(shoulderX - .055f * s, shoulderX - .01f * s, MathF.Abs(p.X));
            if (mask > 0f) p = V.Lerp(p, OnTorso(p, y, s, build, muscle, shoulders, waist, hips), mask);

            // Collarbones and the slope from the neck to the shoulders.
            float yoke = Smooth(1.40f, 1.46f, y) * Smooth(1.56f, 1.50f, y) * (1f - armWeight);
            if (yoke > 0f)
            {
                float deeper = new Trio(1.02f, 1.08f, 1.24f).At(build) - 1f;
                p.Z = Axis * s + (p.Z - Axis * s) * (1f + deeper * yoke * (1f - mask));
            }
            // Highest beside the neck, running down to nothing at the shoulder tip. It reaches up onto the
            // foot of the neck, or a dip is left between the two.
            float across = MathF.Abs(p.X) / s, slope = Smooth(.020f, .040f, across) * Math.Clamp((shoulderX / s - across) / (shoulderX / s - .040f), 0f, 1f);
            slope *= slope * Smooth(1.43f, 1.49f, y) * Smooth(1.60f, 1.53f, y) * Smooth(.060f, .030f, p.Z / s) * (1f - armWeight) * Smooth(-.002f * s, -.030f * s, p.Y - Jaw(p, joints[index["head"]], s));
            p.Y += (new Trio(.004f, .010f, .030f).At(build) + .005f * muscle) * s * slope;
            skin.Vertices[i] = p;
        }

        ShapeArms(skin, joints, index, s, build, muscle);
        ShapeLegs(skin, joints, index, s, build, muscle, thighs, calves);
        ShapeNeck(rig, joints, index, s, build);
        WidenJaw(rig, joints[index["head"]], s, build);
        weld.Smooth(skin, p =>
        {
            float y = Level(p.Y), x = MathF.Abs(p.X) / s, edge = shoulderX / s;
            float armpit = Smooth(1.355f, 1.40f, y) * Smooth(1.54f, 1.50f, y) * Smooth(edge - .075f, edge - .045f, x) * Smooth(edge + .055f, edge + .02f, x);
            float seat = Smooth(.86f, .92f, y) * Smooth(1.06f, .98f, y);
            // Less on the outside, or the hips pinch in above the thighs.
            seat *= 1f - .75f * Smooth(.085f, .12f, x);
            // Behind the arm the hollow sits lower.
            float behind = Smooth(1.27f, 1.33f, y) * Smooth(1.54f, 1.50f, y) * Smooth(edge - .085f, edge - .05f, x) * Smooth(edge + .07f, edge + .03f, x) * Smooth(.01f, -.02f, p.Z / s);
            return .5f * MathF.Max(MathF.Max(armpit, behind), seat);
        }, 14);
        // One long curve from the waist over the hip to the thigh.
        weld.Smooth(skin, p => .5f * Smooth(.80f, .90f, Level(p.Y)) * Smooth(1.14f, 1.06f, Level(p.Y)) * Smooth(.07f, .10f, MathF.Abs(p.X) / s) * (MathF.Abs(p.X) < shoulderX * 1.2f ? 1f : 0f), 8);
        weld.Smooth(skin, p =>
        {
            float y = Level(p.Y), x = MathF.Abs(p.X) / s, edge = shoulderX / s;
            return .5f * Smooth(1.45f, 1.48f, y) * Smooth(1.57f, 1.54f, y) * MathF.Max(Smooth(.020f, .045f, x), Smooth(0f, -.02f, p.Z / s)) * Smooth(edge + .05f, edge, x);
        }, 10);
        // The hollow of the throat folds up when the neck is thickened.
        weld.Smooth(skin, p => p.Z < 0f ? 0f : .5f * Smooth(1.44f, 1.47f, Level(p.Y)) * Smooth(1.545f, 1.525f, Level(p.Y)) * Smooth(.055f, .035f, MathF.Abs(p.X) / s), 12);
        // Take the corners off elbows, forearms and knees after they were thickened.
        weld.Smooth(skin, p => MathF.Abs(p.X) > shoulderX && MathF.Abs(p.X) < MathF.Abs(joints[index["leftHand"]].X) - .03f * s && Level(p.Y) > 1.3f || p.Y < joints[index["leftUpperLeg"]].Y && p.Y > joints[index["leftFoot"]].Y + .04f * s ? .35f : 0f, 3);
        // The points of the old chest are still bunched where it peaked.
        weld.Smooth(skin, p =>
        {
            float y = Level(p.Y), x = MathF.Abs(p.X) / s;
            return p.Z < .03f * s ? 0f : .5f * Smooth(1.29f, 1.33f, y) * Smooth(1.43f, 1.39f, y) * Smooth(.03f, .05f, x) * Smooth(shoulderX / s + .01f, shoulderX / s - .03f, x);
        }, 5);
        weld.Smooth(skin, p => Level(p.Y) is > .95f and < 1.50f && MathF.Abs(p.X) < shoulderX ? .25f : 0f, 2);
        // The side of the ribs runs into the back muscle in one line.
        // Each step in is followed by one back out, or the ribs shrink and leave a dent.
        float Flank(V p) => Smooth(1.14f, 1.20f, Level(p.Y)) * Smooth(1.44f, 1.40f, Level(p.Y)) * Smooth(.06f, .09f, MathF.Abs(p.X) / s) * (MathF.Abs(p.X) < shoulderX ? 1f : 0f);
        for (int round = 0; round < 24; round++)
        {
            weld.Smooth(skin, p => .5f * Flank(p), 1);
            weld.Smooth(skin, p => -.52f * Flank(p), 1);
        }
        // Round the corner of the back behind the arm.
        weld.Smooth(skin, p => .5f * Smooth(1.36f, 1.40f, Level(p.Y)) * Smooth(1.52f, 1.48f, Level(p.Y)) * Smooth(0f, -.03f, p.Z / s) * Smooth(shoulderX / s + .05f, shoulderX / s, MathF.Abs(p.X) / s), 12);
        // The knobs on the base's wrists and ankles.
        float wristX = MathF.Abs(joints[index["leftHand"]].X) / s;
        weld.Smooth(skin, p => Level(p.Y) < 1.3f ? 0f : .35f * Smooth(wristX - .10f, wristX - .03f, MathF.Abs(p.X) / s) * Smooth(wristX + .05f, wristX + .02f, MathF.Abs(p.X) / s), 5);
        // Broad hands stretch the knuckles until a corner folds over.
        weld.Smooth(skin, p => Level(p.Y) < 1.3f ? 0f : .3f * Bell((MathF.Abs(p.X) / s - wristX - .1f) / .045f), 3);
        float footY = joints[index["leftFoot"]].Y;
        weld.Smooth(skin, p => .5f * Smooth(footY - .045f * s, footY - .015f * s, p.Y) * Smooth(footY + .09f * s, footY + .05f * s, p.Y), 7);
        weld.Smooth(skin, p => .4f * Bell((p.Y - joints[index["leftLowerLeg"]].Y) / (.09f * s)), 6);
        LiftShoulders(skin, joints, index, s);
    }

    /// <summary>
    /// Hands the top of the shoulder from the arm to the collarbone. When an arm goes up, the slope
    /// then rises with it. Tied to the arm instead, it is pushed down into a square shelf.
    /// </summary>
    internal static void LiftShoulders(Surface skin, V[] joints, Dictionary<string, int> index, float s)
    {
        foreach (string side in new[] { "left", "right" })
        {
            float sign = side == "left" ? 1f : -1f;
            int upper = index[side + "UpperArm"], collar = index[side + "Shoulder"];
            float tip = MathF.Abs(joints[upper].X) / s, level = joints[upper].Y;
            for (int i = 0; i < skin.Vertices.Length; i++)
            {
                V p = skin.Vertices[i];
                float x = sign * p.X / s, over = (p.Y - level) / s;
                // Not above the foot of the neck: the skull is up there too.
                float top = Smooth(-.030f, .020f, over) * Smooth(.095f, .060f, over);
                if (top <= 0f || x < .03f || x > tip + .08f) continue;
                float arm = Weight(skin, i, b => b == upper), hung = Weight(skin, i, b => b == collar), rest = 1f - arm - hung;
                float newArm = float.Lerp(arm, MathF.Min(arm, Smooth(tip - .070f, tip + .085f, x)), top);
                float newHung = float.Lerp(hung, MathF.Max(hung, .9f * (1f - newArm) * Smooth(.040f, .125f, x)), top);
                float newRest = MathF.Max(0f, 1f - newArm - newHung), scale = rest > 1e-5f ? newRest / rest : 0f;
                var share = new Dictionary<int, float> { [upper] = newArm, [collar] = newHung };
                for (int k = i * 4; k < i * 4 + 4; k++)
                    if (skin.Bones[k] != upper && skin.Bones[k] != collar) share[skin.Bones[k]] = share.GetValueOrDefault(skin.Bones[k]) + skin.Weights[k] * scale;
                var best = share.Where(w => w.Value > 0f).OrderByDescending(w => w.Value).ThenBy(w => w.Key).Take(4).ToArray();
                float sum = best.Sum(w => w.Value);
                for (int k = 0; k < 4; k++)
                {
                    skin.Bones[i * 4 + k] = k < best.Length ? (ushort)best[k].Key : (ushort)0;
                    skin.Weights[i * 4 + k] = k < best.Length ? best[k].Value / sum : 0f;
                }
            }
        }
    }

    /// <summary>
    /// Soft painted lines where the muscles meet. Shading in flat steps hides relief this shallow,
    /// so an anime body needs them drawn, the way a figure painter would.
    /// </summary>
    public static void Paint(Rig rig, V[] joints, Dictionary<string, int> index, BodySpec spec, int shadow, bool chinShadow = true)
    {
        if (rig.Parts.Find(p => p.Name == "skin_body") is not { Pixels: { } pixels } skin) return;
        float build = Math.Clamp(spec.Build, 0f, 1f), muscle = Math.Clamp(spec.Muscle, 0f, 1f);
        float s = (joints[index["neck"]].Y - joints[index["hips"]].Y) / (NeckAt - HipsAt), hipsY = joints[index["hips"]].Y;
        float wide = new Trio(.147f, .172f, .224f).At(build) / .172f;
        var arm = new HashSet<int>(index.Where(b => b.Key.Contains("Arm") || b.Key.Contains("Hand") || Fingers.Any(b.Key.Contains)).Select(b => b.Value));

        V head = joints[index["head"]];
        float Dark(V p)
        {
            float chin = chinShadow ? UnderChin(p, head, s, hipsY, build) : 0f;
            if (chin > 0f) return chin;
            float x = MathF.Abs(p.X) / s / wide, y = HipsAt + (p.Y - hipsY) / s, z = p.Z / s, dark = 0f;
            void Line(float distance, float width, float strength) => dark = MathF.Max(dark, strength * Bell(distance / width));
            if (z > Axis)
            {
                float lower = ChestEdge(x) + .004f;
                // Crisp above the edge and fading below it, like a shadow the chest casts.
                float under = y - lower;
                Line(under, under > 0f ? .0035f : .010f, (.26f + .32f * muscle) * Smooth(.010f, .045f, x) * Smooth(.128f, .075f, x));
                Line(x, .005f, (.05f + .26f * muscle) * Smooth(1.325f, 1.345f, y) * Smooth(1.45f, 1.40f, y));
                float cut = muscle * muscle * 1.15f;
                Line(x, .0045f, (.06f + .20f * cut) * MathF.Max(Bell((y - 1.275f) / .030f), .8f * Bell((y - 1.165f) / .034f)));
                float side = .050f + .016f * Smooth(1.10f, 1.27f, y);
                // One full crease and a hint of the next. A row of equal dashes looks drawn on with a pen.
                foreach (var (row, depth) in new[] { (1.214f, .45f), (1.268f, 1f) })
                    Line(y - row - 9f * (x - .028f) * (x - .028f), .0060f, .21f * cut * depth * Smooth(.002f, .022f, x) * Smooth(side + .002f, side - .030f, x));
                // The groin lines that run from the hip bones down under the shorts.
                Line((x - .050f - (y - 1.03f) * .62f) * .85f, .006f, (.06f + .26f * muscle) * Smooth(1.03f, 1.07f, y) * Smooth(1.145f, 1.115f, y));
                Line(MathF.Sqrt(x * x + (y - 1.108f) * (y - 1.108f) * .35f), .0055f, .45f);
                // Collarbones.
                Line(y - (1.472f + .16f * x), .0040f, (.32f + .14f * muscle) * Smooth(.012f, .045f, x) * Smooth(.125f, .060f, x));
            }
            else
            {
                Line(x, .008f, (.12f + .22f * muscle) * Smooth(1.09f, 1.15f, y) * Smooth(1.47f, 1.42f, y));
                Line(MathF.Sqrt((x - .150f) * (x - .150f) + (y - 1.405f) * (y - 1.405f)) - .095f, .007f, (.08f + .26f * muscle) * Smooth(1.40f, 1.36f, y) * Smooth(.050f, .065f, x) * Smooth(.150f, .120f, x));
            }
            return dark;
        }
        PaintSkin(skin, pixels, Dark, i => Weight(skin, i, arm.Contains) > .5f, hipsY - .06f * s, head.Y + .06f * s, shadow);
    }

    /// <summary>The shadow the chin throws on the neck. It separates the jaw from the neck in flat light.</summary>
    static float UnderChin(V p, V head, float s, float hipsY, float build)
    {
        float drop = (Jaw(p, head, s) - p.Y) / s, reach = .056f - .006f * build, aside = p.X / s / .052f;
        // It hangs lowest in the middle, like the chin that throws it.
        reach *= 1f - .45f * MathF.Min(1f, aside * aside);
        // Nothing above the jaw: the skull there shows beside the ears.
        return .58f * Smooth(-.020f, -.008f, drop) * Smooth(reach, reach * .55f, drop) * Smooth(-.034f, .002f, (p.Z - head.Z) / s) * Smooth(1.475f, 1.525f, HipsAt + (p.Y - hipsY) / s);
    }

    /// <summary>The same chin shadow for a body that is otherwise left alone.</summary>
    public static void PaintChinShadow(Rig rig, V[] joints, Dictionary<string, int> index, float strength, int shadow)
    {
        if (rig.Parts.Find(p => p.Name == "skin_body") is not { Pixels: { } pixels } skin) return;
        V head = joints[index["head"]];
        float hipsY = joints[index["hips"]].Y, s = (joints[index["neck"]].Y - hipsY) / (NeckAt - HipsAt);
        PaintSkin(skin, pixels, p => strength * UnderChin(p, head, s, hipsY, 0f), _ => false, joints[index["neck"]].Y - .06f * s, head.Y + .06f * s, shadow);
    }

    internal static void PaintSkin(Surface skin, int[] pixels, Func<V, float> dark, Func<int, bool> skip, float bottom, float top, int shadow)
    {
        int w = skin.W, h = skin.H;
        var amount = new float[w * h];
        for (int t = 0; t + 2 < skin.Indices.Length; t += 3)
        {
            int a = skin.Indices[t], b = skin.Indices[t + 1], c = skin.Indices[t + 2];
            V pa = skin.Vertices[a], pb = skin.Vertices[b], pc = skin.Vertices[c];
            if (MathF.Max(pa.Y, MathF.Max(pb.Y, pc.Y)) < bottom || MathF.Min(pa.Y, MathF.Min(pb.Y, pc.Y)) > top) continue;
            if (skip(a) || skip(b) || skip(c)) continue;
            float ax = skin.Uv[a].X * w, ay = skin.Uv[a].Y * h, bx = skin.Uv[b].X * w, by = skin.Uv[b].Y * h, cx = skin.Uv[c].X * w, cy = skin.Uv[c].Y * h;
            float area = (bx - ax) * (cy - ay) - (cx - ax) * (by - ay);
            if (MathF.Abs(area) < 1e-6f) continue;
            // One pixel past the edge, so no seam shows between neighbouring triangles.
            float slack = 1.5f * MathF.Max(MathF.Abs(bx - ax) + MathF.Abs(by - ay), MathF.Max(MathF.Abs(cx - ax) + MathF.Abs(cy - ay), MathF.Abs(cx - bx) + MathF.Abs(cy - by))) / MathF.Abs(area);
            for (int y = Math.Max(0, (int)MathF.Min(ay, MathF.Min(by, cy)) - 1); y <= Math.Min(h - 1, (int)MathF.Max(ay, MathF.Max(by, cy)) + 1); y++)
                for (int x = Math.Max(0, (int)MathF.Min(ax, MathF.Min(bx, cx)) - 1); x <= Math.Min(w - 1, (int)MathF.Max(ax, MathF.Max(bx, cx)) + 1); x++)
                {
                    float px = x + .5f - ax, py = y + .5f - ay;
                    float v = (px * (cy - ay) - (cx - ax) * py) / area, u = ((bx - ax) * py - px * (by - ay)) / area;
                    if (v < -slack || u < -slack || u + v > 1f + slack) continue;
                    ref float at = ref amount[y * w + x];
                    at = MathF.Max(at, dark(pa + (pb - pa) * v + (pc - pa) * u));
                }
        }
        for (int i = 0; i < amount.Length; i++)
            if (amount[i] > .004f) pixels[i] = RecipeColor.WithAlpha(RecipeColor.Lerp(pixels[i] & 0xffffff, shadow & 0xffffff, MathF.Min(1f, amount[i])), 255);
    }

    static readonly string[] Fingers = ["Thumb", "Index", "Middle", "Ring", "Little"];

    static void MoveJoints(V[] joints, Dictionary<string, int> index, float s, float build, float shoulders)
    {
        foreach (string side in new[] { "left", "right" })
        {
            float sign = side == "left" ? 1f : -1f;
            V Old(string name) => joints[index[side + name]];
            V arm = Old("UpperArm"), elbow = Old("LowerArm"), hand = Old("Hand");
            float outTo = new Trio(.175f, .185f, .228f).At(build) * shoulders * s;
            const float longer = 1.05f;
            V newArm = arm with { X = sign * outTo };
            V newElbow = newArm + (elbow - arm) * longer, newHand = newElbow + (hand - elbow) * longer;
            foreach (var (name, i) in index)
                if (name.StartsWith(side) && Fingers.Any(name.Contains)) joints[i] += newHand - hand;
            joints[index[side + "Shoulder"]] += new V((newArm.X - arm.X) * .35f, 0, 0);
            joints[index[side + "UpperArm"]] = newArm; joints[index[side + "LowerArm"]] = newElbow; joints[index[side + "Hand"]] = newHand;

            // A wider stance keeps heavier legs apart.
            joints[index[side + "UpperLeg"]] += new V(sign * new Trio(0f, .003f, .013f).At(build) * s, 0, 0);
            joints[index[side + "LowerLeg"]] += new V(sign * new Trio(.008f, .013f, .034f).At(build) * s, 0, 0);
            V step = new(sign * new Trio(.010f, .017f, .044f).At(build) * s, 0, 0);
            joints[index[side + "Foot"]] += step;
            joints[index[side + "Toes"]] += step;
        }
    }

    /// <summary>The lower edge of the chest muscles, for both the relief and the painted shadow.</summary>
    static float ChestEdge(float x) => 1.318f + .036f * Smooth(.05f, .15f, x);

    static V OnTorso(V p, float y, float s, float build, float muscle, float shoulders, float waist, float hips)
    {
        int k = 0;
        while (k < Torso.Length - 2 && y > Torso[k + 1].Y) k++;
        float t = Math.Clamp((y - Torso[k].Y) / (Torso[k + 1].Y - Torso[k].Y), 0f, 1f);
        float Between(Func<(float Y, Trio Width, Trio Front, Trio Back), float> of)
        {
            // Catmull-Rom, so the outline has no corner at the measured heights.
            float a = of(Torso[Math.Max(k - 1, 0)]), b = of(Torso[k]), c = of(Torso[k + 1]), d = of(Torso[Math.Min(k + 2, Torso.Length - 1)]);
            return b + .5f * t * (c - a + t * (2 * a - 5 * b + 4 * c - d + t * (3 * (b - c) + d - a)));
        }
        float chest = Smooth(1.24f, 1.36f, y), belly = Smooth(.96f, 1.14f, y) * Smooth(1.42f, 1.20f, y), seat = Smooth(1.18f, 1.02f, y);
        float width = Between(r => r.Width.At(build)) * (1f + (shoulders - 1f) * .7f * chest + (waist - 1f) * .7f * belly + (hips - 1f) * seat);
        float front = Between(r => r.Front.At(build)) * (1f + (waist - 1f) * .7f * belly) - Axis;
        float back = Between(r => r.Back.At(build)) * (1f + (hips - 1f) * .4f * seat) + Axis;

        float x = p.X / s, z = p.Z / s - Axis, length = MathF.Max(1e-4f, MathF.Sqrt(x * x + z * z));
        float dx = x / length, dz = z / length;
        const float power = 2.45f;
        float radius = MathF.Pow(MathF.Pow(MathF.Abs(dx) / width, power) + MathF.Pow(MathF.Abs(dz) / (dz > 0 ? front : back), power), -1f / power);
        x = MathF.Abs(dx * radius);

        float relief = 0f;
        if (dz > 0f)
        {
            float facing = Smooth(.12f, .45f, dz);
            // Chest muscles: flat plates with a firm lower edge that rises towards the armpit.
            float lower = ChestEdge(x / width * .172f);
            float plate = Smooth(lower - .008f, lower + .036f, y) * Smooth(1.475f, 1.40f, y) * Smooth(width * 1.05f, width * .55f, x);
            plate *= .55f + .45f * Smooth(.002f, .020f, x);
            relief += plate * facing * (new Trio(.003f, .006f, .011f).At(build) + .006f * muscle);
            // Stomach: a centre line, two outer lines and shallow steps between them.
            float column = Smooth(1.06f, 1.12f, y) * Smooth(1.33f, 1.29f, y);
            relief -= muscle * .0045f * column * Bell(x / .010f);
            relief -= muscle * .0045f * column * Bell((x - .062f * width / .13f) / .014f);
            foreach (float row in new[] { 1.160f, 1.214f, 1.268f })
                relief -= muscle * .0030f * Bell((y - row) / .010f) * Smooth(.066f, .045f, x) * Smooth(.004f, .014f, x);
        }
        else
        {
            relief -= (.004f + .005f * muscle) * Bell(x / .018f) * Smooth(1.05f, 1.12f, y) * Smooth(1.47f, 1.40f, y);
            relief += (.002f + .007f * muscle) * Bell((x - .085f * width / .16f) / .050f) * Bell((y - 1.385f) / .060f);
        }
        radius += relief;
        return new V(dx * radius * s, p.Y, (Axis + dz * radius) * s);
    }

    static void ShapeArms(Surface skin, V[] joints, Dictionary<string, int> index, float s, float build, float muscle)
    {
        float bulge = .75f + .5f * muscle;
        float upper = new Trio(1.24f, 1.48f, 1.98f).At(build), elbowSize = new Trio(1.10f, 1.26f, 1.60f).At(build);
        float fore = new Trio(1.13f, 1.37f, 1.80f).At(build), wrist = new Trio(1.12f, 1.27f, 1.70f).At(build), hand = new Trio(1.18f, 1.29f, 1.50f).At(build);
        // Bigger hands get wider and deeper more than longer, or they turn into paddles.
        float reach = new Trio(1.10f, 1.14f, 1.21f).At(build);
        foreach (string side in new[] { "left", "right" })
        {
            float sign = side == "left" ? 1f : -1f;
            V a = joints[index[side + "UpperArm"]], b = joints[index[side + "LowerArm"]], c = joints[index[side + "Hand"]];
            int shoulder = index[side + "Shoulder"];
            var own = new HashSet<int>(index.Where(n => n.Key.StartsWith(side) && (n.Key.Contains("Arm") || n.Key.EndsWith("Hand") || Fingers.Any(n.Key.Contains))).Select(n => n.Value));
            for (int i = 0; i < skin.Vertices.Length; i++)
            {
                float w = Weight(skin, i, own.Contains);
                if (w <= 0f) continue;
                w = MathF.Min(1f, w + .5f * Weight(skin, i, n => n == shoulder));
                V p = skin.Vertices[i];
                float x = sign * p.X, t, size;
                V axis;
                if (x < sign * b.X)
                {
                    t = (x - sign * a.X) / MathF.Abs(b.X - a.X);
                    axis = V.Lerp(a, b, Math.Clamp(t, -.1f, 1f));
                    size = float.Lerp(upper, elbowSize, Smooth(.45f, 1f, t));
                    size += (upper - 1f) * .30f * bulge * Bell((t - .12f) / .24f);
                    // Biceps in front and triceps behind, just past the middle.
                    size += (.05f + .10f * build) * muscle * Bell((t - .50f) / .24f);
                }
                else if (x < sign * c.X)
                {
                    t = (x - sign * b.X) / MathF.Abs(c.X - b.X);
                    axis = V.Lerp(b, c, t);
                    size = t < .28f ? float.Lerp(elbowSize, fore, Smooth(0f, .28f, t)) : float.Lerp(fore, wrist, Smooth(.28f, .95f, t));
                }
                else
                {
                    axis = c with { X = p.X };
                    size = float.Lerp(wrist, hand, Smooth(0f, .05f, (x - sign * c.X) / s));
                    p.X = c.X + (p.X - c.X) * float.Lerp(1f, reach, w);
                }
                p.Y = axis.Y + (p.Y - axis.Y) * (1f + (size - 1f) * w);
                p.Z = axis.Z + (p.Z - axis.Z) * (1f + (size - 1f) * w);
                skin.Vertices[i] = p;
            }
            foreach (var (name, i) in index)
                if (name.StartsWith(side) && Fingers.Any(name.Contains)) joints[i] = c + (joints[i] - c) * new V(reach, hand, hand);
        }
    }

    static void ShapeLegs(Surface skin, V[] joints, Dictionary<string, int> index, float s, float build, float muscle, float thighs, float calves)
    {
        float top = new Trio(1.06f, 1.23f, 1.50f).At(build) * thighs, middle = new Trio(.99f, 1.15f, 1.42f).At(build) * thighs, knee = new Trio(1.04f, 1.16f, 1.50f).At(build);
        float calf = new Trio(1.05f, 1.16f, 1.38f).At(build) * calves, ankle = new Trio(1.08f, 1.16f, 1.34f).At(build), foot = new Trio(1.05f, 1.10f, 1.20f).At(build);
        foreach (string side in new[] { "left", "right" })
        {
            float sign = side == "left" ? 1f : -1f;
            V a = joints[index[side + "UpperLeg"]], b = joints[index[side + "LowerLeg"]], c = joints[index[side + "Foot"]];
            int[] own = [index[side + "UpperLeg"], index[side + "LowerLeg"], index[side + "Foot"], index[side + "Toes"]];
            for (int i = 0; i < skin.Vertices.Length; i++)
            {
                float w = Weight(skin, i, own.Contains);
                if (w <= 0f) continue;
                V p = skin.Vertices[i], axis;
                float size;
                if (p.Y > b.Y)
                {
                    float t = Math.Clamp((a.Y - p.Y) / (a.Y - b.Y), 0f, 1f);
                    axis = V.Lerp(a, b, t);
                    size = t < .4f ? float.Lerp(top, middle, Smooth(0f, .4f, t)) : float.Lerp(middle, knee, Smooth(.4f, .97f, t));
                    size += .05f * muscle * Bell((t - .72f) / .12f);
                }
                else if (p.Y > c.Y)
                {
                    float t = (b.Y - p.Y) / (b.Y - c.Y);
                    axis = V.Lerp(b, c, t);
                    size = t < .28f ? float.Lerp(knee, calf, Smooth(0f, .28f, t)) : float.Lerp(calf, ankle, Smooth(.28f, .90f, t));
                }
                else { axis = c; size = float.Lerp(foot, ankle, Smooth(.3f, 1f, p.Y / c.Y)); }
                float x = axis.X + (p.X - axis.X) * (1f + (size - 1f) * w);
                if (p.Y > c.Y && sign * p.X > .004f * s) x = sign * MathF.Max(sign * x, .004f * s);
                skin.Vertices[i] = new V(x, p.Y, axis.Z + (p.Z - axis.Z) * (1f + (size - 1f) * w));
            }
        }
    }

    /// <summary>Height of the edge where the face part meets the neck, lowest under the chin.</summary>
    static float Jaw(V p, V head, float s) => head.Y + s * (-.026f + .88f * Math.Clamp(.043f - (p.Z - head.Z) / s, 0f, .058f));

    static void ShapeNeck(Rig rig, V[] joints, Dictionary<string, int> index, float s, float build)
    {
        V low = joints[index["neck"]], high = joints[index["head"]];
        // The face is a part of its own that starts at the jaw line. Ease off before it, or the join opens.
        float size = new Trio(1.52f, 1.66f, 2.04f).At(build), top = new Trio(1.30f, 1.38f, 1.50f).At(build);
        if (rig.Parts.Find(p => p.Name == "skin_body") is { } part)
        {
            for (int i = 0; i < part.Vertices.Length; i++)
            {
                V p = part.Vertices[i];
                float t = (p.Y - low.Y) / (high.Y - low.Y);
                V axis = V.Lerp(low, high, Math.Clamp(t, 0f, 1.2f)) with { Y = p.Y };
                float reach = V.Distance(p, axis) / s;
                float amount = Smooth(-.45f, .15f, t) * Smooth(-.002f, -.060f * s, p.Y - Jaw(p, high, s)) * Smooth(.085f, .050f, reach);
                if (amount > 0f) part.Vertices[i] = axis + (p - axis) * (1f + (float.Lerp(size, top, Smooth(.1f, .8f, t)) - 1f) * amount);
            }
        }
    }

    /// <summary>
    /// A heavier jaw for a heavier body. It works from position alone and moves the face and the skin
    /// around it together, so the join between them stays closed.
    /// </summary>
    static void WidenJaw(Rig rig, V head, float s, float build)
    {
        // Save exact pairs before the jaw changes the outer corners. Rejoin
        // after applying the preset so existing designs keep their silhouette.
        if (rig.Parts.Find(p => p.Name == "face_skin") is { } skin &&
            rig.Parts.Find(p => p.Name == "face_mouth") is { } mouth)
        {
            var outer = skin.Indices.Distinct().ToLookup(i => skin.Vertices[i]);
            rig.LipPairs = mouth.Indices.Distinct()
                .SelectMany(j => outer[mouth.Vertices[j]].Select(i => (i, j))).ToArray();
        }
        float wider = new Trio(.02f, .04f, .07f).At(build);
        foreach (var part in rig.Parts)
        {
            if (part.Name is not ("skin_body" or "face_skin")) continue;
            for (int i = 0; i < part.Vertices.Length; i++)
            {
                V p = part.Vertices[i];
                float y = (p.Y - head.Y) / s, across = MathF.Abs(p.X) / s;
                // Stop below the eyes: the lid controls need the lids exactly where they fit the eyeballs.
                if (y is < -.09f or > .045f || across > .12f) continue;
                part.Vertices[i].X *= 1f + wider * Bell((y + .004f) / .036f) * Smooth(.045f, .022f, y) * Smooth(.004f, .034f, across) * Smooth(-.070f, -.020f, (p.Z - head.Z) / s);
            }
        }
    }

    static float Weight(Surface skin, int i, Func<int, bool> bone)
    {
        float sum = 0f;
        for (int k = i * 4; k < i * 4 + 4; k++) if (bone(skin.Bones[k])) sum += skin.Weights[k];
        return sum;
    }

    static float Smooth(float from, float to, float x)
    {
        float t = Math.Clamp((x - from) / (to - from), 0f, 1f);
        return t * t * (3f - 2f * t);
    }
    static float Bell(float x) => MathF.Exp(-x * x);

    /// <summary>Joins the copies of a point that the texture seams made, so smoothing cannot open a crack.</summary>
    sealed class Weld
    {
        readonly int[] group;
        readonly List<int>[] near;
        readonly int count;

        public Weld(Surface skin)
        {
            var known = new Dictionary<(int, int, int), int>();
            var place = new List<V>();
            group = new int[skin.Vertices.Length];
            for (int i = 0; i < group.Length; i++)
            {
                V p = skin.Vertices[i];
                var key = ((int)MathF.Round(p.X * 20000f), (int)MathF.Round(p.Y * 20000f), (int)MathF.Round(p.Z * 20000f));
                // Two copies can fall on either side of a rounding step. Taken as separate points, a patch smooths alone and shrinks into a hole.
                int g = -1;
                for (int x = -1; x <= 1 && g < 0; x++) for (int y = -1; y <= 1 && g < 0; y++) for (int z = -1; z <= 1 && g < 0; z++)
                    if (known.TryGetValue((key.Item1 + x, key.Item2 + y, key.Item3 + z), out int found) && V.DistanceSquared(place[found], p) < 1.6e-9f) g = found;
                if (g < 0) { known[key] = g = place.Count; place.Add(p); }
                group[i] = g;
            }
            count = place.Count;
            var sets = new HashSet<int>[count];
            for (int i = 0; i < count; i++) sets[i] = [];
            for (int t = 0; t + 2 < skin.Indices.Length; t += 3)
                for (int k = 0; k < 3; k++)
                {
                    int a = group[skin.Indices[t + k]], b = group[skin.Indices[t + (k + 1) % 3]];
                    if (a != b) { sets[a].Add(b); sets[b].Add(a); }
                }
            near = sets.Select(n => n.Order().ToList()).ToArray();
        }

        public void Smooth(Surface skin, Func<V, float> amount, int rounds)
        {
            var at = new V[count];
            for (int i = 0; i < group.Length; i++) at[group[i]] = skin.Vertices[i];
            var strength = at.Select(amount).ToArray();
            for (int round = 0; round < rounds; round++)
            {
                var next = (V[])at.Clone();
                for (int g = 0; g < count; g++)
                {
                    if (strength[g] == 0f || near[g].Count < 3) continue;
                    V sum = V.Zero;
                    foreach (int n in near[g]) sum += at[n];
                    next[g] = V.Lerp(at[g], sum / near[g].Count, strength[g]);
                }
                at = next;
            }
            for (int i = 0; i < group.Length; i++)
                if (strength[group[i]] != 0f) skin.Vertices[i] = at[group[i]];
        }
    }
}
