namespace Studio;

/// <summary>
/// The finished build of the long hairstyle, switched on with "finish": 1 in a recipe's hair.
/// Every lock starts at one whorl, wraps the skull and nape, and then falls. Locks come in
/// clumps: a wide one, narrower ones that split away from it, and a few thin strays. Shading
/// is painted into the texture, and the normals follow the clump and not each facet, so the
/// anime shading falls in clean shapes.
/// </summary>
internal static class HairFinish
{
    const int Columns = 8, Back = 0, Medium = 3, Fringe = 4, Thin = 6, Dark = 7;
    // The part of the texture height that covers the head; the rest is the hanging length.
    const float SkullShare = .34f;

    public static bool Wanted(HairSpec spec) =>
        spec.Finish > 0 && spec.Style.Equals("long", StringComparison.OrdinalIgnoreCase) && spec.Back.Length >= .36f;

    readonly record struct Skin(int B0, float W0, int B1 = 0, float W1 = 0, int B2 = 0, float W2 = 0, int B3 = 0, float W3 = 0);
    sealed record Chain(int[] Bones, V[] At);

    sealed class Lock
    {
        public V[] Path = [];
        public Func<V, V> Out = _ => V.UnitZ;
        public Func<V, Skin> Skin = _ => default;
        public Func<float, float> Width = _ => 0, Thick = _ => 0, Bend = _ => 0, Twist = _ => 0;
        public Func<float, V, float> TexV = (t, _) => t;
        public int Column, Front = 5, Steps = 30;
        public bool Flip;
    }

    sealed class Builder(Rig rig, HairSpec spec, BodyMetrics m, bool band)
    {
        readonly MeshBuilder mb = new();
        readonly Random rng = new(spec.Seed);
        readonly int head = m.BoneIdx("head");
        readonly V sc = m.SkullCenter;
        readonly float lift = .006f + Math.Clamp(spec.Volume, .01f, .07f) * .085f;
        // The whorl sits just behind the top of the head.
        readonly V whorl = V.Normalize(new V(-.03f, 1, -.20f));
        (float Y, float Wide, float Edge, float Rear)[] sheet = [];
        Chain[] back = [];
        float tipY;

        float Rand(float low, float high) => low + (high - low) * (float)rng.NextDouble();

        public MeshBuilder Build()
        {
            tipY = sc.Y - Math.Clamp(spec.Back.Length, .36f, 1.12f) * Math.Clamp(spec.Back.InnerLength, 1, 1.14f) - .035f;
            float r = lift + .012f, back0 = sc.Z - m.SkullRz;
            sheet =
            [
                (sc.Y + .02f, m.SkullRx + r, sc.Z - .022f, back0 - r),
                (m.ChinY + .008f, m.SkullRx + r - .006f, sc.Z - .036f, back0 - r + .008f),
                (m.NeckY, m.SkullRx + r + .002f, sc.Z - .052f, back0 - r - .002f),
                (m.UpperChestY + .02f, m.HipRadiusX - .012f, m.BackSpineZ - .098f, m.BackSpineZ - .160f),
                (m.WaistY, m.HipRadiusX + .014f, m.BackSpineZ - .108f, m.BackSpineZ - .196f),
                (m.HipsY - .02f, m.HipRadiusX + .034f, m.BackSpineZ - .118f, m.BackSpineZ - .236f),
                (m.HipsY - .24f, m.HipRadiusX + .022f, m.BackSpineZ - .118f, m.BackSpineZ - .232f),
                (MathF.Min(tipY, m.HipsY - .30f), m.HipRadiusX - .030f, m.BackSpineZ - .124f, m.BackSpineZ - .216f)
            ];
            BuildBackChains();
            Cap();
            BackHair();
            SideLocks();
            FringeLocks();
            Ahoge();
            return mb;
        }

        // ---- the surface the hair lies on ----

        V SkullAt(V dir, float up)
        {
            // Hair is pressed flat where a headband crosses it.
            if (band)
            {
                float z = sc.Z + dir.Z * m.SkullRz - (sc.Z + .015f);
                float under = 1 - Smooth((MathF.Abs(z) - .010f) / .022f);
                float high = Smooth((dir.Y - .44f) / .16f);
                up = float.Lerp(up, MathF.Min(up, lift + .0035f + (up - lift) * .25f), under * high) + .007f * under * (1 - high) * Smooth(dir.Y / .25f) * Smooth((up - lift) / .004f);
            }
            return sc + new V(dir.X * (m.SkullRx + up), dir.Y * (m.SkullRy + up + .006f), dir.Z * (m.SkullRz + up));
        }

        // Directions fan out from the whorl: turn 0 is straight back, a quarter turn is +X.
        V FromWhorl(float theta, float turn)
        {
            V rear = V.Normalize(-V.UnitZ - whorl * V.Dot(-V.UnitZ, whorl));
            V side = V.Normalize(V.UnitX - whorl * V.Dot(V.UnitX, whorl));
            return whorl * MathF.Cos(theta) + (rear * MathF.Cos(turn) + side * MathF.Sin(turn)) * MathF.Sin(theta);
        }
        float Theta(V p)
        {
            V d = p - sc;
            d = V.Normalize(new V(d.X / m.SkullRx, d.Y / m.SkullRy, d.Z / m.SkullRz));
            return MathF.Acos(Math.Clamp(V.Dot(d, whorl), -1, 1));
        }

