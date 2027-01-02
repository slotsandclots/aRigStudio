namespace Studio;

public partial class Editor
{
    Point start, last;
    bool moved, edit, whole, reshape, paintingWeights, paintingTexture;
    string draggedJoint = "";
    // Which points a drag moves and how strongly, fixed when the drag starts.
    Dictionary<int, float>? dragShares;
    bool weightPainting, texturePainting;
    string weightPaintMode = "Add", texturePaintMode = "Brush";
    float weightPaintStrength = 0.45f, weightPaintTarget = 1.0f, texturePaintStrength = 0.80f;

    List<int> ActiveFaceSelection(Prop p)
    {
        var list = new HashSet<int>();
        if (View.Face >= 0 && View.Face < p.Faces.Count) list.Add(View.Face);
        foreach (int fi in View.SelectedFaces)
            if (fi >= 0 && fi < p.Faces.Count) list.Add(fi);
        return list.OrderBy(i => i).ToList();
    }

    void PaintWeightAt(Prop p, Point pt)
    {
        if (p.Skin == null || string.IsNullOrEmpty(bone)) return;
        var hit = View.Pick(pt);
        if (hit.id != p.Id || hit.face < 0) return;
        V center = View.SurfaceAt(pt);
        float radius = size / View.Unit;
        string modeNow = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? "Smooth"
            : Keyboard.Modifiers.HasFlag(ModifierKeys.Control) ? "Subtract" : weightPaintMode;
        int n = WeightPaint.PaintDab(p, bone, center, radius, weightPaintStrength, weightPaintTarget, modeNow, symmetry, rig.Posed[p.Id]);
        if (n > 0) Draw(true);
    }

    void PaintTextureAt(Prop p, Point pt)
    {
        var hit = View.Pick(pt);
        if (hit.id != p.Id || hit.face < 0) return;
        V center = View.SurfaceAt(pt);
        float radius = size / View.Unit;
        string hex = scene.Colors.GetValueOrDefault(p.Id, "94B8EB");
        int rgb = Convert.ToInt32(hex, 16);
        if (texturePaintMode == "Eyedropper")
        {
            int sampled = TexturePaint.SampleColorAt(p, center, rig.Posed[p.Id]);
            scene.Colors[p.Id] = sampled.ToString("X6");
            texturePaintMode = "Brush";
            Refresh();
            Say($"Sampled color #{sampled:X6}.");
            return;
        }
        string modeNow = Keyboard.Modifiers.HasFlag(ModifierKeys.Control) ? "Erase" : texturePaintMode;
        int n = TexturePaint.PaintDab(p, center, radius, rgb, texturePaintStrength, modeNow, symmetry, rig.Posed[p.Id]);
        if (n > 0) Draw(false);
    }

