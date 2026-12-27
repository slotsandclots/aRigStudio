namespace Studio;

// Collects a changed version of a mesh. Everything a point carries comes along: joint weights, the
// sculpt mask, shape keys and a figure's face mapping. Every tool that adds, moves or removes points
// goes through this, so no edit can forget one of them. The mesh itself only changes in Finish, so
// an edit that stops half way leaves it as it was.
internal sealed class MeshCarry
{
    readonly Prop mesh;
    readonly List<V> points;
    readonly List<Influence>? weights;
    readonly List<float>? mask;
    readonly List<V>? anchors;
    readonly Dictionary<string, List<V>>? keys;

    public MeshCarry(Prop mesh)
    {
        this.mesh = mesh;
        int n = mesh.Points.Count;
        points = [.. mesh.Points];
        if (mesh.Skin != null && mesh.Skin.Weights.Count == n) weights = [.. mesh.Skin.Weights];
        if (mesh.Mask != null && mesh.Mask.Length == n) mask = [.. mesh.Mask];
        if (mesh.Portrait != null && mesh.FaceAnchors?.Count == n) anchors = [.. mesh.FaceAnchors];
        if (mesh.ShapeKeys != null)
            keys = mesh.ShapeKeys.Where(k => k.Value?.Length == n).ToDictionary(k => k.Key, k => new List<V>(k.Value), StringComparer.Ordinal);
        Uvs = mesh.FaceUvs?.Count == mesh.Faces.Count;
    }

    // True when each face corner has a place on a painted picture, so new faces need one too.
    public bool Uvs { get; }
    public int Count => points.Count;
    public V this[int i] => points[i];
    public void Move(int i, V to) => points[i] = to;

    V Bend(V anchor) => mesh.Portrait == null ? default : mesh.FaceOffset(mesh.Portrait, anchor);

    // Adds a point that is a mix of others, old or already added. The shares should add up to 1.
    // It lands on the mix of their places, or exactly at "at" when that is given. "newSurface" says that the
    // point is not on the old surface there, so its spot on a figure's head moves along with it.
    public int Add(IReadOnlyList<(int Point, float Share)> mix, V? at = null, bool newSurface = false)
    {
        V place = default, anchor = default;
        foreach (var (i, share) in mix)
        {
            // Mix the unshaped face and bend the result, so Reset still gives back the plain head.
            place += (points[i] - (anchors != null ? Bend(anchors[i]) : default)) * share;
            if (anchors != null) anchor += anchors[i] * share;
        }
        if (anchors != null)
        {
            place += Bend(anchor);
            if (newSurface && at is { } to && M.Invert(mesh.FaceBasis, out var head)) anchor += V.TransformNormal(to - place, head) / mesh.HeadUnit;
            anchors.Add(anchor);
        }
        if (mask != null) mask.Add(Math.Clamp(mix.Sum(m => mask[m.Point] * m.Share), 0, 1));
        if (weights != null)
        {
            var joints = new Dictionary<int, float>();
            // A point placed past the end of an edge has a share below zero, which no joint can have.
            foreach (var (i, share) in mix)
                if (share > 0) foreach (var (joint, w) in weights[i].ToMix()) joints[joint] = joints.GetValueOrDefault(joint) + w * share;
            weights.Add(Influence.From(joints));
        }
        if (keys != null)
            foreach (var list in keys.Values) list.Add(mix.Aggregate(V.Zero, (sum, m) => sum + list[m.Point] * m.Share));
        points.Add(at ?? place);
        return points.Count - 1;
    }
    public int Between(int a, int b, float t) => Add([(a, 1 - t), (b, t)]);
    // A copy of one point, moved by "shift". It keeps the original's weights exactly.
    public int Copy(int i, V shift = default)
    {
        points.Add(points[i] + shift);
        weights?.Add(weights[i]); mask?.Add(mask[i]); anchors?.Add(anchors[i]);
        if (keys != null) foreach (var list in keys.Values) list.Add(list[i]);
        return points.Count - 1;
    }
    // A copy on the other side of X = 0, following the opposite joints ("swap" says which).
    public int Mirror(int i, int[]? swap)
    {
        static V Flip(V v) => v with { X = -v.X };
        points.Add(Flip(points[i])); mask?.Add(mask[i]); anchors?.Add(Flip(anchors[i]));
        if (weights != null)
        {
            var w = weights[i];
            weights.Add(swap == null ? w : w with { A = swap[w.A], B = swap[w.B], C = swap[w.C], D = swap[w.D] });
        }
        if (keys != null) foreach (var list in keys.Values) list.Add(Flip(list[i]));
        return points.Count - 1;
    }
    // Keeps a point on the mirror plane in every shape key too.
    public void Centre(int i)
    {
        points[i] = points[i] with { X = 0 };
        if (anchors != null) anchors[i] = anchors[i] with { X = 0 };
        if (keys != null) foreach (var list in keys.Values) list[i] = list[i] with { X = 0 };
    }