        (float Wide, float Edge, float Rear) SheetAt(float y)
        {
            int n = sheet.Length;
            if (y >= sheet[0].Y) return (sheet[0].Wide, sheet[0].Edge, sheet[0].Rear);
            if (y <= sheet[n - 1].Y) return (sheet[n - 1].Wide, sheet[n - 1].Edge, sheet[n - 1].Rear);
            int i = 0;
            while (y < sheet[i + 1].Y) i++;
            var a = sheet[Math.Max(0, i - 1)]; var b = sheet[i]; var c = sheet[i + 1]; var d = sheet[Math.Min(n - 1, i + 2)];
            float h = c.Y - b.Y, t = (y - b.Y) / h;
            float Mix(float pa, float pb, float pc, float pd)
            {
                float s0 = a.Y == b.Y ? (pc - pb) / h : (pc - pa) / (c.Y - a.Y), s1 = c.Y == d.Y ? (pc - pb) / h : (pd - pb) / (d.Y - b.Y);
                float t2 = t * t, t3 = t2 * t;
                return (2 * t3 - 3 * t2 + 1) * pb + (t3 - 2 * t2 + t) * h * s0 + (3 * t2 - 2 * t3) * pc + (t3 - t2) * h * s1;
            }
            return (Mix(a.Wide, b.Wide, c.Wide, d.Wide), Mix(a.Edge, b.Edge, c.Edge, d.Edge), Mix(a.Rear, b.Rear, c.Rear, d.Rear));
        }

        const float Around = 1.50f;
        V OnSheet(float across, float y, float up)
        {
            var (w, e, r) = SheetAt(y);
            float b = across * Around;
            return new V((w + up) * MathF.Sin(b), y, e - (e - r + up) * MathF.Cos(b));
        }

        V BackOut(V p)
        {
            V onHead = Unit(new V((p.X - sc.X) / Sq(m.SkullRx), (p.Y - sc.Y) / Sq(m.SkullRy), (p.Z - sc.Z) / Sq(m.SkullRz)), -V.UnitZ);
            var (w, e, r) = SheetAt(p.Y);
            V hanging = Unit(new V(p.X / Sq(w), 0, MathF.Min(p.Z - e, -.012f) / Sq(e - r)), -V.UnitZ);
            return Unit(V.Lerp(hanging, onHead, Smooth((p.Y - sc.Y + .07f) / .10f)), -V.UnitZ);
        }

        V[] BackPath(float across, float up, float hang, float bottom, float start)
        {
            var c = new List<V>();
            float turn = across * 1.72f;
            for (float th = start; th < 2.4f; th += .11f)
            {
                float ease = Smooth((th - .5f) / 1.0f);
                V p = SkullAt(FromWhorl(th, turn * (1 - .13f * ease)), up * Smooth((th - .02f) / .35f));
                if (p.Y < sc.Y + .018f) break;
                c.Add(p);
            }
            float y0 = c.Count > 0 ? c[^1].Y - .045f : sc.Y;
            for (int i = 0; i <= 12; i++)
            {
                float t = i / 12f, y = float.Lerp(y0, bottom, t);
                c.Add(OnSheet(across, y, float.Lerp(up - lift, hang, Smooth(t * 3))));
            }
            return Ease(Spline(c, 160), 14);
        }

        // ---- bones ----

        void BuildBackChains()
        {
            int count = 7, joints = 8;
            back = new Chain[count];
            string[] names = ["hair_R", "hair_BR2", "hair_BR1", "hair_BC", "hair_BL1", "hair_BL2", "hair_L"];
            for (int c = 0; c < count; c++)
            {
                float across = c / (count - 1f) * 2 - 1;
                float top = m.NeckY + .012f, low = tipY + (.05f + .10f * MathF.Abs(across));
                var at = Enumerable.Range(0, joints).Select(k => OnSheet(across, float.Lerp(top, low, k / (float)joints), .010f)).ToArray();
                back[c] = AddChain(names[c], at, .018f, 24, .35f, .65f);
            }
        }

        Chain AddChain(string name, V[] at, float radius, float angle, float softest, float stiffest)
        {
            var ids = new int[at.Length];
            var names = new string[at.Length];
            string parent = "head";
            V from = m.Bone("head");
            for (int k = 0; k < at.Length; k++)
            {
                names[k] = $"{name}_{k}";
                ids[k] = rig.Base.Count;
                rig.Base.Add(new Joint(names[k], parent, at[k] - from));
                rig.Rest[names[k]] = at[k];
                (parent, from) = (names[k], at[k]);
            }
            rig.Springs.Add(new SpringChain
            {
                Name = name, Bones = names, Radius = radius, MaxAngle = angle,
                Stiffness = Math.Clamp(spec.Springs.Stiffness, softest, stiffest),
                Drag = Math.Clamp(spec.Springs.Drag, .28f, .50f),
                Gravity = Math.Clamp(spec.Springs.Gravity, .35f, .65f)
            });
            return new(ids, at);
        }

        // Each bone holds the middle of its own segment and shares the joints evenly with the
        // next, which is what lets a chain of straight bones bend hair in one smooth curve.
        (int A, float Wa, int B, float Wb) AlongChain(Chain chain, float y)
        {
            int n = chain.At.Length;
            float s;
            if (y >= chain.At[0].Y) s = (chain.At[0].Y - y) / MathF.Max(.01f, chain.At[0].Y - chain.At[1].Y);
            else
            {
                int i = 0;
                while (i < n - 2 && y < chain.At[i + 1].Y) i++;
                s = i + (chain.At[i].Y - y) / MathF.Max(.01f, chain.At[i].Y - chain.At[i + 1].Y);
            }
            float at = Math.Clamp(s + .5f, 0, n);
            int k = Math.Min(n - 1, (int)at);
            float w = at - k;
            return (k == 0 ? head : chain.Bones[k - 1], 1 - w, chain.Bones[k], w);
        }

