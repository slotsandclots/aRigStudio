namespace Studio;

public sealed partial class Prop
{
    // A stand-in that lives next to another project's objects. It shares this object's points and
    // only answers to other names, so that two copies of one project do not get mixed up.
    internal Prop Twin(Func<string, string> rename)
    {
        var twin = (Prop)MemberwiseClone();
        twin.Id = rename(Id); twin.Parent = ""; twin.Group = null;
        if (Skin is { } skin) twin.Skin = new() { Names = [.. skin.Names.Select(rename)], Inverse = skin.Inverse, Weights = skin.Weights };
        return twin;
    }
}

// Another saved project, opened next to the current one so that two characters can be seen and
// posed together. It is only looked at: nothing here edits it, saves it or puts it in an export.
public sealed class Partner
{
    public Scene Scene { get; }
    public Rig Rig { get; }
    // The file as it was asked for, for messages.
    public string File { get; }
    public string Clip => Scene.Clip;
    public int Frame { get; private set; } = -1;
    // Whether the skin and objects are at that frame too, or only the joints.
    bool dressed;
    readonly string[] tracks;

    Partner(Scene scene, Rig rig, string file)
    {
        (Scene, Rig, File) = (scene, rig, file);
        tracks = scene.Tracks();
    }
    // "current" is the name of the clip being edited: two projects made for one fight usually give
    // their halves of it the same name.
    public static Partner Open(string path, string? clip = null, string? current = null)
    {
        string file = Path.GetFileName(path);
        if (!System.IO.File.Exists(path)) throw new InvalidOperationException($"There is no project called \"{file}\" in that folder. Save the other character first, then use its file name.");
        Scene scene; Rig rig;
        try
        {
            scene = Scene.Read(System.IO.File.ReadAllText(path));
            rig = scene.BuildRig(Path.GetDirectoryName(Path.GetFullPath(path)));
        }
        catch (Exception e) when (e is JsonException or InvalidDataException)
        {
            throw new InvalidOperationException($"\"{file}\" could not be opened as a saved project. {(e is JsonException ? "Use a file made with save." : e.Message)}");
        }
        // A pose saved before it was recorded shows as it is. Only this copy in memory changes.
        scene.Pending = false; scene.BeforePose = null;
        if ((clip ?? (current == null ? null : scene.FindClip(current))) is { } wanted) scene.UseClip(wanted);
        return new(scene, rig, file);
    }
    // Puts the whole character at a frame, ready to draw. Past its end it holds its last frame.
    public void At(int frame)
    {
        frame = Math.Clamp(frame, 0, Scene.End);
        if (frame == Frame && dressed) return;
        Go(frame); Rig.Update(Scene);
        dressed = true;
    }
    // Only the joints and object places, which is much faster than moving the skin as well.
    public void Stand(int frame)
    {
        frame = Math.Clamp(frame, 0, Scene.End);
        if (frame == Frame) return;
        Go(frame); Rig.Stand(Scene);
        dressed = false;
    }
    void Go(int frame) { Scene.Seek(frame, tracks); Frame = frame; }

    static string Rename(string name) => "partner/" + name;
    // The stand-ins are kept, because each one remembers its own hair and face picture.
    readonly Dictionary<Prop, Prop> twins = [];
    internal IEnumerable<(Prop Real, Prop Twin)> Twins() => Scene.Shown().Select(p =>
        (p, twins.TryGetValue(p, out var twin) ? twin : twins[p] = p.Twin(Rename)));
    internal IEnumerable<KeyValuePair<string, M>> Places() => Rig.World.Select(w => new KeyValuePair<string, M>(Rename(w.Key), w.Value));
}

internal static class Stage
{
    // One scene and rig holding both characters, for drawing and measuring only. They point at the
    // real surfaces and objects, so they are only good until either character moves, and Update
    // must never run on them. The current rig has to be up to date; the partner is brought to the same frame.
    internal static (Scene, Rig) Together(Scene scene, Rig rig, Partner? partner)
    {
        if (partner == null) return (scene, rig);
        partner.At(scene.Playhead);
        var mine = scene.Shown();
        var theirs = partner.Twins().ToArray();
        // With everything hidden the originals explain that better than an empty stage would.
        if (rig.Parts.Count + partner.Rig.Parts.Count + mine.Count + theirs.Length == 0) return (scene, rig);
        bool portrait = scene.Model == "Empty" && mine.Any(p => p.Portrait != null);
        var both = new Scene
        {
            // The face close-up looks for a portrait figure in an "Empty" scene. When the current
            // character is not one, it must not find the partner instead.
            Model = portrait ? "Empty" : Scene.Starters[0],
            Render = scene.Render, Playhead = scene.Playhead, End = scene.End,
            Props = [.. mine, .. theirs.Select(t => t.Twin)],
            Colors = new(scene.Colors)
        };
        var stage = new Rig("Empty")
        {
            Parts = [.. rig.Parts, .. partner.Rig.Parts], Base = rig.Base, Bones = rig.Bones,
            World = new(rig.World), Posed = new(rig.Posed)
        };
        foreach (var (name, place) in partner.Places()) stage.World[name] = place;
        foreach (var (real, twin) in theirs)
        {
            stage.Posed[twin.Id] = partner.Rig.Posed[real.Id];
            if (partner.Scene.Colors.TryGetValue(real.Id, out var colour)) both.Colors[twin.Id] = colour;
        }
        // Without a head or a portrait the close-up goes by the top of everything shown, which could be
        // the partner's. Naming a spot near the top of the current objects keeps it on them.
        if (!portrait && !stage.World.ContainsKey("head") && Points(scene, rig).ToArray() is { Length: > 0 } own)
        {
            V low = own.Aggregate(V.Min), high = own.Aggregate(V.Max);
            stage.World["head"] = M.CreateTranslation((low.X + high.X) / 2, high.Y - .2f, (low.Z + high.Z) / 2);
        }
        return (both, stage);
    }

