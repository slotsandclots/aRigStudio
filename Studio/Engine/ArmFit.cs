namespace Studio;

// Recipe bases stand in a T-pose. Fit both arms after the base build and before
// calculating local joint offsets and measuring the sleeves and gloves.
internal static class ArmFit
{
    internal static void Apply(Surface skin, V[] joints, Dictionary<string, int> index, string[] parents, BodySpec body)
    {
        float upper = Math.Clamp(body.UpperArmLength, BodySpec.MinArm, BodySpec.MaxArm) - 1;
        float lower = Math.Clamp(body.ForearmLength, BodySpec.MinArm, BodySpec.MaxArm) - 1;
        // Female recipes already received arm thickness in ApplyBodyProportions.
        // The neutral pass for a male body strips it before the male sculpt.
        float thickness = MaleBody.Wanted(body) ? Math.Clamp(body.ArmThickness, .8f, 1.2f) - 1 : 0;
        foreach (string side in new[] { "left", "right" })
        {
            int arm = index[side + "UpperArm"], elbow = index[side + "LowerArm"], wrist = index[side + "Hand"];
            V a = joints[arm], b = joints[elbow], c = joints[wrist];
            if (Math.Abs(b.X - a.X) < .001f || Math.Abs(c.X - b.X) < .001f)
                throw new InvalidDataException("Arm fitting needs an outstretched T-pose.");
            if (body.ShoulderBlend > 0)
                BlendShoulder(skin, a, V.Distance(a, b), Math.Clamp(body.ShoulderBlend, 0, 1));
            if (upper == 0 && lower == 0 && thickness == 0) continue;

            V elbowShift = (b - a) * upper, wristShift = elbowShift + (c - b) * lower;
            for (int i = 0; i < skin.Vertices.Length; i++)
            {
                V p = skin.Vertices[i];
                float u = (p.X - a.X) / (b.X - a.X);
                if (u <= .18f) continue;
                float v = (p.X - b.X) / (c.X - b.X);
                // Stay clear of the torso on narrow frames. Keep the elbow crease,
                // wrist and fingers rigid by spreading length along the shafts.
                V axis = v < 0 ? V.Lerp(a, b, u) : V.Lerp(b, c, v);
                V radial = p - axis;
                radial.X = 0;
                float alongArm = Ramp(.60f, .32f, radial.Length() / V.Distance(a, b));
                if (alongArm == 0) continue;
                if (v >= .8f) { skin.Vertices[i] = p + wristShift; continue; }
                float swell = v < 0 ? Ramp(.20f, .48f, u) * Ramp(.92f, .56f, u)
                                    : Ramp(.08f, .32f, v) * Ramp(.80f, .37f, v);
                skin.Vertices[i] = p + alongArm * (elbowShift * Ramp(.18f, .82f, u) +
                    (wristShift - elbowShift) * Ramp(.18f, .80f, v) + radial * (swell * thickness));
            }
            joints[elbow] += elbowShift;
            // Move the hand and every descendant equally, preserving finger lengths.
            void MoveHand(string name)
            {
                joints[index[name]] += wristShift;
                foreach (var (child, id) in index)
                    if (parents[id] == name) MoveHand(child);
            }
            MoveHand(side + "Hand");
        }
        if (upper != 0 || lower != 0 || thickness != 0) VrmLoader.RecomputeWeldedSmoothNormals(skin);
    }

    static float Ramp(float a, float b, float x)
    {
        float t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }

    // At the underarm, neighbouring points can change abruptly from chest to
    // upper arm. Average in rest space so both sides of a UV seam see the same
    // neighbourhood. Read the original weights throughout the pass.
    static void BlendShoulder(Surface skin, V shoulder, float length, float strength)
    {
        // Use the original humerus length as a scale, independent of this edit.
        // Extend the falloff below the armpit to avoid moving the crease to its edge.
        const float inner = .41f, outer = .72f;
        float radius = .44f * length, reach = outer * length + radius;
        int sign = Math.Sign(shoulder.X);
        var region = skin.Indices.Distinct().Where(i => skin.Vertices[i].X * sign > 0 &&
            V.DistanceSquared(skin.Vertices[i], shoulder) < reach * reach).ToArray();
        var bones = skin.Bones.ToArray();
        var weights = skin.Weights.ToArray();
        var mix = new Dictionary<int, float>();
        foreach (int i in region)
        {
            V p = skin.Vertices[i], local = (p - shoulder) / length;
            float blend = strength * Ramp(outer, inner, local.Length()) * Ramp(.14f, .30f, sign * p.X / length)
                * Ramp(.09f, -.09f, local.Y);
            if (blend <= 0) continue;
            mix.Clear();
            float sum = 0;
            foreach (int j in region)
            {
                float w = 1 - V.DistanceSquared(p, skin.Vertices[j]) / (radius * radius);
                if (w <= 0) continue;
                sum += w * w;
                WeightTransfer.AccumulateVertex(mix, skin, j, blend * w * w);
            }
            WeightTransfer.AccumulateVertex(mix, skin, i, (1 - blend) * sum);
            WeightTransfer.WriteTop4(mix, bones, weights, 4 * i);
        }
        skin.Bones = bones;
        skin.Weights = weights;
    }
}
