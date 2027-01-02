namespace Studio;

public partial class Editor
{
    const string PoseFilter = "aRigStudio pose (*.arigpose)|*.arigpose";
    SavedPose? heldPose;
    string poseLabel = "", poseRegion = "Whole pose";
    int poseStrength = 100;
    double reviewSpeed = 1;
    int? loopA, loopB;
    string? reviewClip;
    PreviewLoop playback;

    void CheckLoop()
    {
        if (reviewClip != scene.Clip || loopA > scene.End || loopB > scene.End)
        {
            loopA = loopB = null;
            reviewClip = scene.Clip;
        }
    }

    void MarkLoop(bool first)
    {
        Stop();
        if (first)
        {
            loopA = frame;
            if (loopB <= frame) loopB = null;
        }
        else
        {
            if (frame <= (loopA ?? 0)) { Say("Move past the start before marking the end."); return; }
            loopA ??= 0;
            loopB = frame;
        }
        Inspect(); Timeline();
        Say(loopB == null ? "Move to the last frame and choose Set B." : $"Press Space to repeat frames {loopA}–{loopB}.");
    }

    void ReviewPanel()
    {
        CheckLoop();
        Section(Inspector, loopB != null ? $"Preview   /   {loopA}–{loopB}" : "Preview   /   full clip");
        var speeds = Row();
        foreach (double speed in new[] { .25, .5, 1, 2 })
            B(speeds, speed.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "×", () =>
            {
                bool restart = playing && voicePlayer == null;
                Stop(); reviewSpeed = speed;
                if (restart) Play(); else Inspect();
            }, speed == reviewSpeed).Padding = new(7, 5, 7, 5);
        var row = Row();
        B(row, "Set A", () => MarkLoop(true), loopA != null, "Start the loop at this frame");
        B(row, "Set B", () => MarkLoop(false), loopB != null, "End the loop at this frame");
        B(row, "Clear", () => { Stop(); loopA = loopB = null; Inspect(); Timeline(); });
        Hint(loopA != null && loopB == null ? $"Start at {loopA}. Set B to finish the loop." :
            "Preview only. Play with voice uses normal speed and ignores the loop.");

        if (rig.Bones.Count == 0 && rig.Expressions.Length == 0) return;
        Section(Inspector, "Reusable pose");
        var files = Row();
        B(files, "Keep", () => KeepPose(false), false, "Remember the current pose across projects until you close the editor");
        B(files, "Save…", () => KeepPose(true), false, "Save the current frame as a pose file");
        B(files, "Open…", () =>
        {
            Stop();
            var picker = new OpenFileDialog { Filter = PoseFilter };
            if (picker.ShowDialog(this) != true) return;
            heldPose = SavedPose.Load(picker.FileName);
            poseLabel = Path.GetFileNameWithoutExtension(picker.FileName);
            Inspect();
        });
        if (heldPose == null) { Hint("Keep a pose here or in Rig. Open a saved pose to reuse it."); return; }
        Hint(poseLabel);
        Choose(SavedPose.Regions, poseRegion, value => poseRegion = value);
        var strengths = Row();
        foreach (int n in new[] { 25, 50, 75, 100 })
            B(strengths, n + "%", () => { poseStrength = n; Inspect(); }, n == poseStrength).Padding = new(7, 5, 7, 5);
        B(Inspector, "Apply at current frame", () => ApplyKept(false));
        if (loopB != null)
            B(Inspector, "Blend into new clip", () => ApplyKept(true), true);
        Hint(loopB == null ? "Set A and B to blend into a copy of the clip." :
            "Blending eases the pose in and out within A–B. The original clip stays available.");
    }

    void KeepPose(bool save)
    {
        Stop();
        var pose = SavedPose.Capture(scene, rig);
        string label = $"{CharacterLabel} · {scene.Clip} · frame {frame}";
        if (save)
        {
            var dialog = new SaveFileDialog { Filter = PoseFilter, DefaultExt = ".arigpose", FileName = $"Pose {frame}" };
            if (dialog.ShowDialog(this) != true) return;
            pose.Save(dialog.FileName);
            label = Path.GetFileNameWithoutExtension(dialog.FileName);
        }
        heldPose = pose;
        poseLabel = label;
        Inspect();
        Say("Pose kept. Choose a body region in Animate to apply it.");
    }

    void ApplyKept(bool copy)
    {
        Stop();
        if (heldPose == null || !Settle()) return;
        int start = copy ? loopA!.Value : frame, end = copy ? loopB!.Value : frame;
        int skipped = heldPose.Apply(scene, rig, poseRegion, poseStrength, start, end, copy, Remember);
        if (copy) reviewClip = scene.Clip; // Keep A–B to compare the new take immediately.
        Refresh();
        Say($"{poseRegion} at {poseStrength}% in {scene.Clip}. {skipped} unmatched controls left alone. Ctrl+Z to undo.");
    }
}