        Skin BackSkin(V p)
        {
            var (w, _, _) = SheetAt(p.Y);
            float across = MathF.Asin(Math.Clamp(p.X / w, -.997f, .997f)) / Around;
            float at = Math.Clamp((across + 1) * .5f * (back.Length - 1), 0, back.Length - 1);
            int i = Math.Min(back.Length - 2, (int)at);
            float f = at - i;
            var a = AlongChain(back[i], p.Y); var b = AlongChain(back[i + 1], p.Y);
            return new(a.A, a.Wa * (1 - f), a.B, a.Wb * (1 - f), b.A, b.Wa * f, b.B, b.Wb * f);
        }

        Skin ChainSkin(Chain chain, V p)
        {
            var (a, wa, b, wb) = AlongChain(chain, p.Y);
            return new(a, wa, b, wb);
        }

        // ---- hair ----

        void Cap()
        {
            const int rings = 14, segs = 40;
            foreach (bool inside in new[] { false, true })
            {
                float up = lift - (inside ? .006f : .003f);
                int row = -1;
                for (int i = 0; i <= rings; i++)
                {
                    int start = mb.Vertices.Count;
                    float v = (float)i / rings;
                    for (int j = 0; j <= segs; j++)
                    {
                        float az = ((float)j / segs - .5f) * MathF.Tau, front = MathF.Cos(az);
                        float most = front > 0 ? float.Lerp(1.64f, 1.04f, front * front) : float.Lerp(1.64f, 2.20f, -front);
                        float phi = v * most, tuck = .009f * Smooth((v - .78f) / .22f);
                        V dir = new(MathF.Sin(phi) * MathF.Sin(az), MathF.Cos(phi), MathF.Sin(phi) * MathF.Cos(az));
                        mb.AddVertex(SkullAt(dir, up - tuck), inside ? -dir : dir, inside ? Uv(Dark, .2f + .6f * j / segs, .1f + v * .25f) : Uv(Medium, .5f, .015f + v * .06f), head);
                    }
                    if (row >= 0)
                        for (int j = 0; j < segs; j++)
                            if (inside) mb.AddQuad(row + j, row + j + 1, start + j + 1, start + j);
                            else mb.AddQuad(row + j, start + j, start + j + 1, row + j + 1);
                    row = start;
                }
            }
        }

        void BackHair()
        {
            var bk = spec.Back;
            float length = Math.Clamp(bk.Length, .36f, 1.12f), wide = Math.Clamp(bk.Width, .048f, .095f), thick = Math.Clamp(bk.Thick, .012f, .024f);
            float bend(float t) => float.Lerp(1.15f / (m.SkullRx + lift), 2.2f, Smooth((t - .15f) / .25f));

            float Tex(float t, V p)
            {
                float th = Theta(p), skull = SkullShare * Math.Clamp(th / 1.75f, 0, 1);
                float low = SkullShare + (1 - SkullShare) * Math.Clamp((sc.Y - .02f - p.Y) / MathF.Max(.1f, sc.Y - .02f - tipY), 0, 1);
                return p.Y > sc.Y - .02f ? skull : MathF.Max(low, SkullShare * .9f);
            }

            // Underneath: broad dark locks that close the gaps and carry the longest tips.
            const int under = 11;
            for (int i = 0; i < under; i++)
            {
                float a = (i / (under - 1f) * 2 - 1) * .86f;
                float low = tipY + .15f * a * a + Rand(0, .13f);
                float phase = Rand(-.5f, .5f);
                var path = Sway(BackPath(a, lift - .001f, -.012f - i % 2 * .006f, low, 1.0f), .006f * bk.Curl * 2, .8f, phase, 0);
                Add(new Lock
                {
                    Path = path, Out = BackOut, Skin = BackSkin, TexV = Tex, Column = Dark, Front = 5, Steps = 26, Flip = i % 2 == 0,
                    Width = t => wide * 1.5f * Smooth(t / .12f) * Taper(t, .62f, 1.5f), Thick = t => thick * .35f * Taper(t, .5f, 2), Bend = bend
                });
            }

            // The large clumps.
            int big = Math.Clamp(bk.Count * 2 / 3, 8, 13);
            float[] ends = [0, .075f, .02f, .11f, .035f, .085f, .01f, .10f, .05f];
            for (int i = 0; i < big; i++)
            {
                float a = (i / (big - 1f) * 2 - 1) * 1.0f;
                a += i is > 0 && i < big - 1 ? Rand(-.03f, .03f) : 0;
                float low = sc.Y - length - .010f + .15f * a * a + ends[i % ends.Length] * (.5f + bk.Vary * 4);
                float phase = a * 1.3f + Rand(-.35f, .35f), amount = .017f * bk.Curl * 2 * Rand(.8f, 1.2f), level = i % 2 * .0045f;
                var path = Sway(BackPath(a, lift + .004f + level, .010f + level * 1.6f, low, .03f), amount, 1.05f, phase, a * .012f);
                float w = wide * (i % 3) switch { 0 => 1.55f, 1 => 1.15f, _ => 1.38f };
                Add(new Lock
                {
                    Path = path, Out = BackOut, Skin = BackSkin, TexV = Tex, Column = Back + i % 3, Front = 7, Steps = 44, Flip = i % 2 == 1,
                    Width = t => MathF.Min(RootWidth(t, path, big, 1.72f, 2.0f), w) * Taper(t, .56f, 1.5f),
                    Thick = t => thick * float.Lerp(.35f, 1, Smooth((t - .12f) / .25f)) * Taper(t, .55f, 1.6f), Bend = bend,
                    Twist = t => .10f * MathF.Sin(t * 5 + phase)
                });

                // Narrower locks that leave the clump on the way down and end on their own.
                int kids = i == 0 || i == big - 1 ? 0 : i % 3 == 2 ? 2 : 1;
                for (int k = 0; k < kids; k++)
                {
                    float side = kids == 1 ? (i % 2 == 0 ? 1 : -1) : k * 2 - 1;
                    float near = side * .055f, off = side * Rand(.10f, .15f);
                    float end = low + Rand(-.045f, .13f);
                    var kid = Sway(Emerge(BackPath(a + near, lift + .009f, .021f + k * .003f, end, .30f), .014f, .16f, .42f), amount * 1.1f, 1.1f, phase + side * .25f, a * .016f);
                    // Drift from the clump's middle out over its edge.
                    for (int n = 0; n < kid.Length; n++)
                    {
                        float t = n / (kid.Length - 1f);
                        V o = BackOut(kid[n]);
                        V acrossDir = Unit(V.Cross(o, -V.UnitY), V.UnitX);
                        if (acrossDir.X * MathF.Cos(a * Around) < 0) acrossDir = -acrossDir;
                        kid[n] += acrossDir * (off * .16f * Smooth((t - .35f) / .6f));
                    }
                    float kw = wide * Rand(.50f, .74f);
                    Add(new Lock
                    {
                        Path = kid, Out = BackOut, Skin = BackSkin, TexV = Tex, Column = Medium, Front = 5, Steps = 40, Flip = side > 0,
                        Width = t => MathF.Min(RootWidth(t, kid, big, 1.72f, .55f), kw) * Smooth(t / .10f) * Taper(t, .55f, 1.6f),
                        Thick = t => thick * .62f * Smooth(t / .16f) * Taper(t, .5f, 1.5f), Bend = bend, Twist = t => side * .12f * t
                    });
                }
            }

            // A few strays, mostly at the outside where they break the outline.
            float[] strays = [-.90f, -.66f, -.30f, .22f, .60f, .87f];
            for (int i = 0; i < strays.Length; i++)
            {
                float a = strays[i], low = sc.Y - length * Rand(.70f, .92f);
                var path = Sway(Emerge(BackPath(a, lift + .010f, .029f, low, .5f), .016f, .2f, .5f), .022f * bk.Curl * 2, 1.1f, Rand(-1, 1), a * .022f);
                float w = Rand(.012f, .017f);
                Add(new Lock
                {
                    Path = path, Out = BackOut, Skin = BackSkin, TexV = Tex, Column = Thin, Front = 3, Steps = 36,
                    Width = t => w * Smooth(t / .15f) * Taper(t, .4f, 1.3f), Thick = t => w * .55f * Smooth(t / .15f) * Taper(t, .4f, 1.4f)
                });
            }
        }

