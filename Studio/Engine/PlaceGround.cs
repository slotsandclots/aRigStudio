using System.Text.Json;
using System.Text.Json.Nodes;

namespace Studio;

// The ground of a place: a grid of heights with one material per cell. (X, Z) is the corner with the
// smallest x and z. Heights run row by row, x fastest and z rising, Columns x Rows of them; there is
// one cell fewer each way. Materials[0] is the ground's own; the others belong to paths.
// Each cell is two triangles, split from its (low x, low z) corner to its (high x, high z) corner.
public sealed record Ground(float X, float Z, float Step, int Columns, int Rows, float[] Heights, int[] Cells, string[] Materials)
{
    // The height exactly as drawn. Past the edge, it is the height at the nearest edge.
    public float HeightAt(float x, float z)
    {
        var (column, row, across, along) = Find(x, z);
        double h00 = At(column, row), h11 = At(column + 1, row + 1);
        return (float)(across >= along
            ? h00 + across * (At(column + 1, row) - h00) + along * (h11 - At(column + 1, row))
            : h00 + along * (At(column, row + 1) - h00) + across * (h11 - At(column, row + 1)));
    }

    // How steep the triangle there is, in degrees: 0 is level.
    public float SlopeAt(float x, float z)
    {
        var (column, row, across, along) = Find(x, z);
        return (float)(Math.Atan(Rise(column, row, across >= along)) * 180 / Math.PI);
    }

    public bool Contains(float x, float z) => x >= X && z >= Z && x <= X + (Columns - 1) * Step && z <= Z + (Rows - 1) * Step;

    // The steepest place on a path, in degrees, and where it is. Cells with the ground's own material don't count.
    internal (double Degrees, float X, float Z) SteepestPath()
    {
        double most = 0;
        int at = 0;
        for (int i = 0; i < Cells.Length; i++)
            if (Cells[i] != 0)
                foreach (bool half in new[] { true, false })
                    if (Rise(i % (Columns - 1), i / (Columns - 1), half) is var rise && rise > most) (most, at) = (rise, i);
        return (Math.Atan(most) * 180 / Math.PI, X + (at % (Columns - 1) + .5f) * Step, Z + (at / (Columns - 1) + .5f) * Step);
    }

    public string MaterialAt(float x, float z)
    {
        var (column, row, _, _) = Find(x, z);
        return Materials[Cells[row * (Columns - 1) + column]];
    }

    // How many metres one of a cell's triangles climbs for each metre along it. `first` is the one on the x side.
    internal double Rise(int column, int row, bool first)
    {
        double h00 = At(column, row), h11 = At(column + 1, row + 1), corner = first ? At(column + 1, row) : At(column, row + 1);
        double a = (corner - h00) / Step, b = (h11 - corner) / Step;
        return Math.Sqrt(a * a + b * b);
    }

    double At(int column, int row) => Heights[row * Columns + column];

    // The cell a point is in and how far across it the point is, from 0 to 1 each way.
    (int Column, int Row, double Across, double Along) Find(float x, float z)
    {
        double across = Math.Clamp(((double)x - X) / Step, 0, Columns - 1), along = Math.Clamp(((double)z - Z) / Step, 0, Rows - 1);
        int column = Math.Min((int)across, Columns - 2), row = Math.Min((int)along, Rows - 2);
        return (column, row, across - column, along - row);
    }
}

// Works out the ground of a place from its recipe: hills first, then paths, then level areas, which
// win. The same recipe gives the same ground on every computer, so nothing here uses the system's
// random numbers or its sine and cosine, which differ in the last digit from one to the next.
//
// Hills belong to the place, not to the ground's edges: a larger ground shows more of the same hills.
public static class PlaceGround
{
    public const int MostCells = 300;
    static readonly double[] Steps = [.05, .1, .2, .25, .5, 1, 2, 2.5, 5, 10, 20];
    static readonly string[] Fields = ["size", "at", "step", "material", "hills", "hillSize", "seed", "flat", "paths"];
    static readonly string[] FlatFields = ["at", "size", "height", "blend"], PathFields = ["points", "width", "material", "blend"];

