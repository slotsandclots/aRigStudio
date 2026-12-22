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

    /// <summary>A layered anime iris: dark lid shadow, clear colour, a bright pool at the bottom.</summary>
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

    public static void PaintIris(int[] pixels, int w, int h, int rgb, int? glow, float depth = 0)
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
    static bool IsLowerTooth(Surface mouth, int vertex) => mouth.Uv[vertex] is { X: < .4f, Y: > .25f and < .5f };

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
