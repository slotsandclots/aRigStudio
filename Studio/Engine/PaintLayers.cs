using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace Studio;

// Painted layers on the character's own surfaces (skin, face, eyes, hair, clothes).
// The scene keeps the layers, the rig keeps the finished picture: before every pose the rig lays the
// visible layers over the surface's own picture and shows the result, so the view, every export and
// every material merge get the paint without knowing about it. The surface's own picture is never
// changed and comes back when the layers go.
public sealed partial class Scene
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<SurfacePaint>? Painted { get; set; }

    // While a file is being written: tints already mixed into a painted picture, so that no
    // exporter mixes them in again.
    [JsonIgnore] internal Dictionary<string, string>? MixedTints;

    partial void UsesPaintLayers(ref bool used)
    {
        if (Painted is { Count: 0 }) Painted = null;
        used |= Painted != null;
    }

    // Text characters of stored pictures. Every undo step holds a copy of the project, so this
    // stays well under what the undo history may use. Opening allows more than painting does, so
    // work that has grown a little past the limit can still be saved and opened.
    public const long MostPaint = 24_000_000, MostPaintToOpen = 96_000_000;
    // Pictures are unpacked while a project is open, however small they are in the file. This is a little over
    // 100 layers of 2048 pixels on each side, or 1.7 GB.
    public const long MostPixels = 450_000_000, MostPixelsToOpen = 600_000_000;
    internal long PaintPixels() => Painted?.Sum(p => (long)p.W * p.H * p.Layers.Count(l => l.Holds)) ?? 0;
    internal long PaintSize() => Painted?.Sum(p => p.Layers.Sum(l => (long)(l.Png?.Length ?? 0))) ?? 0;

    partial void CheckPaintLayers()
    {
        if (Painted == null) return;
        static InvalidDataException Bad(string why) => new("Painted layers: " + why);
        if (Format < CreatorFormat) throw Bad("this project says it is older than painted layers.");
        if (Painted.Count > SurfacePaint.Most) throw Bad($"a project can paint at most {SurfacePaint.Most} surfaces.");
        if (Painted.Any(p => p == null)) throw Bad("a surface is empty.");
        if (Painted.GroupBy(p => p.Surface).Any(g => g.Count() > 1)) throw Bad("a surface is listed twice.");
        // Before anything is unpacked. A project changed in memory only counts what it holds.
        if (Painted.Sum(p => (long)Math.Max(0, p.W) * Math.Max(0, p.H) * (p.Layers?.Count(l => l?.Holds == true) ?? 0)) > MostPixelsToOpen) throw Bad("there are more layers than fit in memory.");
        foreach (var p in Painted) p.Check();
        if (PaintSize() > MostPaintToOpen) throw Bad("the pictures are too large to open.");
    }

    public SurfacePaint? PaintOn(string surface) => Painted?.Find(p => p.Surface == surface);
}

// The layers on one surface, from the bottom up.
public sealed class SurfacePaint
{
    public const int Most = 64, MostLayers = 32, Smallest = 16, Largest = 4096;
    public string Surface { get; set; } = "";
    // Size in pixels of the picture and of every layer. It can be finer than the surface's own picture.
    public int W { get; set; }
    public int H { get; set; }
    // Set when the surface was laid out flat again for painting (see PaintUnwrap.cs).
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Unwrap { get; set; }
    public List<PaintLayer> Layers { get; set; } = [];

    PaintUnwrap? layout; string? layoutFrom;
    internal PaintUnwrap? Layout()
    {
        if (Unwrap == null) return null;
        if (!ReferenceEquals(layoutFrom, Unwrap)) { layout = PaintUnwrap.Unpack(Unwrap); layoutFrom = Unwrap; }
        return layout;
    }

