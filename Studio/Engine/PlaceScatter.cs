using System.Text.Json.Nodes;

namespace Studio;

// The floor space of a piece: a rectangle round (X, Z), turned about y by Turn degrees.
public readonly record struct Footprint(float X, float Z, float HalfWidth, float HalfDepth, float Turn);

// One scattered piece. At is where the piece's own origin goes.
public readonly record struct Spot(string Piece, V At, float Turn, float Scale);

// Scatters pieces over an area of a place: bushes, stones, crates. Spots are found by throwing darts.
// The first few have to land far from each other, and that distance shrinks only when no more fit, so
// the pieces are spread evenly at any count, and asking for more keeps the ones already there.
public static class PlaceScatter
{
    public const int Most = 5000;
    static readonly string[] Fields =
        ["name", "pieces", "count", "seed", "at", "size", "spacing", "scale", "turn", "avoid", "maxSlope", "offPaths"];

    // Finds up to `count` spots; fewer when no more fit. `pieces` are the ones to pick from with their
    // boxes (PropBounds), and `taken` the floor space already in use. `what` names the group in
    // messages. `feet` are the boxes round what each piece stands on, when that is less than all of it
    // (PropBounds.Feet). Formulas have to be worked out already.
    public static List<Spot> Fill(JsonObject spec, string what, IReadOnlyList<(string Id, V Low, V High)> pieces, Ground? ground, IReadOnlyList<Footprint> taken,
        IReadOnlyDictionary<string, (V Low, V High)>? feet = null)
    {
        PlaceFields.Check(spec, Fields, what);
        PlaceFields.Word(spec, "name", what);
        var chosen = Pieces(spec, what, pieces);
        int count = PlaceFields.Whole(spec, "count", what, 1, Most) ?? throw new InvalidDataException($"{what} needs a \"count\", how many to scatter, such as 30.");
        var random = new SplitMix(SplitMix.Mix((ulong)(PlaceFields.Whole(spec, "seed", what, 0, int.MaxValue) ?? 1)));
        double groundWide = ground == null ? 0 : (ground.Columns - 1) * (double)ground.Step, groundDeep = ground == null ? 0 : (ground.Rows - 1) * (double)ground.Step;
        var (midX, midZ) = PlaceFields.Two(spec, "at", what, -20000, 20000) ?? (ground == null ? (0, 0) : (ground.X + groundWide / 2, ground.Z + groundDeep / 2));
        var (width, depth) = PlaceFields.Two(spec, "size", what, .1, 5000) ?? (ground != null ? (groundWide, groundDeep)
            : throw new InvalidDataException($"{what} needs a \"size\" in metres, such as [10, 10], because the place has no ground to cover."));
        double spacing = PlaceFields.Number(spec, "spacing", what, 0, 1000) ?? .5, avoid = PlaceFields.Number(spec, "avoid", what, 0, 1000) ?? .25;
        double steepest = PlaceFields.Number(spec, "maxSlope", what, 0, 90) ?? 90;
        double steep = steepest >= 90 ? double.PositiveInfinity : Math.Tan(steepest * Math.PI / 180) + 1e-6;
        bool offPaths = !spec.ContainsKey("offPaths") ? false : spec["offPaths"] is JsonValue flag && flag.TryGetValue(out bool on) ? on
            : throw new InvalidDataException($"{what} offPaths can be true or false.");
        double? turn = 0;
        if (spec["turn"] is JsonValue word && word.TryGetValue(out string? any))
            turn = any.Trim() == "any" ? null : throw new InvalidDataException($"{what} turn should be \"any\" or a number of degrees, not \"{any}\".");
        else if (spec.ContainsKey("turn"))
            turn = PlaceFields.Number(spec["turn"]) is { } t && Math.Abs(t) <= 3600 ? t : throw new InvalidDataException($"{what} turn should be \"any\" or a number of degrees, not {PlaceFields.Show(spec["turn"])}.");
        var (small, large) = spec["scale"] is JsonArray ? PlaceFields.Two(spec, "scale", what, .01, 100)!.Value
            : PlaceFields.Number(spec, "scale", what, .01, 100) is { } same ? (same, same) : (1, 1);
        if (small > large) throw new InvalidDataException($"{what} scale should be [smallest, largest], so its first number can't be the larger one.");

        double left = midX - width / 2, right = midX + width / 2, top = midZ - depth / 2, bottom = midZ + depth / 2;
        if (ground != null)
        {
            (left, right) = (Math.Max(left, ground.X), Math.Min(right, ground.X + groundWide));
            (top, bottom) = (Math.Max(top, ground.Z), Math.Min(bottom, ground.Z + groundDeep));
            if (left >= right || top >= bottom) throw new InvalidDataException($"{what} is outside the ground. Its \"at\" is measured from the middle of the place.");
        }

        // How close two spots can ever be.
        double gap = Math.Max(spacing, avoid);
        double least = chosen.Min(p => Math.Min(p.High.X - p.Low.X, p.High.Z - p.Low.Z)) * small + gap;
        double wide = right - left, deep = bottom - top;
        var crowd = new Crowd(left, top, wide, deep, Math.Max(least, Math.Max(wide, deep) / 200));
        foreach (var f in taken)
        {
            // What stands too far off to matter is left out, or it would all crowd into the outer squares.
            var box = new Tilted(f);
            if (box.Right > left - gap && box.Left < right + gap && box.Bottom > top - gap && box.Top < bottom + gap) crowd.Add(f, false);
        }

        var spots = new List<Spot>();
        // The distance the darts have to keep for an even spread. Once it is no more than what the
        // pieces need anyway it is dropped, and a long last round fills the gaps that are left.
        double apart = Math.Max(wide, deep) / 2;
        for (bool last = false; spots.Count < count; apart *= .9)
        {
            if (last) break;
            last = apart <= least || apart < .02;
            int patience = last ? 30000 : 40 + 2 * spots.Count;
            for (int misses = 0; misses < patience && spots.Count < count; misses++)
                if (Throw(last ? 0 : apart) is { } spot) { spots.Add(spot); misses = -1; }
        }
        return spots;

        Spot? Throw(double clear)
        {
            // Always the same number of random numbers per dart. Rounded, so that every computer agrees.
            double x = Math.Round(left + random.Next() * wide, 3), z = Math.Round(top + random.Next() * deep, 3);
            var piece = chosen[(int)(random.Next() * chosen.Length)];
            float scale = (float)Math.Round(small + random.Next() * (large - small), 3), way = (float)(turn ?? Math.Round(random.Next() * 360, 1) % 360);
            if (crowd.Closer(x, z, clear)) return null;
            var foot = Foot(piece.Low, piece.High, x, z, way, scale);
            var box = new Tilted(foot);
            if (box.Left < left || box.Right > right || box.Top < top || box.Bottom > bottom) return null;
            if (crowd.Hits(box, gap, avoid)) return null;
            double y = 0;
            if (ground != null)
            {
                if (Stand(ground, box, steep, offPaths) is not { } lowest) return null;
                if (feet?.TryGetValue(piece.Id, out var under) == true)
                    lowest = Stand(ground, new(Foot(under.Low, under.High, x, z, way, scale)), double.PositiveInfinity, false)!.Value;
                // A piece sinks until none of its underside hangs in the air, but never by more than
                // half its height, so a low, wide piece on a steep slope is not swallowed.
                y = Math.Max(lowest, ground.HeightAt((float)x, (float)z) - Math.Max(0, piece.High.Y - piece.Low.Y) * scale / 2);
            }
            crowd.Add(foot, true, x, z);
            return new(piece.Id, new((float)x, (float)y, (float)z), way, scale);
        }
    }

