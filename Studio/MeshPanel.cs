namespace Studio;

// The parts of the Model panel for edges, for moving a selection by exact amounts, and for whole objects.
public partial class Editor
{
    bool pickEdges, working;
    float softReach, bevelWidth = .02f, nudge = .05f, turnBy = 15, repeatStep = .5f, keepShare = .5f;
    int bevelSteps = 1, repeats = 3;
    char along = 'n';
    string cutWith = "";

    // Makes a change that can be refused. A refused one leaves no undo step behind.
    void Attempt(Action edit)
    {
        string before = Snapshot();
        try { edit(); } catch (InvalidOperationException e) { throw new InvalidOperationException(Plain(e.Message)); }
        Note(before); Refresh();
    }
    // The window shows no edge or point numbers, so messages written for typed instructions lose theirs.
    static string Plain(string message) => System.Text.RegularExpressions.Regex.Replace(message, @"\b(Edge|Face|Point) \d+(-\d+)?\b", "One $1", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
        .Replace("One E", "One e").Replace("One F", "One f").Replace("One P", "One p");

    // Distances in the panel are real ones. An object's own points are measured before its scale and turn.
    static M Stand(Rig rig, Prop p) => p.Skin == null ? rig.World[p.Id] : M.Identity;
    float SizeOf(Prop p) => MathF.Max(1e-6f, MathF.Cbrt(MathF.Abs(Stand(rig, p).GetDeterminant())));
    float LocalSoft(Prop p) => softReach / SizeOf(p);
    void SoftSlider() => Numeric("Soft reach (how far the pull spreads)", softReach, 0, .5f, "mm", v => softReach = v);
    void Numeric(string label, float value, float low, float high, string unit, Action<float> set)
    {
        var row = new DockPanel { Margin = new(1, 5, 1, 0) };
        var number = Text(row, "", Mint); DockPanel.SetDock(number, Dock.Right); Text(row, label);
        Inspector.Children.Add(row);
        void Show(double v) => number.Text = unit == "mm" ? $"{v * 1000:0} mm" : unit == "%" ? $"{v * 100:0}%" : unit == "" ? $"{v:0}" : $"{v:0}{unit}";
        var slider = new Slider { Minimum = low, Maximum = high, Value = value, IsMoveToPointEnabled = true, Margin = new(2, 0, 2, 2) };
        if (unit is "" or "°") { slider.IsSnapToTickEnabled = true; slider.TickFrequency = 1; }
        System.Windows.Automation.AutomationProperties.SetName(slider, label);
        slider.ValueChanged += (_, _) => { set((float)slider.Value); Show(slider.Value); };
        Show(value); Inspector.Children.Add(slider);
    }

    void EdgePanel(Prop p)
    {
        var chosen = View.SelectedEdges.ToList();
        Section(Inspector, chosen.Count == 1 ? "1 edge selected" : $"{chosen.Count} edges selected");
        Hint("Click an edge. Ctrl+Click adds or removes edges. Alt+Click takes the whole loop, or the whole rim of a hole.");
        var row = Row();
        void Choose(IEnumerable<(int, int)> edges) { View.SelectedEdges.Clear(); View.SelectedEdges.UnionWith(edges); Refresh(); }
        if (chosen.Count > 0) B(row, "Select loop", () => Choose(p.EdgeLoops(chosen)));
        B(row, "Sharp edges", () => { Choose(p.SharpEdges()); if (View.SelectedEdges.Count == 0) Say("No two faces here meet at more than 30 degrees."); });
        if (chosen.Count == 0) return;
        B(row, "Clear", () => { ClearFace(); Refresh(); });
        if (reshape) SoftSlider();
        Section(Inspector, "Bevel");
        Numeric("Width", bevelWidth, .001f, .2f, "mm", v => bevelWidth = v);
        Numeric("Steps (1 is a flat cut, more is rounder)", bevelSteps, 1, 8, "", v => bevelSteps = (int)v);
        B(Inspector, "Bevel edges", () =>
        {
            float used = 0;
            Attempt(() => { used = p.BevelEdges(chosen, bevelWidth / SizeOf(p), bevelSteps) * SizeOf(p); ClearFace(); });
            Say(used < bevelWidth * .999f ? $"Bevelled by {used * 1000:0.#} mm. A wider cut would run into the next edge." : $"Bevelled by {used * 1000:0.#} mm.");
        }, true);
        Section(Inspector, "Join and close");
        row = Row();
        B(row, "Bridge", () => { int n = 0; Attempt(() => { n = p.Bridge(chosen); ClearFace(); }); Say($"Added {n} faces between the two rims."); }, false, "Join two rims. Alt+Click one, then Ctrl+Alt+Click the other.");
        B(row, "Fill hole", () => { int n = 0; Attempt(() => { var (a, b) = chosen.Find(e => p.OnBorder(e.Item1, e.Item2)) is var rim && rim != default ? rim : chosen[0]; n = p.FillHole(a, b); ClearFace(); }); Say(n == 1 ? "Closed the hole with one face." : $"Closed the hole with {n} faces."); }, false, "Close the hole this edge is on.");
        B(row, "Loop cut", () =>
        {
            var (a, b) = chosen.Find(e => p.Faces.Exists(f => f.Length == 4 && Corner(f, e.Item1, e.Item2) >= 0));
            int face = a == b ? -1 : p.Faces.FindIndex(f => f.Length == 4 && Corner(f, a, b) >= 0);
            if (face < 0) throw new InvalidOperationException("A loop cut needs a face with four sides next to the edge.");
            int n = 0; Attempt(() => { n = p.LoopCut(face, Corner(p.Faces[face], a, b)); ClearFace(); }); Say($"Cut across {n} faces.");
        }, false, "Cut a new loop across this edge.");
        B(row, "Remove edges", () => { int n = 0; Attempt(() => { n = p.DissolveEdges(chosen); if (n == 0) throw new InvalidOperationException("These edges can't be removed without breaking the surface."); ClearFace(); }); Say($"Removed {n} edges and kept the surface."); }, false, "Merge the faces on both sides.");
    }
    static int Corner(int[] f, int a, int b) => Enumerable.Range(0, f.Length).FirstOrDefault(k => (f[k], f[(k + 1) % f.Length]) == (a, b) || (f[k], f[(k + 1) % f.Length]) == (b, a), -1);

    // The points the chosen faces or edges use, with how strongly each one follows.
    Dictionary<int, float> ChosenPoints(Prop p) => p.SoftReach(
        pickEdges ? View.SelectedEdges.SelectMany(e => new[] { e.Item1, e.Item2 }) : ActiveFaceSelection(p).SelectMany(i => p.Faces[i]), LocalSoft(p));

    void MovePanel(Prop p, List<int> faces)
    {
        Section(Inspector, "Move, turn and resize");
        SoftSlider();
        var row = Row();
        foreach (var (letter, label) in new[] { ('n', "Outward"), ('x', "X"), ('y', "Y"), ('z', "Z") })
            B(row, label, () => { along = letter; Inspect(); }, along == letter);
        // The way to go as seen in the scene, and the same step in the object's own measure.
        M Back() => M.Invert(Stand(rig, p), out var back) ? back : throw new InvalidOperationException("This object is squashed flat. Give it a scale above 0 first.");
        V Way() => along switch
        {
            'x' => V.UnitX, 'y' => V.UnitY, 'z' => V.UnitZ,
            _ => V.Normalize(V.TransformNormal(p.SelectionNormal(faces), M.Transpose(Back())))
        };
        V Step(float distance) => V.TransformNormal(Way() * distance, Back());
        V Axle() => V.Normalize(V.TransformNormal(Way(), Back())) * (Back().GetDeterminant() < 0 ? -1 : 1);
        void Do(Func<Dictionary<int, float>, int> edit) => Attempt(() =>
        {
            if (edit(ChosenPoints(p)) == 0) throw new InvalidOperationException("Nothing moved. The sculpt mask may be covering these faces.");
        });
        Numeric("Distance", nudge, .001f, .5f, "mm", v => nudge = v);
        row = Row();
        B(row, "Move −", () => Do(s => p.MovePoints(s, Step(-nudge)))); B(row, "Move +", () => Do(s => p.MovePoints(s, Step(nudge))));
        Numeric("Angle", turnBy, 1, 90, "°", v => turnBy = v);
        row = Row();
        B(row, "Turn −", () => Do(s => p.TurnPoints(s, Axle(), -turnBy, p.SelectionCentre(faces)))); B(row, "Turn +", () => Do(s => p.TurnPoints(s, Axle(), turnBy, p.SelectionCentre(faces))));
        B(row, "Smaller", () => Do(s => p.ScalePoints(s, new V(.9f), p.SelectionCentre(faces)))); B(row, "Larger", () => Do(s => p.ScalePoints(s, new V(1 / .9f), p.SelectionCentre(faces))));
        Section(Inspector, "Split and connect");
        row = Row();
        if (faces.Count < p.Faces.Count) B(row, "Separate", () =>
        {
            string name = "";
            Attempt(() => { var part = scene.Separate(rig, p, faces); selected = part.Id; name = part.Name; ClearFace(); });
            Say($"\"{name}\" is now an object of its own.");
        }, false, "Make these faces an object of their own.");
        B(row, "Bridge", () => { int n = 0; Attempt(() => { n = p.BridgeFaces(faces); ClearFace(); }); Say($"Connected the two parts with {n} faces."); }, false, "Connect two separate groups of faces with a tunnel or a tube.");
    }

    void ObjectTools(Prop p)
    {
        Section(Inspector, "Mesh check");
        var row = Row();
        B(row, "Check", () => Say(p.Look().Say()), false, "Look for loose points, holes and faces that are inside out.");
        B(row, "Clean up", () =>
        {
            string before = Snapshot(); var report = p.CleanUp();
            if (scene.Pack() != before) { Note(before); ClearFace(); Refresh(); }
            Say(report.Say());
        }, false, "Merge doubled points, remove broken faces and turn all faces outward.");
        Section(Inspector, "Simplify");
        Numeric("Keep", keepShare, .02f, 1, "%", v => keepShare = v);
        B(Inspector, "Simplify", () => InBlender("Simplifying", (blender, folder) => BlenderMesh.PlanSimplify(p, keepShare, blender, folder)), false, "Fewer faces with the same shape. Uses Blender.");

        var others = scene.Props.Where(x => x != p && !Blocked(x)).ToList();
        if (others.Count > 0)
        {
            Section(Inspector, "Combine with another object");
            string Label(Prop x) => $"{scene.Props.IndexOf(x) + 1}  ·  {x.Name}";
            var other = others.Find(x => x.Id == cutWith) ?? others[0];
            Choose(others.Select(Label), Label(other), v => { cutWith = others.Find(x => Label(x) == v)!.Id; Inspect(); });
            row = Row();
            void Cut(CutKind kind) => InBlender("Cutting", (blender, folder) => BlenderMesh.PlanCut(scene, rig, p, other, kind, blender, folder), other);
            B(row, "Cut away", () => Cut(CutKind.Subtract), true, "Take the other object's shape out of this one. Uses Blender.");
            B(row, "Fuse", () => Cut(CutKind.Union), false, "Make one closed surface of both. Uses Blender.");
            B(row, "Keep overlap", () => Cut(CutKind.Intersect), false, "Keep only the part inside both. Uses Blender.");
            B(row, "Join", () =>
            {
                bool carries = scene.ChildrenOf(other).Count > 0; string shading = Session.Shading(p, other);
                if (carries && !Settle()) return;
                Attempt(() => { scene.Join(rig, p, other); ClearFace(); });
                if (carries) copied = null;
                Say($"\"{other.Name}\" is now part of \"{p.Name}\"." + shading);
            }, false, "Put both in one object without changing their surfaces.");
            Hint("The other object is used up. Duplicate it first to keep a copy. Ctrl+Z brings it back.");
        }
        if (p.Skin != null) return;
        Section(Inspector, "Repeat");
        Numeric("Copies", repeats, 1, 24, "", v => repeats = (int)v);
        Numeric("Distance", repeatStep, .01f, 3, "mm", v => repeatStep = v);
        row = Row();
        foreach (var (axis, label) in new[] { (V.UnitX, "Along X"), (V.UnitY, "Along Y"), (V.UnitZ, "Along Z") })
            B(row, label, () => Attempt(() => { scene.Repeat(p, repeats, axis * repeatStep); }));
        B(row, "In a ring", () => Attempt(() =>
        {
            V middle = V.Transform((p.Points.Aggregate(V.Min) + p.Points.Aggregate(V.Max)) / 2, scene.Local(p.Id, default));
            if (new Vector2(middle.X, middle.Z).Length() < .001f) throw new InvalidOperationException("The object stands in the middle of the ring, so every copy would land on top of it. Move it away from the middle first.");
            scene.Repeat(p, repeats, default, 360f / (repeats + 1), V.UnitY);
        }), false, "Spread the copies evenly in a circle around the middle of the scene, or around what this object is attached to.");
    }

    // Blender takes a few seconds. The window waits with the scene untouched, but keeps drawing.
    async void InBlender(string doing, Func<string, string, (string Say, Action Apply)> work, Prop? used = null)
    {
        if (working) return;
        try
        {
            bool carries = used != null && scene.ChildrenOf(used).Count > 0;
            if (carries && !Settle()) return;
            string blender = BlenderBridge.Find() ?? throw new InvalidOperationException(BlenderBridge.Missing.Replace("props can't be built yet", "this tool can't run yet"));
            var moves = used == null ? null : scene.PlanDelete(rig, used, "used up");
            string before = Snapshot();
            working = true; IsEnabled = false; Say(doing + " in Blender…");
            (string Say, Action Apply) done;
            try { done = await Task.Run(() => work(blender, AppContext.BaseDirectory)); }
            finally { working = false; IsEnabled = true; }
            done.Apply();
            if (used != null) scene.Delete(used, moves!);
            if (carries) copied = null;
            Note(before); ClearFace(); Refresh(); Say(done.Say);
        }
        catch (Exception e) { if (IsLoaded) { Say("Nothing was changed."); MessageBox.Show(this, e.Message, "aRigStudio", MessageBoxButton.OK, MessageBoxImage.Warning); } }
    }
}
