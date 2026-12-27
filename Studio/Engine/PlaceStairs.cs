using Area = Studio.PlaceRooms.Area;
using Solid = Studio.PlaceBuilder.Solid;

namespace Studio;

// The stairs of a place ("stairs" in places/README.md). Each becomes one piece: plain steps, a landing
// when it turns, and handrails. Stairs between two rooms take their height from the two floors and cut
// the openings they need in the slabs between them.
//
// Players don't climb the steps you see. Those have no collision, and a smooth ramp runs through their
// front edges instead, so a walk upstairs doesn't bump. The upper floor itself is the last step, so
// the ramp ends exactly on its edge.
//
// In a piece's own frame the stairs start at the origin and climb toward -Z, with the climber's right at +X.
internal static class PlaceStairs
{
    // The clear height kept over the steps when an opening is cut. A 1.76 m player leaning into the
    // slope with the round top of its capsule needs about 1.9 m on the steepest stairs.
    public const double Headroom = 2;
    // Unreal's players slide down anything steeper.
    const double Steepest = 44;
    const double Board = .05, Beam = .04, Under = .03, Handrail = .9, Railing = 1;
    // How much of the width a handrail takes on each side.
    public const double RailRoom = .05;

    // One straight run of steps. S goes up it from the front of its first step, and q to the climber's
    // right from its middle. Base is the height it starts from. The floor it leads to is its last step.
    public sealed record Flight(double X, double Z, int Dx, int Dz, int Risers, double Base, double Rise, double Tread)
    {
        public double Length => (Risers - 1) * Tread;
        public double Top => Base + Risers * Rise;
        // The line through the front edges of the steps, where feet go.
        public double Line(double s) => Base + Rise * (1 + s / Tread);
        public V Spot(double s, double q, double y) => new((float)(X + Dx * s - Dz * q), (float)y, (float)(Z + Dz * s + Dx * q));
        public (double S, double Q) Along(double x, double z) => ((x - X) * Dx + (z - Z) * Dz, (z - Z) * Dx - (x - X) * Dz);
        public Area Area(double s0, double s1, double q0, double q1)
        {
            double xa = X + Dx * s0 - Dz * q0, xb = X + Dx * s1 - Dz * q1, za = Z + Dz * s0 + Dx * q0, zb = Z + Dz * s1 + Dx * q1;
            return new(Math.Min(xa, xb), Math.Min(za, zb), Math.Max(xa, xb), Math.Max(za, zb));
        }
    }

