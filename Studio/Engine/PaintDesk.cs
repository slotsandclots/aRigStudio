namespace Studio;

// Everything that can be done to painted layers apart from the brush itself. The paint panel and the
// "layer" instructions both work through this, so a click and an instruction give the same result.
static class PaintDesk
{
    internal static InvalidOperationException Problem(string message) => new(message);

    // Paint is part of the project file and of every undo step, and is unpacked in memory, so it has a limit.
    // With "before" it looks at an edit that was made: one that leaves less paint than there was is always fine,
    // which is how a project gets back under the limit.
    public static void NeedRoom(Scene scene, (long Size, long Pixels)? before = null)
    {
        long size = scene.PaintSize(), pixels = scene.PaintPixels();
        const string help = " Merge or delete some layers, or lower the detail of a surface.";
        if (size > Scene.MostPaint && !(size <= before?.Size))
            throw Problem($"The painted layers {(before == null ? "take" : "would take")} up {size * .75 / 1e6:0} MB, and a project can hold {Scene.MostPaint * .75 / 1e6:0} MB.{help}");
        if (pixels > Scene.MostPixels && !(pixels <= before?.Pixels))
            throw Problem($"The painted layers {(before == null ? "need" : "would need")} {pixels * 4 / 1e9:0.0} GB of memory while they are open, and a project can use {Scene.MostPixels * 4 / 1e9:0.0} GB.{help}");
    }
    public static (long Size, long Pixels) Room(Scene scene) => (scene.PaintSize(), scene.PaintPixels());

    public static Surface Part(Rig rig, string surface) => rig.Parts.Find(p => p.Name == surface) ?? throw Problem($"This character has no surface called \"{surface}\".");

    // The paint on a surface, ready to work on. Explains itself when the paint cannot be shown.
    public static (SurfacePaint Paint, PaintState State) Ready(Scene scene, Rig rig, string surface)
    {
        var paint = scene.PaintOn(surface) ?? throw Problem($"\"{surface}\" has no layers yet. Add one first.");
        if (rig.PaintOf(surface) is not { } state) { rig.Update(scene); state = rig.PaintOf(surface)!; }
        return (paint, state ?? throw Problem(rig.PaintProblems.GetValueOrDefault(surface) ?? $"\"{surface}\" cannot be painted."));
    }

    // The line of sight through a spot in the view.
    public static (V From, V Along) Ray(float spin, float tilt, V center, float unit, int w, int h, RenderSettings? look, float x, float y)
    {
        var turn = M.Transpose(Painter.Camera(spin, tilt)); V near = V.TransformNormal(V.UnitZ, turn);
        V at = center + V.TransformNormal(new V(x - w * .5f, h * .5f - y, 0) / unit, turn);
        if (look?.Camera != CameraMode.Perspective) return (at + near * 50, -near);
        V eye = center + near * (h * .5f / MathF.Max(1e-4f, unit * MathF.Tan(Math.Clamp(look.Fov, 6f, 95f) * MathF.PI / 360)));
        return (eye, V.Normalize(at - eye));
    }

    // The colour of any surface along a line of sight, painted or not. Null when it misses.
    public static int? ColourAt(Scene scene, Rig rig, string surface, V from, V along)
    {
        var part = Part(rig, surface);
        if (rig.PaintOf(surface) is { } state)
        {
            state.Map.Pose();
            if (state.Map.Look(from, along) is not { } on) return null;
            var spot = state.Map.Flat(on);
            return state.Shown[Math.Clamp((int)spot.Y, 0, state.H - 1) * state.W + Math.Clamp((int)spot.X, 0, state.W - 1)] & 0xffffff;
        }
        int tint = rig.TintOf(scene, part);
        if (part.Pixels == null || part.Uv.Length != part.Vertices.Length) return tint;
        var map = new PaintMap(part, 16, 16);
        return map.Look(from, along) is { } hit ? PaintMix.Times(AnimeShader.SampleNearest(part, Wrap(map.Flat(hit) / 16)), tint) & 0xffffff : null;
        static Vector2 Wrap(Vector2 v) => new(v.X - MathF.Floor(v.X), v.Y - MathF.Floor(v.Y));
    }

