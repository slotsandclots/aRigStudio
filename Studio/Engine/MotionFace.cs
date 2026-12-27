namespace Studio;

// One thing an outside file does with a face, such as closing the left eye. At gives how much, where
// 0 is not at all and 1 is fully, at a time counted from the start of its animation. Ends is when it
// last changes. Moves is false for a shape that only stands somewhere other than at rest.
public sealed record FaceTrack(string Name, float Ends, Func<float, float> At, bool Moves = true);

// Fits the face movement in an outside file to the shapes our characters have. Programs name face
// shapes in several ways: our own names, the 52 that phone face tracking uses (ARKit), the VRM
// presets, and mouth shapes for speech. What each means here is what the VRM export says it is.
internal static class MotionFace
{
    // Far past any real face, but few enough that a made-up file cannot keep the program busy.
    public const int MostTracks = 100_000;
    public const string OnlyFace = "This file only moves the face. Face movement comes in together with the movement of a body.";
    // The body can still be fine, so a face that cannot be read never stops a file from coming in.
    public const string Damaged = "Part of the face movement in the file was damaged or far too big, so it was left out.";

    // ---- What the names mean ------------------------------------------------------------

    // How much of which of our shapes makes each tracking shape: FaceTracking read backwards. Our
    // shapes cover the whole face, so one side counts for half and both sides together for all of it.
    // What FaceTracking makes by pushing the skin about, such as puffed cheeks, has no shape to go to.
    static readonly Dictionary<string, (string Shape, float Amount)[]> Tracked = Tracking();
    static Dictionary<string, (string, float)[]> Tracking()
    {
        var all = FaceTracking.Names.ToDictionary(Session.Simple, _ => Array.Empty<(string, float)>());
        void Add(string name, string shape, float amount) => all[Session.Simple(name)] = [(shape, amount)];
        Add("BrowInnerUp", "BRW_Sorrow", 1);
        Add("JawOpen", "MTH_A", 1); Add("MouthFunnel", "MTH_O", .75f); Add("MouthPucker", "MTH_U", 1);
        Add("MouthShrugUpper", "MTH_Up", .1f);
        // Sent together with JawOpen when the lips meet over an open jaw, so it takes the opening back.
        Add("MouthClose", "MTH_A", -1);
        foreach (string side in new[] { "Left", "Right" })
        {
            Add("EyeBlink" + side, "EYE_Close_" + side[0], 1); Add("EyeSquint" + side, "EYE_Joy_" + side[0], .3f);
            Add("EyeWide" + side, "EYE_Surprised", .5f);
            Add("BrowDown" + side, "BRW_Angry", .5f); Add("BrowOuterUp" + side, "BRW_Surprised", .5f);
            Add("MouthSmile" + side, "MTH_Fun", .5f); Add("MouthDimple" + side, "MTH_Fun", .15f); Add("MouthFrown" + side, "MTH_Down", .25f);
            // Only the upper lip of this one, so it counts for half again.
            Add("MouthUpperUp" + side, "MTH_I", .175f);
            Add("MouthLowerDown" + side, "MTH_A", .2f); Add("MouthPress" + side, "MTH_Neutral", .15f); Add("MouthStretch" + side, "MTH_E", .175f);
        }
        return all;
    }
    // Mouth shapes for speech, as game engines and VRChat name them. We have the five vowels, so a
    // consonant is a little of the nearest one. Lips that close need nothing: they are closed at rest.
    static readonly Dictionary<string, (string Shape, float Amount)[]> Spoken = new()
    {
        ["aa"] = [("MTH_A", 1)], ["e"] = [("MTH_E", 1)], ["i"] = [("MTH_I", 1)], ["ih"] = [("MTH_I", 1)], ["o"] = [("MTH_O", 1)], ["oh"] = [("MTH_O", 1)],
        ["u"] = [("MTH_U", 1)], ["ou"] = [("MTH_U", 1)], ["sil"] = [], ["pp"] = [], ["ff"] = [("MTH_I", .2f)], ["th"] = [("MTH_E", .3f)], ["dd"] = [("MTH_I", .3f)],
        ["kk"] = [("MTH_E", .3f)], ["ch"] = [("MTH_U", .4f)], ["ss"] = [("MTH_I", .4f)], ["nn"] = [("MTH_I", .3f)], ["rr"] = [("MTH_O", .3f)]
    };
    static readonly Dictionary<string, (string Shape, float Amount)[]> Plain = new()
    {
        ["mouthopen"] = [("MTH_A", 1)], ["mouthsmile"] = [("MTH_Fun", 1)], ["smile"] = [("MTH_Fun", 1)], ["eyesclosed"] = [("EYE_Close", 1)]
    };