    // The floor space of a piece whose origin stands at (x, z), from its box. Its middle need not be its origin.
    public static Footprint Foot(V low, V high, double x, double z, float turn, float scale)
    {
        var (sin, cos) = Math.SinCos(turn * Math.PI / 180);
        double a = (low.X + high.X) / 2.0 * scale, b = (low.Z + high.Z) / 2.0 * scale;
        return new((float)(x + a * cos + b * sin), (float)(z - a * sin + b * cos), (high.X - low.X) * scale / 2, (high.Z - low.Z) * scale / 2, turn);
    }

    // How far apart two pieces of floor space are, edge to edge; 0 when they touch or overlap.
    public static double Gap(Footprint a, Footprint b) => new Tilted(a).Gap(new(b));

    // The pieces a group picks from: its "pieces" by name, or, when the caller has other names for
    // them, all it was given, in the same order. One listed twice is picked twice as often.
    static (string Id, V Low, V High)[] Pieces(JsonObject spec, string what, IReadOnlyList<(string Id, V Low, V High)> pieces)
    {
        if (spec["pieces"] is not JsonArray { Count: > 0 } list) throw new InvalidDataException($"{what} needs a list of \"pieces\" to scatter, such as [\"bush\"].");
        var names = list.Select(n => n is JsonValue v && v.TryGetValue(out string? s) && s.Trim().Length > 0 ? s.Trim()
            : throw new InvalidDataException($"{what} pieces should be names in quotes, not {PlaceFields.Show(n)}.")).ToArray();
        string? missing = names.FirstOrDefault(n => !pieces.Any(p => p.Id == n));
        if (missing == null) return [.. names.Select(n => pieces.First(p => p.Id == n))];
        return pieces.Count == names.Length ? [.. pieces]
            : throw new InvalidDataException($"{what} uses the piece \"{missing}\", which the place does not list under \"pieces\".");
    }

