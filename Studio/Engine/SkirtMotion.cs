namespace Studio;

// Records how a skirt swings behind the body, flares in a spin and is pushed aside by the legs.
//
// The cloth is simulated on the skirt's own points and then the skirt_* joints are turned to match it, so
// what is recorded is what the joints can really do. A point is pulled to where the un-simulated skirt would
// be, not down: the skirt is built hanging, and pulling it down again would change how it was designed.
internal static class SkirtMotion
{
    internal enum Fabric { Regular, Light, Stiff }

    // Effective spring frequency, damping ratio, air drag, wind coupling
    // and the rate at which neighbouring folds share displacement.
    readonly record struct Response(float Frequency, float Damping, float Air, float Wind, float Spread)
    {
        internal static Response For(Fabric fabric) => fabric switch
        {
            Fabric.Light => new(.86f, .44f, 1.9f, 4.0f, 18),
            Fabric.Regular => new(1, .5f, 1.1f, 2.5f, 25),
            Fabric.Stiff => new(1.28f, .68f, .7f, 1.3f, 36),
            _ => throw new ArgumentOutOfRangeException(nameof(fabric))
        };
    }

    const float Gravity = 9.81f;
    // A turn that hardly moves the cloth would otherwise linger.
    const float Fastest = 2.5f, Unwind = 4;
    // How far cloth may swing by itself, as a share of its length: about 35 degrees. A leg can push it further.
    // Going up counts for less than going out, or a short skirt would bare the seat in every crouch.
    const float Swing = .6f, Lift = .33f;
    // The lining lies 4.5 mm inside the cloth and has to stay clear of the skin as well.
    const float Clearance = .008f, Reach = .045f;

    internal static bool HasSkirt(Rig rig) =>
        rig.Base.Any(b => SkirtRing.Owns(b.Name)) && rig.Parts.Any(p => p.Name == "outfit_skirt");

    // For the bake that covers everything: characters with nothing to move are simply left out.
    internal static bool CanBake(Scene scene, Rig rig) =>
        HasSkirt(rig) && scene.Keys.Count > 1 && scene.End > 0 && Free(scene).Length > 0;

    static string[] Tracks(string joint) => [$"r/{joint}/x", $"r/{joint}/y", $"r/{joint}/z"];

    internal static void Clear(Scene scene, Rig rig)
    {
        var joints = rig.Base.Where(b => SkirtRing.Owns(b.Name)).Select(b => b.Name).ToArray();
        SpringSolver.MarkAuthored(scene, joints);
        foreach (string track in joints.SelectMany(Tracks))
        {
            scene.Values.Remove(track);
            foreach (var key in scene.Keys.Values) key.Remove(track);
        }
    }

    // A chain somebody posed by hand keeps its pose, and the rest of the ring moves around it.
    static int[] Free(Scene scene)
    {
        bool Posed(string joint) => scene.PhysicsOwned?.Contains(joint) != true && "rt".Any(kind => "xyz".Any(axis =>
            scene.Get($"{kind}/{joint}/{axis}") != 0 || scene.Keys.Values.Any(k => k.GetValueOrDefault($"{kind}/{joint}/{axis}") != 0)));
        return Enumerable.Range(0, SkirtRing.Chains).Where(c =>
            Enumerable.Range(0, SkirtRing.Levels).All(level => !Posed(SkirtRing.Name(c, level)))).ToArray();
    }

