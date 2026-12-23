namespace Studio;

/// <summary>Reshape a neutral recipe head and its expression targets together.</summary>
public static class FaceSculpt
{
    public static void Apply(Rig rig, FaceSpec face)
    {
        static float Amount(float value) => float.IsFinite(value) ? Math.Clamp(value, -1, 1) : 0;
        float jaw = Amount(face.JawWidth), length = Amount(face.ChinLength), depth = Amount(face.ChinDepth);
        float cheeks = Amount(face.Cheeks), nose = Amount(face.NoseDepth), lips = Amount(face.LipFullness);
        float roundness = Amount(face.ChinRoundness);
        float tipUp = Amount(face.NoseHeight), wing = Amount(face.NoseWidth), wide = Amount(face.MouthWidth), high = Amount(face.MouthHeight);
        float projection = Amount(face.MouthDepth), corners = Amount(face.MouthCurve);
        float longer = Amount(face.FaceLength), ridge = Amount(face.NoseBridge);
        // The base already tapers. Limit further sharpening to avoid a kink
        // between the chin and jaw, especially on short, wide faces.
        if (roundness < 0) roundness *= .4f;
        if (jaw == 0 && length == 0 && depth == 0 && roundness == 0 && cheeks == 0 && nose == 0 && lips == 0 &&
            longer == 0 && ridge == 0 && tipUp == 0 && wing == 0 && wide == 0 && high == 0 && projection == 0 && corners == 0) return;

        var skin = rig.Parts.Find(s => s.Name == "face_skin");
        var mouth = rig.Parts.Find(s => s.Name == "face_mouth");
        if (skin == null || mouth == null || !rig.Rest.TryGetValue("leftEye", out var left) ||
            !rig.Rest.TryGetValue("rightEye", out var right)) return;

        // Each material references a subset of a shared VRM vertex pool. The actual lip
        // opening is the welded skin/mouth ring, not the bounds of the teeth and tongue.
        var skinIds = skin.Indices.Distinct().ToArray();
        var mouthIds = mouth.Indices.Distinct().ToArray();
        var points = skinIds.Select(i => skin.Vertices[i]).ToArray();
        var ring = mouthIds.Select(i => mouth.Vertices[i]).Intersect(points).ToArray();
        if (ring.Length < 4) return;
        var lo = ring.Aggregate(V.Min);
        var hi = ring.Aggregate(V.Max);
        var origin = new V((lo.X + hi.X) / 2, (lo.Y + hi.Y) / 2, hi.Z);
        float chinY = points.Min(p => p.Y);
        float eyeY = (left.Y + right.Y) / 2;
        float scale = eyeY - chinY;
        if (scale <= 0 || hi.X <= lo.X || origin.Y <= chinY || origin.Y >= eyeY) return;

        // Use eye-to-chin units, +Y up and +Z forward. Find the nasal tip on the
        // midline and measure the cheek span at its level, excluding ears behind it.
        float halfLip = (hi.X - lo.X) / (2 * scale);
        float chin = (chinY - origin.Y) / scale;
        float eyes = (eyeY - origin.Y) / scale;
        var local = points.Select(p => (p - origin) / scale).ToArray();
        var tip = local.Where(p => MathF.Abs(p.X) < halfLip && p.Y > 0 && p.Y < eyes)
                       .DefaultIfEmpty().MaxBy(p => p.Z);
        if (tip.Y <= 0) return;
        float span = local.Where(p => MathF.Abs(p.Y - tip.Y) < .08f && p.Z > -.52f)
                          .Select(p => MathF.Abs(p.X)).DefaultIfEmpty().Max();
        if (span <= halfLip) return;

        // Measure each opening from the same welded points, including compressed
        // vowels and smiles. This keeps the fullness centered on the moving lips.
        var seam = skinIds.Where(i => ring.Contains(skin.Vertices[i])).ToArray();
        var middle = seam.Where(i => MathF.Abs(skin.Vertices[i].X - origin.X) < .08f * halfLip * scale).ToArray();
        if (middle.Length < 2) return;
        int top = middle.MaxBy(i => skin.Vertices[i].Y);
        int bottom = middle.MinBy(i => skin.Vertices[i].Y);
        Opening Measure(V[]? target)
        {
            V Point(int i) => (skin.Vertices[i] - origin + (target?[i] ?? V.Zero)) / scale;
            return new Opening(Point(top), Point(bottom), Math.Max(halfLip, seam.Max(i => MathF.Abs(Point(i).X))));
        }
        var neutral = Measure(null);
        var openings = skin.Morphs.Select(Measure).ToArray();

        V Offset(V p, Opening pose, bool translateMouth, bool bend)
        {
            float x = MathF.Abs(p.X), side = MathF.Sign(p.X);
            float lateral = x / span;
            // The neck boundary sweeps back from under the chin towards each ear.
            float neck = p.Z + .85f * MathF.Sqrt(x * x + .01f);
            // Spread the width along the jaw and taper it up towards the ear.
            // Stacking the widest point under the cheek creates a square corner.
            float mandible = Ramp(0, .68f, lateral) * (1 - Ramp(-.23f, .46f, p.Y))
                           * Ramp(-.39f, -.16f, neck) * Ramp(-.90f, -.65f, p.Z);
            float chinMask = Bell(lateral / 1.02f) * Ramp(-.39f, -.24f, neck);
            float lower = Ramp(.02f, .88f, p.Y / chin);
            float pad = Bell((p.Y - .81f * chin) / (-.69f * chin));
            // Spread and lower the two flanks of the chin. A quadratic falloff
            // at the midline keeps the tip fixed and avoids a central notch.
            float flank = roundness * lower * Ramp(-.39f, -.19f, neck) * Bell(x / .58f);
            float curve = x * x / (x * x + .16f * .16f);

            float cheek = Bell((lateral - .73f) / .62f)
                        * Ramp(-.76f, -.25f, p.Z) * Ramp(-.39f, -.12f, neck)
                        * Bell((p.Y - .62f * tip.Y) / .34f)
                        * Ramp(.28f, .49f, eyes - p.Y);
            float bridge = Bell(x / .21f) * Bell((p.Y - tip.Y) / (p.Y < tip.Y ? .18f : .29f))
                         * Ramp(-.31f, -.06f, p.Z - tip.Z);

            float gap = MathF.Max(0, pose.Top.Y - pose.Bottom.Y);
            float y = p.Y - (pose.Top.Y + pose.Bottom.Y) * .5f;
            // Smoothly clamp to the opening so the depth gradient stays continuous
            // where the lips turn inward. Expand vertically only past each edge.
            static float SoftAbs(float d) => MathF.Sqrt(d * d + .0004f);
            float edge = .5f * (SoftAbs(y + .5f * gap) - SoftAbs(y - .5f * gap));
            float z = .5f * (pose.Top.Z + pose.Bottom.Z) +
                      edge * Math.Clamp((pose.Top.Z - pose.Bottom.Z) / MathF.Max(gap, .01f), -1, 1);
            float lip = lips * Bell(x / (1.65f * pose.Width)) * Bell((y - edge) / halfLip)
                      * Ramp(-.16f, .035f, p.Z - z);
            // The nose slides along its own ridge. It fades out before the lip below and the eyes above.
            float tipBand = Bell((p.Y - tip.Y) / (p.Y < tip.Y ? .85f * tip.Y : .34f)) * Ramp(-.31f, -.06f, p.Z - tip.Z);
            // The mouth moves as one piece with its lips, teeth and the corners of a smile.
            float front = Ramp(-.55f, -.30f, p.Z);
            float around = Bell(x / (2.9f * halfLip)) * Bell(p.Y / (p.Y > 0 ? .95f * tip.Y : .9f * -chin)) * front;
            // Translate the entire cavity rigidly, including both copies of its rim.
            // Give the surrounding skin room for wide vowels before falling off.
            float push = .026f * projection;
            if (projection != 0 && !translateMouth)
                push *= front * Ramp(3.7f, 1.9f, x / halfLip)
                      * Ramp(.90f, .50f, p.Y / (p.Y > 0 ? tip.Y : chin));

            // Both lips at the same lateral position rise together. Keep the
            // centre level, blend into the cheeks and stop short of the nose.
            float lift = 0;
            if (corners != 0 && bend)
            {
                float across = x / halfLip;
                lift = .019f * corners * Ramp(.18f, 1, across) * Ramp(2.7f, 1.1f, across)
                     * Ramp(.82f, .16f, p.Y / (p.Y > 0 ? tip.Y : chin)) * Ramp(-.24f, -.05f, p.Z);
            }
            // Everything under the eyes slides down together, most at the chin. The neck stays where it is.
            float under = Ramp(eyes - .16f, chin, p.Y) * Ramp(-.39f, -.17f, neck) * Ramp(-.90f, -.55f, p.Z);
            float up = eyes - tip.Y;
            float saddle = ridge * Bell(x / .15f) * Bell((p.Y - tip.Y - .52f * up) / (.62f * up)) * Ramp(-.40f, -.12f, p.Z - tip.Z);
            return new V(
                side * (.064f * jaw * mandible + .034f * cheeks * cheek) + .24f * p.X * flank
                + .38f * wing * p.X * Bell(x / .20f) * tipBand + .44f * wide * p.X * around,
                -.066f * length * chinMask * lower + .19f * lip * (y - edge) - .058f * curve * flank
                + .068f * tipUp * Bell(x / .22f) * tipBand + .040f * high * around - .15f * longer * under + lift,
                .064f * depth * chinMask * pad + .053f * cheeks * cheek + .057f * nose * bridge + .046f * saddle
                + .034f * lip + push);
        }

        void Sculpt(Surface surface, int[] ids)
        {
            foreach (int i in ids)
            {
                V vertex = surface.Vertices[i];
                V rest = (vertex - origin) / scale;
                bool onRim = (projection != 0 || corners != 0) && ring.Contains(vertex);
                bool translateMouth = surface == mouth || onRim;
                // On the base mouth atlas the lining occupies the upper UV range.
                // The teeth and tongue below it keep their authored shapes.
                bool bend = surface == skin || onRim || (corners != 0 && i < surface.Uv.Length && surface.Uv[i].Y > .5f);
                V offset = Offset(rest, neutral, translateMouth, bend);
                for (int m = 0; m < surface.Morphs.Length; m++)
                {
                    var target = surface.Morphs[m];
                    V delta = target[i];
                    if (delta == V.Zero && (lips == 0 || openings[m] == neutral)) continue;
                    // Difference of offsets avoids subtracting two metre-scale positions
                    // to recover tiny expression details. Unaffected deltas stay exact.
                    target[i] += scale * (Offset(rest + delta / scale, openings[m], translateMouth, bend) - offset);
                }
                surface.Vertices[i] = surface.Original[i] = vertex + scale * offset;

                // Transform authored normals by the cofactor of the local deformation.
                // Re-averaging triangles would erase split normals and fine lip detail.
                V Derivative(V axis)
                {
                    const float step = .001f;
                    V a = rest + step * axis, b = rest - step * axis;
                    return (Offset(a, neutral, translateMouth, bend) - Offset(b, neutral, translateMouth, bend)) / (2 * step);
                }
                V dx = Derivative(V.UnitX), dy = Derivative(V.UnitY), dz = Derivative(V.UnitZ);
                if (dx == V.Zero && dy == V.Zero && dz == V.Zero) continue;
                dx += V.UnitX;
                dy += V.UnitY;
                dz += V.UnitZ;
                V n = surface.Normals[i];
                V normal = n.X * V.Cross(dy, dz) + n.Y * V.Cross(dz, dx) + n.Z * V.Cross(dx, dy);
                if (normal.LengthSquared() > 1e-12f)
                    surface.Normals[i] = surface.OriginalNormals[i] = V.Normalize(normal);
            }
        }

        // SkinRefine splits the outer skin up to twice. The inner lining still
        // spans each original edge. Track its quarter points before sculpting so
        // curved offsets cannot bow the skin away from the lining in a vowel.
        var splits = new List<(int Index, int A, int B, float T)>();
        if (projection != 0 || corners != 0)
        {
            var byPoint = skinIds.ToLookup(i => skin.Vertices[i]);
            for (int t = 0; t < mouth.Indices.Length; t += 3)
            for (int k = 0; k < 3; k++)
            {
                int a = mouth.Indices[t + k], b = mouth.Indices[t + (k + 1) % 3];
                var start = mouth.Vertices[a];
                var end = mouth.Vertices[b];
                if (start == end || !byPoint.Contains(start) || !byPoint.Contains(end)) continue;
                var mid = (start + end) / 2;
                void Track(V p, float fraction)
                {
                    if (ring.Contains(p)) return;
                    foreach (int i in byPoint[p]) splits.Add((i, a, b, fraction));
                }
                Track((start + mid) / 2, .25f);
                Track(mid, .5f);
                Track((mid + end) / 2, .75f);
            }
        }
        Sculpt(skin, skinIds);
        Sculpt(mouth, mouthIds);
        foreach (var (i, a, b, t) in splits)
        {
            skin.Vertices[i] = skin.Original[i] = V.Lerp(mouth.Vertices[a], mouth.Vertices[b], t);
            for (int m = 0; m < skin.Morphs.Length; m++)
                skin.Morphs[m][i] = V.Lerp(mouth.Morphs[m][a], mouth.Morphs[m][b], t);
        }
    }

    readonly record struct Opening(V Top, V Bottom, float Width);

    static float Ramp(float start, float end, float value)
    {
        float t = Math.Clamp((value - start) / (end - start), 0, 1);
        return t * t * (3 - 2 * t);
    }

    static float Bell(float distance) => 1 - Ramp(0, 1, MathF.Abs(distance));
}
