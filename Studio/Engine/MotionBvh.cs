using System.Globalization;

namespace Studio;

// BVH, the plain-text format most free motion-capture libraries use: a skeleton of offsets, then
// one line of numbers per frame.
internal static class MotionBvh
{
    const int MostChannels = 20_000;
    const int LongestName = 200;
    const long MostNumbers = 40_000_000;

    sealed class Part
    {
        public string Name = "";
        public int Parent = -1;
        public V Offset;
        public List<char> Channels = []; // xyz move, XYZ turn, in the order the file applies them
        public int First; // where its numbers start in a frame
        public bool Adds; // its moves are measured from the offset instead of replacing it
    }

    public static MotionFile Read(string text)
    {
        int at = 0;
        InvalidDataException Bad(string what) => new("This BVH file is damaged: " + what + ".");
        static bool Blank(char c) => char.IsWhiteSpace(c) || c is ',' or '\uFEFF';
        // Some files have remarks on lines of their own.
        void Skip()
        {
            for (bool fresh = at == 0 || text[at - 1] is '\n' or '\r'; at < text.Length; at++)
                if (text[at] is '\n' or '\r') fresh = true;
                else if (fresh && text[at] is '#' or ';') while (at + 1 < text.Length && text[at + 1] is not ('\n' or '\r')) at++;
                else if (!Blank(text[at])) return;
        }
        ReadOnlySpan<char> Word()
        {
            Skip();
            int start = at;
            while (at < text.Length && !Blank(text[at])) at++;
            return text.AsSpan(start, at - start);
        }
        // Names can hold spaces, so a name is the rest of its line.
        string Line()
        {
            int start = at;
            while (at < text.Length && text[at] is not ('\n' or '\r' or '{')) at++;
            return text[start..Math.Min(at, start + LongestName)].Trim();
        }
        float Number()
        {
            var word = Word();
            if (!float.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) || !(Math.Abs(v) < 1e7f))
                throw Bad(word.Length == 0 ? "it stops too early" : "a number is unreadable");
            return v;
        }
        bool Is(ReadOnlySpan<char> word, string wanted) => word.Equals(wanted, StringComparison.OrdinalIgnoreCase);
        // Written as "Frames: 61", "Frames : 61" or "Frames:61", depending on the program.
        void Label(string wanted)
        {
            Skip();
            if (string.Compare(text, at, wanted, 0, wanted.Length, StringComparison.OrdinalIgnoreCase) != 0) throw Bad($"\"{wanted}\" is missing");
            at += wanted.Length; Skip();
            if (at < text.Length && text[at] == ':') at++;
        }
        void Expect(string wanted) { if (!Is(Word(), wanted)) throw Bad($"\"{wanted}\" is missing"); }

        Expect("HIERARCHY");
        var parts = new List<Part>();
        var open = new Stack<int>();
        int channels = 0;
        while (true)
        {
            var word = Word();
            if (word.Length == 0) throw Bad("there are no frames");
            if (Is(word.TrimEnd(':'), "MOTION")) break;
            if (Is(word, "}")) { if (!open.TryPop(out _)) throw Bad("the skeleton is not closed properly"); continue; }
            bool end = Is(word, "End");
            if (!end && !Is(word, "ROOT") && !Is(word, "JOINT")) throw Bad("the skeleton has an unknown part");
            string name = Line();
            int parent = open.TryPeek(out int above) ? above : -1;
            if (end) name = parent < 0 ? "End" : parts[parent].Name is var up && up.EndsWith(" End") ? up : up + " End";
            var part = new Part { Name = name, Parent = parent, First = channels };
            Expect("{"); Expect("OFFSET");
            part.Offset = new(Number(), Number(), Number());
            open.Push(parts.Count); parts.Add(part);
            if (parts.Count > 4096) throw new InvalidDataException("This file has too many joints.");
            if (end) continue;
            int before = at;
            if (!Is(Word(), "CHANNELS")) { at = before; continue; }
            float count = Number();
            if (count is < 0 or > 9 || count != (int)count) throw Bad("a joint has an impossible number of channels");
            for (int i = 0; i < count; i++)
            {
                var channel = Word();
                bool move = channel.EndsWith("position", StringComparison.OrdinalIgnoreCase), turn = channel.EndsWith("rotation", StringComparison.OrdinalIgnoreCase);
                char axis = channel.Length > 0 ? char.ToLowerInvariant(channel[0]) : ' ';
                if (axis is < 'x' or > 'z' || !move && !turn) throw Bad("a joint has an unknown channel");
                part.Channels.Add(move ? axis : char.ToUpperInvariant(axis));
            }
            channels += part.Channels.Count;
        }
        if (open.Count > 0) throw Bad("the skeleton is not closed properly");
        if (channels is 0 or > MostChannels) throw Bad("it has an impossible number of channels");
        Label("Frames");
        float said = Number();
        if (said < 1) throw new InvalidDataException("There is no animation in this file, only a skeleton.");
        if (said != (int)said || (long)said * channels > MostNumbers) throw new InvalidDataException("This BVH file is too long to read. Cut it into shorter clips first.");
        Label("Frame"); Label("Time");
        float step = Number();
        if (!(step > 0 && step <= 10)) throw Bad("its speed is impossible");

