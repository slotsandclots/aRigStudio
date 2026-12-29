namespace Studio;

/// <summary>
/// The finished build of tied hair: a ponytail or twin tails. The hair on the head is drawn back in clumps that all
/// run into the tie, and each tail is a round bundle of large clumps that swells below the tie and ends in many points.
/// The joints, ties and springs are the ones the first build of these styles makes, so clips and avatar files keep working.
/// </summary>
internal static partial class HairFinish
{
    static bool Tied(HairSpec spec) => spec.Style.Equals("ponytail", StringComparison.OrdinalIgnoreCase) || Twin(spec);
    static bool Twin(HairSpec spec) => spec.Style.Equals("twintails", StringComparison.OrdinalIgnoreCase);

    sealed partial class Builder
    {
        static V Around3(float phi, float az) => new(MathF.Sin(phi) * MathF.Sin(az), MathF.Cos(phi), MathF.Sin(phi) * MathF.Cos(az));
        V OnHead(V p) => Unit(new V((p.X - sc.X) / Sq(m.SkullRx), (p.Y - sc.Y) / Sq(m.SkullRy), (p.Z - sc.Z) / Sq(m.SkullRz)), V.UnitY);

        /// <summary>How far down the hair grows at each place around the head: 0 is the front, a half turn the nape.</summary>
        static float Hairline(float az)
        {
            float a = MathF.Abs(az);
            return a < 1.45f ? float.Lerp(1.22f, 1.46f, Smooth((a - .8f) / .65f)) : a < 2.05f ? 1.46f + .16f * Smooth((a - 1.45f) / .6f) : 1.62f + .52f * Smooth((a - 2.05f) / .95f);
        }

        void PonyHair()
        {
            var chains = HairGenerator.BuildPonytailChains(rig, spec, m);
            V tie = new(0, m.CrownY - .016f, sc.Z - m.SkullRz * .78f - .015f);
            HairGenerator.PonytailTie(rig, spec, m);
            // Around the head from one temple over the nape to the other.
            const int n = 15;
            for (int i = 0; i < n; i++)
            {
                float f = i / (n - 1f) * 2 - 1, az = MathF.PI - f * 2.02f;
                // Every clump starts a little higher or lower than the next, so the edge is not a ruled line.
                Gather(az, Hairline(MathF.Abs(MathF.PI - MathF.Abs(MathF.PI - az))) + ((i * 7) % 5 - 2) * .032f, tie, i % 2 == 0 ? 0 : .0042f, .050f, i % 2, f > 0);
            }
            // Short, fine hairs that escape at the nape and behind the ears, so the edge is not a straight cut.
            if (spec.Sides.Frame > 0)
                for (int i = 0; i < 11; i++)
                {
                    float az = MathF.PI + (i - 5) * .27f, a = MathF.Abs(MathF.PI - MathF.Abs(MathF.PI - az)), reach = .030f + .016f * ((i * 7 + 3) % 5) / 4f, phi = Hairline(a) - .10f, bend = ((i * 5) % 3 - 1) * .006f;
                    var path = new V[25];
                    for (int k = 0; k < path.Length; k++)
                    {
                        float t = k / 24f; V p = SkullAt(V.Normalize(Around3(phi, az)), lift - .004f);
                        path[k] = HairGenerator.PushOutsideBody(p + new V(bend * t * t - p.X * .10f * t, -reach * t, .010f * t * t), m, .0025f);
                    }
                    float wide = .015f + .005f * (i % 3);
                    Add(new Lock
                    {
                        Path = path, Out = OnHead, Skin = _ => new(head, 1), Column = Back + i % 3, Front = 5, Steps = 10, Flip = i % 2 == 0, Round = .5f,
                        TexV = (t, _) => .30f + .12f * t, Width = t => wide * MathF.Pow(MathF.Max(0, 1 - t), .7f), Thick = t => .004f * (1 - .8f * t), Bend = _ => 1.5f / (m.SkullRx + lift)
                    });
                }
            // The top, from behind the fringe.
            foreach (float az in new[] { -1.05f, -.52f, 0, .52f, 1.05f }) Gather(az, .50f, tie, .006f, .052f, 2, az > 0);
            float length = Math.Clamp(spec.Back.Length, .5f, 1.22f);
            V[] line =
            [
                tie + new V(0, .004f, -.004f), tie + new V(0, .034f, -.052f), tie + new V(0, .022f, -.112f), tie + new V(0, -.070f, -.176f),
                tie + new V(0, -.30f * length, -.226f), tie + new V(0, -.55f * length, -.244f), tie + new V(0, -.80f * length, -.236f), tie + new V(0, -length, -.205f)
            ];
            Tail(line, V.UnitX, length, a => chains.MinBy(c => MathF.Abs(c.BonePositions[^1].X - .22f * MathF.Cos(a))), 1);
        }

