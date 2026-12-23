using System.Globalization;
namespace Studio;

// The Draw hair panel and the pen, points, brush and guide tools it puts on the view.
// Engine/DrawnHairEdit.cs does the work; everything here can also be done with draw-hair instructions.
public partial class Editor
{
    int hairGroup, hairStrand = -1, hairPoint = -1;
    string hairTool = "Draw", hairBrush = "Pull";
    float hairBrushSize = 46, hairBrushStrength = .7f, hairSoft = .8f;
    bool hairOver, hairGuide = true;

    HairGroup? HairGroupNow => scene.Design?.DrawnHair?.Find(hairGroup);
    HairStrand? HairStrandNow => HairGroupNow is { Fill: null } g && hairStrand >= 0 && hairStrand < g.Strands.Count ? g.Strands[hairStrand] : null;

    partial void DrawHairButton(Panel host)
    {
        if (scene.Design != null) B(host, "Draw hair", OpenDrawHair, true, "Draw strands on the head, or fill in whole hairstyles");
    }
    void OpenDrawHair()
    {
        if (HairGroupNow == null) PickHairGroup(scene.Design?.DrawnHair?.Groups.LastOrDefault()?.Id ?? 0);
        FrameHair(-.35f, .12f);
        OpenCreatorPanel(DrawHairPanel, new HairTool(this));
    }
    void FrameHair(float spin, float tilt)
    {
        Stop();
        View.Center = V.Transform(new V(0, .03f, 0), rig.World["head"]);
        View.Zoom = 3.3f; View.Spin = spin; View.Tilt = tilt;
        Draw();
    }
    void PickHairGroup(int id) { hairGroup = id; hairStrand = hairPoint = -1; }

    // One button press or instruction, one undo step.
    void ChangeHair(Action<DrawnHair> edit)
    {
        rig = HairEdit.Change(scene, rig, edit, Remember);
        Refresh();
    }
    void AddHairGroup(bool made)
    {
        int id = 0;
        ChangeHair(h => id = HairEdit.Add(h, new HairGroup { Name = made ? "Filled hair" : "Strands", Fill = made ? new() : null }).Id);
        PickHairGroup(id);
        if (!made) hairTool = "Draw";
        Refresh();
        Say(made ? "Filled a group with strands. Shape it with the sliders." : "Draw on the head from root to tip.");
    }
    void StartHair(string style)
    {
        ChangeHair(h =>
        {
            HairEdit.Start(h, style);
            if (!HairEdit.Bald(scene.Design!)) h.HideFringe = h.HideSides = h.HideBack = true;
        });
        PickHairGroup(scene.Design!.DrawnHair!.Groups[^1].Id);
        Refresh();
    }
    void SaveHair(string path, bool all) => Scene.Write(path, System.Text.Encoding.UTF8.GetBytes(all ? HairEdit.Write(scene.Design!.DrawnHair!) : HairEdit.Write(HairGroupNow!)));
    void LoadHair(string path)
    {
        if (new FileInfo(path).Length > 20_000_000) throw new InvalidDataException("This hair file is too large.");
        var from = HairEdit.Read(File.ReadAllText(path));
        ChangeHair(h => HairEdit.Load(h, from, false));
        PickHairGroup(scene.Design!.DrawnHair!.Groups[^1].Id);
        Refresh();
    }
    const string HairFilter = "Hair (*.hair.json)|*.hair.json|All files (*.*)|*.*";

