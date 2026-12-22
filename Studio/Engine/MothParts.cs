namespace Studio;

/// <summary>
/// Winged and night-sky ornaments: luna moth wings, feathered antennae, a fluffy
/// collar and a crescent moon for the hair.
/// </summary>
internal static class MothParts
{
    readonly record struct Shape(Vector2[] Upper, Vector2[] Lower);

    // Outlines in metres for the character's left side: x goes outward, y goes up.
    static readonly Shape Fore = new(
        [new(0, .01f), new(.10f, .115f), new(.23f, .215f), new(.37f, .255f), new(.455f, .215f)],
        [new(0, -.05f), new(.11f, -.055f), new(.23f, -.035f), new(.35f, .055f), new(.455f, .215f)]);
    static readonly Shape Hind = new(
        [new(0, -.01f), new(.13f, .005f), new(.25f, -.045f), new(.285f, -.17f), new(.225f, -.30f), new(.205f, -.42f), new(.255f, -.56f), new(.285f, -.63f)],
        [new(0, -.05f), new(.025f, -.13f), new(.065f, -.215f), new(.115f, -.285f), new(.150f, -.34f), new(.165f, -.44f), new(.205f, -.57f), new(.285f, -.63f)]);

    static Vector2 Along(Vector2[] p, float t)
    {
        float f = Math.Clamp(t, 0, 1) * (p.Length - 1);
        int i = Math.Min(p.Length - 2, (int)f);
        Vector2 a = p[Math.Max(0, i - 1)], b = p[i], c = p[i + 1], d = p[Math.Min(p.Length - 1, i + 2)];
        f -= i;
        return .5f * (2 * b + (c - a) * f + (2 * a - 5 * b + 4 * c - d) * f * f + (3 * b - a - 3 * c + d) * f * f * f);
    }

    static Vector2 At(Shape s, float t, float v) => Vector2.Lerp(Along(s.Upper, t), Along(s.Lower, t), v);

    public static void BuildWings(Rig rig, AccessorySpec spec, BodyMetrics m)
    {
        const string parent = "upperChest";
        float scale = Math.Clamp(spec.Length / .22f, .5f, 1.6f);
        float y = float.Lerp(m.ChestY, m.UpperChestY, .75f);
        var skin = rig.Parts.Single(p => p.Name == "skin_body");
        float back = skin.Vertices.Where(p => MathF.Abs(p.X) < .05f && MathF.Abs(p.Y - y) < .02f).Select(p => p.Z).DefaultIfEmpty(m.BackSpineZ - .06f).Min();
        var mb = new MeshBuilder();
        foreach (int side in new[] { 1, -1 })
        {
            string tag = side > 0 ? "L" : "R";
            Wing(Fore, "fore", new(side * .022f, y + .012f, back - .004f), V.Normalize(new(side * .90f, 0, -.44f)), 2, .58f, .10f, 14, 0);
            Wing(Hind, "hind", new(side * .020f, y - .004f, back + .001f), V.Normalize(new(side * .84f, 0, -.54f)), 4, .42f, .22f, 26, .5f);

            void Wing(Shape shape, string name, V root, V outward, int joints, float stiffness, float gravity, float angle, float half)
            {
                // Wings cup gently away from the back, the way a resting moth holds them.
                V behind = V.Normalize(V.Cross(outward, V.UnitY) * side);
                if (behind.Z > 0) behind = -behind;
                V Place(Vector2 p) => root + (outward * p.X + V.UnitY * p.Y + behind * (.35f * p.X * p.X - .05f * p.Y * p.Y)) * scale;

                var bones = new int[joints];
                var names = new string[joints];
                string above = parent;
                V aboveAt = m.Bone(parent);
                for (int i = 0; i < joints; i++)
                {
                    V at = Place(i == 0 ? default : At(shape, (float)i / joints, .5f));
                    names[i] = $"wing_{name}_{tag}_{i}";
                    bones[i] = rig.Base.Count;
                    rig.Base.Add(new Joint(names[i], above, at - aboveAt));
                    rig.Rest[names[i]] = at;
                    above = names[i];
                    aboveAt = at;
                }
                rig.Springs.Add(new SpringChain { Name = $"wing_{name}_{tag}", Bones = names, Stiffness = stiffness, Drag = .34f, Gravity = gravity, Radius = .012f, MaxAngle = angle });

                const int rows = 36, columns = 10;
                int first = mb.Vertices.Count;
                for (int r = 0; r <= rows; r++)
                    for (int c = 0; c <= columns; c++)
                    {
                        float t = (float)r / rows, v = (float)c / columns;
                        float along = Math.Clamp(t * joints - .5f, 0, joints - 1);
                        int b = Math.Min(joints - 2, (int)along);
                        mb.AddVertex(Place(At(shape, t, v)), -behind, new(t, half + .004f + v * .492f), bones[b], 1 - (along - b), bones[b + 1], along - b);
                    }
                for (int r = 0; r < rows; r++)
                    for (int c = 0; c < columns; c++)
                    {
                        int a = first + r * (columns + 1) + c, d = a + columns + 1;
                        if (side > 0) mb.AddQuad(a, a + 1, d + 1, d);
                        else mb.AddQuad(a, d, d + 1, a + 1);
                    }
            }
        }
        int main = RecipeColor.Parse(spec.Color, 0xBFE8C8);
        var (pixels, w, h) = Paint(main, RecipeColor.Parse(spec.TrimColor, 0x6E2438), RecipeColor.Parse(spec.InnerColor, 0xF6EFD8), RecipeColor.Parse(spec.AccentColor, 0xF0A0A8));
        var style = new MaterialStyle { Roughness = .62f, Specular = .12f, Sheen = .4f, SheenColor = 0xFFFFFF, Iridescence = spec.Iridescence, Rim = .3f, Emissive = .1f, ShadowTint = RecipeColor.Scale(main, .72f), Outline = false };
        rig.Parts.Add(mb.ToSurface("acc_moth_wings", "Accessories", 0xffffff, style, pixels, w, h, twoSided: true, recomputeNormals: true));
    }

