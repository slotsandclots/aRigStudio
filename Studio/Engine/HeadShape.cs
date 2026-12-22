namespace Studio;

/// <summary>
/// Builds the head under the features: where the eyes sit, how wide and tall the skull is, the cheekbones, the corner
/// of the jaw, the chin and the ears. It runs before the hair is fitted, so the hair follows the new head.
/// </summary>
internal static class HeadShape
{
    internal static void Apply(Rig rig, HeadSpec? head)
    {
        if (head == null || head == new HeadSpec()) return;
        static float Amount(float value) => float.IsFinite(value) ? Math.Clamp(value, -1, 1) : 0;
        float apart = Amount(head.EyeSpacing), raised = Amount(head.EyeHeight), wide = Amount(head.SkullWidth), tall = Amount(head.SkullHeight);
        float cheeks = Amount(head.Cheekbones), cheekUp = Amount(head.CheekboneHeight), corner = Amount(head.JawCorner), chin = Amount(head.ChinWidth), ears = Amount(head.EarSize);
        float profile = MathF.Max(0, Amount(head.Profile));
        var skin = rig.Parts.Find(p => p.Name == "face_skin");
        var mouth = rig.Parts.Find(p => p.Name == "face_mouth");
        if (skin == null || mouth == null || !rig.Rest.TryGetValue("leftEye", out var left) || !rig.Rest.TryGetValue("rightEye", out var right)) return;
        var points = skin.Indices.Distinct().Select(i => skin.Vertices[i]).ToArray();
        var lips = mouth.Indices.Distinct().Select(i => mouth.Vertices[i]).Intersect(points).ToArray();
        float eyeY = (left.Y + right.Y) / 2, unit = eyeY - points.Min(p => p.Y);
        if (lips.Length < 4 || unit <= 0) return;
        // Units of the distance from the eyes to the chin: 0 at the eyes, -1 at the chin, and 0 at the front of the lips.
        V origin = new((left.X + right.X) / 2, eyeY, lips.Max(p => p.Z));

        V Offset(V p)
        {
            float x = MathF.Abs(p.X), side = MathF.Sign(p.X), y = p.Y;
            float front = Ramp(-.80f, -.40f, p.Z);
            // The neck is another surface: nothing may move where the two meet, under the jaw and up behind the ears.
            float free = MathF.Max(Ramp(-.39f, -.17f, p.Z + .85f * MathF.Sqrt(x * x + .01f)), Ramp(-.38f, -.10f, y));
            float skull = Ramp(-.05f, .45f, y);
            float eyes = Ramp(0, .20f, x) * (1 - Ramp(.60f, .86f, x)) * Bell(y / .62f) * front;
            float band = Ramp(-.52f, -.14f, y) * (1 - Ramp(.34f, 1f, y)) * front;
            float bone = Ramp(.18f, .52f, x) * Bell((y + .30f - .13f * cheekUp) / .40f) * Ramp(-.95f, -.50f, p.Z);
            float jaw = Ramp(.10f, .42f, x) * Bell((y + .66f) / .36f) * Ramp(-.95f, -.55f, p.Z);
            float tip = Bell(x / .40f) * Ramp(-.66f, -.94f, y);
            V move = new(
                side * (.034f * apart * eyes + .055f * cheeks * bone * free + .085f * corner * jaw * free) + p.X * (.075f * wide * skull + .75f * chin * tip * free),
                .065f * raised * band + .13f * tall * Ramp(.30f, 1.30f, y),
                .020f * cheeks * bone * free);
            if (profile > 0)
            {
                float line = Bell(x / .17f) * front, nose = line * Bell((y + .37f) / .17f);
                move += profile * new V(p.X * .30f * nose, -.050f * nose,
                    .085f * line * Bell((y + .17f) / .37f) - .062f * nose + .035f * Bell(x / .60f) * Bell((y - .26f) / .24f) * front + .060f * Bell(x / .45f) * Ramp(-.74f, -.92f, y) * free);
            }
            float ear = Ramp(.77f, .90f, x) * Bell((y + .08f) / .48f) * Ramp(-.55f, -.75f, p.Z);
            return move + .28f * ears * ear * (p - new V(side * .77f, -.12f, p.Z));
        }

        // The coloured part of an eye moves whole, so it stays round, and its bone goes with it.
        var iris = rig.Parts.Find(p => p.Name == "face_eye_iris");
        V Follow(bool leftSide)
        {
            V[] of = iris == null ? [] : [.. iris.Indices.Distinct().Select(i => iris.Vertices[i]).Where(p => p.X > origin.X == leftSide)];
            V centre = of.Length > 0 ? (of.Aggregate(V.Min) + of.Aggregate(V.Max)) / 2 : left.X > origin.X == leftSide ? left : right;
            return unit * Offset((centre - origin) / unit);
        }
        V shiftLeft = Follow(true), shiftRight = Follow(false);

        foreach (var part in rig.Parts)
        {
            bool face = part.MaterialGroup == "Face", round = part.Name is "face_eye_iris" or "face_eye_highlight";
            if (!face && part.Name != "skin_body") continue;
            if (round)
            {
                foreach (int i in part.Indices.Distinct())
                    part.Vertices[i] = part.Original[i] = part.Vertices[i] + (part.Vertices[i].X > origin.X ? shiftLeft : shiftRight);
                continue;
            }
            foreach (int i in Enumerable.Range(0, part.Vertices.Length))
            {
                V rest = (part.Vertices[i] - origin) / unit;
                if (!face && rest.Y < -.45f) continue;
                V offset = Offset(rest);
                foreach (var target in part.Morphs)
                    if (target[i] != V.Zero) target[i] += unit * (Offset(rest + target[i] / unit) - offset);
                if (offset == V.Zero) continue;
                part.Vertices[i] = part.Original[i] = part.Vertices[i] + unit * offset;
                const float h = .001f;
                V Along(V axis) => axis + (Offset(rest + h * axis) - Offset(rest - h * axis)) / (2 * h);
                V a = Along(V.UnitX), b = Along(V.UnitY), c = Along(V.UnitZ), n = part.Normals[i];
                V normal = n.X * V.Cross(b, c) + n.Y * V.Cross(c, a) + n.Z * V.Cross(a, b);
                if (normal.LengthSquared() > 1e-12f) part.Normals[i] = part.OriginalNormals[i] = V.Normalize(normal);
            }
        }

        foreach (string name in new[] { "leftEye", "rightEye" })
        {
            V shift = rig.Rest[name].X > origin.X ? shiftLeft : shiftRight;
            int at = rig.Base.FindIndex(j => j.Name == name);
            rig.Rest[name] += shift;
            if (at >= 0) rig.Base[at] = rig.Base[at] with { Offset = rig.Base[at].Offset + shift };
        }
    }

    static float Ramp(float start, float end, float value)
    {
        float t = Math.Clamp((value - start) / (end - start), 0, 1);
        return t * t * (3 - 2 * t);
    }

    static float Bell(float distance) => 1 - Ramp(0, 1, MathF.Abs(distance));
}