    // Everything drawn, with the made hair of portrait figures.
    internal static IEnumerable<V> Points(Scene scene, Rig rig)
    {
        var points = rig.Parts.SelectMany(p => p.World).Concat(rig.Posed.Values.SelectMany(v => v));
        foreach (var p in scene.Shown())
        {
            if (p.BuildHair() is not { } hair) continue;
            var place = p.HairTransform(rig);
            points = points.Concat(hair.Mesh.Points.Select(v => V.Transform(v, place)));
        }
        return points;
    }

    // One camera for a whole film. A camera fitted to each frame would swim and zoom with every
    // move, so this measures a spread of frames first and fits all of them at once.
    internal const int MeasuredFrames = 32, MeasuredPoints = 4000;
    internal static Painter Camera(Scene scene, Rig rig, Partner? partner, IReadOnlyList<int> frames, float spin, float tilt, int w, int h)
    {
        var camera = Painter.Camera(spin, tilt);
        var tracks = scene.Tracks();
        // Joints are quick to place, so look at every frame for the ones that reach furthest each
        // way. That catches a fast kick that falls between the evenly spread frames.
        var far = new float[6]; var reach = new int[6];
        Array.Fill(far, float.MinValue); Array.Fill(reach, frames[0]);
        foreach (int f in frames)
        {
            scene.Seek(f, tracks); rig.Stand(scene); partner?.Stand(f);
            foreach (var place in partner == null ? rig.World.Values : rig.World.Values.Concat(partner.Rig.World.Values))
            {
                var v = V.TransformNormal(place.Translation, camera);
                for (int i = 0; i < 6; i++)
                    if ((i < 3 ? v[i] : -v[i - 3]) is var d && d > far[i]) (far[i], reach[i]) = (d, f);
            }
        }
        int spread = Math.Min(MeasuredFrames, frames.Count);
        var measured = Enumerable.Range(0, spread).Select(i => frames[spread == 1 ? 0 : (int)((long)i * (frames.Count - 1) / (spread - 1))]).Concat(reach).ToHashSet();
        var seen = new List<V>();
        foreach (int f in measured.Order())
        {
            scene.Seek(f, tracks); rig.Update(scene);
            var (both, stage) = Together(scene, rig, partner);
            var points = Points(both, stage).Select(v => V.TransformNormal(v, camera)).ToArray();
            if (points.Length == 0) continue;
            int step = points.Length / MeasuredPoints + 1;
            for (int i = 0; i < points.Length; i += step) seen.Add(points[i]);
            // The outermost points decide the framing, so those are never skipped.
            V least = points.Aggregate(V.Min), most = points.Aggregate(V.Max);
            seen.AddRange(points.Where(p => p.X == least.X || p.X == most.X || p.Y == least.Y || p.Y == most.Y || p.Z == most.Z));
        }
        if (seen.Count == 0)
            throw new InvalidOperationException(scene.Props.Count > 0 ? "Everything in this scene is hidden. Show an object first." : "There is nothing to film yet. Start a character or add a mesh first.");
        V low = seen.Aggregate(V.Min), high = seen.Aggregate(V.Max);
        // Leave the floor some room when it shows a shadow or reflection.
        if (scene.Render is { } r && (r.FloorReflection || r.CastShadow)) low.Y -= (high.Y - low.Y) * .12f;
        V centre = (low + high) / 2;
        float halfWidth = w * .455f, halfHeight = h * .455f;
        // Points closer to a perspective camera need extra room on the screen.
        float near = scene.Render is { Camera: CameraMode.Perspective } lens ? 2 * MathF.Tan(Math.Clamp(lens.Fov, 6, 95) * MathF.PI / 360) / h : 0;
        float metresPerPixel = Math.Max((high.Y - low.Y) / 2 / halfHeight, seen.Max(p =>
        {
            var d = p - centre;
            return Math.Max(Math.Abs(d.X) / halfWidth, Math.Abs(d.Y) / halfHeight) + d.Z * near;
        }));
        return new()
        {
            Spin = spin, Tilt = tilt, Grid = false, Center = V.TransformNormal(centre, M.Transpose(camera)),
            Zoom = 1 / Math.Max(1e-5f, metresPerPixel) / Painter.UnitFor(w, h, 1)
        };
    }
}
