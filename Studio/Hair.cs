namespace Studio;

public sealed partial class Prop
{
    public HairStyle? Hair { get; set; }
    // The document owns only the controls. Keep generated points out of undo,
    // the scene tree, and any topology operations on the underlying sculpture.
    (HairStyle Style, V Center, M Basis, float Unit, Skin? Skin, Influence? Weight)? hairKey;
    (Prop Mesh, Surface Map) hairCache;
    int crown = -1;
    List<V>? crownAnchors;
    int Crown()
    {
        if (FaceAnchors == null) throw new InvalidOperationException("Choose a generated head or figure.");
        if (crownAnchors != FaceAnchors)
        {
            crownAnchors = FaceAnchors;
            crown = Enumerable.Range(0, FaceAnchors.Count).MaxBy(i => FaceAnchors[i].Y);
        }
        return crown;
    }
    public M HairTransform(Rig rig) => rig.ForPoint(this, Crown());
    public (Prop Mesh, Surface Map)? BuildHair()
    {
        if (Hair is not { Visible: true } style || FaceAnchors == null) return null;
        int root = Crown();
        var center = Points[root] - V.TransformNormal(FaceAnchors[root] * HeadUnit, FaceBasis);
        var weight = Skin?.Weights[root];
        var key = (style, center, FaceBasis, HeadUnit, Skin, weight);
        if (hairKey == key) return hairCache;
        float shoulders = Blueprint is { } b ? (b.Skull - b.Bust) / b.Head : .28f;
        var result = style.Generate(shoulders);
        var mesh = result.Mesh;
        for (int i = 0; i < mesh.Points.Count; i++)
            mesh.Points[i] = center + V.TransformNormal(mesh.Points[i] * HeadUnit, FaceBasis);
        if (Skin == null) mesh.Parent = Id;
        else mesh.Skin = new Skin
        {
            Names = Skin.Names, Inverse = Skin.Inverse,
            Weights = Enumerable.Repeat(weight!, mesh.Points.Count).ToList()
        };
        hairKey = key;
        return hairCache = result;
    }
}