    internal void Check()
    {
        InvalidDataException Bad(string why) => new($"Painted layers on \"{Surface}\": {why}");
        if (string.IsNullOrWhiteSpace(Surface) || Surface.Length > 200) throw new InvalidDataException("Painted layers: a surface has no usable name.");
        if (W < Smallest || H < Smallest || W > Largest || H > Largest) throw Bad($"the picture must be {Smallest} to {Largest} pixels on each side.");
        if (Layers == null || Layers.Count is 0 or > MostLayers || Layers.Any(l => l == null)) throw Bad($"there must be 1 to {MostLayers} layers.");
        if (Layers.GroupBy(l => l.Id).Any(g => g.Count() > 1)) throw Bad("two layers have the same id.");
        foreach (var l in Layers) l.Check(this, Bad);
        if (Unwrap == null) return;
        try { Layout(); }
        catch (Exception e) when (e is FormatException or InvalidDataException or IOException or ArgumentException) { throw Bad("the flat layout is damaged."); }
    }

    // The same layers, sharing the pictures: they are never changed in place.
    public SurfacePaint Copy() => new() { Surface = Surface, W = W, H = H, Unwrap = Unwrap, Layers = Layers.Select(l => l.Copy(true)).ToList() };

    // A small file with one surface's layers, for using them on another character.
    public string Pack() => JsonSerializer.Serialize(new PaintFile { Paint = this }, Scene.Options);
    public static SurfacePaint Read(string text)
    {
        if (text.Length > Scene.MostPaintToOpen) throw new InvalidDataException("This paint file is too large.");
        PaintFile? file;
        try { file = JsonSerializer.Deserialize<PaintFile>(text, Scene.Options); }
        catch (JsonException) { throw new InvalidDataException("This is not an aRigStudio paint file."); }
        if (file?.Kind != PaintFile.Name || file.Paint == null) throw new InvalidDataException("This is not an aRigStudio paint file.");
        if (file.Version != 1) throw new InvalidDataException("This paint file was made by a newer aRigStudio.");
        if ((long)Math.Max(0, file.Paint.W) * Math.Max(0, file.Paint.H) * (file.Paint.Layers?.Count(l => l?.Holds == true) ?? 0) > Scene.MostPixels) throw new InvalidDataException("This paint file has more layers than fit in memory.");
        file.Paint.Check();
        return file.Paint;
    }
    sealed class PaintFile
    {
        public const string Name = "aRigStudio paint";
        public string Kind { get; set; } = Name;
        public int Version { get; set; } = 1;
        public SurfacePaint? Paint { get; set; }
    }
}

// One layer. Its picture is as large as the surface's while the program runs, and a PNG cut down to
// the painted part in the project. A picture is never changed once it is on a layer: a stroke works
// on its own copy and hands that over, so undo copies, exports and the PNG writer can all share it.
public sealed class PaintLayer
{
    public static readonly string[] Blends = ["normal", "multiply", "screen", "overlay", "add"];
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string Name { get; set; } = "Layer";
    public bool Visible { get; set; } = true;
    public float Opacity { get; set; } = 1;
    public string Blend { get; set; } = "normal";
    // Keeps what is see-through see-through: painting only recolours what is already there.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Lock { get; set; }
    // Shows only where the layer below has paint. The bottom layer is held inside the surface's own picture.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Clip { get; set; }
    // The corner and the PNG of the painted part. Null while nothing is painted.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int X { get => Stored.X; set { stored = Stored with { X = value }; } }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Y { get => Stored.Y; set { stored = Stored with { Y = value }; } }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Png { get => Stored.Png; set { stored = Stored with { Png = value }; } }

    internal readonly record struct Cut(int X, int Y, string? Png);
    Cut stored;
    Task<Cut>? writing;
    int[]? pixels;
    long version;
    Cut Stored
    {
        get
        {
            if (writing != null)
            {
                stored = writing.GetAwaiter().GetResult(); writing = null;
                Remember(Key(stored), version, pixels);
            }
            return stored;
        }
    }

