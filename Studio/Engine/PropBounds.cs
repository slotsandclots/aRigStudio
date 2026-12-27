using System.Text.Json.Nodes;

namespace Studio;

// How much room a prop takes up, worked out from its recipe without starting Blender. Places need it
// to stand props on the ground, keep them apart and say what does not fit.
//
// It lays out the corner points of every part the way props/README.md describes them and takes the
// smallest box round them all. Two things are left out, so the box can come out a little large and
// never too small: cuts, and bevels on turned parts (a bevel trims the corner that sticks out
// furthest). Text is an estimate from the letter widths of Blender's own font.
public static class PropBounds
{
    // The box round a recipe whose formulas are already worked out (PropSettings.Resolve).
    public static (V Low, V High) Of(JsonObject resolvedRecipe)
    {
        if (resolvedRecipe["parts"] is not JsonArray { Count: > 0 } parts) throw new InvalidDataException("The prop recipe needs a list of \"parts\".");
        V low = new(float.PositiveInfinity), high = new(float.NegativeInfinity);
        for (int i = 0; i < parts.Count; i++)
        {
            string what = PropSettings.PartName(parts[i], i);
            if (parts[i] is not JsonObject part) throw new InvalidDataException($"{what} should be a group in {{ }}.");
            if (Unseen(part)) continue;
            var (a, b) = Part(part, what);
            low = V.Min(low, a);
            high = V.Max(high, b);
        }
        return low.X <= high.X ? (low, high) : throw new InvalidDataException("Every part has \"collision\": \"only\", so there is nothing to see.");
    }

    // The box round what a prop stands on: the parts that reach down to within a few centimetres of
    // its lowest point. A tree stands on its trunk, however wide its crown is.
    public static (V Low, V High) Feet(JsonObject resolvedRecipe)
    {
        var parts = Parts(resolvedRecipe);
        float bottom = parts.Min(p => p.Item1.Y) + .05f;
        var feet = parts.Where(p => p.Item1.Y <= bottom).ToList();
        return (feet.Select(p => p.Item1).Aggregate(V.Min), feet.Select(p => p.Item2).Aggregate(V.Max));
    }

    // A box round each part.
    public static List<(V Low, V High)> Parts(JsonObject resolvedRecipe) =>
        [.. ((JsonArray)resolvedRecipe["parts"]!).Where(p => !Unseen((JsonObject)p!)).Select((p, i) => Part((JsonObject)p!, PropSettings.PartName(p, i)))];

    // A part that is only felt, like the ramp under a stair, is not part of how big the prop looks.
    static bool Unseen(JsonObject part) => Word(part["collision"]) == "only";

    static (V, V) Part(JsonObject part, string what)
    {
        V at = part.ContainsKey("at") ? Three(part["at"], $"{what} at") : V.Zero;
        V turn = part.ContainsKey("turn") ? Three(part["turn"], $"{what} turn") : V.Zero;
        // Row vectors, so the turn about x comes first, then y, then z.
        var place = M.CreateRotationX(turn.X * MathF.PI / 180) * M.CreateRotationY(turn.Y * MathF.PI / 180) * M.CreateRotationZ(turn.Z * MathF.PI / 180);
        place.Translation = at;
        V low = new(float.PositiveInfinity), high = new(float.NegativeInfinity);
        foreach (V p in Shape(part, what))
        {
            V placed = V.Transform(p, place);
            low = V.Min(low, placed);
            high = V.Max(high, placed);
        }
        if (part["repeat"] is { } node)
        {
            if (node is not JsonObject repeat) throw new InvalidDataException($"{what}: \"repeat\" should look like {{\"count\": 4, \"step\": [0, 0.1, 0]}}.");
            V last = Three(repeat["step"], $"{what} repeat step") * (int)(Number(repeat["count"], $"{what} repeat count", 1, 200) - 1);
            low += V.Min(V.Zero, last);
            high += V.Max(V.Zero, last);
        }
        string mirror = (Word(part["mirror"]) ?? "").ToLowerInvariant();
        if (mirror.Any(c => c is not ('x' or 'z'))) throw new InvalidDataException($"{what}: \"mirror\" can be \"x\", \"z\" or \"xz\".");
        if (mirror.Contains('x')) (low.X, high.X) = (MathF.Min(low.X, -high.X), MathF.Max(high.X, -low.X));
        if (mirror.Contains('z')) (low.Z, high.Z) = (MathF.Min(low.Z, -high.Z), MathF.Max(high.Z, -low.Z));
        return (low, high);
    }

