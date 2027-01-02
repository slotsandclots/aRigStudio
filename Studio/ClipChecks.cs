namespace Studio;

public partial class Editor
{
    // Works the clip and easing controls the way a person would, through the buttons themselves.
    partial void CheckClipEditing(Action<string> capture, Action<bool, string> require)
    {
        IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
        {
            foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            {
                if (child is T found) yield return found;
                foreach (var inner in Find<T>(child)) yield return inner;
            }
        }
        void Press(string label) => Find<Button>(Inspector).First(b => (string)b.Content == label).RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        void Pick(string label) => Find<ComboBox>(Inspector).First(c => c.Items.Contains(label)).SelectedItem = label;

        LoadScene(new() { Model = "Mira" }, null);
        Wave(); Switch("Animate"); Go(24);
        string wave = scene.Pack(), waveKeys = JsonSerializer.Serialize(scene.Keys);
        float arm = scene.Get("r/rightLowerArm/z");

        Press("New clip");
        require(scene.ClipCount == 2 && scene.Keys.Count == 0 && scene.Clip == "Take 02" && frame == 0, "New clip");
        require(scene.Get("r/rightLowerArm/z") == arm, "New clip starts from the current pose");
        scene.Values["r/head/y"] = -30; Insert();
        Go(48); scene.Values["r/head/y"] = 30; Edited();
        require(scene.Keys.Count == 2, "Keys in the new clip");
        Go(12); float steady = scene.Get("r/head/y");
        Go(0); Pick("Hold, then jump");
        require(scene.EaseAt(0) == Easing.Hold, "Easing picker");
        Go(47); require(scene.Get("r/head/y") == -30, "Held key moved early");
        Go(48); require(scene.Get("r/head/y") == 30, "Held key did not jump");
        capture("clip-easing-hold");
        Go(0); Pick("Smooth start and stop"); Go(12);
        require(scene.Get("r/head/y") < steady && scene.Get("r/head/y") > -30, "Smooth easing");
        History(undo, redo);
        require(scene.EaseAt(0) == Easing.Hold, "Undo easing");
        History(redo, undo);
        Go(0); capture("clip-easing");

        Press("Duplicate");
        require(scene.ClipCount == 3 && scene.Clip == "Take 02 copy" && scene.EaseAt(0) == Easing.Smooth, "Duplicate clip");
        Press("Delete");
        require(scene.ClipCount == 2 && !scene.ClipNames().Contains("Take 02 copy"), "Delete clip");

        Pick("Wave");
        require(scene.Clip == "Wave" && frame == 24 && JsonSerializer.Serialize(scene.Keys) == waveKeys, "Switch clip");
        require(scene.Get("r/rightLowerArm/z") == arm && scene.Get("r/head/y") == 0, "A pose leaked between clips");
        capture("clip-switched");
        var gltf = JsonNode.Parse(Export.Glb(scene, rig) is var glb ? glb.AsSpan(20, BitConverter.ToInt32(glb, 12)) : default)!;
        require(gltf["animations"]!.AsArray().Select(a => a!["name"]!.ToString()).SequenceEqual(["Wave", "Take 02"]), "Exported clips");
        Scene.Write("checks/Clips.glb", glb);
        scene.Save("checks/Clips.arig");
        require(Scene.Read(File.ReadAllText("checks/Clips.arig")).Pack() == scene.Pack(), "Clips round trip");
        while (undo.Count > 0) History(undo, redo);
        require(scene.Pack() == wave, "Undo clips");

        // Two seconds of walking, made for a taller skeleton with its arms built hanging down.
        File.Copy("../Docs/examples/walk-and-wave.bvh", "checks/Walk.bvh", true);
        Press("On the spot");
        OpenMotion("checks/Walk.bvh");
        require(scene.Clip == "Walk" && scene.ClipCount == 2 && scene.Keys.Count == 49, "Import animation");
        Go(6); capture("imported-animation");
        Go(48); require(Math.Abs(scene.Get("t/hips/z")) < .1f, "Walk on the spot");
        History(undo, redo);
        require(scene.Pack() == wave, "Undo import");
        Press("Only a part");
        OpenMotion("checks/Walk.bvh");
        require(scene.Pack() == wave && outside != null, "Wait for a part");
        capture("choose-a-part"); motionFrom = "0.5"; motionTo = "1.5";
        Press("Bring in");
        require(scene.Clip == "Walk" && scene.Keys.Count == 25 && outside == null, "Import a part");
        History(undo, redo);
        Press("Only a part");
        Press("On the spot");

        Go(0); Press("Keep");
        Go(12); Press("Set A"); Go(36); Press("Set B");
        Press("0.5×"); Pick("Right arm"); Press("75%");
        Play();
        require(playing && playback == new PreviewLoop(12, 36, .5) && frame == 12, "Loop starts at A");
        Stop();
        require(JsonSerializer.Serialize(scene.Keys) == waveKeys, "Preview changed clip keys");
        Press("Blend into new clip");
        require(scene.ClipCount == 2 && frame == 24 && loopA == 12 && loopB == 36, "Blend on duplicate");
        capture("pose-preview");
        History(undo, redo);
        require(scene.ClipCount == 1 && JsonSerializer.Serialize(scene.Keys) == waveKeys, "Undo blend");
        heldPose = null;
        poseRegion = "Whole pose"; poseStrength = 100;
        Press("1×");
    }
}
