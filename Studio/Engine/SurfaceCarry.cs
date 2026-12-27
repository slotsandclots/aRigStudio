namespace Studio;

// Remembers a mesh as it was, so that a new mesh of the same shape with completely different points
// (a remesh, a cut, a simplified copy) can take over what the old one carried.
internal sealed class SurfaceCarry
{
    public readonly record struct Spot(int Face, int A, int B, int C, V Share, V Point, float Distance);
    readonly record struct Tri(int Face, int A, int B, int C, V Pa, V Pb, V Pc, V Normal);
    struct Box { public V Low, High; public int Left, From, Count; }

    readonly Prop old;
    readonly Tri[] tris;
    readonly List<Box> boxes = [];

    // Takes a copy, so the mesh can be changed afterwards.
    public SurfaceCarry(Prop mesh)
    {
        old = new Prop
        {
            Points = [.. mesh.Points], Faces = mesh.Faces.Select(f => (int[])f.Clone()).ToList(),
            Skin = mesh.Skin == null ? null : new Skin { Names = mesh.Skin.Names, Inverse = mesh.Skin.Inverse, Weights = [.. mesh.Skin.Weights] },
            Mask = (float[]?)mesh.Mask?.Clone(), ShapeKeys = mesh.ShapeKeys?.ToDictionary(k => k.Key, k => (V[])k.Value.Clone(), StringComparer.Ordinal),
            Portrait = mesh.Portrait, FaceAnchors = mesh.FaceAnchors?.ToList(), FaceBasis = mesh.FaceBasis, Blueprint = mesh.Blueprint
        };
        if (mesh.HasPaintTexture)
        {
            mesh.EnsurePaintLoaded();
            old.FaceUvs = mesh.FaceUvs!.Select(u => (Vector2[])u.Clone()).ToList();
            (old.PaintPixels, old.PaintWidth, old.PaintHeight, old.PaintBaseColor) = (mesh.PaintPixels, mesh.PaintWidth, mesh.PaintHeight, mesh.PaintBaseColor);
        }
        var list = new List<Tri>();
        for (int i = 0; i < old.Faces.Count; i++)
        {
            var f = old.Faces[i];
            foreach (var (a, b, c) in Polygon.Triangles(old, i))
            {
                V pa = old.Points[f[a]], pb = old.Points[f[b]], pc = old.Points[f[c]], n = V.Cross(pb - pa, pc - pa);
                if (n.LengthSquared() > 1e-24f) list.Add(new(i, a, b, c, pa, pb, pc, V.Normalize(n)));
            }
        }
        if (list.Count == 0) throw new InvalidOperationException("This mesh has no surface.");
        tris = [.. list];
        boxes.Add(default);
        Split(0, 0, tris.Length);
    }

    void Split(int box, int from, int count)
    {
        V low = new(float.MaxValue), high = new(float.MinValue), least = low, most = high;
        for (int i = from; i < from + count; i++)
        {
            ref var t = ref tris[i];
            low = V.Min(low, V.Min(t.Pa, V.Min(t.Pb, t.Pc))); high = V.Max(high, V.Max(t.Pa, V.Max(t.Pb, t.Pc)));
            V mid = (t.Pa + t.Pb + t.Pc) / 3; least = V.Min(least, mid); most = V.Max(most, mid);
        }
        if (count <= 4) { boxes[box] = new() { Low = low, High = high, From = from, Count = count }; return; }
        V span = most - least; int axis = span.X >= span.Y && span.X >= span.Z ? 0 : span.Y >= span.Z ? 1 : 2;
        var middle = new float[count];
        for (int i = 0; i < count; i++) middle[i] = tris[from + i].Pa[axis] + tris[from + i].Pb[axis] + tris[from + i].Pc[axis];
        middle.AsSpan().Sort(tris.AsSpan(from, count));
        int left = boxes.Count; boxes.Add(default); boxes.Add(default);
        boxes[box] = new() { Low = low, High = high, Left = left };
        Split(left, from, count / 2); Split(left + 1, from + count / 2, count - count / 2);
    }

