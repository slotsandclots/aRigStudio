namespace Studio;

/// <summary>
/// The finished female body, asked for with <c>body.finish</c>: twice the detail with rounded edges, one flowing line from waist to
/// knee, even shading, modelled hands, and the few marks an illustrator draws in, such as collarbones and knees. The clothes are
/// fitted on top of it, so they follow the same lines.
/// </summary>
static class BodyFinish
{
    static float Smooth(float a, float b, float x) { float t = Math.Clamp((x - a) / (b - a), 0f, 1f); return t * t * (3 - 2 * t); }
    static float Bell(float x) => MathF.Exp(-x * x);

    public static bool Wanted(BodySpec body) => body.Finish > 0 && !MaleBody.Wanted(body);

    static Surface? Skin(Rig rig) => rig.Parts.Find(p => p.Name == "skin_body");

    static bool Arm(string bone) => bone.Contains("Arm") || bone.Contains("Hand") || bone.Contains("Thumb") || bone.Contains("Index") || bone.Contains("Middle") || bone.Contains("Ring") || bone.Contains("Little");

    internal static float[] ArmShare(Rig rig, Surface skin)
    {
        var arm = rig.Base.Select(b => Arm(b.Name)).ToArray(); var share = new float[skin.Vertices.Length];
        for (int i = 0; i < share.Length; i++) for (int k = 0; k < 4; k++) if (arm[skin.Bones[4 * i + k]]) share[i] += skin.Weights[4 * i + k];
        return share;
    }

    /// <summary>Evens out the outline before the detail is doubled. The base has a corner at the hip and flat stretches down the thigh.</summary>
    public static void Shape(Rig rig, BodySpec body)
    {
        if (Skin(rig) is not { } skin) return;
        float amount = Math.Clamp(body.Finish, 0, 1), low = rig.Rest["leftLowerLeg"].Y - .10f, high = rig.Rest["chest"].Y;
        var arms = ArmShare(rig, skin);
        const float step = .006f; int count = (int)((high - low) / step) + 1;
        var wide = new float[count];
        // The outline at each height is where the triangles, not only their corners, reach furthest out.
        for (int t = 0; t < skin.Indices.Length; t += 3) for (int e = 0; e < 3; e++)
        {
            int a = skin.Indices[t + e], b = skin.Indices[t + (e + 1) % 3];
            if (arms[a] > .05f || arms[b] > .05f) continue;
            V p = skin.Vertices[a], q = skin.Vertices[b]; if (p.Y > q.Y) (p, q) = (q, p);
            for (int k = Math.Max(0, (int)MathF.Ceiling((p.Y - low) / step)); k < count && low + k * step <= q.Y; k++)
                wide[k] = MathF.Max(wide[k], MathF.Abs(float.Lerp(p.X, q.X, q.Y - p.Y < 1e-6f ? 0 : (low + k * step - p.Y) / (q.Y - p.Y))));
        }
        var even = new float[count];
        for (int k = 0; k < count; k++)
        {
            float sum = 0, all = 0;
            for (int j = -14; j <= 14; j++)
            {
                // Beyond the ends the line carries on the way it was going.
                int at = k + j; float v = at < 0 ? 2 * wide[0] - wide[Math.Min(-at, count - 1)] : at >= count ? 2 * wide[^1] - wide[Math.Max(0, 2 * (count - 1) - at)] : wide[at];
                float w = Bell(j / 6.5f); sum += v * w; all += w;
            }
            even[k] = sum / all;
        }
        for (int i = 0; i < skin.Vertices.Length; i++)
        {
            V p = skin.Vertices[i]; float at = (p.Y - low) / step;
            if (at <= 0 || at >= count - 1 || arms[i] > .05f) continue;
            int k = (int)at; float f = at - k, now = float.Lerp(wide[k], wide[k + 1], f), then = float.Lerp(even[k], even[k + 1], f);
            float outer = Smooth(.45f, 1f, MathF.Abs(p.X) / now), ends = Smooth(0, 10, at) * Smooth(count - 1, count - 11, at);
            skin.Vertices[i] = p with { X = p.X * (1 + (then / now - 1) * outer * ends * amount) };
        }
        Calves(rig, skin, amount);
        VrmLoader.RecomputeWeldedSmoothNormals(skin);
    }

