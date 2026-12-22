namespace Studio;

// Gestures are ordinary editable poses at the project rate of 24 frames per second.
internal static class FacialMotion
{
    static readonly string[] Targets = ["EYE_Close", "EYE_Close_L", "EYE_Close_R", "MTH_Up", "MTH_Joy", "BRW_Joy", "EYE_Joy"];

    internal static bool Available(Rig rig) => Targets.All(rig.Expressions.Contains)
        && rig.Rest.ContainsKey("leftEye") && rig.Rest.ContainsKey("rightEye");

    static void Check(Scene scene, Rig rig)
    {
        if (!Available(rig)) throw new InvalidOperationException("Choose Mira or a detailed character with facial controls.");
        if (scene.Pending) throw new InvalidOperationException("Save or discard the current pose first.");
    }

    internal static int Duration(string cue) => cue switch
    {
        "blink" => Blink.Length - 1, "wink-left" or "wink-right" => 13, "smile" => 32,
        "glance-left" or "glance-right" => 24,
        _ => throw new InvalidOperationException("Choose blink, smile, wink-left, wink-right, glance-left or glance-right.")
    };

    internal static void Add(Scene scene, Rig rig, string cue, float strength, Action? beforeApply = null)
    {
        Check(scene, rig);
        if (!float.IsFinite(strength) || strength is < .1f or > 1)
            throw new ArgumentOutOfRangeException(nameof(strength), "Choose a strength from 10% to 100%.");
        int duration = Duration(cue);
        int start = scene.Playhead, end = start + duration;
        if (start < 0 || end > scene.End)
            throw new InvalidOperationException($"This gesture needs {duration} more frames. Move earlier or extend the clip to frame {end}.");

        // Inserting whole poses splits the surrounding curves. Sample those curves before
        // changing any keys, so even the portions outside the gesture keep their timing.
        var tracks = scene.Tracks();
        var times = scene.Keys.Keys;
        int first = times.LastOrDefault(i => i <= start, start);
        int last = times.FirstOrDefault(i => i >= end, end);
        if (scene.EaseAt(first) == Easing.Linear) first = start;
        if (scene.EaseAt(times.LastOrDefault(i => i < end, end)) == Easing.Linear) last = end;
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
            if (i >= start && i <= end)
            {
                int t = i - start;
                switch (cue)
                {
                    case "blink": Close(pose, "", strength * Blink[t]); break;
                    case "smile": Smile(pose, t, strength); break;
                    case "wink-left": case "wink-right":
                        Wink(pose, cue == "wink-left" ? "_L" : "_R", t, strength);
                        break;
                    default:
                        Look(pose, (cue == "glance-left" ? 9 : -9) * strength * Pulse(t, 0, 3, 18, 22));
                        break;
                }
            }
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
        scene.Seek(start);
    }

    static readonly float[] Blink = [0, .42f, 1, .86f, .45f, .12f, 0];
    static float Pulse(float t, int start, int full, int release, int end)
    {
        float u = Math.Clamp(Math.Min((t - start) / (full - start), (end - t) / (end - release)), 0, 1);
        return u * u * (3 - 2 * u);
    }
    static void Offset(Dictionary<string, float> pose, string key, float delta) =>
        pose[key] = pose.GetValueOrDefault(key) + delta;

    static void Look(Dictionary<string, float> pose, float yaw)
    {
        Offset(pose, "r/leftEye/y", yaw);
        Offset(pose, "r/rightEye/y", yaw);
    }

    static void Raise(Dictionary<string, float> pose, string key, float amount) =>
        pose[key] = float.Lerp(pose.GetValueOrDefault(key), 1, amount);

    static void Close(Dictionary<string, float> pose, string side, float amount)
    {
        // The eye shapes are additive. Make room for a closing lid without
        // driving a smiling eye through the lower lashes.
        foreach (string key in pose.Keys)
            if (key.StartsWith("f/EYE_") && key != "f/EYE_Close" + side
                && !key.Contains("Hide") && (side == "" || !key.StartsWith("f/EYE_Close")))
                pose[key] *= 1 - amount;
        float open = side == "" ? 1 : 1 - pose.GetValueOrDefault("f/EYE_Close");
        string lid = "f/EYE_Close" + side;
        pose[lid] = float.Lerp(pose.GetValueOrDefault(lid), open, amount);
    }

    static void Wink(Dictionary<string, float> pose, string side, int t, float strength)
    {
        Raise(pose, "f/MTH_Up", .23f * strength * Pulse(t, 0, 5, 7, 13));
        Close(pose, side, strength * Pulse(t, 0, 3, 7, 13));
    }

    static void Smile(Dictionary<string, float> pose, float t, float strength)
    {
        Raise(pose, "f/MTH_Up", .60f * strength * Pulse(t, 0, 10, 19, 32));
        Raise(pose, "f/MTH_Joy", .28f * strength * Pulse(t, 3, 13, 17, 29));
        Raise(pose, "f/BRW_Joy", .30f * strength * Pulse(t, 0, 7, 13, 27));
        float closed = pose.GetValueOrDefault("f/EYE_Close") +
            Math.Max(pose.GetValueOrDefault("f/EYE_Close_L"), pose.GetValueOrDefault("f/EYE_Close_R"));
        Raise(pose, "f/EYE_Joy", .16f * (1 - Math.Clamp(closed, 0, 1)) * strength * Pulse(t, 4, 12, 18, 30));
    }

    internal static void Example(Scene scene, Rig rig, Action? beforeApply = null)
    {
        Check(scene, rig);
        string name = scene.FreeClipName("Face study");
        static bool Facial(string key) => key.StartsWith("f/") || key.StartsWith("r/leftEye/") || key.StartsWith("r/rightEye/");
        var rest = scene.Values.Where(kv => Scene.Animated(kv.Key) && !Facial(kv.Key)).ToDictionary();
        beforeApply?.Invoke();
        scene.NewClip(name);
        // Seek only updates keyed channels. Leave any unkeyed expressions in the old clip.
        foreach (var key in scene.Values.Keys.Where(Facial).ToArray()) scene.Values.Remove(key);
        scene.End = 120;
        for (int i = 0; i <= scene.End; i++)
        {
            var pose = new Dictionary<string, float>(rest);
            // The eyes acquire each target before the head catches up.
            float turn = Pulse(i, 11, 29, 35, 53);
            float tilt = Pulse(i, 46, 68, 77, 109);
            Look(pose, 8 * Pulse(i, 8, 11, 34, 38) - 5 * turn - 3 * Pulse(i, 83, 86, 96, 100));
            Offset(pose, "r/head/y", 10 * turn - 4 * tilt);
            Offset(pose, "r/head/x", 3 * Pulse(i, 32, 39, 40, 51) - 2 * tilt + 4 * Pulse(i, 78, 85, 86, 99));
            Offset(pose, "r/head/z", 2 * turn - 6 * tilt);
            Offset(pose, "r/chest/x", -1.2f * Pulse(i, 0, 42, 45, 113));
            Smile(pose, (i - 37) * .5f, .9f);
            if (i is >= 63 and <= 76) Wink(pose, "_L", i - 63, 1);
            if (i is >= 33 and <= 39 or >= 93 and <= 99) Close(pose, "", Blink[(i - 33) % 60]);
            scene.Keys[i] = pose;
        }
        scene.Seek(0);
    }
}
