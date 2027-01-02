using System.Globalization;

namespace Studio;

// The "partner" and "film" instructions: two characters in one picture, and a clip as numbered pictures.
public sealed partial class Session
{
    // Kept through new, recipe and open, and never saved: it belongs to the session, not the project.
    internal Partner? Partner;
    const string PartnerUsage = "Write it like this: partner rival.arig   (or: partner rival.arig clip Fight, partner off, or partner to see what is loaded)";
    const string FilmUsage = "Write it like this: film frames/fight   (or with any of: from 0 to 72 view threequarter size 960 540 every 2)";
    const int MostFrames = 2400;

    partial void RunStageCommand(string[] w, string rest, ref bool handled)
    {
        if (Same(w[0], "partner")) { handled = true; RunPartner(w, rest); }
        else if (Same(w[0], "film")) { handled = true; RunFilm(w, File.WriteAllText); }
    }
    // What pictures show: the current character, with the partner at the same frame when there is one.
    (Scene Scene, Rig Rig) OnStage() => Stage.Together(Scene, Rig, Partner);

    void RunPartner(string[] w, string rest)
    {
        if (w.Length == 1)
        {
            Say(Partner is { } p ? $"Partner: {p.File}, clip \"{p.Clip}\", {Count(p.Scene.End, "frame")} long. Its clips: {string.Join(", ", p.Scene.ClipNames())}."
                : "No partner is loaded. " + PartnerUsage);
            return;
        }
        if (w.Length == 2 && Same(w[1], "off"))
        {
            Say(Partner is { } p ? $"{p.File} is no longer shown." : "No partner was loaded.");
            Partner = null;
            return;
        }
        // File names can hold spaces, and even the word "clip", so go by which file is really there.
        string file = rest.Trim('"'); string? clip = null;
        if (!File.Exists(PathOf(file)))
        {
            var words = Enumerable.Range(1, w.Length - 1).Where(i => Same(w[i], "clip")).ToArray();
            string Before(int i) => string.Join(' ', w[1..i]).Trim('"');
            int split = words.FirstOrDefault(i => i > 1 && File.Exists(PathOf(Before(i))), words.FirstOrDefault(i => i > 1 && Before(i).EndsWith(".arig", StringComparison.OrdinalIgnoreCase)));
            if (split > 0)
            {
                file = Before(split); clip = string.Join(' ', w[(split + 1)..]).Trim('"');
                if (clip == "") throw Problem("Say which clip. " + PartnerUsage);
            }
        }
        var next = Partner.Open(PathOf(file), clip, Scene.Clip);
        next.At(Scene.Playhead);
        Partner = next;
        Say($"Opened {file} as the partner, clip \"{next.Clip}\" ({Count(next.Scene.End, "frame")}). Pictures now show both characters. Only this project is edited, saved and exported.");
    }

