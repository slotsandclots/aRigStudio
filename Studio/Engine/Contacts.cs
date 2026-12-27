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
        Joint Bone(string name) => bare.Bones.First(b => b.Name == name);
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
        float Share(int frame)
        {
            float away = Math.Max(grip.From - frame, frame - grip.To), share = away <= 0 ? 1 : Math.Max(0, 1 - away / (grip.Ease + 1f));
            return share * share * (3 - 2 * share);
        }
        V Goal(int frame)
        {
            var (place, turn) = Target(frame);
            return place + V.Transform(grip.At ?? held, turn) - (grip.At == null ? default : Tip());
        }

        // On its way to the hold the limb swings round the shoulder or hip. In a straight line, a
        // hanging hand going overhead would pass through the shoulder and fold the arm right up.
        static V Toward(V a, V from, V to, float share)
        {
            if (share >= 1) return to;
            V one = from - a, two = to - a;
            float near = one.Length(), far = two.Length();
            if (Math.Min(near, far) < 1e-4f) return V.Lerp(from, to, share);
            var turn = Quaternion.Slerp(Quaternion.Identity, SpringSolver.FromToRotation(one / near, two / far), share);
            return a + V.Transform(one / near, turn) * float.Lerp(near, far, share);
        }

        // Each frame on its own can say something quite different about where the elbow points than
        // the one before, for instance when the arm folds right over. So all of them are asked
        // first, and the elbow is then taken round no faster than an arm can swing.
        const float Fastest = 25 * (MathF.PI / 180);
        int count = end - start + 1;
        var tracks = scene.Tracks();
        var steady = new V[count];
        var swivel = new float[count];
        V line = default;
        for (int i = 0; i < count; i++)
        {
            var pose = new Dictionary<string, float>(scene.Values);
            Easing.Sample(scene.Keys, scene.Eases, start + i, tracks, pose);
            Pose(pose);
            V a = bare.World[upper].Translation, b = bare.World[middle].Translation, c = bare.World[grip.Limb].Translation;
            V to = Toward(a, c, Goal(start + i), Share(start + i)) - a;
            V axis = to.LengthSquared() > 1e-8f ? V.Normalize(to) : i > 0 ? line : V.Normalize(c - a);
            V bend = Posing.Bend(bare, upper, a, b, c, axis);
            // The direction carried along from the frame before, and how far round from it this one is.
            V carried = i > 0 ? V.Transform(steady[i - 1], SpringSolver.FromToRotation(line, axis)) : bend;
            carried -= axis * V.Dot(carried, axis);
            if (carried.LengthSquared() < 1e-10f) carried = V.Cross(axis, Math.Abs(axis.X) < .8f ? V.UnitX : V.UnitY);
            steady[i] = V.Normalize(carried); line = axis;
            if (i == 0) continue;
            float round = bend.LengthSquared() < 1e-10f ? swivel[i - 1] : MathF.Atan2(V.Dot(V.Cross(steady[i], bend), axis), V.Dot(steady[i], bend));
            swivel[i] = round + MathF.Round((swivel[i - 1] - round) / MathF.Tau) * MathF.Tau;
        }
        // Halfway between the highest and lowest course that keep the pace leaves slower parts alone.
        float Paced(int i)
        {
            float low = swivel[i], high = swivel[i];
            for (int k = Math.Max(0, i - 48); k <= Math.Min(count - 1, i + 48); k++)
            {
                low = Math.Min(low, swivel[k] + Fastest * Math.Abs(i - k));
                high = Math.Max(high, swivel[k] - Fastest * Math.Abs(i - k));
            }
            return (low + high) / 2;
        }

        var worst = new GripReport(0, grip.From);
        var before = new Dictionary<string, V>();
        MotionLayer.Apply(scene, start, end, (i, pose) =>
        {
            int frame = start + i;
            float share = Share(frame);
            foreach (string joint in new[] { upper, middle, grip.Limb }) before.TryAdd(joint, Turns.Read(pose, "r/", joint));
            if (share <= 0) return;
            Pose(pose);
            V a = bare.World[upper].Translation, was = bare.World[grip.Limb].Translation;
            var facing = Turns.Of(bare.World[grip.Limb]);
            var turn = Target(frame).Turn;
            // With a spot given, the hand still faces the way the movement had it.
            var aim = Quaternion.Slerp(facing, grip.At == null ? Quaternion.Normalize(turn * turned) : facing, share);
            // Size sliders squeeze the lower arm and hand differently as the elbow turns, so the
            // lengths and the knuckles are measured again after each try.
            for (int tries = 0; tries < 8; tries++)
            {
                V to = Toward(a, was, Goal(frame), share) - a;
                float up = V.Distance(a, bare.World[middle].Translation), low = V.Distance(bare.World[middle].Translation, bare.World[grip.Limb].Translation);
                if (to.LengthSquared() < 1e-8f || Math.Min(up, low) < 1e-4f) return;
                V axis = V.Normalize(to);
                float d = Math.Clamp(to.Length(), Math.Abs(up - low) + 1e-5f, up + low), x = (up * up - low * low + d * d) / (2 * d);
                V bend = V.Transform(steady[i], Quaternion.CreateFromAxisAngle(axis, Paced(i)));
                bend = V.Normalize(bend - axis * V.Dot(bend, axis));
                Posing.Aim(stand, bare, Bone(upper), bare.World[middle].Translation, a + axis * x + bend * MathF.Sqrt(Math.Max(0, up * up - x * x)));
                bare.Stand(stand);
                Posing.Aim(stand, bare, Bone(middle), bare.World[grip.Limb].Translation, a + axis * d);
                bare.Stand(stand);
                Turns.Write(stand.Values, "r/", grip.Limb, Turns.Angles(Quaternion.Inverse(Turns.Of(bare.World[middle])) * aim, null));
                bare.Stand(stand);
                if (V.Distance(bare.World[grip.Limb].Translation, Toward(a, was, Goal(frame), share)) < 1e-4f) break;
            }
            foreach (string joint in new[] { upper, middle, grip.Limb })
                Turns.Write(pose, "r/", joint, before[joint] = Turns.Angles(stand.Rotation(joint), before[joint]));
            if (share < 1) return;
            float miss = V.Distance(bare.World[grip.Limb].Translation, Goal(frame));
            if (miss > worst.Miss) worst = new(miss, frame);
        }, beforeApply);
        rig.Update(scene);
        return worst;
    }
}
