namespace Studio;

// Small, editable scenes. Bake the geometry into ordinary meshes so even older
// editors can reopen the result without needing the generator or its seed.
internal static class IslandBuilder
{
    const int Sectors = 48;

    internal static IReadOnlyList<Prop> Add(Scene scene, int seed, int radius, int trees)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(seed);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(seed, 9999);
        ArgumentOutOfRangeException.ThrowIfLessThan(radius, 4);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(radius, 12);
        ArgumentOutOfRangeException.ThrowIfNegative(trees);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(trees, 12);

        var random = new Random(seed);
        var pieces = new List<(Prop Mesh, string Color)>();
        var slope = new V[Sectors];
        var shore = new V[Sectors];
        var beach = new V[Sectors];
        float phase = random.NextSingle() * MathF.Tau;
        float relief = .1f * radius;
        static V Direction(int i) => new(MathF.Sin(i * MathF.Tau / Sectors), 0, MathF.Cos(i * MathF.Tau / Sectors));
        for (int i = 0; i < Sectors; i++)
        {
            float angle = i * MathF.Tau / Sectors;
            V d = Direction(i);
            float size = radius * (1 + .075f * MathF.Sin(3 * angle + phase)
                + .05f * MathF.Cos(5 * angle - phase) + .045f * (random.NextSingle() - .5f));
            float ridge = (.5f - .5f * d.Z) * (.6f + .28f * MathF.Sin(4 * angle + phase) + .22f * random.NextSingle());
            slope[i] = d * (.65f * size) + V.UnitY * (ridge * relief);
            shore[i] = d * (.82f * size) + V.UnitY * (ridge * relief * .35f - .075f);
            beach[i] = d * size - V.UnitY * .38f;
        }

        // Nested solids overlap below the visible surface. The flat clearing
        // leaves room for the feet and the first steps of an animation.
        V Flat(int i) => Direction(i) * Math.Max(1.42f, .32f * radius);
        var meadow = Solid("Meadow", 0, -.54f, Flat, i => slope[i], i => shore[i],
            i => V.Lerp(shore[i], beach[i], .28f) - V.UnitY * .26f);
        pieces.Add((meadow, "85BF68"));
        pieces.Add((Solid("Sand", -.18f, -.64f,
            i => shore[i] - V.UnitY * .08f, i => beach[i],
            i => beach[i] * 1.045f - V.UnitY * .14f), "F8CE8D"));
        // Two narrow water bands follow the irregular coastline.
        V Tide(int i, float factor, float level) => (beach[i] with { Y = 0 }) * factor + V.UnitY * level;
        pieces.Add((Solid("Foam", -.415f, -.56f,
            i => Tide(i, 1.026f + .006f * MathF.Sin(i * MathF.Tau / 6), -.415f)), "D7FFF5"));
        pieces.Add((Solid("Shallows", -.428f, -.60f,
            i => Tide(i, 1.073f, -.428f)), "74E0CD"));
        pieces.Add((Solid("Lagoon", -.44f, -.82f,
            i => Direction(i) * (radius * 1.25f) - V.UnitY * .44f,
            i => Direction(i) * (radius * 1.26f) - V.UnitY * .53f), "39BFC2"));

        // Pick actual surface vertices. Keep a sightline open from the front.
        // Sample without replacement, with a stable order as the count grows.
        int[] sites = Enumerable.Range(0, 12).Select(j => 7 + j * 3).ToArray();
        random.Shuffle(sites);
        for (int j = 0; j < trees; j++)
        {
            int i = sites[j];
            float height = Math.Min(radius * .41f, 1.9f + 1.3f * random.NextSingle());
            pieces.AddRange(IslandScenery.Tree(slope[i], height, random.Next(100000)));
        }
        var stones = new Random(seed + 10000);
        for (int j = 0; j < 8; j++)
        {
            int i = j * 6 + stones.Next(4);
            pieces.AddRange(IslandScenery.Rock(beach[i], .27f + .44f * stones.NextSingle(), stones.Next(100000)));
        }

        var names = scene.Props.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (mesh, _) in pieces)
        {
            mesh.Check();
            string stem = mesh.Name.Replace(" ", "-");
            mesh.Name = stem;
            for (int n = 2; !names.Add(mesh.Name); n++) mesh.Name = $"{stem}-{n}";
        }
        foreach (var (mesh, color) in pieces)
        {
            scene.Props.Add(mesh);
            scene.Colors.Add(mesh.Id, color);
        }
        return pieces.Select(p => p.Mesh).ToArray();
    }

    // Rings run clockwise viewed from below. Share all edges, including the
    // closing seam and underside, for sculpting and subdivision.
    static Prop Solid(string name, float top, float bottom, params Func<int, V>[] rings)
    {
        var mesh = new Prop { Name = name, Points = [V.UnitY * top, V.UnitY * bottom] };
        foreach (var ring in rings)
            for (int i = 0; i < Sectors; i++) mesh.Points.Add(ring(i));
        int last = mesh.Points.Count - Sectors;
        for (int i = 0; i < Sectors; i++)
        {
            V edge = mesh.Points[last + i];
            mesh.Points.Add(new V(edge.X, bottom, edge.Z));
        }
        for (int i = 0; i < Sectors; i++)
        {
            int next = (i + 1) % Sectors;
            mesh.Faces.Add([0, 2 + i, 2 + next]);
            for (int k = 2; k < last; k += Sectors)
            {
                mesh.Faces.Add([k + i, k + Sectors + i, k + Sectors + next]);
                mesh.Faces.Add([k + i, k + Sectors + next, k + next]);
            }
            mesh.Faces.Add([last + i, last + i + Sectors, last + next + Sectors]);
            mesh.Faces.Add([last + i, last + next + Sectors, last + next]);
            mesh.Faces.Add([1, last + next + Sectors, last + i + Sectors]);
        }
        return mesh;
    }
}
