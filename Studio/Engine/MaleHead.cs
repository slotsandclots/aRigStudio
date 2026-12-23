using System.Numerics;

namespace Studio;

/// <summary>
/// An original male head. The skull, jaw, brow, nose and lips are described as blended forms, and a new mesh with
/// rings of points round the eyes and the mouth is wrapped over them. Shading comes from the forms, not from the
/// triangles, so its edges stay clean. Heights run from 0 at the chin to 1 at the crown; everything else uses that unit.
/// </summary>
static partial class MaleHead
{
    readonly record struct Trio(float Slim, float Average, float Broad)
    {
        public float At(float build) => build < .5f ? float.Lerp(Slim, Average, build * 2) : float.Lerp(Average, Broad, build * 2 - 1);
    }

    static float Smooth(float a, float b, float x) { float t = Math.Clamp((x - a) / (b - a), 0f, 1f); return t * t * (3 - 2 * t); }
    static float Bell(float x) => MathF.Exp(-x * x);
    /// <summary>The larger of two values, with the crease between them rounded off over k.</summary>
    static float Max(float a, float b, float k) { float h = Math.Clamp(.5f + .5f * (a - b) / k, 0f, 1f); return float.Lerp(b, a, h) + k * h * (1 - h); }
    static float Min(float a, float b, float k) => -Max(-a, -b, k);

    /// <summary>A smooth curve through a table of heights and values.</summary>
    static float Along((float Y, float V)[] table, float y)
    {
        if (y <= table[0].Y) return table[0].V;
        for (int i = 1; i < table.Length; i++)
        {
            if (y > table[i].Y) continue;
            var (y0, v0) = table[i - 1]; var (y1, v1) = table[i];
            float Slope(int k) => k <= 0 || k >= table.Length - 1 ? 0 : (table[k + 1].V - table[k - 1].V) / (table[k + 1].Y - table[k - 1].Y);
            float h = y1 - y0, t = (y - y0) / h, m0 = (i == 1 ? (v1 - v0) / h : Slope(i - 1)) * h, m1 = (i == table.Length - 1 ? (v1 - v0) / h : Slope(i)) * h;
            float t2 = t * t, t3 = t2 * t;
            return (2 * t3 - 3 * t2 + 1) * v0 + (t3 - 2 * t2 + t) * m0 + (3 * t2 - 2 * t3) * v1 + (t3 - t2) * m1;
        }
        return table[^1].V;
    }

    sealed partial class Form
    {
        public readonly (float, float)[] Width, Front, NoseHeight, NoseWidth;
        public readonly float NeckWidth, Brow, Cheek, JawBack, JawRise, ChinBack, Throat;
        public readonly Vector2 Eye; public readonly float EyeHalf, LidUp, LidDown, EyeTilt, BrowThick, BrowTilt, BrowGap, MouthHalf, MouthY = .166f;
        /// <summary>Where the neck stands, and its radius by direction, taken from the body it joins.</summary>
        public Vector2 Neck; public Func<float, float> NeckRadius = _ => .2f; public float NeckBottom;

        public Form(float build)
        {
            float T(float a, float b, float c) => new Trio(a, b, c).At(build);
            Width =
            [
                (0f, T(.088f, .104f, .138f)), (.05f, T(.127f, .149f, .187f)), (.11f, T(.176f, .200f, .236f)), (.17f, T(.218f, .237f, .267f)),
                (.25f, T(.252f, .267f, .289f)), (.36f, T(.284f, .294f, .312f)), (.48f, T(.299f, .305f, .317f)), (.60f, T(.313f, .319f, .328f))
            ];
            // From the side: the chin comes level with the lips, the upper lip tucks in under the nose, and the forehead stands up over the brow.
            Front =
            [
                (0f, T(.284f, .296f, .312f)), (.052f, T(.309f, .320f, .335f)), (.105f, T(.300f, .306f, .313f)), (.17f, T(.308f, .311f, .313f)), (.235f, T(.312f, .313f, .314f)),
                (.30f, .313f), (.38f, .308f), (.46f, T(.309f, .307f, .303f)), (.53f, T(.324f, .325f, .328f)), (.60f, T(.334f, .335f, .337f)), (.70f, .334f)
            ];
            float tip = T(.053f, .063f, .072f), bridge = T(.80f, 1f, 1.28f);
            NoseHeight = [(.222f, 0f), (.240f, .008f), (.258f, tip * .55f), (.276f, tip * .92f), (.292f, tip), (.312f, tip * .93f), (.36f, .044f * bridge), (.42f, .028f * bridge), (.47f, .017f * bridge), (.52f, .008f * bridge), (.60f, 0f)];
            NoseWidth = [(.225f, .026f), (.268f, T(.032f, .035f, .042f)), (.32f, T(.031f, .034f, .040f)), (.40f, T(.030f, .033f, .037f)), (.48f, .032f), (.60f, .050f)];
            NeckWidth = T(.172f, .205f, .256f); Brow = T(.004f, .011f, .024f); Cheek = T(.034f, .032f, .029f);
            JawBack = T(.105f, .100f, .098f); JawRise = T(.50f, .43f, .35f); ChinBack = T(.272f, .267f, .260f); Throat = T(.004f, .007f, .009f);
            Eye = new(T(.151f, .152f, .150f), T(.458f, .462f, .466f)); EyeHalf = T(.084f, .079f, .073f); LidUp = T(.056f, .043f, .031f); LidDown = T(.032f, .027f, .021f); EyeTilt = T(.004f, .009f, .012f);
            BrowThick = T(.014f, .020f, .029f); BrowTilt = T(-.006f, .004f, .007f); BrowGap = T(.044f, .036f, .029f); MouthHalf = T(.058f, .068f, .082f);
        }

        /// <summary>Relief on the front of the face, in depth.</summary>
        float Relief(float x, float y)
        {
            if (calm) return 0;
            float a = MathF.Abs(x), d = 0;
            if (y is > .2f and < .62f) { float s = Along(NoseWidth, y); d += MathF.Max(0, Along(NoseHeight, y)) * Bell(a / s * (.9f + .1f * a / s)); }
            d += .009f * Bell((a - .036f) / .015f) * Bell((y - .274f) / .018f);
            // The brow hangs over the sockets, and the sockets run into the sides of the nose.
            d += Brow * Bell((y - .555f + .05f * a) / .034f) * Smooth(.26f, .16f, a);
            d -= .024f * Bell((a - .110f) / .080f) * Bell((y - .475f) / .050f) + .016f * Bell((a - .235f) / .045f) * Bell((y - .480f) / .050f);
            // The lips curve back towards their corners, so the mouth can be read from the side.
            if (!plainLips) d -= .017f * Smooth(.015f, MouthHalf + .020f, a) * Bell((y - MouthY) / .055f) * Smooth(.26f, .14f, a);
            d += Cheek * Bell((a - .205f) / .070f) * Bell((y - .375f) / .070f) - .010f * Bell((a - .165f) / .050f) * Bell((y - .185f) / .050f);
            d += Bell(a / .060f) * (.010f * Bell((y - MouthY - .015f) / .014f) + .009f * Bell((y - MouthY + .017f) / .014f) - .003f * Bell((y - MouthY) / .006f));
            d -= .004f * Bell(a / .075f) * Bell((y - MouthY + .058f) / .018f);
            return d;
        }