        void TwinHair()
        {
            var chains = HairGenerator.BuildTwintailChains(rig, spec, m);
            HairGenerator.TwintailTies(rig, spec, m);
            for (int side = 1; side >= -1; side -= 2)
            {
                V tie = new(side * (m.SkullRx + .022f), m.CrownY - .022f, sc.Z - .018f);
                // Along the hairline from the temple to the nape, and along the parting down the middle of the back.
                for (int i = 0; i < 8; i++) { float az = float.Lerp(1.10f, 3.02f, i / 7f); Gather(side * az, Hairline(az), tie, i % 2 == 0 ? 0 : .0042f, .046f, i % 2, side > 0); }
                for (int i = 0; i < 6; i++) Gather(side * 3.12f, float.Lerp(1.95f, .32f, i / 5f), tie, i % 2 == 0 ? .0035f : .0065f, .046f, 1 + i % 2, side < 0);
                Gather(side * .30f, .42f, tie, .0065f, .044f, 2, side > 0); Gather(side * .75f, .62f, tie, .0055f, .044f, 1, side > 0);
                float length = Math.Clamp(spec.Back.Length, .5f, 1.02f);
                V[] line =
                [
                    tie + new V(side * .004f, .003f, 0), tie + new V(side * .058f, .046f, -.010f), tie + new V(side * .122f, .046f, -.020f), tie + new V(side * .184f, -.040f, -.030f),
                    tie + new V(side * .232f, -.27f * length, -.040f), tie + new V(side * .262f, -.52f * length, -.040f), tie + new V(side * .278f, -.78f * length, -.028f), tie + new V(side * .325f, -length, -.006f)
                ];
                int from = side > 0 ? 0 : 3;
                Tail(line, V.UnitZ, length, a => chains[from + (MathF.Cos(a) > .33f ? 0 : MathF.Cos(a) < -.33f ? 2 : 1)], .86f);
            }
        }

        /// <summary>One clump from the edge of the hair over the skull into the tie.</summary>
        void Gather(float az, float phi, V tie, float up, float wide, int column, bool flip)
        {
            V from = V.Normalize(Around3(phi, az)), d = tie - sc, to = V.Normalize(new V(d.X / m.SkullRx, d.Y / m.SkullRy, d.Z / m.SkullRz));
            float angle = MathF.Acos(Math.Clamp(V.Dot(from, to), -1, 1));
            var c = new List<V>();
            for (int k = 0; k <= 12; k++)
            {
                float t = k / 12f;
                V dir = angle < .02f ? to : (from * MathF.Sin((1 - t) * angle) + to * MathF.Sin(t * angle)) / MathF.Sin(angle);
                // It hugs the edge, lifts over the middle and is pressed together at the tie.
                float raise = lift - .009f * (1 - Smooth(t / .16f)) + (up + .006f * MathF.Sin(t * MathF.PI));
                V p = SkullAt(V.Normalize(dir), raise);
                c.Add(V.Lerp(p, tie, Smooth((t - .72f) / .28f)));
            }
            var path = Ease(Spline(c, 60), 6);
            // Short clumps near the tie are finer, or they would bulge over it.
            wide *= float.Lerp(.55f, 1, Smooth((angle - .35f) / .9f));
            Add(new Lock
            {
                Path = path, Out = OnHead, Skin = _ => new(head, 1), Column = Back + column, Front = 7, Steps = 26, Flip = flip, Round = .5f,
                TexV = (t, _) => float.Lerp(.335f, .03f, t), Width = t => wide * float.Lerp(1.05f, .42f, Smooth(t)) * float.Lerp(.55f, 1, Smooth(t / .16f)),
                Thick = t => .012f * float.Lerp(.55f, 1.15f, Smooth(t / .5f)), Bend = _ => 1.5f / (m.SkullRx + lift)
            });
        }

