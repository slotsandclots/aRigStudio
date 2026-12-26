using System.Numerics;

namespace Studio;

/// <summary>
/// How the male head blinks, talks and shows a mood. Each face shape is a short list of settings (how far the jaw
/// drops, where the corners of the mouth go, how the lids meet). One rule turns settings into movement for the skin
/// and for every line drawn on it, so lashes stay on their lids and the lips' outline stays on the lips.
/// </summary>
static partial class MaleHead
{
    /// <summary>What a face does, all in units of the head's height. Everything is 0 at rest.</summary>
    sealed record Pose
    {
        // The mouth: jaw in radians, width as a share of its own, corners up and out, each lip's own lift, lips pushed forward.
        public float Jaw, Wide, Corner, Upper, Lower, Forward, Square, Cheeks, NoTeeth;
        // Moves only face tracking asks for: the jaw alone, the mouth sliding, lips rolled in, puffed cheeks, a wrinkled nose, the tongue.
        public float Sealed, JawSide, JawOut, Side, RollUpper, RollLower, Puff, CheekUp, Sneer, Tongue, Clench;
        // The eyes: how far the lids close on each side, where they meet (0 on the lower lid, 1 on the upper), and moods.
        public float CloseLeft, CloseRight, MeetAt = .10f, InnerLid, OuterLid, Widen, Squint, Pinpoint, HideIris, HideLight;
        // The brows: their inner and outer ends, the middle, and how far they draw together.
        public float BrowInner, BrowOuter, BrowArch, BrowIn;
    }

    static readonly Dictionary<string, Pose> Brow = new()
    {
        ["Angry"] = new() { BrowInner = -.026f, BrowOuter = .016f, BrowIn = .014f, BrowArch = -.004f },
        ["Fun"] = new() { BrowInner = .010f, BrowOuter = .008f, BrowArch = .006f },
        ["Joy"] = new() { BrowInner = .014f, BrowOuter = .008f, BrowArch = .012f },
        ["Sorrow"] = new() { BrowInner = .030f, BrowOuter = -.016f, BrowIn = .010f, BrowArch = -.006f },
        ["Surprised"] = new() { BrowInner = .042f, BrowOuter = .028f, BrowArch = .010f }
    };
    static readonly Dictionary<string, Pose> Eyes = new()
    {
        ["Natural"] = new() { CloseLeft = .16f, CloseRight = .16f },
        ["Angry"] = new() { InnerLid = .34f, Squint = .22f, Pinpoint = .05f },
        ["Fun"] = new() { CloseLeft = .12f, CloseRight = .12f, Squint = .42f },
        ["Joy"] = new() { CloseLeft = 1, CloseRight = 1, MeetAt = .92f },
        ["Sorrow"] = new() { OuterLid = .34f, InnerLid = .06f, Squint = .10f },
        ["Surprised"] = new() { Widen = 1, Pinpoint = .14f },
        ["Spread"] = new() { Widen = .5f }
    };
    static readonly Dictionary<string, Pose> Mouths = new()
    {
        ["Up"] = new() { Corner = .016f, Wide = .12f, Cheeks = .5f },
        ["Down"] = new() { Corner = -.015f, Wide = -.04f, Lower = .003f },
        ["Angry"] = new() { Clench = 1.5f, NoTeeth = .25f, Corner = -.017f, Wide = .22f, Jaw = .050f, Upper = .008f, Lower = -.006f, Square = 1 },
        ["Neutral"] = new() { Wide = -.08f, Forward = -.003f },
        ["Fun"] = new() { Corner = .020f, Wide = .24f, Cheeks = .7f },
        ["Joy"] = new() { Corner = .020f, Wide = .40f, Jaw = .190f, Upper = .012f, Square = .8f, Cheeks = 1 },
        ["Sorrow"] = new() { Corner = -.021f, Wide = -.02f, Jaw = .020f, Upper = .001f, NoTeeth = 1 },
        ["Surprised"] = new() { Wide = -.30f, Jaw = .130f, Upper = .010f, Forward = .003f, NoTeeth = 1 },
        ["A"] = new() { Jaw = .190f, Upper = .005f, Wide = .02f },
        ["I"] = new() { Jaw = .050f, Wide = .24f, Upper = .006f, Lower = -.005f, Corner = .003f, Square = 1, Clench = 1 },
        ["U"] = new() { Jaw = .045f, Wide = -.52f, Forward = .014f, Upper = .009f, NoTeeth = 1 },
        ["E"] = new() { Jaw = .100f, Wide = .16f, Upper = .005f, Square = .7f },
        ["O"] = new() { Jaw = .150f, Wide = -.36f, Forward = .010f, Upper = .014f, NoTeeth = 1 }
    };

