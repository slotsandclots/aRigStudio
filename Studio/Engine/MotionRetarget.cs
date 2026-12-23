namespace Studio;

public sealed record MotionOptions
{
    public string? Take, Name;
    // Part of the animation, in seconds.
    public float From;
    public float? To;
    // Takes out the distance covered, so a walk stays on the spot for a game to move.
    public bool InPlace;
    // Turns the whole movement so it starts facing forward.
    public bool FaceFront;
    // Feet are normally held still while they are on the ground.
    public bool LooseFeet;
    // Our joint name to the outside one, for skeletons whose names are not recognised.
    public Dictionary<string, string>? Joints;
}
public sealed record MotionReport(string Clip, int Frames, List<string> Notes);

// Fits an outside animation to one of our characters. Limbs point where the original's point,
// whatever pose its skeleton was built in, and the hips travel in proportion to the length of the
// legs. Then the feet are held where they touch the ground, because legs of another shape would
// let them slide.
public static class MotionRetarget
{
    static readonly string[] Sides = ["left", "right"];
    const int Fps = Scene.Fps, Longest = 2400;

    // Every animation the file holds, or one of them, as new clips. Nothing changes unless all of it works.
    public static List<MotionReport> Import(Scene scene, Rig rig, MotionFile file, MotionOptions options, Action? beforeApply = null)
    {
        if (!PlantedPose.Available(rig)) throw new InvalidOperationException("Outside animations need a character with a skeleton. Start a character or fit a skeleton first.");
        if (scene.Pending) throw new InvalidOperationException("Save or discard the current pose first.");
        var takes = Pick(file, options);
        if (takes.Count > 1 && options.Name != null) throw new InvalidOperationException("Leave the name off when bringing in every animation. Each one keeps its own.");
        if (options.Name != null) options = options with { Name = scene.CheckClipName(options.Name, renaming: Fresh(scene)) };
        var fitted = takes.Select(t => (t.Name, Result: new Fit(scene, rig, file, t, options).Run())).ToList();

        beforeApply?.Invoke();
        var reports = new List<MotionReport>();
        foreach (var (name, (keys, notes)) in fitted)
        {
            bool fresh = Fresh(scene);
            // Blender writes "Armature|Walk"; the part in front says nothing.
            string clip = options.Name ?? Tidy(takes.Count == 1 && name is "Motion" or "mixamo.com" or "Take 001" or "Take 01" && options.Take == null ? "Motion" : name);
            if (options.Name == null) clip = Free(scene, clip, fresh);
            if (fresh) { scene.RenameClip(clip); scene.Eases = null; } else scene.NewClip(clip);
            int end = Math.Max(1, keys.Keys.Last());
            (scene.Keys, scene.End, scene.PhysicsOwned) = (keys, end, null);
            foreach (string k in scene.Values.Keys.Where(Scene.Animated).ToArray()) scene.Values.Remove(k);
            scene.Seek(0);
            foreach (var (k, v) in keys[0]) scene.Values[k] = v;
            reports.Add(new(clip, end, notes));
        }
        rig.Update(scene);
        return reports;
    }
    // A project that has not been animated yet uses its empty clip instead of leaving it behind.
    static bool Fresh(Scene scene) => scene.ClipCount == 1 && scene.Keys.Count == 0;
    static string Free(Scene scene, string clip, bool fresh) => fresh ? clip : scene.FreeClipName(clip);
    static string Tidy(string name)
    {
        name = new string([.. name[(name.LastIndexOf('|') + 1)..].Where(c => !char.IsControl(c))]).Trim();
        if (Session.Simple(name) == "") return "Motion";
        return name.Length > 50 ? name[..50].Trim() : name;
    }
    static List<MotionTake> Pick(MotionFile file, MotionOptions options)
    {
        if (options.Take == null)
            return file.Takes.Count == 1 ? file.Takes
                : throw new InvalidOperationException($"This file has {file.Takes.Count} animations. Choose one with take, or use take all: {string.Join(", ", file.Takes.Select(t => t.Name).Take(80))}.");
        if (Session.Same(options.Take, "all")) return file.Takes;
        var match = file.Takes.Find(t => t.Name == options.Take) ?? file.Takes.Find(t => Session.Same(t.Name, options.Take) || Session.Same(Tidy(t.Name), options.Take));
        return match == null ? throw new InvalidOperationException($"There is no animation called \"{options.Take}\" in this file. It has: {string.Join(", ", file.Takes.Select(t => t.Name).Take(80))}.") : [match];
    }

