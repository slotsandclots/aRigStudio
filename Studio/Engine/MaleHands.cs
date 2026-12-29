using System.Numerics;

namespace Studio;

/// <summary>
/// Original male hands. Palm, thumb and four separate fingers are described as blended rounded forms laid along the
/// skeleton's own finger joints, turned into one closed mesh and joined to the forearm at the wrist. Because the forms
/// follow the joints, every finger bends where its bones do.
/// </summary>
static class MaleHands
{
    static readonly string[] Names = ["Thumb", "Index", "Middle", "Ring", "Little"], Segments = ["Proximal", "Intermediate", "Distal"];

    static float Smooth(float a, float b, float x) { float t = Math.Clamp((x - a) / (b - a), 0f, 1f); return t * t * (3 - 2 * t); }
    static float Min(float a, float b, float k) { float h = MathF.Max(k - MathF.Abs(a - b), 0) / k; return MathF.Min(a, b) - h * h * k * .25f; }

    /// <summary>Distance to a rod whose thickness changes evenly from one end to the other.</summary>
    static float Rod(Vector3 p, Vector3 a, Vector3 b, float ra, float rb)
    {
        Vector3 d = b - a; float t = Math.Clamp(Vector3.Dot(p - a, d) / d.LengthSquared(), 0, 1);
        return Vector3.Distance(p, a + d * t) - float.Lerp(ra, rb, t);
    }

    sealed class Finger { public Vector3[] Joint = []; public float[] Thick = []; public Vector3 Nail; public ushort[] Bone = []; }

    sealed class Form
    {
        public Finger[] Fingers = []; public Vector3 Wrist; public float Slim = 1, K, Cut, Middle, Depth, RadiusY, RadiusZ; public Func<float, float> WristRadius = _ => .03f;

        public float Chain(int f, Vector3 p)
        {
            var g = Fingers[f]; float d = 1;
            for (int i = 0; i < 3; i++) d = Min(d, Rod(p, g.Joint[i], g.Joint[i + 1], g.Thick[i], g.Thick[i + 1]), .0006f * K);
            return d;
        }

        public float Palm(Vector3 p)
        {
            // The bones of the back of the hand, side by side, make a slab that is thicker at the wrist.
            float d = 1;
            for (int f = 1; f < 5; f++)
            {
                Vector3 knuckle = Fingers[f].Joint[0], root = Wrist + new Vector3(.020f * K, -.001f * K, (knuckle.Z - Wrist.Z) * .60f);
                d = Min(d, Rod(p, root, knuckle + new Vector3(0, -.0025f * K, 0), .0088f * K * Slim, .0104f * K * Slim), .012f * K);
            }
            // The two pads of the palm.
            var thumb = Fingers[0].Joint; Vector3 little = Fingers[4].Joint[0];
            d = Min(d, Rod(p, thumb[0] + new Vector3(.018f, .000f, -.002f) * K, Vector3.Lerp(thumb[0], thumb[1], .85f) + new Vector3(0, -.001f * K, 0), .0118f * K * Slim, .0112f * K * Slim), .013f * K);
            d = Min(d, Rod(p, Wrist + new Vector3(.030f * K, -.007f * K, (little.Z - Wrist.Z) * .66f), little + new Vector3(-.018f, -.007f, .003f) * K, .0098f * K * Slim, .0100f * K * Slim), .012f * K);
            // The skin between the thumb and the first finger.
            Vector3 index = Fingers[1].Joint[0];
            d = Min(d, Rod(p, Vector3.Lerp(thumb[0], thumb[1], .62f), Vector3.Lerp(Wrist, index, .74f) + new Vector3(0, -.003f * K, .004f * K), .0085f * K, .0080f * K), .016f * K);
            return d;
        }

        /// <summary>The wrist: the forearm's own outline where they meet, flattening evenly into the middle of the palm.</summary>
        public float Arm(Vector3 p)
        {
            float t = Smooth(-.004f, .070f, (p.X - Cut) / K); Vector3 knuckles = (Fingers[1].Joint[0] + Fingers[4].Joint[0]) / 2;
            float high = float.Lerp(1, .0112f * K * Slim / RadiusY, t), wide = float.Lerp(1, .025f * K * MathF.Sqrt(Slim) / RadiusZ, t);
            float y = (p.Y - float.Lerp(Middle, knuckles.Y - .0030f * K, t)) / high, z = (p.Z - float.Lerp(Depth, knuckles.Z, t)) / wide;
            return MathF.Max((MathF.Sqrt(y * y + z * z) - WristRadius(MathF.Atan2(z, y))) * MathF.Min(high, wide), p.X - Cut - .082f * K);
        }

