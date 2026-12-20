namespace Studio;

// Draw in millimetres on the neutral head. Soft coverage on fine strokes keeps
// the lines continuous in the exported texture and during close-up editing.
public sealed record FacePaint(
    float EyeWidth = 1, float Opening = 1, float Spacing = 1, float Tilt = .25f,
    float Iris = 1, float Brow = 0, float Arch = .35f, float Lashes = 1,
    float Mouth = 1, float Smile = .25f, float Part = 0, float Blush = .45f,
    int Color = 0x7164bf, bool Slit = false, bool Visible = true)
{
    public const int Size = 1024;
    static float Sat(float t) => Math.Clamp(t, 0, 1);
    static float Sq(float t) => t * t;
    static int Mix(int a, int b, float t)
    {
        t = Sat(t);
        int Channel(int shift) => (int)float.Lerp(a >> shift & 255, b >> shift & 255, t) << shift;
        return Channel(16) | Channel(8) | Channel(0);
    }
    static float Line(float distance, float radius) => Sat((radius - Math.Abs(distance)) * 3 + .5f);
    public int[] Render(int skin)
    {
        var result = new int[Size * Size];
        Array.Fill(result, skin);
        Parallel.For(0, Size, j =>
        {
            float y = (.4f - (j + .5f) / Size) * 256;
            if (y < -124 || y > 62) return;
            for (int i = 0; i < Size; i++)
            {
                float x = ((i + .5f) / Size - .5f) * 256;
                result[j * Size + i] = Pixel(x, y, skin);
            }
        });
        return result;
    }
    int Pixel(float sx, float y, int skin)
    {
        float x = Math.Abs(sx);
        float flush = Sat(1 - Sq((x - 66) / 49) - Sq((y + 45) / 27));
        int c = Mix(skin, 0xef687b, flush * flush * Blush * .58f);
        if (y < -70)
        {
            float t = x / (22 * Mouth);
            if (t > 1.35f) return c;
            float bow = -93 + Smile * (6 * t * t - 2) - .42f * Sq(Sat(1 - Sq((t - .25f) * 3)));
            float d = y - bow, curve = Sat(1 - t * t);
            float gap = Part * 8 * curve;
            float tint = Sat(1 - Sq(t * .79f) - Sq(d / (10 + gap)));
            c = Mix(c, 0xca5265, tint * tint * .56f);
            if (t > 1) return c;
            c = Mix(c, 0x783746, Line(d, gap + .72f + .23f * t) * Sat(12 * curve));
            if (gap > 1)
            {
                c = Mix(c, 0xe98089, Sat((-d - gap * .22f - 3 * t * t) * 2) * Line(d, gap - .7f));
                c = Mix(c, 0xffefe6, Line(d - .68f * gap, gap * .24f) * Sat((gap - 2) * .6f));
            }
            return Mix(c, 0xffede2, .75f * Line(d + gap + 4, .65f) * Sat((.35f - t) * 6));
        }
        if (x < 10 && y < -46)
        {
            c = Mix(c, 0x994e52, .5f * Line(y + 61 - x * .24f, .74f) * Sat(1 - Sq((x - 3) / 3)));
            return Mix(c, 0xfff4eb, .8f * Sat(1 - Sq((sx + 1.6f) / 2) - Sq((y + 54) / 2.5f)));
        }

        float center = 52 * Spacing, width = 31 * EyeWidth;
        float u = (x - center) / width;
        if (u < -1.18f || u > 1.48f) return c;
        float arch = Sat(1 - Sq(u * .87f));
        float browY = 18 + 8 * Brow + arch * (5 + 5 * Arch) + 4 * u * Tilt - 2 * u * u;
        float browWidth = 2.4f * Sat((1.14f - u) * .9f) * Sat((u + 1.14f) * 5);
        if (browWidth > 0) c = Mix(c, 0x4e303c, Line(y - browY, browWidth) * .93f);

        float oval = MathF.Pow(Sat(1 - u * u), .69f);
        float axis = -16 + Tilt * u * 9 + 2 * u;
        float upper = axis + 16 * Opening * oval, lower = axis - 12 * Opening * oval;
        float edge = y - upper;
        if (Math.Abs(u) <= 1)
        {
            c = Mix(c, 0x943e58, .29f * oval * Sat(1 - Sq(edge / 13)));
            c = Mix(c, 0x7a3949, .65f * oval * Line(edge - 7, .68f));
            if (y < upper && y > lower)
            {
                int white = Mix(0xfffbfa, 0xb9a9c3, .75f * Sat(1 + edge / 11) + .25f * u * u);
                c = Eye(sx, y, center, white);
            }
            c = Mix(c, 0x552d40, (.36f + .62f * Sat(u * 2)) * Line(y - lower, .66f + Sat(u) * .65f));
            if (u > .5f)
                c = Mix(c, 0x382034, .84f * Line(y - lower + 3 - (u - .76f) * 22, .77f) * Sat(1 - Sq((u - .76f) * 12)));
        }
        // A tapered upper stroke, extended at the outer corner into two tips.
        float ink = Math.Abs(u) < 1 ? Line(edge - 1, (.68f + 2.7f * Sat(.55f + u * .55f)) * Lashes) : 0;
        float wing = Sat((u - .68f) / .65f);
        float tail = -14 + 9 * Tilt + 7 * Opening - 11 * wing + 15 * wing * wing;
        if (u > .68f && wing < 1)
        {
            float envelope = MathF.Sin(wing * MathF.PI);
            ink = Math.Max(ink, Line(y - tail, 3.75f * Lashes * envelope) * Sat(18 * envelope));
            ink = Math.Max(ink, Line(y - tail - 5 + 10 * Sq(wing - .74f), 1.05f * Lashes * envelope) * Sat(2 - Sq((wing - .45f) * 4)));
        }
        return Mix(c, 0x241930, ink);
    }
    int Eye(float x, float y, float center, int white)
    {
        float dx = (x - MathF.CopySign(center - 2, x)) / (15.8f * Iris);
        float dy = (y + 13) / (18.8f * Iris);
        float r = MathF.Sqrt(dx * dx + dy * dy);
        if (r > 1) return white;
        float angle = MathF.Atan2(dy, dx);
        float ray = MathF.Sin(31 * angle + 2 * MathF.Sin(angle * 9)) * MathF.Cos(17 * angle + r);
        int c = Mix(0x201a3a, Color, .77f - dy * .81f);
        c = Mix(c, 0xffedfb, Sat(-dy) * (.5f + ray * .21f) * Sat((r - .3f) * 4));
        c = Mix(c, 0x20182e, Sat((r - .81f) * 8));
        c = Mix(c, 0xfac488, Line(r - .74f, .027f) * Sat(-dy - .13f));
        float pupil = Slit ? Sq(dx / .12f) + Sq(dy / .55f) : Sq(dx / .40f) + Sq(dy / .336f);
        c = Mix(c, 0x18142c, Sat((1.08f - pupil) * 8));
        float glint = Math.Max(Sat((.034f - Sq(dx + .37f) - Sq(dy - .33f)) * 180),
            Sat((.008f - Sq(dx - .42f) - Sq(dy + .44f)) * 420));
        return Mix(c, 0xffffff, glint);
    }
}
