using System.Text.Json.Serialization;

namespace Studio;

// Changes to drawn hair, shared by the panel and the no-mouse mode. Nothing here knows about the mouse:
// a pen position arrives as a line of sight into the scene.
public static class HairEdit
{
    public const string NeedsRecipe = "Drawn hair needs a recipe character. Start with one, such as Celeste or Male base, and draw on that.";
    public static bool Available(Scene scene, Rig rig) => scene.Design != null && rig.HairBody != null;
    internal static BodyMetrics Body(Rig rig) => rig.HairBody ?? throw new InvalidOperationException(NeedsRecipe);

    // Makes a change as one step: a problem is found before anything is touched, and remember runs just
    // before the project changes. Returns the rig to use from here on.
    public static Rig Change(Scene scene, Rig rig, Action<DrawnHair> edit, Action? remember = null)
    {
        if (!Available(scene, rig)) throw new InvalidOperationException(NeedsRecipe);
        var next = Copy(scene.Design!.DrawnHair) ?? new DrawnHair { Scalp = Bald(scene.Design) };
        edit(next);
        // A leftover scalp layer alone still counts: it was asked for.
        return Set(scene, rig, next, remember);
    }
    internal static bool Bald(CharacterRecipe design) => (design.Hair?.Style ?? "").Equals("none", StringComparison.OrdinalIgnoreCase);

    public static Rig Set(Scene scene, Rig rig, DrawnHair? next, Action? remember = null)
    {
        next?.Check();
        if (next is { Empty: true }) next = null;
        var now = scene.Design!.DrawnHair;
        var bones = Places(rig); var carry = CarryPaint(scene, next);
        bool full = (now?.HideFringe ?? false) != (next?.HideFringe ?? false) || (now?.HideSides ?? false) != (next?.HideSides ?? false) || (now?.HideBack ?? false) != (next?.HideBack ?? false);
        if (full)
        {
            var design = LegShape.Copy(scene.Design, null, null);
            design.DrawnHair = next;
            var built = CharacterBuilder.Build(design);
            remember?.Invoke();
            scene.Design = design;
            rig = built;
        }
        else
        {
            remember?.Invoke();
            scene.Design.DrawnHair = next;
            DrawnHairBuilder.Rebuild(rig, scene.Design);
        }
        Tidy(scene, rig, bones); carry?.Invoke();
        rig.Update(scene);
        return rig;
    }

    // While something is dragged: the design was changed in place, so show it. Drawing and dragging only
    // need this; Finish then brings the rest of the project in line.
    public static void Live(Scene scene, Rig rig)
    {
        DrawnHairBuilder.Rebuild(rig, scene.Design!);
        rig.UpdateDrawnHair(scene);
    }
    // Every bone with its place at rest.
    internal static Dictionary<string, V> Places(Rig rig) => rig.Base.ToDictionary(b => b.Name, b => rig.Rest[b.Name]);
    // Before is the bones there were when the drag began.
    internal static void Finish(Scene scene, Rig rig, Dictionary<string, V> before)
    {
        DrawnHairBuilder.Rebuild(rig, scene.Design!);
        Tidy(scene, rig, before);
        rig.Update(scene);
    }

    // Undo between two designs that differ in drawn hair alone does not need the whole character again.
    internal static Rig? Refit(Rig rig, Scene now, Scene then)
    {
        if (rig.HairBody == null || now.Design is not { } a || then.Design is not { } b || now.Model != then.Model || now.Recipe != then.Recipe) return null;
        if ((a.DrawnHair?.HideFringe ?? false) != (b.DrawnHair?.HideFringe ?? false) || (a.DrawnHair?.HideSides ?? false) != (b.DrawnHair?.HideSides ?? false) ||
            (a.DrawnHair?.HideBack ?? false) != (b.DrawnHair?.HideBack ?? false)) return null;
        static string Rest(CharacterRecipe d)
        {
            var hair = d.DrawnHair;
            d.DrawnHair = null;
            try { return JsonSerializer.Serialize(d); } finally { d.DrawnHair = hair; }
        }
        if (Rest(a) != Rest(b)) return null;
        DrawnHairBuilder.Rebuild(rig, b);
        return rig;
    }