    // `what` names the ground in messages, such as "Ground". Formulas have to be worked out already.
    public static Ground Build(JsonObject spec, string what)
    {
        PlaceFields.Check(spec, Fields, what);
        var (width, depth) = PlaceFields.Two(spec, "size", what, .5, 5000) ?? throw new InvalidDataException($"{what} needs a \"size\" in metres, such as [40, 30].");
        var (midX, midZ) = PlaceFields.Two(spec, "at", what, -10000, 10000) ?? (0, 0);
        string material = PlaceFields.Word(spec, "material", what) ?? throw new InvalidDataException($"{what} needs a \"material\", such as \"grass\".");
        double hills = PlaceFields.Number(spec, "hills", what, 0, 100) ?? 0;
        double? asked = PlaceFields.Number(spec, "hillSize", what, .2, 5000);
        ulong seed = (ulong)(PlaceFields.Whole(spec, "seed", what, 0, int.MaxValue) ?? 1);
        var pathSpecs = PlaceFields.Groups(spec, "paths", what, "path", PathFields);
        var flatSpecs = PlaceFields.Groups(spec, "flat", what, "flat area", FlatFields);

        // Unless told otherwise, cells are half a metre, or smaller where a narrow path or small hills
        // need it, but never so small that a large ground becomes heavy to draw.
        double? given = PlaceFields.Number(spec, "step", what, .05, 20);
        double step = given ?? 0;
        if (given == null)
        {
            double wanted = .5;
            foreach (var (path, name) in pathSpecs) wanted = Math.Min(wanted, Width(path, name) / 8);
            if (hills > 0 && asked != null) wanted = Math.Min(wanted, asked.Value / 12);
            double least = Math.Max(width, depth) / 240;
            step = Math.Max(Steps.LastOrDefault(s => s <= wanted, Steps[0]), Steps.FirstOrDefault(s => s >= least, Steps[^1]));
        }
        double hillSize = asked ?? Math.Max(12, step * 8);
        // The grid covers at least the size asked for, so it can reach a little past it.
        int across = Math.Max(1, (int)Math.Ceiling(width / step - 1e-6)), along = Math.Max(1, (int)Math.Ceiling(depth / step - 1e-6));
        if (across > MostCells || along > MostCells)
            throw new InvalidDataException($"{what} would be {across} x {along} cells, and the most is {MostCells} x {MostCells}. " +
                $"Use a \"step\" of at least {PropSettings.Plain(Math.Ceiling(Math.Max(width, depth) / MostCells * 100) / 100)}, or a smaller \"size\".");
        if (hills > 0 && hillSize < step * 4)
            throw new InvalidDataException($"{what} hillSize is {PropSettings.Plain(hillSize)}, too small to draw with a step of {PropSettings.Plain(step)}. " +
                $"Use {PropSettings.Plain(step * 4)} or more, or a smaller \"step\".");
        double left = midX - across * step / 2, top = midZ - along * step / 2;
        var edge = new Box(left, top, left + across * step, top + along * step);

        var flats = flatSpecs.Select(f => Flat.Read(f.Spec, f.What, step, edge)).ToArray();
        for (int i = 0; i < flats.Length; i++)
            for (int j = 0; j < i; j++)
                if (flats[i].Height != flats[j].Height && flats[i].Level.Gap(flats[j].Level) <= 0)
                    throw new InvalidDataException($"{what} flat areas {j + 1} and {i + 1} have different heights but touch, or almost do. " +
                        $"Leave more than {PropSettings.Plain(step * 2)} m between them, or give them the same \"height\".");

        var materials = new List<string> { material };
        var land = new Land(hills, hillSize, seed, flats);
        var joints = new List<Joint>();
        foreach (var (path, name) in pathSpecs)
        {
            var made = Path.Read(path, name, step, hillSize, edge, land, materials);
            foreach (var other in land.Paths) joints.AddRange(Path.Joints(other, made));
            land.Paths.Add(made);
        }
        Path.Meet(joints, step / 2);

        var heights = new float[(across + 1) * (along + 1)];
        for (int row = 0; row <= along; row++)
            for (int column = 0; column <= across; column++)
                // A tenth of a millimetre is plenty, and keeps the plan short.
                heights[row * (across + 1) + column] = (float)Math.Round(land.Height(left + column * step, top + row * step), 4);
        var cells = new int[across * along];
        for (int row = 0; row < along; row++)
            for (int column = 0; column < across; column++)
                foreach (var path in land.Paths)
                    if (path.Covers(left + (column + .5) * step, top + (row + .5) * step)) cells[row * across + column] = path.Material;
        return new((float)left, (float)top, (float)step, across + 1, along + 1, heights, cells, [.. materials]);
    }