    // Pictures seen lately, by content. Undo reads the whole project back from text; this recognises
    // the layers that did not change, so they are neither unpacked nor laid out again.
    static readonly Dictionary<string, (long Version, WeakReference<int[]?> Pixels)> seen = [];
    static long last;
    static string Key(Cut c) => c.X + "," + c.Y + "," + Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(c.Png.AsSpan())));
    static void Remember(string key, long version, int[]? pixels)
    {
        lock (seen)
        {
            if (seen.Count > 2000) seen.Clear();
            seen[key] = (version, new(pixels));
        }
    }

    // A number that is the same for two layers exactly when their pictures are known to be the same. 0 is empty.
    internal long Version
    {
        get
        {
            if (version != 0 || stored.Png == null) return version;
            string key = Key(stored);
            lock (seen)
            {
                if (seen.TryGetValue(key, out var known)) { version = known.Version; if (pixels == null && known.Pixels.TryGetTarget(out var same)) pixels = same; }
                else version = ++last;
            }
            return version;
        }
    }

    // Whether there is a picture, without looking into it.
    internal bool Holds => pixels != null || writing != null || stored.Png != null;

    // The whole layer, or null when nothing is painted. Do not write to it.
    public int[]? Pixels(int w, int h)
    {
        if (Version == 0) return null;
        if (pixels != null && pixels.Length == w * h) return pixels;
        var (cut, cw, ch) = Studio.Png.Read(Convert.FromBase64String(stored.Png!));
        var full = new int[w * h];
        for (int y = 0; y < ch && y + stored.Y < h; y++)
            cut.AsSpan(y * cw, Math.Min(cw, w - stored.X)).CopyTo(full.AsSpan((y + stored.Y) * w + stored.X));
        pixels = full;
        Remember(Key(stored), version, pixels);
        return pixels;
    }

    // Hands over a finished picture. The PNG is written in the background, ready for the next save or undo step.
    internal void Set(int[]? full, int w, int h)
    {
        if (writing != null) _ = Stored;
        stored = default; pixels = full;
        if (full == null) { version = 0; return; }
        lock (seen) version = ++last;
        writing = Task.Run(() => Write(full, w, h));
    }

    static Cut Write(int[] full, int w, int h)
    {
        int left = w, right = -1, top = h, bottom = -1;
        for (int y = 0; y < h; y++)
        {
            var row = full.AsSpan(y * w, w);
            int first = 0;
            while (first < w && row[first] >>> 24 == 0) first++;
            if (first == w) continue;
            int final = w - 1;
            while (row[final] >>> 24 == 0) final--;
            left = Math.Min(left, first); right = Math.Max(right, final); top = Math.Min(top, y); bottom = y;
        }
        // One clear pixel keeps the layer known as painted (and its picture its own) after everything is rubbed out.
        if (right < 0) { left = top = 0; right = bottom = 0; }
        int cw = right - left + 1, ch = bottom - top + 1;
        var cut = new int[cw * ch];
        for (int y = 0; y < ch; y++)
        {
            var from = full.AsSpan((y + top) * w + left, cw);
            for (int x = 0; x < cw; x++) cut[y * cw + x] = from[x] >>> 24 == 0 ? 0 : from[x];
        }
        return new(left, top, Convert.ToBase64String(Studio.Png.Write(cut, cw, ch, true)));
    }

    internal void Check(SurfacePaint owner, Func<string, Exception> bad)
    {
        if (string.IsNullOrWhiteSpace(Id) || Id.Length > 64) throw bad("a layer has no usable id.");
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > 80) throw bad("a layer needs a name of at most 80 letters.");
        if (!(Opacity is >= 0 and <= 1)) throw bad($"the opacity of \"{Name}\" must be between 0 and 1.");
        if (!Blends.Contains(Blend)) throw bad($"\"{Name}\" uses an unknown blend \"{Blend}\".");
        // A picture made while the program runs needs no second look.
        if (pixels != null || writing != null || stored.Png == null) return;
        if (stored.Png.Length > Scene.MostPaintToOpen) throw bad($"the picture of \"{Name}\" is too large.");
        var head = new byte[33];
        if (stored.Png.Length < 44 || !Convert.TryFromBase64String(stored.Png[..44], head, out int got) || got < 24 || head[1] != 'P' || head[2] != 'N' || head[3] != 'G')
            throw bad($"the picture of \"{Name}\" is damaged.");
        long w = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(head.AsSpan(16)), h = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(head.AsSpan(20));
        if (X < 0 || Y < 0 || w < 1 || h < 1 || X + w > owner.W || Y + h > owner.H) throw bad($"the picture of \"{Name}\" does not fit its surface.");
        try { Pixels(owner.W, owner.H); }
        catch (Exception e) when (e is FormatException or InvalidDataException or IOException or OverflowException) { throw bad($"the picture of \"{Name}\" is damaged."); }
    }

    public PaintLayer Copy(bool sameId = false)
    {
        _ = Stored;
        return new()
        {
            Id = sameId ? Id : Guid.NewGuid().ToString("N")[..12], Name = Name, Visible = Visible, Opacity = Opacity, Blend = Blend, Lock = Lock, Clip = Clip,
            stored = stored, pixels = pixels, version = version
        };
    }
}

