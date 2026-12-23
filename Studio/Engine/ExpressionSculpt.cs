namespace Studio;

public enum FaceLayer { Skin, Mouth, White, Eye, Line, Brow }

// The whole face as one net, for sculpting. Its surfaces are separate meshes that only meet: the
// lip skin and the mouth lining, or the lids and the whites, hold the same spot in two lists.
// Points that share a spot and move alike in every built-in shape count as one here, so nothing
// tears. Touching lips share spots too, but part when the mouth opens, so they stay two.
internal sealed class FaceMesh
{
    const float Close = .00001f, CellSize = .004f;
    public readonly Surface[] Parts;
    public readonly V[] Rest, Facing;
    public readonly FaceLayer[] Layer;
    public readonly List<(int Part, int Point)>[] Members;
    public readonly int[][] Point;          // for every part, the net point of each of its points, or -1
    public readonly Dictionary<int, float>[] Links;
    public readonly int[][] Skin;           // skin triangles, as net points
    public readonly List<int>[] SkinAround;
    public readonly float[] Free;           // 0 where the face joins the neck, 1 from two centimetres away
    public readonly List<(int At, int A, int B, float T)> Rails = [];
    // Lining and eye whites follow the rim they hang from, fading out behind it.
    public readonly (int Rim, float Share)[] Hangs;
    public readonly float Middle, Blend;
    int[]? mirror;

    static FaceLayer LayerOf(string name) =>
        name.Contains("skin") ? FaceLayer.Skin : name.Contains("mouth") ? FaceLayer.Mouth : name.Contains("white") ? FaceLayer.White :
        name.Contains("iris") || name.Contains("highlight") || name.Contains("pupil") ? FaceLayer.Eye : name.Contains("brow") ? FaceLayer.Brow : FaceLayer.Line;