    static (int[] Pixels, int W, int H) Paint(int main, int edge, int cream, int blush)
    {
        const int w = 1024, h = 1024;
        var pixels = new int[w * h];
        for (int y = 0; y < h; y++)
        {
            bool hind = y >= h / 2;
            var shape = hind ? Hind : Fore;
            float v = Math.Clamp(((y % (h / 2)) / (h / 2f) - .008f) / .984f, 0, 1);
            Vector2 eye = hind ? new(.165f, -.125f) : new(.225f, .085f);
            float eyeSize = hind ? .034f : .026f;
            for (int x = 0; x < w; x++)
            {
                float t = x / (w - 1f);
                Vector2 p = At(shape, t, v), up = Along(shape.Upper, t), low = Along(shape.Lower, t);
                float fromUp = Vector2.Distance(p, up), fromLow = Vector2.Distance(p, low);
                // Cream fluff by the body fades into the wing's own colour.
                int c = Mix(cream, main, Step(.03f, .15f, p.Length()));
                if (hind) c = Mix(c, cream, .55f * Step(.34f, .60f, -p.Y));
                // Veins fan from the root and stop short of the rim.
                float vein = MathF.Abs(MathF.IEEERemainder(v * 5f, 1f)) / 5f * MathF.Max(.02f, Vector2.Distance(up, low));
                c = Mix(c, RecipeColor.Scale(main, .80f), .55f * (1 - Step(.0006f, .0022f, vein)) * Step(.05f, .16f, t) * (1 - Step(.80f, .95f, t)));
                // A soft wavy band crosses the wing just inside its outer edge.
                float band = MathF.Abs(t - (hind ? .50f : .80f) - .02f * MathF.Sin(v * MathF.PI));
                c = Mix(c, blush, .42f * (1 - Step(.004f, .020f, band)));
                float rim = hind ? .0045f : .011f * (1 - .45f * t);
                c = Mix(edge, c, Step(rim * .8f, rim, fromUp));
                c = Mix(edge, c, Step(.0024f, .0034f, fromLow));
                float d = Vector2.Distance(p, eye) / eyeSize;
                if (d < 1.05f)
                {
                    c = Mix(edge, c, Step(.94f, 1.02f, d));
                    c = Mix(cream, c, Step(.76f, .84f, d));
                    c = Mix(blush, c, Step(.52f, .60f, d));
                    // The dark centre is a crescent, so the wing markings are little moons.
                    float moon = MathF.Max(d - .46f, .40f - Vector2.Distance(p, eye + new Vector2(.30f, .16f) * eyeSize) / eyeSize);
                    c = Mix(edge, c, Step(-.04f, .04f, moon));
                }
                pixels[y * w + x] = RecipeColor.WithAlpha(c, 255);
            }
        }
        return (pixels, w, h);
    }

