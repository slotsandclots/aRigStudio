namespace Studio;

// Apply one edit to a span of full poses, keeping all other channels and clips intact.
internal static class MotionLayer
{
    internal static void Apply(Scene scene, int start, int end, Action<int, Dictionary<string, float>> edit,
        Action? beforeApply = null, bool replaceEndpoints = false)
    {
        if (scene.Pending) throw new InvalidOperationException("Save or discard the current pose first.");
        if (start < 0 || end < start || end > scene.End)
            throw new InvalidOperationException($"Move earlier or extend this clip to frame {end}.");

        // Inserting whole poses splits the surrounding curves. Sample those curves before
        // changing any keys, so even the portions outside the gesture keep their timing.
        var tracks = scene.Tracks();
        var times = scene.Keys.Keys;
        // Speech can replace a nonzero vowel with a rest at either end. Retain
        // the immediately adjacent samples so the edit cannot bleed outwards.
        int left = replaceEndpoints ? Math.Max(0, start - 1) : start;
        int right = replaceEndpoints ? Math.Min(scene.End, end + 1) : end;
        int first = times.LastOrDefault(i => i <= left, left);
        int last = times.FirstOrDefault(i => i >= right, right);
        if (scene.EaseAt(first) == Easing.Linear) first = left;
        if (scene.EaseAt(times.LastOrDefault(i => i < right, right)) == Easing.Linear) last = right;
        var keys = new SortedDictionary<int, Dictionary<string, float>>(scene.Keys);
        var eases = scene.Eases == null ? new SortedDictionary<int, string>() : new(scene.Eases);
        var still = scene.Values.Where(kv => Scene.Animated(kv.Key) && !tracks.Contains(kv.Key)).ToDictionary();
        // Store previously unkeyed constants throughout the clip. Missing values on a
        // tracked channel mean zero, which would otherwise move a newly added object.
        if (still.Count > 0)
            foreach (var (i, key) in scene.Keys)
                if (i < first || i > last) keys[i] = key.Concat(still).ToDictionary();

        for (int i = first; i <= last; i++)
        {
            var pose = new Dictionary<string, float>(still);
            Easing.Sample(scene.Keys, scene.Eases, i, tracks, pose);
            if (i >= start && i <= end) edit(i - start, pose);
            keys[i] = pose;
            if (i == last) break;
            eases.Remove(i);
            // Keep the exact instant of a held pose's jump, including at fractional times.
            if (times.Contains(i + 1) && scene.EaseAt(times.LastOrDefault(k => k <= i, -1)) == Easing.Hold)
                eases[i] = Easing.Hold;
        }
        beforeApply?.Invoke();
        scene.Keys = keys;
        scene.Eases = eases.Count == 0 ? null : eases;
        scene.Seek(scene.Playhead);
    }
}
