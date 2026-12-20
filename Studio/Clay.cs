namespace Studio;

// Sample a smooth union of simple volumes. A vertex in each intersected grid cell
// and a quad around each crossing edge form one editable surface, including seams.
public sealed record Figure(float Height = 1.72f, float Head = 1, float Build = 1, float Shoulders = 1, float Legs = 1)
{
    public float Waist { get; init; } = 1;
    public float Hips { get; init; } = 1;
    public float Chest { get; init; } = 1;
    public float Thighs { get; init; } = 1;
    public float Arms { get; init; } = 1;
    public float BustDepth { get; init; } = 1;
    public float SeatDepth { get; init; } = 1;
    public float Calves { get; init; } = 1;

    public static Figure Iris => new(1.74f, .88f, .95f, .94f, 1.08f)
    {
        Chest = 1.04f, BustDepth = 1.6f, Waist = .94f, Hips = 1.13f,
        SeatDepth = 1.18f, Thighs = 1.15f, Arms = .97f, Calves = 1.05f
    };

    public float Hip => .89f * Legs;
    public float Bust => Hip + .39f;
    public float Span => .192f * Shoulders;
    public float Skull => Bust + .125f + .147f * Head;
    public float Scale => Height / (Skull + .161f * Head);
    static float Join(float a, float b, float r)
    {
        float t = Math.Max(r - Math.Abs(a - b), 0);
        return Math.Min(a, b) - t * t / (4 * r);
    }
    static float Orb(V p, float x, float y, float z, float w, float h, float d)
    {
        V u = (p - new V(x, y, z)) / new V(w, h, d);
        return (u.Length() - 1) * Math.Min(w, Math.Min(h, d));
    }
    static float Limb(V p, V a, V b, float ra, float rb)
    {
        V direction = b - a;
        float t = Math.Clamp(V.Dot(p - a, direction) / direction.LengthSquared(), 0, 1);
        return V.Distance(p, a + direction * t) - float.Lerp(ra, rb, t);
    }
    static float Smooth(float from, float to, float value)
    {
        float t = Math.Clamp((value - from) / (to - from), 0, 1);
        return t * t * (3 - 2 * t);
    }
    static float Bell(float t) => MathF.Exp(-t * t);
    static float HeadShape(V p)
    {
        p.X = Math.Abs(p.X);
        // Lift the underside behind the chin, keeping fullness under the eyes.
        float earY = p.Y;
        p.Y -= .015f * (1 - Smooth(-.043f, .081f, p.Z)) * Smooth(.052f, .13f, -p.Y);
        float lower = Math.Clamp(-p.Y / .147f, 0, 1);
        float jaw = lower * lower;
        float width = .132f - .015f * jaw - .034f * Smooth(.075f, .15f, -p.Y);
        float d = Orb(p, 0, 0, -.009f + .096f * jaw * lower,
            width, p.Y < 0 ? .147f : .161f, .137f - .038f * jaw);
        p.Y = earY;
        return Join(d, Orb(p, .129f + .14f * p.Y, -.024f, -.006f,
            .016f, .036f, .021f), .005f);
    }
    // Apply fine relief on the sampled surface so shallow details survive the
    // coarser full-body grid. Coordinates are local to the unscaled head.
    static float Relief(V p)
    {
        if (p.Z <= .045f || p.Y < -.162f || p.Y > .12f) return 0;
        float x = Math.Abs(p.X);
        float Patch(float cx, float cy, float w, float h) =>
            Bell((x - cx) / w) * Bell((p.Y - cy) / h);
        float depth = -.006f * Patch(.052f, -.016f, .037f, .021f)
            + .003f * Patch(.052f, .019f, .043f, .018f)
            + .006f * Patch(.062f, -.051f, .039f, .029f)
            + .007f * Patch(0, -.036f, .015f, .036f)
            + .010f * Patch(0, -.059f, .017f, .014f)
            + .006f * Patch(0, -.093f, .034f, .011f)
            - .003f * Patch(0, -.11f, .027f, .009f)
            + .002f * Patch(0, -.13f, .03f, .013f);
        return depth * Smooth(.045f, .095f, p.Z);
    }
    static V DetailHead(V p)
    {
        p.Z += Relief(p);
        // Project the outer rim and recess the bowl of each ear. Tilt the
        // recess forward toward the cheek so it reads in three-quarter view.
        float x = Math.Abs(p.X);
        if (x > .112f && Math.Abs(p.Z) < .04f && Math.Abs(p.Y + .024f) < .052f)
        {
            float t = (p.Y + .021f) / .031f;
            float s = (p.Z + .005f + .005f * t) / .019f;
            float radius = MathF.Sqrt(s * s + t * t);
            float rim = .004f * Bell((radius - .78f) / .22f);
            float bowl = .010f * Bell(radius / .55f);
            float fold = .003f * Bell((s + .22f - .23f * t) / .19f) * Bell(t / .6f);
            float inset = (rim + fold - bowl) * Smooth(.118f, .138f, x);
            p.X += Math.Sign(p.X) * inset;
            p.Z += .35f * inset;
        }
        return p;
    }
    float Body(V p)
    {
        p.X = Math.Abs(p.X);
        float h = Hip, y = Bust, b = Build, s = Span;
        // Blend the collar into the neck before adding the head. Otherwise
        // the wide shoulder blend can bridge the air below a small chin.
        float neck = Limb(p, new(0, y + .015f, -.009f), new(0, Skull - .087f * Head, -.03f), .054f * b, .041f);
        float d = Orb(p, 0, y - .097f, 0, .17f * b, .172f, .108f * b);
        d = Join(d, Orb(p, 0, h + .145f, 0, .123f * b, .191f, .089f * b), .038f);
        d = Join(d, Orb(p, 0, h + .006f, -.01f, .168f * b, .127f, .111f * b), .035f);
        d = Join(d, Limb(p, new(.046f, y, .002f), new(s, y - .017f, 0), .066f * b, .066f * b), .036f);
        d = Join(d, neck, .033f);
        d = Join(d, HeadShape((p - new V(0, Skull, 0)) / Head) * Head, .012f);
        d = Join(d, Limb(p, new(s, y - .017f, 0), new(s + .27f, y - .018f, 0), .063f * b, .042f * b), .029f);
        d = Join(d, Limb(p, new(s + .266f, y - .018f, 0), new(s + .514f, y - .018f, .006f), .045f * b, .026f * b), .02f);
        d = Join(d, Orb(p, s + .579f, y - .018f, .004f, .088f, .026f, .051f), .016f);
        d = Join(d, Limb(p, new(s + .55f, y - .022f, .031f), new(s + .595f, y - .034f, .069f), .02f, .014f), .01f);
        float x = .097f * b, k = .51f * h;
        d = Join(d, Limb(p, new(x, h - .015f, -.007f), new(x + .012f, k, .016f), .082f * b, .052f * b), .032f);
        d = Join(d, Limb(p, new(x + .012f, k, .016f), new(x + .018f, .085f, 0), .051f * b, .033f * b), .024f);
        d = Join(d, Orb(p, x + .015f, k - .131f, -.013f, .055f * b, .124f, .057f * b), .02f);
        if (p.Y > .16f) return d;
        // Heel under the ankle, instep sloping down towards the ball of
        // the foot and a slightly raised inner arch between contact patches.
        float axis = x + .018f;
        float heel = Orb(p, axis, .04f, -.012f, .038f * b, .05f, .056f);
        float instep = Orb(p, axis, .049f - .3f * (p.Z - .04f), .04f, .041f * b, .033f, .092f);
        float toes = Orb(p, axis - .005f, .022f, .113f, .051f * b, .029f, .077f);
        float foot = Join(Join(heel, instep, .023f), toes, .022f);
        float arch = .015f * Bell((p.Z - .046f) / .037f) * Smooth(-.024f, .02f, axis - p.X);
        return Math.Max(arch - p.Y, Join(d, foot, .019f));
    }
    // Shape the joined surface without changing its connectivity. Fade each
    // adjustment out at neighbouring landmarks, preserving hands and feet.
    V ShapeBody(V p)
    {
        float x = Math.Abs(p.X), y = p.Y - Hip, arm = x - Span;
        float alongArm = Smooth(-.06f, .065f, arm) * (1 - Smooth(.42f, .514f, arm))
            * (1 - Smooth(.09f, .15f, Math.Abs(y - .372f)));
        float upper = Smooth(.155f, .295f, y) * (1 - Smooth(.31f, .435f, y))
            * (1 - Smooth(-.082f, .04f, arm));
        float waist = Smooth(.01f, .157f, y) * (1 - Smooth(.157f, .282f, y));
        float pelvis = Smooth(-.49f * Hip, -.035f, y) * (1 - Smooth(.01f, .157f, y));
        float thigh = Smooth(-.49f * Hip, -.19f * Hip, y) * (1 - Smooth(-.14f * Hip, .015f, y));

        float width = 1 + waist * (.95f * Waist - 1) + upper * (Chest - 1)
            + pelvis * (HipWidth - 1) - .054f * Bell((y - .015f) / .064f);
        float depth = 1 + waist * (.94f * Waist - 1) + upper * (1.09f * Chest - 1)
            + pelvis * (.66f * (Hips - 1) + .06f);
        p.X *= width;
        p.Z *= depth;
        p.Z += .012f * upper - .009f * pelvis;
        float front = Smooth(.012f, .09f, p.Z);
        float dx = (x / Build - .078f) / .094f, dy = (y - .269f) / .093f;
        // Round the front with a gentle arc, fading to a flat slope at the rim.
        float r2 = Math.Min(1, dx * dx + dy * dy);
        float chest = (1 - r2) * (1 - r2 * r2) * (1 - Smooth(.31f, .375f, y));
        float collar = Bell((y - .374f - .11f * x) / .014f) * Bell((x - .09f) / .078f);
        p.Z += front * (.043f * BustDepth * Chest * chest + .006f * collar);

        // Separate the side profile from the width of the pelvis. Round the
        // seat into the upper thigh and let the waist curve forward at the back.
        float rear = Smooth(.02f, .086f, -p.Z);
        float seat = Bell((x / Build - .081f) / .079f) * Bell((y + .043f) / .091f)
            * Smooth(-.23f, -.14f, y) * (1 - Smooth(.04f, .13f, y));
        p.Z += rear * (.009f * waist - .024f * SeatDepth * seat);

        // Keep the inner thighs apart even at the widest setting.
        float fullness = thigh * (1.11f * Thighs - 1);
        float axis = .097f * Build + .012f * Math.Clamp(-y / (.49f * Hip), 0, 1);
        p.X += Math.Sign(p.X) * (x - axis) * fullness * Smooth(0, .052f * Build, x);
        p.Z += fullness * p.Z + .007f * thigh;

        // The front of the knee sits above the shin. Widen the calf around
        // its own axis, leaving the knee and ankle fixed.
        float knee = .51f * Hip;
        float shin = Math.Clamp((knee - p.Y) / (knee - .085f), 0, 1);
        float calf = Smooth(.025f, .34f, shin) * (1 - Smooth(.37f, .91f, shin));
        float gain = (Calves - 1) * calf;
        p.X += gain * (p.X - Math.Sign(p.X) * (.097f * Build + .012f + .006f * shin));
        p.Z += gain * (p.Z + .01f) + .006f * front * Bell((p.Y - knee) / .038f);

        float muscle = alongArm * (Arms * (.9f + .12f * Bell((arm - .125f) / .085f)
            + .17f * Bell((arm - .336f) / .069f)) - 1);
        p.Y += (y - .372f) * muscle;
        p.Z *= 1 + muscle;
        return p;
    }
    float HipWidth => 1.045f * Hips;
    // Give the face smaller brush targets without quadrupling the entire body.
    // Both sides of a split edge share its midpoint. A short triangle band joins
    // those edges to the original quads at the neck.
    void RefineHead(Prop mesh)
    {
        float cut = Skull - .175f * Head;
        var points = mesh.Points;
        var midpoints = new Dictionary<(int, int), int>();
        var refined = new List<int[]>();
        foreach (var f in mesh.Faces)
        {
            if (f.All(i => points[i].Y <= cut)) { refined.Add(f); continue; }
            var mids = new int[4];
            for (int k = 0; k < 4; k++)
            {
                int a = f[k], b = f[(k + 1) % 4];
                if (points[a].Y <= cut || points[b].Y <= cut) { mids[k] = -1; continue; }
                var edge = (Math.Min(a, b), Math.Max(a, b));
                if (!midpoints.TryGetValue(edge, out int id))
                {
                    midpoints[edge] = id = points.Count;
                    points.Add((points[a] + points[b]) * .5f);
                }
                mids[k] = id;
            }
            if (mids.All(i => i < 0)) { refined.Add(f); continue; }
            int center = points.Count;
            points.Add(f.Aggregate(V.Zero, (sum, i) => sum + points[i]) * .25f);
            bool whole = !mids.Contains(-1);
            for (int k = 0; k < 4; k++)
            {
                int a = f[k], b = f[(k + 1) % 4];
                if (whole) refined.Add([a, mids[k], center, mids[(k + 3) % 4]]);
                else if (mids[k] < 0) refined.Add([a, b, center]);
                else
                {
                    refined.Add([a, mids[k], center]);
                    refined.Add([mids[k], b, center]);
                }
            }
        }
        mesh.Faces = refined;
        var links = mesh.Neighbors();
        var source = points.ToArray();
        for (int i = 0; i < source.Length; i++)
            if (source[i].Y > cut)
                points[i] = V.Lerp(source[i], links[i].Aggregate(V.Zero, (sum, j) => sum + source[j]) / links[i].Count, .65f);
    }
    public Prop Create(bool headOnly = false)
    {
        var p = headOnly ? SurfaceNet.Make(.21f, -.2f, .2f, .21f, .005f, HeadShape) :
            SurfaceNet.Make(1.01f, -.05f, Skull + .161f * Head + .046f, .26f, .016f, Body);
        p.Name = headOnly ? "Head study" : "Figure";
        if (!headOnly) RefineHead(p);
        for (int i = 0; i < p.Points.Count; i++)
        {
            V v = p.Points[i];
            if (headOnly) v = DetailHead(v);
            else
            {
                v = ShapeBody(v);
                if (v.Y > Skull - .17f * Head)
                {
                    var center = new V(0, Skull, 0);
                    v = center + Head * DetailHead((v - center) / Head);
                }
                v *= Scale;
            }
            p.Points[i] = v;
        }
        if (!headOnly) p.Blueprint = this;
        p.Smooth = true;
        p.InitializePortrait();
        return p;
    }
    public List<Joint> Skeleton()
    {
        var joints = new List<Joint>();
        var pos = new Dictionary<string, V> { { "", default } };
        void Add(string n, string parent, V v)
        {
            joints.Add(new(n, parent, (v - pos[parent]) * Scale)); pos[n] = v;
        }
        Add("root", "", default); Add("hips", "root", new(0, Hip, 0));
        Add("spine", "hips", new(0, Hip + .13f, 0)); Add("chest", "spine", new(0, Bust - .12f, 0));
        Add("neck", "chest", new(0, Bust + .055f, 0)); Add("head", "neck", new(0, Skull - .1f * Head, 0));
        foreach (int sign in new[] { 1, -1 })
        {
            string side = sign == 1 ? "left" : "right";
            float y = Bust - .018f, x = .097f * Build;
            // The collarbone runs from beside the breastbone out to the arm. Turning it lifts the
            // whole shoulder, which is what keeps a raised arm from sinking into the body.
            Add(side + "Shoulder", "chest", new(sign * .03f, Bust + .005f, 0));
            Add(side + "UpperArm", side + "Shoulder", new(sign * Span, y, 0));
            Add(side + "LowerArm", side + "UpperArm", new(sign * (Span + .27f), y, 0));
            Add(side + "Hand", side + "LowerArm", new(sign * (Span + .514f), y, .006f));
            Add(side + "UpperLeg", "hips", new(sign * x * HipWidth, Hip, -.009f));
            Add(side + "LowerLeg", side + "UpperLeg", new(sign * (x + .012f), .51f * Hip, .016f));
            Add(side + "Foot", side + "LowerLeg", new(sign * (x + .018f), .085f, 0));
        }
        return joints;
    }
    // How many times the fitted weights are evened out. Ten clears most creases at shoulders, hips
    // and neck. More passes smooth further but thin the joints when they bend; there is no
    // sweet spot, so this is a middle value.
    public const int Evening = 10;
    public Skin Bind(Prop p, Rig rig)
    {
        var skin = Skin.Bind(p, rig);
        // Blend at the anatomical hinge, keeping the shafts of limbs rigid.
        for (int i = 0; i < p.Points.Count; i++)
        {
            var v = p.Points[i] / Scale;
            // A point on the centre line belongs to both sides equally, so the two halves of
            // the body get mirror-image weights.
            if (Math.Abs(v.X) < 1e-4f)
            {
                var both = Rule(v, "left").ToMix();
                foreach (var (joint, share) in Rule(v, "right").ToMix()) both[joint] = both.GetValueOrDefault(joint) + share;
                skin.Weights[i] = Influence.From(both);
            }
            else skin.Weights[i] = Rule(v, v.X > 0 ? "left" : "right");
        }
        Influence Rule(V v, string side)
        {
            float x = Math.Abs(v.X), y = v.Y;
            // Keep the full face rigid, including the lips and chin, while
            // still letting the narrower neck bend below the jaw.
            float jaw = Smooth(.034f, .084f, v.Z) * Smooth(Skull - .22f * Head, Skull - .155f * Head, y);
            Influence Mix(string a, string b, float t, float radius)
            {
                float u = Math.Clamp(.5f + .5f * t / radius, 0, 1);
                return new(Array.IndexOf(skin.Names, a), Array.IndexOf(skin.Names, b), u * u * (3 - 2 * u));
            }
            // The top of the shoulder and the outer chest follow the collarbone, fading out toward
            // the breastbone, below the armpit and where the neck begins. It stays clear of the centre
            // line, where a point would otherwise have to choose between the two collarbones.
            float collar = Smooth(Math.Max(.04f, Span - .16f), Span - .075f, x) * Smooth(Bust - .27f, Bust - .06f, y) * (1 - Smooth(Bust + .015f, Bust + .10f, y));
            var rule = Region();
            if (collar <= 0 || x > Span - .075f && Math.Abs(y - Bust + .018f) < .104f) return rule;
            var mix = rule.ToMix().ToDictionary(m => m.Key, m => m.Value * (1 - collar));
            int shoulder = Array.IndexOf(skin.Names, side + "Shoulder");
            mix[shoulder] = mix.GetValueOrDefault(shoulder) + collar;
            return Influence.From(mix);
            Influence Region() => x > Span - .075f && Math.Abs(y - Bust + .018f) < .104f ?
                x > Span + .4f ? Mix(side + "LowerArm", side + "Hand", x - Span - .514f, .042f) :
                x > Span + .14f ? Mix(side + "UpperArm", side + "LowerArm", x - Span - .27f, .075f) :
                Mix(side + "Shoulder", side + "UpperArm", x - Span, .079f) :
                y < .23f ? Mix(side + "Foot", side + "LowerLeg", y - .085f, .047f) :
                y < .65f * Hip ? Mix(side + "LowerLeg", side + "UpperLeg", y - .51f * Hip, .087f) :
                y < Hip + .05f ? HipWeight() :
                y < Hip + .19f ? Mix("hips", "spine", y - Hip - .13f, .08f) :
                y < Bust ? Mix("spine", "chest", y - Bust + .12f, .083f) :
                y < Bust + .10f && jaw == 0 ? Mix("chest", "neck", y - Bust - .055f, .07f) :
                Mix("neck", "head", y - Skull + (.10f + .13f * jaw) * Head, .06f * Head);
            Influence HipWeight()
            {
                // Keep a gradual transition across the inner thigh even on narrow hips.
                float u = Math.Clamp(x / Math.Max(.104f, .105f * Build * HipWidth), 0, 1);
                float drop = .148f * (1 - u * u * (3 - 2 * u));
                return Mix(side + "UpperLeg", "hips", y - Hip + .035f + drop, .116f);
            }
        }
        // The rules above give each point two joints and change abruptly where regions meet
        // (armpit, top of the shoulder, groin, base of the neck). Evening them out lets those
        // points share up to four joints, so the surface stretches instead of creasing. Only the
        // trunk, shoulders, hips and neck are evened: elbows, knees, wrists, ankles and the top of
        // the head already bend as intended, and widening their blends would only cost them volume.
        skin.Relax(p, Evening, only: i =>
        {
            var v = p.Points[i] / Scale;
            return v.Y > .65f * Hip && Math.Abs(v.X) < Span + .14f && v.Y < Skull - .06f * Head;
        });
        return skin;
    }
}

