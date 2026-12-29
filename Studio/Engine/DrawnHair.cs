using System.Text.Json.Serialization;

namespace Studio;

// Hair the user draws or fills in on top of, or in place of, the generated hairstyle. The points of a
// strand are kept in head units: 0 is the middle of the skull and 1 its surface to the side, on top and
// in front. The hair therefore follows a head of another size, and can move to another character.
// They are plain numbers, not vectors, because a design is also written without fields.

public sealed partial class CharacterRecipe
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DrawnHair? DrawnHair { get; set; }
}

public sealed class DrawnHair
{
    public const int MostGroups = 48, MostStrands = 400, MostInAll = 1200, MostPoints = 48;
    public List<HairGroup> Groups { get; set; } = [];
    /// <summary>Leaves out that part of the hairstyle the recipe makes.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool HideFringe { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool HideSides { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool HideBack { get; set; }
    /// <summary>A layer of hair colour on the scalp of a bald character, so no skin shows between strands.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Scalp { get; set; }
    [JsonIgnore] public bool Hides => HideFringe || HideSides || HideBack;
    [JsonIgnore] public bool Empty => Groups.Count == 0 && !Hides && !Scalp;
    public HairGroup? Find(int id) => Groups.Find(g => g.Id == id);

    public void Check()
    {
        if (Groups == null || Groups.Count > MostGroups || Groups.Any(g => g == null)) throw Bad($"Drawn hair holds up to {MostGroups} groups.");
        if (Groups.Select(g => g.Id).Distinct().Count() != Groups.Count) throw Bad("Two hair groups share a number.");
        foreach (var g in Groups) g.Check();
        if (Groups.Sum(g => (g.Fill?.Count * g.Fill?.Layers ?? g.Strands.Count) * (g.Mirror ? 2 : 1)) > MostInAll)
            throw Bad($"Drawn hair holds up to {MostInAll} strands in all.");
    }
    internal static InvalidDataException Bad(string message) => new(message);
    internal static void Within(string what, float value, float low, float high)
    {
        if (!(value >= low && value <= high)) throw Bad(FormattableString.Invariant($"{what} goes from {low} to {high}."));
    }
}

public sealed class HairGroup
{
    public int Id { get; set; }
    public string Name { get; set; } = "Hair";
    public bool Visible { get; set; } = true;
    /// <summary>Also shows every strand on the other side of the head.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Mirror { get; set; }
    /// <summary>Left out, the character's own hair colours.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Color { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Tip { get; set; }
    public HairGuide Guide { get; set; } = new();
    public StrandShape Shape { get; set; } = new();
    public HairBounce Bounce { get; set; } = new();
    /// <summary>Settings that make the strands. Left out, the strands were drawn by hand.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public HairFill? Fill { get; set; }
    public List<HairStrand> Strands { get; set; } = [];

    public void Check()
    {
        if (Id is < 1 or > 99999) throw DrawnHair.Bad("Invalid hair group number.");
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > 60) throw DrawnHair.Bad("A hair group needs a name of up to 60 letters.");
        foreach (string? c in new[] { Color, Tip })
            if (c != null && !(c.Length == 7 && c[0] == '#' && c.Skip(1).All(Uri.IsHexDigit))) throw DrawnHair.Bad("Write a hair colour like #7D3A2C.");
        if (Guide == null || Shape == null || Bounce == null || Strands == null || Strands.Any(s => s == null)) throw DrawnHair.Bad("Incomplete hair group.");
        if (Strands.Count > DrawnHair.MostStrands) throw DrawnHair.Bad($"A hair group holds up to {DrawnHair.MostStrands} strands.");
        if (Fill != null && Strands.Count > 0) throw DrawnHair.Bad("A filled hair group cannot also hold drawn strands.");
        Guide.Check(); Shape.Check(); Bounce.Check(); Fill?.Check();
        foreach (var s in Strands) s.Check();
    }
}

// The surface around the head that strands are drawn on: a dome over the skull that turns into a
// curtain at its widest line. Dots push parts of it in and out.
public sealed class HairGuide
{
    public const int Rows = 5, Columns = 8;
    public float Height { get; set; } = 1;
    public float Front { get; set; } = 1;
    public float Back { get; set; } = 1;
    public float Side { get; set; } = 1;
    /// <summary>Metres between the skull and the guide.</summary>
    public float Lift { get; set; } = .016f;
    /// <summary>How far the curtain hangs, in head units.</summary>
    public float Drop { get; set; } = 2.2f;
    /// <summary>How far the bottom of the curtain swings out, in head units.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float Flare { get; set; }
    /// <summary>Row by row from the crown down, eight columns around from the front to the character's left. Head units.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public float[]? Dots { get; set; }

    public void Check()
    {
        DrawnHair.Within("Guide height", Height, .5f, 2); DrawnHair.Within("Guide front", Front, .5f, 2); DrawnHair.Within("Guide back", Back, .5f, 2);
        DrawnHair.Within("Guide side", Side, .5f, 2); DrawnHair.Within("Guide lift", Lift, 0, .1f); DrawnHair.Within("Guide drop", Drop, .2f, 12);
        DrawnHair.Within("Guide flare", Flare, -.8f, 3);
        if (Dots != null && (Dots.Length != Rows * Columns || Dots.Any(d => !(MathF.Abs(d) <= 3)))) throw DrawnHair.Bad("Invalid hair guide dots.");
    }
    [JsonIgnore] public float Reach => MathF.PI / 2 + Drop;

    // Along is the way down from the crown: up to a quarter turn on the dome, then straight down in head units.
    public V At(BodyMetrics m, float azimuth, float along, float lift = 0)
    {
        float s = MathF.Sin(azimuth), c = MathF.Cos(azimuth), r, y;
        V normal;
        if (along < MathF.PI / 2)
        {
            r = MathF.Sin(along); y = MathF.Cos(along);
            normal = new V(r * s / m.SkullRx, y / m.SkullRy, r * c / m.SkullRz);
            y *= Height;
        }
        else
        {
            float down = along - MathF.PI / 2;
            r = 1 + Flare * down * down / MathF.Max(Drop, down); y = -down;
            normal = new V(s / m.SkullRx, 0, c / m.SkullRz);
        }
        normal = V.Normalize(normal);
        var p = m.SkullCenter + new V(r * s * Side * m.SkullRx, y * m.SkullRy, r * c * (c > 0 ? Front : Back) * m.SkullRz);
        // The same extra height over the crown that the made hairstyles have.
        float top = .008f * (1 - HairGenerator.Smooth(along / 1.35f));
        return p + normal * (Lift + top + lift + Push(azimuth, along / Reach) * m.SkullRx);
    }
    // The way down that reaches this height in head units.
    public float AlongAt(float height) => height > 0 ? MathF.Acos(Math.Clamp(height / Height, 0, 1)) : MathF.PI / 2 - height;