    public FaceMesh(Rig rig)
    {
        Parts = [.. rig.FaceParts.OrderBy(p => LayerOf(p.Name))];
        Middle = rig.Rest.TryGetValue("head", out var head) ? head.X : 0;
        var rest = new List<V>(); var facing = new List<V>(); var layer = new List<FaceLayer>(); var members = new List<List<(int, int)>>();
        var cells = new Dictionary<(int, int, int), List<int>>();
        static int C(float v) => (int)MathF.Floor(v * 5000);
        Point = Parts.Select(p => { var a = new int[p.Vertices.Length]; Array.Fill(a, -1); return a; }).ToArray();
        for (int k = 0; k < Parts.Length; k++)
        {
            var part = Parts[k]; var shapes = rig.BuiltInMoves(part);
            foreach (int i in part.Indices.Distinct().Order())
            {
                V v = part.Original[i]; int found = -1;
                for (int x = C(v.X - Close); x <= C(v.X + Close) && found < 0; x++) for (int y = C(v.Y - Close); y <= C(v.Y + Close) && found < 0; y++) for (int z = C(v.Z - Close); z <= C(v.Z + Close) && found < 0; z++)
                    foreach (int c in cells.GetValueOrDefault((x, y, z)) ?? [])
                    {
                        if (V.DistanceSquared(rest[c], v) > Close * Close) continue;
                        var (p0, i0) = members[c][0]; var other = rig.BuiltInMoves(Parts[p0]);
                        bool alike = true;
                        for (int m = 0; m < shapes.Length && alike; m++) alike = V.DistanceSquared(shapes[m][i], other[m][i0]) < 4e-10f;
                        if (alike) { found = c; break; }
                    }
                if (found < 0)
                {
                    found = rest.Count; rest.Add(v); facing.Add(default); layer.Add(LayerOf(part.Name)); members.Add([]);
                    var key = (C(v.X), C(v.Y), C(v.Z));
                    if (!cells.TryGetValue(key, out var list)) cells[key] = list = [];
                    list.Add(found);
                }
                Point[k][i] = found; members[found].Add((k, i));
                if (layer[found] == LayerOf(part.Name)) facing[found] += part.OriginalNormals[i];
            }
        }
        Rest = [.. rest]; Facing = [.. facing.Select(n => n.LengthSquared() > 1e-12f ? V.Normalize(n) : V.UnitZ)]; Layer = [.. layer]; Members = [.. members];
        Links = Rest.Select(_ => new Dictionary<int, float>()).ToArray();
        SkinAround = Rest.Select(_ => new List<int>()).ToArray();
        var skin = new List<int[]>();
        for (int k = 0; k < Parts.Length; k++)
        {
            var ids = Parts[k].Indices;
            for (int t = 0; t + 2 < ids.Length; t += 3)
            {
                int[] f = [Point[k][ids[t]], Point[k][ids[t + 1]], Point[k][ids[t + 2]]];
                for (int e = 0; e < 3; e++)
                {
                    int a = f[e], b = f[(e + 1) % 3];
                    if (a != b) Links[a][b] = Links[b][a] = MathF.Max(1e-6f, V.Distance(Rest[a], Rest[b]));
                }
                if (LayerOf(Parts[k].Name) != FaceLayer.Skin || f.Distinct().Count() < 3) continue;
                foreach (int c in f) SkinAround[c].Add(skin.Count);
                skin.Add(f);
            }
        }
        Skin = [.. skin];

        var ownSkin = Enumerable.Range(0, Rest.Length).Where(c => Layer[c] == FaceLayer.Skin).ToArray();
        float tall = ownSkin.Length == 0 ? .2f : ownSkin.Max(c => Rest[c].Y) - ownSkin.Min(c => Rest[c].Y);
        // The width the face tracking shapes are split over, about a third of the mouth to each side.
        Blend = MathF.Max(.001f, tall / 4.6f * .5f * .35f);

        // The neck belongs to the body, which has no shapes, so the join must never move.
        var body = new HashSet<(int, int, int)>();
        static (int, int, int) Spot(V v) => ((int)MathF.Round(v.X * 5000), (int)MathF.Round(v.Y * 5000), (int)MathF.Round(v.Z * 5000));
        foreach (var p in rig.Parts) if (!Parts.Contains(p) && p.Name.Contains("skin")) foreach (int i in p.Indices.Distinct()) body.Add(Spot(p.Original[i]));
        var joined = ownSkin.Where(c =>
        {
            var (x, y, z) = Spot(Rest[c]);
            for (int a = -1; a <= 1; a++) for (int b = -1; b <= 1; b++) for (int d = -1; d <= 1; d++) if (body.Contains((x + a, y + b, z + d))) return true;
            return false;
        });
        var away = Walk(joined.Select(c => (c, 0f)), .02f, c => Layer[c] == FaceLayer.Skin, Rest).Far;
        Free = Rest.Select((_, c) => Layer[c] != FaceLayer.Skin || float.IsInfinity(away[c]) ? 1 : Smooth(away[c] / .02f)).ToArray();

        Hangs = new (int, float)[Rest.Length];
        Array.Fill(Hangs, (-1, 0));
        foreach (var kind in new[] { FaceLayer.Mouth, FaceLayer.White })
        {
            bool Mine(int c) => Members[c].Any(m => LayerOf(Parts[m.Part].Name) == kind);
            var rim = ownSkin.Where(Mine).ToArray();
            if (rim.Length == 0) continue;
            var (far, from) = Walk(rim.Select(c => (c, 0f)), .02f, Mine, Rest);
            for (int c = 0; c < Rest.Length; c++)
                if (Layer[c] == kind) Hangs[c] = float.IsInfinity(far[c]) ? (-2, 0) : (from[c], 1 - Smooth(far[c] / (kind == FaceLayer.Mouth ? .006f : .008f)));
            // A finer skin can have points part way along a straight edge of the lining.
            var edges = rim.SelectMany(a => Links[a].Keys.Where(b => b > a && Layer[b] == FaceLayer.Skin && Mine(b) && !SkinAround[a].Intersect(SkinAround[b]).Any()).Select(b => (a, b))).ToArray();
            // Closed lips lie on the same line, so the built-in shapes tell which lip's edge a point belongs to.
            V Moved(int c, int m) { var (p, k) = Members[c][0]; return rig.BuiltInMoves(Parts[p])[m][k]; }
            var best = new Dictionary<int, (float Off, int A, int B, float T)>();
            foreach (var (a, b) in edges)
                foreach (int c in ownSkin)
                {
                    if (c == a || c == b || Mine(c)) continue;
                    V along = Rest[b] - Rest[a]; float t = V.Dot(Rest[c] - Rest[a], along) / along.LengthSquared();
                    if (t is not (> .02f and < .98f) || V.Distance(Rest[a] + t * along, Rest[c]) >= 3 * Close) continue;
                    float off = Enumerable.Range(0, rig.BuiltInShapes.Length).Sum(m => V.Distance(Moved(c, m), V.Lerp(Moved(a, m), Moved(b, m), t)));
                    if (!best.TryGetValue(c, out var had) || off < had.Off) best[c] = (off, a, b, t);
                }
            foreach (var (c, (_, a, b, t)) in best) Rails.Add((c, a, b, t));
        }
    }

    public static float Smooth(float t) { t = Math.Clamp(t, 0, 1); return t * t * (3 - 2 * t); }

