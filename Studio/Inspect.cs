using System.Globalization;
namespace Studio;

public partial class Editor
{
    WrapPanel Row() { var row = new WrapPanel(); Inspector.Children.Add(row); return row; }
    void Field(string value, Action<string> apply)
    {
        var box = new TextBox { Text = value };
        var row = new DockPanel();
        var ok = B(row, "Apply", () => { if (!string.IsNullOrWhiteSpace(box.Text)) apply(box.Text.Trim()); });
        DockPanel.SetDock(ok, Dock.Right);
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Safe(() => apply(box.Text.Trim())); } };
        row.Children.Add(box); Inspector.Children.Add(row);
    }
    void Choose(IEnumerable<string> items, string selectedItem, Action<string> set)
    {
        var box = new ComboBox { ItemsSource = items.ToArray(), SelectedItem = selectedItem, Margin = new(2, 2, 2, 8), Padding = new(7, 6, 7, 6), MaxDropDownHeight = 320 };
        box.SelectionChanged += (_, _) => { if (box.SelectedItem is string v) Safe(() => set(v)); };
        Inspector.Children.Add(box);
    }
    void Slide(string title, string key, float lo, float hi, float fallback = 0, Action<float>? custom = null, float? current = null)
    {
        var dock = new DockPanel { Margin = new(1, 5, 1, 0) };
        var val = Text(dock, "", Mint); DockPanel.SetDock(val, Dock.Right);
        val.FontFamily = new("Consolas"); Text(dock, title);
        Inspector.Children.Add(dock);
        var slider = new Slider { Minimum = lo, Maximum = hi, Value = current ?? scene.Get(key, fallback), IsMoveToPointEnabled = true, Margin = new(2, 0, 2, 2) };
        Inspector.Children.Add(slider);
        string Label() => key == "hairLengthCm" ? $"{slider.Value * 100:0} cm" :
            slider.Value.ToString(hi > 10 ? "0°" : fallback == 1 || key is "portrait" or "hairStyle" || key.StartsWith("f/") || lo == 0 ? "0%" : "0.000", CultureInfo.InvariantCulture);
        val.Text = Label();
        bool changing = false, recorded = false;
        slider.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { slider.Value = fallback; e.Handled = true; return; }
            changing = true; recorded = false;
        };
        slider.PreviewMouseLeftButtonUp += (_, _) => changing = false;
        slider.LostMouseCapture += (_, _) => changing = false;
        slider.ValueChanged += (_, _) =>
        {
            if (!changing || !recorded) Remember();
            recorded = true;
            float n = (float)slider.Value;
            if (custom != null) custom(n); else scene.Values[key] = n;
            val.Text = Label(); Edited(Scene.Animated(key));
        };
    }
    void Axes(string name, string group, string id, float lo, float hi, float fallback = 0)
    {
        Section(Inspector, name);
        foreach (char axis in "xyz") Slide(char.ToUpper(axis).ToString(), group + "/" + id + "/" + axis, lo, hi, fallback);
    }
    void Edited(bool pose = true)
    {
        if (!dirty) { dirty = true; TitleBar(); }
        if (pose && scene.Keys.Count > 0)
        {
            if (scene.AutoKey) scene.Key(frame);
            else scene.Pending = true;
            Timeline();
        }
        Draw(true);
    }
    void Inspect()
    {
        // The portrait panel holds a draft. Only Apply or Cancel may replace it.
        if (pendingPortrait) return;
        Inspector.Children.Clear();
        if (creatorPanel != null && mode == "Character") { creatorPanel(); return; }
        if (mode == "Sculpt" && Blocked(Current)) { Heading.Text = "Sculpt"; BlockedPanel(Current!); return; }
        Heading.Text = mode switch { "Character" => "Character studio", "Model" => "Mesh tools", "Materials" => "Material tint", "Rig" => "Skeleton & pose", _ => "Animation clip" };
        switch (mode)
        {
            case "Sculpt": Heading.Text = Current == null ? "New sculpture" : "Sculpt"; SculptPanel(); break;
            case "Character": Character(); break;
            case "Model": Model(); break;
            case "Materials": SceneLighting(); Materials(); break;
            case "Rig": Skeleton(); break;
            default: AnimationPanel(); break;
        }
    }
    void UpdateRender(Action<RenderSettings> edit) =>
        Change(() => edit(scene.Render ??= new RenderSettings()));

    void SceneLighting()
    {
        var rs = scene.Render ?? new RenderSettings();
        Section(Inspector, "Scene lighting");
        var lookRow = Row();
        foreach (var look in new[] { RenderLook.Classic, RenderLook.Anime, RenderLook.Soft })
            B(lookRow, look.ToString(), () => UpdateRender(r => r.Look = look), rs.Look == look);

        static string Label(LightPreset light) => light switch
        {
            LightPreset.GoldenHour => "Golden hour",
            LightPreset.BlueHour => "Blue hour",
            _ => light.ToString()
        };
        var lights = new[] { LightPreset.Studio, LightPreset.Dramatic, LightPreset.GoldenHour, LightPreset.BlueHour, LightPreset.Chiaroscuro, LightPreset.Overcast, LightPreset.Front, LightPreset.Rim, LightPreset.Soft };
        Choose(lights.Select(Label), Label(rs.Light), v => UpdateRender(r => r.Light = lights.First(l => Label(l) == v)));
        Slide("Rotate light", "lightAzimuth", -180, 180,
            custom: angle => (scene.Render ??= new RenderSettings()).LightAzimuth = angle,
            current: MathF.IEEERemainder(rs.LightAzimuth, 360));
        if (rs.Look != RenderLook.Classic)
            Slide("Hair sheen", "hairSheen", 0, 1,
                custom: v => (scene.Render ??= new RenderSettings()).HairSheen = v, current: rs.HairSheen);
        if (ModelStudy.Available(rig)) B(Row(), "Model study…", OpenModelStudy);
        Hint(rs.Silhouette ? "Turn off Silhouette in Character to see lighting." :
            "Lights the whole scene. Double-click the slider to reset.");
    }

    void StudioLookPanel()
    {
        var rs = scene.Render ?? new RenderSettings();

        void Editions(string label, string suffix)
        {
            Section(Inspector, label);
            var row = Row();
            foreach (var name in new[] { "celeste", "vesper", "nyx", "lyra" })
            {
                string recipe = name + suffix;
                B(row, Pretty(name), () => LoadRecipeCharacter(recipe),
                    string.Equals(scene.Recipe, recipe, StringComparison.OrdinalIgnoreCase),
                    $"Start a new project with {Pretty(name)} · {label}");
            }
        }
        Editions("Studio editions", "-studio");
        Editions("Original editions", "");

        SceneLighting();

        Section(Inspector, "Camera lens");
        var lensRow = Row();
        bool isOrtho = rs.Camera == CameraMode.Orthographic;
        B(lensRow, "Ortho", () => UpdateRender(r => r.Camera = CameraMode.Orthographic), isOrtho);
        foreach (var (label, mm) in new[] { ("85mm", 85f), ("50mm", 50f), ("24mm", 24f) })
        {
            float fov = LensFov(mm);
            bool active = !isOrtho && MathF.Abs(rs.Fov - fov) < 2.5f;
            B(lensRow, label, () => UpdateRender(r => { r.Camera = CameraMode.Perspective; r.Fov = fov; }), active);
        }

        Section(Inspector, "Floor");
        var floorRow = Row();
        bool fOff = !rs.FloorShadow && !rs.FloorReflection && !rs.CastShadow;
        bool fShadow = (rs.FloorShadow || rs.CastShadow) && !rs.FloorReflection;
        bool fReflect = rs.FloorReflection && !rs.CastShadow && !rs.FloorShadow;
        bool fBoth = rs.FloorReflection && (rs.CastShadow || rs.FloorShadow);
        B(floorRow, "Off", () => UpdateRender(r => { r.FloorShadow = false; r.FloorReflection = false; r.CastShadow = false; r.ReflectionBlur = false; }), fOff);
        B(floorRow, "Shadow", () => UpdateRender(r => { r.FloorShadow = true; r.CastShadow = true; r.FloorReflection = false; r.ReflectionBlur = false; }), fShadow);
        B(floorRow, "Reflect", () => UpdateRender(r => { r.FloorShadow = false; r.CastShadow = false; r.FloorReflection = true; r.ReflectionBlur = true; }), fReflect);
        B(floorRow, "Cast+Reflect", () => UpdateRender(r => { r.FloorShadow = true; r.CastShadow = true; r.FloorReflection = true; r.ReflectionBlur = true; }), fBoth);

        Section(Inspector, "Color grade");
        var grades = Enum.GetNames<ColorGrade>();
        Choose(grades, rs.Grade.ToString(), v => UpdateRender(r =>
        {
            if (Enum.TryParse<ColorGrade>(v, out var cg)) r.Grade = cg;
        }));

        Section(Inspector, "Optics & finish");
        var fxRow = Row();
        B(fxRow, "Self-Shadow", () => UpdateRender(r => r.SelfShadow = r.SelfShadow > 0.01f ? 0f : 0.72f), rs.SelfShadow > 0.01f);
        B(fxRow, "SSAO", () => UpdateRender(r => r.Ao = r.Ao > 0.01f ? 0f : 0.65f), rs.Ao > 0.01f);
        B(fxRow, "SSS", () => UpdateRender(r => r.Sss = r.Sss > 0.01f ? 0f : 0.70f), rs.Sss > 0.01f);
        B(fxRow, "Vignette", () => UpdateRender(r => r.Vignette = r.Vignette > 0.01f ? 0f : 0.35f), rs.Vignette > 0.01f);
        B(fxRow, "Bokeh BG", () => UpdateRender(r => r.BokehBackground = !r.BokehBackground), rs.BokehBackground);
        B(fxRow, "Silhouette", () => UpdateRender(r => r.Silhouette = !r.Silhouette), rs.Silhouette);

        Section(Inspector, "Tone map & skinning");
        var tmRow = Row();
        B(tmRow, "No TM", () => UpdateRender(r => r.ToneMap = ToneMapMode.None), rs.ToneMap == ToneMapMode.None);
        B(tmRow, "ACES", () => UpdateRender(r => r.ToneMap = ToneMapMode.Aces), rs.ToneMap == ToneMapMode.Aces);
        B(tmRow, "AgX", () => UpdateRender(r => r.ToneMap = ToneMapMode.AgX), rs.ToneMap == ToneMapMode.AgX);
        B(tmRow, "LBS", () => UpdateRender(r => { r.Skinning = SkinningMode.Lbs; rig.Update(scene); }), rs.Skinning == SkinningMode.Lbs);
        B(tmRow, "Hybrid DQS", () => UpdateRender(r => { r.Skinning = SkinningMode.Hybrid; rig.Update(scene); }), rs.Skinning == SkinningMode.Hybrid);
        B(tmRow, "DQS", () => UpdateRender(r => { r.Skinning = SkinningMode.Dqs; rig.Update(scene); }), rs.Skinning == SkinningMode.Dqs);

        if (rig.Base.Count > 0)
        {
            Section(Inspector, "Quick pose");
            var poseRow = Row();
            B(poseRow, "Relax", () => Preset(false));
            B(poseRow, "A-Pose", () => ApplyPosePreset("apose"));
            B(poseRow, "Contrapposto", () => ApplyPosePreset("contrapposto"));
            B(poseRow, "Hero", () => ApplyPosePreset("hero"));
            B(poseRow, "Overhead", () => ApplyPosePreset("overhead"));
            var curvyPoseRow = Row();
            B(curvyPoseRow, "Hands on hips", () => ApplyPosePreset("hands-on-hips"));
            B(curvyPoseRow, "Pinup", () => ApplyPosePreset("pinup"));
            B(curvyPoseRow, "Seated", () => ApplyPosePreset("seated"));
            B(curvyPoseRow, "Walk", () => ApplyPosePreset("walk"));
        }
    }
    void ApplyPosePreset(string preset) => Change(() =>
    {
        Poses.Apply(scene, rig, preset);
        if (SpringSolver.AllChains(scene, rig).Count > 0) SpringSolver.SolveStatic(scene, rig, 24);
        Edited();
    });
    void Character()
    {
        if (scene.Design != null)
        {
            if (designingFace) { DesignFacePanel(scene.Design); return; }
            var sculpt = Row();
            if (scene.Design.Face.MaleHead) Hint("The new male head cannot be sculpted with sliders yet.");
            else B(sculpt, "Sculpt face", () =>
            {
                designingFace = true;
                Inspect(); InspectorScroll.ScrollToTop(); FrameDesignFace(0);
            }, true);
            B(sculpt, "Body & legs", () => { Stop(); HipPanel(); });
        }
        CreatorButtons();
        StudioLookPanel();
        if (!HasCharacter) { Section(Inspector, "Custom character"); Hint("Shape your figure in Sculpt. Pose it in Rig."); B(Inspector, "Open Sculpt", () => Switch("Sculpt"), true); return; }
        Section(Inspector, CharacterLabel + "   /   Proportions");
        void Body(string title, string[] names, string axes, float low, float high)
        {
            var keys = names.SelectMany(n => axes.Select(a => "s/" + n + "/" + a)).ToArray();
            Slide(title, keys[0], low, high, 1, v => { foreach (var k in keys) scene.Values[k] = v; });
        }
        Body("Height", ["root"], "y", .75f, 1.25f);
        Body("Build", ["root"], "xz", .7f, 1.35f);
        Body("Head size", ["head"], "xyz", .75f, 1.3f);
        Body("Arm length", ["leftUpperArm", "rightUpperArm"], "x", .75f, 1.25f);
        Body("Hand size", ["leftHand", "rightHand"], "xyz", .7f, 1.4f);

        Section(Inspector, "Curves");
        var curveRow = Row();
        void ApplyCurvePreset(float bust, float waist, float hips, float thighs) => Change(() =>
        {
            scene.Values["chest"] = bust;
            scene.Values["waist"] = waist;
            scene.Values["hips"] = hips;
            foreach (var leg in new[] { "leftUpperLeg", "rightUpperLeg" })
                foreach (char a in "xz") scene.Values["s/" + leg + "/" + a] = thighs;
        });
        B(curveRow, "Slim", () => ApplyCurvePreset(.92f, .96f, .94f, .92f));
        B(curveRow, "Balanced", () => ApplyCurvePreset(1.08f, .90f, 1.06f, 1.04f));
        B(curveRow, "Curvy", () => ApplyCurvePreset(1.32f, .82f, 1.22f, 1.18f));
        B(curveRow, "Reset", () => ApplyCurvePreset(1f, 1f, 1f, 1f));
        Slide("Bust", "chest", .75f, 1.65f, 1);
        Slide("Waist", "waist", .72f, 1.38f, 1);
        Slide("Hips", "hips", .80f, 1.55f, 1);
        Body("Thighs", ["leftUpperLeg", "rightUpperLeg"], "xz", .78f, 1.40f);
        if (scene.Design is { } femaleDesign && !MaleBody.Wanted(femaleDesign.Body))
        {
            Section(Inspector, "Skeletal archetypes & midsection");
            var archRow1 = Row();
            B(archRow1, "Voluptuous", () => ApplyBodyArchetype("voluptuous"));
            B(archRow1, "Petite Curvy", () => ApplyBodyArchetype("petite-curvy"));
            B(archRow1, "Athletic", () => ApplyBodyArchetype("athletic-curvy"));
            var archRow2 = Row();
            B(archRow2, "Tall Slender", () => ApplyBodyArchetype("tall-slender"));
            B(archRow2, "Balanced", () => ApplyBodyArchetype("balanced"));
            Slide("Stomach", "body_stomach", -.40f, 1.00f, femaleDesign.Body.Stomach);
            Slide("Pelvis width", "body_pelvis", .85f, 1.35f, femaleDesign.Body.PelvisWidth);
            Slide("Torso length", "body_torso", .78f, 1.20f, femaleDesign.Body.TorsoLength);
            Slide("Arm fullness", "body_arms", .80f, 1.45f, femaleDesign.Body.ArmThickness);
            Slide("Bust drop", "body_bustDrop", 0f, 1f, femaleDesign.Body.BustDrop);
            B(Inspector, "Rebuild recipe with proportions", RebuildRecipeWithCurves, true);
            Section(Inspector, "Swap outfit");
            var outfits = new[] { "(keep current)", "momo", "nesemine", "elise", "celeste", "vesper", "nyx", "lyra" };
            Choose(outfits, "(keep current)", picked => { if (picked != "(keep current)") SwapOutfitFrom(picked); });
        }
        else if (scene.Recipe != null)
            B(Inspector, "Rebuild recipe with curves", RebuildRecipeWithCurves, true);
        Section(Inspector, "Hair & clothing");
        Slide("Hair length", "hairLength", .6f, 2.1f, 1);
        Slide("Hair volume", "hairWidth", .97f, 1.22f, 1);
        if (Scene.HasSkirt(scene.Model))
        {
            Slide("Skirt length", "skirtLength", .85f, 1.75f, 1);
            Slide("Skirt flare", "skirtFlare", .9f, 1.45f, 1);
        }
        B(Inspector, "Reset styling", () => Change(() =>
        {
            foreach (var k in new[] { "hairLength", "hairWidth", "skirtLength", "skirtFlare" }) scene.Values.Remove(k);
        }));
        if (rig.Expressions.Length > 0)
        {
            // The one chosen last may have been one of the person's own, since removed.
            if (!rig.Expressions.Contains(expression)) expression = rig.Expressions[0];
            Section(Inspector, "Facial expressions");
            var row = Row();
            foreach (string key in new[] { "Joy", "Angry", "Sorrow", "Fun" }) B(row, key, () => Change(() =>
            {
                foreach (string name in rig.Expressions.Where(n => n.StartsWith("ALL_"))) scene.Values["f/" + name] = 0;
                expression = "ALL_" + key; scene.Values["f/" + expression] = 1; Edited();
            }));
            string Friendly(string n) => Pretty(n.Replace("ALL_", "Face ").Replace("EYE_", "Eye ").Replace("MTH_", "Mouth ").Replace("BRW_", "Brow "));
            Choose(rig.Expressions.Select(Friendly), Friendly(expression), v => { expression = rig.Expressions.First(n => Friendly(n) == v); Inspect(); });
            Slide("Strength", "f/" + expression, 0, 1);
            Slide("Blink", "f/EYE_Close", 0, 1); Slide("Mouth open", "f/MTH_A", 0, 1);
            B(Inspector, "Clear expression", () => Change(() => { foreach (var n in rig.Expressions) scene.Values.Remove("f/" + n); Edited(); }));
        }
        Section(Inspector, "Appearance");
        Hint("Click hair, clothing or skin in the viewport to adjust its tint.");
        B(Inspector, "Reset proportions", () => Change(() => { foreach (var b in rig.Base) foreach (char a in "xyz") scene.Values.Remove("s/" + b.Name + "/" + a); foreach (var k in new[] { "chest", "waist", "hips" }) scene.Values.Remove(k); }));
    }
    void Add(Prop p, bool imported = false)
    {
        Remember(); scene.Props.Add(p); selected = p.Id; ClearFace();
        if (!imported)
        {
            foreach (var d in scene.AllPoses())
            {
                d["t/" + p.Id + "/y"] = HasCharacter ? .85f : 0;
                d["t/" + p.Id + "/x"] = HasCharacter ? .55f : 0;
            }
        }
        Switch("Model"); Say("Click a face to select it. Drag the selected face or one of its corner points to reshape it.");
    }
    void Model()
    {
        if (!HasCharacter && scene.Props.Count == 0) B(Inspector, "Create from scratch", () => Switch("Sculpt"), true);
        Section(Inspector, "Add mesh");
        var row = Row();
        foreach (var n in new[] { "Cube", "Sphere", "Cylinder", "Cone", "Plane" }) B(row, n, () => Add(Prop.Primitive(n)));
        if (Current is not { } p) { Hint("Add a shape or import an OBJ file. Click a face to edit it."); return; }
        if (Blocked(p)) { BlockedPanel(p); return; }
        row = Row();
        B(row, "Orbit view", () => { reshape = false; Refresh(); }, !reshape);
        B(row, "Reshape mesh", () => { reshape = true; Refresh(); }, reshape);
        row = Row();
        B(row, "Select faces", () => { pickEdges = false; ClearFace(); Refresh(); }, !pickEdges);
        B(row, "Select edges", () => { pickEdges = true; ClearFace(); Refresh(); }, pickEdges);
        Section(Inspector, "Object");
        Field(p.Name, v => Change(() => p.Name = v));
        row = Row();
        B(row, "Duplicate", () => Change(() =>
        {
            selected = scene.Duplicate(p).Id; ClearFace();
        }));
        B(row, "Tint", () => { material = p.Id; Switch("Materials"); });
        B(row, "Sculpt", () => Switch("Sculpt"));
        B(row, "Delete", () => DeleteObject(p));
        ObjectLinks(p);
        if (p.ActiveShapeKey is { Length: > 0 } editing) Hint($"Moving points changes the shape key \"{editing}\", shown here at full strength. Choose Basis in Sculpt to change the mesh itself.");
        if (pickEdges) EdgePanel(p);
        else if (View.Face >= 0 || View.SelectedFaces.Count > 0)
        {
            var selFaces = ActiveFaceSelection(p);
            string heading = selFaces.Count > 1
                ? $"{selFaces.Count} faces selected   /   {p.Faces.Count}"
                : $"Face {View.Face + 1}    /    {p.Faces.Count}";
            Section(Inspector, heading);
            Hint(reshape ? "Drag to move selected faces. Ctrl+Click toggles faces; Alt+Click selects a quad loop." : "Choose Reshape mesh to drag faces. Ctrl+Click adds faces; Alt+Click selects a loop.");
            var selRow = Row();
            B(selRow, "Select loop", () => { if (View.Face >= 0) { View.SelectedFaces.UnionWith(p.SelectFaceLoop(View.Face)); Refresh(); } });
            B(selRow, "Grow", () => { var grown = p.GrowFaceSelection(selFaces); View.SelectedFaces.UnionWith(grown); Refresh(); });
            B(selRow, "Select all", () => { for (int fi = 0; fi < p.Faces.Count; fi++) View.SelectedFaces.Add(fi); if (View.Face < 0 && p.Faces.Count > 0) View.Face = 0; Refresh(); });
            B(selRow, "Clear", () => { ClearFace(); Refresh(); });
            row = Row();
            B(row, "Extrude", () => Attempt(() => { p.ExtrudeFaces(selFaces, .075f); View.Vertex = -1; }), true);
            B(row, "Inset", () => Attempt(() => { p.ExtrudeFaces(selFaces, 0f, .25f); View.Vertex = -1; }));
            B(row, "Bevel", () => Attempt(() => { p.BevelFaces(selFaces, .20f, .012f); View.Vertex = -1; }));
            B(row, "Loop cut", () => Attempt(() => { int cuts = p.LoopCut(View.Face >= 0 ? View.Face : selFaces[0]); ClearFace(); Say($"Inserted loop cut across {cuts} quads."); }));
            B(row, "Subdivide sel", () => Attempt(() => { int s = p.SubdivideFaces(selFaces); ClearFace(); Say($"Locally subdivided {s} faces."); }));
            B(row, "Flip", () => Change(() => p.FlipFaces(selFaces)));
            if (p.Faces.Count > selFaces.Count) B(row, "Remove", () => Attempt(() =>
            {
                p.DeleteFaces(selFaces);
                ClearFace();
            }));
            MovePanel(p, selFaces);
            if (View.Vertex >= 0)
            {
                int i = View.Vertex;
                Section(Inspector, "Vertex " + (i + 1));
                if (p.Skin is { } skin)
                {
                    var w = skin.Weights[i];
                    Hint("This point can follow up to four joints. The weights add up to 100%. The first joint gets whatever the other three leave, so a slider stops where the other sliders leave no more room. Lower one to make room for another.");
                    Hint("First joint (gets the rest)");
                    Choose(skin.Names, skin.Names[w.A], n => Change(() => skin.Weights[i] = skin.Weights[i] with { A = Array.IndexOf(skin.Names, n) }));
                    Hint("Second joint");
                    Choose(skin.Names, skin.Names[w.B], n => Change(() => skin.Weights[i] = skin.Weights[i] with { B = Array.IndexOf(skin.Names, n) }));
                    Slide("Second joint weight", "", 0, 1, 0, v => skin.Weights[i] = skin.Weights[i].WithShare(1, v), w.Blend);
                    Hint(w.WeightC > 0 ? "Third joint" : "Third joint (not used while its weight is 0%)");
                    Choose(skin.Names, skin.Names[w.C], n => Change(() => skin.Weights[i] = skin.Weights[i] with { C = Array.IndexOf(skin.Names, n) }));
                    Slide("Third joint weight", "", 0, 1, 0, v => skin.Weights[i] = skin.Weights[i].WithShare(2, v), w.WeightC);
                    Hint(w.WeightD > 0 ? "Fourth joint" : "Fourth joint (not used while its weight is 0%)");
                    Choose(skin.Names, skin.Names[w.D], n => Change(() => skin.Weights[i] = skin.Weights[i] with { D = Array.IndexOf(skin.Names, n) }));
                    Slide("Fourth joint weight", "", 0, 1, 0, v => skin.Weights[i] = skin.Weights[i].WithShare(3, v), w.WeightD);
                }
                for (int k = 0; k < 3; k++)
                {
                    int a = k;
                    // While a shape key is edited, the point is where that key puts it.
                    float At() => p.Points[i][a] + (p.ActiveShapeKey is { Length: > 0 } key && p.ShapeKeys?.GetValueOrDefault(key) is { } moved ? moved[i][a] : 0);
                    Slide("XYZ"[a].ToString(), "", Math.Min(-2, At()), Math.Max(2, At()), 0,
                        v => { V by = default; by[a] = v - At(); p.ApplyVertexDelta(i, by); }, At());
                }
            }
        }
        else Hint(p.Skin == null ? "Click a face to edit, Ctrl+Click for multi-select, Alt+Click for a quad loop. Shift + drag moves the object." : "Select a face to edit mesh or vertex weights.");

        Section(Inspector, "Modifiers & outfit modeling");
        var modRow = Row();
        B(modRow, "Mirror X", () => Attempt(() => { p.MirrorX(); ClearFace(); Say($"Mirrored across X=0 ({p.Points.Count:N0} pts)."); }));
        B(modRow, "Solidify 8mm", () => Attempt(() => { p.Solidify(0.008f); ClearFace(); Say($"Solidified double-sided shell ({p.Faces.Count:N0} faces)."); }));
        B(modRow, "Voxel remesh", () => Attempt(() => { p.VoxelRemesh(0.022f); ClearFace(); Say($"Voxel remeshed ({p.Points.Count:N0} pts, {p.Faces.Count:N0} quads)."); }));
        if (rig.Parts.Count > 0)
            B(modRow, "Shrinkwrap to body", () => Change(() =>
            {
                var bodyTargets = rig.Parts.Where(s => s.Name == "skin_body").ToList();
                if (bodyTargets.Count == 0) bodyTargets = rig.Parts;
                var sel = View.SelectedFaces.Count > 0 ? View.SelectedFaces : null;
                int n = p.ShrinkwrapTo(bodyTargets, rig.World[p.Id], 0.004f, sel, 1);
                Say($"Shrinkwrapped {n} vertices onto character body (+4mm).");
            }), true);

        ObjectTools(p);
        if (p.Skin != null)
        {
            Section(Inspector, "Skin binding");
            Hint("Move the skeleton in Rig to bend this mesh. Detaching keeps the current shape.");
            B(Inspector, "Detach from skeleton", () => Change(() =>
            {
                p.Detach(rig);
            }));
            Hint("If the surface creases where it bends, smooth the weights. Each click evens out how neighbouring points follow the joints. A few clicks are usually enough: many clicks make limbs soft and thin where they bend. Ctrl+Z undoes a click.");
            B(Inspector, "Smooth weights", () => Change(() => p.Skin.Relax(p, 2)));
            if (rig.Parts.Count > 0)
                B(Inspector, "Transfer weights from character", () => Change(() =>
                {
                    int n = WeightPaint.TransferFromCharacter(p, rig, rig.World[p.Id]);
                    Say($"Transferred smooth 4-bone weights from character onto {n} vertices.");
                }));
            return;
        }
        if (rig.Bones.Count > 0)
        {
            Section(Inspector, "Bind to skeleton");
            Hint("Use the current pose and the two nearest joints for each vertex. This replaces object transforms and their keys.");
            bool Confirm() => !scene.Animates(p) ||
                MessageBox.Show(this, "Replace this object's animated transforms with its new binding?", "Replace animation", MessageBoxButton.YesNo) == MessageBoxResult.Yes;
            B(Inspector, "Bind with automatic weights", () =>
            {
                scene.NeedBindable(p);
                if (Confirm()) Change(() =>
                {
                    p.Skin = Skin.Bind(p, rig);
                    scene.Unhang(p);
                    foreach (var d in scene.AllPoses())
                        foreach (string k in d.Keys.Where(k => k.Contains(p.Id)).ToArray()) d.Remove(k);
                });
            });
            if (rig.Parts.Count > 0)
                B(Inspector, "Transfer weights from character", () =>
                {
                    scene.NeedBindable(p);
                    if (Confirm()) Change(() =>
                    {
                        string? group = scene.GroupOf(p)?.Id;
                        int n = WeightPaint.TransferFromCharacter(p, rig, rig.World[p.Id]);
                        p.Group = group;
                        foreach (var d in scene.AllPoses())
                            foreach (string k in d.Keys.Where(k => k.Contains(p.Id)).ToArray()) d.Remove(k);
                        Say($"Bound & transferred character weights onto {n} vertices.");
                    });
                }, true);
            Section(Inspector, "Attach to bone");
            if (scene.ParentOf(p) is { } held) Hint($"This object is attached to \"{held.Name}\". Choose Nothing under Attached to first.");
            else Choose(rig.Bones.Select(b => b.Name).Prepend("World"), p.Parent == "" ? "World" : p.Parent, v =>
            {
                if (!Confirm()) { Inspect(); return; }
                Change(() =>
                {
                    p.Parent = v == "World" ? "" : v;
                    foreach (var d in scene.AllPoses()) foreach (char a in "xyz") d.Remove("t/" + p.Id + "/" + a);
                });
            });
            Hint("Attaching snaps the pivot to the joint and clears position keys.");
        }
        if (scene.ParentOf(p) is { } carrier) Hint($"Position, rotation and scale are measured from \"{carrier.Name}\".");
        Axes("Position   /   metres", "t", p.Id, -3, 3);
        Axes("Rotation", "r", p.Id, -180, 180);
        Axes("Scale", "s", p.Id, .01f, 5, 1);
    }
    void Materials()
    {
        Section(Inspector, "Surface");
        var entries = rig.Parts.Select(x => (id: x.Name, label: Pretty(x.Name))).Concat(scene.Props.Select((p, i) => (id: p.Id, label: $"{i + 1}  ·  {p.Name}"))).ToArray();
        if (entries.Length == 0) { Hint("Add a mesh in Model first."); return; }
        Choose(entries.Select(k => k.label), entries.First(k => k.id == material).label, v => { material = entries.First(k => k.label == v).id; Refresh(); });
        if (scene.Props.Find(p => p.Id == material) is { } held && scene.WhyLocked(held) is { } why) { Hint(why + " Unlock it in the scene list to change its colour."); return; }
        var part = rig.Parts.Find(p => p.Name == material);
        string hex = scene.TintFor(material) ?? (part?.Color ?? 0x94B8EB).ToString("X6");
        Inspector.Children.Add(new Border { Height = 58, Background = Ink(hex), CornerRadius = new(6), Margin = new(2, 6, 2, 10) });
        void Set(string v)
        {
            string c = v.TrimStart('#');
            if (c.Length != 6 || !c.All(Uri.IsHexDigit)) throw new FormatException("Use six digits, such as #63DFC8.");
            Change(() => scene.Colors[material] = c);
        }
        Field("#" + hex, Set);
        Section(Inspector, "Palette");
        var row = Row();
        foreach (string c in "FFFFFF C7CEDB 919BB2 575E73 282D3F 15151E FFDABF F7AC87 D28465 A75449 845040 50362F FFC0DB EF8098 DC4759 AF334C 873C71 643C77 FCE393 F9B255 E2803D B2DD8C 55B997 287875 A8F6EB 68CEE6 6C96F3 455CC4 B593FF 7250C7".Split(' '))
        {
            var btn = B(row, "", () => Set(c), false, "#" + c); btn.Background = Ink(c); btn.Width = 36; btn.Height = 32;
        }
        B(Inspector, "Restore original", () => Change(() => { if (!scene.Colors.Remove(material) && material == DrawnHairBuilder.Mark) scene.Colors.Remove("hair"); }));
        Hint("Textured surfaces keep their original pattern. White removes the tint.");

        if (scene.Props.FirstOrDefault(p => p.Id == material) is { } paintProp)
        {
            Section(Inspector, "UV Unwrap & 3D Texture Paint");
            var uvRow = Row();
            foreach (var (lbl, proj) in new[] { ("Front/Back", "frontback"), ("Box", "box"), ("Cylindrical", "cylindrical"), ("Spherical", "spherical") })
                B(uvRow, lbl, () => Change(() => { paintProp.UnwrapUvs(proj); Say($"Unwrapped \"{paintProp.Name}\" UVs ({lbl})."); }));
            B(Inspector, texturePainting ? "3D Texture paint   •   On" : "3D Texture paint   •   Off", () =>
            {
                texturePainting = !texturePainting;
                if (texturePainting && !paintProp.HasPaintTexture)
                {
                    Remember();
                    int baseRgb = Convert.ToInt32(hex, 16);
                    paintProp.InitTexturePaint(512, baseRgb, "frontback");
                }
                Refresh();
                if (texturePainting) Say($"3D texture painting \"{paintProp.Name}\" with #{hex}. Drag on mesh to paint.");
            }, texturePainting);
            if (texturePainting)
            {
                var tpRow = Row();
                foreach (string tm in TexturePaint.Modes)
                    B(tpRow, tm, () => { texturePaintMode = tm; Inspect(); }, texturePaintMode == tm);
                Setting("Brush radius", size, 6, 180, v => { size = v; View.Radius = v; View.InvalidateVisual(); }, "0 px");
                Setting("Strength", texturePaintStrength, 0.05f, 1f, v => texturePaintStrength = v);
                B(Inspector, symmetry ? "Mirror X   •   On" : "Mirror X   •   Off", () => { symmetry = !symmetry; Refresh(); }, symmetry);
                B(Inspector, "Reset paint canvas", () => Change(() => { paintProp.InitTexturePaint(512, Convert.ToInt32(hex, 16), "frontback"); }));
                Hint("Pick any palette color above and paint directly on the 3D mesh. Alt+drag orbits.");
            }
        }
    }
    void LowerHips(int cm)
    {
        Stop();
        rig.Update(scene);
        PlantedPose.Lower(scene, rig, cm / 100f, Remember);
        Edited();
        Refresh();
        Say($"Lowered the hips by {cm} cm. Both feet stayed in place.");
    }
    void MirrorLimbs(string direction)
    {
        Change(() => { MirrorPose.Apply(scene, rig, direction); Edited(); });
        Say("Mirrored the limb pose at this frame.");
    }
    void Skeleton()
    {
        Section(Inspector, "Pose tools");
        if (rig.Bones.Count > 0) B(Inspector, "Keep pose for Animate", () => KeepPose(false));
        var row = Row();
        if (rig.Base.Count > 0 || PlantedPose.Available(rig))
        {
            B(row, "Relax", () => Preset(false)); B(row, "T-pose", () => Preset(true));
        }
        if (rig.Base.Count > 0)
        {
            B(row, "A-Pose", () => ApplyPosePreset("apose"));
            B(row, "Contrapposto", () => ApplyPosePreset("contrapposto"));
            B(row, "Overhead", () => ApplyPosePreset("overhead"));
            B(row, "Hands on hips", () => ApplyPosePreset("hands-on-hips"));
            B(row, "Pinup", () => ApplyPosePreset("pinup"));
            B(row, "Seated", () => ApplyPosePreset("seated"));
            B(row, "Walk", () => ApplyPosePreset("walk"));
            if (scene.Design != null) B(row, "Motion check", () =>
            {
                Stop();
                try { MotionCheck.Create(scene, rig, Remember); }
                catch (InvalidOperationException e) { Say(e.Message); return; }
                Refresh();
                Say($"Created {scene.Clip}. Play or inspect frames 104, 140, 176, 198 and 210.");
            });
            if (SpringSolver.AllChains(scene, rig).Count > 0)
                B(row, "Settle physics", () => Change(() => { SpringSolver.SolveStatic(scene, rig, 24); Edited(); }));
        }
        B(row, "+ Joint", () => Change(() =>
        {
            int i = 1; while (rig.World.ContainsKey("Joint " + i)) i++;
            string name = "Joint " + i;
            scene.Joints.Add(new(name, bone, new(0, .2f, 0))); bone = name;
        }));
        if (rig.Bones.Count == 0) { Hint("Add a joint, then attach an object to it in Model. Add more joints to form a chain."); return; }
        if (PlantedPose.Available(rig) && PlantedPose.ScaledLegs(scene))
            Hint(PlantedPose.ScaleHint);
        else if (PlantedPose.Available(rig))
        {
            Section(Inspector, "Lower hips with feet planted");
            var drops = Row();
            foreach (int cm in new[] { 2, 5, 10, 15 })
                B(drops, $"{cm} cm", () => LowerHips(cm));
            Hint("Each click bends both knees further at this frame. Ctrl+Z restores the previous pose.");
        }
        if (MirrorPose.Available(rig))
        {
            Section(Inspector, "Mirror limbs");
            var mirror = Row();
            B(mirror, "Left → Right", () => MirrorLimbs("left"));
            B(mirror, "Right → Left", () => MirrorLimbs("right"));
            B(mirror, "Swap", () => MirrorLimbs("swap"));
        }
        foreach (bool left in new[] { true, false })
        {
            if (!Hands.Has(rig, left)) continue;
            Section(Inspector, left ? "Left hand" : "Right hand");
            var grips = Row();
            foreach (string grip in Hands.Grips)
                B(grips, char.ToUpper(grip[0]) + grip[1..], () => Change(() => { Hands.Grip(scene, rig, left, grip); Edited(); }));
            foreach (string finger in Hands.Fingers)
            {
                var joints = Hands.Joints(rig, left, finger);
                if (joints.Length == 0) continue;
                Slide(finger, "r/" + joints[0] + "/z", 0, 1, 0, v => Hands.Curl(scene, rig, left, finger, v), Hands.Amount(scene, rig, left, finger));
            }
        }
        if (Hands.Has(rig, true) || Hands.Has(rig, false)) Hint("Pick a grip, or slide a finger from straight (0%) to fully closed (100%).");
        Section(Inspector, "Selected joint");
        Choose(rig.Bones.Select(b => b.Name), bone, v => { bone = v; Refresh(); });
        if (Current is { Skin: not null } skinnedProp && !Blocked(skinnedProp))
        {
            Section(Inspector, "Weight paint");
            B(Inspector, weightPainting ? "Weight paint   •   On" : "Weight paint   •   Off", () =>
            {
                weightPainting = !weightPainting;
                Refresh();
                if (weightPainting) Say($"Weight painting \"{bone}\" (blue=0%, red=100%). Drag on mesh to paint.");
            }, weightPainting);
            if (weightPainting)
            {
                var wpRow = Row();
                foreach (string wm in WeightPaint.Modes)
                    B(wpRow, wm, () => { weightPaintMode = wm; Inspect(); }, weightPaintMode == wm);
                Setting("Brush radius", size, 6, 180, v => { size = v; View.Radius = v; View.InvalidateVisual(); }, "0 px");
                Setting("Strength", weightPaintStrength, 0.05f, 1f, v => weightPaintStrength = v);
                Setting("Target weight", weightPaintTarget, 0f, 1f, v => weightPaintTarget = v);
                B(Inspector, symmetry ? "Mirror X   •   On" : "Mirror X   •   Off", () => { symmetry = !symmetry; Refresh(); }, symmetry);
                B(Inspector, "Smooth all weights", () => Change(() => skinnedProp.Skin.Relax(skinnedProp, 2)));
                Hint("Blue = 0%, Cyan = 25%, Green = 50%, Yellow = 75%, Red = 100%. Alt+drag orbits.");
            }
        }
        Hint("Drag a hand or foot to bend the limb. Click a joint for precise rotation. New joints follow the selected joint.");
        Section(Inspector, "Rotation");
        string joint = bone;
        foreach (char axis in "xyz")
        {
            string key = $"r/{joint}/{axis}";
            Slide(char.ToUpper(axis).ToString(), key, -180, 180, custom: value =>
            {
                scene.Values[key] = value;
                SpringSolver.MarkAuthored(scene, [joint]);
            });
        }
        B(Inspector, "Reset joint", () => Change(() => { foreach (char a in "xyz") { scene.Values.Remove("r/" + bone + "/" + a); scene.Values.Remove("t/" + bone + "/" + a); } Edited(); }));
        Axes("Joint offset   /   metres", "t", bone, -1, 1);
        if (scene.Joints.Any(j => j.Name == bone) && !scene.Joints.Any(j => j.Parent == bone) && !scene.Props.Any(p => p.Parent == bone || p.Skin?.Uses(bone) == true))
            B(Inspector, "Remove joint", () => Change(() =>
            {
                foreach (var p in scene.Props) p.Skin?.Forget(bone);
                scene.Joints.RemoveAll(j => j.Name == bone); scene.Drop(bone); bone = "";
            }));
    }
    void Preset(bool t) => Change(() =>
    {
        Posing.Rest(scene, rig, !t);
        Edited();
    });
    // What the panel shows for an object that cannot be changed right now.
    void BlockedPanel(Prop p)
    {
        Section(Inspector, "Object");
        Text(Inspector, p.Name);
        var row = Row();
        if (scene.WhyHidden(p) is { } hidden)
        {
            Hint(hidden + " Show it to edit it.");
            if (p.Hidden) B(row, "Show", () => ToggleHidden(p), true);
            else if (scene.ParentOf(p) == null && scene.GroupOf(p) is { Hidden: true } g) B(row, "Show group", () => Change(() => g.Hidden = false), true);
        }
        if (scene.WhyLocked(p) is { } locked)
        {
            Hint(locked + " Unlock it to edit it.");
            if (p.Locked) B(row, "Unlock", () => ToggleLocked(p), true);
            else if (scene.GroupOf(p) is { Locked: true } g) B(row, "Unlock group", () => Change(() => g.Locked = false), true);
        }
    }
    // What the object is attached to and which group it is in.
    void ObjectLinks(Prop p)
    {
        // Put the old choice back in the box when the new one is refused.
        void Try(Action action) { try { action(); } catch { Inspect(); throw; } }
        string Numbered(Prop x) => $"{scene.Props.IndexOf(x) + 1}  ·  {x.Name}";
        if (p.Skin == null && (scene.Props.Count > 1 || p.Parent != ""))
        {
            var branch = scene.Branch(p);
            var choices = new List<(string Id, string Label)> { ("", "Nothing") };
            if (p.Parent != "" && scene.ParentOf(p) == null) choices.Add((p.Parent, "Bone  ·  " + p.Parent));
            choices.AddRange(scene.Props.Where(x => x.Skin == null && !branch.Contains(x)).Select(x => (x.Id, Numbered(x))));
            Section(Inspector, "Attached to");
            Choose(choices.Select(c => c.Label), choices.Find(c => c.Id == p.Parent).Label, v => Try(() => AttachObject(p, choices.Find(c => c.Label == v).Id)));
        }
        Section(Inspector, "Group");
        if (scene.ParentOf(p) is { } up) { Hint($"Goes by the group of \"{up.Name}\"" + (scene.GroupOf(p) is { } its ? $", which is \"{its.Name}\"." : ", which has none.")); return; }
        const string none = "No group", fresh = "New group…";
        var group = scene.GroupOf(p);
        var folders = scene.Groups ?? [];
        Choose(folders.Select(g => g.Name).Prepend(none).Append(fresh), group?.Name ?? none, v => Try(() =>
        {
            var to = v == none ? null : folders.Find(g => g.Name == v) ?? new ObjectGroup { Name = scene.NextGroup() };
            GroupObject(p, to);
        }));
        if (group != null)
        {
            Hint("Group name");
            Field(group.Name, v => { string name = scene.CheckGroupName(v, group); Change(() => group.Name = name); });
        }
    }
    void GroupObject(Prop p, ObjectGroup? to)
    {
        scene.CheckGrouping(p, to);
        Change(() => scene.SetGroup(p, to));
        Say(to == null ? $"\"{p.Name}\" is not in a group now." : $"\"{p.Name}\" is in the group \"{to.Name}\".");
    }
    void AttachObject(Prop p, string parent)
    {
        if (parent == p.Parent) return;
        // An unrecorded pose holds the old position, so decide about it first.
        if (!Settle()) { Inspect(); return; }
        rig.Update(scene);
        var place = scene.PlanAttach(rig, p, parent);
        Change(() => scene.Apply(place));
        copied = null; // A copied pose holds the old position too.
        Say(parent == "" ? $"\"{p.Name}\" is on its own now, in the same place." : $"\"{p.Name}\" stays where it is and now follows \"{scene.ParentOf(p)?.Name ?? parent}\"." + (scene.WhyHidden(p) is { } hidden ? " " + hidden : ""));
    }
    void DeleteObject(Prop p)
    {
        bool carries = scene.ChildrenOf(p).Count > 0;
        if (carries && !Settle()) return;
        rig.Update(scene);
        var moves = scene.PlanDelete(rig, p);
        Change(() => { scene.Delete(p, moves); ClearFace(); });
        if (carries) copied = null;
        Say(carries ? $"Deleted \"{p.Name}\". What was attached to it stayed in place." : $"Deleted \"{p.Name}\".");
    }
}
