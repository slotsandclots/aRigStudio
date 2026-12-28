using System.Globalization;
using Solid = Studio.PlaceBuilder.Solid;

namespace Studio;

// The roofs of a place: flat, shed (one slope), gable (two) and hip (four). A roof covers a box: the
// one round the outside walls of the rooms it is "over", or one given with "at" and "size".
//
// Every slope starts at the box's edge at height 0, the top of the wall, and rises inward at the same
// pitch. So the underside at any point is the lowest of the slopes there, which also says where they
// meet: the box is shared out between them, and each slope becomes one slab with upright cuts where
// it meets the next. They touch without overlapping. Past the edge the slopes carry on down as eaves.
internal static class PlaceRoofs
{
    static readonly string[] Kinds = ["flat", "shed", "gable", "hip"];
    // The sides in the order a quarter turn takes them: +Z goes to +X, then to -Z, then to -X.
    static readonly string[] Around = ["front", "left", "back", "right"];
    // Hull points can't be further out than this.
    const double Farthest = 100;
    // Closer than this counts as touching.
    const float Touch = .02f;

    // Base is where the wall tops are and the box is measured from X0, Z0 to X1, Z1. Overhangs are by
    // side, in the order of Around. Rise is metres up per metre inward and Upright the slab's
    // thickness measured straight up.
    public sealed record Roof(string What, string Name, string Kind, PlaceRooms.Room[] Over, double Base, double X0, double X1, double Z0, double Z1,
        double[] Overhang, string[] Slopes, double Rise, double Upright)
    {
        public string Id { get; init; } = "";
        public string Title { get; init; } = "";
        public JsonArray Parts { get; init; } = [];
        public V At => new((float)((X0 + X1) / 2), (float)Base, (float)((Z0 + Z1) / 2));
        public float Turn { get; init; }

        // The outline with the overhangs.
        public float Left => (float)(X1 + Overhang[1]);
        public float Right => (float)(X0 - Overhang[3]);
        public float Front => (float)(Z1 + Overhang[0]);
        public float Back => (float)(Z0 - Overhang[2]);
        public Footprint Footprint => new((Left + Right) / 2, (Front + Back) / 2, (Left - Right) / 2, (Front - Back) / 2, 0);
        public bool Covers(float x, float z, float slack = 0) => x > Right - slack && x < Left + slack && z > Back - slack && z < Front + slack;

        // The height of the underside and of the top over a point.
        public float Under(double x, double z) => (float)(Base + (Slopes.Length == 0 ? 0 : Rise * Slopes.Min(s => s switch { "front" => Z1 - z, "back" => z - Z0, "left" => X1 - x, _ => x - X0 })));
        public float Top(double x, double z) => Under(x, z) + (float)Upright;
        public float Lowest => new[] { Under(Left, Front), Under(Left, Back), Under(Right, Front), Under(Right, Back) }.Min();

        // Whether an upright box reaches the slabs anywhere.
        public bool Meets(V low, V high, float slack)
        {
            float x0 = MathF.Max(low.X, Right - slack), x1 = MathF.Min(high.X, Left + slack), z0 = MathF.Max(low.Z, Back - slack), z1 = MathF.Min(high.Z, Front + slack);
            return x0 < x1 && z0 < z1 && Spots(x0, x1, z0, z1).Any(p => low.Y < Top(p.X, p.Z) + slack && high.Y > Under(p.X, p.Z) - slack);
        }
        public bool Meets(Solid s, float slack)
        {
            V half = new(PlaceChecks.Reach(s, V.UnitX), PlaceChecks.Reach(s, V.UnitY), PlaceChecks.Reach(s, V.UnitZ));
            return Meets(s.Centre - half, s.Centre + half, slack);
        }
    }

    // Points spread over a rectangle, edges included.
    static IEnumerable<(float X, float Z)> Spots(float x0, float x1, float z0, float z1)
    {
        const int most = 16;
        for (int i = 0; i <= most; i++)
            for (int k = 0; k <= most; k++) yield return (x0 + (x1 - x0) * i / most, z0 + (z1 - z0) * k / most);
    }

    // ---------------------------------------------------------------- rooms under a roof

