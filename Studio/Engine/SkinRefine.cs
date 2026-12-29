namespace Studio;

/// <summary>
/// Doubles the detail of the skin and rounds it, so outlines are curves and not a chain of straight edges.
/// Every edge gets a new middle point, pushed out along the curve its two ends describe (a PN triangle).
/// </summary>
internal static class SkinRefine
{
    internal static void Apply(Rig rig, float above = float.NegativeInfinity, bool finish = false, bool faceOnly = false, float below = float.PositiveInfinity)
    {
        var parts = rig.Parts.Where(p => p.Name is "skin_body" or "face_skin").ToArray();
        // Copies of a point, on both sides of a texture seam or of the line where the face meets the neck,
        // share one number and one direction. Their edges then get the same middle, and nothing opens.
        var known = new Dictionary<(int, int, int), int>();
        var place = new List<V>();
        // The upper and lower lips can be closer than our seam tolerance
        // at rest, yet move in opposite directions during speech.
        var lining = rig.Parts.Find(p => p.Name == "face_mouth");
        var rim = lining?.Indices.Select(i => lining.Vertices[i]).ToHashSet();
        var exact = new Dictionary<V, int>();
        int Point(V p)
        {
            if (rim?.Contains(p) == true)
            {
                if (exact.TryGetValue(p, out int id)) return id;
                exact[p] = place.Count;
                place.Add(p);
                return place.Count - 1;
            }
            var key = ((int)MathF.Round(p.X * 20000f), (int)MathF.Round(p.Y * 20000f), (int)MathF.Round(p.Z * 20000f));
            // Two copies can fall on either side of a rounding step, so look in the steps around it too.
            for (int x = -1; x <= 1; x++) for (int y = -1; y <= 1; y++) for (int z = -1; z <= 1; z++)
                if (known.TryGetValue((key.Item1 + x, key.Item2 + y, key.Item3 + z), out int near) && V.DistanceSquared(place[near], p) < 1.6e-9f) return near;
            known[key] = place.Count;
            place.Add(p);
            return place.Count - 1;
        }
        var numbers = parts.Select(p => p.Vertices.Select(Point).ToArray()).ToArray();
        var facing = new V[place.Count];
        var uses = new Dictionary<(int, int), int>();
        for (int k = 0; k < parts.Length; k++)
        {
            var ids = parts[k].Indices;
            for (int t = 0; t + 2 < ids.Length; t += 3)
            {
                if (!Upper(parts[k], t, above, below)) continue;
                int a = numbers[k][ids[t]], b = numbers[k][ids[t + 1]], c = numbers[k][ids[t + 2]];
                V n = V.Cross(place[b] - place[a], place[c] - place[a]);
                facing[a] += n; facing[b] += n; facing[c] += n;
                foreach (var (from, to) in new[] { (a, b), (b, c), (c, a) })
                {
                    var edge = (Math.Min(from, to), Math.Max(from, to));
                    uses[edge] = uses.GetValueOrDefault(edge) + 1;
                }
            }
        }
        for (int i = 0; i < facing.Length; i++) facing[i] = facing[i].LengthSquared() > 1e-18f ? V.Normalize(facing[i]) : V.Zero;

        V Bulge(int a, int b)
        {
            // A free edge borders the eyes or the mouth, which keep their straight edges.
            if (uses.GetValueOrDefault((Math.Min(a, b), Math.Max(a, b))) != 2) return V.Zero;
            // Sharp folds, such as lids and between fingers, stay folds.
            float round = Math.Clamp((V.Dot(facing[a], facing[b]) - .1f) / .4f, 0f, 1f);
            V along = place[b] - place[a];
            V push = -(V.Dot(along, facing[a]) * facing[a] - V.Dot(along, facing[b]) * facing[b]) / 8f * round;
            float most = .13f * along.Length(), length = push.Length();
            return length > most ? push * (most / length) : push;
        }

        for (int k = 0; k < parts.Length; k++) Split(parts[k], numbers[k], Bulge, above, below, uses, place);
        // Flat anime shading turns every wobble in the surface directions into a ragged shadow edge, so even them out.
        if (finish || faceOnly) SmoothNormals(rig, parts, Point, () => place.Count, faceOnly);
        if (finish || below < float.PositiveInfinity) return;
        // The rounder forehead stands out a little further. Keep the brows in front of it in every expression.
        if (rig.Parts.Find(p => p.Name == "face_brow") is { } brow)
            foreach (int i in brow.Indices.Distinct()) brow.Vertices[i] = brow.Original[i] = brow.Vertices[i] + new V(0, 0, .0018f);
    }

