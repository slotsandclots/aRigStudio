using System.Numerics;

namespace Studio;

/// <summary>
/// An original female face. Its front is described as blended forms: a profile, an outline, a nose and lips. The points
/// of the shared face are laid onto those forms, so every blink, mouth sound and mood keeps working on the new shape.
/// Eyes, lashes, brows and the small drawn marks are painted again as clean shapes, measured in millimetres on the face.
/// </summary>
static class FemaleHead
{
    static float Smooth(float a, float b, float x) { float t = Math.Clamp((x - a) / (b - a), 0f, 1f); return t * t * (3 - 2 * t); }
    static float Bell(float x) => MathF.Exp(-x * x);
    static float Max(float a, float b, float k) { float h = Math.Clamp(.5f + .5f * (a - b) / k, 0f, 1f); return float.Lerp(b, a, h) + k * h * (1 - h); }

    /// <summary>A smooth curve through a table of heights and values that never swings past them.</summary>
    static float Along((float Y, float V)[] table, float y)
    {
        if (y <= table[0].Y) return table[0].V;
        for (int i = 1; i < table.Length; i++)
        {
            if (y > table[i].Y) continue;
            float Rise(int k) => (table[k].V - table[k - 1].V) / (table[k].Y - table[k - 1].Y);
            float Slope(int k)
            {
                if (k == 0) return Rise(1);
                if (k == table.Length - 1) return Rise(k);
                float a = Rise(k), b = Rise(k + 1);
                return a * b <= 0 ? 0 : 2 * a * b / (a + b);
            }
            float h = table[i].Y - table[i - 1].Y, t = (y - table[i - 1].Y) / h, t2 = t * t, t3 = t2 * t;
            return (2 * t3 - 3 * t2 + 1) * table[i - 1].V + (t3 - 2 * t2 + t) * h * Slope(i - 1) + (3 * t2 - 2 * t3) * table[i].V + (t3 - t2) * h * Slope(i);
        }
        return table[^1].V;
    }

    // Millimetres on a head 216 mm tall, measured up from the chin. Half width of the face at each height.
    static readonly (float, float)[] Outline =
        [(-4, 8f), (0, 12.5f), (4, 18.5f), (10, 27f), (18, 37f), (28, 48.2f), (38, 56.4f), (50, 63.8f), (62, 68f), (75, 71.5f), (88, 74.5f), (102, 77.5f), (118, 80f), (136, 82f)];
    // Depth of the middle of the face, without the nose and lips.
    static readonly (float, float)[] Front =
        [(-4, 64f), (1, 70f), (7, 74.4f), (13, 75.2f), (20, 76.0f), (30, 78.8f), (42, 79.8f), (58, 78.6f), (76, 77.6f), (92, 79.6f), (108, 83.2f), (124, 85.6f), (140, 85.8f)];
    static readonly (float, float)[] NoseHeight =
        [(40, 0f), (43.5f, 1.2f), (46.5f, 5.2f), (49.5f, 9.4f), (52, 10.2f), (56, 8.2f), (62, 5.2f), (70, 2.6f), (80, .8f), (90, 0f)];
    static readonly (float, float)[] NoseWidth = [(40, 6f), (46, 6.2f), (51, 5.6f), (60, 5.4f), (72, 6f), (90, 8f)];

    /// <summary>Everything below works in millimetres from the chin; Unit is one of them on this head.</summary>
    sealed class Form(float middle, float chin, float unit, float seam, FaceDesign look)
    {
        // The tables above, bent to this face.
        readonly (float, float)[] outline = Outline.Select(r => (r.Item1, r.Item2 * (1 + .42f * look.Chin * Smooth(18, 3, r.Item1) + .17f * look.Jaw * Bell((r.Item1 - 25) / 18) + .07f * look.Cheeks * Bell((r.Item1 - 58) / 20)))).ToArray();
        readonly (float, float)[] front = Front.Select(r => (r.Item1, r.Item2 + 3.4f * look.ChinDepth * Bell((r.Item1 - 8) / 10))).ToArray();
        readonly (float, float)[] nose = NoseHeight.Select(r => (r.Item1 + (r.Item1 is > 46 and < 57 ? 1.8f * look.NoseTurn : 0),
            r.Item2 * (1 + .28f * look.Nose) + (r.Item1 is > 55 and < 82 ? -1.1f * look.NoseTurn * Bell((r.Item1 - 66) / 9) : 0))).ToArray();
        public V In(V p) => new((p.X - middle) / unit, (p.Y - chin) / unit, p.Z / unit);
        public V Out(V p) => new(p.X * unit + middle, p.Y * unit + chin, p.Z * unit);

        float Relief(float x, float y, float amount)
        {
            float a = MathF.Abs(x), d = 0;
            if (y is > 40 and < 90) { float s = Along(NoseWidth, y); d += Along(nose, y) * Bell(a / s); }
            float lips = y - seam;
            d += (1 + .45f * look.Lips) * Bell(a / 9.5f) * (2.5f * Bell((lips - 3.0f) / 2.6f) + 2.2f * Bell((lips + 3.2f) / 2.5f) - 1.0f * Bell(lips / 1.5f));
            d -= .9f * Bell(a / 10f) * Bell((lips + 8.5f) / 3f);
            // The sockets sit a little back, beside the bridge.
            d -= 2.2f * Bell((a - 21) / 12f) * Bell((y - 84) / 12f);
            // The cheeks are fullest under the eyes.
            d += (2.6f + 1.4f * look.Cheeks) * Bell((a - 39) / 15f) * Bell((y - 56) / 13f) - .9f * Bell((a - 34) / 10f) * Bell((y - 33) / 9f);
            return d * amount;
        }

        /// <summary>Below 0 inside the face, above 0 outside.</summary>
        public float At(V p, float relief)
        {
            float a = MathF.Abs(p.X), w = Along(outline, p.Y), f = Along(front, p.Y);
            float z = p.Z - (p.Z > 0 ? Relief(p.X, p.Y, relief) * Smooth(15, 45, p.Z) : 0), deep = z > 0 ? f : 95;
            float n = float.Lerp(2.15f, 2.4f, Smooth(8, 45, p.Y));
            float slice = (MathF.Pow(MathF.Pow(a / w, n) + MathF.Pow(MathF.Abs(z) / deep, n), 1 / n) - 1) * MathF.Min(w, deep);
            float under = (68 - p.Z) * (.17f + .22f * Smooth(14, 48, a)) - p.Y;
            return Max(slice, under * .95f, 7);
        }

        public V Facing(V p, float relief, float e)
        {
            V g = new(At(p + new V(e, 0, 0), relief) - At(p - new V(e, 0, 0), relief), At(p + new V(0, e, 0), relief) - At(p - new V(0, e, 0), relief), At(p + new V(0, 0, e), relief) - At(p - new V(0, 0, e), relief));
            return g.LengthSquared() > 1e-10f ? V.Normalize(g) : V.UnitZ;
        }

        /// <summary>Lays a point on the surface, straight out from the axis of the head. Under the lips the axis stops, so the chin gets rounded cover.</summary>
        public V Lay(V p)
        {
            V from = new(0, Math.Clamp(p.Y, 42, 150), 0), way = p - from; float far = way.Length();
            if (far < 1) return p;
            way /= far;
            float low = 0, high = 160;
            for (int i = 0; i < 26; i++) { float m = (low + high) / 2; if (At(from + way * m, 1) > 0) high = m; else low = m; }
            return from + way * ((low + high) / 2);
        }
    }