        /// <summary>Below 0 inside the head, above 0 outside.</summary>
        public float NeckAt(Vector3 p)
        {
            float nx = p.X - Neck.X, nz = p.Z - Neck.Y, angle = MathF.Atan2(nx, nz), radius = NeckRadius(angle);
            // However broad the shoulders, the neck goes in under the jaw.
            float under = MathF.Min(radius * .94f, NeckWidth / MathF.Max(.35f, MathF.Abs(MathF.Sin(angle))));
            radius = float.Lerp(radius, under, 1 - MathF.Pow(1 - Math.Clamp((p.Y - NeckBottom) / .16f, 0, 1), 2.2f));
            if (nz > 0) radius += Throat * Bell(nx / .035f) * Bell((p.Y - NeckBottom - .070f) / .035f);
            return Max(MathF.Sqrt(nx * nx + nz * nz) - radius, p.Y - .40f, .06f);
        }

        public float At(Vector3 p) => Min(HeadAt(p), NeckAt(p), .030f + .13f * Smooth(-.08f, -.26f, p.Z));

        public float HeadAt(Vector3 p)
        {
            // The skull.
            // Fuller in front, so that the forehead stands up before it turns back.
            float ahead = Smooth(-.05f, .22f, p.Z), k = 2.15f + .15f * ahead;
            float qx = p.X / .336f, qy = (p.Y - .630f) / .345f, qz = (p.Z + .052f) / (.388f + .014f * ahead);
            float skull = (MathF.Pow(MathF.Pow(MathF.Abs(qx), k) + MathF.Pow(MathF.Abs(qy), k) + MathF.Pow(MathF.Abs(qz), k), 1 / k) - 1) * .36f;
            // The face, as slices: each has a width, a depth in front and a softer corner between them.
            float y = Math.Clamp(p.Y, 0f, .75f), w = Along(Width, y), f = Along(Front, y);
            float z = p.Z - (p.Z > 0 ? Relief(p.X, p.Y) * Smooth(.02f, .20f, p.Z) : 0);
            float deep = z > 0 ? f : JawBack + .15f * Smooth(.10f, .42f, y);
            float n = float.Lerp(2.05f, 2.45f, Smooth(.02f, .24f, y));
            float slice = (MathF.Pow(MathF.Pow(MathF.Abs(p.X) / w, n) + MathF.Pow(MathF.Abs(z) / deep, n), 1 / n) - 1) * MathF.Min(w, deep);
            // The underside of the jaw climbs from the chin to the corner under the ear.
            float under = (MathF.Max(0f, ChinBack - p.Z) * JawRise * Smooth(.31f, .16f, p.Z) - p.Y) * .9f;
            float face = Max(Max(slice, under, .024f), p.Y - .70f, .10f);
            return Min(skull, face, .06f);
        }

        bool calm, plainLips;
        /// <summary>
        /// The direction to shade a point by. The cheeks, temples and nape use a simplified head without small relief, and
        /// so does the underside of the nose, which keeps shadow edges to one clean curve as a drawing would.
        /// </summary>
        public Vector3 Shading(Vector3 p)
        {
            // The curve of the lips is left out of the shading, where it would notch the shadow on the cheek.
            plainLips = true; Vector3 exact = Facing(p); plainLips = false;
            float a = MathF.Abs(p.X), side = MathF.Max(Smooth(.07f, .20f, a), Smooth(.12f, .02f, p.Z)) * Smooth(-.004f, .012f, NeckAt(p) - HeadAt(p) + .012f * Smooth(.10f, -.12f, p.Z)) * Smooth(.02f, .10f, p.Y + .35f * MathF.Max(0, .20f - p.Z) * -1 + .12f);
            float nose = p.Z > .2f ? Smooth(.075f, .050f, a) * Smooth(.215f, .232f, p.Y) * Smooth(.292f, .272f, p.Y) : 0;
            if (side <= 0 && nose <= 0) return exact;
            calm = true; Vector3 plain = Facing(p, .055f), front = Facing(p, .03f); calm = false;
            Vector3 n = Vector3.Lerp(Vector3.Lerp(exact, plain, side), front, nose * .92f);
            // The shadow under the jaw thins to a point below the ear instead of running on behind it.
            float corner = Smooth(.24f, -.06f, p.Z) * Smooth(-.22f, -.09f, p.Z) * Smooth(.12f, .18f, a) * Smooth(-.012f, .016f, NeckAt(p) - HeadAt(p)) * Smooth(.36f, .26f, p.Y);
            // The side of the jaw stays in the light down to its edge, so its shadow is one even band and not a patch beside the mouth.
            float rise = MathF.Max(0, ChinBack - p.Z) * JawRise, jaw = Smooth(.012f, .055f, p.Y - rise) * Smooth(.30f, .16f, p.Y) * Smooth(.02f, .13f, a) * Smooth(-.05f, .06f, p.Z);
            return Vector3.Normalize(n + new Vector3(0, .30f * jaw + .34f * corner * (1 + .8f * Smooth(.02f, -.05f, p.Z)), 0));
        }

        public Vector3 Facing(Vector3 p, float e = .008f)
        {
            Vector3 g = new(At(p + new Vector3(e, 0, 0)) - At(p - new Vector3(e, 0, 0)), At(p + new Vector3(0, e, 0)) - At(p - new Vector3(0, e, 0)), At(p + new Vector3(0, 0, e)) - At(p - new Vector3(0, 0, e)));
            return g.LengthSquared() > 1e-14f ? Vector3.Normalize(g) : Vector3.UnitZ;
        }

        /// <summary>The first surface met coming in from far along a line.</summary>
        public Vector3 Meet(Vector3 from, Vector3 direction, float far)
        {
            float outside = far, inside = far;
            while (inside > 0 && At(from + direction * inside) > 0) { outside = inside; inside -= .012f; }
            for (int i = 0; i < 18; i++) { float m = (outside + inside) / 2; if (At(from + direction * m) > 0) outside = m; else inside = m; }
            return from + direction * ((outside + inside) / 2);
        }

        public Vector3 OnFace(float x, float y) => Meet(new(x, y, 0), Vector3.UnitZ, .55f);

        /// <summary>The edge of the upper or lower lid, from 0 at the nose to 1 at the temple. Left eye only.</summary>
        public Vector2 Lid(float t, bool upper)
        {
            float x = Eye.X - EyeHalf + 2 * EyeHalf * t, corner = Eye.Y - .004f + EyeTilt * (2 * t - 1);
            float u = MathF.Pow(Math.Clamp(t, 0, 1), upper ? .80f : 1.25f), arch = MathF.Pow(4 * u * (1 - u), upper ? .60f : .75f);
            return new(x, corner + (upper ? LidUp : -LidDown) * arch);
        }
    }

    static readonly Vector3 Middle = new(0, .43f, -.03f);

