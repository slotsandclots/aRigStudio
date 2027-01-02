namespace Studio;

public partial class Editor
{
    void ShowIslandDialog()
    {
        if (NeedsPortraitDecision()) return;
        if (Previewing) { Say("Click Build figure before adding an island."); return; }
        Stop();
        var panel = new StackPanel { Margin = new(16) };
        var dialog = new Window
        {
            Owner = this, Title = "Add island", WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 350, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            Background = (Brush)Resources["Panel"], Foreground = Foreground, FontSize = FontSize,
            ShowInTaskbar = false, Content = panel
        };
        dialog.Resources.MergedDictionaries.Add(Resources);
        Text(panel, "Add an island at the centre of this scene. Your existing objects stay in place.");
        Section(panel, "Seed (0–9999)");
        var seed = new TextBox { Text = "42" };
        System.Windows.Automation.AutomationProperties.SetName(seed, "Seed");
        panel.Children.Add(seed);
        var hint = Text(panel, "Change the seed for a different layout.", Dim);

        Slider Count(string label, int min, int max, int start)
        {
            var row = new DockPanel { Margin = new(0, 10, 0, 0) };
            panel.Children.Add(row);
            var number = Text(row, start.ToString(), Mint);
            DockPanel.SetDock(number, Dock.Right);
            Text(row, label);
            var slider = new Slider
            {
                Minimum = min, Maximum = max, Value = start, TickFrequency = 1,
                IsSnapToTickEnabled = true, IsMoveToPointEnabled = true, SmallChange = 1, LargeChange = 1
            };
            System.Windows.Automation.AutomationProperties.SetName(slider, label);
            slider.ValueChanged += (_, _) => number.Text = slider.Value.ToString("0");
            panel.Children.Add(slider);
            return slider;
        }

        var radius = Count("Radius in metres", 4, 12, 7);
        var trees = Count("Trees", 0, 12, 6);
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new(0, 16, 0, 0)
        };
        panel.Children.Add(actions);
        B(actions, "Cancel", () => dialog.DialogResult = false).IsCancel = true;
        int layout = 42;
        var add = B(actions, "Add island", () => dialog.DialogResult = true, true);
        add.IsDefault = true;
        seed.TextChanged += (_, _) =>
        {
            add.IsEnabled = int.TryParse(seed.Text, out layout) && layout is >= 0 and <= 9999;
            hint.Text = add.IsEnabled ? "Change the seed for a different layout." : "Enter a whole number from 0 to 9999.";
            hint.Foreground = add.IsEnabled ? Dim : Brushes.Salmon;
        };
        dialog.Loaded += (_, _) => { seed.Focus(); seed.SelectAll(); };
        if (dialog.ShowDialog() == true) AddIsland(layout, (int)radius.Value, (int)trees.Value);
    }

    internal void AddIsland(int seed, int radius, int trees)
    {
        // Generate before recording undo. Reserve existing names for colour commands.
        var island = new Scene { Model = "Empty", Props = [.. scene.Props] };
        var pieces = IslandBuilder.Add(island, seed, radius, trees);
        Remember();
        scene.Props.AddRange(pieces);
        foreach (var pair in island.Colors) scene.Colors.Add(pair.Key, pair.Value);
        selected = pieces[0].Id;
        ClearFace();
        reshape = false;
        FrameLandscape(pieces.SelectMany(p => p.Points));
        Switch("Model");
        Say("Island added. Select a piece on the left to edit it. Ctrl+Z removes the whole island.");
    }

    void FrameLandscape(IEnumerable<V> points)
    {
        View.Spin = SceneOverview.Spin;
        View.Tilt = SceneOverview.Tilt;
        (View.Center, View.Zoom) = SceneOverview.Frame(points, scene.Render,
            View.WidthPx > 0 ? View.WidthPx : 900, View.HeightPx > 0 ? View.HeightPx : 600, controls: 48);
    }
}