    static void SmoothNormals(Rig rig, Surface[] parts, Func<V, int> point, Func<int> known, bool faceOnly)
    {
        var numbers = parts.Select(p => p.Vertices.Select(point).ToArray()).ToArray();
        int count = known();
        var normal = new V[count];
        // Behind the arm the surface folds in and out, and flat shading turns that into a ragged patch.
        bool[] hand = new bool[count], back = new bool[count];
        float armY = rig.Rest["leftUpperArm"].Y, armX = MathF.Abs(rig.Rest["leftUpperArm"].X);
        var near = new HashSet<int>[count];
        float wrist = MathF.Abs(rig.Rest["leftHand"].X) - .01f;
        for (int k = 0; k < parts.Length; k++)
        {
            var ids = parts[k].Indices;
            for (int t = 0; t < ids.Length; t++)
            {
                int a = numbers[k][ids[t]], b = numbers[k][ids[t % 3 == 2 ? t - 2 : t + 1]];
                if (a == b) continue;
                (near[a] ??= []).Add(b); (near[b] ??= []).Add(a);
                // Fingers are thin: smoothed as much as the rest, they would shade like mittens.
                if (MathF.Abs(parts[k].Vertices[ids[t]].X) > wrist) hand[a] = true;
                V at = parts[k].Vertices[ids[t]];
                if (at.Z < .02f && MathF.Abs(at.X) > armX * .4f && MathF.Abs(at.X) < armX * 1.4f && MathF.Abs(at.Y - armY) < armX) back[a] = true;
            }
            foreach (int i in ids.Distinct()) normal[numbers[k][i]] += parts[k].Normals[i];
        }
        for (int i = 0; i < count; i++) if (normal[i].LengthSquared() > 1e-12f) normal[i] = V.Normalize(normal[i]);
        if (faceOnly)
            // The body keeps its own directions, and so does the line where the face meets it.
            for (int k = 0; k < parts.Length; k++)
                if (parts[k].Name != "face_skin")
                    foreach (int i in parts[k].Indices.Distinct()) near[numbers[k][i]] = null!;
        for (int round = 0; round < 40; round++)
        {
            var next = (V[])normal.Clone();
            for (int i = 0; i < count; i++)
            {
                if (near[i] == null || round >= (hand[i] ? 2 : back[i] ? 40 : 14)) continue;
                V sum = V.Zero;
                foreach (int n in near[i]) sum += normal[n];
                sum = normal[i] + sum / near[i].Count * 1.5f;
                if (sum.LengthSquared() > 1e-12f) next[i] = V.Normalize(sum);
            }
            normal = next;
        }
        V mouth = V.Zero; float half = 0;
        if (rig.Parts.Find(p => p.Name == "face_mouth") is { } inside && parts.FirstOrDefault(p => p.Name == "face_skin") is { } face)
        {
            // The face meets the inside of the mouth along the lips.
            var edge = inside.Indices.Distinct().Select(i => inside.Vertices[i]).ToArray();
            var lips = face.Indices.Distinct().Select(i => face.Vertices[i]).Where(p => edge.Any(q => V.DistanceSquared(p, q) < 2.5e-7f)).ToHashSet();
            if (lips.Count > 0)
            {
                V low = lips.Aggregate(V.Min), high = lips.Aggregate(V.Max);
                mouth = (low + high) / 2; half = (high.X - low.X) / 2;
            }
        }
        V calm = V.Zero;
        if (faceOnly && half > 0)
        {
            // Around the lips, shade like the skin beside them. Turned straight to the viewer, they would catch the light and stand out as a pale patch.
            for (int k = 0; k < parts.Length; k++)
                if (parts[k].Name == "face_skin")
                    foreach (int i in parts[k].Indices.Distinct())
                        if (V.Distance(parts[k].Vertices[i], mouth) / half is > 1.2f and < 2f) calm += normal[numbers[k][i]];
            calm = calm.LengthSquared() > 1e-12f ? V.Normalize(calm with { X = 0 }) : V.UnitZ;
        }
        for (int k = 0; k < parts.Length; k++)
            foreach (int i in parts[k].Indices.Distinct())
            {
                if (faceOnly && near[numbers[k][i]] == null) continue;
                V n = normal[numbers[k][i]], p = parts[k].Vertices[i];
                // The lips are too small to shade in flat steps: only their drawn lines should show.
                float close = half <= 0 || parts[k].Name != "face_skin" ? 0 : 1 - Math.Clamp((V.Distance(p, mouth) / half - 1.05f) / 1.5f, 0, 1);
                if (close > 0) n = V.Normalize(V.Lerp(n, faceOnly ? V.Normalize(calm + new V(p.X / half * .22f, 0, 0)) : V.Normalize(new V(p.X * .5f, .1f * half, half * 2)), close * .92f));
                parts[k].Normals[i] = parts[k].OriginalNormals[i] = n;
            }
    }