// Mixing layers. Colours mix as they are stored (the way painting programs do by default).
static class PaintMix
{
    internal readonly record struct Sheet(int[]? Pixels, float Opacity, int Blend, bool Clip);

    // The layers from the bottom up; a hidden or empty one still counts, because it may hold a clipped one above it.
    internal static Sheet[] Sheets(SurfacePaint paint, PaintLayer? working = null, int[]? work = null) =>
        paint.Layers.Select(l => new Sheet(l == working ? work : l.Pixels(paint.W, paint.H), l.Visible ? l.Opacity : 0, Array.IndexOf(PaintLayer.Blends, l.Blend), l.Clip)).ToArray();

    static float Blend(int mode, float under, float over) => mode switch
    {
        1 => under * over,
        2 => under + over - under * over,
        3 => under <= .5f ? 2 * under * over : 1 - 2 * (1 - under) * (1 - over),
        4 => MathF.Min(1, under + over),
        _ => over
    };

    // One pixel with every layer on it. A solid surface keeps its opacity whatever is painted.
    // A see-through one keeps it too where nothing is painted, and becomes as solid as the
    // paint where something is, so new lashes or lace can be painted on the clear parts.
    internal static int Pixel(int under, Sheet[] sheets, int at, bool solid)
    {
        const float unit = 1 / 255f;
        float r = 0, g = 0, b = 0, a = solid ? 1 : (under >>> 24) * unit, held = a;
        bool any = false;
        foreach (ref readonly var s in sheets.AsSpan())
        {
            int c = s.Pixels == null ? 0 : s.Pixels[at];
            float o = (c >>> 24) * unit * s.Opacity;
            if (s.Clip) o *= held; else held = o;
            if (o <= 0) continue;
            if (!any) { r = (under >> 16 & 255) * unit; g = (under >> 8 & 255) * unit; b = (under & 255) * unit; any = true; }
            float sr = (c >> 16 & 255) * unit, sg = (c >> 8 & 255) * unit, sb = (c & 255) * unit;
            float all = o + a * (1 - o), mine = o / all, old = 1 - mine;
            if (s.Blend != 0)
            {
                sr = sr * (1 - a) + a * Blend(s.Blend, r, sr);
                sg = sg * (1 - a) + a * Blend(s.Blend, g, sg);
                sb = sb * (1 - a) + a * Blend(s.Blend, b, sb);
            }
            r = r * old + sr * mine; g = g * old + sg * mine; b = b * old + sb * mine;
            a = all;
        }
        if (!any) return under;
        int alpha = solid ? under >>> 24 : (int)(a * 255 + .5f);
        return alpha << 24 | (int)(r * 255 + .5f) << 16 | (int)(g * 255 + .5f) << 8 | (int)(b * 255 + .5f);
    }

    internal static int[] All(int[] under, Sheet[] sheets, int w, int h, bool solid)
    {
        var done = new int[under.Length];
        Parallel.For(0, h, y => { for (int i = y * w; i < (y + 1) * w; i++) done[i] = Pixel(under[i], sheets, i, solid); });
        return done;
    }