    float Push(float azimuth, float t)
    {
        if (Dots == null) return 0;
        float col = azimuth / MathF.Tau * Columns;
        int c0 = (int)MathF.Floor(col);
        float u = Math.Clamp(t, 0, 1) * Rows, across = col - c0;
        int r0 = Math.Min(Rows - 1, (int)u);
        // Row -1 is the crown, where all columns meet, so it stays put.
        float Row(int r)
        {
            if (r < 0) return 0;
            r = Math.Min(r, Rows - 1);
            float D(int c) => Dots[r * Columns + ((c % Columns) + Columns) % Columns];
            return Cubic(D(c0 - 1), D(c0), D(c0 + 1), D(c0 + 2), across);
        }
        return Cubic(r0 == 0 ? 0 : Row(r0 - 2), Row(r0 - 1), Row(r0), Row(r0 + 1), u - r0);
    }
    static float Cubic(float a, float b, float c, float d, float t) =>
        .5f * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (3 * b - a - 3 * c + d) * t * t * t);
    public (float Azimuth, float Along) DotAt(int index) => (index % Columns * MathF.Tau / Columns, (index / Columns + 1f) / Rows * Reach);
}

public sealed class StrandShape
{
    public static readonly string[] Sections = ["soft", "round", "ridge", "flat"];
    public float Width { get; set; } = .036f;
    public float Thickness { get; set; } = .013f;
    /// <summary>Cross-section: soft (rounded front, flatter back), round, ridge (a raised middle line) or flat.</summary>
    public string Section { get; set; } = "soft";
    /// <summary>Share of the full width at the root, at the tip, and how far down the strand is widest.</summary>
    public float Root { get; set; } = .4f;
    public float Tip { get; set; }
    public float Widest { get; set; } = .4f;
    /// <summary>Degrees the strand turns around itself from root to tip.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float Twist { get; set; }
    /// <summary>Metres a ringlet or a wave swings out, and how many times it does so.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float Curl { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float Wave { get; set; }
    public float Turns { get; set; } = 2;
    public StrandShape Copy() => (StrandShape)MemberwiseClone();
    public void Check()
    {
        DrawnHair.Within("Strand width", Width, .002f, .15f); DrawnHair.Within("Strand thickness", Thickness, .001f, .08f);
        DrawnHair.Within("Root width", Root, 0, 1); DrawnHair.Within("Tip width", Tip, 0, 1); DrawnHair.Within("Widest place", Widest, 0, 1);
        DrawnHair.Within("Twist", Twist, -1080, 1080); DrawnHair.Within("Curl", Curl, 0, .08f); DrawnHair.Within("Wave", Wave, 0, .08f); DrawnHair.Within("Turns", Turns, 0, 12);
        if (!Sections.Contains(Section)) throw DrawnHair.Bad($"A cross-section is one of: {string.Join(", ", Sections)}.");
    }
    // Share of the full width at a point from 0 (root) to 1 (tip).
    public float Taper(float t)
    {
        if (t < Widest) return float.Lerp(Root, 1, HairGenerator.Smooth(t / Widest));
        float down = Widest >= 1 ? 0 : (t - Widest) / (1 - Widest);
        // Full most of the way and then to a point. A long thin tip breaks up into dots at a distance.
        return float.Lerp(1, Tip, MathF.Pow(down, 2.7f));
    }
}

public sealed class HairBounce
{
    /// <summary>Swinging joints in each chain. 0 fixes the group to the head.</summary>
    public int Joints { get; set; } = 3;
    public float Stiffness { get; set; } = .4f;
    public float Drag { get; set; } = .35f;
    public float Gravity { get; set; } = .4f;
    /// <summary>Share of the strand at the root that stays with the head. Left out, it is measured.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public float? Held { get; set; }
    /// <summary>Swings the whole group as one, for ponytails and bunches.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Together { get; set; }
    public void Check()
    {
        if (Joints is < 0 or > 8) throw DrawnHair.Bad("Bounce joints go from 0 to 8.");
        DrawnHair.Within("Stiffness", Stiffness, 0, 1); DrawnHair.Within("Drag", Drag, 0, 1); DrawnHair.Within("Gravity", Gravity, 0, 1);
        if (Held is { } h) DrawnHair.Within("Held share", h, 0, .95f);
    }
}

public sealed class HairFill
{
    public int Count { get; set; } = 12;
    public int Layers { get; set; } = 1;
    /// <summary>Degrees around the head: 0 is the front, 90 the character's left, 180 the back.</summary>
    public float Center { get; set; }
    public float Spread { get; set; } = 120;
    /// <summary>Where the roots start: 0 at the crown, 1 at the widest line of the head.</summary>
    public float Hairline { get; set; } = .15f;
    public float Length { get; set; } = .18f;
    /// <summary>How much lengths differ, and how far tips are brought to one level cut.</summary>
    public float Vary { get; set; } = .15f;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float Level { get; set; }
    /// <summary>Degrees the strands sweep around the head on the way down.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float Flow { get; set; }
    /// <summary>Where the parting is, in degrees, and how strongly hair falls away from it.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float Part { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float Parting { get; set; }
    /// <summary>Gathers the tips of neighbours into points.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float Clump { get; set; }
    public int ClumpSize { get; set; } = 3;
    /// <summary>Bends the tips out (above 0) or in towards the neck.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float Arch { get; set; }
    public float Random { get; set; } = .3f;
    public int Seed { get; set; } = 1;
    public void Check()
    {
        if (Count is < 1 or > 150) throw DrawnHair.Bad("The strand count goes from 1 to 150.");
        if (Layers is < 1 or > 4) throw DrawnHair.Bad("Layers go from 1 to 4.");
        if (Count * Layers > DrawnHair.MostStrands) throw DrawnHair.Bad($"A hair group holds up to {DrawnHair.MostStrands} strands.");
        if (ClumpSize is < 2 or > 12) throw DrawnHair.Bad("Clump size goes from 2 to 12.");
        DrawnHair.Within("Center", Center, -360, 360); DrawnHair.Within("Spread", Spread, 0, 360); DrawnHair.Within("Hairline", Hairline, 0, 1.6f);
        DrawnHair.Within("Length", Length, .02f, 1.6f); DrawnHair.Within("Vary", Vary, 0, 1); DrawnHair.Within("Level", Level, 0, 1);
        DrawnHair.Within("Flow", Flow, -180, 180); DrawnHair.Within("Part", Part, -180, 180); DrawnHair.Within("Parting", Parting, 0, 1);
        DrawnHair.Within("Clump", Clump, 0, 1); DrawnHair.Within("Arch", Arch, -1, 1); DrawnHair.Within("Random", Random, 0, 1);
    }