    static SurfacePaint Start(Rig rig, string surface)
    {
        var part = Part(rig, surface); var made = rig.AsMade(part);
        if (part.Indices.Length < 3) throw Problem($"\"{surface}\" has no triangles to paint on.");
        var look = PaintUnwrap.Look(made);
        var paint = new SurfacePaint { Surface = surface };
        bool plain = made.Pixels == null;
        // Drawn strands share one picture on purpose: paint on it shows on every strand and stays when strands change.
        if (look.Poor || !DrawnHairBuilder.Owns(surface) && (look.Repeats || plain && look.Shared > .03f))
        {
            int size = plain ? PaintUnwrap.SizeFor(made) : Math.Max(1024, PaintUnwrap.SizeFor(made));
            if (PaintUnwrap.Build(made, size) is { } layout) { paint.Unwrap = layout.Pack(); paint.W = paint.H = size; return paint; }
            if (look.Missing) throw Problem($"\"{surface}\" has no flat layout, and its face shapes stop it from being laid out here, so it cannot be painted.");
        }
        if (plain) { paint.W = paint.H = PaintUnwrap.SizeFor(made); return paint; }
        (paint.W, paint.H) = (made.W, made.H);
        // Small pictures are doubled, or a brush would paint in blocks.
        while (Math.Max(paint.W, paint.H) < 1024 || Math.Min(paint.W, paint.H) < SurfacePaint.Smallest) { paint.W *= 2; paint.H *= 2; }
        return paint;
    }