    // The points that stick out furthest on one copy of a shape, round its own middle.
    static List<V> Shape(JsonObject part, string what)
    {
        switch (Word(part["shape"]))
        {
            case "box":
                V half = Three(part["size"], $"{what} size") / 2;
                if (MathF.Min(half.X, MathF.Min(half.Y, half.Z)) <= 0) throw new InvalidDataException($"{what} size needs three sizes above zero.");
                return [.. from x in new[] { -1, 1 } from y in new[] { -1, 1 } from z in new[] { -1, 1 } select new V(x, y, z) * half];
            case "cylinder":
            {
                double radius = Number(part["radius"], $"{what} radius", .0005, 50), length = Number(part["length"], $"{what} length", .0005, 100);
                return Lathe([(radius, -length / 2), (radius, length / 2)], Sides(part, radius * 900, what), part, what);
            }
            case "cone":
            {
                double bottom = Number(part["radius"], $"{what} radius", 0, 50), top = part.ContainsKey("topRadius") ? Number(part["topRadius"], $"{what} topRadius", 0, 50) : 0;
                double length = Number(part["length"], $"{what} length", .0005, 100);
                return Lathe([(bottom, -length / 2), (top, length / 2)], Sides(part, Math.Max(bottom, top) * 900, what), part, what);
            }
            case "sphere":
            {
                V radii = part["radius"] is JsonArray ? Three(part["radius"], $"{what} radius") : new V((float)Number(part["radius"], $"{what} radius", .0005, 50));
                if (MathF.Min(radii.X, MathF.Min(radii.Y, radii.Z)) <= 0) throw new InvalidDataException($"{what} radius needs three sizes above zero.");
                int sides = Sides(part, Math.Max(radii.X, Math.Max(radii.Y, radii.Z)) * 400, what), rows = Math.Max(3, (int)Math.Round(sides / 2.0));
                var arc = Enumerable.Range(0, rows + 1).Select(i => (Math.Sin(Math.PI * i / rows), -Math.Cos(Math.PI * i / rows)));
                return [.. Lathe([.. arc], sides, null, what).Select(p => p * radii)];
            }
            case "spin":
            {
                bool loop = Flag(part, "loop", what);
                var profile = Curve(Points(part["profile"], 2, loop ? 3 : 2, $"{what} profile"), Flag(part, "smooth", what), loop, true);
                return Lathe([.. profile.Select(p => ((double)p.X, (double)p.Y))], Sides(part, profile.Max(p => p.X) * 900, what), part, what);
            }
            case "sweep": return Sweep(part, what);
            case "hull": return Points(part["points"], 3, 4, $"{what} points");
            case "text": return Letters(part, what);
            case var other: throw new InvalidDataException($"{what} has shape \"{other}\". Shapes: {string.Join(", ", PropRecipe.Shapes.Concat(PropRecipe.NewShapes))}.");
        }
    }

    // How many flat sides draw a round shape. A small one has few, so its box is not quite the full circle.
    static int Sides(JsonObject part, double wanted, string what, int least = 12, int most = 48) =>
        part.ContainsKey("sides") ? (int)Number(part["sides"], $"{what} sides", 3, 128) : (int)Math.Clamp(Math.Round(wanted), least, most);