        public float At(Vector3 p)
        {
            float fingers = 1;
            for (int f = 0; f < 5; f++) fingers = MathF.Min(fingers, Chain(f, p));
            float hand = Min(Palm(p), fingers, .0075f * K);
            // Knuckles, just enough to catch the light.
            for (int f = 1; f < 5; f++) hand = Min(hand, Vector3.Distance(p, Fingers[f].Joint[0] + new Vector3(-.001f, -.0022f, 0) * K) - .0098f * K * Slim, .008f * K);
            return Min(hand, Arm(p), .012f * K);
        }

        /// <summary>The palm and the back of the hand are shaded as one broad form, so no stray patches of shadow appear on them.</summary>
        public Vector3 Shading(Vector3 p)
        {
            float finger = 1; for (int f = 0; f < 5; f++) finger = MathF.Min(finger, Chain(f, p));
            float broad = Smooth(.0004f * K, .0040f * K, finger);
            Vector3 n = broad <= 0 ? Facing(p) : Vector3.Normalize(Vector3.Lerp(Facing(p), Facing(p, .0085f * K), broad));
            // The hollow of the palm, from beside the thumb up to the roots of the fingers, is lit as if it were nearly flat.
            float knuckles = Fingers.Skip(1).Average(f => f.Joint[0].X), flat = Smooth(.15f, .60f, -n.Y) * Smooth(.022f * K, .006f * K, p.X - knuckles) * Smooth(0, .0035f * K, Chain(0, p)) * .94f;
            return Vector3.Normalize(Vector3.Lerp(n, -Vector3.UnitY, flat));
        }

        public Vector3 Facing(Vector3 p, float e = .0016f)
        {
            Vector3 g = new(At(p + new Vector3(e, 0, 0)) - At(p - new Vector3(e, 0, 0)), At(p + new Vector3(0, e, 0)) - At(p - new Vector3(0, e, 0)), At(p + new Vector3(0, 0, e)) - At(p - new Vector3(0, 0, e)));
            return g.LengthSquared() > 1e-16f ? Vector3.Normalize(g) : Vector3.UnitY;
        }
    }

    /// <param name="slim">Below 1 gives a finer hand: thinner fingers that taper more, and a flatter palm.</param>
    public static void Apply(Rig rig, BodySpec body, float slim = 1)
    {
        if (rig.Parts.Find(p => p.Name == "skin_body") is not { } skin) return;
        var nails = new List<(Vector3 P, Vector3 N, ushort Bone)>(); var nailIds = new List<int>();
        foreach (string side in new[] { "left", "right" })
            if (Names.All(n => Segments.All(s => rig.Rest.ContainsKey(side + n + s)))) Replace(rig, skin, side, nails, nailIds, slim);
        MaleHead.Compact(skin);
        if (nails.Count == 0) return;
        int colour = RecipeColor.Lerp(RecipeColor.Parse(body.Skin, 0xFFDCCF), 0xEFA99C, .55f);
        var part = new Surface
        {
            Name = "skin_nails", MaterialGroup = skin.MaterialGroup, Color = colour, Tint = colour, Style = new() { Roughness = .45f, Specular = .2f, Rim = 0, Outline = false, ReceiveShadow = false },
            Vertices = nails.Select(n => n.P).ToArray(), Normals = nails.Select(n => n.N).ToArray(), Indices = nailIds.ToArray(), Uv = new Vector2[nails.Count],
            Bones = nails.SelectMany(n => new ushort[] { n.Bone, 0, 0, 0 }).ToArray(), Weights = nails.SelectMany(_ => new[] { 1f, 0, 0, 0 }).ToArray()
        };
        part.Original = (Vector3[])part.Vertices.Clone(); part.OriginalNormals = (Vector3[])part.Normals.Clone();
        rig.Parts.Insert(rig.Parts.IndexOf(skin) + 1, part);
    }

