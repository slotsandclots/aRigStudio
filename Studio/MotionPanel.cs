using System.Globalization;
namespace Studio;

// Bringing in animations made in other programs, from the Animate panel.
public partial class Editor
{
    // The file chosen last, while the person decides what they want from it.
    (MotionFile File, string Path)? outside;
    const string NoOtherFace = "No other face movement";
    string outsideTake = "", outsideFace = NoOtherFace, motionFrom = "", motionTo = "";
    // Which of its joints is which, when the names are not recognised.
    (Dictionary<string, string> Names, string File)? motionJoints;
    bool motionInPlace, motionFaceFront, motionLooseFeet, motionNoFace, motionPart;

    void MotionPanel()
    {
        if (!PlantedPose.Available(rig)) return;
        Section(Inspector, "Animation from another program");
        var ways = Row();
        void Toggle(string label, bool on, string tip, Action flip) => B(ways, label, () => { flip(); Inspect(); }, on, tip);
        Toggle("On the spot", motionInPlace, "Take out the distance covered, so your game moves the character", () => motionInPlace = !motionInPlace);
        Toggle("Face forward", motionFaceFront, "Turn the whole movement so it starts facing the front", () => motionFaceFront = !motionFaceFront);
        Toggle("Hold feet", !motionLooseFeet, "Keep each foot still while it is on the ground", () => motionLooseFeet = !motionLooseFeet);
        Toggle("Bring in the face", !motionNoFace, "If the file moves the face, that comes in too. Otherwise the expression stays as it is now", () => motionNoFace = !motionNoFace);
        Toggle("Only a part", motionPart, "Open the file first, then say from which second to which", () => { motionPart = !motionPart; motionFrom = motionTo = ""; });
        if (outside is { } chosen)
        {
            var takes = chosen.File.Takes;
            string About(MotionTake t) => string.Create(CultureInfo.InvariantCulture, $"{t.Seconds:0.##} seconds");
            Hint(takes.Count == 1 ? $"{Path.GetFileName(chosen.Path)} is {About(takes[0])} long." :
                $"{Path.GetFileName(chosen.Path)} holds {takes.Count} animations. This one is {About(takes.First(t => t.Name == outsideTake))} long.");
            if (takes.Count > 1) Choose(takes.Select(t => t.Name), outsideTake, v => { outsideTake = v; Inspect(); });
            if (chosen.File.FaceTakes.Count > 0 && !motionNoFace)
            {
                Hint("This file keeps some face movement apart from the body. Choose one to lay it over the body.");
                Choose(chosen.File.FaceTakes.Select(t => t.Name).Prepend(NoOtherFace), outsideFace, v => outsideFace = v);
            }
            if (motionPart)
            {
                var part = Row();
                Seconds(part, "From second", motionFrom, v => motionFrom = v);
                Seconds(part, "to", motionTo, v => motionTo = v);
            }
            var row = Row();
            B(row, "Bring in", () => BringIn(false), true);
            if (takes.Count > 1) B(row, "Bring in all", () => BringIn(true));
            B(row, motionJoints is { } named ? "Joint names: " + Path.GetFileName(named.File) : "Joint names file", ChooseJoints, motionJoints != null,
                "For a skeleton whose names are not recognised: a text file with lines such as leftUpperLeg = thigh_L");
            B(row, "Cancel", () => { ForgetMotion(); Inspect(); });
        }
        else B(Inspector, "Import animation", ImportMotion, false, "FBX, GLB, glTF, VRMA or BVH");
        Hint("Mixamo, motion-capture and VTuber animations are fitted to this character's proportions and added as a new clip. Choose the settings above first. For FBX, include the character (With Skin). Check the licence before you sell work that uses someone else's animation.");
    }
    void ImportMotion()
    {
        Stop();
        var d = new OpenFileDialog { Title = "Choose an animation", Filter = "Animations (*.fbx;*.glb;*.gltf;*.vrma;*.vrm;*.bvh)|*.fbx;*.glb;*.gltf;*.vrma;*.vrm;*.bvh" };
        if (d.ShowDialog(this) == true && Settle()) OpenMotion(d.FileName);
    }
    void OpenMotion(string path)
    {
        MotionFile opened;
        Mouse.OverrideCursor = Cursors.Wait;
        try { opened = MotionFile.Open(path); }
        finally { Mouse.OverrideCursor = null; }
        ForgetMotion();
        outside = (opened, path); outsideTake = opened.Takes[0].Name;
        bool faceApart = opened.FaceTakes.Count > 0 && !motionNoFace;
        if (opened.Takes.Count == 1 && !motionPart && !faceApart)
        {
            // If it cannot come in as it is, the panel stays open to say which part or which joints.
            try { BringIn(false); return; }
            catch { Inspect(); throw; }
        }
        Inspect();
        Say(opened.Takes.Count == 1 && faceApart ? "Choose whether to lay face movement over the body, then press Bring in." : opened.Takes.Count == 1 ? "Choose which part to bring in." : "Choose which animation to bring in.");
    }
    void ForgetMotion() { outside = null; motionJoints = null; motionFrom = motionTo = ""; outsideFace = NoOtherFace; }
    void ChooseJoints()
    {
        var d = new OpenFileDialog { Title = "Choose the joint names file", Filter = "Text files (*.txt)|*.txt" };
        if (d.ShowDialog(this) != true) return;
        motionJoints = (MotionNames.Spelled(d.FileName), d.FileName);
        Inspect();
    }
    static void Seconds(Panel host, string label, string value, Action<string> set)
    {
        Text(host, label);
        var box = new TextBox { Text = value, Width = 60 };
        System.Windows.Automation.AutomationProperties.SetName(box, label);
        box.TextChanged += (_, _) => set(box.Text.Trim());
        host.Children.Add(box);
    }
    void BringIn(bool all)
    {
        if (outside is not { } chosen) return;
        Stop();
        if (!Settle()) return;
        float? Second(string text) => text == "" ? null :
            float.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) && v >= 0 ? v
                : throw new InvalidOperationException($"\"{text}\" is not a number of seconds.");
        var options = new MotionOptions
        {
            InPlace = motionInPlace, FaceFront = motionFaceFront, LooseFeet = motionLooseFeet, NoFace = motionNoFace, All = all, Take = all ? null : outsideTake,
            From = Second(motionFrom) ?? 0, To = Second(motionTo), Joints = motionJoints?.Names
        };
        // Many programs call every animation the same thing, so the file's name says more.
        if (chosen.File.Takes.Count == 1)
        {
            string name = Path.GetFileNameWithoutExtension(chosen.Path);
            options = options with { Take = null, Name = scene.FreeClipName(name.Length > 50 ? name[..50] : name) };
        }
        var file = outsideFace == NoOtherFace || motionNoFace ? chosen.File : chosen.File.WithFace(outsideFace);
        List<MotionReport> made;
        Mouse.OverrideCursor = Cursors.Wait;
        try { made = MotionRetarget.Import(scene, rig, file, options, Remember); }
        finally { Mouse.OverrideCursor = null; }
        ForgetMotion();
        Refresh();
        Say((made.Count == 1 ? $"Added \"{made[0].Clip}\". Press Space to play it." : $"Added {made.Count} clips. Pick one from the list to play it.") +
            string.Concat(made.SelectMany(m => m.Notes).Distinct().Select(n => " " + n)));
    }
}