    internal static void Bake(Scene scene, Rig rig, Action? beforeApply = null, Fabric fabric = Fabric.Regular)
    {
        if (!HasSkirt(rig)) throw new InvalidOperationException("This character has no skirt to move.");
        if (scene.Keys.Count < 2) throw new InvalidOperationException("Record at least two poses before adding skirt movement.");
        if (scene.Pending) throw new InvalidOperationException("Save or discard the current pose before adding skirt movement.");
        if (scene.End < 1) throw new InvalidOperationException("Skirt movement needs a clip of at least one frame.");

        var tracks = scene.Tracks();
        var free = Free(scene);
        if (free.Length == 0)
            throw new InvalidOperationException("Every part of the skirt has a hand-set pose. Use physics clear first, or leave part of it free to move.");
        var moved = free.SelectMany(c => Enumerable.Range(0, SkirtRing.Levels).Select(level => SkirtRing.Name(c, level))).ToArray();
        var own = moved.SelectMany(Tracks).ToHashSet();

        rig.Style(scene);
        var sample = new Scene { Values = scene.Values.Where(v => !own.Contains(v.Key)).ToDictionary() };
        var body = tracks.Where(t => !own.Contains(t)).ToArray();

        // As with hair, a clip that ends as it began is treated as going round.
        var (first, last) = (scene.Keys.First().Value, scene.Keys.Last().Value);
        bool loop = scene.Keys.First().Key == 0 && scene.Keys.Last().Key == scene.End && body.All(k =>
        {
            float gap = last.GetValueOrDefault(k) - first.GetValueOrDefault(k);
            return k[0] == 'r' ? MathF.Abs(MathF.IEEERemainder(gap, 360)) < .0001f : MathF.Abs(gap) < .000001f;
        });

        int end = scene.End, start = loop ? -2 * Scene.Fps : 0;
        float? loopPeriod = loop && end > 0 ? (float)end / Scene.Fps : null;
        var cloth = new Cloth(rig, free, scene.Wind, loopPeriod, Response.For(fabric));
        Cloth.Pose At(int frame)
        {
            Easing.Sample(scene.Keys, scene.Eases, frame, body, sample.Values);
            return cloth.Read(sample);
        }

        cloth.Start(At(((start % end) + end) % end), (float)start / Scene.Fps);
        var baked = new Quaternion[end + 1][];
        for (int frame = start; frame <= end; frame++)
        {
            if (frame > start) cloth.Advance(At(((frame - 1) % end + end) % end), At(frame == end ? end : (frame % end + end) % end), frame);
            if (frame >= 0) baked[frame] = cloth.Turns();
        }
        if (loop)
        {
            // Run on through the seam and fade back into the first pass, so both ends move alike.
            int overlap = Math.Min(Scene.Fps / 2, end);
            baked[0] = baked[end];
            for (int frame = 1; frame < overlap; frame++)
            {
                cloth.Advance(At(frame - 1), At(frame), frame);
                float weight = Easing.Share(Easing.Smooth, (float)frame / overlap);
                baked[frame] = cloth.Turns().Zip(baked[frame], (a, b) => Quaternion.Slerp(a, b, weight)).ToArray();
            }
        }

        MotionLayer.Apply(scene, 0, end, (frame, pose) =>
        {
            for (int j = 0; j < moved.Length; j++)
            {
                V turn = SpringSolver.QuaternionToEulerDegrees(baked[frame][j]);
                (pose[$"r/{moved[j]}/x"], pose[$"r/{moved[j]}/y"], pose[$"r/{moved[j]}/z"]) = (turn.X, turn.Y, turn.Z);
            }
        }, beforeApply);
        (scene.PhysicsOwned ??= []).UnionWith(moved);
        rig.Update(scene);
    }

    sealed class Cloth
    {
        // One frame of the body: the turn and place of every joint the skirt or the legs hang from.
        internal sealed record Pose(Quaternion[] Turn, V[] Move, V[] Scale);
        readonly record struct Pull(int Bone, float Weight);
        // A point's share of one free joint. Arm is the point seen from where that joint turns, at rest.
        readonly record struct Hold(int Point, float Weight, V Arm);

        readonly Joint[] bones;
        readonly M[] inverse;
        readonly int hips;
        readonly int count, columns;
        readonly V[] rest, belt;
        readonly Pull[][] pulls;
        readonly float[] authority, tension, room, braced;
        readonly Hold[][] holds;           // For each free joint, chain by chain and top down.
        readonly V[] pivots;
        readonly V[] hang;                 // Which way each chain hangs at rest.
        readonly Quaternion[] turns;       // Each free joint's whole turn since rest, seen from the hips.
        readonly V[] skin, skinNormal;
        readonly Pull[][] skinPulls;
        // Points spread over the skin's triangles, each a mix of its three corners.
        readonly (int A, int B, int C, V Mix)[] spots;
        readonly float[] clearance;