    static void Replace(Rig rig, Surface skin, string side, List<(Vector3, Vector3, ushort)> nails, List<int> nailIds, float slim)
    {
        // The right hand is worked out as a left one and turned over at the end.
        float sign = side == "left" ? 1 : -1;
        Vector3 Turn(Vector3 p) => p with { X = p.X * sign };
        Vector3 Rest(string name) => Turn(rig.Rest[side + name]);
        ushort Bone(string name) => (ushort)rig.Base.FindIndex(b => b.Name == side + name);

        Vector3 wrist = Rest("Hand"); float k = Vector3.Distance(wrist, Rest("MiddleProximal")) / .082f;
        float wide = MathF.Abs(Rest("IndexProximal").Z - Rest("LittleProximal").Z) / .067f, thick = MathF.Sqrt(k * wide) * k / MathF.Max(k, .5f);
        float cut = wrist.X - .012f * k;
        var ring = Cut(skin, sign, cut);
        if (ring.Count < 6) throw new InvalidDataException("The new male hands do not fit this body: its wrist could not be found.");

        var form = new Form { Slim = slim, Wrist = wrist, K = k, Cut = cut };
        var rim = ring.Select(i => Turn(skin.Vertices[i])).ToArray();
        form.Middle = (rim.Min(p => p.Y) + rim.Max(p => p.Y)) / 2; form.Depth = (rim.Min(p => p.Z) + rim.Max(p => p.Z)) / 2;
        float Angle(Vector3 p) => MathF.Atan2(p.Z - form.Depth, p.Y - form.Middle);
        var polar = rim.Select(p => (Angle(p), new Vector2(p.Y - form.Middle, p.Z - form.Depth).Length())).ToArray();
        form.WristRadius = angle =>
        {
            float sum = 0, all = 0;
            foreach (var (a, r) in polar) { float d = MathF.Abs(a - angle); d = MathF.Min(d, MathF.Tau - d) / .09f; float w = MathF.Exp(-d * d) + 1e-7f; sum += w * r; all += w; }
            return sum / all;
        };
        // The rim is fixed for this hand. Sample both axes once, outside the distance field.
        form.RadiusY = form.WristRadius(0);
        form.RadiusZ = form.WristRadius(MathF.PI / 2);
        form.Fingers = Names.Select((name, f) =>
        {
            Vector3 a = Rest(name + "Proximal"), b = Rest(name + "Intermediate"), c = Rest(name + "Distal");
            float last = (2 - slim) * f switch { 0 => .026f, 2 => .024f, 4 => .019f, _ => .022f } * k;
            float r = f switch { 0 => 1.18f, 1 => 1f, 2 => 1.02f, 3 => .97f, _ => .86f } * thick * slim;
            Vector3 along = Vector3.Normalize(c - b), top = f == 0 ? Vector3.Normalize(new Vector3(-along.Z, 0, along.X) * .75f + Vector3.UnitY * .66f) : Vector3.UnitY;
            return new Finger
            {
                Joint = [a, b, c, c + along * last], Thick = [.0095f * r, .0087f * r, .0074f * r, .0057f * r * MathF.Sqrt(slim)], Nail = Vector3.Normalize(top - along * Vector3.Dot(top, along)),
                Bone = [Bone(name + "Proximal"), Bone(name + "Intermediate"), Bone(name + "Distal")]
            };
        }).ToArray();

        var (points, ids) = Net(form, new(cut - .004f * k, wrist.Y - .045f * k, form.Fingers[4].Joint[0].Z - .040f * k), new(form.Fingers[2].Joint[3].X + .014f * k, wrist.Y + .040f * k, form.Fingers[0].Joint[3].Z + .020f * k), .0026f * k);

        // Keep what lies beyond the cut, and sew its rim to the forearm's.
        var kept = new List<int>(); float from = cut + .0022f * k;
        for (int t = 0; t < ids.Count; t += 3) if (points[ids[t]].X > from && points[ids[t + 1]].X > from && points[ids[t + 2]].X > from) kept.AddRange([ids[t], ids[t + 1], ids[t + 2]]);
        var edges = new HashSet<(int, int)>();
        for (int t = 0; t < kept.Count; t += 3) for (int j = 0; j < 3; j++) { var e = (kept[t + j], kept[t + (j + 1) % 3]); if (!edges.Remove((e.Item2, e.Item1))) edges.Add(e); }

        // How the forearm is held at the wrist, so the join bends as one.
        var held = new Dictionary<ushort, float>();
        foreach (int i in ring) for (int j = 0; j < 4; j++) { float w = skin.Weights[4 * i + j]; if (w > 0) held[skin.Bones[4 * i + j]] = held.GetValueOrDefault(skin.Bones[4 * i + j]) + w / ring.Count; }
        ushort hand = Bone("Hand");
        var vertices = skin.Vertices.ToList(); var normals = skin.Normals.ToList(); var uv = skin.Uv.ToList(); var bones = skin.Bones.ToList(); var weights = skin.Weights.ToList(); var all = skin.Indices.ToList();
        Vector2 plain = Plain(skin, ring);
        Vector3 rimFacing(Vector3 p) { Vector3 sum = Vector3.Zero; foreach (int i in ring) { float d = Vector3.Distance(Turn(skin.Vertices[i]) with { X = p.X }, p) / (.006f * k); sum += Turn(skin.Normals[i]) * (MathF.Exp(-d * d) + 1e-7f); } return Vector3.Normalize(sum); }
        var place = new Dictionary<int, int>();
        foreach (int i in kept.Distinct())
        {
            Vector3 p = points[i], n = form.Shading(p); float near = Smooth(.016f * k, 0, p.X - cut);
            if (near > 0) n = Vector3.Normalize(Vector3.Lerp(n, rimFacing(p), near));
            place[i] = vertices.Count; vertices.Add(Turn(p)); normals.Add(Turn(n)); uv.Add(plain);
            var best = Hold(form, p, hand).ToDictionary(e => e.Key, e => e.Value * (1 - near));
            foreach (var (b, w) in held) best[b] = best.GetValueOrDefault(b) + w * near;
            var four = best.OrderByDescending(e => e.Value).Take(4).ToArray(); float total = four.Sum(e => e.Value);
            for (int j = 0; j < 4; j++) { bones.Add(j < four.Length ? four[j].Key : (ushort)0); weights.Add(j < four.Length ? four[j].Value / total : 0); }
        }
        void Face(int a, int b, int c) { if (sign > 0) all.AddRange([a, b, c]); else all.AddRange([a, c, b]); }
        for (int t = 0; t < kept.Count; t += 3) Face(place[kept[t]], place[kept[t + 1]], place[kept[t + 2]]);

        int[] mine = edges.Select(e => place[e.Item1]).Distinct().OrderBy(i => Angle(Turn(vertices[i]))).ToArray();
        int[] theirs = ring.GroupBy(i => ((int)MathF.Round(vertices[i].Y * 20000), (int)MathF.Round(vertices[i].Z * 20000))).Select(g => g.First()).OrderBy(i => Angle(Turn(vertices[i]))).ToArray();
        float Turned(int[] loop, int i) => Angle(Turn(vertices[loop[i % loop.Length]])) + (i >= loop.Length ? MathF.Tau : 0);
        for (int a = 0, b = 0; a < mine.Length || b < theirs.Length;)
        {
            bool step = b >= theirs.Length || a < mine.Length && Turned(mine, a + 1) < Turned(theirs, b + 1);
            int m = mine[a % mine.Length], o = theirs[b % theirs.Length];
            int next = step ? mine[++a % mine.Length] : theirs[++b % theirs.Length];
            // Turned so that the band faces outward like its neighbours.
            Vector3 u = Turn(vertices[o]) - Turn(vertices[m]), v = Turn(vertices[next]) - Turn(vertices[m]), c = Turn(vertices[m]) - new Vector3(cut, form.Middle, form.Depth);
            if (Vector3.Dot(Vector3.Cross(u, v), c) > 0) Face(m, o, next); else Face(m, next, o);
        }
        skin.Vertices = vertices.ToArray(); skin.Normals = normals.ToArray(); skin.Uv = uv.ToArray(); skin.Bones = bones.ToArray(); skin.Weights = weights.ToArray(); skin.Indices = all.ToArray();

        foreach (var g in form.Fingers)
        {
            Vector3 along = Vector3.Normalize(g.Joint[3] - g.Joint[2]), across = Vector3.Normalize(Vector3.Cross(g.Nail, along)); float r = g.Thick[3]; int first = nails.Count;
            Vector3 middle = g.Joint[3] - along * r * .50f;
            const int long0 = 8, wide0 = 6;
            for (int i = 0; i <= long0; i++) for (int j = 0; j <= wide0; j++)
            {
                float u = 2f * i / long0 - 1, v = 2f * j / wide0 - 1, half = .82f * r * MathF.Pow(1 - MathF.Pow(MathF.Abs(u), u > 0 ? 3.2f : 2.6f) * .96f, .5f);
                Vector3 p = middle + along * u * r * 1.0f + across * v * half + g.Nail * r * 2;
                for (int s = 0; s < 24; s++) { float d = form.At(p); if (d < .0001f) break; p -= g.Nail * d * .9f; }
                nails.Add((Turn(p + form.Facing(p) * .00025f), Turn(form.Facing(p)), g.Bone[2]));
                if (i == 0 || j == 0) continue;
                int c = nails.Count - 1, a0 = c - 1, b0 = c - wide0 - 1, d0 = b0 - 1;
                bool flip = Vector3.Dot(Vector3.Cross(nails[a0].Item1 - nails[d0].Item1, nails[c].Item1 - nails[d0].Item1), nails[c].Item2) < 0;
                nailIds.AddRange(flip ? [d0, c, a0, d0, b0, c] : [d0, a0, c, d0, c, b0]);
            }
        }
    }