    // How far every point is along the surface, and which start it was reached from.
    public (float[] Far, int[] From) Walk(IEnumerable<(int At, float Far)> starts, float reach, Func<int, bool> allowed, V[] shape)
    {
        var far = new float[Rest.Length]; var from = new int[Rest.Length];
        Array.Fill(far, float.PositiveInfinity); Array.Fill(from, -1);
        var queue = new PriorityQueue<int, float>();
        foreach (var (c, d) in starts) if (d < far[c]) { far[c] = d; from[c] = c; queue.Enqueue(c, d); }
        while (queue.TryDequeue(out int c, out float d))
        {
            if (d > far[c]) continue;
            foreach (int n in Links[c].Keys)
            {
                if (!allowed(n)) continue;
                float next = d + V.Distance(shape[c], shape[n]);
                if (next >= far[n] || next > reach) continue;
                far[n] = next; from[n] = from[c]; queue.Enqueue(n, next);
            }
        }
        return (far, from);
    }

    public void Straighten(V[] moves) { foreach (var (at, a, b, t) in Rails) moves[at] = V.Lerp(moves[a], moves[b], t); }
    public void Straighten(Dictionary<Surface, V[]> moves)
    {
        foreach (var (at, a, b, t) in Rails)
        {
            V Of(int c) { var (p, i) = Members[c][0]; return moves[Parts[p]][i]; }
            V to = V.Lerp(Of(a), Of(b), t);
            foreach (var (p, i) in Members[at]) moves[Parts[p]][i] = to;
        }
    }

    // The point on the other side of the face. The two sides are only nearly alike, so take the closest that faces the same way.
    public int[] Mirror()
    {
        if (mirror != null) return mirror;
        var result = new int[Rest.Length];
        foreach (var kind in Enum.GetValues<FaceLayer>())
        {
            var ids = Enumerable.Range(0, Rest.Length).Where(c => Layer[c] == kind).ToArray();
            if (ids.Length == 0) continue;
            var cells = ids.ToLookup(c => Cell(Rest[c]));
            foreach (int c in ids)
            {
                V at = Flip(Rest[c]), n = Facing[c] with { X = -Facing[c].X }; var (x, y, z) = Cell(at);
                float best = float.MaxValue; int found = -1;
                for (int ring = 1; ring < 12 && found < 0; ring++)
                    for (int i = -ring; i <= ring; i++) for (int j = -ring; j <= ring; j++) for (int k = -ring; k <= ring; k++)
                        foreach (int o in cells[(x + i, y + j, z + k)])
                        {
                            float d = V.Distance(Rest[o], at) + .002f * (1 - V.Dot(Facing[o], n));
                            if (d < best) { best = d; found = o; }
                        }
                result[c] = found < 0 ? c : found;
            }
        }
        return mirror = result;
    }
    static (int, int, int) Cell(V v) => ((int)MathF.Floor(v.X / CellSize), (int)MathF.Floor(v.Y / CellSize), (int)MathF.Floor(v.Z / CellSize));
    public V Flip(V v) => v with { X = 2 * Middle - v.X };

    // Reads a sculpted expression as one move for every net point, or explains why it cannot be edited here.
    public V[] Read(OwnExpression e)
    {
        var moves = new V[Rest.Length];
        foreach (var (name, part) in e.Sculpt ?? [])
        {
            int k = Array.FindIndex(Parts, p => p.Name == name);
            if (k < 0 || !part.Fits(Parts[k])) throw new InvalidOperationException($"The sculpting on {e.Name} was made on a different face mesh. Clear its sculpting before sculpting it here.");
            for (int i = 0; i < part.Points.Length; i++)
                if (Point[k][part.Points[i]] is >= 0 and var c && Members[c][0] == (k, part.Points[i]))
                    moves[c] = new(part.Moves[3 * i], part.Moves[3 * i + 1], part.Moves[3 * i + 2]);
        }
        return moves;
    }
    // Every point that shares a spot gets exactly the same move, which is what keeps the seams closed.
    public void Write(OwnExpression e, V[] moves)
    {
        var sculpt = new Dictionary<string, SculptedPart>();
        V Tidy(V v) => new(MathF.Round(v.X, 6), MathF.Round(v.Y, 6), MathF.Round(v.Z, 6));
        for (int k = 0; k < Parts.Length; k++)
        {
            var points = new List<int>(); var numbers = new List<float>();
            for (int i = 0; i < Point[k].Length; i++)
            {
                if (Point[k][i] < 0) continue;
                V v = Tidy(moves[Point[k][i]]);
                if (v == V.Zero) continue;
                points.Add(i); numbers.Add(v.X); numbers.Add(v.Y); numbers.Add(v.Z);
            }
            if (points.Count > 0) sculpt[Parts[k].Name] = new() { Count = Parts[k].Vertices.Length, Mesh = SculptedPart.Print(Parts[k]), Points = [.. points], Moves = [.. numbers] };
        }
        e.Sculpt = sculpt.Count == 0 ? null : sculpt;
    }
    public OwnExpression MirrorCopy(OwnExpression e, string name)
    {
        var copy = new OwnExpression { Name = name };
        foreach (var m in e.Mix)
        {
            string shape = m.Shape.EndsWith("_L") ? m.Shape[..^2] + "_R" : m.Shape.EndsWith("_R") ? m.Shape[..^2] + "_L" : m.Shape;
            copy.SetWeight(shape, m.Side == ShapePart.Left ? ShapePart.Right : m.Side == ShapePart.Right ? ShapePart.Left : m.Side, m.Weight);
        }
        if (e.Sculpt == null) return copy;
        var from = Read(e); var other = Mirror();
        var to = from.Select((_, c) => from[other[c]] with { X = -from[other[c]].X }).ToArray();
        Straighten(to); Write(copy, to);
        return copy;
    }
}

