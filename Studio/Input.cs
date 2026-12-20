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
            && Current is { } sculpt && View.Pick(start).id == selected)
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
    // Rotate around the joint in its parent's coordinate system. A hand or foot also
    // drives the upper limb, so a drag can fold the elbow or knee without stretching.
    void DragJoint(string name, V target)
    {
        var end = rig.Bones.First(j => j.Name == name);
        if (end.Parent == "")
        {
            var t = target - end.Offset;
            for (int i = 0; i < 3; i++) scene.Values["t/" + name + "/" + "xyz"[i]] = t[i];
            return;
        }
        var middle = rig.Bones.First(j => j.Name == end.Parent);
        if ((name.EndsWith("Hand") || name.EndsWith("Foot")) && middle.Parent != "")
        {
            var upper = rig.Bones.First(j => j.Name == middle.Parent);
            V a = rig.World[upper.Name].Translation, b = rig.World[middle.Name].Translation, c = rig.World[name].Translation;
            float l = V.Distance(a, b), r = V.Distance(b, c);
            if (V.DistanceSquared(a, target) < 1e-8f || Math.Min(l, r) < .0001f) return;
            V axis = V.Normalize(target - a);
            float d = Math.Clamp(V.Distance(a, target), Math.Abs(l - r) + .00001f, l + r);
            float x = (l * l - r * r + d * d) / (2 * d);
            V bend = b - a - axis * V.Dot(b - a, axis);
            if (bend.LengthSquared() < .000001f)
            {
                V pole = name.EndsWith("Foot") ? V.UnitZ : -V.UnitY;
                bend = pole - axis * V.Dot(pole, axis);
                if (bend.LengthSquared() < .000001f) bend = V.Cross(axis, V.UnitX);
            }
            V elbow = a + x * axis + V.Normalize(bend) * MathF.Sqrt(MathF.Max(0, l * l - x * x));
            Aim(upper, b, elbow);
            rig.Update(scene);
            target = a + d * axis;
        }
        Aim(middle, rig.World[name].Translation, target);
    }
    void Aim(Joint pivot, V from, V to)
    {
        V center = rig.World[pivot.Name].Translation;
        if (!M.Invert(rig.Parent(pivot.Parent), out var inverse)) return;
        V a = V.TransformNormal(from - center, inverse), b = V.TransformNormal(to - center, inverse);
        if (Math.Min(a.LengthSquared(), b.LengthSquared()) < 1e-10f) return;
        a = V.Normalize(a); b = V.Normalize(b);
        var turn = new Quaternion(V.Cross(a, b), 1 + V.Dot(a, b));
        if (turn.LengthSquared() < 1e-9f) return;
        var m = M.CreateFromQuaternion(Quaternion.Normalize(turn * scene.Rotation(pivot.Name)));
        float pitch = MathF.Asin(Math.Clamp(-m.M32, -1, 1));
        float yaw = MathF.Atan2(m.M31, m.M33), roll = MathF.Atan2(m.M12, m.M22);
        if (Math.Abs(m.M32) > .999999f) { yaw = MathF.Atan2(-m.M13, m.M11); roll = 0; }
        var angles = new V(pitch, yaw, roll) * (180 / MathF.PI);
        for (int i = 0; i < 3; i++) scene.Values["r/" + pivot.Name + "/" + "xyz"[i]] = angles[i];
    }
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