    /// <summary>The settings behind a face shape's name, or nothing for a shape these heads have no use for.</summary>
    static Pose? Setting(string name)
    {
        string n = name.ToUpperInvariant();
        if (n is "EYE_CLOSE") return new() { CloseLeft = 1, CloseRight = 1 };
        if (n is "EYE_CLOSE_L" or "EYE_CLOSE_R") return new() { CloseLeft = n[^1] == 'L' ? 1 : 0, CloseRight = n[^1] == 'R' ? 1 : 0 };
        if (n is "EYE_JOY_L" or "EYE_JOY_R") return Eyes["Joy"] with { CloseLeft = n[^1] == 'L' ? 1 : 0, CloseRight = n[^1] == 'R' ? 1 : 0 };
        if (n is "EYE_IRIS_HIDE") return new() { HideIris = 1 };
        if (n is "EYE_HIGHLIGHT_HIDE") return new() { HideLight = 1 };
        Pose? In(Dictionary<string, Pose> all, string prefix) => n.StartsWith(prefix) ? all.FirstOrDefault(p => p.Key.Equals(n[prefix.Length..], StringComparison.OrdinalIgnoreCase)).Value : null;
        if (In(Brow, "BRW_") is { } brow) return brow;
        if (In(Eyes, "EYE_") is { } eyes) return eyes;
        return In(Mouths, "MTH_");
    }

    /// <summary>How each point moves for every face shape the skeleton knows, in the character's own size.</summary>
    static Vector3[][] Shapes(string[] names, IReadOnlyList<Vector3> rest, Func<Pose, IReadOnlyList<Vector3>>? moved, float tall)
    {
        // Measured from what the same rule gives at rest, so a neutral face is exactly the modelled one.
        var made = new Vector3[names.Length][]; var still = moved?.Invoke(new Pose());
        Vector3[] By(string name)
        {
            var by = new Vector3[rest.Count];
            if (moved == null || still == null || Setting(name) is not { } pose) return by;
            var at = moved(pose);
            for (int i = 0; i < by.Length; i++) { Vector3 d = (at[i] - still[i]) * tall; by[i] = d.LengthSquared() > 1e-13f ? d : Vector3.Zero; }
            return by;
        }
        Parallel.For(0, names.Length, k => { if (!names[k].StartsWith("ALL_", StringComparison.OrdinalIgnoreCase)) made[k] = By(names[k]); });
        for (int k = 0; k < names.Length; k++)
        {
            if (made[k] != null) continue;
            // A whole-face mood is its brows, eyes and mouth together, which lets speech take over the mouth alone.
            var sum = new Vector3[rest.Count];
            foreach (string part in new[] { "BRW_", "EYE_", "MTH_" })
            {
                int m = Array.FindIndex(names, n => n.Equals(part + names[k][4..], StringComparison.OrdinalIgnoreCase));
                if (m >= 0 && !names[k].EndsWith("Neutral")) for (int i = 0; i < sum.Length; i++) sum[i] += made[m][i];
            }
            made[k] = sum;
        }
        return made;
    }