    // What a room really takes up. Its walls and slabs stop at the inside on a side it skips.
    static (double X0, double X1, double Z0, double Z1) Outside(PlaceRooms.Room r)
    {
        double Past(string side) => !r.Walled || r.Skip.Contains(side) ? 0 : r.Thick;
        return (r.At.X - r.Width / 2 - Past("right"), r.At.X + r.Width / 2 + Past("left"), r.At.Z - r.Depth / 2 - Past("back"), r.At.Z + r.Depth / 2 + Past("front"));
    }
    // The underside of its floor, or where its walls start when it has none.
    static double Bottom(PlaceRooms.Room r) => r.At.Y - (r.HasFloor ? r.Thick : 0);
    static double Top(PlaceRooms.Room r) => r.At.Y + r.Height + (r.HasCeiling ? r.Thick : 0);
    // A room that is only a floor has nothing for a roof to rest on or run into.
    static bool Stands(PlaceRooms.Room r) => r.Walled || r.HasCeiling;

    static PlaceRooms.Room[] Find(PlaceItem item, PlaceSource source, List<PlaceRooms.Room> rooms)
    {
        var names = item.WordList("over");
        if (names.Length == 0) throw new InvalidDataException($"{item.What} has an empty \"over\". List the names of the rooms it covers, like [\"Bedroom\"], or give it \"at\" and \"size\" instead.");
        return [.. names.Distinct().Select(name =>
        {
            var found = rooms.Where(r => r.Name == name).ToList();
            if (found.Count > 1) throw new InvalidDataException($"{item.What} is over room \"{name}\", but {found.Count} rooms are called that. Give each its own name.");
            if (found.Count == 1) return found[0];
            if (source.RoomsOff.Contains(name))
                throw new InvalidDataException($"{item.What} is over room \"{name}\", which its \"when\" switches off at these settings. Use two roofs, one that lists the room and one that does not, and give each a \"when\" so only one is built.");
            throw new InvalidDataException($"{item.What} is over room \"{name}\", but the recipe has no room with that name. " +
                (rooms.Count > 0 ? $"Rooms: {string.Join(", ", rooms.Select(r => r.Name))}." : "It has no rooms at all; give the roof \"at\" and \"size\" instead."));
        })];
    }

    // ---------------------------------------------------------------- building one

