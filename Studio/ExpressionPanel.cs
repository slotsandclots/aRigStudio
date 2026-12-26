using System.Globalization;

namespace Studio;

// Making, mixing and sculpting the person's own expressions. While this panel is open the view
// shows the chosen expression alone, without changing the face, the keys or anything saved.
public partial class Editor
{
    string ownName = "", ownFix = "", ownGroup = "Mouth", ownSide = ShapePart.Both;
    bool ownSculpt, ownMirror = true, ownTogether, ownHideHair = true;
    FaceBrushKind ownBrush = FaceBrushKind.Move;
    FaceBrushOn ownOn = FaceBrushOn.Everything;
    float ownShow = 1, ownPower = .5f;
    static readonly (string Name, string[] Starts)[] OwnGroups =
        [("Eyes", ["EYE", "EYEEXTRA"]), ("Brows", ["BRW"]), ("Mouth", ["MTH"]), ("Whole face", ["ALL"]), ("Teeth", ["HA"])];

    partial void ExpressionButton(Panel host)
    {
        if (rig.BuiltInShapes.Length > 0) B(host, "Expressions…", OpenExpressions, false, "Make your own expressions by mixing the built-in shapes and sculpting the face.");
    }
    bool ExpressionsOpen => creatorPanel == ExpressionPanel;
    void OpenExpressions()
    {
        ownSculpt = false; ownFix = "";
        OpenCreatorPanel(ExpressionPanel, new ExpressionTool(this));
        FrameDesignFace(0);
        Say("The view shows the chosen expression. Nothing is added to the animation while you work here.");
    }
    void CloseExpressions()
    {
        CloseCreatorPanel();
        Refresh(); InspectorScroll.ScrollToTop(); Fit();
    }

    // What the panel works on: one of the person's own, or their correction to a built-in shape.
    OwnExpression? CurrentExpression => ownFix != ""
        ? scene.ShapeFixes?.Find(f => f.Name == ownFix) ?? new OwnExpression { Name = ownFix }
        : scene.FindExpression(ownName) ?? scene.OwnExpressions?.FirstOrDefault();
    void PickExpression(string name) { ownFix = ""; ownName = name; Inspect(); Draw(); }
    void AddOwnExpression(OwnExpression e) { scene.CheckExpressionName(e.Name); Change(() => { scene.AddExpression(e); ownFix = ""; ownName = e.Name; }); }
    void NewExpression(string from)
    {
        var e = new OwnExpression { Name = scene.FreeExpressionName("Expression") };
        if (scene.FindExpression(from) is { } own) e = own.Copy(e.Name);
        else if (from != "") e.SetWeight(from, ShapePart.Both, 1);
        AddOwnExpression(e);
    }
    void NewExpressionFromFace()
    {
        var e = scene.ExpressionFromFace(scene.FreeExpressionName("Expression"), rig);
        if (e.Mix.Count == 0 && e.Sculpt == null) { Say("The face is plain at this frame. Set a face shape first, or start with New."); return; }
        AddOwnExpression(e);
    }
    void SetExpressionWeight(OwnExpression e, string shape, float weight)
    {
        // The scene may have been read again by undo since the slider was drawn.
        (scene.FindExpression(e.Name) ?? e).SetWeight(shape, ownSide, MathF.Abs(weight) < .005f ? 0 : weight);
    }

