using System.Text.Json.Nodes;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;

namespace Studio;

public partial class Editor
{
    // The settings window for props, without Blender: sliders, choices, reset, and what they hand on.
    partial void CheckPropSettings(Action<string> capture, Action<bool, string> require)
    {
        string before = scene.Pack();
        void Picture(Window dialog, string name)
        {
            var content = (FrameworkElement)dialog.Content;
            content.Measure(new Size(dialog.Width - 16, dialog.MaxHeight));
            content.Arrange(new Rect(0, 0, dialog.Width - 16, content.DesiredSize.Height));
            content.UpdateLayout();
            var size = new Size(content.ActualWidth + 32, content.ActualHeight + 32);
            var target = new RenderTargetBitmap((int)Math.Ceiling(size.Width), (int)Math.Ceiling(size.Height), 96, 96, PixelFormats.Pbgra32);
            var back = new DrawingVisual();
            using (var draw = back.RenderOpen()) draw.DrawRectangle(dialog.Background, null, new Rect(size));
            target.Render(back); target.Render(content);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(target));
            using var file = File.Create($"checks/{name}.png");
            encoder.Save(file);
        }
        static bool HasFormula(JsonNode? node) => node switch
        {
            JsonObject o => o.ContainsKey("when") || o.Any(p => p.Key != "text" && HasFormula(p.Value)),
            JsonArray a => a.Any(HasFormula),
            JsonValue v => v.TryGetValue(out string? s) && s.StartsWith('='),
            _ => false
        };

        var paths = PropRecipe.Library(AppContext.BaseDirectory);
        int adjustable = 0;
        foreach (string path in paths)
        {
            var plan = PropRecipe.Open(File.ReadAllText(path));
            string name = Path.GetFileNameWithoutExtension(path);
            var controls = new PropControls(plan);
            require(controls.Sliders.Count + controls.Picks.Count == plan.Settings.Count, "Missing prop controls for " + name);
            if (plan.Settings.Count == 0) continue;
            adjustable++;
            var start = PropSettings.Values(plan.Settings);
            void Same(string when) => require(plan.Settings.All(s => controls.Values[s.Name] == start[s.Name]), $"{name} settings {when}");
            Same("do not start at the recipe's own values");
            foreach (bool high in new[] { false, true })
            {
                foreach (var s in plan.Settings)
                    if (s.IsChoice) controls.Picks[s.Name][high ? ^1 : 0].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    else controls.Sliders[s.Name].Value = high ? s.High : s.Low;
                require(plan.Settings.All(s => controls.Values[s.Name] == (s.IsChoice ? s.Choices[high ? ^1 : 0].Value : high ? s.High : s.Low)), name + " controls did not reach their ends");
                require(!HasFormula(PropSettings.Resolve(plan.Recipe, PropSettings.Values(plan.Settings, controls.Values))), name + " left a formula for Blender");
            }
            var again = new PropControls(plan, controls.Values);
            require(plan.Settings.All(s => again.Values[s.Name] == controls.Values[s.Name]), name + " forgot the last settings");
            if (name is "bedside-table" or "potion-bottle") Picture(PropDialog(plan, controls), "prop-settings-" + name);
            controls.Reset();
            Same("did not reset");
        }
        require(adjustable >= 8, $"Only {adjustable} adjustable props");
        require(scene.Pack() == before, "Prop settings changed the scene");
    }
}
