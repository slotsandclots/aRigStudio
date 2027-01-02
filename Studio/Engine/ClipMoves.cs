namespace Studio;

// Puts whole clips together, stands them somewhere else and changes their speed. Everything is
// checked and worked out first, so a refused change leaves the project alone.
public static class ClipMoves
{
    const int Longest = 2400, Whole = 360;
    static InvalidOperationException Problem(string message) => new(message);
    static void NeedRecorded(Scene scene)
    {
        if (scene.Pending) throw Problem("Save or discard the current pose first.");
    }

    // ---- Joining ------------------------------------------------------------------------

    internal static IEnumerable<string> SkirtTracks(string joint)
    {
        foreach (char kind in "rt")
            foreach (char axis in "xyz")
                yield return $"{kind}/{joint}/{axis}";
    }

    // One clip as something that can be asked for its pose at any time.
    sealed class Source
    {
        internal readonly string Name;
        internal readonly int End;
        internal readonly HashSet<string> Owned;
        internal readonly SortedDictionary<int, Dictionary<string, float>> Keys;
        internal readonly SortedDictionary<int, string>? Eases;
        readonly Dictionary<string, float> still;
        readonly string[] tracks, turning;
        internal Source(Scene scene, string name)
        {
            var other = name == scene.Clip ? null : scene.OtherClips!.Find(c => c.Name == name)!;
            (Name, End, Keys, Eases, Owned) = other == null ? (name, scene.End, scene.Keys, scene.Eases, scene.PhysicsOwned ?? [])
                : (name, other.End, other.Keys, other.Eases, other.PhysicsOwned ?? []);
            still = other == null ? scene.Values.Where(v => Scene.Animated(v.Key)).ToDictionary() : scene.StillOf(other);
            tracks = Keys.Values.SelectMany(k => k.Keys).Distinct().ToArray();
            turning = Turning(tracks);
        }
        internal bool HandPosed(string joint) => !Owned.Contains(joint) && SkirtTracks(joint).Any(track =>
            tracks.Contains(track) ? Keys.Values.Any(key => key.GetValueOrDefault(track) != 0)
                                   : still.GetValueOrDefault(track) != 0);

        internal Dictionary<string, float> At(float t)
        {
            var pose = new Dictionary<string, float>(still);
            Sample(Keys, Eases, tracks, turning, t, pose);
            return pose;
        }
        // Whether something held until now jumps between this frame and the next.
        internal bool Jumps(int frame) => ClipMoves.Jumps(Keys, Eases, frame, frame + 1);
    }

    // The joints from the one right above the hips up to the top. They keep one pose for the whole
    // joined clip. Whatever hangs from them carries the movement instead: the hips, and any
    // object or extra joint attached beside them.
    sealed class Body
    {
        readonly Scene scene;
        internal readonly Joint? Hips;
        internal readonly List<Joint> Above = [];
        internal readonly List<(string Id, V Offset)> Riders = [];
        internal Body(Scene scene, Rig rig)
        {
            this.scene = scene;
            Joint[] bones = [.. rig.Base, .. scene.Joints];
            Hips = bones.FirstOrDefault(b => b.Name == "hips");
            if (Hips == null) return;
            for (string up = Hips.Parent; up != ""; up = Above[^1].Parent) Above.Add(bones.First(b => b.Name == up));
            Riders.Add((Hips.Name, Hips.Offset));
            var above = Above.Select(b => b.Name).ToHashSet();
            Riders.AddRange(bones.Where(b => above.Contains(b.Parent) && !above.Contains(b.Name) && b != Hips).Select(b => (b.Name, b.Offset)));
            Riders.AddRange(scene.Props.Where(p => above.Contains(p.Parent)).Select(p => (p.Id, V.Zero)));
        }
        internal Joint Top => Above.Count > 0 ? Above[^1] : Hips!;
        M Local(Dictionary<string, float> pose, Joint b) => M.CreateScale(scene.Scale(b.Name)) * Loose(pose, b.Name, b.Offset);
        internal static M Loose(Dictionary<string, float> pose, string id, V offset) =>
            M.CreateFromQuaternion(Turns.Of(Turns.Read(pose, "r/", id))) * M.CreateTranslation(offset + Turns.Read(pose, "t/", id));
        internal M Over(Dictionary<string, float> pose) => Above.Aggregate(M.Identity, (m, b) => m * Local(pose, b));
        internal M Place(Dictionary<string, float> pose) => Local(pose, Hips!) * Over(pose);
    }
    // The way the hips face, seen from above, in radians. Nothing when they point nearly straight
    // up or down, as in someone lying on the floor.
    static double? Heading(in M hips)
    {
        V ahead = V.TransformNormal(V.UnitZ, hips);
        double flat = Math.Sqrt((double)ahead.X * ahead.X + (double)ahead.Z * ahead.Z);
        return flat > .3 * ahead.Length() ? Math.Atan2(ahead.X, ahead.Z) : null;
    }
    // The part of a turn that goes around up.
    static double Around(Quaternion q) => Math.Abs(q.Y) + Math.Abs(q.W) < 1e-6f ? 0 : 2 * Math.Atan2(q.Y, q.W);
    static double HeadingOrTwist(in M hips) => Heading(hips) ?? Around(Turns.Of(hips));

