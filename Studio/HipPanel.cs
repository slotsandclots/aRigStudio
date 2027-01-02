namespace Studio;

public partial class Editor
{
    // Absolute proportions keep repeated applications from compounding the
    // hip and upper-leg scaling at the same vertices.
    void HipPanel()
    {
        if (NeedsPortraitDecision()) return;
        if (scene.Design is not { } design) return;
        bool male = MaleBody.Wanted(design.Body);
        Heading.Text = "Body and legs";
        Inspector.Children.Clear();
        InspectorScroll.ScrollToTop();
        var row = Row();
        B(row, "‹  Character", Inspect);
        B(row, "Front", () => Camera(0, 0));
        B(row, "¾", () => Camera(-.68f, 0));
        B(row, "Side", () => Camera(-MathF.PI / 2, 0));
        Section(Inspector, "Proportions");
        var initial = new Dictionary<Slider, float>();
        float? ChangeTo(Slider slider) => (float)slider.Value == initial[slider] ? null : (float)slider.Value;
        Slider Shape(string label, float current, float min, float max, Panel? host = null)
        {
            var dock = new DockPanel { Margin = new(1, 5, 1, 0) };
            var value = Text(dock, "", Mint);
            DockPanel.SetDock(value, Dock.Right);
            Text(dock, label);
            host ??= Inspector;
            host.Children.Add(dock);
            var slider = new Slider { Minimum = min, Maximum = max, Value = current,
                IsMoveToPointEnabled = true, Margin = new(2, 2, 2, 6) };
            void Update() => value.Text = $"{slider.Value * 100:0.#}%";
            slider.ValueChanged += (_, _) => Update();
            initial[slider] = (float)slider.Value;
            Update();
            host.Children.Add(slider);
            return slider;
        }
        var body = design.Body;
        Func<CurveChanges> curveEdits = () => default;
        if (!male)
        {
            var all = Shape("Set all curves", body.Hourglass, 0, 1);
            var bases = Row();
            var details = new StackPanel();
            var group = new Expander { Content = details, Foreground = Mint, IsExpanded = body.SplitCurves,
                Margin = new(0, 6, 0, 6) };
            Inspector.Children.Add(group);
            var chest = Shape("Chest fullness", body.ChestStrength, 0, 1, details);
            var taper = Shape("Waist taper", body.WaistStrength, 0, 1, details);
            var hip = Shape("Hip and seat curve", body.HipStrength, 0, 1, details);
            var thigh = Shape("Thigh curve", body.ThighStrength, 0, 1, details);
            Slider[] regions = [chest, taper, hip, thigh];
            void UpdateHeader() => group.Header = regions.All(r => r.Value == all.Value)
                ? "Adjust individual curves" : "Individual curves · Custom";
            void SetRegions(double value)
            {
                foreach (var region in regions) region.Value = value;
                UpdateHeader();
            }
            void SetAll(double value)
            {
                if (all.Value == value) SetRegions(value);
                else all.Value = value;
            }
            all.ValueChanged += (_, _) => SetRegions(all.Value);
            foreach (var region in regions) region.ValueChanged += (_, _) => UpdateHeader();
            UpdateHeader();
            B(bases, "Original", () => SetAll(0));
            B(bases, "Soft", () => SetAll(.5));
            B(bases, "Hourglass", () => SetAll(1));
            B(bases, "Rounded", () =>
            {
                SetAll(1);
                (taper.Value, hip.Value, thigh.Value) = (.55, .75, .90);
                group.IsExpanded = true;
            });
            Hint("Rounded keeps full chest volume with a softer waist taper. The hip curve also moves the hip joints.");
            curveEdits = () => ChangeTo(all) is float strength
                ? new(strength, (float)chest.Value, (float)taper.Value, (float)hip.Value, (float)thigh.Value)
                : new(null, ChangeTo(chest), ChangeTo(taper), ChangeTo(hip), ChangeTo(thigh));
        }
        var waist = Shape("Waist", body.Waist * scene.Get("waist", 1), male ? MaleBody.WaistLow : .62f, male ? MaleBody.WaistHigh : 1.38f);
        var width = Shape("Hip width", body.Hips * scene.Get("hips", 1), male ? MaleBody.HipsLow : .80f, male ? MaleBody.HipsHigh : 1.65f);
        var spacing = Shape("Hip joint spacing", body.HipSpacing, BodySpec.MinSpacing, BodySpec.MaxSpacing);
        Hint("Hip width shapes the outline. Joint spacing moves the leg pivots and nearby skin while keeping the knees and feet in place at rest.");
        // A male body has its own back and takes a build instead of a seat depth.
        var seat = male ? null : Shape("Seat depth", body.Glutes, .80f, 1.75f);
        var build = male ? Shape("Build, slim to broad", body.Build, 0, 1) : null;
        var muscle = male ? Shape("Muscle", body.Muscle, 0, 1) : null;
        Section(Inspector, "Motion fitting");
        var bend = Shape("Hip bend support", body.BendSupport, 0, 1);
        var twist = Shape("Forearm twist support", body.TwistSupport, 0, 1);
        var volume = Shape("Knee and elbow volume", body.JointVolume, 0, 1);
        var fit = Row();
        B(fit, "Off", () => (bend.Value, twist.Value, volume.Value) = (0, 0, 0));
        B(fit, "Full support", () => (bend.Value, twist.Value, volume.Value) = (1, 1, 1));
        Hint("Volume adds four helper joints. Export animations from this rig to keep their motion.");
        Section(Inspector, "Shoulders and arms");
        var shoulders = Shape("Shoulders", body.Shoulders, male ? MaleBody.ShouldersLow : .82f, male ? MaleBody.ShouldersHigh : 1.24f);
        var blend = Shape("Underarm smoothing", body.ShoulderBlend, 0, 1);
        var upper = Shape("Upper arm length", body.UpperArmLength, BodySpec.MinArm, BodySpec.MaxArm);
        var lower = Shape("Forearm length", body.ForearmLength, BodySpec.MinArm, BodySpec.MaxArm);
        var thickness = Shape("Arm thickness", body.ArmThickness, .8f, male ? 1.2f : 1.45f);
        Hint("Length changes move the joints and replace the Arm length scale on both sides. Check hand contacts after refitting.");
        Section(Inspector, "Legs");
        var thighs = Shape("Upper thighs", body.Thighs * scene.Get("s/leftUpperLeg/x", 1), .80f, male ? MaleBody.ThighsHigh : 1.65f);
        var length = Shape("Leg length", body.LegLength, .85f, 1.28f);
        var calves = Shape("Calves", body.Calves, .80f, 1.20f);
        Section(Inspector, male ? "Build only (height and face stay)" : "Hip and thigh presets");
        var presets = Row();
        if (male)
        {
            void Man(double b, double m) => (build!.Value, muscle!.Value, shoulders!.Value, waist.Value) = (b, m, .96, .90);
            B(presets, "Slim", () => Man(0, .2));
            B(presets, "Average", () => Man(.42, .45));
            B(presets, "Broad", () => Man(1, .9));
        }
        else
        {
            void Set(double w, double h, double s, double t) =>
                (waist.Value, width.Value, seat!.Value, thighs.Value) = (w, h, s, t);
            B(presets, "Straight", () => Set(1, 1, 1, 1));
            B(presets, "Balanced", () => Set(.96, 1.075, 1.14, 1.13));
            B(presets, "Curved", () => Set(.91, 1.20, 1.21, 1.20));
        }
        B(Inspector, "Apply and refit clothing", () =>
        {
            ApplyHipAndLegShape(ChangeTo(waist), ChangeTo(width), seat == null ? null : ChangeTo(seat), ChangeTo(thighs),
                ChangeTo(length), ChangeTo(calves), build == null ? null : ChangeTo(build), muscle == null ? null : ChangeTo(muscle),
                ChangeTo(shoulders), ChangeTo(spacing),
                new ArmChanges(ChangeTo(upper), ChangeTo(lower), ChangeTo(thickness), ChangeTo(blend)),
                curveEdits(), new MotionChanges(ChangeTo(bend), ChangeTo(twist), ChangeTo(volume)));
            HipPanel();
        }, true);
        Hint("Apply to refit clothing across the animation. Only sliders you change replace their matching Curves adjustments. Ctrl+Z restores your previous shape.");
    }