public sealed record HairStyle(float Length = .42f, float Fringe = 1, float Sweep = .25f,
    float Volume = 1, float Curl = .55f, int Color = 0x49549b, int Tips = 0x92b6ef, bool Visible = true)
{
    public bool Valid() => Length is >= .14f and <= .66f && Fringe is >= .65f and <= 1.18f &&
        Sweep is >= -1 and <= 1 && Volume is >= .85f and <= 1.22f && Curl is >= 0 and <= 1 &&
        Color is >= 0 and <= 0xffffff && Tips is >= 0 and <= 0xffffff;

    static float Ease(float t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }
    static float Sin(float a) => MathF.Sin(a);
    static float Cos(float a) => MathF.Cos(a);

    // A shared strip of hand-directed color: the sides are darker, two broken
    // highlights cross the bend, and only the ends take the second dye.
    Surface Texture(Vector2[] uv)
    {
        const int size = 256;
        var pixels = new int[size * size];
        static V Rgb(int c) => new(c >> 16, c >> 8 & 255, c & 255);
        static float Band(float d, float radius) => 1 - Ease(Math.Abs(d) / radius);
        for (int x = 0; x < size; x++)
        {
            float u = x / 255f, edge = Math.Abs(2 * u - 1);
            float grain = .04f * Sin(57 * u) + .02f * Sin(167 * u) + .025f * Sin(113 * u);
            float glint = .26f + .044f * edge * edge + .16f * grain;
            for (int y = 0; y < size; y++)
            {
                float v = y / 255f;
                var dye = V.Lerp(Rgb(Color), Rgb(Tips), Ease((v - .5f) / .5f));
                var tone = dye * (.95f + grain - .36f * edge * edge - .32f * Band(v, .22f));
                float light = .14f * Band(v - glint, .095f) + .21f * Band(v - glint, .023f)
                    + .09f * Band(v - glint - .076f, .012f);
                tone = V.Lerp(tone, new(249, 243, 255), light * (1 - edge) * (1 + 4 * grain));
                tone = V.Clamp(tone, V.Zero, new(255));
                pixels[y * size + x] = (int)tone.X << 16 | (int)tone.Y << 8 | (int)tone.Z;
            }
        }
        return new() { Pixels = pixels, Uv = uv, W = size, H = size, TwoSided = true, LinearClamp = true };
    }

    internal (Prop Mesh, Surface Map) Generate(float shoulders)
    {
        if (!Valid()) throw new InvalidOperationException("Hair settings are outside the supported range.");
        var mesh = new Prop { Name = "Layered hair", Smooth = true };
        var uv = new List<Vector2>();
        int Add(V position, float u, float v)
        {
            uv.Add(new(u, v));
            mesh.Points.Add(position);
            return mesh.Points.Count - 1;
        }
        const float half = MathF.PI / 2;
        float lift = (Volume - 1) * .065f;

        // Follow the skull below the locks. Raise the hairline over the brow
        // and tuck the last ring into the scalp so volume can't lower it.
        const int slices = 48, rings = 12;
        int pole = Add(new(0, .188f + lift, -.009f), .5f, .08f);
        for (int r = 1; r <= rings; r++)
        {
            float t = (float)r / rings;
            float inset = Ease((t - .85f) / .15f);
            float padding = float.Lerp(.009f + .4f * lift, -.008f, inset);
            int row = mesh.Points.Count;
            for (int i = 0; i < slices; i++)
            {
                float a = MathF.Tau * i / slices;
                float brow = Ease((Cos(a) - .1f) / .9f);
                float edge = 1.94f - brow * (.89f - .045f * Cos(6 * a) + .026f * Sin(11 * a + Sweep));
                float phi = edge * t;
                float height = .161f + padding + (.018f + .6f * lift) * (1 - Ease(phi / half));
                Add(new((.132f + padding) * Sin(phi) * Sin(a), height * Cos(phi),
                    -.009f + (.137f + padding) * Sin(phi) * Cos(a)), .5f, .08f + .1f * t);
            }
            for (int i = 0; i < slices; i++)
            {
                int b = row + i, c = row + (i + 1) % slices;
                mesh.Faces.Add(r == 1 ? [pole, b, c] : [b - slices, b, c, c - slices]);
            }
        }
        int bottom = Add(new(0, -.08f, -.009f), .5f, .18f);
        for (int i = 0; i < slices; i++)
            mesh.Faces.Add([bottom - slices + i, bottom, bottom - slices + (i + 1) % slices]);

        // Each lock follows an arc over the crown, then falls away from the
        // scalp. Sweep shifts the part and the ends in opposite directions.
        void Lock(float azimuth, float drop, float width, float thickness, float layer, float seed, bool front, bool framing)
        {
            float bend = front ? half * drop : half;
            float height = .179f + lift;
            float radius = .151f + lift + layer;
            float fall = front ? 0 : drop;
            float Turn(float t) => azimuth + .072f * Sin(seed + t * 4) * t
                - Sweep * (front ? .45f : .085f) * t * t;
            V Path(float t)
            {
                float phi = bend * Math.Min(t, 1), a = Turn(t);
                float f = Math.Max(0, t - 1), amount = f * fall;
                float ripple = Curl * Ease(f * 1.5f) * Math.Min(1, fall / .26f);
                float rad = radius * Sin(phi) + amount * .11f + ripple * (.019f + .036f * Sin(f * 7 + seed));
                float part = 1 - Ease(t / .68f);
                float x = rad * Sin(a) + Sweep * .043f * Cos(phi) * Cos(phi) + part * .006f * Sin(seed);
                float z = -.009f + (rad + .006f * Sin(phi)) * Cos(a) + part * .034f * Cos(azimuth);
                float clear = Ease(amount / (shoulders - .045f));
                if (framing)
                {
                    x += Math.Sign(azimuth) * (.022f * ripple * Sin(f * 5 + seed) - .026f * f);
                    // Curve past the cheek before swinging out over the chest.
                    float forward = Ease((amount - .098f) / (shoulders - .155f));
                    z = float.Lerp(z, .147f + .018f * Sin(seed + f * 5), forward);
                }
                else if (!front)
                {
                    // Keep the long layers behind the arms through a head turn.
                    float back = -.183f - .056f * (1 - Math.Abs(Sin(a))) - layer
                        + ripple * .036f * Sin(seed + f * 7);
                    z = float.Lerp(z, back, clear);
                    x *= 1 - .18f * clear;
                }
                float loft = (.012f + layer * .45f) * Sin(MathF.PI * Math.Min(1, t))
                    + .007f * (1 - Ease(t / .48f));
                return new(x, height * Cos(phi) - amount + loft, z);
            }
            const int sides = 10;
            int arc = 19, rows = arc + (front ? 0 : 24);
            int start = Add(Path(0), .5f, 0);
            for (int j = 1; j < rows; j++)
            {
                float t = j <= arc ? (float)j / arc : 1 + (float)(j - arc) / (rows - arc);
                float a = Turn(t), at = front ? t : t / 2;
                V point = Path(t);
                V tangent = V.Normalize(Path(t + .001f) - Path(t - .001f));
                V normal = V.Normalize(V.Cross(tangent, new V(Cos(a), 0, -Sin(a))));
                V across = V.Cross(normal, tangent);
                float fan = .28f + .72f * Sin(Math.Min(1, t) * half);
                float taper = MathF.Pow(Math.Clamp((1 - at) / (front ? .42f : .34f), 0, 1), .76f);
                float v = front ? t * .57f : at;
                int row = mesh.Points.Count;
                for (int k = 0; k < sides; k++)
                {
                    float angle = k * MathF.Tau / sides;
                    float u = Cos(angle);
                    Add(point + taper * (across * (u * width * fan) + normal * (Sin(angle) * thickness)), .5f + .5f * u, v);
                }
                for (int k = 0; k < sides; k++)
                {
                    int b = row + k, c = row + (k + 1) % sides;
                    mesh.Faces.Add(j == 1 ? [start, c, b] : [b - sides, c - sides, c, b]);
                }
            }
            int tip = Add(Path(front ? 1 : 2), .5f, front ? .57f : 1);
            for (int k = 0; k < sides; k++)
                mesh.Faces.Add([tip - sides + k, tip - sides + (k + 1) % sides, tip]);
        }

        for (int i = 0; i < 17; i++)
        {
            float a = .99f + i * (MathF.Tau - 1.98f) / 16;
            float length = Length * (.89f + .075f * Sin(i * 4.4f) - .09f * Cos(a));
            Lock(a, length, (.039f + .006f * Sin(i * 4)) * Volume, .015f, .004f * Cos(i * 3), i * 2.39f, false, false);
        }
        for (int i = 0; i < 9; i++)
        {
            float a = 1.08f + i * (MathF.Tau - 2.16f) / 8;
            Lock(a, Length * (.65f + .11f * Sin(i * 2.32f)), .028f, .011f, .018f, i * 2.2f, false, false);
        }
        for (int i = -4; i <= 4; i++)
        {
            float drop = (.88f + .08f * Cos(i * 2.48f) + .07f * Math.Abs(i) / 4) * Fringe;
            Lock(i * .206f, drop, .026f + .006f * Sin(i * 4), .012f, .005f * Sin(i * 3.5f), 2.1f * i, true, false);
            if (i % 2 == 0)
                Lock(i * .195f + .075f, drop * 1.06f, .007f, .0045f, .017f, i + .5f, true, false);
        }
        foreach (int side in new[] { -1, 1 })
        {
            Lock(1.23f * side, Length * .54f, .027f, .014f, .009f, side * 1.4f, false, true);
            Lock(1.15f * side, Length * .38f, .011f, .007f, .018f, side * 2.5f, false, true);
        }
        return (mesh, Texture(uv.ToArray()));
    }
}
