using System.Globalization;

namespace Studio;

// Headless CLI render commands hooked into Session via partial method RunRenderCommand.
// Supports: look, camera, lens, light, light-angle, self-shadow, outline, floor, cast-shadow,
// reflection-blur, ao, sss, bounce, env, ssaa, bilinear, bloom, halation, dof, bokeh-bg,
// tonemap, exposure, vignette, grain, aberration, halftone, grade, silhouette, bg, and render.
public sealed partial class Session
{
    RenderSettings EnsureRender() => Scene.Render ??= new RenderSettings();

    public static float FocalLengthToVerticalFov(float focalMm)
    {
        float mm = Math.Clamp(focalMm, 12f, 220f);
        // 35mm full-frame vertical sensor height = 24mm.
        return 2f * MathF.Atan(24f / (2f * mm)) * (180f / MathF.PI);
    }

    partial void RunRenderCommand(string[] w, string rest, ref bool handled)
    {
        string cmd = w[0].ToLowerInvariant();
        switch (cmd)
        {
            case "hair-sheen":
                handled = true;
                SetUnitScalar("Hair sheen", w, "hair-sheen 0.75", (r, v) => r.HairSheen = v);
                return;
            case "study":
                handled = true;
                int side = 384;
                if (w.Length is < 3 or > 4 || (w.Length == 4 && !int.TryParse(w[3], out side)) ||
                    !w[2].EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                    throw Problem("Use study profile|clay|mesh|styled|light file.png [128-768]");
                var study = ModelStudy.Render(Scene, Rig, w[1].ToLowerInvariant(), side);
                Scene.Write(OutputPath(w[2]), Png.Write(study.Pixels, study.Width, study.Height));
                Say($"Saved {w[1]} study to {w[2]}.");
                return;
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
                    if (f < 6f || f > 95f) throw Problem("Camera FOV goes from 6 to 95 degrees.");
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

            case "lens":
                handled = true;
                if (w.Length != 2) throw Problem("Write it like this: lens 24mm | lens 50mm | lens 85mm | lens 200mm");
                string rawMm = w[1].Trim();
                if (rawMm.EndsWith("mm", StringComparison.OrdinalIgnoreCase)) rawMm = rawMm[..^2];
                float mm = Number(rawMm);
                if (mm < 14f || mm > 220f) throw Problem("Lens focal length goes from 14mm to 220mm.");
                float lensFov = FocalLengthToVerticalFov(mm);
                Remember();
                var rLens = EnsureRender();
                rLens.Camera = CameraMode.Perspective;
                rLens.Fov = lensFov;
                Say($"Lens set to {mm.ToString("0.#", CultureInfo.InvariantCulture)}mm (Perspective FOV {lensFov.ToString("0.#", CultureInfo.InvariantCulture)}°).");
                break;

            case "light":
                handled = true;
                if (w.Length != 2) throw Problem("Write it like this: light studio|front|rim|dramatic|soft|goldenhour|bluehour|chiaroscuro|overcast");
                var preset = Simple(w[1]) switch
                {
                    "studio" => LightPreset.Studio,
                    "front" => LightPreset.Front,
                    "rim" => LightPreset.Rim,
                    "dramatic" => LightPreset.Dramatic,
                    "soft" => LightPreset.Soft,
                    "goldenhour" or "golden" => LightPreset.GoldenHour,
                    "bluehour" or "blue" => LightPreset.BlueHour,
                    "chiaroscuro" => LightPreset.Chiaroscuro,
                    "overcast" => LightPreset.Overcast,
                    _ => throw Problem($"Unknown light preset \"{w[1]}\". Use: studio, front, rim, dramatic, soft, goldenhour, bluehour, chiaroscuro, or overcast.")
                };
                Remember();
                EnsureRender().Light = preset;
                Say($"Lighting preset set to {preset}.");
                break;

            case "light-angle":
            case "lightangle":
                handled = true;
                if (w.Length != 2) throw Problem("Write it like this: light-angle <degrees>");
                float deg = Number(w[1]);
                if (deg < -360f || deg > 360f) throw Problem("Light angle goes from -360 to 360 degrees.");
                Remember();
                EnsureRender().LightAzimuth = deg;
                Say($"Light azimuth set to {deg.ToString("0.#", CultureInfo.InvariantCulture)}°.");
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

            case "cast-shadow":
            case "castshadow":
                handled = true;
                if (w.Length != 2) throw Problem("Write it like this: cast-shadow on|off");
                bool cs = ParseOnOff(w[1], "cast-shadow on|off");
                Remember();
                EnsureRender().CastShadow = cs;
                Say($"Directional cast shadow {(cs ? "on" : "off")}.");
                break;

            case "self-shadow":
            case "selfshadow":
                handled = true;
                if (w.Length != 2) throw Problem("Write it like this: self-shadow <0..1|on|off>");
                float selfSh = Simple(w[1]) switch
                {
                    "on" or "true" => 0.85f,
                    "off" or "false" => 0f,
                    _ => Number(w[1])
                };
                if (selfSh < 0f || selfSh > 1f) throw Problem("Self-shadow strength goes from 0 to 1.");
                Remember();
                EnsureRender().SelfShadow = selfSh;
                Say(selfSh > 0f
                    ? $"Self-shadowing set to {selfSh.ToString("0.##", CultureInfo.InvariantCulture)}."
                    : "Self-shadowing off.");
                break;

            case "reflection-blur":
            case "reflectionblur":
                handled = true;
                if (w.Length != 2) throw Problem("Write it like this: reflection-blur on|off");
                bool rb = ParseOnOff(w[1], "reflection-blur on|off");
                Remember();
                EnsureRender().ReflectionBlur = rb;
                Say($"Contact-hardening reflection blur {(rb ? "on" : "off")}.");
                break;

            case "ao":
            case "ssao":
                handled = true;
                SetUnitScalar("SSAO", w, "ao <0..1>", (r, v) => r.Ao = v);
                break;

            case "sss":
                handled = true;
                SetUnitScalar("Subsurface scattering", w, "sss <0..1>", (r, v) => r.Sss = v);
                break;

            case "bounce":
                handled = true;
                SetUnitScalar("Bounce lighting", w, "bounce <0..1>", (r, v) => r.BounceStrength = v);
                break;

            case "env":
            case "environment":
                handled = true;
                SetUnitScalar("Environment reflection", w, "env <0..1>", (r, v) => r.EnvironmentIntensity = v);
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
                SetUnitScalar("Bloom", w, "bloom <0..1>", (r, v) => r.Bloom = v);
                break;

            case "halation":
                handled = true;
                SetUnitScalar("Halation", w, "halation <0..1>", (r, v) => r.Halation = v);
                break;

            case "dof":
                handled = true;
                SetUnitScalar("Depth of field", w, "dof <0..1>", (r, v) => r.Dof = v);
                break;

            case "bokeh-bg":
            case "bokehbg":
                handled = true;
                if (w.Length != 2) throw Problem("Write it like this: bokeh-bg on|off");
                bool bk = ParseOnOff(w[1], "bokeh-bg on|off");
                Remember();
                EnsureRender().BokehBackground = bk;
                Say($"Bokeh background {(bk ? "on" : "off")}.");
                break;

            case "vignette":
                handled = true;
                SetUnitScalar("Vignette", w, "vignette <0..1>", (r, v) => r.Vignette = v);
                break;

            case "grain":
                handled = true;
                SetUnitScalar("Film grain", w, "grain <0..1>", (r, v) => r.Grain = v);
                break;

            case "aberration":
            case "chromatic":
                handled = true;
                SetUnitScalar("Chromatic aberration", w, "aberration <0..1>", (r, v) => r.ChromaticAberration = v);
                break;

            case "halftone":
                handled = true;
                SetUnitScalar("Cel halftone", w, "halftone <0..1>", (r, v) => r.Halftone = v);
                break;

            case "tonemap":
            case "tone-map":
                handled = true;
                if (w.Length != 2) throw Problem("Write it like this: tonemap none|aces|agx");
                var toneMap = Simple(w[1]) switch
                {
                    "none" or "off" => ToneMapMode.None,
                    "aces" => ToneMapMode.Aces,
                    "agx" => ToneMapMode.AgX,
                    _ => throw Problem($"Unknown tone map \"{w[1]}\". Use: none, aces, or agx.")
                };
                Remember();
                EnsureRender().ToneMap = toneMap;
                Say($"Tone mapping set to {toneMap}.");
                break;

            case "exposure":
                handled = true;
                if (w.Length != 2) throw Problem("Write it like this: exposure <-4..4>");
                float ev = Number(w[1]);
                if (ev < -4f || ev > 4f) throw Problem("Exposure goes from -4 to 4 EV.");
                Remember();
                EnsureRender().ExposureEv = ev;
                Say($"Exposure set to {ev.ToString("+0.##;-0.##;0", CultureInfo.InvariantCulture)} EV.");
                break;

            case "grade":
                handled = true;
                if (w.Length != 2) throw Problem("Write it like this: grade neutral|portra|nordic|tealorange|bleach");
                var grade = Simple(w[1]) switch
                {
                    "neutral" or "none" or "off" => ColorGrade.Neutral,
                    "portra" => ColorGrade.Portra,
                    "nordic" => ColorGrade.Nordic,
                    "tealorange" or "teal" => ColorGrade.TealOrange,
                    "bleach" => ColorGrade.Bleach,
                    _ => throw Problem($"Unknown color grade \"{w[1]}\". Use: neutral, portra, nordic, tealorange, or bleach.")
                };
                Remember();
                EnsureRender().Grade = grade;
                Say($"Color grade set to {grade}.");
                break;

            case "silhouette":
                handled = true;
                if (w.Length != 2) throw Problem("Write it like this: silhouette on|off");
                bool sil = ParseOnOff(w[1], "silhouette on|off");
                Remember();
                EnsureRender().Silhouette = sil;
                Say($"Silhouette readability audit {(sil ? "on" : "off")}.");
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

    void SetUnitScalar(string label, string[] w, string usage, Action<RenderSettings, float> apply)
    {
        if (w.Length != 2) throw Problem("Write it like this: " + usage);
        float val = Number(w[1]);
        if (val < 0f || val > 1f) throw Problem($"{label} goes from 0 to 1.");
        Remember();
        apply(EnsureRender(), val);
        Say($"{label} set to {val.ToString("0.##", CultureInfo.InvariantCulture)}.");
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
        if (w.Length < 3) throw Problem("Write it like this: render <view|sheet|overview|bust|back34|feet|lowangle|silhouette> <file.png> [w h]");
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
            throw Problem("Write it like this: render <view|sheet|overview|bust|back34|feet|lowangle|silhouette> <file.png> [w h]");

        Rig.Update(Scene);
        string dest = OutputPath(file);
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        // The partner, when there is one, is in every picture.
        var (scene, rig) = OnStage();

        if (viewRaw == "sheet")
        {
            int panelH = hasDims ? Math.Clamp(outH / 2, 200, 2000) : 720;
            var (pixels, sw, sh) = Sheet.Turnaround(scene, rig, panelH);
            Scene.Write(dest, Png.Write(pixels, sw, sh));
            Say($"Rendered turnaround sheet ({sw}x{sh}) to {file}");
            return;
        }

        if (viewRaw == "overview")
        {
            var points = rig.Parts.SelectMany(p => p.World).Concat(rig.Posed.Values.SelectMany(v => v));
            var (center, zoom) = SceneOverview.Frame(points, scene.Render, outW, outH);
            var canvas = new Painter { Spin = SceneOverview.Spin, Tilt = SceneOverview.Tilt, Grid = false, Center = center, Zoom = zoom };
            canvas.Draw(scene, rig, outW, outH);
            Scene.Write(dest, Png.Write(canvas.Rgb, outW, outH));
            Say($"Rendered overview ({outW}x{outH}) to {file}");
            return;
        }

        if (viewRaw == "silhouette")
        {
            var prevRender = Scene.Render;
            bool prevSil = prevRender?.Silhouette ?? false;
            var rs = Scene.Render ??= new RenderSettings();
            rs.Silhouette = true;
            scene.Render = rs;
            try
            {
                var pixels = Sheet.Picture(scene, rig, "threequarter", outW, outH);
                Scene.Write(dest, Png.Write(pixels, outW, outH));
            }
            finally
            {
                if (prevRender == null) Scene.Render = null;
                else prevRender.Silhouette = prevSil;
            }
            Say($"Rendered silhouette audit ({outW}x{outH}) to {file}");
            return;
        }

        if (viewRaw is "bust" or "back34" or "feet" or "lowangle")
        {
            var pixels = viewRaw == "bust"
                // The close-up stays on the current character, whoever else is in it.
                ? RenderSpecialView(Scene, Rig, viewRaw, outW, outH, (scene, rig))
                : RenderSpecialView(scene, rig, viewRaw, outW, outH);
            Scene.Write(dest, Png.Write(pixels, outW, outH));
            Say($"Rendered {viewRaw} ({outW}x{outH}) to {file}");
            return;
        }

        string mapped = viewRaw == "3q" ? "threequarter" : viewRaw;
        var stdEntry = Sheet.Views.FirstOrDefault(v => Same(v.Name, mapped));
        if (stdEntry.Name == null)
            throw Problem($"Unknown render view \"{w[1]}\". Use: sheet, overview, bust, back34, feet, lowangle, silhouette, or {string.Join(", ", Sheet.Views.Select(v => v.Name))}.");

        bool showFloorSpace = (Scene.Render?.FloorReflection == true || Scene.Render?.CastShadow == true)
            && stdEntry.Name is "front" or "left" or "back" or "right" or "threequarter";
        var rgb = showFloorSpace
            ? RenderFullBodyWithFloor(scene, rig, stdEntry.Spin, stdEntry.Tilt, outW, outH)
            : Sheet.Picture(scene, rig, stdEntry.Name, outW, outH);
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

    // Specialized showcase framing views: bust close-up, rear three-quarter, feet/floor reflection, and low-angle hero.
    // "drawn" is what the picture shows when that is more than the character it is framed on.
    public static int[] RenderSpecialView(Scene scene, Rig rig, string view, int w, int h, (Scene Scene, Rig Rig)? drawn = null)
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
                if (scene.Render?.FloorReflection == true || scene.Render?.CastShadow == true)
                {
                    padScale = 0.87f;
                    extraShift = new(0, -height * 0.06f, 0);
                }
                break;

            case "lowangle":
                spin = -0.42f;
                tilt = -0.20f;
                focusPts = pts;
                padScale = 0.90f;
                extraShift = new(0, -height * 0.03f, 0);
                break;

            case "feet":
                spin = -0.36f;
                tilt = 0.12f;
                float kneeTop = low.Y + height * 0.42f;
                focusPts = pts.Where(p => p.Y <= kneeTop).ToArray();
                if (focusPts.Length < 4) focusPts = [new(midX - 0.25f, low.Y, midZ), new(midX + 0.25f, kneeTop, midZ)];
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
        canvas.Draw(drawn?.Scene ?? scene, drawn?.Rig ?? rig, w, h);
        return canvas.Rgb;
    }
}