    static List<V> Lathe((double Out, double Up)[] profile, int sides, JsonObject? part, string what)
    {
        string axis = part?.ContainsKey("axis") == true ? Word(part["axis"]) ?? "" : "y";
        if (axis is not ("x" or "y" or "z")) throw new InvalidDataException($"{what}: \"axis\" can be \"x\", \"y\" or \"z\".");
        // A cylinder's first corner points the other way from those of the other round shapes.
        bool cylinder = part != null && Word(part["shape"]) == "cylinder";
        var points = new List<V>();
        for (int k = 0; k < sides; k++)
        {
            var (sin, cos) = Math.SinCos(2 * Math.PI * k / sides);
            foreach (var (reach, up) in profile)
            {
                float a = (float)(reach * sin), b = (float)(reach * cos), y = (float)up;
                points.Add((axis, cylinder) switch
                {
                    ("y", false) => new(a, y, b), ("y", true) => new(a, y, -b),
                    ("x", false) => new(y, b, a), ("x", true) => new(y, b, -a),
                    (_, false) => new(b, a, y), _ => new(a, b, y)
                });
            }
        }
        return points;
    }

    // A bar along a path. Every joint is cut slantwise halfway between the two directions, so an
    // outside corner sticks out further than the bar is thick.
    static List<V> Sweep(JsonObject part, string what)
    {
        bool loop = Flag(part, "loop", what);
        var path = Curve(Points(part["path"], 3, loop ? 3 : 2, $"{what} path"), Flag(part, "smooth", what), loop, false);
        double bend = part.ContainsKey("bend") ? Number(part["bend"], $"{what} bend", 0, 50) : 0;
        if (bend > 0) path = Bend(path, (float)bend, loop);

        if (part.ContainsKey("radius") == part.ContainsKey("size"))
            throw new InvalidDataException($"{what} needs either a \"radius\" (round) or a \"size\" of [width, height] (rectangular), and not both.");
        Vector2[] outline;
        if (part.ContainsKey("radius"))
        {
            float radius = (float)Number(part["radius"], $"{what} radius", .0005, 10);
            int sides = Sides(part, 8 + radius * 600.0, what, 8, 32);
            outline = [.. Enumerable.Range(0, sides).Select(k => radius * new Vector2(MathF.Cos(MathF.Tau * k / sides), MathF.Sin(MathF.Tau * k / sides)))];
        }
        else
        {
            if (part["size"] is not JsonArray { Count: 2 } size) throw new InvalidDataException($"{what} size should be two numbers like [0.04, 0.02].");
            float w = (float)Number(size[0], $"{what} size", .0005, 20) / 2, h = (float)Number(size[1], $"{what} size", .0005, 20) / 2;
            outline = [new(w, h), new(-w, h), new(-w, -h), new(w, -h)];
        }

        int count = path.Count, spans = loop ? count : count - 1;
        var ways = Enumerable.Range(0, spans).Select(i => V.Normalize(path[(i + 1) % count] - path[i])).ToArray();
        for (int i = loop ? 0 : 1; i < spans; i++)
            if (V.Dot(ways[(i + spans - 1) % spans], ways[i]) < -.866f)
                throw new InvalidDataException($"{what} path doubles back on itself near [{PropSettings.Plain(path[i].X)}, {PropSettings.Plain(path[i].Y)}, {PropSettings.Plain(path[i].Z)}].");
        // Width starts level and height upright, and both are carried along the path without twisting.
        var wide = new V[spans + 1];
        wide[0] = V.Normalize(V.Cross(MathF.Abs(ways[0].Y) > .99f ? V.UnitZ : V.UnitY, ways[0]));
        for (int i = 1; i <= spans; i++)
        {
            V from = ways[i - 1], to = ways[i % spans];
            wide[i] = wide[i - 1] - (from + to) * (V.Dot(to, wide[i - 1]) / MathF.Max(1 + V.Dot(from, to), 1e-4f));
        }
        // A loop through space can come back turned. What does not match its start is shared out along it.
        float twist = 0, whole = 0, gone = 0;
        for (int i = 0; i < spans; i++) whole += V.Distance(path[i], path[(i + 1) % count]);
        if (loop)
        {
            float turned = MathF.Atan2(V.Dot(wide[spans], V.Cross(ways[0], wide[0])), V.Dot(wide[spans], wide[0]));
            float alike = MathF.Tau / (outline.Length != 4 || outline[0].X == outline[0].Y ? outline.Length : 2);
            twist = MathF.Round(turned / alike) * alike - turned;
        }
        var points = new List<V>();
        for (int i = 0; i < count; i++)
        {
            int span = Math.Min(i, spans - 1);
            V way = ways[span], before = i > 0 ? ways[i - 1] : loop ? ways[^1] : way;
            V slant = V.Normalize(before + way);
            var (sin, cos) = MathF.SinCos(twist * gone / whole);
            V side = wide[span] * cos + V.Cross(way, wide[span]) * sin, rise = V.Cross(way, side);
            foreach (var o in outline)
            {
                V off = side * o.X + rise * o.Y;
                points.Add(path[i] + off - way * (V.Dot(off, slant) / V.Dot(way, slant)));
            }
            gone += V.Distance(path[i], path[(i + 1) % count]);
        }
        return points;
    }