    public static PaintLayer Add(Scene scene, Rig rig, string surface, string name, PaintLayer? above = null)
    {
        name = Name(name);
        var paint = scene.PaintOn(surface);
        if (paint == null)
        {
            if ((scene.Painted?.Count ?? 0) >= SurfacePaint.Most) throw Problem($"A project can paint at most {SurfacePaint.Most} surfaces.");
            paint = Start(rig, surface);
            (scene.Painted ??= []).Add(paint);
        }
        NeedPlace(paint);
        var layer = new PaintLayer { Name = Fresh(paint, name) };
        int at = above == null ? -1 : paint.Layers.IndexOf(above);
        paint.Layers.Insert(at < 0 ? paint.Layers.Count : at + 1, layer);
        return layer;
    }
    static void NeedPlace(SurfacePaint paint)
    {
        if (paint.Layers.Count >= SurfacePaint.MostLayers) throw Problem($"\"{paint.Surface}\" already has {SurfacePaint.MostLayers} layers, which is the most it can have. Merge some first.");
    }
    public static string Name(string name)
    {
        name = name.Trim();
        if (name.Length is 0 or > 80) throw Problem("Give the layer a name of at most 80 letters.");
        return name;
    }
    // Layers are picked by name in instructions, so two on one surface never share one.
    static string Fresh(SurfacePaint paint, string name)
    {
        bool Taken(string n) => paint.Layers.Any(l => Session.Same(l.Name, n));
        if (!Taken(name)) return name;
        for (int i = 2; ; i++) if (!Taken(name + " " + i)) return name + " " + i;
    }
    public static void Rename(SurfacePaint paint, PaintLayer layer, string name)
    {
        name = Name(name);
        if (paint.Layers.Any(l => l != layer && Session.Same(l.Name, name))) throw Problem($"\"{paint.Surface}\" already has a layer called \"{name}\".");
        layer.Name = name;
    }
    public static void Delete(Scene scene, SurfacePaint paint, PaintLayer layer)
    {
        paint.Layers.Remove(layer);
        if (paint.Layers.Count == 0) scene.Painted!.Remove(paint);
        if (scene.Painted!.Count == 0) scene.Painted = null;
    }
    public static void Clear(Scene scene, SurfacePaint paint) { foreach (var l in paint.Layers.ToArray()) Delete(scene, paint, l); }
    public static bool Move(SurfacePaint paint, PaintLayer layer, int by)
    {
        int from = paint.Layers.IndexOf(layer), to = Math.Clamp(from + by, 0, paint.Layers.Count - 1);
        if (to == from) return false;
        paint.Layers.RemoveAt(from); paint.Layers.Insert(to, layer);
        return true;
    }
    public static PaintLayer Duplicate(SurfacePaint paint, PaintLayer layer)
    {
        NeedPlace(paint);
        var copy = layer.Copy(); copy.Name = Fresh(paint, layer.Name + " copy");
        paint.Layers.Insert(paint.Layers.IndexOf(layer) + 1, copy);
        return copy;
    }
    public static PaintLayer Below(SurfacePaint paint, PaintLayer layer)
    {
        int at = paint.Layers.IndexOf(layer);
        if (at < 1) throw Problem($"\"{layer.Name}\" is the bottom layer, so there is nothing below it to merge with.");
        return paint.Layers[at - 1];
    }
    // The lower layer keeps its blend. The merge is exact when the lower one is a normal layer and the
    // upper one is normal too, or lies fully on it: a multiply over bare surface cannot be kept in one normal layer.
    public static PaintLayer MergeDown(SurfacePaint paint, PaintLayer layer)
    {
        var below = Below(paint, layer);
        if (!layer.Visible || !below.Visible) throw Problem("Show both layers before merging them.");
        if (below.Clip && !layer.Clip) throw Problem($"\"{below.Name}\" is clipped, so merging would hide the parts of \"{layer.Name}\" outside it. Turn off its clipping first, or clip \"{layer.Name}\" too.");
        int over = paint.Layers.IndexOf(layer) + 1;
        if (!layer.Clip && over < paint.Layers.Count && paint.Layers[over] is { Clip: true } held)
            throw Problem($"\"{held.Name}\" is clipped to \"{layer.Name}\", so merging would show more of it. Merge \"{held.Name}\" down first, or turn off its clipping.");
        var low = below.Pixels(paint.W, paint.H); var high = layer.Pixels(paint.W, paint.H);
        var under = low == null ? new int[paint.W * paint.H] : low;
        if (low != null && below.Opacity < 1) { under = new int[low.Length]; for (int i = 0; i < low.Length; i++) under[i] = (int)((low[i] >>> 24) * below.Opacity + .5f) << 24 | low[i] & 0xffffff; }
        // Two layers clipped to the same one stay clipped to it together.
        var sheet = new PaintMix.Sheet(high, layer.Opacity, Array.IndexOf(PaintLayer.Blends, layer.Blend), layer.Clip && !below.Clip);
        below.Set(PaintMix.All(under, [sheet], paint.W, paint.H, false), paint.W, paint.H);
        below.Opacity = 1;
        paint.Layers.Remove(layer);
        return below;
    }

    static void NeedOpen(PaintLayer layer) { if (layer.Lock && layer.Version == 0) throw Problem($"\"{layer.Name}\" is empty and its clear parts are locked, so nothing can be painted on it. Unlock it first."); }

    // Colours the whole layer, or one flat piece of the surface when a place on it is given.
    public static void Fill(SurfacePaint paint, PaintState state, PaintLayer layer, int rgb, float opacity, PaintHit? on = null)
    {
        NeedOpen(layer);
        int piece = on is { } hit ? state.Map.Island[hit.Triangle] : 0;
        var owner = state.Map.Owner; var island = state.Map.Island;
        Every(paint, layer, i => on == null || owner[i] != 0 && island[Math.Abs(owner[i]) - 1] == piece ? opacity : 0, _ => rgb);
    }
    static void Every(SurfacePaint paint, PaintLayer layer, Func<int, float> amount, Func<int, int> rgb)
    {
        var old = layer.Pixels(paint.W, paint.H); var next = new int[paint.W * paint.H]; bool locked = layer.Lock;
        Parallel.For(0, paint.H, y => { for (int i = y * paint.W; i < (y + 1) * paint.W; i++) next[i] = PaintMix.Over(old == null ? 0 : old[i], rgb(i), amount(i), locked); });
        layer.Set(next, paint.W, paint.H);
    }

    // The height range of a surface, standing in its unposed shape.
    public static (float Low, float High) Heights(Surface part) => (part.Original.Min(v => v.Y), part.Original.Max(v => v.Y));