    public static void Apply(Rig rig, BodySpec body, FaceSpec face)
    {
        if (rig.Parts.Find(p => p.Name == "skin_body") is not { } skin || rig.Parts.Find(p => p.Name == "face_skin") is not { } old) return;
        var used = old.Indices.Distinct().Select(i => old.Vertices[i]).ToArray();
        float chin = used.Min(p => p.Y), tall = skin.Indices.Concat([]).Select(i => skin.Vertices[i].Y).Max() - chin;
        float build = Math.Clamp(body.Build, 0f, 1f);
        var form = new Form(build);
        Vector3 origin = new(rig.Rest["head"].X, chin, rig.Rest["head"].Z + .016f * tall / .24f);
        Vector3 Real(Vector3 p) => origin + p * tall;
        Vector3 Unit(Vector3 p) => (p - origin) / tall;

        float cut = chin - .034f * tall;
        Flare(skin, cut, origin.X, tall, form.NeckWidth * 1.20f);
        var ring = CutNeck(skin, cut, origin.X, .5f * tall, out var ringFacing, out var ringAt);
        if (ring.Count < 8) throw new InvalidDataException("The new male head does not fit this body: its neck could not be found.");
        // The neck keeps the body's own cross-section where they meet.
        var edge = ring.Select(Unit).ToArray();
        form.Neck = new((edge.Min(p => p.X) + edge.Max(p => p.X)) / 2, (edge.Min(p => p.Z) + edge.Max(p => p.Z)) / 2);
        form.NeckBottom = edge[0].Y;
        var polar = edge.Select(p => (Angle: MathF.Atan2(p.X - form.Neck.X, p.Z - form.Neck.Y), Radius: new Vector2(p.X - form.Neck.X, p.Z - form.Neck.Y).Length())).OrderBy(p => p.Angle).ToArray();
        form.NeckRadius = angle =>
        {
            float sum = 0, all = 0;
            foreach (var (a, r) in polar) { float d = MathF.Abs(a - angle); d = MathF.Min(d, MathF.Tau - d); float k = Bell(d / .07f) + 1e-7f; sum += k * r; all += k; }
            return sum / all;
        };

        int headBone = rig.Base.FindIndex(b => b.Name == "head"), neckBone = rig.Base.FindIndex(b => b.Name == "neck");
        int skinRgb = RecipeColor.Parse(body.Skin, 0xFFDCCF), drawn = MaleBody.Drawn(skinRgb);
        var parts = new List<Surface>(); var moving = new List<(Surface, IReadOnlyList<Vector3>, Func<Pose, IReadOnlyList<Vector3>>)>();
        rig.OwnTracking = () => Tracking(moving, tall);
        var bare = Wrap(form, edge, out var facing);
        // Near the cut, shade the way the body does there.
        for (int i = 0; i < facing.Count; i++)
        {
            float near = Smooth(form.NeckBottom + .075f, form.NeckBottom, bare.Points[i].Y) * Smooth(.015f, .002f, form.NeckAt(bare.Points[i]));
            if (near <= 0) continue;
            Vector3 sum = Vector3.Zero;
            for (int k = 0; k < edge.Length; k++) sum += ringFacing[k] * (Bell(new Vector2(edge[k].X - bare.Points[i].X, edge[k].Z - bare.Points[i].Z).Length() / .03f) + 1e-8f);
            facing[i] = Vector3.Normalize(Vector3.Lerp(facing[i], Vector3.Normalize(sum), near));
        }
        var skinStyle = old.Style ?? new MaterialStyle();

        Surface Make(string name, IReadOnlyList<Vector3> points, IReadOnlyList<Vector3> normals, int[] indices, int color, MaterialStyle style, Vector2[]? uv = null, Func<Pose, IReadOnlyList<Vector3>>? moved = null)
        {
            var s = new Surface
            {
                Name = name, MaterialGroup = "Face", Color = color, Tint = color, Style = style,
                Vertices = points.Select(Real).ToArray(), Normals = normals.ToArray(), Indices = indices, Uv = uv ?? new Vector2[points.Count],
                Bones = new ushort[points.Count * 4], Weights = new float[points.Count * 4]
            };
            for (int i = 0; i < points.Count; i++)
            {
                float up = Smooth(form.NeckBottom + .02f, .16f, points[i].Y + .25f * MathF.Max(0, points[i].Z));
                float near = Smooth(form.NeckBottom + .11f, form.NeckBottom, points[i].Y) * Smooth(.05f, .01f, form.NeckAt(points[i]));
                var held = new Dictionary<int, float> { [headBone] = up * (1 - near), [neckBone] = (1 - up) * (1 - near) };
                if (near > 0)
                {
                    // At the join, held by the same bones as the body, or the neck would split when it bends.
                    var close = edge.Select(e => 1 / (MathF.Pow(new Vector2(e.X - points[i].X, e.Z - points[i].Z).LengthSquared(), 2) + 1e-14f)).ToArray(); float all = close.Sum();
                    for (int e = 0; e < edge.Length; e++) for (int k = 0; k < 4; k++)
                    {
                        float w = skin.Weights[4 * ringAt[e] + k] * near * close[e] / all; int b = skin.Bones[4 * ringAt[e] + k];
                        if (w > 0) held[b] = held.GetValueOrDefault(b) + w;
                    }
                }
                var four = held.OrderByDescending(h => h.Value).Take(4).ToArray(); float total = four.Sum(h => h.Value);
                for (int k = 0; k < four.Length; k++) { s.Bones[4 * i + k] = (ushort)four[k].Key; s.Weights[4 * i + k] = four[k].Value / total; }
            }
            s.Original = (Vector3[])s.Vertices.Clone(); s.OriginalNormals = (Vector3[])s.Normals.Clone();
            s.Morphs = Shapes(rig.Expressions, points, moved, tall);
            moving.Add((s, points.ToArray(), moved ?? (_ => points)));
            parts.Add(s);
            return s;
        }

        // Skin, with a picture of its own wrapped round the head for the few soft shadows an anime face has painted on.
        var points = bare.Points.ToList(); var normals = facing.ToList(); var ids = (int[])bare.Indices.Clone();
        // Every direction from the middle of the head meets the skin once, so the chin and the neck behind it get places of their own.
        var uv = points.Select(p => { Vector3 d = Vector3.Normalize(p - Middle); return new Vector2(.05f + .9f * (MathF.Atan2(d.X, d.Z) / MathF.Tau + .5f), .01f + .98f * MathF.Acos(Math.Clamp(d.Y, -1, 1)) / MathF.PI); }).ToList();
        var copies = new Dictionary<int, int>();
        for (int t = 0; t < ids.Length; t += 3)
        {
            float most = MathF.Max(uv[ids[t]].X, MathF.Max(uv[ids[t + 1]].X, uv[ids[t + 2]].X));
            for (int k = t; k < t + 3; k++)
            {
                if (most - uv[ids[k]].X < .5f) continue;
                if (!copies.TryGetValue(ids[k], out int copy))
                {
                    copies[ids[k]] = copy = points.Count;
                    points.Add(points[ids[k]]); normals.Add(normals[ids[k]]); uv.Add(uv[ids[k]] with { X = uv[ids[k]].X + .9f });
                }
                ids[k] = copy;
            }
        }
        // The points of the lips are told apart by their place in the ring, because the two edges lie together at rest.
        int LipOf(int i) => i < bare.Mouth || i >= bare.Mouth + LipRound ? 0 : (i - bare.Mouth) % LipRound <= LipRound / 2 ? 1 : -1;
        int[] from = Enumerable.Range(0, points.Count).ToArray(); foreach (var (original, copy) in copies) from[copy] = original;
        var shell = Make("face_skin", points, normals, ids, 0xffffff, skinStyle, uv.ToArray(), pose => points.Select((p, i) => form.Move(p, pose, LipOf(from[i]))).ToArray());
        shell.W = shell.H = 1024; shell.Pixels = new int[1024 * 1024];
        Array.Fill(shell.Pixels, RecipeColor.WithAlpha(skinRgb, 255));
        float Painted(Vector3 real)
        {
            Vector3 p = Unit(real); float dark = 0;
            // Neighbouring triangles must agree on every spot, or the edge of the shadow on the neck comes out ragged.
            if (p.Y < .22f && p.Y > form.NeckBottom) for (int i = 0; i < 3; i++) p -= Vector3.Normalize(p - Middle) * form.At(p);
            float a = MathF.Abs(p.X);
            // What the chin and the jaw throw on the neck.
            float jaw = MathF.Max(0, form.ChinBack - p.Z) * form.JawRise, drop = jaw - p.Y;
            // It is widest under the chin and runs out to a point below the ear.
            float reach = .142f * Smooth(-.13f, .06f, p.Z) - 1.5f * a * a * Smooth(.02f, .10f, p.Z);
            // Softer low on the neck, where it crosses to the coarser picture of the body.
            float soft = float.Lerp(.006f, .024f, Smooth(.03f, -.03f, p.Y));
            dark = Smooth(.026f, .008f, form.NeckAt(p) - form.HeadAt(p)) * .58f * Smooth(-.020f, -.004f, drop) * Smooth(reach + soft, reach - soft, drop) * Smooth(-.13f, -.09f, p.Z) * float.Lerp(1, Smooth(form.NeckWidth * 1.05f, form.NeckWidth * .62f, a), Smooth(.045f, form.NeckBottom, p.Y));
            if (p.Z > .15f)
            {
                // One small wedge under the tip of the nose.
                float down = (.266f - p.Y) / .026f;
                dark = MathF.Max(dark, .62f * Smooth(-.10f, .12f, down) * Smooth(1f, .70f, down + a / .034f));
                dark = MathF.Max(dark, .34f * Bell(a / .036f) * Bell((p.Y - form.MouthY + .035f) / .0055f));
                // The fold of the socket, beside the bridge of the nose.
                dark = MathF.Max(dark, .22f * Bell((a - .052f) / .016f) * Bell((p.Y - .505f) / .026f));
            }
            return dark;
        }
        MaleBody.PaintSkin(shell, shell.Pixels, Painted, _ => false, float.NegativeInfinity, float.PositiveInfinity, drawn);
        if (skin.Pixels != null) MaleBody.PaintSkin(skin, skin.Pixels, p => MathF.Abs(p.X - origin.X) < .4f * tall ? Painted(p) : 0, _ => false, cut - .2f * tall, cut + .01f * tall, drawn);

        DrawFeatures(form, face, Make);
        Ears(form, skinRgb, drawn, skinStyle, Make);

        int at = rig.Parts.IndexOf(old);
        rig.Parts.RemoveAll(p => p.Name.StartsWith("face_"));
        rig.Parts.InsertRange(Math.Min(at, rig.Parts.Count), parts);
        Compact(skin);

        // The eyes turn about points behind the new irises, so a glance still slides them across the white.
        foreach (string name in new[] { "leftEye", "rightEye" })
        {
            int bone = rig.Base.FindIndex(b => b.Name == name); if (bone < 0) continue;
            float side = rig.Rest[name].X > origin.X ? 1 : -1;
            Vector3 front = form.OnFace(form.Eye.X, form.Eye.Y), pivot = Real(new(side * form.Eye.X, form.Eye.Y, front.Z - .11f)), shift = pivot - rig.Rest[name];
            rig.Rest[name] = pivot; rig.Base[bone] = rig.Base[bone] with { Offset = rig.Base[bone].Offset + shift };
            foreach (var part in parts.Where(p => p.Name is "face_eye_iris" or "face_eye_highlight"))
                for (int i = 0; i < part.Vertices.Length; i++)
                    if ((part.Vertices[i].X - origin.X) * side > 0)
                        for (int k = 0; k < 4; k++) { part.Bones[4 * i + k] = (ushort)bone; part.Weights[4 * i + k] = k == 0 ? 1 : 0; }
        }
    }