    /// <summary>A spot on the skin picture that carries nothing but skin.</summary>
    static Vector2 Plain(Surface skin, List<int> ring)
    {
        if (skin.Pixels is not { } pixels) return skin.Uv[ring[0]];
        int Bright(Vector2 u) { int c = pixels[Math.Clamp((int)(u.Y * skin.H), 0, skin.H - 1) * skin.W + Math.Clamp((int)(u.X * skin.W), 0, skin.W - 1)]; return (c >> 16 & 255) + (c >> 8 & 255) + (c & 255); }
        return skin.Uv[ring.OrderBy(i => Bright(skin.Uv[i])).ElementAt(ring.Count / 2)];
    }

    /// <summary>Which bones carry a point: its finger's, handing over smoothly at each joint.</summary>
    static Dictionary<ushort, float> Hold(Form form, Vector3 p, ushort hand)
    {
        var d = Enumerable.Range(0, 5).Select(f => form.Chain(f, p)).ToArray(); float least = d.Min(), sum = d.Sum(v => MathF.Exp(-(v - least) / (.0022f * form.K)));
        var held = new Dictionary<ushort, float>();
        void Add(ushort b, float w) { if (w > 1e-4f) held[b] = held.GetValueOrDefault(b) + w; }
        for (int f = 0; f < 5; f++)
        {
            float share = MathF.Exp(-(d[f] - least) / (.0022f * form.K)) / sum; if (share < .002f) continue;
            var g = form.Fingers[f]; var w = new float[3];
            for (int j = 0; j < 3; j++)
            {
                Vector3 before = j == 0 ? g.Joint[1] - g.Joint[0] : g.Joint[j] - g.Joint[j - 1], along = Vector3.Normalize(Vector3.Normalize(before) + Vector3.Normalize(g.Joint[j + 1] - g.Joint[j]));
                float reach = (j == 0 ? f == 0 ? .016f : .011f : .0060f) * form.K;
                w[j] = Smooth(-reach, reach, Vector3.Dot(p - g.Joint[j], along));
            }
            // The palm beside the thumb stays with the hand.
            if (f == 0) w[0] *= Smooth(.016f, .004f, d[0] / form.K);
            Add(hand, share * (1 - w[0])); Add(g.Bone[0], share * w[0] * (1 - w[1])); Add(g.Bone[1], share * w[0] * w[1] * (1 - w[2])); Add(g.Bone[2], share * w[0] * w[1] * w[2]);
        }
        return held;
    }

