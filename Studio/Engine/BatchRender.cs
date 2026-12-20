using System.Globalization;

namespace Studio;

// Headless CLI render commands hooked into Session via partial method RunRenderCommand.
// Supports: look, camera, light, outline, floor, ssaa, bloom, bg, bilinear, and render.
public sealed partial class Session
{
    RenderSettings EnsureRender() => Scene.Render ??= new RenderSettings();

    partial void RunRenderCommand(string[] w, string rest, ref bool handled)
    {
        string cmd = w[0].ToLowerInvariant();
        switch (cmd)
        {
            case "look":
                handled = true;
                if (w.Length != 2) throw Problem("Write it like this: look classic | look anime | look soft");
                var look = Simple(w[1]) switch
                {
                    "classic" => RenderLook.Classic,
                    "anime" => RenderLook.Anime,
                    "soft" => RenderLook.Soft,
                    _ => throw Problem($"Unknown render look \"{w[1]}\". Use: classic, anime, or soft.")
                };
                Remember();
                EnsureRender().Look = look;
                Say($"Render look set to {look}.");
                break;

            case "camera":
                handled = true;
                if (w.Length is < 2 or > 3) throw Problem("Write it like this: camera ortho | camera perspective [fov]");
                var camMode = Simple(w[1]) switch
                {
                    "ortho" or "orthographic" => CameraMode.Orthographic,
                    "perspective" or "persp" => CameraMode.Perspective,
                    _ => throw Problem($"Unknown camera mode \"{w[1]}\". Use: ortho or perspective.")
                };
                float? fov = null;
                if (w.Length == 3)
                {
                    float f = Number(w[2]);
                    if (f < 10f || f > 90f) throw Problem("Camera FOV goes from 10 to 90 degrees.");
                    fov = f;
                }
                Remember();
                var rCam = EnsureRender();
                rCam.Camera = camMode;
                if (fov.HasValue) rCam.Fov = fov.Value;
                Say(camMode == CameraMode.Perspective
                    ? $"Camera set to Perspective (FOV {rCam.Fov.ToString("0.#", CultureInfo.InvariantCulture)}°)."
                    : "Camera set to Orthographic.");
                break;

            case "light":
                handled = true;
                if (w.Length != 2) throw Problem("Write it like this: light studio|front|rim|dramatic|soft");
                var preset = Simple(w[1]) switch
                {
                    "studio" => LightPreset.Studio,
                    "front" => LightPreset.Front,
                    "rim" => LightPreset.Rim,
                    "dramatic" => LightPreset.Dramatic,
                    "soft" => LightPreset.Soft,
                    _ => throw Problem($"Unknown light preset \"{w[1]}\". Use: studio, front, rim, dramatic, or soft.")
                };
                Remember();
                EnsureRender().Light = preset;
                Say($"Lighting preset set to {preset}.");
                break;

            case "outline":
                handled = true;
                if (w.Length is < 2 or > 4) throw Problem("Write it like this: outline on|off [width] [#hex]");
                if (Same(w[1], "interior"))
                {
                    if (w.Length != 3) throw Problem("Write it like this: outline interior on|off");
                    bool interior = ParseOnOff(w[2], "outline interior on|off");
                    Remember();
                    EnsureRender().InteriorOutlines = interior;
                    Say($"Interior outlines {(interior ? "on" : "off")}.");
                    break;
                }
                bool on = ParseOnOff(w[1], "outline on|off [width] [#hex]");
                float? width = null;
                int? color = null;
                for (int i = 2; i < w.Length; i++)
                {
                    if (w[i].StartsWith('#'))
                        color = ParseHexColor(w[i], "outline colour");
                    else
                    {
                        float ow = Number(w[i]);
                        if (ow < 0.2f || ow > 4f) throw Problem("Outline width goes from 0.2 to 4.");
                        width = ow;
                    }
                }
                Remember();
                var rOut = EnsureRender();
                rOut.Outlines = on;
                if (width.HasValue) rOut.OutlineWidth = width.Value;
                if (color.HasValue) rOut.OutlineColor = color.Value;
                Say(on
                    ? $"Outlines on (width {rOut.OutlineWidth.ToString("0.##", CultureInfo.InvariantCulture)}, #{rOut.OutlineColor:X6})."
                    : "Outlines off.");
                break;

            case "floor":
                handled = true;
                if (w.Length != 2) throw Problem("Write it like this: floor off|shadow|reflect");
                var mode = Simple(w[1]);
                if (mode is not ("off" or "shadow" or "reflect" or "reflection"))
                    throw Problem($"Unknown floor mode \"{w[1]}\". Use: off, shadow, or reflect.");
                Remember();
                var rFl = EnsureRender();
                rFl.FloorShadow = mode != "off";
                rFl.FloorReflection = mode is "reflect" or "reflection";
                Say($"Floor effect set to {mode}.");
                break;

            case "ssaa":
                handled = true;
                if (w.Length != 2) throw Problem("Write it like this: ssaa on|off");
                bool ssaa = ParseOnOff(w[1], "ssaa on|off");
                Remember();
                EnsureRender().Ssaa = ssaa;
                Say($"2x SSAA {(ssaa ? "on" : "off")}.");
                break;

            case "bilinear":
                handled = true;
                if (w.Length != 2) throw Problem("Write it like this: bilinear on|off");
                bool bil = ParseOnOff(w[1], "bilinear on|off");
                Remember();
                EnsureRender().Bilinear = bil;
                Say($"Bilinear texture filtering {(bil ? "on" : "off")}.");
                break;

            case "bloom":
                handled = true;
                if (w.Length != 2) throw Problem("Write it like this: bloom <0..1>");
                float bloom = Number(w[1]);
                if (bloom < 0f || bloom > 1f) throw Problem("Bloom goes from 0 to 1.");
                Remember();
                EnsureRender().Bloom = bloom;
                Say($"Bloom set to {bloom.ToString("0.##", CultureInfo.InvariantCulture)}.");
                break;

            case "bg":
                handled = true;
                if (w.Length is < 2 or > 3) throw Problem("Write it like this: bg default | bg #topHex [#botHex]");
                if (Same(w[1], "default"))
                {
                    if (w.Length != 2) throw Problem("Write it like this: bg default");
                    Remember();
                    var rBg = EnsureRender();
                    rBg.BackgroundTop = null;
                    rBg.BackgroundBottom = null;
                    Say("Background reset to default.");
                    break;
                }
                int topHex = ParseHexColor(w[1], "background colour");
                int botHex = w.Length == 3 ? ParseHexColor(w[2], "background bottom colour") : topHex;
                Remember();
                var rBgc = EnsureRender();
                rBgc.BackgroundTop = topHex;
                rBgc.BackgroundBottom = botHex;
                Say($"Background set to #{topHex:X6} -> #{botHex:X6}.");
                break;

            case "render":
                handled = true;
                RunCustomRender(w);
                break;
        }
    }

    static bool ParseOnOff(string raw, string usage) => Simple(raw) switch
    {
        "on" or "true" or "1" => true,
        "off" or "false" or "0" => false,
        _ => throw Problem("Write it like this: " + usage)
    };

    static int ParseHexColor(string raw, string label)
    {
        string hex = raw.StartsWith('#') ? raw[1..] : raw;
        if (hex.Length != 6 || !hex.All(Uri.IsHexDigit))
            throw Problem($"Write {label} as six hex digits, such as #1A1520.");
        return Convert.ToInt32(hex, 16);
    }

    void RunCustomRender(string[] w)
    {
        if (w.Length < 3) throw Problem("Write it like this: render <view|sheet|bust|back34|feet> <file.png> [w h]");
        string viewRaw = Simple(w[1]);
        int outW = 900, outH = 1200, pw = 0, ph = 0;
        bool hasDims = w.Length >= 5
            && int.TryParse(w[^2], NumberStyles.Integer, CultureInfo.InvariantCulture, out pw)
            && int.TryParse(w[^1], NumberStyles.Integer, CultureInfo.InvariantCulture, out ph)
            && pw > 0 && ph > 0;
        string file;
        if (hasDims)
        {
            outW = Math.Clamp(pw, 64, 4096);
            outH = Math.Clamp(ph, 64, 4096);
            file = string.Join(' ', w.Skip(2).SkipLast(2));
        }
        else
        {
            file = string.Join(' ', w.Skip(2));
        }
        if (string.IsNullOrWhiteSpace(file))
            throw Problem("Write it like this: render <view|sheet|bust|back34|feet> <file.png> [w h]");

        Rig.Update(Scene);
        string dest = PathOf(file);
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);

        if (viewRaw == "sheet")
        {
            int panelH = hasDims ? Math.Clamp(outH / 2, 200, 2000) : 720;
            var (pixels, sw, sh) = Sheet.Turnaround(Scene, Rig, panelH);
            Scene.Write(dest, Png.Write(pixels, sw, sh));
            Say($"Rendered turnaround sheet ({sw}x{sh}) to {file}");
            return;
        }

        if (viewRaw is "bust" or "back34" or "feet")
        {
            var pixels = RenderSpecialView(Scene, Rig, viewRaw, outW, outH);
            Scene.Write(dest, Png.Write(pixels, outW, outH));
            Say($"Rendered {viewRaw} ({outW}x{outH}) to {file}");
            return;
        }

        string mapped = viewRaw == "3q" ? "threequarter" : viewRaw;
        var stdEntry = Sheet.Views.FirstOrDefault(v => Same(v.Name, mapped));
        if (stdEntry.Name == null)
            throw Problem($"Unknown render view \"{w[1]}\". Use: sheet, bust, back34, feet, or {string.Join(", ", Sheet.Views.Select(v => v.Name))}.");

        bool showFloorSpace = Scene.Render?.FloorReflection == true
            && stdEntry.Name is "front" or "left" or "back" or "right" or "threequarter";
        var rgb = showFloorSpace
            ? RenderFullBodyWithFloor(Scene, Rig, stdEntry.Spin, stdEntry.Tilt, outW, outH)
            : Sheet.Picture(Scene, Rig, stdEntry.Name, outW, outH);
        Scene.Write(dest, Png.Write(rgb, outW, outH));
        Say($"Rendered {stdEntry.Name} ({outW}x{outH}) to {file}");
    }