    public static int Join(Scene scene, Rig rig, string name, IReadOnlyList<string> clips, int blend = 6, bool asPlaced = false, Action? beforeApply = null)
    {
        NeedRecorded(scene);
        scene.TidyClips();
        name = scene.CheckClipName(name);
        if (clips.Count < 2) throw Problem("Name at least two clips to join, with commas between them.");
        if (blend < 0) throw Problem("The blend is a whole number of frames, 0 or more.");
        var known = new Dictionary<string, Source>();
        var parts = new List<Source>();
        foreach (string wanted in clips)
        {
            string found = scene.FindClip(wanted) ?? throw Problem($"There is no clip called \"{wanted}\". Clips: {string.Join(", ", scene.ClipNames())}.");
            if (!known.TryGetValue(found, out var part)) known[found] = part = new(scene, found);
            if (part.Keys.Count == 0) throw Problem($"Clip \"{found}\" has no keys, so there is no movement to join.");
            parts.Add(part);
        }
        for (int i = 0; i < parts.Count; i++)
        {
            // A clip in the middle is blended at both ends, and the two blends may not run into each other.
            bool middle = i > 0 && i < parts.Count - 1;
            int most = middle ? parts[i].End / 2 : parts[i].End;
            if (blend > most) throw Problem($"A blend of {blend} frames is too long for \"{parts[i].Name}\", which is {parts[i].End} frames long" +
                (middle ? " and is blended at both ends" : "") + $". Use a blend of {most} or less.");
        }
        long total = parts.Sum(p => (long)p.End) - (long)blend * (parts.Count - 1);
        if (total > Longest) throw Problem($"The joined clip would be {total} frames long. A clip can be up to {Longest} frames.");

        var body = new Body(scene, rig);
        var first = parts[0].At(0);
        M over = body.Over(first);
        if (!M.Invert(over, out M under)) throw Problem("The character's height or build is zero. Reset it first.");
        // How each clip is turned around up and shifted across the floor.
        var placed = new M[parts.Count];
        placed[0] = M.Identity;
        for (int i = 1; i < parts.Count; i++)
        {
            placed[i] = M.Identity;
            if (asPlaced || body.Hips == null) continue;
            float half = blend / 2f;
            M before = body.Place(parts[i - 1].At(parts[i - 1].End - half)) * placed[i - 1], after = body.Place(parts[i].At(half));
            // The heading turns right round when a flip passes the vertical between the two moments.
            // So the turn that leaves the least to blend is kept, not always the one by heading.
            Quaternion from = Turns.Of(after), to = Turns.Of(before);
            double turn = Around(to * Quaternion.Inverse(from));
            float Left(double by) => 1 - Math.Abs(Quaternion.Dot(to, Quaternion.CreateFromAxisAngle(V.UnitY, (float)by) * from));
            if (Heading(before) is { } a && Heading(after) is { } b && Left(a - b) < Left(turn) + .1f) turn = a - b;
            M turned = M.CreateRotationY((float)turn);
            V move = before.Translation - V.Transform(after.Translation, turned);
            placed[i] = turned * M.CreateTranslation(move.X, 0, move.Z);
        }

        Dictionary<string, float> Moved(int i, int frame)
        {
            var pose = parts[i].At(frame);
            if (body.Hips == null) return pose;
            M now = body.Over(pose);
            if (now != over || placed[i] != M.Identity)
            {
                M change = now * placed[i] * under;
                foreach (var (id, offset) in body.Riders)
                {
                    M local = Body.Loose(pose, id, offset) * change;
                    Turns.Write(pose, "r/", id, Turns.Angles(Turns.Of(local), Turns.Read(pose, "r/", id)));
                    Turns.Write(pose, "t/", id, local.Translation - offset);
                }
            }
            foreach (var b in body.Above)
                foreach (string kind in new[] { "r/", "t/" }) Turns.Write(pose, kind, b.Name, Turns.Read(first, kind, b.Name));
            return pose;
        }

        var keys = new SortedDictionary<int, Dictionary<string, float>>();
        var eases = new SortedDictionary<int, string>();
        for (int i = 0, start = 0; i < parts.Count; start += parts[i].End - blend, i++)
        {
            for (int f = 0; f <= parts[i].End; f++)
            {
                int at = start + f;
                float share = i == 0 || f >= blend ? 1 : Easing.Share(Easing.Smooth, f / (float)blend);
                var pose = Moved(i, f);
                keys[at] = share == 1 ? pose : Mix(keys[at], pose, share);
                // Every frame is a key now, so a held pose has to be told to jump at the same instant.
                // While two clips are mixed, the stronger one decides.
                if (share < .5f) continue;
                if (f < parts[i].End && parts[i].Jumps(f)) eases[at] = Easing.Hold; else eases.Remove(at);
            }
        }

        // Every key holds every track, because one that is missing would mean zero. A track that is
        // zero throughout needs no numbers at all.
        var tracks = keys.Values.SelectMany(k => k.Keys).Distinct().ToArray();
        var turning = Turning(tracks);
        Dictionary<string, float>? last = null;
        foreach (var key in keys.Values)
        {
            foreach (string k in tracks) key.TryAdd(k, 0);
            // Two clips can write the same turn a full circle apart.
            if (last != null)
                foreach (string id in turning)
                {
                    V v = Turns.Read(key, "r/", id), near = Turns.Read(last, "r/", id);
                    var form = Form.Nearest(v, near, default);
                    if (form != default) Turns.Write(key, "r/", id, form.Of(v));
                }
            last = key;
        }
        foreach (string k in tracks.Where(k => keys.Values.All(p => p[k] == 0)))
            foreach (var key in keys.Values) key.Remove(k);
        var owned = parts.SelectMany(p => p.Owned).ToHashSet();
        // A later skirt bake must respect hand poses from any contributing clip.
        owned.RemoveWhere(joint => SkirtRing.Owns(joint) && known.Values.Any(p => p.HandPosed(joint)));

        beforeApply?.Invoke();
        scene.NewClip(name);
        (scene.Keys, scene.Eases, scene.End, scene.PhysicsOwned) = (keys, eases.Count == 0 ? null : eases, (int)total, owned.Count == 0 ? null : owned);
        foreach (string k in scene.Values.Keys.Where(Scene.Animated).ToArray()) scene.Values.Remove(k);
        scene.Seek(0);
        rig.Update(scene);
        return (int)total;
    }
    static Dictionary<string, float> Mix(Dictionary<string, float> a, Dictionary<string, float> b, float share)
    {
        var pose = new Dictionary<string, float>();
        foreach (string k in a.Keys.Concat(b.Keys).Distinct()) pose[k] = float.Lerp(a.GetValueOrDefault(k), b.GetValueOrDefault(k), share);
        foreach (string id in Turning(pose.Keys))
        {
            V from = Turns.Read(a, "r/", id), to = Turns.Read(b, "r/", id);
            if (from != to) Turns.Write(pose, "r/", id, Turns.Angles(Quaternion.Slerp(Turns.Of(from), Turns.Of(to), share), from));
        }
        return pose;
    }

