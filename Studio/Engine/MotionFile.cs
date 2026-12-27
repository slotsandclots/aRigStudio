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
    // Some of the face movement could not be read, and is missing from Face.
    public bool FaceDamaged { get; init; }
    // Face came, at least in part, from an animation that only moves the face.
    public bool FaceLaid { get; init; }
}
// An animation that only moves the face, counted from its own first key. Some programs keep the face
// apart from the body like this, so it can be laid over an animation that moves one.
public sealed record FaceTake(string Name, FaceTrack[] Face, bool Damaged = false);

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
    public List<FaceTake> FaceTakes = [];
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
        static string[] Apart(IEnumerable<string> names)
        {
            var used = new HashSet<string>();
            return [.. names.Select(first => { string name = first; for (int n = 2; !used.Add(name); n++) name = $"{first} ({n})"; return name; })];
        }
        Takes = [.. Takes.Zip(Apart(Takes.Select(t => t.Name)), (t, name) => t with { Name = name })];
        FaceTakes = [.. FaceTakes.Zip(Apart(FaceTakes.Select(t => t.Name)), (t, name) => t with { Name = name })];
        if (Takes.Any(t => !(t.Seconds >= 0 && t.Seconds <= LongestTake))) throw new InvalidDataException("An animation in this file has an impossible length.");
    }

    // Blender writes "Armature|KeyAction", and people type the part that says something.
    FaceTake? FindFace(string name) => FaceTakes.Find(t => t.Name == name) ?? FaceTakes.Find(t => Session.Same(t.Name, name) || Session.Same(t.Name[(t.Name.LastIndexOf('|') + 1)..], name));
    // Why an animation cannot be asked for by this name, when it is there but moves no body.
    public string? OnlyMovesFace(string name) =>
        Takes.Exists(t => Session.Same(t.Name, name) || Session.Same(t.Name[(t.Name.LastIndexOf('|') + 1)..], name)) || FindFace(name) is not { } face ? null
            : $"\"{face.Name}\" only moves the face, so it cannot come in by itself. Choose an animation that moves the body and lay it over that: take {Takes[0].Name} face \"{face.Name}\"";
    // The same file with a face-only animation laid over every body, starting together with it.
    public MotionFile WithFace(string name)
    {
        if (FindFace(name) is not { } face)
            throw new InvalidOperationException(FaceTakes.Count == 0 ? "This file has no animation that only moves the face. The face of an animation that moves the body too comes in with it."
                : $"There is no face-only animation called \"{name}\" in this file. It has: {string.Join(", ", FaceTakes.Select(t => t.Name).Take(80))}.");
        // Where both move the same shape, the one that was asked for counts.
        var moved = face.Face.Where(t => t.Moves).Select(t => t.Name).ToHashSet();
        var both = (MotionFile)MemberwiseClone();
        both.Takes = [.. Takes.Select(t => t with { Face = [.. face.Face, .. t.Face.Where(f => !moved.Contains(f.Name))], FaceDamaged = t.FaceDamaged || face.Damaged, FaceLaid = true })];
        return both;
    }
}
