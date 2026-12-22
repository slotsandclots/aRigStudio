using System.Globalization;

namespace Studio;

internal static class LipSync
{
    const string Vowels = "AIUEO";
    static readonly string[] Mouths = Vowels.Select(c => "f/MTH_" + c).ToArray();
    static bool ExistingSpeech(Scene scene) => scene.Keys.Count != 0 || Mouths.Any(key => scene.Get(key) != 0);

    static void Check(Scene scene, Rig rig, float strength)
    {
        if (scene.Pending) throw new InvalidOperationException("Save or discard the current pose first.");
        if (!float.IsFinite(strength) || strength is < .1f or > 1)
            throw new ArgumentOutOfRangeException(nameof(strength), "Choose a strength from 10% to 100%.");
        if (!Vowels.All(v => rig.Expressions.Contains("MTH_" + v)))
            throw new InvalidOperationException("Choose Mira or a detailed character with vowel shapes.");
    }

    internal static void Cues(Scene scene, Rig rig, string cues, float strength, Action? beforeApply = null)
    {
        Check(scene, rig, strength);
        var marks = new List<(int Frame, char Shape)>();
        static InvalidOperationException Bad() => new("Start with 0:- and end with a rest. Use increasing frame numbers and A I U E O or -, for example 0:- 4:A 8:I 14:-.");
        foreach (var word in cues.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = word.IndexOf(':');
            if (colon < 1 || colon != word.Length - 2 ||
                !int.TryParse(word.AsSpan(0, colon), NumberStyles.None, CultureInfo.InvariantCulture, out int frame)
                || frame > 2400 || (marks.Count > 0 && frame <= marks[^1].Frame)) throw Bad();
            char shape = char.ToUpperInvariant(word[^1]);
            if (shape != '-' && !Vowels.Contains(shape)) throw Bad();
            marks.Add((frame, shape));
        }
        if (marks.Count < 3 || marks[0] != (0, '-') || marks[^1].Shape != '-' || marks.All(m => m.Shape == '-')) throw Bad();
        int segment = 0;
        MotionLayer.Apply(scene, scene.Playhead, scene.Playhead + marks[^1].Frame, (t, pose) =>
        {
            while (marks[segment + 1].Frame < t) segment++;
            var a = marks[segment];
            var b = marks[segment + 1];
            float u = Easing.Share(Easing.Smooth, (float)(t - a.Frame) / (b.Frame - a.Frame));
            Articulate(pose, a.Shape, 1 - u, b.Shape, u, strength);
        }, beforeApply, replaceEndpoints: ExistingSpeech(scene));
    }

    // Mark only generated speech, leaving authored facial combinations in older projects alone.
    internal const string Speech = "f/$speech";
    static void Articulate(Dictionary<string, float> pose, char a, float x, char b, float y, float strength)
    {
        pose[Speech] = (a != '-' && x > 0 || b != '-' && y > 0) ? 1 : 0;
        for (int i = 0; i < Vowels.Length; i++)
            pose[Mouths[i]] = strength * ((Vowels[i] == a ? x : 0) + (Vowels[i] == b ? y : 0));
    }

    // Mix at evaluation time, so reapplying a line never erases an authored smile.
    // Both the renderer and the GLB writer enter through Rig.Face.
    internal static void Mix(Scene scene, string[] names, float[] face)
    {
        if (scene.Get(Speech) <= 0) return;
        float speech = 0;
        foreach (var key in Mouths) speech += scene.Get(key);
        float yield = Math.Clamp(1.6f * speech, 0, 1);
        if (yield == 0) return;
        void Transfer(string target, float amount)
        {
            int index = Array.IndexOf(names, target);
            if (index >= 0) face[index] = Math.Min(1, face[index] + amount);
        }
        for (int i = 0; i < face.Length; i++)
        {
            if (face[i] == 0) continue;
            string key = names[i];
            if (key is "MTH_Joy" or "MTH_Surprised" or "MTH_Fun" or "MTH_Neutral")
                face[i] *= 1 - yield;
            if (key is not ("ALL_Joy" or "ALL_Fun" or "ALL_Surprised" or "ALL_Neutral")) continue;
            float amount = face[i] * yield;
            face[i] -= amount;
            if (key == "ALL_Neutral") continue;
            string mood = key[4..];
            Transfer("BRW_" + mood, amount);
            Transfer(mood == "Fun" ? "Eye_Fun" : "EYE_" + mood, amount);
        }
    }