    static float Step(float a, float b, float x)
    {
        x = Math.Clamp((x - a) / (b - a), 0, 1);
        return x * x * (3 - 2 * x);
    }

    static int Mix(int a, int b, float t)
    {
        int C(int shift) => (int)MathF.Round(float.Lerp((a >> shift) & 255, (b >> shift) & 255, t)) << shift;
        return C(16) | C(8) | C(0);
    }

    public static void BuildAntennae(Rig rig, AccessorySpec spec, BodyMetrics m)
    {
        float length = Math.Clamp(spec.Length, .10f, .30f), width = Math.Clamp(spec.Width, .015f, .06f);
        var stem = new MeshBuilder();
        var plume = new MeshBuilder();
        foreach (int side in new[] { 1, -1 })
        {
            string tag = side > 0 ? "L" : "R";
            V root = new(side * .034f, m.CrownY - .004f, m.SkullCenter.Z + m.SkullRz * .42f);
            V middle = root + V.Normalize(new(side * .42f, .86f, .30f)) * length * .62f;
            V tip = middle + V.Normalize(new(side * .92f, .16f, .30f)) * length * .55f;
            V Curve(float t) => (1 - t) * (1 - t) * root + 2 * t * (1 - t) * middle + t * t * tip;
            int[] bones = [rig.Base.Count, rig.Base.Count + 1];
            string[] names = [$"antenna_{tag}_0", $"antenna_{tag}_1"];
            V half = Curve(.5f);
            rig.Base.Add(new Joint(names[0], "head", root - m.Bone("head")));
            rig.Base.Add(new Joint(names[1], names[0], half - root));
            rig.Rest[names[0]] = root;
            rig.Rest[names[1]] = half;
            rig.Springs.Add(new SpringChain { Name = $"antenna_{tag}", Bones = names, Stiffness = .42f, Drag = .26f, Gravity = .08f, Radius = .01f, MaxAngle = 26 });

            V Tangent(float t) => V.Normalize(Curve(MathF.Min(1, t + .02f)) - Curve(MathF.Max(0, t - .02f)));
            float Second(float t) => Step(.25f, .75f, t);
            Tube(stem, 20, 6, t => (Curve(t), Tangent(t), .0030f * (1 - .6f * t)), t => (bones[0], bones[1], Second(t)));
            // Feathered like a real moth's: barbs on both sides, longest a third of the way up.
            const int barbs = 15;
            for (int i = 0; i < barbs; i++)
            {
                float t = .10f + .88f * i / (barbs - 1f);
                float reach = width * MathF.Pow(MathF.Sin(MathF.PI * MathF.Pow(.06f + .92f * (t - .10f) / .88f, .72f)), .8f);
                V along = Tangent(t), across = V.Normalize(V.Cross(along, V.UnitZ));
                foreach (int way in new[] { 1, -1 })
                {
                    V a = Curve(t), b = a + (across * way * .86f + along * .50f) * reach + V.UnitZ * reach * .12f;
                    V bend = (a + b) / 2 + along * -.12f * reach;
                    Tube(plume, 5, 5, q => { V p = (1 - q) * (1 - q) * a + 2 * q * (1 - q) * bend + q * q * b; return (p, V.Normalize(b - a), .0036f * MathF.Sqrt(MathF.Max(.02f, 1 - q * q))); },
                        _ => (bones[0], bones[1], Second(t)));
                }
            }
        }
        int main = RecipeColor.Parse(spec.Color, 0xF6EFD8), dark = RecipeColor.Parse(spec.InnerColor ?? spec.Color, 0x6E2438);
        rig.Parts.Add(stem.ToSurface("acc_antennae_stem", "Accessories", dark, new() { Roughness = .5f, Specular = .2f, Rim = .3f, ShadowTint = RecipeColor.Scale(dark, .6f) }, recomputeNormals: true));
        rig.Parts.Add(plume.ToSurface("acc_antennae", "Accessories", main, new() { Roughness = .8f, Specular = .08f, Sheen = .5f, Rim = .4f, ShadowTint = RecipeColor.Scale(main, .74f), Outline = false }, recomputeNormals: true));
    }