    // ---- Placing ------------------------------------------------------------------------

    // Stands the start of the clip in use at a spot on the floor. Returns the way it faces, in degrees.
    public static float Place(Scene scene, Rig rig, float x, float z, float? facing = null, Action? beforeApply = null)
    {
        if (scene.Keys.Count > 0) NeedRecorded(scene);
        if (!(Math.Abs(x) <= 1000 && Math.Abs(z) <= 1000)) throw Problem("Choose a spot within 1000 metres of the middle.");
        if (facing is { } f && !(Math.Abs(f) <= 3600)) throw Problem("Facing is an angle in degrees, such as 90.");
        var body = new Body(scene, rig);
        if (body.Hips == null) throw Problem("Placing a clip needs a character with a skeleton. Start a character or fit a skeleton first.");

        var start = scene.Values.Where(v => Scene.Animated(v.Key)).ToDictionary();
        Easing.Sample(scene.Keys, scene.Eases, 0, scene.Tracks(), start);
        M hips = body.Place(start);
        double now = HeadingOrTwist(hips) * (180 / Math.PI), turn = facing is { } wanted ? Math.IEEERemainder(wanted - now, Whole) : 0;
        // Rounding is not a reason to move. Without this, repeating the instruction would keep
        // changing the last digits.
        if (Math.Abs(turn) < .003) turn = 0;
        double sin = Math.Sin(turn * Math.PI / 180), cos = Math.Cos(turn * Math.PI / 180);
        (double X, double Z) Turned(double px, double pz) => (px * cos + pz * sin, pz * cos - px * sin);
        var stood = Turned(hips.M41, hips.M43);
        double moveX = x - stood.X, moveZ = z - stood.Z;
        if (turn == 0 && Math.Abs(moveX) < 5e-5 + 1e-6 * Math.Abs(x)) moveX = 0;
        if (turn == 0 && Math.Abs(moveZ) < 5e-5 + 1e-6 * Math.Abs(z)) moveZ = 0;

        beforeApply?.Invoke();
        if (turn != 0 || moveX != 0 || moveZ != 0)
        {
            string id = body.Top.Name, yaw = "r/" + id + "/y";
            V offset = body.Top.Offset;
            var tracks = scene.Tracks().ToHashSet();
            // Yaw is the last of the three angles to be applied, so turning around up adds the same
            // number to it in every key. The movement between keys, easing included, stays the same
            // movement, only turned.
            void Shift(Dictionary<string, float> pose)
            {
                float Read(string k) => pose.TryGetValue(k, out float v) ? v : tracks.Contains(k) ? 0 : scene.Get(k);
                if (turn != 0) pose[yaw] = (float)(Read(yaw) + turn);
                string tx = "t/" + id + "/x", tz = "t/" + id + "/z";
                var to = Turned((double)offset.X + Read(tx), (double)offset.Z + Read(tz));
                (pose[tx], pose[tz]) = ((float)(to.X + moveX - offset.X), (float)(to.Z + moveZ - offset.Z));
            }
            foreach (var key in scene.Keys.Values) Shift(key);
            if (scene.Keys.Count == 0) { tracks.Clear(); Shift(scene.Values); } else scene.Seek(scene.Playhead);
        }
        rig.Update(scene);
        double end = Math.IEEERemainder(now + turn, Whole);
        return (float)(end <= -179.995 ? 180 : end);
    }

