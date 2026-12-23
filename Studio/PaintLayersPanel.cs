using System.Windows.Media.Imaging;

namespace Studio;

// Painting on the character in layers: the panel, the brush in the view and the flat picture window.
// The mouse, the buttons and Editor.Check() all go through the Paint... methods below.
public partial class Editor
{
    static readonly (string Id, string Label, string Tip)[] PaintTools =
    [
        ("brush", "Brush", "Paint with a firm edge."), ("soft", "Soft", "Paint with a soft edge, for blush and shading."), ("eraser", "Eraser", "Rub out paint on this layer. Holding Ctrl does the same with any brush."),
        ("smudge", "Smudge", "Drag the paint on this layer along."), ("blur", "Blur", "Soften the paint on this layer."), ("fill", "Fill all", "Colour the whole surface."),
        ("piece", "Fill piece", "Colour one piece of the flat layout, such as one lock of hair."), ("pick", "Pick colour", "Take a colour from the character. Holding Shift does the same with any brush."), ("picture", "Picture", "Place a picture on the character like a sticker.")
    ];
    static readonly int[] PaintSwatches = [0x1C1A22, 0xFFFFFF, 0xF08A98, 0xD8364A, 0xF2B07A, 0xF6D35B, 0x5DBB72, 0x4FC3D9, 0x3D6FD6, 0x8A5BD0, 0x7A4632, 0xF7CDBB];

    string paintSurface = "", paintLayerId = "", paintTool = "brush";
    int paintColor = 0xF08A98;
    float paintWidth = .02f, paintHardness = .7f, paintOpacity = 1, paintSteady = .3f, paintTurn, paintPictureWidth = .06f, paintPatternSize = .04f;
    bool paintStay, paintMirror, paintPressSize = true, paintPressOpacity;
    (int[] Pixels, int W, int H, string Name)? paintPicture;
    PaintStroke? paintStroke; PaintPath? paintPath; bool paintFlatStroke, paintDrawing; Vector2 paintAt; float paintPress = 1;

    partial void PaintLayersButton(Panel host) =>
        B(host, "Paint layers", OpenPaintLayers, false, "Paint on skin, face, hair and clothes, in layers.");

    LayerBrush? layerBrush;
    void OpenPaintLayers()
    {
        if (rig.Parts.Count == 0) { Say("Painting in layers needs a character."); return; }
        if (rig.Parts.All(p => p.Name != paintSurface))
            paintSurface = (rig.Parts.Find(p => p.Name is "face_skin" or "skin_face") ?? rig.Parts.Find(p => p.Name.Contains("skin")) ?? rig.Parts[0]).Name;
        if (layerBrush == null)
        {
            layerBrush = new(this);
            // A stroke cut short, by a message box or by switching windows, is kept as far as it got.
            View.LostMouseCapture += (_, _) => Dispatcher.BeginInvoke(() => { if (paintStroke != null && Mouse.Captured == null) PaintUp(); });
        }
        OpenCreatorPanel(PaintPanel, layerBrush);
        Say("Drag on the character to paint. Drag empty space, or hold Alt, to orbit.");
    }

    // The layer that is painted on. The choice can point at a layer that undo took away.
    (SurfacePaint? Paint, PaintLayer? Layer) PaintNow()
    {
        var paint = scene.PaintOn(paintSurface);
        return (paint, paint?.Layers.Find(l => l.Id == paintLayerId) ?? paint?.Layers[^1]);
    }

    // One undo step. When it cannot be done the scene is left as it was and the status line says why.
    bool PaintEdit(Action edit)
    {
        PaintUp();
        try { PaintDesk.NeedRoom(scene); }
        catch (InvalidOperationException e) { Say(e.Message); return false; }
        Remember();
        try { edit(); Refresh(); return true; }
        catch (Exception e) when (e is InvalidOperationException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            scene = Scene.Read(undo.Pop()); Refresh(); Say(e.Message); return false;
        }
    }
    // Runs something that changes nothing in the project, such as writing a picture.
    void PaintTry(Action action)
    {
        try { action(); }
        catch (Exception e) when (e is InvalidOperationException or InvalidDataException or IOException or UnauthorizedAccessException or NotSupportedException) { Say(e.Message); }
    }

    // ---- In the view ----