    /// <summary>Forgets points no triangle uses any more. Hair and clothes are measured from every point of the body.</summary>
    internal static void Compact(Surface s)
    {
        int[] kept = s.Indices.Distinct().Order().ToArray(); if (kept.Length == s.Vertices.Length) return;
        var to = new int[s.Vertices.Length]; for (int i = 0; i < kept.Length; i++) to[kept[i]] = i;
        T[] Pick<T>(T[] all, int each = 1) => kept.SelectMany(i => Enumerable.Range(i * each, each)).Select(i => all[i]).ToArray();
        int count = s.Vertices.Length;
        s.Bones = Pick(s.Bones, 4); s.Weights = Pick(s.Weights, 4); s.Uv = Pick(s.Uv);
        s.Morphs = s.Morphs.Select(m => m.Length == count ? Pick(m) : m).ToArray();
        s.Vertices = Pick(s.Vertices); s.Normals = Pick(s.Normals); s.Indices = s.Indices.Select(i => to[i]).ToArray();
        s.Original = (Vector3[])s.Vertices.Clone(); s.OriginalNormals = (Vector3[])s.Normals.Clone();
    }

    /// <summary>Sets the width of the neck at the cut and lets it run out into the shoulders in one hollow curve.</summary>
    static void Flare(Surface skin, float level, float middle, float tall, float half)
    {
        float now = 0;
        foreach (int i in skin.Indices) { Vector3 p = skin.Vertices[i]; if (MathF.Abs(p.Y - level) < .03f * tall && MathF.Abs(p.X - middle) < .6f * tall) now = MathF.Max(now, MathF.Abs(p.X - middle)); }
        if (now <= 0) return;
        float scale = half * tall / now;
        for (int i = 0; i < skin.Vertices.Length; i++)
        {
            Vector3 p = skin.Vertices[i]; float x = p.X - middle, k = Smooth(level - .26f * tall, level, p.Y) * Smooth(.95f, .50f, MathF.Abs(x) / tall);
            if (k <= 0) continue;
            float s = 1 + (scale - 1) * k;
            skin.Vertices[i] = p with { X = middle + x * s };
            skin.Normals[i] = Vector3.Normalize(skin.Normals[i] with { X = skin.Normals[i].X / s });
        }
    }