    // ---- Speed --------------------------------------------------------------------------

    // Plays start to end at another speed. Returns how many frames that part takes now.
    public static int Retime(Scene scene, Rig rig, int start, int end, float speed, bool smooth = false, Action? beforeApply = null)
    {
        CheckTime(scene);
        if (start < 0 || end > scene.End || start >= end) throw Problem($"Choose a part between frame 0 and {scene.End}, with the earlier frame first.");
        if (!(speed >= .0499f && speed <= 8.0001f)) throw Problem("The speed goes from 5% to 800%.");
        int span = end - start;
        // An eased change spends a quarter of the time getting to the new speed and a quarter
        // getting back, so the part takes a little less or more time than at a sudden change.
        int length = Math.Max(1, (int)Math.Round(span / (smooth ? .75 * speed + .25 : speed), MidpointRounding.AwayFromZero));
        CheckTotal(scene, length - span);
        if (length == span) throw Problem(speed == 1 ? "That part already plays at 100%." : "That part is too short for this speed to add or take away a whole frame. Choose more frames or a bigger change.");
        double middle = Math.Max(0, ((double)span / length - .25) / .75), ramp = length / 4.0;
        double Eased(double at)
        {
            if (at > length / 2.0) return span - Eased(length - at);
            double x = Math.Min(1, at / ramp);
            return at - (1 - middle) * (ramp * (x * x * x - x * x * x * x / 2) + Math.Max(0, at - ramp));
        }
        Rebuild(scene, rig, start, end, length, i => start + (smooth ? Eased(i) : (double)span * i / length), beforeApply);
        return length;
    }
    // Stays on one frame for some extra frames, as when a hit lands.
    public static void Freeze(Scene scene, Rig rig, int frame, int extra, Action? beforeApply = null)
    {
        CheckTime(scene);
        if (frame < 0 || frame > scene.End) throw Problem($"Frames run from 0 to {scene.End}.");
        if (extra < 1) throw Problem("Freeze for 1 frame or more.");
        CheckTotal(scene, extra);
        Rebuild(scene, rig, frame, frame, extra, _ => frame, beforeApply);
    }
    static void CheckTime(Scene scene)
    {
        NeedRecorded(scene);
        if (scene.Keys.Count == 0) throw Problem("This clip has no keys yet, so there is no movement to time.");
    }
    static void CheckTotal(Scene scene, int more)
    {
        if ((long)scene.End + more > Longest) throw Problem($"The clip would be {(long)scene.End + more} frames long. A clip can be up to {Longest} frames.");
    }