    static string ShapeLabel(string shape)
    {
        int cut = shape.IndexOf('_');
        return Pretty(cut > 0 && !shape.StartsWith("EyeExtra") ? shape[(cut + 1)..] : "Extra lines");
    }
    void ExpressionPanel()
    {
        Heading.Text = "Expressions";
        // Asked at every redraw, so closing the panel is enough to bring the real face back.
        rig.ExpressionPreview = s => ExpressionsOpen && mode == "Character" && ReferenceEquals(s, scene) && CurrentExpression is { } now ? (now.Name, ownShow, ownSculpt && ownHideHair) : null;
        rig.Update(scene);
        var views = Row();
        B(views, "‹  Character", CloseExpressions);
        B(views, "Front", () => FrameDesignFace(0)); B(views, "¾", () => FrameDesignFace(-.68f)); B(views, "Side", () => FrameDesignFace(-MathF.PI / 2));

        Section(Inspector, "Your expressions");
        var list = Row();
        var e = CurrentExpression;
        foreach (var own in scene.OwnExpressions ?? []) B(list, own.Name.Replace('_', ' '), () => PickExpression(own.Name), ownFix == "" && own == e);
        if (scene.OwnExpressions == null) Hint("None yet. Start with a blank one, from the face as it is now, or from a built-in shape.");
        var row = Row();
        B(row, "New", () => NewExpression(""), scene.OwnExpressions == null, "A blank expression");
        B(row, "New from face now", NewExpressionFromFace, false, "Turns the face shapes set at this frame into one expression");
        const string startFrom = "New from a shape…";
        var starts = rig.BuiltInShapes.Where(rig.HasShape).ToArray();
        string Full(string n) => $"{OwnGroups.FirstOrDefault(g => g.Starts.Contains(n.Split('_')[0].ToUpperInvariant())).Name ?? "Other"}  ·  {ShapeLabel(n)}";
        if (starts.Length > 0) Choose(starts.Select(Full).Prepend(startFrom), startFrom, v => { if (v != startFrom) NewExpression(starts.First(n => Full(n) == v)); });
        foreach (string note in rig.ExpressionNotes) Hint("⚠  " + note);

        if (e != null)
        {
            Section(Inspector, ownFix != "" ? "Correcting  " + Full(ownFix) : e.Name.Replace('_', ' '));
            Setting("Show at", ownShow, 0, 1, v => { ownShow = v; Draw(true); });
            if (ownFix == "")
            {
                Field(e.Name, v => { string name = scene.CheckExpressionName(v, e); Change(() => { scene.RenameExpression(e, name); ownName = e.Name; }); });
                row = Row();
                B(row, "Duplicate", () => AddOwnExpression(e.Copy(scene.FreeExpressionName(e.Name))));
                B(row, "Mirror copy", () => AddOwnExpression(rig.Face3D.MirrorCopy(e, scene.FreeExpressionName(e.Name + "_mirrored"))), false, "Makes a copy with left and right swapped");
                B(row, "Delete", () => Change(() => { scene.DeleteExpression(e); ownName = ""; }), false, "Also removes its keys from every clip");
                B(row, "Put on the face", () => { Remember(); scene.Values["f/" + e.Name] = 1; expression = e.Name; Edited(); CloseExpressions(); }, false, "Sets this expression at the current frame, as the Strength slider does");
            }
            row = Row();
            B(row, "Mix shapes", () => { ownSculpt = false; Refresh(); }, !ownSculpt);
            B(row, "Sculpt by hand", () => { ownSculpt = true; Refresh(); }, ownSculpt);
            if (ownSculpt) ExpressionSculptPanel(e); else ExpressionMixPanel(e, Full);
            if (ownFix == "")
            {
                Section(Inspector, "In VTuber programs");
                const string plain = "Only under its own name";
                Choose(Scene.VrmSlots.Values.Prepend(plain), e.VrmSlot == null ? plain : Scene.VrmSlots[e.VrmSlot], v => Change(() => scene.AssignVrm(e, Scene.FindVrmSlot(v))));
                Hint("Avatar files (VRM) hold every expression under its own name. Choosing one here also shows it whenever a program asks for that one.");
            }
        }

        Section(Inspector, "Correct a built-in shape");
        const string none = "Choose a shape…";
        Choose(rig.BuiltInShapes.Select(Full).Distinct().Prepend(none), ownFix == "" ? none : Full(ownFix), v =>
        {
            ownFix = v == none ? "" : rig.BuiltInShapes.First(n => Full(n) == v);
            ownSculpt = ownFix != ""; Refresh();
        });
        Hint("Sculpt on top of a shape such as Mouth A to fix it on this character. Speech and expressions that use it follow.");
        Section(Inspector, "Use on another character");
        row = Row();
        B(row, "Save set…", SaveExpressionSet); B(row, "Load set…", LoadExpressionSet);
        Hint("Mixes work on every character with the same shapes. Sculpting comes along only when the face mesh is the same.");
    }