    // A group in another colour is on another surface. What was painted on the old one comes along.
    // Looks at the limits first and returns the step to take once the project has been remembered.
    static Action? CarryPaint(Scene scene, DrawnHair? next)
    {
        if (scene.Painted == null) return null;
        var before = DrawnHairBuilder.Surfaces(scene.Design!, scene.Design!.DrawnHair); var now = DrawnHairBuilder.Surfaces(scene.Design, next);
        var renamed = new List<(SurfacePaint, string)>(); var copied = new List<(SurfacePaint Paint, string To)>();
        var taken = scene.Painted.Select(p => p.Surface).ToHashSet();
        foreach (var paint in scene.Painted)
        {
            bool stays = now.ContainsValue(paint.Surface);
            foreach (string to in now.Where(g => before.GetValueOrDefault(g.Key) == paint.Surface).Select(g => g.Value).Distinct())
            {
                if (to == paint.Surface || !taken.Add(to)) continue;
                if (stays) copied.Add((paint, to)); else { renamed.Add((paint, to)); stays = true; }
            }
        }
        if (copied.Count > 0)
        {
            long size = scene.PaintSize() + copied.Sum(c => c.Paint.Layers.Sum(l => (long)(l.Png?.Length ?? 0)));
            long pixels = scene.PaintPixels() + copied.Sum(c => (long)c.Paint.W * c.Paint.H * c.Paint.Layers.Count(l => l.Holds));
            if (size > Scene.MostPaint || pixels > Scene.MostPixels || scene.Painted.Count + copied.Count > SurfacePaint.Most)
                throw new InvalidOperationException("Hair of another colour gets its own copy of the paint, and this project has no room for that. Merge or delete some painted layers on the hair first, or lower its detail.");
        }
        return renamed.Count + copied.Count == 0 ? null : () =>
        {
            foreach (var (paint, to) in copied) { var copy = paint.Copy(); copy.Surface = to; scene.Painted.Add(copy); }
            foreach (var (paint, to) in renamed) paint.Surface = to;
        };
    }

    // After the character was built again in another shape, which can change how many joints the hair has.
    internal static void Settle(Scene scene, Rig rig, Dictionary<string, V> before)
    {
        if (scene.Design?.DrawnHair != null) Tidy(scene, rig, before);
    }

    // The project names chains and bones of its own accord. Those have to match the ones there are.
    static void Tidy(Scene scene, Rig rig, Dictionary<string, V> before)
    {
        var bones = Places(rig);
        if (scene.Springs != null)
        {
            var known = rig.Springs.Select(c => c.Name).ToHashSet();
            var own = scene.Joints.Select(j => j.Name).ToHashSet();
            scene.Springs = [.. rig.Springs, .. scene.Springs.Where(c => !known.Contains(c.Name) && !DrawnHairBuilder.OwnsChain(c) && c.Bones.All(b => bones.ContainsKey(b) || own.Contains(b)))];
        }
        var gone = before.Keys.Where(b => !bones.ContainsKey(b)).ToHashSet();
        if (gone.Count == 0) return;
        bool Lost(string key) => key.Length > 2 && key[1] == '/' && key.IndexOf('/', 2) is > 2 and var end && gone.Contains(key[2..end]);
        foreach (var pose in scene.AllPoses())
            foreach (string key in pose.Keys.Where(Lost).ToArray()) pose.Remove(key);
        if (scene.PhysicsOwned is { } owned && owned.RemoveWhere(gone.Contains) > 0 && owned.Count == 0) scene.PhysicsOwned = null;
        Rehang(scene, bones, before, gone);
    }

    // Objects, joints and bound meshes that followed a strand which is gone hold on to the head instead,
    // where they were with the character at rest. Left as they are, the project could not be opened again.
    static void Rehang(Scene scene, Dictionary<string, V> bones, Dictionary<string, V> before, HashSet<string> gone)
    {
        V head = bones["head"];
        for (int i = 0; i < scene.Joints.Count; i++)
            if (gone.Contains(scene.Joints[i].Parent))
                scene.Joints[i] = scene.Joints[i] with { Parent = "head", Offset = scene.Joints[i].Offset + before[scene.Joints[i].Parent] - head };
        foreach (var p in scene.Props)
        {
            if (gone.Contains(p.Parent))
            {
                V shift = before[p.Parent] - head;
                p.Parent = "head";
                foreach (var pose in scene.AllPoses())
                    for (int i = 0; i < 3; i++)
                    {
                        string key = $"t/{p.Id}/{"xyz"[i]}";
                        // A pose without the key takes the place set outside the keys.
                        if (pose == scene.Values || pose.ContainsKey(key)) pose[key] = pose.GetValueOrDefault(key) + shift[i];
                    }
            }
            if (p.Skin is not { } skin || !skin.Names.Any(gone.Contains)) continue;
            int at = Array.IndexOf(skin.Names, "head");
            if (at < 0)
            {
                at = skin.Names.Length;
                skin.Names = [.. skin.Names, "head"];
                skin.Inverse = [.. skin.Inverse, M.CreateTranslation(-head)];
            }
            var lost = skin.Names.Select(gone.Contains).ToArray();
            for (int i = 0; i < skin.Weights.Count; i++)
            {
                if (!skin.Weights[i].Shares().Any(s => s.Weight > 0 && lost[s.Joint])) continue;
                var mix = new Dictionary<int, float>();
                foreach (var (joint, share) in skin.Weights[i].ToMix())
                {
                    int to = lost[joint] ? at : joint;
                    mix[to] = mix.GetValueOrDefault(to) + share;
                }
                skin.Weights[i] = Influence.From(mix);
            }
            foreach (string name in skin.Names.Where(gone.Contains).ToArray()) skin.Forget(name);
        }
    }