    /// <summary>Takes the old head off the body with a straight cut, and returns the points along it.</summary>
    static List<Vector3> CutNeck(Surface skin, float level, float middle, float reach, out List<Vector3> facing, out List<int> at0)
    {
        var places = at0 = [];
        var points = skin.Vertices.ToList(); var normals = skin.Normals.ToList(); var uv = skin.Uv.ToList(); var bones = skin.Bones.ToList(); var weights = skin.Weights.ToList();
        var made = new Dictionary<(int, int), int>(); var ring = new List<Vector3>(); var ids = new List<int>(); var turned = new List<Vector3>(); facing = turned;
        bool Head(int i) => skin.Vertices[i].Y > level && MathF.Abs(skin.Vertices[i].X - middle) < reach;
        int Between(int a, int b)
        {
            var key = (Math.Min(a, b), Math.Max(a, b));
            if (made.TryGetValue(key, out int at)) return at;
            (a, b) = key;
            float t = Math.Clamp((level - points[a].Y) / (points[b].Y - points[a].Y), 0, 1);
            made[key] = at = points.Count;
            points.Add(Vector3.Lerp(points[a], points[b], t)); normals.Add(Vector3.Normalize(Vector3.Lerp(normals[a], normals[b], t))); uv.Add(Vector2.Lerp(uv[a], uv[b], t));
            int near = t < .5f ? a : b;
            for (int k = 0; k < 4; k++) { bones.Add(bones[near * 4 + k]); weights.Add(weights[near * 4 + k]); }
            ring.Add(points[at]); turned.Add(normals[at]); places.Add(at);
            return at;
        }
        for (int t = 0; t < skin.Indices.Length; t += 3)
        {
            int[] v = [skin.Indices[t], skin.Indices[t + 1], skin.Indices[t + 2]];
            int above = v.Count(Head);
            if (above == 0) { ids.AddRange(v); continue; }
            if (above == 3) continue;
            while (above == 1 ? !Head(v[0]) : Head(v[0])) v = [v[1], v[2], v[0]];
            int p = Between(v[0], v[1]), q = Between(v[2], v[0]);
            if (above == 1) ids.AddRange([p, v[1], v[2], p, v[2], q]);
            else ids.AddRange([v[0], p, q]);
        }
        skin.Vertices = points.ToArray(); skin.Normals = normals.ToArray(); skin.Uv = uv.ToArray(); skin.Bones = bones.ToArray(); skin.Weights = weights.ToArray(); skin.Indices = ids.ToArray();
        skin.Original = (Vector3[])skin.Vertices.Clone(); skin.OriginalNormals = (Vector3[])skin.Normals.Clone();
        return ring;
    }

    static (List<Vector3> Points, int[] Indices, int Mouth) Wrap(Form form, Vector3[] neck, out List<Vector3> facing)
    {
        Vector3 centre = Middle;
        var points = new List<Vector3>(); var hole = new List<int>();
        const int Round = 44;
        // Rings round each eye: the lid edge first, then wider and rounder.
        float[] steps = [0f, .006f, .014f, .025f, .040f];
        var outer = new List<Vector2>();
        foreach (int side in new[] { 1, -1 })
            for (int r = 0; r < steps.Length; r++)
                for (int i = 0; i < Round; i++)
                {
                    bool upper = i < Round / 2;
                    float t = upper ? i / (Round / 2f) : 2 - i / (Round / 2f);
                    t = .5f - .5f * MathF.Cos(t * MathF.PI);
                    Vector2 at = form.Lid(t, upper), away = at - new Vector2(form.Eye.X, form.Eye.Y);
                    away = Vector2.Normalize(new Vector2(away.X * .45f, away.Y + 1e-5f)); if (t is < .001f or > .999f) away = new(t < .5f ? -1 : 1, 0);
                    at += away * steps[r];
                    if (r == 0) hole.Add(points.Count);
                    if (r == steps.Length - 1 && side == 1) outer.Add(at);
                    points.Add(form.OnFace(side * at.X, at.Y));
                }
        // Rings round the mouth. The lips meet at rest, so while the points are being joined the mouth is held open.
        int mouth = points.Count; var ajar = new Dictionary<int, Vector3>();
        foreach (float g in LipRings)
            for (int i = 0; i < LipRound; i++)
            {
                var (x, y) = form.LipRing(i, g);
                points.Add(form.OnFace(x, y));
                ajar[points.Count - 1] = form.OnFace(x, y + .020f * MathF.Sin(MathF.Tau * i / LipRound) * (1 - .85f * Smooth(0, LipRings[^1], g)));
            }
        int kept = points.Count;
        bool NearRing(Vector3 p, float gap)
        {
            if (p.Z > .05f)
            {
                var q = new Vector2(MathF.Abs(p.X), p.Y); bool inside = false;
                for (int i = 0, j = outer.Count - 1; i < outer.Count; j = i++)
                    if (outer[i].Y > q.Y != outer[j].Y > q.Y && q.X < (outer[j].X - outer[i].X) * (q.Y - outer[i].Y) / (outer[j].Y - outer[i].Y) + outer[i].X) inside = !inside;
                if (inside) return true;
                if (p.Z > .15f && MathF.Pow(p.X / (form.MouthHalf + LipRings[^1]), 2) + MathF.Pow((p.Y - form.MouthY) / (LipRings[^1] * 1.1f), 2) < 1) return true;
            }
            for (int i = 0; i < kept; i++) if (Vector3.DistanceSquared(points[i], p) < gap * gap) return true;
            return false;
        }
        foreach (var (direction, fine) in Sphere())
        {
            Vector3 p = form.Meet(centre, direction, 1.1f);
            if (p.Y < form.NeckBottom + .012f) continue;
            if (fine && !(p.Z > .10f && p.Y is > -.05f and < .66f || p.Z > -.16f && p.Y < .30f)) continue;
            if (!NearRing(p, fine ? .008f : .011f)) points.Add(p);
        }
        int bottom = points.Count;
        points.AddRange(neck.GroupBy(p => ((int)MathF.Round(p.X * 20000), (int)MathF.Round(p.Z * 20000))).Select(g => g.First()));
        var sphere = points.Select((p, i) => { var d = Vector3.Normalize(ajar.GetValueOrDefault(i, p) - centre); return (X: (double)d.X, Y: (double)d.Y, Z: (double)d.Z); }).ToArray();
        // Drop what lies inside an eye, between the lips or under the cut.
        var eye = hole.Select((v, i) => (v, i / Round)).ToDictionary(p => p.v, p => p.Item2);
        bool Lip(int i) => i >= mouth && i < mouth + LipRound;
        var ids = new List<int>();
        foreach (var (a, b, c) in Hull(sphere))
        {
            if (a >= bottom && b >= bottom && c >= bottom) continue;
            if (eye.TryGetValue(a, out int ea) && eye.TryGetValue(b, out int eb) && eye.TryGetValue(c, out int ec) && ea == eb && eb == ec) continue;
            if (Lip(a) && Lip(b) && Lip(c)) continue;
            ids.AddRange([a, b, c]);
        }
        facing = points.Select(form.Shading).ToList();
        // The lids are thick: turn their edge back into the head.
        foreach (int side in new[] { 0, 1 })
        {
            int first = points.Count;
            for (int i = 0; i < Round; i++) { Vector3 p = points[hole[side * Round + i]]; points.Add(p with { Z = p.Z - .035f }); facing.Add(facing[hole[side * Round + i]]); }
            for (int i = 0; i < Round; i++)
            {
                int j = (i + 1) % Round, a = hole[side * Round + i], b = hole[side * Round + j], c = first + i, d = first + j;
                if (side == 0) ids.AddRange([a, c, b, b, c, d]); else ids.AddRange([a, b, c, b, d, c]);
            }
        }
        return (points, ids.ToArray(), mouth);
    }

    /// <summary>Even directions all round, and finer ones for the face. Left and right mirror each other.</summary>
    static IEnumerable<(Vector3, bool)> Sphere()
    {
        float g = (1 + MathF.Sqrt(5)) / 2;
        Vector3[] corner = [new(-1, g, 0), new(1, g, 0), new(-1, -g, 0), new(1, -g, 0), new(0, -1, g), new(0, 1, g), new(0, -1, -g), new(0, 1, -g), new(g, 0, -1), new(g, 0, 1), new(-g, 0, -1), new(-g, 0, 1)];
        int[] face = [0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8, 3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1];
        var seen = new HashSet<(int, int, int)>();
        foreach (int n in new[] { 18, 36 })
            for (int t = 0; t < face.Length; t += 3)
                for (int i = 0; i <= n; i++) for (int j = 0; j <= n - i; j++)
                {
                    Vector3 d = Vector3.Normalize(corner[face[t]] * i + corner[face[t + 1]] * j + corner[face[t + 2]] * (n - i - j));
                    if (seen.Add(((int)MathF.Round(d.X * 2000), (int)MathF.Round(d.Y * 2000), (int)MathF.Round(d.Z * 2000)))) yield return (d, n > 18);
                }
    }

