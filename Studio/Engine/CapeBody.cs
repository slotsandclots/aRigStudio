namespace Studio;

// The shape a simulated cape lands on: closed tubes for the trunk and head, each arm and each leg,
// cut from the dressed body before posing. Every point follows the joints of the skin it was
// measured on, so the tubes bend where the body bends. Cloth handles a few smooth closed shapes
// far better than the real mesh, which has folds, seams and holes under the clothes.
internal sealed class CapeBody
{
    public readonly List<V> Points = [];
    // Four joints and their shares per point, in the order of the rig's own weights.
    public readonly List<ushort> Bones = [];
    public readonly List<float> Weights = [];
    public readonly List<int[]> Faces = [];
    // Where each tube's points begin.
    public readonly List<int> Tubes = [];

    static readonly string[] Close = ["skin", "top", "jacket", "bodysuit", "corset", "shorts", "underwear", "sleeves", "gloves", "socks", "stockings", "tights"];
    // Things that stand or hang away from the body would hold the cape off it.
    static readonly string[] Loose = ["hair", "skirt", "acc_", "trim", "lace", "lacing", "halter", "hardware", "grommets", "strap", "shoe"];
    static bool Worn(Surface s) => Close.Any(s.Name.Contains) && !Loose.Any(s.Name.Contains);

    internal static CapeBody? Measure(Rig rig, bool arms = true)
    {
        var parts = rig.Parts.Where(s => Worn(s) && s.Weights.Length == s.Vertices.Length * 4).ToArray();
        if (parts.Length == 0) return null;
        var body = new CapeBody();
        var parents = rig.Base.ToDictionary(b => b.Name, b => b.Parent);
        bool Below(string bone, string ancestor)
        {
            for (int guard = 0; bone != "" && guard <= parents.Count; guard++)
            {
                if (bone == ancestor) return true;
                bone = parents.GetValueOrDefault(bone, "");
            }
            return false;
        }
        bool[] Under(params string[] roots) => rig.Base.Select(b => roots.Any(r => Below(b.Name, r))).ToArray();

        // The trunk is everything but the arms, from below the hips to the crown. It shares the
        // blended skin of the shoulders with the arm tubes, so they overlap and leave no gap there.
        var reaching = Under("leftUpperArm", "rightUpperArm");
        if (rig.Rest.TryGetValue("hips", out var hips))
        {
            var trunk = Triangles(parts, share => share < .85f, reaching);
            float top = trunk.SelectMany(t => new[] { t.A, t.B, t.C }).Select(t => t.Part.Vertices[t.Index].Y).DefaultIfEmpty(hips.Y).Max();
            body.Tube(trunk, [new(0, hips.Y - .09f, 0), new(0, top - .004f, 0)], .025f, 28);
        }
        foreach (string side in new[] { "left", "right" })
        {
            if (arms) Limb(side + "UpperArm", side + "LowerArm", side + "Hand", .035f, 14);
            Limb(side + "UpperLeg", side + "LowerLeg", side + "Foot", .06f, 14);
        }
        return body.Points.Count == 0 ? null : body;

        void Limb(string from, string bend, string end, float step, int around)
        {
            if (!rig.Rest.TryGetValue(from, out var a) || !rig.Rest.TryGetValue(bend, out var b) || !rig.Rest.TryGetValue(end, out var c)) return;
            var limb = Triangles(parts, share => share >= .15f, Under(from));
            V along = V.Normalize(b - a);
            if (!float.IsFinite(along.X)) return;
            var path = new List<V> { a - along * .05f, b, c };
            // Hands reach the cape, feet never do.
            if (end.EndsWith("Hand") && V.Distance(b, c) > 1e-4f)
            {
                along = V.Normalize(c - b);
                float reach = limb.SelectMany(t => new[] { t.A, t.B, t.C }).Select(t => V.Dot(t.Part.Vertices[t.Index] - c, along)).DefaultIfEmpty().Max();
                if (reach > .02f) path.Add(c + along * (reach - .004f));
            }
            body.Tube(limb, path, step, around);
        }
    }

    readonly record struct Corner(Surface Part, int Index);
    readonly record struct Triangle(Corner A, Corner B, Corner C);

    static List<Triangle> Triangles(Surface[] parts, Func<float, bool> belongs, bool[] bones)
    {
        var list = new List<Triangle>();
        foreach (var s in parts)
        {
            float Share(int i)
            {
                float sum = 0;
                for (int k = i * 4; k < i * 4 + 4; k++) if (s.Bones[k] < bones.Length && bones[s.Bones[k]]) sum += s.Weights[k];
                return sum;
            }
            var mine = Enumerable.Range(0, s.Vertices.Length).Select(i => belongs(Share(i))).ToArray();
            for (int t = 0; t + 2 < s.Indices.Length; t += 3)
            {
                int a = s.Indices[t], b = s.Indices[t + 1], c = s.Indices[t + 2];
                if ((mine[a] ? 1 : 0) + (mine[b] ? 1 : 0) + (mine[c] ? 1 : 0) >= 2) list.Add(new(new(s, a), new(s, b), new(s, c)));
            }
        }
        return list;
    }