    // Paint over what a layer already holds, as "over" on see-through paint.
    internal static int Over(int old, int rgb, float a, bool locked)
    {
        float under = (old >>> 24) / 255f;
        if (a <= 0 || locked && under == 0) return old;
        float all = locked ? 1 : a + under * (1 - a), mine = a / all;
        int Mix(int shift) => (int)((old >> shift & 255) * (1 - mine) + (rgb >> shift & 255) * mine + .5f);
        int alpha = locked ? old >>> 24 : (int)(all * 255 + .5f);
        return alpha == 0 ? 0 : alpha << 24 | Mix(16) << 16 | Mix(8) << 8 | Mix(0);
    }

    internal static int Times(int c, int tint)
    {
        if ((tint & 0xffffff) == 0xffffff) return c;
        static int One(int a, int b) => (a * b + 127) / 255;
        return c & unchecked((int)0xff000000) | One(c >> 16 & 255, tint >> 16 & 255) << 16 | One(c >> 8 & 255, tint >> 8 & 255) << 8 | One(c & 255, tint & 255);
    }

    // Another size of the same picture. Colours of see-through pixels do not bleed into the rest.
    internal static int[] Resize(int[] from, int w, int h, int toW, int toH)
    {
        if (w == toW && h == toH) return from;
        // Halve first when shrinking a lot, so fine lines are averaged and not skipped.
        while (w >= toW * 2 && h >= toH * 2 && w % 2 == 0 && h % 2 == 0)
        {
            int hw = w / 2, hh = h / 2; var half = new int[hw * hh]; var src = from; int sw = w;
            Parallel.For(0, hh, y => { for (int x = 0; x < hw; x++) { int i = y * 2 * sw + x * 2; half[y * hw + x] = Average(src[i], src[i + 1], src[i + sw], src[i + sw + 1]); } });
            from = half; w = hw; h = hh;
        }
        if (w == toW && h == toH) return from;
        var map = new Surface { Pixels = from, W = w, H = h, LinearClamp = true };
        var to = new int[toW * toH];
        Parallel.For(0, toH, y =>
        {
            for (int x = 0; x < toW; x++) to[y * toW + x] = AnimeShader.SampleBilinearAlphaAware(map, new((x + .5f) / toW, (y + .5f) / toH));
        });
        return to;
    }
    internal static int Average(int a, int b, int c, int d)
    {
        int wa = a >>> 24, wb = b >>> 24, wc = c >>> 24, wd = d >>> 24, sum = wa + wb + wc + wd;
        if (sum == 0) return 0;
        int One(int s) => ((a >> s & 255) * wa + (b >> s & 255) * wb + (c >> s & 255) * wc + (d >> s & 255) * wd + sum / 2) / sum;
        return (sum + 2) / 4 << 24 | One(16) << 16 | One(8) << 8 | One(0);
    }
}

// What a painted surface looked like before, and its picture with the layers on.
sealed class PaintState
{
    public required Surface Part;
    // The surface as it was made. The points are only replaced when the unwrap had to cut the surface apart.
    public required Surface Made;
    public int W, H;
    public PaintUnwrap? Layout;
    public int[] Under = [], Shown = [];
    public string UnderKey = "", Key = "";
    PaintMap? map;
    public PaintMap Map => map ??= new PaintMap(Part, W, H);
    public bool Solid => Part.Alpha == "OPAQUE";
    public void ForgetMap() => map = null;

    // Marks a picture that was kept up to date while painting as finished. It gets a new array,
    // because others may still hold the one from before.
    public void Finish(string key) { Key = key; Part.Pixels = Shown = (int[])Shown.Clone(); }
}

public sealed partial class Rig
{
    readonly Dictionary<Surface, PaintState> painted = [];
    // Surfaces whose paint cannot be shown, and why.
    internal readonly Dictionary<string, string> PaintProblems = [];
    internal bool IsPainted(Surface part) => painted.ContainsKey(part);
    internal PaintState? PaintOf(string surface) => painted.Values.FirstOrDefault(p => p.Part.Name == surface);
    // The surface as made, whether or not it is painted now.
    internal Surface AsMade(Surface part) => painted.TryGetValue(part, out var state) ? state.Made : part;

