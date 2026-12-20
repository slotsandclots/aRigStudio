namespace Studio;

static class Polygon
{
    // Return local corner indices so preview and flat-shaded export agree on diagonals.
    public static IEnumerable<(int a, int b, int c)> Triangles(Prop mesh, int face)
    {
        var f = mesh.Faces[face];
        if (f.Length == 3) { yield return (0, 1, 2); yield break; }
        V normal = mesh.Normal(face);
        var v = V.Abs(normal);
        int axis = v.X >= v.Y && v.X >= v.Z ? 0 : v.Y >= v.Z ? 1 : 2;
        float sign = MathF.Sign(normal[axis]);
        V Point(int i) => mesh.Points[f[i]];
        float Cross(int a, int b, int c) => sign * V.Cross(Point(b) - Point(a), Point(c) - Point(a))[axis];
        var remaining = Enumerable.Range(0, f.Length).ToList();
        while (remaining.Count > 3)
        {
            int n = remaining.Count;
            bool found = false;
            for (int i = 0; i < n; i++)
            {
                int a = remaining[i], b = remaining[(i + 1) % n], c = remaining[(i + 2) % n];
                if (Cross(a, b, c) <= 0) continue;
                bool inside = false;
                foreach (int p in remaining)
                {
                    if (p != a && p != b && p != c && Cross(a, b, p) >= 0 && Cross(b, c, p) >= 0 && Cross(c, a, p) >= 0)
                    {
                        inside = true; break;
                    }
                }
                if (inside) continue;
                yield return (a, b, c);
                remaining.RemoveAt((i + 1) % n); found = true; break;
            }
            if (!found)
            {
                // Degenerate or self-crossing outlines have no unique interior.
                for (int i = 2; i < n; i++) yield return (remaining[0], remaining[i - 1], remaining[i]);
                yield break;
            }
        }
        yield return (remaining[0], remaining[1], remaining[2]);
    }
}
