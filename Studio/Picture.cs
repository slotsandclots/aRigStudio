using System.IO.Compression;
namespace Studio;

// The editor's software renderer without a window. The desktop viewport draws through it,
// and the no-mouse mode uses it to make pictures and turnaround sheets on any system.
// Orthographic camera. The same projected triangles feed the depth and selection buffers.
public sealed class Painter
{
    public float Spin = -.23f, Tilt = .13f, Zoom = 1;
    public V Center = new(0, .87f, 0);
    public bool Grid = true, Wire, Sculpting;
    public string Selected = "";
    public int Face = -1;
    public int WidthPx, HeightPx;
    public float Unit;
    public int[] Rgb = [];
    M camera = M.Identity;
    int[] hit = [];
    float[] depth = [];
    readonly List<(string id, int face)> table = [("", -1)];
    public V Project(V world)
    {
        var v = V.TransformNormal(world - Center, camera);
        return new(WidthPx * .5f + v.X * Unit, HeightPx * .5f - v.Y * Unit, v.Z);
    }
    public V Unproject(float x, float y) => V.TransformNormal(new V(x, -y, 0) / Unit, M.Transpose(camera));
    public V SurfaceAt(int x, int y)
    {
        float z = depth[x + y * WidthPx];
        return Center + Unproject(x + .5f - WidthPx * .5f, y + .5f - HeightPx * .5f) + V.TransformNormal(new(0, 0, z), M.Transpose(camera));
    }
    public bool Visible(V world, float tolerance)
    {
        var q = Project(world); int x = (int)q.X, y = (int)q.Y;
        return x >= 0 && y >= 0 && x < WidthPx && y < HeightPx && depth[x + y * WidthPx] <= q.Z + tolerance;
    }
    // True when nothing nearer than the point (within the tolerance) was drawn at its pixel.
    public bool InFront(V screen, float tolerance)
    {
        int x = (int)screen.X, y = (int)screen.Y;
        return x >= 0 && y >= 0 && x < WidthPx && y < HeightPx && depth[y * WidthPx + x] <= screen.Z + tolerance;
    }
    public (string id, int face) Pick(int x, int y) =>
        x >= 0 && x < WidthPx && y >= 0 && y < HeightPx ? table[hit[x + y * WidthPx]] : ("", -1);
    // True where a character surface or mesh, not the background or grid, was drawn.
    public bool Covered(int x, int y) => hit[x + y * WidthPx] != 0;
    public static M Camera(float spin, float tilt) => M.CreateRotationY(spin) * M.CreateRotationX(tilt);
    public static float UnitFor(int w, int h, float zoom) => Math.Min(w * .56f, h * .505f) * zoom;
    public void Draw(Scene s, Rig r, int w, int h)
    {
        if (w < 2 || h < 2) return;
        if (w != WidthPx || h != HeightPx)
        {
            WidthPx = w; HeightPx = h;
            Rgb = new int[w * h]; depth = new float[w * h]; hit = new int[w * h];
        }
        Unit = UnitFor(w, h, Zoom);
        camera = Camera(Spin, Tilt);
        Array.Fill(depth, float.NegativeInfinity); Array.Clear(hit);
        table.Clear(); table.Add(("", -1));
        for (int y = 0; y < h; y++)
        {
            int c = 37 + (int)(15f * y / h);
            Array.Fill(Rgb, (c << 16) + ((c + 4) << 8) + c + 13, y * w, w);
        }
        if (Grid)
        {
            for (int i = -30; i <= 30; i++)
            {
                float x = i * .25f;
                int color = i % 4 == 0 ? 0x454b58 : 0x3b414d;
                Line(Project(new(-7.5f, 0, x)), Project(new(7.5f, 0, x)), i == 0 ? 0x81545f : color, false);
                Line(Project(new(x, 0, -7.5f)), Project(new(x, 0, 7.5f)), i == 0 ? 0x48668a : color, false);
            }
        }
        void DrawPart(Surface part)
        {
            int key = table.Count;
            table.Add((part.Name, -1));
            var projected = new V[part.World.Length];
            var shade = new float[projected.Length];
            for (int i = 0; i < projected.Length; i++)
            {
                projected[i] = Project(part.World[i]);
                shade[i] = Light(V.TransformNormal(part.Directions[i], camera));
            }
            var idx = part.Indices;
            for (int i = 0; i < idx.Length; i += 3)
            {
                int a = idx[i], b = idx[i + 1], c = idx[i + 2];
                Triangle(projected[a], projected[b], projected[c], key, part.Tint, part, shade[a], shade[b], shade[c], a, b, c, false);
            }
        }
        foreach (var part in r.Parts) if (part.Alpha != "BLEND") DrawPart(part);
        foreach (var p in s.Props)
        {
            int col = Convert.ToInt32(s.Colors.GetValueOrDefault(p.Id, "94B8EB"), 16);
            DrawMesh(p, r.Posed[p.Id], col, p.PortraitSurface(col), p.Id, false);
            if (p.BuildHair() is not { } hair) continue;
            var transform = Sculpting && Selected == p.Id && p.Skin != null ? M.Identity : p.HairTransform(r);
            DrawMesh(hair.Mesh, hair.Mesh.Points.Select(v => V.Transform(v, transform)).ToArray(), 0xffffff, hair.Map, p.Id, true);
        }
        void DrawMesh(Prop p, V[] world, int col, Surface? portrait, string owner, bool hair)
        {
            var verts = world.Select(Project).ToArray();
            var shade = p.Smooth ? p.Normals(world).Select(n => Light(V.TransformNormal(n, camera))).ToArray() : null;
            int layer = table.Count;
            if (hair) table.Add((owner, -2));
            for (int i = 0; i < p.Faces.Count; i++)
            {
                int key = hair ? layer : table.Count;
                if (!hair) table.Add((owner, i));
                int[] f = p.Faces[i];
                float l = 1;
                if (shade == null)
                {
                    var n = V.TransformNormal(p.Normal(i, world), camera);
                    l = Light(n.Z < 0 ? -n : n);
                }
                var paint = hair || portrait != null && p.PortraitFront(f) ? portrait : null;
                void DrawFace(int a, int b, int c) => Triangle(verts[f[a]], verts[f[b]], verts[f[c]], key, paint == null ? col : 0xffffff, paint, shade?[f[a]] ?? l, shade?[f[b]] ?? l, shade?[f[c]] ?? l, f[a], f[b], f[c], p.Id == Selected && Face == i);
                if (f.Length == 4 && p.Smooth)
                {
                    DrawFace(0, 1, 2); DrawFace(0, 2, 3); continue;
                }
                foreach (var (a, b, c) in Polygon.Triangles(p, i))
                    DrawFace(a, b, c);
            }
        }
        foreach (var part in r.Parts.Where(p => p.Alpha == "BLEND").OrderBy(p => p.World.Average(v => Project(v).Z))) DrawPart(part);
        for (int y = 1; y < h - 1; y++) for (int x = 1; x < w - 1; x++)
        {
            int i = y * w + x, k = hit[i];
            if (k == 0) continue;
            if (hit[i + 1] != k || hit[i - 1] != k || hit[i + w] != k || hit[i - w] != k)
            {
                var item = table[k];
                bool silhouette = table[hit[i + 1]].id != item.id || table[hit[i - 1]].id != item.id || table[hit[i + w]].id != item.id || table[hit[i - w]].id != item.id;
                if (!Sculpting && Selected == item.id && (item.face == Face || Face < 0 && silhouette)) Rgb[i] = 0x61e4ce;
                else if (hit[i + 1] == 0 || hit[i - 1] == 0 || hit[i + w] == 0 || hit[i - w] == 0) Rgb[i] = 0x161623;
            }
        }
    }
    static float Light(V n) => Math.Clamp(.80f + .29f * V.Dot(n, new(-.42f, .66f, .62f)), .55f, 1.06f);
    static int Tint(int c, int t) => (((c >> 16 & 255) * (t >> 16 & 255) / 255) << 16) + (((c >> 8 & 255) * (t >> 8 & 255) / 255) << 8) + (c & 255) * (t & 255) / 255;
    static int Shade(int c, float l) => Math.Min(255, (int)((c >> 16 & 255) * l)) * 65536 + Math.Min(255, (int)((c >> 8 & 255) * l)) * 256 + Math.Min(255, (int)((c & 255) * l));
    // Sample at texel centres with the same linear clamp as the GLB sampler.
    static int PortraitPixel(Surface part, Vector2 uv)
    {
        float x = Math.Clamp(uv.X * part.W - .5f, 0, part.W - 1);
        float y = Math.Clamp(uv.Y * part.H - .5f, 0, part.H - 1);
        int a = (int)y * part.W + (int)x, b = a + ((int)x + 1 < part.W ? 1 : 0);
        int dy = (int)y + 1 < part.H ? part.W : 0;
        var pixels = part.Pixels!;
        int Blend(int left, int right, float t)
        {
            int w = (int)(256 * t);
            int rb = ((left & 0xff00ff) * (256 - w) + (right & 0xff00ff) * w) >>> 8;
            int g = ((left & 0xff00) * (256 - w) + (right & 0xff00) * w) >>> 8;
            return (rb & 0xff00ff) | (g & 0xff00);
        }
        return Blend(Blend(pixels[a], pixels[b], x - (int)x),
            Blend(pixels[a + dy], pixels[b + dy], x - (int)x), y - (int)y);
    }
    void Triangle(V a, V b, V c, int key, int color, Surface? part, float l0, float l1, float l2, int ia, int ib, int ic, bool selected)
    {
        V u = b - a, v = c - a;
        float det = u.X * v.Y - u.Y * v.X;
        if (Math.Abs(det) < .00001f || (part != null && !part.TwoSided && det > 0)) return;
        int left = Math.Max(0, (int)MathF.Min(a.X, MathF.Min(b.X, c.X))), right = Math.Min(WidthPx - 1, (int)MathF.Max(a.X, MathF.Max(b.X, c.X)));
        int top = Math.Max(0, (int)MathF.Min(a.Y, MathF.Min(b.Y, c.Y))), bottom = Math.Min(HeightPx - 1, (int)MathF.Max(a.Y, MathF.Max(b.Y, c.Y)));
        float inv = 1 / det;
        for (int y = top; y <= bottom; y++) for (int x = left; x <= right; x++)
        {
            float dx = x + .5f - a.X, dy = y + .5f - a.Y;
            float j = (dx * v.Y - dy * v.X) * inv, k = (dy * u.X - dx * u.Y) * inv, i = 1 - j - k;
            if (i < -.00001f || j < -.00001f || k < -.00001f) continue;
            float z = a.Z * i + b.Z * j + c.Z * k;
            int address = y * WidthPx + x;
            if (z < depth[address]) continue;
            int col = color, opacity = 255;
            if (part?.Pixels != null)
            {
                var uv = part.Uv[ia] * i + part.Uv[ib] * j + part.Uv[ic] * k;
                int tex = part.LinearClamp ? PortraitPixel(part, uv) :
                    part.Pixels[Math.Clamp((int)(uv.Y * part.H), 0, part.H - 1) * part.W + Math.Clamp((int)(uv.X * part.W), 0, part.W - 1)];
                if (part.Alpha == "MASK" && (tex >>> 24) < 255 * part.Cutoff) continue;
                if (part.Alpha == "BLEND")
                {
                    opacity = tex >>> 24;
                    if (opacity == 0) continue;
                }
                col = Tint(tex, color);
            }
            col = Shade(col, i * l0 + j * l1 + k * l2);
            if (opacity != 255)
            {
                int below = Rgb[address];
                int Mix(int shift) => (((col >> shift & 255) * opacity + (below >> shift & 255) * (255 - opacity)) / 255) << shift;
                col = Mix(16) | Mix(8) | Mix(0);
            }
            Rgb[address] = selected ? ((col & 0xfefefe) >> 1) + 0x307267 : col;
            depth[address] = z; hit[address] = key;
        }
        if (Wire)
        {
            Line(a, b, 0x283145, true); Line(b, c, 0x283145, true); Line(c, a, 0x283145, true);
        }
    }
    void Line(V a, V b, int color, bool test)
    {
        int steps = (int)Math.Min(12000, Math.Max(Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y))) + 1;
        for (int i = 0; i <= steps; i++)
        {
            var p = V.Lerp(a, b, (float)i / steps);
            int x = (int)p.X, y = (int)p.Y;
            if (x < 0 || x >= WidthPx || y < 0 || y >= HeightPx) continue;
            int j = y * WidthPx + x;
            if (!test || p.Z >= depth[j] - .003f) Rgb[j] = color;
        }
    }
}