    // Audio supplies timing and jaw opening. Exact vowel choices come from Cues.
    internal static void Voice(Scene scene, Rig rig, Stream wav, float strength, Action? beforeApply = null)
    {
        Check(scene, rig, strength);
        var energy = ReadEnergy(wav);
        int end = scene.Playhead + energy.Length;
        float peak = energy.Max();
        if (peak == 0) throw new InvalidDataException("The recording is silent. Choose a clearer voice recording.");
        // Ignore isolated spikes, gate room noise, and compress the remaining range.
        float reference = Math.Max(peak * .25f, energy.Order().ElementAt(energy.Length * 95 / 100));
        float floor = Math.Max(.0005f, reference * .055f);
        float Open(int i) => i < 0 || i >= energy.Length ? 0 :
            MathF.Sqrt(Math.Clamp((energy[i] - floor) / Math.Max(.0001f, reference - floor), 0, 1));
        MotionLayer.Apply(scene, scene.Playhead, end, (t, pose) =>
        {
            // Lead the sound slightly and ease the jaw back toward rest between sounds.
            float jaw = t == 0 || t == energy.Length ? 0 : .45f * Open(t - 1) + .43f * Open(t) + .12f * Open(t + 1);
            Articulate(pose, 'A', jaw * .85f, '-', 0, strength);
        }, beforeApply, replaceEndpoints: ExistingSpeech(scene));
    }

    static float[] ReadEnergy(Stream wav)
    {
        static InvalidDataException Bad() => new("Choose a complete 16-bit PCM WAV file with one or two channels.");
        if (!wav.CanRead || !wav.CanSeek || wav.Length - wav.Position < 12) throw Bad();
        using var reader = new BinaryReader(wav, System.Text.Encoding.ASCII, leaveOpen: true);
        if (reader.ReadUInt32() != 0x46464952) throw Bad(); // RIFF
        long size = reader.ReadUInt32(), limit = wav.Position + size;
        if (limit > wav.Length || reader.ReadUInt32() != 0x45564157) throw Bad(); // WAVE
        int channels = 0, rate = 0;
        long samplesAt = 0, bytes = 0;
        while (wav.Position < limit)
        {
            if (limit - wav.Position < 8) throw Bad();
            uint id = reader.ReadUInt32();
            long length = reader.ReadUInt32(), next = wav.Position + length + (length & 1);
            if (next > limit) throw Bad();
            if (id == 0x20746D66) // fmt
            {
                if (rate != 0 || length < 16 || reader.ReadUInt16() != 1) throw Bad();
                channels = reader.ReadUInt16();
                rate = reader.ReadInt32();
                if (channels is < 1 or > 2 || rate is < 1000 or > 192000 || reader.ReadInt32() != 2 * channels * rate
                    || reader.ReadUInt16() != 2 * channels || reader.ReadUInt16() != 16) throw Bad();
            }
            else if (id == 0x61746164) // data
            {
                if (samplesAt != 0) throw Bad();
                samplesAt = wav.Position;
                bytes = length;
            }
            wav.Position = next;
        }
        if (rate == 0 || bytes == 0 || bytes % (channels * 2) != 0) throw Bad();
        long count = bytes / (channels * 2);
        long frames = (count * Scene.Fps + rate - 1) / rate;
        if (frames is < 2 or > 2400) throw new InvalidDataException("Choose a recording between two frames and 100 seconds.");
        wav.Position = samplesAt;
        var energy = new float[frames];
        int index = 0;
        for (int i = 0; i < frames; i++)
        {
            int stop = (int)Math.Min(count, (i + 1) * rate / Scene.Fps);
            double sum = 0;
            int n = (stop - index) * channels;
            for (; index < stop; index++)
                for (int c = 0; c < channels; c++)
                {
                    double value = reader.ReadInt16() / 32768.0;
                    sum += value * value;
                }
            energy[i] = (float)Math.Sqrt(sum / n);
        }
        return energy;
    }
}
