namespace Studio;

/// <summary>Painted eyes and a properly closed resting mouth for the base face.</summary>
internal static class FaceFinish
{
    // Where the base face's texture sheet keeps each round eye, as fractions of
    // its width and height. The two eyes share one layout and are not mirrored,
    // so light painted at the top left of both falls the same way.
    static readonly float[] CentersX = [.2495f, .7505f];
    const float CenterY = .5f, RadiusX = .1165f, RadiusY = .2600f;

    static float Smooth(float a, float b, float x)
    {
        float t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }

    static void Paint(int[] pixels, int w, int h, Func<float, float, int, int> color)
    {
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                float u = (x + .5f) / w, cx = u < .5f ? CentersX[0] : CentersX[1];
                pixels[i] = color((u - cx) / RadiusX, ((y + .5f) / h - CenterY) / RadiusY, pixels[i]);
            }
    }

    /// <summary>Draws the lid line finer. It thins towards the edge of the lid, so it stays on the lashes' root.</summary>
    public static void ThinLidLine(int[] pixels, int w, int h, float weight)
    {
        const float edge = .46f;
        var old = (int[])pixels.Clone();
        for (int y = 0; y < h; y++)
        {
            float from = Math.Clamp((edge + ((y + .5f) / h - edge) / weight) * h - .5f, 0, h - 1);
            int low = (int)from, high = Math.Min(h - 1, low + 1);
            for (int x = 0; x < w; x++)
            {
                int a = old[low * w + x], b = old[high * w + x];
                float alpha = float.Lerp(a >>> 24, b >>> 24, from - low);
                pixels[y * w + x] = RecipeColor.WithAlpha((a >>> 24 >= b >>> 24 ? a : b) & 0xffffff, (byte)alpha);
            }
        }
    }

    /// <summary>
    /// Redraws the small marks for a man's face: a soft shadow under the nose instead of a tick, one clean tapered
    /// mouth line, a fine line along the outer part of the lower lids, and simple shadow shapes in the ears.
    /// Places are fractions of the base face's own texture sheet.
    /// </summary>
    public static void DrawMale(Surface face, int[] pixels, int w, int h, int bodyRgb, int shadow)
    {
        int skin = bodyRgb & 0xffffff, ink = RecipeColor.Lerp(shadow, 0x4A2622, .72f);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float u = (x + .5f) / w, v = (y + .5f) / h, across = MathF.Abs(u - .5f);
                int i = y * w + x, c = pixels[i] & 0xffffff;
                bool changed = false;
                // The old tick, the old mouth line and the pink strokes above the eyes.
                if (across < .020f && v is > .648f and < .684f || across < .075f && v is > .735f and < .782f || across is > .070f and < .135f && v is > .468f and < .4985f)
                { c = skin; changed = true; }
                float nose = MathF.Sqrt(across * across / (.0125f * .0125f) + (v - .673f) * (v - .673f) / (.0050f * .0050f));
                float under = MathF.Sqrt(across * across / (.022f * .022f) + (v - .7775f) * (v - .7775f) / (.0042f * .0042f));
                float mark = MathF.Max(.62f * (1 - Smooth(.55f, 1.15f, nose)), .34f * (1 - Smooth(.4f, 1.2f, under)));
                if (mark > .01f) { c = RecipeColor.Lerp(c, shadow, mark); changed = true; }
                float reach = across / .050f, thick = .0030f * MathF.Sqrt(MathF.Max(0, 1 - reach * reach)) + .0004f;
                float line = reach >= 1 ? 0 : 1 - Smooth(thick * .7f, thick * 1.35f, MathF.Abs(v - .7565f));
                if (line > .01f) { c = RecipeColor.Lerp(c, ink, .92f * line); changed = true; }
                // The ears have a corner of the sheet each.
                if (v < .155f && across > .262f || v > .88f && across > .29f)
                {
                    var (r, g, b) = RecipeColor.Unpack(skin); var (r2, g2, b2) = RecipeColor.Unpack(c);
                    float off = MathF.Max(MathF.Abs(r - r2), MathF.Max(MathF.Abs(g - g2), MathF.Abs(b - b2)));
                    c = RecipeColor.Lerp(skin, shadow, .62f * Smooth(6, 34, off)); changed = true;
                }
                if (changed) pixels[i] = RecipeColor.WithAlpha(c, 255);
            }

        // The lower lid: the free edge of the eye opening, below its middle and away from the nose.
        var uses = new Dictionary<(Vector2, Vector2), int>();
        static (Vector2, Vector2) Key(Vector2 a, Vector2 b) => (a.X, a.Y).CompareTo((b.X, b.Y)) < 0 ? (a, b) : (b, a);
        for (int t = 0; t + 2 < face.Indices.Length; t += 3)
            for (int k = 0; k < 3; k++)
            {
                var edge = Key(face.Uv[face.Indices[t + k]], face.Uv[face.Indices[t + (k + 1) % 3]]);
                uses[edge] = uses.GetValueOrDefault(edge) + 1;
            }
        foreach (var ((a, b), n) in uses)
        {
            if (n != 1) continue;
            float Out(Vector2 p) => (MathF.Abs(p.X - .5f) - .085f) / .125f;   // 0 at the inner corner, 1 at the outer one
            if (a.Y is < .548f or > .62f || b.Y is < .548f or > .62f || Out(a) is < 0 or > 1.05f || Out(b) is < 0 or > 1.05f) continue;
            int steps = Math.Max(2, (int)(Vector2.Distance(a, b) * w * 2));
            for (int s = 0; s <= steps; s++)
            {
                Vector2 p = Vector2.Lerp(a, b, (float)s / steps);
                float strength = .80f * Smooth(.30f, .72f, Out(p)), size = 1.3f + 1.6f * Smooth(.35f, .95f, Out(p));
                if (strength <= .01f) continue;
                for (int y = (int)(p.Y * h - 4); y <= p.Y * h + 4; y++)
                    for (int x = (int)(p.X * w - 4); x <= p.X * w + 4; x++)
                    {
                        if (x < 0 || y < 0 || x >= w || y >= h) continue;
                        float near = strength * (1 - Smooth(size * .6f, size * 1.4f, MathF.Sqrt((x + .5f - p.X * w) * (x + .5f - p.X * w) + (y + .5f - p.Y * h) * (y + .5f - p.Y * h))));
                        int now = pixels[y * w + x] & 0xffffff;
                        // Steps overlap: only ever darken towards the line, never past it.
                        int want = RecipeColor.Lerp(skin, ink, near);
                        if ((want >> 8 & 255) < (now >> 8 & 255)) pixels[y * w + x] = RecipeColor.WithAlpha(want, 255);
                    }
            }
        }
    }

    /// <summary>Closes the splits at the inner end of each brow, so it is one clean shape.</summary>
    public static void JoinBrows(int[] pixels, int w, int h)
    {
        int reach = Math.Max(2, w * 20 / 1024);
        byte[] Pass(byte[] from, bool grow)
        {
            var next = new byte[from.Length];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    byte best = from[y * w + x];
                    for (int d = -reach; d <= reach; d++)
                        for (int e = -1; e <= 1; e++)
                        {
                            byte at = from[Math.Clamp(y + e * Math.Abs(d) / 2, 0, h - 1) * w + Math.Clamp(x + d, 0, w - 1)];
                            best = grow ? Math.Max(best, at) : Math.Min(best, at);
                        }
                    next[y * w + x] = best;
                }
            return next;
        }
        var alpha = pixels.Select(p => (byte)(p >>> 24)).ToArray();
        var closed = Pass(Pass(alpha, true), false);
        for (int i = 0; i < pixels.Length; i++) pixels[i] = RecipeColor.WithAlpha(pixels[i] & 0xffffff, Math.Max(alpha[i], closed[i]));
    }

    public static void SoftenEars(Surface face, float amount, int bodyRgb)
    {
        if (face.Pixels is not { } pixels) return;
        // The ears are the outermost part of the face. Find where they sit on its texture.
        float edge = .86f * face.Indices.Max(i => MathF.Abs(face.Vertices[i].X));
        var done = new HashSet<int>();
        for (int t = 0; t + 2 < face.Indices.Length; t += 3)
        {
            int[] ids = [face.Indices[t], face.Indices[t + 1], face.Indices[t + 2]];
            if (ids.All(i => MathF.Abs(face.Vertices[i].X) < edge)) continue;
            var low = ids.Select(i => face.Uv[i]).Aggregate(Vector2.Min); var high = ids.Select(i => face.Uv[i]).Aggregate(Vector2.Max);
            for (int y = Math.Max(0, (int)(low.Y * face.H)); y <= Math.Min(face.H - 1, (int)(high.Y * face.H)); y++)
                for (int x = Math.Max(0, (int)(low.X * face.W)); x <= Math.Min(face.W - 1, (int)(high.X * face.W)); x++)
                    if (done.Add(y * face.W + x))
                        pixels[y * face.W + x] = RecipeColor.WithAlpha(RecipeColor.Lerp(pixels[y * face.W + x] & 0xffffff, bodyRgb & 0xffffff, .6f * amount), (byte)(pixels[y * face.W + x] >>> 24));
        }
    }

    /// <summary>A layered anime iris: dark lid shadow, clear colour, a bright pool at the bottom.</summary>
    public static void PaintIris(int[] pixels, int w, int h, int rgb, int? glow, float depth = 0, float detail = 0)
    {
        int deep = RecipeColor.Lerp(RecipeColor.Scale(rgb, .30f), 0x241A3C, .35f);
        int bright = glow ?? RecipeColor.Lerp(rgb, 0xFFFFFF, .50f);
        Paint(pixels, w, h, (x, y, old) =>
        {
            float r = MathF.Sqrt(x * x + y * y);
            int c = RecipeColor.Lerp(RecipeColor.Lerp(rgb, deep, .62f), rgb, Smooth(-.75f, .10f, y));
            // Fine fibres running out from the pupil.
            float a = MathF.Atan2(y, x);
            float fibre = MathF.Sin(a * 23) * .5f + MathF.Sin(a * 41 + 1.7f) * .5f;
            c = RecipeColor.Lerp(c, fibre > 0 ? bright : deep, MathF.Abs(fibre) * (.13f + .37f * depth) * Smooth(.35f, .60f, r) * (1 - Smooth(.78f, .92f, r)));
            // Light gathers opposite the catchlight.
            float px = x / .74f, py = (y - .58f) / .36f;
            c = RecipeColor.Lerp(c, bright, .85f * (1 - Smooth(.25f, 1, MathF.Sqrt(px * px + py * py))));
            float pupil = MathF.Sqrt(x * x / (.30f * .30f) + (y + .04f) * (y + .04f) / (.36f * .36f));
            c = RecipeColor.Lerp(c, RecipeColor.Scale(deep, .62f), 1 - Smooth(.86f, 1.10f, pupil));
            c = RecipeColor.Lerp(c, deep, .90f * Smooth(.84f, .95f, r));
            c = RecipeColor.Lerp(c, deep, .55f * (1 - Smooth(-.80f, -.42f, y)));
            if (detail > 0 && pupil > 1.10f && r < .95f && (old >>> 24) != 0)
            {
                // Keep the original pupil edge. Shade the upper bowl and frame the colour with a soft dark rim.
                float shade = 1 - Smooth(-.20f, -.06f, y + .24f * x * x + .05f * x);
                float rim = Smooth(.76f, .87f, r);
                float collar = 1 - Smooth(1.26f, 1.64f, pupil);
                int finish = RecipeColor.Lerp(c, deep, MathF.Max(.52f * shade, MathF.Max(.72f * rim, .35f * collar)));

                // Break the lower pool into tapered strokes. Borrow its colour, without adding light.
                if (y > 0)
                {
                    float wave = MathF.Sin(7 * a + .6f);
                    float strokes = Smooth(-.9f, .95f, MathF.Sin(17 * a + 1.6f * wave + 3 * r));
                    float lower = Smooth(0, .52f, y);
                    float arc = Smooth(.60f - .13f * strokes + .04f * wave, .71f, r) * (1 - Smooth(.71f, .81f, r));
                    finish = RecipeColor.Lerp(finish, rgb, .46f * lower * (1 - arc) * (1 - rim));
                    finish = RecipeColor.Lerp(finish, bright, lower * arc * (.15f + .62f * strokes));
                }
                float mask = Smooth(1.10f, 1.35f, pupil) * (1 - Smooth(.87f, .95f, r));
                c = RecipeColor.Lerp(c, finish, detail * mask);
            }
            return RecipeColor.WithAlpha(c, (byte)(old >>> 24));
        });
    }

    /// <summary>One large catchlight, a small answering one, and a soft sheen. Pure white, with clean edges.</summary>
    public static void PaintHighlight(int[] pixels, int w, int h, int rgb)
    {
        static float Spot(float x, float y, float cx, float cy, float rx, float ry, float soft)
        {
            float dx = (x - cx) / rx, dy = (y - cy) / ry;
            return 1 - Smooth(1 - soft, 1 + soft, MathF.Sqrt(dx * dx + dy * dy));
        }
        Paint(pixels, w, h, (x, y, _) =>
        {
            float a = MathF.Max(Spot(x, y, -.34f, -.36f, .27f, .24f, .10f), .95f * Spot(x, y, .40f, .34f, .13f, .12f, .14f));
            a = MathF.Max(a, .22f * Spot(x, y, -.10f, .66f, .42f, .16f, .60f));
            return RecipeColor.WithAlpha(rgb, (byte)(255 * a));
        });
    }

    /// <summary>Grow each iris and its catchlights about the iris's own centre, behind the lids.</summary>
    public static void SizeIris(Rig rig, float size)
    {
        var iris = rig.Parts.Find(p => p.Name == "face_eye_iris");
        if (iris == null || size == 1) return;
        foreach (bool left in new[] { true, false })
        {
            var ids = iris.Indices.Distinct().Where(i => iris.Vertices[i].X > 0 == left).ToArray();
            if (ids.Length == 0) continue;
            V low = ids.Select(i => iris.Vertices[i]).Aggregate(V.Min), high = ids.Select(i => iris.Vertices[i]).Aggregate(V.Max);
            V mid = (low + high) / 2, grow = new(size, size, 1);
            foreach (var part in rig.Parts.Where(p => p.Name is "face_eye_iris" or "face_eye_highlight"))
                foreach (int i in part.Indices.Distinct().Where(i => part.Vertices[i].X > 0 == left))
                    part.Vertices[i] = mid + (part.Vertices[i] - mid) * grow;
        }
    }

    /// <summary>The upper lid shades the top of the eye, on the white and the iris alike.</summary>
    public static void ShadeUnderLid(Rig rig, float amount)
    {
        if (rig.Parts.Find(p => p.Name == "face_eyeline") is not { } line) return;
        var points = line.Indices.Distinct().Select(i => line.Vertices[i]).ToArray();
        foreach (var part in rig.Parts.Where(p => p.Name is "face_eye_white" or "face_eye_iris"))
        {
            if (part.Name == "face_eye_white") Unwrap(part);
            if (part.Pixels is not { } pixels) continue;
            var before = (int[])pixels.Clone();
            foreach (bool left in new[] { true, false })
            {
                var eye = points.Where(p => p.X > 0 == left).ToArray();
                if (eye.Length == 0) continue;
                float low = eye.Min(p => p.Y), high = eye.Max(p => p.Y), tall = high - low;
                var lid = eye.Where(p => p.Y > low + tall * .45f).ToArray();
                if (lid.Length == 0) continue;
                float Lid(float x)
                {
                    float sum = 0, all = 0;
                    foreach (V p in lid) { float d = (p.X - x) / .0025f, k = MathF.Exp(-d * d) + 1e-6f; sum += p.Y * k; all += k; }
                    return sum / all;
                }
                MaleBody.PaintSkin(part, pixels, p => p.X > 0 == left ? amount * .50f * Smooth(tall * .36f, tall * .12f, Lid(p.X) - p.Y) : 0, i => part.Vertices[i].X > 0 != left,
                    float.NegativeInfinity, float.PositiveInfinity, 0x4A3A66);
            }
            // Around the iris the picture is see-through, and has to stay so.
            for (int i = 0; i < pixels.Length; i++) pixels[i] = RecipeColor.WithAlpha(pixels[i] & 0xffffff, (byte)(before[i] >>> 24));
        }
    }

    /// <summary>The whites share a few pixels of plain paint. Give them a picture of their own, seen from the front, so a shadow on them has a clean edge.</summary>
    internal static void Unwrap(Surface white)
    {
        var used = white.Indices.Distinct().ToArray();
        if (used.Length == 0 || white.Pixels is not { } old) return;
        V low = used.Select(i => white.Vertices[i]).Aggregate(V.Min), high = used.Select(i => white.Vertices[i]).Aggregate(V.Max);
        float wide = high.X - low.X, tall = high.Y - low.Y;
        if (wide < 1e-5f || tall < 1e-5f) return;
        const int w = 1024, h = 256;
        int plain = used.Select(i => old[Math.Clamp((int)(white.Uv[i].Y * white.H), 0, white.H - 1) * white.W + Math.Clamp((int)(white.Uv[i].X * white.W), 0, white.W - 1)])
            .GroupBy(c => c).MaxBy(g => g.Count())!.Key;
        white.Uv = (Vector2[])white.Uv.Clone();
        foreach (int i in used) white.Uv[i] = new((white.Vertices[i].X - low.X) / wide * .98f + .01f, (white.Vertices[i].Y - low.Y) / tall * .96f + .02f);
        white.Pixels = new int[w * h];
        Array.Fill(white.Pixels, plain);
        white.W = w; white.H = h;
    }

    /// <summary>Draws where the lips meet, and tints the lower lip. Painted on the skin, so it moves with every expression.</summary>
    public static void DrawLips(Rig rig, float amount, int bodyRgb)
    {
        if (rig.Parts.Find(p => p.Name == "face_skin") is not { Pixels: { } pixels } face || rig.Parts.Find(p => p.Name == "face_mouth") is not { } inside) return;
        var edge = inside.Indices.Distinct().Select(i => inside.Vertices[i]).ToArray();
        var lips = face.Indices.Distinct().Select(i => face.Vertices[i]).Where(p => edge.Any(q => V.DistanceSquared(p, q) < 2.5e-7f)).Distinct().OrderBy(p => p.X).ToArray();
        if (lips.Length < 4) return;
        float half = (lips[^1].X - lips[0].X) / 2, mid = (lips[^1].X + lips[0].X) / 2;
        float Line(float x)
        {
            float sum = 0, all = 0;
            foreach (V p in lips) { float d = (p.X - x) / (half * .14f), k = MathF.Exp(-d * d) + 1e-6f; sum += p.Y * k; all += k; }
            return sum / all;
        }
        float bottom = lips.Min(p => p.Y) - half, top = lips.Max(p => p.Y) + half * .5f;
        // Carry the crease to the smile corners. Keep enough coverage for it to
        // survive texture filtering when a face occupies only part of the frame.
        int deep = RecipeColor.Lerp(RecipeColor.Scale(bodyRgb, .32f), 0x641C2B, .62f);
        int tint = RecipeColor.Lerp(RecipeColor.Scale(bodyRgb, .84f), 0xCB5062, .48f);
        MaleBody.PaintSkin(face, pixels, p =>
        {
            float across = MathF.Abs(p.X - mid) / half, below = (Line(p.X) - p.Y) / half;
            return p.Z < lips[0].Z - .02f ? 0 : amount * .68f * Smooth(.94f, .38f, across) * Smooth(.02f, .10f, below) * Smooth(.36f, .20f, below);
        }, _ => false, bottom, top, tint);
        MaleBody.PaintSkin(face, pixels, p =>
        {
            float across = MathF.Abs(p.X - mid) / half, off = MathF.Abs(Line(p.X) - p.Y) / half;
            float thick = .075f * (1 - .30f * MathF.Min(1, across * across));
            return p.Z < lips[0].Z - .02f ? 0 : amount * Smooth(1.06f, .92f, across) * Smooth(thick * 1.6f, thick * .6f, off);
        }, _ => false, bottom, top, deep);
    }

    /// <summary>
    /// The base face is painted with a white fleck under the lip that reads as a
    /// stray tooth. Fill it from the skin on either side.
    /// </summary>
    public static void CleanChin(int[] pixels, int w, int h)
    {
        int x0 = (int)(.482f * w), x1 = (int)(.518f * w);
        for (int y = (int)(.7625f * h); y < (int)(.7760f * h); y++)
        {
            int left = pixels[y * w + x0], right = pixels[y * w + x1];
            for (int x = x0 + 1; x < x1; x++)
                pixels[y * w + x] = RecipeColor.WithAlpha(RecipeColor.Lerp(left & 0xffffff, right & 0xffffff, (float)(x - x0) / (x1 - x0)), 255);
        }
    }

    /// <summary>
    /// The base face's plain skin is painted lighter than its body. Bring it down to
    /// the body's colour, keeping the blush and the soft shadows, which are darker.
    /// </summary>
    public static void MatchBody(int[] pixels, int bodyRgb)
    {
        var (r, g, b) = RecipeColor.Unpack(bodyRgb);
        static int Cap(int value, int most) => value <= most ? value : most + (value - most) / 8;
        for (int i = 0; i < pixels.Length; i++)
        {
            int p = pixels[i];
            pixels[i] = RecipeColor.Pack(Cap(p >> 16 & 255, r), Cap(p >> 8 & 255, g), Cap(p & 255, b), p >>> 24);
        }
    }

    /// <summary>
    /// The base forehead and ears are a warmer shade that a fringe normally hides. With short or no hair
    /// it shows, so draw plain skin towards the body's colour. Lines, blush and lips are left alone.
    /// </summary>
    public static void EvenSkin(int[] pixels, int w, int h, int bodyRgb)
    {
        var (r, g, b) = RecipeColor.Unpack(bodyRgb);
        for (int i = 0; i < pixels.Length; i++)
        {
            int p = pixels[i];
            float off = MathF.Max(MathF.Abs((p >> 16 & 255) - r), MathF.Max(MathF.Abs((p >> 8 & 255) - g), .8f * MathF.Abs((p & 255) - b)));
            float even = .92f * Math.Clamp((46f - off) / 20f, 0f, 1f);
            // The closed mouth is a drawn line. Orange reads as lipstick on a man, so mute it.
            if (i % w > .43f * w && i % w < .57f * w && i / w > .72f * h && i / w < .79f * h && (p >> 16 & 255) - (p & 255) > 85 && (p >> 8 & 255) < 165)
            {
                pixels[i] = RecipeColor.WithAlpha(RecipeColor.Lerp(p & 0xffffff, RecipeColor.Lerp(bodyRgb & 0xffffff, 0x4A2A28, .62f), .8f), (byte)(p >>> 24));
                continue;
            }
            // Ears and lips keep some of their warmth, at half its strength.
            if (even < .5f && (p >> 16 & 255) > 200 && (p >> 8 & 255) > 135 && off < 120f) even = .5f;
            if (even > 0f) pixels[i] = RecipeColor.WithAlpha(RecipeColor.Lerp(p & 0xffffff, bodyRgb & 0xffffff, even), (byte)(p >>> 24));
        }
    }

    /// <summary>The tongue's points, told apart from the teeth by where they sit on the mouth's texture.</summary>
    public static bool IsTongue(Surface mouth, int vertex) => mouth.Uv[vertex] is { X: > .5f, Y: < .5f };
    public static bool IsLowerTooth(Surface mouth, int vertex) => mouth.Uv[vertex] is { X: < .4f, Y: > .25f and < .5f };

    /// <summary>
    /// In the base face the tongue fills an open mouth and the ends of the lower teeth
    /// stand up like a fang. Lower both, and give the small "oo" a rounder opening.
    /// </summary>
    public static void OpenMouth(Rig rig)
    {
        var mouth = rig.Parts.Find(p => p.Name == "face_mouth");
        int Shape(string name) => Array.FindIndex(rig.Expressions, e => e.Equals(name, StringComparison.OrdinalIgnoreCase));
        int u = Shape("MTH_U"), o = Shape("MTH_O");
        if (mouth == null || u < 0 || o < 0) return;
        foreach (var part in rig.Parts.Where(p => p.Morphs.Length == rig.Expressions.Length))
            for (int i = 0; i < part.Vertices.Length; i++)
                part.Morphs[u][i] += part.Morphs[o][i] * .42f;

        var ids = mouth.Indices.Distinct().ToArray();
        var tongue = ids.Where(i => IsTongue(mouth, i)).ToArray();
        var teeth = ids.Where(i => IsLowerTooth(mouth, i)).ToArray();
        foreach (var (name, amount) in new[] { ("MTH_A", 1f), ("MTH_O", 1f), ("MTH_U", .5f), ("MTH_Surprised", 1f), ("MTH_Joy", 1f), ("MTH_Fun", .4f) })
        {
            int shape = Shape(name);
            if (shape < 0 || tongue.Length == 0) continue;
            float low = tongue.Min(i => mouth.Vertices[i].Y + mouth.Morphs[shape][i].Y);
            foreach (int i in tongue)
                mouth.Morphs[shape][i].Y -= (mouth.Vertices[i].Y + mouth.Morphs[shape][i].Y - low) * .5f * amount;
            // Shortened toward their own roots: moved down whole they would come through the chin.
            float root = teeth.Length == 0 ? 0 : teeth.Min(i => mouth.Vertices[i].Y + mouth.Morphs[shape][i].Y);
            foreach (int i in teeth)
                mouth.Morphs[shape][i].Y -= (mouth.Vertices[i].Y + mouth.Morphs[shape][i].Y - root) * .6f * amount;
        }
    }

    /// <summary>
    /// The resting lips were brought together after the expressions were made, so an expression that
    /// presses them closer folds the skin over the drawn mouth and hides it. Move that strip as one piece.
    /// </summary>
    public static void MeetLips(Rig rig, Func<string, bool>? only = null)
    {
        var skin = rig.Parts.Find(p => p.Name == "face_skin");
        var mouth = rig.Parts.Find(p => p.Name == "face_mouth");
        if (skin == null || mouth == null) return;
        var points = skin.Indices.Distinct().GroupBy(i => skin.Vertices[i]).ToDictionary(g => g.Key, g => g.First());
        var ring = mouth.Indices.Distinct().Select(i => mouth.Vertices[i]).Where(points.ContainsKey).Distinct().ToArray();
        if (ring.Length < 6) return;
        float half = (ring.Max(p => p.X) - ring.Min(p => p.X)) / 2, mid = (ring.Max(p => p.X) + ring.Min(p => p.X)) / 2, seam = ring.Average(p => p.Y);
        for (int shape = 0; shape < skin.Morphs.Length; shape++)
        {
            if (only != null && !only(rig.Expressions[shape])) continue;
            var moved = ring.Select(p => (p.X, Up: p.Y > seam, By: skin.Morphs[shape][points[p]])).ToArray();
            if (!moved.Any(m => m.Up) || moved.All(m => m.Up)) continue;
            float opens = moved.Where(m => m.Up).Average(m => m.By.Y) - moved.Where(m => !m.Up).Average(m => m.By.Y);
            if (opens > half * .02f || moved.All(m => m.By.LengthSquared() < 1e-12f)) continue;
            foreach (var part in new[] { skin, mouth })
                foreach (int i in part.Indices.Distinct())
                {
                    V p = part.Vertices[i];
                    if (part == mouth && !points.ContainsKey(p)) continue;
                    float hold = (1 - Smooth(half * .22f, half * .75f, MathF.Abs(p.Y - seam))) * (1 - Smooth(1f, 1.5f, MathF.Abs(p.X - mid) / half));
                    if (hold <= 0 || p.Z < ring.Min(q => q.Z) - half * .5f) continue;
                    V sum = V.Zero; float weight = 0;
                    foreach (var m in moved)
                    {
                        float w = MathF.Exp(-(m.X - p.X) * (m.X - p.X) / (half * half * .05f)) + 1e-6f;
                        sum += w * m.By; weight += w;
                    }
                    part.Morphs[shape][i] = V.Lerp(part.Morphs[shape][i], sum / weight, hold);
                }
        }
    }

    /// <summary>
    /// Bring the resting lips together so no teeth show, then lift the corners.
    /// Expressions still add their own movement on top.
    /// </summary>
    public static void RestMouth(Rig rig, float smile)
    {
        var skin = rig.Parts.Find(p => p.Name == "face_skin");
        var mouth = rig.Parts.Find(p => p.Name == "face_mouth");
        if (skin == null || mouth == null) return;
        var skinIds = skin.Indices.Distinct().ToArray();
        var points = skinIds.Select(i => skin.Vertices[i]).ToHashSet();
        var ring = mouth.Indices.Distinct().Select(i => mouth.Vertices[i]).Where(points.Contains).Distinct().ToArray();
        if (ring.Length < 4) return;
        float x0 = ring.Min(p => p.X), x1 = ring.Max(p => p.X), mid = (x0 + x1) / 2, half = (x1 - x0) / 2;
        float low = ring.Min(p => p.Y), high = ring.Max(p => p.Y), front = ring.Max(p => p.Z);
        float seam = (low + high) / 2, gap = high - low;

        void Move(Surface part, bool inside)
        {
            foreach (int i in part.Indices.Distinct())
            {
                V v = part.Vertices[i];
                float x = MathF.Abs(v.X - mid) / half, y = v.Y - seam;
                if (x > 2.2f || MathF.Abs(y) > half * 1.6f || v.Z < front - half * 2.2f) continue;
                float reach = 1 - Smooth(gap * .5f, gap * .5f + half * .45f, MathF.Abs(y));
                float close = Math.Clamp(y, -gap / 2, gap / 2) * .92f * reach * (1 - Smooth(1, 1.4f, x));
                float curve = smile * half * .20f * (Smooth(.25f, 1.05f, x) - .28f) * (1 - Smooth(1.05f, 2.1f, x))
                    * (1 - Smooth(half * .15f, half * 1.5f, MathF.Abs(y)));
                // The teeth and tongue sit behind the lips and need not move.
                if (inside && !points.Contains(v)) { close = 0; curve = 0; }
                part.Vertices[i].Y += curve - close;
            }
        }
        Move(mouth, true);
        Move(skin, false);
    }
}