        // A narrow lock starts inside the hair and comes to the surface further down, so the
        // crown stays clean and only the large clumps draw lines there.
        V[] Emerge(V[] path, float depth, float from, float to)
        {
            for (int i = 0; i < path.Length; i++)
                path[i] -= BackOut(path[i]) * (depth * (1 - Smooth((i / (path.Length - 1f) - from) / (to - from))));
            return path;
        }

        // Near the whorl a lock is only as wide as its share of the circle around it.
        float RootWidth(float t, V[] path, int count, float reach, float overlap)
        {
            float th = Theta(path[Math.Clamp((int)(t * (path.Length - 1)), 0, path.Length - 1)]);
            return MathF.Sin(Math.Clamp(th, 0, MathF.PI / 2)) * (m.SkullRx + lift) * 2 * reach / (count - 1) * overlap + .001f;
        }

        void SideLocks()
        {
            var s = spec.Sides;
            float length = Math.Clamp(s.Length, .16f, .48f), wide = Math.Clamp(s.Width, .020f, .062f), thick = Math.Clamp(s.Thick, .009f, .020f);
            for (int side = -1; side <= 1; side += 2)
            {
                string tag = side > 0 ? "L" : "R";
                // (azimuth at the temple, length, width, how far it swings out, level, column)
                (float Az, float Long, float Wide, float Swing, float Up, int Column)[] locks =
                [
                    (1.10f, 1.00f, .92f, 0, .009f, Medium),
                    (1.38f, 1.14f, .78f, .012f, .006f, Medium),
                    (.98f, .74f, .36f, -.006f, .013f, Thin),
                    (1.25f, .90f, .44f, .012f, .015f, Medium)
                ];
                Chain[] chains = new Chain[2];
                for (int c = 0; c < 2; c++)
                {
                    var guide = SidePath(side, locks[c].Az, length * 1.12f, locks[c].Swing, locks[c].Up);
                    float top = m.EyeY - .02f, low = sc.Y - length * 1.05f;
                    const int joints = 6;
                    var at = Enumerable.Range(0, joints).Select(k => AtHeight(guide, float.Lerp(top, low, k / (float)joints))).ToArray();
                    chains[c] = AddChain($"hair_side_{tag}{(c == 0 ? "" : "2")}", at, .012f, 24, .35f, .60f);
                }
                for (int i = 0; i < locks.Length; i++)
                {
                    var k = locks[i];
                    var path = SidePath(side, k.Az, length * k.Long * (side > 0 ? 1 : .96f), k.Swing, k.Up);
                    if (i > 1) path = Emerge(path, .016f, .22f, .50f);
                    var chain = chains[i == 1 ? 1 : 0];
                    float w = wide * k.Wide;
                    Add(new Lock
                    {
                        Path = path, Out = SideOut, Skin = p => ChainSkin(chain, p), Column = k.Column, Front = k.Column == Thin ? 3 : 5, Steps = 40, Flip = side > 0,
                        TexV = (t, p) => p.Y > sc.Y - .02f ? SkullShare * Math.Clamp(Theta(p) / 1.75f, 0, 1)
                            : SkullShare + (1 - SkullShare) * Math.Clamp((sc.Y - .02f - p.Y) / (length * k.Long), 0, 1),
                        Width = t => w * Smooth((t + .02f) / .30f) * (1 + .12f * MathF.Sin(t * MathF.PI)) * Taper(t, .48f, 1.3f),
                        Thick = t => MathF.Min(thick, w * .5f) * Smooth((t + .05f) / .35f) * Taper(t, .5f, 1.5f),
                        Bend = t => float.Lerp(9, 5, t), Twist = t => side * .18f * t
                    });
                }
            }
        }