    /// <summary>
    /// The 52 face tracking shapes. The shared ones are cut out of the base face's own shapes and measured from its size,
    /// which a whole new head does not have, so these heads make theirs by the same rule as everything else they do.
    /// </summary>
    static (string[] Names, Dictionary<Surface, Vector3[][]> Shapes) Tracking(List<(Surface Part, IReadOnlyList<Vector3> Still, Func<Pose, IReadOnlyList<Vector3>> Moved)> parts, float tall)
    {
        // Each is what one pose adds over another, on one side of the face or both.
        var all = new List<(string Name, Pose To, Pose From, int Side, float Amount)>();
        var still = new Pose();
        void Add(string name, Pose to, int side = 0, float amount = 1) => all.Add((name, to, still, side, amount));
        var open = Mouths["A"] with { Upper = 0, Wide = 0 };
        Add("BrowInnerUp", new() { BrowInner = .032f, BrowIn = .006f });
        Add("CheekPuff", new() { Puff = 1 });
        Add("JawOpen", open); Add("JawForward", new() { JawOut = .014f, Sealed = 1 });
        Add("JawLeft", new() { JawSide = .020f, Sealed = 1 }); Add("JawRight", new() { JawSide = -.020f, Sealed = 1 });
        Add("MouthFunnel", Mouths["O"] with { Jaw = .070f }); Add("MouthPucker", new() { Wide = -.50f, Forward = .015f });
        Add("MouthLeft", new() { Side = .022f }); Add("MouthRight", new() { Side = -.022f });
        Add("MouthRollUpper", new() { RollUpper = 1, Upper = -.0010f }); Add("MouthRollLower", new() { RollLower = 1, Lower = .0010f });
        Add("MouthShrugUpper", new() { Upper = .003f, Lower = .003f }); Add("MouthShrugLower", new() { Upper = .004f, Lower = .004f, Forward = .003f });
        // Sent together with JawOpen: the lips meet again while the chin stays down.
        all.Add(("MouthClose", open with { Sealed = 1 }, open, 0, 1));
        Add("TongueOut", new() { Jaw = .110f, Tongue = 1 });
        foreach (var (side, end) in new[] { (1, "Left"), (-1, "Right") })
        {
            Pose Lids(float close) => new() { CloseLeft = side > 0 ? close : 0, CloseRight = side < 0 ? close : 0 };
            Add("BrowDown" + end, Brow["Angry"] with { BrowOuter = -.006f }, side); Add("BrowOuterUp" + end, new() { BrowOuter = .030f, BrowArch = .008f }, side);
            Add("EyeBlink" + end, Lids(1)); Add("EyeSquint" + end, new() { Squint = .9f }, side); Add("EyeWide" + end, new() { Widen = 1 }, side);
            Add("CheekSquint" + end, new() { CheekUp = 1 }, side); Add("NoseSneer" + end, new() { Sneer = 1 }, side);
            Add("MouthSmile" + end, Mouths["Fun"], side); Add("MouthFrown" + end, Mouths["Down"], side); Add("MouthDimple" + end, new() { Wide = .12f, Corner = .004f }, side);
            Add("MouthUpperUp" + end, new() { Upper = .012f }, side); Add("MouthLowerDown" + end, new() { Lower = -.012f }, side);
            Add("MouthPress" + end, new() { RollUpper = .5f, RollLower = .5f, Wide = .03f }, side); Add("MouthStretch" + end, new() { Wide = .22f, Corner = -.005f }, side);
        }
        var resting = parts.Select(p => p.Moved(still)).ToArray();
        var shapes = parts.ToDictionary(p => p.Part, _ => new Vector3[all.Count][]);
        Parallel.For(0, all.Count, k =>
        {
            var (_, to, from, side, amount) = all[k];
            for (int n = 0; n < parts.Count; n++)
            {
                var (part, rest, moved) = parts[n]; var (a, b) = (moved(to), ReferenceEquals(from, still) ? resting[n] : moved(from)); var by = new Vector3[rest.Count];
                for (int i = 0; i < by.Length; i++)
                {
                    // Left and right cross-fade over the middle and add up to the whole.
                    Vector3 d = (a[i] - b[i]) * (tall * amount * (side == 0 ? 1 : Smooth(-.030f, .030f, rest[i].X * side)));
                    by[i] = d.LengthSquared() > 1e-13f ? d : Vector3.Zero;
                }
                shapes[part][k] = by;
            }
        });
        return ([.. all.Select(a => a.Name)], shapes);
    }

