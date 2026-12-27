using System.Globalization;
using Solid = Studio.PlaceBuilder.Solid;

namespace Studio;

// Something placed by hand: its outer box, the box round what it stands on, a box round each of its
// parts, and whether it was asked to stand on the ground.
internal sealed record Standing(string Name, Solid Body, Solid Feet, Solid[] Parts, bool OnGround);

// Looks over a planned place for things that build without complaint but spoil it for a player: a
// door that leads into a wall, rooms with a hole between them, furniture in a doorway or in the
// air. They are hints and never stop a build, since any of them may be meant.
internal static class PlaceChecks
{
    const int MostWarnings = 8, Enough = 200;
    // Bounds that overlap by less than this may just be touching, or a leg on a thick rug.
    const float Clash = .05f;
    // What a player in most games needs: room to pass, and steps low enough to walk up.
    const float Passage = .8f, NarrowDoor = .75f, HighStep = .45f;
    internal const float LowDoor = 1.9f;
    // A railing is only five centimetres thick, so less than Clash already means it is in the way.
    const float Rail = .02f;
    const double SteepPath = 40;

    public static void Look(List<PlaceRooms.Room> rooms, List<PlaceStairs.Stair> stairs, List<PlaceRoofs.Roof> roofs, List<Standing> placed, Ground? ground, List<string> warnings)
    {
        var told = Rooms(rooms, warnings);
        Doorways(rooms, stairs, roofs, placed, ground, told, warnings);
        Stairs(rooms, stairs, roofs, placed, ground, warnings);
        PlaceRoofs.Look(roofs, rooms, placed, warnings);
        Clashes(rooms, stairs, placed, warnings);
        Footing(rooms, stairs, roofs, placed, ground, warnings);
        if (ground?.SteepestPath() is { } steep && steep.Degrees > SteepPath)
            warnings.Add($"Ground: a path is {Math.Round(steep.Degrees)} degrees steep near [{Show(steep.X)}, {Show(steep.Z)}], and players can't walk up much more than 40. Use lower \"hills\", a larger \"hillSize\", a wider \"blend\", or another route.");
    }

    internal static string Show(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);
    // "Room 2" in the middle of a sentence.
    internal static string Inner(string what) => what[..1].ToLowerInvariant() + what[1..];

    // Adds up to `most` of one kind of hint, then only how many more there are.
    internal static void Tell(List<string> warnings, List<string> found, string more, int most = 5)
    {
        warnings.AddRange(found.Take(most));
        if (found.Count > most) warnings.Add($"{found.Count - most} more {more} like these are not listed.");
    }

    // ---------------------------------------------------------------- rooms next to each other

    // Rooms are never turned, so their walls and gaps are upright boxes along the axes.
    readonly record struct Box(V Low, V High)
    {
        public static Box Of(PlaceRooms.Module m, PlaceRooms.Block b)
        {
            var s = Solid.Of(b.Low, b.High, m.At, new(0, m.Turn, 0), 1);
            V half = new(MathF.Abs(s.X.X) * s.Half.X + MathF.Abs(s.Z.X) * s.Half.Z, s.Half.Y, MathF.Abs(s.X.Z) * s.Half.X + MathF.Abs(s.Z.Z) * s.Half.Z);
            return new(s.Centre - half, s.Centre + half);
        }
        // The least of the three sides of what two boxes share; zero or less when they are apart.
        public float Shared(Box o)
        {
            V size = V.Min(High, o.High) - V.Max(Low, o.Low);
            return MathF.Min(size.X, MathF.Min(size.Y, size.Z));
        }
        // Whether two walls run along each other, rather than only meeting at a corner.
        public bool Along(Box o)
        {
            V size = V.Min(High, o.High) - V.Max(Low, o.Low);
            float least = MathF.Min(size.X, MathF.Min(size.Y, size.Z)), most = MathF.Max(size.X, MathF.Max(size.Y, size.Z));
            return least > .02f && size.X + size.Y + size.Z - least - most > .3f;
        }
        public bool Holds(V p, float slack = .005f) =>
            p.X > Low.X - slack && p.X < High.X + slack && p.Y > Low.Y - slack && p.Y < High.Y + slack && p.Z > Low.Z - slack && p.Z < High.Z + slack;
    }