    // Replaces start to end with length frames. "when" says which old moment each of them shows.
    static void Rebuild(Scene scene, Rig rig, int start, int end, int length, Func<int, double> when, Action? beforeApply)
    {
        int more = length - (end - start);
        var old = scene.Keys;
        var tracks = scene.Tracks();
        var turning = Turning(tracks);
        int first = old.Keys.First(), last = old.Keys.Last();
        var times = new float[length + 1];
        for (int i = 0; i <= length; i++)
        {
            double t = i == 0 ? start : i == length ? end : when(i);
            // A key that rounding puts a hair away still counts as reached.
            times[i] = (float)(Math.Abs(t - Math.Round(t)) < 2e-4 ? Math.Round(t) : t);
        }
        var keys = new SortedDictionary<int, Dictionary<string, float>>();
        var eases = new SortedDictionary<int, string>();
        void Ease(int frame, string kind) { if (Easing.Stored(kind)) eases[frame] = kind; else eases.Remove(frame); }
        Dictionary<string, float> At(float t)
        {
            var pose = new Dictionary<string, float>(tracks.Length);
            Sample(old, scene.Eases, tracks, turning, t, pose);
            return pose;
        }
        int Before(int frame) => old.Keys.LastOrDefault(k => k <= frame, -1);
        // A curve that is cut in two cannot be written as one easing any more, so the piece
        // outside this part gets a key on every frame. Steady and held pieces stay as they are.
        bool Cut(int frame) => !old.ContainsKey(frame) && frame > first && frame < last && scene.EaseAt(Before(frame)) is not (Easing.Linear or Easing.Hold);

        foreach (var (f, pose) in old)
            if (f < start) { keys[f] = pose; Ease(f, scene.EaseAt(f)); }
        if (Cut(start))
            for (int f = Before(start); f < start; f++) { if (!keys.ContainsKey(f)) keys[f] = At(f); eases.Remove(f); }

        // The same turn can be written a full circle apart in neighbouring keys. Frames that now fall
        // between those keys must not spin, so the angles are written to follow on from each other.
        var forms = new Dictionary<string, Form>();
        void Follow(int k)
        {
            if (!old.TryGetValue(k - 1, out var a) || scene.EaseAt(k - 1) == Easing.Hold) return;
            foreach (string id in turning)
            {
                var form = forms.GetValueOrDefault(id);
                forms[id] = Form.Nearest(Turns.Read(old[k], "r/", id), form.Of(Turns.Read(a, "r/", id)), form);
            }
        }
        Dictionary<string, float> Written(Dictionary<string, float> pose)
        {
            Dictionary<string, float>? copy = null;
            foreach (var (id, form) in forms)
                if (form != default) Turns.Write(copy ??= new(pose), "r/", id, form.Of(Turns.Read(pose, "r/", id)));
            return copy ?? pose;
        }

        if (start < last && end > first)
        {
            // Before the first key and after the last one nothing moves, so no keys are needed there.
            int from = start >= first ? 0 : Array.FindLastIndex(times, t => t <= first), to = end <= last ? length : Array.FindIndex(times, t => t >= last);
            var inside = new Queue<int>(old.Keys.Where(k => k > start && k <= end));
            for (int i = from; i <= to; i++)
            {
                while (inside.TryPeek(out int k) && k <= times[i]) { Follow(k); inside.Dequeue(); }
                if (start == end && i > 0 && i < length) continue;
                keys[start + i] = Written(At(times[i]));
                if (i < to && Jumps(old, scene.Eases, times[i], times[i + 1])) Ease(start + i, Easing.Hold);
            }
            int leaving = to < length ? last : end, kept = Before(leaving);
            if (kept >= 0 && !Cut(leaving)) Ease(start + to, scene.EaseAt(kept));
        }
        else if (start >= last && old.TryGetValue(start, out var pose)) { keys[start] = pose; Ease(start, scene.EaseAt(start)); }
        else if (old.TryGetValue(end, out var next)) { keys[end + more] = next; Ease(end + more, scene.EaseAt(end)); }

        if (Cut(end))
            for (int f = end + 1; !old.ContainsKey(f); f++) keys[f + more] = Written(At(f));
        foreach (var (f, pose) in old)
            if (f > end) { keys[f + more] = Written(pose); Ease(f + more, scene.EaseAt(f)); }

        int playhead = scene.Playhead >= end ? scene.Playhead + more : scene.Playhead <= start ? scene.Playhead
            : start + Math.Max(0, Array.FindLastIndex(times, t => t <= scene.Playhead));
        beforeApply?.Invoke();
        (scene.Keys, scene.Eases, scene.End) = (keys, eases.Count == 0 ? null : eases, scene.End + more);
        scene.Seek(Math.Clamp(playhead, 0, scene.End));
        rig.Update(scene);
    }