    enum Naming { Ours, Tracking, Vrm, Speech, Plain }
    // Nothing in To means the name is known but there is nothing to do for it. Able is false when
    // that is because our faces cannot do it. HalfOf is set for one side of a shape that is a whole.
    sealed record Meaning(Naming Naming, (string Shape, float Amount)[] To, bool Able = true, string? HalfOf = null);

    static Meaning? Find(string name, Scene scene, Rig rig)
    {
        string word = Session.Simple(name);
        if (word == "") return null;
        if (Array.Find(rig.Expressions, e => Session.Simple(e) == word) is { } ours) return new(Naming.Ours, [(ours, 1)]);
        // Sides are written out or as one letter: eyeBlinkLeft, eyeBlink_L.
        string whole = name.Length > 2 && name[^2] is '_' or '.' or '-' or ' ' && name[^1] is 'L' or 'R' or 'l' or 'r' ? Session.Simple(name[..^2]) + (name[^1] is 'L' or 'l' ? "left" : "right") : word;
        if (Tracked.TryGetValue(whole, out var tracked)) return new(Naming.Tracking, tracked, tracked.Length > 0);
        // Some programs also split the shapes that are for the whole face, as in jawOpen_L and jawOpen_R.
        string middle = whole.EndsWith("left", StringComparison.Ordinal) ? whole[..^4] : whole.EndsWith("right", StringComparison.Ordinal) ? whole[..^5] : "";
        if (Tracked.TryGetValue(middle, out tracked)) return new(Naming.Tracking, [.. tracked.Select(t => (t.Shape, t.Amount / 2))], tracked.Length > 0, middle);
        if (word.StartsWith("viseme", StringComparison.Ordinal) && Spoken.TryGetValue(word[6..], out var spoken) ||
            name.StartsWith("v_", StringComparison.OrdinalIgnoreCase) && Spoken.TryGetValue(word[1..], out spoken)) return new(Naming.Speech, spoken);
        if (word is "lookup" or "lookdown" or "lookleft" or "lookright") return new(Naming.Vrm, [], false);
        if (Scene.FindVrmSlot(name) is { } slot)
        {
            // An expression of the person's own can stand in for a preset, here as in the avatar file.
            if (scene.OwnExpressions?.Find(e => e.VrmSlot == slot && rig.Expressions.Contains(e.Name)) is { } own) return new(Naming.Vrm, [(own.Name, 1)]);
            return new(Naming.Vrm, slot switch
            {
                "Neutral" => [], "Blink" => [("EYE_Close", 1)], "Blink_L" => [("EYE_Close_L", 1)], "Blink_R" => [("EYE_Close_R", 1)],
                { Length: 1 } => [("MTH_" + slot, 1)],
                _ => [("EYE_" + slot, 1), ("BRW_" + slot, 1), ("MTH_" + slot, slot == "Surprised" ? .6f : .4f)]
            });
        }
        return Plain.TryGetValue(word, out var plain) ? new(Naming.Plain, plain) : null;
    }
    // Files put the mesh in front of the name, as in Face.eyeBlinkLeft or VRoid's M_F00_000_Fcl_MTH_A.
    static (string Name, Meaning? Means) Read(string name, Scene scene, Rig rig)
    {
        var said = Within(name, scene, rig);
        if (said.Means != null) return said;
        // Blender counts copies at the end, as in jawOpen.001.
        string bare = name.TrimEnd("0123456789".ToCharArray());
        return bare.Length < name.Length && bare.EndsWith('.') && Within(bare[..^1], scene, rig) is { Means: not null } copy ? copy : said;
    }
    static (string Name, Meaning? Means) Within(string name, Scene scene, Rig rig)
    {
        if (Find(name, scene, rig) is { } means) return (name, means);
        int mark = name.LastIndexOf("Fcl_", StringComparison.OrdinalIgnoreCase);
        foreach (int cut in new[] { mark < 0 ? -1 : mark + 4, name.IndexOf('.') + 1, name.LastIndexOf('.') + 1, name.LastIndexOf(':') + 1 })
            if (cut > 0 && Find(name[cut..], scene, rig) is { } found) return (name[cut..], found);
        return (name, null);
    }