    /// <summary>
    /// Seen from the side, the base has a hollow behind the knee and then a shelf of a calf. This lays the back of the leg along one long,
    /// shallow curve from the thigh to the heel, and keeps what the recipe asks of the calf as a gentle fullness on it.
    /// </summary>
    static void Calves(Rig rig, Surface skin, float amount)
    {
        foreach (string side in new[] { "left", "right" })
        {
            V knee = rig.Rest[side + "LowerLeg"], ankle = rig.Rest[side + "Foot"]; float shin = knee.Y - ankle.Y, sign = MathF.Sign(knee.X);
            const int rows = 41; const float from = -.40f, to = .92f; var back = new float[rows]; var front = new float[rows]; Array.Fill(back, 9); Array.Fill(front, -9);
            for (int t = 0; t < skin.Indices.Length; t += 3) for (int e = 0; e < 3; e++)
            {
                V p = skin.Vertices[skin.Indices[t + e]], q = skin.Vertices[skin.Indices[t + (e + 1) % 3]];
                if (p.X * sign <= 0 || q.X * sign <= 0 || MathF.Abs(p.X) > MathF.Abs(knee.X) * 2.4f) continue;
                for (int r = 0; r < rows; r++)
                {
                    float y = knee.Y - shin * float.Lerp(from, to, r / (rows - 1f)); if ((p.Y - y) * (q.Y - y) > 0 || p.Y == q.Y) continue;
                    float z = float.Lerp(p.Z, q.Z, (y - p.Y) / (q.Y - p.Y)); back[r] = MathF.Min(back[r], z); front[r] = MathF.Max(front[r], z);
                }
            }
            if (back.Any(v => v > 8)) continue;
            float[] Even(float[] line, float wide)
            {
                var next = new float[rows];
                for (int r = 0; r < rows; r++)
                {
                    float sum = 0, all = 0;
                    for (int j = -16; j <= 16; j++) { int at = r + j; float v = at < 0 ? 2 * line[0] - line[-at] : at >= rows ? 2 * line[^1] - line[2 * (rows - 1) - at] : line[at], w = Bell(j / wide); sum += v * w; all += w; }
                    next[r] = sum / all;
                }
                return next;
            }
            float[] calmBack = Even(back, 6f), calmFront = Even(front, 3f);
            for (int i = 0; i < skin.Vertices.Length; i++)
            {
                V p = skin.Vertices[i]; float at = ((knee.Y - p.Y) / shin - from) / (to - from) * (rows - 1);
                if (p.X * sign <= 0 || at <= 0 || at >= rows - 1 || MathF.Abs(p.X) > MathF.Abs(knee.X) * 2.4f) continue;
                int r = (int)at; float f = at - r, ends = Smooth(0, 8, at) * Smooth(rows - 1, rows - 8, at) * amount;
                float b = float.Lerp(back[r], back[r + 1], f), a = float.Lerp(front[r], front[r + 1], f), nb = float.Lerp(calmBack[r], calmBack[r + 1], f), na = float.Lerp(calmFront[r], calmFront[r + 1], f);
                float share = Math.Clamp((p.Z - b) / MathF.Max(.01f, a - b), 0, 1);
                // The kneecap stands a little proud, with a shallow dip above and below it.
                float down = (knee.Y - p.Y) / shin, cap = .009f * Bell((down + .01f) / .085f) - .005f * Bell((down - .17f) / .10f) - .004f * Bell((down + .18f) / .09f) + .010f * Bell((down - .45f) / .22f);
                float middle = Bell((p.X - knee.X) / (.095f * shin));
                skin.Vertices[i] = p with { Z = p.Z + ends * (float.Lerp(nb - b, na - a, share) + cap * shin * middle * Smooth(.45f, .95f, share)) };
            }
        }
    }