    readonly record struct MotionChanges(float? Bend, float? Twist, float? Volume);
    readonly record struct CurveChanges(float? All, float? Chest, float? Waist, float? Hip, float? Thigh);
    readonly record struct ArmChanges(float? Upper, float? Lower, float? Thickness, float? Blend);

    void ApplyHipShape(float waist, float width, float seat, float thighs)
        => ApplyHipAndLegShape(waist, width, seat, thighs, null, null);

    void ApplyHipAndLegShape(float? waist, float? width, float? seat, float? thighs, float? length, float? calves,
        float? build = null, float? muscle = null, float? shoulders = null, float? spacing = null, ArmChanges arms = default, CurveChanges curves = default,
        MotionChanges motion = default)
    {
        if (scene.Design == null) return;
        if (motion == default && curves == default && arms == default && (waist ?? width ?? seat ?? thighs ?? length ?? calves ?? build ?? muscle ?? shoulders ?? spacing) == null) return;
        var recipe = LegShape.Copy(scene.Design, length, calves);
        if (motion.Bend.HasValue) recipe.Body.BendSupport = motion.Bend.Value;
        if (motion.Twist.HasValue) recipe.Body.TwistSupport = motion.Twist.Value;
        if (motion.Volume.HasValue) recipe.Body.JointVolume = motion.Volume.Value;
        if (curves != default) recipe.Body.SetCurves(curves.All, curves.Chest, curves.Waist, curves.Hip, curves.Thigh);
        if (waist.HasValue) recipe.Body.Waist = waist.Value;
        if (width.HasValue) recipe.Body.Hips = width.Value;
        if (seat.HasValue) recipe.Body.Glutes = seat.Value;
        if (thighs.HasValue) recipe.Body.Thighs = thighs.Value;
        if (build.HasValue) recipe.Body.Build = build.Value;
        if (muscle.HasValue) recipe.Body.Muscle = muscle.Value;
        if (shoulders.HasValue) recipe.Body.Shoulders = shoulders.Value;
        if (spacing.HasValue) recipe.Body.HipSpacing = spacing.Value;
        if (arms.Upper.HasValue) recipe.Body.UpperArmLength = arms.Upper.Value;
        if (arms.Lower.HasValue) recipe.Body.ForearmLength = arms.Lower.Value;
        if (arms.Thickness.HasValue) recipe.Body.ArmThickness = arms.Thickness.Value;
        if (arms.Blend.HasValue) recipe.Body.ShoulderBlend = arms.Blend.Value;
        bool pivotsMoved = recipe.Body.SocketSpacing != scene.Design.Body.SocketSpacing;
        try
        {
            rig = LegShape.Refit(scene, rig, recipe, Remember,
                LegShape.Overrides(waist.HasValue, width.HasValue, thighs.HasValue, arms.Upper.HasValue || arms.Lower.HasValue));
        }
        catch (InvalidOperationException e) { Say(e.Message); return; }
        Refresh();
        Say((length.HasValue || pivotsMoved) && scene.Keys.Count > 0
            ? "Leg fit changed. For a stationary clip, use Animate → Hold feet through clip again."
            : "Updated proportions and refitted clothing.");
    }
}
