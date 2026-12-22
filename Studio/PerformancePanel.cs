using Microsoft.Win32;
using System.Media;
using System.Windows.Controls.Primitives;

namespace Studio;

public partial class Editor
{
    string vowelCues = "0:- 4:A 9:I 14:- 18:O 24:-";
    (Scene Project, string Clip, string Path, int Start)? recording;
    SoundPlayer? voicePlayer;
    bool simulatingCape;

    void PerformancePanel()
    {
        var moods = new UniformGrid { Columns = 3 };
        Inspector.Children.Add(moods);
        foreach (var name in new[] { "Surprise", "Concern", "Delight" })
            B(moods, name, () => AnimatePerformance(() =>
                Performance.Express(scene, rig, name.ToLowerInvariant(), gesturePercent / 100f, Remember),
                name + " added."), false, "A 36-frame expression. Set the strength above.");

        Section(Inspector, "Lip sync");
        Hint("Import a 16-bit WAV for jaw timing or enter exact vowel shapes below. Both replace vowel poses from this frame. The audio stays on your computer, outside the project.");
        var buttons = new UniformGrid { Columns = 2 };
        Inspector.Children.Add(buttons);
        B(buttons, "Import WAV", ImportVoice);
        B(buttons, "Play with voice", PreviewVoice, false,
            "Play once with the WAV imported in this session. Press Space to stop.").IsEnabled =
            recording is { } track && track.Project == scene && track.Clip == scene.Clip && track.Start < scene.End;
        Hint("Count frames from here. Use A I U E O and a dash for rest. Begin and end at rest.");
        var input = new TextBox { Text = vowelCues, Margin = new(3), TextWrapping = TextWrapping.Wrap, Padding = new(4) };
        System.Windows.Automation.AutomationProperties.SetName(input, "Timed vowel shapes");
        input.TextChanged += (_, _) => vowelCues = input.Text;
        Inspector.Children.Add(input);
        B(Inspector, "Apply vowel cues", () => AnimatePerformance(() =>
            LipSync.Cues(scene, rig, vowelCues, gesturePercent / 100f, Remember), "Vowel shapes added."));
    }

    void AnimatePerformance(Action apply, string status)
    {
        Stop();
        if (!Settle()) return;
        apply();
        Refresh();
        Say(status + " Press Space to play or Ctrl+Z to undo.");
    }

    void ImportVoice()
    {
        Stop();
        var file = new OpenFileDialog { Title = "Choose a voice recording", Filter = "16-bit PCM voice (*.wav)|*.wav" };
        if (file.ShowDialog(this) != true || !Settle()) return;
        using var wav = File.OpenRead(file.FileName);
        LipSync.Voice(scene, rig, wav, gesturePercent / 100f, Remember);
        recording = (scene, scene.Clip, file.FileName, scene.Playhead);
        Refresh();
        Say("Jaw timing added. Choose Play with voice to listen.");
    }

    void PreviewVoice()
    {
        Stop();
        if (recording is not { } track || track.Project != scene || track.Clip != scene.Clip || !Settle()) return;
        Go(track.Start);
        // A local stream keeps playback independent of the project and GLB.
        using var file = File.OpenRead(track.Path);
        var player = new SoundPlayer(file);
        try
        {
            player.Load();
            Play();
            if (playing)
            {
                voicePlayer = player;
                player.Play();
            }
            else player.Dispose();
        }
        catch
        {
            player.Dispose();
            voicePlayer = null;
            Stop();
            throw;
        }
    }

    async void AddCape()
    {
        if (simulatingCape) return;
        Stop();
        if (!Settle()) return;
        var source = scene;
        string snapshot = scene.Pack();
        simulatingCape = true;
        Say("Blender is simulating the cape. Keep this clip unchanged until it finishes.");
        try
        {
            // Simulate on a detached copy. A late result must never overwrite a new edit.
            var folder = Path.GetDirectoryName(file);
            var next = await Task.Run(() =>
            {
                var copy = Scene.Read(snapshot);
                var model = copy.BuildRig(folder);
                model.Update(copy);
                CapeMotion.Add(copy, model);
                return copy;
            });
            if (scene != source || playing || scene.Pack() != snapshot)
            {
                Say("The project changed while the cape was being made. Add the cape again when ready.");
                return;
            }
            Remember();
            scene = next;
            selected = scene.Props[^1].Id;
            Refresh();
            Say("Added a shoulder cape. Orbit to see it from behind. Ctrl+Z removes it.");
        }
        catch (Exception e) { MessageBox.Show(this, e.Message, "Shoulder cape", MessageBoxButton.OK, MessageBoxImage.Warning); }
        finally { simulatingCape = false; }
    }
}