    void ExpressionMixPanel(OwnExpression e, Func<string, string> full)
    {
        if (ownFix != "") { Hint("A correction is sculpted by hand. Choose Sculpt by hand."); return; }
        var moving = rig.BuiltInShapes.Where(rig.HasShape).ToArray();
        if (moving.Length == 0) { Hint("The built-in shapes are blank on this head, so there is nothing to mix. Choose Sculpt by hand."); return; }
        var groups = Row();
        foreach (var (name, _) in OwnGroups) B(groups, name, () => { ownGroup = name; Inspect(); }, ownGroup == name);
        var sides = Row();
        foreach (string side in ShapePart.Sides) B(sides, side == ShapePart.Both ? "Both sides" : Pretty(side), () => { ownSide = side; Inspect(); }, ownSide == side);
        var starts = OwnGroups.First(g => g.Name == ownGroup).Starts;
        foreach (string shape in moving.Where(n => starts.Contains(n.Split('_')[0].ToUpperInvariant())))
        {
            // Say when the other sides already hold some of it, or the face seems to disagree with the slider.
            string others = string.Concat(ShapePart.Sides.Where(s => s != ownSide && e.Weight(shape, s) != 0).Select(s => $"   ({s} {e.Weight(shape, s):0%})"));
            Slide(ShapeLabel(shape) + others, "portrait", -1, 1, 0, v => SetExpressionWeight(e, shape, v), e.Weight(shape, ownSide));
        }
        if (e.Mix.Count > 0) Hint("In this expression: " + string.Join(", ", e.Mix.Select(m => $"{full(m.Shape)} {m.Weight.ToString("0%", CultureInfo.InvariantCulture)}{(m.Side == ShapePart.Both ? "" : " " + m.Side)}")) + ".");
        Hint("Left and right are the character's own. Slide below zero for the opposite of a shape. Double-click a slider to reset it.");
    }

    void ExpressionSculptPanel(OwnExpression e)
    {
        var row = Row();
        foreach (var (kind, label) in new[] { (FaceBrushKind.Move, "Move"), (FaceBrushKind.Smooth, "Smooth"), (FaceBrushKind.Inflate, "Inflate"), (FaceBrushKind.Erase, "Erase") })
            B(row, label, () => { ownBrush = kind; Inspect(); }, ownBrush == kind);
        Setting("Brush size", size, 6, 180, v => { size = v; View.Radius = v; View.InvalidateVisual(); }, "0 px");
        if (ownBrush != FaceBrushKind.Move) Setting("Brush strength", ownPower, .05f, 1, v => ownPower = v);
        Section(Inspector, "What moves");
        row = Row();
        foreach (var (on, label) in new[] { (FaceBrushOn.Everything, "Skin and what's on it"), (FaceBrushOn.Brows, "Brows only"), (FaceBrushOn.Lashes, "Lashes only"), (FaceBrushOn.Eyes, "Eyes only"), (FaceBrushOn.Mouth, "Inside mouth only") })
            B(row, label, () => { ownOn = on; Inspect(); }, ownOn == on);
        row = Row();
        B(row, ownMirror ? "Mirror   •   On" : "Mirror   •   Off", () => { ownMirror = !ownMirror; Inspect(); }, ownMirror, "Do the same on the other side of the face");
        B(row, ownTogether ? "Lips   •   Together" : "Lips   •   Apart", () => { ownTogether = !ownTogether; Inspect(); }, ownTogether, "Apart: each lip can be pulled on its own. Together: the brush moves both, as for a pout");
        B(row, ownHideHair ? "Hair   •   Hidden" : "Hair   •   Shown", () => { ownHideHair = !ownHideHair; Refresh(); }, ownHideHair, "Only while you sculpt. The hair itself is not changed");
        if (e.Sculpt != null) B(Row(), "Clear sculpting", ClearExpressionSculpt);
        Hint("Drag the face to shape it. Shift smooths, Ctrl turns Inflate around, Alt + drag or dragging outside the face orbits. Erase brings back the plain mix. It is always shown at full strength while you drag.");
    }
    void ClearExpressionSculpt() => Change(() => { if (CurrentExpression is { } e) { e.Sculpt = null; TidyFixes(); } });
    void TidyFixes()
    {
        scene.ShapeFixes?.RemoveAll(f => f.Sculpt == null);
        if (scene.ShapeFixes?.Count == 0) scene.ShapeFixes = null;
    }

    const string SetFilter = "Expression set (*.expressions)|*.expressions";
    void SaveExpressionSet()
    {
        var data = ExpressionFile.Write(scene);
        var d = new SaveFileDialog { Filter = SetFilter, FileName = CharacterLabel + " expressions" };
        if (d.ShowDialog() == true) { Scene.Write(d.FileName, data); Say("Saved " + d.FileName); }
    }
    void LoadExpressionSet()
    {
        var d = new OpenFileDialog { Filter = SetFilter };
        if (d.ShowDialog() == true) UseExpressionSet(ExpressionFile.Read(File.ReadAllBytes(d.FileName)));
    }
    void UseExpressionSet(ExpressionFile set)
    {
        // Worked out on a copy, so a set that does not fit changes nothing.
        var next = Scene.Read(scene.Pack()); var said = set.AddTo(next, rig);
        Change(() => { scene = next; ownFix = ""; ownName = set.Expressions.FirstOrDefault()?.Name ?? ownName; });
        Say(string.Join(' ', said));
    }