    // ---- Into our shapes ----------------------------------------------------------------

    // What will come in from one animation, worked out before the length of the clip is settled.
    public sealed class Plan
    {
        readonly List<(Meaning Means, List<Func<float, float>> Says)> used = [];
        // When the face last changes. It can go on after the body has come to rest.
        public float Ends { get; private set; }

        // With the file, it also says what the file holds for the face apart from this animation.
        public Plan(Scene scene, Rig rig, MotionTake take, MotionOptions options, List<string> notes, MotionFile? file = null)
        {
            if (options.NoFace) return;
            Fit(scene, rig, take, notes);
            if (rig.Expressions.Length == 0) return;
            if (take.FaceDamaged) notes.Add(Damaged);
            // Once is enough when every animation of the file comes in.
            if (file is { FaceTakes: [var one, ..] } && !take.FaceLaid && (!options.All || take == file.Takes[0]))
                notes.Add($"The file also has {(file.FaceTakes.Count == 1 ? "an animation that only moves" : "animations that only move")} the face: {List([.. file.FaceTakes.Select(t => t.Name)])}. To lay {(file.FaceTakes.Count == 1 ? "it" : "one")} over the body, import again with: face \"{new string([.. one.Name.Where(c => !char.IsControl(c))])}\"");
        }
        void Fit(Scene scene, Rig rig, MotionTake take, List<string> notes)
        {
            var moving = take.Face.Where(t => t.Moves).ToList();
            if (moving.Count == 0) return;
            if (rig.Expressions.Length == 0)
            {
                notes.Add("This character's face has no shapes that can move, so the face movement in the file was left out.");
                return;
            }
            // Some heads carry a shape's name with nothing behind it.
            string? Shape(string wanted) => Array.Find(rig.Expressions, e => e.Equals(wanted, StringComparison.OrdinalIgnoreCase)) is { } e && (rig.HasShape(e) || !rig.BuiltInShapes.Contains(e)) ? e : null;
            var byName = new Dictionary<string, List<Func<float, float>>?>();
            var moves = new HashSet<string>();
            List<string> cannot = [], unknown = [];
            int nameless = 0, came = 0;
            // The moving ones go first, so that a name is counted by what it does.
            foreach (var track in moving.Concat(take.Face.Where(t => !t.Moves)))
            {
                if (track.Name.Trim() == "") { if (track.Moves) nameless++; continue; }
                // Lashes, teeth and skin are often separate meshes that all have the same shape.
                if (!byName.TryGetValue(track.Name, out var says))
                {
                    var (name, means) = Read(track.Name, scene, rig);
                    string same = "\n" + Session.Simple(name);
                    if (track.Moves) moves.Add(same[1..]);
                    if (byName.TryGetValue(same, out says)) byName[track.Name] = says;
                    else
                    {
                        (string, float)[] to = [.. (means?.To ?? []).Select(t => (Shape(t.Shape)!, t.Amount)).Where(t => t.Item1 != null)];
                        bool able = means != null && means.Able && (to.Length > 0 || means.To.Length == 0);
                        if (able) used.Add((means! with { To = to }, says = []));
                        byName[track.Name] = byName[same] = says;
                        if (track.Moves) { if (able) came++; else (means == null ? unknown : cannot).Add(name); }
                    }
                }
                if (says == null) continue;
                says.Add(track.At);
                if (track.Moves) Ends = Math.Max(Ends, track.Ends);
            }
            // A file that has both the whole and its halves says the same thing twice.
            used.RemoveAll(u => u.Means.HalfOf is { } whole && moves.Contains(whole));
            int all = came + cannot.Count + unknown.Count + nameless;
            if (came == 0) { used.Clear(); Ends = 0; }
            notes.Add(came == 0 ? "The file moves the face, but in no way this character's face can follow, so the expression stays as it was."
                : came == all ? $"The face came in too ({came} {(came == 1 ? "movement" : "movements")})." : $"{came} of the {all} face movements in the file came in.");
            if (cannot.RemoveAll(n => Session.Simple(n) is var w && (w.StartsWith("eyelook", StringComparison.Ordinal) || w.StartsWith("look", StringComparison.Ordinal))) > 0) cannot.Insert(0, "where the eyes look");
            if (cannot.Count > 0) notes.Add($"This character's face has no shape for: {List(cannot)}.");
            if (unknown.Count > 0) notes.Add($"Face shapes that were not recognised: {List(unknown)}.");
            if (nameless > 0) notes.Add($"{nameless} face {(nameless == 1 ? "shape has" : "shapes have")} no name in the file, so {(nameless == 1 ? "it was" : "they were")} left out.");
        }
        // The names come from the file, so they are kept short.
        static string List(List<string> names) => string.Join(", ", names.Take(12).Select(n => new string([.. n.Where(c => !char.IsControl(c)).Take(40)]))) + (names.Count > 12 ? $" and {names.Count - 12} more" : "");