public enum FaceBrushKind { Move, Smooth, Inflate, Deflate, Erase }
public enum FaceBrushOn { Everything, Brows, Lashes, Eyes, Mouth }
public sealed record FaceBrushOptions(float Radius, bool Mirror = false, bool BothLips = false, FaceBrushOn On = FaceBrushOn.Everything, float Strength = .5f);

// Sculpts one expression on the character as it stands. The rig must be up to date with the scene.
// Everything is worked out on the unposed face wearing the expression at full strength, and drags
// are turned back through the skeleton, so a turned head sculpts exactly like a straight one.
public sealed class FaceBrush
{
    readonly FaceMesh mesh;
    readonly OwnExpression target;
    readonly V[] mix, own, shape;
    readonly M[] pose;
    readonly List<(int Skin, float Share)>[] follows;
    // A drag in progress: how strongly each point follows it on this side and on the mirrored one.
    float[]? here, there; V[]? start; M toFace;

    public FaceBrush(Rig rig, OwnExpression target, bool correction)
    {
        if (rig.BuiltInShapes.Length == 0 || !rig.FaceParts.Any()) throw new InvalidOperationException("This character's face has no shapes that can move, so it cannot be sculpted into an expression.");
        mesh = rig.Face3D; this.target = target;
        var moves = rig.FaceParts.ToDictionary(p => p, p => new V[p.Vertices.Length]);
        if (correction) rig.MixInto(moves, [new(target.Name, 1)], rig.BuiltInShapes, (p, m) => rig.BuiltInMoves(p)[m]);
        else rig.MixInto(moves, target.Mix, rig.BuiltInShapes, (p, m) => p.Morphs[m]);
        mix = mesh.Members.Select(m => moves[mesh.Parts[m[0].Part]][m[0].Point]).ToArray();
        own = mesh.Read(target);
        shape = new V[mix.Length];
        for (int c = 0; c < shape.Length; c++) shape[c] = mesh.Rest[c] + mix[c] + own[c];
        var bones = rig.Base.Select((b, i) => rig.Inverse[i] * rig.World[b.Name]).ToArray();
        pose = mesh.Members.Select(m =>
        {
            var (k, i) = m[0]; var p = mesh.Parts[k]; M sum = default;
            for (int j = 4 * i; j < 4 * i + 4; j++) if (p.Weights[j] != 0) sum += bones[p.Bones[j]] * p.Weights[j];
            return sum;
        }).ToArray();
        follows = Follow();
    }

    V World(int c) => V.Transform(shape[c], pose[c]);
    float SizeAt(int c) => MathF.Cbrt(MathF.Abs(pose[c].GetDeterminant()));

