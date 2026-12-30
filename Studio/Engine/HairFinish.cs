namespace Studio;

/// <summary>
/// The finished build of the long hairstyle, switched on with "finish": 1 in a recipe's hair.
/// Every lock starts at one whorl, wraps the skull and nape, and then falls. Locks come in
/// clumps: a wide one, narrower ones that split away from it, and a few thin strays. Shading
/// is painted into the texture, and the normals follow the clump and not each facet, so the
/// anime shading falls in clean shapes.
/// </summary>
internal static partial class HairFinish
{
    const int Columns = 8, Back = 0, Medium = 3, Fringe = 4, Thin = 6, Dark = 7;
    // The part of the texture height that covers the head; the rest is the hanging length.
    const float SkullShare = .34f;
    // Where the light ring lies on the texture: on the fringe, and on every other lock.
    const float FringeRing = .40f, Ring = .185f;

    internal static bool Bob(HairSpec spec) => string.Equals(spec.Style, "layered-bob", StringComparison.OrdinalIgnoreCase);

    public static bool Wanted(HairSpec spec) =>
        spec.Finish > 0 && (Tied(spec) || Bob(spec) || spec.Style.Equals("long", StringComparison.OrdinalIgnoreCase) && spec.Back.Length >= .36f);

    readonly record struct Skin(int B0, float W0, int B1 = 0, float W1 = 0, int B2 = 0, float W2 = 0, int B3 = 0, float W3 = 0);
    sealed record Chain(int[] Bones, V[] At);

    sealed class Lock
    {
        public V[] Path = [];
        public Func<V, V> Out = _ => V.UnitZ;
        public Func<V, Skin> Skin = _ => default;
        // Hair in a tail follows its joints by how far along the lock it is, because a tail rises before it falls.
        public Func<float, Skin>? Held;
        public Func<float, float> Width = _ => 0, Thick = _ => 0, Bend = _ => 0, Twist = _ => 0;
        public Func<float, V, float> TexV = (t, _) => t;
        public int Column, Front = 5, Steps = 30;
        public bool Flip;
        // How far the light turns across the lock.
        public float Round = .42f;
    }

    sealed partial class Builder(Rig rig, HairSpec spec, BodyMetrics m, bool band, DrawnHair? drawn)
    {
        MeshBuilder mb = new();
        readonly Random rng = new(spec.Seed);
        readonly int head = m.BoneIdx("head");
        readonly V sc = m.SkullCenter;
        readonly float lift = .006f + Math.Clamp(spec.Volume, .01f, .07f) * .085f;
        // The whorl sits just behind the top of the head.
        readonly V whorl = V.Normalize(new V(-.03f, 1, -.20f));
        (float Y, float Wide, float Edge, float Rear)[] sheet = [];
        Chain[] back = [];
        float tipY;
        float BackLength => Bob(spec) ? Math.Clamp(spec.Back.Length, .24f, .34f) : Math.Clamp(spec.Back.Length, .36f, 1.12f);
        // With a second colour the locks underneath wear it, on the strip of the texture that thin strands use otherwise.
        readonly bool under2 = !string.IsNullOrWhiteSpace(spec.UnderColor);
        int Fine => under2 ? Medium : Thin;

        float Rand(float low, float high) => low + (high - low) * (float)rng.NextDouble();

        public MeshBuilder Build()
        {
            tipY = sc.Y - BackLength * Math.Clamp(spec.Back.InnerLength, 1, 1.14f) - .050f;
            // Half the width the curtain opens to, and how far behind the spine it hangs.
            float open = (m.ChestRadiusX * 1.15f + .022f) * (1 + Math.Clamp(spec.Back.Open, 0, .6f)), spine = m.BackSpineZ, back0 = sc.Z - m.SkullRz - lift;
            sheet =
            [
                (sc.Y + .055f, m.SkullRx + lift + .010f, sc.Z + .012f, back0 - .016f),
                (sc.Y + .020f, m.SkullRx + lift + .018f, sc.Z + .008f, back0 - .024f),
                (sc.Y - .035f, m.SkullRx + lift + .029f, sc.Z + .001f, back0 - .036f),
                (m.ChinY, open * .705f, sc.Z - .018f, back0 - .056f),
                (m.NeckY, open * .755f, sc.Z - .034f, back0 - .070f),
                (m.ArmY, open * .815f, sc.Z - .052f, spine - .205f),
                (m.UpperChestY, open * .900f, spine - .108f, spine - .220f),
                (m.WaistY, open * .945f, spine - .150f, spine - .236f),
                (m.HipsY, open * .820f, spine - .184f, spine - .250f),
                (m.HipsY - .110f, open * .700f, spine - .190f, spine - .250f),
                (m.HipsY - .215f, open * .610f, spine - .186f, spine - .242f),
                (MathF.Min(tipY, m.HipsY - .30f), open * .520f, spine - .180f, spine - .220f)
            ];
            Cap();
            Part(drawn?.HideBack == true, () => { if (Twin(spec)) TwinHair(); else if (Tied(spec)) PonyHair(); else { BuildBackChains(); BackHair(); } });
            Part(drawn?.HideSides == true, () => { SideLocks(); FrameLocks(); });
            Part(drawn?.HideFringe == true, () => { FringeLocks(); Ahoge(); });
            return mb;
        }