    public sealed record Stair(string What, string Name, string Material, V At, float Turn, double Width, double Height, int Steps, bool Open, bool Rail,
        PlaceRooms.Room? From, PlaceRooms.Room? To, Flight[] Flights, Area? Landing, double LandingAt)
    {
        public JsonArray Parts { get; } = [];
        public string Title => $"Stairs {Steps} steps {PlaceRooms.Cm(Width)} cm wide";
        public int Level => From?.Level ?? 0;
        // What was cut in the upper floor, and whether "guard" asked for a railing round it.
        public List<Area> Openings { get; } = [];
        public bool Guard { get; init; }
        // That railing as boxes, to see what it runs into.
        public List<Solid> Railings { get; } = [];
        // How far down from its walking line an open flight is solid.
        public double Depth => Flights[0].Rise + Thin + Under;
        public double Thin => Math.Min(Board, Flights[0].Rise / 2);

        public V Place(V p) => At + V.Transform(p, PlaceBuilder.Turned(new(0, Turn, 0)));
        public V Local(V p) => V.Transform(p - At, Quaternion.Inverse(PlaceBuilder.Turned(new(0, Turn, 0))));
        public Solid Stand(Area a, double y0, double y1) =>
            Solid.Of(new((float)a.X0, (float)y0, (float)a.Z0), new((float)a.X1, (float)y1, (float)a.Z1), At, new(0, Turn, 0), 1);
        double Half => Width / 2;

        // How high feet are at a point of the place, or null beside the stairs: on the steps you see, or
        // on the smooth line players walk.
        public float? Feet(V p, bool walking)
        {
            V l = Local(p);
            if (Landing?.Holds(l.X, l.Z, .001) == true) return (float)(At.Y + LandingAt);
            foreach (var f in Flights)
            {
                var (s, q) = f.Along(l.X, l.Z);
                if (Math.Abs(q) < Half + .001 && s > -.001 && s < f.Length + .001)
                    return (float)(At.Y + (walking ? f.Line(s) : f.Base + f.Rise * Math.Min(f.Risers - 1, Math.Floor(s / f.Tread) + 1)));
            }
            return null;
        }

        // The steps and landing as boxes, to see what they run into.
        public Solid[] Blocks() =>
        [
            .. Flights.SelectMany(f => Enumerable.Range(1, f.Risers - 1).Select(k => Stand(f.Area((k - 1) * f.Tread, k * f.Tread, -Half, Half),
                Open ? Math.Max(0, f.Base + k * f.Rise - Depth + Thin) : 0, f.Base + k * f.Rise))),
            .. Landing is { } land ? [Stand(land, Open ? LandingAt - Thin - Under : 0, LandingAt)] : Array.Empty<Solid>()
        ];

        // Where a player goes, as boxes to keep clear: in front of the foot, up the steps, and off the
        // top. Only as wide as the player, since a stair may well be wider than the door it leads to.
        public (Solid Foot, Solid[] Steps, Solid Top) Way(float passage)
        {
            double wide = Math.Min(Half - .05, .34);
            Solid Over(Flight f, double s0, double s1, double y) => Stand(f.Area(s0, s1, -wide, wide), y + .1, y + 1.8);
            var last = Flights[^1];
            var steps = Flights.SelectMany(f => Enumerable.Range(1, f.Risers - 1).Select(k => Over(f, (k - 1) * f.Tread, k * f.Tread, f.Base + k * f.Rise)));
            // Over a landing, as far as its walls allow.
            if (Landing is { } a) steps = steps.Append(Stand(new(a.X0 + .1, a.Z0 + .1, a.X1 - .1, a.Z1 - .1), LandingAt + .1, LandingAt + 1.8));
            return (Over(Flights[0], -passage, 0, 0), [.. steps], Over(last, last.Length + .02, last.Length + passage, last.Top));
        }

        // Points along the walk in the place, at the height of the feet.
        public IEnumerable<V> Walk()
        {
            double side = Math.Max(0, Math.Min(Half - .05, .3));
            foreach (var f in Flights)
                for (double s = 0; s < f.Length - .01; s += f.Tread / 2)
                    foreach (double q in new[] { -side, 0, side }) yield return Place(f.Spot(s, q, f.Line(s)));
            if (Landing is { } a)
                foreach (double u in new[] { .1, .5, .9 })
                    foreach (double v in new[] { .1, .5, .9 }) yield return Place(new((float)(a.X0 + (a.X1 - a.X0) * u), (float)LandingAt, (float)(a.Z0 + (a.Z1 - a.Z0) * v)));
        }

        // Whether something standing between two heights at a point would be in the way of a player on
        // the stairs, or run through the steps. The floor at either end doesn't count: a railing there
        // may be all that keeps a player out of the opening behind it.
        public bool Crosses(V p, double low, double high)
        {
            V l = Local(p);
            bool Hits(double feet, double solid) => high > At.Y + feet - solid + .01 && low < At.Y + feet + 1.8;
            double solid = Open ? Depth : 0;
            if (Landing?.Holds(l.X, l.Z, -.01) == true && Hits(LandingAt, Open ? solid : LandingAt)) return true;
            foreach (var f in Flights)
            {
                var (s, q) = f.Along(l.X, l.Z);
                if (Math.Abs(q) > Half - .001 || s < 0 || s > f.Length) continue;
                double feet = f.Line(s);
                if (Hits(feet, Open ? solid : feet)) return true;
            }
            return false;
        }

        // The floor it takes up, with room to get on it.
        public IEnumerable<Footprint> Footprints() => Flights.Select((f, i) => f.Area(i == 0 ? -.8 : 0, f.Length, -Half, Half)).Concat(Landing is { } a ? [a] : Array.Empty<Area>()).Select(a => Stand(a, 0, 1).Footprint);

        // A rectangle of the place in the stairs' own frame, and back. Only for stairs turned by quarters.
        public Area ToLocal(Area a) => Tidy(Local(new((float)a.X0, 0, (float)a.Z0)), Local(new((float)a.X1, 0, (float)a.Z1)));
        public Area ToPlace(Area a) => Tidy(Place(new((float)a.X0, 0, (float)a.Z0)), Place(new((float)a.X1, 0, (float)a.Z1)));
        static Area Tidy(V a, V b) => new(PlaceRooms.Round(MathF.Min(a.X, b.X)), PlaceRooms.Round(MathF.Min(a.Z, b.Z)), PlaceRooms.Round(MathF.Max(a.X, b.X)), PlaceRooms.Round(MathF.Max(a.Z, b.Z)));
    }