    /// <summary>Overlapping tufts of down round the neck and over the collarbones.</summary>
    public static void BuildFluffCollar(Rig rig, AccessorySpec spec, BodyMetrics m)
    {
        float size = Math.Clamp(spec.Width / .015f, .6f, 1.6f);
        int neck = m.BoneIdx("neck"), chest = m.BoneIdx("upperChest");
        var ring = FittedBand.Neck(rig, m, m.Bone("neck").Y + .012f);
        var mb = new MeshBuilder();
        var rng = new Random(7);
        for (int row = 0; row < 4; row++)
        {
            int count = 26 - row * 2;
            for (int i = 0; i < count; i++)
            {
                float a = MathF.Tau * (i + row * .5f) / count + (rng.NextSingle() - .5f) * .10f;
                V dir = ring.Out(a), from = ring.At(a) - dir * .010f + V.UnitY * (.012f - (3 - row) * .008f);
                float long_ = size * (.082f - row * .012f) * (.82f + .36f * rng.NextSingle());
                V to = from + dir * long_ * (.78f + row * .05f) + V.UnitY * long_ * (-.58f + row * .27f);
                V lift = (from + to) / 2 + V.UnitY * long_ * .24f;
                Tube(mb, 7, 8, q => { V p = (1 - q) * (1 - q) * from + 2 * q * (1 - q) * lift + q * q * to; V d = V.Normalize(2 * (1 - q) * (lift - from) + 2 * q * (to - lift)); return (p, d, size * .0145f * MathF.Max(.02f, MathF.Sin(MathF.PI * (.20f + .80f * MathF.Pow(q, .75f))))); },
                    q => (neck, chest, .45f + .45f * q));
            }
        }
        int main = RecipeColor.Parse(spec.Color, 0xF6EFD8);
        rig.Parts.Add(mb.ToSurface("acc_fluff_collar", "Accessories", main, new() { Roughness = .86f, Specular = .06f, Sheen = .6f, SheenColor = 0xFFFFFF, Rim = .45f, ShadowTint = RecipeColor.Scale(main, .78f) }, recomputeNormals: true));
    }

    /// <summary>A crescent worn on one side of the hair, with a star hanging inside it.</summary>
    public static void BuildMoonPin(Rig rig, AccessorySpec spec, BodyMetrics m)
    {
        var (centre, outward, up, across, head, r) = OnHair(rig, spec, m);
        var mb = new MeshBuilder();
        const int rings = 32, sides = 10;
        int first = mb.Vertices.Count;
        for (int i = 0; i <= rings; i++)
        {
            float t = (float)i / rings, a = float.Lerp(-2.45f, 2.45f, t) + 2.75f, fat = MathF.Pow(MathF.Max(.0001f, MathF.Sin(MathF.PI * t)), .8f);
            V spoke = across * MathF.Cos(a) + up * MathF.Sin(a), middle = centre + spoke * r * (1 - .17f * fat);
            for (int j = 0; j < sides; j++)
            {
                float b = MathF.Tau * j / sides;
                V n = spoke * MathF.Cos(b) + outward * MathF.Sin(b);
                mb.AddVertex(middle + spoke * MathF.Cos(b) * r * .20f * fat + outward * MathF.Sin(b) * r * .11f * fat, n, new((float)j / sides, t), head);
            }
        }
        Stitch(mb, first, rings, sides);
        // A faceted five-point star.
        V hang = centre + across * r * .22f + up * r * .10f;
        int f = mb.AddVertex(hang + outward * r * .13f, outward, default, head), bk = mb.AddVertex(hang - outward * r * .10f, -outward, default, head);
        var rim = Enumerable.Range(0, 10).Select(i =>
        {
            float a = MathF.PI / 2 + i * MathF.PI / 5;
            V d = across * MathF.Cos(a) + up * MathF.Sin(a);
            return mb.AddVertex(hang + d * r * (i % 2 == 0 ? .42f : .18f), d, default, head);
        }).ToArray();
        for (int i = 0; i < 10; i++)
        {
            mb.AddTri(f, rim[i], rim[(i + 1) % 10]);
            mb.AddTri(bk, rim[(i + 1) % 10], rim[i]);
        }
        int gold = RecipeColor.Parse(spec.Color, 0xF0C869);
        rig.Parts.Add(mb.ToSurface("acc_moon_pin", "Accessories", gold, new() { Roughness = .2f, Specular = .95f, Metallic = .85f, Rim = .5f, ShadowTint = RecipeColor.Scale(gold, .62f) }, twoSided: true, recomputeNormals: true));
    }