// Reads the character textures and writes pictures as PNG files, with no window system.
public static class Png
{
    static readonly byte[] Signature = [137, 80, 78, 71, 13, 10, 26, 10];
    static readonly uint[] Crc = Enumerable.Range(0, 256).Select(n =>
    {
        uint c = (uint)n;
        for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xedb88320 ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();
    static uint Big(ReadOnlySpan<byte> b) => (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);
    // Pixels come back as one number each: opacity, red, green, blue from the top byte down.
    // Handles what the built-in characters use: 8 bits a channel, with or without opacity.
    public static (int[] pixels, int w, int h) Read(ReadOnlySpan<byte> file)
    {
        if (file.Length < 33 || !file[..8].SequenceEqual(Signature)) throw new InvalidDataException("Not a PNG picture.");
        int w = (int)Big(file[16..]), h = (int)Big(file[20..]);
        int kind = file[25];
        if (file[24] != 8 || kind is not (2 or 6) || file[28] != 0 || w < 1 || h < 1 || (long)w * h > 1 << 26)
            throw new InvalidDataException("Unsupported PNG picture. Use 8 bits per channel without interlacing.");
        using var packed = new MemoryStream();
        for (int at = 8; at + 12 <= file.Length;)
        {
            int length = (int)Big(file[at..]);
            if (length < 0 || at + 12 + length > file.Length) throw new InvalidDataException("Damaged PNG picture.");
            if (file.Slice(at + 4, 4).SequenceEqual("IDAT"u8)) packed.Write(file.Slice(at + 8, length));
            at += 12 + length;
        }
        packed.Position = 0;
        int step = kind == 6 ? 4 : 3, row = w * step;
        var raw = new byte[(row + 1) * h];
        using (var z = new ZLibStream(packed, CompressionMode.Decompress)) z.ReadExactly(raw);
        var pixels = new int[w * h];
        var line = new byte[row]; var above = new byte[row];
        for (int y = 0; y < h; y++)
        {
            int start = y * (row + 1), filter = raw[start];
            for (int i = 0; i < row; i++)
            {
                int left = i >= step ? line[i - step] : 0, up = above[i], corner = i >= step ? above[i - step] : 0;
                int guess = filter switch
                {
                    0 => 0,
                    1 => left,
                    2 => up,
                    3 => (left + up) / 2,
                    4 => Paeth(left, up, corner),
                    _ => throw new InvalidDataException("Damaged PNG picture.")
                };
                line[i] = (byte)(raw[start + 1 + i] + guess);
            }
            for (int x = 0; x < w; x++)
            {
                int i = x * step;
                pixels[y * w + x] = (step == 4 ? line[i + 3] : 255) << 24 | line[i] << 16 | line[i + 1] << 8 | line[i + 2];
            }
            (line, above) = (above, line);
        }
        return (pixels, w, h);
    }
    static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }
    // Each pixel is red, green, blue from the third byte down. With opacity, the top byte is
    // kept as each pixel's opacity; without it the picture is solid.
    public static byte[] Write(int[] rgb, int w, int h, bool opacity = false)
    {
        int step = opacity ? 4 : 3;
        if (rgb.Length != w * h) throw new ArgumentException("Picture size does not match its pixels.");
        using var file = new MemoryStream();
        file.Write(Signature);
        void Chunk(string name, byte[] data)
        {
            var body = new byte[data.Length + 4];
            System.Text.Encoding.ASCII.GetBytes(name, body);
            data.CopyTo(body, 4);
            uint c = 0xffffffff;
            foreach (byte b in body) c = Crc[(c ^ b) & 255] ^ (c >> 8);
            c ^= 0xffffffff;
            void Number(uint v) => file.Write([(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v]);
            Number((uint)data.Length); file.Write(body); Number(c);
        }
        Chunk("IHDR", [(byte)(w >> 24), (byte)(w >> 16), (byte)(w >> 8), (byte)w, (byte)(h >> 24), (byte)(h >> 16), (byte)(h >> 8), (byte)h, 8, (byte)(opacity ? 6 : 2), 0, 0, 0]);
        using var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, CompressionLevel.Optimal, true))
        {
            var line = new byte[w * step + 1];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int c = rgb[y * w + x];
                    line[x * step + 1] = (byte)(c >> 16); line[x * step + 2] = (byte)(c >> 8); line[x * step + 3] = (byte)c;
                    if (opacity) line[x * step + 4] = (byte)(c >> 24);
                }
                z.Write(line);
            }
        }
        Chunk("IDAT", packed.ToArray());
        Chunk("IEND", []);
        return file.ToArray();
    }
}