    static double Width(JsonObject path, string what) => PlaceFields.Number(path, "width", what, .1, 1000) ?? 2;

    // Eases from 0 to 1 with no corner at either end.
    static double Ease(double t) => t <= 0 ? 0 : t >= 1 ? 1 : t * t * t * (t * (t * 6 - 15) + 10);

    // exp(-t * t / 2), from plain arithmetic for the same reason as the rest.
    static double Bell(double t)
    {
        double x = 1 - t * t / 2048;
        for (int i = 0; i < 10; i++) x *= x;
        return x;
    }

    readonly record struct Box(double Left, double Top, double Right, double Bottom)
    {
        public Box Grown(double by) => new(Left - by, Top - by, Right + by, Bottom + by);
        public double Gap(Box o) => Length(Math.Max(0, Math.Max(Left - o.Right, o.Left - Right)), Math.Max(0, Math.Max(Top - o.Bottom, o.Top - Bottom)));
        public double Gap(double x, double z) => Gap(new Box(x, z, x, z));
    }

    static double Length(double x, double z) => Math.Sqrt(x * x + z * z);

    // Everything that shapes the ground, as a height at any point, on the grid or off it.
    sealed class Land(double hills, double hillSize, ulong seed, Flat[] flats)
    {
        public readonly List<Path> Paths = [];

        public double Height(double x, double z)
        {
            double height = hills > 0 ? hills * Noise(x, z) : 0;
            // Where paths meet, each counts by how much of the point it takes, so neither cuts a bank into
            // the other. With only one, this is that path's own height.
            double most = 0, mixed = 0, parts = 0;
            foreach (var path in Paths)
            {
                var (level, share) = path.Shape(x, z);
                most = Math.Max(most, share);
                double part = share * share;
                mixed += part * level;
                parts += part;
            }
            if (parts > 0) height += (mixed / parts - height) * most;
            // Level areas share out a point between them by how close they are, whatever their order.
            // Inside one, its share is everything.
            double sum = height, shares = 1;
            foreach (var flat in flats)
            {
                double pull = Ease(1 - flat.Level.Gap(x, z) / flat.Blend);
                if (pull >= 1) return flat.Height;
                sum += pull / (1 - pull) * flat.Height;
                shares += pull / (1 - pull);
            }
            return sum / shares;
        }

        // Rolling hills between -1 and 1: three layers of gradient noise, each half the size of the
        // last and much lower, then bent so the tallest hills level off below 1 instead of being cut.
        double Noise(double x, double z)
        {
            double sum = 0, size = hillSize, share = 1;
            for (int layer = 0; layer < 3; layer++, size /= 2, share *= .3)
            {
                var shift = new SplitMix(SplitMix.Mix(seed) + (ulong)layer);
                sum += share * Gradient(x / size + shift.Next() * 64, z / size + shift.Next() * 64, SplitMix.Mix(seed * 3 + (ulong)layer));
            }
            sum *= 3;
            return sum / Math.Sqrt(1 + sum * sum);
        }