    // One stroke on the face. It becomes an undo step once it changes something.
    FaceBrush? ownStroke;
    OwnExpression? ownTarget;
    FaceBrushKind ownStrokeKind;
    Point ownFrom, ownLast;
    float ownPixel;
    bool ownChanged;
    FaceBrushOptions OwnTouch => new((float)size * ownPixel, ownMirror, ownTogether, ownOn, ownPower);
    bool BeginExpressionStroke(Point at, bool smooth = false, bool reverse = false)
    {
        if (!ownSculpt || CurrentExpression is not { } e) return false;
        if (ownShow != 1) { ownShow = 1; Draw(true); }
        FaceBrush brush;
        try { brush = new FaceBrush(rig, e, ownFix != ""); }
        catch (InvalidOperationException why) { Say(why.Message); return false; }
        if (brush.Pick(View.Project, (float)at.X, (float)at.Y) is not { } hit) return false;
        // How far one pixel is at the depth of the face. A camera with perspective changes it.
        V a = View.Project(hit.World), b = View.Project(hit.World + View.Unproject(1, 0));
        ownPixel = 1 / View.Unit / MathF.Max(.01f, b.X - a.X);
        ownStrokeKind = smooth ? FaceBrushKind.Smooth : ownBrush == FaceBrushKind.Inflate && reverse ? FaceBrushKind.Deflate : ownBrush;
        ownStroke = brush; ownTarget = e; ownFrom = ownLast = at; ownChanged = false;
        if (ownStrokeKind == FaceBrushKind.Move) brush.Grab(hit.World, OwnTouch with { Radius = MathF.Max(.001f, OwnTouch.Radius) });
        else DabExpression(hit.World);
        return true;
    }
    void ChangeExpression()
    {
        if (ownChanged) return;
        ownChanged = true;
        Remember();
        // The brush writes into this very object, so a first correction has to join the scene now.
        if (ownFix != "" && scene.ShapeFixes?.Contains(ownTarget!) != true) (scene.ShapeFixes ??= []).Add(ownTarget!);
    }
    void DabExpression(V world)
    {
        ChangeExpression();
        ownStroke!.Dab(world, ownStrokeKind, OwnTouch with { Radius = MathF.Max(.001f, OwnTouch.Radius) });
        Draw(true);
    }
    void MoveExpressionStroke(Point at)
    {
        if (ownStroke is not { } brush) return;
        if (ownStrokeKind == FaceBrushKind.Move)
        {
            if (!ownChanged && (at - ownFrom).Length < 2) return;
            ChangeExpression();
            brush.Drag(View.Unproject((float)(at.X - ownFrom.X), (float)(at.Y - ownFrom.Y)) * (ownPixel * View.Unit));
            Draw(true);
            return;
        }
        if ((at - ownLast).Length < Math.Max(3, size * .2)) return;
        ownLast = at;
        if (brush.Pick(View.Project, (float)at.X, (float)at.Y) is { } hit) DabExpression(hit.World);
    }
    void EndExpressionStroke()
    {
        ownStroke = null; ownTarget = null;
        if (!ownChanged) return;
        ownChanged = false; TidyFixes(); Edited(false); Inspect();
    }

