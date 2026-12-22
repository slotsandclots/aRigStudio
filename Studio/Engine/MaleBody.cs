namespace Studio;

/// <summary>
/// Reshapes the base body into a male one. The mesh, joints, weights and expressions stay the
/// same ones, so clothes, poses and exports work on it as they do on every other character.
/// </summary>
static class MaleBody
{
    public static bool Wanted(BodySpec spec) => spec.Form.Equals("male", StringComparison.OrdinalIgnoreCase);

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
        (0.94f, new(.140f, .150f, .170f), new(.078f, .086f, .104f), new(.084f, .090f, .106f)),
        (1.00f, new(.138f, .147f, .166f), new(.082f, .089f, .108f), new(.084f, .090f, .106f)),
        (1.07f, new(.127f, .137f, .158f), new(.086f, .093f, .113f), new(.074f, .080f, .098f)),
        (1.15f, new(.114f, .127f, .153f), new(.086f, .093f, .115f), new(.053f, .059f, .080f)),
        (1.22f, new(.115f, .131f, .163f), new(.087f, .097f, .121f), new(.044f, .052f, .078f)),
        (1.30f, new(.125f, .146f, .187f), new(.092f, .105f, .134f), new(.055f, .066f, .096f)),
        (1.38f, new(.134f, .159f, .206f), new(.092f, .107f, .140f), new(.067f, .080f, .113f)),
        (1.44f, new(.136f, .162f, .208f), new(.080f, .094f, .124f), new(.070f, .083f, .116f)),
        (1.50f, new(.130f, .155f, .196f), new(.060f, .070f, .092f), new(.066f, .078f, .108f)),
    ];
    const float HipsAt = 1.066f, NeckAt = 1.506f, Axis = .018f;

    public static void Shape(Rig rig, V[] joints, Dictionary<string, int> index, BodySpec spec)
    {
        if (rig.Parts.Find(p => p.Name == "skin_body") is not { } skin) return;
        float build = Math.Clamp(spec.Build, 0f, 1f), muscle = Math.Clamp(spec.Muscle, 0f, 1f);
        // The other sliders keep their meaning around their usual resting values.
        float shoulders = Math.Clamp(spec.Shoulders / .96f, .85f, 1.2f), waist = Math.Clamp(spec.Waist / .90f, .8f, 1.3f);
        float hips = Math.Clamp(spec.Hips / 1.05f, .85f, 1.25f), thighs = Math.Clamp(spec.Thighs * spec.LegThickness, .8f, 1.3f), calves = Math.Clamp(spec.Calves, .8f, 1.2f);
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
                float deeper = new Trio(1.02f, 1.10f, 1.38f).At(build) - 1f;
                p.Z = Axis * s + (p.Z - Axis * s) * (1f + deeper * yoke * (1f - mask));
                float slope = Smooth(.025f, .055f, MathF.Abs(p.X) / s) * Smooth(.170f, .080f, MathF.Abs(p.X) / s);
                p.Y += (new Trio(.001f, .005f, .020f).At(build) + .004f * muscle) * s * yoke * slope;
            }
            skin.Vertices[i] = p;
        }

        ShapeArms(skin, joints, index, s, build, muscle);
        ShapeLegs(skin, joints, index, s, build, muscle, thighs, calves);
        ShapeNeck(rig, joints, index, s, build);
        weld.Smooth(skin, p =>
        {
            float y = Level(p.Y), x = MathF.Abs(p.X) / s, edge = shoulderX / s;
            float armpit = Smooth(1.30f, 1.37f, y) * Smooth(1.54f, 1.50f, y) * Smooth(edge - .075f, edge - .045f, x) * Smooth(edge + .055f, edge + .02f, x);
            float seat = Smooth(.88f, .93f, y) * Smooth(1.05f, 1.0f, y) * .8f;
            return .5f * MathF.Max(armpit, seat);
        }, 8);
        weld.Smooth(skin, p => Level(p.Y) is > .95f and < 1.50f && MathF.Abs(p.X) < shoulderX ? .25f : 0f, 2);
    }

    static readonly string[] Fingers = ["Thumb", "Index", "Middle", "Ring", "Little"];

    static void MoveJoints(V[] joints, Dictionary<string, int> index, float s, float build, float shoulders)
    {
        foreach (string side in new[] { "left", "right" })
        {
            float sign = side == "left" ? 1f : -1f;
            V Old(string name) => joints[index[side + name]];
            V arm = Old("UpperArm"), elbow = Old("LowerArm"), hand = Old("Hand");
            float outTo = new Trio(.152f, .172f, .212f).At(build) * shoulders * s;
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
        float chest = Smooth(1.24f, 1.36f, y), belly = Smooth(1.04f, 1.14f, y) * Smooth(1.32f, 1.22f, y), seat = Smooth(1.12f, 1.04f, y);
        float width = Between(r => r.Width.At(build)) * (1f + (shoulders - 1f) * .7f * chest + (waist - 1f) * belly + (hips - 1f) * seat);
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
            float lower = 1.318f + .030f * Smooth(.05f, .14f, x);
            float plate = Smooth(lower, lower + .030f, y) * Smooth(1.475f, 1.40f, y) * Smooth(width * .98f, width * .62f, x);
            plate *= .55f + .45f * Smooth(.002f, .020f, x);
            relief += plate * facing * (new Trio(.003f, .007f, .018f).At(build) + .009f * muscle);
            // Stomach: a centre line, two outer lines and shallow steps between them.
            float column = Smooth(1.06f, 1.12f, y) * Smooth(1.33f, 1.29f, y);
            relief -= muscle * .0045f * column * Bell(x / .010f);
            relief -= muscle * .0045f * column * Bell((x - .062f * width / .13f) / .014f);
            foreach (float row in new[] { 1.165f, 1.222f, 1.278f })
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
        float upper = new Trio(1.10f, 1.34f, 1.98f).At(build), elbowSize = new Trio(1.06f, 1.18f, 1.52f).At(build);
        float fore = new Trio(1.08f, 1.26f, 1.66f).At(build), wrist = new Trio(1.08f, 1.20f, 1.42f).At(build), hand = new Trio(1.05f, 1.11f, 1.22f).At(build);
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
                    size += (upper - 1f) * .22f * bulge * Bell((t - .12f) / .24f);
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
                    p.X = c.X + (p.X - c.X) * float.Lerp(1f, hand, w);
                }
                p.Y = axis.Y + (p.Y - axis.Y) * (1f + (size - 1f) * w);
                p.Z = axis.Z + (p.Z - axis.Z) * (1f + (size - 1f) * w);
                skin.Vertices[i] = p;
            }
            foreach (var (name, i) in index)
                if (name.StartsWith(side) && Fingers.Any(name.Contains)) joints[i] = c + (joints[i] - c) * hand;
        }
    }

    static void ShapeLegs(Surface skin, V[] joints, Dictionary<string, int> index, float s, float build, float muscle, float thighs, float calves)
    {
        float top = new Trio(.98f, 1.04f, 1.24f).At(build) * thighs, middle = new Trio(1.00f, 1.10f, 1.34f).At(build) * thighs, knee = new Trio(1.05f, 1.13f, 1.32f).At(build);
        float calf = new Trio(1.03f, 1.15f, 1.40f).At(build) * calves, ankle = new Trio(1.08f, 1.16f, 1.34f).At(build), foot = new Trio(1.05f, 1.10f, 1.20f).At(build);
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

    /// <summary>Works from position alone, so the seam between body and face moves as one.</summary>
    static void ShapeNeck(Rig rig, V[] joints, Dictionary<string, int> index, float s, float build)
    {
        V low = joints[index["neck"]], high = joints[index["head"]];
        float size = new Trio(1.14f, 1.34f, 1.78f).At(build);
        foreach (var part in rig.Parts)
        {
            if (part.Name is not ("skin_body" or "face_skin")) continue;
            for (int i = 0; i < part.Vertices.Length; i++)
            {
                V p = part.Vertices[i];
                float t = (p.Y - low.Y) / (high.Y - low.Y);
                V axis = V.Lerp(low, high, Math.Clamp(t, 0f, 1.2f)) with { Y = p.Y };
                float reach = V.Distance(p, axis) / s;
                float amount = Smooth(-.45f, .15f, t) * Smooth(1.35f, .80f, t) * Smooth(.085f, .050f, reach);
                if (amount > 0f) part.Vertices[i] = axis + (p - axis) * (1f + (size - 1f) * amount);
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
            group = new int[skin.Vertices.Length];
            for (int i = 0; i < group.Length; i++)
            {
                V p = skin.Vertices[i];
                var key = ((int)MathF.Round(p.X * 20000f), (int)MathF.Round(p.Y * 20000f), (int)MathF.Round(p.Z * 20000f));
                if (!known.TryGetValue(key, out int g)) known[key] = g = known.Count;
                group[i] = g;
            }
            count = known.Count;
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
                    if (strength[g] <= 0f || near[g].Count < 3) continue;
                    V sum = V.Zero;
                    foreach (int n in near[g]) sum += at[n];
                    next[g] = V.Lerp(at[g], sum / near[g].Count, strength[g]);
                }
                at = next;
            }
            for (int i = 0; i < group.Length; i++)
                if (strength[group[i]] > 0f) skin.Vertices[i] = at[group[i]];
        }
    }
}
