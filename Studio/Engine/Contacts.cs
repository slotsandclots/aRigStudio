namespace Studio;

// What a hand or foot holds on to. Without a joint or object it is a spot in the world.
internal sealed record Grip(string Limb)
{
    // A joint's name or an object's Id, in this project or in the partner's. Empty is a fixed spot.
    public string Target = "";
    public Partner? Partner;
    // Where on the target to touch, in metres along the target's own directions. Left out, the
    // hand keeps the place and the turn it has on the target when the hold starts.
    public V? At;
    public int From, To;
    // Frames to move onto the target before the hold and away from it afterwards.
    public int Ease = 5;
}
// How far the limb stayed away from its target at worst, in metres, and when.
internal readonly record struct GripReport(float Miss, int Frame);

// Keeps a hand or foot on something that moves: a weapon in the other hand, the character's own
// body, a prop, or another fighter. Every frame is worked out from where the target really is
// and stored as ordinary turns, so exports and other tools need to know nothing about it.
internal static class Contacts
{
    // The two joints that carry a hand or foot, from the top.
    internal static (string Upper, string Middle)? Carriers(Rig rig, string limb)
    {
        if (!limb.EndsWith("Hand", StringComparison.Ordinal) && !limb.EndsWith("Foot", StringComparison.Ordinal)) return null;
        string Above(string name) => rig.Bones.Find(b => b.Name == name)?.Parent ?? "";
        string middle = Above(limb), upper = middle == "" ? "" : Above(middle);
        return upper == "" ? null : (upper, middle);
    }

    // Whether moving "joint" would carry the target along, which would make a hold chase itself.
    static bool Carries(Scene scene, Rig rig, string joint, string target)
    {
        for (int guard = 0; target != "" && guard < 10_000; guard++)
        {
            if (target == joint) return true;
            target = scene.Props.Find(p => p.Id == target)?.Parent ?? rig.Bones.Find(b => b.Name == target)?.Parent ?? "";
        }
        return false;
    }

    internal static GripReport Hold(Scene scene, Rig rig, Grip grip, Action? beforeApply = null)
    {
        if (Carriers(rig, grip.Limb) is not var (upper, middle)) throw new InvalidOperationException("Choose a hand or a foot of a character with a skeleton.");
        if (scene.Pending) throw new InvalidOperationException("Save or discard the current pose first.");
        if (scene.Keys.Count == 0) throw new InvalidOperationException("This clip has no keys yet. Record or import a movement first.");
        if (grip.From < 0 || grip.To < grip.From || grip.To > scene.End) throw new InvalidOperationException($"Choose a start and an end between frame 0 and frame {scene.End}, with the end after the start.");
        if (grip.Ease is < 0 or > 48) throw new InvalidOperationException("Easing in and out can take 0 to 48 frames.");
        if (grip.At is { } spot && !(spot.Length() <= 10)) throw new InvalidOperationException("Keep the spot within 10 metres of the target.");
        if (grip.Target != "" && grip.Partner == null && Carries(scene, rig, upper, grip.Target))
            throw new InvalidOperationException("That moves along with the same arm or leg, so it cannot hold on to it. Choose something else.");
        if (grip.Partner is { } other && !other.Rig.Bones.Any(b => b.Name == grip.Target) && !other.Scene.Props.Any(p => p.Id == grip.Target) ||
            grip.Partner == null && grip.Target != "" && !rig.Bones.Any(b => b.Name == grip.Target) && !scene.Props.Any(p => p.Id == grip.Target))
            throw new InvalidOperationException("The thing to hold on to is not there any more.");

        // Poses are tried on a bare skeleton, so the picture and the project stay as they are.
        var bare = rig.Skeleton();
        var still = scene.Values.Where(v => !Scene.Animated(v.Key)).ToDictionary();
        var stand = new Scene { Model = scene.Model, Props = scene.Props, Groups = scene.Groups, Joints = scene.Joints };
        void Pose(Dictionary<string, float> pose)
        {
            stand.Values = new(still);
            foreach (var (k, v) in pose) stand.Values[k] = v;
            bare.Stand(stand);
        }
        (V Place, Quaternion Turn) Target(int frame)
        {
            if (grip.Target == "") return (V.Zero, Quaternion.Identity);
            M at;
            if (grip.Partner is { } them) { them.Stand(frame); at = them.Rig.World[grip.Target]; }
            else at = bare.World[grip.Target];
            return (at.Translation, Turns.Of(at));
        }
        // With a spot given, the knuckles go there: a wrist inside a face is not a punch.
        string knuckles = grip.Limb.Replace("Hand", "MiddleProximal");
        V Tip() => grip.Limb.EndsWith("Hand", StringComparison.Ordinal) && bare.World.TryGetValue(knuckles, out var k) ? k.Translation - bare.World[grip.Limb].Translation : default;

        // Where the limb sits on its target when the hold starts.
        var first = new Dictionary<string, float>(scene.Values);
        Easing.Sample(scene.Keys, scene.Eases, grip.From, scene.Tracks(), first);
        Pose(first);
        V held = default; var turned = Quaternion.Identity;
        if (grip.At == null)
        {
            var (place, turn) = Target(grip.From);
            var back = Quaternion.Inverse(turn);
            held = V.Transform(bare.World[grip.Limb].Translation - place, back);
            turned = Quaternion.Normalize(back * Turns.Of(bare.World[grip.Limb]));
        }

        // The frame before and after are recorded as they were, so the change cannot reach past them.
        int start = Math.Max(0, grip.From - grip.Ease - 1), end = Math.Min(scene.End, grip.To + grip.Ease + 1);
        var worst = new GripReport(0, grip.From);
        MotionLayer.Apply(scene, start, end, (i, pose) =>
        {
            int frame = start + i;
            float away = Math.Max(grip.From - frame, frame - grip.To);
            float share = away <= 0 ? 1 : 1 - away / (grip.Ease + 1f);
            if (share <= 0) return;
            share = share * share * (3 - 2 * share);
            Pose(pose);
            V was = bare.World[grip.Limb].Translation, goal = default;
            var facing = Turns.Of(bare.World[grip.Limb]);
            var (place, turn) = Target(frame);
            // With a spot given, the hand still faces the way the movement had it.
            var aim = Quaternion.Slerp(facing, grip.At == null ? Quaternion.Normalize(turn * turned) : facing, share);
            // Arm length sliders skew the hand a little as the arm turns, so the knuckles are
            // measured again after each try.
            for (int tries = grip.At == null ? 1 : 3; tries > 0; tries--)
            {
                goal = place + V.Transform(grip.At ?? held, turn) - (grip.At == null ? default : Tip());
                Posing.Reach(stand, bare, grip.Limb, V.Lerp(was, goal, share));
                bare.Stand(stand);
                Turns.Write(stand.Values, "r/", grip.Limb, Turns.Angles(Quaternion.Inverse(Turns.Of(bare.World[middle])) * aim, null));
                bare.Stand(stand);
            }
            foreach (string joint in new[] { upper, middle, grip.Limb })
                Turns.Write(pose, "r/", joint, Turns.Angles(stand.Rotation(joint), Turns.Read(pose, "r/", joint)));
            if (away > 0) return;
            float miss = V.Distance(bare.World[grip.Limb].Translation, goal);
            if (miss > worst.Miss) worst = new(miss, frame);
        }, beforeApply);
        rig.Update(scene);
        return worst;
    }
}
