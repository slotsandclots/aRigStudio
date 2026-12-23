namespace Studio;

// VTuber programs shade avatars with MToon, which cannot be given our shader, but takes three
// pictures: the colours in the light, the colours in the shade, and a reflection that depends on
// which way the surface faces. This paints all three with the editor's own shader.
// The light is always the plain studio one, because the program brings its own.
public sealed class AvatarPaint(RenderSettings? render)
{
    public const int ShineSize = 256;
    readonly RenderLook look = render?.Look == RenderLook.Soft ? RenderLook.Soft : RenderLook.Anime;
    readonly AnimeShader.LightRig light = AnimeShader.GetLight(LightPreset.Studio);
    // Bounced light colours the flat areas; what changes with the viewing angle is left to Shine.
    readonly RenderSettings flat = new() { BounceStrength = render?.BounceStrength ?? 0 };
    readonly RenderSettings full = new() { BounceStrength = render?.BounceStrength ?? 0, EnvironmentIntensity = render?.EnvironmentIntensity ?? 0, HairSheen = render?.HairSheen ?? 0, Sss = render?.Sss ?? 0 };

    // Surfaces turned fully towards the light and fully away from it.
    static readonly V Bright = V.Normalize(new(-.3f, .1f, .95f)), Dark = V.Normalize(new(.9f, -.1f, -.4f));
    // Metal shows its surroundings, and the reflection picture can only add to what is there. So
    // both its colours are the darkest it gets, facing the floor, and Shine holds the rest.
    static readonly V Floor = V.Normalize(new(.45f, -.85f, .25f));
    // Glowing and see-through parts get no reflection picture, so they are painted like the rest.
    static bool Metal(Surface part) => AnimeShader.ResolveStyle(part) is { Metallic: > .4f, Emissive: <= .25f } && part.Alpha != "BLEND";

    public int[] Lit(Surface part, int[] pixels) => Paint(part, pixels, Bright);
    public int[] Shaded(Surface part, int[] pixels) => Paint(part, pixels, Dark);

    int[] Paint(Surface part, int[] pixels, V normal)
    {
        var mat = Matte(part);
        if (Metal(part)) normal = Floor;
        var done = new Dictionary<int, int>();
        return Array.ConvertAll(pixels, p =>
        {
            int rgb = p & 0xffffff;
            if (!done.TryGetValue(rgb, out int painted))
                done[rgb] = painted = AnimeShader.ShadePixel(look, AnimeShader.UnpackRgb(rgb), normal, normal, default, mat, light, flat, out _);
            return p & unchecked((int)0xff000000) | painted;
        });
    }

    // The part without anything shiny.
    static AnimeShader.PreparedMaterial Matte(Surface part)
    {
        var s = AnimeShader.ResolveStyle(part);
        return new(new MaterialStyle
        {
            Roughness = s.Roughness, Metallic = s.Metallic, ShadowTint = s.ShadowTint, ShadowShift = s.ShadowShift, Emissive = s.Emissive,
            RenderLayer = s.RenderLayer, ReceiveShadow = s.ReceiveShadow, Specular = 0, Rim = 0
        }, part.Name);
    }

    static float Light(float v) { v = Math.Clamp(v, 0, 1); return v < .04045f ? v / 12.92f : MathF.Pow((v + .055f) / 1.055f, 2.4f); }
    static float Stored(float v) => 255 * Math.Clamp(v <= .0031308f ? 12.92f * v : 1.055f * MathF.Pow(v, 1 / 2.4f) - .055f, 0, 1);

    // What the shine adds for every direction a surface can face, as a picture of a ball: the
    // band of light on hair, gloss, and the bright edge. MToon adds it as light, so it is
    // measured as light.
    public int[] Shine(Surface part, Scene s) => Array.ConvertAll(Ball(part, s, ShineSize).Added, c =>
        255 << 24 | (int)MathF.Round(Stored(c.X)) << 16 | (int)MathF.Round(Stored(c.Y)) << 8 | (int)MathF.Round(Stored(c.Z)));