    // ---- Shared -------------------------------------------------------------------------

    static string[] Turning(IEnumerable<string> tracks) => tracks.Where(k => k[0] == 'r').Select(k => k[2..k.LastIndexOf('/')]).Distinct().ToArray();
    // Whether a held pose jumps after one moment and up to another.
    static bool Jumps(SortedDictionary<int, Dictionary<string, float>> keys, SortedDictionary<int, string>? eases, float after, float upTo)
    {
        if (eases == null) return false;
        int before = -1;
        foreach (int k in keys.Keys)
        {
            if (k > upTo) return false;
            if (k > after && before >= 0 && eases.GetValueOrDefault(before) == Easing.Hold) return true;
            before = k;
        }
        return false;
    }
    // The pose at any moment. It is the pose that plays there, except between two keys on
    // neighbouring frames: those are samples of one movement, so the turn takes the short way
    // however its angles are written. Keys further apart can mean a full spin and keep it.
    static void Sample(SortedDictionary<int, Dictionary<string, float>> keys, SortedDictionary<int, string>? eases,
        string[] tracks, string[] turning, float t, Dictionary<string, float> pose)
    {
        Easing.Sample(keys, eases, t, tracks, pose);
        int frame = (int)MathF.Floor(t);
        if (t == frame || !keys.TryGetValue(frame, out var a) || !keys.TryGetValue(frame + 1, out var b)) return;
        float share = Easing.Share(eases?.GetValueOrDefault(frame), t - frame);
        foreach (string id in turning)
        {
            V from = Turns.Read(a, "r/", id), to = Turns.Read(b, "r/", id);
            if (from != to) Turns.Write(pose, "r/", id, share == 0 ? from : Turns.Angles(Quaternion.Slerp(Turns.Of(from), Turns.Of(to), share), from));
        }
    }
    // Another way to write the same turn: whole circles added, and perhaps all three angles taken
    // from the other side. Straight lines between keys stay straight lines, so a whole stretch of
    // keys can be rewritten without changing how it moves.
    readonly record struct Form(bool Flipped, V Circles)
    {
        internal V Of(V v) => (Flipped ? new V(180 - v.X, v.Y + 180, v.Z + 180) : v) + Circles;
        // The form that writes v closest to near, or the present one when it is just as close.
        internal static Form Nearest(V v, V near, Form present)
        {
            var best = present;
            float distance = V.DistanceSquared(present.Of(v), near);
            foreach (bool flipped in new[] { false, true })
            {
                V plain = new Form(flipped, default).Of(v), circles = default;
                for (int i = 0; i < 3; i++) circles[i] = MathF.Round((near[i] - plain[i]) / Whole) * Whole;
                float d = V.DistanceSquared(plain + circles, near);
                if (d < distance - 1) (best, distance) = (new(flipped, circles), d);
            }
            return best;
        }
    }
}
public sealed partial class Scene
{
    // The pose a clip that is put away has where it has no keys.
    internal Dictionary<string, float> StillOf(StoredClip clip) => PoseOf(clip);
}