    static int[] RenderFullBodyWithFloor(Scene scene, Rig rig, float spin, float tilt, int w, int h)
    {
        var pts = rig.Parts.SelectMany(p => p.World).Concat(rig.Posed.Values.SelectMany(v => v)).ToArray();
        if (pts.Length == 0) throw Problem("There is nothing to show yet. Start a character or add a mesh first.");
        V low = pts.Aggregate(V.Min), high = pts.Aggregate(V.Max);
        float height = MathF.Max(0.1f, high.Y - low.Y);

        var cam = Painter.Camera(spin, tilt);
        V middle = (low + high) * 0.5f;
        V cLow = new(float.MaxValue), cHigh = new(float.MinValue);
        foreach (var p in pts)
        {
            var vp = V.TransformNormal(p - middle, cam);
            cLow = V.Min(cLow, vp); cHigh = V.Max(cHigh, vp);
        }
        // Leave clean vertical room under y = 0 so glossy floor reflection frames like a showcase turntable.
        float fitted = Math.Min((w - 36) / Math.Max(0.001f, cHigh.X - cLow.X), (h - 36) / Math.Max(0.001f, (cHigh.Y - cLow.Y) * 1.15f));
        V shift = V.TransformNormal(new V((cLow.X + cHigh.X) * 0.5f, (cLow.Y + cHigh.Y) * 0.5f - height * 0.06f, 0), M.Transpose(cam));

        var canvas = new Painter
        {
            Spin = spin,
            Tilt = tilt,
            Grid = false,
            Zoom = fitted / Painter.UnitFor(w, h, 1),
            Center = middle + shift
        };
        canvas.Draw(scene, rig, w, h);
        return canvas.Rgb;
    }