    static List<Box> Walls(PlaceRooms.Room room) => [.. room.Modules.SelectMany(m => m.Solid.Select(b => Box.Of(m, b)))];
    static List<(PlaceRooms.Module Module, Box Hole)> Gaps(PlaceRooms.Room room) =>
        [.. room.Modules.Where(m => m.Gap != null).Select(m => (m, Box.Of(m, m.Gap!.Value)))];
    static Box Inside(PlaceRooms.Room r) =>
        new(r.At - new V((float)r.Width / 2, 0, (float)r.Depth / 2), r.At + new V((float)r.Width / 2, (float)r.Height, (float)r.Depth / 2));
    internal static string Opening(PlaceRooms.Room room, PlaceRooms.Module m) => $"the {m.Kind} in the {m.Wall} wall of {Inner(room.What)}";

    // Returns the pairs it has something to say about.
    static HashSet<(PlaceRooms.Room, PlaceRooms.Room)> Rooms(List<PlaceRooms.Room> rooms, List<string> warnings)
    {
        var walls = rooms.Select(Walls).ToList();
        var gaps = rooms.Select(Gaps).ToList();
        var inside = rooms.Select(Inside).ToList();
        var found = new List<string>();
        var told = new HashSet<(PlaceRooms.Room, PlaceRooms.Room)>();
        for (int i = 0; i < rooms.Count; i++)
            for (int k = i + 1; k < rooms.Count; k++)
            {
                if (V.DistanceSquared(rooms[i].At, rooms[k].At) > MathF.Pow(Reach(rooms[i]) + Reach(rooms[k]), 2)) continue;
                string a = rooms[i].What, b = Inner(rooms[k].What);
                if (Stacked(rooms[i], rooms[k]) is { } stacked)
                {
                    if (stacked.Length == 0) continue;
                    found.Add(stacked);
                }
                else if (inside[i].Shared(inside[k]) > .02f || walls[i].Any(w => inside[k].Shared(w) > .02f) || walls[k].Any(w => inside[i].Shared(w) > .02f))
                    found.Add($"{a} and {b} run into each other. Leave one wall thickness between their insides: the second one's \"at\" is half of each room's size plus the wall away.");
                else if (walls[i].Any(w => walls[k].Any(w.Along)))
                {
                    string blocked = gaps[i].Where(g => walls[k].Any(w => w.Shared(g.Hole) > .02f)).Select(g => Opening(rooms[i], g.Module))
                        .Concat(gaps[k].Where(g => walls[i].Any(w => w.Shared(g.Hole) > .02f)).Select(g => Opening(rooms[k], g.Module))).FirstOrDefault() is { } hole ? $", which also closes {hole}" : "";
                    found.Add($"{a} and {b} both build the wall between them{blocked}. Leave it out of one of them with \"skip\".");
                }
                else continue;
                told.Add((rooms[i], rooms[k]));
                told.Add((rooms[k], rooms[i]));
            }

        // A wall left out for a neighbour has to be covered by it everywhere, or there is a hole.
        for (int i = 0; i < rooms.Count; i++)
            foreach (string side in rooms[i].Skip.Distinct())
            {
                var room = rooms[i];
                bool across = side is "front" or "back";
                float line = (float)((across ? room.Depth : room.Width) / 2 + room.Thick / 2), length = (float)(across ? room.Width : room.Depth), outward = side is "front" or "left" ? 1 : -1;
                V At(float along, float y, float off) => room.At + (across ? new V(along, y, outward * (line + off)) : new V(outward * (line + off), y, along));
                // Everything next door that can fill it: walls, their doors and windows, and rooms that
                // are open on this side too.
                var slab = new Box(V.Min(At(-length / 2, 0, -.02f), At(length / 2, 0, .02f)), V.Max(At(-length / 2, (float)room.Height, -.02f), At(length / 2, (float)room.Height, .02f)));
                var beyond = new Box(V.Min(At(-length / 2, 0, 0), At(length / 2, 0, (float)room.Thick / 2 + .05f)), V.Max(At(-length / 2, (float)room.Height, 0), At(length / 2, (float)room.Height, (float)room.Thick / 2 + .05f)));
                var fill = new List<Box>();
                for (int k = 0; k < rooms.Count; k++)
                {
                    if (k == i || V.DistanceSquared(room.At, rooms[k].At) > MathF.Pow(Reach(room) + Reach(rooms[k]), 2)) continue;
                    fill.AddRange(walls[k].Concat(gaps[k].Select(g => g.Hole)).Where(b => b.Shared(slab) > .01f));
                    // Between two storeys next door, their floor and ceiling carry the wall on.
                    if (rooms[k].Walled) fill.AddRange(new[] { rooms[k].Floor, rooms[k].Ceiling }.OfType<PlaceRooms.Slab>()
                        .Select(s => new Box(new((float)(s.At.X - s.Wide / 2), (float)s.Bottom, (float)(s.At.Z - s.Deep / 2)), new((float)(s.At.X + s.Wide / 2), (float)s.Top, (float)(s.At.Z + s.Deep / 2)))).Where(b => b.Shared(slab) > .01f));
                    if ((!rooms[k].Walled || rooms[k].Skip.Contains(Opposite(side))) && inside[k].Shared(beyond) > .01f) fill.Add(inside[k]);
                }
                // Between the edges of those the answer can't change, so one look at each rectangle is enough.
                float Along(V p) => across ? p.X - room.At.X : p.Z - room.At.Z;
                var columns = Cuts(fill.SelectMany(b => new[] { Along(b.Low), Along(b.High) }), -length / 2, length / 2);
                var rows = Cuts(fill.SelectMany(b => new[] { b.Low.Y - room.At.Y, b.High.Y - room.At.Y }), 0, (float)room.Height);
                bool covered = true, any = false;
                float lowest = float.MaxValue, highest = 0;
                for (int c = 0; c + 1 < columns.Count; c++)
                    for (int r = 0; r + 1 < rows.Count; r++)
                    {
                        // Slivers are only rounding.
                        if (columns[c + 1] - columns[c] < .02f || rows[r + 1] - rows[r] < .02f) continue;
                        float along = (columns[c] + columns[c + 1]) / 2, y = (rows[r] + rows[r + 1]) / 2 + room.At.Y;
                        if (fill.Any(b => Along(b.Low) < along && Along(b.High) > along && b.Low.Y < y && b.High.Y > y)) any = true;
                        else (covered, lowest, highest) = (false, MathF.Min(lowest, rows[r]), MathF.Max(highest, rows[r + 1]));
                    }
                bool near = Enumerable.Range(0, rooms.Count).Any(k => k != i && new Box(inside[i].Low - new V(.5f + (float)room.Thick, 0, .5f + (float)room.Thick), inside[i].High + new V(.5f + (float)room.Thick, 0, .5f + (float)room.Thick)) is var grown
                    && grown.Shared(inside[k]) > .02f && Beyond(inside[k], inside[i], side));
                // A side with nothing next to it is simply open, like a porch.
                if (covered || !any && !near) continue;
                found.Add(!any ? $"{room.What} skips its {side} wall, but the room next to it does not build a wall there, or stands too far away. Leave exactly one wall thickness between their insides."
                    : lowest > .1f ? $"{room.What} skips its {side} wall, but the wall next door stops {Show(lowest)} m up, which leaves a gap above it. Let the taller room build the wall they share."
                    : highest < room.Height - .1f ? $"{room.What} skips its {side} wall, but the wall next door starts {Show(highest)} m above its floor, which leaves a gap below it. Let the lower room build the wall they share, or put both at the same height."
                    : $"{room.What} skips its {side} wall, but the room next door does not cover all of it, which leaves a hole. Let the longer room build the wall they share.");
            }
        Tell(warnings, found, "problems between rooms");
        return told;

        // What is wrong between two rooms of which one is above the other: nothing (""), or that it sits
        // too low. Null when they are side by side.
        static string? Stacked(PlaceRooms.Room a, PlaceRooms.Room b)
        {
            if (a.Inside.Shared(b.Inside) == null) return null;
            var (low, high) = a.At.Y <= b.At.Y ? (a, b) : (b, a);
            double top = low.At.Y + low.Height + (low.HasCeiling ? low.Thick : 0), bottom = high.At.Y - (high.HasFloor ? high.Thick : 0);
            if (high.At.Y < low.At.Y + low.Height / 2) return null;
            if (bottom > top - .005) return "";
            return $"{high.What} runs {Show((float)(top - bottom))} m into {Inner(low.What)} below it. " + (high.On == null ? $"Give it \"on\": \"{low.Name}\" to stand it on top, and leave the height out of its \"at\"."
                : high.On == low ? "Its \"at\" pulls it down: use 0 or more as the middle number." : $"It stands on {Inner(high.On.What)}, which is lower. Stand it on {Inner(low.What)}, or make the two rooms under it equally high.");
        }

        static List<float> Cuts(IEnumerable<float> at, float from, float to) => [.. at.Where(v => v > from && v < to).Append(from).Append(to).Order()];

        static float Reach(PlaceRooms.Room r) => new V(r.HalfWidth, (float)r.Height, r.HalfDepth).Length();
        static string Opposite(string side) => side switch { "front" => "back", "back" => "front", "left" => "right", _ => "left" };
        static bool Beyond(Box other, Box room, string side) => side switch
        {
            "front" => other.Low.Z > room.High.Z - .02f, "back" => other.High.Z < room.Low.Z + .02f,
            "left" => other.Low.X > room.High.X - .02f, _ => other.High.X < room.Low.X + .02f
        };
    }

