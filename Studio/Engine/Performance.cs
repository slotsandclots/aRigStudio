namespace Studio;

internal static class Performance
{
    static void CheckStrength(float strength)
    {
        if (!float.IsFinite(strength) || strength is < .1f or > 1)
            throw new ArgumentOutOfRangeException(nameof(strength), "Choose a strength from 10% to 100%.");
    }

    // Ease into and out of the peak, with an optional pause at full intensity.
    static float Pulse(float t, float start, float peak, float release, float end)
    {
        float u = Math.Clamp(Math.Min((t - start) / (peak - start), (end - t) / (end - release)), 0, 1);
        return u * u * (3 - 2 * u);
    }

    internal static void Breathe(Scene scene, Rig rig, float strength, Action? beforeApply = null)
    {
        CheckStrength(strength);
        bool Has(string name) => rig.Rest.ContainsKey(name) || scene.Joints.Any(j => j.Name == name);
        if (!Has("spine") || !Has("chest") || !Has("leftShoulder") || !Has("rightShoulder"))
            throw new InvalidOperationException("Choose a character with a spine, chest and both shoulders.");
        int end = scene.End;
        if (end < 2) throw new InvalidOperationException("Lengthen the clip to leave room for a breath.");

        // Fit whole breaths to the loop, about four seconds each. Keep fast, short loops shallow.
        int cycles = Math.Max(1, (int)MathF.Round(end / (4f * Scene.Fps)));
        float depth = strength * Math.Min(1, end / (2f * Scene.Fps));
        MotionLayer.Apply(scene, 0, end, (frame, pose) =>
        {
            float phase = (frame * cycles % end) / (float)end;
            // The spine straightens first, then the rib cage lifts. The shoulders settle last.
            float spine = depth * Pulse(phase, 0, .35f, .35f, .92f);
            float chest = depth * Pulse(phase, .035f, .40f, .40f, .97f);
            float lift = depth * Pulse(phase, .11f, .44f, .44f, 1);
            pose["r/spine/x"] = pose.GetValueOrDefault("r/spine/x") - .38f * spine;
            pose["r/chest/x"] = pose.GetValueOrDefault("r/chest/x") - .85f * chest;
            pose["r/leftShoulder/z"] = pose.GetValueOrDefault("r/leftShoulder/z") + .72f * lift;
            pose["r/rightShoulder/z"] = pose.GetValueOrDefault("r/rightShoulder/z") - .72f * lift;
        }, beforeApply);
    }

    internal const int ExpressionFrames = 36;
    readonly record struct Accent(string Shape, float Weight, int Start, int Peak, int Release, int End)
    {
        public void Add(Dictionary<string, float> pose, int frame, float strength, float limit = 1)
        {
            string key = "f/" + Shape;
            float amount = Weight * strength * Pulse(frame, Start, Peak, Release, End);
            float current = pose.GetValueOrDefault(key);
            pose[key] = current >= limit ? current : float.Lerp(current, limit, amount);
        }
    }

    internal static void Express(Scene scene, Rig rig, string mood, float strength, Action? beforeApply = null)
    {
        CheckStrength(strength);
        // A startle reads quickly. Worry builds slowly, and a smile lingers after the brows relax.
        var (brows, lids, mouth) = mood switch
        {
            "surprise" => (new Accent("BRW_Surprised", .70f, 0, 4, 9, 27),
                           new Accent("EYE_Surprised", .55f, 1, 6, 12, 30),
                           new Accent("MTH_Surprised", .38f, 3, 9, 15, 36)),
            "concern" => (new Accent("BRW_Sorrow", .65f, 0, 10, 22, 36),
                          new Accent("EYE_Sorrow", .32f, 3, 13, 20, 33),
                          new Accent("MTH_Down", .36f, 6, 16, 23, 35)),
            "delight" => (new Accent("BRW_Joy", .44f, 0, 7, 13, 28),
                          new Accent("EYE_Joy", .30f, 2, 10, 18, 32),
                          new Accent("MTH_Joy", .56f, 4, 13, 22, 36)),
            _ => throw new InvalidOperationException("Choose surprise, concern or delight.")
        };
        if (!rig.Expressions.Contains(brows.Shape) || !rig.Expressions.Contains(lids.Shape) ||
            !rig.Expressions.Contains(mouth.Shape))
            throw new InvalidOperationException("Choose Mira or a detailed character with facial controls.");

        MotionLayer.Apply(scene, scene.Playhead, scene.Playhead + ExpressionFrames, (frame, pose) =>
        {
            float blink = pose.GetValueOrDefault("f/EYE_Close");
            float left = pose.GetValueOrDefault("f/EYE_Close_L"), right = pose.GetValueOrDefault("f/EYE_Close_R");
            // A vowel can be split across several shapes during a transition.
            float speech = pose.GetValueOrDefault("f/MTH_A") + pose.GetValueOrDefault("f/MTH_I") +
                pose.GetValueOrDefault("f/MTH_U") + pose.GetValueOrDefault("f/MTH_E") + pose.GetValueOrDefault("f/MTH_O");
            brows.Add(pose, frame, strength);
            if (mood == "delight")
            {
                // A wink can leave the open eye fully smiling. Shared joy must fit both lids.
                left += pose.GetValueOrDefault("f/EYE_Joy_L");
                right += pose.GetValueOrDefault("f/EYE_Joy_R");
                lids.Add(pose, frame, strength, 1 - blink - Math.Max(left, right));
            }
            else
                lids.Add(pose, frame, strength * (1 - Math.Clamp(blink + Math.Max(left, right), 0, 1)));
            // LipSync mixes generated speech at evaluation time, regardless of edit order.
            float room = pose.GetValueOrDefault(LipSync.Speech) > 0 ? 1 : 1 - Math.Clamp(2 * speech, 0, 1);
            mouth.Add(pose, frame, strength * room);
        }, beforeApply);
    }
}
