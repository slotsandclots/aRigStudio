namespace Studio;

// An export profile decides what the bones are called in the exported file, so the skeleton
// matches what each game engine expects and its ready-made animations and retargeting tools
// find every bone without manual mapping. The mesh, weights and animation are the same in
// every profile. glTF already fixes the units (metres), the up axis (Y) and the facing (+Z),
// and each engine's importer converts those to its own, so profiles only rename bones.
public sealed record ExportProfile(string Id, string Label, IReadOnlyDictionary<string, string> Bones)
{
    // The exported name of one of the editor's bones. Bones the profile does not know, such as
    // joints the user added, keep their own name.
    public string Name(string bone) => Bones.GetValueOrDefault(bone, bone);
}

public static class ExportProfiles
{
    // Declared first: the profiles below are built from these when the class loads.
    static readonly string[] Fingers = ["Thumb", "Index", "Middle", "Ring", "Little"];
    static readonly string[] Segments = ["Proximal", "Intermediate", "Distal"];

    // The editor's own names. They follow the VRM humanoid convention (hips, leftUpperArm...).
    public static readonly ExportProfile Neutral = new("neutral", "Neutral bone names", new Dictionary<string, string>());

    // The Unreal Engine mannequin skeleton (root, pelvis, spine_01, upperarm_l...).
    public static readonly ExportProfile Unreal = new("unreal", "Unreal Engine bone names", UnrealNames());

    // Unity's humanoid bone names (Hips, LeftUpperArm, LeftIndexProximal...), which Unity's
    // Humanoid rig setup maps automatically.
    public static readonly ExportProfile Unity = new("unity", "Unity bone names", UnityNames());

    // In the order the export dialog lists them.
    public static readonly ExportProfile[] All = [Neutral, Unreal, Unity];

    public static ExportProfile Find(string id) =>
        All.FirstOrDefault(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException("Unknown export profile \"" + id + "\". Use " + string.Join(", ", All.Select(p => p.Id)) + ".");

    static Dictionary<string, string> UnrealNames()
    {
        var names = new Dictionary<string, string>
        {
            ["root"] = "root", ["hips"] = "pelvis", ["spine"] = "spine_01", ["chest"] = "spine_02",
            ["upperChest"] = "spine_03", ["neck"] = "neck_01", ["head"] = "head"
        };
        foreach (var (side, s) in new[] { ("left", "_l"), ("right", "_r") })
        {
            names[side + "Eye"] = "eye" + s;
            names[side + "Shoulder"] = "clavicle" + s;
            names[side + "UpperArm"] = "upperarm" + s;
            names[side + "LowerArm"] = "lowerarm" + s;
            names[side + "Hand"] = "hand" + s;
            names[side + "UpperLeg"] = "thigh" + s;
            names[side + "LowerLeg"] = "calf" + s;
            names[side + "Foot"] = "foot" + s;
            names[side + "Toes"] = "ball" + s;
            foreach (string finger in Fingers)
                for (int i = 0; i < Segments.Length; i++)
                    names[side + finger + Segments[i]] = (finger == "Little" ? "pinky" : finger.ToLowerInvariant()) + "_0" + (i + 1) + s;
        }
        return names;
    }

    static Dictionary<string, string> UnityNames()
    {
        var names = new Dictionary<string, string>();
        void Add(string bone) => names[bone] = char.ToUpperInvariant(bone[0]) + bone[1..];
        foreach (string bone in new[] { "root", "hips", "spine", "chest", "upperChest", "neck", "head" }) Add(bone);
        foreach (string side in new[] { "left", "right" })
        {
            foreach (string part in new[] { "Eye", "Shoulder", "UpperArm", "LowerArm", "Hand", "UpperLeg", "LowerLeg", "Foot", "Toes" }) Add(side + part);
            foreach (string finger in Fingers)
                foreach (string segment in Segments) Add(side + finger + segment);
        }
        return names;
    }
}