    /// <summary>The ears are drawn on pieces of the picture of their own, so they are every piece but the largest.</summary>
    static HashSet<int> Ears(Surface skin)
    {
        var up = new int[skin.Vertices.Length]; for (int i = 0; i < up.Length; i++) up[i] = i;
        int Top(int i) { while (up[i] != i) i = up[i] = up[up[i]]; return i; }
        var places = new Dictionary<(V, Vector2), int>();
        for (int k = 0; k < skin.Indices.Length; k++)
        {
            int i = skin.Indices[k];
            if (places.TryGetValue((skin.Vertices[i], skin.Uv[i]), out int same)) up[Top(i)] = Top(same); else places[(skin.Vertices[i], skin.Uv[i])] = i;
            if (k % 3 != 0) up[Top(i)] = Top(skin.Indices[k - 1]);
        }
        var pieces = skin.Indices.Distinct().GroupBy(Top).OrderByDescending(g => g.Count()).ToArray();
        return pieces.Skip(1).SelectMany(g => g).ToHashSet();
    }

    public static void Apply(Rig rig, BodySpec body, FaceSpec face)
    {
        if (rig.Parts.Find(p => p.Name == "face_skin") is not { } skin || rig.Parts.Find(p => p.Name == "face_mouth") is not { } mouth
            || rig.Parts.Find(p => p.Name == "face_eye_white") is not { } white) return;
        rig.JoinMouthLining();
        FaceFinish.MeetLips(rig, name => name is "MTH_Angry" or "MTH_Neutral" or "MTH_Up" or "MTH_Down");
        Tune(rig);
        SkinRefine.Apply(rig, BodyFinish.Wanted(body) ? float.NegativeInfinity : rig.Rest["neck"].Y - .01f);
        var used = skin.Indices.Distinct().ToArray();
        var points = used.Select(i => skin.Vertices[i]).ToHashSet();
        var ears = Ears(skin);
        V[] seam = mouth.Indices.Select(i => mouth.Vertices[i]).Where(points.Contains).Distinct().ToArray();
        if (seam.Length < 6) throw new InvalidDataException("The new face does not fit this base: its mouth could not be found.");
        float middle = (rig.Rest["leftEye"].X + rig.Rest["rightEye"].X) / 2, chin = used.Min(i => skin.Vertices[i].Y);
        float unit = (rig.Rest["leftEye"].Y - chin) / 85.4f;
        var look = face.Design ?? new FaceDesign();
        var form = new Form(middle, chin, unit, seam.Average(p => p.Y - chin) / unit, look);
        float clean = Math.Clamp(look.CleanShade, 0, 1);
        V[] lips = seam.Select(form.In).ToArray();
        V[] rim = white.Indices.Select(i => white.Vertices[i]).Where(points.Contains).Distinct().Select(form.In).ToArray();
        var left = new Eye(rim.Where(p => p.X > 0)); var right = new Eye(rim.Where(p => p.X < 0).Select(p => p with { X = -p.X }));

        // Where each point of the skin goes. The edge towards the body, the ears and the rims of the eyes and mouth do not go themselves:
        // they follow the skin round them, so everything that sits in the openings moves along in one piece.
        var border = FreeEdge(skin).ToHashSet();
        var edge = border.Select(form.In).Where(p => p.Z < 45).ToArray();
        var anchors = new List<(V At, V By)>();
        var place = new Dictionary<V, V>(); var byEye = new List<(V Raw, V At, float Gap)>();
        foreach (int i in used)
        {
            V raw = skin.Vertices[i];
            if (place.ContainsKey(raw)) continue;
            V p = form.In(raw);
            if (ears.Contains(i)) continue;
            float near = edge.Length == 0 ? 99 : edge.Min(q => V.Distance(p, q));
            float hold = Smooth(0, 16, near) * Smooth(-4, 14, p.Z) * Smooth(146, 118, p.Y);
            V by = (form.Lay(p) - p) * hold;
            float gap = MathF.Min(left.Gap(p), right.Gap(p with { X = -p.X })), wide = MathF.Abs(p.X) / lips.Max(q => q.X);
            // The corners of the mouth rest a little higher than its middle.
            if (p.Z > 40) by.Y += 1.3f * Smooth(.25f, 1.05f, wide) * Smooth(2.4f, 1.2f, wide) * Bell((p.Y - lips[0].Y) / 6);
            place[raw] = by;
            if (gap < 12) byEye.Add((raw, p, gap));
            // The lips turn inward at the opening. What lies behind them follows the surface in front.
            if (gap > 3.2f && p.Z > 20) anchors.Add((p, by));
        }
        var grid = anchors.GroupBy(a => Cell(a.At)).ToDictionary(g => g.Key, g => g.ToArray());
        V Nearby(V p, float wide)
        {
            // Two reaches at once, so the middle of an eye, far from any skin, still moves smoothly.
            V sum = V.Zero; float all = 0; var (cx, cy) = Cell(p);
            for (int x = cx - 3; x <= cx + 3; x++) for (int y = cy - 3; y <= cy + 3; y++)
                if (grid.TryGetValue((x, y), out var some))
                    foreach (var (at, by) in some)
                    {
                        float d = (at.X - p.X) * (at.X - p.X) + (at.Y - p.Y) * (at.Y - p.Y);
                        float k = MathF.Exp(-d / (wide * wide)) + .0004f * MathF.Exp(-d / 196); sum += k * by; all += k;
                    }
            return all > 0 ? sum / all : V.Zero;
        }
        // The whites, iris, lids and lashes are layers. Each eye moves as one tilted plate, which keeps their order and leaves the iris round.
        var plates = new[] { Plate(left, 1), Plate(right, -1) };
        Func<V, V> Plate(Eye eye, int side)
        {
            var near = anchors.Where(a => a.At.X * side > 0 && eye.Gap(a.At with { X = a.At.X * side }) is > 3 and < 13).ToArray();
            Vector2 middle = eye.Middle; float all = 0, xx = 0, yy = 0, zx = 0, zy = 0; V mean = V.Zero;
            foreach (var (_, by) in near) { mean += by; all++; }
            if (all == 0) return _ => V.Zero;
            mean /= all;
            Vector2 centre = new(near.Average(n => n.At.X * side), near.Average(n => n.At.Y));
            foreach (var (at, by) in near)
            {
                float x = at.X * side - centre.X, y = at.Y - centre.Y;
                xx += x * x; yy += y * y; zx += x * (by.Z - mean.Z); zy += y * (by.Z - mean.Z);
            }
            float tx = zx / xx, ty = zy / yy;
            return p => mean + new V(0, 0, tx * (p.X * side - centre.X) + ty * (p.Y - centre.Y));
        }
        V Follow(V p)
        {
            float gap = p.Z < 20 ? 99 : MathF.Min(left.Gap(p), right.Gap(p with { X = -p.X }));
            float k = Smooth(3, 12, gap);
            V plate = k < 1 ? plates[p.X > 0 ? 0 : 1](p) : V.Zero;
            return k <= 0 ? plate : V.Lerp(plate, Nearby(p, 3), k);
        }
        foreach (var (raw, at, gap) in byEye) place[raw] = V.Lerp(plates[at.X > 0 ? 0 : 1](at), place[raw], Smooth(2, 12, gap));
        V[] roots = used.Where(i => ears.Contains(i) && (place.ContainsKey(skin.Vertices[i]) || border.Contains(skin.Vertices[i]))).Select(i => form.In(skin.Vertices[i])).Distinct().ToArray();

        V Smaller(V p)
        {
            // Smaller, and closer to the head.
            float side = p.X < 0 ? -1 : 1, a = MathF.Abs(p.X), root = 71, away = Smooth(0, 10, roots.Length == 0 ? a - root : roots.Min(q => V.Distance(p, q)));
            V small = new(side * (root + (a - root) * .60f), 74 + (p.Y - 74) * .86f, -4 + (p.Z + 4) * .86f);
            return (small - p) * away;
        }

        var between = new List<(int At, int A, int B, Surface Other)>();
        var copies = used.ToLookup(i => skin.Vertices[i]);
        foreach (var other in new[] { mouth, white })
            for (int t = 0; t < other.Indices.Length; t++)
            {
                int a = other.Indices[t], b = other.Indices[t % 3 == 2 ? t - 2 : t + 1];
                V from = other.Vertices[a], to = other.Vertices[b];
                if (from == to || !points.Contains(from) || !points.Contains(to)) continue;
                foreach (int i in copies[(from + to) / 2]) between.Add((i, a, b, other));
            }

        foreach (var part in rig.Parts.Where(p => p.MaterialGroup == "Face"))
        {
            var memory = new Dictionary<V, V>();
            foreach (int i in part.Indices.Distinct().ToArray())
            {
                V raw = part.Vertices[i], p = form.In(raw), by;
                bool ear = part == skin && ears.Contains(i);
                if (ear) by = place.TryGetValue(raw, out V joined) ? joined : border.Contains(raw) ? V.Zero : Smaller(p);
                else if (place.TryGetValue(raw, out V own)) by = own;
                else if (!memory.TryGetValue(raw, out by)) memory[raw] = by = Follow(p);
                // The new chin is shallower, so the lower teeth and the tongue sit further back and drop less.
                bool low = part == mouth && !points.Contains(raw) && (FaceFinish.IsTongue(part, i) || FaceFinish.IsLowerTooth(part, i));
                if (low) by += new V(-.08f * p.X, FaceFinish.IsTongue(part, i) ? .4f : -1.4f, -4.5f);
                if (!ear)
                    for (int m = 0; m < part.Morphs.Length; m++)
                    {
                        V delta = part.Morphs[m][i] / unit;
                        // The new surface bends differently, so a lid or lip that travels over it has to bend with it.
                        if (delta.LengthSquared() > 1e-4f) part.Morphs[m][i] = (delta * (low ? new V(1, .86f, 1) : V.One) + Follow(p + delta) - Follow(p)) * unit;
                    }
                part.Vertices[i] = raw + by * unit;
                if (part != skin || ear) continue;
                V now = p + by; float mine = Smooth(2, 18, edge.Length == 0 ? 99 : edge.Min(q => V.Distance(p, q))) * Smooth(-4, 16, p.Z) * Smooth(150, 124, p.Y);
                // Small relief is drawn, not shaded: it would break the one clean shadow edge an anime face has.
                V plain = form.Facing(now, .12f, 5);
                if (clean > 0)
                {
                    // Turned towards the front, the light sweeps over the face as one shape. The underside of the jaw keeps its own shade.
                    float k = clean * Smooth(-.93f, -.60f, plain.Y) * Smooth(-10, 30, p.Z);
                    plain = V.Normalize(new V(plain.X * (1 - .30f * k), plain.Y * (1 - .55f * k) + .10f * k, plain.Z + .42f * k));
                }
                part.Normals[i] = V.Normalize(V.Lerp(part.Normals[i], plain, mine));
            }
        }
        Lids(rig, form, skin, used, left, right);
        // The skin has twice the points of the parts it borders. Its extra ones stay on the straight line between their neighbours, or gaps would show.
        foreach (var (at, a, b, other) in between)
        {
            skin.Vertices[at] = (other.Vertices[a] + other.Vertices[b]) / 2;
            for (int m = 0; m < skin.Morphs.Length; m++) skin.Morphs[m][at] = (other.Morphs[m][a] + other.Morphs[m][b]) / 2;
        }
        foreach (var part in rig.Parts.Where(p => p.MaterialGroup == "Face")) { part.Original = (V[])part.Vertices.Clone(); part.OriginalNormals = (V[])part.Normals.Clone(); }

        Draw(rig, body, face, form, ears);
    }