    // A blend from one colour to another by height on the unposed character: hair tips, a skirt that fades to
    // another colour, blushing knees. Either end can be clear.
    public static void Gradient(SurfacePaint paint, PaintState state, PaintLayer layer, int? top, int? bottom, float high, float low, float opacity)
    {
        NeedOpen(layer);
        if (top == null && bottom == null) throw Problem("Give the gradient at least one colour.");
        if (!(high > low)) throw Problem("The top of the gradient must be higher than its bottom.");
        Rest(paint, state, layer, (_, p) =>
        {
            float t = AnimeShader.SmoothStep(low, high, p.Y);
            int rgb = top is { } a && bottom is { } b ? RecipeColor.Lerp(b, a, t) : (top ?? bottom)!.Value;
            return (rgb, opacity * (top == null ? 1 - t : bottom == null ? t : 1));
        });
    }

    public static readonly string[] Patterns = ["stripes", "bars", "checks", "dots"];
    // A repeating pattern in real size, wrapped round each piece of the surface like cloth: stripes run
    // around it, bars up and down.
    public static void Pattern(SurfacePaint paint, PaintState state, PaintLayer layer, string kind, int rgb, float size, float opacity)
    {
        NeedOpen(layer);
        if (!Patterns.Contains(kind)) throw Problem($"There is no pattern called \"{kind}\". Patterns: {string.Join(", ", Patterns)}.");
        if (size is < .003f or > 1) throw Problem("The pattern size goes from 0.003 to 1 metre.");
        var map = state.Map; var part = state.Part;
        // Each separate piece gets its own axis, or the two socks would share one that lies between the legs.
        var sum = new Dictionary<int, (V At, float Area)>(); var round = new Dictionary<int, (float Reach, float Area)>();
        void Each(Action<int, V, float> use)
        {
            for (int t = 0; t < map.Count; t++) { var (a, b, c) = map.AtRest(t); use(map.Body[t], (a + b + c) / 3, V.Cross(b - a, c - a).Length()); }
        }
        Each((body, m, area) => { var s = sum.GetValueOrDefault(body); sum[body] = (s.At + m * area, s.Area + area); });
        V Middle(int body) => sum[body].Area > 0 ? sum[body].At / sum[body].Area : default;
        Each((body, m, area) => { var s = round.GetValueOrDefault(body); V d = m - Middle(body); round[body] = (s.Reach + MathF.Sqrt(d.X * d.X + d.Z * d.Z) * area, s.Area + area); });
        // A whole number of repeats goes round, so the pattern meets itself at the back.
        var turns = sum.Keys.ToDictionary(b => b, b => MathF.Max(1, MathF.Round(round[b].Reach / MathF.Max(1e-9f, round[b].Area) * MathF.Tau / size)));
        var middles = sum.Keys.ToDictionary(b => b, Middle);
        Rest(paint, state, layer, (t, p) =>
        {
            int body = map.Body[t]; V d = p - middles[body];
            float u = MathF.Atan2(d.X, d.Z) / MathF.Tau * turns[body], v = p.Y / size;
            float soft = MathF.Max(.02f, 1 / MathF.Max(1, map.Fineness(t) * size));
            float Band(float x) { float f = MathF.Abs(x - MathF.Floor(x) - .5f) * 2; return AnimeShader.SmoothStep(.5f - soft, .5f + soft, f); }
            float on = kind switch
            {
                "stripes" => Band(v),
                "bars" => Band(u),
                "checks" => Band(u) * Band(v) + (1 - Band(u)) * (1 - Band(v)),
                _ => Dot(u, v, soft)
            };
            return (rgb, on * opacity);
        });
        static float Dot(float u, float v, float soft)
        {
            float row = MathF.Floor(v); if (((int)row & 1) != 0) u += .5f;
            float du = u - MathF.Floor(u) - .5f, dv = v - row - .5f;
            return 1 - AnimeShader.SmoothStep(.27f - soft, .27f + soft, MathF.Sqrt(du * du + dv * dv));
        }
    }