    void HairSlide(string title, float value, float low, float high, float reset, Func<float, string> show, Action<float> set)
    {
        var dock = new DockPanel { Margin = new(1, 5, 1, 0) };
        var label = Text(dock, show(value), Mint); DockPanel.SetDock(label, Dock.Right); Text(dock, title);
        var slider = new Slider { Minimum = low, Maximum = high, Value = value, IsMoveToPointEnabled = true, Margin = new(2, 0, 2, 2) };
        Inspector.Children.Add(dock); Inspector.Children.Add(slider);
        bool holding = false, remembered = false;
        Dictionary<string, V>? bones = null;
        slider.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { slider.Value = reset; e.Handled = true; return; }
            holding = true; remembered = false;
        };
        slider.PreviewMouseLeftButtonUp += (_, _) => holding = false;
        slider.LostMouseCapture += (_, _) => holding = false;
        // The value in the project, which instructions can set beyond the ends of the slider.
        float kept = value; bool putBack = false;
        slider.ValueChanged += (_, e) => Safe(() =>
        {
            if (putBack) return;
            // Dragging changes the project in place, so a limit across all groups is looked at first.
            set((float)e.NewValue);
            try { scene.Design!.DrawnHair!.Check(); }
            catch (InvalidDataException x)
            {
                set(kept); Say(x.Message);
                putBack = true; slider.Value = kept; putBack = false;
                return;
            }
            if (!holding || !remembered)
            {
                set(kept); Remember(); set((float)e.NewValue);
                bones = HairEdit.Places(rig);
            }
            remembered = true; kept = (float)e.NewValue;
            label.Text = show(kept);
            HairEdit.Finish(scene, rig, bones!);
            Draw();
        });
    }
    static string Centimetres(float v) => (v * 100).ToString("0.0", CultureInfo.InvariantCulture) + " cm";
    static string Share(float v) => (v * 100).ToString("0", CultureInfo.InvariantCulture) + "%";
    static string Degrees(float v) => v.ToString("0", CultureInfo.InvariantCulture) + "°";
    static string Whole(float v) => v.ToString("0", CultureInfo.InvariantCulture);

    void DrawHairPanel()
    {
        Heading.Text = "Draw hair";
        var row = Row();
        B(row, "‹  Character", () => { CloseCreatorPanel(); Inspect(); InspectorScroll.ScrollToTop(); Fit(); });
        B(row, "Front", () => FrameHair(0, 0)); B(row, "¾", () => FrameHair(-.68f, .05f)); B(row, "Side", () => FrameHair(-MathF.PI / 2, 0));
        B(row, "Back", () => FrameHair(MathF.PI, 0)); B(row, "Top", () => FrameHair(0, 1.35f));
        if (!HairEdit.Available(scene, rig)) { Hint(HairEdit.NeedsRecipe); return; }
        var drawn = scene.Design!.DrawnHair;
        if (HairGroupNow == null) PickHairGroup(drawn?.Groups.LastOrDefault()?.Id ?? 0);

        Section(Inspector, "Hair groups");
        foreach (var g in drawn?.Groups ?? [])
        {
            var line = new DockPanel { Margin = new(0, 0, 0, 1) };
            Inspector.Children.Add(line);
            var eye = B(line, g.Visible ? "Hide" : "Show", () => ChangeHair(h => h.Find(g.Id)!.Visible = !g.Visible));
            DockPanel.SetDock(eye, Dock.Right);
            int count = g.Fill is { } made ? made.Count * made.Layers : g.Strands.Count;
            var name = B(line, $"{g.Name}   ·   {count}", () => { PickHairGroup(g.Id); Refresh(); }, g.Id == hairGroup, g.Fill != null ? "Filled from settings" : "Drawn strands");
            name.HorizontalContentAlignment = HorizontalAlignment.Left;
            if (!g.Visible) name.Opacity = .55;
        }
        row = Row();
        B(row, "+ Draw strands", () => AddHairGroup(false), drawn == null || drawn.Groups.Count == 0);
        B(row, "+ Fill with strands", () => AddHairGroup(true), false, "Makes many strands from sliders. You can turn them into drawn strands later");
        B(row, "Load…", () =>
        {
            var d = new OpenFileDialog { Filter = HairFilter };
            if (d.ShowDialog() == true) LoadHair(d.FileName);
        }, false, "Add hair saved from another character");
        Hint("Or start from a whole hairstyle made of groups you can change:");
        row = Row();
        foreach (var (label, style) in new[] { ("Bob", "bob"), ("Long", "long"), ("Twin tails", "twintails"), ("Short", "short") }) B(row, label, () => StartHair(style));

        if (HairGroupNow is { } group) HairGroupPanel(group);

        if (!HairEdit.Bald(scene.Design))
        {
            Section(Inspector, "Made hairstyle");
            Hint("Leave out the parts your drawn hair replaces.");
            row = Row();
            void Part(string label, bool hidden, Action<DrawnHair> flip) => B(row, label + (hidden ? "  •  Off" : "  •  On"), () => ChangeHair(flip), !hidden);
            Part("Fringe", drawn?.HideFringe == true, h => h.HideFringe = !h.HideFringe);
            Part("Sides", drawn?.HideSides == true, h => h.HideSides = !h.HideSides);
            Part("Back", drawn?.HideBack == true, h => h.HideBack = !h.HideBack);
        }
        else if (drawn != null) B(Inspector, drawn.Scalp ? "Scalp in hair colour   •   On" : "Scalp in hair colour   •   Off", () => ChangeHair(h => h.Scalp = !h.Scalp));
        if (drawn != null)
        {
            Section(Inspector, "All drawn hair");
            row = Row();
            B(row, "Let it hang", () => Change(() => { SpringSolver.SolveStatic(scene, rig, 24); if (scene.Keys.Count > 0) scene.Key(frame); }), false, "Settles the hair for the pose the character is in");
            if (drawn.Groups.Count > 0) B(row, "Save all…", () =>
            {
                var d = new SaveFileDialog { Filter = HairFilter, FileName = CharacterLabel + " hair.hair.json" };
                if (d.ShowDialog() == true) { SaveHair(d.FileName, true); Say("Saved " + d.FileName); }
            }, false, "Save the hairstyle to use on another character");
            B(row, "Remove all", () => { rig = HairEdit.Set(scene, rig, null, Remember); PickHairGroup(0); Refresh(); });
        }
    }

    void HairGroupPanel(HairGroup group)
    {
        int id = group.Id;
        void Edit(Action<HairGroup> change) => ChangeHair(h => change(h.Find(id)!));
        Section(Inspector, group.Name);
        Field(group.Name, v => ChangeHair(h => HairEdit.Rename(h, h.Find(id)!, v)));
        var row = Row();
        B(row, group.Mirror ? "Mirror  •  On" : "Mirror  •  Off", () => Edit(g => g.Mirror = !g.Mirror), group.Mirror, "Shows every strand on the other side too");
        B(row, "Flip", () => Edit(HairEdit.Flip), false, "Move the group to the other side of the head");
        B(row, "Duplicate", () => { ChangeHair(h => HairEdit.Duplicate(h, h.Find(id)!)); PickHairGroup(scene.Design!.DrawnHair!.Groups[^1].Id); Refresh(); Say("The copy lies exactly on the first group. Flip it, or move it with the sliders or Points."); });
        B(row, "Save…", () =>
        {
            var d = new SaveFileDialog { Filter = HairFilter, FileName = group.Name + ".hair.json" };
            if (d.ShowDialog() == true) { SaveHair(d.FileName, false); Say("Saved " + d.FileName); }
        });
        B(row, "Delete", () => ChangeHair(h => h.Groups.RemoveAll(g => g.Id == id)));

        Section(Inspector, "Tools");
        row = Row();
        foreach (string tool in new[] { "Draw", "Points", "Retouch", "Guide" }) B(row, tool, () => { hairTool = tool; Refresh(); }, hairTool == tool);
        if (group.Fill != null && hairTool != "Guide")
        {
            Hint("These strands are made from the sliders below. Turn them into drawn strands to reshape them one by one.");
            B(Inspector, "Turn into drawn strands", () => Edit(g => HairEdit.Convert(g, HairEdit.Body(rig))), true);
        }
        else switch (hairTool)
        {
            case "Draw":
                Hint("Draw on the head from root to tip. Past the edge of the guide a stroke goes on in the air. A pen's pressure sets the width. Alt + drag orbits, right drag pans.");
                B(Inspector, hairOver ? "Draw on top of other hair   •   On" : "Draw on top of other hair   •   Off", () => { hairOver = !hairOver; Refresh(); });
                break;
            case "Points":
                Hint("Click a strand, then drag its dots. Drag empty space to orbit.");
                HairKnob("How far the strand comes along", hairSoft, 0, 3, v => hairSoft = v, Share);
                break;
            case "Retouch":
                Hint(hairStrand >= 0 ? "Brush over the selected strand. Roots stay where they are." : "Brush over the strands of this group. Roots stay where they are.");
                row = Row();
                foreach (string brush in HairView.Brushes) B(row, brush, () => { hairBrush = brush; Refresh(); }, hairBrush == brush);
                HairKnob("Brush size", hairBrushSize, 12, 160, v => hairBrushSize = v, Whole);
                HairKnob("Strength", hairBrushStrength, .1f, 1, v => hairBrushStrength = v, Share);
                break;
            default:
                Hint("Drag a dot to push the guide in or out. New strokes and filled strands follow it. Strands already drawn stay.");
                break;
        }
        B(Inspector, hairGuide ? "Show guide   •   On" : "Show guide   •   Off", () => { hairGuide = !hairGuide; Refresh(); });

        var strand = HairStrandNow;
        if (group.Fill == null && group.Strands.Count > 0)
        {
            Section(Inspector, strand == null ? $"Strands   /   {group.Strands.Count}" : $"Strand {hairStrand + 1}   /   {group.Strands.Count}");
            if (strand == null) Hint("Click a strand with Points to change it by itself.");
            else
            {
                int at = hairStrand;
                row = Row();
                B(row, "Whole group", () => { hairStrand = hairPoint = -1; Refresh(); });
                B(row, "Smooth", () => Edit(g => HairEdit.Smooth(g.Strands[at])));
                B(row, "Duplicate", () => { Edit(g => g.Strands.Add(HairEdit.Sideways(g.Strands[at], .13f))); hairStrand = HairGroupNow!.Strands.Count - 1; Refresh(); });
                B(row, "Flip", () => Edit(g => g.Strands[at] = g.Strands[at].Flipped()));
                B(row, "Delete", () => { hairStrand = hairPoint = -1; Edit(g => g.Strands.RemoveAt(at)); });
                if (hairTool == "Points")
                {
                    row = Row();
                    B(row, "Add point", () => { int from = hairPoint < 0 ? strand.Count / 2 : hairPoint; Edit(g => from = HairEdit.AddPoint(g.Strands[at], from)); hairPoint = from; Refresh(); });
                    if (hairPoint >= 0 && strand.Count > 2) B(row, "Remove point", () => { int gone = hairPoint; hairPoint = -1; Edit(g => HairEdit.RemovePoint(g.Strands[at], gone)); });
                }
                if (strand.Shape != null) B(Inspector, "Use the group's shape again", () => Edit(g => g.Strands[at].Shape = null));
            }
        }

        if (group.Fill is { } fill)
        {
            Section(Inspector, "Filled strands");
            HairSlide("How many", fill.Count, 1, 60, 12, Whole, v => fill.Count = Math.Clamp((int)MathF.Round(v), 1, 150));
            HairSlide("Layers", fill.Layers, 1, 4, 1, Whole, v => fill.Layers = (int)MathF.Round(v));
            HairSlide("Around the head", fill.Center, -180, 180, 0, Degrees, v => fill.Center = v);
            HairSlide("Spread", fill.Spread, 0, 360, 120, Degrees, v => fill.Spread = v);
            HairSlide("Hairline", fill.Hairline, 0, 1.4f, .15f, Share, v => fill.Hairline = v);
            HairSlide("Length", fill.Length, .03f, 1.2f, .18f, Centimetres, v => fill.Length = v);
            HairSlide("Different lengths", fill.Vary, 0, 1, .15f, Share, v => fill.Vary = v);
            HairSlide("Level cut", fill.Level, 0, 1, 0, Share, v => fill.Level = v);
            HairSlide("Flow", fill.Flow, -120, 120, 0, Degrees, v => fill.Flow = v);
            HairSlide("Parting place", fill.Part, -90, 90, 0, Degrees, v => fill.Part = v);
            HairSlide("Parting", fill.Parting, 0, 1, 0, Share, v => fill.Parting = v);
            HairSlide("Clumps", fill.Clump, 0, 1, 0, Share, v => fill.Clump = v);
            HairSlide("Strands in a clump", fill.ClumpSize, 2, 8, 3, Whole, v => fill.ClumpSize = (int)MathF.Round(v));
            HairSlide("Tips in or out", fill.Arch, -1, 1, 0, Share, v => fill.Arch = v);
            HairSlide("Random", fill.Random, 0, 1, .3f, Share, v => fill.Random = v);
            B(Inspector, "Another arrangement", () => Edit(g => g.Fill!.Seed = g.Fill.Seed % 1000000 + 1));
        }

        Section(Inspector, strand == null ? "Strand shape" : "Shape of this strand");
        // The first change to a single strand gives it a shape of its own.
        StrandShape Shape() => strand == null ? group.Shape : strand.Shape ??= group.Shape.Copy();
        var shape = strand?.Shape ?? group.Shape;
        row = Row();
        foreach (string section in StrandShape.Sections)
            B(row, char.ToUpperInvariant(section[0]) + section[1..], () => Edit(g => (strand == null ? g.Shape : g.Strands[hairStrand].Shape ??= g.Shape.Copy()).Section = section), shape.Section == section);
        HairSlide("Width", shape.Width, .004f, .1f, .036f, Centimetres, v => Shape().Width = v);
        HairSlide("Thickness", shape.Thickness, .002f, .05f, .013f, Centimetres, v => Shape().Thickness = v);
        HairSlide("Width at the root", shape.Root, 0, 1, .4f, Share, v => Shape().Root = v);
        HairSlide("Width at the tip", shape.Tip, 0, 1, 0, Share, v => Shape().Tip = v);
        HairSlide("Widest place", shape.Widest, 0, 1, .4f, Share, v => Shape().Widest = v);
        HairSlide("Twist", shape.Twist, -720, 720, 0, Degrees, v => Shape().Twist = v);
        HairSlide("Curl", shape.Curl, 0, .05f, 0, Centimetres, v => Shape().Curl = v);
        HairSlide("Wave", shape.Wave, 0, .05f, 0, Centimetres, v => Shape().Wave = v);
        HairSlide("Turns", shape.Turns, 0, 8, 2, v => v.ToString("0.0", CultureInfo.InvariantCulture), v => Shape().Turns = v);

        Section(Inspector, "Colour");
        string Code(string v)
        {
            string c = v.TrimStart('#');
            if (c.Length != 6 || !c.All(Uri.IsHexDigit)) throw new FormatException("Use six digits, such as #7D3A2C.");
            return "#" + c.ToUpperInvariant();
        }
        Text(Inspector, "Hair", Dim); Field(group.Color ?? scene.Design!.Hair.Color, v => Edit(g => g.Color = Code(v)));
        Text(Inspector, "Tips", Dim); Field(group.Tip ?? (group.Color == null ? scene.Design!.Hair.Tip : null) ?? $"#{RecipeColor.Scale(RecipeColor.Parse(group.Color ?? scene.Design!.Hair.Color, 0xD8CCE8), .72f):X6}", v => Edit(g => g.Tip = Code(v)));
        if (group.Color != null || group.Tip != null) B(Inspector, "Use the character's hair colours", () => Edit(g => g.Color = g.Tip = null));

        Section(Inspector, "Guide");
        var guide = group.Guide;
        HairSlide("Away from the head", guide.Lift, 0, .08f, .016f, Centimetres, v => guide.Lift = v);
        HairSlide("Height", guide.Height, .7f, 1.6f, 1, Share, v => guide.Height = v);
        HairSlide("Front", guide.Front, .7f, 1.8f, 1, Share, v => guide.Front = v);
        HairSlide("Back", guide.Back, .7f, 1.8f, 1, Share, v => guide.Back = v);
        HairSlide("Sides", guide.Side, .7f, 1.8f, 1, Share, v => guide.Side = v);
        HairSlide("Hangs down", guide.Drop, .3f, 9, 2.2f, Share, v => guide.Drop = v);
        HairSlide("Flares out", guide.Flare, -.6f, 2, 0, Share, v => guide.Flare = v);
        if (guide.Dots != null) B(Inspector, "Smooth out the dots", () => Edit(g => g.Guide.Dots = null));

        Section(Inspector, "Bounce");
        var bounce = group.Bounce;
        HairSlide("Joints", bounce.Joints, 0, 8, 3, v => v < .5f ? "Off" : Whole(v), v => bounce.Joints = (int)MathF.Round(v));
        HairSlide("Stiffness", bounce.Stiffness, 0, 1, .4f, Share, v => bounce.Stiffness = v);
        HairSlide("Drag", bounce.Drag, 0, 1, .35f, Share, v => bounce.Drag = v);
        HairSlide("Weight", bounce.Gravity, 0, 1, .4f, Share, v => bounce.Gravity = v);
        HairSlide("Held at the root", bounce.Held ?? 0, 0, .9f, 0, v => bounce.Held == null ? "Auto" : Share(v), v => bounce.Held = v < .01f ? null : v);
        B(Inspector, bounce.Together ? "Swings as one   •   On" : "Swings as one   •   Off", () => Edit(g => g.Bounce.Together = !g.Bounce.Together), false, "For ponytails and bunches");
        Hint("Double-click a slider to reset it. See the bounce with Hair movement under Animate, or in a VTuber program after exporting a VRM.");
    }
    // A setting of the tool, not of the hair: nothing to undo.
    void HairKnob(string title, float value, float low, float high, Action<float> set, Func<float, string> show)
    {
        var dock = new DockPanel { Margin = new(1, 5, 1, 0) };
        var label = Text(dock, show(value), Mint); DockPanel.SetDock(label, Dock.Right); Text(dock, title);
        var slider = new Slider { Minimum = low, Maximum = high, Value = value, IsMoveToPointEnabled = true, Margin = new(2, 0, 2, 2) };
        slider.ValueChanged += (_, _) => { set((float)slider.Value); label.Text = show((float)slider.Value); View.InvalidateVisual(); };
        Inspector.Children.Add(dock); Inspector.Children.Add(slider);
    }

    HairView HairSight => new(View.Project, (x, y) => View.Ray(new Point(x, y)), v => View.Visible(v, .03f));

    sealed class HairTool(Editor editor) : IViewTool
    {
        HairPen? pen;
        // What is being dragged, as it was when the drag began.
        HairStrand? before;
        float[]? dots;
        Func<V, V>? steps;
        V place;
        int point = -1, dot = -1;
        bool brushing, changed;
        Vector2 start, last;
        Dictionary<string, V> bones = [];

        static Vector2 Flat(Point p) => new((float)p.X, (float)p.Y);
        static float Pressure(MouseEventArgs e, IInputElement view) => e.StylusDevice?.GetStylusPoints(view) is { Count: > 0 } points ? points[^1].PressureFactor : .5f;

        public bool Down(Point at, MouseButtonEventArgs e) =>
            e.ChangedButton == MouseButton.Left && !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt) && Press(at, Pressure(e, editor.View));
        public void Move(Point at, MouseEventArgs e) => Drag(at, Pressure(e, editor.View));

        // The mouse and the desktop checks both come through here.
        internal bool Press(Point at, float pressure)
        {
            pen = null; before = null; dots = null; steps = null; brushing = changed = false; point = dot = -1;
            start = last = Flat(at);
            if (!HairEdit.Available(editor.scene, editor.rig) || editor.HairGroupNow is not { Visible: true } group) return false;
            if (editor.hairTool == "Guide")
            {
                dot = editor.HairSight.PickDot(editor.rig, group.Guide, start.X, start.Y);
                dots = group.Guide.Dots;
                return dot >= 0;
            }
            if (group.Fill != null) { editor.Say("Turn these strands into drawn ones to reshape them, or add a group to draw in."); return false; }
            switch (editor.hairTool)
            {
                case "Draw":
                    var next = new HairPen(editor.rig, group, editor.hairOver);
                    if (!next.Add(editor.View.Ray(at), pressure)) return false;
                    pen = next;
                    return true;
                case "Points":
                    var shown = editor.rig.DrawnStrands.Where(s => s.Group == group.Id && s.Strand == editor.hairStrand).ToArray();
                    foreach (var s in shown)
                    {
                        int hit = editor.HairSight.PickPoint(editor.rig, s, start.X, start.Y);
                        if (hit < 0) continue;
                        point = editor.hairPoint = hit;
                        steps = HairView.Steps(editor.rig, s, hit); place = HairView.Place(editor.rig, s, hit);
                        before = group.Strands[s.Strand].Copy();
                        return true;
                    }
                    if (editor.HairSight.Pick(editor.rig, start.X, start.Y, group: group.Id) is not { } picked) return false;
                    editor.hairStrand = picked.Strand; editor.hairPoint = -1;
                    return true;
                default:
                    if (editor.HairSight.Pick(editor.rig, start.X, start.Y, editor.hairBrushSize, group.Id) == null) return false;
                    brushing = true;
                    if (editor.hairBrush != "Pull") Dab(start);
                    return true;
            }
        }
        // The project is remembered once, just before the first real change of a drag.
        void Begin(HairGroup group)
        {
            if (changed) return;
            changed = true;
            bones = HairEdit.Places(editor.rig);
            editor.Remember();
            // A swing left from posing would bend the strand away from the pen.
            if (HairEdit.Rest(editor.scene, group.Id)) editor.rig.Update(editor.scene);
        }
        void Dab(Vector2 to)
        {
            var group = editor.HairGroupNow!;
            Begin(group);
            editor.HairSight.Brush(editor.rig, group, editor.hairStrand, editor.hairBrush, last, to, editor.hairBrushSize, editor.hairBrushStrength);
            last = to;
            HairEdit.Live(editor.scene, editor.rig); editor.Draw();
        }
        internal void Drag(Point at, float pressure)
        {
            var to = Flat(at);
            if (pen != null) { pen.Add(editor.View.Ray(at), pressure); editor.View.InvalidateVisual(); return; }
            if (editor.HairGroupNow is not { } group || !changed && Vector2.Distance(to, start) < 2) return;
            if (brushing) { Dab(to); return; }
            if (dot >= 0)
            {
                Begin(group);
                editor.HairSight.MoveDot(editor.rig, group.Guide, dots, dot, start, to);
                HairEdit.Live(editor.scene, editor.rig); editor.Draw();
                return;
            }
            if (point < 0 || before == null || steps == null || editor.HairStrandNow is not { } strand) return;
            Begin(group);
            HairEdit.Move(strand, before, point, steps(editor.HairSight.Step(place, start, to)), editor.hairSoft);
            HairEdit.Live(editor.scene, editor.rig); editor.Draw();
        }
        public void Up(Point at)
        {
            if (pen != null)
            {
                var strand = pen.Finish();
                pen = null;
                int group = editor.hairGroup;
                if (strand == null)
                {
                    // A click picks the strand under it.
                    editor.hairStrand = editor.HairSight.Pick(editor.rig, start.X, start.Y, group: group)?.Strand ?? -1;
                    editor.Refresh();
                    return;
                }
                editor.Safe(() =>
                {
                    editor.rig = HairEdit.Change(editor.scene, editor.rig, h => h.Find(group)!.Strands.Add(strand), editor.Remember);
                    HairEdit.Rest(editor.scene, group);
                });
                editor.hairStrand = -1;
                editor.Refresh();
                return;
            }
            if (changed) HairEdit.Finish(editor.scene, editor.rig, bones);
            changed = brushing = false; dot = point = -1; before = null;
            editor.Refresh();
        }

        static Point Pt(V v) => new(v.X, v.Y);
        static readonly Pen Line = new(new SolidColorBrush(Color.FromArgb(70, 120, 235, 214)), 1), Curve = new(Brushes.Orange, 1.6), Edge = new(new SolidColorBrush(Color.FromRgb(25, 34, 46)), 1.5);
        public void Overlay(DrawingContext dc)
        {
            if (!HairEdit.Available(editor.scene, editor.rig) || editor.HairGroupNow is not { } group) return;
            var view = editor.View;
            var body = HairEdit.Body(editor.rig);
            var pose = HairPen.Head(editor.rig).ToPose;
            float middle = view.Project(V.Transform(body.SkullCenter, pose)).Z;
            if (editor.hairGuide || editor.hairTool == "Guide")
            {
                var guide = group.Guide;
                void Path(int count, Func<int, V> at)
                {
                    V from = view.Project(V.Transform(at(0), pose));
                    for (int i = 1; i <= count; i++)
                    {
                        V to = view.Project(V.Transform(at(i), pose));
                        // Only the half that faces the viewer, or the lines cross each other.
                        if (from.Z > middle && to.Z > middle) dc.DrawLine(Line, Pt(from), Pt(to));
                        from = to;
                    }
                }
                for (int c = 0; c < 16; c++) Path(24, i => guide.At(body, c * MathF.Tau / 16, i / 24f * guide.Reach));
                for (int r = 1; r <= 10; r++) Path(48, i => guide.At(body, i * MathF.Tau / 48, r / 10f * guide.Reach));
                if (editor.hairTool == "Guide")
                    for (int i = 0; i < HairGuide.Rows * HairGuide.Columns; i++)
                    {
                        V q = view.Project(HairView.DotPlace(guide, body, pose, i));
                        if (q.Z > middle) dc.DrawEllipse(i == dot ? Brushes.Orange : Mint, Edge, Pt(q), 5, 5);
                    }
            }
            foreach (var s in editor.rig.DrawnStrands)
            {
                if (s.Group != group.Id || s.Strand != editor.hairStrand) continue;
                var at = Enumerable.Range(0, s.Control.Length).Select(i => Pt(view.Project(HairView.Place(editor.rig, s, i)))).ToArray();
                for (int i = 1; i < at.Length; i++) dc.DrawLine(Curve, at[i - 1], at[i]);
                if (editor.hairTool == "Points")
                    for (int i = 0; i < at.Length; i++) dc.DrawEllipse(i == editor.hairPoint ? Brushes.Orange : Brushes.White, Edge, at[i], 5, 5);
            }
            if (pen != null)
            {
                Point? from = null;
                foreach (var p in pen.Shown)
                {
                    var to = Pt(view.Project(p));
                    if (from is { } f) dc.DrawLine(Curve, f, to);
                    from = to;
                }
            }
            if (editor.hairTool == "Retouch" && group.Fill == null && view.Hover is { } h)
            {
                dc.DrawEllipse(null, Edge, h, editor.hairBrushSize + 1, editor.hairBrushSize + 1);
                dc.DrawEllipse(null, new Pen(Mint, 1.5), h, editor.hairBrushSize, editor.hairBrushSize);
            }
        }
    }

    // Drives the panel through the same calls the buttons and the mouse make.
    partial void CheckDrawHair(Action<string> capture, Action<bool, string> require)
    {
        LoadScene(new() { Model = "Empty" }, null);
        LoadRecipeCharacter("celeste");
        capture("hair-drawing-before");
        OpenDrawHair();
        require(viewTool is HairTool && Heading.Text == "Draw hair", "Draw hair panel");
        string untouched = scene.Pack();
        AddHairGroup(false);
        ChangeHair(h => h.HideFringe = h.HideSides = h.HideBack = true);
        FrameHair(0, 0); capture("hair-drawing-empty");
        var tool = (HairTool)viewTool!;
        Point On(float azimuth, float along)
        {
            var q = View.Project(V.Transform(HairGroupNow!.Guide.At(HairEdit.Body(rig), azimuth, along), HairPen.Head(rig).ToPose));
            return new(q.X, q.Y);
        }
        void Stroke(params Point[] way)
        {
            require(tool.Press(way[0], .5f), "A stroke on the guide was not taken");
            for (int i = 1; i < way.Length; i++)
                for (int k = 1; k <= 8; k++) tool.Drag(way[i - 1] + (way[i] - way[i - 1]) * (k / 8.0), .5f);
            tool.Up(way[^1]);
        }
        int steps = undo.Count;
        Stroke(On(-.3f, .5f), On(-.4f, 1f), On(-.5f, 1.5f), On(-.45f, 2.1f));
        require(HairGroupNow!.Strands.Count == 1 && undo.Count == steps + 1, "One stroke, one strand, one undo step");
        var tip = View.Project(HairView.Place(rig, rig.DrawnStrands[0], rig.DrawnStrands[0].Control.Length - 1));
        require((new Point(tip.X, tip.Y) - On(-.45f, 2.1f)).Length < 6, "The strand did not end under the pen");
        Stroke(On(.3f, .5f), On(.45f, 1f), On(.5f, 1.6f));
        capture("hair-drawing-strokes");

        hairTool = "Points"; Refresh();
        var middle = View.Project(HairView.Place(rig, rig.DrawnStrands[0], 2));
        require(tool.Press(new(middle.X, middle.Y), .5f), "Click on a strand"); tool.Up(new(middle.X, middle.Y));
        require(hairStrand == 0, "Strand not selected");
        var grip = View.Project(HairView.Place(rig, rig.DrawnStrands[0], 3));
        steps = undo.Count;
        require(tool.Press(new(grip.X, grip.Y), .5f), "Click on a point");
        tool.Drag(new(grip.X - 20, grip.Y), .5f); tool.Drag(new(grip.X - 40, grip.Y + 5), .5f); tool.Up(new(grip.X - 40, grip.Y + 5));
        var moved = View.Project(HairView.Place(rig, rig.DrawnStrands[0], 3));
        require(undo.Count == steps + 1 && Math.Abs(moved.X - grip.X + 40) < 3, "The point did not follow the pen");
        capture("hair-drawing-points");

        hairTool = "Retouch"; hairBrush = "Thicken"; hairStrand = -1; Refresh();
        require(tool.Press(new(moved.X, moved.Y), .5f), "Brush on a strand"); tool.Drag(new(moved.X + 5, moved.Y), .5f); tool.Up(new(moved.X + 5, moved.Y));
        require(HairGroupNow!.Strands[0].Widths!.Max() > 1.05f, "Thicken did nothing");
        string drawn = scene.Pack();
        History(undo, redo); require(scene.Pack() != drawn, "Undo a dab");
        History(redo, undo); require(scene.Pack() == drawn, "Redo a dab");
        LoadScene(Scene.Read(drawn), null);
        require(scene.Design!.DrawnHair!.Groups[0].Strands.Count == 2 && rig.DrawnStrands.Count == 2 && scene.Format == Scene.CreatorFormat, "Reopen drawn hair");

        OpenDrawHair(); tool = (HairTool)viewTool!;
        StartHair("bob"); FrameHair(-.5f, .08f);
        require(scene.Design.DrawnHair.HideBack && HairGroupNow?.Name == "Fringe", "Start from a hairstyle");
        capture("hair-drawing-bob");
        hairTool = "Guide"; Refresh();
        var dotAt = View.Project(HairView.DotPlace(HairGroupNow!.Guide, HairEdit.Body(rig), HairPen.Head(rig).ToPose, 1 * HairGuide.Columns + 7));
        steps = undo.Count;
        if (tool.Press(new(dotAt.X, dotAt.Y), .5f)) { tool.Drag(new(dotAt.X - 25, dotAt.Y), .5f); tool.Up(new(dotAt.X - 25, dotAt.Y)); }
        require(undo.Count == steps + 1 && HairGroupNow!.Guide.Dots != null, "Drag a guide dot");
        capture("hair-drawing-guide");
        string file = Path.GetFullPath("checks/bob.hair.json");
        SaveHair(file, true);
        int groups = scene.Design.DrawnHair.Groups.Count;
        LoadHair(file);
        require(scene.Design.DrawnHair.Groups.Count == groups * 2, "Load saved hair");
        while (undo.Count > 0) History(undo, redo);
        require(scene.Design?.DrawnHair?.Groups.Count == 1, "Undo back to the reopened project");
        rig = HairEdit.Set(scene, rig, null, Remember); Refresh();
        require(rig.DrawnStrands.Count == 0 && scene.Pack().Length <= untouched.Length + 400, "Remove all drawn hair");
        // Leave the tools as they start.
        PickHairGroup(0); hairTool = "Draw"; hairBrush = "Pull"; CloseCreatorPanel();
        LoadScene(new() { Model = "Mira" }, null);
    }
}
