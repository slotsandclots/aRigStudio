using System.Diagnostics;
using System.Windows.Shapes;
namespace Studio;

public partial class Editor
{
    readonly DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(15) };
    readonly Stopwatch clock = new();
    int origin;
    bool playing;
    Button play = null!;
    Button auto = null!;
    Dictionary<string, float>? copied;
    string? copiedEase;
    int? movingKey;
    double keyStart;
    bool Settle()
    {
        if (NeedsPortraitDecision()) return false;
        if (!scene.Pending) return true;
        var answer = MessageBox.Show(this, "Save the current pose as a key? Choose No to discard the unrecorded pose.", "Unrecorded pose", MessageBoxButton.YesNoCancel);
        if (answer == MessageBoxResult.Cancel) return false;
        if (answer == MessageBoxResult.Yes) Insert();
        else Change(scene.DiscardPose);
        return true;
    }
    readonly Border cursor = new() { Width = 2, Background = Mint };
    void Controls()
    {
        B(Transport, "|◀", () => Go(0)); play = B(Transport, "▶", Play, true, "Play or pause   Space"); B(Transport, "▶|", () => Go(scene.End));
        B(Keys, "◆   Add key", Insert, true, "Save this pose   I");
        B(Keys, "Remove", () => { if (Settle() && scene.Keys.ContainsKey(frame)) Change(() => scene.RemoveKey(frame)); });
        auto = B(Keys, "Auto key", () => { if (Settle()) Change(() => scene.AutoKey = !scene.AutoKey); });
        B(Keys, "Copy", () => { copied = scene.Values.Where(k => Scene.Animated(k.Key)).ToDictionary(); copiedEase = !scene.Pending && scene.Keys.ContainsKey(frame) ? scene.EaseAt(frame) : null; Say("Pose copied. Choose a frame and press Paste."); });
        B(Keys, "Paste", () =>
        {
            if (copied == null) { Say("Copy a pose first."); return; }
            if (Settle()) Change(() => scene.PasteKey(frame, copied, copiedEase));
        });
        B(Keys, "‹", () => Go(scene.Keys.Keys.LastOrDefault(i => i < frame, 0)), false, "Previous key");
        B(Keys, "›", () => Go(scene.Keys.Keys.FirstOrDefault(i => i > frame, scene.End)), false, "Next key");
        Ruler.SizeChanged += (_, _) => Timeline();
        int At(double x)
        {
            float fraction = (float)((x - 14) / Math.Max(1, Ruler.ActualWidth - 28));
            return Math.Clamp((int)MathF.Round(fraction * scene.End), 0, scene.End);
        }
        Ruler.MouseLeftButtonDown += (_, e) =>
        {
            // The pose prompt can move the pointer and consume the mouse-up.
            var pt = e.GetPosition(Ruler);
            keyStart = pt.X;
            var key = scene.Keys.Keys.OrderBy(t => Math.Abs(X(t) - pt.X)).FirstOrDefault(-1);
            int? hit = key >= 0 && Math.Abs(X(key) - pt.X) < 8 && Math.Abs(pt.Y - 41) < 10 ? key : null;
            int target = hit ?? At(pt.X);
            if (!Settle()) return;
            Go(target);
            if (Mouse.LeftButton == MouseButtonState.Pressed && Ruler.CaptureMouse()) movingKey = hit;
        };
        Ruler.LostMouseCapture += (_, _) =>
        {
            movingKey = null;
            TimeIndicator();
        };
        Ruler.MouseMove += (_, e) =>
        {
            if (!Ruler.IsMouseCaptured) return;
            double x = e.GetPosition(Ruler).X;
            int dest = At(x);
            if (movingKey != null)
            {
                if (Math.Abs(x - keyStart) < 5) { TimeIndicator(); return; }
                Canvas.SetLeft(cursor, X(dest) - 1); Say("Move key to frame " + dest);
            }
            else if (dest != frame) Go(dest);
        };
        Ruler.MouseLeftButtonUp += (_, e) =>
        {
            if (!Ruler.IsMouseCaptured) return;
            var dragged = movingKey;
            double x = e.GetPosition(Ruler).X;
            int dest = At(x);
            Ruler.ReleaseMouseCapture();
            if (dragged == null)
            {
                if (dest != frame) Go(dest);
            }
            else if (dragged is int source && source != dest && Math.Abs(x - keyStart) >= 5)
            {
                if (scene.Keys.ContainsKey(dest)) Say("That frame already has a key.");
                else
                {
                    Change(() => { scene.MoveKey(source, dest); scene.Seek(dest); });
                    Say($"Moved key to frame {dest}. Ctrl+Z to undo.");
                }
            }
        };
        timer.Tick += (_, _) =>
        {
            if (voicePlayer != null && origin + clock.Elapsed.TotalSeconds * Scene.Fps >= scene.End)
            {
                Go(scene.End);
                return;
            }
            int t = voicePlayer != null
                ? Math.Min(scene.End, origin + (int)(clock.Elapsed.TotalSeconds * Scene.Fps))
                : playback.FrameAt(origin, clock.Elapsed.TotalSeconds);
            if (t != frame) { frame = t; scene.Seek(t); Draw(true); TimeIndicator(); }
        };
    }
    void Insert()
    {
        if (NeedsPortraitDecision()) return;
        Change(() => scene.Key(frame));
        Say("Pose saved at frame " + frame + ". Drag its diamond to move it.");
    }
    void Stop()
    {
        if (voicePlayer != null)
        {
            voicePlayer.Stop();
            voicePlayer.Dispose();
            voicePlayer = null;
        }
        if (!playing) return;
        timer.Stop(); playing = false; play.Content = "▶"; Inspect();
        queueStudy?.Invoke();
    }
    void Play() => StartPreview(false);
    void StartPreview(bool voice)
    {
        if (playing) { Stop(); return; }
        if (!Settle()) return;
        if (scene.Keys.Count < 2) { Say("Add two different poses at different frames, or try the Wave clip in Animate."); return; }
        if (mode == "Sculpt") Switch("Animate");
        CheckLoop();
        playback = !voice && loopA is int a && loopB is int b
            ? new PreviewLoop(a, b, reviewSpeed)
            : new PreviewLoop(0, scene.End - 1, voice ? 1 : reviewSpeed);
        if (!voice && loopB != null && (frame < playback.First || frame >= playback.Last))
            Go(playback.First);
        origin = frame; clock.Restart(); timer.Start(); playing = true; play.Content = "Ⅱ";
        if (mode == "Animate") Inspect();
    }
    void Go(int value)
    {
        Stop(); if (!Settle()) return;
        frame = Math.Clamp(value, 0, scene.End); scene.Seek(frame); Draw(true); TimeIndicator(); Inspect();
    }
    double X(double t) => 14 + t / scene.End * Math.Max(1, Ruler.ActualWidth - 28);
    void TimeIndicator()
    {
        Counter.Text = $"{frame:000} / {scene.End:000}";
        Canvas.SetLeft(cursor, X(frame) - 1);
    }
    void Timeline()
    {
        CheckLoop();
        ClipTitle.Text = scene.Clip;
        auto.Content = scene.AutoKey ? "Auto key on" : "Auto key off";
        auto.Background = scene.AutoKey ? Ink("F5B65E") : Ink("353C4D");
        auto.Foreground = scene.AutoKey ? Dark : Brushes.White;
        if (scene.Pending) ClipTitle.Text += "  •  Unsaved pose";
        KeyInfo.Text = $"{scene.Keys.Count} keys   ·   {scene.End / 24f:0.##} s" +
            (scene.ClipCount > 1 ? $"   ·   clip {scene.ClipSlot + 1} of {scene.ClipCount}" : "");
        Ruler.Children.Clear();
        int step = 1; while (X(step) - X(0) < 42 && step < scene.End) step *= 2;
        void Mark(UIElement element, double x, double y)
        {
            Canvas.SetLeft(element, x); Canvas.SetTop(element, y); Ruler.Children.Add(element);
        }
        if (loopA is int first)
        {
            if (loopB is int last)
                Mark(new Border { Background = Mint, Opacity = .13, Height = 40, Width = X(last) - X(first) }, X(first), 23);
            foreach (int edge in new[] { first, loopB ?? first }.Distinct())
                Mark(new Border { Background = Mint, Height = 40, Width = 2 }, X(edge) - 1, 23);
        }
        for (int i = 0; i <= scene.End; i += step)
        {
            Mark(new TextBlock { Text = i.ToString(), FontSize = 11, Foreground = Dim }, X(i) - 4, 3);
            Mark(new Border { Background = Ink("323745"), Height = 40, Width = 1 }, X(i), 23);
        }
        // Gold keys lead steadily to the next one, green keys are eased, and a green square holds.
        foreach (int i in scene.Keys.Keys)
        {
            string ease = scene.EaseAt(i);
            Mark(new Rectangle
            {
                Width = 10, Height = 10, Fill = ease == Easing.Linear ? Ink("F5B65E") : Mint,
                ToolTip = ease == Easing.Linear ? null : Easing.Label(ease),
                RenderTransformOrigin = new(.5, .5), RenderTransform = new RotateTransform(ease == Easing.Hold ? 0 : 45)
            }, X(i) - 5, 36);
        }
        cursor.Height = Math.Max(1, Ruler.ActualHeight); Mark(cursor, X(frame) - 1, 0); TimeIndicator();
    }
    void AnimationPanel()
    {
        ClipPanel();
        ReviewPanel();
        MotionPanel();
        FightPanel();
        if (FacialMotion.Available(rig))
        {
            FacialPanel();
            PerformancePanel();
        }
        Section(Inspector, "Motion between poses");
        if (rig.Rest.ContainsKey("chest"))
        {
            B(Inspector, "Add breathing", () => AnimatePerformance(() =>
                Performance.Breathe(scene, rig, gesturePercent / 100f, Remember), "Added breathing to the clip."));
            Hint("Breathing layers onto the whole clip at the selected strength. Undo before changing its depth.");
            B(Inspector, "Simulate shoulder cape", AddCape);
            Hint("Uses installed Blender for clips up to 10 seconds. Finish the body motion first. Other clips use the resting cape.");
        }
        B(Inspector, "Smooth motion", SmoothMotion).IsEnabled = scene.Keys.Count >= 3;
        Hint("Requires three or more keys. Smoothing records every frame between the first and last keys in this clip. Ctrl+Z restores the original keys.");
        Section(Inspector, "Clip name");
        Field(scene.Clip, v =>
        {
            string name = scene.CheckClipName(v, renaming: true);
            Change(() =>
            {
                if (recording is { } track && track.Clip == scene.Clip) recording = (name, track.Path, track.Start);
                scene.RenameClip(name);
            });
        });
        Section(Inspector, "Length in frames");
        Field(scene.End.ToString(), v =>
        {
            if (!int.TryParse(v, out int n)) throw new InvalidOperationException("Enter the length as a whole number of frames, 24 to a second.");
            scene.CheckLength(n);
            Change(() => scene.SetLength(n));
        });
        if (PlantedPose.Available(rig) && PlantedPose.ScaledLegs(scene))
            Hint(PlantedPose.ScaleHint);
        else if (PlantedPose.Available(rig))
        {
            Section(Inspector, "Stationary motion");
            Hint("For bends and idle poses. Holds both feet at their first position and records every frame between the first and last keys. Finish timing first.");
            B(Inspector, "Hold feet through clip", HoldFeet);
        }
        EasingPanel();
        if (SkirtMotion.HasSkirt(rig))
        {
            Section(Inspector, "Skirt movement");
            Hint("Record two poses, then choose a fabric. This replaces timing curves with frame keys. Duplicate the clip first to keep both. Hand-posed panels keep their turns.");
            var skirt = Row();
            B(skirt, "Light", () => AddSkirtMotion(SkirtMotion.Fabric.Light), false, "Loose folds that catch more wind");
            B(skirt, "Regular", () => AddSkirtMotion(SkirtMotion.Fabric.Regular), false, "Balanced swing and settling");
            B(skirt, "Stiff", () => AddSkirtMotion(SkirtMotion.Fabric.Stiff), false, "Firm folds that follow the hips more closely");
        }
        if (SpringSolver.HasHair(scene, rig))
        {
            Section(Inspector, "Hair movement");
            Hint("Record two poses first. This replaces hair rotations and adds a key on every frame. Undo to restore the original keys.");
            var hair = Row();
            B(hair, "Subtle", () => AddHairMotion(true));
            B(hair, "Flowing", () => AddHairMotion(false));
            B(Inspector, "Loop hair smoothly", () => AnimatePerformance(() =>
                SpringSolver.BakeLoopHair(scene, rig, false, Remember), "Recorded looping hair movement."));
            Hint("Use matching start and end poses. Manually posed strands stay as you set them.");
            B(Inspector, "Load turn example", () => ReplaceClip(() =>
            {
                Stop();
                Poses.ShowcaseAnim(scene, rig);
                SpringSolver.BakeHair(scene, rig);
            }));
        }
        Section(Inspector, "Create motion");
        Hint("1. Pose a character in Rig or position a shape in Model.\n\n2. Press I to save your first key.\n\n3. Click later on the timeline and change the pose. With Auto key off, press I again.\n\n4. Press Space to play and pause. Drag a key to change its timing.");
        B(Inspector, "Go to rig", () => Switch("Rig"));
        if (rig.Base.Count > 0) B(Inspector, "Load wave example", () => ReplaceClip(Wave), true);
        B(Inspector, "Clear keys", () => ReplaceClip(scene.ClearKeys));
        Hint("Each clip has its own keys, length and pose. Positions, rotations and facial expressions animate. Shape, size and material changes apply to every clip. Export puts every clip that has keys into the same file, under its own name.");
    }
    void ClipPanel()
    {
        Section(Inspector, scene.ClipCount == 1 ? "Clip" : $"Clip   /   {scene.ClipCount} in this project");
        Choose(scene.ClipNames(), scene.Clip, ShowClip);
        var row = Row();
        B(row, "New clip", AddClip, false, "Start another animation from the current pose");
        B(row, "Duplicate", DuplicateClip, false, "Copy this clip, with its keys, to a new one");
        if (scene.ClipCount > 1) B(row, "Delete", DeleteClip, false, "Remove this clip. Ctrl+Z brings it back");
    }
    // A pose that is not recorded yet belongs to the clip being left, so ask about it first.
    void ShowClip(string name)
    {
        Stop();
        if (name == scene.Clip) return;
        if (!Settle()) { Inspect(); return; }
        Change(() => scene.UseClip(name));
        Say($"Editing \"{scene.Clip}\".");
    }
    void AddClip()
    {
        Stop();
        if (!Settle()) return;
        Change(() => scene.NewClip(scene.NextTake()));
        Say($"Started \"{scene.Clip}\" from the current pose. Press I to save its first key.");
    }
    void DuplicateClip()
    {
        Stop();
        if (!Settle()) return;
        string from = scene.Clip, name = from.Length > 50 ? from[..50] : from;
        Change(() => scene.CopyClip(scene.FreeClipName(name + " copy")));
        Say($"Copied \"{from}\". You are now editing \"{scene.Clip}\".");
    }
    void DeleteClip()
    {
        Stop();
        if (!Settle()) return;
        string gone = scene.Clip;
        if (recording?.Clip == gone) recording = null;
        Change(() => scene.DeleteClip(gone));
        Say($"Deleted \"{gone}\". Press Ctrl+Z to bring it back.");
    }
    void EasingPanel()
    {
        if (scene.Keys.Count == 0) return;
        if (playing) { Hint("Pause on a key to change how the movement leaves it."); return; }
        int key = frame;
        Section(Inspector, scene.Keys.ContainsKey(key) ? $"Movement after the key at frame {key}" : "Movement between keys");
        if (!scene.Keys.ContainsKey(key)) { Hint("Go to a key on the timeline to choose how the movement leaves it."); return; }
        Choose(Easing.All.Select(e => e.Label), Easing.Label(scene.EaseAt(key)), v => SetEasing([key], Easing.All.First(e => e.Label == v).Kind));
        if (scene.Keys.Count > 1) B(Inspector, "Use for every key", () => SetEasing([.. scene.Keys.Keys], scene.EaseAt(key)));
        if (key == scene.Keys.Keys.Last()) Hint("This is the last key, so its movement shows once there is a later key.");
    }
    void SetEasing(int[] keys, string kind)
    {
        Stop();
        if (!Settle()) { Inspect(); return; }
        Change(() =>
        {
            foreach (int k in keys) scene.SetEase(k, kind);
            scene.Seek(frame);
        });
        Say(keys.Length > 1 ? $"Every key: {Easing.Label(kind).ToLowerInvariant()}." : $"After frame {keys[0]}: {Easing.Label(kind).ToLowerInvariant()}.");
    }
    void SmoothMotion()
    {
        Stop();
        if (!Settle()) return;
        if (scene.Keys.Count < 3) { Say("Record at least three keys first."); return; }
        MotionSmoothing.Apply(scene, Remember);
        Refresh();
        Say("Smoothed the current clip. Press Space to play or Ctrl+Z to undo.");
    }
    void HoldFeet()
    {
        Stop();
        if (!Settle()) return;
        PlantedPose.Hold(scene, rig, Remember);
        Refresh();
        Say("Held the feet in place. Ctrl+Z restores your original keys.");
    }
    void AddHairMotion(bool soft)
    {
        Stop();
        if (!Settle()) return;
        if (scene.Keys.Count < 2) { Say("Record at least two poses first."); return; }
        Change(() => SpringSolver.BakeHair(scene, rig, soft));
        Say("Added hair movement. Press Space to preview or Ctrl+Z to undo.");
    }

    bool simulatingSkirt;

    async void AddSkirtMotion(SkirtMotion.Fabric fabric)
    {
        if (simulatingSkirt) { Say("Skirt simulation is already running."); return; }
        Stop();
        if (!Settle()) return;
        if (scene.Keys.Count < 2) { Say("Record at least two poses first."); return; }
        if (!SkirtMotion.CanBake(scene, rig)) { Say("Every skirt panel has a manual pose. Leave a panel free for simulation."); return; }
        var source = scene;
        string snapshot = source.Pack();
        var panel = Inspector.Children[0];
        var folder = System.IO.Path.GetDirectoryName(file);
        simulatingSkirt = true;
        Say("Simulating the skirt. Stay in Animate and keep the playhead still until it finishes.");
        try
        {
            var next = await Task.Run(() => SimulateSkirt(snapshot, folder, fabric));
            if (!IsLoaded) return;
            // An inspector can contain edits that aren't in the project snapshot yet.
            if (playing || !Inspector.Children.Contains(panel) || Keyboard.FocusedElement is TextBox ||
                Mouse.Captured != null || Mouse.LeftButton == MouseButtonState.Pressed ||
                !ApplySkirtMotion(source, snapshot, next))
                Say("Editing resumed. Skirt motion was discarded.");
        }
        catch (Exception e) { if (IsLoaded) Say("Skirt simulation failed. " + e.Message); }
        finally { simulatingSkirt = false; }
    }

    static Scene SimulateSkirt(string snapshot, string? folder, SkirtMotion.Fabric fabric)
    {
        // The solver updates the rig as it goes. Keep that work off the live scene.
        var copy = Scene.Read(snapshot);
        var model = copy.BuildRig(folder);
        model.Update(copy);
        SkirtMotion.Bake(copy, model, fabric: fabric);
        return copy;
    }

    bool ApplySkirtMotion(Scene source, string snapshot, Scene next)
    {
        if (mode != "Animate" || scene != source || scene.Pack() != snapshot) return false;
        Remember();
        scene.Keys = next.Keys;
        scene.Eases = next.Eases;
        scene.PhysicsOwned = next.PhysicsOwned;
        scene.Seek(scene.Playhead);
        Refresh();
        Say("Skirt movement recorded. Press Space to preview or Ctrl+Z to undo.");
        return true;
    }
    void ReplaceClip(Action action)
    {
        if (scene.Keys.Count > 0 && MessageBox.Show(this, "Replace the current animation keys?", "Animation", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        if (recording?.Clip == scene.Clip) recording = null;
        Change(() => { scene.Pending = false; action(); scene.TidyClips(); });
    }
    void Wave() { Posing.Wave(scene, rig.Expressions.Length > 0); frame = 0; }
}