    static void Rest(SurfacePaint paint, PaintState state, PaintLayer layer, Func<int, V, (int Rgb, float Amount)> colour)
    {
        var old = layer.Pixels(paint.W, paint.H); var next = old == null ? new int[paint.W * paint.H] : (int[])old.Clone();
        var map = state.Map;
        Parallel.For(0, map.Count, t =>
        {
            var (a, b, c) = map.AtRest(t);
            map.Pixels(t, PaintMap.Pad, (i, wa, wb, wc) =>
            {
                // Neighbours share the pixels on their edge. Always the same one gets to colour it.
                if (Math.Abs(map.Owner[i]) != t + 1) return;
                var (rgb, amount) = colour(t, a * wa + b * wb + c * wc);
                next[i] = PaintMix.Over(old == null ? 0 : old[i], rgb, amount, layer.Lock);
            });
        });
        layer.Set(next, paint.W, paint.H);
    }

    // Lays a picture on the surface like a sticker. It follows the body round, so a tattoo can go right
    // around an arm. Width is in metres and turn in degrees, clockwise.
    public static int Decal(SurfacePaint paint, PaintState state, PaintLayer layer, PaintHit hit, int[] picture, int w, int h, float width, float turn, float opacity, bool mirror)
    {
        NeedOpen(layer);
        if (!(width is >= .002f and <= 3)) throw Problem("The picture's width goes from 0.002 to 3 metres.");
        state.Map.Pose();
        var old = layer.Pixels(paint.W, paint.H); var next = old == null ? new int[paint.W * paint.H] : (int[])old.Clone();
        int painted = One(hit, false);
        if (mirror && state.Map.Opposite(hit, MathF.Max(.02f, width / 2)) is { } other) painted += One(other, true);
        if (painted == 0) throw Problem("The picture did not reach any pixels there. Try a larger size.");
        layer.Set(next, paint.W, paint.H);
        return painted;

        int One(PaintHit on, bool flip)
        {
            float height = width * h / w, reach = MathF.Sqrt(width * width + height * height) / 2;
            // Upright on the body as seen from outside.
            V up = MathF.Abs(on.Normal.Y) > .95f ? new(0, 0, -on.Normal.Y) : V.UnitY;
            V across = V.Normalize(V.Cross(up, on.Normal));
            V along = V.Cross(on.Normal, across);
            var (sin, cos) = MathF.SinCos((flip ? -turn : turn) * MathF.PI / 180);
            across = across * cos - along * sin;
            along = V.Cross(on.Normal, across);
            // Large pictures are halved to about the fineness of the surface, or thin lines would break up.
            var small = picture; int sw = w, sh = h; float fine = state.Map.Fineness(on.Triangle) * width;
            while (sw > fine * 1.5f && sw > 8 && sh > 8) { small = PaintMix.Resize(small, sw, sh, sw / 2, sh / 2); sw /= 2; sh /= 2; }
            var map = new Surface { Pixels = small, W = sw, H = sh, LinearClamp = true };
            var flat = state.Map.Unroll(on, across, reach * 1.1f);
            int count = 0;
            var near = state.Map.Under(on, reach).ToHashSet();
            for (int t = 0; t < state.Map.Count; t++)
            {
                var (a, b, c) = state.Map.Corners(t); Vector2 fa, fb, fc;
                if (state.Map.Body[t] == state.Map.Body[on.Triangle])
                {
                    if (!flat.TryGetValue(state.Map.Welded(t, 0), out fa) || !flat.TryGetValue(state.Map.Welded(t, 1), out fb) || !flat.TryGetValue(state.Map.Welded(t, 2), out fc)) continue;
                    // On the far side the two ways round meet and the sticker would be torn across one triangle.
                    float longest = MathF.Max(V.Distance(a, b), MathF.Max(V.Distance(b, c), V.Distance(c, a))) * 2 + 1e-5f;
                    if (Vector2.Distance(fa, fb) > longest || Vector2.Distance(fb, fc) > longest || Vector2.Distance(fc, fa) > longest) continue;
                }
                else if (near.Contains(t))
                {
                    Vector2 Press(V p) => new(V.Dot(p - on.Point, across), V.Dot(p - on.Point, along));
                    (fa, fb, fc) = (Press(a), Press(b), Press(c));
                }
                else continue;
                var low = Vector2.Min(fa, Vector2.Min(fb, fc)); var high = Vector2.Max(fa, Vector2.Max(fb, fc));
                if (low.X > width / 2 || high.X < -width / 2 || low.Y > height / 2 || high.Y < -height / 2) continue;
                state.Map.Pixels(t, PaintMap.Pad, (i, wa, wb, wc) =>
                {
                    var at = fa * wa + fb * wb + fc * wc;
                    float u = at.X / width + .5f, v = .5f - at.Y / height;
                    if (flip) u = 1 - u;
                    if (u < 0 || v < 0 || u > 1 || v > 1) return;
                    int colour = AnimeShader.SampleBilinearAlphaAware(map, new(u, v));
                    if (colour >>> 24 == 0) return;
                    next[i] = PaintMix.Over(old == null ? 0 : old[i], colour, (colour >>> 24) / 255f * opacity, layer.Lock);
                    count++;
                });
            }
            return count;
        }
    }