    internal void RunFilm(string[] w, Action<string, string> writeMarker)
    {
        string[] names = ["from", "to", "view", "size", "every"];
        int at = 1;
        string folder;
        if (w.Length > 1 && w[1].StartsWith('"') && Array.FindIndex(w, 1, x => x.EndsWith('"') && x != "\"") is > 0 and var last)
        {
            // In quotes a folder name can also hold the words that start a setting.
            folder = string.Join(' ', w[1..(last + 1)]).Trim('"'); at = last + 1;
        }
        else
        {
            while (at < w.Length && !names.Contains(w[at].ToLowerInvariant())) at++;
            folder = string.Join(' ', w[1..at]);
        }
        if (string.IsNullOrWhiteSpace(folder)) throw Problem("Say which folder the frames go in. " + FilmUsage);
        int from = 0, to = Scene.End, every = 1, width = 960, height = 540;
        var view = Sheet.Views[0];
        var given = new HashSet<string>();
        string Next() => ++at < w.Length ? w[at] : throw Problem("A setting is missing its value. " + FilmUsage);
        int Whole(string what, int low, int high)
        {
            string raw = Next();
            if (!int.TryParse(raw, NumberStyles.AllowLeadingSign, Plain, out int v)) throw Problem($"\"{raw}\" is not a whole number for {what}. {FilmUsage}");
            return v >= low && v <= high ? v : throw Problem($"{char.ToUpperInvariant(what[0])}{what[1..]} goes from {low} to {high}.");
        }
        for (; at < w.Length; at++)
        {
            string name = w[at].ToLowerInvariant();
            if (!names.Contains(name)) throw Problem($"Unknown film setting \"{w[at]}\". {FilmUsage}");
            if (!given.Add(name)) throw Problem($"\"{name}\" is there twice. Use each film setting once.");
            switch (name)
            {
                case "from": from = Whole("the first frame", 0, Scene.End); break;
                case "to": to = Whole("the last frame", 0, Scene.End); break;
                case "every": every = Whole("every", 1, MostFrames); break;
                case "size": width = Whole("the width", 64, 4096); height = Whole("the height", 64, 4096); break;
                case "view":
                    string wanted = Next();
                    view = Sheet.Views.FirstOrDefault(v => v.Name != "face" && (Same(v.Name, wanted) || Same(wanted, "3q") && v.Name == "threequarter"));
                    // A film's camera takes everybody in, so the face close-up has no place here.
                    if (view.Name == null) throw Problem($"A film cannot use the view \"{wanted}\". Use one of: {string.Join(", ", Sheet.Views.Select(v => v.Name).Where(v => v != "face"))}.");
                    break;
            }
        }
        if (from > to) throw Problem($"The film starts at frame {from} but ends at {to}. Give the earlier frame first.");
        var frames = Enumerable.Range(0, (to - from) / every + 1).Select(i => from + i * every).ToArray();
        if (frames.Length > MostFrames) throw Problem($"That is {frames.Length} frames, and a film can have {MostFrames}. Use a shorter range, or every 2.");

        string path = OutputPath(folder);
        if (File.Exists(path)) throw Problem($"\"{folder}\" is a file. Give the film a folder of its own.");
        string[] old = OldFilm(path, folder);

        // Moving along the clip writes over the pose on screen, which may not be recorded yet.
        var (pose, playhead) = (Scene.Values, Scene.Playhead);
        Scene.Values = new(pose);
        // Written next to the folder first, so that a film that fails halfway leaves the old one as it was.
        string making = Path.TrimEndingDirectorySeparator(path) + ".making-" + Guid.NewGuid().ToString("N")[..8];
        bool keep = false;
        try
        {
            var canvas = Stage.Camera(Scene, Rig, Partner, frames, view.Spin, view.Tilt, width, height);
            Directory.CreateDirectory(making);
            var tracks = Scene.Tracks();
            for (int i = 0; i < frames.Length; i++)
            {
                Scene.Seek(frames[i], tracks); Rig.Update(Scene);
                var (scene, rig) = OnStage();
                canvas.Draw(scene, rig, width, height);
                Scene.Write(Path.Combine(making, i.ToString("0000", Plain) + ".png"), Png.Write(canvas.Rgb, width, height));
            }
            writeMarker(Path.Combine(making, FilmMark), FilmSays + "\n" + FilmCount + frames.Length.ToString(Plain) + "\n");
            SwapFilm(making, path, old, ref keep);
        }
        finally
        {
            // Tidying up must not hide what went wrong, nor fail a film that is done.
            if (!keep) try { if (Directory.Exists(making)) Directory.Delete(making, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            Scene.Values = pose; Scene.Playhead = playhead;
            Rig.Update(Scene);
            Partner?.At(playhead);
        }
        Say($"Wrote {Count(frames.Length, "frame")} to {folder} ({view.Name}, {width}x{height}{(Partner is { } p ? ", with " + p.File : "")}).{(old.Length > 1 ? $" They replaced the {Count(old.Length - 1, "frame")} of the film that was there." : "")} Any video tool can turn them into a video: play them at {(Scene.Fps / (float)every).ToString("0.###", Plain)} frames a second.");
    }

    // Other programs number their pictures the same way, so our films carry a note that says what they
    // are. Only a folder with that note is ever written over, and only the pictures it speaks of.
    const string FilmMark = "film.txt", FilmCount = "Pictures: ";
    const string FilmSays = "The numbered pictures in this folder are a film made by aRigStudio. Filming into this folder again replaces them. Delete this file to keep them.";
    static readonly string[] Clutter = [".DS_Store", "Thumbs.db", "desktop.ini"]; // Computers put these in folders by themselves.

    // The files of the earlier film in the folder, the note among them. A folder with anything else in it is refused.
    static string[] OldFilm(string path, string folder)
    {
        if (!Directory.Exists(path)) return [];
        static bool Numbered(string n) => n.Length == 8 && n.EndsWith(".png", StringComparison.Ordinal) && n[..4].All(char.IsAsciiDigit);
        string[] all = [.. Directory.GetFileSystemEntries(path).Where(f => Directory.Exists(f) || !Clutter.Contains(Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)).Order()];
        string mark = Path.Combine(path, FilmMark);
        // The note is a few lines, so anything long is something else.
        string[] says = File.Exists(mark) && new FileInfo(mark).Length < 1000 ? File.ReadAllLines(mark) : [];
        int wrote = says is [FilmSays, var line, ..] && line.StartsWith(FilmCount, StringComparison.Ordinal) && int.TryParse(line[FilmCount.Length..], NumberStyles.None, Plain, out int n) ? n : -1;
        foreach (string f in all)
        {
            string name = Path.GetFileName(f);
            if (Directory.Exists(f) || !Numbered(name) && !(name == FilmMark && wrote >= 0))
                throw Problem($"The folder \"{folder}\" also holds \"{name}\", which is not a film frame. Give the film a folder of its own.");
        }
        if (all.Select(f => Path.GetFileName(f)!).FirstOrDefault(name => Numbered(name) && int.Parse(name[..4], Plain) >= wrote) is { } strange)
            throw Problem(wrote < 0 ? $"The folder \"{folder}\" already holds numbered pictures, and nothing in it says that aRigStudio made them. Nothing was changed. Give the film a folder of its own, or empty this one first."
                : $"The folder \"{folder}\" also holds \"{strange}\", which is not part of the film that was made there. Nothing was changed. Give the film a folder of its own.");
        return all;
    }
    // Puts the new film where it belongs. If a file cannot be moved, everything goes back to where it was.
    internal static void SwapFilm(string making, string path, string[] old, ref bool keep)
    {
        if (!Directory.Exists(path)) { Directory.Move(making, path); return; }
        string aside = Path.Combine(making, "old");
        string[] fresh = Directory.GetFiles(making);
        var moved = new Stack<(string From, string To)>();
        void Move(string file, string folder)
        {
            string to = Path.Combine(folder, Path.GetFileName(file));
            File.Move(file, to); moved.Push((file, to));
        }
        try
        {
            Directory.CreateDirectory(aside);
            foreach (string f in old) Move(f, aside);
            // The note goes first, so that a film cut short by a power cut can still be replaced.
            foreach (string f in fresh.OrderBy(f => Path.GetFileName(f) != FilmMark)) Move(f, path);
        }
        catch
        {
            keep = true; // until the old pictures are safely out of there again
            while (moved.TryPop(out var m)) File.Move(m.To, m.From);
            keep = false;
            throw;
        }
    }
}
