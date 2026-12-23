namespace Studio;

// A study borrows the posed surfaces for one synchronous draw. No re-posing, material
// overrides on the live model, or temporary changes to the artist's scene or camera.
internal static class ModelStudy
{
    static bool Skin(Surface part) => part.Name is "face_skin" or "skin_face" or "skin" or "skin_body" or "body_skin";

    internal static bool Available(Rig rig) => rig.World.ContainsKey("head") && rig.Parts.Any(Skin);

    internal static (int[] Pixels, int Width, int Height) Render(Scene source, Rig rig, string kind, int size = 384)
    {
        if (kind is not ("profile" or "clay" or "mesh" or "styled" or "light"))
            throw new ArgumentException("Choose profile, clay, mesh, styled or light.");
        if (size is < 128 or > 768) throw new ArgumentException("Choose a panel size from 128 to 768.");
        if (!Available(rig)) throw new InvalidOperationException("Open a character to study its face.");
        var head = rig.World["head"];
        if (!M.Decompose(head, out _, out var rotation, out _))
            throw new InvalidOperationException("Reset the head pose to study this character.");
        var basis = M.Transpose(M.CreateFromQuaternion(rotation));
        int joint = rig.Base.FindIndex(b => b.Name == "head");
        bool styled = kind is "styled" or "light";
        bool clay = kind is "clay" or "mesh";
        var preview = new Rig("Empty");
        V min = new(float.PositiveInfinity), max = new(float.NegativeInfinity);
        foreach (var part in rig.Parts)
        {
            if (styled) preview.Parts.Add(part);
            if (!Skin(part))
            {
                if (!styled && !clay && (part.Name.StartsWith("face_") || part.Name.Contains("eye") ||
                    part.Name.Contains("brow") || part.Name.Contains("mouth") || part.Name.Contains("lash")))
                    preview.Parts.Add(part);
                continue;
            }

            // The same vertex buffer can back several materials. Only referenced points
            // count, and on combined body meshes only the head joint should set the fit.
            bool whole = part.Name is "skin_face" or "face_skin";
            foreach (int i in part.Indices.Distinct())
            {
                if (!whole)
                {
                    float weight = 0;
                    for (int k = i * 4; k < i * 4 + 4 && k < part.Weights.Length; k++)
                        if (part.Bones[k] == joint) weight += part.Weights[k];
                    if (weight < .5f) continue;
                }
                var local = V.TransformNormal(part.World[i] - head.Translation, basis);
                min = V.Min(min, local);
                max = V.Max(max, local);
            }
            if (!styled) preview.Parts.Add(clay ? new Surface
            {
                Name = "clay", Color = 0xD9C9BD, World = part.World, Directions = part.Directions,
                Indices = part.Indices, TwoSided = part.TwoSided, Vertices = part.Vertices
            } : part);
        }
        var span = max - min;
        if (!float.IsFinite(span.Y) || span.Y <= 0) throw new InvalidOperationException("No head geometry to study.");
        var original = source.Render ?? new RenderSettings();
        var settings = new RenderSettings
        {
            Look = clay ? RenderLook.Soft : kind == "light" && original.Look == RenderLook.Classic ? RenderLook.Anime : original.Look,
            Light = clay ? LightPreset.Studio : original.Light,
            Outlines = !clay && original.Outlines, InteriorOutlines = original.InteriorOutlines,
            OutlineColor = original.OutlineColor, OutlineWidth = original.OutlineWidth,
            HairSheen = original.HairSheen, Ssaa = true
        };
        var view = new Scene { Model = "Empty", Render = settings };
        var painter = new Painter
        {
            Grid = false, Tilt = 0, Wire = kind == "mesh", CameraBasis = basis,
            Center = head.Translation + V.TransformNormal((min + max) * .5f, M.Transpose(basis)),
            Zoom = (styled ? .68f : .87f) * size / (Math.Max(span.Y, Math.Max(span.X, span.Z)) * Painter.UnitFor(size, size, 1))
        };
        const int gap = 4;
        int width = 3 * size + gap * 2;
        var pixels = new int[width * size];
        Array.Fill(pixels, 0x202631);
        for (int column = 0; column < 3; column++)
        {
            painter.Spin = -(kind == "light" ? 1 : column) * MathF.PI / 4;
            settings.LightAzimuth = clay ? 0 : original.LightAzimuth + (kind == "light" ? (column - 1) * 65 : 0);
            painter.Draw(view, preview, size, size);
            for (int y = 0; y < size; y++)
                Array.Copy(painter.Rgb, y * size, pixels, y * width + column * (size + gap), size);
        }
        return (pixels, width, size);
    }
}