    // ---------------------------------------------------------------- doors

    // Every door, with the box a player needs clear to walk through it.
    public static IEnumerable<(PlaceRooms.Room Room, PlaceRooms.Module Module, Solid Way)> Doors(List<PlaceRooms.Room> rooms) =>
        from room in rooms
        from m in room.Modules
        where m.Kind == "door" && m.Gap != null
        let gap = m.Gap!.Value
        select (room, m, Solid.Of(gap.Low + new V(.03f, .1f, -Passage), gap.High + new V(-.03f, -.03f, Passage), m.At, new(0, m.Turn, 0), 1));

    static void Doorways(List<PlaceRooms.Room> rooms, List<PlaceStairs.Stair> stairs, List<PlaceRoofs.Roof> roofs, List<Standing> placed, Ground? ground, HashSet<(PlaceRooms.Room, PlaceRooms.Room)> told, List<string> warnings)
    {
        var found = new List<string>();
        var walls = rooms.Select(Solids).ToList();
        foreach (var (room, m, way) in Doors(rooms))
        {
            string door = Opening(room, m), start = char.ToUpperInvariant(door[0]) + door[1..];
            var gap = m.Gap!.Value;
            V size = gap.High - gap.Low;
            if (size.X < NarrowDoor || size.Y < LowDoor)
                found.Add($"{start} is {Show(size.X)} x {Show(size.Y)} m, which is too small for most players. Make it at least {Show(NarrowDoor)} m wide and {Show(LowDoor)} m high.");
            // A door leaf or a frame belongs there, and an arch leaves its middle free.
            bool Fitted(Standing p) => Reach(p.Body, way.Z) < room.Thick / 2 + .15 && MathF.Abs(V.Dot(p.Body.Centre - way.Centre, way.Z)) < room.Thick / 2 + .1;
            foreach (var thing in placed.Where(p => Near(p.Body, way) && p.Body.Overlap(way) > Clash && !Fitted(p) && p.Parts.Any(part => part.Overlap(way) > Clash)).Take(2))
                found.Add($"\"{thing.Name}\" stands in the way of {door}. Move it at least {Show(Passage)} m from the door.");
            for (int k = 0; k < rooms.Count; k++)
                if (rooms[k] != room && !told.Contains((room, rooms[k])) && walls[k].Any(w => Near(w, way) && w.Overlap(way) > Clash))
                {
                    found.Add($"{start} opens onto a wall of {Inner(rooms[k].What)}. Move the door or the room, with at least {Show(Passage)} m free on both sides.");
                    break;
                }
            // Stairs may start or end at a door, but not pass in front of it.
            foreach (var stair in stairs)
            {
                var walk = stair.Way(Passage);
                float sill = room.At.Y + gap.Low.Y + HighStep;
                if (walk.Foot.Overlap(way) == 0 && walk.Top.Overlap(way) == 0 && stair.Blocks().Any(b => b.Centre.Y + b.Half.Y > sill && Near(b, way) && b.Overlap(way) > Clash))
                    found.Add($"{stair.What} are in the way of {door}. Move them at least {Show(Passage)} m from the door.");
                else if (stair.Railings.Any(b => Near(b, way) && b.Overlap(way) > Rail))
                    found.Add($"The railing of {Inner(stair.What)} is in the way of {door}. Move the stairs or the door, or leave out \"guard\".");
            }
            // The floor half a metre from the door on either side.
            float floor = room.At.Y;
            var levels = new[] { -1, 1 }.Select(side => Under(rooms, stairs, roofs, ground, way.Centre + way.Z * side * (float)(room.Thick / 2 + .5), true))
                // An upper floor that sticks out over the door is overhead, not a step.
                .Select(l => l is { Ground: false } high && high.Height > floor + LowDoor ? null : l?.Height).ToArray();
            if (room.Level > 0 && levels.Any(l => l == null || l < floor - HighStep))
                found.Add($"{start} opens onto {(levels.Any(l => l == null) ? "a drop with nothing below" : $"a drop of {Show(levels.Max(l => floor - l!.Value))} m")}. Put a room or stairs there, make it a window, or move it.");
            else if (levels is [{ } one, { } two] && MathF.Abs(one - two) > HighStep)
                found.Add($"{start} has a step of {Show(MathF.Abs(one - two))} m, too high to walk up. Bring the floors on its two sides to about the same height.");
        }
        Tell(warnings, found, "doors");
    }