    const int LipRound = 40;
    static readonly float[] LipRings = [0f, .006f, .014f, .024f, .036f];

    sealed partial class Form
    {
        /// <summary>The line where the lips meet.</summary>
        public float Seam(float x) { float u = Math.Clamp(MathF.Abs(x) / MouthHalf, 0, 1.3f); return MouthY + .0060f * u * u - .0015f * Bell(u / .25f); }

        /// <summary>A place on one of the rings round the mouth. The first ring is the edge of the lips, closed.</summary>
        public (float X, float Y) LipRing(int i, float grow)
        {
            float a = MathF.Tau * i / LipRound, x = MathF.Cos(a) * (MouthHalf + grow * .9f);
            return (x, Seam(x) + MathF.Sin(a) * grow * 1.1f);
        }

        /// <summary>How far each lid travels above a spot across the eye.</summary>
        public (float Up, float Down) Lids(float x, Pose pose)
        {
            float t = Math.Clamp((MathF.Abs(x) - Eye.X + EyeHalf) / (2 * EyeHalf), 0, 1), close = x > 0 ? pose.CloseLeft : pose.CloseRight;
            float up = Lid(t, true).Y, down = Lid(t, false).Y, open = up - down;
            float drop = Math.Clamp(close + (1 - close) * (pose.InnerLid * Smooth(.75f, .05f, t) + pose.OuterLid * Smooth(.25f, .95f, t)), 0, 1);
            float meet = float.Lerp(down, up, pose.MeetAt);
            float rise = pose.Widen * .16f * open;
            return (drop * (meet - up) + rise, Math.Clamp(close + (1 - close) * pose.Squint * .5f, 0, 1) * (meet - down) + (1 - close) * pose.Squint * .22f * open - rise * .35f);
        }

        /// <summary>How far shut the eye is at a spot across it, from 0 as it rests to 1.</summary>
        public float Shut(float x, Pose pose)
        {
            float t = Math.Clamp((MathF.Abs(x) - Eye.X + EyeHalf) / (2 * EyeHalf), .02f, .98f), open = Lid(t, true).Y - Lid(t, false).Y;
            var (up, down) = Lids(x < 0 ? -(Eye.X - EyeHalf + 2 * EyeHalf * t) : Eye.X - EyeHalf + 2 * EyeHalf * t, pose);
            return Math.Clamp((down - up) / open, 0, 1);
        }

        /// <summary>A closing lid passes in front of the eyeball, which stands out in the middle.</summary>
        public float Bulge(float x, Pose pose)
        {
            float t = Math.Clamp((MathF.Abs(x) - Eye.X + EyeHalf) / (2 * EyeHalf), 0, 1);
            return .014f * Shut(x, pose) * 4 * t * (1 - t);
        }

        /// <summary>Where a brow point goes: its ends and middle are set apart from each other.</summary>
        public Vector2 Brows(Vector2 q, Pose pose, float side)
        {
            float t = Math.Clamp((q.X - Eye.X + EyeHalf + .012f) / (2 * EyeHalf + .030f), 0, 1), close = side > 0 ? pose.CloseLeft : pose.CloseRight;
            float up = float.Lerp(pose.BrowInner, pose.BrowOuter, Smooth(.05f, .95f, t)) + pose.BrowArch * 4 * t * (1 - t);
            return q + new Vector2(-pose.BrowIn * (1 - t), up - .006f * close);
        }

