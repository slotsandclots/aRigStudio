using System.Globalization;
namespace Studio;

// Posing helpers shared by the editor (dragging a wrist) and the no-mouse mode.
public static class Posing
{
    // Rotate around the joint in its parent's coordinate system. A hand or foot also
    // drives the upper limb, so a reach can fold the elbow or knee without stretching.
    public static void Reach(Scene scene, Rig rig, string name, V target)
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
            // A foot can be asked to go far round from where the leg points now, as in a kick. The knee
            // has to come round with it, or it ends up behind the leg.
            if (name.EndsWith("Foot")) bend = Bend(rig, upper.Name, a, b, c, axis);
            if (bend.LengthSquared() < .000001f)
            {
                V pole = name.EndsWith("Foot") ? V.UnitZ : -V.UnitY;
                bend = pole - axis * V.Dot(pole, axis);
                if (bend.LengthSquared() < .000001f) bend = V.Cross(axis, V.UnitX);
            }
            V elbow = a + x * axis + V.Normalize(bend) * MathF.Sqrt(MathF.Max(0, l * l - x * x));
            Aim(scene, rig, upper, b, elbow);
            rig.Stand(scene);
            target = a + d * axis;
        }
        Aim(scene, rig, middle, rig.World[name].Translation, target);
    }
    // Which way the elbow or knee points once the limb lies along a new line from shoulder or hip.
    // It keeps to its own side as the limb swings there by the shortest way. A nearly straight limb
    // barely says which way it bends, so the way a real one does helps out.
    internal static V Bend(Rig rig, string upper, V a, V b, V c, V axis)
    {
        if (V.DistanceSquared(a, c) < 1e-10f) return default;
        V was = V.Normalize(c - a);
        V front = V.Transform(upper.EndsWith("Leg", StringComparison.Ordinal) ? V.UnitZ : -V.UnitZ, Turns.Of(rig.World[upper]));
        V bend = b - a - was * V.Dot(b - a, was);
        // A limb that is clearly bent needs no help, or every further reach would turn it a little more.
        float size = V.Distance(a, b);
        bend += front * Math.Max(0, .1f * size - bend.Length());
        bend = V.Transform(bend - was * V.Dot(bend, was), SpringSolver.FromToRotation(was, axis));
        return bend - axis * V.Dot(bend, axis);
    }
    internal static void Aim(Scene scene, Rig rig, Joint pivot, V from, V to)
    {
        V center = rig.World[pivot.Name].Translation;
        if (!M.Invert(rig.Parent(pivot.Parent), out var inverse)) return;
        V a = V.TransformNormal(from - center, inverse), b = V.TransformNormal(to - center, inverse);
        if (Math.Min(a.LengthSquared(), b.LengthSquared()) < 1e-10f) return;
        a = V.Normalize(a); b = V.Normalize(b);
        var turn = new Quaternion(V.Cross(a, b), 1 + V.Dot(a, b));
        if (turn.LengthSquared() < 1e-9f) return;
        var m = M.CreateFromQuaternion(Quaternion.Normalize(turn * scene.Rotation(pivot.Name)));
        SetRotation(scene, pivot.Name, m);
    }
    internal static void SetRotation(Scene scene, string joint, M m)
    {
        float pitch = MathF.Asin(Math.Clamp(-m.M32, -1, 1));
        float yaw = MathF.Atan2(m.M31, m.M33), roll = MathF.Atan2(m.M12, m.M22);
        if (Math.Abs(m.M32) > .999999f) { yaw = MathF.Atan2(-m.M13, m.M11); roll = 0; }
        var angles = new V(pitch, yaw, roll) * (180 / MathF.PI);
        for (int i = 0; i < 3; i++) scene.Values["r/" + joint + "/" + "xyz"[i]] = angles[i];
    }
    // The example clip behind "Load wave example".
    public static void Wave(Scene scene, bool smile)
    {
        scene.Keys.Clear(); scene.End = 72; scene.Clip = "Wave";
        foreach (int f in new[] { 0, 14, 24, 34, 44, 54, 72 })
        {
            bool rest = f == 0 || f == 72;
            scene.Values["r/leftUpperArm/z"] = -66;
            scene.Values["r/rightUpperArm/z"] = rest ? 65 : 12;
            scene.Values["r/rightLowerArm/z"] = rest ? 0 : f is 24 or 44 ? -119 : -82;
            scene.Values["r/rightHand/z"] = rest ? 0 : f is 24 or 44 ? -12 : 16;
            scene.Values["r/head/z"] = rest ? 0 : 7;
            if (smile) scene.Values["f/ALL_Joy"] = rest ? 0 : .8f;
            scene.Key(f);
        }
        scene.Seek(0);
    }
    // Straightening bent legs must also undo the pelvis drop. Keep the root placement.
    public static void Rest(Scene scene, Rig rig, bool relaxed)
    {
        foreach (var j in rig.Base.Count > 0 ? rig.Base : rig.Bones)
            foreach (char a in "xyz") scene.Values.Remove("r/" + j.Name + "/" + a);
        foreach (char a in "xyz") scene.Values.Remove("t/hips/" + a);
        if (relaxed) { scene.Values["r/leftUpperArm/z"] = -65; scene.Values["r/rightUpperArm/z"] = 65; }
    }
}