        readonly V[] at, speed, home, was, before, held, shift;
        readonly V[] wall, wallNormal, corner, cornerNormal, body, bodyNormal;
        readonly bool[] touching;
        readonly Dictionary<(int, int, int), List<int>> grid = [];
        readonly WindField? wind;
        readonly float? loopPeriod;
        M[] matrices;
        M hipSpace, fromHips;

        readonly Response response;

        internal Cloth(Rig rig, int[] chains, WindField? wind, float? loopPeriod, Response response)
        {
            this.response = response;
            this.wind = wind;
            this.loopPeriod = loopPeriod;
            // Only the joints that matter here: those the skirt and legs follow, and what they hang from.
            var surface = rig.Parts.First(p => p.Name == "outfit_skirt");
            var index = rig.Base.Select((b, i) => (b.Name, i)).ToDictionary(x => x.Name, x => x.i);
            var legs = new[] { "spine", "hips", "leftUpperLeg", "rightUpperLeg", "leftLowerLeg", "rightLowerLeg", "leftFoot", "rightFoot", "leftToes", "rightToes" }
                .Where(index.ContainsKey).Select(n => index[n]).ToHashSet();
            // A fitted knee gives some skin weight to a helper driven by the
            // shin. Dropping those vertices leaves a hole in the collision surface.
            foreach (var i in index.Values)
                if (rig.Base[i].HalfTurnOf is string driver && legs.Contains(index[driver]))
                    legs.Add(i);
            var needed = new HashSet<int>();
            foreach (int b in surface.Bones.Select(b => (int)b).Concat(legs))
                for (int i = b; i >= 0 && needed.Add(i);) i = index.GetValueOrDefault(rig.Base[i].Parent, -1);
            var used = needed.Order().ToArray();
            var slot = used.Select((b, i) => (b, i)).ToDictionary(x => x.b, x => x.i);
            bones = used.Select(b => rig.Base[b]).ToArray();
            inverse = used.Select(b => rig.Inverse[b]).ToArray();
            hips = slot[index["hips"]];
            matrices = new M[bones.Length];

            var joint = new Dictionary<int, int>();
            pivots = new V[chains.Length * SkirtRing.Levels];
            for (int c = 0; c < chains.Length; c++)
                for (int level = 0; level < SkirtRing.Levels; level++)
                {
                    int b = index[SkirtRing.Name(chains[c], level)], j = c * SkirtRing.Levels + level;
                    joint[b] = j;
                    pivots[j] = rig.Rest[rig.Base[b].Name];
                }
            hang = [.. Enumerable.Range(0, chains.Length).Select(c => V.Normalize(pivots[c * SkirtRing.Levels + 1] - pivots[c * SkirtRing.Levels]))];
            turns = Enumerable.Repeat(Quaternion.Identity, pivots.Length).ToArray();

            int segs = surface.Vertices.Length / (SkirtRing.Rows + 1) - 1, stride = segs > 60 ? 2 : 1;
            columns = segs / stride;
            count = columns * SkirtRing.Rows;
            belt = [.. Enumerable.Range(0, columns).Select(c => surface.Vertices[c * stride])];
            rest = new V[count]; pulls = new Pull[count][]; authority = new float[count]; tension = new float[count]; room = new float[count]; braced = new float[count];
            var lists = pivots.Select(_ => new List<Hold>()).ToArray();
            for (int r = 1; r <= SkirtRing.Rows; r++)
                for (int c = 0; c < columns; c++)
                {
                    int i = (r - 1) * columns + c, v = r * (segs + 1) + c * stride;
                    rest[i] = surface.Vertices[v];
                    var others = new List<Pull>();
                    for (int k = v * 4; k < v * 4 + 4; k++)
                    {
                        if (surface.Weights[k] == 0) continue;
                        if (joint.TryGetValue(surface.Bones[k], out int j))
                        {
                            lists[j].Add(new(i, surface.Weights[k], rest[i] - pivots[j]));
                            authority[i] += surface.Weights[k];
                        }
                        else others.Add(new(slot[surface.Bones[k]], surface.Weights[k]));
                    }
                    pulls[i] = others.ToArray();
                    // Held firmly at the waistband, loose at the hem. As with any pendulum, a short skirt swings
                    // quicker and less far; left alone, it would fly up to the waist in every hop.
                    float drop = V.Distance(rest[i], surface.Vertices[c * stride]);
                    float length = V.Distance(surface.Vertices[SkirtRing.Rows * (segs + 1) + c * stride], surface.Vertices[c * stride]);
                    tension[i] = MathF.Tau * float.Lerp(3.2f, 1.35f, MathF.Sqrt((float)r / SkirtRing.Rows)) * Math.Clamp(MathF.Sqrt(.3f / length), .8f, 1.6f);
                    // Keep the fitting at the waistband. Let the material change
                    // how readily the lower folds respond to steps and turns.
                    tension[i] *= float.Lerp(1, response.Frequency, (float)r / SkirtRing.Rows);
                    room[i] = drop * Swing;
                }
            holds = lists.Select(l => l.ToArray()).ToArray();

            // Every drawn point of the legs, the seat and what is worn on them. The real surface is used
            // because a joint creases it just where a raised thigh comes through.
            var points = new List<V>(); var normals = new List<V>(); var skinned = new List<Pull[]>();
            var spread = new List<(int, int, int, V)>();
            foreach (var part in rig.Parts)
            {
                if (!(part.Name == "skin_body" || part.Name.StartsWith("outfit_", StringComparison.Ordinal)) ||
                    part.Name.Contains("skirt") || part.Name.Contains("belt")) continue;
                var number = new Dictionary<int, int>();
                foreach (int v in part.Indices.Distinct().Order())
                {
                    var follow = new List<Pull>();
                    bool ours = true;
                    for (int k = v * 4; k < v * 4 + 4 && ours; k++)
                        if (part.Weights[k] > .001f && (ours = legs.Contains(part.Bones[k]))) follow.Add(new(slot[part.Bones[k]], part.Weights[k]));
                    if (!ours || follow.Count == 0) continue;
                    number[v] = points.Count;
                    points.Add(part.Vertices[v]); normals.Add(part.Normals[v]); skinned.Add(follow.ToArray());
                }
                for (int t = 0; t < part.Indices.Length; t += 3)
                {
                    if (!number.TryGetValue(part.Indices[t], out int a) || !number.TryGetValue(part.Indices[t + 1], out int b) || !number.TryGetValue(part.Indices[t + 2], out int c)) continue;
                    float edge = MathF.Max(V.Distance(points[a], points[b]), MathF.Max(V.Distance(points[b], points[c]), V.Distance(points[c], points[a])));
                    int n = Math.Clamp((int)MathF.Ceiling(edge / .012f), 1, 8);
                    for (int i = 0; i < n; i++)
                        for (int j = 0; j < n - i; j++)
                        {
                            V mix = new V(i + 1f / 3, j + 1f / 3, n - i - j - 2f / 3) / n;
                            spread.Add((a, b, c, mix));
                        }
                }
            }
            (skin, skinNormal, skinPulls) = (points.ToArray(), normals.ToArray(), skinned.ToArray());
            spots = spread.ToArray();
            (corner, cornerNormal) = (new V[skin.Length], new V[skin.Length]);
            (body, bodyNormal) = (new V[spots.Length], new V[spots.Length]);

            (at, speed, home, was, before, held, shift) = (new V[count], new V[count], new V[count], new V[count], new V[count], new V[count], new V[count]);
            (wall, wallNormal, touching) = (new V[count], new V[count], new bool[count]);

            // Where the skirt already lies closer than the clearance when nobody moves, that is how it was fitted.
            skin.CopyTo(corner, 0); skinNormal.CopyTo(cornerNormal, 0); rest.CopyTo(at, 0);
            Spread();
            clearance = new float[count];
            Array.Fill(clearance, Clearance);
            Touch();
            for (int i = 0; i < count; i++)
                if (touching[i]) clearance[i] = V.Dot(rest[i] - wall[i], wallNormal[i]);
        }