static class SurfaceNet
{
    public static Prop Make(float width, float low, float high, float depth, float step, Func<V, float> field)
    {
        int nx = 2 * (int)Math.Ceiling(width / step) + 2, ny = (int)Math.Ceiling((high - low) / step) + 1, nz = 2 * (int)Math.Ceiling(depth / step) + 2;
        int layer = nx * ny;
        var values = new float[layer * nz];
        var cells = new int[values.Length]; Array.Fill(cells, -1);
        V PointAt(int x, int y, int z) => new((x - (nx - 1) * .5f) * step, low + y * step, (z - (nz - 1) * .5f) * step);
        Parallel.For(0, nz, z =>
        {
            for (int y = 0; y < ny; y++) for (int x = 0; x < nx; x++) values[x + y * nx + z * layer] = field(PointAt(x, y, z));
        });
        var mesh = new Prop();
        int[] stride = [1, nx, layer];
        ResolveDiagonals(values, nx, ny, nz, stride, step);
        V[] directions = [V.UnitX, V.UnitY, V.UnitZ];
        int[] corner = [0, 1, nx, nx + 1, layer, layer + 1, layer + nx, layer + nx + 1];
        for (int z = 0; z < nz - 1; z++) for (int y = 0; y < ny - 1; y++) for (int x = 0; x < nx - 1; x++)
        {
            int at = x + nx * y + layer * z;
            bool inside = values[at] < 0, active = false;
            for (int i = 1; i < 8; i++) if ((values[at + corner[i]] < 0) != inside) { active = true; break; }
            if (!active) continue;
            V sum = default; int count = 0;
            for (int axis = 0; axis < 3; axis++)
            {
                for (int i = 0; i < 8; i++)
                {
                    if ((i & (1 << axis)) != 0) continue;
                    int j = at + corner[i];
                    float a = values[j], b = values[j + stride[axis]];
                    if ((a < 0) == (b < 0)) continue;
                    sum += PointAt(x + (i & 1), y + ((i >> 1) & 1), z + (i >> 2)) + directions[axis] * (step * a / (a - b));
                    count++;
                }
            }
            cells[at] = mesh.Points.Count; mesh.Points.Add(sum / count);
            for (int axis = 0; axis < 3; axis++)
            {
                if ((values[at + stride[axis]] < 0) == inside) continue;
                int u = stride[(axis + 1) % 3], v = stride[(axis + 2) % 3];
                int[] face = [cells[at], cells[at - u], cells[at - u - v], cells[at - v]];
                if (!inside) Array.Reverse(face);
                mesh.Faces.Add(face);
            }
        }
        mesh.Check();
        return mesh;
    }

    // If only two opposite corners of a grid square are inside, four quads
    // would share the same edge. Fill the closer outside corner and its
    // mirror. Each change only adds interior samples, so the pass converges.
    static void ResolveDiagonals(float[] samples, int nx, int ny, int nz, int[] stride, float step)
    {
        bool filled;
        do
        {
            filled = false;
            for (int z = 0; z < nz - 1; z++)
            for (int y = 0; y < ny - 1; y++)
            for (int x = 0; x < nx - 1; x++)
            {
                int a = x + nx * (y + ny * z);
                bool inside = samples[a] < 0;
                for (int axis = 0; axis < 3; axis++)
                {
                    int b = a + stride[axis], c = a + stride[(axis + 1) % 3];
                    if ((samples[b] < 0) == inside || (samples[c] < 0) == inside) continue;
                    int d = c + stride[axis];
                    if ((samples[d] < 0) != inside) continue;
                    int close = inside ? (samples[b] < samples[c] ? b : c) : (samples[a] < samples[d] ? a : d);
                    int mirror = close + nx - 1 - 2 * (close % nx);
                    samples[close] = samples[mirror] = -.08f * step;
                    filled = true;
                    inside = samples[a] < 0;
                }
            }
        } while (filled);
    }
}