    public List<HairStrand> Make(HairGuide guide, BodyMetrics m)
    {
        const float Turn = MathF.PI / 180;
        var rng = new Random(Seed);
        var made = new List<HairStrand>(Count * Layers);
        bool ring = Spread >= 359;
        float gap = Spread * Turn / Math.Max(1, ring ? Count : Count - 1);
        for (int layer = 0; layer < Layers; layer++)
        {
            float Base(int i) => Center * Turn + (Count == 1 ? 0 : (i - (Count - 1) / 2f) * gap) + (layer % 2) * gap * .5f * (Count > 1 ? 1 : 0);
            // Lower layers start further down and lie closer to the head.
            float start = Hairline * MathF.PI / 2 + (Layers - 1 - layer) * .16f, scale = 1 / m.SkullRy;
            for (int i = 0; i < Count; i++)
            {
                float a = (float)rng.NextDouble() - .5f, b = (float)rng.NextDouble() - .5f, c = (float)rng.NextDouble() - .5f, d = (float)rng.NextDouble();
                float azimuth = Base(i) + a * Random * gap * .8f;
                float from = MathF.Max(.02f, start + b * Random * .18f);
                float length = Length * scale * (1 - Vary * d);
                length = MathF.Max(.15f, float.Lerp(length, start + Length * scale - from, Level));
                float side = HairGenerator.WrapAngle(azimuth - Part * Turn);
                // Right on the parting a strand has to pick a side.
                float away = (side == 0 ? (i % 2 == 0 ? 1 : -1) : MathF.Sign(side)) * Parting * (.62f - .3f * MathF.Min(1, MathF.Abs(side)));
                int first = i / ClumpSize * ClumpSize, last = Math.Min(Count - 1, first + ClumpSize - 1);
                float gather = (Base(first) + Base(last)) / 2 - azimuth;
                int points = Math.Clamp((int)(length * m.SkullRy / .045f) + 3, 5, 14);
                var strand = new HairStrand { Points = new float[points * 3] };
                float depth = layer * .006f + (i % 3) * .0032f;
                for (int k = 0; k < points; k++)
                {
                    float s = k / (points - 1f), late = s * s;
                    float az = azimuth + Flow * Turn * late + away * MathF.Pow(s, 1.4f) + gather * Clump * MathF.Pow(s, 1.6f) + c * Random * .16f * late;
                    // The root tucks into the scalp and the arch only takes hold of the last stretch.
                    float lift = depth * HairGenerator.Smooth(s / .3f) - .008f * HairGenerator.Smooth(from / .7f) * (1 - HairGenerator.Smooth(s / .22f)) + Arch * .055f * late * s;
                    strand.Put(k, HairSpace.ToHead(m, guide.At(m, az, from + length * s, lift)));
                }
                made.Add(strand);
            }
        }
        return made;
    }
}

public sealed class HairStrand
{
    /// <summary>Three numbers a point, from root to tip, in head units.</summary>
    public float[] Points { get; set; } = [];
    /// <summary>A share of the width for each point, from pen pressure or the thicken brush. Left out, 1 everywhere.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public float[]? Widths { get; set; }
    /// <summary>This strand's own shape. Left out, the group's.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public StrandShape? Shape { get; set; }
    [JsonIgnore] public int Count => Points.Length / 3;
    public V Get(int i) => new(Points[i * 3], Points[i * 3 + 1], Points[i * 3 + 2]);
    // A ten-thousandth of a head is a hundredth of a millimetre, and keeps projects small.
    public void Put(int i, V p) { for (int k = 0; k < 3; k++) Points[i * 3 + k] = MathF.Round(Math.Clamp(p[k], -Farthest, Farthest), 4); }
    const float Farthest = 60;
    public float WidthAt(int i) => Widths == null ? 1 : Widths[i];
    public HairStrand Copy() => new() { Points = [.. Points], Widths = Widths == null ? null : [.. Widths], Shape = Shape?.Copy() };
    public HairStrand Flipped()
    {
        var other = Copy();
        for (int i = 0; i < Points.Length; i += 3) other.Points[i] = -Points[i];
        if (other.Shape != null) other.Shape.Twist = -other.Shape.Twist;
        return other;
    }
    public void Check()
    {
        if (Points == null || Points.Length % 3 != 0 || Count is < 2 or > DrawnHair.MostPoints) throw DrawnHair.Bad($"A strand has 2 to {DrawnHair.MostPoints} points.");
        if (Points.Any(p => !(MathF.Abs(p) <= Farthest))) throw DrawnHair.Bad("A strand point is too far from the head.");
        if (Widths != null && (Widths.Length != Count || Widths.Any(w => !(w is >= 0 and <= 8)))) throw DrawnHair.Bad("Invalid strand widths.");
        Shape?.Check();
    }
}

public sealed partial class Scene
{
    partial void UsesDrawnHair(ref bool used) => used |= Design?.DrawnHair != null;
    partial void CheckDrawnHair() => Design?.DrawnHair?.Check();

    // The tint of a surface. Drawn hair in the character's own hair colours follows the tint of the made hair.
    internal string? TintFor(string surface) => Colors.GetValueOrDefault(surface)
        ?? (surface == DrawnHairBuilder.Mark && MixedTints?.ContainsKey(surface) != true ? Colors.GetValueOrDefault("hair") : null);
}

// Where one strand ended up in the mesh, for picking it on screen.
internal sealed record StrandMesh(int Group, int Strand, bool Mirrored, Surface Part, int First, int Rings, int[] Ring, V[] Control);