        // Drawn hair can take the place of a part. The hidden part is still made, so that the others get the
        // same random numbers, but it leaves nothing behind.
        void Part(bool hidden, Action make)
        {
            if (!hidden) { make(); return; }
            var (kept, bones, springs) = (mb, rig.Base.Count, rig.Springs.Count);
            mb = new();
            make();
            mb = kept;
            foreach (var bone in rig.Base.Skip(bones)) rig.Rest.Remove(bone.Name);
            rig.Base.RemoveRange(bones, rig.Base.Count - bones); rig.Springs.RemoveRange(springs, rig.Springs.Count - springs);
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
            // Lower down the curtain is nearly flat, so its outer locks face back and leave a tail behind the hips in view.
            hanging = Unit(new V(hanging.X * float.Lerp(1, .5f, Smooth((m.UpperChestY - p.Y) / .16f)), 0, MathF.Min(hanging.Z, -.12f) - .3f * Smooth((m.UpperChestY - p.Y) / .16f)), -V.UnitZ);
            return Unit(V.Lerp(hanging, onHead, Smooth((p.Y - sc.Y + .07f) / .10f)), -V.UnitZ);
        }

        V[] BackPath(float across, float up, float hang, float bottom, float start)
        {
            var c = new List<V>();
            // The outermost locks reach further forward and lie higher, over the strands beside the face.
            float turn = across * 1.72f, outer = start < .2f ? Smooth((MathF.Abs(across) - .85f) / .12f) : 0;
            up += .007f * outer;
            for (float th = start; th < 2.4f; th += .11f)
            {
                float ease = Smooth((th - .5f) / 1.0f);
                V p = SkullAt(FromWhorl(th, turn * (1 - .13f * ease * (1 - 1.35f * outer))), up * Smooth((th - .02f) / .35f) + .010f * Smooth((th - .55f) / .6f));
                if (p.Y < sc.Y + .058f) break;
                c.Add(p);
            }
            float y0 = c.Count > 0 ? c[^1].Y - .040f : sc.Y;
            for (int i = 0; i <= 12; i++)
            {
                float t = i / 12f, y = float.Lerp(y0, bottom, t);
                c.Add(OnSheet(across, y, float.Lerp(up - lift, hang, Smooth(t * 2.2f))));
            }
            return Ease(Spline(c, 160), 40);
        }

        // ---- bones ----

