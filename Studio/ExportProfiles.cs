namespace Studio;

// An export profile decides what the bones are called in the exported file, so the skeleton
// uses the naming each game engine expects. The mesh, weights and animation are the same in
// every profile. glTF already fixes the units (metres), the up axis (Y) and the facing (+Z),
// and each engine's glTF importer converts those to its own, so profiles only rename bones.
// Importers do not turn the bones' own axes, and our rest pose is a T-pose, so an engine's
// stock animations still have to be retargeted; the names let its tools recognise the bones.
// Label completes the sentence "Export for ...".
// MergeMaterials gathers a built-in character's many materials into a handful (MaterialMerge.cs).
// OneMesh puts the face in the same mesh as the body, because Unreal imports each as its own asset.
public sealed record ExportProfile(string Id, string Label, IReadOnlyDictionary<string, string> Bones, bool MergeMaterials = false, bool OneMesh = false)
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
    public static readonly ExportProfile Neutral = new("neutral", "Blender and other tools", new Dictionary<string, string>());

    // The Unreal Engine mannequin's naming (root, pelvis, spine_01, upperarm_l...), which
    // Unreal's Retarget Animations tool recognises without a hand-made mapping.
    public static readonly ExportProfile Unreal = new("unreal", "Unreal Engine", UnrealNames(), true, true);

    // Unity's HumanBodyBones names (Hips, LeftUpperArm, LeftIndexProximal...), so a Humanoid
    // Avatar can be built by name. Unity's glTF importer does not create one by itself.
    public static readonly ExportProfile Unity = new("unity", "Unity", UnityNames(), true);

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