public sealed partial class Rig
{
    // Measured before clothes and hair went on, so a quick rebuild fits the hair exactly as a full one does.
    internal BodyMetrics? HairBody;
    internal List<StrandMesh> DrawnStrands = [];
    HairBarrier? barrier;
    internal HairBarrier Barrier => barrier ??= new(this, HairBody!);

    // The part of Update that drawn hair needs, for while it is being dragged.
    internal void UpdateDrawnHair(Scene s)
    {
        Bones = [.. Base, .. s.Joints];
        var matrices = new M[Base.Count];
        for (int i = 0; i < Base.Count; i++)
        {
            var b = Base[i];
            if (DrawnHairBuilder.Owns(b.Name)) World[b.Name] = s.Local(b.Name, b.Offset) * Parent(b.Parent);
            matrices[i] = Inverse[i] * World[b.Name];
        }
        var face = Face(s);
        foreach (var part in Parts)
        {
            if (!DrawnHairBuilder.Owns(part.Name)) continue;
            part.Tint = s.TintFor(part.Name) is { } col ? Convert.ToInt32(col, 16) : part.Color;
            part.Pose(matrices, face);
        }
    }
}

public static class DrawnHairBuilder
{
    // Every bone, chain and surface made here starts with this.
    internal const string Mark = "hair_drawn";
    internal static bool Owns(string name) => name.StartsWith(Mark, StringComparison.Ordinal);
    internal static bool OwnsChain(SpringChain c) => c.Bones.Length > 0 && Owns(c.Bones[0]);

    internal static void Add(Rig rig, CharacterRecipe recipe, BodyMetrics m)
    {
        rig.HairBody = m;
        Build(rig, recipe, m, []);
    }

    // Takes the drawn hair off a finished rig and puts it back on from the design. The result is the
    // rig a full rebuild gives.
    public static void Rebuild(Rig rig, CharacterRecipe recipe)
    {
        if (rig.HairBody is not { } m) throw new InvalidOperationException("Start with a recipe character before drawing hair.");
        recipe.DrawnHair?.Check();
        var old = rig.Parts.Where(p => Owns(p.Name)).ToDictionary(p => p.Name);
        foreach (var part in old.Values) rig.BeforeReshape(part);
        rig.Parts.RemoveAll(p => Owns(p.Name));
        rig.Springs.RemoveAll(OwnsChain);
        foreach (var b in rig.Base.Where(b => Owns(b.Name))) { rig.Rest.Remove(b.Name); rig.World.Remove(b.Name); }
        rig.Base.RemoveAll(b => Owns(b.Name));
        int bones = rig.Base.Count, parts = rig.Parts.Count;
        Build(rig, recipe, m, old);
        // What InitProceduralShares does, for the new pieces alone.
        Array.Resize(ref rig.Inverse, rig.Base.Count);
        for (int i = bones; i < rig.Base.Count; i++)
        {
            var bone = rig.Base[i];
            // From the parent's place at rest: the World of a finished rig is posed.
            rig.Rest[bone.Name] = rig.Rest[bone.Parent] + bone.Offset;
            M.Invert(M.CreateTranslation(rig.Rest[bone.Name]), out rig.Inverse[i]);
        }
        foreach (var s in rig.Parts.Skip(parts))
        {
            s.World = new V[s.Vertices.Length]; s.Directions = new V[s.Vertices.Length];
            s.Original = [.. s.Vertices]; s.OriginalNormals = [.. s.Normals];
            s.Torso = new float[s.Vertices.Length]; s.Seat = new float[s.Vertices.Length];
            s.Styled = false;
            rig.AfterReshape(s);
        }
    }

    sealed class Lock(HairGroup group, int index, bool mirrored, V[] points, float[] widths, float[] thick, V[] forward, V[] right, float[] arc, int[] ring, V[] control, StrandShape shape)
    {
        public readonly HairGroup Group = group;
        public readonly int Index = index;
        public readonly bool Mirrored = mirrored;
        public readonly V[] Points = points, Forward = forward, Right = right, Control = control;
        public readonly float[] Widths = widths, Thick = thick, Arc = arc;
        public readonly int[] Ring = ring;
        public readonly StrandShape Shape = shape;
        public float Length => Arc[^1];
        public V At(float share)
        {
            float d = Math.Clamp(share, 0, 1) * Length;
            int i = 1;
            while (i < Arc.Length - 1 && Arc[i] < d) i++;
            return V.Lerp(Points[i - 1], Points[i], Math.Clamp((d - Arc[i - 1]) / MathF.Max(1e-6f, Arc[i] - Arc[i - 1]), 0, 1));
        }
    }
    sealed record Chain(int[] Bones, float Length, float Held);

    static (int Color, int Tip) MainColours(HairSpec spec)
    {
        int main = RecipeColor.Parse(spec.Color, 0xD8CCE8);
        return (main, RecipeColor.Parse(spec.Tip, RecipeColor.Scale(main, .72f)));
    }
    static (int Color, int Tip) Colours(HairGroup group, int main, int tip)
    {
        int color = RecipeColor.Parse(group.Color, main);
        return (color, RecipeColor.Parse(group.Tip, group.Color == null ? tip : RecipeColor.Scale(color, .72f)));
    }
    // Groups of one colour share a surface, so a character does not gain a material for every group.
    static string Named(int color, int end, int main, int tip) => color == main && end == tip ? Mark : FormattableString.Invariant($"{Mark}_{color:X6}_{end:X6}");
    // The surface each group is on.
    internal static Dictionary<int, string> Surfaces(CharacterRecipe recipe, DrawnHair? drawn)
    {
        var (main, tip) = MainColours(recipe.Hair ?? new HairSpec());
        return (drawn?.Groups ?? []).ToDictionary(g => g.Id, g => { var (color, end) = Colours(g, main, tip); return Named(color, end, main, tip); });
    }