    // Straightens the swing of one group in the current pose, so that hair is drawn and dragged where it is seen.
    public static bool Rest(Scene scene, int group)
    {
        bool any = false;
        string start = $"r/hair_drawn_{group}_";
        foreach (string key in scene.Values.Keys.Where(k => k.StartsWith(start, StringComparison.Ordinal)).ToArray()) any |= scene.Values.Remove(key, out float turn) && turn != 0;
        return any;
    }

    public static DrawnHair? Copy(DrawnHair? hair) => hair == null ? null : JsonSerializer.Deserialize<DrawnHair>(JsonSerializer.Serialize(hair));
    public static HairGroup Copy(HairGroup group) => JsonSerializer.Deserialize<HairGroup>(JsonSerializer.Serialize(group))!;

    // ---- Groups ----
    public static HairGroup Add(DrawnHair hair, HairGroup group)
    {
        group.Id = hair.Groups.Count == 0 ? 1 : hair.Groups.Max(g => g.Id) + 1;
        group.Name = Unique(hair, group.Name);
        hair.Groups.Add(group);
        return group;
    }
    static string Unique(DrawnHair hair, string name)
    {
        name = name.Trim();
        if (name.Length > 52) name = name[..52].Trim();
        bool Taken(string n) => hair.Groups.Any(g => Session.Same(g.Name, n));
        if (!Taken(name)) return name;
        string stem = name.TrimEnd("0123456789".ToCharArray()).TrimEnd();
        if (stem == "") stem = name;
        int i = 2;
        while (Taken($"{stem} {i}")) i++;
        return $"{stem} {i}";
    }
    public static void Rename(DrawnHair hair, HairGroup group, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new InvalidOperationException("Give the hair group a name.");
        if (hair.Groups.Any(g => g != group && Session.Same(g.Name, name))) throw new InvalidOperationException($"There already is a hair group called \"{name.Trim()}\".");
        group.Name = name.Trim();
    }
    public static HairGroup Duplicate(DrawnHair hair, HairGroup group) => Add(hair, Copy(group));
    public static void Flip(HairGroup group)
    {
        for (int i = 0; i < group.Strands.Count; i++) group.Strands[i] = group.Strands[i].Flipped();
        group.Shape.Twist = -group.Shape.Twist;
        if (group.Guide.Dots is { } dots)
            for (int r = 0; r < HairGuide.Rows; r++)
                for (int c = 1; c < HairGuide.Columns / 2; c++)
                    (dots[r * HairGuide.Columns + c], dots[(r + 1) * HairGuide.Columns - c]) = (dots[(r + 1) * HairGuide.Columns - c], dots[r * HairGuide.Columns + c]);
        // Made strands turn round by their settings. The chance in them is not mirrored, so tips can differ.
        if (group.Fill is { } f) { f.Center = -f.Center; f.Flow = -f.Flow; f.Part = -f.Part; }
    }
    // Turns made strands into drawn ones that look the same.
    public static void Convert(HairGroup group, BodyMetrics m)
    {
        if (group.Fill == null) throw new InvalidOperationException($"\"{group.Name}\" already holds separate strands.");
        group.Strands = group.Fill.Make(group.Guide, m);
        group.Fill = null;
    }

    // ---- Strands ----
    public static HairStrand Sideways(HairStrand strand, float angle)
    {
        var other = strand.Copy();
        var turn = Quaternion.CreateFromAxisAngle(V.UnitY, angle);
        for (int i = 0; i < other.Count; i++) other.Put(i, V.Transform(strand.Get(i), turn));
        return other;
    }
    public static void Smooth(HairStrand strand, float amount = .5f, int passes = 3)
    {
        for (int pass = 0; pass < passes; pass++)
        {
            var was = strand.Copy();
            for (int i = 1; i < strand.Count - 1; i++) strand.Put(i, V.Lerp(was.Get(i), (was.Get(i - 1) + was.Get(i + 1)) / 2, amount));
        }
    }
    // Adds a point half way to the next one, on the curve, so the strand keeps its shape.
    public static int AddPoint(HairStrand strand, int after)
    {
        if (strand.Count >= DrawnHair.MostPoints) throw new InvalidOperationException($"A strand has at most {DrawnHair.MostPoints} points.");
        after = Math.Clamp(after, 0, strand.Count - 2);
        var line = Enumerable.Range(0, strand.Count).Select(strand.Get).ToArray();
        V middle = HairGenerator.SampleCatmullRom(line, (line.Length - 1) * 2)[after * 2 + 1];
        var points = line.ToList(); points.Insert(after + 1, middle);
        if (strand.Widths != null)
        {
            var w = strand.Widths.ToList(); w.Insert(after + 1, (w[after] + w[after + 1]) / 2);
            strand.Widths = [.. w];
        }
        strand.Points = new float[points.Count * 3];
        for (int i = 0; i < points.Count; i++) strand.Put(i, points[i]);
        return after + 1;
    }
    public static void RemovePoint(HairStrand strand, int index)
    {
        if (strand.Count <= 2) throw new InvalidOperationException("A strand needs at least two points.");
        strand.Points = [.. strand.Points.Where((_, i) => i / 3 != index)];
        if (strand.Widths != null) strand.Widths = [.. strand.Widths.Where((_, i) => i != index)];
    }