        static double Gradient(double x, double z, ulong key)
        {
            double x0 = Math.Floor(x), z0 = Math.Floor(z), fx = x - x0, fz = z - z0, u = Ease(fx), v = Ease(fz);
            double Corner(int i, int j)
            {
                var random = new SplitMix(SplitMix.Mix(key ^ SplitMix.Mix((ulong)(long)(x0 + i))) ^ SplitMix.Mix((ulong)(long)(z0 + j) + 0x9E37));
                double a, b, length;
                do { a = random.Next() * 2 - 1; b = random.Next() * 2 - 1; length = a * a + b * b; } while (length > 1 || length < .01);
                return (a * (fx - i) + b * (fz - j)) / Math.Sqrt(length);
            }
            double near = Corner(0, 0) * (1 - u) + Corner(1, 0) * u, far = Corner(0, 1) * (1 - u) + Corner(1, 1) * u;
            return near * (1 - v) + far * v;
        }
    }

    sealed record Flat(Box Level, double Height, double Blend)
    {
        public static Flat Read(JsonObject spec, string what, double step, Box ground)
        {
            var (x, z) = PlaceFields.Two(spec, "at", what, -20000, 20000) ?? (0, 0);
            var (width, depth) = PlaceFields.Two(spec, "size", what, .1, 5000) ?? throw new InvalidDataException($"{what} needs a \"size\" in metres, such as [8, 8].");
            double height = PlaceFields.Number(spec, "height", what, -100, 100) ?? 0;
            double blend = Easing(spec, what, step, 2);
            var area = new Box(x - width / 2, z - depth / 2, x + width / 2, z + depth / 2);
            if (area.Gap(ground) > 0) throw new InvalidDataException($"{what} is outside the ground. Its \"at\" is measured from the middle of the place.");
            // One cell more all round, so the cells the edge runs through are level too.
            return new(area.Grown(step), height, blend);
        }
    }

    static double Easing(JsonObject spec, string what, double step, double usual)
    {
        double? blend = PlaceFields.Number(spec, "blend", what, 0, 1000);
        if (blend < step - 1e-9)
            throw new InvalidDataException($"{what} blend is {PropSettings.Plain(blend.Value)}, which would leave a cliff at its edge. Use at least the ground's step, {PropSettings.Plain(step)}.");
        return blend ?? Math.Max(usual, step);
    }

    sealed record Joint(Path A, int On, Path B, int At);

    // A path as short straight pieces along a smooth centre line, with the path's height at each joint.
    sealed class Path
    {
        const int Group = 16;
        public int Material;
        (double X, double Z)[] line = [];
        double[] heights = [];
        Box[] groups = [];
        double half, level, blend, soft;
        bool closed;