    static void Build(Rig rig, CharacterRecipe recipe, BodyMetrics m, Dictionary<string, Surface> old)
    {
        rig.DrawnStrands = [];
        if (recipe.DrawnHair is not { } drawn) return;
        drawn.Check();
        var spec = recipe.Hair ?? new HairSpec();
        int head = m.BoneIdx("head");
        var (main, tip) = MainColours(spec);
        var meshes = new Dictionary<string, (MeshBuilder Mesh, int Color, int Tip)>();
        (string, MeshBuilder) For(int color, int end)
        {
            string name = Named(color, end, main, tip);
            if (!meshes.TryGetValue(name, out var found)) meshes[name] = found = (new MeshBuilder(), color, end);
            return (name, found.Mesh);
        }
        if (drawn.Scalp && spec.Style.Equals("none", StringComparison.OrdinalIgnoreCase)) HairGenerator.AddScalpCap(For(main, tip).Item2, m, head, spec);

        var placed = new List<(string Surface, StrandMesh Strand)>();
        foreach (var group in drawn.Groups)
        {
            if (!group.Visible) continue;
            var (color, end) = Colours(group, main, tip);
            var (name, mesh) = For(color, end);
            var strands = group.Fill?.Make(group.Guide, m) ?? group.Strands;
            var locks = new List<Lock>(strands.Count * (group.Mirror ? 2 : 1));
            for (int i = 0; i < strands.Count; i++)
            {
                if (Shaped(group, i, false, strands[i], m, rig.Barrier) is not { } made) continue;
                locks.Add(made);
                if (group.Mirror) locks.Add(Shaped(group, i, true, strands[i], m, rig.Barrier)!);
            }
            var chains = AddChains(rig, group, locks, m);
            for (int i = 0; i < locks.Count; i++)
            {
                var l = locks[i];
                int first = AddLock(mesh, l, m, head, chains[i]);
                placed.Add((name, new(group.Id, l.Index, l.Mirrored, null!, first, l.Points.Length, l.Ring, l.Control)));
            }
        }
        foreach (var (name, (mesh, color, end)) in meshes)
        {
            if (mesh.Vertices.Count == 0) continue;
            // Keep the surface itself where possible: it holds the texture, and whoever paints on it knows it.
            if (old.TryGetValue(name, out var kept))
            {
                kept.Vertices = [.. mesh.Vertices]; kept.Normals = [.. mesh.Normals]; kept.Uv = [.. mesh.Uvs];
                kept.Indices = [.. mesh.Indices]; kept.Bones = [.. mesh.Bones]; kept.Weights = [.. mesh.Weights];
                rig.Parts.Add(kept);
                continue;
            }
            int ring = RecipeColor.Parse(spec.HighlightColor, 0xFFFFFF), second = RecipeColor.Parse(spec.HighlightSecondary, 0);
            var (pixels, w, h) = HairGenerator.BuildHairTexture(512, 512, color, end, ring, spec.Seed);
            rig.Parts.Add(mesh.ToSurface(name, "Hair", 0xffffff, new MaterialStyle
            {
                Roughness = .42f, Specular = .24f + spec.Gloss * .16f, Anisotropy = Math.Clamp(spec.Anisotropy, 0, 1),
                Rim = .44f, RimColor = second != 0 ? second : 0xFFFFFF, ShadowTint = RecipeColor.Scale(color, .56f), ShadowShift = .04f,
                HairRing = Math.Clamp(spec.HairRing, 0, 1), HairRingColor = ring, HairRingSecondary = second, RenderLayer = 1, SoftLines = spec.SoftLines
            }, pixels, w, h));
        }
        foreach (var (name, strand) in placed) rig.DrawnStrands.Add(strand with { Part = rig.Parts.Find(p => p.Name == name)! });
    }

    // How far out from the skull a point is: 1 is on it.
    static float Out(V p, BodyMetrics m) => HairSpace.ToHead(m, p).Length();

    static Lock? Shaped(HairGroup group, int index, bool mirrored, HairStrand strand, BodyMetrics m, HairBarrier body)
    {
        var shape = strand.Shape ?? group.Shape;
        int spans = strand.Count - 1;
        const int Fine = 6;
        var control = new V[strand.Count];
        for (int i = 0; i <= spans; i++)
        {
            var p = strand.Get(i);
            if (mirrored) p.X = -p.X;
            control[i] = HairSpace.ToBody(m, p);
        }
        var line = HairGenerator.SampleCatmullRom(control, spans * Fine);
        Clear(line, m, body, shape.Thickness);
        var along = new float[line.Length];
        for (int i = 1; i < line.Length; i++) along[i] = along[i - 1] + V.Distance(line[i], line[i - 1]);
        float length = along[^1];
        if (!(length > .002f)) return null;

        // Even rings along the strand. Curls need more of them to stay round.
        float swing = MathF.Max(shape.Curl, shape.Wave);
        int rings = Math.Clamp((int)(length / .014f) + 5, 8, 34);
        if (swing > 0) rings = Math.Min(72, Math.Max(rings, (int)(shape.Turns * 9)));
        if (shape.Twist != 0) rings = Math.Min(72, Math.Max(rings, (int)(MathF.Abs(shape.Twist) / 14)));
        var points = new V[rings + 1]; var arc = new float[rings + 1];
        var widths = new float[rings + 1]; var thick = new float[rings + 1];
        for (int i = 0, k = 1; i <= rings; i++)
        {
            float t = (float)i / rings, d = arc[i] = t * length;
            while (k < line.Length - 1 && along[k] < d) k++;
            float f = Math.Clamp((d - along[k - 1]) / MathF.Max(1e-7f, along[k] - along[k - 1]), 0, 1);
            points[i] = V.Lerp(line[k - 1], line[k], f);
            float at = (k - 1 + f) / Fine;
            int c = Math.Min(spans - 1, (int)at);
            float own = float.Lerp(strand.WidthAt(c), strand.WidthAt(c + 1), HairGenerator.Smooth(at - c));
            float taper = shape.Taper(t) * own;
            widths[i] = shape.Width * taper;
            // Thickness narrows later than width, so a thin tip keeps some body.
            thick[i] = shape.Thickness * MathF.Sqrt(MathF.Max(0, taper)) * (.35f + .65f * MathF.Min(1, taper * 1.6f));
        }
        var ring = new int[strand.Count];
        for (int c = 0; c < ring.Length; c++) ring[c] = (int)MathF.Round(along[c * Fine] / length * rings);

        var (forward, right) = Frames(points, m);
        if (swing > 0)
        {
            for (int i = 0; i <= rings; i++)
            {
                float t = (float)i / rings, grow = HairGenerator.Smooth(t / .45f), a = t * shape.Turns * MathF.Tau * (mirrored ? -1 : 1);
                points[i] += right[i] * ((shape.Curl * (MathF.Cos(a) - 1) + shape.Wave * MathF.Sin(a)) * grow) + forward[i] * (shape.Curl * MathF.Sin(a) * grow);
            }
            Clear(points, m, body, shape.Thickness);
            (forward, right) = Frames(points, m);
        }
        if (shape.Twist != 0)
            for (int i = 0; i <= rings; i++)
            {
                float a = shape.Twist * MathF.PI / 180 * i / rings * (mirrored ? -1 : 1), c = MathF.Cos(a), s = MathF.Sin(a);
                (right[i], forward[i]) = (right[i] * c + forward[i] * s, forward[i] * c - right[i] * s);
            }
        return new(group, index, mirrored, points, widths, thick, forward, right, arc, ring, control, shape);
    }