    /// <summary>Clearer moods and vowels, adjusted before the face changes shape.</summary>
    static void Tune(Rig rig)
    {
        int Shape(string name) => Array.FindIndex(rig.Expressions, e => e.Equals(name, StringComparison.OrdinalIgnoreCase));
        int a = Shape("MTH_A");
        foreach (var part in rig.Parts.Where(p => p.Morphs.Length == rig.Expressions.Length))
        {
            void Scale(string name, V by, float open = 0)
            {
                int m = Shape(name); if (m < 0) return;
                for (int i = 0; i < part.Morphs[m].Length; i++) part.Morphs[m][i] = part.Morphs[m][i] * by + (open > 0 && a >= 0 ? part.Morphs[a][i] * open : V.Zero);
            }
            Scale("BRW_Angry", new(1.2f)); Scale("BRW_Sorrow", new(1.25f)); Scale("EYE_Angry", new(1.35f)); Scale("EYE_Sorrow", new(1.25f));
            // The small "oo" is a round opening and not a slit, and "ee" shows more than a sliver.
            Scale("MTH_U", new(.62f, 1, 1)); Scale("MTH_I", V.One, .16f);
        }
    }

    /// <summary>
    /// Closing the eye bunches the skin above it and lays the thick lid line flat to the viewer. Evens out the first, so the crease
    /// stays one arc, and draws the second in towards the edge of the lid.
    /// </summary>
    static void Lids(Rig rig, Form form, Surface skin, int[] used, Eye left, Eye right)
    {
        int[] shut = Enumerable.Range(0, rig.Expressions.Length).Where(m => rig.Expressions[m].StartsWith("EYE_Close", StringComparison.OrdinalIgnoreCase) || rig.Expressions[m].StartsWith("EYE_Joy", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (shut.Length == 0) return;
        float Gap(V p) => p.X > 0 ? left.Gap(p) : right.Gap(p with { X = -p.X });
        // The eyes have moved a little since they were measured; a millimetre does not matter here.
        var number = new Dictionary<V, int>(); var at = new Dictionary<int, int>();
        foreach (int i in used) { if (!number.TryGetValue(skin.Vertices[i], out int n)) number[skin.Vertices[i]] = n = number.Count; at[i] = n; }
        float Within(float x) => x > 0 ? Math.Clamp(x, left.In + 1, left.Out - 1) : -Math.Clamp(-x, right.In + 1, right.Out - 1);
        // How far each point of the upper lid goes along with its edge, and which points are that edge.
        var share = new float[number.Count]; var spot = new V[number.Count]; var rims = new List<int>();
        foreach (var (raw, n) in number)
        {
            V p = spot[n] = form.In(raw); if (p.Z < 25) continue;
            float gap = Gap(p), x = MathF.Abs(p.X); Eye e = p.X > 0 ? left : right;
            if (p.Y < e.Middle.Y) continue;
            if (gap < .9f) rims.Add(n);
            else share[n] = Smooth(.9f, 2.6f, gap) * Smooth(23, 17, gap) * Smooth(e.In - 7, e.In + 1, x) * Smooth(e.Out + 9, e.Out + 1, x) * Smooth(e.Middle.Y, e.Middle.Y + 5, p.Y);
        }
        foreach (int m in shut)
        {
            var by = new V[number.Count]; foreach (int i in used) by[at[i]] = skin.Morphs[m][i];
            // The skin above slides down like a blind: all of it follows the edge, less and less with height, so the crease stays one arc.
            for (int n = 0; n < by.Length; n++)
            {
                if (share[n] <= 0) continue;
                V sum = V.Zero; float all = 0;
                foreach (int q in rims)
                {
                    if (spot[q].X * spot[n].X < 0) continue;
                    float w = Bell((Within(spot[q].X) - Within(spot[n].X)) / 1.6f) + 1e-6f; sum += w * by[q]; all += w;
                }
                if (all <= 0) continue;
                float gap = Gap(spot[n]), down = 1 - Smooth(6.5f, 22, gap);
                by[n] = V.Lerp(by[n], sum / all * down, share[n]);
            }
            foreach (int i in used) skin.Morphs[m][i] = by[at[i]];
            foreach (string name in new[] { "face_eyeline", "face_eyelash" })
            {
                if (rig.Parts.Find(p => p.Name == name) is not { } line) continue;
                var ids = line.Indices.Distinct().ToArray(); V[] rest = ids.Select(i => form.In(line.Vertices[i])).ToArray();
                float[] far = rest.Select(Gap).ToArray();
                // The edge of the lid: the points of the strip that lie on the opening.
                var roots = Enumerable.Range(0, ids.Length).Where(k => far[k] < 1.2f && rest[k].Y > (rest[k].X > 0 ? left : right).Middle.Y).ToArray();
                if (roots.Length == 0 || ids.All(i => line.Morphs[m][i] == V.Zero)) continue;
                var drawn = new V[ids.Length];
                for (int k = 0; k < ids.Length; k++)
                {
                    drawn[k] = line.Morphs[m][ids[k]];
                    if (rest[k].Y < (rest[k].X > 0 ? left : right).Middle.Y - 2 || drawn[k].LengthSquared() < 1e-10f) continue;
                    V sum = V.Zero; float all = 0;
                    foreach (int q in roots)
                    {
                        if (rest[q].X * rest[k].X < 0) continue;
                        float w = Bell((rest[q].X - rest[k].X) / 3) + 1e-6f; sum += w * (line.Vertices[ids[q]] + line.Morphs[m][ids[q]]); all += w;
                    }
                    if (all <= 0) continue;
                    V root = sum / all, now = line.Vertices[ids[k]] + drawn[k];
                    drawn[k].Y += (root.Y - now.Y) * .38f * Smooth(.5f, 2.5f, far[k]);
                }
                // At the outer corner the upper line folds over the short lower one, and they would show through each other in shards.
                // The upper comes forward a little and the lower goes behind the skin.
                bool[] closing = [roots.Any(q => rest[q].X > 0 && drawn[q] != V.Zero), roots.Any(q => rest[q].X < 0 && drawn[q] != V.Zero)];
                for (int k = 0; k < ids.Length; k++)
                {
                    Eye e = rest[k].X > 0 ? left : right;
                    if (closing[rest[k].X > 0 ? 0 : 1]) drawn[k].Z += (rest[k].Y > e.Middle.Y - 2 ? .0032f * Smooth(e.Middle.X, e.Out - 5, MathF.Abs(rest[k].X)) : -.0040f * Smooth(e.Out - 9, e.Out - 4, MathF.Abs(rest[k].X)));
                    line.Morphs[m][ids[k]] = drawn[k];
                }
            }
            // A catchlight must not shine through a closed lid.
            if (rig.Parts.Find(p => p.Name == "face_eye_highlight") is { } light)
                foreach (int i in light.Indices.Distinct())
                {
                    bool mine = !rig.Expressions[m].EndsWith(light.Vertices[i].X > 0 ? "_R" : "_L", StringComparison.OrdinalIgnoreCase);
                    if (mine) light.Morphs[m][i].Z -= .004f;
                }
        }
    }

    /// <summary>
    /// Where the avatar file may draw its outline. Skin that folds when an eye shuts or the mouth pulls wide lets the outline shell
    /// poke through as stray dark specks, so there is none round the eyes and the corners of the mouth. Points and picture places are
    /// those of the file, which faces the other way.
    /// </summary>
    internal static byte[]? OutlineMask(Rig rig, ReadOnlySpan<float> points, bool backwards, ReadOnlySpan<float> uv)
    {
        const int size = 512;
        if (rig.Parts.Find(p => p.Name == "face_skin") is not { Style.QuietFolds: true } skin) return null;
        var on = skin.Indices.Select(i => skin.Vertices[i]).ToHashSet();
        V[] Shared(string name) => rig.Parts.Find(p => p.Name == name) is { } part ? part.Indices.Select(i => part.Vertices[i]).Where(on.Contains).Distinct().Select(v => backwards ? new V(-v.X, v.Y, -v.Z) : v).ToArray() : [];
        V[] eyes = Shared("face_eye_white"), mouth = Shared("face_mouth").Where(v => MathF.Abs(v.X) > .005f).ToArray();
        var mask = new int[size * size]; Array.Fill(mask, -1);
        for (int i = 0; i * 3 + 2 < points.Length; i++)
        {
            V p = new(points[i * 3], points[i * 3 + 1], points[i * 3 + 2]);
            float near = MathF.Min(eyes.Length == 0 ? 1 : eyes.Min(q => V.Distance(p, q)), mouth.Length == 0 ? 1 : mouth.Min(q => V.Distance(p, q)));
            int tone = (int)(255 * Smooth(.017f, .024f, near)); if (tone == 255) continue;
            // The width is read at the points only, so it is enough to mark the dots round each of them.
            int x = (int)MathF.Floor(uv[i * 2] * size - .5f), y = (int)MathF.Floor(uv[i * 2 + 1] * size - .5f);
            for (int dy = 0; dy < 2; dy++) for (int dx = 0; dx < 2; dx++)
            {
                int at = Math.Clamp(y + dy, 0, size - 1) * size + Math.Clamp(x + dx, 0, size - 1);
                mask[at] = unchecked((int)0xFF000000) | Math.Min(mask[at] & 255, tone) * 0x10101;
            }
        }
        return Png.Write(mask, size, size);
    }

    /// <summary>Mends two faults of the first face without changing how it looks: see <see cref="FaceSpec.TidyFolds"/>.</summary>
    internal static void Tidy(Rig rig)
    {
        if (rig.Parts.Find(p => p.Name == "face_skin") is { Style: { } style }) style.QuietFolds = true;
        if (rig.Parts.Find(p => p.Name == "face_mouth") is not { } mouth) return;
        // Wide vowels drop the lower teeth, and with a mood on top they come out through the chin. Hold them up and back, where
        // they stay out of sight. The moods are left alone: there the teeth would show in the smile.
        foreach (int m in new[] { "MTH_A", "MTH_O" }.Select(n => Array.IndexOf(rig.Expressions, n)).Where(m => m >= 0))
            foreach (int i in mouth.Indices.Distinct().Where(i => FaceFinish.IsLowerTooth(mouth, i)))
            {
                float far = MathF.Max(0, -mouth.Morphs[m][i].Y - .003f);
                mouth.Morphs[m][i] += new V(-MathF.Sign(mouth.Vertices[i].X) * .15f, .35f, -.6f) * far;
            }
    }

    static (int, int) Cell(V p) => ((int)MathF.Floor(p.X / 9), (int)MathF.Floor(p.Y / 9));

    static List<V> FreeEdge(Surface s)
    {
        var uses = new Dictionary<(V, V), int>();
        for (int t = 0; t + 2 < s.Indices.Length; t += 3)
            for (int k = 0; k < 3; k++)
            {
                V a = s.Vertices[s.Indices[t + k]], b = s.Vertices[s.Indices[t + (k + 1) % 3]];
                if (a == b) continue;
                var key = (a.X, a.Y, a.Z).CompareTo((b.X, b.Y, b.Z)) < 0 ? (a, b) : (b, a);
                uses[key] = uses.GetValueOrDefault(key) + 1;
            }
        return uses.Where(u => u.Value == 1).SelectMany(u => new[] { u.Key.Item1, u.Key.Item2 }).Distinct().ToList();
    }

    /// <summary>One eye opening seen from the front, in millimetres, as if it were the left one: the nose is at small x.</summary>
    sealed class Eye
    {
        readonly Vector2[] upper, lower;
        public readonly float In, Out, Low, High;
        public Vector2 Middle => new((In + Out) / 2, (Low + High) / 2);

        public Eye(IEnumerable<V> rim)
        {
            var p = rim.Select(v => new Vector2(v.X, v.Y)).OrderBy(v => v.X).ToArray();
            if (p.Length < 8) throw new InvalidDataException("The new face does not fit this base: its eyes could not be found.");
            In = p[0].X; Out = p[^1].X; Low = p.Min(v => v.Y); High = p.Max(v => v.Y);
            float Split(float x) => float.Lerp(p[0].Y, p[^1].Y, (x - In) / (Out - In));
            upper = p.Where((v, i) => i == 0 || i == p.Length - 1 || v.Y >= Split(v.X)).ToArray();
            lower = p.Where((v, i) => i == 0 || i == p.Length - 1 || v.Y < Split(v.X)).ToArray();
        }

        static float On(Vector2[] line, float x)
        {
            // Rounded a little, so the drawn line has none of the corners the points have.
            float Raw(float at)
            {
                if (at <= line[0].X) return line[0].Y;
                for (int i = 1; i < line.Length; i++) if (at <= line[i].X) return float.Lerp(line[i - 1].Y, line[i].Y, (at - line[i - 1].X) / MathF.Max(1e-4f, line[i].X - line[i - 1].X));
                return line[^1].Y;
            }
            float room = MathF.Min(1.2f, MathF.Max(0, MathF.Min(x - line[0].X, line[^1].X - x)));
            return (Raw(x - room) + 2 * Raw(x - room / 2) + 2 * Raw(x) + 2 * Raw(x + room / 2) + Raw(x + room)) / 8;
        }
        public Vector2 Top(float t) { float x = float.Lerp(In, Out, t); return new(x, On(upper, x)); }
        public Vector2 Bottom(float t) { float x = float.Lerp(In, Out, t); return new(x, On(lower, x)); }

        /// <summary>Distance outside the opening, 0 within it.</summary>
        public float Gap(V p)
        {
            if (p.X > In && p.X < Out && p.Z > 0 && p.Y < On(upper, p.X) && p.Y > On(lower, p.X)) return 0;
            if (p.Z < 20) return 99;
            float best = 99;
            foreach (var line in new[] { upper, lower })
                for (int i = 1; i < line.Length; i++) best = MathF.Min(best, Vector2.Distance(new(p.X, p.Y), Close(line[i - 1], line[i], new(p.X, p.Y), out _)));
            return best;
        }
    }

    static Vector2 Close(Vector2 a, Vector2 b, Vector2 p, out float t)
    {
        Vector2 d = b - a; t = d.LengthSquared() < 1e-9f ? 0 : Math.Clamp(Vector2.Dot(p - a, d) / d.LengthSquared(), 0, 1);
        return a + d * t;
    }

    /// <summary>A brush stroke along a curve: 1 on it, 0 off it, with a clean edge. Width is measured to each side of the curve.</summary>
    sealed class Stroke
    {
        readonly Vector2[] at; readonly float[] left, right; readonly Vector2 low, high;
        public Stroke(int steps, Func<float, Vector2> curve, Func<float, float> up, Func<float, float>? down = null)
        {
            at = Enumerable.Range(0, steps + 1).Select(i => curve(i / (float)steps)).ToArray();
            left = Enumerable.Range(0, steps + 1).Select(i => up(i / (float)steps)).ToArray();
            right = down == null ? left : Enumerable.Range(0, steps + 1).Select(i => down(i / (float)steps)).ToArray();
            float most = MathF.Max(left.Max(), right.Max()) + 1;
            low = at.Aggregate(Vector2.Min) - new Vector2(most); high = at.Aggregate(Vector2.Max) + new Vector2(most);
        }
        public float this[Vector2 p, float soft]
        {
            get
            {
                if (p.X < low.X || p.Y < low.Y || p.X > high.X || p.Y > high.Y) return 0;
                float best = -9;
                for (int i = 1; i < at.Length; i++)
                {
                    Vector2 q = Close(at[i - 1], at[i], p, out float t), d = at[i] - at[i - 1];
                    bool above = d.X * (p.Y - q.Y) - d.Y * (p.X - q.X) > 0;
                    float wide = above ? float.Lerp(left[i - 1], left[i], t) : float.Lerp(right[i - 1], right[i], t);
                    best = MathF.Max(best, wide - Vector2.Distance(p, q));
                }
                return Smooth(-soft, soft, best);
            }
        }
    }

    static Func<float, Vector2> Bend(Vector2 a, Vector2 b, Vector2 c) => t => a * ((1 - t) * (1 - t)) + b * (2 * t * (1 - t)) + c * (t * t);

    /// <summary>Paints a part again at a new size. The brush is told where on the resting face each dot lies.</summary>
    static void Paint(Surface s, int w, int h, Form form, Func<V, int, int> brush, Func<int, bool>? skip = null)
    {
        if (s.Pixels is not { } old) return;
        var pixels = new int[w * h];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) pixels[y * w + x] = Sample(old, s.W, s.H, (x + .5f) / w * s.W - .5f, (y + .5f) / h * s.H - .5f);
        var from = (int[])pixels.Clone(); var best = new float[w * h]; Array.Fill(best, float.NegativeInfinity);
        for (int t = 0; t + 2 < s.Indices.Length; t += 3)
        {
            int a = s.Indices[t], b = s.Indices[t + 1], c = s.Indices[t + 2];
            if (skip != null && (skip(a) || skip(b) || skip(c))) continue;
            V pa = form.In(s.Vertices[a]), pb = form.In(s.Vertices[b]), pc = form.In(s.Vertices[c]);
            Vector2 size = new(w, h), ua = s.Uv[a] * size, ub = s.Uv[b] * size, uc = s.Uv[c] * size;
            float area = (ub.X - ua.X) * (uc.Y - ua.Y) - (uc.X - ua.X) * (ub.Y - ua.Y);
            if (MathF.Abs(area) < 1e-6f) continue;
            Vector2 low = Vector2.Min(ua, Vector2.Min(ub, uc)), high = Vector2.Max(ua, Vector2.Max(ub, uc));
            float slack = -3f * MathF.Max(high.X - low.X, high.Y - low.Y) / MathF.Abs(area);
            for (int y = Math.Max(0, (int)low.Y - 3); y <= Math.Min(h - 1, (int)high.Y + 3); y++)
                for (int x = Math.Max(0, (int)low.X - 3); x <= Math.Min(w - 1, (int)high.X + 3); x++)
                {
                    float px = x + .5f - ua.X, py = y + .5f - ua.Y;
                    float v = (px * (uc.Y - ua.Y) - (uc.X - ua.X) * py) / area, u = ((ub.X - ua.X) * py - px * (ub.Y - ua.Y)) / area;
                    float inside = MathF.Min(MathF.Min(u, v), 1 - u - v);
                    // Dots just past an edge belong to the triangle that holds them best.
                    if (inside < slack || MathF.Min(inside, 0) <= best[y * w + x]) continue;
                    best[y * w + x] = MathF.Min(inside, 0);
                    pixels[y * w + x] = brush(pa + (pb - pa) * v + (pc - pa) * u, from[y * w + x]);
                }
        }
        s.Pixels = pixels; s.W = w; s.H = h;
        if (s.Style != null) s.Style.TextureSize = Math.Max(w, h);
    }

    static int Sample(int[] pixels, int w, int h, float x, float y)
    {
        x = Math.Clamp(x, 0, w - 1); y = Math.Clamp(y, 0, h - 1);
        int x0 = (int)x, y0 = (int)y, x1 = Math.Min(w - 1, x0 + 1), y1 = Math.Min(h - 1, y0 + 1); float fx = x - x0, fy = y - y0;
        int a = pixels[y0 * w + x0], b = pixels[y0 * w + x1], c = pixels[y1 * w + x0], d = pixels[y1 * w + x1], sum = 0;
        for (int k = 0; k < 32; k += 8)
            sum |= (int)MathF.Round(float.Lerp(float.Lerp(a >> k & 255, b >> k & 255, fx), float.Lerp(c >> k & 255, d >> k & 255, fx), fy)) << k;
        return sum;
    }

    static int Over(int below, int color, float amount) => amount <= .002f ? below : RecipeColor.WithAlpha(RecipeColor.Lerp(below & 0xffffff, color & 0xffffff, MathF.Min(1, amount)), (byte)(below >>> 24));

    static void Draw(Rig rig, BodySpec body, FaceSpec face, Form form, HashSet<int> ears)
    {
        Surface Part(string name) => rig.Parts.Find(p => p.Name == name)!;
        var look = face.Design ?? new FaceDesign();
        float blush = Math.Clamp(look.Blush, 0, 2), tint = Math.Clamp(look.LipTint, 0, 1), fold = Math.Clamp(look.Crease, 0, 2), lidTint = Math.Clamp(look.EyeShadow, 0, 1);
        int lipColor = RecipeColor.Parse(look.LipColor, 0xE8707A), lidColor = RecipeColor.Parse(look.EyeShadowColor, 0xD98C88);
        var skin = Part("face_skin"); var mouth = Part("face_mouth"); var white = Part("face_eye_white");
        var points = skin.Indices.Select(i => skin.Vertices[i]).ToHashSet();
        V[] rim = white.Indices.Select(i => white.Vertices[i]).Where(points.Contains).Distinct().Select(form.In).ToArray();
        Eye[] eyes = [new(rim.Where(p => p.X > 0)), new(rim.Where(p => p.X < 0).Select(p => p with { X = -p.X }))];
        Eye Of(V p) => eyes[p.X > 0 ? 0 : 1];
        static Vector2 Flat(V p) => new(MathF.Abs(p.X), p.Y);
        var lips = mouth.Indices.Select(i => mouth.Vertices[i]).Where(points.Contains).Distinct().Select(form.In).OrderBy(p => p.X).ToArray();
        float half = lips[^1].X;
        var bins = Enumerable.Range(0, 17).Select(i => float.Lerp(lips[0].X, lips[^1].X, i / 16f)).ToArray();
        float Seam(float x) { float sum = 0, all = 0; foreach (V q in lips) { float k = Bell((q.X - x) / 1.4f) + 1e-6f; sum += k * q.Y; all += k; } return sum / all; }

        int neck = Plain(rig.Parts.Find(p => p.Name == "skin_body"), form, RecipeColor.Parse(body.Skin, 0xFFE4D8)), bare = body.SkinGlow > 0 ? neck : RecipeColor.Lerp(neck, RecipeColor.Parse(body.Skin, 0xFFE4D8), .6f), warm = RecipeColor.Lerp(bare, 0xF0808A, .62f), shade = RecipeColor.Lerp(bare, 0xD98C88, .75f);
        int ink = RecipeColor.Lerp(RecipeColor.Scale(bare, .45f), 0x7A2F3A, .55f), line = RecipeColor.Parse(face.EyelineColor, 0x3A2A3A), soft = RecipeColor.Lerp(line, 0x9A4A5C, .55f);

        // Skin: plain colour with the few soft marks an anime face has drawn on.
        var seamLine = new Stroke(32, t => { float x = float.Lerp(-half, half, t) * .90f; return new(x, Seam(x)); }, t => .32f + .16f * MathF.Pow(MathF.Abs(2 * t - 1), 3f) * Smooth(0, .06f, MathF.Min(t, 1 - t)));
        var crease = eyes.Select(e => new Stroke(40, t => { float u = .12f + .74f * t; Vector2 p = e.Top(u); return p + new Vector2(.6f * t, 6.4f + .8f * MathF.Sin(u * MathF.PI)); }, t => .30f * Smooth(0, .3f, t) * Smooth(1, .75f, t) + .05f)).ToArray();
        Paint(skin, 2044, 2044, form, (p, old) =>
        {
            float a = MathF.Abs(p.X), y = p.Y; Vector2 q = new(a, y);
            float own = MathF.Max(body.SkinGlow > 0 ? .97f : 0, Smooth(70, 50, a) * Smooth(2, 16, y) * Smooth(12, 34, p.Z));
            int c = Over(Over(old, neck, .8f * Smooth(24, 6, y)), bare, own);
            if (p.Z < 20) return c;
            c = Over(c, warm, .30f * blush * MathF.Exp(-MathF.Pow((a - 43) / 13, 2) - MathF.Pow((y - 55) / 7.5f, 2)));
            Eye e = Of(p);
            float gap = e.Gap(p with { X = a });
            c = Over(c, warm, .34f * Bell(gap / 3.4f) * Smooth(e.In - 2, e.Out, a));
            // Eye shadow lies on the lid between the line and the fold, and gathers at the outer corner.
            if (lidTint > 0 && y > e.Middle.Y - 2) c = Over(c, lidColor, lidTint * (.62f * Smooth(8.5f, 1.5f, gap) + .22f * Bell(gap / 6)) * Smooth(e.In + 2, e.Out - 4, a));
            c = Over(c, ink, .46f * fold * crease[p.X > 0 ? 0 : 1][q, .14f]);
            // Under the tip of the nose, and a touch of light on it.
            c = Over(c, shade, .85f * Smooth(1.15f, .85f, MathF.Sqrt(MathF.Pow(p.X / 2.5f, 2) + MathF.Pow((y - 47.4f + .10f * p.X * p.X) / .85f, 2))));
            c = Over(c, 0xffffff, .55f * Smooth(1.3f, .7f, MathF.Sqrt(MathF.Pow((p.X - .7f) / .9f, 2) + MathF.Pow((y - 53.4f) / 1.5f, 2))));
            float below = y - Seam(p.X);
            c = Over(c, lipColor, (.30f + .38f * tint) * Bell(p.X / (6.2f + 1.6f * tint)) * Smooth(-5.4f, -3.4f, below) * Smooth(.3f, -.9f, below));
            c = Over(c, lipColor, (.16f + .34f * tint) * Bell(p.X / 6.2f) * Smooth(3.4f, 1.6f, below) * Smooth(-.3f, .5f, below));
            c = Over(c, 0xffffff, .42f * Smooth(1.25f, .7f, MathF.Sqrt(MathF.Pow((p.X - 1.2f) / 2.1f, 2) + MathF.Pow((below + 2.7f) / .5f, 2))));
            c = Over(c, shade, .42f * Bell(p.X / 4.6f) * Bell((below + 7.2f) / 1.0f));
            return Over(c, ink, .92f * Smooth(.92f, .74f, MathF.Abs(p.X) / half) * seamLine[new(p.X, y), .16f]);
        }, ears.Contains);

        if (skin.Style != null)
        {
            skin.Style.QuietFolds = skin.Style.LargeIris = true;
            // A gloss lies in patches on so smooth a form, so a clean face keeps to a satin one.
            skin.Style.Specular = float.Lerp(skin.Style.Specular, MathF.Min(skin.Style.Specular, .08f), Math.Clamp(look.CleanShade, 0, 1));
            skin.Style.Clearcoat *= 1 - Math.Clamp(look.CleanShade, 0, 1);
        }

        // The lid line: thin at the nose, full over the outer half, and drawn out into a wing.
        float wing = Math.Clamp(look.Wing, 0, 2), heavy = Math.Clamp(look.LidWeight, .4f, 1.6f);
        var lids = eyes.Select(e =>
        {
            Vector2 corner = e.Top(1), tip = corner + new Vector2(8.2f * wing, 4.2f * wing + 5f * look.WingLift);
            var strokes = new List<Stroke>
            {
                new(48, e.Top, t => heavy * (1.3f + 3.9f * MathF.Pow(Smooth(-.08f, .70f, t), .9f)), _ => .9f),
                new(16, Bend(e.Top(.84f) + new Vector2(0, 1.6f), corner + new Vector2(1.8f, 2.0f + 1.2f * look.WingLift), tip), t => 2.5f * heavy * MathF.Pow(1 - t, .8f), t => 2.4f * MathF.Pow(1 - t, .75f)),
                // The corner turns down a little into the lower lid.
                new(12, Bend(corner + new Vector2(.4f, .4f), corner + new Vector2(.2f, -1.4f), e.Bottom(.84f) + new Vector2(.9f, -.3f)), t => 1.35f * (1 - t) + .15f, t => 2.3f * MathF.Pow(1 - t, .7f) + .15f)
            };
            var lower = new List<Stroke> { new(40, t => e.Bottom(.34f + .62f * t) - new Vector2(0, .25f), t => .55f * MathF.Pow(MathF.Sin(MathF.PI * Math.Clamp(t * .8f + .1f, 0, 1)), .7f)) };
            // Short lashes under the outer half, in pairs like the points of a brush.
            if (look.LowerLashes > 0)
                foreach (float at in new[] { .60f, .73f, .85f })
                {
                    Vector2 root = e.Bottom(at) - new Vector2(0, .1f), end = root + new Vector2(1.0f + 1.6f * (at - .5f), -1.6f - 1.7f * look.LowerLashes);
                    lower.Add(new(6, Bend(root, root + new Vector2(.1f, -1.2f), end), t => .62f * MathF.Pow(1 - t, .8f)));
                }
            return (Upper: strokes, Lower: lower);
        }).ToArray();
        var liner = Part("face_eyeline");
        Paint(liner, 2044, 508, form, (p, _) =>
        {
            Vector2 q = Flat(p); int side = p.X > 0 ? 0 : 1; Eye e = eyes[side];
            float up = lids[side].Upper.Max(s => s[q, .13f]), low = .80f * lids[side].Lower.Max(s => s[q, .13f]);
            // Warmer towards both ends, so the line stays part of the face.
            float end = MathF.Max(Smooth(e.In + 7, e.In, q.X), Smooth(e.Out + 1.5f, e.Out + 6, q.X));
            int c = low > up ? soft : RecipeColor.Lerp(line, soft, .75f * end);
            return RecipeColor.WithAlpha(c, (byte)(255 * MathF.Max(up, low)));
        });
        // A few clear lashes, longest over the outer corner.
        if (rig.Parts.Find(p => p.Name == "face_eyelash") is { } lash)
        {
            (float, float, float)[] sets = Math.Clamp(look.Lashes, 0, 4) switch
            {
                0 => [], 1 => [(.86f, 4.6f, 3.4f)], 2 => [(.74f, 4.0f, 2.0f), (.88f, 4.6f, 3.6f)],
                3 => [(.62f, 3.4f, 1.0f), (.76f, 4.4f, 2.3f), (.90f, 4.9f, 4.0f)], _ => [(.50f, 2.8f, .3f), (.64f, 3.7f, 1.2f), (.78f, 4.5f, 2.6f), (.91f, 5.1f, 4.4f)]
            };
            var hairs = eyes.Select(e => sets.Select(l =>
            {
                Vector2 root = e.Top(l.Item1) + new Vector2(0, .6f), tip = root + new Vector2(l.Item3, l.Item2 + 1.2f);
                return new Stroke(8, Bend(root, root + new Vector2(l.Item3 * .15f, l.Item2 * .75f), tip), k => 1.7f * MathF.Pow(1 - k, .75f));
            }).ToArray()).ToArray();
            Paint(lash, 2044, 508, form, (p, _) => RecipeColor.WithAlpha(line, (byte)(255 * hairs[p.X > 0 ? 0 : 1].Select(s => s[Flat(p), .13f]).DefaultIfEmpty().Max())));
        }

        if (Part("face_brow") is { Pixels: not null } brow) Brows(brow, RecipeColor.Parse(face.BrowColor, 0x4A3C54), look);
        Iris(Part("face_eye_iris"), RecipeColor.Parse(face.Eyes.Color, 0x3AA0C8), face.Eyes.Glow is { } glow ? RecipeColor.Parse(glow, 0xffffff) : null, look.IrisLow is { } other ? RecipeColor.Parse(other, 0xffffff) : null);
        Lights(Part("face_eye_highlight"), RecipeColor.Parse(face.Eyes.Highlight, 0xffffff));
        // The upper lid shades the top of the white, with one soft edge.
        FaceFinish.Unwrap(white);
        Paint(white, 1020, 508, form, (p, old) =>
        {
            Vector2 q = Flat(p); Eye e = Of(p); float t = Math.Clamp((q.X - e.In) / (e.Out - e.In), 0, 1), under = e.Top(t).Y - q.Y;
            return Over(Over(old, 0xF4EEF4, .8f), 0x8A7AA8, .52f * Smooth(6.4f, 3.6f, under) + .10f * Smooth(.72f, 1, t));
        });
        foreach (string name in new[] { "face_eye_white", "face_eye_iris" }) if (Part(name) is { Style: { } style } s) style.TextureSize = Math.Max(s.W, s.H);
        FaceFinish.SoftenEars(skin, .8f, bare);
    }

    /// <summary>The colour of the body's skin where the neck begins, so the face carries on in the same one.</summary>
    static int Plain(Surface? skin, Form form, int otherwise)
    {
        if (skin?.Pixels is not { } pixels) return otherwise;
        var seen = skin.Indices.Distinct().Where(i => form.In(skin.Vertices[i]) is { Y: > -60 and < -12, Z: > 0 } p && MathF.Abs(p.X) < 60)
            .Select(i => pixels[Math.Clamp((int)(skin.Uv[i].Y * skin.H), 0, skin.H - 1) * skin.W + Math.Clamp((int)(skin.Uv[i].X * skin.W), 0, skin.W - 1)]).ToArray();
        if (seen.Length == 0) return otherwise;
        int Middle(int shift) => seen.Select(c => c >> shift & 255).Order().ElementAt(seen.Length / 2);
        return RecipeColor.Pack(Middle(16), Middle(8), Middle(0), 255) & 0xffffff;
    }

    /// <summary>One clean tapered stroke for each brow, where the base has a ragged one.</summary>
    static void Brows(Surface s, int color, FaceDesign look)
    {
        float bend = Math.Clamp(look.BrowCurve, -1, 1), slant = Math.Clamp(look.BrowSlant, -1, 1), full = Math.Clamp(look.BrowWeight, .4f, 2);
        const int w = 2044, h = 508;
        var stroke = new Stroke(40, Bend(new(74, -156 - 14 * slant), new(222, -92 + 34 * bend), new(408, -139 + 26 * slant)), t => full * 9.5f * MathF.Pow(Smooth(0, .55f, t), .8f) * Smooth(1.02f, .93f, t) + .3f, t => full * 8.5f * MathF.Pow(Smooth(0, .55f, t), .8f) * Smooth(1.04f, .97f, t) + .3f);
        var pixels = new int[w * h];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
        {
            float u = (x + .5f) / w * 1024, v = (y + .5f) / h * 256; if (u > 512) u = 1023 - u + .5f;
            pixels[y * w + x] = RecipeColor.WithAlpha(color, (byte)(255 * stroke[new(u, -v), .7f]));
        }
        s.Pixels = pixels; s.W = w; s.H = h;
        if (s.Style != null) s.Style.TextureSize = w;
    }

    // The two irises lie side by side on one picture, both the same way round.
    static void Each(Surface s, int w, int h, Func<float, float, int, int> brush)
    {
        if (s.Pixels is not { } old) return;
        var pixels = new int[w * h];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
        {
            float u = (x + .5f) / w, v = (y + .5f) / h;
            pixels[y * w + x] = brush((u - (u < .5f ? .2495f : .7505f)) / .1165f, (v - .5f) / .26f, Sample(old, s.W, s.H, u * s.W - .5f, v * s.H - .5f));
        }
        s.Pixels = pixels; s.W = w; s.H = h;
        if (s.Style != null) s.Style.TextureSize = Math.Max(w, h);
    }

    static float Spot(float x, float y, float cx, float cy, float rx, float ry, float soft) => Smooth(1 + soft, 1 - soft, MathF.Sqrt(MathF.Pow((x - cx) / rx, 2) + MathF.Pow((y - cy) / ry, 2)));

    static void Iris(Surface s, int color, int? glow, int? low)
    {
        int deep = RecipeColor.Lerp(RecipeColor.Scale(color, .34f), 0x4A1E3C, .42f), mid = RecipeColor.Lerp(color, 0xC8641E, .22f), bright = glow ?? RecipeColor.Lerp(color, 0xFFF3B8, .62f);
        Each(s, 2044, 1020, (x, y, old) =>
        {
            float r = MathF.Sqrt(x * x + y * y), a = MathF.Atan2(y, x);
            int c = RecipeColor.Lerp(RecipeColor.Lerp(deep, mid, .30f), color, Smooth(-.62f, .22f, y));
            if (low is { } second) c = Over(c, second, .85f * Smooth(.02f, .62f, y));
            // Petals of light run in from the rim, each with its own length.
            float petal = .5f + .5f * MathF.Sin(a * 19 + 1.3f * MathF.Sin(a * 5)), length = .50f + .16f * MathF.Sin(a * 11 + .8f);
            c = Over(c, bright, .55f * Smooth(.55f, .95f, petal) * Smooth(length - .04f, length + .10f, r) * Smooth(.86f, .74f, r) * Smooth(-.25f, .45f, y));
            c = Over(c, deep, .34f * Smooth(.60f, .95f, 1 - petal) * Smooth(.36f, .46f, r) * Smooth(.80f, .62f, r));
            // A crescent of light at the bottom, with a clean upper edge.
            float bowl = MathF.Sqrt(MathF.Pow(x / .72f, 2) + MathF.Pow((y - .16f) / .64f, 2)), cut = MathF.Sqrt(MathF.Pow(x / .80f, 2) + MathF.Pow((y + .16f) / .62f, 2));
            c = Over(c, bright, .88f * Smooth(1.04f, .94f, bowl) * Smooth(.94f, 1.10f, cut) * Smooth(.05f, .30f, y));
            float pupil = MathF.Sqrt(MathF.Pow(x / .27f, 2) + MathF.Pow((y + .03f) / .35f, 2));
            c = Over(c, deep, .60f * Smooth(1.42f, 1.14f, pupil));
            c = Over(c, RecipeColor.Scale(deep, .55f), Smooth(1.05f, .93f, pupil));
            c = Over(c, deep, .95f * Smooth(.85f, .93f, r));
            c = Over(c, deep, .62f * Smooth(-.30f, -.62f, y));
            return RecipeColor.WithAlpha(c, (byte)(old >>> 24));
        });
    }

    static void Lights(Surface s, int color) => Each(s, 1020, 508, (x, y, _) =>
    {
        float a = MathF.Max(Spot(x, y, -.33f, -.38f, .28f, .27f, .06f), .95f * Spot(x, y, .38f, .36f, .12f, .12f, .10f));
        a = MathF.Max(a, .80f * Spot(x, y, -.50f, .06f, .075f, .08f, .14f));
        return RecipeColor.WithAlpha(color, (byte)(255 * a));
    });
}
