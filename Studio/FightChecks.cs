namespace Studio;

public partial class Editor
{
    // Works the fight controls in Animate through the boxes and buttons themselves.
    partial void CheckFight(Action<string> capture, Action<bool, string> require)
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
        // The first box that holds one of these is always the right one.
        void Pick(string box, string label) => Find<ComboBox>(Inspector).First(c => c.Items.Contains(box)).SelectedItem = label;
        void Type(string name, string text) => Find<TextBox>(Inspector).First(t => System.Windows.Automation.AutomationProperties.GetName(t) == name).Text = text;
        // A refused action has to say why, change nothing and leave nothing to undo.
        void Refused(Action action, string what)
        {
            string before = scene.Pack(); int steps = undo.Count; bool refused = false;
            try { action(); } catch (InvalidOperationException) { refused = true; }
            require(refused && scene.Pack() == before && undo.Count == steps, what);
        }

        // Someone to fight: the same character, 1.2 metres to the side and facing the other way.
        var rival = new Scene { Model = "Mira" }; var rivalRig = new Rig("Mira");
        Posing.Wave(rival, true); rivalRig.Update(rival);
        ClipMoves.Place(rival, rivalRig, 1.2f, 0, 180);
        rival.Save("checks/Rival.arig");
        string rivalFile = File.ReadAllText("checks/Rival.arig");

        LoadScene(new() { Model = "Mira" }, null);
        Wave(); Switch("Animate");
        string wave = scene.Pack();
        Refused(JoinClips, "Joining nothing");
        Pick(AddToJoin, "Wave"); Pick(AddToJoin, "Wave");
        require(joinClips.SequenceEqual(["Wave", "Wave"]), "Clips to join");
        Type("Joined clip name", "Fight"); Type("Blend frames", "6"); Press("Join");
        require(scene.Clip == "Fight" && scene.End == 138 && scene.ClipCount == 2 && undo.Count == 1 && joinClips.Count == 0, "Join clips");

        Type("Place X", "-0.2"); Type("Place Z", "0.1"); Type("Place facing", "90"); Press("Place");
        V hips = rig.World["hips"].Translation;
        require(Math.Abs(hips.X + .2f) < .001f && Math.Abs(hips.Z - .1f) < .001f && rig.World["hips"].M31 > .9f && undo.Count == 2, "Place clip");

        Type("Speed from frame", "24"); Type("Speed to frame", "40"); Type("Speed in percent", "50"); Press("Change speed");
        require(scene.End == 154 && undo.Count == 3, "Slow motion");
        Go(10); Type("Freeze frames", "4"); Press("Freeze");
        // The timeline moves on to the end of the freeze.
        require(scene.End == 158 && frame == 14 && undo.Count == 4, "Freeze");
        float arm = scene.Get("r/rightUpperArm/z");
        Go(10); require(scene.Get("r/rightUpperArm/z") == arm, "Frozen pose moved");
        Go(16); require(scene.Get("r/rightUpperArm/z") != arm, "Movement did not go on after the freeze");
        speedPercent = "fast"; Refused(ChangeSpeed, "Speed that is not a number"); speedPercent = "50";

        string alone = scene.Pack();
        LoadPartner("checks/Rival.arig"); Camera(0, 0); FitBoth();
        require(partner?.Clip == "Wave" && partner.Frame == 16 && scene.Pack() == alone, "Open a partner");
        capture("fight-partner");
        // Where a click on the partner's chest lands. The capture laid the window out.
        V chest = View.Project(partner!.Rig.World["chest"].Translation);
        var there = new Point(chest.X, chest.Y);
        require(View.Pick(there).id != "", "The partner is not shown in Animate");
        Go(30); require(partner.Frame == 30, "The partner does not follow the timeline");
        Go(120); require(partner.Frame == partner.Scene.End, "The partner does not wait at its end");
        // Its surfaces share their names with this character's, so it must not be there to click.
        foreach (string other in new[] { "Model", "Materials" })
        {
            Switch(other);
            require(View.Pick(there).id == "", "The partner can be clicked in " + other);
        }
        Switch("Rig"); capture("fight-partner-rig");
        require(View.Pick(there).id != "" && View.PickJoint(there) == "", "The partner has joints to drag");
        Switch("Animate"); Go(16);
        require(scene.Pack() == alone, "Looking at the partner changed the project");

        // The chest is in reach, the partner is not.
        Pick("Left hand", "Left hand"); Pick(ThisSpot, "chest");
        Type("Hold from frame", "10"); Type("Hold to frame", "20"); Press("Hold");
        require(undo.Count == 5 && holdShort == null && scene.Pack() != alone, "Hold on to the chest");
        History(undo, redo);
        require(scene.Pack() == alone && partner != null, "Undo a hold");
        Pick(ThisSpot, "partner  ·  head"); Type("Hold spot Y", "0.05"); Press("Hold");
        require(undo.Count == 5 && holdShort != null && Status.Text.Contains("cannot quite reach"), "Say that the partner is out of reach");
        InspectorScroll.ScrollToEnd(); capture("fight-hold");
        holdTo = "999"; Refused(HoldOn, "Hold past the end"); holdTo = "20";
        while (undo.Count > 0) History(undo, redo);
        require(scene.Pack() == wave && partner != null, "Undo the fight");

        // Another project keeps the partner, and one without a skeleton can still remove it.
        LoadScene(new() { Model = "Nova" }, null); Switch("Animate"); capture("fight-partner-nova");
        LoadScene(new() { Model = "Empty" }, null); Switch("Animate");
        Press("Remove");
        require(partner == null && File.ReadAllText("checks/Rival.arig") == rivalFile, "Remove the partner");
    }
}
