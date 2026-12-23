using System.Globalization;
using Solid = Studio.PlaceBuilder.Solid;

namespace Studio;

// Something placed by hand: its outer box, the box round what it stands on, and whether it was asked to stand on the ground.
internal sealed record Standing(string Name, Solid Body, Solid Feet, bool OnGround);

// Looks over a planned place for things that build without complaint but spoil it for a player: a
// door that leads into a wall, rooms with a hole between them, furniture in a doorway or in the
// air. They are hints and never stop a build, since any of them may be meant.
internal static class PlaceChecks
{
    const int MostWarnings = 8, Enough = 200;
    // Bounds that overlap by less than this may just be touching, or a leg on a thick rug.
    const float Clash = .05f;
    // What a player in most games needs: room to pass, and steps low enough to walk up.
    const float Passage = .8f, NarrowDoor = .75f, LowDoor = 1.9f, HighStep = .45f;
    const double SteepPath = 40;

    public static void Look(List<PlaceRooms.Room> rooms, List<Standing> placed, Ground? ground, List<string> warnings)
    {
        Rooms(rooms, warnings);
        Doorways(rooms, placed, ground, warnings);
        Clashes(rooms, placed, warnings);
        Footing(rooms, placed, ground, warnings);
        if (ground?.SteepestPath() is { } steep && steep.Degrees > SteepPath)
            warnings.Add($"Ground: a path is {Math.Round(steep.Degrees)} degrees steep near [{Show(steep.X)}, {Show(steep.Z)}], and players can't walk up much more than 40. Use lower \"hills\", a larger \"hillSize\", a wider \"blend\", or another route.");
    }

    static string Show(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);
    // "Room 2" in the middle of a sentence.
    static string Inner(string what) => what[..1].ToLowerInvariant() + what[1..];

