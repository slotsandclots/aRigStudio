namespace Studio;

// The "hold" instruction: keeps a hand or foot on something for part of a clip.
public sealed partial class Session
{
    const string HoldUsage = "Write it like this: hold leftHand on Sword   (or: hold rightHand on leftLowerArm of partner at 0 0.05 0 from 24 to 40 ease 5; hold leftFoot on here from 10 to 20)";

    partial void RunHoldCommand(string[] w, string rest, ref bool handled)
    {
        if (!Same(w[0], "hold")) return;
        handled = true;
        if (w.Length < 4 || !Same(w[2], "on")) throw Problem(HoldUsage);
        NeedRecordedPose();
        string limb = Joint(w[1]);
        if (Contacts.Carriers(Rig, limb) == null) throw Problem("Only hands and feet can hold on to something: leftHand, rightHand, leftFoot or rightFoot.");
        var grip = new Grip(limb) { To = Scene.End };
        // Settings are read from the end, so the name of an object can hold any of their words.
        int end = w.Length;
        var given = new HashSet<string>();
        while (true)
        {
            string? word = end - 2 > 3 && IsNumber(w[end - 1]) && Simple(w[end - 2]) is "from" or "to" or "ease" ? Simple(w[end - 2])
                : end - 4 > 3 && Same(w[end - 4], "at") && w[(end - 3)..end].All(IsNumber) ? "at" : null;
            if (word == null) break;
            if (!given.Add(word)) throw Problem($"\"{word}\" is there twice. " + HoldUsage);
            if (word == "at") { grip.At = new(Number(w[end - 3]), Number(w[end - 2]), Number(w[end - 1])); end -= 4; continue; }
            if (!int.TryParse(w[end - 1], System.Globalization.NumberStyles.None, Plain, out int frames)) throw Problem($"\"{word}\" needs a whole number of frames.");
            if (word == "from") grip.From = frames; else if (word == "to") grip.To = frames; else grip.Ease = frames;
            end -= 2;
        }
        string label;
        if (end - 2 > 3 && Same(w[end - 2], "of") && Same(w[end - 1], "partner"))
        {
            grip.Partner = Partner ?? throw Problem("There is no partner yet. Bring one in first: partner rival.arig");
            string name = string.Join(' ', w[3..(end - 2)]);
            var things = grip.Partner.Scene.Props.FindAll(p => Same(p.Name, name));
            if (grip.Partner.Rig.Bones.Find(b => Same(b.Name, name)) is { } bone) (grip.Target, label) = (bone.Name, bone.Name);
            else if (things.Count == 1) (grip.Target, label) = (things[0].Id, $"\"{things[0].Name}\"");
            else throw Problem(things.Count > 1 ? $"The partner has {things.Count} objects called \"{name}\"." : $"The partner has no joint or object called \"{name}\".");
            label += " of the partner";
        }
        else if (end == 4 && Same(w[3], "here"))
        {
            if (grip.At != null) throw Problem("\"here\" is the spot where the hand or foot is, so leave out \"at\".");
            label = "one spot";
        }
        else (grip.Target, label) = Holder(string.Join(' ', w[3..end]));

        GripReport report = default;
        report = Contacts.Hold(Scene, Rig, grip, Remember);
        Say($"{limb} holds on to {label} from frame {grip.From} to {grip.To}.");
        if (report.Miss > .01f)
            Say($"It cannot quite reach: at frame {report.Frame} it is {(report.Miss * 100).ToString("0", Plain)} cm short. " +
                (grip.Partner != null ? "Move the characters closer with clip place." : "Move the body or the target closer."));
    }
}
