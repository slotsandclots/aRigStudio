namespace Studio.Tests;

[Trait("Category", "Slow")]
public class JawGeometryTests
{
    // Measure the finished surface in unscaled head coordinates. A head study
    // already uses these coordinates, while a figure includes height and head size.
    static (V tip, V[] points, Prop mesh) Measure(Figure plan, bool study, FaceShape? shape = null)
    {
        var mesh = plan.Create(study);
        if (shape != null) mesh.ShapeFace(shape);
        var points = study ? mesh.Points.ToArray() : mesh.Points.Select(p =>
            (p / plan.Scale - new V(0, plan.Skull, 0)) / plan.Head).ToArray();
        var tip = points.Where(p => p.Y > -.17f && p.Z > .065f && Math.Abs(p.X) < .02f)
            .MinBy(p => p.Y);
        return (tip, points, mesh);
    }

    // Intersect edges instead of assuming that a row of vertices lands at
    // exactly the requested height. Keep each face's crossings together so
    // a single polygon bridging the gap under the chin is detectable too.
    static IEnumerable<(V a, V b)> Slice(Prop mesh, V[] points, float y)
    {
        foreach (var face in mesh.Faces)
        {
            var a = points[face[^1]];
            V? start = null;
            foreach (int index in face)
            {
                var b = points[index];
                if ((a.Y < y) != (b.Y < y))
                {
                    var p = V.Lerp(a, b, (y - a.Y) / (b.Y - a.Y));
                    if (start is V q)
                    {
                        yield return q.Z < p.Z ? (q, p) : (p, q);
                        start = null;
                    }
                    else start = p;
                }
                a = b;
            }
        }
    }

    [Theory]
    [InlineData(.82f, .79f)]
    [InlineData(1f, 1f)]
    [InlineData(1.4f, 1.18f)]
    public void ChinOverhangsASlimRecessedNeck(float head, float build)
    {
        var (tip, points, mesh) = Measure(new Figure(Head: head, Build: build), false);
        // Walk forward from the back of the neck until the first clear gap.
        // Its position varies with head size because neck radius is in body units.
        float y = tip.Y + .0015f;
        var section = Slice(mesh, points, y).OrderBy(s => s.a.Z).ToArray();
        Assert.NotEmpty(section);
        float throat = section[0].a.Z, radius = 0, gap = 0;
        foreach (var (a, b) in section)
        {
            gap = a.Z - throat;
            if (gap > .0001f) break;
            throat = Math.Max(throat, b.Z);
            radius = Math.Max(radius, Math.Max(Math.Abs(a.X), Math.Abs(b.X)));
        }
        Assert.True(gap > .014f, $"Chin clearance at y={y:F4} is {Math.Max(0, gap) * 1000:F1} mm in head units");
        Assert.True(tip.Z - throat > .04f, $"Tip z={tip.Z:F4}, throat z={throat:F4}");
        Assert.InRange(radius * head, .03f, .065f);
    }

    [Theory]
    [InlineData(true, 1f, 0f)]
    [InlineData(true, 1f, .35f)]
    [InlineData(true, 1f, -.35f)]
    [InlineData(false, .82f, 0f)]
    [InlineData(false, 1f, 0f)]
    [InlineData(false, 1.4f, 0f)]
    public void ChinRoundsIntoTheJawInFrontAndProfile(bool study, float head, float width)
    {
        var (tip, points, mesh) = Measure(new Figure(Head: head), study,
            width == 0 ? null : new FaceShape(ChinWidth: width));
        Assert.InRange(tip.Y, -.154f, -.136f);
        Assert.InRange(tip.Z, .068f, .102f);

        // Exclude the throat and the back of the skull from the front outline.
        V[] Front(float y) => Slice(mesh, points, y).SelectMany(s => new[] { s.a, s.b })
            .Where(p => p.Z > .055f).ToArray();
        var low = Front(tip.Y + .006f);
        var jaw = Front(tip.Y + .024f);
        var mouth = Front(-.093f);
        foreach (int side in new[] { -1, 1 })
        {
            float near = low.Max(p => side * p.X);
            float mid = jaw.Max(p => side * p.X);
            float wide = mouth.Max(p => side * p.X);
            // A pointed V would have only a quarter of the width here.
            Assert.InRange(near / mid, .32f, .84f);
            Assert.True(mid + .006f < wide, $"Jaw half-width {mid:F4}, mouth level {wide:F4}");
        }

        float lip = mouth.Max(p => p.Z);
        float front = jaw.Max(p => p.Z);
        float curve = low.Max(p => p.Z) - tip.Z;
        Assert.InRange(lip - front, -.004f, .032f);
        Assert.True(curve > .003f && curve > .30f * (front - tip.Z),
            $"Chin profile from tip to jaw: {tip.Z:F4}, {tip.Z + curve:F4}, {front:F4}");
    }
}