    // ---- Shared geometry ----------------------------------------------------------------

    static V Turned(V v, Quaternion q) => V.Transform(v, q);
    static V Flat(V v) => v with { Y = 0 };
    static float Degrees(V a, V b) => a.LengthSquared() < 1e-12f || b.LengthSquared() < 1e-12f ? 0 :
        MathF.Acos(Math.Clamp(V.Dot(V.Normalize(a), V.Normalize(b)), -1, 1)) * (180 / MathF.PI);
    // The shortest turn that points a along b.
    static Quaternion Swing(V a, V b)
    {
        if (a.LengthSquared() < 1e-12f || b.LengthSquared() < 1e-12f) return Quaternion.Identity;
        a = V.Normalize(a); b = V.Normalize(b);
        var q = new Quaternion(V.Cross(a, b), 1 + V.Dot(a, b));
        if (q.LengthSquared() > 1e-8f) return Quaternion.Normalize(q);
        V side = V.Cross(a, Math.Abs(a.X) < .8f ? V.UnitX : V.UnitY);
        return new(V.Normalize(side), 0);
    }
    // A turn made of a forward direction and roughly where up is.
    static Quaternion? Frame(V along, V across)
    {
        V side = across - along * (V.Dot(across, along) / Math.Max(1e-12f, along.LengthSquared()));
        if (along.LengthSquared() < 1e-10f || side.LengthSquared() < 1e-10f) return null;
        along = V.Normalize(along); side = V.Normalize(side);
        V up = V.Cross(along, side);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new(along.X, along.Y, along.Z, 0, side.X, side.Y, side.Z, 0, up.X, up.Y, up.Z, 0, 0, 0, 0, 1)));
    }
    // The nearest of the six straight directions, when the vector is close enough to one.
    static V Snap(V v, float within)
    {
        v = V.Normalize(v);
        V best = v;
        foreach (V axis in new[] { V.UnitX, V.UnitY, V.UnitZ, -V.UnitX, -V.UnitY, -V.UnitZ })
            if (Degrees(v, axis) < within) best = axis;
        return best;
    }

    sealed class Fit(Scene scene, Rig rig, MotionFile file, MotionTake take, MotionOptions options)
    {
        readonly List<string> notes = [];
        Dictionary<string, int> theirs = null!;
        Placed[] rest = null!;
        Quaternion upright; // turns the file's world into ours: left is +X, up +Y, forward +Z
        // Our skeleton at rest, in the space the hips move in. The character's height and build
        // sliders scale that whole space, so they need no work here.
        readonly Dictionary<string, Joint> bones = rig.Bones.ToDictionary(b => b.Name);
        readonly Dictionary<string, V> ours = [];
        readonly List<string> order = [];
        readonly Dictionary<string, Quaternion> align = [];

        // One frame of the original, turned our way.
        V Place(Placed[] pose, string joint) => Turned(pose[theirs[joint]].Place, upright);
        // How far a joint has turned from its neutral pose, in our directions.
        Quaternion Moved(Placed[] pose, int joint) =>
            Quaternion.Normalize(upright * pose[joint].Turn * Quaternion.Inverse(rest[joint].Turn) * Quaternion.Inverse(upright));
        V Offset(string joint) => bones[joint].Offset * (joint == "hips" ? V.One : scene.Scale(bones[joint].Parent));

        // The body joint this one hangs from, past any joints the user added in between.
        string Over(string joint)
        {
            string up = bones[joint].Parent;
            while (up != "" && !MotionNames.Ours.Contains(up)) up = bones[up].Parent;
            return up;
        }

        public (SortedDictionary<int, Dictionary<string, float>>, List<string>) Run()
        {
            theirs = MotionNames.Match(file, options.Joints);
            float from = options.From, to = options.To ?? take.Seconds;
            if (!(from >= 0) || from > 0 && from >= take.Seconds) throw new InvalidOperationException($"This animation is {take.Seconds:0.##} seconds long. Start before its end.");
            to = Math.Min(to, take.Seconds);
            if (to < from) throw new InvalidOperationException("The end has to come after the start.");
            // A length that is a hair over a whole frame, from rounding in the file, is not another frame.
            int frames = Math.Max(1, (int)MathF.Round((to - from) * Fps));
            if (frames > Longest)
                throw new InvalidOperationException($"This animation is {to - from:0} seconds long and a clip can hold {Longest / Fps}. Bring in a part of it, such as: from 0 to {Longest / Fps}.");
            var poses = new Placed[frames + 1][];
            for (int f = 0; f <= frames; f++)
            {
                poses[f] = take.At(Math.Min(from + f / (float)Fps, to));
                if (poses[f].Any(p => !(p.Place.LengthSquared() < 1e18f) || !(p.Turn.LengthSquared() is > .9f and < 1.1f)))
                    throw new InvalidDataException("This animation holds impossible positions, so the file is damaged.");
            }
            ReadOurs();
            ChooseRest(poses);
            // Motion capture often opens with one frame of the neutral pose, which would play as a flash.
            if (frames > 2 && options.From == 0 && Neutral(poses[0]) && Apart(poses[1], poses[0]) is var jump and > 25 && Apart(poses[2], poses[1]) < jump / 2)
            {
                poses = poses[1..];
                notes.Add("The first frame was only a neutral pose for setting up, so it was left out.");
            }
            Align();
            return (Solve(poses), notes);
        }

        void ReadOurs()
        {
            foreach (var b in rig.Bones)
            {
                if (b.Name != "hips" && !ours.ContainsKey(b.Parent)) continue;
                ours[b.Name] = b.Name == "hips" ? b.Offset : ours[b.Parent] + Offset(b.Name);
                if (MotionNames.Ours.Contains(b.Name)) order.Add(b.Name);
            }
        }

        // ---- The original's neutral pose ----------------------------------------------------

        bool Has(string joint) => theirs.ContainsKey(joint);
        // How far a pose is from standing straight with the arms out, in degrees. Up can be any
        // of the file's axes.
        float Stance(Placed[] pose)
        {
            V At(string j) => pose[theirs[j]].Place;
            V up = Up(pose);
            float off = 0;
            foreach (string s in Sides)
            {
                off += Degrees(At(s + "UpperLeg") - At(s + "LowerLeg"), up) + Degrees(At(s + "LowerLeg") - At(s + "Foot"), up);
                // Arms matter less: they may hang, but they should be straight.
                if (Has(s + "UpperArm") && Has(s + "LowerArm") && Has(s + "Hand"))
                    off += .5f * Degrees(At(s + "LowerArm") - At(s + "UpperArm"), At(s + "Hand") - At(s + "LowerArm"));
            }
            if (Has("head")) off += 2 * Degrees(At("head") - At("hips"), up);
            return off;
        }
        V Up(Placed[] pose)
        {
            V feet = (pose[theirs["leftFoot"]].Place + pose[theirs["rightFoot"]].Place) / 2;
            V top = Has("head") ? pose[theirs["head"]].Place : (pose[theirs["leftUpperLeg"]].Place + pose[theirs["rightUpperLeg"]].Place) / 2;
            return (top - feet).LengthSquared() < 1e-12f ? V.UnitY : Snap(top - feet, 40);
        }
        const float Standing = 200;
        void ChooseRest(Placed[][] poses)
        {
            bool Usable(Placed[] p) => Leg(p, "left") > 1e-5f && Leg(p, "right") > 1e-5f && Side(p).LengthSquared() > 1e-12f && Stance(p) < Standing;
            var known = file.OtherRests.Prepend(file.Rest).Where(Usable).ToList();
            if (known.Count > 0)
                rest = file.SureRest && Usable(file.Rest) ? file.Rest : known.MinBy(Stance)!;
            else
            {
                // Some libraries store a skeleton folded flat. The frame that stands best has to do.
                rest = poses.Where(p => Leg(p, "left") > 1e-5f && Leg(p, "right") > 1e-5f && Side(p).LengthSquared() > 1e-12f).MinBy(Stance)
                    ?? throw new InvalidOperationException("The legs in this animation have no length, so it cannot be fitted to a character.");
                notes.Add("The file does not say how its skeleton stands at ease, so the straightest moment of the movement was used. Check the back and feet.");
            }
            if (known.Count > 0 && !file.SureRest) notes.Add("The file has no skin, so its neutral pose is a best guess. If the pose looks bent, export it again with the character included.");
            V up = Up(rest);
            V side = Side(rest); side -= up * V.Dot(side, up);
            side = Snap(side, 20); side = V.Normalize(side - up * V.Dot(side, up));
            V front = V.Cross(side, up);
            // Rows of the matrix are the file's directions; its inverse takes them to ours.
            upright = Quaternion.Normalize(Quaternion.Inverse(Quaternion.CreateFromRotationMatrix(new(side.X, side.Y, side.Z, 0, up.X, up.Y, up.Z, 0, front.X, front.Y, front.Z, 0, 0, 0, 0, 1))));
        }
        // Towards the character's left. Hips alone are narrow, so the shoulders help.
        V Side(Placed[] p)
        {
            V side = p[theirs["leftUpperLeg"]].Place - p[theirs["rightUpperLeg"]].Place;
            if (Has("leftUpperArm") && Has("rightUpperArm")) side += p[theirs["leftUpperArm"]].Place - p[theirs["rightUpperArm"]].Place;
            return side;
        }
        // Standing straight with both arms out to the side, or exactly as the skeleton was built.
        bool Neutral(Placed[] p) => Apart(p, rest) < 3 || Stance(p) < 60 && Sides.All(s => Has(s + "UpperArm") && Has(s + "Hand") &&
            Math.Abs(Degrees(p[theirs[s + "Hand"]].Place - p[theirs[s + "UpperArm"]].Place, Up(p)) - 90) < 15);
        // The furthest any limb points from where it points in the other pose, in degrees.
        float Apart(Placed[] a, Placed[] b) => (from s in Sides from limb in new[] { ("UpperArm", "LowerArm"), ("LowerArm", "Hand"), ("UpperLeg", "LowerLeg"), ("LowerLeg", "Foot") }
            let up = theirs.GetValueOrDefault(s + limb.Item1, -1) let down = theirs.GetValueOrDefault(s + limb.Item2, -1) where up >= 0 && down >= 0
            select Degrees(a[down].Place - a[up].Place, b[down].Place - b[up].Place)).Max();
        float Leg(Placed[] p, string side) => V.Distance(p[theirs[side + "UpperLeg"]].Place, p[theirs[side + "LowerLeg"]].Place) +
            V.Distance(p[theirs[side + "LowerLeg"]].Place, p[theirs[side + "Foot"]].Place);

        // ---- From our neutral pose to theirs ------------------------------------------------

        // Our characters stand with their arms straight out. Another skeleton may be built with its
        // arms down or its fingers bent, so each limb is first turned to where theirs is at rest.
        void Align()
        {
            bool Both(string j) => ours.ContainsKey(j) && Has(j);
            V Theirs(string a, string b) => Place(rest, b) - Place(rest, a);
            V Mine(string a, string b) => ours[b] - ours[a];
            Quaternion Bone(string a, string b, Quaternion start) =>
                Both(a) && Both(b) ? Quaternion.Normalize(Swing(Turned(Mine(a, b), start), Theirs(a, b)) * start) : start;
            foreach (string s in Sides)
            {
                var thigh = align[s + "UpperLeg"] = Bone(s + "UpperLeg", s + "LowerLeg", Quaternion.Identity);
                align[s + "LowerLeg"] = Bone(s + "LowerLeg", s + "Foot", thigh);
                // Feet and toes stay flat, as they are on both skeletons at rest.
                var arm = align[s + "UpperArm"] = Bone(s + "UpperArm", s + "LowerArm", Quaternion.Identity);
                var fore = Bone(s + "LowerArm", s + "Hand", arm);
                var hand = Bone(s + "Hand", s + "MiddleProximal", fore);
                string index = s + "IndexProximal", little = s + "LittleProximal", wrist = s + "Hand", middle = s + "MiddleProximal";
                if (Both(wrist) && Both(index) && Both(little))
                {
                    // The line across the knuckles shows which way the palm faces.
                    V Along(bool mine) => Both(middle) ? (mine ? Mine(wrist, middle) : Theirs(wrist, middle))
                        : mine ? Mine(wrist, index) + Mine(wrist, little) : Theirs(wrist, index) + Theirs(wrist, little);
                    if (Frame(Along(true), Mine(little, index)) is { } a && Frame(Along(false), Theirs(little, index)) is { } b)
                        hand = Quaternion.Normalize(b * Quaternion.Inverse(a));
                    // Share the turn of the palm with the forearm, as a real arm does, or the wrist wrings.
                    if (Both(s + "LowerArm"))
                    {
                        V bone = V.Normalize(Theirs(s + "LowerArm", wrist));
                        var turn = hand * Quaternion.Inverse(fore);
                        if (turn.W < 0) turn = -turn;
                        float twist = MathF.Atan2(V.Dot(new(turn.X, turn.Y, turn.Z), bone), turn.W);
                        fore = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(bone, twist) * fore); // half: atan2 of a quaternion is half the angle
                    }
                }
                align[s + "LowerArm"] = fore; align[s + "Hand"] = hand;
                foreach (string finger in new[] { "Thumb", "Index", "Middle", "Ring", "Little" })
                {
                    string a = s + finger + "Proximal", b = s + finger + "Intermediate", c = s + finger + "Distal";
                    align[a] = Bone(a, b, hand); align[b] = Bone(b, c, align[a]); align[c] = align[b];
                }
            }
        }

        // ---- The movement -------------------------------------------------------------------

        SortedDictionary<int, Dictionary<string, float>> Solve(Placed[][] poses)
        {
            int count = poses.Length;
            var turns = new Dictionary<string, Quaternion>[count];
            var (spine, neck) = MotionNames.Chain(file, theirs);
            string[] back = [.. new[] { "spine", "chest", "upperChest" }.Where(ours.ContainsKey)];
            for (int f = 0; f < count; f++)
            {
                var pose = poses[f];
                var t = turns[f] = [];
                foreach (string joint in order)
                {
                    int at = Array.IndexOf(back, joint);
                    Quaternion? moved =
                        at >= 0 ? Along(pose, spine, (at + 1f) / back.Length) :
                        joint == "neck" ? (neck.Length > 0 ? Along(pose, neck, 1, spine) : null) :
                        Has(joint) ? Moved(pose, theirs[joint]) : null;
                    // A joint the original lacks goes along with the one above it.
                    t[joint] = moved is { } m ? Quaternion.Normalize(m * align.GetValueOrDefault(joint, Quaternion.Identity))
                        : joint == "hips" ? Quaternion.Identity : Quaternion.Normalize(t.GetValueOrDefault(Over(joint), Quaternion.Identity) * Carried(joint));
                }
            }

            // Everything about height is measured from the ankle's place in a flat-footed stance.
            float theirLeg = (Leg(rest, "left") + Leg(rest, "right")) / 2;
            float ourLeg = Sides.Average(s => (ours[s + "LowerLeg"] - ours[s + "UpperLeg"]).Length() + (ours[s + "Foot"] - ours[s + "LowerLeg"]).Length());
            float scale = ourLeg / theirLeg;
            float ourAnkle = (ours["leftFoot"].Y + ours["rightFoot"].Y) / 2;
            var (floor, ankle) = Ground(poses, theirLeg);
            V Middle(Placed[] p) => (Place(p, "leftUpperLeg") + Place(p, "rightUpperLeg")) / 2;
            V middle = (ours["leftUpperLeg"] + ours["rightUpperLeg"]) / 2 - ours["hips"];
            V start = Flat(Middle(poses[0]));
            // The ground under us is at our feet's own height when standing.
            float Height(float y) => ourAnkle + (y - floor - ankle) * scale;

            var hips = new V[count];
            for (int f = 0; f < count; f++)
            {
                V m = Middle(poses[f]);
                hips[f] = Flat(m - start) * scale + new V(0, Height(m.Y), 0) - Turned(middle, turns[f]["hips"]);
            }
            if (options.FaceFront)
            {
                V facing = Flat(Turned(V.UnitZ, turns[0]["hips"]));
                if (facing.LengthSquared() > 1e-4f)
                {
                    var front = Quaternion.CreateFromAxisAngle(V.UnitY, -MathF.Atan2(facing.X, facing.Z));
                    for (int f = 0; f < count; f++)
                    {
                        hips[f] = Turned(hips[f], front);
                        foreach (string j in turns[f].Keys.ToArray()) turns[f][j] = Quaternion.Normalize(front * turns[f][j]);
                    }
                }
            }
            if (options.LooseFeet) { }
            else if (PlantedPose.ScaledLegs(scene)) notes.Add("The feet were not held to the ground, because this character's thigh size is changed. " + PlantedPose.ScaleHint);
            else HoldFeet(poses, turns, hips, theirLeg, y => Math.Max(ourAnkle * .8f, Height(y)), floor + ankle);
            if (options.InPlace)
            {
                // Only the steady travel goes, so the body still sways and surges as it steps.
                V travel = Flat(hips[^1] - hips[0]);
                for (int f = 0; f < count; f++) hips[f] -= travel * (f / (count - 1f));
            }
            return Record(turns, hips);
        }
        // A joint without a counterpart keeps the relation to its parent it has in the neutral pose.
        Quaternion Carried(string joint) =>
            Quaternion.Normalize(Quaternion.Inverse(align.GetValueOrDefault(Over(joint), Quaternion.Identity)) * align.GetValueOrDefault(joint, Quaternion.Identity)) is var q &&
            joint.EndsWith("Foot", StringComparison.Ordinal) ? Quaternion.Identity : q;

        // The turn part of the way up a chain of joints, so a back of five joints bends one of three the same.
        Quaternion? Along(Placed[] pose, int[] chain, float share, int[]? below = null)
        {
            if (chain.Length == 0) return null;
            float at = share * chain.Length - 1;
            int low = (int)MathF.Floor(at + 1e-4f);
            float more = Math.Clamp(at - low, 0, 1);
            Quaternion Turn(int i) => Moved(pose, i >= 0 ? chain[Math.Min(i, chain.Length - 1)] : below is { Length: > 0 } ? below[^1] : theirs["hips"]);
            return more < 1e-3f ? Turn(low) : Quaternion.Slerp(Turn(low), Turn(low + 1), more);
        }

        // Where the original's ground is, and how high its ankle sits when the foot is flat.
        (float Floor, float Ankle) Ground(Placed[][] poses, float leg)
        {
            float low = Sides.Min(s => Place(rest, s + "Foot").Y);
            // Most files stand the skeleton on zero.
            if (low > .01f * leg && low < .3f * leg) return (0, low);
            float toe = Sides.Min(s => Has(s + "Toes") ? Place(rest, s + "Toes").Y : float.MaxValue);
            float ankle = toe < low && low - toe < .3f * leg ? low - toe + .02f * leg : .1f * leg;
            // Others build it around the hips and only the movement shows the ground: take the
            // height the feet keep coming back to, unless that already agrees with zero.
            var heights = poses.Select(p => Sides.Min(s => Place(p, s + "Foot").Y)).Order().ToArray();
            float usual = heights[heights.Length / 20];
            return (Math.Abs(usual - ankle) < .08f * leg ? 0 : usual - ankle, ankle);
        }

        // ---- Feet ---------------------------------------------------------------------------

        void HoldFeet(Placed[][] poses, Dictionary<string, Quaternion>[] turns, V[] hips, float theirLeg, Func<float, float> height, float standing)
        {
            int count = poses.Length;
            const int Letting = 6; // frames over which a lifted foot returns to its own path
            var goals = new Dictionary<string, V[]>();
            foreach (string s in Sides)
            {
                string upper = s + "UpperLeg", lower = s + "LowerLeg", foot = s + "Foot", toes = s + "Toes";
                V ball = ours.ContainsKey(toes) ? ours[toes] - ours[foot] : new(0, -.7f * ours[foot].Y, .12f * ourScale);
                bool toe = Has(toes);
                float toeRest = toe ? Place(rest, toes).Y - Place(rest, foot).Y : 0;
                var goal = goals[s] = new V[count];
                V slip = default, held = default;
                string holding = "";
                int since = Letting;
                V let = default;
                for (int f = 0; f < count; f++)
                {
                    var t = turns[f];
                    V ankle = hips[f] + Turned(ours[upper] - ours["hips"], t["hips"]) + Turned(ours[lower] - ours[upper], t[upper]) + Turned(ours[foot] - ours[lower], t[lower]);
                    ankle.Y = height(Place(poses[f], foot).Y);
                    V tip = ankle + Turned(ball, t[foot]);
                    // Which end of the foot is resting: it is low, and hardly moving in the original.
                    bool Still(string joint, float usual)
                    {
                        if (Place(poses[f], joint).Y > usual + .07f * theirLeg) return false;
                        int a = Math.Max(0, f - 1), b = Math.Min(count - 1, f + 1);
                        return V.Distance(Place(poses[a], joint), Place(poses[b], joint)) / Math.Max(1, b - a) * Fps < .18f * theirLeg;
                    }
                    string rests = toe && Still(toes, standing + toeRest) ? "toe" : Still(foot, standing) ? "heel" : "";
                    float fade = since >= Letting ? 0 : 1 - since / (float)Letting;
                    V drift = let * (fade * fade * (3 - 2 * fade));
                    if (rests != "" && holding != "")
                    {
                        V spot = rests == "toe" ? tip : ankle;
                        // Rolling from heel to toe moves the held point along the foot.
                        if (rests != holding) held = Flat(spot + slip);
                        slip = held - Flat(spot);
                        // A foot that slides slowly on purpose is not standing still.
                        if (slip.Length() > .1f * ourLegs) { let = slip; since = 0; rests = ""; }
                    }
                    else if (rests != "")
                    {
                        slip = drift;
                        held = Flat((rests == "toe" ? tip : ankle) + slip);
                    }
                    else if (holding != "") { let = slip; since = 1; fade = 1 - 1f / Letting; slip = let * (fade * fade * (3 - 2 * fade)); }
                    else slip = drift;
                    if (rests == "") since++;
                    holding = rests;
                    goal[f] = ankle + slip;
                }
            }
            // Where a leg cannot reach, the hips come down a little, and do so smoothly.
            var drop = new float[count];
            for (int f = 0; f < count; f++)
                foreach (string s in Sides)
                {
                    float reach = Reach(s) * .9997f;
                    V away = hips[f] + Turned(ours[s + "UpperLeg"] - ours["hips"], turns[f]["hips"]) - goals[s][f];
                    float flat = Flat(away).Length();
                    if (away.Length() > reach && flat < reach && away.Y > 0)
                        drop[f] = Math.Max(drop[f], Math.Min(away.Y - MathF.Sqrt(reach * reach - flat * flat), .12f * ourLegs));
                }
            for (int f = 0; f < count; f++)
            {
                float most = 0, sum = 0;
                for (int k = -4; k <= 4; k++)
                {
                    float near = 0;
                    for (int j = -2; j <= 2; j++) near = Math.Max(near, drop[Math.Clamp(f + k + j, 0, count - 1)]);
                    float w = 5 - Math.Abs(k);
                    most += near * w; sum += w;
                }
                hips[f].Y -= Math.Max(0, most / sum);
            }
            for (int f = 0; f < count; f++)
                foreach (string s in Sides) Bend(s, turns[f], hips[f], goals[s][f]);
        }
        float ourLegs => Reach("left");
        float ourScale => ourLegs / .85f;
        float Reach(string s) => (ours[s + "LowerLeg"] - ours[s + "UpperLeg"]).Length() + (ours[s + "Foot"] - ours[s + "LowerLeg"]).Length();

        // Turns the thigh and shin so the ankle lands on its goal, with the knee bending the way it did.
        void Bend(string s, Dictionary<string, Quaternion> t, V hips, V goal)
        {
            string upper = s + "UpperLeg", lower = s + "LowerLeg";
            V shin = ours[lower] - ours[upper], foot = ours[s + "Foot"] - ours[lower];
            V hip = hips + Turned(ours[upper] - ours["hips"], t["hips"]);
            V knee = Turned(shin, t[upper]), ankle = knee + Turned(foot, t[lower]);
            float a = shin.Length(), b = foot.Length();
            V line = goal - hip;
            if (line.LengthSquared() < 1e-8f) return;
            float d = Math.Clamp(line.Length(), Math.Abs(a - b) + 1e-4f, (a + b) * .9999f);
            V axis = V.Normalize(line);
            // The knee keeps to its own side of the line from hip to ankle as that line moves.
            var follow = Swing(ankle, line);
            V old = V.Normalize(ankle), out1 = Turned(knee - old * V.Dot(knee, old), follow);
            V ahead = Turned(V.UnitZ, t[upper]); ahead -= axis * V.Dot(ahead, axis);
            // A nearly straight leg barely says which way it bends, so the front of the thigh helps.
            V bend = out1 + ahead * (.02f * a);
            bend -= axis * V.Dot(bend, axis);
            if (bend.LengthSquared() < 1e-10f) return;
            float along = (a * a - b * b + d * d) / (2 * d);
            V newKnee = axis * along + V.Normalize(bend) * MathF.Sqrt(Math.Max(0, a * a - along * along));
            t[upper] = Quaternion.Normalize(Swing(knee, newKnee) * t[upper]);
            t[lower] = Quaternion.Normalize(Swing(Turned(foot, t[lower]), axis * d - newKnee) * t[lower]);
        }

        // ---- Into keys ----------------------------------------------------------------------

        SortedDictionary<int, Dictionary<string, float>> Record(Dictionary<string, Quaternion>[] turns, V[] hips)
        {
            // Everything that is not the body keeps its place, such as props and the current expression.
            // Hair that was simulated for another movement starts over.
            var body = ours.Keys.Where(MotionNames.Ours.Contains).ToHashSet();
            bool Kept(string k)
            {
                if (!Scene.Animated(k)) return false;
                if (k[0] is not ('r' or 't')) return true;
                string id = k[2..k.LastIndexOf('/')];
                return !body.Contains(id) && !(k[0] == 'r' && scene.PhysicsOwned?.Contains(id) == true);
            }
            var still = scene.Values.Where(v => Kept(v.Key)).ToDictionary();
            var keys = new SortedDictionary<int, Dictionary<string, float>>();
            var before = new Dictionary<string, V>();
            for (int f = 0; f < turns.Length; f++)
            {
                var key = keys[f] = new(still);
                V move = hips[f] - ours["hips"];
                for (int i = 0; i < 3; i++) key["t/hips/" + "xyz"[i]] = MathF.Round(move[i], 5);
                foreach (string joint in order)
                {
                    var parent = joint == "hips" ? Quaternion.Identity : turns[f].GetValueOrDefault(Over(joint), Quaternion.Identity);
                    V angles = Angles(Quaternion.Inverse(parent) * turns[f][joint], before.TryGetValue(joint, out var last) ? last : null);
                    before[joint] = angles;
                    for (int i = 0; i < 3; i++) key["r/" + joint + "/" + "xyz"[i]] = MathF.Round(angles[i], 3);
                }
            }
            // A joint that never turns needs no numbers in every frame of the project file.
            foreach (string k in keys[0].Keys.Where(k => !still.ContainsKey(k) && keys.Values.All(p => p[k] == 0)).ToArray())
                foreach (var key in keys.Values) key.Remove(k);
            return keys;
        }
        // The same three angles Scene.Rotation reads, chosen to be the closest to the frame before,
        // so motion between keys never spins the long way round.
        static V Angles(Quaternion q, V? before)
        {
            var m = M.CreateFromQuaternion(Quaternion.Normalize(q));
            float pitch = MathF.Asin(Math.Clamp(-m.M32, -1, 1)), yaw = MathF.Atan2(m.M31, m.M33), roll = MathF.Atan2(m.M12, m.M22);
            if (Math.Abs(m.M32) > .99999f)
            {
                // Looking straight up or down only the sum of the other two counts, so keep the roll.
                roll = before is { } b ? b.Z * (MathF.PI / 180) : 0;
                float both = MathF.Atan2(-m.M13, m.M11);
                yaw = both + (m.M32 < 0 ? roll : -roll);
            }
            V first = new V(pitch, yaw, roll) * (180 / MathF.PI);
            if (before is not { } near) return first;
            V Close(V v)
            {
                for (int i = 0; i < 3; i++) v[i] += MathF.Round((near[i] - v[i]) / 360) * 360;
                return v;
            }
            V a = Close(first), c = Close(new(180 - first.X, first.Y + 180, first.Z + 180));
            return V.DistanceSquared(a, near) <= V.DistanceSquared(c, near) ? a : c;
        }
    }
}