        V SideOut(V p)
        {
            V onHead = Unit(new V((p.X - sc.X) / Sq(m.SkullRx), (p.Y - sc.Y) / Sq(m.SkullRy), (p.Z - sc.Z) / Sq(m.SkullRz)), V.UnitX);
            V hanging = Unit(new V(p.X, 0, p.Z - sc.Z + .015f + .09f * Smooth((sc.Y - p.Y) / .20f)), V.UnitX);
            return Unit(V.Lerp(hanging, onHead, Smooth((p.Y - sc.Y + .07f) / .10f)), V.UnitX);
        }

        V[] SidePath(int side, float az, float length, float swing, float up)
        {
            var c = new List<V>();
            // Over the head in front of the ear.
            for (int i = 0; i <= 7; i++)
            {
                float t = i / 7f, phi = float.Lerp(.10f, 1.48f, t), a = side * (az + .16f * (1 - t) + .05f * MathF.Sin(t * MathF.PI));
                V dir = new(MathF.Sin(phi) * MathF.Sin(a), MathF.Cos(phi), MathF.Sin(phi) * MathF.Cos(a));
                c.Add(SkullAt(dir, lift + (up + .006f * t) * Smooth(t / .3f)));
            }
            float bottom = sc.Y - length, x = MathF.Sin(az) * (m.SkullRx + lift + up), z = MathF.Cos(az) * (m.SkullRz + lift + up) + sc.Z;
            float curl = spec.Sides.Curl, back = MathF.Max(0, .052f - z);
            // In along the cheek, out over the collarbone, and in again at the tip.
            (float T, float X, float Z)[] fall = [(.18f, x - .001f, z + .006f), (.36f, x - .012f * curl - .002f, z + .014f + back), (.55f, x - .002f + swing * .4f, z + .026f + back),
                (.74f, x + .013f + swing, z + .034f + back), (.89f, x + .012f + swing, z + .040f + back), (1, x - .006f + swing * .4f, z + .044f + back)];
            foreach (var f in fall) c.Add(new V(side * f.X, float.Lerp(sc.Y, bottom, f.T), f.Z));
            return Ease(Spline(c, 160), 20);
        }

        void FringeLocks()
        {
            var b = spec.Bangs;
            float part = b.Part * MathF.PI / 180, spread = Math.Clamp(b.Spread, 42, 92) * MathF.PI / 180;
            float wide = Math.Clamp(b.Width, .020f, .055f), thick = Math.Clamp(b.Thick, .008f, .020f);
            int count = Math.Clamp(b.Count, 6, 16);
            float[] drop = [-.004f, .008f, -.008f, .006f, -.012f, .009f, -.007f, .007f, -.003f];
            for (int i = 0; i < count; i++)
            {
                float az = (2f * i / (count - 1) - 1) * spread;
                One(az, wide * (i % 3 == 1 ? 1.12f : 1.42f), drop[i % drop.Length], .003f + (i % 3) * .0038f, Fringe + i % 2, false, i % 2 == 0);
                if (i == count - 1) continue;
                float between = az + spread / (count - 1) * Rand(.75f, 1.25f);
                One(between, wide * Rand(.30f, .52f), Rand(-.012f, .012f), .0145f, i % 3 == 0 ? Thin : Fringe + i % 2, true, i % 2 == 1);
            }

            void One(float az, float w, float fall, float up, int column, bool slim, bool flip)
            {
                float side = az >= part ? 1 : -1;
                float sweep = side * (slim ? .20f : .16f);
                float temple = Smooth((MathF.Abs(az + sweep) - .62f) / .54f);
                float nearPart = MathF.Exp(-22 * Sq(az - part));
                float y = m.EyeY + (m.BrowY - m.EyeY) * .74f + fall + nearPart * .010f - temple * .052f;
                y = MathF.Max(y, m.EyeY + .013f - temple * .060f);
                float end = MathF.Acos(Math.Clamp((y - sc.Y) / (m.SkullRy + lift), -1, 1));
                V Dir(float phi, float a) => new(MathF.Sin(phi) * MathF.Sin(a), MathF.Cos(phi), MathF.Sin(phi) * MathF.Cos(a));
                // From the whorl forward to the parting, then over and down to its own side.
                V[] dirs = [V.Normalize(whorl + new V(0, 0, .03f)), Dir(.22f, part * .8f + (az - part) * .55f), Dir(.62f, part + (az - part) * .74f), Dir(float.Lerp(.62f, end, .58f), part + (az - part) * .93f - side * .02f), Dir(end, az + sweep)];
                var line = Spline(dirs, 60);
                var path = new V[line.Length];
                for (int k = 0; k < path.Length; k++)
                {
                    float t = k / (path.Length - 1f), arch = MathF.Sin(MathF.Pow(t, .9f) * MathF.PI);
                    float raise = lift + up * Smooth(t / .3f) + .005f * arch - .006f * (1 - temple) * Smooth((t - .68f) / .32f);
                    path[k] = SkullAt(V.Normalize(line[k]), raise);
                }
                path = Ease(path, 4);
                Add(new Lock
                {
                    Path = path, Out = p => Unit(new V((p.X - sc.X) / Sq(m.SkullRx), (p.Y - sc.Y) / Sq(m.SkullRy), (p.Z - sc.Z) / Sq(m.SkullRz)), V.UnitZ),
                    Skin = _ => new(head, 1), Column = column, Front = slim ? 5 : 7, Steps = 26, Flip = flip,
                    Width = t => w * Smooth((t + .03f) / .42f) * Taper(t, slim ? .45f : .55f, slim ? 1.3f : 1.6f),
                    Thick = t => thick * (slim ? .6f : .9f) * Smooth((t + .05f) / .4f) * Taper(t, .5f, 1.6f),
                    Bend = _ => 1.1f / (m.SkullRx + lift), Twist = t => -side * .12f * t
                });
            }
        }