    static bool Upper(Surface s, int t, float above, float below = float.PositiveInfinity) => Any(s, t, above) && !Any(s, t, below);
    static bool Any(Surface s, int t, float line) => s.Vertices[s.Indices[t]].Y > line || s.Vertices[s.Indices[t + 1]].Y > line || s.Vertices[s.Indices[t + 2]].Y > line;

    static void Split(Surface s, int[] number, Func<int, int, V> bulge, float above, float below, Dictionary<(int, int), int> divided, List<V> place)
    {
        // Parts share a pool of points and use a few of them. Keep only what this part needs.
        var source = new List<(int A, int B)>();
        var made = new Dictionary<(int, int), int>();
        int Take(int a, int b)
        {
            var key = (Math.Min(a, b), Math.Max(a, b));
            if (!made.TryGetValue(key, out int at)) { made[key] = at = source.Count; source.Add(key); }
            return at;
        }
        var indices = new List<int>(s.Indices.Length * 4);
        for (int t = 0; t + 2 < s.Indices.Length; t += 3)
        {
            int a = s.Indices[t], b = s.Indices[t + 1], c = s.Indices[t + 2];
            int pa = Take(a, a), pb = Take(b, b), pc = Take(c, c);
            if (!Upper(s, t, above, below))
            {
                // Next to the rounded skin, a triangle takes the new middle of the edge they share. Without it, specks show through.
                bool Has(int from, int to) => divided.ContainsKey((Math.Min(number[from], number[to]), Math.Max(number[from], number[to])));
                (int from, int to, bool cut)[] sides = [(a, b, Has(a, b)), (b, c, Has(b, c)), (c, a, Has(c, a))];
                int cuts = sides.Count(e => e.cut);
                if (cuts == 0) { indices.AddRange([pa, pb, pc]); continue; }
                if (cuts < 3)
                {
                    // Turn it so that the divided edges come first.
                    int first = cuts == 1 ? Array.FindIndex(sides, e => e.cut) : (Array.FindIndex(sides, e => !e.cut) + 1) % 3;
                    int x = sides[first].from, y = sides[first].to, z = sides[(first + 1) % 3].to;
                    int px = Take(x, x), py = Take(y, y), pz = Take(z, z), xy = Take(x, y);
                    if (cuts == 1) indices.AddRange([px, xy, pz, xy, py, pz]);
                    else { int yz = Take(y, z); indices.AddRange([xy, py, yz, px, xy, yz, px, yz, pz]); }
                    continue;
                }
            }
            int ab = Take(a, b), bc = Take(b, c), ca = Take(c, a);
            indices.AddRange([pa, ab, ca, ab, pb, bc, ca, bc, pc, ab, bc, ca]);
        }

        int count = source.Count;
        T[] Each<T>(T[] from, Func<T, T, T> middle) => from.Length == 0 ? from : source.Select(e => e.A == e.B ? from[e.A] : middle(from[e.A], from[e.B])).ToArray();
        static V Unit(V a, V b) => (a + b).LengthSquared() > 1e-12f ? V.Normalize(a + b) : a;
        var bones = new ushort[count * 4];
        var weights = new float[count * 4];
        Span<ushort> uniqB = stackalloc ushort[8];
        Span<float> uniqW = stackalloc float[8];
        Span<ushort> topB = stackalloc ushort[4];
        Span<float> topW = stackalloc float[4];
        for (int i = 0; i < count; i++)
        {
            var (a, b) = source[i];
            int dstOff = i * 4;
            if (a == b)
            {
                Array.Copy(s.Bones, a * 4, bones, dstOff, 4);
                Array.Copy(s.Weights, a * 4, weights, dstOff, 4);
                continue;
            }
            int uCount = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                int srcOff = (pass == 0 ? a : b) * 4;
                for (int k = 0; k < 4; k++)
                {
                    float w = s.Weights[srcOff + k];
                    if (!(w > 0f)) continue;
                    ushort bone = s.Bones[srcOff + k];
                    int found = -1;
                    for (int u = 0; u < uCount; u++)
                    {
                        if (uniqB[u] == bone) { found = u; break; }
                    }
                    if (found >= 0) uniqW[found] += w;
                    else
                    {
                        uniqB[uCount] = bone;
                        uniqW[uCount] = w;
                        uCount++;
                    }
                }
            }
            int topCount = 0;
            for (int u = 0; u < uCount; u++)
            {
                ushort bone = uniqB[u];
                float w = uniqW[u];
                int pos = topCount;
                while (pos > 0 && (w > topW[pos - 1] || (w == topW[pos - 1] && bone < topB[pos - 1])))
                {
                    if (pos < 4)
                    {
                        topB[pos] = topB[pos - 1];
                        topW[pos] = topW[pos - 1];
                    }
                    pos--;
                }
                if (pos < 4)
                {
                    topB[pos] = bone;
                    topW[pos] = w;
                    if (topCount < 4) topCount++;
                }
            }
            float sum = 0f;
            for (int k = 0; k < topCount; k++) sum += topW[k];
            if (sum > 0f)
            {
                for (int k = 0; k < topCount; k++)
                {
                    bones[dstOff + k] = topB[k];
                    weights[dstOff + k] = topW[k] / sum;
                }
            }
        }
        s.Vertices = source.Select(e => e.A == e.B ? place[number[e.A]] : (place[number[e.A]] + place[number[e.B]]) / 2 + bulge(number[e.A], number[e.B])).ToArray();
        s.Normals = Each(s.Normals, Unit);
        s.Uv = Each(s.Uv, (a, b) => (a + b) / 2);
        s.Morphs = [.. s.Morphs.Select(m => Each(m, (a, b) => (a + b) / 2))];
        s.Original = (V[])s.Vertices.Clone();
        s.OriginalNormals = (V[])s.Normals.Clone();
        s.World = new V[count];
        s.Directions = new V[count];
        s.Bones = bones;
        s.Weights = weights;
        s.Indices = [.. indices];
    }
}