    // Moves a point in head units and takes its neighbours along, less the further they are down the strand.
    public static void Move(HairStrand strand, HairStrand before, int index, V by, float reach)
    {
        var along = new float[before.Count];
        for (int i = 1; i < along.Length; i++) along[i] = along[i - 1] + V.Distance(before.Get(i), before.Get(i - 1));
        for (int i = 0; i < before.Count; i++)
        {
            float d = MathF.Abs(along[i] - along[index]);
            float share = i == index ? 1 : reach <= 0 ? 0 : HairGenerator.Smooth(1 - d / reach);
            strand.Put(i, before.Get(i) + by * share);
        }
    }

    // ---- Files: a group, or a whole hairstyle, to put on another character ----
    sealed class HairFile
    {
        [JsonPropertyName("aRigHair")] public int Version { get; set; }
        public DrawnHair? Hair { get; set; }
    }
    public static string Write(DrawnHair hair) => JsonSerializer.Serialize(new HairFile { Version = 1, Hair = hair });
    public static DrawnHair Read(string json)
    {
        if (json.Length > 20_000_000) throw DrawnHair.Bad("This hair file is too large.");
        HairFile? file;
        try { file = JsonSerializer.Deserialize<HairFile>(json); }
        catch (JsonException) { throw DrawnHair.Bad("This is not a hair file."); }
        if (file is not { Version: > 0, Hair: { } hair }) throw DrawnHair.Bad("This is not a hair file.");
        if (file.Version > 1) throw DrawnHair.Bad("This hair file was made by a newer aRigStudio.");
        hair.Check();
        if (hair.Groups.Count == 0) throw DrawnHair.Bad("This hair file is empty.");
        return hair;
    }
    // One group travels without the choices about the rest of the hairstyle.
    public static string Write(HairGroup group) => Write(new DrawnHair { Groups = [group] });
    public static void Load(DrawnHair into, DrawnHair from, bool replace)
    {
        if (replace)
        {
            into.Groups.Clear();
            into.HideFringe = from.HideFringe; into.HideSides = from.HideSides; into.HideBack = from.HideBack;
        }
        else
        {
            // A whole hairstyle brings its choice of what it replaces, or two fringes would show at once.
            into.HideFringe |= from.HideFringe; into.HideSides |= from.HideSides; into.HideBack |= from.HideBack;
        }
        into.Scalp |= from.Scalp;
        foreach (var group in from.Groups) Add(into, Copy(group));
    }

