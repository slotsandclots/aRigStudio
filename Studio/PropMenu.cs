namespace Studio;

public partial class Editor
{
    // These recipes build game assets independently of the open character.
    void AddPropMenu()
    {
        var recipes = Path.Combine(AppContext.BaseDirectory, "props");
        var button = new Button { Content = "Build an object   ▾", ToolTip = "Make a GLB and an eight-view sheet using Blender" };
        var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        Library.Children.Add(button);
        button.Click += (_, _) => Safe(() =>
        {
            menu.Items.Clear();
            if (Directory.Exists(recipes))
                foreach (var path in Directory.EnumerateFiles(recipes, "*.json").OrderBy(p => p))
                {
                    var item = new MenuItem { Header = Pretty(Path.GetFileNameWithoutExtension(path).Replace('-', ' ')) };
                    item.Click += (_, _) => BuildObject(path, button);
                    menu.Items.Add(item);
                }
            var choose = new MenuItem { Header = "Browse for a recipe…" };
            choose.Click += (_, _) => Safe(() =>
            {
                var file = new OpenFileDialog { Filter = "Object recipe (*.json)|*.json", Title = "Choose an object recipe" };
                if (file.ShowDialog(this) == true) BuildObject(file.FileName, button);
            });
            menu.Items.Add(choose);
            menu.IsOpen = true;
        });
    }

    // The sliders and choices for one recipe's settings, and the values they stand at.
    internal sealed class PropControls
    {
        public readonly StackPanel Panel = new();
        public readonly Dictionary<string, double> Values;
        public readonly Dictionary<string, Slider> Sliders = [];
        public readonly Dictionary<string, Button[]> Picks = [];
        readonly PropPlan plan;
        readonly Dictionary<string, Action<double>> show = [];

        public PropControls(PropPlan plan, IReadOnlyDictionary<string, double>? start = null)
        {
            this.plan = plan;
            Values = PropSettings.Values(plan.Settings);
            foreach (var setting in plan.Settings)
                if (setting.IsChoice) AddPick(setting); else AddSlider(setting);
            Reset();
            // Settings from the last build. A recipe edited since then may no longer allow them.
            foreach (var setting in plan.Settings)
                if (start != null && start.TryGetValue(setting.Name, out double v))
                    try { show[setting.Name](setting.Allow(v)); } catch (InvalidDataException) { }
        }

        public void Reset()
        {
            foreach (var setting in plan.Settings) show[setting.Name](setting.Default);
        }

        void AddSlider(PropSetting setting)
        {
            var row = new DockPanel { Margin = new(0, 10, 0, 0) };
            Panel.Children.Add(row);
            var number = Text(row, "", Mint);
            DockPanel.SetDock(number, Dock.Right);
            Text(row, setting.Label);
            double range = setting.High - setting.Low, notch = setting.Step ?? (range >= 5 ? .1 : range >= .2 ? .01 : .001);
            var slider = new Slider
            {
                Minimum = setting.Low, Maximum = setting.High, TickFrequency = notch, SmallChange = notch,
                LargeChange = setting.Step ?? notch * 5, IsSnapToTickEnabled = true, IsMoveToPointEnabled = true
            };
            System.Windows.Automation.AutomationProperties.SetName(slider, setting.Label);
            void Read()
            {
                // Sliders gather tiny rounding errors, which would show in the size of the object.
                Values[setting.Name] = Math.Clamp(Math.Round(slider.Value, 4), setting.Low, setting.High);
                number.Text = setting.Show(Values[setting.Name]);
            }
            slider.ValueChanged += (_, _) => Read();
            show[setting.Name] = v => { slider.Value = v; Read(); };
            Sliders[setting.Name] = slider;
            Panel.Children.Add(slider);
        }

        void AddPick(PropSetting setting)
        {
            Text(Panel, setting.Label).Margin = new(3, 13, 3, 5);
            var row = new WrapPanel();
            Panel.Children.Add(row);
            var buttons = setting.Choices.Select(choice =>
            {
                var button = new Button { Content = choice.Name };
                button.Click += (_, _) => show[setting.Name](choice.Value);
                row.Children.Add(button);
                return button;
            }).ToArray();
            Picks[setting.Name] = buttons;
            show[setting.Name] = v =>
            {
                Values[setting.Name] = v;
                for (int i = 0; i < buttons.Length; i++)
                {
                    bool on = setting.Choices[i].Value == v;
                    if (on) { buttons[i].Background = Mint; buttons[i].Foreground = Dark; }
                    else { buttons[i].ClearValue(BackgroundProperty); buttons[i].ClearValue(ForegroundProperty); }
                    System.Windows.Automation.AutomationProperties.SetName(buttons[i], $"{setting.Label}: {setting.Choices[i].Name}{(on ? ", chosen" : "")}");
                }
            };
        }
    }