    /// <summary>A small sun with twelve rays, worn on one side of the hair.</summary>
    public static void BuildSunPin(Rig rig, AccessorySpec spec, BodyMetrics m)
    {
        var (centre, outward, up, across, head, r) = OnHair(rig, spec, m);
        var mb = new MeshBuilder();
        mb.AddSphere(centre + outward * r * .06f, r * .40f, r * .40f, r * .40f, 12, 18, head);
        for (int i = 0; i < 12; i++)
        {
            float a = i * MathF.PI / 6;
            V d = across * MathF.Cos(a) + up * MathF.Sin(a);
            mb.AddCone(centre + d * r * .34f, centre + d * r * (i % 2 == 0 ? 1f : .74f), r * .13f, 6, head);
        }
        int gold = RecipeColor.Parse(spec.Color, 0xF0C869);
        rig.Parts.Add(mb.ToSurface("acc_sun_pin", "Accessories", gold, new() { Roughness = .2f, Specular = .95f, Metallic = .85f, Rim = .5f, ShadowTint = RecipeColor.Scale(gold, .62f) }));
    }

    /// <summary>A small wooden lyre slung across the back, its horns showing above one shoulder.</summary>
    // A strap drawn tight from one shoulder to the opposite hip: the outline of the body where a slanted slice cuts it.
    static void BuildLyreStrap(Rig rig, AccessorySpec spec, BodyMetrics m, int shoulder)
    {
        const float half = .011f, gap = .004f;
        V high = new(shoulder * .085f, m.NeckY - .03f, m.BackSpineZ), low = new(-shoulder * m.WaistRadiusX, m.HipsY + .09f, m.BackSpineZ);
        V along = V.Normalize(high - low), across = V.Cross(along, V.UnitZ);
        var arms = m.BoneIndices.Where(b => b.Key.Contains("Arm") || b.Key.Contains("Hand")).Select(b => b.Value).ToHashSet();
        var points = new List<Vector2>();
        foreach (var part in rig.Parts.Where(p => p.Name is "skin_body" or "outfit_corset" or "outfit_top"))
            foreach (float shift in new[] { -half, 0, half })
                for (int i = 0; i < part.Indices.Length; i += 3)
                    for (int e = 0; e < 3; e++)
                    {
                        int ia = part.Indices[i + e], ib = part.Indices[i + (e + 1) % 3];
                        V a = part.Vertices[ia] - low, b = part.Vertices[ib] - low;
                        float da = V.Dot(a, across) - shift, db = V.Dot(b, across) - shift;
                        if (da > 0 == db > 0 || BodyMetrics.BoneWeightSum(part, ia, arms) > .3f) continue;
                        V hit = V.Lerp(a, b, da / (da - db));
                        points.Add(new(V.Dot(hit, along), hit.Z));
                    }
        if (points.Count < 8) return;
        var sorted = points.Distinct().OrderBy(p => p.X).ThenBy(p => p.Y).ToArray();
        List<Vector2> Side(IEnumerable<Vector2> from)
        {
            var line = new List<Vector2>();
            foreach (var p in from)
            {
                while (line.Count > 1 && (line[^1].X - line[^2].X) * (p.Y - line[^2].Y) - (line[^1].Y - line[^2].Y) * (p.X - line[^2].X) <= 0) line.RemoveAt(line.Count - 1);
                line.Add(p);
            }
            line.RemoveAt(line.Count - 1);
            return line;
        }
        var ring = Side(sorted).Concat(Side(sorted.Reverse())).ToArray();
        float total = 0;
        for (int i = 0; i < ring.Length; i++) total += Vector2.Distance(ring[i], ring[(i + 1) % ring.Length]);
        const int steps = 72;
        var even = new Vector2[steps];
        int at = 0;
        float done = 0;
        for (int k = 0; k < steps; k++)
        {
            float want = total * k / steps, length;
            while (done + (length = Vector2.Distance(ring[at], ring[(at + 1) % ring.Length])) < want && at < ring.Length - 1) { done += length; at++; }
            even[k] = Vector2.Lerp(ring[at], ring[(at + 1) % ring.Length], Math.Clamp((want - done) / MathF.Max(1e-6f, length), 0, 1));
        }
        var strap = new MeshBuilder();
        int bone = m.BoneIdx("upperChest");
        for (int k = 0; k <= steps; k++)
        {
            Vector2 p = even[k % steps], t = Vector2.Normalize(even[(k + 1) % steps] - even[(k + steps - 1) % steps]);
            V outward = along * t.Y - V.UnitZ * t.X, centre = low + along * p.X + V.UnitZ * p.Y;
            V[] corner = [centre + outward * (gap + .003f) - across * half, centre + outward * (gap + .003f) + across * half, centre + outward * (gap * .3f) + across * half, centre + outward * (gap * .3f) - across * half];
            for (int j = 0; j < 4; j++) strap.AddVertex(corner[j], j < 2 ? outward : -outward, new Vector2(j is 1 or 2 ? 1 : 0, (float)k / steps), bone);
        }
        for (int k = 0; k < steps; k++)
            for (int j = 0; j < 4; j++)
                strap.AddQuad(k * 4 + j, k * 4 + 4 + j, k * 4 + 4 + (j + 1) % 4, k * 4 + (j + 1) % 4);
        int leather = RecipeColor.Scale(RecipeColor.Parse(spec.Color, 0x8A4F30), .38f);
        var surface = strap.ToSurface("acc_lyre_strap", "Accessories", leather, new() { Roughness = .6f, Specular = .2f, Rim = .3f, ShadowTint = RecipeColor.Scale(leather, .6f) }, twoSided: true, recomputeNormals: true);
        GarmentGenerator.CopyNearestSkinWeights(surface, rig.Parts.Single(p => p.Name == "skin_body"));
        rig.Parts.Add(surface);
    }