    static string Plain(double v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    // Reads the stairs and cuts their openings in the rooms.
    public static List<Stair> Read(PlaceSource source, List<PlaceRooms.Room> rooms)
    {
        var made = new List<(Stair Stair, string? Rail, string? Guard)>();
        foreach (var item in source.Items("stairs")) made.Add(Read(item, source, rooms, made.Count + 1));
        foreach (var one in made) Open(one.Stair);
        // A railing makes way for the other stairs, so all of them have to be known first.
        List<Stair> all = [.. made.Select(m => m.Stair)];
        foreach (var (stair, rail, guard) in made) Build(stair, rail, guard, all);
        return all;
    }

    static (Stair Stair, string? Rail, string? Guard) Read(PlaceItem item, PlaceSource source, List<PlaceRooms.Room> rooms, int number)
    {
        string what = item.What;
        string? Material(string key) => item.Word(key) is { } used ? source.Material(used, $"{what} {key}") : null;
        string material = Material("material") ?? throw new InvalidDataException($"{what} need a \"material\", one of the names under \"materials\".");
        string? rail = Material("rail"), guard = Material("guard");
        var from = item.Word("from") is { } start ? PlaceRooms.Find(start, $"{what} start in", rooms, source) : null;
        var to = item.Word("to") is { } end ? PlaceRooms.Find(end, $"{what} lead to", rooms, source) : null;
        V at = item.Point("at");
        float turn = (float)item.Number("turn", -10000, 10000, 0);
        double width = item.Number("width", .3, 20, 1);
        if (to != null && item.Has("height")) throw new InvalidDataException($"{what} have both \"to\" and \"height\". The height is worked out when \"to\" names a room, so leave out one of them.");
        if (to == null && !item.Has("height")) throw new InvalidDataException($"{what} need either \"to\", the name of the room it leads up to, or \"height\", how far it climbs in metres.");
        if (from is { HasFloor: false } && !Floored(from)) throw new InvalidDataException($"{what} start in {Inner(from.What)}, which has no floor to stand on. Give that room a \"floor\".");
        if (from != null)
        {
            if (at.Y != 0 && MathF.Abs(at.Y - from.At.Y) > .01f)
                throw new InvalidDataException($"{what} at has a height of {Plain(at.Y)}, but the floor of {Inner(from.What)} is at {Plain(from.At.Y)}. Put 0 there: \"from\" already sets the height.");
            at.Y = from.At.Y;
        }
        double height;
        if (to != null)
        {
            if (!to.HasFloor && !Floored(to)) throw new InvalidDataException($"{what} lead to {Inner(to.What)}, which has no floor to arrive on. Give that room a \"floor\".");
            height = PlaceRooms.Round(to.At.Y - at.Y);
            if (height < .1)
                throw new InvalidDataException(from == null ? $"{what} start at a height of {Plain(at.Y)}, but the floor of {Inner(to.What)} is at {Plain(to.At.Y)}. Stairs lead up, so start lower."
                    : $"{what} lead from {Inner(from.What)} to {Inner(to.What)}, whose floor is {(height < -.1 ? "lower" : "at the same height")}. Stairs lead up: \"from\" is the lower room and \"to\" the upper one.");
            if (Math.Abs(turn / 90 - Math.Round(turn / 90)) > 1e-4)
                throw new InvalidDataException($"{what} are turned {Plain(turn)} degrees. Stairs that lead \"to\" a room cut a square opening in its floor, so turn them by 0, 90, 180 or 270.");
        }
        else
        {
            height = item.Number("height", .1, 50);
            if (guard != null) throw new InvalidDataException($"{what} have \"guard\", a railing round the opening upstairs, but only stairs with \"to\" cut one. Leave it out, or name the room the stairs lead to.");
        }

        string? landing = item.Has("landing") ? item.OneOf("landing", ["left", "right", "back"]) : null;
        bool open = item.Has("under") && item.OneOf("under", ["solid", "open"]) == "open";
        double tread = item.Number("tread", .15, 2, .28);
        int least = landing == null ? 2 : 4, steps;
        if (item.Has("steps"))
        {
            double count = item.Number("steps", least, 200);
            if (count % 1 != 0) throw new InvalidDataException($"{what} steps comes to {PropSettings.Plain(count)}, but it has to be a whole number. Use round( ) in its formula.");
            steps = (int)count;
        }
        else steps = Math.Clamp((int)Math.Round(height / .17), least, 200);
        double rise = height / steps, slope = Math.Atan(rise / tread) * 180 / Math.PI;
        if (slope >= Steepest)
        {
            double limit = Math.Tan((Steepest - .1) * Math.PI / 180);
            int needed = (int)Math.Ceiling(height / (tread * limit));
            throw new InvalidDataException($"{what} climb {Plain(height)} m at {Plain(slope)} degrees, and players can't walk up {Plain(Steepest)} or more. " +
                $"Give it {(needed > 200 ? "" : $"at least {needed} \"steps\", or ")}a \"tread\" of {Plain(Math.Ceiling(rise / limit * 100) / 100)} m or deeper.");
        }