    // Adds up to `most` of one kind of hint, then only how many more there are.
    static void Tell(List<string> warnings, List<string> found, string more, int most = 5)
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
        public bool Holds(V p, float slack = .005f) =>
            p.X > Low.X - slack && p.X < High.X + slack && p.Y > Low.Y - slack && p.Y < High.Y + slack && p.Z > Low.Z - slack && p.Z < High.Z + slack;
    }

    static List<Box> Walls(PlaceRooms.Room room) => [.. room.Modules.SelectMany(m => m.Solid.Select(b => Box.Of(m, b)))];
    static List<(PlaceRooms.Module Module, Box Hole)> Gaps(PlaceRooms.Room room) =>
        [.. room.Modules.Where(m => m.Gap != null).Select(m => (m, Box.Of(m, m.Gap!.Value)))];
    static Box Inside(PlaceRooms.Room r) =>
        new(r.At - new V((float)r.Width / 2, 0, (float)r.Depth / 2), r.At + new V((float)r.Width / 2, (float)r.Height, (float)r.Depth / 2));
    static string Opening(PlaceRooms.Room room, PlaceRooms.Module m) => $"the {m.Kind} in the {m.Wall} wall of {Inner(room.What)}";

    static void Rooms(List<PlaceRooms.Room> rooms, List<string> warnings)
    {
        var walls = rooms.Select(Walls).ToList();
        var gaps = rooms.Select(Gaps).ToList();
        var inside = rooms.Select(Inside).ToList();
        var found = new List<string>();
        for (int i = 0; i < rooms.Count; i++)
            for (int k = i + 1; k < rooms.Count; k++)
            {
                if (V.DistanceSquared(rooms[i].At, rooms[k].At) > MathF.Pow(Reach(rooms[i]) + Reach(rooms[k]), 2)) continue;
                string a = rooms[i].What, b = Inner(rooms[k].What);
                if (inside[i].Shared(inside[k]) > .02f || walls[i].Any(w => inside[k].Shared(w) > .02f) || walls[k].Any(w => inside[i].Shared(w) > .02f))
                    found.Add($"{a} and {b} run into each other. Leave one wall thickness between their insides: the second one's \"at\" is half of each room's size plus the wall away.");
                else if (walls[i].Any(w => walls[k].Any(o => w.Shared(o) > .02f)))
                {
                    string blocked = gaps[i].Where(g => walls[k].Any(w => w.Shared(g.Hole) > .02f)).Select(g => Opening(rooms[i], g.Module))
                        .Concat(gaps[k].Where(g => walls[i].Any(w => w.Shared(g.Hole) > .02f)).Select(g => Opening(rooms[k], g.Module))).FirstOrDefault() is { } hole ? $", which also closes {hole}" : "";
                    found.Add($"{a} and {b} both build the wall between them{blocked}. Leave it out of one of them with \"skip\".");
                }
            }

        // A wall left out for a neighbour has to be covered by it everywhere, or there is a hole.
        for (int i = 0; i < rooms.Count; i++)
            foreach (string side in rooms[i].Skip.Distinct())
            {
                var room = rooms[i];
                bool across = side is "front" or "back";
                float line = (float)((across ? room.Depth : room.Width) / 2 + room.Thick / 2), length = (float)(across ? room.Width : room.Depth), outward = side is "front" or "left" ? 1 : -1;
                int covered = 0, all = 0, wide = Math.Clamp((int)(length / .1f), 4, 400);
                float lowest = float.MaxValue, first = float.MaxValue, last = float.MinValue;
                for (int c = 0; c < wide; c++)
                    for (float y = .1f; y < room.Height; y += .1f)
                    {
                        float along = ((c + .5f) / wide - .5f) * length;
                        V At(float off) => room.At + (across ? new V(along, y, outward * (line + off)) : new V(outward * (line + off), y, along));
                        all++;
                        // Two rooms that both leave out the wall between them are open to each other.
                        if (Enumerable.Range(0, rooms.Count).Any(k => k != i && (walls[k].Any(w => w.Holds(At(0))) || gaps[k].Any(g => g.Hole.Holds(At(0))) || inside[k].Holds(At((float)room.Thick / 2 + .05f)) && rooms[k].Skip.Contains(Opposite(side))))) covered++;
                        else (lowest, first, last) = (MathF.Min(lowest, y), MathF.Min(first, along), MathF.Max(last, along));
                    }
                bool near = Enumerable.Range(0, rooms.Count).Any(k => k != i && new Box(inside[i].Low - new V(.5f + (float)room.Thick), inside[i].High + new V(.5f + (float)room.Thick)) is var grown
                    && grown.Shared(inside[k]) > .02f && Beyond(inside[k], inside[i], side));
                // A side with nothing next to it is simply open, like a porch.
                if (covered == all || covered == 0 && !near) continue;
                found.Add(covered == 0 ? $"{room.What} skips its {side} wall, but the room next to it does not build a wall there, or stands too far away. Leave exactly one wall thickness between their insides."
                    : lowest > .3f ? $"{room.What} skips its {side} wall, but the wall next door stops {Show(lowest - .1f)} m up, which leaves a gap above it. Let the taller room build the wall they share."
                    : $"{room.What} skips its {side} wall, but the room next door does not cover all of it, which leaves a hole. Let the longer room build the wall they share.");
            }
        Tell(warnings, found, "problems between rooms");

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

    static void Doorways(List<PlaceRooms.Room> rooms, List<Standing> placed, Ground? ground, List<string> warnings)
    {
        var found = new List<string>();
        foreach (var (room, m, way) in Doors(rooms))
        {
            string door = Opening(room, m), start = char.ToUpperInvariant(door[0]) + door[1..];
            var gap = m.Gap!.Value;
            V size = gap.High - gap.Low;
            if (size.X < NarrowDoor || size.Y < LowDoor)
                found.Add($"{start} is {Show(size.X)} x {Show(size.Y)} m, which is too small for most players. Make it at least {Show(NarrowDoor)} m wide and {Show(LowDoor)} m high.");
            foreach (var thing in placed.Where(p => p.Body.Overlap(way) > Clash).Take(2))
                found.Add($"\"{thing.Name}\" stands in the way of {door}. Move it at least {Show(Passage)} m from the door.");
            // The floor half a metre from the door on either side.
            var levels = new[] { -1, 1 }.Select(side => Floor(rooms, ground, way.Centre + way.Z * side * (float)(room.Thick / 2 + .5))).ToArray();
            if (levels is [{ } one, { } two] && MathF.Abs(one - two) > HighStep)
                found.Add($"{start} has a step of {Show(MathF.Abs(one - two))} m, too high to walk up. Bring the floors on its two sides to about the same height.");
        }
        Tell(warnings, found, "doors");
    }

    // The height of what a player stands on there: a room's floor, or else the ground.
    static float? Floor(List<PlaceRooms.Room> rooms, Ground? ground, V p)
    {
        foreach (var room in rooms)
            if (room.HasFloor && MathF.Abs(p.X - room.At.X) <= room.HalfWidth && MathF.Abs(p.Z - room.At.Z) <= room.HalfDepth && p.Y > room.At.Y - 3 && p.Y < room.At.Y + room.Height + 3) return room.At.Y;
        return ground?.Contains(p.X, p.Z) == true ? ground.HeightAt(p.X, p.Z) : null;
    }

    // ---------------------------------------------------------------- what things stand on

    static void Footing(List<PlaceRooms.Room> rooms, List<Standing> placed, Ground? ground, List<string> warnings)
    {
        var found = new List<string>();
        var walls = rooms.SelectMany(room => room.Modules.SelectMany(m => m.Solid.Select(b => Solid.Of(b.Low, b.High, m.At, new(0, m.Turn, 0), 1)))).ToList();
        foreach (var thing in placed)
        {
            var feet = thing.Feet;
            float bottom = Reach(feet, -1);
            if (thing.OnGround)
            {
                float low = float.MaxValue, high = float.MinValue;
                for (int i = 0; i <= 4; i++)
                    for (int k = 0; k <= 4; k++)
                    {
                        V p = feet.Centre + feet.X * feet.Half.X * (i / 2f - 1) + feet.Z * feet.Half.Z * (k / 2f - 1);
                        if (!ground!.Contains(p.X, p.Z)) continue;
                        float h = ground.HeightAt(p.X, p.Z);
                        (low, high) = (MathF.Min(low, h), MathF.Max(high, h));
                    }
                if (high - low > .25f)
                    found.Add($"\"{thing.Name}\" stands on a slope: the ground under it differs by {Show(high - low)} m, so one side hangs in the air or sinks in. Put a \"flat\" area there or move it.");
                continue;
            }
            V under = feet.Centre with { Y = bottom };
            if (Floor(rooms, ground, under) is not { } floor) continue;
            if (bottom < floor - .3f)
                found.Add($"\"{thing.Name}\" is {Show(floor - bottom)} m into the {(IsRoom(under) ? "floor" : "ground")}. {Advice(under, floor)}");
            else if (bottom > floor + .1f && !Held(thing, bottom))
                found.Add($"\"{thing.Name}\" floats {Show(bottom - floor)} m above the {(IsRoom(under) ? "floor" : "ground")}. {Advice(under, floor)}");
        }
        Tell(warnings, found, "pieces off the ground");

        bool IsRoom(V p) => ground?.Contains(p.X, p.Z) != true || Floor(rooms, null, p) != null;
        string Advice(V p, float floor) => IsRoom(p) ? $"The floor there is at a height of {Show(floor)}." : "Give it \"onGround\": true to stand it on the ground.";
        static float Reach(Solid s, int way) => s.Centre.Y + way * (MathF.Abs(s.X.Y) * s.Half.X + MathF.Abs(s.Y.Y) * s.Half.Y + MathF.Abs(s.Z.Y) * s.Half.Z);
        // Standing on something, fixed to a wall or hung from a ceiling.
        bool Held(Standing thing, float bottom)
        {
            var grown = thing.Body with { Half = thing.Body.Half + new V(.06f) };
            return walls.Any(w => w.Overlap(grown) > 0) || placed.Any(p => p != thing && p.Body.Overlap(grown) > 0) ||
                rooms.Any(r => MathF.Abs(r.At.Y + (float)r.Height - Reach(thing.Body, 1)) < .1f && Inside(r).Holds(thing.Body.Centre));
        }
    }

    // ---------------------------------------------------------------- things in the same spot

    // Says which hand-placed pieces clearly run into a wall or each other. These are only hints: a
    // chair pushed under a table overlaps it too.
    static void Clashes(List<PlaceRooms.Room> rooms, List<Standing> placed, List<string> warnings)
    {
        var walls = rooms.SelectMany(room => room.Modules.SelectMany(m => m.Solid.Select(b =>
            (Name: $"the {m.Wall} wall of {room.What[..1].ToLowerInvariant()}{room.What[1..]}", Body: Solid.Of(b.Low, b.High, m.At, new(0, m.Turn, 0), 1))))).ToList();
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

        static bool Near(Solid a, Solid b) => V.DistanceSquared(a.Centre, b.Centre) < (a.Radius + b.Radius) * (a.Radius + b.Radius);
    }
}