    public static void BuildLyre(Rig rig, AccessorySpec spec, BodyMetrics m)
    {
        float r = Math.Clamp(spec.Length, .20f, .60f) / 2;
        int bone = m.BoneIdx("upperChest"), side = spec.Side == "right" ? -1 : 1;
        float y = float.Lerp(m.ChestY, m.UpperChestY, .5f);
        float back = rig.Parts.Where(p => p.Name == "skin_body" || p.Name.StartsWith("outfit_")).SelectMany(p => p.Vertices)
            .Where(p => MathF.Abs(p.X) < .10f && MathF.Abs(p.Y - y) < r * .8f).Select(p => p.Z).DefaultIfEmpty(m.BackSpineZ - .07f).Min();
        V centre = new(side * r * .22f, y - r * .22f, back - r * .16f), up = V.Normalize(new(side * .62f, 1, 0)), across = V.Cross(up, V.UnitZ);
        V At(float x, float h, float z = 0) => centre + (across * x + up * h + V.UnitZ * z) * r;
        var wood = new MeshBuilder();
        var metal = new MeshBuilder();
        void Rod(MeshBuilder mb, V[] p, float from, float to, int rings = 22, float swell = 0) => Tube(mb, rings, 10, t =>
        {
            V Point(float q)
            {
                float f = Math.Clamp(q, 0, 1) * (p.Length - 1);
                int i = Math.Min(p.Length - 2, (int)f);
                V a = p[Math.Max(0, i - 1)], b = p[i], c = p[i + 1], d = p[Math.Min(p.Length - 1, i + 2)];
                f -= i;
                return .5f * (2 * b + (c - a) * f + (2 * a - 5 * b + 4 * c - d) * f * f + (3 * b - a - 3 * c + d) * f * f * f);
            }
            return (Point(t), V.Normalize(Point(t + .02f) - Point(t - .02f)), r * MathF.Max(.001f, float.Lerp(from, to, t) + swell * MathF.Sin(MathF.PI * t)));
        }, _ => (bone, bone, 0));

        // A shallow rounded sound box, two horned arms and a crossbar.
        wood.AddSphere(At(0, -.62f), r * .46f, r * .38f, r * .15f, 14, 22, bone);
        foreach (int s in new[] { 1, -1 })
        {
            Rod(wood, [At(s * .28f, -.55f), At(s * .56f, -.18f), At(s * .50f, .30f), At(s * .40f, .66f), At(s * .56f, .98f), At(s * .74f, .92f)], .085f, .035f, 34, .02f);
            metal.AddSphere(At(s * .74f, .92f), r * .06f, r * .06f, r * .06f, 8, 10, bone);
        }
        Rod(wood, [At(-.56f, .62f), At(0, .66f), At(.56f, .62f)], .05f, .05f);
        for (int i = 0; i < 5; i++)
        {
            float x = (i - 2) * .11f;
            Rod(metal, [At(x, .64f, -.05f), At(x * .8f, -.62f, -.17f)], .010f, .010f, 1);
            metal.AddSphere(At(x, .65f, -.04f), r * .028f, r * .028f, r * .028f, 6, 8, bone);
        }
        Rod(metal, [At(-.22f, -.70f, -.16f), At(.22f, -.70f, -.16f)], .025f, .025f, 2);
        BuildLyreStrap(rig, spec, m, -side);
        int brown = RecipeColor.Parse(spec.Color, 0x8A4F30), gold = RecipeColor.Parse(spec.MetalColor ?? "#E9B95A", 0xE9B95A);
        rig.Parts.Add(wood.ToSurface("acc_lyre", "Accessories", brown, new() { Roughness = .4f, Specular = .35f, Rim = .35f, ShadowTint = RecipeColor.Scale(brown, .6f) }, recomputeNormals: true));
        rig.Parts.Add(metal.ToSurface("acc_lyre_strings", "Accessories", gold, new() { Roughness = .2f, Specular = .9f, Metallic = .85f, Rim = .5f, ShadowTint = RecipeColor.Scale(gold, .62f), Outline = false }, recomputeNormals: true));
    }

