using System.Globalization;

namespace Studio;

// The edge instructions: what the edge tools in the editor do, one line and one undo step each.
public sealed partial class Session
{
    const string EdgeHelp = "Write it like this: edge bevel 0.02 3 0-1 1-2   (or: edge bevel 0.02 3 sharp 30, edge bridge 0-1 4-5 ..., edge bridge-faces 0 1, edge fill 0-1, edge fill all, edge dissolve 0-1 ..., edge loop 0-1)";

    partial void RunEdgeCommand(string[] w, string rest, ref bool handled)
    {
        if (!w[0].Equals("edge", StringComparison.OrdinalIgnoreCase)) return;
        handled = true;
        if (w.Length < 2) throw Problem(EdgeHelp);
        string action = w[1].ToLowerInvariant();
        if (action is not ("bevel" or "bridge" or "bridge-faces" or "fill" or "dissolve" or "loop")) throw Problem($"Unknown edge instruction \"{w[1]}\". {EdgeHelp}");
        var p = NeedProp("edge " + action);
        switch (action)
        {
            case "bevel":
            {
                if (w.Length < 5) throw Problem("Write it like this: edge bevel 0.02 3 0-1 1-2   (width, segments, edges), or: edge bevel 0.02 3 sharp 30");
                float width = Number(w[2]), count = Number(w[3]);
                if (width <= 0) throw Problem("The bevel width must be more than zero.");
                if (count is < 1 or > 8 || count != MathF.Floor(count)) throw Problem("Segments go from 1 to 8, in whole numbers.");
                List<(int, int)> edges;
                if (Same(w[4], "sharp"))
                {
                    if (w.Length > 6) throw Problem("After \"sharp\" comes one angle, such as: edge bevel 0.02 3 sharp 30");
                    float degrees = w.Length == 6 ? Within("The angle", w[5], 0, 180) : 30;
                    edges = p.SharpEdges(degrees);
                    if (edges.Count == 0) throw Problem($"\"{p.Name}\" has no edges sharper than {degrees.ToString("0.#", Plain)} degrees.");
                }
                else edges = EdgeWords(p, w[4..]);
                float used = 0;
                EdgeStep(() => used = p.BevelEdges(edges, width, (int)count));
                Say($"Bevelled {EdgeCount(edges.Count)} on \"{p.Name}\", {used.ToString("0.####", Plain)} wide{(used < width * .999f ? " (the widest that fits)" : "")} ({p.Points.Count} pts, {p.Faces.Count} faces).");
                return;
            }
            case "bridge":
            {
                var edges = EdgeWords(p, w[2..]); int added = 0;
                EdgeStep(() => added = p.Bridge(edges));
                Say($"Bridged two borders of \"{p.Name}\" with {EdgeFaceCount(added)} ({p.Faces.Count} faces total).");
                return;
            }
            case "bridge-faces":
            {
                if (w.Length < 4) throw Problem("Write it like this: edge bridge-faces 0 1");
                var faces = w[2..].Select(s => int.TryParse(s, NumberStyles.None, Plain, out int f) && f < p.Faces.Count ? f
                    : throw Problem($"\"{s}\" is not a face of \"{p.Name}\". Its faces go from 0 to {p.Faces.Count - 1}.")).Distinct().ToArray();
                int added = 0;
                EdgeStep(() => added = p.BridgeFaces(faces));
                Say($"Removed {EdgeFaceCount(faces.Length)} of \"{p.Name}\" and joined the openings with {EdgeFaceCount(added)} ({p.Faces.Count} faces total).");
                return;
            }
            case "fill":
            {
                if (w.Length != 3) throw Problem("Write it like this: edge fill 0-1   (or: edge fill all)");
                if (Same(w[2], "all"))
                {
                    var (closed, left) = (0, 0);
                    EdgeStep(() =>
                    {
                        (closed, left) = p.FillAllHoles();
                        if (closed == 0) throw Problem(left == 0 ? $"\"{p.Name}\" has no holes." : $"None of the open borders of \"{p.Name}\" can be filled.");
                    });
                    Say($"Filled {closed} {(closed == 1 ? "hole" : "holes")} in \"{p.Name}\"{(left > 0 ? $", {left} could not be filled" : "")} ({p.Faces.Count} faces total).");
                    return;
                }
                var (a, b) = EdgeWords(p, w[2..])[0]; int added = 0;
                EdgeStep(() => added = p.FillHole(a, b));
                Say($"Filled a hole in \"{p.Name}\" with {EdgeFaceCount(added)} ({p.Faces.Count} faces total).");
                return;
            }
            case "dissolve":
            {
                var edges = EdgeWords(p, w[2..]); int gone = 0;
                EdgeStep(() =>
                {
                    gone = p.DissolveEdges(edges);
                    if (gone == 0) throw Problem("None of these edges can be dissolved, because the merged face would not be a proper one.");
                });
                Say($"Dissolved {EdgeCount(gone)} on \"{p.Name}\" ({p.Points.Count} pts, {p.Faces.Count} faces).");
                return;
            }
            case "loop":
            {
                if (w.Length != 3) throw Problem("Write it like this: edge loop 0-1");
                var (a, b) = EdgeWords(p, w[2..])[0]; var loop = p.EdgeLoop(a, b);
                Say($"The loop through {a}-{b} on \"{p.Name}\" has {EdgeCount(loop.Count)}: {string.Join(' ', loop.Select(e => $"{e.Item1}-{e.Item2}"))}");
                return;
            }
        }
    }
    static string EdgeCount(int n) => n == 1 ? "1 edge" : $"{n} edges";
    static string EdgeFaceCount(int n) => n == 1 ? "1 face" : $"{n} faces";

    // The edit either works or leaves the mesh as it was, so the undo step is only kept once it has worked.
    void EdgeStep(Action edit)
    {
        string before = Scene.Pack();
        edit();
        undo.Push(before);
        Rig.Update(Scene);
    }

    // Reads edges written as two point numbers with a dash, such as 12-13.
    static List<(int, int)> EdgeWords(Prop p, string[] words)
    {
        if (words.Length == 0) throw Problem("Name at least one edge as two point numbers with a dash, such as 0-1.");
        var known = new HashSet<(int, int)>();
        foreach (var f in p.Faces) for (int k = 0; k < f.Length; k++) known.Add(EdgeMap.Key(f[k], f[(k + 1) % f.Length]));
        return words.Select(word =>
        {
            var ends = word.Split('-');
            if (ends.Length != 2 || !int.TryParse(ends[0], NumberStyles.None, Plain, out int a) || !int.TryParse(ends[1], NumberStyles.None, Plain, out int b))
                throw Problem($"\"{word}\" is not an edge. Write two point numbers with a dash, such as 0-1.");
            return known.Contains(EdgeMap.Key(a, b)) ? EdgeMap.Key(a, b) : throw Problem($"There is no edge between points {a} and {b} on \"{p.Name}\".");
        }).Distinct().ToList();
    }
}