        void Ahoge()
        {
            if (spec.Flyaways <= 0) return;
            // One hair springing from the whorl.
            foreach (var (size, x) in new[] { (1.15f, 1f) })
            {
                V root = SkullAt(whorl, lift - .004f);
                V[] c = [root, root + new V(.012f * x, .030f, .006f) * size, root + new V(.036f * x, .046f, .008f) * size, root + new V(.060f * x, .034f, .002f) * size, root + new V(.070f * x, .012f, -.006f) * size];
                Add(new Lock
                {
                    Path = Spline(c, 60), Out = _ => V.UnitZ, Skin = _ => new(head, 1), Column = Medium, Front = 5, Steps = 18,
                    TexV = (t, _) => .12f + .5f * t,
                    Width = t => .011f * size * (.45f + .75f * MathF.Sin(MathF.Min(1, t * 1.1f) * MathF.PI * .8f)) * Taper(t, .35f, 1.4f),
                    Thick = t => .006f * size * Taper(t, .4f, 1.5f), Twist = t => .5f * t
                });
            }
        }

        // ---- lock geometry ----

        V[] Sway(V[] path, float amount, float turns, float phase, float flare)
        {
            var result = path.ToArray();
            for (int i = 0; i < path.Length; i++)
            {
                float t = i / (path.Length - 1f), on = Smooth((t - .20f) / .5f);
                V o = BackOut(path[i]), across = Unit(V.Cross(-V.UnitY, o), V.UnitX);
                float wave = MathF.Sin(t * turns * MathF.Tau + phase) * amount * on;
                result[i] += across * wave + o * (MathF.Cos(t * turns * MathF.Tau + phase) * amount * .25f * on) + new V(flare * Sq(Smooth((t - .6f) / .4f)), 0, 0);
            }
            return result;
        }

        void Add(Lock k)
        {
            var pts = Even(k.Path, k.Steps);
            int n = k.Steps, f = k.Front, ring = f + 3, start = mb.Vertices.Count;
            Vector2 At(int column, float u, float v) => Uv(column, k.Flip ? 1 - u : u, v);
            for (int i = 0; i <= n; i++)
            {
                float t = (float)i / n;
                V p = pts[i], tangent = Unit(pts[Math.Min(n, i + 1)] - pts[Math.Max(0, i - 1)], -V.UnitY);
                V o = k.Out(p), fwd = Unit(o - tangent * V.Dot(o, tangent), V.UnitZ), right = V.Normalize(V.Cross(fwd, tangent));
                float twist = k.Twist(t), c = MathF.Cos(twist), s = MathF.Sin(twist);
                (right, fwd) = (right * c + fwd * s, fwd * c - right * s);
                float half = MathF.Max(.0001f, k.Width(t) / 2), high = MathF.Max(.0001f, k.Thick(t) / 2), bend = k.Bend(t) * .5f, v = k.TexV(t, p);
                V Place(float x, float z) => p + right * (half * x) + fwd * (z - MathF.Min(half * half * bend, half * .7f) * x * x);
                for (int j = 0; j < f; j++)
                {
                    float x = MathF.Sin((j / (f - 1f) - .5f) * MathF.PI);
                    if (f > 3) x = float.Lerp(x, j / (f - 1f) * 2 - 1, .5f);
                    float rise = high * MathF.Pow(MathF.Max(0, 1 - x * x), .75f);
                    V pos = Place(x, rise);
                    // The clump's own surface leads, with a little roundness across the lock. The
                    // edges face sideways so the drawn outline grows outwards there.
                    V normal = j == 0 || j == f - 1 ? right * (x * .85f) + fwd * .55f : fwd + right * (x * .42f);
                    // At the tip everything points along the lock, so the outline ends in a point too.
                    if (i == n) normal = tangent;
                    Put(pos, normal, At(k.Column, j / (f - 1f), v), k.Skin(pos));
                }
                for (int j = 0; j < 3; j++)
                {
                    float x = 1 - j;
                    V pos = Place(x, j == 1 ? -high * .55f : 0);
                    Put(pos, i == n ? tangent : j == 1 || k.Column == Dark ? -o : right * (x * .85f) + fwd * .55f, At(Dark, .5f + x * .4f, v), k.Skin(pos));
                }
            }
            for (int i = 0; i < n; i++)
                for (int j = 0; j < ring - 1; j++)
                {
                    if (j == f - 1) continue;
                    int a = start + i * ring + j, b = a + ring;
                    mb.AddQuad(a, b, b + 1, a + 1);
                }
        }

        void Put(V p, V normal, Vector2 uv, Skin s) => mb.AddVertex(p, normal, uv, s.B0, s.W0, s.B1, s.W1, s.B2, s.W2, s.B3, s.W3);
    }