        public static Path Read(JsonObject spec, string what, double step, double hillSize, Box ground, Land land, List<string> materials)
        {
            double width = Width(spec, what);
            if (width < step * 2 - 1e-9)
                throw new InvalidDataException($"{what} is {PropSettings.Plain(width)} m wide, too narrow to draw with a step of {PropSettings.Plain(step)}. " +
                    $"Make it {PropSettings.Plain(step * 2)} or wider, or give the ground a smaller \"step\".");
            string material = PlaceFields.Word(spec, "material", what) ?? throw new InvalidDataException($"{what} needs a \"material\", such as \"dirt\".");
            const string example = "\"points\" should be a list of 2 to 200 points like [[-20, 0], [20, 2]].";
            if (spec["points"] is not JsonArray { Count: >= 2 and <= 200 } list) throw new InvalidDataException($"{what}: {example}");
            var points = new List<(double X, double Z)>();
            var near = ground.Grown(Math.Max(ground.Right - ground.Left, ground.Bottom - ground.Top));
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] is not JsonArray { Count: 2 } pair || PlaceFields.Number(pair[0]) is not { } x || PlaceFields.Number(pair[1]) is not { } z)
                    throw new InvalidDataException($"{what} point {i + 1} should be two numbers, x and z: {example}");
                if (near.Gap(x, z) > 0) throw new InvalidDataException($"{what} point {i + 1} is far outside the ground. End the path just past the ground's edge instead.");
                if (points.Count > 0 && Length(x - points[^1].X, z - points[^1].Z) < 1e-4)
                    throw new InvalidDataException($"{what} point {i + 1} is in the same place as the one before it.");
                points.Add((x, z));
            }
            var path = new Path { half = width / 2, blend = Easing(spec, what, step, width / 2), soft = Math.Max(width / 4, step), line = Curve(points, step / 2) };
            if (path.line.Length > 20000)
                throw new InvalidDataException($"{what} is about {Math.Round(path.line.Length * step / 2)} m long, too long for a step of {PropSettings.Plain(step)}. Split it in two or use a larger \"step\".");
            // Level a little past its sides, so every cell the path runs through is level across.
            path.level = path.half + step * 1.4143;
            path.groups = new Box[(path.line.Length - 2) / Group + 1];
            for (int g = 0; g < path.groups.Length; g++)
            {
                var some = path.line[(g * Group)..Math.Min(path.line.Length, (g + 1) * Group + 1)];
                path.groups[g] = new(some.Min(p => p.X), some.Min(p => p.Z), some.Max(p => p.X), some.Max(p => p.Z));
            }
            if (!path.line.Any(p => ground.Gap(p.X, p.Z) <= path.half))
                throw new InvalidDataException($"{what} never crosses the ground. Its points are measured from the middle of the place.");

            path.closed = points.Count > 2 && Length(points[0].X - points[^1].X, points[0].Z - points[^1].Z) < 1e-4;
            // The path follows the land it crosses, without the bumps shorter than itself.
            path.heights = Smooth([.. path.line.Select(p => land.Height(p.X, p.Z))], (int)Math.Ceiling(Math.Max(width, hillSize / 4) / (step / 2) / 2), path.closed);
            for (int pass = 0; pass < 3; pass++) path.heights = path.Agree(width * 1.5);
            int slot = materials.IndexOf(material);
            if (slot < 0) { slot = materials.Count; materials.Add(material); }
            path.Material = slot;
            return path;
        }

        // Averages every joint's height with those of all joints this near it, on whichever stretch,
        // so that where a path meets itself both sides come in at about the same height.
        double[] Agree(double reach)
        {
            var next = new double[line.Length];
            for (int i = 0; i < line.Length; i++)
            {
                double sum = 0, shares = 0;
                for (int g = 0; g < groups.Length; g++)
                {
                    if (groups[g].Gap(line[i].X, line[i].Z) >= reach) continue;
                    for (int j = g * Group; j < Math.Min(line.Length, (g + 1) * Group); j++)
                    {
                        double off = Length(line[j].X - line[i].X, line[j].Z - line[i].Z) / reach;
                        if (off >= 1) continue;
                        double share = (1 - off * off) * (1 - off * off);
                        sum += share * heights[j];
                        shares += share;
                    }
                }
                next[i] = sum / shares;
            }
            return next;
        }

        // Where two paths cross or come near enough to shape the same ground: the joints of each that are
        // closest, once for every stretch where they do.
        public static List<Joint> Joints(Path a, Path b)
        {
            double near = a.level + b.level + Math.Min(a.blend, b.blend) / 2;
            var joints = new List<Joint>();
            int at = -1, on = -1;
            double close = double.PositiveInfinity;
            for (int i = 0; i <= b.line.Length; i++)
            {
                var (gap, j) = i < b.line.Length ? a.Nearest(b.line[i], near) : (double.PositiveInfinity, -1);
                if (j >= 0) { if (gap < close) (close, at, on) = (gap, i, j); continue; }
                if (at >= 0) joints.Add(new(a, on, b, at));
                (at, on, close) = (-1, -1, double.PositiveInfinity);
            }
            return joints;
        }

        // Brings paths to one height wherever they meet. Left alone, each keeps the height it smoothed for
        // itself, and one of them turns into a wall at the crossing. The difference is shared, and spread
        // far enough along each path to stay an easy slope.
        public static void Meet(List<Joint> joints, double piece)
        {
            // Changing the height at one crossing can disturb the next one along, so go round again.
            for (int pass = 0; pass < 6; pass++)
                foreach (var (a, on, b, at) in joints)
                {
                    if (pass == 0) { a.Calm(on, piece); b.Calm(at, piece); }
                    double height = (a.heights[on] + b.heights[at]) / 2;
                    a.Bend(on, height, piece);
                    b.Bend(at, height, piece);
                }
        }

        (double Gap, int At) Nearest((double X, double Z) p, double within)
        {
            int at = -1;
            for (int g = 0; g < groups.Length; g++)
            {
                if (groups[g].Gap(p.X, p.Z) >= within) continue;
                for (int j = g * Group; j < Math.Min(line.Length, (g + 1) * Group + 1); j++)
                {
                    double gap = Length(line[j].X - p.X, line[j].Z - p.Z);
                    if (gap < within) (within, at) = (gap, j);
                }
            }
            return (within, at);
        }

        // How many joints lie between two of them, the short way round a closed path.
        int Apart(int i, int j) => closed ? Math.Min(Math.Abs(i - j), line.Length - 1 - Math.Abs(i - j)) : Math.Abs(i - j);

        // Takes the steepness out of the path on the way to a crossing, where two slopes would add up.
        void Calm(int at, double piece)
        {
            double wide = (level + blend) * 1.5;
            var calm = Smooth(heights, (int)Math.Ceiling(wide / piece), closed);
            for (int i = 0; i < heights.Length; i++) heights[i] += (calm[i] - heights[i]) * Ease(2 - Apart(i, at) * piece / wide);
        }

        // Raises or lowers a long stretch of the path, so that one joint is at this height. The shape is
        // a bell curve, because with many crossings close together those settle instead of pushing each
        // other further and further away.
        void Bend(int at, double height, double piece)
        {
            double by = height - heights[at], wide = Math.Max(half * 5, level * 2);
            for (int i = 0; i < heights.Length; i++)
                if (Apart(i, at) * piece / wide is var off and < 5) heights[i] += by * Bell(off);
        }

        public bool Covers(double x, double z)
        {
            for (int g = 0; g < groups.Length; g++)
            {
                if (groups[g].Gap(x, z) > half) continue;
                for (int i = g * Group; i < Math.Min(line.Length - 1, (g + 1) * Group); i++) if (To(i, x, z).Distance <= half) return true;
            }
            return false;
        }

        // The path's height next to a point, and how much of it the point takes: all on the path, less down its sides. Where a bend or a crossing brings two stretches
        // close, the point takes a share of each, so the height never jumps from one to the other.
        public (double Height, double Share) Shape(double x, double z)
        {
            double reach = level + blend, nearest = reach;
            for (int g = 0; g < groups.Length; g++)
            {
                if (groups[g].Gap(x, z) >= nearest) continue;
                for (int i = g * Group; i < Math.Min(line.Length - 1, (g + 1) * Group); i++) nearest = Math.Min(nearest, To(i, x, z).Distance);
            }
            if (nearest >= reach) return (0, 0);
            // Going by squared distance, a straight stretch counts the same length of path from every
            // point beside it, which is what keeps it level from side to side. Off the path, stretches
            // mix over a wider strip, so two of them side by side at different heights have a bank between.
            double mix = soft * soft + Math.Max(0, nearest - half) * half * 4;
            double sum = 0, shares = 0, far = Math.Sqrt(nearest * nearest + mix);
            for (int g = 0; g < groups.Length; g++)
            {
                if (groups[g].Gap(x, z) >= far) continue;
                for (int i = g * Group; i < Math.Min(line.Length - 1, (g + 1) * Group); i++)
                {
                    var (distance, t) = To(i, x, z);
                    double off = (distance * distance - nearest * nearest) / mix;
                    if (off >= 1) continue;
                    double share = (1 - off) * (1 - off);
                    sum += share * (heights[i] + (heights[i + 1] - heights[i]) * t);
                    shares += share;
                }
            }
            return (sum / shares, Ease(1 - (nearest - level) / blend));
        }

        // How far a point is from one straight piece, and how far along that piece it is, from 0 to 1.
        (double Distance, double T) To(int i, double x, double z)
        {
            var (ax, az) = line[i];
            double dx = line[i + 1].X - ax, dz = line[i + 1].Z - az;
            double t = Math.Clamp(((x - ax) * dx + (z - az) * dz) / (dx * dx + dz * dz), 0, 1);
            return (Length(x - ax - dx * t, z - az - dz * t), t);
        }

        // A smooth curve through every point (centripetal Catmull-Rom, which never loops between two
        // of them), as pieces of nearly the same length.
        static (double X, double Z)[] Curve(List<(double X, double Z)> p, double piece)
        {
            int n = p.Count;
            bool closed = n > 2 && Length(p[0].X - p[^1].X, p[0].Z - p[^1].Z) < 1e-4;
            var fine = new List<(double X, double Z)>();
            for (int i = 0; i < n - 1; i++)
            {
                var (b, c) = (p[i], p[i + 1]);
                var a = i > 0 ? p[i - 1] : closed ? p[n - 2] : (X: 2 * b.X - c.X, Z: 2 * b.Z - c.Z);
                var d = i < n - 2 ? p[i + 2] : closed ? p[1] : (X: 2 * c.X - b.X, Z: 2 * c.Z - b.Z);
                double before = Math.Sqrt(Length(b.X - a.X, b.Z - a.Z)), here = Math.Sqrt(Length(c.X - b.X, c.Z - b.Z)), after = Math.Sqrt(Length(d.X - c.X, d.Z - c.Z));
                double Start(double a, double b, double c) => here * ((b - a) / before - (c - a) / (before + here)) + (c - b);
                double End(double b, double c, double d) => here * ((d - c) / after - (d - b) / (here + after)) + (c - b);
                int steps = Math.Max(8, (int)Math.Ceiling(here * here / piece) * 2);
                for (int k = 0; k < steps; k++)
                {
                    double t = k / (double)steps, u = 1 - t;
                    double On(double a, double b, double c, double d) =>
                        b * (u * u * (1 + 2 * t)) + Start(a, b, c) * (t * u * u) + c * (t * t * (1 + 2 * u)) - End(b, c, d) * (t * t * u);
                    fine.Add((On(a.X, b.X, c.X, d.X), On(a.Z, b.Z, c.Z, d.Z)));
                }
            }
            fine.Add(p[^1]);
            double whole = 0;
            for (int i = 1; i < fine.Count; i++) whole += Length(fine[i].X - fine[i - 1].X, fine[i].Z - fine[i - 1].Z);
            int pieces = Math.Max(2, (int)Math.Ceiling(whole / piece));
            var line = new (double X, double Z)[pieces + 1];
            (line[0], line[^1]) = (fine[0], fine[^1]);
            double gone = 0;
            for (int i = 1, next = 1; i < fine.Count && next < pieces; i++)
            {
                double length = Length(fine[i].X - fine[i - 1].X, fine[i].Z - fine[i - 1].Z);
                for (; next < pieces && whole * next / pieces <= gone + length; next++)
                {
                    double t = length > 0 ? (whole * next / pieces - gone) / length : 0;
                    line[next] = (fine[i - 1].X + (fine[i].X - fine[i - 1].X) * t, fine[i - 1].Z + (fine[i].Z - fine[i - 1].Z) * t);
                }
                gone += length;
            }
            return line;
        }

        // Three rounds of averaging with the neighbours up to `reach` away: as good as a bell curve.
        static double[] Smooth(double[] values, int reach, bool closed)
        {
            int n = values.Length;
            // A closed path's last joint is its first, so it goes round one short of its length.
            int around = n - 1;
            reach = Math.Min(reach, (around - 1) / 2);
            var sums = new double[n + 2 * reach + 1];
            for (int pass = 0; pass < 3; pass++)
            {
                for (int i = 0; i < sums.Length - 1; i++)
                {
                    int at = i - reach;
                    sums[i + 1] = sums[i] + (closed ? values[(at + around) % around] : at < 0 || at >= n ? 0 : values[at]);
                }
                var next = new double[n];
                for (int i = 0; i < n; i++)
                {
                    int few = closed ? reach : Math.Min(reach, Math.Min(i, n - 1 - i));
                    next[i] = (sums[i + reach + few + 1] - sums[i + reach - few]) / (2 * few + 1);
                }
                values = next;
            }
            return values;
        }
    }
}

