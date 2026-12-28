using System.Text.Json;

namespace Studio.Tests;

[Trait("Category", "Slow")]
public class LipSyncTests
{
    [Theory]
    [InlineData("Mira")]
    [InlineData("vesper")]
    public void SpeechPreservesBrowsAndDoesNotCompoundWhenAppliedTwice(string model)
    {
        var scene = model == "Mira" ? new Scene() : new Scene { Model = "Empty", Recipe = model };
        var rig = scene.BuildRig();
        scene.Values["f/ALL_Joy"] = .7f;
        scene.Values["f/MTH_Joy"] = .2f;
        scene.Values["f/MTH_Up"] = .1f;
        scene.Key(0);
        scene.Key(24);
        rig.Update(scene);
        for (int i = 0; i < 2; i++)
        {
            scene.Seek(0);
            LipSync.Cues(scene, rig, "0:- 6:A 12:-", 1);
            scene.Seek(6);
            var weights = rig.Face(scene);
            float Weight(string name) => weights[Array.IndexOf(rig.Expressions, name)];
            Assert.Equal(1, Weight("MTH_A"));
            Assert.Equal(0, Weight("ALL_Joy"));
            Assert.Equal(0, Weight("MTH_Joy"));
            Assert.Equal(.7f, Weight("EYE_Joy"));
            Assert.Equal(.7f, Weight("BRW_Joy"));
            Assert.Equal(.1f, Weight("MTH_Up"));
            Assert.Equal(.7f, scene.Get("f/ALL_Joy"));
            Assert.Equal(.2f, scene.Get("f/MTH_Joy"));
        }
    }

    [Fact]
    public void DialogueAndTimedDelightGiveTheSameFaceInEitherOrder()
    {
        var a = new Scene();
        var b = new Scene();
        var rig = a.BuildRig();
        const string cues = "0:- 5:A 14:O 20:-";
        Performance.Express(a, rig, "delight", .8f);
        LipSync.Cues(a, rig, cues, .75f);
        LipSync.Cues(b, rig, cues, .75f);
        Performance.Express(b, rig, "delight", .8f);
        for (int frame = 0; frame <= 36; frame++)
        {
            a.Seek(frame);
            b.Seek(frame);
            Assert.Equal(rig.Face(a), rig.Face(b));
        }
    }

    const string Vowels = "AIUEO";
    const string Jaw = "f/MTH_A";
    const string Line = "0:- 4:A 8:I 12:U 16:E 20:O 24:-";

    [Theory]
    [InlineData(.1f)]
    [InlineData(.65f)]
    [InlineData(1f)]
    public void CuesBlendOnlyTheTwoAdjacentVowelsAtThePlayhead(float strength)
    {
        var scene = new Scene { Playhead = 9, End = 33 };
        var rig = scene.BuildRig();
        rig.Update(scene);
        LipSync.Cues(scene, rig, " 0:-\t4:a  8:i\r\n12:u 16:e 20:o 24:- ", strength);

        Assert.Equal(Enumerable.Range(9, 25), scene.Keys.Keys);
        // Each lowercase cue drives its uppercase control with an eased rise and fall.
        for (int t = 0; t <= 24; t++)
        {
            scene.Seek(9 + t);
            for (int i = 0; i < Vowels.Length; i++)
            {
                int distance = Math.Abs(t - 4 * (i + 1));
                float expected = strength * Easing.Share(Easing.Smooth, Math.Max(0, 1 - distance / 4f));
                Assert.Equal(expected, scene.Get("f/MTH_" + Vowels[i]), .0001f);
            }
        }
    }