    // ---- Starting points: whole hairstyles made of groups that can each be changed ----
    public static readonly string[] Styles = ["bob", "long", "twintails", "short"];
    public static void Start(DrawnHair hair, string style)
    {
        HairGroup Group(string name, HairFill fill, StrandShape shape, HairGuide? guide = null, HairBounce? bounce = null, bool mirror = false) =>
            Add(hair, new HairGroup { Name = name, Fill = fill, Shape = shape, Guide = guide ?? new(), Bounce = bounce ?? new(), Mirror = mirror });
        switch (style.ToLowerInvariant())
        {
            case "bob":
                Group("Back", new() { Center = 180, Spread = 220, Count = 17, Layers = 2, Hairline = .03f, Length = .27f, Level = .75f, Vary = .1f, Arch = -.35f, Clump = .25f },
                    new() { Width = .062f, Thickness = .018f, Root = .3f, Tip = .12f, Widest = .55f }, new() { Lift = .016f });
                Group("Sides", new() { Center = 64, Spread = 40, Count = 4, Hairline = .1f, Length = .255f, Vary = .08f, Arch = -.4f, Flow = -5 },
                    new() { Width = .046f, Thickness = .015f, Root = .3f, Widest = .55f }, new() { Lift = .021f }, mirror: true);
                break;
            case "long":
                Group("Back", new() { Center = 180, Spread = 198, Count = 17, Layers = 2, Hairline = .03f, Length = .78f, Vary = .14f, Clump = .3f, ClumpSize = 2 },
                    new() { Width = .066f, Thickness = .02f, Root = .28f, Widest = .45f, Wave = .006f, Turns = 1.5f }, new() { Lift = .016f, Drop = 5.6f, Flare = .1f }, new() { Joints = 5 });
                Group("Sides", new() { Center = 62, Spread = 34, Count = 4, Hairline = .1f, Length = .42f, Vary = .25f, Flow = -4 },
                    new() { Width = .038f, Thickness = .014f, Root = .3f, Widest = .5f, Wave = .004f }, new() { Lift = .021f, Drop = 3 }, new() { Joints = 4 }, mirror: true);
                break;
            case "short":
                Group("Back", new() { Center = 180, Spread = 230, Count = 15, Layers = 3, Hairline = .03f, Length = .26f, Vary = .2f, Arch = .1f, Random = .6f, Clump = .5f, ClumpSize = 2 },
                    new() { Width = .052f, Thickness = .018f, Root = .35f, Widest = .4f }, new() { Lift = .012f, Flare = -.25f }, new() { Joints = 2, Stiffness = .6f });
                Group("Sides", new() { Center = 68, Spread = 44, Count = 5, Hairline = .15f, Length = .2f, Vary = .2f, Random = .5f },
                    new() { Width = .036f, Thickness = .013f, Root = .35f, Widest = .45f }, new() { Lift = .018f }, new() { Joints = 2, Stiffness = .6f }, mirror: true);
                break;
            case "twintails":
                // Combed back: strands from the parting and the hairline that lie on the head up to the tie.
                var combed = Add(hair, new HairGroup { Name = "Combed", Mirror = true, Bounce = new() { Joints = 0 }, Shape = new() { Width = .046f, Thickness = .013f, Root = .75f, Tip = .3f, Widest = .25f } });
                V tie = V.Normalize(new V(1, .52f, -.12f));
                for (int i = 0; i < 19; i++)
                {
                    float a = i < 10 ? float.Lerp(58, -118, i / 9f) * MathF.PI / 180 : float.Lerp(168, 52, (i - 10) / 8f) * MathF.PI / 180;
                    float low = i < 10 ? 0 : float.Lerp(-.62f, .5f, (i - 10) / 8f);
                    V from = i < 10 ? new V(.03f, MathF.Cos(a), MathF.Sin(a)) : V.Normalize(new V(MathF.Sin(a), low, MathF.Cos(a)));
                    var strand = new HairStrand { Points = new float[21] };
                    for (int k = 0; k < 7; k++)
                    {
                        float s = k / 6f;
                        strand.Put(k, V.Normalize(V.Lerp(from, tie, s)) * (1.14f + .02f * (i % 3) + .05f * MathF.Sin(s * MathF.PI)));
                    }
                    combed.Strands.Add(strand);
                }
                var tail = Add(hair, new HairGroup
                {
                    Name = "Tails", Mirror = true, Bounce = new() { Joints = 5, Together = true, Held = .08f, Stiffness = .45f },
                    Shape = new() { Width = .05f, Thickness = .024f, Section = "round", Root = .35f, Widest = .45f }
                });
                for (int i = 0; i < 9; i++)
                {
                    float a = i == 0 ? 0 : i * MathF.Tau / 8, r = i == 0 ? 0 : 1, c = MathF.Cos(a) * r, s = MathF.Sin(a) * r, longer = 1 + .1f * MathF.Sin(i * 2.4f);
                    var strand = new HairStrand { Points = new float[21] };
                    V[] way = [new(1.02f, .5f, -.12f), new(1.32f, .62f, -.14f), new(1.62f, .3f, -.18f), new(1.78f, -.6f, -.22f), new(1.76f, -1.7f, -.24f), new(1.72f, -2.8f, -.2f), new(1.86f, -3.7f, -.12f)];
                    float[] wide = [.05f, .16f, .26f, .36f, .38f, .28f, .12f];
                    for (int k = 0; k < 7; k++) strand.Put(k, way[k] with { Y = way[k].Y * (way[k].Y < 0 ? longer : 1) } + new V(c * wide[k], k < 3 ? s * wide[k] * .5f : 0, s * wide[k]));
                    // The one in the middle is thick, so that nothing shows through between the others.
                    if (i == 0) { strand.Shape = tail.Shape.Copy(); strand.Shape.Width = .085f; strand.Shape.Thickness = .06f; }
                    tail.Strands.Add(strand);
                }
                Group("Sides", new() { Center = 70, Spread = 18, Count = 2, Hairline = .15f, Length = .25f, Vary = .2f, Flow = -6 },
                    new() { Width = .03f, Thickness = .012f, Root = .3f, Widest = .45f }, new() { Lift = .024f }, mirror: true);
                break;
            default: throw new InvalidOperationException($"Start from one of: {string.Join(", ", Styles)}.");
        }
        Group("Fringe", new() { Spread = 116, Count = 11, Hairline = .06f, Length = .2f, Vary = .1f, Part = 14, Parting = .3f, Clump = .3f, Arch = -.12f },
            new() { Width = .042f, Thickness = .012f, Root = .3f, Widest = .45f }, new() { Lift = .025f }, new() { Joints = 2, Stiffness = .55f });
    }
}

// Follows the pen from press to release and turns the way it went into a strand.
public sealed class HairPen
{
    readonly HairGroup group;
    readonly BodyMetrics body;
    readonly Rig rig;
    readonly M toRest, toPose;
    readonly (V A, V B, V C)[] guide;
    readonly (V A, V B, V C)[]? hair;
    readonly float shift;
    readonly List<(V At, float Press)> path = [];
    V last;
    public int Count => path.Count;