    /// <summary>Evens a man's arm from shoulder to wrist, so the elbow stops pinching between two swellings.</summary>
    public static void MaleArms(Rig rig, float amount)
    {
        if (Skin(rig) is not { } skin) return;
        var arm = ArmShare(rig, skin);
        foreach (string side in new[] { "left", "right" })
        {
            V top = rig.Rest[side + "UpperArm"], elbow = rig.Rest[side + "LowerArm"], wrist = rig.Rest[side + "Hand"]; V along = V.Normalize(wrist - top); float length = V.Distance(top, wrist);
            const int bins = 48; var low = new V[bins]; var high = new V[bins]; for (int k = 0; k < bins; k++) { low[k] = new(9); high[k] = new(-9); }
            float At(V p) => V.Dot(p - top, along) / length;
            V Axis(float t) => top + along * (t * length);
            bool Mine(int i) => arm[i] > .5f && skin.Vertices[i].X * top.X > 0;
            // Measured along the edges and not only at their ends, so the outline has no steps in it.
            for (int q = 0; q < skin.Indices.Length; q += 3) for (int e = 0; e < 3; e++)
            {
                int i = skin.Indices[q + e], j = skin.Indices[q + (e + 1) % 3]; if (!Mine(i) || !Mine(j)) continue;
                float ti = At(skin.Vertices[i]) * (bins - 1), tj = At(skin.Vertices[j]) * (bins - 1); V di = skin.Vertices[i] - Axis(ti / (bins - 1)), dj = skin.Vertices[j] - Axis(tj / (bins - 1));
                if (ti > tj) (ti, tj, di, dj) = (tj, ti, dj, di);
                for (int k = Math.Max(0, (int)MathF.Ceiling(ti)); k < bins && k <= tj; k++)
                {
                    V d = V.Lerp(di, dj, tj - ti < 1e-6f ? 0 : (k - ti) / (tj - ti)); low[k] = V.Min(low[k], d); high[k] = V.Max(high[k], d);
                }
            }
            V[] Calm(V[] a) => Enumerable.Range(0, bins).Select(k =>
            {
                V sum = V.Zero; float all = 0;
                // The same reach on both sides, so the ends of the arm stay where they are.
                int reach = Math.Min(9, Math.Min(k, bins - 1 - k));
                for (int n = k - reach; n <= k + reach; n++) { if (a[n].Length() > 5) continue; float w = Bell((n - k) / 5.5f); sum += a[n] * w; all += w; }
                return all > 0 ? sum / all : a[k];
            }).ToArray();
            V[] calmLow = Calm(low), calmHigh = Calm(high);
            static V Read(V[] a, float t) { float f = Math.Clamp(t, 0, 1) * (bins - 1); int k = Math.Min((int)f, bins - 2); return V.Lerp(a[k], a[k + 1], f - k); }
            for (int i = 0; i < skin.Vertices.Length; i++)
            {
                if (skin.Vertices[i].X * top.X <= 0 || arm[i] <= 0) continue;
                V p = skin.Vertices[i]; float t = At(p), blend = amount * arm[i] * Smooth(.18f, .36f, t) * Smooth(.97f, .86f, t); if (blend <= 0) continue;
                V d = p - Axis(t), a = Read(low, t), b = Read(high, t), c = Read(calmLow, t), e = Read(calmHigh, t);
                float Move(float x, float a0, float b0, float a1, float b1) => b0 - a0 < .01f ? x : float.Lerp(a1, b1, (x - a0) / (b0 - a0));
                V moved = new(d.X, Move(d.Y, a.Y, b.Y, c.Y, e.Y), Move(d.Z, a.Z, b.Z, c.Z, e.Z));
                skin.Vertices[i] = Axis(t) + V.Lerp(d, moved, blend);
            }
        }
        skin.Original = (V[])skin.Vertices.Clone();
    }

