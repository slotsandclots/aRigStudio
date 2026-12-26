namespace Studio;

public partial class Editor
{
    // Places are built the same way as objects, into a folder of their own. The scene stays as it is.
    void AddPlaceMenu()
    {
        var button = new Button { Content = "Build a place   ▾", ToolTip = "Make a room, street or clearing from pieces and props using Blender" };
        var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        Library.Children.Add(button);
        button.Click += (_, _) => Safe(() =>
        {
            menu.Items.Clear();
            foreach (string path in PlaceRecipe.Library(AppContext.BaseDirectory))
            {
                var item = new MenuItem { Header = Pretty(Path.GetFileNameWithoutExtension(path).Replace('-', ' ')) };
                item.Click += (_, _) => BuildPlace(path, button);
                menu.Items.Add(item);
            }
            var choose = new MenuItem { Header = "Browse for a place recipe…" };
            choose.Click += (_, _) => Safe(() =>
            {
                var file = new OpenFileDialog { Filter = "Place recipe (*.json)|*.json", Title = "Choose a place recipe" };
                if (file.ShowDialog(this) == true) BuildPlace(file.FileName, button);
            });
            menu.Items.Add(choose);
            menu.IsOpen = true;
        });
    }

    async void BuildPlace(string path, Button button)
    {
        if (!button.IsEnabled) return;
        try
        {
            var blender = BlenderBridge.Find() ?? throw new InvalidOperationException(BlenderBridge.Missing.Replace("props", "places"));
            var recipe = PlaceRecipe.Open(File.ReadAllText(path));
            Dictionary<string, double>? values = null;
            if (recipe.Settings.Count > 0)
            {
                var controls = new PropControls(recipe, builtWith.GetValueOrDefault(path));
                var dialog = PropDialog(recipe, controls);
                dialog.Owner = this;
                if (dialog.ShowDialog() != true) return;
                values = controls.Values;
                builtWith[path] = values;
            }
            // Everything a recipe can have wrong is said before asking where to save.
            var plan = PlaceBuilder.Plan(recipe, values, AppContext.BaseDirectory, Path.GetDirectoryName(path));
            var pick = new OpenFolderDialog { Title = "Choose where to put the place. It gets a folder of its own there." };
            if (pick.ShowDialog(this) != true) return;
            string name = Path.GetFileNameWithoutExtension(path), folder = Path.Combine(pick.FolderName, name);
            PlaceBuilder.CheckOutput(folder, plan, true);
            if (File.Exists(Path.Combine(folder, "layout.json")) && MessageBox.Show(this, "Replace the place that was built there before?\n" + folder,
                "Build a place", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            button.IsEnabled = false;
            button.Content = "Building place…";
            Say($"Building {plan.Name} in Blender. You can keep editing.");
            await Task.Run(() => PlaceBuilder.Build(plan, folder, blender, AppContext.BaseDirectory, unreal: true));
            if (!IsLoaded) return;
            Say($"Built {plan.Name} in {folder}.");
            string notes = plan.Warnings.Count == 0 ? "" : "\nCheck: " + string.Join("\nCheck: ", plan.Warnings);
            ShowSheet(plan.Name, "Saved in " + folder + notes, Path.Combine(folder, name + "-sheet.png"));
        }
        catch (Exception e)
        {
            if (IsLoaded) MessageBox.Show(this, e.Message, "Build a place", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { button.IsEnabled = true; button.Content = "Build a place   ▾"; }
    }

    void ShowSheet(string title, string caption, string sheet)
    {
        var picture = new System.Windows.Media.Imaging.BitmapImage();
        picture.BeginInit();
        picture.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
        picture.CreateOptions = System.Windows.Media.Imaging.BitmapCreateOptions.IgnoreImageCache;
        picture.UriSource = new Uri(sheet);
        picture.EndInit();
        var panel = new DockPanel { Margin = new Thickness(12) };
        var below = Text(panel, caption);
        DockPanel.SetDock(below, Dock.Bottom);
        panel.Children.Add(new Image { Source = picture, Stretch = Stretch.Uniform });
        new Window { Title = title, Owner = this, Width = Math.Min(980, ActualWidth), Height = Math.Min(850, ActualHeight),
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Ink("171A23"), Content = panel }.Show();
    }
}