    // A material has one reflection picture for all its parts. Parts that would look wrong with
    // each other's, such as pale gloss on black leather, are kept apart.
    public List<List<Surface>> SplitByShine(List<Surface> parts, Scene s)
    {
        const float Visible = 32;   // of 255
        var groups = new List<(List<Surface> Parts, V[] Added)>();
        foreach (var part in parts.OrderByDescending(p => p.Vertices.Length))
        {
            var (under, added) = Ball(part, s, 16);
            int fits = groups.FindIndex(g => Enumerable.Range(0, under.Length).All(i =>
            {
                V mine = under[i] + added[i], theirs = under[i] + g.Added[i];
                return Math.Abs(Stored(mine.X) - Stored(theirs.X)) < Visible && Math.Abs(Stored(mine.Y) - Stored(theirs.Y)) < Visible && Math.Abs(Stored(mine.Z) - Stored(theirs.Z)) < Visible;
            }));
            if (fits >= 0) groups[fits].Parts.Add(part); else groups.Add(([part], added));
        }
        return groups.ConvertAll(g => g.Parts);
    }

    // The part as a ball seen from the front, in light: its colour without shine, and the shine.
    (V[] Under, V[] Added) Ball(Surface part, Scene s, int size)
    {
        int tint = s.Colors.TryGetValue(part.Name, out var hex) ? Convert.ToInt32(hex, 16) : part.Color;
        V albedo = AnimeShader.UnpackRgb(tint);
        if (part.Pixels is { Length: > 0 } pixels)
        {
            V sum = default; int count = 0;
            for (int i = 0; i < pixels.Length; i += 7)
                if (part.Alpha == "OPAQUE" || pixels[i] >>> 24 > 127) { sum += AnimeShader.UnpackRgb(pixels[i]); count++; }
            if (count > 0) albedo *= sum / count;
        }
        AnimeShader.PreparedMaterial shiny = AnimeShader.Prepare(part), matte = Matte(part);
        bool metal = Metal(part);
        // Near white, the colours reach their limit one after another, which would leave a tint in
        // the difference. Shine on white hair is white. Metal keeps the colour of its reflections.
        float neutral = metal ? 0 : AnimeShader.SmoothStep(.55f, .85f, .2126f * albedo.X + .7152f * albedo.Y + .0722f * albedo.Z);
        V[] below = new V[size * size], extra = new V[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float nx = (x + .5f) / size * 2 - 1, ny = 1 - (y + .5f) / size * 2, flatness = nx * nx + ny * ny;
                // Beyond the ball's edge the picture repeats the edge, so nothing dark creeps in.
                if (flatness > .998f) { float k = MathF.Sqrt(.998f / flatness); nx *= k; ny *= k; flatness = .998f; }
                V n = new(nx, ny, MathF.Sqrt(1 - flatness));
                V with = AnimeShader.ShadeColor(look, albedo, n, V.UnitZ, default, shiny, light, full, out _);
                V without = AnimeShader.ShadeColor(look, albedo, metal ? Floor : n, metal ? Floor : V.UnitZ, default, matte, light, flat, out _);
                V under = new(Light(without.X), Light(without.Y), Light(without.Z));
                V added = V.Max(V.Zero, new V(Light(with.X), Light(with.Y), Light(with.Z)) - under);
                below[y * size + x] = under;
                extra[y * size + x] = V.Lerp(added, new((added.X + added.Y + added.Z) / 3), neutral);
            }
        return (below, extra);
    }

    // Where MToon goes from shade to light, and how sharply, as _ShadeShift and _ShadeToony.
    // MToon's step runs from Shift to Shift + (1 - Toony) * (1 - Shift); ours is in AnimeShader.
    public (float Shift, float Toony) Step(bool skin, bool hair)
    {
        float lean = skin ? .036f : hair ? .04f : 0;
        var (from, to) = look == RenderLook.Soft ? (-.52f - .05f * (skin ? 1 : 0), .56f - .05f * (skin ? 1 : 0))
            : skin ? (-.02f - lean, .085f - lean) : (-.025f - lean, .045f - lean);
        return (from, 1 - (to - from) / (1 - from));
    }
}