    /// <summary>Hands over from the thigh to the shin close to the joint, so a bent knee has a corner in front and a crease behind.</summary>
    static void Knees(Rig rig, Surface skin, float amount)
    {
        foreach (string side in new[] { "left", "right" })
        {
            V knee = rig.Rest[side + "LowerLeg"], ankle = rig.Rest[side + "Foot"]; float shin = knee.Y - ankle.Y, sign = MathF.Sign(knee.X);
            ushort upper = (ushort)rig.Base.FindIndex(b => b.Name == side + "UpperLeg"), lower = (ushort)rig.Base.FindIndex(b => b.Name == side + "LowerLeg");
            for (int i = 0; i < skin.Vertices.Length; i++)
            {
                V p = skin.Vertices[i]; float t = (knee.Y - p.Y) / shin; if (p.X * sign <= 0 || MathF.Abs(t) > .5f) continue;
                int a = -1, b = -1, free = -1;
                for (int k = 4 * i; k < 4 * i + 4; k++) if (skin.Weights[k] <= 0) free = k; else if (skin.Bones[k] == upper) a = k; else if (skin.Bones[k] == lower) b = k;
                float total = (a < 0 ? 0 : skin.Weights[a]) + (b < 0 ? 0 : skin.Weights[b]); if (total < .5f) continue;
                float ahead = Smooth(-.10f, .12f, (p.Z - knee.Z) / shin), wide = float.Lerp(.13f, .19f, ahead), old = b < 0 ? 0 : skin.Weights[b];
                float next = float.Lerp(old, total * Smooth(-wide, wide, t - .02f * ahead), amount);
                if (a < 0 && next < total) { a = free; free = -1; }
                if (b < 0 && next > 0) b = free;
                if (a < 0 || b < 0) continue;
                skin.Bones[a] = upper; skin.Bones[b] = lower; skin.Weights[a] = total - next; skin.Weights[b] = next;
            }
        }
    }

    /// <summary>Hands, even shading and drawn marks, once the skin has its full detail.</summary>
    public static void Finish(Rig rig, BodySpec body)
    {
        if (Skin(rig) is not { } skin) return;
        float amount = Math.Clamp(body.Finish, 0, 1);
        Knees(rig, skin, amount);
        var bones = rig.Base.Select((b, i) => (b.Name, i)).ToDictionary(b => b.Name, b => b.i);
        MaleBody.LiftShoulders(skin, rig.Base.Select(b => rig.Rest[b.Name]).ToArray(), bones, rig.Rest["neck"].Y / 1.45f);
        Shoulders(rig, amount);
        Even(rig, skin, amount);
        Draw(rig, skin, body, amount);
        MaleHands.Apply(rig, body, .84f);
    }

    /// <summary>One number for every place on the skin, whatever the seams, and the places next to each.</summary>
    static (int[] Number, HashSet<int>[] Near) Joined(Surface skin)
    {
        var number = new int[skin.Vertices.Length]; var known = new Dictionary<(int, int, int), int>();
        for (int i = 0; i < number.Length; i++)
        {
            V p = skin.Vertices[i]; var key = ((int)MathF.Round(p.X * 10000), (int)MathF.Round(p.Y * 10000), (int)MathF.Round(p.Z * 10000));
            if (!known.TryGetValue(key, out number[i])) known[key] = number[i] = known.Count;
        }
        var near = new HashSet<int>[known.Count];
        for (int t = 0; t < skin.Indices.Length; t += 3) for (int e = 0; e < 3; e++)
        {
            int a = number[skin.Indices[t + e]], b = number[skin.Indices[t + (e + 1) % 3]]; if (a == b) continue;
            (near[a] ??= []).Add(b); (near[b] ??= []).Add(a);
        }
        return (number, near);
    }