    // What each recipe was last built with, so one more small change does not start from scratch.
    readonly Dictionary<string, Dictionary<string, double>> builtWith = new(StringComparer.OrdinalIgnoreCase);

    Window PropDialog(PropPlan plan, PropControls controls)
    {
        var panel = new DockPanel { Margin = new(16) };
        var dialog = new Window
        {
            Title = "Build " + plan.Name, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 380, SizeToContent = SizeToContent.Height, MaxHeight = 760, ResizeMode = ResizeMode.NoResize,
            Background = (Brush)Resources["Panel"], Foreground = Foreground, FontSize = FontSize,
            ShowInTaskbar = false, Content = panel
        };
        dialog.Resources.MergedDictionaries.Add(Resources);
        var intro = Text(panel, "Adjust the object, then build it.");
        DockPanel.SetDock(intro, Dock.Top);
        var actions = new DockPanel { Margin = new(0, 16, 0, 0), LastChildFill = false };
        DockPanel.SetDock(actions, Dock.Bottom);
        panel.Children.Add(actions);
        B(actions, "Reset", controls.Reset, false, "Put every setting back to where the recipe starts.");
        var build = B(actions, "Build…", () => dialog.DialogResult = true, true);
        build.IsDefault = true;
        DockPanel.SetDock(build, Dock.Right);
        var cancel = B(actions, "Cancel", () => dialog.DialogResult = false);
        cancel.IsCancel = true;
        DockPanel.SetDock(cancel, Dock.Right);
        controls.Panel.Margin = new(0, 0, 10, 0);
        panel.Children.Add(new ScrollViewer { Content = controls.Panel });
        return dialog;
    }

    async void BuildObject(string path, Button button)
    {
        if (!button.IsEnabled) return;
        try
        {
            var blender = BlenderBridge.Find() ?? throw new InvalidOperationException(BlenderBridge.Missing);
            var plan = PropRecipe.Open(File.ReadAllText(path));
            string name = plan.Name;
            Dictionary<string, double>? values = null;
            if (plan.Settings.Count > 0)
            {
                var controls = new PropControls(plan, builtWith.GetValueOrDefault(path));
                var dialog = PropDialog(plan, controls);
                dialog.Owner = this;
                if (dialog.ShowDialog() != true) return;
                values = controls.Values;
                builtWith[path] = values;
            }
            var save = new SaveFileDialog
            {
                Title = "Build " + name, Filter = "3D object (*.glb)|*.glb", DefaultExt = ".glb",
                FileName = Path.GetFileNameWithoutExtension(path) + ".glb"
            };
            if (save.ShowDialog(this) != true) return;
            string model = save.FileName;
            if (!string.Equals(Path.GetExtension(model), ".glb", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Save the model with a .glb extension.");
            var sheet = Path.Combine(Path.GetDirectoryName(model)!, Path.GetFileNameWithoutExtension(model) + "-sheet.png");
            if (File.Exists(sheet) && MessageBox.Show(this, "Replace the existing picture sheet?\n" + sheet,
                "Build object", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            button.IsEnabled = false;
            button.Content = "Building object…";
            Say($"Building {name} in Blender. You can keep editing.");
            await Task.Run(() => PropBuilder.Build(path, model, sheet, blender, AppContext.BaseDirectory, settings: values));
            if (!IsLoaded) return;
            Say($"Built {name} and its picture sheet.");
            var picture = new System.Windows.Media.Imaging.BitmapImage();
            picture.BeginInit();
            picture.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            picture.CreateOptions = System.Windows.Media.Imaging.BitmapCreateOptions.IgnoreImageCache;
            picture.UriSource = new Uri(sheet);
            picture.EndInit();
            var panel = new DockPanel { Margin = new Thickness(12) };
            var caption = Text(panel, "Saved " + model + "\n" + sheet);
            DockPanel.SetDock(caption, Dock.Bottom);
            panel.Children.Add(new Image { Source = picture, Stretch = Stretch.Uniform });
            new Window { Title = name, Owner = this, Width = Math.Min(980, ActualWidth), Height = Math.Min(850, ActualHeight),
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Ink("171A23"), Content = panel }.Show();
        }
        catch (Exception e)
        {
            if (IsLoaded) MessageBox.Show(this, e.Message, "Build object", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { button.IsEnabled = true; button.Content = "Build an object   ▾"; }
    }
}