        internal Pose Read(Scene scene) => new(bones.Select(b => b.Turn(scene)).ToArray(),
            bones.Select(b => b.HalfTurnOf == null ? scene.Move(b.Name) : b.Place(scene) - b.Offset).ToArray(),
            bones.Select(b => scene.Scale(b.Name)).ToArray());

        // Joints are turned before their children are placed, so a kick between two frames follows its arc.
        void Place(Pose a, Pose b, float t)
        {
            var world = new M[bones.Length];
            for (int i = 0; i < bones.Length; i++)
            {
                M parent = M.Identity;
                for (int p = i - 1; p >= 0; p--) if (bones[p].Name == bones[i].Parent) { parent = world[p]; break; }
                world[i] = M.CreateScale(a.Scale[i]) * M.CreateFromQuaternion(Quaternion.Slerp(a.Turn[i], b.Turn[i], t)) *
                    M.CreateTranslation(bones[i].Offset + V.Lerp(a.Move[i], b.Move[i], t)) * parent;
                matrices[i] = inverse[i] * world[i];
            }
            hipSpace = matrices[hips];
            if (!M.Invert(hipSpace, out fromHips)) throw new InvalidOperationException("Check the size of the hips.");
            for (int i = 0; i < count; i++)
            {
                held[i] = Follow(rest[i], pulls[i]);
                home[i] = held[i] + V.Transform(rest[i], hipSpace) * authority[i];
            }
        }