    // The line through the points: straight between them, or a smooth curve that keeps a sharp corner
    // where a point is given twice. `spun` rounds a spin's outline over where it meets the middle.
    static List<V> Curve(List<V> given, bool smooth, bool loop, bool spun)
    {
        var points = new List<V>();
        var sharp = new List<bool>();
        foreach (V p in given)
            if (points.Count > 0 && V.Distance(p, points[^1]) < 1e-5f) sharp[^1] = true;
            else { points.Add(p); sharp.Add(false); }
        int n = points.Count;
        if (!smooth || n < 3) return points;

        // The neighbour that decides which way the curve leaves point i, coming from point j.
        V Past(int i, int j)
        {
            int next = 2 * i - j;
            if (!sharp[i] && (loop || next >= 0 && next < n)) return points[(next + n) % n];
            if (spun && !sharp[i] && points[i].X < 1e-5f) return points[j % n] with { X = -points[j % n].X };
            return 2 * points[i] - points[j % n];
        }

        const int steps = 24;
        var curve = new List<V>();
        for (int i = 0; i < (loop ? n : n - 1); i++)
        {
            int j = (i + 1) % n;
            V b = points[i], c = points[j], a = Past(i, i + 1);
            V d = j == 0 ? sharp[0] ? 2 * c - b : points[1] : Past(j, i);
            // A centripetal Catmull-Rom span as a cubic between two points and their two slopes.
            float before = MathF.Sqrt(V.Distance(a, b)), here = MathF.Sqrt(V.Distance(b, c)), after = MathF.Sqrt(V.Distance(c, d));
            V start = here * ((b - a) / before - (c - a) / (before + here)) + (c - b);
            V end = here * ((d - c) / after - (d - b) / (here + after)) + (c - b);
            for (int k = 0; k < steps; k++)
            {
                float t = k / (float)steps, u = 1 - t;
                curve.Add(b * (u * u * (1 + 2 * t)) + start * (t * u * u) + c * (t * t * (1 + 2 * u)) - end * (t * t * u));
            }
        }
        if (!loop) curve.Add(points[^1]);
        // A curve may swing a hair past the middle line between two points.
        return spun ? [.. curve.Select(p => p with { X = MathF.Max(p.X, 0) })] : curve;
    }

    // Swaps each corner of a straight path for an arc.
    static List<V> Bend(List<V> path, float radius, bool loop)
    {
        var bent = new List<V>();
        for (int i = 0; i < path.Count; i++)
        {
            bool end = !loop && (i == 0 || i == path.Count - 1);
            V into = end ? V.UnitX : V.Normalize(path[i] - path[(i + path.Count - 1) % path.Count]);
            V away = end ? V.UnitX : V.Normalize(path[(i + 1) % path.Count] - path[i]);
            float angle = MathF.Atan2(V.Cross(into, away).Length(), V.Dot(into, away));
            if (angle < 1e-4f) { bent.Add(path[i]); continue; }
            V start = path[i] - into * (radius * MathF.Tan(angle / 2)), inward = V.Normalize(away - into * V.Dot(into, away));
            for (int k = 0; k <= 16; k++)
            {
                var (sin, cos) = MathF.SinCos(angle * k / 16);
                V p = start + into * (radius * sin) + inward * (radius * (1 - cos));
                if (bent.Count == 0 || V.Distance(p, bent[^1]) > 1e-5f) bent.Add(p);
            }
        }
        if (loop && V.Distance(bent[0], bent[^1]) < 1e-5f) bent.RemoveAt(bent.Count - 1);
        return bent;
    }