    public static Roof Build(PlaceItem item, PlaceSource source, List<PlaceRooms.Room> rooms)
    {
        string what = item.What, kind = item.OneOf("kind", Kinds);
        bool shed = kind == "shed", flat = kind == "flat";
        void Only(string key, bool fits, string why) { if (item.Has(key) && !fits) throw new InvalidDataException($"{what} has \"{key}\", but {why}"); }
        Only("pitch", !flat, "a flat roof has no slope. Take it out, or use kind \"shed\" for a gentle slope to one side.");
        Only("ridge", kind is "gable" or "hip", $"a {kind} roof has no ridge. Only gable and hip roofs do.");
        Only("low", shed, "only a shed roof has one low side. Take it out, or use kind \"shed\".");
        Only("gable", kind is "gable" or "shed", $"a {kind} roof leaves no open ends to fill. Only gable and shed roofs do.");

        if (item.Has("over") == (item.Has("at") || item.Has("size")))
            throw new InvalidDataException(item.Has("over") ? $"{what} has both \"over\" and \"at\" or \"size\". Use \"over\" to cover rooms, or \"at\" and \"size\" for a roof that stands on its own."
                : $"{what} needs \"over\", a list of the rooms it covers, or \"at\" and \"size\" for a roof that stands on its own.");
        PlaceRooms.Room[] over = [];
        double x0, x1, z0, z1, bottom, wall = .12;
        if (item.Has("over"))
        {
            over = Find(item, source, rooms);
            // A lower floor may have thicker walls than the one on top of it, which is the one that holds the roof.
            var holding = over.Where(r => !Beneath(r, over)).ToList();
            var boxes = holding.Select(Outside).ToList();
            (x0, x1, z0, z1) = (boxes.Min(b => b.X0), boxes.Max(b => b.X1), boxes.Min(b => b.Z0), boxes.Max(b => b.Z1));
            bottom = over.Max(Top);
            wall = holding.Min(r => r.Thick);
        }
        else
        {
            V at = item.Point("at");
            var size = item.Numbers("size", 2, .2, 2 * Farthest);
            (x0, x1, z0, z1, bottom) = (at.X - size[0] / 2, at.X + size[0] / 2, at.Z - size[1] / 2, at.Z + size[1] / 2, at.Y);
        }

        double pitch = flat ? 0 : shed ? item.Number("pitch", 1, 60, 12) : item.Number("pitch", 5, 75, 30);
        double overhang = item.Number("overhang", 0, 10, .3), thick = item.Number("thick", .02, 2, .12);
        string cover = source.Material(item.Word("material") ?? throw new InvalidDataException($"{what} needs \"material\", one of the names under \"materials\"."), $"{what} material");
        string? fill = item.Word("gable") is { } used ? source.Material(used, $"{what} gable") : null;
        double wide = x1 - x0, deep = z1 - z0;
        string along = item.Has("ridge") ? item.OneOf("ridge", ["x", "z"]) : wide >= deep - 1e-4 ? "x" : "z";
        if (kind == "hip" && (along == "x" ? wide < deep - 1e-4 : deep < wide - 1e-4))
            throw new InvalidDataException($"{what} has its ridge along the shorter side, which a hip roof can't have when all its sides slope alike. Leave out \"ridge\", or use kind \"gable\".");
        string low = item.Has("low") ? item.OneOf("low", PlaceRecipe.Walls) : "front";
        string[] slopes = kind switch { "flat" => [], "shed" => [low], "hip" => Around, _ => along == "x" ? ["front", "back"] : ["left", "right"] };

        double slant = pitch * Math.PI / 180;
        var roof = new Roof(what, item.Word("name") ?? $"{char.ToUpperInvariant(kind[0])}{kind[1..]} roof", kind, over, bottom, x0, x1, z0, z1,
            [overhang, overhang, overhang, overhang], slopes, Math.Tan(slant), thick / Math.Cos(slant));
        var against = Trim(roof, rooms);
        double tallest = Math.Max(roof.Top((x0 + x1) / 2, (z0 + z1) / 2), new[] { roof.Top(x0, z0), roof.Top(x1, z1) }.Max()) - bottom + overhang * roof.Rise;
        if (Math.Max(wide, deep) / 2 + overhang > Farthest || tallest > Farthest)
            throw new InvalidDataException($"{what} comes out {PlaceChecks.Show((float)wide)} x {PlaceChecks.Show((float)deep)} m and {PlaceChecks.Show((float)tallest)} m high. A roof can be up to {2 * Farthest} m long with its overhang and {Farthest} m high. Use several roofs, or a lower \"pitch\".");

        // The piece is made with its ridge along x, or its low side at the front, and turned into
        // place, so roofs that differ only in the way they face are one piece.
        int quarter = kind switch { "shed" => Array.IndexOf(Around, low), "gable" => along == "x" ? 0 : 1, _ => wide >= deep - 1e-4 ? 0 : 1 };
        T[] Own<T>(T[] bySide) => [.. Enumerable.Range(0, 4).Select(i => bySide[(i + quarter) % 4])];
        var (halfX, halfZ) = quarter % 2 == 0 ? (wide / 2, deep / 2) : (deep / 2, wide / 2);
        var parts = Slabs(roof, halfX, halfZ, Own(roof.Overhang), kind switch { "flat" => [], "shed" => ["front"], "gable" => ["front", "back"], _ => Around }, cover);
        if (fill != null) foreach (var part in Ends(shed, halfX, halfZ, roof.Rise, wall, Own(against), fill)) parts.Add(part);
        string size2 = $"{Cm(2 * halfX)} x {Cm(2 * halfZ)} cm";
        return roof with { Parts = parts, Turn = quarter == 3 ? -90 : quarter * 90, Title = $"{char.ToUpperInvariant(kind[0])}{kind[1..]} roof {size2}",
            Id = $"roof-{kind}-{PlaceBuilder.Slug(cover)}-{Cm(2 * halfX)}x{Cm(2 * halfZ)}" };
    }

