using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace Studio;

// The editor's view of the scene. Painter (Picture.cs) does the drawing; this control shows
// the result and adds the joint, brush and corner overlays.
public sealed class Viewport : FrameworkElement
{
    readonly Painter canvas = new();
    public float Spin { get => canvas.Spin; set => canvas.Spin = value; }
    public float Tilt { get => canvas.Tilt; set => canvas.Tilt = value; }
    public float Zoom { get => canvas.Zoom; set => canvas.Zoom = value; }
    public V Center { get => canvas.Center; set => canvas.Center = value; }
    public bool Grid { get => canvas.Grid; set => canvas.Grid = value; }
    public bool Wire { get => canvas.Wire; set => canvas.Wire = value; }
    public bool Sculpting { get => canvas.Sculpting; set => canvas.Sculpting = value; }
    public string Selected { get => canvas.Selected; set => canvas.Selected = value; }
    public int Face { get => canvas.Face; set => canvas.Face = value; }
    public HashSet<int> SelectedFaces => canvas.SelectedFaces;
    // Chosen edges as point pairs, the lower number first.
    public readonly HashSet<(int, int)> SelectedEdges = [];
    public string WeightPaintBone { get => canvas.WeightPaintBone; set => canvas.WeightPaintBone = value; }
    public bool WeightPainting, TexturePainting;
    public int WidthPx => canvas.WidthPx;
    public int HeightPx => canvas.HeightPx;
    public float Unit => canvas.Unit;
    public bool ShowRig, Mirror;
    public float Radius;
    public Point? Hover;
    // The open creator tool draws its guides here, on top of the picture.
    public Action<DrawingContext>? Overlay;
    public string Bone = "";
    public int Vertex = -1;
    public V SurfaceAt(Point p) => canvas.SurfaceAt((int)p.X, (int)p.Y);
    public (V From, V Along) Ray(Point p) => canvas.Ray((float)p.X, (float)p.Y);
    public bool Visible(V world, float tolerance) => canvas.Visible(world, tolerance);
    public V Project(V world) => canvas.Project(world);
    public V Unproject(float x, float y) => canvas.Unproject(x, y);
    WriteableBitmap? bitmap;
    Rig? rig;
    Scene? scene;
    readonly List<(V screen, string name)> joints = [];
    readonly List<(V screen, int id)> points = [];
    public (string id, int face) Pick(Point p) => canvas.Pick((int)p.X, (int)p.Y);
    static float Distance(V v, Point p) => Vector2.DistanceSquared(new(v.X, v.Y), new((float)p.X, (float)p.Y));
    public string PickJoint(Point p) => joints.Where(j => Distance(j.screen, p) < 169).OrderBy(j => Distance(j.screen, p)).FirstOrDefault().name ?? "";
    public int PickVertex(Point p) => points.Where(j => Distance(j.screen, p) < 64).OrderBy(j => Distance(j.screen, p)).Select(j => j.id).FirstOrDefault(-1);
    // The nearest spot with a surface under it, for clicks that just miss an edge on the outline.
    public Point Near(Point p)
    {
        if (Pick(p).face >= 0) return p;
        for (int r = 2; r <= 8; r += 2)
            for (int k = 0; k < 16; k++)
            {
                var spot = p + new System.Windows.Vector(Math.Cos(k * Math.PI / 8), Math.Sin(k * Math.PI / 8)) * r;
                if (Pick(spot).face >= 0) return spot;
            }
        return p;
    }
    // The side of a face nearest to a spot on the screen.
    public (int, int)? PickEdge(Point p, Prop prop, int face)
    {
        if (rig == null || !rig.Posed.TryGetValue(prop.Id, out var at) || face < 0 || face >= prop.Faces.Count) return null;
        var f = prop.Faces[face]; var spot = new Vector2((float)p.X, (float)p.Y);
        (int, int)? best = null; float near = float.MaxValue;
        for (int k = 0; k < f.Length; k++)
        {
            int i = f[k], j = f[(k + 1) % f.Length];
            V u = Project(at[i]), v = Project(at[j]);
            Vector2 a = new(u.X, u.Y), along = new Vector2(v.X, v.Y) - a;
            float t = along.LengthSquared() < 1e-6f ? 0 : Math.Clamp(Vector2.Dot(spot - a, along) / along.LengthSquared(), 0, 1);
            float d = Vector2.DistanceSquared(spot, a + along * t);
            if (d < near) { near = d; best = i < j ? (i, j) : (j, i); }
        }
        return best;
    }
    public void Render(Scene s, Rig r)
    {
        scene = s; rig = r;
        int w = (int)ActualWidth, h = (int)ActualHeight;
        if (w < 2 || h < 2) return;
        if (bitmap == null || w != WidthPx || h != HeightPx) bitmap = new(w, h, 96, 96, PixelFormats.Bgr32, null);
        canvas.Draw(s, r, w, h);
        bitmap.WritePixels(new(0, 0, w, h), canvas.Rgb, w * 4, 0);
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (bitmap == null || rig == null || scene == null) return;
        dc.DrawImage(bitmap, new Rect(0, 0, ActualWidth, ActualHeight));
        joints.Clear(); points.Clear();
        Overlay?.Invoke(dc);
        static Point Pt(V v) => new(v.X, v.Y);
        var mint = new SolidColorBrush(Color.FromRgb(100, 237, 210));
        var edge = new Pen(new SolidColorBrush(Color.FromRgb(25, 34, 46)), 1.5);
        if ((Sculpting || WeightPainting || TexturePainting) && scene.Props.Find(p => p.Id == Selected) is { } active)
        {
            var mat = active.Skin == null ? rig.World[Selected] : M.Identity;
            if (Mirror)
            {
                var pen = new Pen(new SolidColorBrush(Color.FromArgb(114, 108, 238, 210)), 1) { DashStyle = DashStyles.Dash };
                dc.DrawLine(pen, Pt(Project(V.Transform(new V(0, -10, 0), mat))), Pt(Project(V.Transform(new V(0, 10, 0), mat))));
            }
            if (Hover is Point h)
            {
                bool over = Pick(h) is { face: >= 0 } hit && hit.id == Selected;
                var ringBrush = WeightPainting ? Brushes.Orange : TexturePainting ? Brushes.HotPink : mint;
                dc.DrawEllipse(null, edge, h, Radius + 1, Radius + 1);
                dc.DrawEllipse(null, new Pen(over ? ringBrush : Brushes.Gray, 1.5), h, Radius, Radius);
                dc.DrawEllipse(ringBrush, null, h, 2, 2);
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
        if (SelectedEdges.Count > 0 && scene.Props.Find(p => p.Id == Selected) is { } edged && rig.Posed.TryGetValue(edged.Id, out var ends))
        {
            var front = new Pen(Brushes.Orange, 3); var behind = new Pen(new SolidColorBrush(Color.FromArgb(90, 255, 165, 0)), 1.5);
            front.Freeze(); behind.Freeze();
            // Thousands of edges can be chosen, so they are drawn as two shapes instead of one by one.
            var near = new StreamGeometry(); var far = new StreamGeometry();
            using (var one = near.Open()) using (var two = far.Open())
                foreach (var (a, b) in SelectedEdges)
                {
                    if (a >= ends.Length || b >= ends.Length) continue;
                    var to = canvas.InFront(Project((ends[a] + ends[b]) * .5f), 3 / Unit) ? one : two;
                    to.BeginFigure(Pt(Project(ends[a])), false, false); to.LineTo(Pt(Project(ends[b])), true, false);
                }
            near.Freeze(); far.Freeze();
            dc.DrawGeometry(null, behind, far); dc.DrawGeometry(null, front, near);
        }
        // A hidden object has no drawn points, so its corners are not marked either.
        if (scene.Props.FirstOrDefault(p => p.Id == Selected) is { } prop && Face >= 0 && Face < prop.Faces.Count && rig.Posed.TryGetValue(prop.Id, out var corners))
        {
            var f = prop.Faces[Face];
            foreach (int id in f)
            {
                var v = Project(corners[id]);
                if (!canvas.InFront(v, 2 / Unit)) continue;
                points.Add((v, id));
                dc.DrawEllipse(id == Vertex ? Brushes.Orange : mint, edge, Pt(v), 4, 4);
            }
        }
    }
}
