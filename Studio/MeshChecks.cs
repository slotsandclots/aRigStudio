namespace Studio;

public partial class Editor
{
    // The mesh tools in the Model panel, worked by pressing their buttons.
    void CheckMeshTools(Action<string> capture, Action<bool, string> require)
    {
        LoadScene(new() { Model = "Empty" }, null);
        IEnumerable<Button> Buttons(DependencyObject from) => LogicalTreeHelper.GetChildren(from).OfType<DependencyObject>()
            .SelectMany(c => c is Button b ? [b] : Buttons(c));
        void Press(string label)
        {
            var button = Buttons(Inspector).FirstOrDefault(b => b.Content as string == label);
            require(button != null, "No button called " + label);
            button!.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        }
        void Pick(params int[] faces) { ClearFace(); View.Face = faces[0]; View.SelectedFaces.UnionWith(faces); Refresh(); }
        Add(Prop.Primitive("Cube")); Fit(); Camera(-.5f, .4f); capture("mesh-faces-empty");
        var cube = Current!;

        Press("Select edges"); Press("Sharp edges");
        require(View.SelectedEdges.Count == 12, "Sharp edges of a cube");
        capture("mesh-edges");
        var middle = View.Project((rig.Posed[cube.Id][4] + rig.Posed[cube.Id][5]) * .5f);
        require(View.PickEdge(new(middle.X, middle.Y), cube, 1) == (4, 5), "Clicking an edge chose another one");
        bevelWidth = .03f; bevelSteps = 3; Press("Bevel edges");
        require(cube.Faces.Count > 26 && cube.Look().Holes == 0 && View.SelectedEdges.Count == 0, "Bevel");
        capture("mesh-bevel");
        History(undo, redo); require(Current!.Faces.Count == 6, "Undo bevel");

        cube = Current!; Press("Select faces"); Pick(1); along = 'n'; nudge = .1f; softReach = 0; Press("Move +");
        require(Math.Abs(Current!.Points.Max(v => v.Y) - .28f) < 1e-4f, "Move a face outward");
        capture("mesh-faces");
        int steps = undo.Count;
        try { Attempt(() => Current!.BridgeFaces([1])); require(false, "One face was bridged"); } catch (InvalidOperationException) { }
        require(undo.Count == steps, "A refused change left an undo step");
        Pick(1); Press("Separate");
        require(scene.Props.Count == 2 && Current!.Faces.Count == 1, "Separate");
        selected = scene.Props[0].Id; ClearFace(); Refresh(); Press("Join");
        require(scene.Props.Count == 1 && Current!.Faces.Count == 6, "Join");
        Press("Clean up"); require(Current!.Points.Count == 8 && Current.Look().Holes == 0, "Clean up after joining");
        repeats = 3; Press("In a ring"); require(scene.Props.Count == 4, "Repeat");
        History(undo, redo); require(scene.Props.Count == 1, "Undo repeat");
        pickEdges = false; LoadScene(new() { Model = "Empty" }, null);
    }
}