    // One second of signed PCM. The stereo fixture carries sound only on the right.
    static byte[] Wave(int rate = 12000, int channels = 1, int extraSamples = 0, int? constantAmplitude = null)
    {
        int samples = rate + extraSamples;
        int stride = 2 * channels;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8);
        writer.Write(36 + samples * stride);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)channels);
        writer.Write(rate);
        writer.Write(rate * stride);
        writer.Write((short)stride);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(samples * stride);
        for (int i = 0; i < samples; i++)
        {
            int amplitude = constantAmplitude ?? ((i * 4 / rate) switch
            {
                0 => 8000,
                1 => 0,
                2 => 1,
                _ => 30000
            });
            if (channels == 2) writer.Write((short)0);
            writer.Write((short)(i % 2 == 0 ? amplitude : -amplitude));
        }
        return stream.ToArray();
    }

    [Theory]
    [InlineData(12000, 1, 0, 24)]
    [InlineData(44100, 2, 1, 25)]
    public void VoiceTimesSamplesPerChannelRoundsUpAndLeavesQuietFramesNeutral(
        int rate, int channels, int extraSamples, int duration)
    {
        const int start = 11;
        var scene = new Scene { Playhead = start, End = start + duration };
        var rig = scene.BuildRig();
        rig.Update(scene);
        using var wav = new MemoryStream(Wave(rate, channels, extraSamples));
        LipSync.Voice(scene, rig, wav, .7f);

        Assert.Equal(Enumerable.Range(start, duration + 1), scene.Keys.Keys);
        float Open(int t) => scene.Keys[start + t].GetValueOrDefault(Jaw);
        foreach (int t in new[] { 0, 9, 15, duration })
            foreach (char vowel in Vowels)
                Assert.Equal(0f, scene.Keys[start + t].GetValueOrDefault("f/MTH_" + vowel));
        Assert.All(scene.Keys.Values, pose => Assert.InRange(pose.GetValueOrDefault(Jaw), 0f, .70001f));
        Assert.True(Open(3) > 0 && Open(21) > Open(3), "The louder passage should open the jaw further.");
    }

    [Fact]
    public void QuietNonzeroAudioStaysNeutralEvenWithoutALouderPassage()
    {
        var scene = new Scene();
        var rig = scene.BuildRig();
        rig.Update(scene);
        using var wav = new MemoryStream(Wave(constantAmplitude: 1));
        LipSync.Voice(scene, rig, wav, 1);
        Assert.Equal(Enumerable.Range(0, 25), scene.Keys.Keys);
        Assert.All(scene.Keys.Values, pose => Assert.Equal(0f, pose.GetValueOrDefault(Jaw)));
    }

    [Fact]
    public void VoiceStrengthScalesTheSameRecordingWithoutChangingTiming()
    {
        var full = new Scene();
        var soft = new Scene();
        var rig = full.BuildRig();
        rig.Update(full);
        byte[] bytes = Wave();
        using var first = new MemoryStream(bytes);
        using var second = new MemoryStream(bytes);
        LipSync.Voice(full, rig, first, 1);
        LipSync.Voice(soft, rig, second, .1f);
        Assert.Equal(full.Keys.Keys.ToArray(), soft.Keys.Keys.ToArray());
        Assert.True(full.Keys[21][Jaw] > 0);
        foreach (int frame in full.Keys.Keys)
            Assert.Equal(.1f * full.Keys[frame].GetValueOrDefault(Jaw), soft.Keys[frame].GetValueOrDefault(Jaw), .0001f);
    }

    static void Apply(Scene scene, Rig rig, bool voice, float strength, Action beforeApply)
    {
        if (voice)
        {
            using var wav = new MemoryStream(Wave());
            LipSync.Voice(scene, rig, wav, strength, beforeApply);
        }
        else LipSync.Cues(scene, rig, Line, strength, beforeApply);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OneUndoSnapshotPrecedesTheEditAndOtherMotionSurvives(bool voice)
    {
        const string head = "r/head/y", blink = "f/EYE_Close", hips = "t/hips/x";
        var scene = new Scene { End = 48 };
        foreach (int frame in new[] { 0, 6, 12, 24, 40, 48 })
        {
            scene.Values[head] = frame - 20;
            scene.Values[blink] = frame / 50f;
            scene.Values["f/MTH_O"] = frame is 0 or 48 ? .4f : 0;
            scene.Key(frame);
        }
        scene.SetEase(6, Easing.Smooth);
        scene.SetEase(12, Easing.Hold);
        scene.SetEase(24, Easing.Out);
        scene.Values[hips] = .125f;
        scene.Seek(7);
        scene.CopyClip("Dialogue");
        var rig = scene.BuildRig();
        rig.Update(scene);
        string before = scene.Pack();
        var original = Scene.Read(before);
        var undo = new List<string>();
        Apply(scene, rig, voice, 1, () => undo.Add(scene.Pack()));

        Assert.Equal(before, Assert.Single(undo));
        Assert.Equal(original.Playhead, scene.Playhead);
        Assert.Equal(original.End, scene.End);
        Assert.Equal(original.Clip, scene.Clip);
        Assert.Equal(JsonSerializer.Serialize(original.OtherClips), JsonSerializer.Serialize(scene.OtherClips));
        Assert.True(scene.Keys[11][Jaw] > 0);
        foreach (float frame in Enumerable.Range(0, 49).Select(i => (float)i).Append(23.99f))
        {
            original.Seek(frame);
            scene.Seek(frame);
            foreach (string control in new[] { head, blink, hips })
                Assert.Equal(original.Get(control), scene.Get(control), .0001f);
            if (frame <= 7 || frame >= 31)
                foreach (char vowel in Vowels)
                    Assert.Equal(original.Get("f/MTH_" + vowel), scene.Get("f/MTH_" + vowel), .0001f);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NeutralEndpointsDoNotFadeEarlierOrLaterVowelsOutsideSpeech(bool voice)
    {
        var scene = new Scene { End = 48, Playhead = 12 };
        scene.Values["f/MTH_O"] = .4f;
        scene.Key(0);
        scene.Key(48);
        var rig = scene.BuildRig();
        rig.Update(scene);
        Apply(scene, rig, voice, 1, () => { });

        // Only frames 12 through 36 belong to the line.
        foreach (int frame in new[] { 12, 36, 11, 37 })
        {
            scene.Seek(frame);
            Assert.Equal(frame is 12 or 36 ? 0f : .4f, scene.Get("f/MTH_O"), .0001f);
        }
    }

    static void Reject<T>(Scene scene, Action<Action> apply) where T : Exception
    {
        string before = scene.Pack();
        int undo = 0;
        Assert.Throws<T>(() => apply(() => undo++));
        Assert.Equal(0, undo);
        Assert.Equal(before, scene.Pack());
    }

    [Fact]
    public void InvalidCuesNeverChangeTheSceneOrRecordUndo()
    {
        var scene = new Scene { Playhead = 5 };
        scene.Key(0);
        var rig = scene.BuildRig();
        rig.Update(scene);
        foreach (string cues in new[]
        {
            "", "   ", "0:A 5:-", "1:- 3:I 5:-", "0:- 3:A", "0:- 2:- 5:-", "0:- 2:X 5:-",
            "0:- 2:AI 5:-", "0:- 2A 5:-", "0:- 2.5:U 5:-", "0:- -1:E 5:-", "0:- 3:I 3:O 5:-",
            "0:- 3:I 2:O 5:-", "0:- 3:I 2147483648:-", "0:- 3:A 68:-"
        })
            Reject<InvalidOperationException>(scene, undo => LipSync.Cues(scene, rig, cues, 1, undo));
    }

    [Fact]
    public void SilentTruncatedAndUnsupportedWavesNeverChangeTheSceneOrRecordUndo()
    {
        var scene = new Scene { Playhead = 5 };
        scene.Key(0);
        var rig = scene.BuildRig();
        rig.Update(scene);
        void Invalid(byte[] bytes)
        {
            using var wav = new MemoryStream(bytes);
            Reject<InvalidDataException>(scene, undo => LipSync.Voice(scene, rig, wav, 1, undo));
        }

        byte[] good = Wave();
        Invalid([]);
        Invalid(good[..25]);
        Invalid(good[..^2]);
        Invalid(Wave(constantAmplitude: 0));
        // RIFF, WAVE, encoding, channels, sample rate, bits per sample and data tag.
        foreach (var (offset, value) in new[] { (0, 0), (8, 0), (20, 3), (22, 3), (24, 0), (34, 8), (36, 0) })
        {
            byte[] bytes = (byte[])good.Clone();
            bytes[offset] = (byte)value;
            if (offset == 24) Array.Clear(bytes, offset, 4);
            Invalid(bytes);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BadStrengthShortClipPendingPoseAndMissingControlsFailBeforeUndo(bool voice)
    {
        var scene = new Scene { End = 30, Playhead = 6 };
        scene.Key(0);
        var rig = scene.BuildRig();
        rig.Update(scene);
        foreach (float strength in new[] { .099f, 1.001f, float.NaN, float.NegativeInfinity, float.PositiveInfinity })
            Reject<ArgumentOutOfRangeException>(scene, undo => Apply(scene, rig, voice, strength, undo));

        scene.Playhead = 7;
        Reject<InvalidOperationException>(scene, undo => Apply(scene, rig, voice, 1, undo));
        scene.Playhead = 6;
        scene.AutoKey = false;
        scene.Values["r/head/y"] = 15;
        scene.Pending = true;
        Reject<InvalidOperationException>(scene, undo => Apply(scene, rig, voice, 1, undo));

        var empty = new Scene { Model = "Empty" };
        var emptyRig = empty.BuildRig();
        emptyRig.Update(empty);
        Reject<InvalidOperationException>(empty, undo => Apply(empty, emptyRig, voice, 1, undo));
    }
}
