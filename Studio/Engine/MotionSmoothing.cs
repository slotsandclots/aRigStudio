namespace Studio;

internal static class MotionSmoothing
{
    internal static void Apply(Scene scene, Action? beforeApply = null)
    {
        if (scene.Pending) throw new InvalidOperationException("Save or discard the current pose first.");
        if (scene.Keys.Count < 3) throw new InvalidOperationException("Record at least three keys to smooth motion.");

        // Keep the original sparse poses intact. Only the new frames need every track.
        var keys = scene.Keys.ToArray();
        var tracks = scene.Tracks();
        var baked = new SortedDictionary<int, Dictionary<string, float>>(scene.Keys);
        var eases = new SortedDictionary<int, string>();
        for (int i = 0; i < keys.Length; i++)
        {
            int start = keys[i].Key;
            string kind = scene.EaseAt(start);
            if (i == keys.Length - 1 || keys[i + 1].Key == start + 1)
            {
                if (Easing.Stored(kind)) eases[start] = kind;
                continue;
            }

            int end = keys[i + 1].Key;
            int duration = end - start;
            if (kind != Easing.Linear)
            {
                // Bake authored curves once. Holds must still jump at the very last instant.
                if (kind == Easing.Hold) eases[start] = kind;
                for (int frame = start + 1; frame < end; frame++)
                {
                    var pose = new Dictionary<string, float>(tracks.Length);
                    Easing.Sample(scene.Keys, scene.Eases, frame, tracks, pose);
                    baked.Add(frame, pose);
                    if (kind == Easing.Hold) eases[frame] = kind;
                }
                continue;
            }

            for (int frame = start + 1; frame < end; frame++) baked.Add(frame, new(tracks.Length));
            foreach (string track in tracks)
            {
                double Value(int k) => keys[k].Value.GetValueOrDefault(track);
                double a = Value(i), b = Value(i + 1);
                double speed = (b - a) / duration;
                // Endpoints use the segment speed. Never borrow motion across an authored curve.
                double enter = speed, leave = speed;
                if (i > 0)
                {
                    int prev = start - keys[i - 1].Key;
                    enter = scene.EaseAt(keys[i - 1].Key) == Easing.Linear
                        ? Slope((a - Value(i - 1)) / prev, speed, prev, duration) : 0;
                }
                if (i + 2 < keys.Length)
                {
                    int next = keys[i + 2].Key - end;
                    leave = scene.EaseAt(end) == Easing.Linear
                        ? Slope(speed, (Value(i + 2) - b) / next, duration, next) : 0;
                }
                for (int frame = start + 1; frame < end; frame++)
                {
                    double t = (double)(frame - start) / duration;
                    double value = a + (b - a) * t * t * (3 - 2 * t)
                        + duration * t * (1 - t) * ((1 - t) * enter - t * leave);
                    baked[frame][track] = (float)Math.Clamp(value, Math.Min(a, b), Math.Max(a, b));
                }
            }
        }

        beforeApply?.Invoke();
        scene.Keys = baked;
        scene.Eases = eases.Count == 0 ? null : eases;
        scene.Seek(scene.Playhead, tracks);
    }

    // PCHIP weighted harmonic mean of speeds per frame, flat at a stop or reversal.
    static double Slope(double left, double right, int before, int after)
    {
        if (left * right <= 0) return 0;
        double w1 = 2 * after + before, w2 = after + 2 * before;
        return (w1 + w2) / (w1 / left + w2 / right);
    }
}
