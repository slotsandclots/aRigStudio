using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;

namespace Studio;

public partial class Editor
{
    Window? studyWindow;
    Action? queueStudy;

    void OpenModelStudy()
    {
        Stop();
        if (studyWindow != null)
        {
            studyWindow.WindowState = WindowState.Normal;
            studyWindow.Activate();
            return;
        }
        var root = new DockPanel { Margin = new(14) };
        var window = new Window
        {
            Owner = IsVisible ? this : null, Title = "Model study  ·  aRigStudio", Content = root,
            Width = 930, Height = 470, MinWidth = 650, MinHeight = 350,
            Background = Ink("161B24"), WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var controls = new WrapPanel();
        root.Children.Add(controls);
        DockPanel.SetDock(controls, Dock.Top);
        var hint = Text(root, "", Dim);
        DockPanel.SetDock(hint, Dock.Bottom);
        var labels = new UniformGrid { Columns = 3, Margin = new(0, 6, 0, 0) };
        root.Children.Add(labels);
        DockPanel.SetDock(labels, Dock.Top);
        var pictures = new UniformGrid { Columns = 1 };
        root.Children.Add(pictures);
        var live = new Image { Stretch = Stretch.Uniform };
        pictures.Children.Add(live);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        string kind = "profile";
        var tabs = new Dictionary<string, Button>();
        Button pin = null!, save = null!;
        foreach (var mode in new[] { "profile", "clay", "mesh", "styled", "light" })
            tabs[mode] = B(controls, mode == "light" ? "Light sweep" : Pretty(mode), () => SelectView(mode));

        pin = B(controls, "Pin before", TogglePin, tip: "Keep the current view above your live edits.");
        save = B(controls, "Save PNG…", () =>
        {
            Stop();
            var dialog = new SaveFileDialog { Filter = "PNG image|*.png", FileName = $"{CharacterLabel}-{kind}.png" };
            if (dialog.ShowDialog(window) != true) return;
            var result = ModelStudy.Render(scene, rig, kind, 576);
            Scene.Write(dialog.FileName, Png.Write(result.Pixels, result.Width, result.Height));
            Say($"Saved {kind} study.");
        }, tip: "Save the current row at high resolution.");
        void TogglePin()
        {
            if (pictures.Children.Count > 1)
            {
                pictures.Children.RemoveAt(0);
                pin.Content = "Pin before";
            }
            else if (live.Source != null)
            {
                pictures.Children.Insert(0, new Image { Source = live.Source, Margin = new(0, 0, 0, 4) });
                pin.Content = "Unpin";
            }
        }
        void SelectView(string next)
        {
            if (kind != next && pictures.Children.Count > 1) TogglePin();
            kind = next;
            foreach (var (name, button) in tabs)
            {
                button.Background = name == kind ? Mint : Ink("283244");
                button.Foreground = name == kind ? Dark : Brushes.White;
            }
            labels.Children.Clear();
            foreach (var label in kind == "light" ? new[] { "−65°", "Current light", "+65°" }
                : new[] { "Front", "Three-quarter", "Side" })
                Text(labels, label, Mint).TextAlignment = TextAlignment.Center;
            RefreshStudy();
        }
        void RefreshStudy()
        {
            timer.Stop();
            pin.IsEnabled = save.IsEnabled = false;
            if (playing)
            {
                hint.Text = "Pause playback to refresh the study.";
                return;
            }
            try
            {
                var result = ModelStudy.Render(scene, rig, kind, 320);
                live.Source = BitmapSource.Create(result.Width, result.Height, 96, 96,
                    PixelFormats.Bgr32, null, result.Pixels, result.Width * 4);
                pin.IsEnabled = save.IsEnabled = true;
                hint.Text = kind switch
                {
                    "light" => "Light turns around the same pose. Classic uses Anime here. Adjust Hair sheen in Anime or Soft.",
                    "mesh" => "Skin triangles only. Check edge spacing around the lips, eyelids and chin.",
                    "clay" => "Bare skin under studio light. Eye and mouth openings are visible.",
                    "styled" => "Current expression, hair and outfit. Separate scene objects are hidden.",
                    _ => "Edit the face in the main window. Pin a row above the live view to compare your changes."
                };
            }
            catch (InvalidOperationException e)
            {
                live.Source = null;
                if (pictures.Children.Count > 1) TogglePin();
                hint.Text = e.Message;
            }
        }
        timer.Tick += (_, _) => Safe(RefreshStudy);
        window.Closed += (_, _) =>
        {
            timer.Stop();
            queueStudy = null;
            studyWindow = null;
        };
        SelectView(kind);
        window.Show();
        studyWindow = window;
        queueStudy = () =>
        {
            timer.Stop();
            pin.IsEnabled = save.IsEnabled = false;
            if (!playing) timer.Start();
            else hint.Text = "Pause playback to refresh the study.";
        };
    }
}
