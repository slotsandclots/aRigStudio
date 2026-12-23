using System.Text.RegularExpressions;

namespace Studio;

// Works out which joint of an outside skeleton is the hand, the knee and so on, from the names
// the common programs give them: Mixamo, Unreal, Unity, Blender's Rigify, 3ds Max Biped, VRoid,
// Daz, Source, and motion-capture BVH files.
internal static partial class MotionNames
{
    static readonly string[] Needed = ["hips", "leftUpperLeg", "leftLowerLeg", "leftFoot", "rightUpperLeg", "rightLowerLeg", "rightFoot"];
    // The body joints ours can be matched to. The spine and neck are matched as chains instead,
    // because programs split them into anything from one joint to six.
    static readonly string[] Limbs = ["Shoulder", "UpperArm", "LowerArm", "Hand", "UpperLeg", "LowerLeg", "Foot", "Toes"];
    public static readonly string[] Fingers = [.. from finger in new[] { "Thumb", "Index", "Middle", "Ring", "Little" }
                                                  from part in new[] { "Proximal", "Intermediate", "Distal" } select finger + part];
    public static readonly string[] Ours = [.. new[] { "hips", "spine", "chest", "upperChest", "neck", "head" }
        .Concat(from side in new[] { "left", "right" } from j in Limbs.Concat(Fingers) select side + j)];

    [GeneratedRegex(@"[A-Z]+(?![a-z])|[A-Z]?[a-z]+|\d+")] private static partial Regex Words();

    // Joints that only follow or control others. Matching one of these would freeze the limb.
    static readonly HashSet<string> Helpers = ["ik", "fk", "pole", "target", "twist", "roll", "ctrl", "control", "helper", "mch", "vis", "socket", "slot", "end", "nub", "site", "offset", "virtual", "tweak", "attach", "weapon", "metacarpal", "meta", "in", "dummy", "aim", "driver", "corrective"];
    // Labels programs put in front of or around the name.
    static readonly HashSet<string> Labels = ["mixamorig", "bip", "biped", "bone", "bones", "j", "c", "def", "org", "jnt", "joint", "cc", "base", "valve", "character", "armature", "rig", "sec", "skeleton", "b", "bn", "sk", "skel", "drv"];

    // Labels that come after it: l_knee_jnt in Maya, thigh_stretch.l and spine_01.x in Auto-Rig Pro.
    static readonly HashSet<string> Endings = ["jnt", "joint", "jt", "bone", "bn", "stretch", "x", "bind", "skin", "def"];

