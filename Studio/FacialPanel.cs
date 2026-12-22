using System.Windows.Controls.Primitives;

namespace Studio;

public partial class Editor
{
    // A setting for the next gesture. Adjusting it should not edit a pose or record undo.
    int gesturePercent = 100;

    void FacialPanel()
    {
        Section(Inspector, "Facial gestures");
        var views = new UniformGrid { Columns = 2 };
        Inspector.Children.Add(views);
        B(views, "Face close-up", () => { Stop(); CloseUp(); }, false, "Pause and focus on the face. Press F to fit the scene again.");
        B(views, "Face study", AddFaceStudy, true, "Create a new 120-frame performance clip and keep your existing clips.");
        Hint("Gestures start here and add a key every frame. Extra keys may appear before or after to preserve existing motion. Left and right are the character’s.");

        var row = new DockPanel { Margin = new(1, 4, 1, 0) };
        Inspector.Children.Add(row);
        var value = Text(row, $"{gesturePercent}%", Mint);
        DockPanel.SetDock(value, Dock.Right);
        Text(row, "Gesture strength");
        var strength = new Slider
        {
            Minimum = 10, Maximum = 100, Value = gesturePercent, TickFrequency = 1,
            SmallChange = 1, LargeChange = 10, IsSnapToTickEnabled = true,
            IsMoveToPointEnabled = true, Margin = new(2, 0, 2, 6)
        };
        System.Windows.Automation.AutomationProperties.SetName(strength, "Gesture strength in percent");
        strength.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount != 2) return;
            strength.Value = 100;
            e.Handled = true;
        };
        strength.ValueChanged += (_, _) =>
        {
            gesturePercent = (int)Math.Round(strength.Value);
            value.Text = $"{gesturePercent}%";
        };
        Inspector.Children.Add(strength);

        var gestures = new UniformGrid { Columns = 2 };
        Inspector.Children.Add(gestures);
        void Gesture(string label, string cue)
        {
            int frames = FacialMotion.Duration(cue);
            var button = B(gestures, label, () => AddGesture(cue, label), false,
                $"Starts at the current frame and ends {frames} frames later.");
            if (frames <= scene.End && (playing || scene.Playhead + frames <= scene.End)) return;
            button.IsEnabled = false;
            button.ToolTip = GestureTimingHint(label, frames);
            ToolTipService.SetShowOnDisabled(button, true);
        }
        Gesture("Blink", "blink");
        Gesture("Smile", "smile");
        Gesture("Glance left", "glance-left");
        Gesture("Glance right", "glance-right");
        Gesture("Wink left", "wink-left");
        Gesture("Wink right", "wink-right");
    }

    string GestureTimingHint(string label, int frames) => scene.End < frames
        ? $"For {label}, increase the clip length to at least {frames} frames and start at frame 0."
        : $"For {label}, start at frame {scene.End - frames} or earlier, or lengthen the clip.";

    void AddGesture(string cue, string label)
    {
        Stop();
        int frames = FacialMotion.Duration(cue);
        int start = scene.Playhead;
        // Playback can move beyond the last valid start before the click arrives.
        if (start + frames > scene.End) { Say(GestureTimingHint(label, frames)); return; }
        if (!Settle()) return;
        FacialMotion.Add(scene, rig, cue, gesturePercent / 100f, Remember);
        Refresh();
        Say($"{label} added at frame {start}. Press Space to play or Ctrl+Z to undo.");
    }

    void AddFaceStudy()
    {
        Stop();
        if (!Settle()) return;
        FacialMotion.Example(scene, rig, Remember);
        Refresh();
        CloseUp();
        Say($"Created \"{scene.Clip}\" as a new clip. Press Space to play or Ctrl+Z to undo.");
    }
}