    // Moves a line out of the head and body. The push is spread over the points beside it, because
    // pushing point by point leaves a corner where the line first touches.
    static void Clear(V[] line, BodyMetrics m, HairBarrier body, float thickness)
    {
        int n = line.Length - 1;
        float room = .008f + thickness * .45f;
        // A strand passes in front of the shoulder or behind it, as a whole.
        bool front = body.Before(line);
        V Outside(V p, float t)
        {
            // Roots may sit just under the scalp's surface.
            float over = float.Lerp(.002f, .003f + thickness * .5f, HairGenerator.Smooth(t / .15f));
            return body.Outside(HairGenerator.PushOutsideSkull(p, m, over), front, room * HairGenerator.Smooth(t / .3f));
        }
        var push = new V[n + 1];
        bool any = false;
        for (int i = 0; i <= n; i++)
        {
            push[i] = Outside(line[i], (float)i / n) - line[i];
            any |= push[i].LengthSquared() > 1e-10f;
        }
        if (!any) return;
        // What the chest or the back holds off hangs straight down from there. It does not turn in again underneath.
        for (int i = 1; i <= n; i++)
            if (line[i].Y < line[i - 1].Y && line[i].Y < m.NeckY + .04f && MathF.Abs(push[i].Z) < MathF.Abs(push[i - 1].Z))
                push[i].Z = float.Lerp(push[i].Z, push[i - 1].Z, .995f);
        // Hair starts to give way above the place that holds it off, and keeps clear below it.
        var next = new V[n + 1];
        for (int pass = 0; pass < 14; pass++)
        {
            for (int i = 0; i <= n; i++)
            {
                V even = (push[Math.Max(0, i - 1)] + push[Math.Min(n, i + 1)]) * .25f + push[i] * .5f;
                next[i] = i == n ? push[i] : even;
            }
            (push, next) = (next, push);
        }
        for (int i = 0; i <= n; i++) line[i] = Outside(line[i] + push[i], (float)i / n);
        // The last push can bring back a slight corner. Even it out where the line hangs free.
        for (int pass = 0; pass < 3; pass++)
            for (int i = n / 4 + 1; i < n; i++)
                line[i] = Outside(V.Lerp(line[i], (line[i - 1] + line[i + 1]) / 2, .4f), (float)i / n);
    }

    // The way each ring faces. It is carried along the strand, so it can never flip, and leans
    // towards facing away from the head where there is a clear way to do that.
    static (V[] Forward, V[] Right) Frames(V[] points, BodyMetrics m)
    {
        int n = points.Length - 1;
        var forward = new V[n + 1]; var right = new V[n + 1];
        V last = default, before = -V.UnitY;
        for (int i = 0; i <= n; i++)
        {
            V tangent = points[Math.Min(n, i + 1)] - points[Math.Max(0, i - 1)];
            tangent = tangent.LengthSquared() > 1e-12f ? V.Normalize(tangent) : before;
            V away = points[i] - m.SkullCenter;
            if (away.Y < 0) away.Y *= .25f;
            away = away.LengthSquared() > 1e-8f ? V.Normalize(away) : V.UnitZ;
            V want = away - tangent * V.Dot(away, tangent);
            float sure = want.Length();
            V f;
            if (i == 0) f = sure > .05f ? want / sure : Square(tangent);
            else
            {
                f = V.Transform(last, SpringSolver.FromToRotation(before, tangent));
                f -= tangent * V.Dot(f, tangent);
                f = f.LengthSquared() > 1e-8f ? V.Normalize(f) : Square(tangent);
                if (sure > .05f)
                {
                    want /= sure;
                    float turn = MathF.Atan2(V.Dot(V.Cross(f, want), tangent), V.Dot(f, want));
                    turn = Math.Clamp(turn * MathF.Min(1, sure * 1.5f), -.3f, .3f);
                    f = V.Transform(f, Quaternion.CreateFromAxisAngle(tangent, turn));
                }
            }
            forward[i] = f; right[i] = V.Normalize(V.Cross(f, tangent));
            last = f; before = tangent;
        }
        return (forward, right);
        static V Square(V t) => V.Normalize(V.Cross(t, MathF.Abs(t.Y) < .9f ? V.UnitY : V.UnitX));
    }

    // Around a ring from its left edge over the front to the right edge and back behind, in half widths
    // and half thicknesses.
    static readonly Dictionary<string, Vector2[]> Rings = new()
    {
        ["soft"] = [new(-1, 0), new(-.62f, .74f), new(0, 1), new(.62f, .74f), new(1, 0), new(.56f, -.42f), new(0, -.55f), new(-.56f, -.42f)],
        ["round"] = [new(-1, 0), new(-.707f, .707f), new(0, 1), new(.707f, .707f), new(1, 0), new(.707f, -.707f), new(0, -1), new(-.707f, -.707f)],
        ["ridge"] = [new(-1, 0), new(-.42f, .4f), new(0, 1.3f), new(.42f, .4f), new(1, 0), new(.5f, -.3f), new(0, -.4f), new(-.5f, -.3f)],
        ["flat"] = [new(-1, 0), new(-.75f, .42f), new(0, .5f), new(.75f, .42f), new(1, 0), new(.75f, -.22f), new(0, -.26f), new(-.75f, -.22f)]
    };
    static readonly float[] Across = [0, .2f, .5f, .8f, 1, .8f, .5f, .2f];
    internal const int Sides = 8;

