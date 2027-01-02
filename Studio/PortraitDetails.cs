using System.Windows.Automation;

namespace Studio;

public partial class Editor
{
    bool pendingPortrait;
    bool NeedsPortraitDecision()
    {
        if (!pendingPortrait) return false;
        Say("Choose Apply portrait or Cancel before continuing.");
        return true;
    }

    // These changes affect texture generation or the head under the hair.
    // Stage them on a copy so dragging a slider never rebuilds the whole rig.
    void PortraitDetails(CharacterRecipe source)
    {
        if (NeedsPortraitDecision()) return;
        var next = LegShape.Copy(source, null, null);
        var face = next.Face;
        var eyes = face.Eyes;
        var head = face.Head ?? new HeadSpec();
        Inspector.Children.Clear();
        InspectorScroll.ScrollToTop();
        Heading.Text = "Portrait details";

        void Back()
        {
            pendingPortrait = false;
            Inspect();
            InspectorScroll.ScrollToTop();
        }

        void Apply()
        {
            if (head != (source.Face.Head ?? new HeadSpec())) face.Head = head;
            if (JsonSerializer.Serialize(face) == JsonSerializer.Serialize(source.Face)) { Back(); return; }
            var cursor = Mouse.OverrideCursor;
            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                rig = LegShape.Refit(scene, rig, next, Remember);
                pendingPortrait = false;
                Refresh();
                InspectorScroll.ScrollToTop();
                Say("Updated the head and eyes. Undo restores the previous portrait.");
            }
            finally { Mouse.OverrideCursor = cursor; }
        }

        var row = Row();
        B(row, "Cancel", Back);
        B(row, "Apply portrait", Apply, true);
        B(Row(), "Model study…", OpenModelStudy);
        Hint("Pin the current face in Model study. Apply once to rebuild the head, hair and textures. Choose Cancel to discard changes.");

        void Adjust(string name, float current, Action<float> change, float min = 0, float max = 1)
        {
            var label = new DockPanel { Margin = new(1, 4, 1, 0) };
            Inspector.Children.Add(label);
            var value = Text(label, "", Mint);
            DockPanel.SetDock(value, Dock.Right);
            Text(label, name);
            var slider = new Slider { Minimum = min, Maximum = max, Value = current,
                IsMoveToPointEnabled = true, Margin = new(2, 0, 2, 3), SmallChange = .01, LargeChange = .1 };
            AutomationProperties.SetName(slider, name);
            void Show() => value.Text = $"{slider.Value:0%}";
            slider.ValueChanged += (_, _) => { pendingPortrait = true; change((float)slider.Value); Show(); };
            slider.MouseDoubleClick += (_, e) => { slider.Value = current; e.Handled = true; };
            Show();
            Inspector.Children.Add(slider);
        }

        Section(Inspector, "Eyes");
        Adjust("Iris detail", eyes.Detail, v => eyes.Detail = v);
        Adjust("Iris shading", eyes.Depth, v => eyes.Depth = v);
        Adjust("Iris size", eyes.IrisSize, v => eyes.IrisSize = v, .8f, 1.3f);
        Adjust("Lid shadow", eyes.LidShadow, v => eyes.LidShadow = v);
        Adjust("Lid line", eyes.LineWeight, v => eyes.LineWeight = v, .3f);
        Section(Inspector, "Head shape");
        Adjust("Eye spacing", head.EyeSpacing, v => head.EyeSpacing = v, -1);
        Adjust("Eye height", head.EyeHeight, v => head.EyeHeight = v, -1);
        Adjust("Cheekbones", head.Cheekbones, v => head.Cheekbones = v, -1);
        Adjust("Jaw corner", head.JawCorner, v => head.JawCorner = v, -1);
        Adjust("Jaw angle", head.JawAngle, v => head.JawAngle = v);
        Adjust("Chin width", head.ChinWidth, v => head.ChinWidth = v, -1);
        Adjust("Profile", head.Profile, v => head.Profile = v);
        if (!MaleBody.Wanted(next.Body))
        {
            Section(Inspector, "Painted accents");
            Adjust("Lip line", face.LipLine, v => face.LipLine = v);
            Adjust("Chin shadow", face.ChinShadow, v => face.ChinShadow = v);
        }
        Hint("Double-click a slider to restore its value from when you opened this panel.");
        B(Row(), "Apply portrait", Apply, true);
    }
}