    // Where a taller room next door has a wall all along a side, the roof ends at that wall instead of
    // sticking through it. Shortens those overhangs and says which sides touch such a wall. Rooms on
    // top of each other make one wall together, floors and ceilings included.
    static bool[] Trim(Roof roof, List<PlaceRooms.Room> rooms)
    {
        var against = new bool[4];
        for (int i = 0; i < 4; i++)
        {
            bool across = i % 2 == 0;
            // The highest the slabs get along this side's edge.
            var edge = Around[i] switch { "front" => (roof.X0, roof.X1, roof.Z1, roof.Z1), "back" => (roof.X0, roof.X1, roof.Z0, roof.Z0), "left" => (roof.X1, roof.X1, roof.Z0, roof.Z1), _ => (roof.X0, roof.X0, roof.Z0, roof.Z1) };
            double high = new[] { roof.Top(edge.Item1, edge.Item3), roof.Top(edge.Item2, edge.Item4), roof.Top((edge.Item1 + edge.Item2) / 2, (edge.Item3 + edge.Item4) / 2) }.Max();
            var beside = new List<(double Low, double High, double Gap, double From, double To)>();
            foreach (var room in rooms.Where(r => r.Walled && !roof.Over.Contains(r) && !r.Skip.Contains(Around[(i + 2) % 4])))
            {
                var o = Outside(room);
                double gap = Around[i] switch { "front" => o.Z0 - roof.Z1, "back" => roof.Z0 - o.Z1, "left" => o.X0 - roof.X1, _ => roof.X0 - o.X1 };
                if (gap > -Touch && gap < roof.Overhang[i] + 1e-6) beside.Add((Bottom(room), Top(room), gap, across ? o.X0 : o.Z0, across ? o.X1 : o.Z1));
            }
            // Rooms side by side on one floor can make up the wall between them.
            var wall = new List<(double Low, double High, double Gap)>();
            foreach (var storey in beside.GroupBy(b => Math.Round(b.Low, 2)))
            {
                double done = (across ? roof.X0 : roof.Z0) + .2;
                foreach (var part in storey.OrderBy(p => p.From)) if (part.From < done + Touch) done = Math.Max(done, part.To);
                if (done > (across ? roof.X1 : roof.Z1) - .2) foreach (var part in storey) wall.Add((part.Low, storey.Min(p => p.High), part.Gap));
            }
            // From the wall tops upward, one storey after another.
            double reached = roof.Base;
            var used = new List<double>();
            foreach (var (low, top, gap) in wall.OrderBy(w => w.Low))
                if (low < reached + Touch && top > roof.Base + 1e-6) { reached = Math.Max(reached, top); used.Add(gap); }
            if (used.Count == 0 || reached < high - Touch) continue;
            roof.Overhang[i] = Math.Max(0, used.Min());
            against[i] = used.Max() < Touch;
        }
        return against;
    }

    // One slab for each slope, or a single level one.
    static JsonArray Slabs(Roof roof, double halfX, double halfZ, double[] past, string[] slopes, string material)
    {
        // Metres inward from the edge a slope starts at.
        double In(string side, (double X, double Z) p) => side switch { "front" => halfZ - p.Z, "back" => halfZ + p.Z, "left" => halfX - p.X, _ => halfX + p.X };
        List<(double X, double Z)> all = [(-halfX - past[3], -halfZ - past[2]), (halfX + past[1], -halfZ - past[2]), (halfX + past[1], halfZ + past[0]), (-halfX - past[3], halfZ + past[0])];
        var parts = new JsonArray();
        if (slopes.Length == 0) parts.Add(Hull("Roof", all.SelectMany(p => new[] { (p.X, 0, p.Z), (p.X, roof.Upright, p.Z) }), material));
        foreach (string side in slopes)
        {
            // The part of the outline where this slope is the lowest one.
            var area = all;
            foreach (string other in slopes.Where(s => s != side)) area = Clip(area, p => In(side, p) - In(other, p));
            if (area.Count < 3) continue;
            parts.Add(Hull($"{char.ToUpperInvariant(side[0])}{side[1..]} slope", area.SelectMany(p => new[] { (p.X, In(side, p) * roof.Rise, p.Z), (p.X, In(side, p) * roof.Rise + roof.Upright, p.Z) }), material));
        }
        return parts;
    }

    // The part of an outline where a value that changes evenly is not above zero.
    static List<(double X, double Z)> Clip(List<(double X, double Z)> area, Func<(double X, double Z), double> value)
    {
        var kept = new List<(double X, double Z)>();
        for (int i = 0; i < area.Count; i++)
        {
            var (a, b) = (area[i], area[(i + 1) % area.Count]);
            double u = value(a), v = value(b);
            if (u <= 1e-9) kept.Add(a);
            if (u < -1e-9 && v > 1e-9 || u > 1e-9 && v < -1e-9) kept.Add((a.X + (b.X - a.X) * u / (u - v), a.Z + (b.Z - a.Z) * u / (u - v)));
        }
        return kept;
    }