    /// <summary>Spreads the pull of the arm evenly over the back of the shoulder, so a lowered arm leaves no step there.</summary>
    public static void Shoulders(Rig rig, float amount)
    {
        if (Skin(rig) is not { } skin) return;
        var (number, near) = Joined(skin); int count = near.Length;
        var share = new Dictionary<int, float>[count]; var hold = new float[count];
        V arm = rig.Rest["leftUpperArm"]; float s = (rig.Rest["neck"].Y - rig.Rest["hips"].Y) / .40f;
        for (int i = 0; i < number.Length; i++)
        {
            int n = number[i]; if (share[n] != null) continue;
            var own = share[n] = [];
            for (int k = 4 * i; k < 4 * i + 4; k++) if (skin.Weights[k] > 0) own[skin.Bones[k]] = own.GetValueOrDefault(skin.Bones[k]) + skin.Weights[k];
            V p = skin.Vertices[i]; float away = V.Distance(new(MathF.Abs(p.X), p.Y, p.Z), arm + new V(-.015f * s, 0, -.03f * s)) / s;
            hold[n] = amount * Smooth(.135f, .085f, away) * Smooth(.03f, -.02f, (p.Z - arm.Z) / s);
        }
        for (int round = 0; round < 24; round++)
        {
            var next = (Dictionary<int, float>[])share.Clone();
            for (int n = 0; n < count; n++)
            {
                if (hold[n] <= 0 || near[n] == null) continue;
                var mix = share[n].ToDictionary(w => w.Key, w => w.Value * (1 - .6f * hold[n])); float part = .6f * hold[n] / near[n].Count;
                foreach (int o in near[n]) foreach (var (bone, w) in share[o]) mix[bone] = mix.GetValueOrDefault(bone) + w * part;
                next[n] = mix;
            }
            share = next;
        }
        for (int i = 0; i < number.Length; i++)
        {
            if (hold[number[i]] <= 0) continue;
            var best = share[number[i]].OrderByDescending(w => w.Value).ThenBy(w => w.Key).Take(4).ToArray(); float sum = best.Sum(w => w.Value);
            for (int k = 0; k < 4; k++) { skin.Bones[4 * i + k] = k < best.Length ? (ushort)best[k].Key : (ushort)0; skin.Weights[4 * i + k] = k < best.Length ? best[k].Value / sum : 0; }
        }
    }

    /// <summary>Flat anime shading turns every wobble in the surface directions into a ragged shadow edge.</summary>
    static void Even(Rig rig, Surface skin, float amount)
    {
        var (number, near) = Joined(skin);
        var normal = new V[near.Length]; var own = new V[near.Length]; var place = new V[near.Length];
        for (int i = 0; i < number.Length; i++) { place[number[i]] = skin.Vertices[i]; normal[number[i]] += skin.Normals[i]; }
        for (int i = 0; i < normal.Length; i++) own[i] = normal[i] = normal[i].LengthSquared() > 1e-12f ? V.Normalize(normal[i]) : V.UnitY;
        // The neck keeps its directions where it meets the face, and the feet are inside shoes.
        float neck = rig.Rest["neck"].Y;
        for (int round = 0; round < 16; round++)
        {
            var next = (V[])normal.Clone();
            for (int i = 0; i < next.Length; i++)
            {
                if (near[i] == null) continue;
                V sum = V.Zero; foreach (int n in near[i]) sum += normal[n];
                sum = normal[i] + sum / near[i].Count * 1.5f; if (sum.LengthSquared() > 1e-12f) next[i] = V.Normalize(sum);
            }
            normal = next;
        }
        for (int i = 0; i < number.Length; i++)
        {
            int n = number[i]; float hold = amount * Smooth(neck + .02f, neck - .03f, place[n].Y);
            V to = V.Lerp(own[n], normal[n], hold); skin.Normals[i] = to.LengthSquared() > 1e-12f ? V.Normalize(to) : own[n];
        }
        skin.OriginalNormals = (V[])skin.Normals.Clone();
    }

