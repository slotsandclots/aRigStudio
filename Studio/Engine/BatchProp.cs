using System.Globalization;

namespace Studio;

// "build-prop motel-ice-machine" builds a prop recipe in Blender and saves its GLB and turnaround
// sheet next to the instructions. The scene being edited is left alone.
public sealed partial class Session
{
    partial void RunPropCommand(string[] w, string rest, ref bool handled)
    {
        if (!Same(w[0], "build-prop")) return;
        handled = true;
        if (w.Length < 2) throw Problem("Write it like this: build-prop motel-ice-machine   (or: build-prop motel-ice-machine as lobby-ice)");
        string name = rest, output;
        int split = Array.FindLastIndex(w, word => Same(word, "as"));
        if (split > 1 && split < w.Length - 1)
        {
            name = string.Join(' ', w[1..split]);
            output = string.Join(' ', w[(split + 1)..]);
        }
        else output = Path.GetFileNameWithoutExtension(name.Trim('"'));
        if (output.EndsWith(".glb", StringComparison.OrdinalIgnoreCase)) output = output[..^4];

        string recipe = PropRecipe.FindPath(name, Folder);
        string blender = BlenderBridge.Find() ?? throw Problem(BlenderBridge.Missing);
        string glb = output + ".glb", sheet = output + "-sheet.png";
        var made = PropBuilder.Build(recipe, PathOf(glb), PathOf(sheet), blender, Folder);
        string size = string.Join(" x ", made.Size.Select(s => s.ToString("0.##", CultureInfo.InvariantCulture)));
        Say($"Built \"{made.Name}\" in Blender {made.Blender}: {made.Points.ToString("N0", CultureInfo.InvariantCulture)} points, {made.Triangles.ToString("N0", CultureInfo.InvariantCulture)} triangles, " +
            $"{size} m (wide x tall x deep), {made.Materials.Length} materials. Saved {glb} and its turnaround sheet {sheet}" +
            (made.Renderer == "CYCLES" ? ", drawn with Cycles on the processor." : "."));
    }
}