    // A picture of the whole flat layout, painted in another program.
    public static void Import(SurfacePaint paint, PaintLayer layer, int[] picture, int w, int h) =>
        layer.Set(w == paint.W && h == paint.H ? (int[])picture.Clone() : PaintMix.Resize(picture, w, h, paint.W, paint.H), paint.W, paint.H);

    // The flat layout as lines, to paint over in another program: every triangle faint, the edges of the pieces strong.
    public static int[] Guide(PaintState state, bool shade = true)
    {
        int w = state.W, h = state.H; var part = state.Part; var map = state.Map; var lines = new int[w * h];
        if (shade) for (int i = 0; i < lines.Length; i++) if (map.Owner[i] > 0) lines[i] = 0x30808898;
        var shared = new Dictionary<(int, int, int, int), int>();
        (int, int, int, int) Key(Vector2 a, Vector2 b)
        {
            int ax = (int)(a.X * 4), ay = (int)(a.Y * 4), bx = (int)(b.X * 4), by = (int)(b.Y * 4);
            return ax < bx || ax == bx && ay <= by ? (ax, ay, bx, by) : (bx, by, ax, ay);
        }
        Vector2 At(int corner) => part.Uv[part.Indices[corner]] * new Vector2(w, h);
        for (int t = 0; t < map.Count; t++) for (int k = 0; k < 3; k++) { var key = Key(At(t * 3 + k), At(t * 3 + (k + 1) % 3)); shared[key] = shared.GetValueOrDefault(key) + 1; }
        foreach (bool border in new[] { false, true })
            foreach (var ((ax, ay, bx, by), count) in shared)
            {
                if ((count == 1) != border) continue;
                Vector2 a = new(ax / 4f, ay / 4f), b = new(bx / 4f, by / 4f);
                int steps = Math.Min(8000, (int)MathF.Max(MathF.Abs(a.X - b.X), MathF.Abs(a.Y - b.Y)) + 1);
                for (int i = 0; i <= steps; i++)
                {
                    var p = Vector2.Lerp(a, b, (float)i / steps); int x = (int)p.X, y = (int)p.Y;
                    if ((uint)x < (uint)w && (uint)y < (uint)h) lines[y * w + x] = border ? unchecked((int)0xffffffff) : 0x60d0d8e8;
                }
            }
        return lines;
    }

    // Changes how many pixels the surface has. The longer side gets the size asked for.
    public static void Detail(SurfacePaint paint, int size)
    {
        if (size is < 256 or > 2048 || (size & size - 1) != 0) throw Problem("The detail can be 256, 512, 1024 or 2048 pixels.");
        float scale = (float)size / Math.Max(paint.W, paint.H);
        int w = Math.Max(SurfacePaint.Smallest, (int)MathF.Round(paint.W * scale)), h = Math.Max(SurfacePaint.Smallest, (int)MathF.Round(paint.H * scale));
        foreach (var l in paint.Layers) if (l.Pixels(paint.W, paint.H) is { } old) l.Set(PaintMix.Resize(old, paint.W, paint.H, w, h), w, h);
        paint.W = w; paint.H = h;
    }