    static string PaintKey(SurfacePaint p, int tint) => $"{p.W}x{p.H}/{tint:X6}/" +
        string.Join("|", p.Layers.Select(l => $"{l.Version},{(l.Visible ? l.Opacity : 0):R},{l.Blend},{l.Clip}"));
    internal string PaintKey(Scene s, SurfacePaint p, Surface part) => PaintKey(p, TintOf(s, part));
    internal int TintOf(Scene s, Surface part) =>
        (s.MixedTints?.GetValueOrDefault(part.Name) ?? s.TintFor(part.Name)) is { } c ? Convert.ToInt32(c, 16) : AsMade(part).Color;

    partial void ApplyPaintLayers(Scene s)
    {
        if (painted.Count == 0 && s.Painted == null) return;
        PaintProblems.Clear();
        var wanted = new Dictionary<Surface, SurfacePaint>();
        foreach (var p in s.Painted ?? [])
        {
            if (Parts.Find(x => x.Name == p.Surface) is not { } part) { PaintProblems[p.Surface] = $"This character has no surface called \"{p.Surface}\", so its paint is not shown."; continue; }
            var made = AsMade(part);
            if (p.Unwrap != null && !p.Layout()!.Fits(made))
            {
                PaintProblems[p.Surface] = $"The shape of \"{p.Surface}\" was rebuilt since it was painted, so its layers are kept but not shown. Undo the change to the character, or clear the layers and paint again.";
                continue;
            }
            if (p.Unwrap == null && made.Uv.Length != made.Vertices.Length) { PaintProblems[p.Surface] = $"\"{p.Surface}\" has no flat layout to paint on."; continue; }
            wanted[part] = p;
        }
        foreach (var part in painted.Keys.ToArray())
            if (!wanted.ContainsKey(part)) { Unpaint(painted[part]); painted.Remove(part); }
        foreach (var (part, p) in wanted)
        {
            if (painted.TryGetValue(part, out var state) && !ReferenceEquals(part.Pixels, state.Shown)) { painted.Remove(part); state = null; }
            if (state == null)
            {
                var made = new Surface
                {
                    Name = part.Name, Alpha = part.Alpha, LinearClamp = part.LinearClamp, Pixels = part.Pixels, W = part.W, H = part.H, Color = part.Color, Uv = part.Uv, Indices = part.Indices, Vertices = part.Vertices, Normals = part.Normals,
                    Original = part.Original, OriginalNormals = part.OriginalNormals, World = part.World, Directions = part.Directions,
                    Bones = part.Bones, Weights = part.Weights, Torso = part.Torso, Seat = part.Seat, Morphs = part.Morphs
                };
                painted[part] = state = new() { Part = part, Made = made };
            }
            var layout = p.Layout();
            if (state.Layout?.Id != layout?.Id)
            {
                Reshape(state, layout);
                state.UnderKey = state.Key = ""; state.ForgetMap();
            }
            if (state.W != p.W || state.H != p.H) { state.W = p.W; state.H = p.H; state.ForgetMap(); }
            int tint = TintOf(s, part);
            string key = PaintKey(p, tint);
            if (state.Key == key) continue;
            string underKey = $"{p.W}x{p.H}/{tint:X6}";
            if (state.UnderKey != underKey) { state.Under = Under(state, tint); state.UnderKey = underKey; }
            state.Shown = PaintMix.All(state.Under, PaintMix.Sheets(p), p.W, p.H, state.Solid);
            state.Key = key;
            part.Pixels = state.Shown; part.W = p.W; part.H = p.H;
            // The tint is in the picture now, under the paint, so that paint keeps the colour it was painted with.
            part.Color = 0xffffff;
        }
    }