    // Over hair: start on top of strands already there where they are nearer than the guide.
    public HairPen(Rig rig, HairGroup group, bool overHair)
    {
        this.rig = rig; this.group = group; body = HairEdit.Body(rig);
        (toPose, toRest) = Head(rig);
        guide = Triangles(group.Guide, body);
        if (overHair)
            hair = [.. rig.Parts.Where(p => p.MaterialGroup == "Hair").SelectMany(p => Enumerable.Range(0, p.Indices.Length / 3).Select(i =>
                (V.Transform(p.World[p.Indices[i * 3]], toRest), V.Transform(p.World[p.Indices[i * 3 + 1]], toRest), V.Transform(p.World[p.Indices[i * 3 + 2]], toRest))))];
        // Neighbouring strands get their own depth, so they lie over one another and do not mix.
        shift = group.Strands.Count % 3 * .0022f;
    }
    internal static (M ToPose, M ToRest) Head(Rig rig)
    {
        int i = rig.Base.FindIndex(b => b.Name == "head");
        var m = rig.Inverse[i] * rig.World["head"];
        return (m, M.Invert(m, out var back) ? back : M.Identity);
    }
    const int Around = 48, Down = 28;
    internal static V[] Grid(HairGuide guide, BodyMetrics m)
    {
        var points = new V[(Around + 1) * (Down + 1)];
        for (int r = 0; r <= Down; r++)
            for (int c = 0; c <= Around; c++) points[r * (Around + 1) + c] = guide.At(m, c * MathF.Tau / Around, (float)r / Down * guide.Reach);
        return points;
    }
    static (V, V, V)[] Triangles(HairGuide guide, BodyMetrics m)
    {
        var p = Grid(guide, m);
        var list = new List<(V, V, V)>(Around * Down * 2);
        for (int r = 0; r < Down; r++)
            for (int c = 0; c < Around; c++)
            {
                int a = r * (Around + 1) + c, b = a + Around + 1;
                list.Add((p[a], p[b], p[b + 1])); list.Add((p[a], p[b + 1], p[a + 1]));
            }
        return [.. list];
    }
    static float Meets((V A, V B, V C)[] mesh, V from, V along)
    {
        float best = float.MaxValue;
        foreach (var (a, b, c) in mesh)
        {
            V e1 = b - a, e2 = c - a, h = V.Cross(along, e2);
            float det = V.Dot(e1, h);
            if (MathF.Abs(det) < 1e-12f) continue;
            V s = from - a;
            float u = V.Dot(s, h) / det;
            if (u < -1e-4f || u > 1.0001f) continue;
            V q = V.Cross(s, e1);
            float v = V.Dot(along, q) / det;
            if (v < -1e-4f || u + v > 1.0001f) continue;
            float t = V.Dot(e2, q) / det;
            if (t > 1e-4f && t < best) best = t;
        }
        return best;
    }

    // Adds where the pen is now. False when a stroke would start on nothing.
    public bool Add((V From, V Along) ray, float pressure = .5f)
    {
        V from = V.Transform(ray.From, toRest), along = V.Normalize(V.TransformNormal(ray.Along, toRest));
        float at = Meets(guide, from, along);
        if (hair != null || at == float.MaxValue && path.Count == 0)
        {
            // Outside the guide a stroke can still begin on hair that sticks out of it.
            var mesh = hair ?? [.. rig.DrawnStrands.Select(s => s.Part).Distinct().SelectMany(p => Enumerable.Range(0, p.Indices.Length / 3).Select(i =>
                (V.Transform(p.World[p.Indices[i * 3]], toRest), V.Transform(p.World[p.Indices[i * 3 + 1]], toRest), V.Transform(p.World[p.Indices[i * 3 + 2]], toRest))))];
            float over = Meets(mesh, from, along);
            if (over < float.MaxValue) at = MathF.Min(at, over - .003f);
        }
        if (at == float.MaxValue)
        {
            if (path.Count == 0) return false;
            // Past the edge of the guide the stroke goes on in the air at the depth it had.
            at = V.Dot(last - from, along);
        }
        last = from + along * at;
        path.Add((last - along * shift, Math.Clamp(pressure, 0, 1)));
        return true;
    }
    // The stroke so far, in the scene.
    public IEnumerable<V> Shown => path.Select(p => V.Transform(p.At, toPose));

