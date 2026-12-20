namespace Studio;

public partial class Editor
{
    Point start, last;
    bool moved, edit, whole, reshape;
    string draggedJoint = "";
    void StartDrag(object sender, MouseButtonEventArgs e)
    {
        Stop(); Keyboard.ClearFocus(); View.CaptureMouse();
        start = last = e.GetPosition(View); moved = false;
        whole = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        edit = false; draggedJoint = "";
        if (mode == "Sculpt" && !EditingPortrait && e.ChangedButton == MouseButton.Left && !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)
            && Current is { } sculpt && View.Pick(start) is { face: >= 0 } hit && hit.id == selected)
        {
            BeginStroke(sculpt, start, View.Pick(start).face, whole ? "Smooth" : tool, Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
            return;
        }
        if (mode == "Rig" && e.ChangedButton == MouseButton.Left)
            draggedJoint = View.PickJoint(start);
        if (e.ChangedButton == MouseButton.Left && mode == "Model" && Current != null)
        {
            View.Vertex = View.PickVertex(start);
            var pick = View.Pick(start);
            edit = whole ? Current.Skin == null : reshape && (View.Vertex >= 0 || (pick.id == selected && pick.face == View.Face));
        }
    }
    void MoveDrag(object sender, MouseEventArgs e)
    {
        if (mode == "Sculpt" && !EditingPortrait) { View.Hover = e.GetPosition(View); View.InvalidateVisual(); }
        if (!View.IsMouseCaptured) return;
        Point pt = e.GetPosition(View);
        if (!moved && (pt - start).Length < 3) return;
        float dx = (float)(pt.X - last.X), dy = (float)(pt.Y - last.Y);
        var previous = last; last = pt;
        if (stroke is { } st)
        {
            if (e.LeftButton == MouseButtonState.Pressed) ContinueStroke(st, previous, pt);
            moved = true; return;
        }
        if (e.RightButton == MouseButtonState.Pressed || e.MiddleButton == MouseButtonState.Pressed)
            View.Center -= View.Unproject(dx, dy);
        else if (draggedJoint != "")
        {
            if (!moved) { Remember(); bone = draggedJoint; }
            var q = View.Project(rig.World[bone].Translation);
            DragJoint(bone, rig.World[bone].Translation + View.Unproject((float)pt.X - q.X, (float)pt.Y - q.Y));
            Edited(); moved = true; return;
        }
        else if (edit && Current is { } p)
        {
            if (!moved) Remember();
            V delta = View.Unproject(dx, dy);
            if (M.Invert(whole ? rig.Parent(p.Parent) : rig.World[p.Id], out var inv))
            {
                if (whole)
                {
                    delta = V.TransformNormal(delta, inv);
                    for (int i = 0; i < 3; i++)
                    {
                        string k = "t/" + p.Id + "/" + "xyz"[i];
                        scene.Values[k] = scene.Get(k) + delta[i];
                    }
                }
                else if (View.Face >= 0)
                {
                    foreach (var j in p.Faces[View.Face])
                        if (View.Vertex < 0 || View.Vertex == j)
                        {
                            if (TryMovePoint(rig.ForPoint(p, j), p.Points[j], delta, out var next)) p.Points[j] = next;
                            else Say("This joint angle prevents a safe edit. Try a straighter pose.");
                        }
                }
            }
            Edited(whole); moved = true; return;
        }
        else
        {
            View.Spin += dx * .009f; View.Tilt = Math.Clamp(View.Tilt + dy * .009f, -1.56f, 1.56f);
        }
        moved = true; Draw();
    }
    static bool TryMovePoint(M m, V point, V delta, out V result)
    {
        result = point;
        if (!M.Invert(m, out var inverse)) return false;
        var change = V.TransformNormal(delta, inverse);
        if (!(change.LengthSquared() <= delta.LengthSquared() * 40000 && (point + change).Length() < 1e5f)) return false;
        result += change;
        return true;
    }
    void EndDrag(object sender, MouseButtonEventArgs e)
    {
        if (stroke != null) { stroke = null; View.ReleaseMouseCapture(); Inspect(); return; }
        View.ReleaseMouseCapture();
        if (moved) { if (edit || draggedJoint != "") Inspect(); return; }
        if (e.ChangedButton != MouseButton.Left) return;
        if (Previewing) return;
        if (mode == "Sculpt")
        {
            var target = View.Pick(start);
            if (target.face >= 0) { selected = target.id; Refresh(); }
            return;
        }
        if (mode == "Rig")
        {
            string j = View.PickJoint(start);
            if (j != "") { bone = j; Refresh(); }
            return;
        }
        if (mode == "Model" && View.Vertex >= 0) { Refresh(); return; }
        var item = View.Pick(start); ClearFace();
        if (item.id == "") { Refresh(); return; }
        if (item.face >= 0 && mode == "Model")
        {
            selected = item.id; View.Face = item.face; Switch("Model");
        }
        else if (mode == "Materials") { material = item.id; Refresh(); }
        else Say("Choose Materials to tint a surface or Model to edit a mesh.");
    }
    // The reach itself lives in Batch.cs so the no-mouse mode poses limbs the same way.
    void DragJoint(string name, V target) => Posing.Reach(scene, rig, name, target);
    void Shortcuts(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox) return;
        if (Mouse.Captured != null) { e.Handled = true; return; }
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        Action? action = (ctrl, e.Key) switch
        {
            (true, Key.S) => () => Save(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)),
            (true, Key.O) => Open,
            (true, Key.N) => () => New("Empty"),
            (true, Key.Z) => () => History(undo, redo),
            (true, Key.Y) => () => History(redo, undo),
            (true, Key.E) => ExportFile,
            (false, Key.Space) => Play,
            (false, Key.I) => Insert,
            (false, Key.F) => Fit,
            (false, Key.Left) => () => Go(frame - 1),
            (false, Key.Right) => () => Go(frame + 1),
            (false, Key.Escape) => () => { Stop(); ClearFace(); Refresh(); }
            ,
            _ => null
        };
        if (action != null) { e.Handled = true; Safe(action); }
    }
}