        void BuildBackChains()
        {
            // The bones hang straighter than the hair does. Gravity then finds them where they already
            // are, and the curtain keeps the flare it was drawn with.
            V Hung(float across, float y)
            {
                V p = OnSheet(across, y, .010f), arm = OnSheet(across, m.ArmY, .010f);
                return V.Lerp(p, new V(arm.X * 1.03f, y, float.Lerp(arm.Z, p.Z, .5f)), .72f);
            }
            int count = 7, joints = Bob(spec) ? 4 : 8;
            back = new Chain[count];
            string[] names = ["hair_R", "hair_BR2", "hair_BR1", "hair_BC", "hair_BL1", "hair_BL2", "hair_L"];
            for (int c = 0; c < count; c++)
            {
                float across = c / (count - 1f) * 2 - 1;
                float top = m.NeckY + .012f, low = tipY + (.05f + .10f * MathF.Abs(across));
                if (Bob(spec)) low = MathF.Min(top - .065f, tipY + .025f + .05f * MathF.Abs(across));
                var at = Enumerable.Range(0, joints).Select(k => Hung(across, float.Lerp(top, low, k / (float)joints))).ToArray();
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
            // Hair on the crown lies on the head and never swings.
            float crown = m.SkullCenter.Y + .5f * m.SkullRy;
            if (k == 0) w *= 1 - Smooth((y - crown + .035f) / .034f);
            return (k == 0 ? head : chain.Bones[k - 1], 1 - w, chain.Bones[k], w);
        }

        // A lock follows one place across the curtain over its whole width. Following the place of
        // each vertex, a lock between two chains that part in a bow folds over and shows its shaded side.
        Func<V, Skin> BackSkin(float across) => p => BackSkinAt(across, p);
        Skin BackSkinAt(float across, V p)
        {
            float at = Math.Clamp((across + 1) * .5f * (back.Length - 1), 0, back.Length - 1);
            int i = Math.Min(back.Length - 2, (int)at);
            float f = at - i;
            var a = AlongChain(back[i], p.Y); var b = AlongChain(back[i + 1], p.Y);
            // Both chains start at the head, which should count once.
            if (a.A == b.A) return new(a.A, a.Wa * (1 - f) + b.Wa * f, a.B, a.Wb * (1 - f), b.B, b.Wb * f);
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
                        float most = front > 0 ? float.Lerp(1.64f, .98f, front * front) : float.Lerp(1.64f, 2.20f, -front);
                        float phi = v * most, tuck = .009f * Smooth((v - .78f) / .22f);
                        V dir = new(MathF.Sin(phi) * MathF.Sin(az), MathF.Cos(phi), MathF.Sin(phi) * MathF.Cos(az));
                        mb.AddVertex(SkullAt(dir, up - tuck), inside ? -dir : dir, inside ? Uv(Dark, .1f + .3f * j / segs, .1f + v * .25f) : Uv(Medium, .5f, .015f + v * .06f), head);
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
            float length = BackLength, wide = Math.Clamp(bk.Width, .048f, .095f), thick = Math.Clamp(bk.Thick, .012f, .024f);
            bool bob = Bob(spec);

            float Tex(float t, V p)
            {
                float th = Theta(p), skull = SkullShare * Math.Clamp(th / 1.75f, 0, 1);
                float low = SkullShare + (1 - SkullShare) * Math.Clamp((sc.Y - .02f - p.Y) / MathF.Max(.1f, sc.Y - .02f - tipY), 0, 1);
                return p.Y > sc.Y - .02f ? skull : MathF.Max(low, SkullShare * .9f);
            }

            // Underneath: slimmer locks that close the gaps, light like the rest where they show
            // beside the neck. They carry the longest tips.
            const int under = 10;
            float[] lows = [.03f, .07f, .01f, .06f, .03f, .08f, .02f];
            for (int i = 0; i < under; i++)
            {
                float a = (i / (under - 1f) * 2 - 1) * .88f, w = wide * (i % 2 == 0 ? 1.45f : 1.3f);
                float low = tipY + .08f * a * a + lows[i % lows.Length];
                var path = Sway(BackPath(a, lift - .001f - i % 2 * .005f, -.012f - i % 2 * .007f, low, 1.0f), .010f * bk.Curl * 2, .85f, a * 1.2f + i % 2, 0);
                Add(new Lock
                {
                    Path = path, Out = BackOut, Skin = BackSkin(a), TexV = Tex, Column = under2 ? Thin : Back + 1 + i % 2, Front = 5, Steps = 32, Flip = i % 2 == 0, Round = .7f,
                    Width = t => w * Smooth(t / .12f) * Taper(t, .5f, 2.2f), Thick = t => thick * 1.5f * Smooth((t - .2f) / .3f) * Taper(t, .6f, 2.4f),
                    Bend = t => float.Lerp(1.15f / (m.SkullRx + lift), 2.2f, Smooth((t - .15f) / .25f))
                });
            }

            // The large clumps, each one S from the nape to its tip. Every other one lies on top.
            int big = Math.Clamp(bk.Count * 4 / 5, 7, 13);
            float[] ends = [.10f, 0, .15f, .035f, .12f, -.01f, .08f, .05f, .14f, .03f, .11f, .06f, .13f];
            float[] phases = [.3f, -.7f, .9f, -.2f, -1.1f, .6f, -.5f, .8f, -.3f, .5f, -.9f, .2f, -.6f];
            for (int i = 0; i < big; i++)
            {
                float a = i / (big - 1f) * 2 - 1, edge = MathF.Abs(a) > .99f ? 1 : 0;
                bool over = i % 2 == 1;
                float low = sc.Y - length + .08f * a * a + ends[i % ends.Length] * (.2f + bk.Vary * 2.4f);
                // Short staggered layers over the undercolour. Turn the last
                // few centimetres outwards without pulling the roots off the cap.
                if (bob) low = sc.Y - length + .045f * a * a + ends[i] * (.10f + .70f * Math.Clamp(bk.Vary, 0, 1));
                float phase = phases[i % phases.Length], amount = .018f * bk.Curl * 2 * (over ? 1.1f : .9f) * (1 - .35f * edge), level = over ? .010f : 0;
                var path = Sway(BackPath(a * (1 - .02f * edge), lift + .003f + (over ? .0045f : 0), .008f + level, low, .03f), amount, .95f, phase,
                    a * (bob ? .014f + .036f * Math.Clamp(spec.Sides.Flare, 0, 1) : .014f));
                float grow = (over ? 1.12f : 1) * (1 + .16f * edge);
                float Wide(float t)
                {
                    float y = path[Math.Clamp((int)(t * (path.Length - 1)), 0, path.Length - 1)].Y;
                    float w = float.Lerp(wide * 1.22f, wide * 1.02f, Smooth((sc.Y + .03f - y) / .13f));
                    w = float.Lerp(w, wide * 1.42f, Smooth((m.NeckY + .01f - y) / .26f));
                    return MathF.Min(RootWidth(t, path, big, 1.72f, 2.0f), w * grow) * Taper(t, .46f, 2.0f);
                }
                var clump = new Lock
                {
                    Path = path, Out = BackOut, Skin = BackSkin(a), TexV = Tex, Column = Back + (over ? 0 : 1 + i / 2 % 2), Front = 9, Steps = 52, Flip = a > 0, Round = .62f,
                    Width = Wide, Thick = t => thick * float.Lerp(.35f, 1.7f, Smooth((t - .14f) / .30f)) * Taper(t, .6f, 2.4f),
                    Bend = t => float.Lerp(1.15f / (m.SkullRx + lift), 2.6f, Smooth((t - .15f) / .25f)),
                    Twist = t => .16f * MathF.Sin(t * 5 + phase) * Smooth((t - .3f) / .3f)
                };
                Add(clump);

                // Secondary strands lie on the clump, cross it slowly and leave it at their own tip.
                (float From, float To, float End, float Wide, float Leave)[] over2 = edge > 0 ? [(-.15f * a, .55f * a, .96f, .40f, .010f * a)] :
                    over ? [(-.50f, .30f, .99f, .62f, .006f), (.62f, .10f, .96f, .42f, -.010f)] : [(.40f, -.45f, .98f, .50f, -.007f)];
                foreach (var k in over2)
                {
                    float w = wide * k.Wide;
                    var kid = Ride(clump, k.From, k.To, k.Wide > .6f ? .10f : .24f, k.End, k.Leave, w * .10f);
                    Add(new Lock
                    {
                        Path = kid, Out = BackOut, Skin = BackSkin(a), TexV = Tex, Column = Medium, Front = 5, Steps = 40, Flip = k.To < k.From, Round = .5f,
                        Width = t => w * Smooth((t - .04f) / .40f) * Taper(t, .50f, 1.35f), Thick = t => w * .34f * Smooth(t / .3f) * Taper(t, .5f, 1.4f), Bend = _ => 4
                    });
                }
            }

            // A few strays, mostly at the outside where they break the outline.
            foreach (var (a, end) in new[] { (-.80f, .86f), (.78f, .88f) })
            {
                var path = Sway(Emerge(BackPath(a, lift + .006f, .018f, sc.Y - length * end, .5f), .010f, .24f, .5f), .034f * bk.Curl * 2, 1.0f, a * 2, a * .03f);
                Add(new Lock
                {
                    Path = path, Out = BackOut, Skin = BackSkin(a), TexV = Tex, Column = Fine, Front = 3, Steps = 40,
                    Width = t => .013f * Smooth((t - .2f) / .25f) * Taper(t, .5f, 1.3f), Thick = t => .007f * Smooth((t - .2f) / .25f) * Taper(t, .5f, 1.4f)
                });
            }
        }

        // A path on top of another lock: `from` and `to` are places across it, -1 to 1.
        V[] Ride(Lock on, float from, float to, float start, float end, float leave, float above)
        {
            var pts = Even(on.Path, 160);
            var result = new V[121];
            for (int i = 0; i < result.Length; i++)
            {
                float s = i / (result.Length - 1f), t = float.Lerp(start, end, s);
                int n = Math.Clamp((int)(t * 160), 1, 159);
                V p = V.Lerp(pts[n], pts[n + 1], t * 160 - n), tangent = Unit(pts[n + 1] - pts[n - 1], -V.UnitY);
                V o = on.Out(p), fwd = Unit(o - tangent * V.Dot(o, tangent), V.UnitZ);
                V right = V.Normalize(V.Cross(tangent, fwd));
                float half = on.Width(t) / 2, x = float.Lerp(from, to, Smooth(s));
                float rise = on.Thick(t) / 2 * MathF.Pow(MathF.Max(0, 1 - x * x), .75f) - MathF.Min(half * half * on.Bend(t) * .5f, half * .7f) * x * x;
                // It starts inside the clump and comes to the surface.
                rise += float.Lerp(-.010f, above, Smooth(s / .30f));
                result[i] = p + right * (half * x + leave * Smooth((s - .45f) / .55f)) + fwd * rise;
            }
            return Ease(result, 6);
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
                // Azimuth beside the head and at the root, length, width, height, texture, chain. Two thin strands
                // hang free beside the face.
                (float Az, float Root, float Long, float Wide, float Up, int Column, int Chain)[] locks =
                [
                    (1.12f, 1.20f, .86f, .90f, .0110f, Medium, 0),
                    (1.45f, 1.42f, 1.12f, .88f, .0060f, Medium, 1)
                ];
                Chain[] chains = new Chain[2];
                for (int c = 0; c < 2; c++)
                {
                    var guide = SidePath(side, c, locks[c].Az, locks[c].Az, length * 1.12f, locks[c].Up);
                    float top = m.EyeY - .02f, low = sc.Y - length * 1.05f;
                    const int joints = 6;
                    int used = c == 0 ? 5 : 6; // the front strand is shorter, and a sixth joint would move nothing
                    // The bones hang nearly straight down, so gravity leaves the strand the outward line it was drawn with.
                    V first = AtHeight(guide, top);
                    var at = Enumerable.Range(0, used).Select(k => { V p = AtHeight(guide, float.Lerp(top, low, k / (float)joints)); return V.Lerp(p, new V(first.X, p.Y, first.Z), .7f); }).ToArray();
                    chains[c] = AddChain($"hair_side_{tag}{(c == 0 ? "" : "2")}", at, .012f, 24, .35f, .60f);
                }
                for (int i = 0; i < locks.Length; i++)
                {
                    var k = locks[i];
                    var path = SidePath(side, k.Chain, k.Az, k.Root, length * k.Long * (side > 0 ? 1 : .96f), k.Up);
                    var chain = chains[k.Chain];
                    float w = wide * k.Wide;
                    Add(new Lock
                    {
                        Path = path, Out = SideOut, Skin = p => ChainSkin(chain, p), Column = k.Column, Front = 7, Steps = 44, Flip = side > 0, Round = .6f,
                        TexV = (t, p) => p.Y > sc.Y - .02f ? SkullShare * Math.Clamp(Theta(p) / 1.75f, 0, 1)
                            : SkullShare + (1 - SkullShare) * Math.Clamp((sc.Y - .02f - p.Y) / (length * k.Long), 0, 1),
                        Width = t => w * (.62f + .48f * MathF.Sin(t * MathF.PI * .85f)) * (1 - MathF.Pow(t, 2.3f)) * float.Lerp(.06f, 1, Smooth(t / .28f)),
                        Thick = t => MathF.Min(thick, w * .5f) * Smooth((t + .05f) / .35f) * Taper(t, .5f, 1.5f),
                        Bend = t => float.Lerp(9, 5, t), Twist = t => side * .14f * t
                    });
                }
            }
        }

