global using System.Windows;
global using System.Windows.Controls;
global using System.Windows.Input;
global using System.Windows.Media;
global using System.Windows.Threading;
global using Microsoft.Win32;
using System.Globalization;

namespace Studio;

public partial class Editor : Window
{
    Scene scene = new();
    Rig rig = new("Mira");
    string mode = "Character", material = "hair", bone = "head", selected = "", expression = "ALL_Joy";
    string? file;
    int frame;
    bool dirty;
    Prop? Current => scene.Props.Find(p => p.Id == selected);
    // Locked and hidden objects can be selected in the scene list, but not changed.
    bool Blocked(Prop? p) => p != null && (scene.IsLocked(p) || scene.IsHidden(p));
    string FirstObject() => (scene.Props.Find(p => !Blocked(p)) ?? scene.Props.FirstOrDefault())?.Id ?? "";
    bool HasCharacter => scene.Model != "Empty" || scene.Recipe != null || rig.Base.Count > 0;
    string CharacterLabel => scene.Recipe != null ? Pretty(Path.GetFileNameWithoutExtension(scene.Recipe)) : scene.Model;
    readonly UndoSteps undo = new(60, 64_000_000), redo = new(60, 64_000_000);
    readonly DispatcherTimer autosave = new() { Interval = TimeSpan.FromSeconds(45) };
    readonly string recoveryFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "aRigStudio", "Recovery");
    string session = Guid.NewGuid().ToString("N");
    int backup;
    static SolidColorBrush Ink(string code) => new((Color)ColorConverter.ConvertFromString("#" + code));
    static readonly Brush Mint = Ink("65E5C1"), Dim = Ink("A0A8BC"), Dark = Ink("142329");
    public Editor(bool check = false)
    {
        InitializeComponent();
        previewTimer.Tick += (_, _) => UpdatePreview();
        scene.Values["r/leftUpperArm/z"] = -65;
        scene.Values["r/rightUpperArm/z"] = 65;
        B(Files, "New", () => New("Empty")); B(Files, "Open", Open); B(Files, "Save", () => Save(false)); B(Files, "Save as", () => Save(true));
        B(Files, "↶", () => History(undo, redo), false, "Undo   Ctrl+Z"); B(Files, "↷", () => History(redo, undo), false, "Redo   Ctrl+Y");
        B(Output, "Import OBJ", Import); B(Output, "Export GLB  ↗", ExportFile, true);
        Section(Library, "Start a scene");
        B(Library, "Create from scratch", StartFigure, true);
        AddPropMenu();
        AddPlaceMenu();
        B(Library, "Celeste    /    Showcase", () => LoadRecipeCharacter("celeste"));
        B(Library, "Vesper    /    Showcase", () => LoadRecipeCharacter("vesper"));
        B(Library, "Nyx    /    Showcase", () => LoadRecipeCharacter("nyx"));
        B(Library, "Lyra    /    Showcase", () => LoadRecipeCharacter("lyra"));
        B(Library, "Momo    /    Curvy", () => LoadRecipeCharacter("momo"));
        B(Library, "Nesemine    /    Curvy", () => LoadRecipeCharacter("nesemine"));
        B(Library, "Elise    /    Curvy", () => LoadRecipeCharacter("elise"));
        B(Library, "Male base    /    Plain body", () => LoadRecipeCharacter("base-male-average"));
        foreach (string name in Scene.Starters) B(Library, name + "    /    Character", () => New(name));
        B(Library, "Empty studio", () => New("Empty"));
        B(Library, "Add island", ShowIslandDialog, false, "Add an editable island to the current scene.");
        // Leave room for the scene list above the library on short screens.
        if (Library.Parent is DockPanel sidebar)
            sidebar.SizeChanged += (_, e) =>
            {
                if (!e.HeightChanged) return;
                foreach (var button in Library.Children.OfType<Button>())
                    if (e.NewSize.Height < 570) button.Padding = new(8, 1, 8, 1);
                    else button.ClearValue(PaddingProperty);
            };
        B(Views, "Front", () => Camera(0, 0)); B(Views, "Side", () => Camera(-MathF.PI / 2, 0));
        B(Views, "Fit", Fit); B(Views, "Face", CloseUp);
        B(Display, "Grid", () => { View.Grid = !View.Grid; Draw(); });
        B(Display, "Wire", () => { View.Wire = !View.Wire; Draw(); });
        Controls();
        View.SizeChanged += (_, _) => Draw();
        View.MouseDown += StartDrag; View.MouseMove += MoveDrag; View.MouseUp += EndDrag;
        View.MouseLeave += (_, _) => { View.Hover = null; View.InvalidateVisual(); };
        View.LostMouseCapture += (_, _) => { stroke = null; EndToolStroke(last); };
        Stylus.SetIsPressAndHoldEnabled(View, false);
        View.MouseWheel += (_, e) => { View.Zoom = Math.Clamp(View.Zoom * MathF.Pow(1.14f, e.Delta / 120f), .003f, 150); Draw(); };
        PreviewKeyDown += Shortcuts;
        Closing += (_, e) => { if (working) Say("Blender is still working. Close the window when it is done."); if (working || !check && !Leave()) e.Cancel = true; };
        autosave.Tick += (_, _) =>
        {
            // The project is only whole again once a stroke has ended.
            if (!dirty || toolStroke || working) return;
            try
            {
                Directory.CreateDirectory(recoveryFolder);
                string label = file == null ? scene.Model : Path.GetFileNameWithoutExtension(file);
                scene.Save(Path.Combine(recoveryFolder, $"{label[..Math.Min(label.Length, 64)]}-{session}-{backup % 3}.arig"));
                backup++;
            }
            catch (Exception e) { Say("Recovery copy failed. " + e.Message); }
        };
        if (!check) autosave.Start();
        Refresh(); Say("Choose Rig to pose Mira or Materials to tint a surface.");
    }
    Button B(Panel host, string label, Action action, bool active = false, string? tip = null)
    {
        var b = new Button { Content = label, ToolTip = tip };
        if (active) { b.Background = Mint; b.Foreground = Dark; }
        b.Click += (_, _) => Safe(action); host.Children.Add(b); return b;
    }
    void Safe(Action action)
    {
        try { action(); } catch (Exception e) { MessageBox.Show(this, e.Message, "aRigStudio", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
    static TextBlock Text(Panel host, string title, Brush? ink = null)
    {
        var t = new TextBlock { Text = title, Foreground = ink ?? Brushes.White, TextWrapping = TextWrapping.Wrap, Margin = new(3, 3, 3, 5) };
        host.Children.Add(t); return t;
    }
    static void Section(Panel host, string title)
    {
        var t = Text(host, title.ToUpperInvariant(), Dim); t.FontSize = 11; t.FontWeight = FontWeights.Bold; t.Margin = new(3, 15, 2, 7);
    }
    void Hint(string text) { var t = Text(Inspector, text, Dim); t.FontSize = 12; t.LineHeight = 18; }
    void Say(string message) => Status.Text = message;
    static string Pretty(string s) => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(s.Replace('_', ' '));
    void TitleBar()
    {
        string name = file == null ? "Untitled" : Path.GetFileNameWithoutExtension(file);
        Project.Text = name + (dirty ? "  •" : ""); Title = Project.Text + "  —  aRigStudio";
    }
    void Remember() => Note(Snapshot());
    // The project as it stands, ready to be put back.
    string Snapshot()
    {
        Stop();
        if (!scene.Pending && !scene.AutoKey && scene.Keys.Count > 0)
            scene.BeforePose = scene.Values.Where(x => Scene.Animated(x.Key)).ToDictionary();
        return scene.Pack();
    }
    void Note(string before)
    {
        undo.Push(before);
        redo.Clear(); dirty = true; TitleBar();
    }
    void Change(Action edit) { Remember(); edit(); Refresh(); }
    void History(UndoSteps from, UndoSteps to)
    {
        if (NeedsPortraitDecision()) return;
        if (from.Count == 0) return;
        Stop();
        var prev = Scene.Read(from.Peek());
        var restored = prev.SameCharacter(scene) ? rig : HairEdit.Refit(rig, scene, prev) ?? prev.BuildRig(Path.GetDirectoryName(file));
        to.Push(scene.Pack()); from.Pop();
        rig = restored;
        // A copied pose holds positions measured from what each object was attached to.
        if (prev.Props.Any(p => scene.Props.Find(x => x.Id == p.Id) is { } now && now.Parent != p.Parent)) copied = null;
        scene = prev; dirty = true; ClearFace();
        if (Current == null && mode is "Model" or "Sculpt")
            selected = scene.Props.FirstOrDefault(p => p.Id == portraitId)?.Id ?? FirstObject();
        Refresh();
        if (EditingPortrait && scene.Props.Count == 1 && View.Zoom < 2) FocusHead(Current!);
    }
    bool Leave()
    {
        if (NeedsPortraitDecision()) return false;
        Stop(); if (!dirty) return true;
        var answer = MessageBox.Show(this, "Save your changes before leaving this scene?", "aRigStudio", MessageBoxButton.YesNoCancel);
        return answer == MessageBoxResult.No || (answer == MessageBoxResult.Yes && Save(false));
    }
    void New(string name)
    {
        if (!Leave()) return;
        var next = new Scene { Model = name };
        if (name != "Empty") { next.Values["r/leftUpperArm/z"] = -65; next.Values["r/rightUpperArm/z"] = 65; }
        LoadScene(next, null);
    }
    void LoadRecipeCharacter(string name)
    {
        if (!Leave()) return;
        var design = CharacterRecipe.Load(CharacterRecipe.FindPath(name));
        var built = CharacterBuilder.Build(design);
        string key = name.ToLowerInvariant();
        if (key.EndsWith("-studio", StringComparison.Ordinal)) key = key[..^7];
        bool isVesper = key == "vesper";
        bool isNyx = key == "nyx";
        bool isLyra = key == "lyra";
        bool isCurvyShowcase = key is "momo" or "nesemine" or "elise";
        bool darkReflect = isVesper || isLyra;
        var next = new Scene
        {
            Model = "Empty",
            Recipe = name,
            Design = design,
            Springs = built.Springs,
            Colliders = built.Colliders,
            Render = new RenderSettings
            {
                Look = (isVesper || isNyx || isLyra || isCurvyShowcase) ? RenderLook.Anime : RenderLook.Soft,
                Camera = CameraMode.Perspective,
                Fov = LensFov(85f),
                Light = darkReflect ? LightPreset.Dramatic : LightPreset.Studio,
                Outlines = true,
                OutlineWidth = isVesper || isNyx ? 1.15f : isLyra || isCurvyShowcase ? 1.05f : 0.9f,
                OutlineColor = isVesper || isLyra ? 0x14101A : isNyx ? 0x18131E : 0x261E34,
                FloorShadow = !darkReflect,
                CastShadow = !darkReflect,
                FloorReflection = darkReflect,
                ReflectionBlur = darkReflect,
                Ao = 0.55f,
                Sss = isNyx ? 0.35f : 0.55f,
                BounceStrength = 0.35f,
                EnvironmentIntensity = isLyra ? 0.65f : 0.45f,
                Bloom = isLyra ? 0.22f : isVesper ? 0.18f : isNyx ? 0.25f : 0.35f,
                BackgroundTop = isLyra ? 0x0C0D12 : isVesper ? 0x14151D : isNyx ? 0x2F3038 : 0x282A34,
                BackgroundBottom = isLyra ? 0x050508 : isVesper ? 0x090A0F : isNyx ? 0x1B1C22 : 0x1C1E26
            }
        };
        if (isVesper) Poses.Contrapposto(next, built);
        else Poses.APose(next, built);
        SpringSolver.SolveStatic(next, built, 24);
        LoadScene(next, null, built);
        Say($"Loaded {Pretty(name)} showcase recipe ({built.Base.Count} bones, {built.Springs.Count} spring chains).");
    }
    void ApplyBodyArchetype(string preset)
    {
        if (scene.Design == null || MaleBody.Wanted(scene.Design.Body)) return;
        var recipe = JsonSerializer.Deserialize<CharacterRecipe>(JsonSerializer.Serialize(scene.Design))!;
        if (!BodyPresets.ApplyPreset(recipe.Body, preset)) return;
        recipe.Height = null;
        recipe.LegLength = null;
        rig = LegShape.Refit(scene, rig, recipe, Remember, LegShape.PresetOverrides());
        if (scene.Keys.Count == 0 && SpringSolver.AllChains(scene, rig).Count > 0)
            SpringSolver.SolveStatic(scene, rig, 24);
        Refresh();
        Say($"Applied \"{preset}\" body archetype to {CharacterLabel}.");
    }
    void SwapOutfitFrom(string donorName)
    {
        if (scene.Design == null || string.IsNullOrWhiteSpace(donorName)) return;
        var donor = CharacterRecipe.Load(CharacterRecipe.FindPath(donorName));
        var recipe = BodyPresets.CloneWithOutfit(scene.Design, donor, includeAccessories: true);
        rig = LegShape.Refit(scene, rig, recipe, Remember);
        if (scene.Keys.Count == 0 && SpringSolver.AllChains(scene, rig).Count > 0)
            SpringSolver.SolveStatic(scene, rig, 24);
        Refresh();
        Say($"Swapped outfit from {Pretty(donor.Name)} onto {CharacterLabel}.");
    }
    void RebuildRecipeWithCurves()
    {
        if (scene.Design == null) return;
        // Work from the saved design, including any edits. Keep the current
        // design intact until the replacement builds and undo is recorded.
        var recipe = JsonSerializer.Deserialize<CharacterRecipe>(JsonSerializer.Serialize(scene.Design))!;
        float bustMul = scene.Get("chest", 1f);
        float waistMul = scene.Get("waist", 1f);
        float hipsMul = scene.Get("hips", 1f);
        float thighMul = scene.Get("s/leftUpperLeg/x", 1f);
        recipe.Body.Bust = Math.Clamp(recipe.Body.Bust * bustMul, 0.70f, 2.70f);
        recipe.Body.Waist = Math.Clamp(recipe.Body.Waist * waistMul, 0.62f, 1.38f);
        recipe.Body.Hips = Math.Clamp(recipe.Body.Hips * hipsMul, 0.80f, 1.65f);
        recipe.Body.LegThickness = Math.Clamp(recipe.Body.LegThickness * thighMul, 0.80f, 1.40f);
        if (scene.Values.TryGetValue("body_torso", out float torso)) recipe.Body.TorsoLength = Math.Clamp(torso, 0.78f, 1.20f);
        if (scene.Values.TryGetValue("body_pelvis", out float pelvis)) recipe.Body.PelvisWidth = Math.Clamp(pelvis, 0.85f, 1.35f);
        if (scene.Values.TryGetValue("body_stomach", out float stomach)) recipe.Body.Stomach = Math.Clamp(stomach, -0.40f, 1.00f);
        if (scene.Values.TryGetValue("body_arms", out float arms)) recipe.Body.ArmThickness = Math.Clamp(arms, 0.80f, 1.45f);
        if (scene.Values.TryGetValue("body_bustDrop", out float bdrop)) recipe.Body.BustDrop = Math.Clamp(bdrop, 0f, 1f);
        rig = LegShape.Refit(scene, rig, recipe, Remember);
        foreach (var k in new[] { "chest", "waist", "hips", "body_torso", "body_pelvis", "body_stomach", "body_arms", "body_bustDrop" })
            scene.Values.Remove(k);
        foreach (var leg in new[] { "leftUpperLeg", "rightUpperLeg" })
            foreach (char a in "xz") scene.Values.Remove("s/" + leg + "/" + a);
        if (scene.Keys.Count == 0 && SpringSolver.AllChains(scene, rig).Count > 0)
            SpringSolver.SolveStatic(scene, rig, 24);
        Refresh();
        Say($"Rebuilt {CharacterLabel} with the current proportions.");
    }
    static float LensFov(float focalMm) => 2f * MathF.Atan(12f / Math.Clamp(focalMm, 12f, 300f)) * (180f / MathF.PI);
    void LoadScene(Scene next, string? path, Rig? prebuilt = null)
    {
        Stop();
        var nextRig = prebuilt ?? next.BuildRig(Path.GetDirectoryName(path));
        nextRig.Update(next);
        scene = next; rig = nextRig; file = path; session = Guid.NewGuid().ToString("N"); copied = null;
        recording = null; ForgetMotion();
        reviewClip = null; reviewSpeed = 1;
        designingFace = false;
        CloseCreatorPanel();
        undo.Clear(); redo.Clear(); dirty = false; frame = scene.Playhead; selected = FirstObject();
        bone = "head"; material = rig.Parts.FirstOrDefault()?.Name ?? "hair";
        mode = HasCharacter ? "Character" : "Model";
        ClearFace(); Camera(-.23f, .13f); Refresh();
        // A character-sized view can hide almost all of a landscape on reopen.
        if (rig.Posed.Values.Any(points => points.Any(p => Math.Abs(p.X) > 3 || Math.Abs(p.Z) > 3)))
        {
            FrameLandscape(rig.Posed.Values.SelectMany(v => v).Concat(rig.Parts.SelectMany(p => p.World)));
            Draw(true);
        }
        else if (Current?.Blueprint != null) Fit();
        Say("Scene loaded. Double-click a slider to reset it.");
    }
    const string Filter = "aRigStudio project (*.arig)|*.arig";
    void Open()
    {
        var d = new OpenFileDialog { Filter = Filter };
        if (d.ShowDialog() != true || !Leave()) return;
        LoadScene(Scene.Read(File.ReadAllText(d.FileName)), d.FileName);
    }
    bool Save(bool choose)
    {
        if (NeedsPortraitDecision()) return false;
        if (Previewing) { Say("Click Build figure before saving your sculpture."); return false; }
        if (Mouse.Captured != null) { Say("Finish dragging before saving."); return false; }
        Stop();
        var path = file;
        if (choose || path == null)
        {
            var d = new SaveFileDialog { Filter = Filter, FileName = file == null ? CharacterLabel : Path.GetFileName(file) };
            if (d.ShowDialog() != true) return false;
            path = d.FileName;
        }
        try { scene.Save(path); file = path; dirty = false; TitleBar(); Say("Saved " + path); return true; }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Could not save"); return false; }
    }
    void Import()
    {
        if (NeedsPortraitDecision()) return;
        var d = new OpenFileDialog { Filter = "Wavefront geometry (*.obj)|*.obj" };
        if (d.ShowDialog() == true) { Add(Prop.FromObj(d.FileName), true); Fit(); }
    }
    // The engine picked in the last export this session, so the dialog opens on it again.
    int exportProfile;
    void ExportFile()
    {
        if (Previewing) { Say("Click Build figure before exporting your sculpture."); return; }
        Stop(); if (!Settle()) return;
        // "Save as type" picks where the file is going, which sets the bone names.
        var d = new SaveFileDialog
        {
            Title = "Export character: choose where it is going under \"Save as type\"",
            Filter = string.Join("|", ExportProfiles.All.Select(p => "For " + p.Label + " (*.glb)|*.glb")
                .Append("For VTuber programs (*.vrm)|*.vrm").Append("For VTuber programs that read VRM 1.0 (*.vrm)|*.vrm")),
            FilterIndex = exportProfile + 1,
            FileName = file == null ? CharacterLabel : Path.GetFileNameWithoutExtension(file)
        };
        if (d.ShowDialog() != true) return;
        exportProfile = Math.Clamp(d.FilterIndex - 1, 0, ExportProfiles.All.Length + 1);
        if (exportProfile >= ExportProfiles.All.Length)
        {
            try
            {
                var version = exportProfile == ExportProfiles.All.Length ? VrmVersion.Old : VrmVersion.New;
                Scene.Write(d.FileName, Export.Vrm(scene, rig, new VrmInfo(Path.GetFileNameWithoutExtension(d.FileName), "aRigStudio"), version));
                Say("Exported " + d.FileName + " for VTuber programs. It has eye, mouth and face tracking shapes and moving hair.");
            }
            catch (InvalidOperationException ex) { MessageBox.Show(this, ex.Message, "Could not export for VTuber programs"); }
            return;
        }
        var profile = ExportProfiles.All[exportProfile];
        Scene.Write(d.FileName, Export.Glb(scene, rig, profile, groupMaterials: rig.Procedural && profile.MergeMaterials));
        Say("Exported " + d.FileName + " for " + profile.Label + "." + AnimeLook.WriteKitAndTell(d.FileName, profile, rig) + " To change that, export again and use \"Save as type\".");
    }
    void Draw(bool update = false)
    {
        if (update) rig.Update(scene);
        if (Previewing) { UpdatePreview(); return; }
        bool blocked = Blocked(Current);
        View.Sculpting = mode == "Sculpt" && !blocked;
        View.WeightPainting = mode == "Rig" && weightPainting && Current?.Skin != null && !blocked;
        View.TexturePainting = mode == "Materials" && texturePainting && scene.Props.Find(p => p.Id == material) is { } painted && !Blocked(painted);
        View.WeightPaintBone = View.WeightPainting ? bone : "";
        View.Radius = size; View.Mirror = symmetry && !EditingPortrait;
        if (EditingPortrait) View.Hover = null;
        if (View.Sculpting && Current is { } clay)
        {
            if (clay.Skin != null) rig.Posed[clay.Id] = clay.EvaluateShapeKeys(scene, includeActivePreview: true);
            else if (!string.IsNullOrEmpty(clay.ActiveShapeKey))
            {
                var wMat = rig.World[clay.Id];
                rig.Posed[clay.Id] = clay.EvaluateShapeKeys(scene, includeActivePreview: true).Select(v => V.Transform(v, wMat)).ToArray();
            }
        }
        else if (mode == "Model" && !blocked && Current is { ActiveShapeKey.Length: > 0 } shaped && rig.Posed.ContainsKey(shaped.Id))
            rig.Posed[shaped.Id] = shaped.EvaluateShapeKeys(scene, includeActivePreview: true).Select((v, i) => V.Transform(v, rig.ForPoint(shaped, i))).ToArray();
        View.Selected = mode == "Materials" ? material : selected;
        View.ShowRig = mode == "Rig"; View.Bone = bone;
        var (shown, stage) = OnStage(); View.Render(shown, stage);
        queueStudy?.Invoke();
    }
    void Camera(float spin, float tilt)
    {
        View.Spin = spin; View.Tilt = tilt;
        if (mode != "Sculpt") { View.Center = new(0, HasCharacter ? .87f : 0, 0); View.Zoom = 1; }
        Draw(true);
    }
    void Fit()
    {
        if (Previewing) { previewDesign = null; UpdatePreview(); return; }
        var pts = rig.Parts.SelectMany(x => x.World).Concat(rig.Posed.Values.SelectMany(v => v)).Concat(
            scene.Shown().SelectMany(p => HairPoints(p))).ToArray();
        if (pts.Length == 0) { Camera(-.4f, .3f); return; }
        V min = pts.Aggregate(V.Min), max = pts.Aggregate(V.Max);
        View.Center = (min + max) / 2;
        View.Zoom = Math.Clamp(1.75f / Math.Max(.001f, Math.Max(max.Y - min.Y, Math.Max(max.Z - min.Z, max.X - min.X))), .003f, 150);
        Draw();
    }
    IEnumerable<V> HairPoints(Prop p)
    {
        if (p.BuildHair() is not { } hair) return [];
        var transform = mode == "Sculpt" && selected == p.Id && p.Skin != null ? M.Identity : p.HairTransform(rig);
        return hair.Mesh.Points.Select(v => V.Transform(v, transform));
    }
    void CloseUp()
    {
        if (mode == "Sculpt" && Current is { Portrait: not null } or { Blueprint: not null }) { FocusHead(Current!); return; }
        if (!rig.World.TryGetValue("head", out var head)) { Fit(); return; }
        View.Center = head.Translation + new V(0, .07f, 0); View.Zoom = 4.3f; View.Spin = View.Tilt = 0; Draw();
    }
    void ClearFace() { View.Face = View.Vertex = -1; View.SelectedFaces.Clear(); View.SelectedEdges.Clear(); dragShares = null; }
    void Switch(string next)
    {
        if (NeedsPortraitDecision()) return;
        Stop();
        CloseCreatorPanel();
        designingFace = false;
        portraitId = null;
        mode = next; InspectorScroll.ScrollToTop();
        if (Previewing) previewDesign = null;
        if (mode != "Model") reshape = false;
        if (mode != "Model") ClearFace();
        if (mode is "Model" or "Sculpt" && Current == null) selected = FirstObject();
        if (mode == "Character") selected = "";
        Refresh();
        Say(mode switch
        {
            "Rig" => "Drag a hand or foot to pose the limb. Drag empty space to orbit.",
            "Sculpt" => "Drag on the mesh to sculpt. Mirror X works across the object's local centre.",
            "Model" when pickEdges => "Select edges to bevel, bridge or cut them. Shift + drag moves the selected object.",
            "Model" => "Select a face to extrude or inset it. Shift + drag moves the selected object.",
            "Materials" => "Select a surface to tint it. Pick white to remove a texture tint.",
            "Animate" => "Press I to record a pose. Drag a key to change its timing.",
            _ => "Adjust proportions and styling. Choose Materials to tint a surface."
        });
    }
    void Refresh()
    {
        rig.Update(scene);
        if (Current == null) { selected = ""; ClearFace(); }
        if (!rig.World.ContainsKey(bone)) bone = rig.Bones.FirstOrDefault()?.Name ?? "";
        if (!rig.Parts.Any(p => p.Name == material) && !scene.Props.Any(p => p.Id == material))
            material = rig.Parts.FirstOrDefault()?.Name ?? scene.Props.FirstOrDefault()?.Id ?? "";
        frame = scene.Playhead = Math.Clamp(scene.Playhead, 0, scene.End);
        TitleBar(); Modes.Children.Clear(); Tree.Children.Clear();
        foreach (var m in new[] { "Character", "Model", "Sculpt", "Materials", "Rig", "Animate" }) B(Modes, m, () => Switch(m), mode == m).Padding = new(8, 7, 8, 7);
        Section(Tree, "Scene   /   " + (scene.Props.Count + (HasCharacter ? 1 : 0)));
        if (HasCharacter)
        {
            B(Tree, "◇   " + CharacterLabel, () => Switch("Character"), selected == "");
            Text(Tree, $"{rig.Base.Count} bones   ·   {rig.Expressions.Length} shapes", Dim).FontSize = 12;
        }
        ShowObjects();
        if (!HasCharacter && scene.Props.Count == 0) Text(Tree, "Build a figure in Sculpt or add individual shapes in Model.", Dim);
        Section(Tree, "Recovery");
        B(Tree, "Browse autosaves", () =>
        {
            if (!Directory.Exists(recoveryFolder)) { Say("Autosaves start after 45 seconds of unsaved work."); return; }
            var d = new OpenFileDialog { Filter = Filter, InitialDirectory = recoveryFolder };
            if (d.ShowDialog() == true && Leave()) { LoadScene(Scene.Read(File.ReadAllText(d.FileName)), null); dirty = true; TitleBar(); }
        });
        ToolGuide.Text = Previewing ? "Preview    •    Click Build figure to start sculpting" : mode == "Rig" ? "Drag joints to pose    •    Drag empty space to orbit" :
            EditingPortrait ? "Drag to orbit    •    Right drag to pan    •    Wheel to zoom" :
            mode == "Sculpt" && Current != null ? "Alt + drag to orbit    •    Shift to smooth    •    Wheel to zoom" :
            mode == "Model" && reshape ? "Reshape   /   Drag a selected face or point" : "Drag to orbit     •     Right drag to pan     •     Wheel to zoom";
        Inspect(); Timeline(); Draw();
    }
    // Groups folded shut in the list. This only tidies the view, so it is not saved.
    readonly HashSet<string> folded = [];
    // Groups first, then loose objects, with attached objects set in under what they follow.
    void ShowObjects()
    {
        var ids = scene.Props.Select(p => p.Id).ToHashSet();
        var children = scene.Props.ToLookup(p => p.Parent);
        var hidden = scene.HiddenIds();
        void Row(Prop p, int depth)
        {
            var row = new DockPanel { Margin = new(Math.Min(depth, 5) * 12, 0, 0, 0) };
            Tree.Children.Add(row);
            bool locked = scene.IsLocked(p);
            Toggles(row, "this object", hidden.Contains(p.Id), locked,
                () => ToggleHidden(p), () => ToggleLocked(p));
            var name = new TextBlock { Text = p.Name, TextTrimming = TextTrimming.CharacterEllipsis, Width = 86 - Math.Min(depth, 5) * 12 };
            var pick = B(row, "", () => { selected = p.Id; ClearFace(); Switch(mode == "Sculpt" ? "Sculpt" : "Model"); }, p.Id == selected, p.Name);
            pick.Content = name;
            if (hidden.Contains(p.Id)) name.Opacity = .5;
            foreach (var child in children[p.Id]) Row(child, depth + 1);
        }
        var roots = scene.Props.FindAll(p => !ids.Contains(p.Parent));
        foreach (var g in scene.Groups ?? [])
        {
            var row = new DockPanel();
            Tree.Children.Add(row);
            Toggles(row, "everything in this group", g.Hidden, g.Locked,
                () => Change(() => { g.Hidden = !g.Hidden; ClearFace(); }), () => Change(() => { g.Locked = !g.Locked; ClearFace(); }));
            bool shut = folded.Contains(g.Id);
            var open = B(row, "", () => { if (!folded.Remove(g.Id)) folded.Add(g.Id); Refresh(); }, false, g.Name + (shut ? "   Click to show its objects" : "   Click to fold it shut"));
            open.Background = Brushes.Transparent;
            open.Content = new TextBlock { Text = (shut ? "▸  " : "▾  ") + g.Name, TextTrimming = TextTrimming.CharacterEllipsis, Width = 86, Opacity = g.Hidden ? .5 : 1 };
            if (!shut) foreach (var p in roots) if (p.Group == g.Id) Row(p, 1);
        }
        foreach (var p in roots) if (p.Group == null) Row(p, 0);
    }
    // The eye and padlock at the end of a line in the scene list.
    void Toggles(DockPanel row, string what, bool hidden, bool locked, Action hide, Action hold)
    {
        void Add(string symbol, string tip, bool on, Action action)
        {
            var b = B(row, symbol, action, false, tip);
            b.FontFamily = new("Segoe MDL2 Assets"); b.FontWeight = FontWeights.Normal;
            b.Padding = new(5, 7, 5, 7); b.Margin = new(0, 2, 2, 2);
            b.Foreground = on ? Ink("F5B65E") : Dim;
            System.Windows.Automation.AutomationProperties.SetName(b, tip);
            DockPanel.SetDock(b, Dock.Right);
        }
        Add(locked ? "\uE72E" : "\uE785", (locked ? "Unlock " : "Lock ") + what, locked, hold);
        Add(hidden ? "\uED1A" : "\uE7B3", (hidden ? "Show " : "Hide ") + what, hidden, hide);
    }
    void ToggleHidden(Prop p)
    {
        if (!p.Hidden && scene.WhyHidden(p) is { } why) { Say(why + " Show that instead."); return; }
        Change(() => { p.Hidden = !p.Hidden; if (p.Id == selected) ClearFace(); });
        Say(!p.Hidden ? scene.WhyHidden(p) ?? $"\"{p.Name}\" shows again." : $"\"{p.Name}\" is hidden. It is left out of pictures and exports.");
    }
    void ToggleLocked(Prop p)
    {
        if (!p.Locked && scene.WhyLocked(p) is { } why) { Say(why + " Unlock that instead."); return; }
        Change(() => { p.Locked = !p.Locked; if (p.Id == selected) ClearFace(); });
        Say(!p.Locked ? scene.WhyLocked(p) ?? $"\"{p.Name}\" is unlocked." : $"\"{p.Name}\" is locked. It cannot be selected in the view or changed, but still shows and exports.");
    }
}