    // Finds the skin under a spot on the screen, through hair and anything else in front of it.
    public (int[] Face, V World)? Pick(Func<V, V> project, float x, float y)
    {
        var seen = mesh.Rest.Select((_, c) => mesh.Layer[c] == FaceLayer.Skin ? project(World(c)) : default).ToArray();
        (int[], V)? best = null; float nearest = float.MinValue;
        foreach (var f in mesh.Skin)
        {
            V a = seen[f[0]], b = seen[f[1]], c = seen[f[2]];
            if (x < MathF.Min(a.X, MathF.Min(b.X, c.X)) || x > MathF.Max(a.X, MathF.Max(b.X, c.X)) || y < MathF.Min(a.Y, MathF.Min(b.Y, c.Y)) || y > MathF.Max(a.Y, MathF.Max(b.Y, c.Y))) continue;
            float area = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
            if (MathF.Abs(area) < 1e-6f) continue;
            float v = ((x - a.X) * (c.Y - a.Y) - (c.X - a.X) * (y - a.Y)) / area, w = ((b.X - a.X) * (y - a.Y) - (x - a.X) * (b.Y - a.Y)) / area;
            if (v < -.001f || w < -.001f || v + w > 1.001f) continue;
            float z = a.Z + v * (b.Z - a.Z) + w * (c.Z - a.Z);
            if (z <= nearest) continue;
            nearest = z; best = (f, World(f[0]) * (1 - v - w) + World(f[1]) * v + World(f[2]) * w);
        }
        return best;
    }