        /// <summary>Where a point on or just above the skin goes. Lip is 1 on the upper lip's edge, -1 on the lower and 0 elsewhere.</summary>
        public Vector3 Move(Vector3 p, Pose pose, int lip = 0)
        {
            if (p.Z < -.10f || p.Y > .62f) return p;
            float a = MathF.Abs(p.X), front = Smooth(.04f, .16f, p.Z), dx = 0, dy = 0, dz = 0;

            // The lids carry the skin near them and let go of it before the brow and the cheekbone.
            float across = MathF.Max(0, MathF.Max(Eye.X - EyeHalf - a, a - Eye.X - EyeHalf)), beside = Smooth(.035f, 0, across) * front;
            if (beside > 0 && p.Y > Eye.Y - .12f)
            {
                float t = Math.Clamp((a - Eye.X + EyeHalf) / (2 * EyeHalf), 0, 1), up = Lid(t, true).Y, down = Lid(t, false).Y;
                var lids = Lids(p.X, pose);
                dz += Bulge(p.X, pose) * beside * Smooth(.032f, .004f, MathF.Max(p.Y - up, down - p.Y));
                if (p.Y > (up + down) / 2) dy += lids.Up * beside * Smooth(1.6f * (LidUp + LidDown), .012f, p.Y - up);
                else dy += lids.Down * beside * Smooth(.070f, .006f, down - p.Y);
            }

            // The mouth. Inside its width each lip has a height of its own; past the corners the cheek follows and fades.
            float u = p.X / MouthHalf, m = MathF.Min(MathF.Abs(u), 1), seam = Seam(p.X), above = p.Y - seam;
            bool top = lip != 0 ? lip > 0 : above >= 0;
            float past = Smooth(.085f, 0, a - MouthHalf), gap = MathF.Abs(lip != 0 ? 0 : above);
            float near = past * Smooth(.080f, .004f, gap) * front;
            float bow = MathF.Pow(MathF.Max(0, 1 - MathF.Pow(m, 2 + 2 * pose.Square)), .5f + .1f * pose.Square);
            if (near > 0)
            {
                dx += MathF.Sign(p.X) * MathF.Min(a, MouthHalf) * pose.Wide * near;
                dy += (pose.Corner * 1.15f * (MathF.Pow(m, 1.8f) - .30f) + (top ? pose.Upper : pose.Lower) * bow) * near;
                dx += pose.Side * near;
                dz += (pose.Forward - .012f * (top ? pose.RollUpper : pose.RollLower) * Smooth(.030f, 0, gap) * bow) * near;
            }
            // A smile lifts the cheeks.
            float cheek = Bell((a - .150f) / .055f) * Bell((p.Y - .285f) / .055f) * front * pose.Cheeks;
            dy += .009f * cheek; dz += .008f * cheek;
            if (pose.Puff != 0) { float full = pose.Puff * Bell((a - .165f) / .075f) * Bell((p.Y - .195f) / .080f) * front; dx += MathF.Sign(p.X) * .034f * full; dz += .040f * full; }
            if (pose.CheekUp != 0) { float up = pose.CheekUp * Bell((a - .155f) / .060f) * Bell((p.Y - .335f) / .045f) * front; dy += .010f * up; dz += .006f * up; }
            if (pose.Sneer != 0) dy += pose.Sneer * .012f * Bell((a - .040f) / .030f) * Bell((p.Y - .275f) / .035f) * front;

            Vector3 q = p;
            if (dx != 0 || dy != 0)
            {
                // Slide along the face, keeping whatever height the point had above it.
                float was = OnFace(p.X, p.Y).Z, now = OnFace(p.X + dx, p.Y + dy).Z;
                q = new(p.X + dx, p.Y + dy, p.Z + float.Lerp(0, Math.Clamp(now - was, -.05f, .05f), front) + dz);
            }
            else q.Z += dz;

            if (pose.Jaw != 0 || pose.JawSide != 0 || pose.JawOut != 0)
            {
                // The jaw turns about a point in front of the ear. The neck behind it stays.
                float below = Smooth(.035f, -.085f, above), inside = a < MouthHalf ? (1 - pose.Sealed) * bow * Smooth(.12f, .02f, gap) : 0;
                float hold = top ? below * (1 - inside) : below + (1 - below) * inside;
                hold *= Smooth(-.004f, .022f, NeckAt(p) - HeadAt(p));
                q = float.IsFinite(hold) && hold > 0 ? Vector3.Lerp(q, Hinged(q, pose.Jaw) + new Vector3(pose.JawSide, 0, pose.JawOut) * Smooth(-.02f, .22f, q.Z), hold) : q;
            }
            return q;
        }