        /// <summary>A wide lock on each side that starts under the fringe, covers the temple and follows the cheek.</summary>
        void FrameLocks()
        {
            float down = Math.Clamp(spec.Sides.Frame, 0, 1.6f); if (down <= 0) return;
            float bottom = float.Lerp(m.EyeY - .02f, m.ChinY + .004f, down), wide = Math.Clamp(spec.Sides.Width, .020f, .062f);
            for (int side = -1; side <= 1; side += 2)
                foreach (var (az, w, more, up, lean) in new[] { (1.02f, 1.22f, 0f, .0090f, 0f), (1.24f, 1.30f, .022f, .0050f, .006f), (.94f, .46f, -.020f, .0135f, -.004f) })
                {
                    var c = new List<V>();
                    for (int i = 0; i <= 8; i++)
                    {
                        float t = i / 8f, a = side * float.Lerp(.62f, az, Smooth(t * 1.1f));
                        c.Add(SkullAt(Around3(float.Lerp(.16f, 1.50f, t), a), lift + up * Smooth(t / .3f)));
                    }
                    V from = c[^1]; float low = bottom - more;
                    // Past the cheekbone the lock hangs, bows out a little and turns in under the jaw.
                    for (int i = 1; i <= 6; i++)
                    {
                        float t = i / 6f;
                        c.Add(new V(from.X + side * (.008f * MathF.Sin(t * 2.6f) - .016f * t * t + lean), float.Lerp(from.Y, low, t), from.Z + .006f * MathF.Sin(t * MathF.PI) + .010f * t));
                    }
                    var path = Ease(Spline(c, 100), 8); float size = wide * w;
                    Add(new Lock
                    {
                        Path = path, Out = SideOut, Skin = _ => new(head, 1), Column = Fringe + (more > 0 ? 1 : 0), Front = 7, Steps = 40, Flip = side > 0, Round = .5f, TexV = (t, _) => t,
                        Width = t => size * float.Lerp(.10f, 1, Smooth(t / .34f)) * (1 - MathF.Pow(t, 3.2f)), Thick = t => .012f * Smooth((t + .1f) / .4f) * (1 - MathF.Pow(t, 3.4f)), Bend = _ => 8, Twist = t => side * .16f * t
                    });
                }
        }