// Pictures of the whole scene from fixed sides, for looking a character over without the editor.
public static class Sheet
{
    public static readonly (string Name, string Label, float Spin, float Tilt)[] Views =
    [
        ("front", "FRONT", 0, 0),
        ("left", "LEFT SIDE", -MathF.PI / 2, 0),
        ("back", "BACK", MathF.PI, 0),
        ("right", "RIGHT SIDE", MathF.PI / 2, 0),
        ("above", "FROM ABOVE", 0, MathF.PI / 2),
        ("below", "FROM BELOW", 0, -MathF.PI / 2),
        ("face", "FACE", 0, 0),
        ("threequarter", "THREE-QUARTER", -.6f, .13f)
    ];
    // Measure once per picture or sheet. Hair belongs to its subject, never to scene.Props.
    static (V[] All, V[]? Head) Points(Scene scene, Rig rig)
    {
        var pts = rig.Parts.SelectMany(p => p.World).Concat(rig.Posed.Values.SelectMany(v => v)).ToList();
        var subject = scene.Model == "Empty" ? scene.Shown().Find(p => p.Portrait != null) : null;
        var head = subject == null ? null : rig.Posed[subject.Id].Where((_, i) => subject.FaceAnchors![i].Y > -.17f).ToList();
        foreach (var owner in scene.Shown())
        {
            if (owner.Hair is not { Visible: true } || owner.BuildHair() is not { } hair) continue;
            var transform = owner.HairTransform(rig);
            var strands = hair.Mesh.Points.Select(v => V.Transform(v, transform)).ToArray();
            pts.AddRange(strands);
            if (owner != subject || head is not { Count: > 0 }) continue;
            // Include the crown and sides down to the chin, even when the head tilts.
            var up = V.TransformNormal(V.UnitY, owner.FaceBasis * transform);
            float chin = head.Min(v => V.Dot(v, up));
            head.AddRange(strands.Where(v => V.Dot(v, up) >= chin));
        }
        if (pts.Count == 0)
            throw new InvalidOperationException(scene.Props.Count > 0 ? "Everything in this scene is hidden. Show an object first." : "There is nothing to show yet. Start a character or add a mesh first.");
        return (pts.ToArray(), head?.ToArray());
    }
    // The picture scale (pixels per metre) that fits everything into the panel from this side,
    // and the spot to aim at so it sits in the middle.
    static (float unit, V center) Fit(V[] pts, float spin, float tilt, int w, int h, int top)
    {
        var camera = Painter.Camera(spin, tilt);
        V middle = (pts.Aggregate(V.Min) + pts.Aggregate(V.Max)) / 2;
        V low = new(float.MaxValue), high = new(float.MinValue);
        foreach (var p in pts)
        {
            var v = V.TransformNormal(p - middle, camera);
            low = V.Min(low, v); high = V.Max(high, v);
        }
        float unit = Math.Min((w - 28) / Math.Max(.001f, high.X - low.X), (h - top - 24) / Math.Max(.001f, high.Y - low.Y));
        V shift = V.TransformNormal(new V((low.X + high.X) / 2, (low.Y + high.Y) / 2, 0), M.Transpose(camera));
        return (unit, middle + shift);
    }
    static int[] Panel(Scene scene, Rig rig, (V[] All, V[]? Head) points, string view, int w, int h, float? unit, bool label)
    {
        var (name, text, spin, tilt) = Views.FirstOrDefault(v => v.Name == view);
        if (name == null) throw new InvalidOperationException($"Unknown view \"{view}\". Use one of: {string.Join(", ", Views.Select(v => v.Name))}.");
        var pts = points.All;
        int top = label ? 34 : 0;
        var (fitted, center) = Fit(pts, spin, tilt, w, h, top);
        if (view == "face")
        {
            if (points.Head is { } skull)
            {
                if (skull.Length > 0) (fitted, center) = Fit(skull, spin, tilt, w, h, top);
            }
            else
            {
                V low = pts.Aggregate(V.Min), high = pts.Aggregate(V.Max);
                float size = rig.World.ContainsKey("head") ? .30f : Math.Max(.05f, (high.Y - low.Y) * .2f);
                center = rig.World.TryGetValue("head", out var head) ? head.Translation + new V(0, .07f, 0) : new((low.X + high.X) / 2, high.Y - size / 2, 0);
                fitted = Math.Min(w - 28, h - top - 24) / size;
            }
        }
        float scale = unit ?? fitted;
        var canvas = new Painter { Spin = spin, Tilt = tilt, Grid = false, Zoom = scale / Painter.UnitFor(w, h, 1) };
        // Lower the aim so the picture sits under the label.
        canvas.Center = center + V.TransformNormal(new V(0, top / 2f / scale, 0), M.Transpose(Painter.Camera(spin, tilt)));
        canvas.Draw(scene, rig, w, h);
        if (label) Letters.Draw(canvas.Rgb, w, text, 12, 10, 2, 0xdfe6f2);
        return canvas.Rgb;
    }
    public static int[] Picture(Scene scene, Rig rig, string view, int w, int h) =>
        Panel(scene, rig, Points(scene, rig), view, w, h, null, false);
    // Front, left, back and right in the top row at one shared scale; above, below, the face
    // and a three-quarter view underneath.
    public static (int[] rgb, int w, int h) Turnaround(Scene scene, Rig rig, int panelHeight = 720)
    {
        int ph = Math.Clamp(panelHeight, 200, 2000), pw = ph * 3 / 5;
        var points = Points(scene, rig);
        float Shared(params string[] names) => names.Min(n => { var v = Views.First(x => x.Name == n); return Fit(points.All, v.Spin, v.Tilt, pw, ph, 34).unit; });
        float body = Shared("front", "left", "back", "right"), plan = Shared("above", "below");
        int w = pw * 4, h = ph * 2;
        var sheet = new int[w * h];
        for (int i = 0; i < Views.Length; i++)
        {
            string name = Views[i].Name;
            var panel = Panel(scene, rig, points, name, pw, ph, i < 4 ? body : i < 6 ? plan : null, true);
            int left = i % 4 * pw, top = i / 4 * ph;
            for (int y = 0; y < ph; y++) Array.Copy(panel, y * pw, sheet, (top + y) * w + left, pw);
            // A thin divider on the panel's left and top edges.
            if (left > 0) for (int y = 0; y < ph; y++) sheet[(top + y) * w + left] = 0x161623;
            if (top > 0) Array.Fill(sheet, 0x161623, top * w + left, pw);
        }
        return (sheet, w, h);
    }
}

// A small built-in alphabet for the labels on a turnaround sheet. Capital letters, digits,
// hyphen and full stop; five dots wide and seven tall.
static class Letters
{
    const string Order = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-.";
    static readonly string[] Dots =
    [
        "01110100011000111111100011000110001", "11110100011000111110100011000111110", "01110100011000010000100001000101110",
        "11110100011000110001100011000111110", "11111100001000011110100001000011111", "11111100001000011110100001000010000",
        "01110100011000010111100011000101111", "10001100011000111111100011000110001", "01110001000010000100001000010001110",
        "00111000100001000010000101001001100", "10001100101010011000101001001010001", "10000100001000010000100001000011111",
        "10001110111010110101100011000110001", "10001110011010110011100011000110001", "01110100011000110001100011000101110",
        "11110100011000111110100001000010000", "01110100011000110001101011001001101", "11110100011000111110101001001010001",
        "01111100001000001110000010000111110", "11111001000010000100001000010000100", "10001100011000110001100011000101110",
        "10001100011000110001100010101000100", "10001100011000110101101011101110001", "10001100010101000100010101000110001",
        "10001100010101000100001000010000100", "11111000010001000100010001000011111",
        "01110100011001110101110011000101110", "00100011000010000100001000010001110", "01110100010000100010001000100011111",
        "11110000010000101110000010000111110", "00010001100101010010111110001000010", "11111100001111000001000011000101110",
        "00110010001000011110100011000101110", "11111000010001000100010000100001000", "01110100011000101110100011000101110",
        "01110100011000101111000010001001100", "00000000000000011111000000000000000", "00000000000000000000000000110001100"
    ];
    public static void Draw(int[] rgb, int width, string text, int x, int y, int size, int color)
    {
        foreach (char ch in text.ToUpperInvariant())
        {
            int glyph = Order.IndexOf(ch);
            if (glyph >= 0)
                for (int i = 0; i < 35; i++)
                {
                    if (Dots[glyph][i] != '1') continue;
                    for (int dy = 0; dy < size; dy++) for (int dx = 0; dx < size; dx++)
                    {
                        int px = x + i % 5 * size + dx, py = y + i / 5 * size + dy;
                        if (px >= 0 && px < width && py >= 0 && (py * width + px) < rgb.Length) rgb[py * width + px] = color;
                    }
                }
            x += 6 * size;
        }
    }
}