        V Follow(V p, Pull[] by)
        {
            V sum = default;
            foreach (var pull in by) sum += V.Transform(p, matrices[pull.Bone]) * pull.Weight;
            return sum;
        }

        void PlaceBody()
        {
            for (int i = 0; i < skin.Length; i++)
            {
                corner[i] = Follow(skin[i], skinPulls[i]);
                V n = default;
                foreach (var pull in skinPulls[i]) n += V.TransformNormal(skinNormal[i], matrices[pull.Bone]) * pull.Weight;
                cornerNormal[i] = V.Normalize(n);
            }
            Spread();
        }

        void Spread()
        {
            for (int i = 0; i < spots.Length; i++)
            {
                var (a, b, c, mix) = spots[i];
                body[i] = corner[a] * mix.X + corner[b] * mix.Y + corner[c] * mix.Z;
                bodyNormal[i] = V.Normalize(cornerNormal[a] * mix.X + cornerNormal[b] * mix.Y + cornerNormal[c] * mix.Z);
            }
        }

        static (int, int, int) Cell(V p) => ((int)MathF.Floor(p.X / Reach), (int)MathF.Floor(p.Y / Reach), (int)MathF.Floor(p.Z / Reach));

        // Finds the piece of skin nearest each point of cloth.
        void Touch()
        {
            grid.Clear();
            V low = at.Aggregate(V.Min) - new V(Reach), high = at.Aggregate(V.Max) + new V(Reach);
            for (int i = 0; i < body.Length; i++)
            {
                V p = body[i];
                if (p.X < low.X || p.Y < low.Y || p.Z < low.Z || p.X > high.X || p.Y > high.Y || p.Z > high.Z) continue;
                var cell = Cell(p);
                if (!grid.TryGetValue(cell, out var list)) grid[cell] = list = [];
                list.Add(i);
            }
            for (int i = 0; i < count; i++)
            {
                var (x, y, z) = Cell(at[i]);
                float best = Reach * Reach;
                int near = -1;
                for (int a = x - 1; a <= x + 1; a++)
                    for (int b = y - 1; b <= y + 1; b++)
                        for (int c = z - 1; c <= z + 1; c++)
                            if (grid.TryGetValue((a, b, c), out var list))
                                foreach (int s in list)
                                {
                                    float d = V.DistanceSquared(at[i], body[s]);
                                    if (d < best) (best, near) = (d, s);
                                }
                touching[i] = near >= 0 && V.Dot(at[i] - body[near], bodyNormal[near]) < clearance[i];
                if (near >= 0) (wall[i], wallNormal[i]) = (body[near], bodyNormal[near]);
            }
        }