    // The side ("left", "right" or "") and the rest of the name in one lower-case word, or null
    // for a joint that is only a helper.
    internal static (string Side, string Word, string Digits, bool Trimmed)? Read(string name)
    {
        name = name[(name.LastIndexOfAny([':', '|']) + 1)..];
        var words = Words().Matches(name).Select(m => m.Value).ToList();
        string side = "", word = "";
        string number = "";
        bool trimmed = false;
        for (int i = 0; i < words.Count; i++)
        {
            string w = words[i].ToLowerInvariant();
            if (char.IsDigit(w[0]))
            {
                // "Bip01" is a label; the first number after the real name counts the joints along a chain.
                if (word != "" && number == "") number = w;
                continue;
            }
            if (side == "" && w is "l" or "left") { side = "left"; continue; }
            if (side == "" && w is "r" or "right") { side = "right"; continue; }
            // Mixed spellings such as "LHipJoint", "leftarm" and "RThumb".
            if (side == "" && word == "" && w.Length > 4 && w.StartsWith("left")) { side = "left"; w = w[4..]; }
            else if (side == "" && word == "" && w.Length > 5 && w.StartsWith("right")) { side = "right"; w = w[5..]; }
            else if (side == "" && words[i].Length > 1 && words[i].All(char.IsUpper) && i + 1 == words.Count && w[0] is 'l' or 'r' && Word(w[1..]) != null)
            { side = w[0] == 'l' ? "left" : "right"; w = w[1..]; }
            if (Helpers.Contains(w)) return null;
            if (word == "" && Labels.Contains(w)) continue;
            if (word != "" && Endings.Contains(w)) { trimmed = true; continue; }
            word += w;
        }
        // LHipJoint, RThumb: the capital runs into the next word.
        return word == "" ? null : (side, word, number, trimmed);
    }
    // One of our limb names for a word, before the names that mean different things in different
    // programs are settled by what else the skeleton has.
    static string? Word(string word) => word switch
    {
        "hips" or "hip" or "pelvis" or "bippelvis" => "hips",
        "head" => "head",
        "collar" or "clavicle" or "clavical" or "collarbone" or "shouldergirdle" => "Shoulder",
        "shoulder" => "shoulder?",
        "upperarm" or "uparm" or "armupper" or "shldr" or "shldrbend" or "bicep" or "arm" or "humerus" => "UpperArm",
        "forearm" or "lowerarm" or "lowarm" or "armlower" or "elbow" or "forearmbend" or "radius" => "LowerArm",
        "wrist" => "wrist?",
        "hand" => "hand?",
        "thigh" or "upperleg" or "upleg" or "legupper" or "thighbend" or "femur" => "UpperLeg",
        "leg" => "leg?",
        "calf" or "shin" or "lowerleg" or "lowleg" or "leglower" or "knee" or "tibia" => "LowerLeg",
        "ankle" => "ankle?",
        "foot" => "foot?",
        "toe" or "toes" or "toebase" or "ball" or "toebasebone" => "Toes",
        _ => null
    };
    static string? Finger(string word, string digits)
    {
        int number = digits.Length is > 0 and < 4 ? int.Parse(digits) : -1;
        if (word.StartsWith("hand", StringComparison.Ordinal)) word = word[4..];
        // Biped numbers its fingers: Finger0 is the thumb, Finger01 its next joint, Finger1 the index.
        if (word == "finger" && digits.Length is 1 or 2)
        {
            int finger = digits[0] - '0', part = digits.Length == 1 ? 0 : digits[1] - '0';
            return finger < 5 && part < 3 ? Fingers[finger * 3 + part] : null;
        }
        foreach (var (start, ours) in new[] { ("thumb", "Thumb"), ("index", "Index"), ("findex", "Index"), ("fingerindex", "Index"), ("middle", "Middle"), ("fmiddle", "Middle"), ("mid", "Middle"), ("ring", "Ring"), ("fring", "Ring"), ("little", "Little"), ("pinky", "Little"), ("pinkie", "Little"), ("fpinky", "Little") })
        {
            if (!word.StartsWith(start, StringComparison.Ordinal)) continue;
            string part = word[start.Length..];
            if (part.StartsWith("finger", StringComparison.Ordinal)) part = part[6..];
            string? end = part switch
            {
                "proximal" => "Proximal", "intermediate" => "Intermediate", "distal" => "Distal",
                "" => number switch { 1 => "Proximal", 2 => "Intermediate", 3 => "Distal", _ => null },
                _ => null
            };
            if (end != null) return ours + end;
        }
        return null;
    }