// A small random number generator (SplitMix64) that gives the same numbers on every computer.
// .NET does not promise that for System.Random.
struct SplitMix(ulong state)
{
    ulong state = state;

    // From 0 up to, but not including, 1.
    public double Next()
    {
        state += 0x9E3779B97F4A7C15;
        return (Mix(state) >> 11) * (1.0 / (1UL << 53));
    }

    public static ulong Mix(ulong z)
    {
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EB;
        return z ^ (z >> 31);
    }
}

// Reads fields of a place recipe, with a plain explanation of anything that is not right.
static class PlaceFields
{
    public static void Check(JsonObject spec, string[] allowed, string what)
    {
        foreach (var (key, _) in spec)
            if (!allowed.Contains(key)) throw new InvalidDataException($"{what} has a field \"{key}\", which it does not know. It can have: {string.Join(", ", allowed)}.");
    }

    public static double? Number(JsonNode? node)
    {
        if (node is not JsonValue v || v.GetValueKind() != JsonValueKind.Number) return null;
        // A number put there by code may be of any kind, so it is read from its text then.
        double d = v.TryGetValue(out double read) ? read : double.Parse(v.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture);
        return double.IsFinite(d) ? d : null;
    }

    public static string Show(JsonNode? node) => node == null ? "empty" : node.ToJsonString() is { Length: > 40 } text ? text[..40] + "..." : node.ToJsonString();

