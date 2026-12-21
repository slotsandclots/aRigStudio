namespace Studio;

public partial class Editor
{
    // Absolute proportions keep repeated applications from compounding the
    // hip and upper-leg scaling at the same vertices.
    void HipPanel()
    {
        if (scene.Design is not { } design) return;
        Heading.Text = "Hip shape";
        Inspector.Children.Clear();
        InspectorScroll.ScrollToTop();
        var row = Row();
        B(row, "‹  Character", Inspect);
        B(row, "Front", () => Camera(0, 0));
        B(row, "¾", () => Camera(-.68f, 0));
        B(row, "Side", () => Camera(-MathF.PI / 2, 0));
        Section(Inspector, "Proportions");
        Slider Shape(string label, float current, float min, float max)
        {
            var dock = new DockPanel { Margin = new(1, 5, 1, 0) };
            var value = Text(dock, "", Mint);
            DockPanel.SetDock(value, Dock.Right);
            Text(dock, label);
            Inspector.Children.Add(dock);
            var slider = new Slider { Minimum = min, Maximum = max, Value = current,
                IsMoveToPointEnabled = true, Margin = new(2, 2, 2, 6) };
            void Update() => value.Text = $"{slider.Value * 100:0.#}%";
            slider.ValueChanged += (_, _) => Update();
            Update();
            Inspector.Children.Add(slider);
            return slider;
        }
        var body = design.Body;
        var waist = Shape("Waist", body.Waist * scene.Get("waist", 1), .68f, 1.25f);
        var width = Shape("Hip width", body.Hips * scene.Get("hips", 1), .80f, 1.55f);
        var seat = Shape("Seat depth", body.Glutes, .80f, 1.55f);
        var thighs = Shape("Upper thighs", body.Thighs * scene.Get("s/leftUpperLeg/x", 1), .80f, 1.50f);
        Section(Inspector, "Starting shapes");
        var presets = Row();
        void Set(double w, double h, double s, double t) =>
            (waist.Value, width.Value, seat.Value, thighs.Value) = (w, h, s, t);
        B(presets, "Straight", () => Set(1, 1, 1, 1));
        B(presets, "Balanced", () => Set(.96, 1.075, 1.14, 1.13));
        B(presets, "Curved", () => Set(.91, 1.20, 1.21, 1.20));
        B(Inspector, "Apply and refit clothing", () =>
        {
            ApplyHipShape((float)waist.Value, (float)width.Value, (float)seat.Value, (float)thighs.Value);
            HipPanel();
        }, true);
        Hint("Apply to see your changes. This replaces the waist, hip and thigh adjustments under Curves. Ctrl+Z restores your previous shape.");
    }

    void ApplyHipShape(float waist, float width, float seat, float thighs)
    {
        if (scene.Design == null) return;
        var recipe = JsonSerializer.Deserialize<CharacterRecipe>(JsonSerializer.Serialize(scene.Design))!;
        (recipe.Body.Waist, recipe.Body.Hips, recipe.Body.Glutes, recipe.Body.Thighs) = (waist, width, seat, thighs);
        ApplyBodyDesign(recipe, curves: false);
        Say("Updated proportions and refitted clothing.");
    }
}