        V SideOut(V p)
        {
            V onHead = Unit(new V((p.X - sc.X) / Sq(m.SkullRx), (p.Y - sc.Y) / Sq(m.SkullRy), (p.Z - sc.Z) / Sq(m.SkullRz)), V.UnitX);
            V hanging = Unit(new V(p.X, 0, p.Z - sc.Z + .015f + .09f * Smooth((sc.Y - p.Y) / .20f)), V.UnitX);
            return Unit(V.Lerp(hanging, onHead, Smooth((p.Y - sc.Y + .07f) / .10f)), V.UnitX);
        }

        V[] SidePath(int side, int strand, float az, float root, float length, float up)
        {
            var c = new List<V>();
            // Over the head and down in front of the ear.
            for (int i = 0; i <= 9; i++)
            {
                float t = i / 9f, phi = float.Lerp(.10f, 1.48f, t), a = side * float.Lerp(root, az, Smooth(t * 1.25f));
                V dir = new(MathF.Sin(phi) * MathF.Sin(a), MathF.Cos(phi), MathF.Sin(phi) * MathF.Cos(a));
                float raise = lift + (up + .006f * t) * Smooth(t / .3f);
                c.Add(SkullAt(dir, raise));
            }
            // Then free of the cheek, outward over the shoulder, and in again at the tip: the same way the
            // strands of the first build hang, drop by drop, in one smooth line.
            float x = MathF.Sin(az) * (m.SkullRx + lift + up), z = MathF.Cos(az) * (m.SkullRz + lift + up) + sc.Z, size = spec.Sides.Length / .38f;
            (float Drop, float X, float Z)[] fall = strand == 0
                ? [(.05f, .005f, .012f), (.13f, .013f, .036f), (.17f, .021f, .052f), (.21f, .032f, .070f), (.25f, .042f, .086f), (.29f, .048f, .097f), (.36f, .049f, .104f), (.45f, .044f, .106f)]
                : [(.05f, .006f, .010f), (.13f, .029f, .021f), (.17f, .045f, .028f), (.21f, .062f, .036f), (.25f, .075f, .043f), (.29f, .081f, .047f), (.36f, .078f, .051f), (.45f, .066f, .053f)];
            foreach (var f in fall)
            {
                if (f.Drop * size > length - .015f) break;
                c.Add(new V(side * (x + f.X), sc.Y - f.Drop * size, z + f.Z));
            }
            int next = Array.FindIndex(fall, f => f.Drop * size > length - .015f);
            var last = next < 0 ? fall[^1] : fall[next];
            c.Add(new V(side * (x + last.X), sc.Y - length, z + last.Z));
            return Ease(Spline(c, 160), 20);
        }