        // Where a clip that starts at one moment should end. The face can take it past the end of the
        // body, but never past what a clip can hold, or a long recording of a face would keep a short body out.
        public float Until(float from, float body, float most, List<string> notes)
        {
            float to = Math.Max(body, Math.Min(Ends, from + most));
            if (Ends - to > .02f) notes.Add(FormattableString.Invariant($"The face goes on until {Ends:0.##} seconds, which is more than a clip can hold, so it was cut off at {to:0.##}."));
            return to;
        }

        // Puts the face in every key. Time gives the moment of the original that a key was taken from.
        // Without anything to put in, the keys stay as they are, with the expression of the moment.
        public void Apply(SortedDictionary<int, Dictionary<string, float>> keys, Func<int, float> time)
        {
            if (used.Count == 0) return;
            bool ours = used.All(u => u.Means.Naming == Naming.Ours);
            var faces = new Dictionary<int, Dictionary<string, float>>();
            foreach (int f in keys.Keys)
            {
                float t = time(f);
                // Within one way of naming, shapes are made to be added up. A file that also says the
                // same in another way must not open the mouth twice, so there the stronger one counts.
                var sums = new Dictionary<(Naming, string), float>();
                foreach (var (means, says) in used)
                {
                    if (means.To.Length == 0) continue;
                    float most = says.Max(at => Whole(at(t)));
                    foreach (var (shape, amount) in means.To) sums[(means.Naming, shape)] = sums.GetValueOrDefault((means.Naming, shape)) + most * amount;
                }
                var face = faces[f] = [];
                foreach (var ((_, shape), sum) in sums) face[shape] = Math.Max(face.GetValueOrDefault(shape), Whole(sum));
                // A file with our own names was made for these shapes. In any other, a blink during a
                // smile would push the lids too far, because our eye shapes add up.
                if (!ours) MakeRoom(face);
            }
            // A shape that never does anything needs no numbers in the project file.
            string[] moved = [.. faces.Values.SelectMany(p => p).Where(p => MathF.Round(p.Value, 4) != 0).Select(p => p.Key).Distinct()];
            foreach (var (f, key) in keys)
            {
                // The file's face takes the place of the whole expression, and of any speech made here.
                foreach (string k in key.Keys.Where(k => k.StartsWith("f/", StringComparison.Ordinal)).ToArray()) key.Remove(k);
                foreach (string shape in moved) key["f/" + shape] = MathF.Round(faces[f].GetValueOrDefault(shape), 4);
            }
        }
        static float Whole(float v) => v > 0 ? Math.Min(v, 1) : 0; // also for a value that is not a number
        static void MakeRoom(Dictionary<string, float> face)
        {
            float both = face.GetValueOrDefault("EYE_Close");
            foreach (string lid in new[] { "EYE_Close_L", "EYE_Close_R" }) if (face.TryGetValue(lid, out float v)) face[lid] = Math.Min(v, 1 - both);
            float left = both + face.GetValueOrDefault("EYE_Close_L"), right = both + face.GetValueOrDefault("EYE_Close_R");
            foreach (string eye in face.Keys.Where(k => k.StartsWith("EYE_", StringComparison.OrdinalIgnoreCase) && !k.StartsWith("EYE_Close", StringComparison.Ordinal) && !k.Contains("Hide")).ToArray())
                face[eye] *= 1 - (eye.EndsWith("_L", StringComparison.Ordinal) ? left : eye.EndsWith("_R", StringComparison.Ordinal) ? right : Math.Max(left, right));
        }
    }
}
