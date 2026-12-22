namespace Studio;

internal static class CapeMotion
{
    const int Cols = 9, Rows = 13;
    // A shoulder mantle stops above the waistband, clear of skirts and tails.
    const float Width = .30f, Length = .29f;

    internal static void Add(Scene scene, Rig rig, Action? beforeApply = null) =>
        Bake(scene, rig, Simulate, beforeApply);

    static string Simulate(string request)
    {
        string blender = BlenderBridge.Find() ?? throw new InvalidOperationException(BlenderBridge.Missing);
        string script = BlenderBridge.Script("drape_cape.py", AppContext.BaseDirectory);
        var work = Directory.CreateTempSubdirectory("arig-cape-");
        try
        {
            string input = Path.Combine(work.FullName, "input.json");
            string output = Path.Combine(work.FullName, "output.json");
            File.WriteAllText(input, request);
            var (code, lines) = BlenderBridge.Run(blender, script, [input, output], TimeSpan.FromMinutes(5));
            var error = lines.FirstOrDefault(l => l.StartsWith("ARIG-ERROR: "));
            if (error != null) throw new InvalidOperationException(error["ARIG-ERROR: ".Length..]);
            if (code != 0 || !File.Exists(output))
                throw new InvalidOperationException("Blender could not drape the cape. " + string.Join(" ", lines.TakeLast(4)));
            if (new FileInfo(output).Length > 8 * 1024 * 1024)
                throw new InvalidDataException("Blender returned too much data for this cape.");
            return File.ReadAllText(output);
        }
        finally
        {
            try { work.Delete(true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    // Measure the back in the unposed mesh, excluding hair, arms and anything already attached.
    static V Anchor(Rig rig, string parent)
    {
        V origin = rig.Rest[parent];
        float y = rig.Rest.TryGetValue("leftUpperArm", out var arm) ? arm.Y - .015f : origin.Y;
        float back = rig.Parts.SelectMany(part => part.Vertices.Where((v, i) =>
                i < part.Torso.Length && part.Torso[i] > .5f && Math.Abs(v.X - origin.X) < .09f &&
                Math.Abs(v.Y - y) < .035f))
            .Select(v => v.Z).DefaultIfEmpty(origin.Z - .08f).Min();
        return new V(origin.X, y, back - .008f) - origin;
    }

    sealed record Result(float[][][] frames);

    internal static void Bake(Scene scene, Rig rig, Func<string, string> simulate, Action? beforeApply = null)
    {
        if (scene.Pending) throw new InvalidOperationException("Save or discard the current pose first.");
        if (scene.Props.Any(p => p.ShapeKeys?.ContainsKey("Drape 001") == true && p.Points.Count == Cols * Rows))
            throw new InvalidOperationException("This character already has a simulated cape. Undo or remove it before making another.");
        if (scene.End is < 1 or > 240)
            throw new InvalidOperationException("Choose a clip up to 10 seconds long (end frame 240).");
        string parent = rig.Rest.ContainsKey("upperChest") ? "upperChest" : "chest";
        if (!rig.Rest.ContainsKey(parent))
            throw new InvalidOperationException("Choose a character with a chest before adding a cape.");

        // Sample only the ancestor chain, without moving the editor playhead or posing the live rig.
        var chain = new List<Joint>();
        var bones = rig.Base.ToDictionary(b => b.Name);
        for (string id = parent; id != "";)
        {
            if (!bones.TryGetValue(id, out var joint) || chain.Count >= bones.Count)
                throw new InvalidOperationException("The chest needs a valid connection to the skeleton.");
            chain.Add(joint);
            id = joint.Parent;
        }
        V offset = Anchor(rig, parent);
        var sample = new Scene { Values = new(scene.Values) };
        var tracks = scene.Tracks();
        var frames = new float[scene.End + 1][];
        var toParent = new M[frames.Length];
        for (int i = 0; i < frames.Length; i++)
        {
            Easing.Sample(scene.Keys, scene.Eases, i, tracks, sample.Values);
            M world = M.Identity;
            Quaternion q = Quaternion.Identity;
            foreach (var bone in chain)
            {
                world *= sample.Local(bone.Name, bone.Offset);
                q = Quaternion.Concatenate(q, sample.Rotation(bone.Name));
            }
            q = Quaternion.Normalize(q);
            V p = V.Transform(offset, world);
            if (!M.Invert(world, out var inverse) || !float.IsFinite(p.LengthSquared()))
                throw new InvalidOperationException("Check the size and position of the chest and spine.");
            frames[i] = [p.X, p.Y, p.Z, q.X, q.Y, q.Z, q.W];
            // Blender takes rigid transforms. Undo inherited scale when returning to the prop's parent.
            toParent[i] = M.CreateFromQuaternion(q) * inverse;
        }

        string json = simulate(JsonSerializer.Serialize(new { frames, width = Width, length = Length, cols = Cols, rows = Rows }));
        static InvalidDataException Invalid() => new("Blender returned incomplete or invalid cape motion.");
        Result? result;
        try { result = JsonSerializer.Deserialize<Result>(json); }
        catch (JsonException) { throw Invalid(); }
        if (result?.frames == null || result.frames.Length != frames.Length) throw Invalid();

        var cape = new Prop { Name = scene.FreeName("Shoulder cape"), Parent = parent, Smooth = true };
        for (int row = 0; row < Rows - 1; row++)
            for (int col = 0; col < Cols - 1; col++)
            {
                int a = row * Cols + col;
                cape.Faces.Add([a, a + 1, a + Cols + 1, a + Cols]);
            }

        // Frame zero is the basis. One active delta per later frame gives exact samples and
        // lets the editor and glTF interpolate the cloth between adjacent poses.
        var weights = new string[frames.Length];
        bool loop = scene.End >= 12 && frames[0].Zip(frames[^1]).All(x => MathF.Abs(x.First - x.Second) < 1e-5f);
        int blend = Math.Min(12, scene.End / 3);
        for (int i = 0; i < frames.Length; i++)
        {
            var points = result.frames[i];
            if (points == null || points.Length != Cols * Rows) throw Invalid();
            string key = $"Drape {i:D3}";
            var deltas = i == 0 || (loop && i == scene.End) ? null : cape.AddShapeKey(key);
            float influence = loop && i > scene.End - blend
                ? Easing.Share(Easing.Smooth, (scene.End - i) / (float)blend) : 1;
            for (int j = 0; j < points.Length; j++)
            {
                if (points[j] is not { Length: 3 } xyz) throw Invalid();
                V local = new(xyz);
                if (!(local.LengthSquared() < 4)) throw Invalid();
                V v = offset + V.TransformNormal(local, toParent[i]);
                if (!(v.LengthSquared() < 1e10f)) throw Invalid();
                if (i == 0) cape.Points.Add(v);
                else if (deltas != null) deltas[j] = (v - cape.Points[j]) * influence;
            }
            weights[i] = Prop.ShapeKeyParam(cape.Id, key);
        }
        cape.Check();
        MotionLayer.Apply(scene, 0, scene.End, (frame, pose) =>
        {
            if (frame != 0 && !(loop && frame == scene.End)) pose[weights[frame]] = 1;
        }, beforeApply);
        scene.Props.Add(cape);
        // Older clips should use the resting fabric, never an arbitrary frame
        // copied from the active clip when the artist switches away.
        foreach (var clip in scene.OtherClips ?? []) clip.Known.Add(cape.Id);
        scene.Colors[cape.Id] = "296475";
    }
}