        // The frame count in the header is only believed as far as the numbers go.
        int wanted = (int)said * channels;
        var numbers = new List<float>(Math.Min(wanted, text.Length / 2 + 1));
        while (numbers.Count < wanted)
        {
            var word = Word();
            if (word.Length == 0) break;
            if (!float.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) || !(Math.Abs(v) < 1e7f)) throw Bad("a number is unreadable");
            numbers.Add(v);
        }
        int frames = numbers.Count / channels;
        if (frames == 0) throw Bad("there are no frames");
        float[] data = numbers.ToArray();

        // Below the top joint most programs write the whole move, offset included, and a few write
        // only the change. A move that stays near zero on a bone with a length must be a change.
        foreach (var p in parts)
            if (p.Parent >= 0 && p.Channels.Any(char.IsLower) && p.Offset.Length() > 1e-4f)
                p.Adds = Enumerable.Range(0, frames).All(f => Move(p, data, f * channels, default).Length() < p.Offset.Length() * .25f);

        Placed[] Pose(float seconds)
        {
            float frame = Math.Clamp(seconds / step, 0, frames - 1);
            int a = (int)frame, b = Math.Min(a + 1, frames - 1);
            float share = frame - a;
            var pose = new Placed[parts.Count];
            for (int i = 0; i < pose.Length; i++)
            {
                var p = parts[i];
                Placed Local(int f)
                {
                    var move = Move(p, data, f * channels, p.Adds ? default : p.Offset);
                    return new(Turn(p, data, f * channels), p.Adds ? move + p.Offset : move);
                }
                Placed from = Local(a);
                if (share > 0) { var to = Local(b); from = new(Quaternion.Slerp(from.Turn, to.Turn, share), V.Lerp(from.Place, to.Place, share)); }
                pose[i] = Under(from, p.Parent < 0 ? new(Quaternion.Identity, default) : pose[p.Parent]);
            }
            return pose;
        }
        var rest = new Placed[parts.Count];
        for (int i = 0; i < rest.Length; i++)
            rest[i] = Under(new(Quaternion.Identity, parts[i].Offset), parts[i].Parent < 0 ? new(Quaternion.Identity, default) : rest[parts[i].Parent]);
        return new MotionFile
        {
            Joints = [.. parts.Select(p => (p.Name, p.Parent))],
            Rest = rest, SureRest = true,
            Takes = [new("Motion", (frames - 1) * step, Pose)]
        };
    }
    static Placed Under(Placed local, Placed parent) =>
        new(Quaternion.Normalize(parent.Turn * local.Turn), parent.Place + V.Transform(local.Place, parent.Turn));
    static V Move(Part p, float[] data, int start, V still)
    {
        for (int i = 0; i < p.Channels.Count; i++)
            if (p.Channels[i] is >= 'x' and <= 'z') still[p.Channels[i] - 'x'] = data[start + p.First + i];
        return still;
    }
    static Quaternion Turn(Part p, float[] data, int start)
    {
        var q = Quaternion.Identity;
        for (int i = 0; i < p.Channels.Count; i++)
            if (p.Channels[i] is >= 'X' and <= 'Z')
                q *= Quaternion.CreateFromAxisAngle(p.Channels[i] == 'X' ? V.UnitX : p.Channels[i] == 'Y' ? V.UnitY : V.UnitZ, data[start + p.First + i] * (MathF.PI / 180));
        return Quaternion.Normalize(q);
    }
}
