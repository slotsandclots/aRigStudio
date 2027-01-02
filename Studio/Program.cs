using System.Windows.Media.Imaging;

namespace Studio;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // No-mouse mode: aRigStudio.exe run instructions.txt carries out the file with no window.
        // What happened is written next to it as instructions.txt.log.txt (Docs/NoMouseMode.md).
        if (args is ["run", ..])
        {
            if (args is not (["run", _] or ["run", _, Session.OutsideOutputOption]) || !File.Exists(args[1])) return 1;
            return Session.RunAndReport(args[1], allowOutsideOutput: args.Length == 3);
        }
        bool check = args.Contains("--check");
        try
        {
            var app = new Application();
            var window = new Editor(check);
            if (check) { window.Check(); return 0; }
            window.WindowState = WindowState.Maximized;
            return app.Run(window);
        }
        catch (Exception e)
        {
            if (check) File.WriteAllText("checks/error.txt", e.ToString());
            else MessageBox.Show(e.ToString(), "aRigStudio");
            return 1;
        }
    }
}
public partial class Editor
{
    partial void CheckClipEditing(Action<string> capture, Action<bool, string> require);
    partial void CheckFight(Action<string> capture, Action<bool, string> require);
    partial void CheckObjectTree(Action<string> capture, Action<bool, string> require);
    partial void CheckDrawHair(Action<string> capture, Action<bool, string> require);
    partial void CheckPaintLayers(Action<string> capture, Action<bool, string> require);
    partial void CheckExpressions(Action<string> capture, Action<bool, string> require);
    partial void CheckPropSettings(Action<string> capture, Action<bool, string> require);
    public void Check()
    {
        Directory.CreateDirectory("checks");
        File.WriteAllText("checks/result.txt", "RUNNING");
        File.WriteAllText("checks/error.txt", "");
        void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
        var folded = M.Lerp(M.Identity, M.CreateRotationZ(MathF.PI), .5f);
        Require(!TryMovePoint(folded, V.Zero, new(.01f, 0, 0), out _), "Unsafe inverted skin edit");
        var polygon = new Prop { Points = [new(0, 0, 0), new(3, 0, 0), new(3, 3, 0), new(2, 3, 0), new(2, 1, 0), new(1, 1, 0), new(1, 3, 0), new(0, 3, 0)], Faces = [[0, 1, 2, 3, 4, 5, 6, 7]] };
        var outline = polygon.Points;
        var area = Polygon.Triangles(polygon, 0).Sum(t => V.Cross(outline[t.b] - outline[t.a], outline[t.c] - outline[t.a]).Length() * .5f);
        Require(Math.Abs(area - 7) < .001f, "Concave polygon area");
        polygon.Subdivide();
        // The boundary smoothing rule rounds the two inside corners by 1/8.
        Require(polygon.Faces.Count == 18 && !polygon.Points.Any(v => v.X > 1.1251f && v.X < 1.8749f && v.Y > 1.01f)
            && Enumerable.Range(0, polygon.Faces.Count).All(i => polygon.Normal(i).Z > 0), "Overlapping concave subdivision");
        try { Scene.Read("""{"Keys":{"1":null}}"""); throw new Exception("Malformed key accepted"); } catch (InvalidDataException) { }
        void Capture(string name)
        {
            var root = (FrameworkElement)Content;
            root.Measure(new Size(1440, 900)); root.Arrange(new Rect(0, 0, 1440, 900)); root.UpdateLayout(); Draw(true); root.UpdateLayout();
            var target = new RenderTargetBitmap(1440, 900, 96, 96, PixelFormats.Pbgra32);
            target.Render(root);
            var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(target));
            using var fileStream = File.Create("checks/" + name + ".png"); png.Save(fileStream);
        }
        Capture("home");
        Require(rig.Bones.Count == 55 && rig.Expressions.Length == 56, "Mira skeleton");
        CloseUp(); Capture("portrait");
        Camera(0, .1f); Switch("Rig"); Capture("rig");
        var target = rig.World["leftHand"].Translation + new V(.08f, .20f, 0);
        DragJoint("leftHand", target); rig.Update(scene);
        Require(V.Distance(target, rig.World["leftHand"].Translation) < .008f, "Dragging a hand did not reach target");
        foreach (string model in new[] { "Aria", "Nova", "Wren", "Mira" })
        {
            LoadScene(new() { Model = model }, null);
            float previous = rig.Parts.First(p => p.Name == "hair").Vertices.Min(v => v.Y);
            scene.Values["hairLength"] = 1.5f; scene.Values["skirtFlare"] = 1.15f;
            Wave(); Go(14); var first = rig.World["rightHand"].Translation;
            Require(rig.Parts.First(p => p.Name == "hair").Vertices.Min(v => v.Y) < previous - .025f, "Unchanged hair");
            Go(19); Require(V.Distance(first, rig.World["rightHand"].Translation) > .01f, "Bone interpolation");
            Edited(false); Require(!scene.Keys.ContainsKey(19), "Unintended key while styling");
            scene.AutoKey = false; Remember();
            scene.Values["r/head/x"] = 42;
            Edited(); Require(scene.Pending && !scene.Keys.ContainsKey(19), "Manual key mode");
            scene = Scene.Read(scene.Pack());
            scene.DiscardPose(); scene.Seek(23);
            Require(scene.Get("r/head/x") == 0 && scene.Get("hairLength") == 1.5f, "Discarded manual rotation survived");
            scene.AutoKey = true;
            var p = Prop.Primitive("Cone"); p.Parent = "leftHand";
            scene.Props.Add(p); scene.Colors["hair"] = "BBDDEE";
            scene.Save("checks/" + model + ".arig");
            var read = Scene.Read(File.ReadAllText("checks/" + model + ".arig"));
            Require(read.Pack() == scene.Pack(), "Project round trip");
            Scene.Write("checks/" + model + ".glb", Export.Glb(read, rig));
        }
        // Start Wren the way her starter button does, with the arms lowered.
        var wren = new Scene { Model = "Wren" };
        wren.Values["r/leftUpperArm/z"] = -65; wren.Values["r/rightUpperArm/z"] = 65;
        LoadScene(wren, null); Camera(0, .1f); Capture("wren");
        Require(scene.Model == "Wren" && rig.Base.Count >= 23 && rig.Parts.Count > 0, "Wren starter");
        CloseUp(); Capture("wren-face");
        Camera(MathF.PI, .1f); Capture("wren-back");
        var beforeIsland = scene.Pack();
        AddIsland(42, 7, 6);
        Require(Current?.Name == "Meadow" && mode == "Model" && View.Zoom < .4f, "Island selection and framing");
        string withIsland = scene.Pack();
        History(undo, redo);
        Require(scene.Pack() == beforeIsland, "Undo island without changing character");
        History(redo, undo);
        Require(scene.Pack() == withIsland, "Redo island");
        LoadScene(Scene.Read(withIsland), null);
        Require(View.Zoom < .4f && View.Tilt > .4f, "Reopen at landscape scale");
        Capture("island");
        LoadScene(new() { Model = "Mira" }, null);
        Switch("Rig");
        var feet = rig.World["rightFoot"].Translation;
        scene.Values["r/leftLowerArm/y"] = 42;
        scene.Key(0);
        Go(12);
        LowerHips(10);
        Require(scene.Keys.ContainsKey(12) && V.Distance(feet, rig.World["rightFoot"].Translation) < .0001f,
            "Keep the feet planted while keying a bend");
        MirrorLimbs("left");
        Require(scene.Get("r/rightLowerArm/y") == -42, "Mirror to right arm");
        Capture("planted-pose");
        History(undo, redo);
        Require(scene.Get("r/rightLowerArm/y") == 0, "Undo mirror");
        HoldFeet();
        Require(scene.Keys.Count == 13, "Plant the feet between two keys");
        History(undo, redo);
        Require(scene.Keys.Count == 2, "Undo foot planting");
        History(undo, redo);
        Require(!scene.Keys.ContainsKey(12) && scene.Get("t/hips/y") == 0, "Undo planted pose");
        // A turnaround sheet of every built-in character, made the way the no-mouse mode makes them.
        foreach (string model in Scene.Starters)
        {
            File.WriteAllLines("checks/sheet-" + model + ".txt", ["new " + model, "sheet sheet-" + model + ".png"]);
            Require(Session.RunAndReport("checks/sheet-" + model + ".txt") == 0, "Turnaround sheet for " + model);
        }
        LoadScene(new() { Model = "Empty" }, null);
        Add(Prop.Primitive("Cube")); ClearFace(); View.Face = 1;
        Change(() => Current!.Extrude(1, .22f, .35f));
        History(undo, redo); Require(Current!.Faces.Count == 6, "Undo");
        History(redo, undo); Require(Current!.Faces.Count == 10, "Redo");
        scene.Joints.Add(new("Pivot", "", default)); Current!.Parent = "Pivot";
        scene.Key(0); scene.Values["r/Pivot/y"] = 90; scene.Key(72); Go(36);
        Require(scene.Get("r/Pivot/y") == 45, "Pose interpolation");
        foreach (string shape in new[] { "Cylinder", "Cone", "Plane", "Sphere" })
        {
            var p = Prop.Primitive(shape); scene.Props.Add(p); scene.Values["t/" + p.Id + "/x"] = scene.Props.Count * .45f;
        }
        Refresh(); Fit(); Capture("model");
        var shapes = Export.Glb(scene, rig);
        var gltf = JsonNode.Parse(shapes.AsSpan(20, BitConverter.ToInt32(shapes, 12)))!;
        foreach (var p in scene.Props.Skip(1))
        {
            var node = gltf["nodes"]!.AsArray().First(n => n!["name"]!.ToString() == p.Name)!;
            Require(Math.Abs(node["translation"]![0]!.GetValue<float>() - scene.Move(p.Id).X) < .0001f, "Lost placement of " + p.Name);
        }
        Scene.Write("checks/Shapes.glb", shapes);
        LoadScene(new() { Model = "Empty" }, null);
        scene.Joints.Add(new("Base", "", new(0, -.18f, 0)));
        scene.Joints.Add(new("Tip", "Base", new(0, .3f, 0)));
        Add(Prop.Primitive("Cylinder")); var mesh = Current!;
        mesh.Skin = Skin.Bind(mesh, rig); rig.Update(scene);
        Require(rig.Posed[mesh.Id].Zip(mesh.Points).All(v => V.Distance(v.First, v.Second) < .00001f), "Bind pose changed");
        scene.Key(0); scene.Values["r/Tip/z"] = 60; scene.Key(24); Go(24);
        Require(V.Distance(mesh.Points[^1], rig.Posed[mesh.Id][^1]) > .05f, "Custom skin did not bend");
        var restored = Scene.Read(scene.Pack()); rig.Update(restored);
        Require(V.Distance(mesh.Points[^1], rig.Posed[mesh.Id][^1]) > .05f, "Lost skin on save");
        Scene.Write("checks/Bound.glb", Export.Glb(restored, rig));
        LoadScene(new() { Model = "Empty" }, null);
        LoadRecipeCharacter("nyx");
        Poses.ShowcaseAnim(scene, rig);
        Switch("Animate");
        Go(24);
        int keyCount = scene.Keys.Count;
        AddHairMotion(false);
        Require(scene.Keys.Count == scene.End + 1 && scene.Playhead == 24, "Hair movement");
        Capture("hair-motion");
        History(undo, redo);
        Require(scene.Keys.Count == keyCount, "Undo hair movement");
        LoadScene(new() { Model = "Mira" }, null);
        Switch("Animate");
        AddGesture("blink", "Blink");
        Go(2);
        Require(scene.Get("f/EYE_Close") == 1, "Blink at frame 2");
        History(undo, redo);
        Require(scene.Keys.Count == 0, "Undo blink");
        AddFaceStudy();
        Go(68);
        Require(scene.ClipCount == 2 && scene.Get("f/EYE_Close_L") == 1, "Face study wink");
        Capture("face-study");
        History(undo, redo);
        Require(scene.ClipCount == 1, "Undo face study");
        AnimatePerformance(() => Performance.Breathe(scene, rig, .8f, Remember), "Breathing");
        AnimatePerformance(() => Performance.Express(scene, rig, "surprise", .7f, Remember), "Surprise");
        AnimatePerformance(() => LipSync.Cues(scene, rig, "0:- 6:A 10:I 14:-", 1, Remember), "Speech");
        Go(6);
        Require(scene.Get("f/MTH_A") == 1 && scene.Get("f/BRW_Surprised") > 0 && scene.Get("r/chest/x") < 0, "Combined performance");
        History(undo, redo);
        Require(scene.Playhead == 0, "Undo speech returns to insertion frame");
        Go(6);
        Require(scene.Get("f/MTH_A") == 0 && scene.Get("f/BRW_Surprised") > 0, "Undo speech alone");
        LoadScene(new() { Model = "Mira" }, null); Wave(); Go(24); Switch("Animate"); Capture("wave");
        Scene.Write("checks/Wave.glb", Export.Glb(scene, rig));
        scene.Save("checks/Wave.arig");
        Capture("final");
        LoadScene(new() { Model = "Empty" }, null);
        LoadRecipeCharacter("lyra");
        scene.Recipe = "user-design-without-external-file";
        float originalHips = scene.Design!.Body.Hips;
        scene.Values["hips"] = .95f;
        RebuildRecipeWithCurves();
        var reopened = Scene.Read(scene.Pack());
        Require(reopened.Design!.Body.Hips == originalHips * .95f, "Lost rebuilt body on save");
        Require(reopened.BuildRig().Procedural, "Lost embedded design");
        History(undo, redo);
        Require(scene.Design!.Body.Hips == originalHips, "Undo body change");
        Poses.ShowcaseAnim(scene, rig);
        Go(24);
        string animation = JsonSerializer.Serialize(scene.Keys);
        ApplyHipAndLegShape(null, null, null, null, 1.04f, 1.12f);
        Require(scene.Design!.Body.Calves == 1.12f && scene.Design.Body.LegLength == 1.04f &&
            JsonSerializer.Serialize(scene.Keys) == animation, "Leg refit with animation");
        History(undo, redo);
        ApplyHipShape(.96f, 1.08f, 1.14f, 1.13f);
        HipPanel();
        Capture("hip-shape");
        ApplyHipShape(.96f, 1.08f, 1.14f, 1.13f);
        var balanced = Scene.Read(scene.Pack());
        Require(balanced.Design!.Body.Hips == 1.08f && balanced.Design.Body.Thighs == 1.13f &&
            balanced.Design.Body.Glutes == 1.14f && balanced.Design.Body.Waist == .96f, "Lost hip adjustments");
        Require(balanced.Playhead == 24 && JsonSerializer.Serialize(balanced.Keys) == animation, "Body refit changed motion");
        History(undo, redo);
        History(undo, redo);
        Require(scene.Design!.Body.Hips == originalHips, "Undo hip adjustment");
        LoadScene(new() { Model = "Mira" }, null);
        CheckClay(Capture, Require);
        CheckClipEditing(Capture, Require);
        CheckFight(Capture, Require);
        CheckObjectTree(Capture, Require);
        CheckMeshTools(Capture, Require);
        CheckPropSettings(Capture, Require);
        CheckDrawHair(Capture, Require);
        CheckPaintLayers(Capture, Require);
        CheckExpressions(Capture, Require);
        LoadScene(new() { Model = "Empty" }, null);
        LoadRecipeCharacter("vesper");
        designingFace = true;
        Inspect(); FrameDesignFace(0);
        var baseline = scene.Design!.Face;
        Change(() => SetDesignFace(baseline with
        {
            EyeTilt = .8f, EyeOpening = -.72f, ChinLength = -.2f, ChinRoundness = .6f,
            Cheeks = .25f, JawWidth = -.22f, LipFullness = .4f, MouthDepth = .5f, MouthCurve = .35f
        }));
        Capture("face-design");
        History(undo, redo);
        Require(scene.Design!.Face.EyeTilt == 0, "Undo design face");
        History(redo, undo);
        Require(scene.Design!.Face.EyeTilt == .8f && scene.Design.Face.MouthDepth == .5f, "Redo design face");
        OpenModelStudy();
        Require(studyWindow?.IsVisible == true, "Model study window");
        studyWindow!.Close();
        FrameDesignFace(-.68f);
        Capture("face-design-quarter");
        scene.Save("checks/Vesper.arig");
        Scene.Write("checks/Vesper.glb", Export.Glb(scene, rig, ExportProfiles.Unreal, groupMaterials: true));
        // The portrait editor stages a copy. Dragging and cancelling must not
        // change the current recipe or add an undo step.
        PortraitDetails(scene.Design!);
        var detail = Inspector.Children.OfType<Slider>().Single(s =>
            System.Windows.Automation.AutomationProperties.GetName(s) == "Iris detail");
        detail.Value = .72;
        Refresh();
        Inspect();
        HipPanel();
        Require(pendingPortrait && Inspector.Children.Contains(detail) && detail.Value == .72,
            "Refreshing the interface discarded the unfinished portrait");
        Require(scene.Design!.Face.Eyes.Detail == 0, "Unapplied portrait leaked into the character");
        Require(!Save(false), "Save should wait for a portrait decision");
        int portraitFrame = frame;
        Go(frame + 1); Play(); Insert(); Switch("Animate");
        Require(frame == portraitFrame && !playing && Inspector.Children.Contains(detail) && !Settle(),
            "Navigation should preserve the unfinished portrait");
        int steps = undo.Count;
        History(undo, redo);
        Require(undo.Count == steps, "Undo discarded an earlier edit during portrait design");
        Capture("portrait-details");
        Inspector.Children.OfType<WrapPanel>().SelectMany(p => p.Children.OfType<Button>())
            .First(b => b.Content as string == "Apply portrait").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(scene.Design.Face.Eyes.Detail == .72f && scene.Design.Face.MouthDepth == .5f, "Apply portrait");
        History(undo, redo);
        Require(scene.Design!.Face.Eyes.Detail == 0 && scene.Design.Face.MouthDepth == .5f, "Undo portrait");
        PortraitDetails(scene.Design);
        Inspector.Children.OfType<Slider>().First().Value = .55;
        Refresh();
        Inspector.Children.OfType<WrapPanel>().SelectMany(p => p.Children.OfType<Button>())
            .First(b => b.Content as string == "Cancel").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(!pendingPortrait && scene.Design.Face.Eyes.Detail == 0, "Cancel should release the draft without changing the face");
        Switch("Sculpt");
        Require(!Previewing && rig.Procedural, "Sculpt replaced the recipe character");
        Switch("Animate");
        var fabrics = Inspector.Children.OfType<WrapPanel>().SelectMany(p => p.Children.OfType<Button>())
            .Select(b => b.Content as string).ToArray();
        Require(new[] { "Light", "Regular", "Stiff" }.All(fabrics.Contains), "Skirt movement controls");
        scene.End = 12;
        scene.Key(0);
        scene.Values["r/hips/y"] = 35;
        scene.Key(12);
        Go(6);
        var source = scene;
        string originalSkirt = scene.Pack();
        var beforeSkirt = Scene.Read(originalSkirt);
        var movedSkirt = SimulateSkirt(originalSkirt, null, SkirtMotion.Fabric.Light);
        Switch("Character");
        Require(!ApplySkirtMotion(source, originalSkirt, movedSkirt), "Late skirt motion replaced a different panel");
        Switch("Animate");
        Go(8);
        Require(!ApplySkirtMotion(source, originalSkirt, movedSkirt), "Late skirt motion overwrote a new playhead");
        Go(6);
        Require(ApplySkirtMotion(source, originalSkirt, movedSkirt) && scene.PhysicsOwned?.Any(SkirtRing.Owns) == true, "Skirt simulation");
        History(undo, redo);
        // Settling Vesper already assigned physics to her hair and tail.
        // Undo must restore exactly the ownership and keys from before the bake.
        Require(scene.Playhead == 6 && scene.Keys.Count == 2 &&
            (scene.PhysicsOwned ?? []).SetEquals(beforeSkirt.PhysicsOwned ?? []) &&
            scene.Keys.All(key => beforeSkirt.Keys[key.Key].SequenceEqual(key.Value)), "Undo skirt movement");
        History(redo, undo);
        Require(scene.Keys.Count == 13 && scene.PhysicsOwned?.Any(SkirtRing.Owns) == true, "Redo skirt movement");
        File.WriteAllText("checks/result.txt", "PASS");
    }
}