        internal void Start(Pose pose, float startTimeSec = 0f)
        {
            Place(pose, pose, 0);
            home.CopyTo(at, 0);
            Array.Clear(speed);
            // Let cloth that starts inside a leg find its way out before the clip begins.
            for (int i = 0; i < Scene.Fps; i++) AdvanceAt(pose, pose, startTimeSec, startTimeSec);
            Array.Clear(speed);
        }

        internal void Advance(Pose from, Pose to, int frame = 0)
            => AdvanceAt(from, to, (frame - 1) / (float)Scene.Fps, frame / (float)Scene.Fps);

        void AdvanceAt(Pose from, Pose to, float t0, float t1)
        {
            Place(from, from, 0);
            var (back, hipsWere) = (fromHips, V.Transform(belt[0], hipSpace));
            Place(to, to, 0);
            // Nobody moves this far in one frame. It is a cut to another place, and the skirt goes along.
            if (V.Distance(hipsWere, V.Transform(belt[0], hipSpace)) > .75f)
            {
                M along = back * hipSpace;
                for (int i = 0; i < count; i++) (at[i], speed[i]) = (V.Transform(at[i], along), V.TransformNormal(speed[i], along));
                from = to;
            }
            // Short enough steps that no leg passes through the cloth between two of them.
            Place(from, to, 0); PlaceBody();
            var start = corner.ToArray();
            Place(from, to, 1); PlaceBody();
            float far = 0;
            for (int i = 0; i < corner.Length; i++) far = MathF.Max(far, V.DistanceSquared(start[i], corner[i]));
            int steps = Math.Clamp((int)MathF.Ceiling(MathF.Sqrt(far) / .015f), 6, 40);
            Place(from, to, 0);
            for (int step = 1; step <= steps; step++)
            {
                float t = (float)step / steps;
                Step(from, to, t, 1f / (Scene.Fps * steps), float.Lerp(t0, t1, t));
            }
        }