    void StartDrag(object sender, MouseButtonEventArgs e)
    {
        // A second button does not interrupt a stroke.
        if (toolStroke) return;
        Stop(); Keyboard.ClearFocus(); View.CaptureMouse();
        start = last = e.GetPosition(View); moved = false;
        if (BeginToolStroke(start, e)) return;
        whole = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        edit = false; paintingWeights = false; paintingTexture = false; draggedJoint = "";
        if (mode == "Materials" && texturePainting && e.ChangedButton == MouseButton.Left && !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)
            && scene.Props.FirstOrDefault(p => p.Id == material) is { } tp && !Blocked(tp) && View.Pick(start) is { face: >= 0 } tpHit && tpHit.id == tp.Id)
        {
            Remember();
            paintingTexture = true;
            PaintTextureAt(tp, start);
            return;
        }
        if (mode == "Sculpt" && !EditingPortrait && e.ChangedButton == MouseButton.Left && !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)
            && Current is { } sculpt && !Blocked(sculpt) && View.Pick(start) is { face: >= 0 } hit && hit.id == selected)
        {
            BeginStroke(sculpt, start, hit.face, whole && tool != "Mask" ? "Smooth" : tool, Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
            return;
        }
        if (mode == "Rig" && weightPainting && e.ChangedButton == MouseButton.Left && !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)
            && Current is { Skin: not null } wp && !Blocked(wp) && View.Pick(start) is { face: >= 0 } wpHit && wpHit.id == wp.Id)
        {
            Remember();
            paintingWeights = true;
            PaintWeightAt(wp, start);
            return;
        }
        if (mode == "Rig" && e.ChangedButton == MouseButton.Left)
            draggedJoint = View.PickJoint(start);
        if (e.ChangedButton == MouseButton.Left && mode == "Model" && Current != null && !Blocked(Current))
        {
            View.Vertex = View.PickVertex(start);
            var pick = View.Pick(pickEdges ? View.Near(start) : start);
            bool overSel = pick.id == selected && (pickEdges ? View.PickEdge(start, Current, pick.face) is { } under && View.SelectedEdges.Contains(under)
                : pick.face == View.Face || View.SelectedFaces.Contains(pick.face));
            edit = whole ? Current.Skin == null : reshape && (View.Vertex >= 0 || overSel);
        }
    }
    void MoveDrag(object sender, MouseEventArgs e)
    {
        if ((mode == "Sculpt" && !EditingPortrait) || (mode == "Rig" && weightPainting) || (mode == "Materials" && texturePainting)) { View.Hover = e.GetPosition(View); View.InvalidateVisual(); }
        if (viewTool != null) { View.Hover = e.GetPosition(View); View.InvalidateVisual(); }
        if (!View.IsMouseCaptured) return;
        if (toolStroke) { MoveToolStroke(last = e.GetPosition(View), e); return; }
        Point pt = e.GetPosition(View);
        if (!moved && (pt - start).Length < 3) return;
        float dx = (float)(pt.X - last.X), dy = (float)(pt.Y - last.Y);
        var previous = last; last = pt;
        if (paintingTexture && scene.Props.FirstOrDefault(p => p.Id == material) is { } tp)
        {
            if (e.LeftButton == MouseButtonState.Pressed) PaintTextureAt(tp, pt);
            moved = true; return;
        }
        if (paintingWeights && Current is { Skin: not null } wp)
        {
            if (e.LeftButton == MouseButtonState.Pressed) PaintWeightAt(wp, pt);
            moved = true; return;
        }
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
            if (!moved)
            {
                dragShares = whole ? null : View.Vertex >= 0 ? p.SoftReach([View.Vertex], LocalSoft(p)) : ChosenPoints(p);
                if (dragShares?.Count == 0) { edit = false; moved = true; Say("The sculpt mask covers this, so it stays in place. Clear the mask in Sculpt."); View.ReleaseMouseCapture(); return; }
                Remember();
            }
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
                else if (dragShares != null)
                {
                    foreach (var (j, share) in dragShares)
                    {
                        if (TryMovePoint(rig.ForPoint(p, j), p.Points[j], delta * share, out var next)) p.ApplyVertexDelta(j, next - p.Points[j]);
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
    // A locked object lets clicks through to nothing, so it cannot be picked up by accident.
    bool SayLocked(Point pt)
    {
        if (scene.Props.Find(p => p.Id == View.Pick(pt).id) is not { } p || scene.WhyLocked(p) is not { } why) return false;
        Say(why + " Unlock it in the scene list to select it here.");
        return true;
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
        if (toolStroke) { if (e.ChangedButton == MouseButton.Left) EndToolStroke(e.GetPosition(View)); return; }
        if (paintingTexture) { paintingTexture = false; View.ReleaseMouseCapture(); Inspect(); return; }
        if (paintingWeights) { paintingWeights = false; View.ReleaseMouseCapture(); Inspect(); return; }
        if (stroke != null) { stroke = null; View.ReleaseMouseCapture(); Inspect(); return; }
        View.ReleaseMouseCapture();
        if (moved) { if (edit || draggedJoint != "") Inspect(); return; }
        if (e.ChangedButton != MouseButton.Left) return;
        if (Previewing) return;
        if (mode == "Sculpt")
        {
            if (SayLocked(start)) return;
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
        var spot = mode == "Model" && pickEdges ? View.Near(start) : start;
        if (SayLocked(spot)) return;
        var item = View.Pick(spot);
        bool ctrlSel = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        bool altLoop = Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
        if (item.face >= 0 && mode == "Model" && pickEdges && scene.Props.Find(p => p.Id == item.id) is { } edged)
        {
            if (item.id != selected || !ctrlSel) ClearFace();
            selected = item.id;
            if (View.PickEdge(start, edged, item.face) is { } edge)
            {
                var picked = altLoop ? edged.EdgeLoop(edge.Item1, edge.Item2) : [edge];
                if (ctrlSel && View.SelectedEdges.Contains(edge)) View.SelectedEdges.ExceptWith(picked); else View.SelectedEdges.UnionWith(picked);
            }
            Switch("Model");
            return;
        }
        if (item.face >= 0 && mode == "Model")
        {
            if (item.id != selected || (!ctrlSel && !altLoop)) ClearFace();
            selected = item.id;
            if (altLoop && Current is { } loopProp)
            {
                View.Face = item.face;
                View.SelectedFaces.UnionWith(loopProp.SelectFaceLoop(item.face));
            }
            else if (ctrlSel)
            {
                if (View.Face >= 0) View.SelectedFaces.Add(View.Face);
                if (!View.SelectedFaces.Add(item.face)) View.SelectedFaces.Remove(item.face);
                View.Face = View.SelectedFaces.Contains(item.face) ? item.face : View.SelectedFaces.FirstOrDefault(-1);
            }
            else
            {
                View.Face = item.face;
                View.SelectedFaces.Add(item.face);
            }
            Switch("Model");
            return;
        }
        // A click beside the object while adding edges is a miss, not a wish to start over.
        if (mode == "Model" && pickEdges && ctrlSel) return;
        ClearFace();
        if (item.id == "") { if (!pendingPortrait) Refresh(); return; }
        if (mode == "Materials") { material = item.id; Refresh(); }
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
            (false, Key.Escape) => () => { if (NeedsPortraitDecision()) return; Stop(); ClearFace(); Refresh(); }
            ,
            _ => null
        };
        if (action != null) { e.Handled = true; Safe(action); }
    }
}