        /// <summary>A point carried by the jaw alone.</summary>
        public Vector3 Hinged(Vector3 p, float angle)
        {
            const float y0 = .300f, z0 = -.020f; float s = MathF.Sin(angle), c = MathF.Cos(angle), y = p.Y - y0, z = p.Z - z0;
            return new(p.X, y0 + y * c - z * s, z0 + y * s + z * c);
        }
    }

    delegate void Liner(string name, int color, MaterialStyle style, int count, Func<float, (Vector2 Low, Vector2 High)> edges, float lift, bool both = true, Func<Vector2, Pose, float, Vector2>? carry = null, int lip = 0, Func<float, Pose, float, (Vector2 Low, Vector2 High)>? redrawn = null);

    /// <summary>The lips' outline, and behind them the inside of the mouth: its walls, both rows of teeth and the tongue.</summary>
    static void Mouth(Form form, MaterialStyle ink, Liner stroke, Maker make)
    {
        // At rest the two lines lie together and read as one. The upper is the darker, as it would be drawn.
        (Vector2, Vector2) Edge(float t, float down, float up)
        {
            float u = 2 * t - 1, x = u * form.MouthHalf, y = form.Seam(x), thick = 1.35f - 1.08f * MathF.Abs(u) + .25f * Bell((MathF.Abs(u) - .93f) / .06f);
            return (new(x, y - down * thick), new(x, y + up * thick));
        }
        stroke("face_mouth_line", 0x6E3A38, ink, 32, t => Edge(t, .0006f, .0044f), .0030f, false, null, 1);
        stroke("face_mouth_line_lower", 0x7E4640, ink, 32, t => Edge(t, .0022f, .0006f), .0028f, false, null, -1);

        // One picture holds the four colours. The tongue and lower teeth sit where the other faces keep theirs, which face tracking looks for.
        const int size = 64; var pixels = new int[size * size];
        for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
            pixels[y * size + x] = unchecked((int)0xFF000000) | (x >= size / 2 ? y < size / 2 ? 0xD9756F : 0x7A2C32 : 0xFBF6F3);
        Vector2 dark = new(.75f, .75f), tongue = new(.75f, .25f), low = new(.20f, .375f), high = new(.20f, .125f);
        var uv = new List<Vector2>(); var ids = new List<int>(); var normals = new List<Vector3>();
        const int across = 16, back = 5;
        // Everything is laid out by one rule for any pose, so the points always come in the same order.
        List<Vector3> Lay(Pose pose, bool first)
        {
            var points = new List<Vector3>();
            void Point(Vector3 p, Vector2 colour) { points.Add(p); if (first) { uv.Add(colour); normals.Add(Vector3.Normalize(new Vector3(0, .1f, 1))); } }
            void Net(int start, int wide, int rows, bool round)
            {
                if (!first) return;
                for (int r = 0; r < rows; r++) for (int i = 0; i < (round ? wide : wide - 1); i++)
                {
                    int j = (i + 1) % wide, a = start + r * wide + i, b = start + r * wide + j, c = a + wide, d = b + wide;
                    ids.AddRange([a, b, d, a, d, c]);
                }
            }
            // The walls start at the lips' edges and run back to a dark end.
            var rim = Enumerable.Range(0, LipRound).Select(i => { var (x, y) = form.LipRing(i, 0); return form.Move(form.OnFace(x, y), pose, i <= LipRound / 2 ? 1 : -1); }).ToArray();
            Vector3 middle = (rim[LipRound / 4] + rim[3 * LipRound / 4]) / 2; float wide = 1 + pose.Wide;
            int start = points.Count;
            for (int r = 0; r <= back; r++) for (int i = 0; i < LipRound; i++)
            {
                // They widen at once behind the lips, so they never cut across the teeth, and close at the back.
                float s = r / (float)back, a = MathF.Tau * i / LipRound, full = MathF.Sin(MathF.PI * MathF.Pow(s, .6f)), shut = s * s; Vector3 p = rim[i];
                var q = new Vector2(p.X, p.Y) + new Vector2(MathF.Cos(a) * .018f, MathF.Sin(a) * .040f) * full;
                q = Vector2.Lerp(q, new(middle.X, middle.Y), shut);
                Point(new(q.X, q.Y, p.Z - .0015f - s * (.150f + p.Z - middle.Z)), dark);
            }
            Net(start, LipRound, back, true);
            // Teeth: two plain curved bands. The upper stays with the skull and the lower goes with the jaw.
            foreach (bool upper in new[] { true, false })
            {
                start = points.Count;
                for (int r = 0; r <= 2; r++) for (int i = 0; i <= across; i++)
                {
                    float u = 2f * i / across - 1, x = u * form.MouthHalf * .98f * wide, y0 = form.MouthY + (upper ? .030f - .0215f * r : -.030f + .0145f * (2 - r));
                    Vector3 lips = form.OnFace(x, form.MouthY); var p = new Vector3(x, y0 + pose.Corner * .9f * u * u * (upper ? 1 : .5f) + (upper ? .5f * r : -.5f * (2 - r)) * (upper ? .0125f : .006f) * MathF.Pow(u, 8), lips.Z - (upper ? .020f : .023f) * (1 - .8f * u * u));
                    p.Y += upper ? .022f * pose.NoTeeth : .007f * pose.Clench - .012f * MathF.Max(pose.NoTeeth, Smooth(.05f, .11f, pose.Jaw));
                    // Never in front of the face, wherever the lips have gone.
                    p.Z = MathF.Min(p.Z, form.OnFace(p.X, p.Y).Z - .008f);
                    Point(upper ? p : form.Hinged(p, pose.Jaw) + new Vector3(pose.JawSide, 0, pose.JawOut), upper ? high : low);
                }
                Net(start, across + 1, 2, false);
            }
            // The tongue is a low dome behind the lower teeth.
            start = points.Count;
            for (int r = 0; r <= 4; r++) for (int i = 0; i < 20; i++)
            {
                float a = MathF.Tau * i / 20, s = r / 4f; float z = form.OnFace(0, form.MouthY).Z - .062f;
                var p = new Vector3(MathF.Cos(a) * s * form.MouthHalf * .60f * wide, form.MouthY - .030f + .022f * MathF.Sqrt(MathF.Max(0, 1 - s * s)) + .004f * s * MathF.Sin(a), z + MathF.Sin(a) * -s * .042f);
                // Put out, it lies over the lower lip and bends down past it.
                float ahead = pose.Tongue * Smooth(z - .042f, z + .042f, p.Z);
                Point(form.Hinged(p + new Vector3(0, ahead * (.046f - .052f * ahead * ahead * ahead), ahead * .105f), pose.Jaw) + new Vector3(pose.JawSide, 0, pose.JawOut), tongue);
            }
            Net(start, 20, 4, true);
            return points;
        }
        var rest = Lay(new Pose(), true);
        var inside = make("face_mouth", rest, normals, ids.ToArray(), 0xffffff, new() { Roughness = .8f, Rim = 0, Outline = false, ReceiveShadow = false }, uv.ToArray(), pose => Lay(pose, false));
        inside.Pixels = pixels; inside.W = inside.H = size; inside.TwoSided = true;
    }
}