        void Step(Pose from, Pose to, float t, float dt, float timeSec)
        {
            home.CopyTo(was, 0);
            Place(from, to, t); PlaceBody();
            // The designed shape already carries its weight while the hips are level. When they lean,
            // only the difference pulls.
            V down = V.Normalize(V.TransformNormal(-V.UnitY, hipSpace));
            V lean = (-V.UnitY - down) * Gravity * .6f;
            float follow = response.Damping, air = response.Air;
            bool hasWind = wind is { Strength: > 1e-5f };
            for (int i = 0; i < count; i++)
            {
                float k = tension[i] * tension[i], c = 2 * follow * tension[i];
                V homeSpeed = (home[i] - was[i]) / dt;
                V accel = lean;
                if (hasWind)
                {
                    int row = i / columns;
                    float rowFrac = SkirtRing.Rows > 1 ? (float)row / (SkirtRing.Rows - 1) : 1f;
                    accel += wind!.Evaluate(at[i], timeSec, loopPeriod) * (response.Wind * (0.35f + 0.65f * rowFrac));
                }
                speed[i] = (speed[i] + (k * (home[i] - at[i]) + c * homeSpeed + accel) * dt) / (1 + (c + air) * dt + k * dt * dt);
                before[i] = at[i];
                at[i] += speed[i] * dt;
            }
            // Neighbours share what moves them, so the cloth bends in folds instead of tearing.
            float share = 1 - MathF.Exp(-response.Spread * dt);
            for (int i = 0; i < count; i++)
            {
                int row = i / columns, column = i % columns;
                V sum = Off(row * columns + (column + 1) % columns) + Off(row * columns + (column + columns - 1) % columns);
                int n = 2;
                if (row + 1 < SkirtRing.Rows) { sum += Off(i + columns); n++; }
                if (row > 0) { sum += Off(i - columns); n++; }
                shift[i] = (sum / n - Off(i)) * share;
                V Off(int j) => at[j] - home[j];
            }
            for (int i = 0; i < count; i++) at[i] += shift[i];

            for (int i = 0; i < count; i++)
            {
                V off = at[i] - home[i];
                float far = off.Length();
                if (far > room[i]) off *= room[i] / far;
                off += down * MathF.Max(0, -V.Dot(off, down) - room[i] * Lift);
                at[i] = V.Lerp(home[i] + off, at[i], braced[i]);
            }
            // Cloth lying on a raised leg, and what hangs from it, is held up rather than flying.
            for (int i = 0; i < count; i++) braced[i] = touching[i] ? 1 : braced[i] * MathF.Exp(-12 * dt);
            for (int i = 0; i < count; i++)
            {
                int row = i / columns * columns, column = i % columns;
                braced[i] = MathF.Max(braced[i], .97f * MathF.Max(braced[row + (column + 1) % columns], braced[row + (column + columns - 1) % columns]));
                if (i >= columns) braced[i] = MathF.Max(braced[i], .97f * braced[i - columns]);
            }
            for (int j = 0; j < turns.Length; j++) turns[j] = Quaternion.Slerp(turns[j], Quaternion.Identity, 1 - MathF.Exp(-Unwind * dt));
            for (int pass = 0; pass < 3; pass++)
            {
                Hem();
                Touch();
                for (int i = 0; i < count; i++)
                {
                    if (touching[i]) at[i] += wallNormal[i] * (clearance[i] - V.Dot(at[i] - wall[i], wallNormal[i]));
                    // A leg or the seat may push cloth up, but never fold it over the belt.
                    V top = V.Transform(belt[i % columns], hipSpace);
                    float highest = MathF.Min(V.Dot(home[i], down), V.Dot(top, down));
                    at[i] += down * MathF.Max(0, highest - V.Dot(at[i], down));
                }
                Fit();
            }
            for (int i = 0; i < count; i++)
            {
                // A knee that catches the cloth pushes it aside; it must not shoot it away.
                V drift = (at[i] - before[i]) / dt - (home[i] - was[i]) / dt;
                float fast = drift.Length();
                speed[i] = (at[i] - before[i]) / dt - (fast > Fastest ? drift * (1 - Fastest / fast) : default);
            }
        }

        // Woven cloth hardly stretches, which is what stops a spinning hem from opening like an umbrella.
        void Hem()
        {
            for (int i = 0; i < count; i++)
            {
                int row = i / columns, column = i % columns;
                Tie(i, row * columns + (column + 1) % columns, 1.2f);
                if (row > 0) Tie(i - columns, i, 1.08f);
            }
            void Tie(int a, int b, float give)
            {
                float most = give * MathF.Max(V.Distance(rest[a], rest[b]), V.Distance(home[a], home[b]));
                V gap = at[b] - at[a];
                float length = gap.Length();
                if (length <= most) return;
                V pull = gap * ((1 - most / length) * .5f);
                at[a] += pull; at[b] -= pull;
            }
        }

