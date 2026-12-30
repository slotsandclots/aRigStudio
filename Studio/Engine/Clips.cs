using System.Text.Json.Serialization;

namespace Studio;

// How motion leaves a key on its way to the next one. Steady motion is the default and is
// stored as nothing, so projects without easing are saved exactly as before.
public static class Easing
{
    public const string Linear = "linear", Smooth = "smooth", In = "in", Out = "out", Hold = "hold", Overshoot = "overshoot";
    public static readonly (string Kind, string Label)[] All =
    [
        (Linear, "Steady"),
        (Smooth, "Smooth start and stop"),
        (In, "Slow start"),
        (Out, "Slow stop"),
        (Hold, "Hold, then jump"),
        (Overshoot, "Overshoot a little")
    ];
    public static string Label(string kind) => All.First(e => e.Kind == kind).Label;
    public static bool Stored(string? kind) => kind != Linear && All.Any(e => e.Kind == kind);
    // How far along the change is at f, the elapsed part of the time between the two keys (0 to 1).
    public static float Share(string? kind, float f)
    {
        if (kind == null || f <= 0 || f >= 1) return f;
        const float back = 1.70158f; // peaks about a tenth past the next key
        float left = 1 - f;
        return kind switch
        {
            Smooth => f * f * (3 - 2 * f),
            In => f * f,
            Out => 1 - left * left,
            Hold => 0,
            Overshoot => 1 - (back + 1) * left * left * left + back * left * left,
            _ => f
        };
    }
    // The one place that works out a pose between keys: the timeline, export and physics all use it.
    public static void Sample(SortedDictionary<int, Dictionary<string, float>> keys, SortedDictionary<int, string>? eases,
        float t, IEnumerable<string> tracks, Dictionary<string, float> pose)
    {
        if (keys.Count == 0) return;
        var a = keys.LastOrDefault(k => k.Key <= t, keys.First());
        var b = keys.FirstOrDefault(k => k.Key >= t, keys.Last());
        float f = a.Key == b.Key ? 0 : Share(eases?.GetValueOrDefault(a.Key), (t - a.Key) / (b.Key - a.Key));
        // Face and mesh shapes break when pushed past their ends, so only joints and objects overshoot.
        float shape = Math.Min(f, 1);
        foreach (string k in tracks)
            pose[k] = float.Lerp(a.Value.GetValueOrDefault(k), b.Value.GetValueOrDefault(k), k[0] is 'f' or 'm' ? shape : f);
    }
}

