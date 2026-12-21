namespace Studio;

internal static class IslandScenery
{
    internal static IEnumerable<(Prop Mesh, string Color)> Tree(V root, float height, int variant)
    {
        var rng = new Random(variant);
        float phase = rng.NextSingle() * MathF.Tau;
        float spread = .225f + .045f * rng.NextSingle();
        var (shade, sun) = (variant % 3) switch
        {
            0 => ("165950", "30966B"),
            1 => ("1C615B", "36A389"),
            _ => ("245D45", "599C58")
        };

        V Axis(float y) => root + V.UnitY * (height * y);
        V Bark(int i, float y, float radius) => Axis(y) + height * radius * Radial(phase + i * MathF.Tau / 8);
        yield return (Solid("Cedar trunk", 8, root, Axis(.42f),
            i => Bark(i, 0, .063f), i => Bark(i, .09f, .041f), i => Bark(i, .42f, .029f)), "895034");

        // Alternate long, drooping branch tips with short ones. Stagger the two skirts.
        Prop Tier(string name, float start, float tip, float radius, float angle)
        {
            V Branch(int i, float rise, float reach)
            {
                bool longTip = i % 2 == 0;
                float y = start + (tip - start) * (rise + (longTip ? 0 : .07f));
                float r = radius * reach * (longTip ? 1 : .78f);
                return Axis(y) + height * r * Radial(angle + i * MathF.Tau / 14);
            }
            return Solid(name, 14, Axis(start + .04f), Axis(tip),
                i => Branch(i, 0, 1), i => Branch(i, .29f, .63f), i => Branch(i, .63f, .32f));
        }

        yield return (Tier("Cedar boughs", .235f, .73f, spread, phase), shade);
        yield return (Tier("Cedar crown", .51f, 1, spread * .75f, phase + MathF.PI / 7), sun);
    }

    internal static IEnumerable<(Prop Mesh, string Color)> Rock(V root, float height, int variant)
    {
        var rng = new Random(variant);
        int sides = rng.Next(6, 10);
        V along = Radial(rng.NextSingle() * MathF.Tau);
        V across = V.Cross(along, V.UnitY);
        float width = .88f + .32f * rng.NextSingle();
        V Rim(int i, float y, float radius, float tilt)
        {
            V dir = Radial(i * MathF.Tau / sides);
            V offset = along * (width * dir.X) + across * (.72f * dir.Z);
            float r = radius * (.84f + .16f * rng.NextSingle());
            return root + height * (offset * r + V.UnitY * (y + dir.X * tilt));
        }

        string color = (variant % 3) switch { 0 => "798694", 1 => "928C85", _ => "687D83" };
        yield return (Solid("Island rock", sides, root, root + height * V.UnitY,
            i => Rim(i, 0, .84f, 0), i => Rim(i, .35f, 1, .09f), i => Rim(i, .84f, .62f, .12f)), color);
    }

    static V Radial(float angle) => new(MathF.Cos(angle), 0, MathF.Sin(angle));

    // Rings run from +X toward +Z, clockwise from above. Share indices across every seam.
    static Prop Solid(string name, int sides, V bottom, V top, params Func<int, V>[] rings)
    {
        var mesh = new Prop { Name = name, Points = [bottom, top] };
        foreach (var ring in rings)
            for (int i = 0; i < sides; i++) mesh.Points.Add(ring(i));

        for (int i = 0; i < sides; i++)
        {
            int a = 2 + i, b = 2 + (i + 1) % sides;
            mesh.Faces.Add([0, a, b]);
            for (int row = 1; row < rings.Length; row++)
            {
                mesh.Faces.Add([a, a + sides, b]);
                mesh.Faces.Add([b, a + sides, b + sides]);
                a += sides;
                b += sides;
            }
            mesh.Faces.Add([1, b, a]);
        }
        return mesh;
    }
}
