namespace Studio;

// Share wrist rotation with the distal forearm using the two existing joints.
// This stays in the four skinning slots on export, including retargeted clips.
internal static class ForearmFit
{
    internal static void Apply(Surface skin, V[] joints, Dictionary<string, int> index, float strength)
    {
        strength = Math.Clamp(strength, 0, 1);
        if (strength == 0) return;
        foreach (string side in new[] { "left", "right" })
        {
            int elbow = index[side + "LowerArm"], hand = index[side + "Hand"];
            // Use the same T-pose axis as ArmFit. Stop exactly at the hand plane
            // so palms and fingers, including their authored weights, stay intact.
            float span = joints[hand].X - joints[elbow].X;
            if (Math.Abs(span) < .001f) continue;
            for (int i = 0; i < skin.Vertices.Length; i++)
            {
                float t = (joints[hand].X - skin.Vertices[i].X) / span;
                if (t <= 0 || t >= .22f) continue;
                int from = -1, to = -1, free = -1;
                for (int k = i * 4; k < i * 4 + 4; k++)
                {
                    if (skin.Weights[k] == 0) free = k;
                    else if (skin.Bones[k] == elbow) from = k;
                    else if (skin.Bones[k] == hand) to = k;
                }
                if (from < 0) continue;
                if (to < 0) to = free;
                if (to < 0) continue;
                // Taper to zero slope toward the elbow. Existing thumb and wrist
                // influences already share rotation, so only add the missing share.
                float ramp = 1 - t / .22f;
                float share = skin.Weights[from] - (1 - .48f * ramp * ramp);
                if (share <= 0) continue;
                skin.Bones[to] = (ushort)hand;
                skin.Weights[to] += strength * share;
                skin.Weights[from] -= strength * share;
            }
        }
    }
}