    // What there is to stand on at a point: the highest floor, roof, step or ground that is not above it, or
    // the lowest one if they all are.
    static (float Height, bool Ground)? Under(List<PlaceRooms.Room> rooms, List<PlaceStairs.Stair> stairs, List<PlaceRoofs.Roof> roofs, Ground? ground, V p, bool walking = false)
    {
        (float Height, bool Ground)? under = null, over = null;
        void Try(float height, bool land)
        {
            if (height <= p.Y) { if (under == null || height > under.Value.Height) under = (height, land); }
            else if (over == null || height < over.Value.Height) over = (height, land);
        }
        foreach (var room in rooms)
        {
            if (MathF.Abs(p.X - room.At.X) > room.HalfWidth || MathF.Abs(p.Z - room.At.Z) > room.HalfDepth) continue;
            if (room.HasFloor && !Open(room.Floor)) Try(room.At.Y, false);
            if (room.HasCeiling && !Open(room.Ceiling)) Try(room.At.Y + (float)(room.Height + room.Thick), false);
        }
        foreach (var stair in stairs) if (stair.Feet(p, walking) is { } step) Try(step, false);
        // A roof only counts for what is on it: things under a shelter are not sunk into anything.
        foreach (var roof in roofs)
            if (roof.Covers(p.X, p.Z) && roof.Top(p.X, p.Z) is var top && top <= p.Y) Try(top, false);
        if (ground?.Contains(p.X, p.Z) == true) Try(ground.HeightAt(p.X, p.Z), true);
        return under ?? over;

        bool Open(PlaceRooms.Slab? slab) => slab?.Holes.Any(h => h.Holds(p.X, p.Z)) == true;
    }