    // The nearest place on the old surface. With a direction, a side that faces the same way wins over
    // one that faces away unless it is clearly further off, so thin walls keep their two sides apart.
    public Spot Nearest(V p, V facing = default)
    {
        var any = Search(p, default, float.MaxValue);
        if (facing == default || V.Dot(tris[any.Tri].Normal, facing) > 0) return any.Spot;
        float reach = any.Spot.Distance * 3 + .02f;
        var same = Search(p, facing, reach * reach);
        return same.Tri < 0 ? any.Spot : same.Spot;
    }
    (Spot Spot, int Tri) Search(V p, V facing, float best)
    {
        Span<int> stack = stackalloc int[128]; int top = 0; stack[top++] = 0;
        Spot found = default; int which = -1;
        float Far(in Box b) => V.DistanceSquared(p, V.Clamp(p, b.Low, b.High));
        while (top > 0)
        {
            var box = boxes[stack[--top]];
            if (Far(box) >= best) continue;
            if (box.Count == 0)
            {
                bool swap = Far(boxes[box.Left]) < Far(boxes[box.Left + 1]);
                stack[top++] = swap ? box.Left + 1 : box.Left; stack[top++] = swap ? box.Left : box.Left + 1;
                continue;
            }
            for (int i = box.From; i < box.From + box.Count; i++)
            {
                ref var t = ref tris[i];
                if (facing != default && V.Dot(t.Normal, facing) <= 0) continue;
                var (point, share) = Prop.ClosestPtBary(p, t.Pa, t.Pb, t.Pc);
                float d = V.DistanceSquared(p, point);
                if (d >= best) continue;
                best = d; which = i; found = new(t.Face, t.A, t.B, t.C, share, point, 0);
            }
        }
        return (found with { Distance = which < 0 ? float.MaxValue : MathF.Sqrt(best) }, which);
    }

    // Gives a new mesh the old one's joint weights, mask, shape keys, face mapping and paint. The new
    // mesh keeps its own points and faces. Weights go in only when the new mesh has a Skin.
    public void Give(Prop to)
    {
        var normals = to.Normals(to.Points);
        var spots = new Spot[to.Points.Count];
        Parallel.For(0, spots.Length, i => spots[i] = Nearest(to.Points[i], normals[i]));
        T Mix<T>(in Spot s, Func<int, float, T, T> add, T start)
        {
            var f = old.Faces[s.Face];
            start = add(f[s.A], s.Share.X, start); start = add(f[s.B], s.Share.Y, start); return add(f[s.C], s.Share.Z, start);
        }
        V[] Spread(IReadOnlyList<V> from) => Array.ConvertAll(spots, s => Mix(s, (i, w, v) => v + from[i] * w, V.Zero));
        int n = old.Points.Count;
        if (to.Skin != null && old.Skin?.Weights.Count == n)
            to.Skin.Weights = spots.Select(s => Influence.From(Mix(s, (i, w, joints) =>
            {
                if (w > 0) foreach (var (joint, share) in old.Skin.Weights[i].ToMix()) joints[joint] = joints.GetValueOrDefault(joint) + share * w;
                return joints;
            }, new Dictionary<int, float>()))).ToList();
        to.Mask = old.Mask?.Length == n ? Array.ConvertAll(spots, s => Math.Clamp(Mix(s, (i, w, v) => v + old.Mask[i] * w, 0f), 0, 1)) : null;
        to.ShapeKeys = old.ShapeKeys?.Where(k => k.Value.Length == n).ToDictionary(k => k.Key, k => Spread(k.Value), StringComparer.Ordinal);
        if (to.ShapeKeys?.Count == 0) to.ShapeKeys = null;
        (to.Portrait, to.FaceAnchors, to.FaceBasis) = old.Portrait != null && old.FaceAnchors?.Count == n
            ? (old.Portrait, Spread(old.FaceAnchors).ToList(), old.FaceBasis) : (null, null, to.FaceBasis);
        to.Partners = null;
        GivePaint(to);
        to.SanitizeAfterTopologyChange();
    }