    // The nearest spot on the skin to a place in the scene, on the unposed face.
    (int[] Face, V At) Locate(V world)
    {
        int[] face = mesh.Skin[0]; V spot = default; float best = float.MaxValue;
        foreach (var f in mesh.Skin)
        {
            V a = World(f[0]), b = World(f[1]), c = World(f[2]);
            // Skip what cannot be nearer before the exact test.
            float reach = MathF.Max(V.Distance(a, b), V.Distance(a, c));
            if (V.Distance(world, a) - reach > best) continue;
            var (u, v, w) = Nearest(world, a, b, c);
            float d = V.Distance(world, a * u + b * v + c * w);
            if (d < best) { best = d; face = f; spot = shape[f[0]] * u + shape[f[1]] * v + shape[f[2]] * w; }
        }
        if (best > .05f) throw new InvalidOperationException($"That spot is {best * 100:0} cm from the face. Use: expression spots NAME   to see where parts of the face are.");
        return (face, spot);
    }
    static (float, float, float) Nearest(V p, V a, V b, V c)
    {
        V ab = b - a, ac = c - a, ap = p - a;
        float d1 = V.Dot(ab, ap), d2 = V.Dot(ac, ap);
        if (d1 <= 0 && d2 <= 0) return (1, 0, 0);
        V bp = p - b; float d3 = V.Dot(ab, bp), d4 = V.Dot(ac, bp);
        if (d3 >= 0 && d4 <= d3) return (0, 1, 0);
        float vc = d1 * d4 - d3 * d2;
        if (vc <= 0 && d1 >= 0 && d3 <= 0) { float t = d1 - d3 > 0 ? d1 / (d1 - d3) : 0; return (1 - t, t, 0); }
        V cp = p - c; float d5 = V.Dot(ab, cp), d6 = V.Dot(ac, cp);
        if (d6 >= 0 && d5 <= d6) return (0, 0, 1);
        float vb = d5 * d2 - d1 * d6;
        if (vb <= 0 && d2 >= 0 && d6 <= 0) { float t = d2 - d6 > 0 ? d2 / (d2 - d6) : 0; return (1 - t, 0, t); }
        float va = d3 * d6 - d5 * d4;
        if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0) { float all = d4 - d3 + (d5 - d6), t = all > 0 ? (d4 - d3) / all : 0; return (0, 1 - t, t); }
        float sum = va + vb + vc;
        return sum > 0 ? (va / sum, vb / sum, vc / sum) : (1, 0, 0);
    }

    // Which skin carries each point that is not skin. Brows, lashes and a drawn mouth lie on the skin
    // and ride on it. Lining and whites hang from the rim. Teeth, tongue and irises belong to nothing.
    List<(int, float)>[] Follow()
    {
        var result = new List<(int, float)>[mesh.Rest.Length];
        var skin = Enumerable.Range(0, mesh.Rest.Length).Where(c => mesh.Layer[c] == FaceLayer.Skin).ToArray();
        for (int c = 0; c < result.Length; c++)
        {
            var list = result[c] = [];
            var layer = mesh.Layer[c];
            if (layer == FaceLayer.Skin) { list.Add((c, 1)); continue; }
            var (rim, share) = mesh.Hangs[c];
            if (rim >= 0) { if (share > 0) list.Add((rim, share)); continue; }
            if (rim == -2 || layer is FaceLayer.Eye or FaceLayer.White) continue;
            int near = -1; float best = float.MaxValue;
            foreach (int s in skin) if (V.DistanceSquared(shape[s], shape[c]) is var d && d < best) { best = d; near = s; }
            if (near < 0) continue;
            best = float.MaxValue; int[]? on = null; (float, float, float) at = default;
            foreach (int t in mesh.SkinAround[near])
            {
                var f = mesh.Skin[t]; var (u, v, w) = Nearest(shape[c], shape[f[0]], shape[f[1]], shape[f[2]]);
                float d = V.DistanceSquared(shape[c], shape[f[0]] * u + shape[f[1]] * v + shape[f[2]] * w);
                if (d < best) { best = d; on = f; at = (u, v, w); }
            }
            if (on != null) { list.Add((on[0], at.Item1)); list.Add((on[1], at.Item2)); list.Add((on[2], at.Item3)); }
        }
        return result;
    }

    static bool Chosen(FaceLayer layer, FaceBrushOn on) => on switch
    {
        FaceBrushOn.Brows => layer == FaceLayer.Brow, FaceBrushOn.Lashes => layer == FaceLayer.Line,
        FaceBrushOn.Eyes => layer is FaceLayer.Eye or FaceLayer.White, FaceBrushOn.Mouth => layer == FaceLayer.Mouth, _ => layer == FaceLayer.Skin
    };

    // How strongly each point feels a brush held at this spot of the unposed face. The distance runs
    // along the skin, so one lip can be pulled without the other and nothing behind the face is reached.
    float[] Reach(int[] face, V at, float radius, FaceBrushOptions o)
    {
        var felt = new float[shape.Length];
        if (o.On != FaceBrushOn.Everything)
        {
            for (int c = 0; c < felt.Length; c++)
            {
                if (!Chosen(mesh.Layer[c], o.On)) continue;
                V away = shape[c] - at;
                // Parts inside the mouth and the eyes lie well behind the skin that was pointed at.
                felt[c] = 1 - FaceMesh.Smooth((o.On is FaceBrushOn.Mouth or FaceBrushOn.Eyes ? new Vector2(away.X, away.Y).Length() : away.Length()) / radius);
            }
            return felt;
        }
        V n = mesh.Facing[face[0]] + mesh.Facing[face[1]] + mesh.Facing[face[2]];
        float[]? far = o.BothLips ? null : mesh.Walk(face.Select(c => (c, V.Distance(shape[c], at))), radius * 1.4f, c => mesh.Layer[c] == FaceLayer.Skin, shape).Far;
        for (int c = 0; c < felt.Length; c++)
        {
            if (mesh.Layer[c] != FaceLayer.Skin) continue;
            float d = V.Distance(shape[c], at);
            // Walking the edges of triangles is up to a third longer than walking straight.
            if (far != null) d = MathF.Max(d, far[c] / 1.35f);
            else if (V.Dot(mesh.Facing[c], n) < 0) continue;
            felt[c] = (1 - FaceMesh.Smooth(d / radius)) * mesh.Free[c];
        }
        return felt;
    }
    (float[] Here, float[]? There, int Hit) Both(V world, FaceBrushOptions o)
    {
        if (!(o.Radius is > .0005f and <= .3f)) throw new InvalidOperationException("Use a brush radius from 0.001 to 0.3 metres. 0.02 is about the width of half a mouth.");
        var (face, at) = Locate(world);
        int hit = face.MinBy(c => V.Distance(shape[c], at));
        float radius = o.Radius / MathF.Max(1e-4f, SizeAt(hit));
        var here = Reach(face, at, radius, o);
        if (!o.Mirror) return (here, null, hit);
        V over = mesh.Flip(at);
        var other = mesh.Skin.MinBy(f => { var (u, v, w) = Nearest(over, shape[f[0]], shape[f[1]], shape[f[2]]); return V.DistanceSquared(over, shape[f[0]] * u + shape[f[1]] * v + shape[f[2]] * w); })!;
        return (here, Reach(other, over, radius, o), hit);
    }

    // Starts a drag. The points under the brush are chosen once and keep following it.
    public void Grab(V world, FaceBrushOptions o)
    {
        (here, there, int hit) = Both(world, o);
        if (!M.Invert(pose[hit], out toFace)) throw new InvalidOperationException("The head is scaled to nothing, so the face cannot be sculpted.");
        start = [.. own]; onlyFloating = o.On is FaceBrushOn.Brows or FaceBrushOn.Lashes;
    }
    bool onlyFloating;
    // Moves what was grabbed by this much from where the drag began, so going back undoes it exactly.
    public void Drag(V world)
    {
        if (here == null || start == null) return;
        V by = V.TransformNormal(world, toFace), over = by with { X = -by.X };
        var moves = new V[own.Length];
        for (int c = 0; c < moves.Length; c++)
        {
            float a = here[c], b = there?[c] ?? 0;
            if (a + b > 0) moves[c] = (by * a + over * b) / MathF.Max(1, a + b);
        }
        Give(moves, start);
        if (onlyFloating) Rest(moves);
        Store();
    }

    // One touch of the other brushes.
    public void Dab(V world, FaceBrushKind kind, FaceBrushOptions o)
    {
        if (kind == FaceBrushKind.Move) throw new ArgumentException("Use Grab and Drag to move.");
        var (a, b, _) = Both(world, o);
        var felt = a.Select((v, c) => MathF.Max(v, b?[c] ?? 0) * Math.Clamp(o.Strength, 0, 1)).ToArray();
        var before = own.ToArray(); var moves = new V[own.Length];
        if (kind == FaceBrushKind.Erase)
        {
            for (int c = 0; c < own.Length; c++)
            {
                float w = felt[c];
                if (o.On == FaceBrushOn.Everything && mesh.Layer[c] != FaceLayer.Skin)
                {
                    // What was moved on its own has to come back too, so ask how near it is instead.
                    w = follows[c].Sum(f => f.Share * felt[f.Skin]);
                    if (follows[c].Count == 0 && own[c] != V.Zero) w = Nearby(c, felt);
                }
                own[c] *= 1 - w;
                if (own[c].Length() < 2e-6f) own[c] = V.Zero;
            }
            mesh.Straighten(own); Reshape(); Store();
            return;
        }
        V[] facing = kind == FaceBrushKind.Smooth ? [] : Normals();
        for (int c = 0; c < moves.Length; c++)
        {
            if (felt[c] == 0) continue;
            if (kind != FaceBrushKind.Smooth) { moves[c] = facing[c] * (felt[c] * .0012f * (kind == FaceBrushKind.Inflate ? 1 : -1)); continue; }
            // Evens out how far neighbours moved, not the face itself, so a nose stays a nose.
            V sum = default; float all = 0;
            foreach (var (n, length) in mesh.Links[c])
                if (mesh.Layer[n] == mesh.Layer[c]) { sum += (mix[n] + before[n]) / length; all += 1 / length; }
            if (all > 0) moves[c] = (sum / all - mix[c] - before[c]) * felt[c];
        }
        Give(moves, before); Store();
    }
    float Nearby(int c, float[] felt)
    {
        int near = -1; float best = float.MaxValue;
        for (int s = 0; s < felt.Length; s++)
            if (mesh.Layer[s] == FaceLayer.Skin && new Vector2(shape[s].X - shape[c].X, shape[s].Y - shape[c].Y).LengthSquared() is var d && d < best && shape[s].Z > shape[c].Z - .005f) { best = d; near = s; }
        return near < 0 ? 0 : felt[near];
    }

    // Moves the skin (or the chosen parts alone) and carries everything that rides on it.
    void Give(V[] moves, V[] from)
    {
        bool skin = false;
        for (int c = 0; c < moves.Length && !skin; c++) skin = mesh.Layer[c] == FaceLayer.Skin && moves[c] != V.Zero;
        if (skin)
        {
            mesh.Straighten(moves);
            for (int c = 0; c < moves.Length; c++)
                if (mesh.Layer[c] != FaceLayer.Skin) { V sum = default; foreach (var (s, share) in follows[c]) sum += moves[s] * share; moves[c] = sum; }
        }
        for (int c = 0; c < own.Length; c++)
        {
            V v = from[c] + moves[c];
            own[c] = v.Length() > .3f ? V.Normalize(v) * .3f : v;
        }
        Reshape();
    }
    void Reshape() { for (int c = 0; c < shape.Length; c++) shape[c] = mesh.Rest[c] + mix[c] + own[c]; }

    // A brow slid over the forehead keeps the same small gap to it instead of sinking in.
    void Rest(V[] moves)
    {
        var front = mesh.Skin.Where(f => (mesh.Facing[f[0]] + mesh.Facing[f[1]] + mesh.Facing[f[2]]).Z > 0).ToArray();
        float? Skin(V p)
        {
            float? best = null;
            foreach (var f in front)
            {
                V a = shape[f[0]], b = shape[f[1]], c = shape[f[2]];
                float area = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
                if (area == 0) continue;
                float v = ((p.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (p.Y - a.Y)) / area, w = ((b.X - a.X) * (p.Y - a.Y) - (p.X - a.X) * (b.Y - a.Y)) / area;
                if (v < 0 || w < 0 || v + w > 1) continue;
                float z = a.Z + v * (b.Z - a.Z) + w * (c.Z - a.Z);
                if (best == null || z > best) best = z;
            }
            return best;
        }
        for (int c = 0; c < moves.Length; c++)
        {
            if (moves[c] == V.Zero) continue;
            V was = mesh.Rest[c] + mix[c] + start![c], now = shape[c];
            // The part of the drag towards or away from the face is left alone.
            if (Skin(was) is { } z0 && Skin(now) is { } z1) own[c].Z += Math.Clamp(z1 - z0, -.03f, .03f);
        }
        Reshape();
    }
    V[] Normals()
    {
        var n = new V[shape.Length];
        foreach (var f in mesh.Skin) { V x = V.Cross(shape[f[1]] - shape[f[0]], shape[f[2]] - shape[f[0]]); foreach (int c in f) n[c] += x; }
        for (int c = 0; c < n.Length; c++) n[c] = mesh.Layer[c] == FaceLayer.Skin && n[c].LengthSquared() > 1e-20f ? V.Normalize(n[c]) : mesh.Facing[c];
        return n;
    }
    void Store() => mesh.Write(target, own);

    // Parts of the face by name, as places in the scene, for sculpting without a mouse.
    public Dictionary<string, V> Spots(Rig rig)
    {
        var spots = new Dictionary<string, V>();
        var skin = Enumerable.Range(0, mesh.Rest.Length).Where(c => mesh.Layer[c] == FaceLayer.Skin).ToArray();
        // Whatever the expression does to it, "chin" means the same point of the mesh, so look on the plain face.
        int Front(float x, float y) => skin.Where(c => mesh.Facing[c].Z > .1f).MinBy(c => new Vector2(mesh.Rest[c].X - x, mesh.Rest[c].Y - y).LengthSquared() - (mesh.Rest[c].Z > 0 ? 1e-6f : 0));
        void Put(string name, float x, float y) => spots[name] = World(Front(x, y));
        int[] Of(FaceLayer layer) => [.. Enumerable.Range(0, mesh.Rest.Length).Where(c => mesh.Members[c].Any(m => mesh.Parts[m.Part].Name.Contains(layer switch { FaceLayer.Mouth => "mouth", FaceLayer.White => "white", _ => "brow" })))];
        float mid = mesh.Middle;
        var mouth = Of(FaceLayer.Mouth); if (mouth.Any(c => mesh.Layer[c] == FaceLayer.Skin)) mouth = [.. mouth.Where(c => mesh.Layer[c] == FaceLayer.Skin)];
        var white = Of(FaceLayer.White); var brow = Of(FaceLayer.Brow);
        if (mouth.Length == 0 || white.Length == 0) return spots;
        float half = mouth.Max(c => MathF.Abs(mesh.Rest[c].X - mid)), line = mouth.Average(c => mesh.Rest[c].Y), eye = white.Average(c => mesh.Rest[c].Y), span = eye - line;
        Put("mouth", mid, line); Put("upperLip", mid, line + .10f * span); Put("lowerLip", mid, line - .10f * span);
        Put("chin", mid, line - .52f * span);
        spots["nose"] = World(skin.Where(c => MathF.Abs(mesh.Rest[c].X - mid) < .3f * half && mesh.Rest[c].Y > line + .15f * span && mesh.Rest[c].Y < eye).MaxBy(c => mesh.Rest[c].Z));
        foreach (var (side, name) in new[] { (1, "left"), (-1, "right") })
        {
            float corner = mouth.Where(c => (mesh.Rest[c].X - mid) * side > .9f * half).Select(c => mesh.Rest[c].Y).DefaultIfEmpty(line).Average();
            Put(name + "MouthCorner", mid + side * half, corner);
            var w = white.Where(c => (mesh.Rest[c].X - mid) * side > 0).Select(c => mesh.Rest[c]).ToArray();
            if (w.Length == 0) continue;
            float x = w.Average(v => v.X), top = w.Max(v => v.Y), low = w.Min(v => v.Y);
            Put(name + "Cheek", mid + (x - mid) * 1.1f, line + .42f * span);
            Put(name + "UpperLid", x, top + .06f * span); Put(name + "LowerLid", x, low - .06f * span);
            var b = brow.Where(c => (mesh.Rest[c].X - mid) * side > 0).Select(c => mesh.Rest[c]).ToArray();
            if (b.Length == 0) continue;
            float inner = b.Min(v => MathF.Abs(v.X - mid)), outer = b.Max(v => MathF.Abs(v.X - mid));
            foreach (var (part, t) in new[] { ("InnerBrow", .12f), ("Brow", .5f), ("OuterBrow", .88f) })
            {
                float at = inner + t * (outer - inner); var near = b.Where(v => MathF.Abs(MathF.Abs(v.X - mid) - at) < .15f * (outer - inner)).ToArray();
                Put(name + part, mid + side * at, near.Length == 0 ? b.Average(v => v.Y) : near.Average(v => v.Y));
            }
        }
        return spots;
    }
}