    // ---------------------------------------------------------------- stairs

    static void Stairs(List<PlaceRooms.Room> rooms, List<PlaceStairs.Stair> stairs, List<PlaceRoofs.Roof> roofs, List<Standing> placed, Ground? ground, List<string> warnings)
    {
        var found = new List<string>();
        var walls = rooms.SelectMany(r => r.Modules.SelectMany(m => m.Solid.Select(b => (Name: $"the {m.Wall} wall of {Inner(r.What)}", Body: Solid.Of(b.Low, b.High, m.At, new(0, m.Turn, 0), 1))))).ToList();
        foreach (var stair in stairs)
        {
            string what = stair.What;
            double clear = stair.Width - (stair.Rail ? 2 * PlaceStairs.RailRoom : 0);
            if (clear < NarrowDoor - .001)
                found.Add($"{what} leave {Show((float)clear)} m to walk on, which is too narrow for most players. Make the \"width\" at least {Show((float)(NarrowDoor + stair.Width - clear))}.");

            // Walls and other stairs in the way of the steps, or of someone getting on or off.
            var (foot, steps, top) = stair.Way(Passage);
            var blocks = stair.Blocks();
            string? Hit(IEnumerable<Solid> mine) => mine.SelectMany(a => walls.Concat(stairs.Where(s => s != stair).SelectMany(s => s.Blocks().Select(b => (Name: Inner(s.What), Body: b))
                    .Concat((blocks.Contains(a) ? [] : s.Railings).Select(b => (Name: $"the railing of {Inner(s.What)}", Body: b)))))
                .Where(w => Near(w.Body, a) && w.Body.Overlap(a) > (w.Name.StartsWith("the railing") ? Rail : Clash)).Select(w => w.Name)).FirstOrDefault();
            // A railing makes room for other stairs (PlaceStairs.Clear), so it only matters where someone walks.
            string? through = Hit(blocks.Concat(steps));
            // Solid stairs fill the stairwell under them, so ones above others only fit when they are open.
            bool filled = stairs.Any(s => s != stair && Inner(s.What) == through && MathF.Abs(s.At.Y - stair.At.Y) > .1f && !(s.At.Y > stair.At.Y ? s : stair).Open);
            if (through != null) found.Add($"{what} run into {through}. " + (filled ? "To stand one above the other, give the upper ones \"under\": \"open\". Otherwise move or turn them."
                : "Move them, turn them, or use a \"landing\" to make them shorter."));
            else
            {
                if (Hit([foot]) is { } atFoot) found.Add($"{what}: {atFoot} is right in front of the first step. Leave at least {Show(Passage)} m free there.");
                if (Hit([top]) is { } atTop) found.Add($"{what}: {atTop} is right where they come out. Leave at least {Show(Passage)} m free beyond the last step.");
                if (stair.From is { } from && !from.Inside.Holds(stair.At.X, stair.At.Z, .02))
                    found.Add($"{what} start outside {Inner(from.What)}. \"at\" is where the first step starts, measured from the middle of the place.");
                else if (stair.From != null && stair.Flights.Select(f => f.Area(0, f.Length, -stair.Width / 2, stair.Width / 2)).Concat(stair.Landing is { } l ? [l] : Array.Empty<PlaceRooms.Area>())
                    .SelectMany(a => new[] { (a.X0, a.Z0), (a.X0, a.Z1), (a.X1, a.Z0), (a.X1, a.Z1) }).Select(c => stair.Place(new((float)c.Item1, 0, (float)c.Item2)))
                    .Any(p => !rooms.Any(r => r.At.Y < p.Y + .1f && r.At.Y + r.Height > p.Y + .1f && r.Inside.Holds(p.X, p.Z, .02))))
                    found.Add($"{what} reach outside {Inner(stair.From.What)}. Move them, turn them, or use a \"landing\" to make them shorter.");
            }
            foreach (var thing in placed.Where(p => p.Parts.Any(part => new[] { foot, top }.Concat(steps).Any(w => Near(part, w) && part.Overlap(w) > Clash)) &&
                !blocks.Any(b => Near(b, p.Body) && p.Body.Overlap(b) > Clash)).Take(2))
                found.Add($"\"{thing.Name}\" stands in the way of {Inner(what)}. Move it off the steps and at least {Show(Passage)} m from both ends.");

            // Every floor and ceiling over the steps.
            (double Room, string Name)? low = null;
            foreach (V p in stair.Walk())
                foreach (var room in rooms)
                    foreach (var slab in new[] { room.Floor, room.Ceiling })
                        if (slab != null && slab.Top > p.Y + .05 && slab.Bottom - p.Y < Math.Min(low?.Room ?? 9, LowDoor) && slab.Covers(p.X, p.Z))
                            low = (Math.Max(0, slab.Bottom - p.Y), $"the {slab.Kind} of {Inner(room.What)}");
            if (low is { } tight)
                found.Add($"{what} leave only {Show((float)tight.Room)} m of headroom under {tight.Name}. Players need about {Show(LowDoor)}: cut an opening there with \"holes\", or move them.");
            // Just past the last step counts too: that is where someone comes out under a slope.
            (double Room, string Name)? under = null;
            var last2 = stair.Flights[^1];
            foreach (V p in stair.Walk().Append(stair.Place(last2.Spot(last2.Length + .3, 0, stair.Height))))
                foreach (var roof in roofs)
                    if (roof.Covers(p.X, p.Z) && roof.Top(p.X, p.Z) > p.Y + .05 && roof.Under(p.X, p.Z) - p.Y < Math.Min(under?.Room ?? 9, LowDoor))
                        under = (Math.Max(0, roof.Under(p.X, p.Z) - p.Y), Inner(roof.What));
            if (under is { } slope)
                found.Add($"{what} leave only {Show((float)slope.Room)} m of headroom under {slope.Name}. Players need about {Show(LowDoor)}, and a roof can't have openings: move the stairs, or raise the roof.");

            // Both ends have to meet something to walk on.
            var last = stair.Flights[^1];
            var others = stairs.Where(s => s != stair).ToList();
            float? Floor(V p) => placed.SelectMany(t => t.Parts).Where(b => b.Y.Y > .999f && MathF.Abs(b.Centre.Y + b.Half.Y - p.Y) < .1f && MathF.Abs(V.Dot(p - b.Centre, b.X)) < b.Half.X && MathF.Abs(V.Dot(p - b.Centre, b.Z)) < b.Half.Z)
                .Select(b => (float?)(b.Centre.Y + b.Half.Y)).FirstOrDefault() ?? Under(rooms, others, roofs, ground, p + new V(0, .2f, 0), true)?.Height;
            float up = stair.At.Y + (float)stair.Height;
            var beyond = Floor(stair.Place(last.Spot(last.Length + .3, 0, stair.Height)));
            if (beyond is not { } end) found.Add($"{what} end in the air at a height of {Show(up)}. Lead them \"to\" a room, or put a floor there.");
            else if (MathF.Abs(end - up) > .1f) found.Add($"{what} end at a height of {Show(up)}, but the floor beyond the last step is at {Show(end)}.");
            if ((rooms.Count > 0 || ground != null) && !(Floor(stair.Place(new(0, 0, .3f))) is { } start && MathF.Abs(start - stair.At.Y) <= .1f))
                found.Add($"{what} start at a height of {Show(stair.At.Y)}, but there is no floor at that height in front of the first step.");
            if (stair.Guard && stair.Openings.Count == 0) found.Add($"{what} have a \"guard\", but they cut no opening upstairs, so none was built.");
        }
        Tell(warnings, found, "stairs");
    }

