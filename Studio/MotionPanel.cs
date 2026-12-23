namespace Studio;

// Bringing in animations made in other programs, from the Animate panel.
public partial class Editor
{
    // The file chosen last, while the person decides which of its animations they want.
    (MotionFile File, string Path)? outside;
    string outsideTake = "";
    bool motionInPlace, motionFaceFront, motionLooseFeet;

    void MotionPanel()
    {
        if (!PlantedPose.Available(rig)) return;
        Section(Inspector, "Animation from another program");
        var ways = Row();
        void Toggle(string label, bool on, string tip, Action flip) => B(ways, label, () => { flip(); Inspect(); }, on, tip);
        Toggle("On the spot", motionInPlace, "Take out the distance covered, so your game moves the character", () => motionInPlace = !motionInPlace);
        Toggle("Face forward", motionFaceFront, "Turn the whole movement so it starts facing the front", () => motionFaceFront = !motionFaceFront);
        Toggle("Hold feet", !motionLooseFeet, "Keep each foot still while it is on the ground", () => motionLooseFeet = !motionLooseFeet);
        if (outside is { } chosen)
        {
            Hint($"{Path.GetFileName(chosen.Path)} holds {chosen.File.Takes.Count} animations.");
            Choose(chosen.File.Takes.Select(t => t.Name).Distinct(), outsideTake, v => outsideTake = v);
            var row = Row();
            B(row, "Bring in", () => BringIn(chosen.File, outsideTake), true);
            B(row, "Bring in all", () => BringIn(chosen.File, "all"));
            B(row, "Cancel", () => { outside = null; Inspect(); });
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
        if (opened.Takes.Count == 1) { BringIn(opened, opened.Takes[0].Name, path); return; }
        outside = (opened, path); outsideTake = opened.Takes[0].Name;
        Inspect();
        Say("Choose which animation to bring in.");
    }
    void BringIn(MotionFile from, string take, string? path = null)
    {
        Stop();
        if (!Settle()) return;
        var options = new MotionOptions { InPlace = motionInPlace, FaceFront = motionFaceFront, LooseFeet = motionLooseFeet, Take = take };
        // Many programs call every animation the same thing, so the file's name says more.
        if (path != null)
        {
            string name = Path.GetFileNameWithoutExtension(path);
            options = options with { Take = null, Name = scene.FreeClipName(name.Length > 50 ? name[..50] : name) };
        }
        List<MotionReport> made;
        Mouse.OverrideCursor = Cursors.Wait;
        try { made = MotionRetarget.Import(scene, rig, from, options, Remember); }
        finally { Mouse.OverrideCursor = null; }
        outside = null;
        Refresh();
        Say((made.Count == 1 ? $"Added \"{made[0].Clip}\". Press Space to play it." : $"Added {made.Count} clips. Pick one from the list to play it.") +
            string.Concat(made.SelectMany(m => m.Notes).Distinct().Select(n => " " + n)));
    }
}