    // For whoever replaces the points of a surface and keeps the surface. Paint on the layout it was made with
    // stays on. A layout of its own belongs to the old points, so that paint comes off until the next update.
    internal void BeforeReshape(Surface part)
    {
        if (painted.TryGetValue(part, out var state) && state.Layout != null) { Unpaint(state); painted.Remove(part); }
    }
    internal void AfterReshape(Surface part)
    {
        if (!painted.TryGetValue(part, out var state)) return;
        var made = state.Made;
        made.Uv = part.Uv; made.Indices = part.Indices; made.Vertices = part.Vertices; made.Normals = part.Normals;
        made.Original = part.Original; made.OriginalNormals = part.OriginalNormals; made.World = part.World; made.Directions = part.Directions;
        made.Bones = part.Bones; made.Weights = part.Weights; made.Torso = part.Torso; made.Seat = part.Seat;
        state.ForgetMap();
    }

    static void Unpaint(PaintState state)
    {
        if (state.Layout != null) Reshape(state, null);
        var (part, made) = (state.Part, state.Made);
        part.Pixels = made.Pixels; part.W = made.W; part.H = made.H; part.Color = made.Color;
    }

    static void Reshape(PaintState state, PaintUnwrap? layout)
    {
        var (part, made) = (state.Part, state.Made);
        int[] extra = layout?.Extra ?? [];
        T[] More<T>(T[] from, int each = 1)
        {
            if (extra.Length == 0 || from.Length != made.Vertices.Length * each) return from;
            var to = new T[from.Length + extra.Length * each];
            from.CopyTo(to, 0);
            for (int i = 0; i < extra.Length; i++) Array.Copy(from, extra[i] * each, to, from.Length + i * each, each);
            return to;
        }
        bool cut = extra.Length > 0 || state.Layout?.Extra.Length > 0;
        state.Layout = layout;
        part.Uv = layout?.Uv ?? made.Uv;
        part.Indices = layout?.Indices ?? made.Indices;
        if (!cut) return;
        // Styling is worked out again from the original points before the next pose.
        made.Original.CopyTo(made.Vertices, 0); made.OriginalNormals.CopyTo(made.Normals, 0);
        part.Styled = false;
        part.Original = More(made.Original); part.OriginalNormals = More(made.OriginalNormals);
        part.Vertices = More(made.Vertices); part.Normals = More(made.Normals);
        part.World = More(made.World); part.Directions = More(made.Directions);
        part.Bones = More(made.Bones, 4); part.Weights = More(made.Weights, 4);
        part.Torso = More(made.Torso); part.Seat = More(made.Seat);
    }

    // The surface's own picture in the size and layout the layers use, with its tint in it.
    static int[] Under(PaintState state, int tint)
    {
        var made = state.Made; int w = state.W, h = state.H;
        if (made.Pixels == null)
        {
            var plain = new int[w * h];
            Array.Fill(plain, RecipeColor.WithAlpha(tint, 255));
            return plain;
        }
        int[] under;
        if (state.Layout == null) under = made.Pixels.Length == w * h && made.W == w ? made.Pixels : PaintMix.Resize(made.Pixels, made.W, made.H, w, h);
        else
        {
            under = new int[w * h];
            Array.Fill(under, state.Solid ? unchecked((int)0xffffffff) : 0);
            state.Map.Bake(under, made);
        }
        if ((tint & 0xffffff) == 0xffffff) return under;
        var tinted = new int[under.Length];
        Parallel.For(0, h, y => { for (int i = y * w; i < (y + 1) * w; i++) tinted[i] = PaintMix.Times(under[i], tint); });
        return tinted;
    }

    // Called on the copy of the scene that is being written to a file. Makes sure the pictures match it and
    // takes the tints out that are already in them.
    internal void MatchPaint(Scene s)
    {
        ApplyPaintLayers(s);
        // All are read before any goes: drawn hair can take its tint from the made hair.
        var tints = Parts.Select(p => p.Name).Distinct().Select(name => (Name: name, Tint: s.TintFor(name))).Where(t => t.Tint != null).ToArray();
        var mixed = painted.Keys.Select(p => p.Name).ToHashSet();
        foreach (var (name, tint) in tints)
            if (mixed.Contains(name)) { (s.MixedTints ??= [])[name] = tint!; s.Colors.Remove(name); }
            else s.Colors[name] = tint!;
    }