    // ---------------------------------------------------------------- what things stand on

    static List<Solid> Solids(PlaceRooms.Room room) => [.. room.Modules.SelectMany(m => m.Solid.Select(b => Solid.Of(b.Low, b.High, m.At, new(0, m.Turn, 0), 1)))];
    // How far a box reaches from its middle in one direction.
    internal static float Reach(Solid s, V way) => MathF.Abs(V.Dot(s.X, way)) * s.Half.X + MathF.Abs(V.Dot(s.Y, way)) * s.Half.Y + MathF.Abs(V.Dot(s.Z, way)) * s.Half.Z;
    static bool Near(Solid a, Solid b) => V.DistanceSquared(a.Centre, b.Centre) < MathF.Pow(a.Radius + b.Radius, 2);

    static void Footing(List<PlaceRooms.Room> rooms, List<PlaceStairs.Stair> stairs, List<PlaceRoofs.Roof> roofs, List<Standing> placed, Ground? ground, List<string> warnings)
    {
        // Room for a piece that is let into the floor a little, such as a lamp post's base.
        const float Sunk = .3f, Above = .1f;
        var walls = rooms.SelectMany(Solids).ToList();
        var slopes = new List<string>();
        var said = new Dictionary<int, string>();
        var held = new Queue<int>();
        var floating = new HashSet<int>();
        for (int n = 0; n < placed.Count; n++)
        {
            var thing = placed[n];
            var feet = thing.Feet;
            float bottom = feet.Centre.Y - Reach(feet, V.UnitY), top = thing.Body.Centre.Y + Reach(thing.Body, V.UnitY), low = float.MaxValue, high = float.MinValue;
            bool land = true;
            for (int i = 0; i <= 4; i++)
                for (int k = 0; k <= 4; k++)
                {
                    V p = feet.Centre + feet.X * feet.Half.X * .98f * (i / 2f - 1) + feet.Z * feet.Half.Z * .98f * (k / 2f - 1);
                    if (Under(thing.OnGround ? [] : rooms, thing.OnGround ? [] : stairs, thing.OnGround ? [] : roofs, ground, p with { Y = bottom + Sunk }) is not { } under) continue;
                    if (under.Height > high) land = under.Ground;
                    (low, high) = (MathF.Min(low, under.Height), MathF.Max(high, under.Height));
                }
            if (low > high) { held.Enqueue(n); continue; }
            if (thing.OnGround)
            {
                held.Enqueue(n);
                if (high - low > .25f)
                    slopes.Add($"\"{thing.Name}\" stands on a slope: the ground under it differs by {Show(high - low)} m, so one side hangs in the air or sinks in. Put a \"flat\" area there or move it.");
                continue;
            }
            // A floor that cuts through it counts too, even where there is ground below.
            V foot = feet.Centre;
            if (rooms.Find(r => r.HasFloor && r.At.Y > bottom + Sunk && r.At.Y < top && MathF.Abs(foot.X - r.At.X) < r.Width / 2 && MathF.Abs(foot.Z - r.At.Z) < r.Depth / 2 && r.Floor?.Covers(foot.X, foot.Z) == true) is { } through)
                (low, high, land) = (through.At.Y, through.At.Y, false);
            string advice = land && high - low > .5f ? $"The highest ground under it is at {Show(high)}." : land ? "Give it \"onGround\": true to stand it on the ground." : $"The floor there is at a height of {Show(high)}.";
            if (bottom > high + Above && !Fixed(thing))
            {
                floating.Add(n);
                said[n] = $"\"{thing.Name}\" floats {Show(bottom - high)} m above the {(land ? "ground" : "floor")}. {advice}";
                continue;
            }
            held.Enqueue(n);
            if (bottom < low - Sunk) said[n] = $"\"{thing.Name}\" is {Show(low - bottom)} m into the {(land ? "ground" : "floor")}. {advice}";
        }
        // Whatever touches something that is held up is held up as well.
        while (floating.Count > 0 && held.TryDequeue(out int n))
        {
            var grown = Grown(placed[n].Body);
            foreach (int k in floating.Where(k => Near(grown, placed[k].Body) && placed[k].Body.Overlap(grown) > 0).ToList())
            {
                floating.Remove(k);
                said.Remove(k);
                held.Enqueue(k);
            }
        }
        Tell(warnings, [.. slopes, .. said.OrderBy(s => s.Key).Select(s => s.Value)], "pieces off the ground");

        static Solid Grown(Solid s) => s with { Half = s.Half + new V(.06f) };
        // On a wall, hung from a ceiling, or on, under or through a roof.
        bool Fixed(Standing thing)
        {
            var grown = Grown(thing.Body);
            return walls.Any(w => Near(w, grown) && w.Overlap(grown) > 0) || roofs.Any(r => r.Meets(grown, 0)) ||
                rooms.Any(r => MathF.Abs(r.At.Y + (float)r.Height - thing.Body.Centre.Y - Reach(thing.Body, V.UnitY)) < .1f && Inside(r).Holds(thing.Body.Centre));
        }
    }