        void Tail(V[] control, V across, float length, Func<float, HairGenerator.ChainInfo> bones, float size)
        {
            var bk = spec.Back;
            float wide = Math.Clamp(bk.Width, .038f, .08f) * size, thick = Math.Clamp(bk.Thick, .012f, .024f) * size;
            const int fine = 120;
            var line = Ease(Spline(control, fine), 4);
            var u = new V[fine + 1]; var w = new V[fine + 1];
            for (int i = 0; i <= fine; i++)
            {
                V along = Unit(line[Math.Min(fine, i + 1)] - line[Math.Max(0, i - 1)], -V.UnitY);
                w[i] = Unit(V.Cross(along, across), V.UnitZ); u[i] = Unit(V.Cross(w[i], along), across);
            }
            int Near(V p) { int best = 0; float d = float.MaxValue; for (int i = 0; i <= fine; i += 2) { float now = V.DistanceSquared(p, line[i]); if (now < d) { d = now; best = i; } } return best; }
            V Outward(V p, float angle)
            {
                int i = Near(p);
                return Unit(u[i] * MathF.Cos(angle) + w[i] * MathF.Sin(angle), V.UnitZ);
            }
            // The bundle: tight in the tie, fullest a third of the way down, and drawn in again.
            float Full(float t) => size * (.021f + .065f * Smooth(t / .34f) + .016f * Smooth((t - .3f) / .3f) - .040f * Smooth((t - .62f) / .38f));
            V[] Strand(float angle, float reach, float end, float sway, float phase)
            {
                var path = new V[81];
                for (int k = 0; k < path.Length; k++)
                {
                    float t = k / (path.Length - 1f), at = t * end * fine; int i = Math.Clamp((int)at, 0, fine - 1);
                    float s = t * end, r = Full(s) * reach, a = angle + sway * .5f * MathF.Sin(s * 4.2f + phase) * s;
                    V p = V.Lerp(line[i], line[i + 1], at - i), side = V.Lerp(u[i], u[i + 1], at - i), front = V.Lerp(w[i], w[i + 1], at - i);
                    path[k] = p + side * (MathF.Cos(a) * r + .020f * bk.Curl * MathF.Sin(s * 6.5f + phase) * Smooth((s - .2f) / .5f)) + front * (MathF.Sin(a) * r * .74f);
                    if (t > 0) path[k] = HairGenerator.PushOutsideBody(HairGenerator.PushOutsideSkull(path[k], m, .012f), m, .030f);
                }
                return Ease(path, 3);
            }
            Func<float, Skin> Held(float angle, float end)
            {
                var chain = bones(angle);
                return t => { var k = HairGenerator.SmoothSkinToChain(head, chain, t * end); return new(k.B0, k.W0, k.B1, k.W1, k.B2, k.W2, k.B3, k.W3); };
            }
            float[] ends = [1, .90f, .97f, .84f, .94f, .87f, .99f, .82f, .95f, .89f, .96f];
            // The inside first: a few broad locks that close the gaps.
            for (int i = 0; i < 5; i++)
            {
                float a = MathF.Tau * (i + .3f) / 5, end = .80f + .04f * (i % 3);
                Add(new Lock
                {
                    Path = Strand(a, .45f, end, .3f, i), Out = p => Outward(p, a), Held = Held(a, end), Column = Back + 1 + i % 2, Front = 5, Steps = 34, Round = .6f, Flip = i % 2 == 0,
                    TexV = (t, _) => .05f + .93f * t, Width = t => wide * 1.35f * float.Lerp(.35f, 1, Smooth(t / .22f)) * Taper(t, .42f, 2), Thick = t => thick * 1.4f * Smooth((t + .15f) / .3f) * Taper(t, .5f, 2.2f), Bend = _ => 7
                });
            }
            int big = Math.Clamp(bk.Count * 5 / 8, 8, 11);
            for (int i = 0; i < big; i++)
            {
                float a = MathF.Tau * i / big + .2f, end = 1 - (1 - ends[i % ends.Length]) * (.5f + bk.Vary * 3), phase = i * 1.7f;
                bool over = i % 2 == 1;
                var clump = new Lock
                {
                    Path = Strand(a, over ? 1.08f : .96f, end, .5f, phase), Out = p => Outward(p, a), Held = Held(a, end), Column = Back + (over ? 0 : 1 + i / 2 % 2), Front = 9, Steps = 50, Round = .62f, Flip = MathF.Cos(a) > 0,
                    TexV = (t, _) => .05f + .93f * t,
                    Width = t => wide * (over ? 1.42f : 1.28f) * float.Lerp(.30f, 1, Smooth(t / .24f)) * (1 + .16f * MathF.Sin(t * 5 + phase)) * Taper(t, .40f, 1.9f),
                    Thick = t => thick * float.Lerp(.7f, 1.9f, Smooth(t / .3f)) * Taper(t, .5f, 1.9f), Bend = t => float.Lerp(9, 6, t), Twist = t => .20f * MathF.Sin(t * 5 + phase) * Smooth((t - .2f) / .3f)
                };
                Add(clump);
                foreach (var k in over ? new[] { (From: -.45f, To: .35f, End: .99f, Wide: .52f, Leave: .010f), (From: .55f, To: .05f, End: .93f, Wide: .34f, Leave: -.012f) } : [(From: .35f, To: -.45f, End: .97f, Wide: .44f, Leave: -.010f)])
                {
                    float kw = wide * k.Wide, start = .20f;
                    var path = Ride(clump, k.From, k.To, start, k.End, k.Leave, kw * .10f);
                    var held = Held(a, end);
                    Add(new Lock
                    {
                        Path = path, Out = p => Outward(p, a), Held = t => held(float.Lerp(start, k.End, t)), Column = Medium, Front = 5, Steps = 38, Flip = k.To < k.From, Round = .5f,
                        TexV = (t, _) => .05f + .93f * float.Lerp(start, k.End, t),
                        Width = t => kw * Smooth((t - .02f) / .36f) * Taper(t, .48f, 1.35f), Thick = t => kw * .62f * Smooth(t / .3f) * Taper(t, .5f, 1.4f), Bend = _ => 4
                    });
                }
            }
            // Two loose strands that break the outline.
            foreach (var (a, end) in new[] { (.35f, .80f), (2.7f, .88f) })
                Add(new Lock
                {
                    Path = Strand(a, 1.45f, end, .8f, a * 3), Out = p => Outward(p, a), Held = Held(a, end), Column = Medium, Front = 5, Steps = 60, Round = .8f, TexV = (t, _) => .05f + .93f * t,
                    Width = t => .013f * Smooth((t - .06f) / .25f) * Taper(t, .5f, 1.3f), Thick = t => .012f * Smooth((t - .06f) / .25f) * Taper(t, .5f, 1.4f)
                });
        }
    }
}