    public HairStrand? Finish()
    {
        if (path.Count < 2) return null;
        var line = path.Select(p => p.At).ToArray();
        var along = new float[line.Length];
        for (int i = 1; i < line.Length; i++) along[i] = along[i - 1] + V.Distance(line[i], line[i - 1]);
        float length = along[^1];
        if (length < .012f) return null;
        (V At, float Press) Sample(V[] pts, float[] dist, Func<int, float> press, float d)
        {
            int k = 1;
            while (k < pts.Length - 1 && dist[k] < d) k++;
            float f = Math.Clamp((d - dist[k - 1]) / MathF.Max(1e-7f, dist[k] - dist[k - 1]), 0, 1);
            return (V.Lerp(pts[k - 1], pts[k], f), float.Lerp(press(k - 1), press(k), f));
        }
        // Even steps first, then the tremble of the hand is taken out, then as few points as hold the curve.
        int fine = Math.Clamp((int)(length / .003f), 8, 400);
        var even = Enumerable.Range(0, fine + 1).Select(i => Sample(line, along, k => path[k].Press, length * i / fine)).ToArray();
        for (int pass = 0; pass < 6; pass++)
        {
            var was = even.ToArray();
            for (int i = 1; i < fine; i++) even[i] = (was[i].At * .5f + (was[i - 1].At + was[i + 1].At) * .25f, was[i].Press * .5f + (was[i - 1].Press + was[i + 1].Press) * .25f);
        }
        int count = Math.Clamp((int)(length / .03f) + 3, 4, 18);
        var strand = new HairStrand { Points = new float[count * 3] };
        var widths = new float[count];
        for (int i = 0; i < count; i++)
        {
            var (p, press) = even[(int)MathF.Round((float)i / (count - 1) * fine)];
            strand.Put(i, HairSpace.ToHead(body, p));
            widths[i] = MathF.Round(.4f + 1.2f * press, 3);
        }
        if (widths.Any(w => MathF.Abs(w - 1) > .02f)) strand.Widths = widths;
        return strand;
    }
}

// The view as the point and brush tools need it: where a point shows, and the line of sight through a pixel.
public sealed record HairView(Func<V, V> Project, Func<float, float, (V From, V Along)> Ray, Func<V, bool>? Seen = null)
{
    public static HairView Of(Painter p) => new(p.Project, p.Ray, v => p.Visible(v, .03f));

    // A step on screen as a step in the scene, at the depth of the point.
    public V Step(V point, Vector2 from, Vector2 to)
    {
        var a = Ray(from.X, from.Y); var b = Ray(to.X, to.Y);
        V facing = V.Normalize(a.Along);
        float Depth((V From, V Along) r) => V.Dot(point - r.From, facing) / MathF.Max(1e-5f, V.Dot(r.Along, facing));
        return b.From + b.Along * Depth(b) - (a.From + a.Along * Depth(a));
    }

    static V Middle(StrandMesh s, int ring)
    {
        int i = s.First + ring * DrawnHairBuilder.Sides;
        return (s.Part.World[i] + s.Part.World[i + 4]) / 2;
    }
    internal StrandMesh? Pick(Rig rig, float x, float y, float slack = 6, int? group = null)
    {
        StrandMesh? best = null;
        float nearest = float.MinValue;
        var at = new Vector2(x, y);
        foreach (var s in rig.DrawnStrands)
        {
            if (group is { } g && s.Group != g) continue;
            V before = default;
            for (int r = 0; r < s.Rings; r++)
            {
                V middle = Middle(s, r), q = Project(middle);
                if (r > 0)
                {
                    Vector2 a = new(before.X, before.Y), b = new(q.X, q.Y), ab = b - a;
                    float t = Math.Clamp(Vector2.Dot(at - a, ab) / MathF.Max(1e-6f, ab.LengthSquared()), 0, 1);
                    V edge = Project(s.Part.World[s.First + r * DrawnHairBuilder.Sides]);
                    float half = Vector2.Distance(new(edge.X, edge.Y), b), z = float.Lerp(before.Z, q.Z, t);
                    if (Vector2.Distance(at, a + ab * t) <= MathF.Max(half, slack) && z > nearest && (Seen == null || Seen(middle))) { nearest = z; best = s; }
                }
                before = q;
            }
        }
        return best;
    }

    // The place of a control point as posed, and how a step in the scene translates into the strand's own.
    internal static M Follow(Rig rig, StrandMesh s, int point)
    {
        int v = (s.First + s.Ring[point] * DrawnHairBuilder.Sides) * 4;
        M sum = default;
        for (int k = 0; k < 4; k++)
            if (s.Part.Weights[v + k] is > 0 and var w) { int b = s.Part.Bones[v + k]; sum += rig.Inverse[b] * rig.World[rig.Base[b].Name] * w; }
        return sum;
    }
    internal static V Place(Rig rig, StrandMesh s, int point) => V.Transform(s.Control[point], Follow(rig, s, point));
    internal static Func<V, V> Steps(Rig rig, StrandMesh s, int point)
    {
        if (!M.Invert(Follow(rig, s, point), out var back)) return _ => default;
        var m = HairEdit.Body(rig);
        return step =>
        {
            step = V.TransformNormal(step, back);
            if (s.Mirrored) step.X = -step.X;
            return new(step.X / m.SkullRx, step.Y / m.SkullRy, step.Z / m.SkullRz);
        };
    }
    internal int PickPoint(Rig rig, StrandMesh s, float x, float y, float slack = 11)
    {
        int best = -1;
        float near = slack;
        for (int i = 0; i < s.Control.Length; i++)
        {
            var q = Project(Place(rig, s, i));
            float d = Vector2.Distance(new(q.X, q.Y), new(x, y));
            if (d < near) { near = d; best = i; }
        }
        return best;
    }

