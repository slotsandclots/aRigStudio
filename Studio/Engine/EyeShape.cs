namespace Studio;

// Use the actual rim shared between the whites and the face as the eye's
// centre and scale. Moving each posed vertex through the same continuous
// field keeps the split material boundaries together, even during blinks.
internal static class EyeShape
{
    internal static void Apply(Rig rig, FaceSpec face)
    {
        float tilt = Math.Clamp(face.EyeTilt, -1, 1);
        float open = Math.Clamp(face.EyeOpening, -1, 1);
        float wide = Math.Clamp(face.EyeSize, -1, 1);
        float peak = Math.Clamp(face.LidArch, -1, 1), lower = Math.Clamp(face.LowerLid, -1, 1), length = Math.Clamp(face.EyeLength, -1, 1);
        if (tilt == 0 && open == 0 && wide == 0 && peak == 0 && lower == 0 && length == 0) return;
        // The first two controls only move points up and down. Keep their arithmetic exactly as it
        // was, so characters made before the others existed still build to the same bytes.
        bool upright = wide == 0 && peak == 0 && lower == 0 && length == 0;
        var white = rig.Parts.Find(p => p.Name == "face_eye_white");
        var skin = rig.Parts.Find(p => p.Name == "face_skin");
        if (white == null || skin == null) return;
        var rim = white.Indices.Select(i => white.Vertices[i])
            .Intersect(skin.Indices.Select(i => skin.Vertices[i])).ToArray();
        float mid = (rig.Rest["leftEye"].X + rig.Rest["rightEye"].X) * .5f;
        var left = Measure(rim.Where(v => v.X > mid));
        var right = Measure(rim.Where(v => v.X < mid));
        if (left.size <= 0 || right.size <= 0) return;

        static (V center, float size) Measure(IEnumerable<V> points)
        {
            V min = new(float.MaxValue), max = new(float.MinValue);
            foreach (var p in points) { min = V.Min(min, p); max = V.Max(max, p); }
            return ((min + max) * .5f, (max.X - min.X) * .5f);
        }
        static float Fade(float t)
        {
            t = Math.Clamp(t, 0, 1);
            return 1 - t * t * (3 - 2 * t);
        }
        V Shift(V position)
        {
            bool side = position.X > mid;
            var (center, size) = side ? left : right;
            V v = (position - center) / size;
            float x = side ? v.X : -v.X;
            // Limit the warp at the nasal bridge, brow, ears and cheek.
            float mask = Fade((Math.Abs(x) - 1.02f) / .58f) * Fade((Math.Abs(v.Y) - .59f) / 1.12f)
                * Fade((Math.Abs(v.Z) - .85f) / .74f) * Fade(1 - Math.Abs(position.X - mid) / (.52f * size));
            // Weights of the upper lid and of the outer corner. A closing lid passes from one to the other.
            float upper = 1 - Fade((v.Y + .18f) / .5f), outer = 1 - Fade(x / 1.05f);
            float lid = .20f * peak * upper * x + .19f * lower * (1 - upper) * (lower > 0 ? 1 : outer);
            return size * mask * new V(.17f * wide * v.X + MathF.Sign(v.X) * .20f * length * outer,
                .21f * open * v.Y + .16f * tilt * (x + .18f) + .24f * wide * v.Y + lid, 0);
        }
        // Leave the pupils and glints round behind the lids.
        foreach (var part in rig.Parts.Where(p => p.Name is "face_skin" or "face_eye_white" or "face_eyeline" or "face_eyelash" or "face_brow"))
        foreach (int i in part.Indices.Distinct())
        {
            V point = part.Vertices[i];
            V amount = Shift(point);
            foreach (var target in part.Morphs)
                if (target[i] != V.Zero)
                {
                    V more = Shift(point + target[i]) - amount;
                    if (upright) target[i].Y += more.Y; else target[i] += more;
                }
            if (amount == V.Zero) continue;
            part.Vertices[i] = part.Original[i] = point + amount;
            // Inverse-transpose of the warp, preserving split normals.
            const float h = .00002f;
            V Along(V axis) => axis + (Shift(point + h * axis) - Shift(point - h * axis)) / (2 * h);
            var n = part.Normals[i];
            V normal;
            if (upright)
            {
                float Slope(V axis) => (Shift(point + h * axis).Y - Shift(point - h * axis).Y) / (2 * h);
                float y = n.Y / Math.Max(.1f, 1 + Slope(V.UnitY));
                normal = new(n.X - y * Slope(V.UnitX), y, n.Z - y * Slope(V.UnitZ));
            }
            else
            {
                V a = Along(V.UnitX), b = Along(V.UnitY), c = Along(V.UnitZ);
                normal = V.Cross(b, c) * n.X + V.Cross(c, a) * n.Y + V.Cross(a, b) * n.Z;
            }
            if (normal.LengthSquared() > 1e-12f)
                part.OriginalNormals[i] = part.Normals[i] = V.Normalize(normal);
        }
    }
}