    // The upright walls under the open ends: two triangles under a gable, and two triangles and the
    // high wall under a shed. They stand on the walls below, flush with the outside. A side that
    // stands against a taller room has that room's wall already.
    static IEnumerable<JsonObject> Ends(bool shed, double halfX, double halfZ, double rise, double wall, bool[] against, string material)
    {
        double wx = Math.Min(wall, halfX), wz = Math.Min(wall, halfZ), from = -halfZ;
        double Up(double z) => (halfZ - z) * rise;
        if (shed && !against[2])
        {
            from += wz;
            yield return Hull("High wall", new[] { -halfX, halfX }.SelectMany(x => new[] { (x, 0, -halfZ), (x, Up(-halfZ), -halfZ), (x, 0, from), (x, Up(from), from) }), material);
        }
        foreach (int side in new[] { 1, -1 })
            if (!against[side == 1 ? 1 : 3])
                yield return Hull(side == 1 ? "Left end" : "Right end", new[] { side * halfX, side * (halfX - wx) }.SelectMany(x => new[]
                    { (x, 0, halfZ), (x, 0, from), shed ? (x, Up(from), from) : (x, Up(0), 0d) }), material);
    }

    static JsonObject Hull(string name, IEnumerable<(double X, double Y, double Z)> points, string material)
    {
        static double Round(double v) => Math.Round(v, 5) + 0.0;
        return new()
        {
            ["name"] = name, ["shape"] = "hull", ["material"] = material,
            ["points"] = new JsonArray([.. points.Select(p => (JsonNode)new JsonArray(Round(p.X), Round(p.Y), Round(p.Z)))])
        };
    }

    static string Cm(double v) => Math.Round(v * 100).ToString("0", CultureInfo.InvariantCulture);

    // ---------------------------------------------------------------- hints

    // Looks for roofs that build without complaint but are likely to be wrong, like PlaceChecks.
    public static void Look(List<Roof> roofs, List<PlaceRooms.Room> rooms, List<Standing> placed, List<string> warnings)
    {
        var found = new List<string>();
        for (int i = 0; i < roofs.Count; i++)
        {
            var roof = roofs[i];
            foreach (var room in roof.Over.Where(r => r.Walled && Top(r) < roof.Base - Touch && !Beneath(r, roof.Over) && Bare(r, roof.Over)))
                found.Add($"{roof.What} rests on the tallest room it covers, so there is a gap of {PlaceChecks.Show((float)(roof.Base - Top(room)))} m above {PlaceChecks.Inner(room.What)}. Give its rooms the same height and all of them a ceiling or none, or give that room its own roof.");
            foreach (var room in rooms.Where(r => Stands(r) && !roof.Over.Contains(r)))
            {
                var o = Outside(room);
                V low = new((float)o.X0 + Touch, (float)Bottom(room) + Touch, (float)o.Z0 + Touch), high = new((float)o.X1 - Touch, (float)Top(room) - Touch, (float)o.Z1 - Touch);
                if (roof.Meets(low, high, 0))
                    found.Add($"{room.What} pokes through {PlaceChecks.Inner(roof.What)}. Raise the roof, make its \"overhang\" or \"size\" smaller, or put the room in its \"over\" list.");
            }
            foreach (var room in rooms.Where(r => !Stands(r) && r.HasFloor && !roof.Over.Contains(r)))
            {
                var o = Outside(room);
                if (roof.Meets(new((float)o.X0 + Touch, (float)Bottom(room) + Touch, (float)o.Z0 + Touch), new((float)o.X1 - Touch, room.At.Y - Touch, (float)o.Z1 - Touch), 0))
                    found.Add($"The floor of {PlaceChecks.Inner(room.What)} runs through {PlaceChecks.Inner(roof.What)}. A room with a ceiling needs no roof under a floor, so leave one of the two out.");
            }
            for (int k = i + 1; k < roofs.Count; k++)
                if (Cross(roof, roofs[k]))
                    found.Add($"{roof.What} and {PlaceChecks.Inner(roofs[k].What)} run through each other. That is fine for a wing whose roof joins the main one; otherwise move them apart, use a smaller \"overhang\", or cover all the rooms with one roof.");
            if (!rooms.Any(r => Stands(r) && Outside(r) is var o && roof.Meets(new((float)o.X0, r.At.Y, (float)o.Z0), new((float)o.X1, (float)Top(r), (float)o.Z1), .1f)) &&
                !placed.Any(p => p.Parts.Any(part => roof.Meets(part, .1f))))
                found.Add($"{roof.What} hangs in the air: no wall, ceiling or placed piece reaches up to it. Put posts under it with \"place\", or move it down onto what should hold it.");
            foreach (var (room, m, way) in PlaceChecks.Doors(rooms))
            {
                var gap = m.Gap!.Value;
                float floor = room.At.Y + gap.Low.Y;
                // A step in front of the door, on either side of it.
                float? hang = new[] { -.6f, -.3f, .3f, .6f }.Select(d => way.Centre + way.Z * d).Where(p => roof.Covers(p.X, p.Z)).Select(p => roof.Under(p.X, p.Z))
                    .Where(y => y > floor && y < floor + MathF.Min(PlaceChecks.LowDoor, gap.High.Y - gap.Low.Y)).Select(y => (float?)(y - floor)).Min();
                if (hang is { } clear)
                    found.Add($"{roof.What} hangs {PlaceChecks.Show(clear)} m above the floor in front of {PlaceChecks.Opening(room, m)}, too low to walk under. Use a smaller \"overhang\" or \"pitch\", or raise the walls.");
            }
        }
        PlaceChecks.Tell(warnings, found, "problems with roofs");
    }