    public static readonly string[] Brushes = ["Pull", "Smooth", "Thicken", "Thin"];
    // One dab of the retouch brush, in place. Returns how many points it reached.
    public int Brush(Rig rig, HairGroup group, int only, string kind, Vector2 from, Vector2 to, float radius, float strength)
    {
        var m = HairEdit.Body(rig);
        int reached = 0;
        var done = new HashSet<int>();
        foreach (var s in rig.DrawnStrands)
        {
            if (s.Group != group.Id || s.Strand >= group.Strands.Count || only >= 0 && s.Strand != only) continue;
            var strand = group.Strands[s.Strand];
            var was = strand.Copy();
            for (int i = 0; i < strand.Count; i++)
            {
                V place = Place(rig, s, i), q = Project(place);
                float share = HairGenerator.Smooth(1.15f - Vector2.Distance(new(q.X, q.Y), from) / radius) * strength;
                if (share <= .001f || Seen != null && !Seen(place)) continue;
                // A strand on the middle line can sit under the brush together with its own mirrored copy.
                if (!done.Add(s.Strand * 64 + i)) continue;
                reached++;
                switch (kind)
                {
                    case "Pull":
                        // Roots stay on the scalp. The Points tool moves them.
                        if (i == 0) break;
                        V moved = HairSpace.ToBody(m, was.Get(i) + Steps(rig, s, i)(Step(place, from, to)) * share);
                        strand.Put(i, HairSpace.ToHead(m, HairGenerator.PushOutsideSkull(moved, m, .004f)));
                        break;
                    case "Smooth":
                        if (i > 0 && i < strand.Count - 1) strand.Put(i, V.Lerp(was.Get(i), (was.Get(i - 1) + was.Get(i + 1)) / 2, share * .6f));
                        break;
                    default:
                        strand.Widths ??= [.. Enumerable.Repeat(1f, strand.Count)];
                        strand.Widths[i] = Math.Clamp(strand.Widths[i] * (1 + (kind == "Thin" ? -.09f : .09f) * share), .08f, 6);
                        break;
                }
            }
        }
        return reached;
    }
    // The dot of the guide under the pen.
    public int PickDot(Rig rig, HairGuide guide, float x, float y, float slack = 12)
    {
        var m = HairEdit.Body(rig);
        var pose = HairPen.Head(rig).ToPose;
        int best = -1;
        // Only the half of the guide that faces the viewer: the rest is out of sight behind the head.
        float nearest = Project(V.Transform(HairSpace.ToBody(m, V.Zero), pose)).Z;
        for (int i = 0; i < HairGuide.Rows * HairGuide.Columns; i++)
        {
            var q = Project(DotPlace(guide, m, pose, i));
            if (Vector2.Distance(new(q.X, q.Y), new(x, y)) < slack && q.Z > nearest) { nearest = q.Z; best = i; }
        }
        return best;
    }
    internal static V DotPlace(HairGuide guide, BodyMetrics m, M pose, int i)
    {
        var (az, along) = guide.DotAt(i);
        return V.Transform(guide.At(m, az, along), pose);
    }
    // Drags a dot in or out. It only moves along its own spoke, which keeps the guide in order.
    public void MoveDot(Rig rig, HairGuide guide, float[]? before, int index, Vector2 from, Vector2 to)
    {
        var m = HairEdit.Body(rig);
        var pose = HairPen.Head(rig).ToPose;
        guide.Dots = before == null ? new float[HairGuide.Rows * HairGuide.Columns] : [.. before];
        var (az, along) = guide.DotAt(index);
        Vector2 Flat(V p) { var q = Project(V.Transform(p, pose)); return new(q.X, q.Y); }
        V rest = guide.At(m, az, along);
        // How a metre outwards, and a metre upwards, show on screen.
        Vector2 at = Flat(rest), spoke = (Flat(guide.At(m, az, along, .01f)) - at) * 100, up = (Flat(rest + V.UnitY * .01f) - at) * 100;
        float size = spoke.Length(), scale = MathF.Max(up.Length(), size);
        // A dot that comes straight at the viewer has no direction on screen. There, up is out and down is in.
        float metres = size < scale * .25f ? (from.Y - to.Y) / MathF.Max(1, scale) : Vector2.Dot(to - from, spoke) / (size * size);
        guide.Dots[index] = MathF.Round(Math.Clamp(guide.Dots[index] + metres / m.SkullRx, -.9f, 2.5f), 3);
    }
}
