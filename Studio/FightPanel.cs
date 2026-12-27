using System.Globalization;
namespace Studio;

// Putting a fight together in the Animate panel: joining, placing and timing clips, holding on to
// things, and a second character to act against.
public partial class Editor
{
    const string AddToJoin = "Add a clip…", ThisSpot = "This spot";
    // What is typed in the boxes, kept because the panel is drawn again after every click.
    readonly List<string> joinClips = [];
    string joinName = "", joinBlend = "6", placeX = "0", placeZ = "0", placeFacing = "";
    string speedFrom = "", speedTo = "", speedPercent = "50", freezeFor = "4";
    bool speedSmooth;
    string holdLimb = "leftHand", holdFrom = "", holdTo = "", holdEase = "5", holdX = "", holdY = "", holdZ = "";
    (string Id, bool Theirs) holdOn = ("", false);
    // The last hold that fell short, shown for as long as the keys it made are in use.
    (object Keys, string Text)? holdShort;
    string? fightSession;
    // Another project, only looked at. It stays when another scene is opened, like in the no-mouse mode.
    Partner? partner;
    string partnerPath = "";

    void FightPanel()
    {
        // Frames and names typed for one project mean nothing in the next.
        if (fightSession != session)
        {
            fightSession = session; joinClips.Clear(); holdShort = null; holdOn = ("", false);
            joinName = placeFacing = speedFrom = speedTo = holdFrom = holdTo = holdX = holdY = holdZ = ""; placeX = placeZ = "0";
        }
        if (rig.Bones.Any(b => b.Name == "hips")) { JoinAndPlacePanel(); TimingPanel(); HoldPanel(); }
        // Someone who opens a scene without a skeleton still needs a way to remove the partner.
        else if (partner == null) return;
        PartnerPanel();
    }
    static void Box(Panel host, string label, string name, string value, Action<string> set, double width = 46)
    {
        Text(host, label);
        var box = new TextBox { Text = value, Width = width };
        System.Windows.Automation.AutomationProperties.SetName(box, name);
        box.TextChanged += (_, _) => set(box.Text.Trim());
        host.Children.Add(box);
    }
    void JoinAndPlacePanel()
    {
        Section(Inspector, "Fight moves   /   Join clips");
        // Clips can be renamed or deleted while they wait in the list.
        joinClips.RemoveAll(c => !scene.ClipNames().Contains(c));
        Choose(scene.ClipNames().Prepend(AddToJoin), AddToJoin, v => { if (v != AddToJoin) { joinClips.Add(v); Inspect(); } });
        if (joinClips.Count == 0) Hint("Pick clips in the order they should play. The same clip can be used more than once.");
        else
        {
            Hint(string.Join("   →   ", joinClips));
            var list = Row();
            B(list, "Take off last", () => { joinClips.RemoveAt(joinClips.Count - 1); Inspect(); });
            B(list, "Start over", () => { joinClips.Clear(); Inspect(); });
        }
        var row = Row();
        Box(row, "Name", "Joined clip name", joinName == "" ? scene.FreeClipName("Fight") : joinName, v => joinName = v, 110);
        Box(row, "Blend", "Blend frames", joinBlend, v => joinBlend = v);
        B(row, "Join", JoinClips, joinClips.Count > 1, "Make a new clip. Each one starts where the one before ended, and neighbours overlap by the blend");

        Section(Inspector, "Fight moves   /   Place clip");
        row = Row();
        Box(row, "X", "Place X", placeX, v => placeX = v);
        Box(row, "Z", "Place Z", placeZ, v => placeZ = v);
        Box(row, "Facing", "Place facing", placeFacing, v => placeFacing = v);
        B(row, "Place", PlaceClip, false, "Move the whole clip so it starts with the hips over that spot");
        Hint("Metres from the middle. Facing 0 is the front, 90 the character’s left, 180 the back. Empty keeps the direction.");
    }
    void TimingPanel()
    {
        Section(Inspector, "Timing");
        var row = Row();
        Box(row, "From", "Speed from frame", speedFrom, v => speedFrom = v);
        Box(row, "to", "Speed to frame", speedTo, v => speedTo = v);
        Box(row, "at %", "Speed in percent", speedPercent, v => speedPercent = v);
        row = Row();
        B(row, "Smooth", () => { speedSmooth = !speedSmooth; Inspect(); }, speedSmooth, "Ease into the new speed and back out of it");
        B(row, "Change speed", ChangeSpeed, false, "Below 100% is slow motion. Later frames move along and the clip changes length");
        row = Row();
        Box(row, "Stay here for", "Freeze frames", freezeFor, v => freezeFor = v);
        Text(row, "frames");
        B(row, "Freeze", FreezeHere, false, "Stay on the current frame, as when a hit lands");
        Hint("Empty frames mean the start and the end of the clip.");
    }
    void HoldPanel()
    {
        // Named the way a person says it, with the joint behind it.
        var limbs = new[] { ("leftHand", "Left hand"), ("rightHand", "Right hand"), ("leftFoot", "Left foot"), ("rightFoot", "Right foot") }
            .Where(l => Contacts.Carriers(rig, l.Item1) != null).ToArray();
        if (limbs.Length == 0) return;
        if (!limbs.Any(l => l.Item1 == holdLimb)) holdLimb = limbs[0].Item1;
        Section(Inspector, "Hold on to something");
        Choose(limbs.Select(l => l.Item2), limbs.First(l => l.Item1 == holdLimb).Item2, v => { holdLimb = limbs.First(l => l.Item2 == v).Item1; Inspect(); });
        var things = HoldTargets();
        if (!things.Any(t => t.On == holdOn)) holdOn = ("", false);
        Choose(things.Select(t => t.Label), things.Find(t => t.On == holdOn).Label, v => { holdOn = things.Find(t => t.Label == v).On; Inspect(); });
        var row = Row();
        Box(row, "From", "Hold from frame", holdFrom, v => holdFrom = v);
        Box(row, "to", "Hold to frame", holdTo, v => holdTo = v);
        Box(row, "ease", "Hold ease frames", holdEase, v => holdEase = v);
        if (holdOn.Id != "")
        {
            row = Row();
            Box(row, "Spot X", "Hold spot X", holdX, v => holdX = v);
            Box(row, "Y", "Hold spot Y", holdY, v => holdY = v);
            Box(row, "Z", "Hold spot Z", holdZ, v => holdZ = v);
        }
        B(Inspector, "Hold", HoldOn, false, "Records every frame of the hold. Ctrl+Z takes it back");
        if (holdShort is { } s && ReferenceEquals(s.Keys, scene.Keys)) Text(Inspector, s.Text, Ink("F5B65E"));
        Hint(holdOn.Id == "" ? "Stays where it is at the first frame. Empty frames mean the whole clip." :
            "Leave the spot empty to keep the place and turn it has at the first frame, or give metres along the target’s left, up and front. Empty frames mean the whole clip.");
    }
    // Everything that can be held on to. Numbers keep objects with the same name apart.
    List<(string Label, (string Id, bool Theirs) On)> HoldTargets()
    {
        static IEnumerable<(string, string)> Objects(Scene s) => s.Props.Select((p, i) => ($"{i + 1}  ·  {p.Name}", p.Id));
        static IEnumerable<(string, string)> Joints(Rig r) => r.Bones.Select(b => (b.Name, b.Name));
        var things = new List<(string, (string, bool))> { (ThisSpot, ("", false)) };
        things.AddRange(Objects(scene).Select(o => (o.Item1, (o.Item2, false))));
        if (partner != null) things.AddRange(Joints(partner.Rig).Concat(Objects(partner.Scene)).Select(o => ("partner  ·  " + o.Item1, (o.Item2, true))));
        things.AddRange(Joints(rig).Select(o => (o.Item1, (o.Item2, false))));
        return things;
    }
    void PartnerPanel()
    {
        Section(Inspector, "Partner");
        if (partner is { } p)
        {
            Hint($"{p.File}   ·   {p.Scene.End} frames");
            // The old choice goes back in the box when the project cannot be opened again.
            Choose(p.Scene.ClipNames(), p.Clip, v => { try { LoadPartner(partnerPath, v); } catch { Inspect(); throw; } });
        }
        var row = Row();
        B(row, "Open another character", OpenPartner, false, "Choose a saved project to show next to this one");
        if (partner != null)
        {
            B(row, "Fit both", FitBoth, false, "Show both characters in the view");
            B(row, "Remove", RemovePartner, false, "Show this character alone again");
        }
        Hint(partner == null ? "Shows a second character from its own project while you animate this one." :
            "Shown in Character, Rig and Animate. It follows the timeline but is never changed, saved or exported here. Open it again after changing its project.");
    }

