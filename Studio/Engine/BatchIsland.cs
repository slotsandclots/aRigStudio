using System.Globalization;

namespace Studio;

public sealed partial class Session
{
    void RunIslandCommand(string[] words)
    {
        if (words.Length is not (1 or 4))
            throw Problem("Use island or island <seed> <radius> <trees>. Try island 42 7 6.");

        static int ReadSetting(string word, string name, int min, int max)
        {
            if (!int.TryParse(word, NumberStyles.None, Plain, out int value) || value < min || value > max)
                throw Problem($"Island {name} must be a whole number from {min} to {max}.");
            return value;
        }

        int seed = 42, radius = 7, trees = 6;
        if (words.Length == 4)
        {
            seed = ReadSetting(words[1], "seed", 0, 9999);
            radius = ReadSetting(words[2], "radius in metres", 4, 12);
            trees = ReadSetting(words[3], "tree count", 0, 12);
        }

        Remember();
        var added = IslandBuilder.Add(Scene, seed, radius, trees);
        Rig.Update(Scene);
        Say($"Added an island with {added.Count} parts (seed {seed}, radius {radius} m, trees {trees}). " +
            $"Mesh edits now target \"{Scene.Props[^1].Name}\".");
    }
}
