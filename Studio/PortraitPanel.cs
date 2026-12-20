namespace Studio;

public partial class Editor
{
    string? portraitId;
    string faceTab = "Shape";
    bool EditingPortrait => mode == "Sculpt" && portraitId != null && portraitId == Current?.Id && Current.Portrait != null;

    void OpenPortrait(Prop p, string tab = "Shape")
    {
        if (p.Portrait == null) { Remember(); p.InitializePortrait(); }
        portraitId = p.Id;
        faceTab = tab;
        InspectorScroll.ScrollToTop();
        Refresh(); FocusHead(p);
        Say("Drag to turn the head. Double-click a slider to reset it. Changes apply to every frame.");
    }
    void PortraitPanel(Prop p)
    {
        Heading.Text = faceTab == "Hair" ? "Hair studio" : "Face studio";
        var back = Row();
        B(back, "‹  Brushes", () => Switch("Sculpt"));
        B(back, "Front", () => FocusHead(p));
        B(back, "¾", () => Camera(-.68f, 0), false, "Three-quarter view");
        B(back, "Side", () => Camera(-MathF.PI / 2, 0));
        if (faceTab == "Hair") { HairPanel(p); return; }
        Section(Inspector, "Face controls");
        var tabs = Row();
        foreach (var label in new[] { "Shape", "Eyes", "Color", "Mouth" })
            B(tabs, label, () => { faceTab = label; Inspect(); }, label == faceTab);
        B(tabs, "Hair", () => OpenPortrait(p, "Hair"));
        void Slider(string title, float value, Action<float> set, float min = -1, float max = 1, float reset = 0)
            => Slide(title, "portrait", min, max, reset, set, value);
        var shape = p.Portrait!;
        var paint = p.Paint;
        if (faceTab == "Shape")
        {
            Slider("Jaw width", shape.Jaw, v => p.ShapeFace(p.Portrait! with { Jaw = v }));
            Slider("Cheek fullness", shape.Cheeks, v => p.ShapeFace(p.Portrait! with { Cheeks = v }));
            Slider("Chin length", shape.Chin, v => p.ShapeFace(p.Portrait! with { Chin = v }));
            Slider("Chin width", shape.ChinWidth, v => p.ShapeFace(p.Portrait! with { ChinWidth = v }));
            Slider("Chin depth", shape.ChinDepth, v => p.ShapeFace(p.Portrait! with { ChinDepth = v }));
            Slider("Nose profile", shape.Nose, v => p.ShapeFace(p.Portrait! with { Nose = v }));
            Slider("Lip profile", shape.Lips, v => p.ShapeFace(p.Portrait! with { Lips = v }));
            Hint("Use Side to check the profile. These controls keep your hand sculpting.");
            B(Inspector, "Reset face shape", () => Change(() => p.ShapeFace(new())));
        }
        else if (!paint.Visible) Hint("Show details to edit the eyes, brows and mouth.");
        else if (faceTab == "Eyes")
        {
            Slider("Eye width", paint.EyeWidth, v => p.Paint = p.Paint with { EyeWidth = v }, .75f, 1.16f, 1);
            Slider("Eye opening", paint.Opening, v => p.Paint = p.Paint with { Opening = v }, .56f, 1.28f, 1);
            Slider("Eye spacing", paint.Spacing, v => p.Paint = p.Paint with { Spacing = v }, .84f, 1.13f, 1);
            Slider("Outer tilt", paint.Tilt, v => p.Paint = p.Paint with { Tilt = v }, reset: .25f);
            Slider("Iris size", paint.Iris, v => p.Paint = p.Paint with { Iris = v }, .68f, 1.25f, 1);
            Slider("Upper lashes", paint.Lashes, v => p.Paint = p.Paint with { Lashes = v }, .55f, 1.4f, 1);
            Slider("Brow height", paint.Brow, v => p.Paint = p.Paint with { Brow = v });
            Slider("Brow arch", paint.Arch, v => p.Paint = p.Paint with { Arch = v }, reset: .35f);
        }
        else if (faceTab == "Color")
        {
            Section(Inspector, "Iris color");
            var row = Row();
            foreach (var (label, color) in new[] { ("Iris", 0x7164bf), ("Ocean", 0x357ed6), ("Jade", 0x258e81),
                ("Amber", 0xc8792d), ("Rose", 0xc34768), ("Earth", 0x865338) })
                B(row, label, () => Change(() => p.Paint = p.Paint with { Color = color }), paint.Color == color);
            B(Inspector, paint.Slit ? "Pupil   /   Slit" : "Pupil   /   Round", () => Change(() => p.Paint = p.Paint with { Slit = !p.Paint.Slit }));
            Slider("Blush", paint.Blush, v => p.Paint = p.Paint with { Blush = v }, 0, 1, .45f);
            Hint("Use Materials to change the skin color.");
        }
        else
        {
            Slider("Mouth width", paint.Mouth, v => p.Paint = p.Paint with { Mouth = v }, .65f, 1.45f, 1);
            Slider("Smile", paint.Smile, v => p.Paint = p.Paint with { Smile = v }, reset: .25f);
            Slider("Opening", paint.Part, v => p.Paint = p.Paint with { Part = v }, 0, 1);
            Hint("The expression is painted on the surface. Use Shape to adjust the lip profile.");
        }
        Section(Inspector, "Painted details");
        var actions = Row();
        B(actions, paint.Visible ? "Hide details" : "Show details", () => Change(() => p.Paint = p.Paint with { Visible = !p.Paint.Visible }));
        B(actions, "Reset paint", () => Change(() => p.Paint = new()));
        Hint("Paint follows your sculpture. Hidden details stay in the project and are left out of exports.");
    }
}
