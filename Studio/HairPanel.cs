namespace Studio;

public partial class Editor
{
    void HairPanel(Prop p)
    {
        var row = Row();
        B(row, "Edit face", () => OpenPortrait(p));
        B(row, "View all hair", () =>
        {
            var points = HairPoints(p).ToArray();
            if (points.Length == 0) { FocusHead(p); return; }
            V low = points.Aggregate(V.Min), high = points.Aggregate(V.Max);
            View.Center = (low + high) * .5f;
            View.Zoom = 1.65f / Math.Max(.01f, Math.Max(high.Y - low.Y, Math.Max(high.X - low.X, high.Z - low.Z)));
            Draw();
        });
        var hair = p.Hair ?? new HairStyle();
        void Apply(HairStyle? style)
        {
            if (p.Hair != style) Change(() => p.Hair = style);
        }
        Section(Inspector, "Starting styles");
        row = Row();
        B(row, "Bob", () => Apply(hair with { Length = .16f, Sweep = -.12f, Fringe = .9f, Curl = .12f, Volume = .96f, Visible = true }));
        B(row, "Waves", () => Apply(hair with { Length = .42f, Sweep = .25f, Fringe = 1, Curl = .55f, Volume = 1, Visible = true }));
        B(row, "Cascade", () => Apply(hair with { Length = .6f, Sweep = -.55f, Fringe = .84f, Curl = .9f, Volume = 1.11f, Visible = true }));
        if (p.Hair == null)
        {
            Hint("Pick a style to add layered locks. Drag the model to check the silhouette.");
            return;
        }
        if (!hair.Visible)
        {
            Hint("Hair is hidden for sculpting and export.");
            B(Inspector, "Show hair", () => Apply(hair with { Visible = true }), true);
            return;
        }
        void Control(string name, float current, float min, float max, float reset, Func<HairStyle, float, HairStyle> set)
            => Slide(name, "hairStyle", min, max, reset, v => p.Hair = set(p.Hair!, v), current);
        Slide("Length", "hairLengthCm", .14f, .66f, .42f, v => p.Hair = p.Hair! with { Length = v }, hair.Length);
        Control("Fringe", hair.Fringe, .65f, 1.18f, 1, (h, v) => h with { Fringe = v });
        Control("Side sweep", hair.Sweep, -1, 1, .25f, (h, v) => h with { Sweep = v });
        Control("Volume", hair.Volume, .85f, 1.22f, 1, (h, v) => h with { Volume = v });
        Control("Curl", hair.Curl, 0, 1, .55f, (h, v) => h with { Curl = v });

        void Dye(string title, bool ends)
        {
            var colors = Row();
            var text = Text(colors, title);
            text.Width = 43; text.VerticalAlignment = VerticalAlignment.Center;
            foreach (int rgb in new[] { 0x292339, 0x704044, 0xc7674b, 0xeab674, 0x49549b, 0x92b6ef, 0xece6fa })
            {
                bool active = (ends ? hair.Tips : hair.Color) == rgb;
                var swatch = B(colors, active ? "✓" : "", () => Apply(ends ? p.Hair! with { Tips = rgb } : p.Hair! with { Color = rgb }), false, $"#{rgb:X6}");
                swatch.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
                swatch.Width = swatch.Height = 24; swatch.Padding = new(0);
                swatch.Foreground = (rgb >> 8 & 255) > 150 ? Dark : Brushes.White;
            }
        }
        Section(Inspector, "Hair color");
        Dye("Base", false); Dye("Tips", true);
        row = Row();
        B(row, "Hide hair", () => Apply(p.Hair! with { Visible = false }));
        B(row, "Remove hair", () => Apply(null));
        Hint("Hair follows the head. Hide it to sculpt underneath or export without hair.");
    }
}