    // One closed lock: rings joined into a tube, with a single point at each end. Returns its first vertex.
    static int AddLock(MeshBuilder mesh, Lock l, BodyMetrics m, int head, Chain? chain)
    {
        var section = Rings[l.Shape.Section];
        int first = mesh.Vertices.Count, n = l.Points.Length - 1;
        float left = l.Index % 4 * .25f + .004f, wide = .242f;
        // A strand that comes to a point ends in the point itself, not in a tiny ring.
        for (int i = 0; i <= n; i++)
        {
            float t = (float)i / n, hw = MathF.Max(.0004f, l.Widths[i] / 2), ht = MathF.Max(.0003f, l.Thick[i] / 2);
            V f = l.Forward[i], r = l.Right[i], p = l.Points[i];
            // On the head a flat strand lifts at both edges and cuts into its neighbours. Bend it around the skull.
            float near = 1 - HairGenerator.Smooth((Out(p, m) - 1.12f) / .35f);
            float bend = MathF.Min(hw * hw * .62f / m.SkullRx, hw * .5f) * near;
            var corner = new V[Sides];
            for (int j = 0; j < Sides; j++) corner[j] = r * (section[j].X * hw) + f * (section[j].Y * ht - bend * section[j].X * section[j].X);
            for (int j = 0; j < Sides; j++)
            {
                V along = corner[(j + 1) % Sides] - corner[(j + Sides - 1) % Sides];
                V normal = f * V.Dot(along, r) - r * V.Dot(along, f);
                Vertex(p + corner[j], normal, left + wide * Across[j], t, l.Arc[i]);
            }
        }
        for (int i = 0; i < n; i++)
            for (int j = 0; j < Sides; j++)
            {
                int a = first + i * Sides, b = a + Sides, next = (j + 1) % Sides;
                mesh.AddQuad(a + j, b + j, b + next, a + next);
            }
        V start = V.Normalize(l.Points[1] - l.Points[0]), end = V.Normalize(l.Points[n] - l.Points[n - 1]);
        int root = Vertex(l.Points[0] - start * .001f, -start + l.Forward[0], left + wide / 2, 0, 0);
        int tip = Vertex(l.Points[n] + end * MathF.Min(.004f, .0008f + l.Thick[n]), end + l.Forward[n], left + wide / 2, 1, l.Length);
        for (int j = 0; j < Sides; j++)
        {
            int next = (j + 1) % Sides, last = first + n * Sides;
            mesh.AddTri(root, first + j, first + next);
            mesh.AddTri(last + j, tip, last + next);
        }
        return first;

        int Vertex(V p, V normal, float u, float t, float arc)
        {
            var uv = new Vector2(u, t);
            if (chain == null) return mesh.AddVertex(p, normal, uv, head);
            // Every point rides the joint above it, shared smoothly with the joints on either side.
            int count = chain.Bones.Length;
            float at = (arc / MathF.Max(chain.Length, l.Length) - chain.Held) / (1 - chain.Held) * count;
            if (at <= -1) return mesh.AddVertex(p, normal, uv, head);
            at = MathF.Min(at, count - .5f);
            int k = (int)MathF.Floor(at);
            float x = at - k;
            int Bone(int i) => i < 0 ? head : chain.Bones[Math.Min(i, count - 1)];
            int b0 = Bone(k - 1), b1 = Bone(k), b2 = Bone(k + 1);
            float w0 = .5f * (1 - x) * (1 - x), w2 = .5f * x * x, w1 = 1 - w0 - w2;
            if (b1 == b0) { w1 += w0; w0 = 0; b0 = b1; }
            if (b2 == b1) { w1 += w2; w2 = 0; }
            return mesh.AddVertex(p, normal, uv, b1, w1, w0 > 0 ? b0 : 0, w0, w2 > 0 ? b2 : 0, w2);
        }
    }

    static readonly string[] Sectors = ["F", "FL", "L", "BL", "B", "BR", "R", "FR"];

    // Strands hanging on the same eighth of the head swing together. Naming a chain after its place
    // keeps recorded movement on the right bones while strands are added and removed.
    static Chain?[] AddChains(Rig rig, HairGroup group, List<Lock> locks, BodyMetrics m)
    {
        var result = new Chain?[locks.Count];
        var bounce = group.Bounce;
        if (bounce.Joints == 0 || locks.Count == 0) return result;
        int Place(Lock l)
        {
            V middle = default;
            for (int i = l.Points.Length / 2; i < l.Points.Length; i++) middle += l.Points[i] - m.SkullCenter;
            if (group.Bounce.Together) return group.Mirror && l.Mirrored ? 101 : 100;
            return ((int)MathF.Round(MathF.Atan2(middle.X, middle.Z) / (MathF.PI / 4)) + 8) % 8;
        }
        foreach (var part in locks.Select((l, i) => (Lock: l, At: i)).GroupBy(x => Place(x.Lock)).OrderBy(g => g.Key))
        {
            var all = part.ToArray();
            float longest = all.Max(x => x.Lock.Length);
            // Short strands ride along on the upper joints of the chain the long ones make.
            var leaders = all.Where(x => x.Lock.Length >= longest * .75f).Select(x => x.Lock).ToArray();
            float length = leaders.Average(l => l.Length);
            V Middle(float share) => leaders.Aggregate(V.Zero, (sum, l) => sum + l.At(share)) / leaders.Length;
            float held = bounce.Held ?? leaders.Average(l => Rests(l, m));
            int joints = bounce.Joints;
            string name = $"{Mark}_{group.Id}_{(part.Key >= 100 ? part.Key == 100 ? "all" : "allM" : Sectors[part.Key])}";
            var names = new string[joints]; var ids = new int[joints];
            string parent = "head";
            V from = m.Bone("head");
            float lying = 0, ahead = 0;
            for (int k = 0; k < joints; k++)
            {
                V at = Middle(held + (1 - held) * k / joints);
                names[k] = $"{name}_{k}"; ids[k] = rig.Base.Count;
                rig.Base.Add(new Joint(names[k], parent, at - from));
                rig.Rest[names[k]] = at;
                (parent, from) = (names[k], at);
                V end = Middle(held + (1 - held) * (k + 1f) / joints);
                lying += (1 - HairGenerator.Smooth((Out(end, m) - 1.2f) / .4f)) / joints;
                ahead += (end.Z - m.SkullCenter.Z) / joints;
            }
            // Hair in front of the ears goes by the name of the generated side locks: the solver then does
            // not push it back over the shoulder, and in VTuber programs the face holds it off.
            bool front = ahead > 0;
            rig.Springs.Add(new SpringChain
            {
                Name = front ? "hair_side" + name[4..] : name, Bones = names, Radius = .012f, MaxAngle = 32,
                // Hair that lies on the head is held up by it. With its full weight a fringe would sink into the brow.
                Stiffness = MathF.Min(1, bounce.Stiffness * (1 + .5f * lying)), Drag = bounce.Drag, Gravity = bounce.Gravity * (1 - .85f * lying)
            });
            var chain = new Chain(ids, length, held);
            foreach (var x in all) result[x.At] = chain;
        }
        return result;
    }

