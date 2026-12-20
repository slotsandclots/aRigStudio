using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace Studio;

// Orthographic editor camera. The same projected triangles feed the depth and selection buffers.
public sealed class Viewport : FrameworkElement
{
    public float Spin = -.23f, Tilt = .13f, Zoom = 1;
    public V Center = new(0, .87f, 0);
    public bool Grid = true, Wire, ShowRig;
    public bool Sculpting, Mirror;
    public float Radius;
    public Point? Hover;
    public V SurfaceAt(Point p)
    {
        int x = (int)p.X, y = (int)p.Y;
        float z = depth[x + y * WidthPx];
        return Center + Unproject(x + .5f - WidthPx * .5f, y + .5f - HeightPx * .5f) + V.TransformNormal(new(0, 0, z), M.Transpose(camera));
    }
    public bool Visible(V world, float tolerance)
    {
        var q = Project(world); int x = (int)q.X, y = (int)q.Y;
        return x >= 0 && y >= 0 && x < WidthPx && y < HeightPx && depth[x + y * WidthPx] <= q.Z + tolerance;
    }
    public string Selected = "", Bone = "";
    public int Face = -1, Vertex = -1;
    public int WidthPx, HeightPx;
    public float Unit;
    M camera;
    public V Project(V world)
    {
        var v = V.TransformNormal(world - Center, camera);
        return new(WidthPx * .5f + v.X * Unit, HeightPx * .5f - v.Y * Unit, v.Z);
    }
    public V Unproject(float x, float y) => V.TransformNormal(new V(x, -y, 0) / Unit, M.Transpose(camera));
    int[] rgb = [], hit = [];
    float[] depth = [];
    WriteableBitmap? bitmap;
    Rig? rig;
    Scene? scene;
    readonly List<(string id, int face)> table = [];
    readonly List<(V screen, string name)> joints = [];
    readonly List<(V screen, int id)> points = [];
    public (string id, int face) Pick(Point p)
    {
        int x = (int)p.X, y = (int)p.Y;
        if (x >= 0 && x < WidthPx && y >= 0 && y < HeightPx) return table[hit[x + y * WidthPx]];
        return ("", -1);
    }
    static float Distance(V v, Point p) => Vector2.DistanceSquared(new(v.X, v.Y), new((float)p.X, (float)p.Y));
    public string PickJoint(Point p) => joints.Where(j => Distance(j.screen, p) < 169).OrderBy(j => Distance(j.screen, p)).FirstOrDefault().name ?? "";
    public int PickVertex(Point p) => points.Where(j => Distance(j.screen, p) < 64).OrderBy(j => Distance(j.screen, p)).Select(j => j.id).FirstOrDefault(-1);
    public void Render(Scene s, Rig r)
    {
        scene = s; rig = r;
        int w = (int)ActualWidth, h = (int)ActualHeight;
        if (w < 2 || h < 2) return;
        if (w != WidthPx || h != HeightPx)
        {
            WidthPx = w; HeightPx = h;
            bitmap = new(w, h, 96, 96, PixelFormats.Bgr32, null);
            rgb = new int[w * h]; depth = new float[w * h]; hit = new int[w * h];
        }
        Unit = Math.Min(w * .56f, h * .505f) * Zoom;
        camera = M.CreateRotationY(Spin) * M.CreateRotationX(Tilt);
        Array.Fill(depth, float.NegativeInfinity); Array.Clear(hit);
        table.Clear(); table.Add(("", -1));
        for (int y = 0; y < h; y++)
        {
            int c = 37 + (int)(15f * y / h);
            Array.Fill(rgb, (c << 16) + ((c + 4) << 8) + c + 13, y * w, w);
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
            var world = r.Posed[p.Id];
            int col = Convert.ToInt32(s.Colors.GetValueOrDefault(p.Id, "94B8EB"), 16);
            var portrait = p.PortraitSurface(col);
            var verts = world.Select(Project).ToArray();
            var shade = p.Smooth ? p.Normals(world).Select(n => Light(V.TransformNormal(n, camera))).ToArray() : null;
            for (int i = 0; i < p.Faces.Count; i++)
            {
                int key = table.Count; table.Add((p.Id, i));
                int[] f = p.Faces[i];
                float l = 1;
                if (shade == null)
                {
                    var n = V.TransformNormal(p.Normal(i, world), camera);
                    l = Light(n.Z < 0 ? -n : n);
                }
                var paint = portrait != null && p.PortraitFront(f) ? portrait : null;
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
                if (!Sculpting && Selected == item.id && (item.face == Face || Face < 0 && silhouette)) rgb[i] = 0x61e4ce;
                else if (hit[i + 1] == 0 || hit[i - 1] == 0 || hit[i + w] == 0 || hit[i - w] == 0) rgb[i] = 0x161623;
            }
        }
        bitmap!.WritePixels(new(0, 0, w, h), rgb, w * 4, 0);
        InvalidateVisual();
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
                int below = rgb[address];
                int Mix(int shift) => (((col >> shift & 255) * opacity + (below >> shift & 255) * (255 - opacity)) / 255) << shift;
                col = Mix(16) | Mix(8) | Mix(0);
            }
            rgb[address] = selected ? ((col & 0xfefefe) >> 1) + 0x307267 : col;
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
            if (!test || p.Z >= depth[j] - .003f) rgb[j] = color;
        }
    }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (bitmap == null || rig == null || scene == null) return;
        dc.DrawImage(bitmap, new Rect(0, 0, ActualWidth, ActualHeight));
        joints.Clear(); points.Clear();
        static Point Pt(V v) => new(v.X, v.Y);
        var mint = new SolidColorBrush(Color.FromRgb(100, 237, 210));
        var edge = new Pen(new SolidColorBrush(Color.FromRgb(25, 34, 46)), 1.5);
        if (Sculpting && scene.Props.Find(p => p.Id == Selected) is { } active)
        {
            var mat = active.Skin == null ? rig.World[Selected] : M.Identity;
            if (Mirror)
            {
                var pen = new Pen(new SolidColorBrush(Color.FromArgb(114, 108, 238, 210)), 1) { DashStyle = DashStyles.Dash };
                dc.DrawLine(pen, Pt(Project(V.Transform(new V(0, -10, 0), mat))), Pt(Project(V.Transform(new V(0, 10, 0), mat))));
            }
            if (Hover is Point h)
            {
                bool over = Pick(h).id == Selected;
                dc.DrawEllipse(null, edge, h, Radius + 1, Radius + 1);
                dc.DrawEllipse(null, new Pen(over ? mint : Brushes.Gray, 1.5), h, Radius, Radius);
                dc.DrawEllipse(mint, null, h, 2, 2);
                if (over && Mirror && M.Invert(mat, out var inv))
                {
                    var local = V.Transform(SurfaceAt(h), inv); local.X = -local.X;
                    dc.DrawEllipse(null, new Pen(Brushes.White, 1), Pt(Project(V.Transform(local, mat))), Radius, Radius);
                }
            }
        }
        if (ShowRig)
        {
            foreach (var b in rig.Bones)
            {
                var q = Project(rig.World[b.Name].Translation);
                joints.Add((q, b.Name));
                if (b.Parent == "") continue;
                var start = Pt(Project(rig.World[b.Parent].Translation));
                dc.DrawLine(new Pen(edge.Brush, 4), start, Pt(q));
                dc.DrawLine(new Pen(b.Name == Bone ? Brushes.Orange : mint, 2), start, Pt(q));
            }
            foreach (var j in joints)
            {
                int size = j.name == Bone ? 7 : j.name.EndsWith("Hand") || j.name.EndsWith("Foot") ? 6 : j.name.Contains("Distal") ? 2 : 4;
                dc.DrawEllipse(j.name == Bone ? Brushes.Orange : Brushes.White, edge, Pt(j.screen), size, size);
            }
        }
        if (scene.Props.FirstOrDefault(p => p.Id == Selected) is { } prop && Face >= 0 && Face < prop.Faces.Count)
        {
            var f = prop.Faces[Face];
            foreach (int id in f)
            {
                var v = Project(rig.Posed[prop.Id][id]);
                int px = (int)v.X, py = (int)v.Y;
                if (px < 0 || py < 0 || px >= WidthPx || py >= HeightPx) continue;
                if (depth[py * WidthPx + px] > v.Z + 2 / Unit) continue;
                points.Add((v, id));
                dc.DrawEllipse(id == Vertex ? Brushes.Orange : mint, edge, Pt(v), 4, 4);
            }
        }
    }
}