// The no-mouse mode: carries out a list of plain instructions, one per line, on a project.
// Docs/NoMouseMode.md describes every instruction.
public sealed partial class Session
{
    public Scene Scene = new() { Model = "Empty" };
    public Rig Rig = new("Empty");
    public string Folder = Directory.GetCurrentDirectory();
    public bool AllowOutsideOutput { get; init; }
    public const string OutsideOutputOption = "--allow-outside-output";
    public readonly List<string> Log = [];
    readonly UndoSteps undo = new(int.MaxValue, 256_000_000);
    static readonly CultureInfo Plain = CultureInfo.InvariantCulture;

    // The same settings, limits and joints as the sliders under Character in the editor.
    static readonly (string Name, string[] Joints, string Axes, float Low, float High)[] Proportions =
    [
        ("height", ["root"], "y", .75f, 1.25f),
        ("build", ["root"], "xz", .7f, 1.35f),
        ("headSize", ["head"], "xyz", .75f, 1.3f),
        ("armLength", ["leftUpperArm", "rightUpperArm"], "x", .75f, 1.25f),
        ("legWidth", ["leftUpperLeg", "rightUpperLeg"], "xz", .75f, 1.25f),
        ("handSize", ["leftHand", "rightHand"], "xyz", .7f, 1.4f)
    ];
    static readonly (string Name, string Key, float Low, float High)[] Styling =
    [
        ("chest", "chest", .85f, 1.3f),
        ("waist", "waist", .8f, 1.2f),
        ("hips", "hips", .85f, 1.3f),
        ("hairLength", "hairLength", .6f, 2.1f),
        ("hairVolume", "hairWidth", .97f, 1.22f),
        ("skirtLength", "skirtLength", .85f, 1.75f),
        ("skirtFlare", "skirtFlare", .9f, 1.45f)
    ];
    public static IEnumerable<string> Settings => Proportions.Select(p => p.Name).Concat(Styling.Select(s => s.Name));
    internal static string Simple(string s) => s.Replace("-", "").Replace("_", "").Replace(" ", "").ToLowerInvariant();
    internal static bool Same(string a, string b) => Simple(a) == Simple(b);
    internal static InvalidOperationException Problem(string message) => new(message);
    internal static float Number(string word)
    {
        if (!float.TryParse(word.TrimEnd('%'), NumberStyles.Float, Plain, out float v) || !float.IsFinite(v)) throw Problem($"\"{word}\" is not a number.");
        return word.EndsWith('%') ? v / 100 : v;
    }
    internal void Say(string message) => Log.Add(message);
    internal string PathOf(string name) => Path.GetFullPath(Path.Combine(Folder, name));
    // Reads can reference a shared asset library. Only the caller can widen the output boundary.
    internal string OutputPath(string name)
    {
        string path = PathOf(name);
        if (AllowOutsideOutput) return path;
        string root = Path.GetFullPath(Folder);
        string prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        if (!path.StartsWith(prefix, StringComparison.Ordinal) || path.Length == prefix.Length)
            throw Problem($"Save inside the instructions folder. For trusted jobs only, launch with {OutsideOutputOption}.");

        // GetFullPath resolves dots but not symbolic links or Windows junctions.
        string current = root;
        foreach (string part in path[prefix.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            if (OperatingSystem.IsWindows() && (part.Contains(':') || part.EndsWith(' ') || part.EndsWith('.')))
                throw Problem("Choose a plain Windows file or folder name for output.");
            current = Path.Combine(current, part);
            try
            {
                if (File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
                    throw Problem("Save directly in the instructions folder or a subfolder without links or junctions.");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
        return path;
    }
    internal void Remember() => undo.Push(Scene.Pack());
    internal void LoadRig(Scene next, Rig rig)
    {
        rig.Update(next);
        Scene = next; Rig = rig;
    }
    partial void RunRenderCommand(string[] w, string rest, ref bool handled);
    partial void RunRecipeCommand(string[] w, string rest, ref bool handled);
    partial void RunRigCommand(string[] w, string rest, ref bool handled);
    partial void RunModelingCommand(string[] w, string rest, ref bool handled);
    partial void RunEdgeCommand(string[] w, string rest, ref bool handled);
    partial void RunCutCommand(string[] w, string rest, ref bool handled);
    partial void RunReshapeCommand(string[] w, string rest, ref bool handled);
    partial void RunPropCommand(string[] w, string rest, ref bool handled);
    partial void RunMotionCommand(string[] w, string rest, ref bool handled);
    partial void RunPlaceCommand(string[] w, string rest, ref bool handled);
    partial void RunClipCommand(string[] w, string rest, ref bool handled);
    partial void RunObjectCommand(string[] w, string rest, ref bool handled);
    partial void RunDrawHairCommand(string[] w, string rest, ref bool handled);
    partial void RunPaintLayerCommand(string[] w, string rest, ref bool handled);
    partial void RunExpressionCommand(string[] w, string rest, ref bool handled);
    partial void RunStageCommand(string[] w, string rest, ref bool handled);
    partial void RunHoldCommand(string[] w, string rest, ref bool handled);
    partial void DescribeClips();
    partial void DescribeObjects();
    void Load(Scene next)
    {
        LoadRig(next, next.BuildRig(Folder));
    }
    // A pose change is recorded at the current frame when the project already has an animation,
    // as the editor does with Auto key on.
    internal void Posed()
    {
        if (Scene.Keys.Count > 0) Scene.Key(Scene.Playhead);
        Rig.Update(Scene);
    }
    internal void NeedCharacter(string what)
    {
        if (Scene.Model == "Empty" && Scene.Recipe == null && Rig.Base.Count == 0)
            throw Problem($"{what} needs a built-in character. Start with: new Mira");
    }
    // Which hand an instruction means, after checking this character has fingers to move.
    bool HandSide(string word)
    {
        if (!Same(word, "left") && !Same(word, "right")) throw Problem("Say which hand first: left or right.");
        bool left = Same(word, "left");
        if (!Hands.Has(Rig, left)) throw Problem("This character's hands have no finger joints yet, so there is nothing to curl. Mira has them.");
        return left;
    }
    internal string Joint(string word) => Rig.Bones.FirstOrDefault(b => Same(b.Name, word))?.Name
        ?? throw Problem($"There is no joint called \"{word}\". Joints: {string.Join(", ", Rig.Bones.Select(b => b.Name))}.");

    public void RunFile(string path)
    {
        path = Path.GetFullPath(path);
        Folder = Path.GetDirectoryName(path)!;
        int number = 0;
        foreach (string line in File.ReadAllLines(path))
        {
            number++;
            try { Run(line); }
            catch (Exception e) when (e is InvalidOperationException or InvalidDataException or IOException or FormatException or UnauthorizedAccessException)
            {
                throw new InvalidOperationException($"Line {number} ({line.Trim()}): {e.Message}");
            }
        }
    }
    public void Run(string line)
    {
        var w = line.Split('#')[0].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (line.TrimStart().StartsWith('#') || w.Length == 0) return;
        // Colours are written with a leading #, so only treat # as a comment at the start of a word after a space.
        w = SplitWords(line);
        string rest = string.Join(' ', w.Skip(1));
        void Count(int low, int high, string usage)
        {
            if (w.Length - 1 < low || w.Length - 1 > high) throw Problem("Write it like this: " + usage);
        }
        switch (w[0].ToLowerInvariant())
        {
            case "figure":
                StartFigure(w);
                break;
            case "fit":
                Count(0, 0, "fit");
                FitFigure();
                break;
            case "shape":
            case "paint":
                EditPortrait(w);
                break;
            case "hair":
                EditHair(w);
                break;
            case "new":
                Count(1, 1, "new Mira");
                string model = Scene.Starters.Append("Empty").FirstOrDefault(m => Same(m, w[1]))
                    ?? throw Problem($"There is no built-in character called \"{w[1]}\". Use one of: {string.Join(", ", Scene.Starters)}, or Empty.");
                Remember(); ForgetSelection();
                var fresh = new Scene { Model = model };
                Load(fresh);
                if (model != "Empty") { Posing.Rest(Scene, Rig, true); Rig.Update(Scene); }
                Say($"Started a new {model} scene.");
                break;
            case "open":
                Count(1, 99, "open my-character.arig");
                string project = PathOf(rest);
                var opened = Scene.Read(File.ReadAllText(project));
                var openedRig = opened.BuildRig(Path.GetDirectoryName(project));
                Remember(); ForgetSelection();
                LoadRig(opened, openedRig);
                Say($"Opened {rest} ({Scene.Model}).");
                break;
            case "set":
                Count(2, 2, "set hairLength 1.3");
                NeedCharacter("set");
                Remember(); Set(w[1], Number(w[2]));
                break;
            case "reset":
                Count(1, 1, "reset hairLength   (or: reset all)");
                NeedCharacter("reset");
                Remember(); Reset(w[1]);
                break;
            case "color":
            case "colour":
                Count(2, 2, "color hair #7D3A2C   (or: color hair original)");
                if (!Rig.Parts.Any(p => Same(p.Name, w[1])) && Scene.Props.Find(p => Same(p.Name, w[1])) is { } tinted) NeedUnlocked(tinted);
                Remember(); Colour(w[1], w[2]);
                break;
            case "face":
                NeedCharacter("face");
                Remember(); Face(w.Skip(1).ToArray());
                break;
            case "turn":
                Count(4, 4, "turn head 0 20 0   (degrees around x, y and z)");
                Remember();
                string turned = Joint(w[1]);
                for (int i = 0; i < 3; i++) Scene.Values["r/" + turned + "/" + "xyz"[i]] = Math.Clamp(Number(w[2 + i]), -180, 180);
                SpringSolver.MarkAuthored(Scene, [turned]);
                Posed(); Say($"Turned {turned}.");
                break;
            case "raise":
                Count(2, 2, "raise left 90   (lifts that arm from straight out to the side; 90 is straight up, -70 is down by the side)");
                if (!Same(w[1], "left") && !Same(w[1], "right")) throw Problem("Use: raise left 90   or   raise right 90");
                string which = w[1].ToLowerInvariant(), arm = Joint(which + "UpperArm");
                float asked = Number(w[2]);
                // The collarbone only shares the lift when it is the joint the arm hangs from.
                string above = Rig.Bones.First(b => b.Name == arm).Parent;
                string? shoulder = Same(above, which + "Shoulder") ? above : null;
                Remember();
                float lift = Scene.RaiseArm(which == "left", asked, arm, shoulder);
                Posed();
                Say($"Raised the {which} arm to {lift:0.#}" + (lift != asked ? $" (the furthest it goes; you asked for {asked:0.#})" : "") + (shoulder != null ? ", with the shoulder sharing the lift." : "."));
                break;
            case "curl":
            {
                Count(3, 3, "curl left index 0.5   (0 is straight, 1 is fully closed; fingers: thumb, index, middle, ring, little, or all)");
                bool left = HandSide(w[1]);
                string[] fingers = Same(w[2], "all") ? Hands.Fingers : [Hands.Fingers.FirstOrDefault(f => Same(f, w[2]) || Same(w[2], "pinky") && f == "Little")
                    ?? throw Problem($"There is no finger called \"{w[2]}\". Fingers: thumb, index, middle, ring, little, or all.")];
                float amount = Number(w[3]);
                if (amount < 0 || amount > 1) throw Problem("A curl goes from 0 (straight) to 1 (fully closed).");
                if (fingers.Length == 1 && Hands.Joints(Rig, left, fingers[0]).Length == 0) throw Problem($"This character's {Hands.Side(left)} hand has no joints for that finger.");
                Remember();
                foreach (string finger in fingers) Hands.Curl(Scene, Rig, left, finger, amount);
                Posed(); Say($"Curled the {Hands.Side(left)} {(fingers.Length > 1 ? "fingers" : fingers[0].ToLowerInvariant() + (fingers[0] == "Thumb" ? "" : " finger"))} to {amount:0.##}.");
                break;
            }
            case "grip":
            {
                Count(2, 2, "grip left fist   (grips: " + string.Join(", ", Hands.Grips) + ")");
                bool left = HandSide(w[1]);
                if (!Hands.Grips.Any(g => Same(g, w[2]))) throw Problem($"There is no grip called \"{w[2]}\". Grips: {string.Join(", ", Hands.Grips)}.");
                Remember();
                Hands.Grip(Scene, Rig, left, w[2]);
                Posed(); Say($"Set the {Hands.Side(left)} hand to {w[2].ToLowerInvariant()}.");
                break;
            }
            case "reach":
                Remember(); Reach(w);
                break;
            case "save-pose":
                Count(1, 99, "save-pose salute.arigpose");
                SavedPose.Capture(Scene, Rig).Save(OutputPath(rest));
                Say($"Saved pose to {rest}.");
                break;
            case "apply-pose":
            case "blend-pose":
                ApplySavedPose(w);
                break;
            case "pose":
                Count(1, 1, "pose relax   (or: pose t)");
                if (!PlantedPose.Available(Rig)) NeedCharacter("pose");
                bool relaxed = Same(w[1], "relax") || Same(w[1], "relaxed");
                if (relaxed || Same(w[1], "t") || Same(w[1], "tpose"))
                {
                    Remember(); Posing.Rest(Scene, Rig, relaxed); Posed();
                    Say(relaxed ? "Arms lowered, everything else straight." : "T-pose.");
                    break;
                }
                {
                    bool handledPose = false;
                    RunRigCommand(w, rest, ref handledPose);
                    if (handledPose) break;
                }
                throw Problem("Use: pose relax   or   pose t");
            case "wave":
                Count(0, 0, "wave");
                NeedCharacter("wave");
                Remember(); Posing.Wave(Scene, Rig.Expressions.Length > 0); Rig.Update(Scene);
                Say("Loaded the wave example (frames 0 to 72).");
                break;
            case "frame":
                Count(1, 1, "frame 24");
                Remember();
                int frame = (int)Number(w[1]);
                if (frame < 0 || frame > Scene.End) throw Problem($"Frames run from 0 to {Scene.End}.");
                Scene.Seek(frame); Scene.Playhead = frame; Rig.Update(Scene);
                Say($"At frame {frame}.");
                break;
            case "key":
                Count(0, 1, "key   (or: key 24)");
                Remember();
                int at = w.Length > 1 ? (int)Number(w[1]) : Scene.Playhead;
                if (at < 0 || at > Scene.End) throw Problem($"Frames run from 0 to {Scene.End}.");
                Scene.Key(at); Scene.Playhead = at;
                Say($"Recorded the pose at frame {at}.");
                break;
            case "undo":
                Count(0, 1, "undo   (or: undo 3)");
                int steps = w.Length > 1 ? (int)Number(w[1]) : 1;
                if (steps < 1 || steps > undo.Count) throw Problem($"There {(undo.Count == 1 ? "is 1 change" : $"are {undo.Count} changes")} to undo.");
                string back = "";
                for (int i = 0; i < steps; i++) back = undo.Pop();
                var earlier = Scene.Read(back);
                if (earlier.SameCharacter(Scene) || HairEdit.Refit(Rig, Scene, earlier) != null) { Scene = earlier; Rig.Update(Scene); } else Load(earlier);
                Say(steps == 1 ? "Undid the last change." : $"Undid the last {steps} changes.");
                break;
            case "save":
                Count(1, 99, "save my-character.arig");
                Directory.CreateDirectory(Path.GetDirectoryName(OutputPath(rest))!);
                Scene.Save(OutputPath(rest));
                Say("Saved " + rest);
                break;
            case "export":
                Count(1, 99, "export my-character.glb   (or: export my-character.glb for unreal)");
                // "1.0" right after the file name asks for the newer kind of avatar file, and
                // everything after "by" is the author written inside it.
                var written = System.Text.RegularExpressions.Regex.Match(rest, @"^(.*?\.vrm)(\s+1\.0)?(\s+by\s+(.+))?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (written.Success || Path.GetExtension(w[1]).Equals(".vrm", StringComparison.OrdinalIgnoreCase) && !rest.Contains(".glb", StringComparison.OrdinalIgnoreCase))
                {
                    if (!written.Success) throw Problem("Write it like this: export my-character.vrm   (or: export my-character.vrm by Studio Name, or: export my-character.vrm 1.0 by Studio Name)");
                    string avatar = written.Groups[1].Value, author = written.Groups[4].Success ? written.Groups[4].Value.Trim() : "aRigStudio";
                    bool newer = written.Groups[2].Success;
                    Directory.CreateDirectory(Path.GetDirectoryName(OutputPath(avatar))!);
                    Scene.Write(OutputPath(avatar), Export.Vrm(Scene, Rig, new VrmInfo(Path.GetFileNameWithoutExtension(avatar), author), newer ? VrmVersion.New : VrmVersion.Old));
                    Rig.Update(Scene);
                    Say("Exported " + avatar + " as an avatar for VTuber programs" + (newer ? " (VRM 1.0)" : ""));
                    break;
                }
                // "for unreal" or "for unity" at the end picks that engine's bone names and merged materials.
                var profile = ExportProfiles.Neutral;
                if (w.Length >= 4 && w[^2].Equals("for", StringComparison.OrdinalIgnoreCase))
                {
                    try { profile = ExportProfiles.Find(w[^1]); }
                    catch (ArgumentException) { throw Problem($"Unknown export target \"{w[^1]}\". Use: for unreal, for unity, or leave it off for Blender and other tools."); }
                    rest = string.Join(' ', w.Skip(1).SkipLast(2));
                }
                Directory.CreateDirectory(Path.GetDirectoryName(OutputPath(rest))!);
                Rig.Update(Scene);
                Scene.Write(OutputPath(rest), Export.Glb(Scene, Rig, profile, groupMaterials: Rig.Procedural && profile.MergeMaterials));
                Rig.Update(Scene);
                Say("Exported " + rest + " for " + profile.Label + "." + AnimeLook.WriteKitAndTell(OutputPath(rest), profile, Rig, OutputPath));
                break;
            case "sheet":
                Count(1, 99, "sheet my-character.png");
                Rig.Update(Scene);
                var (everyone, stage) = OnStage();
                var (pixels, sw, sh) = Sheet.Turnaround(everyone, stage);
                Directory.CreateDirectory(Path.GetDirectoryName(OutputPath(rest))!);
                Scene.Write(OutputPath(rest), Png.Write(pixels, sw, sh));
                Say($"Turnaround sheet saved as {rest}: front, left side, back and right side on top; from above, from below, face and three-quarter underneath.");
                break;
            case "picture":
                Count(2, 99, "picture front my-character-front.png   (or a close look at a hand: picture leftHand hand.png)");
                Rig.Update(Scene);
                if (Same(w[1], "leftHand") || Same(w[1], "rightHand"))
                {
                    string close = string.Join(' ', w.Skip(2));
                    int[] shown;
                    try { shown = Hands.Picture(Scene, Same(w[1], "leftHand"), 900, 1200, Rig); }
                    finally { Rig.Update(Scene); }
                    Directory.CreateDirectory(Path.GetDirectoryName(OutputPath(close))!);
                    Scene.Write(OutputPath(close), Png.Write(shown, 900, 1200));
                    Say($"Picture ({w[1]}) saved as {close}");
                    break;
                }
                string view = Sheet.Views.FirstOrDefault(v => Same(v.Name, w[1])).Name
                    ?? throw Problem($"Unknown view \"{w[1]}\". Use one of: {string.Join(", ", Sheet.Views.Select(v => v.Name))}, leftHand, rightHand.");
                string file = string.Join(' ', w.Skip(2));
                Directory.CreateDirectory(Path.GetDirectoryName(OutputPath(file))!);
                var (cast, together) = OnStage();
                Scene.Write(OutputPath(file), Png.Write(Sheet.Picture(cast, together, view, 900, 1200), 900, 1200));
                Say($"Picture ({view}) saved as {file}");
                break;
            case "island":
                RunIslandCommand(w);
                break;
            case "list":
                Count(0, 0, "list");
                Describe();
                break;
            default:
                {
                    bool handled = false;
                    RunRenderCommand(w, rest, ref handled);
                    if (!handled) RunRecipeCommand(w, rest, ref handled);
                    if (!handled) RunRigCommand(w, rest, ref handled);
                    if (!handled) RunModelingCommand(w, rest, ref handled);
                    if (!handled) RunEdgeCommand(w, rest, ref handled);
                    if (!handled) RunCutCommand(w, rest, ref handled);
                    if (!handled) RunReshapeCommand(w, rest, ref handled);
                    if (!handled) RunPropCommand(w, rest, ref handled);
                    if (!handled) RunMotionCommand(w, rest, ref handled);
                    if (!handled) RunPlaceCommand(w, rest, ref handled);
                    if (!handled) RunClipCommand(w, rest, ref handled);
                    if (!handled) RunObjectCommand(w, rest, ref handled);
                    if (!handled) RunDrawHairCommand(w, rest, ref handled);
                    if (!handled) RunPaintLayerCommand(w, rest, ref handled);
                    if (!handled) RunExpressionCommand(w, rest, ref handled);
                    if (!handled) RunStageCommand(w, rest, ref handled);
                    if (!handled) RunHoldCommand(w, rest, ref handled);
                    if (handled) break;
                }
                throw Problem($"Unknown instruction \"{w[0]}\". Instructions: new, open, recipe, sculpt-face, figure, fit, shape, paint, hair, set, reset, color, face, gesture, face-study, smooth-motion, turn, raise, curl, grip, reach, pose, wave, frame, key, undo, save, export, sheet, picture, prop, island, build-prop, prop-settings, build-place, place-settings, motion, clip, ease, time, hold, object, edge, cut, simplify, faces, mesh, draw-hair, layer, expression, partner, film, list.");
        }
    }
    // Words are separated by spaces. A # starts a comment unless it begins a colour such as #7D3A2C.
    static string[] SplitWords(string line)
    {
        var words = new List<string>();
        foreach (string word in line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            bool colour = word.Length == 7 && word[0] == '#' && word.Skip(1).All(Uri.IsHexDigit);
            if (word.StartsWith('#') && !colour) break;
            words.Add(word);
        }
        return words.ToArray();
    }
    static IEnumerable<(string name, string raw)> Options(string[] words)
    {
        if (words.Length % 2 == 0 || (words.Length == 1 && !Same(words[0], "figure")))
            throw Problem($"Give each {words[0]} setting a name and a value.");
        for (int i = 1; i < words.Length; i += 2)
            yield return (Simple(words[i]), words[i + 1]);
    }
    static float Within(string name, string raw, float low, float high)
    {
        float value = Number(raw);
        if (value < low || value > high)
            throw Problem($"{name} goes from {low.ToString(Plain)} to {high.ToString(Plain)}.");
        return value;
    }
    void StartFigure(string[] words)
    {
        var plan = new Figure();
        foreach (var (name, raw) in Options(words))
        {
            float Value(float low = .8f, float high = 1.2f) => Within(name, raw, low, high);
            plan = name switch
            {
                "height" => plan with { Height = Value(1.25f, 2.15f) },
                "head" => plan with { Head = Value(.82f, 1.4f) },
                "build" => plan with { Build = Value(.79f, 1.18f) },
                "shoulders" => plan with { Shoulders = Value(.86f, 1.23f) },
                "legs" => plan with { Legs = Value(.78f, 1.18f) },
                "chest" => plan with { Chest = Value() },
                "bustdepth" => plan with { BustDepth = Value(0, 2) },
                "seatdepth" => plan with { SeatDepth = Value(0, 2) },
                "calves" => plan with { Calves = Value() },
                "waist" => plan with { Waist = Value() },
                "hips" => plan with { Hips = Value() },
                "arms" => plan with { Arms = Value() },
                "thighs" => plan with { Thighs = Value() },
                _ => throw Problem($"Unknown figure setting \"{name}\".")
            };
        }
        var body = plan.Create();
        Remember(); ForgetSelection();
        Load(new Scene { Model = "Empty", Props = [body], Colors = { [body.Id] = "F7CDBB" } });
        Say("Started a new figure. Use fit to add its skeleton.");
    }
    Prop PortraitTarget()
    {
        var figures = Scene.Props.Where(p => p.Portrait != null && p.FaceAnchors != null).Take(2).ToArray();
        if (Scene.Model != "Empty" || figures.Length != 1)
            throw Problem("Use a scene with one portrait-enabled figure or head study. Start a new one with figure.");
        NeedUnlocked(figures[0]);
        if (Scene.WhyHidden(figures[0]) is { } why) throw Problem(why + " Show it before editing it.");
        return figures[0];
    }
    void FitFigure()
    {
        var body = PortraitTarget();
        if (body.Blueprint is not { } plan || body.Skin != null || Rig.Bones.Count != 0)
            throw Problem("Fit needs a full figure without a skeleton.");
        if (body.Parent != "" || Scene.Local(body.Id, default) != M.Identity ||
            Scene.Animates(body))
            throw Problem("Fit the figure before moving, scaling or animating it.");
        Scene.NeedBindable(body);
        Remember();
        Scene.Joints = plan.Skeleton();
        Rig.Update(Scene);
        body.Skin = plan.Bind(body, Rig);
        Rig.Update(Scene);
        Say("Fitted the skeleton. Use turn or reach to pose it.");
    }
    void EditPortrait(string[] words)
    {
        var body = PortraitTarget();
        var shape = body.Portrait!;
        var paint = body.Paint;
        bool sculpt = Same(words[0], "shape");
        // Validate the entire line before changing the mesh or recording undo.
        foreach (var (name, raw) in Options(words))
        {
            float Value(float low = -1, float high = 1) => Within(name, raw, low, high);
            if (sculpt)
                shape = name switch
                {
                    "jaw" => shape with { Jaw = Value() },
                    "cheeks" => shape with { Cheeks = Value() },
                    "chin" => shape with { Chin = Value() },
                    "chinwidth" => shape with { ChinWidth = Value() },
                    "chindepth" => shape with { ChinDepth = Value() },
                    "nose" => shape with { Nose = Value() },
                    "lips" => shape with { Lips = Value() },
                    _ => throw Problem($"Unknown shape setting \"{name}\".")
                };
            else
                paint = name switch
                {
                    "eyewidth" => paint with { EyeWidth = Value(.75f, 1.16f) },
                    "opening" => paint with { Opening = Value(.56f, 1.28f) },
                    "spacing" => paint with { Spacing = Value(.84f, 1.13f) },
                    "tilt" => paint with { Tilt = Value() },
                    "iris" => paint with { Iris = Value(.68f, 1.25f) },
                    "lashes" => paint with { Lashes = Value(.55f, 1.4f) },
                    "brow" => paint with { Brow = Value() },
                    "arch" => paint with { Arch = Value() },
                    "mouth" => paint with { Mouth = Value(.65f, 1.45f) },
                    "smile" => paint with { Smile = Value() },
                    "part" => paint with { Part = Value(0) },
                    "blush" => paint with { Blush = Value(0) },
                    "color" or "colour" => paint with { Color = ReadColor(raw) },
                    "pupil" => paint with { Slit = Simple(raw) switch
                        { "slit" => true, "round" => false, _ => throw Problem("Use pupil round or pupil slit.") } },
                    "visible" => paint with { Visible = Simple(raw) switch
                        { "on" => true, "off" => false, _ => throw Problem("Use visible on or visible off.") } },
                    _ => throw Problem($"Unknown paint setting \"{name}\".")
                };
        }
        Remember();
        if (sculpt) body.ShapeFace(shape); else body.Paint = paint;
        Rig.Update(Scene);
        Say(sculpt ? "Updated face shape." : "Updated face paint.");
    }
    static int ReadColor(string raw)
    {
        string hex = raw.StartsWith('#') ? raw[1..] : raw;
        if (hex.Length != 6 || !hex.All(Uri.IsHexDigit)) throw Problem("Use a six-digit colour such as #357ED6.");
        return Convert.ToInt32(hex, 16);
    }
    void EditHair(string[] words)
    {
        var body = PortraitTarget();
        HairStyle? next;
        if (words.Length == 2)
        {
            next = words[1].ToLowerInvariant() switch
            {
                "on" => (body.Hair ?? new HairStyle()) with { Visible = true },
                "off" => body.Hair is { } old ? old with { Visible = false } : null,
                "clear" => null,
                _ => throw Problem("Use hair on, hair off, hair clear or hair length 0.42.")
            };
        }
        else
        {
            var style = body.Hair ?? new HairStyle();
            foreach (var (name, raw) in Options(words))
                style = name switch
                {
                    "length" => style with { Length = Within(name, raw, .14f, .66f) },
                    "fringe" => style with { Fringe = Within(name, raw, .65f, 1.18f) },
                    "sweep" => style with { Sweep = Within(name, raw, -1, 1) },
                    "volume" => style with { Volume = Within(name, raw, .85f, 1.22f) },
                    "curl" => style with { Curl = Within(name, raw, 0, 1) },
                    "color" or "colour" => style with { Color = ReadColor(raw) },
                    "tips" => style with { Tips = ReadColor(raw) },
                    _ => throw Problem($"Unknown hair setting \"{name}\".")
                };
            next = style;
        }
        if (body.Hair != next)
        {
            Remember();
            body.Hair = next;
        }
        DescribeHair(next);
    }
    void DescribeHair(HairStyle? hair)
    {
        if (hair == null) { Say("No hair. Use hair on to add it."); return; }
        Say(FormattableString.Invariant($"Hair {(hair.Visible ? "on" : "off")}: length {hair.Length} fringe {hair.Fringe} sweep {hair.Sweep} volume {hair.Volume} curl {hair.Curl} color #{hair.Color:X6} tips #{hair.Tips:X6}"));
    }
    void Set(string name, float value)
    {
        if (Proportions.FirstOrDefault(p => Same(p.Name, name)) is { Name: not null } part)
        {
            Range(part.Name, value, part.Low, part.High);
            foreach (string joint in part.Joints) foreach (char axis in part.Axes) Scene.Values["s/" + joint + "/" + axis] = value;
            Rig.Update(Scene); Say($"{part.Name} is now {value.ToString("0.###", Plain)}.");
            return;
        }
        if (Styling.FirstOrDefault(s => Same(s.Name, name)) is { Name: not null } style)
        {
            if (style.Key.StartsWith("skirt") && !Scene.HasSkirt(Scene.Model)) throw Problem($"{Scene.Model} wears trousers, so there is no skirt to change.");
            Range(style.Name, value, style.Low, style.High);
            Scene.Values[style.Key] = value;
            Rig.Update(Scene); Say($"{style.Name} is now {value.ToString("0.###", Plain)}.");
            return;
        }
        throw Problem($"There is no setting called \"{name}\". Settings: {string.Join(", ", Settings)}.");
    }
    static void Range(string name, float value, float low, float high)
    {
        if (value < low || value > high)
            throw Problem($"{name} goes from {low.ToString("0.##", Plain)} to {high.ToString("0.##", Plain)} (1 is the starting value). {value.ToString("0.###", Plain)} is outside that.");
    }
    void Reset(string name)
    {
        bool all = Same(name, "all");
        bool found = all;
        foreach (var p in Proportions.Where(p => all || Same(p.Name, name)))
        {
            found = true;
            foreach (string joint in p.Joints) foreach (char axis in p.Axes) Scene.Values.Remove("s/" + joint + "/" + axis);
        }
        foreach (var s in Styling.Where(s => all || Same(s.Name, name))) { found = true; Scene.Values.Remove(s.Key); }
        if (!found) throw Problem($"There is no setting called \"{name}\". Settings: {string.Join(", ", Settings)}, or all.");
        Rig.Update(Scene); Say(all ? "All proportions and styling are back to their starting values." : $"{name} is back to its starting value.");
    }
    void Colour(string surface, string value)
    {
        // Drawn hair follows the colour of the made hair, which a bald character does not have.
        string? id = Same(surface, "hair") && Rig.Parts.Any(p => p.Name == DrawnHairBuilder.Mark) ? "hair" : Rig.Parts.FirstOrDefault(p => Same(p.Name, surface))?.Name ?? Scene.Props.FirstOrDefault(p => Same(p.Name, surface))?.Id;
        if (id == null)
            throw Problem($"There is no surface called \"{surface}\". Surfaces: {string.Join(", ", Rig.Parts.Select(p => p.Name).Concat(Scene.Props.Select(p => p.Name)).Distinct())}.");
        if (Same(value, "original")) { Scene.Colors.Remove(id); Rig.Update(Scene); Say($"{surface} has its original colour again."); return; }
        string hex = value.TrimStart('#').ToUpperInvariant();
        if (hex.Length != 6 || !hex.All(Uri.IsHexDigit)) throw Problem("Write a colour as six digits, such as #63DFC8, or the word original.");
        Scene.Colors[id] = hex;
        if (id == "hair") Scene.Colors.Remove(DrawnHairBuilder.Mark);
        Rig.Update(Scene); Say($"{surface} is tinted #{hex}.");
    }
    void Face(string[] w)
    {
        if (Rig.Expressions.Length == 0) throw Problem($"{Scene.Model} has no face shapes yet.");
        if (w.Length == 1 && Same(w[0], "clear"))
        {
            foreach (string n in Rig.Expressions) Scene.Values.Remove("f/" + n);
            Posed(); Say("Face cleared."); return;
        }
        if (w.Length != 2) throw Problem("Write it like this: face Joy 0.8   (or: face clear)");
        string word = Same(w[0], "blink") ? "EYE_Close" : Same(w[0], "mouthOpen") ? "MTH_A" : w[0];
        string shape = Rig.Expressions.FirstOrDefault(n => Same(n, word)) ?? Rig.Expressions.FirstOrDefault(n => Same(n, "ALL_" + word))
            ?? throw Problem($"There is no face shape called \"{w[0]}\". Shapes: blink, mouthOpen, {string.Join(", ", Rig.Expressions)}.");
        float amount = Number(w[1]);
        if (amount < 0 || amount > 1) throw Problem("A face shape goes from 0 (off) to 1 (full).");
        Scene.Values["f/" + shape] = amount;
        Posed(); Say($"Face shape {shape} is at {amount.ToString("0.##", Plain)}.");
    }
    void Reach(string[] w)
    {
        bool by = w.Length == 6 && Same(w[2], "by");
        if (w.Length != 5 && !by) throw Problem("Write it like this: reach leftHand 0.3 1.4 0.2   (a spot in metres)   or: reach leftHand by 0 0.2 0   (a move from where it is)");
        string joint = Joint(w[1]);
        int first = by ? 3 : 2;
        var spot = new V(Number(w[first]), Number(w[first + 1]), Number(w[first + 2]));
        Rig.Update(Scene);
        if (by) spot += Rig.World[joint].Translation;
        Posing.Reach(Scene, Rig, joint, spot);
        Posed();
        var now = Rig.World[joint].Translation;
        float miss = V.Distance(now, spot);
        Say($"{joint} is at {now.X.ToString("0.00", Plain)} {now.Y.ToString("0.00", Plain)} {now.Z.ToString("0.00", Plain)}" + (miss > .01f ? $", {(miss * 100).ToString("0", Plain)} cm short of the spot (out of reach)." : "."));
    }
    void Describe()
    {
        Say($"Character: {Scene.Model}. Frame {Scene.Playhead} of {Scene.End}. Keys at: {(Scene.Keys.Count == 0 ? "none" : string.Join(", ", Scene.Keys.Keys))}.");
        if (Scene.Model != "Empty")
        {
            Say("Settings: " + string.Join(", ", Proportions.Select(p => $"{p.Name} {Scene.Get("s/" + p.Joints[0] + "/" + p.Axes[0], 1).ToString("0.###", Plain)}")
                .Concat(Styling.Where(s => !s.Key.StartsWith("skirt") || Scene.HasSkirt(Scene.Model)).Select(s => $"{s.Name} {Scene.Get(s.Key, 1).ToString("0.###", Plain)}"))) + ".");
            Say("Face shapes: " + (Rig.Expressions.Length == 0 ? "none yet" : string.Join(", ", Rig.Expressions)) + ".");
        }
        else if (Scene.Props is [{ Portrait: not null } subject]) DescribeHair(subject.Hair);
        Say("Surfaces: " + string.Join(", ", Rig.Parts.Select(p => p.Name).Concat(Scene.Props.Select(p => p.Name)).Distinct().DefaultIfEmpty("none")) + ".");
        Say("Joints: " + string.Join(", ", Rig.Bones.Select(b => b.Name).DefaultIfEmpty("none")) + ".");
        DescribeClips(); DescribeObjects();
    }

    // Runs an instruction file and writes what happened next to it, as <file>.log.txt.
    // Returns 0 when every line worked and 1 otherwise.
    public static int RunAndReport(string path, Action<string>? print = null, bool allowOutsideOutput = false)
    {
        var session = new Session { AllowOutsideOutput = allowOutsideOutput };
        int code = 0;
        try { session.RunFile(path); session.Say("Done."); }
        catch (Exception e) { session.Say("Stopped. " + e.Message); code = 1; }
        foreach (string line in session.Log) print?.Invoke(line);
        try
        {
            string log = session.OutputPath(Path.GetFullPath(path) + ".log.txt");
            Scene.Write(log, System.Text.Encoding.UTF8.GetBytes(string.Join(Environment.NewLine, session.Log) + Environment.NewLine));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            print?.Invoke("Could not write the log. " + e.Message);
        }
        return code;
    }
}