    // Specialized showcase framing views: bust close-up, rear three-quarter, and feet/floor reflection.
    public static int[] RenderSpecialView(Scene scene, Rig rig, string view, int w, int h)
    {
        var pts = rig.Parts.SelectMany(p => p.World).Concat(rig.Posed.Values.SelectMany(v => v)).ToArray();
        if (pts.Length == 0) throw Problem("There is nothing to show yet. Start a character or add a mesh first.");

        V low = pts.Aggregate(V.Min), high = pts.Aggregate(V.Max);
        float height = MathF.Max(0.1f, high.Y - low.Y);
        float midX = (low.X + high.X) * 0.5f;
        float midZ = (low.Z + high.Z) * 0.5f;

        float spin, tilt;
        V[] focusPts;
        float padScale = 1.0f;
        V extraShift = default;

        switch (view)
        {
            case "bust":
                spin = -0.32f;
                tilt = 0.06f;
                float bustFloor = rig.World.TryGetValue("chest", out var ch)
                    ? ch.Translation.Y - height * 0.08f
                    : low.Y + height * 0.56f;
                focusPts = pts.Where(p => p.Y >= bustFloor).ToArray();
                if (focusPts.Length < 4) focusPts = [new(midX - 0.25f, bustFloor, midZ), new(midX + 0.25f, high.Y, midZ)];
                break;

            case "back34":
                spin = MathF.PI - 0.55f;
                tilt = 0.13f;
                focusPts = pts;
                if (scene.Render?.FloorReflection == true)
                {
                    padScale = 0.87f;
                    extraShift = new(0, -height * 0.06f, 0);
                }
                break;

            case "feet":
                spin = -0.36f;
                tilt = 0.12f;
                float kneeTop = low.Y + height * 0.42f;
                focusPts = pts.Where(p => p.Y <= kneeTop).ToArray();
                if (focusPts.Length < 4) focusPts = [new(midX - 0.25f, low.Y, midZ), new(midX + 0.25f, kneeTop, midZ)];
                // Give breathing room below y=0 so glossy floor reflection and shoes frame cleanly.
                padScale = 0.84f;
                extraShift = new(0, -height * 0.07f, 0);
                break;

            default:
                throw Problem($"Unknown special view \"{view}\".");
        }

        var cam = Painter.Camera(spin, tilt);
        V middle = (focusPts.Aggregate(V.Min) + focusPts.Aggregate(V.Max)) * 0.5f;
        V cLow = new(float.MaxValue), cHigh = new(float.MinValue);
        foreach (var p in focusPts)
        {
            var vp = V.TransformNormal(p - middle, cam);
            cLow = V.Min(cLow, vp); cHigh = V.Max(cHigh, vp);
        }
        float fitted = Math.Min((w - 36) / Math.Max(0.001f, cHigh.X - cLow.X), (h - 36) / Math.Max(0.001f, cHigh.Y - cLow.Y)) * padScale;
        V shift = V.TransformNormal(new V((cLow.X + cHigh.X) * 0.5f, (cLow.Y + cHigh.Y) * 0.5f, 0), M.Transpose(cam));

        var canvas = new Painter
        {
            Spin = spin,
            Tilt = tilt,
            Grid = false,
            Zoom = fitted / Painter.UnitFor(w, h, 1),
            Center = middle + shift + extraShift
        };
        canvas.Draw(scene, rig, w, h);
        return canvas.Rgb;
    }
}