    // The share of a strand that lies on the head before it hangs free.
    static float Rests(Lock l, BodyMetrics m)
    {
        for (int i = 0; i < l.Points.Length; i++)
            if (Out(l.Points[i], m) > 1.38f || l.Points[i].Y < m.SkullCenter.Y - .2f * m.SkullRy)
                return Math.Clamp((float)i / (l.Points.Length - 1), .12f, .6f);
        return .6f;
    }
}

// How far the body and the clothes reach forward and back, measured in upright cells across the
// shoulders and down to the thighs. Hair outside it keeps off them without being thrown wide.
internal sealed class HairBarrier
{
    const float Cell = .012f;
    readonly int Columns;
    // The arms are straight out while hair is made and down in every pose, so they do not count.
    readonly float bottom, Wide;
    readonly int rows;
    readonly float[] front, back;

    public HairBarrier(Rig rig, BodyMetrics m)
    {
        bottom = m.KneeY; Wide = m.ShoulderX + .03f;
        Columns = (int)(Wide * 2 / Cell) + 1;
        rows = (int)((m.NeckY + .05f - bottom) / Cell) + 1;
        front = new float[rows * Columns]; back = new float[rows * Columns];
        Array.Fill(front, float.MinValue); Array.Fill(back, float.MaxValue);
        foreach (var part in rig.Parts)
        {
            if (Export.InferMaterialGroup(part) is not ("Skin" or "Outfit") || part.Name.StartsWith("face", StringComparison.Ordinal)) continue;
            // The mesh as it was built, whatever the sliders have done to it since.
            var at = part.Original.Length == part.Vertices.Length ? part.Original : part.Vertices;
            for (int i = 0; i < part.Indices.Length; i += 3) Cover(at[part.Indices[i]], at[part.Indices[i + 1]], at[part.Indices[i + 2]]);
        }
        // Even out the cells, so hair resting on a frill or a seam does not copy it.
        for (int pass = 0; pass < 2; pass++) { Soften(front, float.MinValue); Soften(back, float.MaxValue); }
    }
    void Cover(V a, V b, V c)
    {
        V low = V.Min(a, V.Min(b, c)), high = V.Max(a, V.Max(b, c));
        int r0 = Math.Max(0, (int)MathF.Ceiling((low.Y - bottom) / Cell - .5f)), r1 = Math.Min(rows - 1, (int)MathF.Floor((high.Y - bottom) / Cell + .5f));
        int c0 = Math.Max(0, (int)MathF.Ceiling((low.X + Wide) / Cell - .5f)), c1 = Math.Min(Columns - 1, (int)MathF.Floor((high.X + Wide) / Cell + .5f));
        for (int r = r0; r <= r1; r++)
            for (int k = c0; k <= c1; k++)
            {
                int i = r * Columns + k;
                front[i] = MathF.Max(front[i], high.Z); back[i] = MathF.Min(back[i], low.Z);
            }
    }
    void Soften(float[] map, float empty)
    {
        var was = map.ToArray();
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < Columns; c++)
            {
                if (was[r * Columns + c] == empty) continue;
                float sum = 0; int count = 0;
                for (int y = Math.Max(0, r - 1); y <= Math.Min(rows - 1, r + 1); y++)
                    for (int x = Math.Max(0, c - 1); x <= Math.Min(Columns - 1, c + 1); x++)
                        if (was[y * Columns + x] is var v && v != empty) { sum += v; count++; }
                map[r * Columns + c] = sum / count;
            }
    }
    // The body's reach at a place, blended between cells. False beside and above it.
    bool Reach(V p, out float ahead, out float behind)
    {
        ahead = behind = 0;
        float y = (p.Y - bottom) / Cell, x = (p.X + Wide) / Cell;
        int r = (int)MathF.Floor(y), c = (int)MathF.Floor(x);
        if (r < 0 || c < 0 || r >= rows - 1 || c >= Columns - 1) return false;
        float total = 0;
        for (int k = 0; k < 4; k++)
        {
            int i = (r + k / 2) * Columns + c + k % 2;
            if (front[i] == float.MinValue) continue;
            float w = (k / 2 == 0 ? 1 - (y - r) : y - r) * (k % 2 == 0 ? 1 - (x - c) : x - c);
            ahead += front[i] * w; behind += back[i] * w; total += w;
        }
        if (total < .001f) return false;
        ahead /= total; behind /= total;
        return true;
    }
    // Where the strand first meets the shoulder decides, with a preference for the back.
    public bool Before(V[] line)
    {
        foreach (var p in line) if (Reach(p, out float ahead, out float behind) && p.Z > behind && p.Z < ahead) return p.Z > float.Lerp(behind, ahead, .55f);
        return false;
    }
    public V Outside(V p, bool before, float room)
    {
        if (!Reach(p, out float ahead, out float behind)) return p;
        // Towards the arm the body fades out, so hair at the edge of the shoulder is not held by a cliff.
        float near = HairGenerator.Smooth((Wide - MathF.Abs(p.X)) / .04f), middle = (ahead + behind) / 2;
        ahead = float.Lerp(middle, ahead + room, near); behind = float.Lerp(middle, behind - room, near);
        return p.Z >= ahead || p.Z <= behind ? p : p with { Z = before ? ahead : behind };
    }
}

// Between head units and metres on the character at rest.
public static class HairSpace
{
    public static V ToHead(BodyMetrics m, V p) { p -= m.SkullCenter; return new(p.X / m.SkullRx, p.Y / m.SkullRy, p.Z / m.SkullRz); }
    public static V ToBody(BodyMetrics m, V p) => m.SkullCenter + new V(p.X * m.SkullRx, p.Y * m.SkullRy, p.Z * m.SkullRz);
}