    // Lays the new mesh out flat and copies the painting across, one dot at a time.
    void GivePaint(Prop to)
    {
        if (old.PaintPixels == null || old.FaceUvs == null) { to.ClearPaintTexture(); return; }
        int w = old.PaintWidth, h = old.PaintHeight;
        if (!to.LayOutFlat(Math.Min(w, h))) to.UnwrapUvs("box");
        var from = old.PaintPixels; var pixels = new int[w * h]; var filled = new bool[w * h];
        Array.Fill(pixels, RecipeColor.WithAlpha(old.PaintBaseColor, 255));
        Parallel.For(0, to.Faces.Count, i =>
        {
            var f = to.Faces[i]; var uv = to.FaceUvs![i]; V normal = to.Normal(i);
            foreach (var (a, b, c) in Polygon.Triangles(to, i))
            {
                Vector2 size = new(w - 1, h - 1), ua = uv[a] * size, ub = uv[b] * size, uc = uv[c] * size;
                float det = (ub.X - ua.X) * (uc.Y - ua.Y) - (uc.X - ua.X) * (ub.Y - ua.Y);
                if (MathF.Abs(det) < 1e-9f) continue;
                var low = Vector2.Min(ua, Vector2.Min(ub, uc)); var high = Vector2.Max(ua, Vector2.Max(ub, uc));
                for (int y = Math.Max(0, (int)MathF.Floor(low.Y)); y <= Math.Min(h - 1, (int)MathF.Ceiling(high.Y)); y++)
                    for (int x = Math.Max(0, (int)MathF.Floor(low.X)); x <= Math.Min(w - 1, (int)MathF.Ceiling(high.X)); x++)
                    {
                        Vector2 q = new Vector2(x, y) - ua;
                        float sb = (q.X * (uc.Y - ua.Y) - (uc.X - ua.X) * q.Y) / det, sc = ((ub.X - ua.X) * q.Y - q.X * (ub.Y - ua.Y)) / det, sa = 1 - sb - sc;
                        if (sa < -1e-4f || sb < -1e-4f || sc < -1e-4f) continue;
                        var s = Nearest(to.Points[f[a]] * sa + to.Points[f[b]] * sb + to.Points[f[c]] * sc, normal);
                        var ou = old.FaceUvs[s.Face];
                        pixels[y * w + x] = Sample(from, w, h, ou[s.A] * s.Share.X + ou[s.B] * s.Share.Y + ou[s.C] * s.Share.Z);
                        filled[y * w + x] = true;
                    }
            }
        });
        // Let the colour run a few dots past every piece, so its edges never show the bare colour.
        for (int pass = 0; pass < 4; pass++)
        {
            var next = (bool[])filled.Clone();
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
            {
                int at = y * w + x; if (filled[at]) continue;
                int side = x > 0 && filled[at - 1] ? at - 1 : x < w - 1 && filled[at + 1] ? at + 1 : y > 0 && filled[at - w] ? at - w : y < h - 1 && filled[at + w] ? at + w : -1;
                if (side >= 0) { pixels[at] = pixels[side]; next[at] = true; }
            }
            filled = next;
        }
        (to.PaintPixels, to.PaintWidth, to.PaintHeight, to.PaintBaseColor) = (pixels, w, h, old.PaintBaseColor);
        to.SyncPaintPng();
    }
    internal static int Sample(int[] from, int w, int h, Vector2 uv)
    {
        float x = Math.Clamp(uv.X, 0, 1) * (w - 1), y = Math.Clamp(uv.Y, 0, 1) * (h - 1);
        int x0 = (int)x, y0 = (int)y, x1 = Math.Min(w - 1, x0 + 1), y1 = Math.Min(h - 1, y0 + 1);
        int top = RecipeColor.Lerp(from[y0 * w + x0] & 0xffffff, from[y0 * w + x1] & 0xffffff, x - x0), low = RecipeColor.Lerp(from[y1 * w + x0] & 0xffffff, from[y1 * w + x1] & 0xffffff, x - x0);
        return RecipeColor.WithAlpha(RecipeColor.Lerp(top, low, y - y0), 255);
    }
}

public sealed partial class Prop
{
    // Gives every face its own place on the flat picture, with nothing on top of anything else. A face
    // bent so sharply that its halves land in different places is split into triangles. False when
    // there is no room for the mesh at this picture size.
    internal bool LayOutFlat(int size)
    {
        var indices = new List<int>(); var corner = new List<(int Face, int Corner)>();
        for (int i = 0; i < Faces.Count; i++)
            foreach (var (a, b, c) in Polygon.Triangles(this, i))
                foreach (int k in new[] { a, b, c }) { indices.Add(Faces[i][k]); corner.Add((i, k)); }
        var points = Points.ToArray();
        var flat = PaintUnwrap.Build(new Surface { Vertices = points, Original = points, Indices = [.. indices] }, size);
        if (flat == null) return false;
        var used = flat.Indices ?? [.. indices];
        var faces = new List<int[]>(Faces.Count); var uvs = new List<Vector2[]>(Faces.Count);
        for (int from = 0, to; from < used.Length; from = to)
        {
            int face = corner[from].Face; var f = Faces[face];
            var uv = new Vector2[f.Length]; var set = new bool[f.Length]; bool whole = true;
            for (to = from; to < used.Length && corner[to].Face == face; to++)
            {
                int k = corner[to].Corner; var spot = flat.Uv[used[to]];
                if (set[k] && uv[k] != spot) whole = false;
                uv[k] = spot; set[k] = true;
            }
            if (whole) { faces.Add(f); uvs.Add(uv); continue; }
            for (int t = from; t < to; t += 3)
            {
                faces.Add([indices[t], indices[t + 1], indices[t + 2]]);
                uvs.Add([flat.Uv[used[t]], flat.Uv[used[t + 1]], flat.Uv[used[t + 2]]]);
            }
        }
        (Faces, FaceUvs) = (faces, uvs);
        return true;
    }
}
