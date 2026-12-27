namespace Studio;

// Shape offsets are evaluated in the original head's coordinates, in metres.
// Applying only the difference preserves hand sculpting and existing skin weights.
public sealed record FaceShape(float Jaw = 0, float Cheeks = 0, float Chin = 0, float Nose = 0, float Lips = 0,
    float ChinWidth = 0, float ChinDepth = 0)
{
    public V Offset(V p)
    {
        if (p.Y < -.20f || p.Y > .07f || p.Z < -.04f) return default;
        static float Bump(float x)
        {
            float t = Math.Clamp(1 - x * x, 0, 1);
            return t * t * t;
        }
        float x = Math.Abs(p.X), y = p.Y;
        float front = Math.Clamp((p.Z + .04f) / .11f, 0, 1);
        float jaw = Jaw * Bump((y + .098f) / .098f) * front;
        float cheek = Cheeks * Bump((y + .047f) / .074f) * Bump((x - .076f) / .079f) * front;
        float chin = Chin * Bump((y + .151f) / .065f) * Bump(x / .105f) * front;
        float nose = Nose * Bump(x / .035f) * Bump((y + .056f) / .063f) * front;
        float lip = Lips * Bump(x / .061f) * Bump((y + .091f) / .032f) * front;
        var offset = new V(p.X * (.19f * jaw + .105f * cheek), -.013f * chin,
            .009f * cheek + .004f * chin + .014f * nose + .008f * lip);
        if ((ChinWidth != 0 || ChinDepth != 0) && p.Z > .02f)
        {
            // Fade quickly below the lips and more gradually around the tip toward the neck.
            float height = (y + .132f) / (y > -.132f ? .022f : .045f);
            float pad = Bump(height) * Bump(x / .095f) * Bump(Math.Max(0, (.09f - p.Z) / .07f));
            offset.X += p.X * .38f * ChinWidth * pad;
            offset.Z += .012f * ChinDepth * pad;
        }
        return offset;
    }
}

public sealed partial class Prop
{
    public FaceShape? Portrait { get; set; }
    public FacePaint Paint { get; set; } = new();
    public List<V>? FaceAnchors { get; set; }
    public M FaceBasis { get; set; } = M.Identity;
    internal V FaceOffset(FaceShape shape, V anchor) => V.TransformNormal(shape.Offset(anchor) * HeadUnit, FaceBasis);
    public void Detach(Rig rig)
    {
        if (Skin == null) return;
        if (FaceAnchors != null)
        {
            int nose = Enumerable.Range(0, Points.Count).MinBy(i => V.DistanceSquared(FaceAnchors[i], new V(0, -.056f, .14f)));
            FaceBasis *= rig.ForPoint(this, nose);
        }
        // Not the drawn points: those hold the shape keys too, which stay and would then count twice.
        var bend = Enumerable.Range(0, Points.Count).Select(i => rig.ForPoint(this, i)).ToArray();
        Points = Points.Select((v, i) => V.Transform(v, bend[i])).ToList();
        foreach (var key in ShapeKeys?.Values.Where(k => k.Length == bend.Length) ?? [])
            for (int i = 0; i < key.Length; i++) key[i] = V.TransformNormal(key[i], bend[i]);
        Skin = null;
    }
    Surface? portraitSurface;
    List<V>? portraitAnchors;
    (FacePaint, int) cachedPaint;
    internal float HeadUnit => Blueprint is { } b ? b.Head * b.Scale : 1;
    public void InitializePortrait()
    {
        if (Portrait != null) return;
        var center = Blueprint is { } b ? new V(0, b.Skull * b.Scale, 0) : V.Zero;
        float unit = HeadUnit;
        FaceAnchors = Points.Select(v => (v - center) / unit).ToList();
        Portrait = new();
    }
    public void ShapeFace(FaceShape next)
    {
        if (Portrait == null || FaceAnchors == null) throw new InvalidOperationException("Choose a generated figure or head study.");
        for (int i = 0; i < Points.Count; i++)
        {
            V v = FaceAnchors[i];
            Points[i] += FaceOffset(next, v) - FaceOffset(Portrait, v);
        }
        Portrait = next;
    }
    // Cut the texture at a ring of plain skin. The rear and body sample only
    // the blank corner in the GLB, even when the head is turned or sculpted.
    public bool PortraitFront(int[] face)
    {
        if (FaceAnchors == null) return false;
        foreach (int i in face)
        {
            var v = FaceAnchors[i];
            if (v.Z > .025f && v.Y > -.17f && v.Y < .12f && Math.Abs(v.X) < .15f) return true;
        }
        return false;
    }
    public Surface? PortraitSurface(int skinRgb)
    {
        if (FaceAnchors == null || !Paint.Visible) return null;
        // Mirroring can put the same number of points in another order, so the count alone is not enough.
        if (portraitSurface == null || portraitAnchors != FaceAnchors || portraitSurface.Uv.Length != Points.Count)
        {
            portraitAnchors = FaceAnchors;
            portraitSurface = new Surface
            {
                W = FacePaint.Size, H = FacePaint.Size, TwoSided = true, LinearClamp = true,
                Uv = FaceAnchors.Select(v => Vector2.Clamp(new Vector2(.5f + v.X / .256f, .4f - v.Y / .256f), Vector2.Zero, Vector2.One)).ToArray()
            };
        }
        if (portraitSurface.Pixels == null || cachedPaint != (Paint, skinRgb))
        {
            portraitSurface.Pixels = Paint.Render(skinRgb);
            cachedPaint = (Paint, skinRgb);
        }
        return portraitSurface;
    }
}