    /// <summary>
    /// Extra stops for the avatar file's hair: the round tail behind, and the bust and shoulders
    /// that the locks beside the face hang over. Empty unless the rig wears this hair.
    /// </summary>
    public static IEnumerable<SpringCollider> Colliders(Rig rig, BodyMetrics m)
    {
        if (!rig.Rest.ContainsKey("hair_BC_7")) yield break;
        if (rig.Rest.TryGetValue("pom_tail_0", out var tail))
            yield return new() { Bone = "pom_tail_0", Offset = new(0, 0, .012f), Radius = .112f };
        foreach (int side in new[] { 1, -1 })
        {
            string bone = side > 0 ? "leftBust" : "rightBust";
            if (!rig.Rest.TryGetValue(bone, out var at)) continue;
            yield return new() { Bone = bone, Offset = new(-side * .014f, .010f, -.052f), Radius = .078f };
            // Their middles lie deep in the chest, so a lock that swings in is always sent forward.
            yield return new() { Bone = bone, Offset = new(-side * .022f, .052f, -.094f), Radius = .076f };
            yield return new() { Bone = bone, Offset = new V(side * m.ShoulderX, m.ArmY + .004f, m.Bone("leftUpperArm").Z) - at, Radius = .040f };
            yield return new() { Bone = bone, Offset = new V(side * .035f, m.UpperChestY + .070f, -.006f) - at, Radius = .062f };
        }
    }

    // ---- curves ----

    static float Sq(float x) => x * x;
    static float Smooth(float t) { t = Math.Clamp(t, 0, 1); return t * t * (3 - 2 * t); }
    static V Unit(V v, V fallback) => v.LengthSquared() > 1e-12f ? V.Normalize(v) : fallback;
    static Vector2 Uv(int column, float u, float v) => new((column + .04f + .92f * Math.Clamp(u, 0, 1)) / Columns, Math.Clamp(v, .001f, .999f));

    // Full width down to `from`, then a long curve to a point.
    static float Taper(float t, float from, float power) => 1 - MathF.Pow(Math.Clamp((t - from) / (1 - from), 0, 1), power);

    static V[] Spline(IReadOnlyList<V> c, int steps)
    {
        // Distances, not counts, set the pace, so close control points do not make loops.
        var at = new float[c.Count];
        for (int i = 1; i < c.Count; i++) at[i] = at[i - 1] + MathF.Sqrt(MathF.Max(1e-6f, V.Distance(c[i], c[i - 1])));
        var result = new V[steps + 1];
        int k = 0;
        for (int i = 0; i <= steps; i++)
        {
            float s = at[^1] * i / steps;
            while (k < c.Count - 2 && s > at[k + 1]) k++;
            float h = at[k + 1] - at[k], t = Math.Clamp((s - at[k]) / h, 0, 1), t2 = t * t, t3 = t2 * t;
            V Slope(int j) => j == 0 ? (c[1] - c[0]) / (at[1] - at[0]) : j == c.Count - 1 ? (c[j] - c[j - 1]) / (at[j] - at[j - 1]) : (c[j + 1] - c[j - 1]) / (at[j + 1] - at[j - 1]);
            result[i] = c[k] * (2 * t3 - 3 * t2 + 1) + Slope(k) * (h * (t3 - 2 * t2 + t)) + c[k + 1] * (3 * t2 - 2 * t3) + Slope(k + 1) * (h * (t3 - t2));
        }
        return result;
    }

    static V[] Ease(V[] path, int passes)
    {
        for (int pass = 0; pass < passes; pass++)
        {
            var next = path.ToArray();
            for (int i = 1; i < path.Length - 1; i++) next[i] = V.Lerp(path[i], (path[i - 1] + path[i + 1]) / 2, .6f);
            path = next;
        }
        return path;
    }

    static V[] Even(V[] path, int steps)
    {
        var at = new float[path.Length];
        for (int i = 1; i < path.Length; i++) at[i] = at[i - 1] + V.Distance(path[i], path[i - 1]);
        var result = new V[steps + 1];
        int k = 0;
        for (int i = 0; i <= steps; i++)
        {
            float s = at[^1] * i / steps;
            while (k < path.Length - 2 && s > at[k + 1]) k++;
            result[i] = V.Lerp(path[k], path[k + 1], Math.Clamp((s - at[k]) / MathF.Max(1e-7f, at[k + 1] - at[k]), 0, 1));
        }
        return result;
    }

    static V AtHeight(V[] path, float y)
    {
        for (int i = path.Length / 4; i < path.Length - 1; i++)
            if (path[i + 1].Y <= y) return V.Lerp(path[i], path[i + 1], Math.Clamp((path[i].Y - y) / MathF.Max(1e-6f, path[i].Y - path[i + 1].Y), 0, 1));
        return path[^1];
    }

    // ---- painted shading ----

    const int Size = 2048;