    sealed class ExpressionTool(Editor editor) : IViewTool
    {
        public bool Down(Point at, MouseButtonEventArgs e) => e.ChangedButton == MouseButton.Left && !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt) &&
            editor.BeginExpressionStroke(at, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift), Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
        public void Move(Point at, MouseEventArgs e) { if (e.LeftButton == MouseButtonState.Pressed) editor.MoveExpressionStroke(at); }
        public void Up(Point at) => editor.EndExpressionStroke();
        public void Overlay(DrawingContext dc)
        {
            if (editor.CurrentExpression is { } e)
            {
                // The face shown here is not the one in the scene, so the view says whose it is.
                var label = new FormattedText($"{(editor.ownFix != "" ? "Correcting " : "")}{e.Name.Replace('_', ' ')}   {editor.ownShow:0%}", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 15, Mint, 1);
                dc.DrawText(label, new Point(18, 16));
            }
            if (!editor.ownSculpt || editor.View.Hover is not Point h) return;
            double r = editor.size;
            dc.DrawEllipse(null, new Pen(Dark, 1.5), h, r + 1, r + 1);
            dc.DrawEllipse(null, new Pen(Mint, 1.5), h, r, r);
            dc.DrawEllipse(Mint, null, h, 2, 2);
        }
    }

    partial void CheckExpressions(Action<string> capture, Action<bool, string> require)
    {
        LoadScene(new() { Model = "Empty" }, null);
        LoadRecipeCharacter("celeste");
        float oldSize = size;
        string plain = scene.Pack();
        OpenExpressions();
        require(ExpressionsOpen && scene.OwnExpressions == null, "Open the expression panel");
        NewExpression("");
        require(scene.OwnExpressions?.Count == 1 && ownName == "Expression", "New expression");
        Change(() => { scene.RenameExpression(CurrentExpression!, "Smirk"); ownName = "Smirk"; });
        // The sliders for one side of the mouth.
        ownGroup = "Mouth"; ownSide = ShapePart.Left; Inspect();
        var sliders = Inspector.Children.OfType<Slider>().Count();
        require(sliders > 8, "Mouth sliders");
        Remember(); SetExpressionWeight(CurrentExpression!, "MTH_Fun", 1); Edited(false);
        Remember(); SetExpressionWeight(CurrentExpression!, "BRW_Surprised", .8f); Edited(false);
        Inspect();
        require(scene.Values.Keys.All(k => !k.StartsWith("f/")) && scene.Keys.Count == 0, "Previewing an expression changed the face or its keys");
        V[] Skin() => [.. rig.Parts.First(p => p.Name == "face_skin").World];
        var shown = Skin();
        capture("expression-smirk");
        // Sculpt it with the mouse's own methods: pull the corner of the mouth.
        ownSculpt = true; ownMirror = false; size = 40; Refresh(); capture("expression-sculpt");
        var corner = View.Project(new FaceBrush(rig, CurrentExpression!, false).Spots(rig)["leftMouthCorner"]);
        var at = new Point(corner.X, corner.Y);
        int steps = undo.Count;
        require(BeginExpressionStroke(at), "Start a stroke on the face");
        MoveExpressionStroke(new(at.X + 6, at.Y - 10)); MoveExpressionStroke(new(at.X + 10, at.Y - 22)); EndExpressionStroke();
        require(undo.Count == steps + 1 && CurrentExpression!.Sculpt != null, "A stroke is one undo step");
        var pulled = Skin();
        require(shown.Zip(pulled).Any(p => V.Distance(p.First, p.Second) > .001f), "The stroke moved the face");
        require(!BeginExpressionStroke(new(4, 4)), "A press beside the face orbits");
        capture("expression-sculpted");
        History(undo, redo);
        require(CurrentExpression!.Sculpt == null && Skin().Zip(shown).All(p => V.Distance(p.First, p.Second) < 1e-5f), "Undo a stroke");
        History(redo, undo);
        require(CurrentExpression!.Sculpt != null && Skin().Zip(pulled).All(p => V.Distance(p.First, p.Second) < 1e-5f), "Redo a stroke");
        // Correct a built-in shape, then undo it.
        ownFix = "MTH_A"; ownMirror = true; Refresh();
        var chin = View.Project(new FaceBrush(rig, CurrentExpression!, true).Spots(rig)["chin"]);
        require(BeginExpressionStroke(new(chin.X, chin.Y)), "Start a correction");
        MoveExpressionStroke(new(chin.X, chin.Y - 12)); EndExpressionStroke();
        require(scene.ShapeFixes?.Count == 1, "Keep a correction");
        capture("expression-correction");
        History(undo, redo);
        require(scene.ShapeFixes == null, "Undo a correction");
        ownFix = ""; Change(() => scene.AssignVrm(CurrentExpression!, "Joy"));
        scene.Save("checks/Expressions.arig");
        var read = Scene.Read(File.ReadAllText("checks/Expressions.arig"));
        require(read.Format == Scene.CreatorFormat && read.Pack() == scene.Pack(), "Expressions round trip");
        // Closing brings the scene's own face back; the expression is then an ordinary face shape.
        CloseExpressions();
        require(!ExpressionsOpen && Skin().Zip(pulled).Any(p => V.Distance(p.First, p.Second) > .001f), "Closing the panel shows the real face");
        scene.Values["f/Smirk"] = 1; Draw(true);
        require(Skin().Zip(pulled).All(p => V.Distance(p.First, p.Second) < 1e-5f), "The finished expression works as a face shape");
        expression = "Smirk"; Inspect();
        LoadScene(read, null);
        OpenExpressions();
        while (scene.OwnExpressions != null) Change(() => scene.DeleteExpression(scene.OwnExpressions![0]));
        require(scene.Pack() == plain, "Deleting every expression leaves the project as it was");
        CloseExpressions();
        (size, ownSculpt, ownMirror, ownName, ownSide, expression) = (oldSize, false, true, "", ShapePart.Both, "ALL_Joy");
        LoadScene(new() { Model = "Mira" }, null);
    }
}