    static void Draw(Rig rig, Surface skin, BodySpec body, float amount)
    {
        if (skin.Pixels is not { } pixels) return;
        V neck = rig.Rest["neck"], arm = rig.Rest["leftUpperArm"], knee = rig.Rest["leftLowerLeg"], elbow = rig.Rest["leftLowerArm"], ankle = rig.Rest["leftFoot"], hips = rig.Rest["hips"], chest = rig.Rest["upperChest"];
        float s = (neck.Y - hips.Y) / .40f, shin = knee.Y - ankle.Y, front = Front(skin, knee.Y, knee.X);
        float spine = rig.Rest["spine"].Z;
        int skinRgb = RecipeColor.Parse(body.Skin, 0xFFE4D8), shade = RecipeColor.Parse(body.SkinShadow, 0xDBA4A4), line = RecipeColor.Scale(RecipeColor.Lerp(skinRgb, shade, .85f), .86f);
        float Marks(V p)
        {
            float x = MathF.Abs(p.X), dark = 0;
            void Line(float distance, float width, float strength) => dark = MathF.Max(dark, strength * Bell(distance / width));
            if (p.Y > chest.Y && x < arm.X * 1.1f)
            {
                if (p.Z > neck.Z)
                {
                    // Collarbones: from the notch out to the shoulder, firm at the notch and gone before the arm.
                    float along = x / arm.X, bone = neck.Y - .034f * s + .022f * s * MathF.Pow(along, 1.3f);
                    float under = p.Y - bone;
                    Line(under, (under > 0 ? .0022f : .0055f) * s, .62f * Smooth(.07f, .16f, along) * Smooth(.86f, .45f, along));
                }
                else Line(x, .006f * s, .22f * Smooth(chest.Y, chest.Y + .05f * s, p.Y) * Smooth(neck.Y, neck.Y - .04f * s, p.Y));
            }
            else if (p.Y > hips.Y && p.Z < spine && x < .03f) Line(x, .006f * s, .22f);
            float down = (knee.Y - p.Y) / shin, side = (x - knee.X) / shin, ahead = (p.Z - front) / shin;
            if (MathF.Abs(down) < .22f)
            {
                if (ahead > -.10f)
                {
                    // The kneecap: a soft cup below it and a short stroke at each side.
                    float cup = down - .055f + 9f * side * side;
                    Line(cup, cup < 0 ? .010f : .020f, .46f * Smooth(.072f, .030f, MathF.Abs(side)));
                    float stroke = MathF.Abs(side) - .078f - .10f * (down + .02f);
                    Line(stroke, .011f, .24f * Smooth(-.10f, -.05f, down) * Smooth(.05f, .0f, down));
                }
                // The fold behind the knee.
                else if (ahead < -.20f) Line(down + .01f - 1.2f * side * side, .010f, .30f * Smooth(.11f, .05f, MathF.Abs(side)));
            }
            // The inside of the elbow.
            if (MathF.Abs(x - elbow.X) < .03f && p.Z > elbow.Z + .008f) Line(x - elbow.X, .0035f, .26f * Smooth(.022f, .010f, MathF.Abs(p.Y - elbow.Y)));
            return dark * amount;
        }
        MaleBody.PaintSkin(skin, pixels, Marks, _ => false, ankle.Y, neck.Y + .02f, line);
    }

    static float Front(Surface skin, float y, float x) => skin.Vertices.Where(p => MathF.Abs(p.Y - y) < .02f && MathF.Abs(MathF.Abs(p.X) - x) < .02f).Select(p => p.Z).DefaultIfEmpty(0).Max();

    /// <summary>Takes the nails away when gloves cover the fingers, and evens out a dark speck where a fitted suit folds under between the legs.</summary>
    public static void TidyClothes(Rig rig, BodyMetrics m)
    {
        foreach (var suit in rig.Parts.Where(p => p.Name is "outfit_bodysuit" or "outfit_under_shorts"))
        {
            for (int i = 0; i < suit.Vertices.Length; i++)
            {
                V p = suit.Vertices[i];
                float near = Smooth(.075f, .035f, MathF.Abs(p.X)) * Smooth(m.CrotchY + .075f, m.CrotchY + .025f, p.Y) * Smooth(m.BackSpineZ - .01f, m.BackSpineZ + .03f, p.Z);
                if (near > 0) suit.Normals[i] = V.Normalize(V.Lerp(suit.Normals[i], V.Normalize(new V(p.X * 6, -.10f, 1)), near));
            }
            suit.OriginalNormals = (V[])suit.Normals.Clone();
        }
        if (Skin(rig) is not { } skin || rig.Parts.Find(p => p.Name == "skin_nails") is not { } nails) return;
        float tips = rig.Rest["leftMiddleDistal"].X;
        if (!skin.Indices.Any(i => skin.Vertices[i].X > tips)) rig.Parts.Remove(nails);
    }
}