    // Gives every place on the surface pixels of its own, or goes back to the layout it was made with.
    // Paint that is already there is carried over.
    public static void Unwrap(Scene scene, Rig rig, SurfacePaint paint, bool own)
    {
        var (_, state) = Ready(scene, rig, paint.Surface);
        if (own == (paint.Unwrap != null)) throw Problem(own ? $"\"{paint.Surface}\" already has a layout of its own, where nothing repeats." : $"\"{paint.Surface}\" already uses the layout it was made with.");
        var made = state.Made; int size = Math.Max(1024, PaintUnwrap.SizeFor(made)), w = size, h = size;
        PaintUnwrap? layout = null;
        if (own) layout = PaintUnwrap.Build(made, size) ?? throw Problem($"The face shapes of \"{paint.Surface}\" stop it from being laid out again.");
        else
        {
            if (made.Uv.Length != made.Vertices.Length) throw Problem($"\"{paint.Surface}\" was made without a flat layout, so there is none to go back to.");
            if (made.Pixels != null) { (w, h) = (made.W, made.H); while (Math.Max(w, h) < 1024) { w *= 2; h *= 2; } }
        }
        string? packed = layout?.Pack(); if (packed != null) layout = PaintUnwrap.Unpack(packed);
        var target = new Surface { Uv = layout?.Uv ?? made.Uv, Indices = layout?.Indices ?? made.Indices, Original = More(made.Original), World = More(made.Original), Directions = More(made.OriginalNormals) };
        V[] More(V[] from) => layout == null ? from : [.. from, .. layout.Extra.Select(i => from[i])];
        var map = new PaintMap(target, w, h);
        foreach (var l in paint.Layers)
        {
            if (l.Pixels(paint.W, paint.H) is not { } old) continue;
            var next = new int[w * h];
            map.BakePaint(next, new Surface { Uv = state.Part.Uv, Indices = state.Part.Indices, Pixels = old, W = paint.W, H = paint.H, Alpha = "BLEND" });
            l.Set(next, w, h);
        }
        paint.W = w; paint.H = h; paint.Unwrap = packed;
    }

    // Puts a saved set of layers on a surface, above the layers it has. The same flat layout is needed for the
    // paint to land in the right places, so a surface that was laid out again must have the same shape.
    public static List<PaintLayer> Load(Scene scene, Rig rig, string surface, SurfacePaint saved)
    {
        var made = rig.AsMade(Part(rig, surface));
        var paint = scene.PaintOn(surface);
        if (saved.Unwrap != null && !saved.Layout()!.Fits(made))
            throw Problem($"These layers were painted on a \"{saved.Surface}\" with another shape, so they do not fit this \"{surface}\".");
        if (saved.Unwrap == null && made.Uv.Length != made.Vertices.Length)
            throw Problem($"These layers need a surface with a ready-made flat layout, and \"{surface}\" has none.");
        if (paint != null && paint.Unwrap != saved.Unwrap)
            throw Problem($"\"{surface}\" already has layers on another flat layout. Clear them first.");
        if ((paint?.Layers.Count ?? 0) + saved.Layers.Count > SurfacePaint.MostLayers) throw Problem($"That would be more than {SurfacePaint.MostLayers} layers.");
        if (paint == null)
        {
            if ((scene.Painted?.Count ?? 0) >= SurfacePaint.Most) throw Problem($"A project can paint at most {SurfacePaint.Most} surfaces.");
            paint = new() { Surface = surface, W = saved.W, H = saved.H, Unwrap = saved.Unwrap };
            (scene.Painted ??= []).Add(paint);
        }
        var added = new List<PaintLayer>();
        foreach (var from in saved.Layers)
        {
            var layer = from.Copy(); layer.Name = Fresh(paint, from.Name);
            if ((saved.W, saved.H) != (paint.W, paint.H) && from.Pixels(saved.W, saved.H) is { } old) layer.Set(PaintMix.Resize(old, saved.W, saved.H, paint.W, paint.H), paint.W, paint.H);
            paint.Layers.Add(layer); added.Add(layer);
        }
        return added;
    }
}