    // Sit on whatever hair is there, not on a guessed distance from the skull.
    static (V Centre, V Outward, V Up, V Across, int Head, float Radius) OnHair(Rig rig, AccessorySpec spec, BodyMetrics m)
    {
        int side = spec.Side == "right" ? -1 : 1;
        float r = Math.Clamp(spec.Radius, .025f, .09f);
        V outward = V.Normalize(new(side * .78f, .20f, .60f));
        V up = V.Normalize(V.UnitY - outward * V.Dot(V.UnitY, outward));
        V eye = new(m.SkullCenter.X, m.SkullCenter.Y + m.SkullRy * .40f, m.SkullCenter.Z);
        float reach = rig.Parts.Where(p => p.MaterialGroup == "Hair").SelectMany(p => p.Vertices)
            .Where(p => V.Dot(p - eye, outward) > 0 && V.Cross(p - eye, outward).Length() < r * .8f).Select(p => V.Dot(p - eye, outward)).DefaultIfEmpty(m.SkullRx + .03f).Max();
        return (eye + outward * (reach + .004f), outward, up, V.Cross(up, outward) * side, m.BoneIdx("head"), r);
    }

    static void Tube(MeshBuilder mb, int rings, int sides, Func<float, (V At, V Along, float Radius)> path, Func<float, (int A, int B, float Second)> skin)
    {
        int first = mb.Vertices.Count;
        for (int i = 0; i <= rings; i++)
        {
            float t = (float)i / rings;
            var (at, along, radius) = path(t);
            V x = V.Cross(along, MathF.Abs(along.Y) > .9f ? V.UnitX : V.UnitY);
            x = V.Normalize(x);
            V z = V.Cross(x, along);
            var (a, b, second) = skin(t);
            for (int j = 0; j < sides; j++)
            {
                float turn = MathF.Tau * j / sides;
                V n = x * MathF.Cos(turn) + z * MathF.Sin(turn);
                mb.AddVertex(at + n * radius, n, new((float)j / sides, t), a, 1 - second, b, second);
            }
        }
        Stitch(mb, first, rings, sides);
    }

    // Each triangle is turned to face the way its corners' normals do.
    static void Stitch(MeshBuilder mb, int first, int rings, int sides)
    {
        for (int i = 0; i < rings; i++)
            for (int j = 0; j < sides; j++)
            {
                int a = first + i * sides + j, b = first + i * sides + (j + 1) % sides, c = b + sides, d = a + sides;
                V face = V.Cross(mb.Vertices[c] - mb.Vertices[a], mb.Vertices[d] - mb.Vertices[b]);
                if (V.Dot(face, mb.Normals[a] + mb.Normals[c]) > 0) mb.AddQuad(a, b, c, d);
                else mb.AddQuad(a, d, c, b);
            }
    }
}