    /// <summary>Takes the old hand off with a straight cut and returns the points along it.</summary>
    static List<int> Cut(Surface skin, float sign, float level)
    {
        var points = skin.Vertices.ToList(); var normals = skin.Normals.ToList(); var uv = skin.Uv.ToList(); var bones = skin.Bones.ToList(); var weights = skin.Weights.ToList();
        var made = new Dictionary<(int, int), int>(); var ids = new List<int>();
        bool Hand(int i) => skin.Vertices[i].X * sign > level;
        int Between(int a, int b)
        {
            var key = (Math.Min(a, b), Math.Max(a, b));
            if (made.TryGetValue(key, out int at)) return at;
            (a, b) = key; float t = Math.Clamp((level * sign - points[a].X) / (points[b].X - points[a].X), 0, 1);
            made[key] = at = points.Count;
            points.Add(Vector3.Lerp(points[a], points[b], t)); normals.Add(Vector3.Normalize(Vector3.Lerp(normals[a], normals[b], t))); uv.Add(Vector2.Lerp(uv[a], uv[b], t));
            int near = t < .5f ? a : b;
            for (int j = 0; j < 4; j++) { bones.Add(bones[near * 4 + j]); weights.Add(weights[near * 4 + j]); }
            return at;
        }
        for (int t = 0; t < skin.Indices.Length; t += 3)
        {
            int[] v = [skin.Indices[t], skin.Indices[t + 1], skin.Indices[t + 2]]; int beyond = v.Count(Hand);
            if (beyond == 0) { ids.AddRange(v); continue; }
            if (beyond == 3) continue;
            while (beyond == 1 ? !Hand(v[0]) : Hand(v[0])) v = [v[1], v[2], v[0]];
            int p = Between(v[0], v[1]), q = Between(v[2], v[0]);
            if (beyond == 1) ids.AddRange([p, v[1], v[2], p, v[2], q]); else ids.AddRange([v[0], p, q]);
        }
        skin.Vertices = points.ToArray(); skin.Normals = normals.ToArray(); skin.Uv = uv.ToArray(); skin.Bones = bones.ToArray(); skin.Weights = weights.ToArray(); skin.Indices = ids.ToArray();
        return made.Values.ToList();
    }