    // Slices the triangles across the path at even steps and joins the outlines into one tube.
    void Tube(List<Triangle> triangles, List<V> path, float step, int around)
    {
        int first = Points.Count, rings = 0;
        for (int leg = 0; leg + 1 < path.Count; leg++)
        {
            V from = path[leg], to = path[leg + 1];
            float length = V.Distance(from, to);
            if (!(length > 1e-3f)) continue;
            V along = (to - from) / length;
            // Turning always runs the same way about the path, which keeps the faces pointing out.
            V side = V.Normalize(V.Cross(MathF.Abs(along.Y) > .7f ? V.UnitZ : V.UnitY, along)), up = V.Cross(along, side);
            int count = Math.Max(1, (int)MathF.Ceiling(length / step));
            for (int i = 0; i < count || i == count && leg + 2 == path.Count; i++)
                if (Ring(triangles, from + along * (length * i / count), along, side, up, around)) rings++;
        }
        if (rings < 2)
        {
            Points.RemoveRange(first, Points.Count - first);
            Bones.RemoveRange(first * 4, Bones.Count - first * 4);
            Weights.RemoveRange(first * 4, Weights.Count - first * 4);
            return;
        }
        Tubes.Add(first);
        for (int r = 1; r < rings; r++)
            for (int k = 0; k < around; k++)
            {
                int low = first + (r - 1) * around, next = (k + 1) % around;
                Faces.Add([low + k, low + next, low + around + next, low + around + k]);
            }
        Faces.Add(Enumerable.Range(first, around).Reverse().ToArray());
        Faces.Add(Enumerable.Range(first + (rings - 1) * around, around).ToArray());
    }

    bool Ring(List<Triangle> triangles, V origin, V along, V side, V up, int around)
    {
        var cuts = new List<(Vector2 P, Vector2 Q, Corner Near, Corner Far)>();
        foreach (var t in triangles)
        {
            float a = Height(t.A), b = Height(t.B), c = Height(t.C);
            if (a > 0 == b > 0 && b > 0 == c > 0) continue;
            // The corner alone on its side of the slice has both cut edges.
            var (tip, p, q, ht, hp, hq) = b > 0 == c > 0 ? (t.A, t.B, t.C, a, b, c) : a > 0 == c > 0 ? (t.B, t.C, t.A, b, c, a) : (t.C, t.A, t.B, c, a, b);
            Vector2 flat = Flat(tip), one = Vector2.Lerp(flat, Flat(p), ht / (ht - hp)), two = Vector2.Lerp(flat, Flat(q), ht / (ht - hq));
            cuts.Add((one, two, ht / (ht - hp) < .5f ? tip : p, ht / (ht - hq) < .5f ? tip : q));
        }
        if (cuts.Count < 3) return false;
        Vector2 low = new(float.MaxValue), high = new(float.MinValue);
        foreach (var cut in cuts) { low = Vector2.Min(low, Vector2.Min(cut.P, cut.Q)); high = Vector2.Max(high, Vector2.Max(cut.P, cut.Q)); }
        Vector2 centre = (low + high) / 2;

        var reach = new float[around];
        var skin = new Corner[around];
        for (int k = 0; k < around; k++)
        {
            Vector2 ray = new(MathF.Cos(MathF.Tau * k / around), MathF.Sin(MathF.Tau * k / around));
            foreach (var cut in cuts)
            {
                Vector2 p = cut.P - centre, d = cut.Q - cut.P;
                float across = ray.X * d.Y - ray.Y * d.X;
                if (MathF.Abs(across) < 1e-12f) continue;
                float far = (p.X * d.Y - p.Y * d.X) / across, share = (p.X * ray.Y - p.Y * ray.X) / across;
                // The outermost layer wins: clothes over skin.
                if (share is >= 0 and <= 1 && far > reach[k]) { reach[k] = far; skin[k] = share < .5f ? cut.Near : cut.Far; }
            }
        }
        if (reach.Count(r => r > 0) < around / 2) return false;
        // Close gaps, such as an armpit, from the outline on both sides of them.
        var found = Enumerable.Range(0, around).Where(k => reach[k] > 0).ToArray();
        for (int k = 0; k < around; k++)
        {
            var source = skin[k];
            float r = reach[k];
            if (r == 0)
            {
                int before = found.MinBy(f => (k - f + around) % around), after = found.MinBy(f => (f - k + around) % around);
                int back = (k - before + around) % around, on = (after - k + around) % around;
                r = float.Lerp(reach[before], reach[after], back / (float)(back + on));
                source = skin[back <= on ? before : after];
            }
            float angle = MathF.Tau * k / around;
            Points.Add(origin + side * (centre.X + r * MathF.Cos(angle)) + up * (centre.Y + r * MathF.Sin(angle)));
            Bones.AddRange(source.Part.Bones.AsSpan(source.Index * 4, 4));
            Weights.AddRange(source.Part.Weights.AsSpan(source.Index * 4, 4));
        }
        return true;

        float Height(Corner c) => V.Dot(c.Part.Vertices[c.Index] - origin, along);
        Vector2 Flat(Corner c) { V v = c.Part.Vertices[c.Index] - origin; return new(V.Dot(v, side), V.Dot(v, up)); }
    }
}