    // How far each letter moves the next one along, measured in Blender's own font at size 1.
    static readonly (string Letters, float Width)[] Widths =
    [
        ("',.:;ijlIJf|!", .23f), (" /\\()-?[]`t{}\"", .32f), ("srzagcvy*", .43f), ("0123456789ESFL^ekbhnpquxPdo", .5f),
        ("RTVYBZK$#+<=>~&", .61f), ("ACHUXwmGDMN%", .74f), ("OQ", .82f), ("W@", 1.03f)
    ];

    static List<V> Letters(JsonObject part, string what)
    {
        string text = part["text"] is JsonValue v && v.TryGetValue(out string? s) && !string.IsNullOrWhiteSpace(s) ? s
            : throw new InvalidDataException($"{what}: a text part needs \"text\", such as \"ICE\".");
        float size = part.ContainsKey("size") ? (float)Number(part["size"], $"{what} size", .001, 10) : .1f;
        float depth = part.ContainsKey("depth") ? (float)Number(part["depth"], $"{what} depth", 0, 1) : .004f;
        string[] lines = text.Split('\n');
        float width = lines.Max(line => line.Sum(c => Widths.FirstOrDefault(w => w.Letters.Contains(c), (Letters: "", Width: .7f)).Width)) * size / 2;
        // Lines are one letter size apart, with the whole block centred.
        float middle = (lines.Length - 1) / 2f, top = (middle + .39f) * size;
        float bottom = (-middle - (lines[^1].Any(c => "gjpqyQ$,;()[]{}|@".Contains(c)) ? .53f : .31f)) * size;
        return [new(-width, bottom, -depth / 2), new(width, bottom, -depth / 2), new(-width, top, -depth / 2), new(width, top, -depth / 2),
                new(-width, bottom, depth / 2), new(width, bottom, depth / 2), new(-width, top, depth / 2), new(width, top, depth / 2)];
    }

    static string? Word(JsonNode? node) => node is JsonValue v && v.TryGetValue(out string? s) ? s.Trim() : null;

    static bool Flag(JsonObject part, string key, string what) => part[key] switch
    {
        null => false,
        JsonValue v when v.TryGetValue(out bool on) => on,
        _ => throw new InvalidDataException($"{what}: \"{key}\" can be true or false.")
    };

    static double Number(JsonNode? node, string what, double low = -1e6, double high = 1e6)
    {
        double v = PlaceFields.Number(node) ?? throw new InvalidDataException($"{what} should be a number, not {PlaceFields.Show(node)}.");
        return v >= low && v <= high ? v : throw new InvalidDataException($"{what} is {PropSettings.Plain(v)}, but it has to be between {PropSettings.Plain(low)} and {PropSettings.Plain(high)}.");
    }

    static V Three(JsonNode? node, string what) => node is JsonArray { Count: 3 } list
        ? new((float)Number(list[0], what), (float)Number(list[1], what), (float)Number(list[2], what))
        : throw new InvalidDataException($"{what} should be three numbers like [0.5, 1, 0.2].");

    static List<V> Points(JsonNode? node, int size, int least, string what)
    {
        if (node is not JsonArray list || list.Count < least) throw new InvalidDataException($"{what} should be a list of at least {least} points.");
        var points = list.Select((p, i) => p is JsonArray { } xs && xs.Count == size
            ? new V((float)Number(xs[0], $"{what} point {i + 1}", -100, 100), (float)Number(xs[1], $"{what} point {i + 1}", -100, 100), size == 3 ? (float)Number(xs[2], $"{what} point {i + 1}", -100, 100) : 0)
            : throw new InvalidDataException($"{what} point {i + 1} should be {(size == 2 ? "two" : "three")} numbers.")).ToList();
        return points.Any(p => V.Distance(p, points[0]) > 1e-5f) ? points : throw new InvalidDataException($"{what} needs at least two different points.");
    }
}