    /// <summary>A closed mesh over the form: one point in every small box the surface passes through, then drawn onto the surface.</summary>
    static (List<Vector3>, List<int>) Net(Form form, Vector3 low, Vector3 high, float step)
    {
        int nx = (int)((high.X - low.X) / step) + 2, ny = (int)((high.Y - low.Y) / step) + 2, nz = (int)((high.Z - low.Z) / step) + 2;
        var value = new float[nx * ny * nz]; int Id(int x, int y, int z) => (z * ny + y) * nx + x;
        for (int z = 0; z < nz; z++) for (int y = 0; y < ny; y++) for (int x = 0; x < nx; x++) value[Id(x, y, z)] = form.At(low + new Vector3(x, y, z) * step);
        var points = new List<Vector3>(); var cell = new int[value.Length]; Array.Fill(cell, -1); var ids = new List<int>();
        for (int z = 0; z + 1 < nz; z++) for (int y = 0; y + 1 < ny; y++) for (int x = 0; x + 1 < nx; x++)
        {
            Vector3 sum = Vector3.Zero; int count = 0;
            for (int a = 0; a < 8; a++) for (int axis = 1; axis < 8; axis <<= 1)
            {
                if ((a & axis) != 0) continue;
                int b = a | axis; float va = value[Id(x + (a & 1), y + (a >> 1 & 1), z + (a >> 2))], vb = value[Id(x + (b & 1), y + (b >> 1 & 1), z + (b >> 2))];
                if (va < 0 == vb < 0) continue;
                sum += Vector3.Lerp(new(a & 1, a >> 1 & 1, a >> 2), new(b & 1, b >> 1 & 1, b >> 2), va / (va - vb)); count++;
            }
            if (count == 0) continue;
            Vector3 p = low + (new Vector3(x, y, z) + sum / count) * step;
            for (int i = 0; i < 3; i++) p -= form.Facing(p, .0006f) * Math.Clamp(form.At(p), -step * .4f, step * .4f) * .8f;
            cell[Id(x, y, z)] = points.Count; points.Add(p);
        }
        for (int z = 1; z + 1 < nz; z++) for (int y = 1; y + 1 < ny; y++) for (int x = 0; x + 1 < nx; x++)
        {
            float v = value[Id(x, y, z)];
            void Quad(float w, int a, int b, int c, int d)
            {
                if (v < 0 == w < 0 || a < 0 || b < 0 || c < 0 || d < 0) return;
                ids.AddRange(v < 0 ? [a, b, c, a, c, d] : [a, c, b, a, d, c]);
            }
            Quad(value[Id(x + 1, y, z)], cell[Id(x, y - 1, z - 1)], cell[Id(x, y, z - 1)], cell[Id(x, y, z)], cell[Id(x, y - 1, z)]);
            if (x == 0) continue;
            Quad(value[Id(x, y + 1, z)], cell[Id(x - 1, y, z - 1)], cell[Id(x - 1, y, z)], cell[Id(x, y, z)], cell[Id(x, y, z - 1)]);
            Quad(value[Id(x, y, z + 1)], cell[Id(x - 1, y - 1, z)], cell[Id(x, y - 1, z)], cell[Id(x, y, z)], cell[Id(x - 1, y, z)]);
        }
        return (points, ids);
    }
}