// A clip that is not the one being edited.
public sealed class StoredClip
{
    public string Name { get; set; } = "";
    public int End { get; set; } = 72;
    public int Playhead { get; set; }
    public SortedDictionary<int, Dictionary<string, float>> Keys { get; set; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SortedDictionary<int, string>? Eases { get; set; }
    // The pose on screen when the clip was left, including anything posed but never keyed.
    public Dictionary<string, float> Pose { get; set; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public HashSet<string>? PhysicsOwned { get; set; }
    // The objects and added joints that existed when the clip was left. Newer ones take their
    // place from the clip being edited, or they would jump to the origin here.
    public HashSet<string> Known { get; set; } = [];
}

// The clip being edited lives in Clip, End, Playhead, Keys, Eases and Values. The others wait here.
public sealed partial class Scene
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SortedDictionary<int, string>? Eases { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<StoredClip>? OtherClips { get; set; }
    // Where the clip being edited sits in the list, so switching never reorders it.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int ClipSlot { get; set; }

    // Every set of values in every clip. Anything that adds, copies or removes the values of an
    // object or joint has to go through all of them.
    public IEnumerable<Dictionary<string, float>> AllPoses()
    {
        yield return Values;
        if (BeforePose != null) yield return BeforePose;
        foreach (var key in Keys.Values) yield return key;
        foreach (var clip in OtherClips ?? [])
        {
            yield return clip.Pose;
            foreach (var key in clip.Keys.Values) yield return key;
        }
    }

    [JsonIgnore] public int ClipCount => 1 + (OtherClips?.Count ?? 0);
    public string[] ClipNames()
    {
        var names = (OtherClips ?? []).Select(c => c.Name).ToList();
        names.Insert(Math.Clamp(ClipSlot, 0, names.Count), Clip);
        return names.ToArray();
    }
    // Engines ignore capitals and swap spaces for underscores, so those do not make a name different.
    static bool SameClip(string? a, string? b) => Session.Simple(a ?? "") == Session.Simple(b ?? "");
    public string? FindClip(string name) => ClipNames().FirstOrDefault(n => n == name) ?? ClipNames().FirstOrDefault(n => SameClip(n, name));
    public string FreeClipName(string wanted) => Free(wanted, ClipNames());
    static string Free(string wanted, IEnumerable<string> taken)
    {
        string name = wanted;
        for (int n = 2; taken.Any(t => SameClip(t, name)); n++) name = wanted + " " + n;
        return name;
    }
    public string NextTake()
    {
        int n = ClipCount + 1;
        string name;
        do name = $"Take {n++:00}"; while (FindClip(name) != null);
        return name;
    }
    // Returns the name to use, or explains what is wrong with it. Call this before changing anything.
    public string CheckClipName(string name, bool renaming = false)
    {
        name = name.Trim();
        if (Session.Simple(name) == "" || name.Any(char.IsControl)) throw new InvalidOperationException("Give the clip a name.");
        if (name.Length > 60) throw new InvalidOperationException("Use a clip name of up to 60 letters.");
        var others = renaming ? (OtherClips ?? []).Select(c => c.Name) : ClipNames();
        if (others.FirstOrDefault(n => SameClip(n, name)) is { } taken) throw new InvalidOperationException($"There is already a clip called \"{taken}\". Choose another name.");
        return name;
    }
    void Ready()
    {
        TidyClips();
        if (Pending) throw new InvalidOperationException("Save or discard the current pose first.");
    }
    static bool Mentions(string key, string id) => key.Contains("/" + id + "/");
    StoredClip Store()
    {
        return new()
        {
            Name = Clip, End = End, Playhead = Math.Clamp(Playhead, 0, End), Keys = Keys, Eases = Eases, PhysicsOwned = PhysicsOwned,
            Pose = Values.Where(v => Animated(v.Key)).ToDictionary(),
            Known = [.. Props.Select(p => p.Id), .. Joints.Select(j => j.Name)]
        };
    }
    Dictionary<string, float> PoseOf(StoredClip clip)
    {
        var pose = new Dictionary<string, float>(clip.Pose);
        foreach (string id in Props.Select(p => p.Id).Concat(Joints.Select(j => j.Name)))
        {
            if (clip.Known.Contains(id) || clip.Keys.Values.Append(clip.Pose).Any(d => d.Keys.Any(k => Mentions(k, id)))) continue;
            foreach (var (k, v) in Values)
                if (Animated(k) && Mentions(k, id)) pose[k] = v;
        }
        return pose;
    }
    void Activate(StoredClip clip)
    {
        var pose = PoseOf(clip);
        foreach (string k in Values.Keys.Where(Animated).ToArray()) Values.Remove(k);
        foreach (var (k, v) in pose)
        {
            Values[k] = v;
            // Something newer than this clip has to be in every key too, or the next key recorded
            // would make it slide in from the origin.
            if (!clip.Pose.ContainsKey(k)) foreach (var key in clip.Keys.Values) key.TryAdd(k, v);
        }
        (Clip, End, Playhead, Keys, Eases, PhysicsOwned) = (clip.Name, clip.End, clip.Playhead, clip.Keys, clip.Eases, clip.PhysicsOwned);
        Pending = false; BeforePose = null;
    }
    // A new clip has no keys and starts from the pose on screen.
    public void NewClip(string name)
    {
        Ready();
        name = CheckClipName(name);
        (OtherClips ??= []).Insert(ClipSlot, Store());
        ClipSlot = OtherClips.Count;
        Clip = name; End = 72; Playhead = 0; Keys = []; Eases = null; BeforePose = null;
        PhysicsOwned = PhysicsOwned?.ToHashSet();
    }
    // The copy goes right after the original and becomes the clip being edited.
    public void CopyClip(string name)
    {
        Ready();
        name = CheckClipName(name);
        (OtherClips ??= []).Insert(ClipSlot, Store());
        ClipSlot++;
        Clip = name; BeforePose = null;
        var keys = new SortedDictionary<int, Dictionary<string, float>>();
        foreach (var (frame, pose) in Keys) keys[frame] = new(pose);
        Keys = keys;
        Eases = Eases == null ? null : new(Eases);
        PhysicsOwned = PhysicsOwned?.ToHashSet();
    }
    public void RenameClip(string name) => Clip = CheckClipName(name, renaming: true);
    string NeedClip(string name) => FindClip(name)
        ?? throw new InvalidOperationException($"There is no clip called \"{name}\". Clips: {string.Join(", ", ClipNames())}.");
    public void UseClip(string name)
    {
        Ready();
        name = NeedClip(name);
        if (name == Clip) return;
        var all = OtherClips!;
        all.Insert(ClipSlot, Store());
        int at = all.FindIndex(c => c.Name == name);
        var next = all[at]; all.RemoveAt(at);
        Activate(next);
        ClipSlot = at;
    }
    public void DeleteClip(string name)
    {
        TidyClips();
        name = NeedClip(name);
        if (OtherClips is not { Count: > 0 } others) throw new InvalidOperationException("This is the only clip, so it has to stay. Clear its keys or rename it instead.");
        if (name != Clip)
        {
            int at = others.FindIndex(c => c.Name == name);
            others.RemoveAt(at);
            if (at < ClipSlot) ClipSlot--;
        }
        else
        {
            Ready();
            ClipSlot = Math.Min(ClipSlot, others.Count - 1);
            var next = others[ClipSlot]; others.RemoveAt(ClipSlot);
            Activate(next);
        }
        TidyClips();
    }
    public void CheckLength(int frames)
    {
        int last = Keys.Keys.LastOrDefault();
        if (frames < 1 || frames > 2400) throw new InvalidOperationException("A clip can be 1 to 2400 frames long.");
        if (frames < last) throw new InvalidOperationException($"There is a key at frame {last}. Move or remove the later keys before making the clip shorter.");
    }
    public void SetLength(int frames)
    {
        CheckLength(frames);
        End = frames; Playhead = Math.Clamp(Playhead, 0, End);
    }

    public string EaseAt(int frame) => Eases?.GetValueOrDefault(frame) ?? Easing.Linear;
    // The easing for a key about to be recorded. Recording over a key keeps its easing, and a key
    // placed inside a hold holds too, so whatever was waiting there keeps waiting.
    string EaseFor(int frame)
    {
        if (Keys.ContainsKey(frame)) return EaseAt(frame);
        int before = Keys.Keys.LastOrDefault(k => k < frame, -1);
        return before >= 0 && Keys.Keys.Any(k => k > frame) && EaseAt(before) == Easing.Hold ? Easing.Hold : Easing.Linear;
    }
    public void SetEase(int frame, string kind)
    {
        if (Easing.Stored(kind) && Keys.ContainsKey(frame)) (Eases ??= [])[frame] = kind;
        else if (Eases?.Remove(frame) == true && Eases.Count == 0) Eases = null;
    }
    public void MoveKey(int from, int to)
    {
        if (from == to || !Keys.TryGetValue(from, out var pose)) return;
        if (Keys.ContainsKey(to)) throw new InvalidOperationException("That frame already has a key.");
        string ease = EaseAt(from);
        SetEase(from, Easing.Linear);
        Keys.Remove(from); Keys[to] = pose;
        SetEase(to, ease);
    }
    // Puts a copied pose on a frame. A copied key brings its easing; any other pose is
    // eased like a newly recorded key.
    public void PasteKey(int frame, Dictionary<string, float> pose, string? ease)
    {
        var tracks = Tracks();
        if (PhysicsOwned is { } owned && owned.Any(SkirtRing.Owns))
        {
            // A copied pose has no ownership metadata. Protect deliberate changes
            // without freezing panels that the paste leaves at their sampled pose.
            var before = new Dictionary<string, float>(Values);
            Easing.Sample(Keys, Eases, frame, tracks, before);
            var changed = owned.Where(SkirtRing.Owns).Where(joint => ClipMoves.SkirtTracks(joint).Any(track =>
                pose.TryGetValue(track, out float value) && value != before.GetValueOrDefault(track))).ToArray();
            SpringSolver.MarkAuthored(this, changed);
        }
        foreach (string k in tracks) Values.Remove(k);
        ease ??= EaseFor(frame);
        Keys[frame] = new(pose);
        SetEase(frame, ease);
        Seek(frame);
    }
    public void ClearKeys() { Keys.Clear(); Eases = null; }

    // Loading an example clears the keys and names the clip itself, so easing can be left behind
    // on frames without a key and the name can repeat another clip's. This puts both right.
    internal void TidyClips()
    {
        foreach (int frame in Eases?.Keys.Where(f => !Keys.ContainsKey(f)).ToArray() ?? []) Eases!.Remove(frame);
        if (Eases?.Count == 0) Eases = null;
        if (OtherClips is not { Count: > 0 }) { OtherClips = null; ClipSlot = 0; return; }
        ClipSlot = Math.Clamp(ClipSlot, 0, OtherClips.Count);
        Clip = Free(Session.Simple(Clip ?? "") == "" ? "Take 01" : Clip!, OtherClips.Select(c => c.Name));
    }
    partial void UsesClips(ref bool used)
    {
        TidyClips();
        used |= OtherClips != null || Eases != null;
    }
    partial void CheckClips()
    {
        static InvalidDataException Bad(string what) => new("Invalid animation clips: " + what + ".");
        static void CheckEases(SortedDictionary<int, string>? eases, SortedDictionary<int, Dictionary<string, float>> keys)
        {
            foreach (var (frame, kind) in eases ?? [])
            {
                if (!Easing.Stored(kind)) throw Bad("unknown easing");
                if (!keys.ContainsKey(frame)) throw Bad("easing without a key");
            }
        }
        CheckEases(Eases, Keys);
        if (OtherClips is not { Count: > 0 }) return;
        if (ClipSlot < 0 || ClipSlot > OtherClips.Count) throw Bad("wrong order");
        var names = new HashSet<string> { Session.Simple(Clip ?? "") };
        if (names.Contains("")) throw Bad("a clip has no name");
        foreach (var c in OtherClips)
        {
            if (c == null || c.Keys == null || c.Pose == null || c.Known == null) throw Bad("part of a clip is missing");
            if (Session.Simple(c.Name ?? "") == "") throw Bad("a clip has no name");
            if (!names.Add(Session.Simple(c.Name!))) throw Bad("two clips share a name");
            if (c.End is < 1 or > 2400 || c.Playhead < 0 || c.Playhead > c.End) throw Bad("wrong length");
            if (c.Keys.Any(k => k.Key < 0 || k.Key > c.End || k.Value == null)) throw Bad("a key is missing or outside its clip");
            if (c.Keys.Values.Append(c.Pose).Any(d => d.Keys.Any(k => !Animated(k)))) throw Bad("a key holds something that cannot move");
            if (c.Known.Contains(null!) || c.PhysicsOwned?.Contains(null!) == true) throw Bad("part of a clip is missing");
            CheckEases(c.Eases, c.Keys);
        }
    }

    // Every clip in list order, for export. Take this before sampling, because newer objects take
    // their place in the other clips from the pose on screen now.
    internal List<ExportClip> ExportClips()
    {
        var clips = (OtherClips ?? []).Select(c =>
        {
            var still = Values.Where(v => !Animated(v.Key)).Concat(PoseOf(c)).ToDictionary();
            var tracks = c.Keys.Values.SelectMany(k => k.Keys).Distinct().ToArray();
            return new ExportClip(c.Name, c.End, false, c.Keys.Count == 0 ? () => [] : () => Enumerable.Range(0, c.End + 1).Select(i =>
            {
                var pose = new Dictionary<string, float>(still);
                Easing.Sample(c.Keys, c.Eases, i, tracks, pose);
                return pose;
            }).ToList());
        }).ToList();
        var animated = Tracks();
        clips.Insert(ClipSlot, new(Clip, End, true, Keys.Count == 0 ? () => [] : () => Enumerable.Range(0, End + 1).Select(i =>
        {
            Seek(i, animated);
            return new Dictionary<string, float>(Values);
        }).ToList()));
        return clips;
    }
}
// Frames gives the whole pose at every frame, or nothing for a clip without keys.
internal sealed record ExportClip(string Name, int End, bool Active, Func<List<Dictionary<string, float>>> Frames);