    static int[] Paint(HairSpec spec, int main, int tip, int ring, int ring2)
    {
        var pixels = new int[Size * Size];
        const int wide = Size / Columns;
        int deep = RecipeColor.Lerp(main, tip, .62f);
        for (int column = 0; column < Columns; column++)
        {
            var rng = new Random(spec.Seed * 31 + column);
            float Rand(float low, float high) => low + (high - low) * (float)rng.NextDouble();
            bool dark = column == Dark, fringe = column is Fringe or Fringe + 1, thin = column == Thin;
            float center = fringe ? .46f : .185f;
            // Shards of the light ring: each is a spindle with its own height.
            var shards = new List<(float U, float Half, float Top, float Bottom, bool Second)>();
            if (!dark)
            {
                int n = thin ? 2 : 8, gap = rng.Next(2, 6);
                float tall = fringe ? .062f : .030f;
                for (int i = 0; i < n; i++)
                {
                    if (!thin && i == gap) continue;
                    float u = (i + .5f) / n + Rand(-.03f, .03f), arch = Sq(u * 2 - 1);
                    float c = center + arch * tall * .55f;
                    shards.Add((u, Rand(.035f, .085f) * (thin ? 2.5f : 1), c - tall * Rand(.7f, 1.8f), c + tall * MathF.Pow(Rand(.85f, 1.75f), 2), false));
                    if (i % 2 == 0) shards.Add((u + Rand(-.05f, .05f), Rand(.03f, .06f), c + tall * 1.5f, c + tall * Rand(2.6f, 3.8f), true));
                }
            }
            // Strand lines: from the root down, or from the tip up.
            var lines = Enumerable.Range(0, thin ? 1 : 3).Select(i => (
                U: (i + .5f) / (thin ? 1 : 3) + Rand(-.09f, .09f), From: i % 2 == 0 ? Rand(.02f, .10f) : Rand(.40f, .62f), To: i % 2 == 0 ? Rand(.36f, .62f) : Rand(.92f, 1.0f),
                Half: Rand(.013f, .022f), Wave: Rand(-.03f, .03f))).ToArray();
            float fold = Rand(.66f, .76f);
            // Neighbouring clumps differ a little, which sets them apart where nothing else does.
            float tone = column switch { 0 => 1, 1 => .955f, 2 => .98f, _ => 1 };
            for (int y = 0; y < Size; y++)
            {
                float v = y / (Size - 1f);
                float fade = Smooth((v - (fringe ? .34f : .40f)) / (fringe ? .66f : .56f));
                int row = RecipeColor.Lerp(main, tip, fade);
                // Darker where the hair leaves the scalp.
                float root = 1 - Smooth(v / (fringe ? .34f : .13f));
                row = RecipeColor.Lerp(row, deep, root * .55f);
                row = RecipeColor.Scale(row, tone);
                int shade = RecipeColor.Scale(RecipeColor.Lerp(row, tip, .55f), .93f);
                if (dark) row = RecipeColor.Scale(RecipeColor.Lerp(row, tip, .95f), float.Lerp(.86f, .97f, Smooth((v - .3f) / .5f)));
                for (int x = 0; x < wide; x++)
                {
                    float u = ((x + .5f) / wide - .04f) / .92f;
                    int c = row;
                    if (!dark)
                    {
                        // One painted fold down the side of the lock, growing toward the tip.
                        float edge = fold + .32f * (1 - Smooth((v - .12f) / .75f));
                        c = RecipeColor.Lerp(c, shade, Cover((u - edge) * wide) * .55f);
                        // Soft falloff at both edges, where the lock turns under its neighbour.
                        c = RecipeColor.Lerp(c, shade, .30f * Smooth((MathF.Abs(u - .5f) - .34f) / .16f));
                        foreach (var l in lines)
                        {
                            float t = (v - l.From) / (l.To - l.From);
                            if (t is <= 0 or >= 1) continue;
                            float half = l.Half * MathF.Sin(t * MathF.PI), at = l.U + l.Wave * MathF.Sin(t * 4);
                            c = RecipeColor.Lerp(c, shade, Cover((half - MathF.Abs(u - at)) * wide) * .75f);
                        }
                        float first = 0, second = 0;
                        foreach (var s in shards)
                        {
                            float t = v < center ? (v - center) / (center - s.Top) : (v - center) / (s.Bottom - center);
                            if (s.Second) t = (v - (s.Top + s.Bottom) / 2) / ((s.Bottom - s.Top) / 2);
                            if (MathF.Abs(t) >= 1) continue;
                            float cover = Cover((s.Half * (1 - MathF.Abs(t)) * (1 + .35f * (1 - MathF.Abs(t))) - MathF.Abs(u - s.U)) * wide) * (s.Second ? 1 : t < 0 ? 1 + .75f * t : 1 - .35f * t);
                            if (s.Second) second = MathF.Max(second, cover); else first = MathF.Max(first, cover);
                        }
                        c = RecipeColor.Lerp(c, ring2, second * .75f);
                        c = RecipeColor.Lerp(c, ring, first * Math.Clamp(spec.HairRing * 1.05f, 0, 1));
                    }
                    pixels[y * Size + column * wide + x] = RecipeColor.WithAlpha(c, 255);
                }
            }
        }
        return pixels;
    }

    // One pixel of softness on a painted edge.
    static float Cover(float pixels) => Math.Clamp(pixels * .6f + .5f, 0, 1);

    public static void Generate(Rig rig, CharacterRecipe recipe, HairSpec spec, BodyMetrics m)
    {
        int main = RecipeColor.Parse(spec.Color, 0xD8CCE8);
        int tip = RecipeColor.Parse(spec.Tip, RecipeColor.Scale(main, .72f));
        int ring = RecipeColor.Parse(spec.HighlightColor, 0xFFFFFF), ring2 = RecipeColor.Parse(spec.HighlightSecondary, RecipeColor.Lerp(main, 0xFFFFFF, .4f));
        bool band = recipe.Accessories?.Any(a => a.Type.Equals("rabbitEars", StringComparison.OrdinalIgnoreCase)) == true;
        var mesh = new Builder(rig, spec, m, band).Build();
        rig.Parts.Add(mesh.ToSurface("hair", "Hair", 0xffffff, new MaterialStyle
        {
            Roughness = .42f, Specular = .10f, Anisotropy = Math.Clamp(spec.Anisotropy, 0, 1),
            Rim = .36f, RimColor = ring2, ShadowTint = RecipeColor.Scale(main, .56f), ShadowShift = .04f,
            // The ring is painted on the locks, so the renderer adds none of its own.
            HairRing = 0, HairRingColor = ring, HairRingSecondary = ring2,
            RenderLayer = 1, Outline = true, ReceiveShadow = true, TextureSize = Size, OutlineTone = .72f
        }, Paint(spec, main, tip, ring, ring2), Size, Size));
    }
}