    // The lowest ground under a piece, or null where it can't stand: too steep, or on a path.
    static double? Stand(Ground ground, Tilted box, double steep, bool offPaths)
    {
        int Column(double x) => Math.Clamp((int)Math.Floor((x - ground.X) / ground.Step), 0, ground.Columns - 2);
        int Row(double z) => Math.Clamp((int)Math.Floor((z - ground.Z) / ground.Step), 0, ground.Rows - 2);
        double lowest = double.PositiveInfinity;
        float half = ground.Step / 2;
        for (int row = Row(box.Top); row <= Row(box.Bottom); row++)
            for (int column = Column(box.Left); column <= Column(box.Right); column++)
            {
                float x = ground.X + column * ground.Step, z = ground.Z + row * ground.Step;
                if (!box.Overlaps(new(new(x + half, z + half, half, half, 0)))) continue;
                if (offPaths && ground.Cells[row * (ground.Columns - 1) + column] != 0) return null;
                if (Math.Max(ground.Rise(column, row, true), ground.Rise(column, row, false)) > steep) return null;
                for (int k = 0; k < 4; k++)
                    if (box.Away(x + k % 2 * ground.Step, z + k / 2 * ground.Step) <= 0)
                        lowest = Math.Min(lowest, ground.Heights[(row + k / 2) * ground.Columns + column + k % 2]);
            }
        // Between the grid's points the ground is flat triangles, so its lowest spot under the piece
        // is a grid point or somewhere along the piece's edges.
        for (int i = 0; i < 4; i++)
        {
            var (ax, az) = box.Corner(i);
            var (bx, bz) = box.Corner(i + 1);
            int steps = Math.Max(1, (int)Math.Ceiling(Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az)) / ground.Step * 4));
            for (int k = 0; k < steps; k++)
                lowest = Math.Min(lowest, ground.HeightAt((float)(ax + (bx - ax) * k / steps), (float)(az + (bz - az) * k / steps)));
        }
        return lowest;
    }

    // A footprint with its directions worked out: (Ax, Az) along its width and (-Az, Ax) along its depth.
    readonly struct Tilted
    {
        readonly double x, z, w, d, ax, az;
        public readonly double Left, Right, Top, Bottom;

        public Tilted(Footprint f)
        {
            (x, z, w, d) = (f.X, f.Z, f.HalfWidth, f.HalfDepth);
            var (sin, cos) = Math.SinCos(f.Turn * Math.PI / 180);
            (ax, az) = (cos, -sin);
            double wide = Math.Abs(ax) * w + Math.Abs(az) * d, deep = Math.Abs(az) * w + Math.Abs(ax) * d;
            (Left, Right, Top, Bottom) = (x - wide, x + wide, z - deep, z + deep);
        }

        public (double X, double Z) Corner(int i)
        {
            double a = (i & 3) is 0 or 3 ? -w : w, b = (i & 3) < 2 ? -d : d;
            return (x + ax * a - az * b, z + az * a + ax * b);
        }

        // How far a point is from the rectangle; 0 inside it.
        public double Away(double px, double pz)
        {
            double a = Math.Max(0, Math.Abs((px - x) * ax + (pz - z) * az) - w), b = Math.Max(0, Math.Abs((pz - z) * ax - (px - x) * az) - d);
            return Math.Sqrt(a * a + b * b);
        }

        // Two rectangles are apart exactly when a line along a side of one of them runs between them.
        public bool Overlaps(in Tilted o) => !Splits(o) && !o.Splits(this);

        bool Splits(in Tilted o)
        {
            double dx = o.x - x, dz = o.z - z, same = Math.Abs(ax * o.ax + az * o.az), cross = Math.Abs(ax * o.az - az * o.ax);
            // The hair's breadth lets neighbours stand side by side.
            return Math.Abs(dx * ax + dz * az) >= w + same * o.w + cross * o.d - 1e-6 || Math.Abs(dz * ax - dx * az) >= d + cross * o.w + same * o.d - 1e-6;
        }

        // Between two that are apart, the shortest way always starts at a corner of one of them.
        public double Gap(in Tilted o)
        {
            if (Overlaps(o)) return 0;
            double gap = double.PositiveInfinity;
            for (int i = 0; i < 4; i++)
            {
                var (px, pz) = Corner(i);
                var (qx, qz) = o.Corner(i);
                gap = Math.Min(gap, Math.Min(o.Away(px, pz), Away(qx, qz)));
            }
            return gap;
        }
    }

    // Everything standing in the area, sorted into squares so that a dart is only held against its neighbours.
    sealed class Crowd
    {
        readonly double left, top, square;
        readonly int across, along;
        readonly List<int>?[] things, centres;
        readonly List<(Tilted Box, bool Own)> all = [];
        readonly List<(double X, double Z)> middles = [];

        public Crowd(double left, double top, double wide, double deep, double square)
        {
            (this.left, this.top, this.square) = (left, top, square);
            (across, along) = ((int)(wide / square) + 1, (int)(deep / square) + 1);
            (things, centres) = (new List<int>?[across * along], new List<int>?[across * along]);
        }

        int Column(double x) => (int)Math.Clamp((x - left) / square, 0, across - 1);
        int Row(double z) => (int)Math.Clamp((z - top) / square, 0, along - 1);

        public void Add(Footprint foot, bool own, double x = 0, double z = 0)
        {
            var box = new Tilted(foot);
            for (int row = Row(box.Top); row <= Row(box.Bottom); row++)
                for (int column = Column(box.Left); column <= Column(box.Right); column++) (things[row * across + column] ??= []).Add(all.Count);
            all.Add((box, own));
            if (!own) return;
            (centres[Row(z) * across + Column(x)] ??= []).Add(middles.Count);
            middles.Add((x, z));
        }

        // Whether one of the group's own spots is closer than this to a point.
        public bool Closer(double x, double z, double than)
        {
            if (than <= 0) return false;
            bool Near((double X, double Z) p) => (p.X - x) * (p.X - x) + (p.Z - z) * (p.Z - z) < than * than;
            int c0 = Column(x - than), c1 = Column(x + than), r0 = Row(z - than), r1 = Row(z + than);
            if ((c1 - c0 + 1) * (r1 - r0 + 1) > middles.Count)
            {
                foreach (var p in middles) if (Near(p)) return true;
                return false;
            }
            for (int row = r0; row <= r1; row++)
                for (int column = c0; column <= c1; column++)
                    foreach (int i in centres[row * across + column] ?? []) if (Near(middles[i])) return true;
            return false;
        }

        // Whether a piece here would come too close to its own group or to what was there before.
        public bool Hits(in Tilted box, double fromOwn, double fromTaken)
        {
            double reach = Math.Max(fromOwn, fromTaken);
            for (int row = Row(box.Top - reach); row <= Row(box.Bottom + reach); row++)
                for (int column = Column(box.Left - reach); column <= Column(box.Right + reach); column++)
                {
                    if (things[row * across + column] is not { } here) continue;
                    foreach (int i in here)
                    {
                        var (other, own) = all[i];
                        double need = own ? fromOwn : fromTaken;
                        if (other.Left - box.Right >= need && need > 0 || box.Left - other.Right >= need && need > 0 || other.Top - box.Bottom >= need && need > 0 || box.Top - other.Bottom >= need && need > 0) continue;
                        if (need > 0 ? box.Gap(other) < need : box.Overlaps(other)) return true;
                    }
                }
            return false;
        }
    }
}
