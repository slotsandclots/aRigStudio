namespace Studio;

public partial class Editor
{
    Figure design = new();
    Figure? previewDesign;
    readonly Scene previewScene = new() { Model = "Empty" };
    readonly Rig previewRig = new("Empty");
    bool Previewing => mode == "Sculpt" && !HasCharacter && scene.Props.Count == 0;
    readonly DispatcherTimer previewTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    void UpdatePreview()
    {
        previewTimer.Stop();
        if (!Previewing) return;
        if (previewDesign != design)
        {
            var draft = design.Create();
            previewScene.Props = [draft]; previewScene.Colors = new() { { draft.Id, "F7CDBB" } };
            previewRig.Update(previewScene); previewDesign = design;
            View.Center = new(0, design.Height / 2, 0);
            View.Zoom = 1.55f / Math.Max(design.Height, (design.Span + .67f) * 2 * design.Scale);
        }
        View.Sculpting = false;
        View.Render(previewScene, previewRig);
    }
    string tool = "Clay";
    bool symmetry = true;
    float size = 48, power = .38f;
    Stroke? stroke;
    double strokeTravel;
    sealed record Stroke(Prop Mesh, List<int>[] Links, V Center, int Face, string Brush, bool Inverted, V[] Initial);
    void Setting(string label, float current, float min, float max, Action<float> set, string format = "0%")
    {
        var row = new DockPanel { Margin = new(1, 6, 1, 0) };
        var number = Text(row, current.ToString(format), Mint); DockPanel.SetDock(number, Dock.Right); Text(row, label);
        Inspector.Children.Add(row);
        var s = new Slider { Minimum = min, Maximum = max, Value = current, IsMoveToPointEnabled = true, Margin = new(3, 1, 3, 3) };
        s.ValueChanged += (_, _) =>
        {
            number.Text = s.Value.ToString(format); set((float)s.Value);
            if (Previewing) { previewTimer.Stop(); previewTimer.Start(); }
        };
        Inspector.Children.Add(s);
    }
    void StartFigure()
    {
        if (!Leave()) return;
        LoadScene(new() { Model = "Empty" }, null);
        Switch("Sculpt");
    }
    void AddClay(Prop mesh)
    {
        Remember(); scene.Props.Add(mesh); scene.Colors[mesh.Id] = "F7CDBB";
        selected = mesh.Id; ClearFace(); Switch("Sculpt"); View.Spin = -.16f; View.Tilt = .04f; Fit();
        Say("Drag to sculpt. Hold Shift to smooth or Ctrl to reverse a stroke.");
    }
    bool bodyDetails;
    void NewClay()
    {
        Section(Inspector, "Starting proportions");
        void Template(Figure plan) { design = plan; Inspect(); UpdatePreview(); }
        var presets = Row();
        B(presets, "Classic", () => Template(new()));
        B(presets, "Iris", () => Template(Figure.Iris));
        B(presets, "Dancer", () => Template(new(1.76f, .89f, .9f, .92f, 1.12f) { Waist = .91f, Hips = 1.12f, Chest = 1.06f, Arms = .89f, Thighs = 1.09f }));
        B(presets, "Fighter", () => Template(new(1.87f, .88f, 1.03f, 1.16f, 1.04f) { Chest = 1.14f, Arms = 1.18f, Thighs = 1.14f, Hips = .94f }));
        var tabs = Row();
        B(tabs, "Frame", () => { bodyDetails = false; Inspect(); }, !bodyDetails);
        B(tabs, "Body shape", () => { bodyDetails = true; Inspect(); }, bodyDetails);
        if (bodyDetails)
        {
            Setting("Chest", design.Chest, .8f, 1.2f, v => design = design with { Chest = v });
            Setting("Bust depth", design.BustDepth, 0, 2, v => design = design with { BustDepth = v });
            Setting("Waist", design.Waist, .8f, 1.2f, v => design = design with { Waist = v });
            Setting("Hips", design.Hips, .8f, 1.2f, v => design = design with { Hips = v });
            Setting("Seat depth", design.SeatDepth, 0, 2, v => design = design with { SeatDepth = v });
            Setting("Thighs", design.Thighs, .8f, 1.2f, v => design = design with { Thighs = v });
            Setting("Calves", design.Calves, .8f, 1.2f, v => design = design with { Calves = v });
            Setting("Arms", design.Arms, .8f, 1.2f, v => design = design with { Arms = v });
        }
        else
        {
            Setting("Height", design.Height, 1.25f, 2.15f, v => design = design with { Height = v }, "0.00 m");
            Setting("Head size", design.Head, .82f, 1.4f, v => design = design with { Head = v });
            Setting("Build", design.Build, .79f, 1.18f, v => design = design with { Build = v });
            Setting("Shoulder span", design.Shoulders, .86f, 1.23f, v => design = design with { Shoulders = v });
            Setting("Leg length", design.Legs, .78f, 1.18f, v => design = design with { Legs = v });
        }
        B(Inspector, "Build figure", () => AddClay(design.Create()), true);
        Hint("Set proportions before building. Then use Edit face or sculpt by hand.");
        Section(Inspector, "Other starting shapes");
        var row = Row();
        B(row, "Head study", () => AddClay(design.Create(true)));
        B(row, "Clay ball", () => { var p = Prop.Primitive("Sphere"); p.Subdivide(); p.Subdivide(); AddClay(p); });
    }
    void RigFigure()
    {
        if (Current is not { Blueprint: { } plan, Skin: null } p || scene.Joints.Count > 0 || rig.Base.Count > 0) return;
        if (p.Parent != "" || scene.Scale(p.Id) != V.One || scene.Move(p.Id) != V.Zero || scene.Rotation(p.Id) != Quaternion.Identity ||
           scene.Keys.Values.Any(k => k.Keys.Any(n => n.Contains(p.Id))))
        {
            Say("Reset the figure's position, rotation and scale before adding its skeleton."); return;
        }
        Remember();
        scene.Joints = plan.Skeleton(); rig.Update(scene);
        p.Skin = plan.Bind(p, rig);
        bone = "head"; Switch("Rig"); Say("Drag a wrist or ankle. Sculpt returns this figure to its resting pose for editing.");
    }
    void SculptPanel()
    {
        if (Current is not { } p)
        {
            if (!HasCharacter) NewClay();
            else
            {
                Section(Inspector, "New sculpture"); Hint("The built-in models use their own character controls. Start a new figure, or add a mesh in Model.");
                B(Inspector, "Create from scratch", StartFigure, true);
            }
            return;
        }
        if (EditingPortrait) { PortraitPanel(p); return; }
        if (p.Portrait != null || p.Blueprint != null)
        {
            var features = Row();
            B(features, "Edit face", () => OpenPortrait(p), true);
            B(features, "Style hair", () => OpenPortrait(p, "Hair"), true);
        }
        Section(Inspector, p.Name + "   /   " + p.Points.Count.ToString("N0") + " points");
        if (p.Skin != null) Hint("Rest pose • Sculpting changes the mesh for every frame. Rig shows the animated pose.");
        var row = Row();
        foreach (string label in SculptEngine.Brushes)
            B(row, label, () => { tool = label; Inspect(); }, tool == label);
        Hint(tool switch
        {
            "Clay" => "Build volume smoothly along the brush plane.",
            "Inflate" => "Expand volume outward along surface normals — great for organic curves and limbs.",
            "Carve" => "Press a groove into the surface.",
            "Crease" => "Pinch and carve a crisp anatomical fold or clothing wrinkle.",
            "Grab" => "Pull a patch in the direction you drag.",
            "Smooth" => "Soften bumps and sharp transitions.",
            "Pinch" => "Draw nearby points into a ridge.",
            "Mask" => "Paint dark mask to lock areas from sculpting. Ctrl erases, Shift blurs.",
            _ => "Level a patch against the surface plane."
        });
        Setting("Brush radius", size, 6, 180, v => { size = v; View.Radius = v; View.InvalidateVisual(); }, "0 px");
        Setting("Strength", power, .02f, 1, v => power = v);
        B(Inspector, symmetry ? "Mirror X   •   On" : "Mirror X   •   Off", () => { symmetry = !symmetry; Refresh(); }, symmetry);
        Hint("Shift smooths. Ctrl reverses brushes. Alt + drag or drag empty space to orbit.");

        Section(Inspector, "Mask & local detail");
        var maskRow = Row();
        B(maskRow, "Clear mask", () => Change(() => { p.ClearMask(); }));
        B(maskRow, "Invert", () => Change(() => { p.InvertMask(); }));
        B(maskRow, "Blur", () => Change(() => { p.BlurMask(2); }));
        B(maskRow, "Grow", () => Change(() => { p.GrowMask(false); }));
        B(maskRow, "Subdivide unmasked", () => Change(() => { p.SubdivideUnmasked(); ClearFace(); }));

        Section(Inspector, "Shape keys (morph targets)");
        var skHeadRow = Row();
        B(skHeadRow, "Basis", () => { p.ActiveShapeKey = null; Refresh(); }, string.IsNullOrEmpty(p.ActiveShapeKey));
        foreach (string sk in p.ShapeKeyNames())
        {
            string key = sk;
            B(skHeadRow, key, () => { p.ActiveShapeKey = key; scene.Values[Prop.ShapeKeyParam(p.Id, key)] = 1f; Refresh(); },
                string.Equals(p.ActiveShapeKey, key, StringComparison.Ordinal));
        }
        Field("NewShapeKey", name => Change(() =>
        {
            p.AddShapeKey(name);
            p.ActiveShapeKey = name.Trim();
            scene.Values[Prop.ShapeKeyParam(p.Id, name.Trim())] = 1f;
            Say($"Created shape key \"{name.Trim()}\". Sculpt strokes now edit this morph target.");
        }));
        foreach (string sk in p.ShapeKeyNames())
        {
            string key = sk;
            Slide(key, Prop.ShapeKeyParam(p.Id, key), 0f, 1f, 0f);
            var skActions = Row();
            B(skActions, $"Reset {key}", () => Change(() => { p.ResetShapeKey(key); }));
            B(skActions, $"Delete {key}", () => Change(() => { p.RemoveShapeKey(key); scene.Values.Remove(Prop.ShapeKeyParam(p.Id, key)); }));
        }
        Hint(string.IsNullOrEmpty(p.ActiveShapeKey)
            ? "Editing Basis mesh. Add or pick a shape key to sculpt non-destructive morph targets exported to GLB."
            : $"Sculpting shape key \"{p.ActiveShapeKey}\" (Basis is locked). Switch back to Basis anytime.");

        Section(Inspector, "Surface & Voxel Remesh");
        row = Row();
        B(row, "Subdivide", () => Change(() => { p.Subdivide(); ClearFace(); }));
        B(row, "Remesh 30mm", () => { if (ConfirmPaintClear(p, "Voxel remesh")) Change(() => { p.VoxelRemesh(0.030f); ClearFace(); Say($"Voxel remeshed ({p.Points.Count:N0} pts, {p.Faces.Count:N0} quads)."); }); });
        B(row, "Remesh 18mm", () => { if (ConfirmPaintClear(p, "Voxel remesh")) Change(() => { p.VoxelRemesh(0.018f); ClearFace(); Say($"Voxel remeshed ({p.Points.Count:N0} pts, {p.Faces.Count:N0} quads)."); }); });
        B(row, "Remesh 11mm", () => { if (ConfirmPaintClear(p, "Voxel remesh")) Change(() => { p.VoxelRemesh(0.011f); ClearFace(); Say($"Voxel remeshed ({p.Points.Count:N0} pts, {p.Faces.Count:N0} quads)."); }); });
        B(row, p.Smooth ? "Smooth shading" : "Flat shading", () => Change(() => p.Smooth = !p.Smooth), p.Smooth);
        B(row, "Frame mesh", () => FocusMesh(p));
        B(row, "Tint", () => { material = p.Id; Switch("Materials"); });
        if (p.Blueprint != null && p.Skin == null && rig.Bones.Count == 0)
            B(Inspector, "Add fitted skeleton", RigFigure, true);
        if (p.Blueprint != null) B(Inspector, "Focus head", () => FocusHead(p));
        Hint("Use Voxel Remesh for clean uniform quads, or Mask + Subdivide unmasked for fine local detail.");
    }
    void FocusMesh(Prop p)
    {
        var points = rig.Posed[p.Id].Concat(HairPoints(p)).ToArray();
        V min = points.Aggregate(V.Min), max = points.Aggregate(V.Max);
        View.Center = (min + max) * .5f;
        View.Zoom = Math.Clamp(1.62f / Math.Max(.001f, Math.Max(max.Y - min.Y, Math.Max(max.Z - min.Z, max.X - min.X))), .003f, 150);
        Draw();
    }
    void FocusHead(Prop p)
    {
        var bp = p.Blueprint;
        var mat = p.Skin == null ? rig.World[p.Id] : M.Identity;
        var center = bp == null ? V.Zero : new V(0, bp.Skull * bp.Scale, 0);
        if (p.FaceAnchors is { } anchors)
        {
            V sum = default; int count = 0;
            for (int i = 0; i < anchors.Count; i++)
                if (anchors[i].Y >= -.16f) { sum += p.Points[i]; count++; }
            if (count > 0) center = sum / count;
        }
        View.Center = V.Transform(center, mat);
        float scale = Math.Max(.01f, V.TransformNormal(V.UnitY, mat).Length());
        View.Zoom = (faceTab == "Hair" && EditingPortrait || p.Hair is { Visible: true } ? 3.96f : 4.65f) / ((bp == null ? 1 : bp.Head * bp.Scale) * scale);
        View.Spin = View.Tilt = 0; Draw();
    }
    void BeginStroke(Prop p, Point pt, int face, string brush, bool inverse)
    {
        Remember();
        strokeTravel = 0;
        p.Pairs();
        var startPts = string.IsNullOrEmpty(p.ActiveShapeKey) ? p.Points.ToArray() : p.EvaluateShapeKeys(scene, includeActivePreview: true);
        stroke = new(p, p.Neighbors(), View.SurfaceAt(pt), face, brush, inverse, startPts);
        if (brush != "Grab") Stamp(stroke, pt, V.Zero);
    }
    static V Reflect(V v) => new(-v.X, v.Y, v.Z);
    void ContinueStroke(Stroke s, Point from, Point to)
    {
        if (s.Brush == "Grab")
        {
            Stamp(s, to, View.Unproject((float)(to.X - start.X), (float)(to.Y - start.Y))); return;
        }
        double length = (to - from).Length;
        double spacing = Math.Max(2, size * .23);
        if (length == 0) return;
        bool applied = false;
        for (double at = spacing - strokeTravel; at <= length; at += spacing)
        {
            var pt = from + (to - from) * (at / length);
            Stamp(s, pt, default, false);
            applied = true;
        }
        strokeTravel = (strokeTravel + length) % spacing;
        if (applied) Draw(true);
    }
    void Stamp(Stroke s, Point pt, V motion, bool redraw = true)
    {
        var p = s.Mesh; bool grab = s.Brush == "Grab";
        var hit = View.Pick(pt);
        if (!grab && (hit.id != p.Id || hit.face < 0)) return;
        int face = grab ? s.Face : hit.face;
        V center = grab ? s.Center : View.SurfaceAt(pt);
        var matrix = p.Skin == null ? rig.World[p.Id] : M.Identity;
        if (!M.Invert(matrix, out var inv)) return;
        float radius = size / View.Unit;
        V[] currentPts = string.IsNullOrEmpty(p.ActiveShapeKey) ? p.Points.ToArray() : p.EvaluateShapeKeys(scene, includeActivePreview: true);
        V[] source = grab ? s.Initial : currentPts;
        V[] world = source.Select(v => V.Transform(v, matrix)).ToArray();
        V[] normals = p.Normals(world);
        V plane = p.Normal(face, world);
        var seen = new HashSet<int>();
        var queue = new Queue<int>(p.Faces[face]);
        var changes = new Dictionary<int, (V delta, float strength)>();
        // Mask brush paints/erases/blurs the vertex mask directly!
        if (s.Brush == "Mask")
        {
            var mask = p.EnsureMask();
            var partners = symmetry ? p.Pairs() : null;
            var seenMask = new HashSet<int>();
            var queueMask = new Queue<int>(p.Faces[face]);
            bool shiftBlur = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            float sign = s.Inverted ? -1f : 1f;
            int touched = 0;
            while (queueMask.TryDequeue(out int i))
            {
                if (!seenMask.Add(i)) continue;
                V offset = world[i] - center;
                float t = offset.Length() / radius;
                if (t >= 1 || V.Dot(normals[i], plane) < -.05f || !View.Visible(world[i], .004f + 2 / View.Unit)) continue;
                foreach (int j in s.Links[i]) if (!seenMask.Contains(j)) queueMask.Enqueue(j);
                float weight = (1 - t * t) * (1 - t * t) * power;
                if (shiftBlur && s.Links[i].Count > 0)
                {
                    float avg = s.Links[i].Average(j => mask[j]);
                    mask[i] = float.Lerp(mask[i], avg, weight);
                }
                else mask[i] = Math.Clamp(mask[i] + weight * sign, 0f, 1f);
                if (partners != null && partners[i] >= 0 && partners[i] != i) mask[partners[i]] = mask[i];
                touched++;
            }
            if (touched > 0 && redraw) Draw(true);
            return;
        }
        // Walk adjacent vertices from the visible face. Disconnected shells and the
        // far side of a limb stay out of the brush even if they overlap on screen.
        while (queue.TryDequeue(out int i))
        {
            if (!seen.Add(i)) continue;
            V offset = world[i] - center;
            float t = offset.Length() / radius;
            if (t >= 1 || V.Dot(normals[i], plane) < -.05f || (!grab && !View.Visible(world[i], .004f + 2 / View.Unit))) continue;
            foreach (int j in s.Links[i]) if (!seen.Contains(j)) queue.Enqueue(j);
            float maskGuard = 1f - p.MaskAt(i);
            if (maskGuard <= 1e-4f) continue;
            float weight = (1 - t * t) * (1 - t * t);
            float amount = power * weight * maskGuard;
            float sign = s.Inverted ? -1 : 1;
            V delta = SculptEngine.ComputeBrushDelta(s.Brush, world, normals, s.Links, i, offset, plane, motion, radius, amount, sign);
            if (TryMovePoint(matrix, source[i], delta, out var next)) changes[i] = (next - source[i], weight);
        }
        if (changes.Count == 0) { Say("No points under the brush. Increase the radius or subdivide the mesh."); return; }
        // Update each pair once, including the middle where the brushes overlap.
        if (symmetry)
        {
            var partners = p.Pairs();
            bool unmatched = false;
            foreach (var (i, change) in changes.ToArray())
            {
                int mirror = partners[i];
                if (mirror < 0) { unmatched = true; continue; }
                if (mirror == i) { changes[i] = (change.delta with { X = 0 }, change.strength); continue; }
                if (!changes.TryGetValue(mirror, out var other) || change.strength > other.strength ||
                   (change.strength == other.strength && source[i].X > 0))
                    changes[mirror] = (Reflect(change.delta), change.strength);
            }
            if (unmatched) Say("Some points have no matching partner. Only the brushed side changed there.");
        }
        if (!string.IsNullOrEmpty(p.ActiveShapeKey))
        {
            var keyArr = p.AddShapeKey(p.ActiveShapeKey);
            foreach (var (i, value) in changes)
                keyArr[i] = (source[i] + value.delta) - p.Points[i];
        }
        else
        {
            foreach (var (i, value) in changes) p.Points[i] = source[i] + value.delta;
        }
        p.Smooth = true;
        if (redraw) Draw(true);
    }
}