        void FringeLocks()
        {
            var b = spec.Bangs;
            float part = b.Part * MathF.PI / 180, spread = Math.Clamp(b.Spread, 42, 92) * MathF.PI / 180;
            float wide = Math.Clamp(b.Width, .020f, .055f), thick = Math.Clamp(b.Thick, .008f, .020f);
            // The same places, sweeps and tip heights as the first build of this hairstyle, down to
            // the seed: a row of short points at the brows, with a finer one at every third seam.
            int count = Math.Clamp(b.Count, 6, 16);
            var places = new Random(spec.Seed);
            for (int i = 0; i < count; i++)
            {
                float az = (2f * i / (count - 1) - 1) * spread, variation = (float)places.NextDouble() - .5f;
                if (b.Blunt) variation *= .35f;
                float layer = (i % 3) switch { 0 => .5f, 1 => 0, _ => 1 };
                One(az, wide * (1.55f + variation * .49f) * (1 + .12f * MathF.Exp(-12 * Sq(az - part))), variation, layer, false);
                if (!b.Blunt && i > 0 && i < count - 1 && i % 3 == 2) One(az, wide * .66f, variation, layer, true);
            }

            var more = new Random(spec.Seed + 7);
            for (int i = 0, n = Math.Clamp(b.Strands, 0, 8); i < n; i++)
                One((2f * (i + .5f) / n - 1) * spread * .92f, wide * (.34f + .16f * (float)more.NextDouble()), (float)more.NextDouble() - .5f, 1, true, -.004f + .016f * (float)more.NextDouble());
            if (b.Center > 0)
            {
                float c = Math.Clamp(b.Center, 0, 1);
                One(part * .35f - .03f, wide * .95f, 0, 1, true, .012f + .030f * c);
                One(part * .35f + .07f, wide * .50f, .3f, 1, true, .002f + .018f * c);
            }

            void One(float az, float w, float variation, float layer, bool slim, float drop = 0)
            {
                float side = az >= part ? 1 : -1, up = slim ? .0125f : layer * .0095f + .001f;
                bool flip = side < 0;
                int column = slim || layer == 1 ? Fringe + 1 : Fringe;
                float sweep = side * .16f + variation * .14f;
                float temple = Smooth((MathF.Abs(az + sweep) - .62f) / .54f);
                float nearPart = MathF.Exp(-22 * Sq(az - part));
                float y = m.EyeY + (m.BrowY - m.EyeY) * .70f + (layer - .5f) * .010f + variation * .013f + nearPart * .010f - temple * .051f - (slim ? .009f : 0);
                if (b.Blunt) y = m.EyeY + (m.BrowY - m.EyeY) * .62f + variation * .006f - temple * .022f;
                float point = Math.Clamp(b.Points, 0, 1); y += point * (variation * .022f - (layer - .5f) * .012f - .005f);
                y = MathF.Max(y, m.EyeY + .013f - temple * .055f) - drop;
                float end = MathF.Acos(Math.Clamp((y - sc.Y) / (m.SkullRy + lift), -1, 1));
                V Dir(float phi, float a) => new(MathF.Sin(phi) * MathF.Sin(a), MathF.Cos(phi), MathF.Sin(phi) * MathF.Cos(a));
                // From the whorl forward to the parting, then over and down to its own side.
                var line = new V[61];
                for (int k = 0; k < line.Length; k++)
                {
                    float v = k / 60f, fan = Smooth((v - .25f) / .75f);
                    float a = az + part * .52f * (1 - fan) + sweep * v * v * v - side * .08f * MathF.Sin(v * MathF.PI);
                    if (slim) a += side * float.Lerp(.06f, .135f, fan);
                    line[k] = V.Normalize(V.Lerp(V.Normalize(whorl + new V(0, 0, .03f)), Dir(float.Lerp(.045f, end, v), a), Smooth(v / .22f)));
                }
                var path = new V[line.Length];
                for (int k = 0; k < path.Length; k++)
                {
                    float t = k / (path.Length - 1f), arch = MathF.Sin(t * MathF.PI);
                    float raise = lift + up * Smooth(t / .3f) + .005f * arch - .006f * (1 - temple) * Smooth((t - .77f) / .23f);
                    path[k] = SkullAt(V.Normalize(line[k]), raise);
                }
                path = Ease(path, 4);
                Add(new Lock
                {
                    Path = path, Out = p => Unit(new V((p.X - sc.X) / Sq(m.SkullRx), (p.Y - sc.Y) / Sq(m.SkullRy), (p.Z - sc.Z) / Sq(m.SkullRz)), V.UnitZ),
                    Skin = _ => new(head, 1), Column = column, Front = slim ? 5 : 9, Steps = 30, Flip = flip, Round = .42f,
                    TexV = (t, _) => t,
                    // Each lock swells from its root and turns in to a slender point.
                    Width = t => w * MathF.Sin(float.Lerp(.045f, end, t)) * (1 - MathF.Pow(t, slim ? 2.5f : b.Blunt ? float.Lerp(13, 2.6f, point) : 4.2f)),
                    Thick = t => thick * (.30f + .42f * MathF.Sin(t * MathF.PI)) * (1 - MathF.Pow(t, slim ? 2.5f : b.Blunt ? float.Lerp(13, 3, point) : 4.6f)) * (slim ? .6f : 1),
                    Bend = _ => 1.35f / (m.SkullRx + lift), Twist = t => -side * .13f * t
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
            Vector2 At(int column, float u, float v)
            {
                if (k.Flip) u = 1 - u;
                return Uv(column, u, v);
            }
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
                    // The clump's own surface leads, with some roundness across the lock.
                    V normal = fwd + right * (x * k.Round);
                    // At the tip everything points along the lock, so the outline ends in a point too.
                    if (i == n) normal = fwd * .8f + tangent;
                    Put(pos, normal, At(k.Column, j / (f - 1f), v), k.Held?.Invoke(t) ?? k.Skin(pos));
                }
                for (int j = 0; j < 3; j++)
                {
                    float x = 1 - j;
                    V pos = Place(x, j == 1 ? -high * .55f : 0);
                    Put(pos, i == n ? tangent : -fwd + right * (x * .3f) + V.UnitZ * .7f, At(Dark, .5f + x * .5f, v), k.Held?.Invoke(t) ?? k.Skin(pos));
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

    /// <summary>Whether the rig wears this hair.</summary>
    public static bool Worn(Rig rig) => rig.Rest.ContainsKey("hair_BC_7");

    /// <summary>
    /// The stiffness and weight of a chain of the back hair in an avatar file. It keeps more of its
    /// shape than loose hair, so in a bow it stays along the back and does not fall through the hips.
    /// </summary>
    public static (float Stiff, float Weight)? Hold(Rig rig, string chain) =>
        Worn(rig) && (chain is "hair_L" or "hair_R") ? (2.3f, .47f) : Worn(rig) && (chain is "hair_BC" or "hair_BL1" or "hair_BL2" or "hair_BR1" or "hair_BR2") ? (1.9f, .52f) : null;

    /// <summary>
    /// Extra stops for the avatar file's hair: the round tail behind, and the bust and shoulders
    /// that the locks beside the face hang over. Empty unless the rig wears this hair.
    /// </summary>
    public static IEnumerable<SpringCollider> Colliders(Rig rig, BodyMetrics m)
    {
        if (!Worn(rig)) yield break;
        if (rig.Rest.TryGetValue("pom_tail_0", out var tail))
            yield return new() { Bone = "pom_tail_0", Offset = new(0, 0, .004f), Radius = .118f };
        foreach (int side in new[] { 1, -1 })
        {
            string bone = side > 0 ? "leftBust" : "rightBust";
            if (!rig.Rest.TryGetValue(bone, out var at)) continue;
            yield return new() { Bone = bone, Offset = new(-side * .014f, .010f, -.052f), Radius = .078f };
            // Their middles lie deep in the chest, so a lock that swings in is always sent forward.
            yield return new() { Bone = bone, Offset = new(-side * .022f, .052f, -.094f), Radius = .076f };
            yield return new() { Bone = bone, Offset = new V(side * m.ShoulderX, m.ArmY + .004f, m.Bone("leftUpperArm").Z) - at, Radius = .040f };
            // The slope from the neck to the shoulder, and the front of the shoulder, for when the head tips to one side.
            yield return new() { Bone = bone, Offset = new V(side * m.ShoulderX * .62f, m.ArmY + .010f, m.Bone("leftUpperArm").Z + .004f) - at, Radius = .050f };
            yield return new() { Bone = bone, Offset = new V(side * m.ShoulderX * .74f, m.ArmY - .035f, m.Bone("leftUpperArm").Z + .010f) - at, Radius = .058f };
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

    static int[] Paint(HairSpec spec, int main0, int tip0, int ring, int ring2)
    {
        var pixels = new int[Size * Size];
        const int wide = Size / Columns;
        int light = RecipeColor.Lerp(ring, ring2, .55f), under = string.IsNullOrWhiteSpace(spec.UnderColor) ? -1 : RecipeColor.Parse(spec.UnderColor, 0);
        for (int column = 0; column < Columns; column++)
        {
            var rng = new Random(spec.Seed * 31 + column);
            float Rand(float low, float high) => low + (high - low) * (float)rng.NextDouble();
            bool dark = column == Dark, fringe = column is Fringe or Fringe + 1, thin = column == Thin && under < 0;
            int own = main0, ends = fringe && spec.FringeTip != null ? RecipeColor.Parse(spec.FringeTip, tip0) : tip0;
            (int main, int tip) = under >= 0 && (column is Thin or Dark) ? (RecipeColor.Lerp(own, under, column == Dark ? .34f : .92f), RecipeColor.Scale(under, column == Dark ? .50f : .72f)) : (own, ends);
            // What the hollows and strand lines lean to.
            int ink = under >= 0 && column is Thin ? RecipeColor.Scale(under, .45f) : spec.ShadeColor != null ? RecipeColor.Parse(spec.ShadeColor, tip) : tip;
            int deep = RecipeColor.Lerp(main, ink, .62f);
            float center = (fringe ? FringeRing : Ring) + Math.Clamp(spec.RingDrop, -.3f, .4f) * (fringe ? 1 : .45f), soft = 1 + 2.5f * Math.Clamp(spec.RingSoft, 0, 1);
            // The light ring: one soft band with a wavy edge, thinning out at one place on each lock.
            float gap = Rand(.15f, .85f), wave1 = Rand(0, 6), wave2 = Rand(0, 6), up = (fringe ? .020f : .014f) * soft, down = (fringe ? .036f : .024f) * soft;
            // Strand lines: long and few, from a seam at the root or up from the tip.
            var lines = Enumerable.Range(0, thin ? 0 : dark ? 3 : fringe ? 3 : 4).Select(i => (
                U: dark ? .2f + .3f * i + Rand(-.015f, .015f) : (fringe ? .24f + .26f * i : .16f + .21f * i) + Rand(-.04f, .04f), From: dark ? Rand(.12f, .24f) : i % 2 == 0 ? Rand(.24f, .34f) : Rand(.44f, .56f), To: dark ? Rand(.8f, 1.1f) : i % 2 == 0 ? Rand(.74f, .90f) : 1.02f,
                Half: Rand(.016f, .030f) * (dark ? 1.3f : 1), Wave: Rand(-.05f, .05f) * (dark ? .3f : 1))).ToArray();
            // On the head, fine seams run out from the whorl.
            if (!dark && !thin && !fringe) lines = [.. lines, .. new[] { .27f, .58f, .82f }.Select(u => (U: u + Rand(-.05f, .05f), From: Rand(.03f, .07f), To: Rand(.30f, .52f), Half: Rand(.014f, .022f), Wave: Rand(-.03f, .03f)))];
            // Neighbouring clumps differ a little, which sets them apart where nothing else does.
            float tone = column switch { 1 => .93f, 2 => .90f, 4 => .99f, 5 => .95f, _ => 1 };
            for (int y = 0; y < Size; y++)
            {
                float v = y / (Size - 1f);
                float fade = Smooth((v - (fringe ? .40f : .42f)) / (fringe ? .54f : .60f));
                int row = RecipeColor.Lerp(main, tip, fade);
                // Darker where the hair leaves the scalp.
                float root = 1 - Smooth(v / (fringe ? .30f : .12f));
                row = RecipeColor.Lerp(row, deep, root * (fringe ? .22f : .40f));
                row = RecipeColor.Scale(row, tone);
                int shade = RecipeColor.Scale(RecipeColor.Lerp(row, ink, .62f), .96f), line = RecipeColor.Scale(RecipeColor.Lerp(row, ink, .8f), .84f);
                if (dark)
                {
                    // The inside of the hair keeps the hair's own colour, a little deeper behind the neck.
                    float neck = Smooth((v - .20f) / .14f) * (1 - Smooth((v - .46f) / .26f));
                    row = RecipeColor.Scale(RecipeColor.Lerp(RecipeColor.Lerp(main, tip, fade), tip, .10f * neck), 1 - .03f * neck);
                    line = RecipeColor.Lerp(row, ink, .55f);
                }
                // How deep the lock's own roundness is painted: little on the smooth crown, most where it hangs free.
                float form = fringe ? float.Lerp(.42f, .85f, Smooth((v - .4f) / .5f)) : float.Lerp(.42f, .95f, Smooth((v - .16f) / .26f));
                for (int x = 0; x < wide; x++)
                {
                    float u = ((x + .5f) / wide - .04f) / .92f;
                    int c = row;
                    if (!dark && !thin)
                    {
                        // Light on a crest off the middle, falling away softly, further on the shaded side.
                        float crest = .40f + .05f * MathF.Sin(v * 9 + column);
                        float away = u < crest ? .55f * Smooth((crest - u) / crest * 1.1f - .25f) : Smooth((u - crest) / (1 - crest) * 1.1f - .12f);
                        c = RecipeColor.Lerp(c, shade, away * form);
                        // Down the length the crest stays paler, so each end reads as a round lock and not a flat sheet.
                        if (!fringe) c = RecipeColor.Lerp(c, main, .34f * (1 - Smooth(away * 1.7f)) * Smooth((v - .5f) / .3f));
                    }
                    // The rim of a fringe lock is darker, which draws a soft line between it and the next.
                    if (fringe) c = RecipeColor.Lerp(c, line, .55f * Smooth((MathF.Abs(u * 2 - 1) - .74f) / .26f) * Smooth((v - .12f) / .25f));
                    // Seen from the front, the inside is a row of soft locks with a paler middle.
                    if (dark) c = RecipeColor.Lerp(c, ink, .34f * Smooth((MathF.Abs(u - .5f) - .12f) / .36f));
                    foreach (var l in lines)
                    {
                        float t = (v - l.From) / (l.To - l.From);
                        if (t is <= 0 or >= 1) continue;
                        float half = l.Half * MathF.Sin(t * MathF.PI), at = l.U + l.Wave * MathF.Sin(t * 4);
                        c = RecipeColor.Lerp(c, line, Smooth((half - MathF.Abs(u - at)) / .020f + .35f) * (dark ? .75f : .46f) * MathF.Sin(t * MathF.PI));
                    }
                    if (!dark)
                    {
                        float off = v - center - Sq(u * 2 - 1) * (fringe ? .030f : .012f), here = 1 - .75f * MathF.Exp(-Sq((u - gap) / .11f)) * (thin ? 0 : 1);
                        float reach = off < 0 ? up * (.75f + .25f * MathF.Sin(u * 11 + wave1)) : down * (.62f + .38f * MathF.Sin(u * 10 + wave2));
                        float glow = Smooth((1 - MathF.Abs(off) / (reach * here)) * 1.6f) * here * (1 - .6f * Smooth((MathF.Abs(u - .5f) - .36f) / .14f));
                        c = RecipeColor.Lerp(c, light, glow * Math.Clamp(spec.HairRing * .35f, 0, 1));
                    }
                    pixels[y * Size + column * wide + x] = RecipeColor.WithAlpha(c, 255);
                }
            }
        }
        return pixels;
    }

    public static void Generate(Rig rig, CharacterRecipe recipe, HairSpec spec, BodyMetrics m)
    {
        int main = RecipeColor.Parse(spec.Color, 0xD8CCE8);
        int tip = RecipeColor.Parse(spec.Tip, RecipeColor.Scale(main, .72f));
        int ring = RecipeColor.Parse(spec.HighlightColor, 0xFFFFFF), ring2 = RecipeColor.Parse(spec.HighlightSecondary, RecipeColor.Lerp(main, 0xFFFFFF, .4f));
        bool band = recipe.Accessories?.Any(a => string.Equals(a.Type, "rabbitEars", StringComparison.OrdinalIgnoreCase)) == true;
        var mesh = new Builder(rig, spec, m, band, recipe.DrawnHair).Build();
        rig.Parts.Add(mesh.ToSurface("hair", "Hair", 0xffffff, new MaterialStyle
        {
            Roughness = .42f, Specular = .10f, Anisotropy = Math.Clamp(spec.Anisotropy, 0, 1),
            Rim = .36f, RimColor = ring2, ShadowTint = RecipeColor.Scale(main, .56f), ShadowShift = .04f,
            // The ring is painted on the locks, so the renderer adds none of its own.
            HairRing = 0, HairRingColor = ring, HairRingSecondary = ring2,
            RenderLayer = 1, Outline = true, ReceiveShadow = true, TextureSize = Size, OutlineTone = .5f, SoftLines = spec.SoftLines
        }, Paint(spec, main, tip, ring, ring2), Size, Size));
    }
}
