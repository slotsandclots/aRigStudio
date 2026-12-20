namespace Studio;

public partial class Editor
{
    void CheckClay(Action<string> capture, Action<bool, string> require)
    {
        void Views(string name, bool close)
        {
            var plan = Current!.Blueprint!;
            int w = close ? 420 : 520, h = close ? 480 : 920;
            var strip = new int[w * h * 3];
            float[] angles = [0, -.68f, -MathF.PI / 2];
            rig.Update(scene);
            for (int k = 0; k < angles.Length; k++)
            {
                float unit = plan.Scale * plan.Head;
                var view = new Painter
                {
                    Grid = false, Spin = angles[k],
                    Center = new(0, close ? plan.Skull * plan.Scale - .026f * unit : plan.Height / 2, 0),
                    Zoom = (close ? 420 / (.45f * unit) : 850 / plan.Height) / Painter.UnitFor(w, h, 1)
                };
                view.Draw(scene, rig, w, h);
                for (int y = 0; y < h; y++)
                    Array.Copy(view.Rgb, y * w, strip, (y * 3 + k) * w, w);
            }
            Scene.Write($"checks/{name}.png", Png.Write(strip, 3 * w, h));
        }
        void Watertight(Prop p)
        {
            var edges = new Dictionary<(int, int), int>();
            foreach (var f in p.Faces) for (int j = 0; j < f.Length; j++)
            {
                int a = f[j], b = f[(j + 1) % f.Length]; var key = (Math.Min(a, b), Math.Max(a, b));
                edges[key] = edges.GetValueOrDefault(key) + 1;
            }
            require(edges.All(e => e.Value == 2), p.Name + " boundary or nonmanifold edges " + edges.Count(e => e.Value != 2));
            var links = p.Neighbors(); var seen = new HashSet<int>(); var queue = new Queue<int>(); queue.Enqueue(0);
            while (queue.TryDequeue(out int i))
            {
                if (!seen.Add(i)) continue;
                foreach (int j in links[i]) queue.Enqueue(j);
            }
            require(seen.Count == p.Points.Count, "Disconnected shape");
        }
        LoadScene(new() { Model = "Empty" }, null); Switch("Sculpt"); capture("builder");
        require(previewScene.Props.Count == 1 && scene.Props.Count == 0, "Preview changed scene");
        AddClay(design.Create()); Camera(0, 0); capture("sculpt");
        Watertight(Current!);
        OpenPortrait(Current!); capture("face-shape");
        History(undo, redo);
        require(Previewing, "Undo figure creation");
        History(redo, undo);
        require(EditingPortrait, "Redo lost face editing");
        var untouched = Current!.Points.ToArray();
        Change(() => Current!.ShapeFace(new(-.4f, .26f, .35f, .55f, .25f)));
        require(!Current!.Points.SequenceEqual(untouched), "Face shape did not change");
        History(undo, redo);
        require(Current!.Points.SequenceEqual(untouched), "Face shape undo");
        faceTab = "Eyes"; Inspect(); capture("face-eyes");
        Switch("Sculpt"); Fit();
        var prior = Current!.Points.ToArray();
        V projected = View.Project(new V(.074f, 1.23f, 0));
        Point pt = new(projected.X, projected.Y); View.Hover = pt;
        size = 25;
        foreach (var brush in new[] { "Clay", "Carve", "Smooth", "Pinch", "Flatten", "Grab" })
        {
            var p = Current!;
            BeginStroke(p, pt, View.Pick(pt).face, brush, false);
            if (brush == "Grab") Stamp(stroke!, pt, new V(.02f, .01f, 0));
            stroke = null;
            var changed = Enumerable.Range(0, prior.Length).Where(i => p.Points[i] != prior[i]).ToArray();
            require(changed.Length > 0 && changed.All(i => prior[i].Z > 0), brush + " affected back or missed chest");
            require(changed.Any(i => prior[i].X < 0) && changed.Any(i => prior[i].X > 0), brush + " mirror");
            History(undo, redo);
            require(Current!.Points.SequenceEqual(prior), brush + " undo");
        }
        History(redo, undo); View.Hover = null;
        var initialStroke = Current!.Points.ToArray();
        void DrawPath(int parts)
        {
            BeginStroke(Current!, pt, View.Pick(pt).face, "Clay", false);
            for (int i = 0; i < parts; i++)
                ContinueStroke(stroke!, new Point(pt.X, pt.Y + 24d * i / parts), new Point(pt.X, pt.Y + 24d * (i + 1) / parts));
            stroke = null;
        }
        DrawPath(1); var fast = Current.Points.ToArray(); History(undo, redo);
        DrawPath(8); var slow = Current!.Points.ToArray(); History(undo, redo);
        require(Current!.Points.SequenceEqual(initialStroke) && fast.Zip(slow).Max(v => V.Distance(v.First, v.Second)) < .003f, "Stroke spacing");
        var partners = Current!.Pairs();
        require(partners.All(i => i >= 0), "Missing symmetry pair");
        int cheek = Array.FindIndex(prior, v => v.X > .04f && v.Y > 1.5f);
        int other = partners[cheek];
        Current.Points[cheek] += new V(.01f, 0, 0);
        require(Scene.Read(scene.Pack()).Props[0].Pairs()[cheek] == other, "Lost asymmetric pairing");
        Current.Points[cheek] = prior[cheek];
        RigFigure(); require(rig.Bones.Count == 20 && Current!.Skin != null, "Fitted skeleton");
        scene.Key(0); DragJoint("leftHand", rig.World["leftHand"].Translation + new V(-.19f, .21f, .03f)); scene.Key(24);
        scene.Seek(24); Refresh(); capture("fitted");
        var keys = JsonSerializer.Serialize(scene.Keys);
        Switch("Sculpt"); Current!.Subdivide(); Refresh();
        Watertight(Current!); Current!.Check();
        require(keys == JsonSerializer.Serialize(scene.Keys), "Subdivision changed motion");
        scene.Save("checks/Figure.arig");
        LoadScene(Scene.Read(File.ReadAllText("checks/Figure.arig")), null);
        require(Current!.Skin!.Weights.Count == Current.Points.Count, "Skin weight mismatch");
        Scene.Write("checks/Figure.glb", Export.Glb(scene, rig));
        foreach (var profile in new[] { ExportProfiles.Unity, ExportProfiles.Unreal })
            Scene.Write($"checks/Figure-{profile.Id}.glb", Export.Glb(scene, rig, profile));
        var layout = Sheet.Turnaround(scene, rig, 540);
        Scene.Write("checks/Figure-views.png", Png.Write(layout.rgb, layout.w, layout.h));
        scene.RemoveKey(24); scene.Seek(0);
        require(scene.Rotation("leftLowerArm") == Quaternion.Identity, "Removed pose retained");
        scene.Values["r/leftUpperLeg/x"] = 45; rig.Update(scene);
        var bent = rig.Posed[Current.Id]; var original = Current.Points;
        int stretched = 0;
        foreach (var f in Current.Faces) for (int i = 0; i < f.Length; i++)
        {
            int a = f[i], b = f[(i + 1) % f.Length];
            if (V.Distance(bent[a], bent[b]) > 3 * V.Distance(original[a], original[b])) stretched++;
        }
        require(stretched == 0, "Overstretched leg edges " + stretched);
        LoadScene(new() { Model = "Empty" }, null); AddClay(design.Create(true)); capture("study"); Watertight(Current!);
        OpenPortrait(Current!); capture("head-front");
        Current!.ShapeFace(new(-.4f, .26f, .25f, .38f, .35f));
        Current.Paint = new(Tilt: .5f, Color: 0x357ed6, Smile: .7f, Part: .5f);
        faceTab = "Color"; Inspect(); Camera(-.68f, 0); capture("head-quarter");
        Camera(-MathF.PI / 2, 0); capture("head-profile");
        scene.Save("checks/Portrait.arig");
        Scene.Write("checks/Portrait.glb", Export.Glb(scene, rig));
        LoadScene(new() { Model = "Empty" }, null);
        design = new(1.76f, .89f, .9f, .92f, 1.12f) { Waist = .91f, Hips = 1.12f, Chest = 1.06f, Arms = .89f, Thighs = 1.09f };
        bodyDetails = true; Switch("Sculpt"); Camera(-.38f, .03f); capture("body-shape");
        AddClay(design.Create()); OpenPortrait(Current!);
        faceTab = "Eyes"; Inspect(); Camera(-.52f, 0); capture("dancer");
        OpenPortrait(Current!, "Hair");
        Change(() => Current!.Hair = new());
        capture("hair-front"); Camera(-.64f, .02f); capture("hair-waves");
        History(undo, redo); require(Current!.Hair == null, "Undo hair");
        History(redo, undo); require(Current!.Hair != null, "Redo hair");
        Current!.Hair = new(.6f, .84f, -.55f, 1.11f, .9f, 0xece6fa, 0x49549b);
        Current.Paint = Current.Paint with { Color = 0x357ed6 };
        Inspect(); Camera(-.45f, .04f); capture("hair-cascade");
        RigFigure();
        scene.Key(0); scene.Values["r/head/y"] = 30; scene.Key(24); scene.Seek(24); Refresh();
        scene.Save("checks/Cascade.arig");
        Scene.Write("checks/Cascade.glb", Export.Glb(scene, rig));
        Switch("Sculpt"); OpenPortrait(Current!, "Hair"); capture("hair-rest");
        Switch("Rig"); rig.Update(scene);
        var sheet = Sheet.Turnaround(scene, rig, 540);
        Scene.Write("checks/hair-views.png", Png.Write(sheet.rgb, sheet.w, sheet.h));
        LoadScene(new() { Model = "Empty" }, null);
        AddClay(Figure.Iris.Create());
        Current!.Hair = new(.49f, .93f, .23f, 1, .74f, 0x373158, 0x7961a0);
        Current.Paint = new(Opening: .79f, EyeWidth: .97f, Tilt: .39f, Iris: .94f, Brow: -.18f,
            Lashes: 1.19f, Color: 0x8d5dba, Smile: .82f, Part: .68f, Blush: .48f);
        Current.ShapeFace(new(-.18f, .18f, .14f, .14f, .35f, ChinWidth: -.19f, ChinDepth: .1f));
        Watertight(Current);
        RigFigure();
        scene.Values["r/leftUpperArm/z"] = -69;
        scene.Values["r/rightUpperArm/z"] = 69;
        var style = Current.Hair;
        Current.Hair = null;
        Views("jaw-views", true);
        Views("body-views", false);
        Current.Hair = style;
        Views("Iris-portrait", true);
        Views("Iris", false);
        scene.Save("checks/Iris.arig");
        Scene.Write("checks/Iris.glb", Export.Glb(scene, rig));
        foreach (var profile in new[] { ExportProfiles.Unity, ExportProfiles.Unreal })
            Scene.Write($"checks/Iris-{profile.Id}.glb", Export.Glb(scene, rig, profile));
        foreach (var bp in new[] { new Figure(1.25f, .82f, .79f, .86f, .78f), new Figure(2.15f, 1.4f, 1.18f, 1.23f, 1.18f) })
            Watertight(bp.Create());
        var ball = Prop.Primitive("Sphere"); ball.Subdivide(); ball.Subdivide(); Watertight(ball);
    }
}