    // Our joint name to the outside joint's index. The spine is left to Chain.
    public static Dictionary<string, int> Match(MotionFile file, IReadOnlyDictionary<string, string>? told = null)
    {
        var joints = file.Joints;
        var found = file.Known == null ? new Dictionary<string, int>() : new(file.Known);
        if (file.Known == null)
        {
            var read = joints.Select(j => Read(j.Name)).ToArray();
            bool Has(params string[] words) => read.Any(r => r is { } x && x.Side != "" && words.Contains(x.Word));
            bool collar = Has("collar", "clavicle", "clavical", "collarbone"), arm = Has("arm", "upperarm", "uparm", "armupper", "shldrbend", "shldr"),
                thigh = Has("upleg", "upperleg", "thigh", "thighbend", "legupper", "hip"), ankle = Has("ankle"), wrist = Has("wrist");
            // A name that fits as it is goes before one that only fits without its ending: motion
            // capture has an LHipJoint above the real LeftUpLeg.
            foreach (int i in Enumerable.Range(0, joints.Length).OrderBy(i => read[i]?.Trimmed == true))
            {
                if (read[i] is not { } r) continue;
                string? limb = Finger(r.Word, r.Digits) ?? Word(r.Word) switch
                {
                    // LeftShoulder is the collarbone when there is also an arm, and the upper arm when there is not.
                    "shoulder?" => collar || !arm ? "UpperArm" : "Shoulder",
                    "leg?" => thigh ? "LowerLeg" : "UpperLeg",
                    "wrist?" => "Hand", "hand?" => wrist ? null : "Hand",
                    "ankle?" => "Foot", "foot?" => ankle ? "Toes" : "Foot",
                    // A hip with a side is the top of a leg.
                    "hips" when r.Side != "" => "UpperLeg",
                    var other => other
                };
                if (limb == null || limb is "hips" or "head" != (r.Side == "")) continue;
                found.TryAdd(r.Side + limb, i); // the one nearest the top wins
            }
        }
        foreach (var (ours, theirs) in told ?? new Dictionary<string, string>())
        {
            string name = Ours.FirstOrDefault(o => Session.Same(o, ours)) ?? throw new InvalidOperationException($"\"{ours}\" is not one of our joints. Ours: {string.Join(", ", Ours)}.");
            int at = Array.FindIndex(joints, j => j.Name == theirs);
            if (at < 0) at = Array.FindIndex(joints, j => Session.Same(j.Name, theirs) || Session.Same(j.Name[(j.Name.LastIndexOf(':') + 1)..], theirs));
            if (at < 0) throw new InvalidOperationException($"The animation has no joint called \"{theirs}\".");
            found[name] = at;
        }
        // The hips are wherever both legs and the head come together, whatever that joint is called.
        if (found.TryGetValue("leftUpperLeg", out int left) && found.TryGetValue("rightUpperLeg", out int right) && told?.Keys.Any(k => Session.Same(k, "hips")) != true)
        {
            var above = Above(joints, left);
            if (!found.TryGetValue("hips", out int hips) || !above.Contains(hips) || !Above(joints, right).Contains(hips))
            {
                var shared = above.Intersect(Above(joints, right));
                if (found.TryGetValue("head", out int head)) shared = shared.Intersect(Above(joints, head));
                foreach (int at in shared.Take(1)) found["hips"] = at;
            }
        }
        var missing = Needed.Where(n => !found.ContainsKey(n)).ToArray();
        if (missing.Length > 0)
        {
            var names = joints.Select(j => j.Name).ToArray();
            throw new InvalidOperationException($"This animation's skeleton has joints aRigStudio does not recognise. Missing: {string.Join(", ", missing)}. " +
                $"Its joints: {string.Join(", ", names.Take(60))}{(names.Length > 60 ? ", and more" : "")}. A small text file can say which is which; see \"Outside animations\" in Docs/NoMouseMode.md.");
        }
        return found;
    }
    // Reads a joint names file. One line for each joint: our name, an equals sign and the name in the animation.
    public static Dictionary<string, string> Spelled(string path)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in File.ReadLines(path))
        {
            if (line.Trim() == "" || line.TrimStart().StartsWith('#')) continue;
            int at = line.IndexOf('=');
            if (at < 1 || at == line.Length - 1) throw new InvalidOperationException($"In {Path.GetFileName(path)}, write each joint like this: leftUpperLeg = thigh_L");
            names[line[..at].Trim()] = line[(at + 1)..].Trim();
        }
        return names;
    }
    // The joints over this one, nearest first.
    static List<int> Above((string Name, int Parent)[] joints, int i)
    {
        var list = new List<int>();
        while ((i = joints[i].Parent) >= 0) list.Add(i);
        return list;
    }
    // The outside joints of the back and of the neck, from the bottom up.
    public static (int[] Spine, int[] Neck) Chain(MotionFile file, Dictionary<string, int> found)
    {
        // Without a known head, whatever the arms share still shows where the back is.
        List<int> up;
        if (found.TryGetValue("head", out int head)) up = Above(file.Joints, head);
        else
        {
            if (!found.TryGetValue("leftUpperArm", out int one) || !found.TryGetValue("rightUpperArm", out int other)) return ([], []);
            up = [.. Above(file.Joints, one).Intersect(Above(file.Joints, other))];
            int nape = Array.FindLastIndex(file.Joints, j => Read(j.Name) is { Side: "" } r && r.Word.StartsWith("neck", StringComparison.Ordinal));
            if (nape >= 0) up = [nape, .. Above(file.Joints, nape)];
        }
        int hips = up.IndexOf(found["hips"]);
        // Some skeletons keep the back beside the hips instead of on them.
        if (hips < 0) hips = up.FindIndex(Above(file.Joints, found["hips"]).Contains);
        if (hips < 0) return ([], []);
        var between = up.Take(hips).Reverse().ToList();
        // The arms hang from the top of the back, so everything over that is neck.
        int top = between.Count - 1;
        if (found.TryGetValue("leftUpperArm", out int left)) top = between.FindLastIndex(Above(file.Joints, left).Contains);
        int named = between.FindIndex(i => Read(file.Joints[i].Name)?.Word.StartsWith("neck", StringComparison.Ordinal) == true);
        int cut = named >= 0 ? named : top + 1;
        return ([.. between.Take(cut)], [.. between.Skip(cut)]);
    }
}
