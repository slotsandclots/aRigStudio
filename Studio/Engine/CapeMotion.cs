namespace Studio;

internal static class CapeMotion
{
    const int Cols = 9, Rows = 13;
    // A shoulder mantle stops above the waistband, clear of skirts and tails.
    const float Width = .30f, Length = .29f;
    // A spinning kick turns the back 36 degrees in one frame. Blender moves everything in straight
    // lines between the samples it is given, so it gets several per frame.
    const int Steps = 4;
    // Samples that lower the arms from the measured T-pose to the first pose, before the fabric settles.
    const int Lead = 12;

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

    // The fabric can only return to where it started if the arms and hips around it do too.
    static bool SameBody(List<float[]> moves, CapeBody? body) => body == null || moves[Lead].Zip(moves[^1]).All(x => MathF.Abs(x.First - x.Second) < .02f);

    // One joint's own scale, turn and place under its parent.
    readonly record struct Part(V Scale, Quaternion Turn, V Place)
    {
        public M Matrix => M.CreateScale(Scale) * M.CreateFromQuaternion(Turn) * M.CreateTranslation(Place);
        public static Part Between(Part a, Part b, float t) => t == 0 ? a :
            new(V.Lerp(a.Scale, b.Scale, t), Quaternion.Slerp(a.Turn, b.Turn, t), V.Lerp(a.Place, b.Place, t));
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

        // Check the back's connection to the root before sampling anything.
        var bones = rig.Base.ToDictionary(b => b.Name);
        var chain = new HashSet<string>();
        for (string id = parent; id != ""; id = bones[id].Parent)
            if (!bones.ContainsKey(id) || !chain.Add(id))
                throw new InvalidOperationException("The chest needs a valid connection to the skeleton.");
        V offset = Anchor(rig, parent);
        var body = CapeBody.Measure(rig);

        // Sample every joint on its own, without moving the editor playhead or posing the live rig.
        var sample = new Scene { Values = new(scene.Values) };
        var tracks = scene.Tracks();
        var poses = new Part[scene.End + 1][];
        for (int i = 0; i < poses.Length; i++)
        {
            Easing.Sample(scene.Keys, scene.Eases, i, tracks, sample.Values);
            poses[i] = rig.Base.Select(b => new Part(sample.Scale(b.Name), sample.Rotation(b.Name), b.Offset + sample.Move(b.Name))).ToArray();
        }

        // Angles are stored as three numbers that may jump a whole turn from one frame to the next,
        // so halfway between them can be any pose at all. Turn each joint the short way instead.
        (float[] Back, M ToParent, M[] World) At(Part[] a, Part[] b, float t)
        {
            var world = new Dictionary<string, M>(rig.Base.Count);
            var turn = new Dictionary<string, Quaternion>(rig.Base.Count);
            for (int i = 0; i < rig.Base.Count; i++)
            {
                var bone = rig.Base[i];
                var local = Part.Between(a[i], b[i], t);
                world[bone.Name] = local.Matrix * (bone.Parent == "" ? M.Identity : world.GetValueOrDefault(bone.Parent, M.Identity));
                turn[bone.Name] = Quaternion.Concatenate(local.Turn, bone.Parent == "" ? Quaternion.Identity : turn.GetValueOrDefault(bone.Parent, Quaternion.Identity));
            }
            Quaternion q = Quaternion.Normalize(turn[parent]);
            V p = V.Transform(offset, world[parent]);
            if (!M.Invert(world[parent], out var inverse) || !float.IsFinite(p.LengthSquared()))
                throw new InvalidOperationException("Check the size and position of the chest and spine.");
            // Blender takes rigid transforms. Undo inherited scale when returning to the prop's parent.
            return ([p.X, p.Y, p.Z, q.X, q.Y, q.Z, q.W], M.CreateFromQuaternion(q) * inverse, rig.Base.Select(x => world[x.Name]).ToArray());
        }

        var frames = new float[scene.End + 1][];
        var toParent = new M[frames.Length];
        var path = new List<float[]>();
        var moves = new List<float[]>();
        int[] used = body == null ? [] : body.Bones.Where((_, i) => body.Weights[i] > 0).Select(b => (int)b).Distinct().Order().ToArray();
        // How each joint carries the measured body, as the first three numbers of the matrix's four rows.
        void Move(M[] world) => moves.Add([.. used.SelectMany(b =>
        {
            M m = rig.Inverse[b] * world[b];
            return new[] { m.M11, m.M12, m.M13, m.M21, m.M22, m.M23, m.M31, m.M32, m.M33, m.M41, m.M42, m.M43 };
        })]);
        if (body != null)
        {
            // Only what hangs off the back moves here: the back itself already waits in the first pose.
            var start = poses[0].Select((p, i) => chain.Contains(rig.Base[i].Name) ? p : p with { Turn = Quaternion.Identity }).ToArray();
            for (int i = 0; i < Lead; i++) Move(At(start, poses[0], i / (float)Lead).World);
        }
        for (int i = 0; i < frames.Length; i++)
            for (int k = 0; k < (i == scene.End ? 1 : Steps); k++)
            {
                var (back, home, world) = At(poses[i], poses[Math.Min(i + 1, scene.End)], k / (float)Steps);
                if (k == 0) (frames[i], toParent[i]) = (back, home);
                path.Add(back);
                if (body != null) Move(world);
            }

        var wind = scene.Wind is { Strength: > 0f } w && float.IsFinite(w.Strength) && w.Direction.LengthSquared() > 1e-10f
            ? new
            {
                direction = new[] { w.Direction.X, w.Direction.Y, w.Direction.Z },
                strength = w.Strength,
                gust = float.IsFinite(w.Gust) ? Math.Clamp(w.Gust, 0f, 1f) : 0f,
                turbulence = float.IsFinite(w.Turbulence) ? Math.Clamp(w.Turbulence, 0f, 1f) : 0f
            }
            : null;

        string json = simulate(JsonSerializer.Serialize(new
        {
            frames, width = Width, length = Length, cols = Cols, rows = Rows, steps = Steps, path,
            wind,
            body = body == null ? null : new
            {
                lead = Lead,
                points = body.Points.Select(p => new[] { p.X, p.Y, p.Z }),
                joints = body.Bones.Select((b, i) => body.Weights[i] > 0 ? Array.IndexOf(used, b) : 0).Chunk(4),
                weights = body.Weights.Chunk(4),
                faces = body.Faces, moves
            }
        }));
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
        bool loop = scene.End >= 12 && SameBody(moves, body) && frames[0].Zip(frames[^1]).All(x => MathF.Abs(x.First - x.Second) < 1e-5f);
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
