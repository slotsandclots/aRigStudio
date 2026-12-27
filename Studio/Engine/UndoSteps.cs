namespace Studio;

// Earlier versions of the project, the newest on top. Painted pictures make up most of a painted project
// and hardly ever change from one step to the next, so steps share them. The oldest steps go once there are
// more than "most" of them or their text passes "room" characters.
public sealed class UndoSteps(int most, long room)
{
    static readonly string[] Shared = ["\"Png\":\"", "\"PaintPng\":\"", "\"Unwrap\":\""];
    const int Small = 2000;
    sealed class Part { public required string Text; public int Uses; }
    // A length and a few letters tell pictures apart well enough; equal ones are still compared in full.
    sealed class Quick : IEqualityComparer<string>
    {
        public bool Equals(string? a, string? b) => string.Equals(a, b);
        public int GetHashCode(string s)
        {
            var hash = new HashCode(); hash.Add(s.Length);
            for (int i = 0, step = Math.Max(1, s.Length / 64); i < s.Length; i += step) hash.Add(s[i]);
            return hash.ToHashCode();
        }
    }
    readonly List<Part[]> steps = [];
    readonly Dictionary<string, Part> shared = new(new Quick());
    long size;
    public int Count => steps.Count;
    // How many characters are held, with every shared picture counted once.
    internal long Size => size;

    public void Push(string text)
    {
        var parts = new List<Part>(); int from = 0;
        void Own(int to) { if (to > from) { parts.Add(new() { Text = text[from..to] }); size += to - from; } }
        for (int at = 0; ;)
        {
            var (start, end) = Next(text, at);
            if (start < 0) break;
            at = end;
            if (end - start < Small) continue;
            Own(start); from = end;
            string picture = text[start..end];
            if (!shared.TryGetValue(picture, out var part)) { shared[picture] = part = new() { Text = picture }; size += picture.Length; }
            part.Uses++; parts.Add(part);
        }
        Own(text.Length);
        steps.Add([.. parts]);
        while (steps.Count > 1 && (steps.Count > most || size > room)) Drop(0);
    }
    static (int Start, int End) Next(string text, int at)
    {
        int start = -1;
        foreach (string mark in Shared)
        {
            int found = text.AsSpan(at, (start < 0 ? text.Length : Math.Min(text.Length, start + mark.Length)) - at).IndexOf(mark);
            if (found >= 0 && (start < 0 || at + found + mark.Length < start)) start = at + found + mark.Length;
        }
        int end = start < 0 ? -1 : text.IndexOf('"', start);
        return end < 0 ? (-1, -1) : (start, end);
    }
    void Drop(int index)
    {
        foreach (var part in steps[index])
        {
            if (part.Uses == 0) size -= part.Text.Length;
            else if (--part.Uses == 0) { shared.Remove(part.Text); size -= part.Text.Length; }
        }
        steps.RemoveAt(index);
    }
    public string Peek() => steps.Count == 0 ? throw new InvalidOperationException("There is nothing to undo.") : string.Concat(steps[^1].Select(p => p.Text));
    public string Pop() { string text = Peek(); Drop(steps.Count - 1); return text; }
    public void Clear() { steps.Clear(); shared.Clear(); size = 0; }
}