    /// <summary>Joins points on a sphere into triangles that all face outward: the hull around them.</summary>
    static List<(int, int, int)> Hull((double X, double Y, double Z)[] p)
    {
        var random = new Random(7);
        for (int i = 0; i < p.Length; i++) p[i] = (p[i].X + (random.NextDouble() - .5) * 1e-7, p[i].Y + (random.NextDouble() - .5) * 1e-7, p[i].Z + (random.NextDouble() - .5) * 1e-7);
        static double Dot((double X, double Y, double Z) a, (double X, double Y, double Z) b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        var faces = new List<(int A, int B, int C, (double X, double Y, double Z) N, double D)>();
        void Add(int a, int b, int c)
        {
            var (u, v) = ((p[b].X - p[a].X, p[b].Y - p[a].Y, p[b].Z - p[a].Z), (p[c].X - p[a].X, p[c].Y - p[a].Y, p[c].Z - p[a].Z));
            var n = (u.Item2 * v.Item3 - u.Item3 * v.Item2, u.Item3 * v.Item1 - u.Item1 * v.Item3, u.Item1 * v.Item2 - u.Item2 * v.Item1);
            double l = Math.Sqrt(Dot(n, n)); n = (n.Item1 / l, n.Item2 / l, n.Item3 / l);
            faces.Add((a, b, c, n, Dot(n, p[a])));
        }
        var order = Enumerable.Range(0, p.Length).OrderBy(_ => random.Next()).ToArray();
        // Start from four points that enclose the middle.
        int Best(Func<int, double> f) => order.MaxBy(f);
        int s0 = Best(i => p[i].Y), s1 = Best(i => p[i].Z - p[i].Y), s2 = Best(i => p[i].X - p[i].Y - p[i].Z), s3 = Best(i => -p[i].X - p[i].Y - p[i].Z);
        foreach (var (a, b, c, d) in new[] { (s0, s1, s2, s3), (s0, s2, s3, s1), (s0, s3, s1, s2), (s1, s3, s2, s0) })
        {
            Add(a, b, c);
            var f = faces[^1];
            if (Dot(f.N, p[d]) > f.D) { faces.RemoveAt(faces.Count - 1); Add(a, c, b); }
        }
        var open = new Dictionary<(int, int), bool>();
        foreach (int i in order)
        {
            if (i == s0 || i == s1 || i == s2 || i == s3) continue;
            open.Clear();
            for (int f = faces.Count - 1; f >= 0; f--)
            {
                var q = faces[f];
                if (Dot(q.N, p[i]) - q.D <= 1e-13) continue;
                foreach (var e in new[] { (q.A, q.B), (q.B, q.C), (q.C, q.A) }) if (!open.Remove((e.Item2, e.Item1))) open[e] = true;
                faces[f] = faces[^1]; faces.RemoveAt(faces.Count - 1);
            }
            foreach (var (a, b) in open.Keys) Add(a, b, i);
        }
        return faces.Select(f => (f.A, f.B, f.C)).ToList();
    }

    delegate Surface Maker(string name, IReadOnlyList<Vector3> points, IReadOnlyList<Vector3> normals, int[] indices, int color, MaterialStyle style, Vector2[]? uv = null, Func<Pose, IReadOnlyList<Vector3>>? moved = null);

    static void DrawFeatures(Form form, FaceSpec face, Maker make)
    {
        var ink = new MaterialStyle { Roughness = .8f, Rim = .05f, RenderLayer = 2, OverHairAlpha = Math.Clamp(face.OverHairAlpha, .25f, .9f), Outline = false, ReceiveShadow = false };
        var plain = new MaterialStyle { Roughness = .55f, Specular = .15f, Rim = .05f, Outline = false, ReceiveShadow = false };
        int line = RecipeColor.Parse(face.EyelineColor, 0x2A2220), brow = RecipeColor.Parse(face.BrowColor, 0x3A302C), eye = RecipeColor.Parse(face.Eyes.Color, 0x5E9A6B);

        // A drawn line: two edges that follow the face just in front of it, on both sides of the face.
        void Stroke(string name, int color, MaterialStyle style, int count, Func<float, (Vector2 Low, Vector2 High)> edges, float lift, bool both = true, Func<Vector2, Pose, float, Vector2>? carry = null, int lip = 0, Func<float, Pose, float, (Vector2 Low, Vector2 High)>? redrawn = null)
        {
            var points = new List<Vector3>(); var normals = new List<Vector3>(); var ids = new List<int>(); var flat = new List<Vector2>();
            foreach (int side in both ? new[] { 1, -1 } : [1])
            {
                int first = points.Count;
                for (int i = 0; i <= count; i++)
                {
                    var (low, high) = edges(i / (float)count);
                    for (int k = 0; k < 3; k++)
                    {
                        Vector2 q = Vector2.Lerp(low, high, k / 2f);
                        Vector3 p = form.OnFace(q.X * side, q.Y), n = form.Facing(p, .02f);
                        points.Add(p + n * lift); normals.Add(n); flat.Add(new(q.X * side, q.Y));
                    }
                    if (i == 0) continue;
                    int a = first + 3 * i - 3;
                    for (int k = 0; k < 2; k++, a++)
                        ids.AddRange(side == 1 ? [a, a + 3, a + 4, a, a + 4, a + 1] : [a, a + 4, a + 3, a, a + 1, a + 4]);
                }
            }
            // A line either rides on the skin or, like a brow, slides over it by a rule of its own.
            make(name, points, normals, ids.ToArray(), color, style, null, pose => points.Select((p, i) =>
            {
                float side = flat[i].X < 0 ? -1 : 1;
                if (redrawn != null)
                {
                    int along = i % (3 * (count + 1)) / 3; var (low, high) = redrawn(along / (float)count, pose, side);
                    Vector2 r = Vector2.Lerp(low, high, i % 3 / 2f); Vector3 on = form.OnFace(r.X * side, r.Y);
                    return on + form.Facing(on, .02f) * lift + new Vector3(0, 0, form.Bulge(r.X * side, pose));
                }
                if (carry == null) return form.Move(p, pose, lip);
                Vector2 q = carry(new(flat[i].X * side, flat[i].Y), pose, side);
                Vector3 there = form.OnFace(q.X * side, q.Y);
                // Where the skin beneath swells, the line rises with it, with a little to spare for a blink on top of a smile.
                float swell = MathF.Max(0, form.Move(there, pose).Z - there.Z) + .006f * form.Shut(q.X * side, pose);
                return there + form.Facing(there, .02f) * lift + new Vector3(0, 0, swell);
            }).ToArray());
        }

        // The eyeball is a gently curved plate behind the lids.
        Vector3 inner = form.OnFace(form.Lid(0, true).X, form.Lid(0, true).Y), far = form.OnFace(form.Lid(1, true).X, form.Lid(1, true).Y);
        Vector3 OnEye(float x, float y, float lift)
        {
            float t = (x - inner.X) / (far.X - inner.X);
            return new(x, y, float.Lerp(inner.Z, far.Z, t) - .012f + .020f * (1 - MathF.Pow(2 * t - 1, 2)) + lift);
        }
        void Plate(string name, int color, MaterialStyle style, Vector2 middle, Func<float, Vector2> rim, float lift, int[]? pixels, string alpha, Func<Pose, float>? size = null, Func<Pose, float, float>? away = null)
        {
            const int around = 40, rings = 5;
            var points = new List<Vector3>(); var normals = new List<Vector3>(); var ids = new List<int>(); var uv = new List<Vector2>();
            foreach (int side in new[] { 1, -1 })
            {
                int first = points.Count;
                for (int r = 0; r <= rings; r++) for (int i = 0; i < around; i++)
                {
                    float a = MathF.Tau * i / around, s = r / (float)rings;
                    Vector2 q = Vector2.Lerp(middle, rim(a), s);
                    Vector3 p = OnEye(q.X, q.Y, lift);
                    points.Add(p with { X = p.X * side }); normals.Add(Vector3.Normalize(new Vector3(side * .25f, .1f, 1)));
                    // The light falls from the same side on both eyes, so the picture is not mirrored.
                    uv.Add(new((side > 0 ? .7505f : .2495f) + side * MathF.Cos(a) * s * .1165f, .5f - MathF.Sin(a) * s * .26f));
                    if (r == 0) continue;
                    int j = (i + 1) % around, b0 = first + (r - 1) * around + i, b1 = first + (r - 1) * around + j, c0 = b0 + around, c1 = b1 + around;
                    ids.AddRange(side == 1 ? [b0, c0, c1, b0, c1, b1] : [b0, c1, c0, b0, b1, c1]);
                }
            }
            var s0 = make(name, points, normals, ids.ToArray(), color, style, uv.ToArray(), size == null ? null : pose => points.Select(p =>
            {
                float side = p.X < 0 ? -1 : 1, k = size(pose); Vector2 q = middle + (new Vector2(p.X * side, p.Y) - middle) * k;
                return OnEye(q.X, q.Y, lift - away!(pose, side)) * new Vector3(side, 1, 1);
            }).ToArray());
            if (pixels != null) { s0.Pixels = pixels; s0.W = 1024; s0.H = 512; }
            s0.Alpha = alpha;
        }
        Vector2 Rim(float a, float grow)
        {
            float t = .5f + .5f * MathF.Cos(a); Vector2 q = form.Lid(t, MathF.Sin(a) >= 0);
            return form.Eye + (q - form.Eye) * grow;
        }
        Plate("face_eye_white", 0xF4F1F2, plain, form.Eye, a => Rim(a, 1.16f), -.021f, null, "OPAQUE");
        // A closed lid lies close over the eye, so what is drawn on it draws back.
        float Behind(Pose p, float side) => .012f * form.Shut(side * form.Eye.X, p);
        Vector2 look = form.Eye + new Vector2(-.002f, .005f); float wide = (form.LidUp * .62f + .0145f) * face.Eyes.IrisSize / .92f, high = wide * 1.14f;
        var iris = new int[1024 * 512]; Array.Fill(iris, unchecked((int)0xFFFFFFFF));
        FaceFinish.PaintIris(iris, 1024, 512, eye, face.Eyes.Glow is { } glow ? RecipeColor.Parse(glow, eye) : null, Math.Clamp(face.Eyes.Depth, 0, 1));
        Plate("face_eye_iris", 0xffffff, new() { Roughness = .14f, Specular = .4f, Rim = .05f, Emissive = .12f, Outline = false, ReceiveShadow = false }, look, a => look + new Vector2(MathF.Cos(a) * wide, MathF.Sin(a) * high), .0022f, iris, "OPAQUE", p => 1 - p.Pinpoint, (p, side) => .02f * p.HideIris + Behind(p, side));
        var light = new int[1024 * 512];
        FaceFinish.PaintHighlight(light, 1024, 512, RecipeColor.Parse(face.Eyes.Highlight, 0xffffff));
        Plate("face_eye_highlight", 0xffffff, new() { Roughness = .1f, Specular = .4f, Rim = 0, Emissive = .65f, Outline = false, ReceiveShadow = false }, look, a => look + new Vector2(MathF.Cos(a) * wide, MathF.Sin(a) * high), .0060f, light, "BLEND", p => 1 - p.Pinpoint, (p, side) => .02f * MathF.Max(p.HideIris, p.HideLight) + Behind(p, side));
        // The shadow of the upper lid on the eye.
        {
            var points = new List<Vector3>(); var normals = new List<Vector3>(); var ids = new List<int>();
            foreach (int side in new[] { 1, -1 })
                for (int i = 0; i <= 24; i++)
                {
                    float t = i / 24f; Vector2 q = form.Lid(t, true); float deep = .013f * MathF.Pow(4 * t * (1 - t), .35f);
                    foreach (float y in new[] { q.Y - deep, q.Y + .004f }) { Vector3 p = OnEye(q.X, y, .0042f); points.Add(p with { X = p.X * side }); normals.Add(Vector3.UnitZ); }
                    if (i == 0) continue;
                    int a = points.Count - 4;
                    ids.AddRange(side == 1 ? [a, a + 2, a + 3, a, a + 3, a + 1] : [a, a + 3, a + 2, a, a + 1, a + 3]);
                }
            var shade = make("face_eye_shadow", points, normals, ids.ToArray(), 0x3E3654, new() { Roughness = 1, Rim = 0, Outline = false, ReceiveShadow = false, Opacity = .42f }, null, pose => points.Select(p => p with { Y = p.Y + form.Lids(p.X, pose).Up }).ToArray());
            shade.Alpha = "BLEND";
        }

        // Upper lashes: thin at the nose, heavy past the middle, and a short flick beyond the corner.
        // They are drawn afresh for every pose: on a closed eye they taper at both ends into one clean curve.
        (Vector2, Vector2) Lashes(float t, Pose pose, float side)
        {
            float u = t * 1.13f, shut = form.Shut(side * form.Eye.X, pose); Vector2 low = form.Lid(MathF.Min(u, 1), true); low.Y += form.Lids(side * low.X, pose).Up;
            if (u > 1) low += new Vector2((u - 1) * .125f, (u - 1) * .045f);
            float thick = (.0065f + .0138f * Smooth(0, .75f, u)) * (1 - Smooth(.90f, 1.13f, u) * .97f) * (1 + shut * (.06f - .50f * Smooth(.68f, 1.05f, u) - .80f * Smooth(.30f, 0, u)));
            return (low - new Vector2(0, .0015f), low + new Vector2(.15f * thick * (u - .4f), thick));
        }
        Stroke("face_eyeline", line, ink, 32, t => Lashes(t, new(), 1), .0035f, redrawn: Lashes);
        Stroke("face_eyeline_lower", RecipeColor.Lerp(line, 0x5A3A34, .35f), ink, 24, t =>
        {
            float u = .22f + .80f * t; Vector2 high0 = form.Lid(MathF.Min(u, 1), false); float thick = .0045f * MathF.Pow(4 * t * (1 - t) + .02f, .5f) * (.5f + .5f * t);
            return (high0 - new Vector2(0, thick), high0 + new Vector2(0, .0006f));
        }, .0030f);
        Stroke("face_crease", 0x9A6A5C, ink, 24, t =>
        {
            float u = .16f + .80f * t; Vector2 q = form.Lid(u, true) + new Vector2(.003f, .0215f - .004f * u); float thick = .0030f * MathF.Sqrt(4 * t * (1 - t) + .001f);
            return (q - new Vector2(0, thick / 2), q + new Vector2(0, thick / 2));
        }, .0020f);
        // Brows sit low and rise towards the temple, where they turn and thin out.
        Stroke("face_brow", brow, ink, 28, t =>
        {
            float x = form.Eye.X - form.EyeHalf - .012f + (2 * form.EyeHalf + .030f) * t, y = form.Eye.Y + form.LidUp + form.BrowGap + form.BrowTilt * (2 * t - 1) + .021f * MathF.Sin(MathF.PI * .5f * MathF.Min(1, t / .70f)) - .020f * MathF.Pow(MathF.Max(0, (t - .62f) / .38f), 1.6f);
            float thick = form.BrowThick * (.70f + .30f * Smooth(0, .20f, t)) * (1 - .94f * Smooth(.38f, 1f, t));
            return (new(x, y - thick / 2), new(x - .005f * (1 - t), y + thick / 2));
        }, .0045f, carry: form.Brows);
        Mouth(form, ink, Stroke, make);
    }

    /// <summary>Modelled ears: a rolled rim, the ridge inside it, the hollow in front and a lobe.</summary>
    static void Ears(Form form, int skin, int drawn, MaterialStyle style, Maker make)
    {
        const int around = 40, rings = 12;
        var points = new List<Vector3>(); var ids = new List<int>();
        Vector2 Outline(float a)
        {
            // Wide at the top, narrow at the lobe, nearly straight in front.
            float s = MathF.Sin(a), c = MathF.Cos(a), wide = float.Lerp(.052f, .076f, Smooth(-1f, .55f, s));
            return new(c < 0 ? c * wide * 1.0f : c * wide * .70f, s * (s < 0 ? .114f : .125f) + .012f * c);
        }
        float Height(float r, float a)
        {
            Vector2 q = Outline(a) * r; float back = Smooth(.35f, -.25f, MathF.Cos(a)), lobe = Smooth(-.60f, -.85f, MathF.Sin(a) * r);
            float rim = .017f * Bell((r - .86f) / .10f) * MathF.Max(back, Smooth(.2f, .8f, MathF.Sin(a))) * (1 - lobe);
            float ridge = .012f * Bell((r - .52f) / .13f) * back * (1 - lobe);
            float bowl = -.016f * Bell((q.X - .006f) / .022f) * Bell((q.Y + .012f) / .036f);
            float tab = .012f * Bell((q.X - .036f) / .011f) * Bell((q.Y + .014f) / .020f);
            return rim + ridge + bowl + tab + .006f * lobe - .010f * Smooth(.90f, 1f, r);
        }
        (Vector3, Vector3, Vector3, Vector3) Frame(int side)
        {
            float y0 = .385f, z0 = -.055f; Vector3 root = form.Meet(new(0, y0, z0), new(side, 0, 0), .6f);
            // Leaning back a little, and standing off the head at the back.
            Vector3 up = Vector3.Normalize(new(side * .30f, 1, -.32f)), front = Vector3.Normalize(new(-side * .30f, .18f, 1)), outward = Vector3.Normalize(Vector3.Cross(up, front) * side);
            front = Vector3.Normalize(Vector3.Cross(outward, up) * side);
            return (root, up, front, outward);
        }
        foreach (int side in new[] { 1, -1 })
        {
            var (root, up, front, outward) = Frame(side);
            foreach (bool face in new[] { true, false })
            {
                int first = points.Count;
                for (int r = 0; r <= rings; r++) for (int i = 0; i < around; i++)
                {
                    float a = MathF.Tau * i / around, s = r / (float)rings; Vector2 q = Outline(a) * s;
                    float h = face ? Height(s, a) : MathF.Min(Height(s, a), 0) - .016f * MathF.Sqrt(MathF.Max(0, 1 - s * s)) - .004f * (1 - s);
                    if (r == rings) h = -.004f;
                    points.Add(root + up * q.Y + front * q.X + outward * (h + .020f + .05f * MathF.Max(0, -q.X)));
                    if (r == 0) continue;
                    int j = (i + 1) % around, b0 = first + (r - 1) * around + i, b1 = first + (r - 1) * around + j, c0 = b0 + around, c1 = b1 + around;
                    // Seen from outside, front lies to the left on one side of the head and to the right on the other.
                    ids.AddRange(side == 1 == face ? [b0, c1, c0, b0, b1, c1] : [b0, c0, c1, b0, c1, b1]);
                }
            }
        }
        // Flat shading hides shallow relief, so the rim, the ridge and the hollow are drawn.
        var marks = new List<Vector3>(); var faces = new List<Vector3>(); var strips = new List<int>();
        foreach (int side in new[] { 1, -1 })
        {
            var (root, up, front, outward) = Frame(side);
            void Curve(Func<float, Vector2> way, float thick)
            {
                const int count = 20; int first = marks.Count;
                for (int i = 0; i <= count; i++)
                {
                    float t = i / (float)count; Vector2 q = way(t), along = Vector2.Normalize(way(MathF.Min(1, t + .02f)) - way(MathF.Max(0, t - .02f))), across = new Vector2(-along.Y, along.X) * thick * MathF.Sqrt(4 * t * (1 - t) + .001f);
                    foreach (int k in new[] { -1, 1 })
                    {
                        Vector2 e = q + across * k;
                        marks.Add(root + up * e.Y + front * e.X + outward * (.030f + .012f * Smooth(.5f, .9f, e.Length() / .1f) + .05f * MathF.Max(0, -e.X))); faces.Add(outward);
                    }
                    if (i > 0) { int m = first + 2 * i - 2; strips.AddRange([m, m + 1, m + 3, m, m + 3, m + 2, m, m + 3, m + 1, m, m + 2, m + 3]); }
                }
            }
            Curve(t => Outline(float.Lerp(.15f, 1.18f, t) * MathF.PI) * .74f, .0034f);
            Curve(t => new Vector2(-.012f, -.004f) + new Vector2(MathF.Cos(float.Lerp(.55f, 1.75f, t) * MathF.PI) * .024f, MathF.Sin(float.Lerp(.55f, 1.75f, t) * MathF.PI) * .042f), .0060f);
        }
        make("face_ear_lines", marks, faces, strips.ToArray(), drawn, new() { Roughness = 1, Rim = 0, Outline = false, ReceiveShadow = false });
        var normal = new Vector3[points.Count]; var welded = new Dictionary<(int, int, int), Vector3>();
        (int, int, int) Key(Vector3 p) => ((int)MathF.Round(p.X * 5000), (int)MathF.Round(p.Y * 5000), (int)MathF.Round(p.Z * 5000));
        for (int t = 0; t < ids.Count; t += 3)
        {
            Vector3 n = Vector3.Cross(points[ids[t + 1]] - points[ids[t]], points[ids[t + 2]] - points[ids[t]]);
            for (int k = t; k < t + 3; k++) welded[Key(points[ids[k]])] = welded.GetValueOrDefault(Key(points[ids[k]])) + n;
        }
        for (int i = 0; i < normal.Length; i++) { Vector3 n = welded.GetValueOrDefault(Key(points[i])); normal[i] = n.LengthSquared() > 1e-16f ? Vector3.Normalize(n) : Vector3.UnitX; }
        make("face_ear_skin", points, normal, ids.ToArray(), skin, style);
    }
}
