namespace Studio;

// Where one joint is in the outside file's own world: its turn and its place, with any scale on
// the joints above it already worked into the place. Units and axes are the file's own; the
// retargeting measures the skeleton to find out which way is up and how big it is.
public readonly record struct Placed(Quaternion Turn, V Place);

// One animation in the file. At gives every joint, in the same order as MotionFile.Joints,
// at a time from 0 to Seconds.
// Seconds is how long the body moves; At holds the last pose after that, for a face that goes on longer.
public sealed record MotionTake(string Name, float Seconds, Func<float, Placed[]> At)
{
    // What the file does with the face in this animation. Shapes that stay at rest are left out.
    public FaceTrack[] Face { get; init; } = [];
}

// An animation made in another program, before it is fitted to one of our characters.
// Parents always come before their children; Parent is -1 at the top.
public sealed class MotionFile
{
    public (string Name, int Parent)[] Joints = [];
    // The skeleton in its neutral pose, which is what the animation is measured against.
    public Placed[] Rest = [];
    // False when the file never says how the skeleton stands at ease, so Rest is only its best guess.
    public bool SureRest;
    // Other poses the file might have meant as neutral. The retargeting keeps whichever stands best.
    public List<Placed[]> OtherRests = [];
    public List<MotionTake> Takes = [];
    // Filled in when the file says itself which joint is which, as VRM files do:
    // our joint name to an index in Joints.
    public Dictionary<string, int>? Known;

    // A clip can be 2,400 frames, so anything far past this is a damaged file, not a performance.
    public const float LongestTake = 24 * 60 * 60;
    public const long LargestFile = 512L * 1024 * 1024;

    public static MotionFile Open(string path)
    {
        string kind = Path.GetExtension(path).ToLowerInvariant();
        if (kind is not (".bvh" or ".glb" or ".gltf" or ".vrm" or ".vrma" or ".fbx"))
            throw new InvalidOperationException("Animations can come from FBX, GLB, glTF, VRMA and BVH files.");
        if (!File.Exists(path)) throw new InvalidOperationException("Cannot find " + Path.GetFileName(path) + ".");
        if (new FileInfo(path).Length > LargestFile) throw new InvalidOperationException("This file is too big to be read as an animation.");
        MotionFile file;
        try
        {
            file = kind switch
            {
                ".bvh" => MotionBvh.Read(File.ReadAllText(path)),
                ".fbx" => MotionFbx.Read(File.ReadAllBytes(path)),
                _ => MotionGltf.Read(File.ReadAllBytes(path), Path.GetDirectoryName(Path.GetFullPath(path)))
            };
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException and not EndOfStreamException)
        {
            throw new InvalidOperationException(Path.GetFileName(path) + " cannot be opened. If another program is using it, close it there first.", e);
        }
        file.Check();
        return file;
    }
    internal void Check()
    {
        if (Joints.Length == 0) throw new InvalidDataException("There is no skeleton in this file.");
        if (Joints.Length > 4096) throw new InvalidDataException("This file has too many joints.");
        if (Rest.Length != Joints.Length || OtherRests.Any(r => r.Length != Joints.Length) || Joints.Where((j, i) => j.Parent < -1 || j.Parent >= i).Any())
            throw new InvalidDataException("The skeleton in this file is damaged.");
        if (Takes.Count == 0) throw new InvalidDataException("There is no animation in this file, only a skeleton.");
        // Two animations can share a name, and then there has to be a way to ask for the second.
        var names = new HashSet<string>();
        for (int i = 0; i < Takes.Count; i++)
        {
            string name = Takes[i].Name;
            for (int n = 2; !names.Add(name); n++) name = $"{Takes[i].Name} ({n})";
            if (name != Takes[i].Name) Takes[i] = Takes[i] with { Name = name };
        }
        if (Takes.Any(t => !(t.Seconds >= 0 && t.Seconds <= LongestTake))) throw new InvalidDataException("An animation in this file has an impossible length.");
    }
}