        // Turns the joints so that the skirt they draw comes as near as it can to the simulated cloth,
        // then takes the drawn skirt as the cloth. Without that, it could drift where no joint can follow.
        void Fit()
        {
            var (goal, drawn) = (new V[count], new V[count]);
            for (int i = 0; i < count; i++) { goal[i] = V.Transform(at[i], fromHips); drawn[i] = V.Transform(held[i], fromHips) - fromHips.Translation * authority[i]; }
            var place = new V[turns.Length];
            void Hang(int chain)
            {
                for (int j = chain; j < chain + SkirtRing.Levels; j++)
                    place[j] = j == chain ? pivots[j] : place[j - 1] + V.Transform(pivots[j] - pivots[j - 1], turns[j - 1]);
            }
            void Draw(int chain, float sign)
            {
                for (int j = chain; j < chain + SkirtRing.Levels; j++)
                    foreach (var h in holds[j]) drawn[h.Point] += (place[j] + V.Transform(h.Arm, turns[j])) * (h.Weight * sign);
            }
            for (int chain = 0; chain < turns.Length; chain += SkirtRing.Levels) { Hang(chain); Draw(chain, 1); }
            for (int sweep = 0; sweep < 2; sweep++)
                for (int chain = 0; chain < turns.Length; chain += SkirtRing.Levels)
                    for (int j = chain; j < chain + SkirtRing.Levels; j++)
                    {
                        // One least-squares turn. What hangs below comes along without turning itself.
                        float xx = 1e-4f, yy = 1e-4f, zz = 1e-4f, xy = 0, xz = 0, yz = 0;
                        V twist = default;
                        void Weigh(Hold h, V arm)
                        {
                            float w = h.Weight * h.Weight * (touching[h.Point] ? 6 : 1);
                            twist += V.Cross(arm, goal[h.Point] - drawn[h.Point]) * (h.Weight * (touching[h.Point] ? 6 : 1));
                            xx += w * (arm.Y * arm.Y + arm.Z * arm.Z); yy += w * (arm.X * arm.X + arm.Z * arm.Z); zz += w * (arm.X * arm.X + arm.Y * arm.Y);
                            xy -= w * arm.X * arm.Y; xz -= w * arm.X * arm.Z; yz -= w * arm.Y * arm.Z;
                        }
                        foreach (var h in holds[j]) Weigh(h, V.Transform(h.Arm, turns[j]));
                        if (j + 1 < chain + SkirtRing.Levels)
                        {
                            V arm = V.Transform(pivots[j + 1] - pivots[j], turns[j]);
                            for (int below = j + 1; below < chain + SkirtRing.Levels; below++)
                                foreach (var h in holds[below]) Weigh(h, arm);
                        }
                        V turn = Solve(xx, yy, zz, xy, xz, yz, twist);
                        // A strip of cloth twisted about its own length would show the lining through it. All of
                        // it cannot go: a skirt needs a little to slide back into place.
                        V along = V.Transform(hang[chain / SkirtRing.Levels], turns[j]);
                        turn -= along * (V.Dot(turn, along) * .5f);
                        float angle = turn.Length();
                        if (angle < 1e-9f) continue;
                        Draw(chain, -1);
                        turns[j] = Quaternion.Normalize(Quaternion.Concatenate(turns[j], Quaternion.CreateFromAxisAngle(turn / angle, MathF.Min(angle, .5f))));
                        for (int k = j; k < chain + SkirtRing.Levels; k++) Limit(chain, k);
                        Hang(chain); Draw(chain, 1);
                    }
            for (int i = 0; i < count; i++) at[i] = V.Transform(drawn[i], hipSpace);
        }

        void Limit(int chain, int j)
        {
            var parent = j == chain ? Quaternion.Identity : turns[j - 1];
            var own = Local(j, parent);
            if (own.W < 0) own = -own;
            float most = j == chain ? 80 : 55, angle = 2 * MathF.Acos(Math.Clamp(own.W, -1, 1)) * (180 / MathF.PI);
            if (angle > most) turns[j] = Quaternion.Normalize(Quaternion.Concatenate(Quaternion.Slerp(Quaternion.Identity, own, most / angle), parent));
        }

        Quaternion Local(int j, Quaternion parent) => Quaternion.Normalize(Quaternion.Concatenate(turns[j], Quaternion.Conjugate(parent)));

        internal Quaternion[] Turns() => turns.Select((_, j) => Local(j, j % SkirtRing.Levels == 0 ? Quaternion.Identity : turns[j - 1])).ToArray();

        static V Solve(float xx, float yy, float zz, float xy, float xz, float yz, V b)
        {
            V r0 = new(xx, xy, xz), r1 = new(xy, yy, yz), r2 = new(xz, yz, zz);
            V c0 = V.Cross(r1, r2), c1 = V.Cross(r2, r0), c2 = V.Cross(r0, r1);
            return (c0 * b.X + c1 * b.Y + c2 * b.Z) / V.Dot(r0, c0);
        }
    }
}