    // Gives the mesh its new faces. Points no face uses any more are dropped. "uvs" has one entry per
    // face with one place per corner; it is needed whenever Uvs is true.
    public void Finish(List<int[]> faces, List<Vector2[]>? uvs)
    {
        if (faces.Count == 0) throw new InvalidOperationException("That would remove the whole object. Delete the object instead.");
        if (faces.Sum(f => (long)f.Length) > Prop.MostCorners)
            throw new InvalidOperationException($"That would make the mesh too dense (more than {Prop.MostCorners:N0} corners).");
        if (Uvs && (uvs == null || uvs.Count != faces.Count || uvs.Where((u, i) => u.Length != faces[i].Length).Any()))
            throw new InvalidOperationException("The painted picture no longer matches the faces.");
        var place = new int[points.Count]; Array.Fill(place, -1);
        var kept = new List<int>();
        foreach (var f in faces) foreach (int i in f) if (place[i] < 0) place[i] = 0;
        for (int i = 0; i < place.Length; i++) if (place[i] == 0) { place[i] = kept.Count; kept.Add(i); }
        List<T> Pick<T>(List<T> all) => kept.Select(i => all[i]).ToList();

        mesh.Points = Pick(points);
        mesh.Faces = faces.Select(f => Array.ConvertAll(f, i => place[i])).ToList();
        if (weights != null) mesh.Skin!.Weights = Pick(weights);
        mesh.Mask = mask == null ? null : Pick(mask).ToArray();
        if (anchors != null) mesh.FaceAnchors = Pick(anchors);
        mesh.ShapeKeys = keys is { Count: > 0 } ? keys.ToDictionary(k => k.Key, k => Pick(k.Value).ToArray(), StringComparer.Ordinal) : null;
        if (Uvs) mesh.FaceUvs = uvs;
        mesh.Partners = null;
        mesh.SanitizeAfterTopologyChange();
    }
}

public sealed partial class Prop
{
    internal const long MostCorners = 360_000;

    // Removes faces and any points that only they used.
    public int DeleteFaces(IEnumerable<int> which)
    {
        var gone = which.Where(i => i >= 0 && i < Faces.Count).ToHashSet();
        if (gone.Count == 0) return 0;
        var carry = new MeshCarry(this);
        carry.Finish(Faces.Where((_, i) => !gone.Contains(i)).ToList(), carry.Uvs ? FaceUvs!.Where((_, i) => !gone.Contains(i)).ToList() : null);
        return gone.Count;
    }
    // Turns faces inside out. The painted picture stays where it is on them.
    public void FlipFaces(IEnumerable<int> which)
    {
        bool painted = FaceUvs?.Count == Faces.Count;
        foreach (int i in which.Distinct())
        {
            Array.Reverse(Faces[i]);
            if (painted) Array.Reverse(FaceUvs![i]);
        }
    }
}