    // ---- What the buttons do ------------------------------------------------------------

    static InvalidOperationException Wrong(string message) => new(message);
    static int Frames(string text, int empty) => text == "" ? empty :
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : throw Wrong($"\"{text}\" is not a whole number of frames.");
    static float Decimal(string text, string what) =>
        float.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) && float.IsFinite(v) ? v
            : throw Wrong(text == "" ? $"Enter a number for {what}." : $"\"{text}\" is not a number for {what}.");
    static string Short(float v) => (MathF.Round(v, 2) + 0f).ToString("0.##", CultureInfo.InvariantCulture);
    // The engine checks everything before it calls Remember, so a refused action leaves no undo step.
    void Fight(Func<string> action)
    {
        Stop();
        if (!Settle()) return;
        string done = action();
        Refresh();
        Say(done);
    }
    void JoinClips() => Fight(() =>
    {
        if (joinClips.Count < 2) throw Wrong("Pick at least two clips to join. The same clip can be picked twice.");
        ClipMoves.Join(scene, rig, joinName == "" ? scene.FreeClipName("Fight") : joinName, joinClips, Frames(joinBlend, 0), beforeApply: Remember);
        joinClips.Clear(); joinName = "";
        return $"Made \"{scene.Clip}\", {scene.End} frames long. The original clips are unchanged. Press Space to play it.";
    });
    void PlaceClip() => Fight(() =>
    {
        float x = Decimal(placeX, "X"), z = Decimal(placeZ, "Z");
        float faces = ClipMoves.Place(scene, rig, x, z, placeFacing == "" ? null : Decimal(placeFacing, "facing"), Remember);
        return $"{(scene.Keys.Count > 0 ? $"\"{scene.Clip}\" now starts" : "The pose now stands")} at {Short(x)}, {Short(z)}, facing {Short(faces)}°.";
    });
    void ChangeSpeed() => Fight(() =>
    {
        int start = Frames(speedFrom, 0), end = Frames(speedTo, scene.End);
        float percent = Decimal(speedPercent.TrimEnd('%', ' '), "the speed in percent");
        int length = ClipMoves.Retime(scene, rig, start, end, percent / 100, speedSmooth, Remember);
        // The frames typed before belong to the old timing.
        speedFrom = speedTo = "";
        return length == end - start ? $"Frames {start} to {end} take as long as before at that speed, so nothing moved."
            : $"Frames {start} to {end} now take {length} frames. The clip is {scene.End} frames long.";
    });
    void FreezeHere() => Fight(() =>
    {
        int at = scene.Playhead, extra = Frames(freezeFor, 0);
        ClipMoves.Freeze(scene, rig, at, extra, Remember);
        return $"Frame {at} now stays for {extra} more {(extra == 1 ? "frame" : "frames")}. The clip is {scene.End} frames long.";
    });
    void HoldOn() => Fight(() =>
    {
        // Undo can take away an object that was chosen here.
        if (HoldTargets().Find(t => t.On == holdOn).Label is not { } label) throw Wrong("The thing to hold on to is not there any more.");
        bool spot = holdOn.Id != "" && (holdX + holdY + holdZ) != "";
        static float Along(string text) => text == "" ? 0 : Decimal(text, "the spot");
        var grip = new Grip(holdLimb)
        {
            Target = holdOn.Id, Partner = holdOn.Theirs ? partner : null, From = Frames(holdFrom, 0), To = Frames(holdTo, scene.End), Ease = Frames(holdEase, 0),
            At = spot ? new V(Along(holdX), Along(holdY), Along(holdZ)) : null
        };
        var report = Contacts.Hold(scene, rig, grip, Remember);
        string who = holdLimb switch { "leftHand" => "The left hand", "rightHand" => "The right hand", "leftFoot" => "The left foot", _ => "The right foot" };
        holdShort = null;
        if (report.Miss > .01f)
            holdShort = (scene.Keys, $"It cannot quite reach: at frame {report.Frame} it is {report.Miss * 100:0} cm short. " +
                (holdOn.Theirs ? "Move the characters closer with Place." : "Move the body or the target closer."));
        return $"{who} {(holdOn.Id == "" ? "stays on one spot" : $"holds on to {label}")} from frame {grip.From} to {grip.To}." + (holdShort is { } s ? " " + s.Text : "");
    });

    // ---- The partner --------------------------------------------------------------------

    void OpenPartner()
    {
        Stop();
        var d = new OpenFileDialog { Title = "Choose the other character", Filter = Filter };
        if (d.ShowDialog(this) != true) return;
        LoadPartner(d.FileName);
        FitBoth();
    }
    // Always opened from the file: this also picks up changes made to it since.
    void LoadPartner(string path, string? clip = null)
    {
        Stop();
        Partner next;
        Mouse.OverrideCursor = Cursors.Wait;
        try { next = Partner.Open(path, clip, scene.Clip); next.At(scene.Playhead); }
        finally { Mouse.OverrideCursor = null; }
        (partner, partnerPath) = (next, path);
        Inspect(); Draw();
        Say($"{next.File} plays \"{next.Clip}\" next to this character. Only this project is changed and saved.");
    }
    void RemovePartner()
    {
        Stop();
        partner = null;
        Inspect(); Draw();
        Say("Showing this character alone.");
    }
    // What the view shows. The partner's surfaces have the same names as this character's, and its
    // objects cannot be edited, so it stays out wherever a click picks or paints one of them. In
    // these modes a click only ever picks a joint, and those are this character's own.
    (Scene Scene, Rig Rig) OnStage() => mode == "Animate" || mode == "Rig" && !View.WeightPainting || mode == "Character" && creatorPanel == null && !designingFace
        ? Stage.Together(scene, rig, partner) : (scene, rig);
    void FitBoth()
    {
        var (both, stage) = OnStage();
        var pts = Stage.Points(both, stage).ToArray();
        if (pts.Length == 0) return;
        V min = pts.Aggregate(V.Min), max = pts.Aggregate(V.Max), size = max - min;
        View.Center = (min + max) / 2;
        View.Zoom = Math.Clamp(1.75f / Math.Max(.001f, Math.Max(size.Y, Math.Max(size.X, size.Z))), .003f, 150);
        Draw();
    }
}