    // Whether covered rooms stand over all of a room, apart from walls that stick out further.
    static bool Beneath(PlaceRooms.Room room, PlaceRooms.Room[] over)
    {
        var above = over.Where(r => r != room && Top(r) > Top(room) + Touch && r.At.Y > Top(room) - Touch).Select(Outside).ToList();
        var i = room.Inside;
        return Spots((float)i.X0, (float)i.X1, (float)i.Z0, (float)i.Z1).All(p => above.Any(o => p.X > o.X0 - Touch && p.X < o.X1 + Touch && p.Z > o.Z0 - Touch && p.Z < o.Z1 + Touch));
    }

    // Whether any of a room has no taller covered room above it. On stacked floors only the top one meets the roof.
    static bool Bare(PlaceRooms.Room room, PlaceRooms.Room[] over)
    {
        var above = over.Where(r => r != room && Top(r) > Top(room) + Touch).Select(Outside).ToList();
        var o = Outside(room);
        return Spots((float)o.X0 + .05f, (float)o.X1 - .05f, (float)o.Z0 + .05f, (float)o.Z1 - .05f)
            .Any(p => !above.Any(a => p.X > a.X0 - Touch && p.X < a.X1 + Touch && p.Z > a.Z0 - Touch && p.Z < a.Z1 + Touch));
    }

    static bool Cross(Roof a, Roof b)
    {
        float x0 = MathF.Max(a.Right, b.Right) + Touch, x1 = MathF.Min(a.Left, b.Left) - Touch, z0 = MathF.Max(a.Back, b.Back) + Touch, z1 = MathF.Min(a.Front, b.Front) - Touch;
        if (x0 >= x1 || z0 >= z1) return false;
        bool over = false, under = false;
        foreach (var (x, z) in Spots(x0, x1, z0, z1))
        {
            if (a.Under(x, z) > b.Top(x, z) - Touch) over = true;
            else if (b.Under(x, z) > a.Top(x, z) - Touch) under = true;
            else return true;
        }
        // Thin slabs can pass each other between two spots.
        return over && under;
    }

    // The ground roofs take up for a scatter. One over rooms counts like the rooms. Under an open
    // shelter things may be scattered, unless it is low or they would reach it.
    public static IEnumerable<Footprint> Taken(List<Roof> roofs, PlaceItem scatter, Ground? ground, float tallest)
    {
        var at = scatter.Numbers("at", 2, -10000, 10000, [0, 0]);
        var size = scatter.Has("size") ? scatter.Numbers("size", 2, 0, 10000) : [10000, 10000];
        foreach (var roof in roofs)
        {
            var f = roof.Footprint;
            if (roof.Over.Length > 0)
            {
                // Inside the building the rooms themselves say what is free.
                if (Math.Abs(at[0] - f.X) + size[0] / 2 > f.HalfWidth + .001 || Math.Abs(at[1] - f.Z) + size[1] / 2 > f.HalfDepth + .001) yield return f;
                continue;
            }
            float land = ground == null ? 0 : Spots(roof.Right, roof.Left, roof.Back, roof.Front).Where(p => ground.Contains(p.X, p.Z)).Select(p => ground.HeightAt(p.X, p.Z)).DefaultIfEmpty(0).Max();
            if (roof.Lowest - land < MathF.Max(2, tallest)) yield return f;
        }
    }
}