        // The landing is the last step of the first flight, as the upper floor is of the second.
        int first = landing == null ? steps : steps / 2;
        double run = (first - 1) * tread, half = width / 2, level = first * rise;
        List<Flight> flights = [new(0, 0, 0, -1, first, 0, rise, tread)];
        Area? flat = null;
        if (landing != null)
        {
            int side = landing == "right" ? 1 : -1;
            flights.Add(landing == "back" ? new(-width, -run, 0, 1, steps - first, level, rise, tread) : new(side * half, -run - half, side, 0, steps - first, level, rise, tread));
            flat = new(landing == "back" ? -half - width : -half, -run - width, half, -run);
        }
        return (new(what, item.Word("name") ?? $"Stairs {number}", material, at, turn, width, height, steps, open, rail != null, from, to, [.. flights], flat, level) { Guard = guard != null }, rail, guard);
    }

    // A room without a floor of its own can stand on the ceiling of the one below.
    static bool Floored(PlaceRooms.Room room) => room.On is { HasCeiling: true };
    static string Inner(string what) => char.ToLowerInvariant(what[0]) + what[1..];

    // ---------------------------------------------------------------- openings

    // Cuts the floor it leads to, and the ceilings below that, wherever a player on the stairs would
    // have less than the headroom over the steps.
    static void Open(Stair stair)
    {
        if (stair.To is not { } to) return;
        var slabs = new List<(PlaceRooms.Room Room, PlaceRooms.Slab Slab)>();
        void Add(PlaceRooms.Room? room, PlaceRooms.Slab? slab) { if (slab != null && slab.Bottom > stair.At.Y && slab.Top < stair.At.Y + stair.Height + .01 && !slabs.Any(s => s.Slab == slab)) slabs.Add((room!, slab)); }
        Add(to, to.Floor);
        Add(stair.From, stair.From?.Ceiling);
        Add(to.On, to.On?.Ceiling);
        double half = stair.Width / 2;
        foreach (var (room, slab) in slabs)
        {
            // A floor and the ceiling right under it open at the same place.
            double clear = slabs.Where(s => Math.Abs(s.Slab.Bottom - slab.Bottom) < .5).Min(s => s.Slab.Bottom) - Headroom - stair.At.Y;
            var needed = new List<Area>();
            foreach (var f in stair.Flights)
            {
                // From where the walking line comes too near the slab, to the edge of the floor it ends on.
                double s = Math.Max(-f.Tread, Math.Floor(f.Tread * ((clear - f.Base) / f.Rise - 1) * 100) / 100);
                if (s < f.Length) needed.Add(f.Area(s, f.Length, -half, half));
            }
            if (stair.Landing is { } land && stair.LandingAt > clear) needed.Add(land);
            foreach (var hole in needed)
                if (stair.ToPlace(hole).Shared(room.Inside) is { } inside)
                {
                    room.Cut(slab, inside);
                    if (slab == (to.Floor ?? to.On!.Ceiling)) stair.Openings.Add(inside);
                }
        }
    }

    // ---------------------------------------------------------------- what it is made of

    static void Build(Stair stair, string? rail, string? guard, List<Stair> all)
    {
        double half = stair.Width / 2, thin = stair.Thin, depth = stair.Depth;
        string material = stair.Material;

        void Block(string name, Area a, double y0, double y1, string look, string? collision = "none")
        {
            var box = PlaceRooms.Box(name, [PlaceRooms.Round(a.X1 - a.X0), PlaceRooms.Round(y1 - y0), PlaceRooms.Round(a.Z1 - a.Z0)],
                [PlaceRooms.Round((a.X0 + a.X1) / 2), PlaceRooms.Round((y0 + y1) / 2), PlaceRooms.Round((a.Z0 + a.Z1) / 2)], look);
            if (collision != null) box["collision"] = collision;
            stair.Parts.Add(box);
        }
        // An outline seen from the side of a flight, stretched between two distances from its middle.
        void Slant(string name, Flight f, (double S, double Y)[] outline, double q0, double q1, string look, string collision)
        {
            var points = new JsonArray();
            foreach (double q in new[] { q0, q1 })
                foreach (var (s, y) in outline.Distinct())
                {
                    V p = f.Spot(s, q, y);
                    points.Add(new JsonArray(PlaceRooms.Round(p.X), PlaceRooms.Round(p.Y), PlaceRooms.Round(p.Z)));
                }
            stair.Parts.Add(new JsonObject { ["name"] = name, ["shape"] = "hull", ["points"] = points, ["material"] = look, ["collision"] = collision });
        }

        foreach (var f in stair.Flights)
        {
            for (int k = 1; k < f.Risers; k++)
            {
                double top = f.Base + k * f.Rise;
                Block($"Step {(f == stair.Flights[0] ? 0 : stair.Flights[0].Risers) + k}", f.Area((k - 1) * f.Tread, k * f.Tread, stair.Open ? Beam - half : -half, stair.Open ? half - Beam : half), stair.Open ? top - thin : 0, top, material);
            }
            // The ramp starts one tread before the first step, where the line through the steps meets the floor.
            if (!stair.Open) { Slant("Ramp", f, [(-f.Tread, 0), (-f.Tread, f.Base), (f.Length, f.Top), (f.Length, 0)], -half, half, material, "only"); continue; }
            // Underneath, everything ends at the floor.
            var below = new List<(double S, double Y)> { (f.Length, Math.Max(0, f.Top - depth)) };
            double low = f.Line(0) - depth, meets = f.Tread * ((depth - f.Base) / f.Rise - 1);
            if (low >= 0) below.Add((0, low));
            else if (meets < f.Length) below.Add((meets, 0));
            Slant("Ramp", f, [(-f.Tread, f.Base), (f.Length, f.Top), .. below], -half, half, material, "only");
            foreach (var (q0, q1) in new[] { (-half, Beam - half), (half - Beam, half) })
                Slant("Side", f, [(0, Math.Max(0, low)), (0, f.Line(0)), (f.Length, f.Top), .. below], q0, q1, material, "none");
        }
        if (stair.Landing is { } land) Block("Landing", land, stair.Open ? stair.LandingAt - thin - Under : 0, stair.LandingAt, material, null);

        // Steps are easy to fall off on the way through a doorway, so what you see of a rail is backed by
        // one thin sheet that a player can't slip through.
        void Bar(Area line, double y, bool lower, double height, string look)
        {
            bool across = line.X1 - line.X0 > line.Z1 - line.Z0;
            Area Wide(double by) => across ? line with { Z0 = line.Z0 - by, Z1 = line.Z1 + by } : line with { X0 = line.X0 - by, X1 = line.X1 + by };
            // Where two bars meet at a corner, their tops must not lie in one plane.
            double nudge = across ? 0 : .002;
            Block("Bar", Wide(.025 - nudge), y + height - .05, y + height - nudge, look);
            if (lower) Block("Bar", Wide(.015 - nudge), y + height / 2 - .015, y + height / 2 + .015 - nudge, look);
            double length = across ? line.X1 - line.X0 : line.Z1 - line.Z0;
            int posts = Math.Max(1, (int)Math.Ceiling((length - .1) / 1.2));
            for (int i = 0; i <= posts; i++)
            {
                double t = .025 + (length - .05) * i / posts, x = across ? line.X0 + t : line.X0, z = across ? line.Z0 : line.Z0 + t;
                Block("Post", new(x - .018, z - .018, x + .018, z + .018), y, y + height - .025, look);
            }
            Block("Barrier", Wide(.02), y, y + height, look, "only");
        }

        if (rail != null)
        {
            double edge = half - .03;
            foreach (var f in stair.Flights)
                foreach (double q in new[] { -edge, edge })
                {
                    Slant("Handrail", f, [(0, f.Line(0) + Handrail - .05), (0, f.Line(0) + Handrail), (f.Length, f.Top + Handrail), (f.Length, f.Top + Handrail - .05)], q - .025, q + .025, rail, "none");
                    int count = f.Risers - 1, posts = Math.Max(1, (int)Math.Ceiling((count - 1) * f.Tread / 1.2));
                    foreach (int k in Enumerable.Range(0, posts + 1).Select(i => (int)Math.Round((count - 1.0) * i / posts)).Distinct())
                    {
                        double s = (k + .5) * f.Tread;
                        Block("Post", f.Area(s - .018, s + .018, q - .018, q + .018), f.Base + (k + 1) * f.Rise, f.Line(s) + Handrail - .025, rail);
                    }
                    Slant("Barrier", f, [(0, f.Line(0)), (0, f.Line(0) + Handrail), (f.Length, f.Top + Handrail), (f.Length, f.Top)], q - .02, q + .02, rail, "only");
                }
            if (stair.Landing is { } a)
            {
                double x0 = a.X0 + .03, x1 = a.X1 - .03, back = a.Z0 + .03;
                Bar(new(x0, back, x1, back), stair.LandingAt, false, Handrail, rail);
                // The sides nobody walks through.
                bool left = stair.Flights[1].Dx < 0, right = stair.Flights[1].Dx > 0;
                if (!right) Bar(new(x1, back, x1, a.Z1), stair.LandingAt, false, Handrail, rail);
                if (!left) Bar(new(x0, back, x0, a.Z1), stair.LandingAt, false, Handrail, rail);
            }
        }
        if (guard != null)
            foreach (var line in Edges(stair).SelectMany(line => Clear(line, stair, all)))
            {
                Bar(line, stair.Height, true, Railing, guard);
                // As thick as the bar, but no longer, since it may end right beside another stair.
                var (x, z) = line.X1 - line.X0 > line.Z1 - line.Z0 ? (0, .025) : (.025, 0.0);
                stair.Railings.Add(stair.Stand(new(line.X0 - x, line.Z0 - z, line.X1 + x, line.Z1 + z), stair.Height, stair.Height + Railing));
            }
    }

    // The parts of a railing that leave the other stairs free, such as the next ones up in a stairwell,
    // which often climb right over the opening.
    static IEnumerable<Area> Clear(Area line, Stair stair, List<Stair> all)
    {
        const double step = .01, least = .1;
        double dx = line.X1 - line.X0, dz = line.Z1 - line.Z0, length = dx + dz, floor = stair.At.Y + stair.Height;
        int count = Math.Max(1, (int)Math.Ceiling(length / step));
        var others = all.Where(s => s != stair).ToList();
        bool Free(int i)
        {
            double t = (i + .5) / count;
            V p = stair.Place(new((float)(line.X0 + dx * t), 0, (float)(line.Z0 + dz * t)));
            return !others.Any(s => s.Crosses(p, floor, floor + Railing));
        }
        int from = 0;
        for (int i = 0; i <= count; i++)
        {
            if (i < count && Free(i)) continue;
            if (from == 0 && i == count) yield return line;
            else if ((i - from) * length / count >= least)
            {
                double a = (double)from / count, b = (double)i / count;
                yield return new(PlaceRooms.Round(line.X0 + dx * a), PlaceRooms.Round(line.Z0 + dz * a), PlaceRooms.Round(line.X0 + dx * b), PlaceRooms.Round(line.Z0 + dz * b));
            }
            from = i + 1;
        }
    }

    // The lines a railing upstairs follows, in the stairs' own frame: round the opening a little way in
    // from its edge, but not where the stairs come out or where the room has a wall.
    static List<Area> Edges(Stair stair)
    {
        const double off = .04;
        var holes = stair.Openings.Select(stair.ToLocal).ToList();
        var last = stair.Flights[^1];
        var exit = last.Area(last.Length - .01, last.Length + .01, -stair.Width / 2, stair.Width / 2);
        var room = stair.To!;
        bool Inside(double x, double z) => holes.Any(h => h.Holds(x, z));
        bool Wall(double x, double z)
        {
            V p = stair.Place(new((float)x, 0, (float)z));
            bool Built(string side) => room.Walled && !room.Skip.Contains(side);
            var a = room.Inside;
            return p.X > a.X1 - .08 && Built("left") || p.X < a.X0 + .08 && Built("right") || p.Z > a.Z1 - .08 && Built("front") || p.Z < a.Z0 + .08 && Built("back");
        }
        double[] xs = [.. holes.Append(exit).SelectMany(h => new[] { h.X0, h.X1 }).Distinct().Order()], zs = [.. holes.Append(exit).SelectMany(h => new[] { h.Z0, h.Z1 }).Distinct().Order()];
        var found = new List<Area>();
        // Every grid line in turn, first those along x. Side is where the floor is.
        foreach (bool across in new[] { true, false })
            foreach (double line in across ? zs : xs)
                foreach (int side in new[] { -1, 1 })
                {
                    double[] marks = across ? xs : zs;
                    (double From, double To)? run = null;
                    void Finish()
                    {
                        if (run is not var (from, to) || to - from < .05) { run = null; return; }
                        // Round an outer corner the two railings meet beyond the edge.
                        bool Corner(double end, double way)
                        {
                            var (x, z) = across ? (end, line) : (line, end);
                            return !(across ? Inside(end + way * .005, line - side * .005) : Inside(line - side * .005, end + way * .005)) && !Wall(x, z) && !exit.Holds(x, z, .02);
                        }
                        if (Corner(from, -1)) from -= off + .02;
                        if (Corner(to, 1)) to += off + .02;
                        double at = line + side * off;
                        found.Add(across ? new(from, at, to, at) : new(at, from, at, to));
                        run = null;
                    }
                    for (int i = 0; i + 1 < marks.Length; i++)
                    {
                        double middle = (marks[i] + marks[i + 1]) / 2;
                        var (x, z) = across ? (middle, line) : (line, middle);
                        var (dx, dz) = across ? (0, side * .005) : (side * .005, 0.0);
                        bool edge = Inside(x - dx, z - dz) && !Inside(x + dx, z + dz) && !exit.Holds(x, z) && !Wall(x + dx, z + dz);
                        if (!edge) { Finish(); continue; }
                        run = (run?.From ?? marks[i], marks[i + 1]);
                    }
                    Finish();
                }
        return [.. found.Select(a => new Area(PlaceRooms.Round(a.X0), PlaceRooms.Round(a.Z0), PlaceRooms.Round(a.X1), PlaceRooms.Round(a.Z1)))];
    }
}
