namespace Studio;

internal static class SceneOverview
{
    internal const float Spin = -.38f, Tilt = .58f;

    internal static (V Center, float Zoom) Frame(IEnumerable<V> points, RenderSettings? render,
        int width, int height, int controls = 0)
    {
        var camera = Painter.Camera(Spin, Tilt);
        var projected = points.Select(v => V.TransformNormal(v, camera)).ToArray();
        if (projected.Length == 0) throw new InvalidOperationException("Add a character or object first, or show one that is hidden.");
        V centre = (projected.Aggregate(V.Min) + projected.Aggregate(V.Max)) / 2;
        float halfWidth = width * .46f, halfHeight = height * .46f - Math.Min(controls, height * .2f);
        // Points closer to a perspective camera need extra room on the screen.
        float perspective = render is { Camera: CameraMode.Perspective } lens
            ? 2 * MathF.Tan(Math.Clamp(lens.Fov, 6, 95) * MathF.PI / 360) / height : 0;
        float metresPerPixel = projected.Max(p =>
        {
            var d = p - centre;
            return Math.Max(Math.Abs(d.X) / halfWidth, Math.Abs(d.Y) / halfHeight) + d.Z * perspective;
        });
        return (V.TransformNormal(centre, M.Transpose(camera)),
            1 / Math.Max(.01f, metresPerPixel * Painter.UnitFor(width, height, 1)));
    }
}
