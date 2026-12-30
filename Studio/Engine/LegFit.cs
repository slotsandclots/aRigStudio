namespace Studio;

// A gradual transfer from pelvis to thigh spreads flexion over the rear
// crease. Fitted layers inherit the same four weights before export.
internal static class LegFit
{
    internal static void Apply(Surface skin, V[] joints, Dictionary<string, int> index, float strength)
    {
        if (strength <= 0) return;
        int left = index["leftUpperLeg"], right = index["rightUpperLeg"], hips = index["hips"];
        V pivot = (joints[left] + joints[right]) * .5f;
        float length = pivot.Y - joints[index["leftLowerLeg"]].Y;
        if (length <= 0) return;
        static float Ease(float a, float b, float x)
        {
            float u = Math.Clamp((x - a) / (b - a), 0, 1);
            return u * u * (3 - 2 * u);
        }
        var mix = new Dictionary<int, float>();
        for (int i = 0; i < skin.Vertices.Length; i++)
        {
            // Work in thigh lengths so the transition scales with the character.
            // Fade out before the waist, knee and front of the hip socket.
            V p = (skin.Vertices[i] - pivot) / length;
            float w = strength * Ease(.31f, .11f, p.Y) * Ease(-.55f, -.34f, p.Y) * Ease(.06f, -.13f, p.Z);
            if (w <= 0) continue;
            float lower = Ease(.245f, -.47f, p.Y);
            // Keep the shared midline attached to the pelvis. Below the crease
            // each inner thigh can follow its own leg without borrowing the other.
            float inner = Ease(0, .17f, Math.Abs(p.X));
            lower *= float.Lerp(inner, 1, Ease(-.08f, -.36f, p.Y));
            mix.Clear();
            WeightTransfer.AccumulateVertex(mix, skin, i, 1 - w);
            mix[hips] = mix.GetValueOrDefault(hips) + w * (1 - lower);
            int leg = p.X > 0 ? left : right;
            mix[leg] = mix.GetValueOrDefault(leg) + w * lower;
            WeightTransfer.WriteTop4(mix, skin.Bones, skin.Weights, 4 * i);
        }
    }
}