    // A built-in character is exported from the file it came in, which holds its own pictures and
    // points. This puts the painted ones in their place. Its materials and accessors are never shared.
    internal void WritePaint(JsonNode g, MemoryStream bin)
    {
        if (painted.Count == 0) return;
        JsonArray Section(string name) => (g[name] ??= new JsonArray()).AsArray();
        var views = Section("bufferViews"); var accessors = Section("accessors");
        bin.Position = bin.Length;
        int View(ReadOnlySpan<byte> bytes, int target = 0)
        {
            while ((bin.Length & 3) != 0) bin.WriteByte(0);
            var view = new JsonObject { ["buffer"] = 0, ["byteOffset"] = bin.Length, ["byteLength"] = bytes.Length };
            if (target != 0) view["target"] = target;
            views.Add(view); bin.Write(bytes);
            return views.Count - 1;
        }
        int i = 0;
        foreach (var mesh in g["meshes"]!.AsArray())
            foreach (var primitive in mesh!["primitives"]!.AsArray())
            {
                if (i >= Parts.Count) break;
                if (!painted.TryGetValue(Parts[i++], out var state)) continue;
                var part = state.Part;
                var attributes = primitive!["attributes"]!;
                void Replace<T>(JsonNode? accessor, T[] values, int each) where T : struct
                {
                    var a = accessors[Index(accessor)]!;
                    int target = views[Index(a["bufferView"])]!["target"]?.GetValue<int>() ?? 0;
                    a["bufferView"] = View(MemoryMarshal.AsBytes(values.AsSpan()), target);
                    a["byteOffset"] = 0; a["count"] = values.Length / each;
                }
                if (state.Layout?.Extra.Length > 0)
                {
                    Replace(attributes["POSITION"], part.Original, 1); Replace(attributes["NORMAL"], part.OriginalNormals, 1);
                    if (attributes["JOINTS_0"] is { } jAcc)
                    {
                        Replace(jAcc, part.Bones, 4);
                        accessors[Index(jAcc)]!["componentType"] = 5123;
                    }
                    if (attributes["WEIGHTS_0"] is { } wAcc) Replace(wAcc, part.Weights, 4);
                }
                if (state.Layout?.Indices != null)
                {
                    var indices = accessors[Index(primitive["indices"])]!;
                    Replace(primitive["indices"], part.Indices, 1);
                    indices["componentType"] = 5125;
                    indices.AsObject().Remove("min"); indices.AsObject().Remove("max");
                }
                if (state.Layout != null)
                {
                    if (attributes["TEXCOORD_0"] is { } uv) Replace(uv, part.Uv, 1);
                    else
                    {
                        attributes["TEXCOORD_0"] = accessors.Count;
                        accessors.Add(new JsonObject { ["bufferView"] = View(MemoryMarshal.AsBytes(part.Uv.AsSpan()), 34962), ["componentType"] = 5126, ["count"] = part.Uv.Length, ["type"] = "VEC2" });
                    }
                }
                var samplers = Section("samplers"); var images = Section("images"); var textures = Section("textures");
                samplers.Add(new JsonObject { ["magFilter"] = 9729, ["minFilter"] = 9987, ["wrapS"] = part.LinearClamp ? 33071 : 10497, ["wrapT"] = part.LinearClamp ? 33071 : 10497 });
                images.Add(new JsonObject { ["bufferView"] = View(Png.Write(part.Pixels!, part.W, part.H, part.Pixels!.Any(c => c >>> 24 != 255))), ["mimeType"] = "image/png", ["name"] = part.Name + "_painted" });
                textures.Add(new JsonObject { ["sampler"] = samplers.Count - 1, ["source"] = images.Count - 1 });
                var look = g["materials"]![Index(primitive["material"])]!["pbrMetallicRoughness"]!;
                look["baseColorTexture"] = new JsonObject { ["index"] = textures.Count - 1 };
                look["baseColorFactor"] = new JsonArray(1f, 1f, 1f, 1f);
            }
        // A picture can have any length, and whatever is written next has to start on a multiple of four.
        while ((bin.Length & 3) != 0) bin.WriteByte(0);
        bin.Position = bin.Length;
    }
}