    sealed class LayerBrush(Editor editor) : IViewTool
    {
        public bool Down(Point at, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left || Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) return false;
            return editor.PaintDown(Flat(at), Pressure(e.StylusDevice), Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? "pick" : Keyboard.Modifiers.HasFlag(ModifierKeys.Control) ? "eraser" : null);
        }
        public void Move(Point at, MouseEventArgs e)
        {
            // A pen reports several points between two mouse events.
            if (e.StylusDevice?.GetStylusPoints(editor.View) is { Count: > 0 } points) foreach (var p in points) editor.PaintMove(new((float)p.X, (float)p.Y), p.PressureFactor);
            else editor.PaintMove(Flat(at), 1);
        }
        public void Up(Point at) => editor.PaintUp();
        public void Overlay(DrawingContext dc) => editor.PaintRing(dc);
        float Pressure(StylusDevice? pen) => pen?.GetStylusPoints(editor.View) is { Count: > 0 } points ? points[^1].PressureFactor : 1;
        static Vector2 Flat(Point p) => new((float)p.X, (float)p.Y);
    }

    (V From, V Along) PaintRay(Vector2 at) => PaintDesk.Ray(View.Spin, View.Tilt, View.Center, View.Unit, View.WidthPx, View.HeightPx, scene.Render, at.X + .5f, at.Y + .5f);
    string PaintUnder(Vector2 at) => View.Pick(new Point(at.X, at.Y)) is { face: < 0, id: not "" } pick && rig.Parts.Exists(p => p.Name == pick.id) ? pick.id : "";
    PaintHit? PaintMeet(PaintState state, Vector2 at)
    {
        // Without "stay on this surface", whatever is in front hides the surface from the brush too.
        if (!paintStay && PaintUnder(at) != paintSurface) return null;
        var (from, along) = PaintRay(at);
        return state.Map.Look(from, along);
    }

    // Returns false when there is nothing to paint there, so that dragging orbits as usual.
    bool PaintDown(Vector2 at, float pressure, string? instead = null)
    {
        PaintUp();
        string tool = instead ?? paintTool, under = PaintUnder(at);
        if (tool == "pick")
        {
            string from = under != "" ? under : paintStay ? paintSurface : "";
            if (from == "") return false;
            var (eye, along) = PaintRay(at);
            if (PaintDesk.ColourAt(scene, rig, from, eye, along) is not { } colour) return false;
            paintColor = colour; if (paintTool == "pick") paintTool = "brush";
            Inspect(); Say($"Picked #{colour:X6}.");
            return true;
        }
        if (!paintStay)
        {
            if (under == "") return false;
            if (under != paintSurface) { paintSurface = under; paintLayerId = ""; Inspect(); }
        }
        else { var (eye, along) = PaintRay(at); if (PaintDesk.ColourAt(scene, rig, paintSurface, eye, along) == null || scene.PaintOn(paintSurface) == null && under != paintSurface) return false; }
        if (tool is "fill" or "piece" or "picture") { PaintPlace(tool, s => PaintMeet(s, at)); return true; }
        if (!PaintBegin(tool, null)) return true;
        paintFlatStroke = false;
        PaintDabs(paintPath!.Start(at, pressure)); paintAt = at; paintPress = pressure;
        return true;
    }

    // Starts a stroke on the chosen layer, making a first layer when the surface has none. On the flat
    // picture the brush is measured in pixels.
    bool PaintBegin(string kind, Func<PaintState, float>? pixels)
    {
        var (_, layer) = PaintNow();
        bool rubs = kind is "eraser" or "smudge" or "blur";
        if (layer == null && rubs || layer is { } empty && rubs && empty.Version == 0) { Say($"This layer is empty, so there is nothing to {(kind == "eraser" ? "rub out" : kind)}."); return false; }
        if (layer is { Visible: false }) { Say($"\"{layer.Name}\" is hidden. Show it to paint on it."); return false; }
        if (layer is { Lock: true } && (kind == "eraser" || layer.Version == 0)) { Say($"The clear parts of \"{layer.Name}\" are locked. Turn that off to paint here."); return false; }
        try { PaintDesk.NeedRoom(scene); } catch (InvalidOperationException e) { Say(e.Message); return false; }
        Remember();
        try
        {
            layer ??= PaintDesk.Add(scene, rig, paintSurface, "Layer 1");
            paintLayerId = layer.Id;
            var (paint, state) = PaintDesk.Ready(scene, rig, paintSurface);
            // Making the first layer can give the surface new points, which have to be posed before they can be hit.
            rig.Update(scene);
            var brush = new PaintBrush
            {
                Kind = kind, Color = paintColor, Size = pixels == null ? paintWidth : MathF.Max(1, paintWidth * pixels(state)), Hardness = paintHardness, Opacity = paintOpacity,
                Mirror = paintMirror && pixels == null, PressureSize = paintPressSize, PressureOpacity = paintPressOpacity
            };
            paintStroke = new(scene, rig, paint, layer, brush); paintPath = new(paintSteady);
            return true;
        }
        catch (InvalidOperationException e) { scene = Scene.Read(undo.Pop()); Refresh(); Say(e.Message); return false; }
    }
    void PaintMove(Vector2 at, float pressure)
    {
        if (paintStroke == null) return;
        float across = paintFlatStroke ? paintFlatWidth : paintWidth * View.Unit;
        PaintDabs(paintPath!.Move(at, pressure, MathF.Max(1, across * .08f))); paintAt = at; paintPress = pressure;
    }
    float paintFlatWidth = 10;
    void PaintDabs(IEnumerable<(Vector2 At, float Pressure)> dabs)
    {
        foreach (var (at, pressure) in dabs)
        {
            if (paintFlatStroke) paintStroke!.Flat(at, pressure);
            else if (PaintMeet(paintStroke!.State, at) is { } hit) paintStroke.Dab(hit, pressure);
            else paintStroke.Lift();
        }
        // The picture is drawn once per screen refresh, however many points the pen reports.
        if (paintDrawing) return;
        paintDrawing = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Render, () => { paintDrawing = false; if (paintStroke != null) { Draw(); refreshFlat?.Invoke(); } });
    }
    void PaintUp()
    {
        if (paintStroke == null) return;
        float across = paintFlatStroke ? paintFlatWidth : paintWidth * View.Unit;
        PaintDabs(paintPath!.Finish(paintAt, paintPress, MathF.Max(1, across * .08f)));
        var stroke = paintStroke; paintStroke = null; paintPath = null;
        stroke.End();
        // A stroke that touched nothing is not something to undo, unless it made the first layer.
        if (!stroke.Changed && undo.Count > 0 && undo.Peek() == scene.Pack()) undo.Pop();
        Inspect(); Draw(true);
    }

    // Fills and pictures: one click, one undo step.
    void PaintPlace(string tool, Func<PaintState, PaintHit?> where)
    {
        if (tool == "picture" && paintPicture == null) { Say("Choose a picture first."); return; }
        if (PaintNow().Layer is { Visible: false } hidden) { Say($"\"{hidden.Name}\" is hidden. Show it to paint on it."); return; }
        PaintEdit(() =>
        {
            var layer = PaintNow().Layer;
            // A picture gets a layer of its own, so it can be moved in the stack or taken away again.
            if (layer == null || tool == "picture") layer = PaintDesk.Add(scene, rig, paintSurface, tool == "picture" ? paintPicture!.Value.Name : "Layer 1", layer);
            paintLayerId = layer.Id;
            rig.Update(scene);
            var (paint, state) = PaintDesk.Ready(scene, rig, paintSurface);
            state.Map.Pose();
            if (tool == "fill") { PaintDesk.Fill(paint, state, layer, paintColor, paintOpacity); return; }
            var hit = where(state) ?? throw PaintDesk.Problem("There is nothing of this surface there.");
            if (tool == "piece") { PaintDesk.Fill(paint, state, layer, paintColor, paintOpacity, hit); return; }
            var (picture, w, h, _) = paintPicture!.Value;
            PaintDesk.Decal(paint, state, layer, hit, picture, w, h, paintPictureWidth, paintTurn, paintOpacity, paintMirror);
        });
    }

    // A ring that lies on the surface, so it shows the size and the slant of the brush.
    void PaintRing(DrawingContext dc)
    {
        if (View.Hover is not Point h || paintTool is "fill" or "piece" or "pick") return;
        float width = paintTool == "picture" ? paintPictureWidth : paintWidth;
        var dark = new Pen(Brushes.Black, 2.6); var light = new Pen(Brushes.White, 1.2);
        var at = new Vector2((float)h.X, (float)h.Y);
        string on = paintStay ? paintSurface : PaintUnder(at);
        if (on == paintSurface && rig.PaintOf(paintSurface) is { } state)
        {
            if (paintStroke == null) state.Map.Pose();
            if (PaintMeet(state, at) is { } hit)
            {
                Ring(hit);
                if (paintMirror && state.Map.Opposite(hit, MathF.Max(.02f, width / 2)) is { } other) Ring(other);
                return;
            }
        }
        double flat = width / 2 * View.Unit;
        dc.DrawEllipse(null, dark, h, flat, flat); dc.DrawEllipse(null, on == "" ? new Pen(Brushes.Gray, 1.2) : light, h, flat, flat);

        void Ring(PaintHit hit)
        {
            V side = V.Normalize(V.Cross(MathF.Abs(hit.Normal.Y) > .9f ? V.UnitX : V.UnitY, hit.Normal)), up = V.Cross(hit.Normal, side);
            Point At(int i) { var (s, c) = MathF.SinCos(i * MathF.Tau / 40); var p = View.Project(hit.Point + (side * c + up * s) * (width / 2)); return new(p.X, p.Y); }
            var line = new StreamGeometry();
            using (var g = line.Open()) { g.BeginFigure(At(0), false, true); g.PolyLineTo(Enumerable.Range(1, 39).Select(At).ToArray(), true, true); }
            dc.DrawGeometry(null, dark, line); dc.DrawGeometry(null, light, line);
        }
    }

    // ---- The panel ----

    void PaintKnob(string title, float low, float high, float value, Func<float, string> label, Action<float> set)
    {
        var dock = new DockPanel { Margin = new(1, 5, 1, 0) };
        var val = Text(dock, label(value), Mint); DockPanel.SetDock(val, Dock.Right); val.FontFamily = new("Consolas"); Text(dock, title);
        Inspector.Children.Add(dock);
        var slider = new Slider { Minimum = low, Maximum = high, Value = value, IsMoveToPointEnabled = true, Margin = new(2, 0, 2, 2) };
        slider.ValueChanged += (_, _) => { float v = (float)slider.Value; set(v); val.Text = label(v); };
        Inspector.Children.Add(slider);
    }
    void PaintToggle(Panel row, string label, bool on, Action flip, string tip) => B(row, label, () => { flip(); Inspect(); }, on, tip);

    void PaintPanel()
    {
        Heading.Text = "Paint layers";
        if (rig.Parts.All(p => p.Name != paintSurface)) { paintSurface = rig.Parts.FirstOrDefault()?.Name ?? ""; paintLayerId = ""; }
        var (paint, layer) = PaintNow();
        paintLayerId = layer?.Id ?? "";
        var top = Row();
        B(top, "←  Back", () => { PaintUp(); CloseCreatorPanel(); Inspect(); Draw(); });
        B(top, "Flat view", OpenPaintFlat, false, "Open the surface's flat picture in its own window. You can paint there too.");
        Section(Inspector, "Surface");
        Choose(rig.Parts.Select(p => p.Name), paintSurface, v => { PaintUp(); paintSurface = v; paintLayerId = ""; Inspect(); Draw(); });
        PaintToggle(Row(), "Stay on this surface", paintStay, () => paintStay = !paintStay, "Keeps the brush on this surface even where hair or clothes cover it. Off: paint whatever you click.");
        if (rig.PaintProblems.GetValueOrDefault(paintSurface) is { } problem) Hint(problem);

        Section(Inspector, "Tool");
        var tools = Row();
        foreach (var (id, label, tip) in PaintTools)
            B(tools, label, () => { paintTool = id; if (id == "picture" && paintPicture == null) PaintChoosePicture(); Inspect(); }, paintTool == id, tip);
        if (paintTool == "picture")
        {
            Hint(paintPicture is { } chosen ? $"Click the character to place \"{chosen.Name}\" ({chosen.W} x {chosen.H}). To move it, undo and click again." : "Choose a picture with a see-through background, then click the character.");
            B(Row(), "Choose picture…", PaintChoosePicture);
            PaintKnob("Width", .005f, .6f, paintPictureWidth, v => $"{v * 100:0.0} cm", v => paintPictureWidth = v);
            PaintKnob("Turn", -180, 180, paintTurn, v => $"{v:0}°", v => paintTurn = v);
        }
        else if (paintTool is not ("fill" or "piece" or "pick"))
        {
            // Small sizes need the finest steps, so the slider runs along the square root.
            PaintKnob("Size", MathF.Sqrt(.001f), MathF.Sqrt(.4f), MathF.Sqrt(paintWidth), v => v * v < .01f ? $"{v * v * 1000:0.0} mm" : $"{v * v * 100:0.0} cm", v => { paintWidth = v * v; View.InvalidateVisual(); });
            if (paintTool is "brush" or "eraser") PaintKnob("Hardness", 0, 1, paintHardness, v => $"{v * 100:0}%", v => paintHardness = v);
        }
        if (paintTool != "pick") PaintKnob("Brush opacity", .02f, 1, paintOpacity, v => $"{v * 100:0}%", v => paintOpacity = v);
        if (paintTool is not ("fill" or "piece" or "pick" or "picture")) PaintKnob("Steady line", 0, .9f, paintSteady, v => $"{v * 100:0}%", v => paintSteady = v);
        var switches = Row();
        if (paintTool is not ("fill" or "piece" or "pick")) PaintToggle(switches, "Mirror", paintMirror, () => paintMirror = !paintMirror, "Paint the other side of the body at the same time, in any pose.");
        if (paintTool is not ("fill" or "piece" or "pick" or "picture"))
        {
            PaintToggle(switches, "Pen size", paintPressSize, () => paintPressSize = !paintPressSize, "Pressing a pen harder makes the brush larger.");
            PaintToggle(switches, "Pen opacity", paintPressOpacity, () => paintPressOpacity = !paintPressOpacity, "Pressing a pen harder paints more strongly.");
        }

        Section(Inspector, "Colour");
        var swatches = Row();
        foreach (int c in PaintSwatches.Prepend(paintColor))
        {
            int colour = c;
            var b = B(swatches, "", () => { paintColor = colour; Inspect(); }, false, $"#{c:X6}");
            b.Background = Ink(c.ToString("X6")); b.Width = b.Height = 26; b.BorderBrush = c == paintColor ? Mint : Dim;
        }
        Field(paintColor.ToString("X6"), v => PaintSetColour(v));

        Section(Inspector, "Layers");
        var row = Row();
        B(row, "Add", () => PaintEdit(() => paintLayerId = PaintDesk.Add(scene, rig, paintSurface, "Layer " + ((paint?.Layers.Count ?? 0) + 1), layer).Id), layer == null, "Add an empty layer above this one.");
        if (paint == null || layer == null) { Hint("Nothing is painted here yet. Drag on the character to start, or add a layer."); }
        else
        {
            B(row, "Up", () => PaintEdit(() => PaintDesk.Move(paint, layer, 1))); B(row, "Down", () => PaintEdit(() => PaintDesk.Move(paint, layer, -1)));
            B(row, "Duplicate", () => PaintEdit(() => paintLayerId = PaintDesk.Duplicate(paint, layer).Id));
            B(row, "Merge down", () => PaintEdit(() => paintLayerId = PaintDesk.MergeDown(paint, layer).Id), false, "Join this layer with the one below.");
            B(row, "Delete", () => PaintEdit(() => { PaintDesk.Delete(scene, paint, layer); paintLayerId = ""; }));
            foreach (var l in paint.Layers.AsEnumerable().Reverse())
            {
                var item = l; var line = new DockPanel(); Inspector.Children.Add(line);
                var eye = B(line, l.Visible ? "\uE7B3" : "\uED1A", () => PaintEdit(() => item.Visible = !item.Visible), false, l.Visible ? "Hide this layer" : "Show this layer");
                eye.FontFamily = new("Segoe MDL2 Assets"); eye.FontWeight = FontWeights.Normal; eye.Foreground = l.Visible ? Dim : Ink("F5B65E"); DockPanel.SetDock(eye, Dock.Left);
                var name = B(line, (l.Clip ? "↳ " : "") + l.Name + (l.Blend == "normal" ? "" : "   ·   " + l.Blend) + (l.Opacity < 1 ? $"   ·   {l.Opacity * 100:0}%" : "") + (l.Lock ? "   ·   locked" : ""), () => { PaintUp(); paintLayerId = item.Id; Inspect(); }, l == layer);
                name.HorizontalContentAlignment = HorizontalAlignment.Left;
            }
            Field(layer.Name, v => PaintEdit(() => PaintDesk.Rename(paint, layer, v)));
            Slide("Layer opacity", "paintLayer", 0, 1, 1, v => { if (PaintNow().Layer is { } l) l.Opacity = v; }, layer.Opacity);
            Choose(PaintLayer.Blends.Select(Pretty), Pretty(layer.Blend), v => PaintEdit(() => layer.Blend = v.ToLowerInvariant()));
            var flags = Row();
            B(flags, "Lock clear parts", () => PaintEdit(() => layer.Lock = !layer.Lock), layer.Lock, "Paint only recolours what is already on this layer.");
            B(flags, "Clip to below", () => PaintEdit(() => layer.Clip = !layer.Clip), layer.Clip, "Shows only where the layer below has paint. On the bottom layer: only where the surface itself is not see-through.");
        }

        Section(Inspector, "Patterns and fades");
        var patterns = Row();
        foreach (string kind in PaintDesk.Patterns) B(patterns, Pretty(kind), () => PaintWhole((p, s, l) => PaintDesk.Pattern(p, s, l, kind, paintColor, paintPatternSize, paintOpacity)), false, "Paint this pattern on the layer in the current colour.");
        PaintKnob("Pattern size", .005f, .3f, paintPatternSize, v => $"{v * 100:0.0} cm", v => paintPatternSize = v);
        var fades = Row();
        B(fades, "Fade up", () => PaintFade(false), false, "The current colour at the bottom, fading out half way up. Good for hair tips.");
        B(fades, "Fade down", () => PaintFade(true), false, "The current colour at the top, fading out half way down. Good for hair roots.");

        Section(Inspector, "Pictures and files");
        var files = Row();
        B(files, "Import picture…", PaintImport, false, "Put a picture of the whole flat layout on a new layer, for example one painted in another program.");
        B(files, "Load layers…", PaintLoad, false, "Add layers saved from this surface on another character.");
        if (paint == null || layer == null) return;
        B(files, "Save layers…", () => PaintSaveAs("aRigStudio paint|*.paint", paintSurface + ".paint", () => System.Text.Encoding.UTF8.GetBytes(paint.Pack())));
        B(files, "Export picture…", () => PaintSaveAs("PNG image|*.png", paintSurface + ".png", () => PaintPng(s => s.Shown)), false, "Save the surface as you see it, with every layer.");
        B(files, "Export layer…", () => PaintSaveAs("PNG image|*.png", paintSurface + "-" + layer.Name + ".png", () => PaintPng(_ => layer.Pixels(paint.W, paint.H) ?? new int[paint.W * paint.H])));
        B(files, "Export guide…", () => PaintSaveAs("PNG image|*.png", paintSurface + "-guide.png", () => PaintPng(s => PaintDesk.Guide(s))), false, "Save the flat layout as lines, to paint over in another program.");
        Section(Inspector, "Detail");
        var sizes = Row();
        foreach (int size in new[] { 512, 1024, 2048 }) B(sizes, size.ToString(), () => PaintEdit(() => PaintDesk.Detail(paint, size)), Math.Max(paint.W, paint.H) == size, "How many pixels the longer side of this surface has.");
        B(sizes, "Paint every place on its own", () => PaintEdit(() => PaintDesk.Unwrap(scene, rig, paint, paint.Unwrap == null)), paint.Unwrap != null, "On: no two places share pixels. Off: the layout the surface was made with, where paint can repeat.");
        B(sizes, "Clear all layers", () => PaintEdit(() => { PaintDesk.Clear(scene, paint); paintLayerId = ""; }));
        Hint($"{paint.W} x {paint.H} pixels. Paint in this project: {scene.PaintSize() * .75 / 1e6:0.0} of {Scene.MostPaint * .75 / 1e6:0} MB.");
    }

    void PaintSetColour(string hex)
    {
        hex = hex.Trim().TrimStart('#');
        if (hex.Length != 6 || !hex.All(Uri.IsHexDigit)) { Say("Write a colour as six digits, such as F08A98."); return; }
        paintColor = Convert.ToInt32(hex, 16); Inspect();
    }
    bool PaintWhole(Action<SurfacePaint, PaintState, PaintLayer> work) => PaintEdit(() =>
    {
        var layer = PaintNow().Layer ?? PaintDesk.Add(scene, rig, paintSurface, "Layer 1");
        paintLayerId = layer.Id;
        var (paint, state) = PaintDesk.Ready(scene, rig, paintSurface);
        work(paint, state, layer);
    });
    void PaintFade(bool down) => PaintWhole((p, s, l) =>
    {
        var (low, high) = PaintDesk.Heights(s.Part); float middle = (low + high) / 2;
        if (down) PaintDesk.Gradient(p, s, l, paintColor, null, high, middle, paintOpacity); else PaintDesk.Gradient(p, s, l, null, paintColor, middle, low, paintOpacity);
    });

    // ---- Files ----

    // Windows reads the picture, so any common format works here.
    static (int[] Pixels, int W, int H, string Name) PaintReadPicture(string path)
    {
        BitmapSource picture;
        try { picture = new FormatConvertedBitmap(BitmapDecoder.Create(new Uri(Path.GetFullPath(path)), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0], PixelFormats.Bgra32, null, 0); }
        catch (Exception e) when (e is NotSupportedException or FileFormatException) { throw new InvalidDataException("This file is not a picture that can be read."); }
        int w = picture.PixelWidth, h = picture.PixelHeight;
        if ((long)w * h > 1 << 26) throw new InvalidDataException("This picture is too large. Use one of at most 8192 x 8192 pixels.");
        var pixels = new int[w * h]; picture.CopyPixels(pixels, w * 4, 0);
        string name = Path.GetFileNameWithoutExtension(path); name = name.Trim() == "" ? "Picture" : name;
        return (pixels, w, h, name[..Math.Min(60, name.Length)]);
    }
    const string PaintPictures = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff;*.gif";
    void PaintChoosePicture()
    {
        var d = new OpenFileDialog { Filter = PaintPictures };
        if (d.ShowDialog() == true) PaintTry(() => { paintPicture = PaintReadPicture(d.FileName); paintTool = "picture"; Inspect(); });
    }
    void PaintImport()
    {
        var d = new OpenFileDialog { Filter = PaintPictures };
        if (d.ShowDialog() == true) PaintTry(() => PaintImport(PaintReadPicture(d.FileName)));
    }
    bool PaintImport((int[] Pixels, int W, int H, string Name) picture) => PaintEdit(() =>
    {
        var layer = PaintDesk.Add(scene, rig, paintSurface, picture.Name, PaintNow().Layer);
        paintLayerId = layer.Id;
        PaintDesk.Import(scene.PaintOn(paintSurface)!, layer, picture.Pixels, picture.W, picture.H);
    });
    void PaintLoad()
    {
        var d = new OpenFileDialog { Filter = "aRigStudio paint|*.paint" };
        if (d.ShowDialog() == true) PaintTry(() => PaintLoad(File.ReadAllText(d.FileName)));
    }
    bool PaintLoad(string text)
    {
        var saved = SurfacePaint.Read(text);
        return PaintEdit(() => paintLayerId = PaintDesk.Load(scene, rig, paintSurface, saved)[^1].Id);
    }
    byte[] PaintPng(Func<PaintState, int[]> picture)
    {
        var (_, state) = PaintDesk.Ready(scene, rig, paintSurface); var pixels = picture(state);
        return Png.Write(pixels, state.W, state.H, pixels.Any(c => c >>> 24 != 255));
    }
    void PaintSaveAs(string filter, string name, Func<byte[]> data)
    {
        PaintUp();
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        var d = new SaveFileDialog { Filter = filter, FileName = name };
        if (d.ShowDialog() == true) PaintTry(() => { Scene.Write(d.FileName, data()); Say("Saved " + d.FileName); });
    }

    // ---- The flat picture ----

    Window? flatWindow; PaintSheet? flatSheet; Action? refreshFlat;
    void OpenPaintFlat()
    {
        if (flatWindow != null) { flatWindow.WindowState = WindowState.Normal; flatWindow.Activate(); return; }
        var root = new DockPanel { Margin = new(12) };
        var hint = Text(root, "", Dim); DockPanel.SetDock(hint, Dock.Bottom);
        var bar = new WrapPanel(); root.Children.Add(bar); DockPanel.SetDock(bar, Dock.Top);
        var sheet = flatSheet = new PaintSheet(this) { ClipToBounds = true, Focusable = true }; root.Children.Add(sheet);
        B(bar, "Fit", sheet.Fit); B(bar, "Lines", () => { sheet.Lines = !sheet.Lines; sheet.InvalidateVisual(); }, false, "Show or hide the edges of the flat layout.");
        flatWindow = new Window { Owner = IsVisible ? this : null, Title = "Flat view  ·  aRigStudio", Content = root, Width = 760, Height = 820, MinWidth = 420, MinHeight = 420, Background = Ink("161B24"), WindowStartupLocation = WindowStartupLocation.CenterOwner };
        flatWindow.PreviewKeyDown += Shortcuts;
        refreshFlat = () => hint.Text = sheet.Show(rig.PaintOf(paintSurface)) ? $"{Pretty(paintSurface)}. Drag to paint, right drag to move, wheel to zoom." : "This surface has no layers yet. Add one in the paint panel to see its flat picture.";
        // Undo, a new pose or another project can change the picture at any time.
        var watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        watch.Tick += (_, _) => { if (paintStroke == null) refreshFlat?.Invoke(); };
        flatWindow.Closed += (_, _) => { watch.Stop(); PaintUp(); flatWindow = null; flatSheet = null; refreshFlat = null; };
        refreshFlat(); flatWindow.Show(); watch.Start();
    }

    // Painting on the flat picture. Places are in its pixels.
    bool PaintFlatDown(Vector2 at, float pressure, string? instead = null)
    {
        PaintUp();
        if (rig.PaintOf(paintSurface) is not { } state) return false;
        string tool = instead ?? paintTool;
        if (at.X < 0 || at.Y < 0 || at.X >= state.W || at.Y >= state.H) return false;
        if (tool == "pick") { paintColor = state.Shown[(int)at.Y * state.W + (int)at.X] & 0xffffff; if (paintTool == "pick") paintTool = "brush"; Inspect(); Say($"Picked #{paintColor:X6}."); return true; }
        if (tool is "fill" or "piece" or "picture") { PaintPlace(tool, s => s.Map.AtFlat(at.X, at.Y)); refreshFlat?.Invoke(); return true; }
        if (!PaintBegin(tool, s => PaintFineness(s, at))) return true;
        paintFlatWidth = MathF.Max(1, paintWidth * PaintFineness(state, at));
        paintFlatStroke = true; PaintDabs(paintPath!.Start(at, pressure)); paintAt = at; paintPress = pressure;
        return true;
    }
    // Pixels per metre where the pointer is, so the brush is as large here as on the character.
    float PaintFineness(PaintState state, Vector2 at)
    {
        if (state.Map.AtFlat(at.X, at.Y) is { } hit && state.Map.Fineness(hit.Triangle) is > 0 and var fine) return fine;
        return state.W / 1.5f;
    }

    sealed class PaintSheet(Editor editor) : FrameworkElement
    {
        WriteableBitmap? picture, lines; int[]? shown; PaintState? state; PaintMap? lined;
        double zoom = 1; System.Windows.Vector offset; Point last; Point? hover; bool fitted, painting;
        public bool Lines = true;
        public bool Show(PaintState? next)
        {
            if (next == null) { state = null; InvalidateVisual(); return false; }
            bool same = next == state && picture?.PixelWidth == next.W && picture.PixelHeight == next.H;
            if (same && ReferenceEquals(shown, next.Shown) && !painting && lined == next.Map) return true;
            state = next; shown = next.Shown;
            if (!same) { picture = new(next.W, next.H, 96, 96, next.Solid ? PixelFormats.Bgr32 : PixelFormats.Bgra32, null); fitted = false; }
            var all = new Int32Rect(0, 0, next.W, next.H);
            picture!.WritePixels(all, shown, next.W * 4, 0);
            if (lined != next.Map)
            {
                lined = next.Map;
                lines = new(next.W, next.H, 96, 96, PixelFormats.Bgra32, null); lines.WritePixels(all, PaintDesk.Guide(next, false), next.W * 4, 0);
            }
            InvalidateVisual();
            return true;
        }
        public void Fit()
        {
            if (state == null || ActualWidth < 2) return;
            zoom = Math.Min(ActualWidth / state.W, ActualHeight / state.H) * .98;
            offset = new((ActualWidth - state.W * zoom) / 2, (ActualHeight - state.H * zoom) / 2); fitted = true; InvalidateVisual();
        }
        Vector2 At(Point p) => new((float)((p.X - offset.X) / zoom), (float)((p.Y - offset.Y) / zoom));
        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Ink("202633"), null, new(0, 0, ActualWidth, ActualHeight));
            if (state == null || picture == null) return;
            if (!fitted) { zoom = Math.Max(1e-3, Math.Min(ActualWidth / state.W, ActualHeight / state.H) * .98); offset = new((ActualWidth - state.W * zoom) / 2, (ActualHeight - state.H * zoom) / 2); fitted = ActualWidth > 2; }
            var place = new Rect(offset.X, offset.Y, state.W * zoom, state.H * zoom);
            dc.DrawRectangle(Ink("6E7686"), null, place); dc.DrawImage(picture, place);
            if (Lines) dc.DrawImage(lines, place);
            if (hover is not Point h || editor.paintTool is "fill" or "piece" or "pick" or "picture") return;
            double r = Math.Max(1, editor.paintWidth * editor.PaintFineness(state, At(h)) * zoom / 2);
            dc.DrawEllipse(null, new Pen(Brushes.Black, 2.6), h, r, r); dc.DrawEllipse(null, new Pen(Brushes.White, 1.2), h, r, r);
        }
        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            last = e.GetPosition(this); CaptureMouse(); Focus();
            if (e.ChangedButton == MouseButton.Left && !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
            {
                if (editor.viewTool != editor.layerBrush || editor.creatorPanel == null) editor.OpenPaintLayers();
                float pressure = e.StylusDevice?.GetStylusPoints(this) is { Count: > 0 } pen ? pen[^1].PressureFactor : 1;
                painting = editor.PaintFlatDown(At(last), pressure, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? "pick" : Keyboard.Modifiers.HasFlag(ModifierKeys.Control) ? "eraser" : null);
            }
            e.Handled = true;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            var p = e.GetPosition(this); hover = p;
            if (IsMouseCaptured && painting)
            {
                if (e.StylusDevice?.GetStylusPoints(this) is { Count: > 0 } pen) foreach (var s in pen) editor.PaintMove(At(new(s.X, s.Y)), s.PressureFactor);
                else editor.PaintMove(At(p), 1);
            }
            else if (IsMouseCaptured) { offset += p - last; last = p; }
            InvalidateVisual();
        }
        protected override void OnMouseUp(MouseButtonEventArgs e) => ReleaseMouseCapture();
        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            if (painting) editor.PaintUp();
            painting = false; editor.refreshFlat?.Invoke();
        }
        protected override void OnMouseLeave(MouseEventArgs e) { hover = null; InvalidateVisual(); }
        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            var p = e.GetPosition(this); double next = Math.Clamp(zoom * Math.Pow(1.2, e.Delta / 120.0), .02, 40);
            offset = new(p.X - (p.X - offset.X) * next / zoom, p.Y - (p.Y - offset.Y) * next / zoom); zoom = next; InvalidateVisual();
        }
    }

    // ---- The check that runs on Windows ----

    partial void CheckPaintLayers(Action<string> capture, Action<bool, string> require)
    {
        LoadScene(new() { Model = "Mira" }, null);
        capture("paint-start");
        string clean = scene.Pack(); byte[] plain = Export.Glb(scene, rig);
        CloseUp(); OpenPaintLayers(); capture("paint-panel");
        require(paintSurface == "skin_face" && creatorPanel != null, "Paint panel starts on the face");
        // A cheek, found the way the pointer finds it.
        var middle = rig.Parts.First(p => p.Name == "skin_face").World; V low = middle.Aggregate(V.Min), high = middle.Aggregate(V.Max);
        Vector2 Screen(float x, float y) { var p = View.Project(new(low.X + (high.X - low.X) * x, low.Y + (high.Y - low.Y) * y, high.Z)); return new(p.X, p.Y); }
        var cheek = Screen(.72f, .3f);
        require(PaintUnder(cheek) == "skin_face", "The cheek is under the pointer");
        paintTool = "soft"; paintColor = 0xE8486A; paintWidth = .03f; paintMirror = true; paintOpacity = .8f;
        require(PaintDown(cheek, 1) && paintStroke != null, "Start a stroke");
        for (int i = 1; i <= 8; i++) PaintMove(cheek + new Vector2(i * 2, i), 1);
        PaintUp();
        string blushed = scene.Pack();
        require(undo.Count == 1 && scene.PaintOn("skin_face")?.Layers.Count == 1 && scene.Format == Scene.CreatorFormat, "One stroke is one undo step");
        capture("paint-blush");
        History(undo, redo);
        require(scene.Pack() == clean && rig.PaintOf("skin_face") == null, "Undo the first stroke");
        History(redo, undo);
        require(scene.Pack() == blushed && rig.PaintOf("skin_face") != null, "Redo the first stroke");
        require(PaintDown(cheek, 1, "pick") && paintColor != 0xE8486A && (paintColor >> 16) > (paintColor >> 8 & 255) + 20, "Pick the blush colour");

        // Layers through the same methods as the buttons.
        var (paint, blush) = PaintNow();
        require(PaintEdit(() => paintLayerId = PaintDesk.Add(scene, rig, paintSurface, "Mark").Id), "Add a layer");
        paintTool = "brush"; paintColor = 0x203080; paintWidth = .006f; paintMirror = false; paintOpacity = 1;
        require(PaintDown(Screen(.4f, .2f), 1), "Paint a mark"); PaintMove(Screen(.5f, .24f), 1); PaintMove(Screen(.6f, .2f), 1); PaintUp();
        (paint, blush) = PaintNow();
        require(paint!.Layers.Count == 2 && blush!.Version != 0, "The mark is on its own layer");
        PaintEdit(() => blush!.Blend = "multiply"); PaintEdit(() => PaintNow().Layer!.Opacity = .5f);
        PaintEdit(() => PaintDesk.Move(paint!, blush!, -1));
        capture("paint-layers");
        History(undo, redo); History(undo, redo); History(undo, redo);
        require(PaintNow().Layer is { Blend: "normal", Opacity: 1 }, "Undo layer changes");

        // Clicking the hair in front of the forehead paints the hair, unless the face is held.
        require(PaintDown(Screen(.5f, .75f), 1) && paintSurface == "hair", "Paint what is clicked"); PaintUp();
        History(undo, redo);
        require(scene.PaintOn("hair") == null, "Undo the hair stroke");
        paintSurface = "skin_face"; paintLayerId = ""; paintStay = true;
        require(PaintDown(Screen(.5f, .75f), 1) && paintSurface == "skin_face" && scene.PaintOn("hair") == null, "Paint the held surface through the hair"); PaintUp();
        paintStay = false; Inspect();

        // The flat view paints the same layer.
        OpenPaintFlat();
        require(flatWindow?.IsVisible == true && flatSheet != null, "Flat view window");
        var state = rig.PaintOf("skin_face")!; int before = undo.Count, spot = state.H / 4 * state.W + state.W / 2; int old = state.Shown[spot];
        paintColor = 0x10A040;
        require(PaintFlatDown(new(state.W / 2 + .5f, state.H / 4 + .5f), 1), "Paint on the flat picture"); PaintMove(new(state.W / 2 + 40, state.H / 4), 1); PaintUp();
        require(undo.Count == before + 1 && rig.PaintOf("skin_face")!.Shown[spot] != old, "Flat stroke");
        flatWindow!.Close();
        require(flatWindow == null, "Close the flat view");

        // A picture on the shirt and a pattern on the skirt, then a save and reopen.
        CloseUp(); View.Center = new(0, 1.1f, 0); View.Zoom = 2.5f; Draw(true);
        var badge = new int[64 * 64];
        for (int i = 0; i < badge.Length; i++) { int x = i % 64 - 32, y = i / 64 - 32; badge[i] = x * x + y * y < 900 ? unchecked((int)0xffffd040) : 0; }
        paintSurface = "top"; paintLayerId = ""; paintTool = "picture"; paintPicture = (badge, 64, 64, "Badge"); paintPictureWidth = .06f; paintStay = true;
        var chest = View.Project(new(0, 1.12f, 0));
        require(PaintDown(new(chest.X, chest.Y), 1), "Place a picture");
        require(scene.PaintOn("top")?.Layers[0].Name == "Badge", "The picture has its own layer");
        paintSurface = "bottom"; paintLayerId = ""; paintColor = 0xFFFFFF; paintOpacity = .6f;
        require(PaintWhole((p, s, l) => PaintDesk.Pattern(p, s, l, "checks", paintColor, .05f, paintOpacity)), "Pattern on the skirt");
        View.Zoom = 1; View.Center = new(0, .87f, 0); capture("paint-clothes");
        string saved = scene.Pack();
        scene.Save("checks/Painted.arig");
        LoadScene(Scene.Read(File.ReadAllText("checks/Painted.arig")), null);
        require(scene.Pack() == saved && creatorPanel == null && rig.PaintOf("bottom") != null, "Reopen a painted character");
        byte[] painted = Export.Glb(scene, rig);
        require(painted.Length != plain.Length, "Paint reaches the exported file");
        Scene.Write("checks/Painted.glb", painted);
        foreach (string s in new[] { "skin_face", "top", "bottom" }) { paintSurface = s; PaintEdit(() => PaintDesk.Clear(scene, scene.PaintOn(s)!)); }
        require(scene.Painted == null && Export.Glb(scene, rig).AsSpan().SequenceEqual(plain), "Clearing the paint brings the character back exactly");
        paintSurface = ""; paintLayerId = ""; paintTool = "brush"; paintColor = 0xF08A98; paintWidth = .02f; paintOpacity = 1; paintMirror = paintStay = false; paintPicture = null;
        LoadScene(new() { Model = "Mira" }, null);
    }
}
