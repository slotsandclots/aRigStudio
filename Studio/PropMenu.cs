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

    async void BuildObject(string path, Button button)
    {
        if (!button.IsEnabled) return;
        try
        {
            var blender = BlenderBridge.Find() ?? throw new InvalidOperationException(BlenderBridge.Missing);
            var (name, _) = PropRecipe.Check(File.ReadAllText(path));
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
            await Task.Run(() => PropBuilder.Build(path, model, sheet, blender, AppContext.BaseDirectory));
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