    static double Within(double v, string what, double low, double high) => v >= low && v <= high ? v
        : throw new InvalidDataException($"{what} is {PropSettings.Plain(v)}, but it has to be between {PropSettings.Plain(low)} and {PropSettings.Plain(high)}.");

    public static double? Number(JsonObject spec, string key, string what, double low, double high) => !spec.ContainsKey(key) ? null
        : Within(Number(spec[key]) ?? throw new InvalidDataException($"{what} {key} should be a number, not {Show(spec[key])}."), $"{what} {key}", low, high);

    public static int? Whole(JsonObject spec, string key, string what, int low, int high) => Number(spec, key, what, low, high) is not { } v ? null
        : v % 1 == 0 ? (int)v : throw new InvalidDataException($"{what} {key} should be a whole number, not {PropSettings.Plain(v)}.");

    public static (double, double)? Two(JsonObject spec, string key, string what, double low, double high) => !spec.ContainsKey(key) ? null
        : spec[key] is JsonArray { Count: 2 } pair && Number(pair[0]) is { } a && Number(pair[1]) is { } b
            ? (Within(a, $"{what} {key}", low, high), Within(b, $"{what} {key}", low, high))
            : throw new InvalidDataException($"{what} {key} should be two numbers like [4, 3], not {Show(spec[key])}.");

    public static string? Word(JsonObject spec, string key, string what) => !spec.ContainsKey(key) ? null
        : spec[key] is JsonValue v && v.TryGetValue(out string? s) && s.Trim().Length > 0 ? s.Trim()
            : throw new InvalidDataException($"{what} {key} should be a name in quotes, not {Show(spec[key])}.");

    // A list of groups, each with the name that messages use for it.
    public static List<(JsonObject Spec, string What)> Groups(JsonObject spec, string key, string what, string one, string[] allowed)
    {
        if (!spec.ContainsKey(key)) return [];
        if (spec[key] is not JsonArray list) throw new InvalidDataException($"{what} {key} should be a list in [ ].");
        if (list.Count > 100) throw new InvalidDataException($"{what} {key} lists {list.Count}, and the most is 100.");
        var found = new List<(JsonObject, string)>();
        for (int i = 0; i < list.Count; i++)
        {
            string name = $"{what} {one} {i + 1}";
            if (list[i] is not JsonObject item) throw new InvalidDataException($"{name} should be a group in {{ }}.");
            Check(item, allowed, name);
            found.Add((item, name));
        }
        return found;
    }
}
