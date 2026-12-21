namespace Studio;

// Reflect local pose offsets across X. This assumes the editor's matching joint axes.
// Asymmetric rest shapes, scales or a turned torso can give asymmetric world positions.
internal static class MirrorPose
{
    // Explicit list: eyes, spring bones and accessories can also have left/right names.
    static readonly string[] Parts =
    [
        "Shoulder", "UpperArm", "LowerArm", "Hand", "UpperLeg", "LowerLeg", "Foot", "Toes",
        .. Hands.Fingers.SelectMany(finger => Hands.Segments.Select(segment => finger + segment))
    ];

    static IEnumerable<(string Left, string Right)> Pairs(Rig rig)
    {
        // Base is populated before the first update. Fitted joints join Bones on rig.Update(scene).
        var names = rig.Base.Concat(rig.Bones).Select(b => b.Name).ToHashSet(StringComparer.Ordinal);
        foreach (string part in Parts)
        {
            string left = "left" + part, right = "right" + part;
            if (names.Contains(left) && names.Contains(right)) yield return (left, right);
        }
    }

    internal static bool Available(Rig rig) => Pairs(rig).Any();

    // Direction names the source. Only the live pose changes. The caller handles undo,
    // refreshing the rig and deciding whether to record a key.
    internal static void Apply(Scene scene, Rig rig, string direction)
    {
        if (direction is not ("left" or "right" or "swap"))
            throw new ArgumentException("Choose left, right or swap.", nameof(direction));

        var values = scene.Values;
        foreach (var (left, right) in Pairs(rig))
        {
            // Translation flips X. Rotation around X stays the same, yaw and roll reverse.
            foreach (char axis in "xyz")
            {
                Mirror($"t/{left}/{axis}", $"t/{right}/{axis}", axis == 'x' ? -1 : 1);
                Mirror($"r/{left}/{axis}", $"r/{right}/{axis}", axis == 'x' ? 1 : -1);
            }
        }

        void Mirror(string left, string right, int sign)
        {
            // Read both before writing so swap also works when only one side has a value.
            bool hasLeft = values.TryGetValue(left, out float l);
            bool hasRight = values.TryGetValue(right, out float r);
            if (direction != "right")
            {
                if (hasLeft) values[right] = sign * l;
                else values.Remove(right);
            }
            if (direction != "left")
            {
                if (hasRight) values[left] = sign * r;
                else values.Remove(left);
            }
        }
    }
}