    // ---------------------------------------------------------------- things in the same spot

    // Says which hand-placed pieces clearly run into a wall, stairs or each other. These are only hints: a
    // chair pushed under a table overlaps it too.
    static void Clashes(List<PlaceRooms.Room> rooms, List<PlaceStairs.Stair> stairs, List<Standing> placed, List<string> warnings)
    {
        var walls = rooms.SelectMany(room => room.Modules.SelectMany(m => m.Solid.Select(b =>
            (Name: $"the {m.Wall} wall of {room.What[..1].ToLowerInvariant()}{room.What[1..]}", Body: Solid.Of(b.Low, b.High, m.At, new(0, m.Turn, 0), 1)))))
            .Concat(stairs.SelectMany(s => s.Blocks().Select(b => (Name: Inner(s.What), Body: b)).Concat(s.Railings.Select(b => (Name: $"the railing of {Inner(s.What)}", Body: b))))).ToList();
        int found = 0;
        var said = new HashSet<string>();
        void Report(string first, string second, float by)
        {
            if (!said.Add(first + "\n" + second)) return;
            if (++found < MostWarnings) warnings.Add($"\"{first}\" runs {by.ToString("0.00", CultureInfo.InvariantCulture)} m into {second}. Move one of them if that is not meant.");
        }
        for (int i = 0; i < placed.Count && found < Enough; i++)
        {
            var (name, body) = (placed[i].Name, placed[i].Body);
            foreach (var wall in walls.Where(w => Near(w.Body, body)).Select(w => (w.Name, By: w.Body.Overlap(body))).Where(w => w.By > Clash).GroupBy(w => w.Name))
                Report(name, wall.Key, wall.Max(w => w.By));
            for (int k = i + 1; k < placed.Count && found < Enough; k++)
                if (Near(body, placed[k].Body) && body.Overlap(placed[k].Body) is > Clash and var by) Report(name, $"\"{placed[k].Name}\"", by);
        }
        if (found >= MostWarnings) warnings.Add($"{(found >= Enough ? "Hundreds" : found - MostWarnings + 1)} more overlaps like these are not listed.");
    }
}
