namespace Studio;

// Hair, ears, tails and wings in motion. SolveStatic settles a still pose; this follows a moving body.
//
// The body is placed halfway between two frames as well, along the arc its joints really take, so a
// spinning kick swings the strands round and does not jerk them across. They then lie on the body's own
// shape, whichever way it faces. Arms are left out: hair has too few joints to go round one, and thin
// locks beside the face were caught on the wrong side of a raised hand.
public static partial class SpringSolver
{
    // The turn, place and size of every joint at one frame.
    sealed record BodyPose(Quaternion[] Turn, V[] Place, V[] Scale);

    // Where a strand is checked against the body, as shares of a bone's length. The tip counts most:
    // the start is the tip of the bone above.
    static readonly float[] Along = [1f, .67f, .34f];

    sealed class Movement
    {
        const int Steps = 2;
        // The furthest the body may push in one step. Deep hair is let out over a few, or it would fly off.
        const float Hardest = .03f;

        readonly List<Joint> bones;
        readonly int[] parents;
        readonly List<BoneState> states;
        readonly int[] index;          // The joint each state turns.
        readonly int[] anchor;         // The joint its whole chain hangs from.
        readonly float[][] clearance;  // How close each checked point may come to each tube of the body.
        readonly V[] tip, before;
        readonly M[] world;
        readonly Shell shell;
        BodyPose last;

        internal Movement(Rig rig, List<Joint> bones, List<BoneState> states, List<SpringCollider> added, BodyPose first)
        {
            this.bones = bones; this.states = states;
            var at = new Dictionary<string, int>();
            for (int i = 0; i < bones.Count; i++) at[bones[i].Name] = i;
            // A joint always comes after its parent.
            parents = bones.Select((b, i) => at.TryGetValue(b.Parent, out int p) && p < i ? p : -1).ToArray();
            index = states.Select(s => at[s.Joint.Name]).ToArray();
            anchor = states.Select(s => parents[at[s.Chain.Bones.First(at.ContainsKey)]]).ToArray();
            (tip, before) = (new V[states.Count], new V[states.Count]);
            world = new M[bones.Count];
            shell = new Shell(rig, at, added);

            // Hair is styled closer to the body than its own thickness in places, and starts inside the
            // head. Whatever it does at ease is allowed, so the body never pushes on a resting style.
            var rest = new BodyPose([.. bones.Select(_ => Quaternion.Identity)], [.. bones.Select(b => b.Offset)], [.. bones.Select(_ => V.One)]);
            Place(rest, rest, 0);
            shell.Place(world);
            clearance = states.Select((s, i) => Along.SelectMany(share => Enumerable.Range(0, shell.Tubes).Select(tube =>
            {
                V p = V.Transform(s.LocalDir * s.Length * share, world[index[i]]);
                return shell.Near(tube, p, out V wall, out V normal) ? MathF.Min(s.Chain.Radius, V.Dot(p - wall, normal) - .001f) : s.Chain.Radius;
            })).ToArray()).ToArray();

            last = first;
            Place(first, first, 0);
            for (int i = 0; i < states.Count; i++) tip[i] = before[i] = V.Transform(states[i].LocalDir * states[i].Length, world[index[i]]);
        }

        internal static BodyPose Read(Scene scene, List<Joint> bones, HashSet<string> springs) => new(
            [.. bones.Select(b => springs.Contains(b.Name) ? Quaternion.Identity : scene.Rotation(b.Name))],
            [.. bones.Select(b => b.Offset + scene.Move(b.Name))], [.. bones.Select(b => scene.Scale(b.Name))]);

        void Place(BodyPose a, BodyPose b, float t)
        {
            // The springs' own turns are put on top as they are solved.
            for (int i = 0; i < bones.Count; i++) world[i] = Local(a, b, t, i, Quaternion.Slerp(a.Turn[i], b.Turn[i], t)) * Parent(i);
        }
        M Parent(int i) => parents[i] < 0 ? M.Identity : world[parents[i]];
        static M Local(BodyPose a, BodyPose b, float t, int i, Quaternion turn) =>
            M.CreateScale(V.Lerp(a.Scale[i], b.Scale[i], t)) * M.CreateFromQuaternion(turn) * M.CreateTranslation(V.Lerp(a.Place[i], b.Place[i], t));

        // Lets everything come to rest in the first pose.
        internal void Settle(int frames)
        {
            for (int i = 0; i < frames; i++) Advance(last);
            tip.CopyTo(before, 0);
        }

        internal void Advance(BodyPose next)
        {
            for (int step = 1; step <= Steps; step++)
            {
                float t = (float)step / Steps;
                Place(last, next, t);
                shell.Place(world);
                Step(last, next, t, 1f / Steps);
            }
            last = next;
        }

        void Step(BodyPose a, BodyPose b, float t, float dt)
        {
            for (int i = 0; i < states.Count; i++)
            {
                var st = states[i];
                var (parent, head, rest, length) = Rest(a, b, t, i);
                var (stiff, weight) = Feel(st);
                float drag = Math.Clamp(st.IsSoftBody ? MathF.Max(st.Chain.Drag, .45f) : st.Chain.Drag, .02f, .98f);
                // A style is drawn hanging, so it already holds up its own weight: the part of it that
                // would bend the strand while its owner stands upright is taken out. Otherwise a curled
                // tail would drop to the floor as soon as it is simulated. A lock that sticks up is not
                // pulled down along itself either, or it would tip over.
                V styled = Styled(i, -V.UnitY);
                V down = -V.UnitY - (styled - rest * MathF.Max(0, V.Dot(styled, rest)));
                V pull = (rest * stiff + down * weight) * (2 * length * dt * dt);

                V next = tip[i] + (tip[i] - before[i]) * MathF.Pow(1 - drag, dt) + pull;
                before[i] = tip[i];
                V dir = next - head;
                dir = ClampAngle(rest, dir.LengthSquared() > 1e-10f ? V.Normalize(dir) : rest, Radians(SegmentMaxAngleDeg(st, false)));

                Turn(a, b, t, i, parent, head, dir, length);
            }
            Smooth(a, b, t, dt);
            Clear(a, b, t);
        }

        // Last, so that nothing puts a strand back into the body.
        void Clear(BodyPose a, BodyPose b, float t)
        {
            for (int i = 0; i < states.Count; i++)
            {
                if (states[i].IsSoftBody) continue;
                var (parent, head, rest, length) = Rest(a, b, t, i);
                V free = states[i].SolvedDir, dir = free;
                bool touched = false;
                for (int pass = 0; pass < 2; pass++) touched |= Push(i, head, length, ref dir);
                if (touched)
                {
                    dir = ClampAngle(rest, dir, Radians(SegmentPostColliderCapDeg(states[i], false)));
                    // The body moves hair aside; it must not shoot it away.
                    before[i] += (dir - free) * length;
                }
                // Also when nothing touched it: the joint above may have turned.
                Turn(a, b, t, i, parent, head, dir, length);
            }
        }

        static float Radians(float degrees) => Math.Clamp(degrees, .5f, 179) * (MathF.PI / 180);

        (M Parent, V Head, V Aim, float Length) Rest(BodyPose a, BodyPose b, float t, int i)
        {
            int j = index[i];
            M parent = Parent(j);
            V aim = V.TransformNormal(states[i].LocalDir * states[i].Length, parent);
            float length = aim.Length();
            return (parent, V.Transform(V.Lerp(a.Place[j], b.Place[j], t), parent), length > 1e-6f ? aim / length : -V.UnitY, MathF.Max(length, 1e-4f));
        }

        void Turn(BodyPose a, BodyPose b, float t, int i, M parent, V head, V dir, float length)
        {
            var st = states[i];
            st.SolvedDir = dir;
            tip[i] = head + dir * length;
            var turn = Quaternion.Identity;
            if (M.Invert(parent, out var back) && V.TransformNormal(dir, back) is var local && local.LengthSquared() > 1e-10f)
                turn = FromToRotation(st.LocalDir, local);
            st.EulerDeg = QuaternionToEulerDegrees(turn);
            world[index[i]] = Local(a, b, t, index[i], turn) * parent;
        }

        // Turns a bone so that the point of it deepest in the body comes out.
        bool Push(int i, V head, float length, ref V dir)
        {
            float deepest = 0;
            V move = default;
            for (int k = 0; k < Along.Length; k++)
            {
                V p = head + dir * (length * Along[k]);
                for (int tube = 0; tube < shell.Tubes; tube++)
                {
                    if (!shell.Near(tube, p, out V wall, out V normal)) continue;
                    float deep = clearance[i][k * shell.Tubes + tube] - V.Dot(p - wall, normal);
                    if (deep > deepest) (deepest, move) = (deep, normal * (deep / Along[k]));
                }
            }
            if (deepest <= 0) return false;
            float far = move.Length();
            if (far > Hardest) move *= Hardest / far;
            V to = dir * length + move;
            if (to.LengthSquared() > 1e-10f) dir = V.Normalize(to);
            return true;
        }

        // A direction the unsimulated strand would have, carried along by what it hangs from.
        V Styled(int i, V local)
        {
            V v = V.TransformNormal(local, anchor[i] < 0 ? M.Identity : world[anchor[i]]);
            return v.LengthSquared() > 1e-10f ? V.Normalize(v) : local;
        }

        // Shares each bend with the bones above and below, so a strand moves in one curve and does not
        // kink. Only bends that are not part of the style count, or this would comb out every curl.
        void Smooth(BodyPose a, BodyPose b, float t, float dt)
        {
            for (int i = 0; i < states.Count; i += Math.Max(1, states[i].ChainLength))
            {
                int n = states[i].ChainLength;
                if (!states[i].IsHair || n < 3 || i + n > states.Count) continue;
                float share = 1 - MathF.Pow(.6f, dt);
                var even = new V[n];
                for (int k = 0; k < n; k++)
                {
                    V dir = states[i + k].SolvedDir;
                    // Where this bone would point if it had swung as far from the style as that one has.
                    V Like(int j) => V.Transform(Styled(i + k, states[i + k].LocalDir), FromToRotation(Styled(j, states[j].LocalDir), states[j].SolvedDir));
                    even[k] = V.Normalize(dir + ((k > 0 ? Like(i + k - 1) - dir : default) + (k < n - 1 ? Like(i + k + 1) - dir : default)) * share);
                }
                for (int k = 0; k < n; k++)
                {
                    var (parent, head, rest, length) = Rest(a, b, t, i + k);
                    Turn(a, b, t, i + k, parent, head, ClampAngle(rest, even[k], Radians(SegmentPostColliderCapDeg(states[i + k], false))), length);
                }
            }
        }
    }

    // How firmly a strand holds its style and how much its weight shows. Bunches and ponytails keep
    // the arch at the tie and are loose at the ends.
    static (float Stiffness, float Weight) Feel(BoneState st)
    {
        var (stiff, weight) = st switch
        {
            { IsSoftBody: true } => (1.75f, .22f),
            { IsTwintail: true, ChainIndex: 0 } => (2.4f, .14f),
            { IsTwintail: true, ChainIndex: 1 } => (1.7f, .26f),
            { IsTwintail: true } => (1f, .48f),
            { IsPonytail: true, ChainIndex: 0 } => (1.85f, .24f),
            { IsPonytail: true } => (1f, .62f),
            { IsHair: true } => (1f, .58f),
            _ => (1f, .45f)
        };
        // Halved, as in the still solver.
        return (Math.Clamp(st.Chain.Stiffness, 0, 1.5f) * stiff * .5f, st.Chain.Gravity * weight);
    }

    // The body the strands lie on: the same tubes a simulated cape lands on, which bend with the skin.
    // A character without a body of ours is covered by its spheres instead. Spheres a project adds always count.
    sealed class Shell
    {
        const float Reach = .05f;
        readonly V[] rest = [], restNormal = [], at = [], normal = [];
        readonly (int Joint, float Weight)[][] follow = [];
        readonly M[] inverse = [];
        readonly (int Joint, V Offset, float Radius)[] spheres;
        readonly V[] middle;
        readonly int[] tube = [];
        readonly Dictionary<(int, int, int, int), List<int>> grid = [];
        // Trunk and legs, each on its own: a lock may lie on the back and still not enter a raised leg.
        internal int Tubes { get; }

        internal Shell(Rig rig, Dictionary<string, int> joints, List<SpringCollider> added)
        {
            var body = rig.Inverse.Length == rig.Base.Count ? CapeBody.Measure(rig, arms: false) : null;
            if (body != null)
            {
                rest = [.. body.Points];
                restNormal = new V[rest.Length];
                foreach (var f in body.Faces)
                {
                    V n = default;
                    for (int k = 1; k + 1 < f.Length; k++) n += V.Cross(rest[f[k]] - rest[f[0]], rest[f[k + 1]] - rest[f[0]]);
                    foreach (int v in f) restNormal[v] += n;
                }
                for (int i = 0; i < rest.Length; i++) restNormal[i] = restNormal[i].LengthSquared() > 1e-16f ? V.Normalize(restNormal[i]) : V.UnitY;
                follow = Enumerable.Range(0, rest.Length).Select(i => Enumerable.Range(i * 4, 4).Where(k => body.Weights[k] > 0)
                    .Select(k => ((int)body.Bones[k], body.Weights[k])).ToArray()).ToArray();
                inverse = rig.Inverse;
                Tubes = body.Tubes.Count;
                tube = [.. Enumerable.Range(0, rest.Length).Select(i => body.Tubes.FindLastIndex(first => first <= i))];
                (at, normal) = (new V[rest.Length], new V[rest.Length]);
            }
            spheres = (body == null ? rig.Colliders.Concat(added) : added).Where(c => c.Radius > 0 && joints.ContainsKey(c.Bone)).Select(c => (joints[c.Bone], c.Offset, c.Radius)).ToArray();
            middle = new V[spheres.Length];
            if (spheres.Length > 0) Tubes++;
        }

        internal void Place(M[] world)
        {
            for (int i = 0; i < spheres.Length; i++) middle[i] = V.Transform(spheres[i].Offset, world[spheres[i].Joint]);
            if (rest.Length == 0) return;
            var skin = new M[inverse.Length];
            for (int i = 0; i < skin.Length; i++) skin[i] = inverse[i] * world[i];
            foreach (var cell in grid.Values) cell.Clear();
            for (int i = 0; i < rest.Length; i++)
            {
                V p = default, n = default;
                foreach (var (joint, weight) in follow[i])
                {
                    p += V.Transform(rest[i], skin[joint]) * weight;
                    n += V.TransformNormal(restNormal[i], skin[joint]) * weight;
                }
                at[i] = p;
                normal[i] = n.LengthSquared() > 1e-12f ? V.Normalize(n) : V.UnitY;
                var (x, y, z) = Cell(p);
                var cell = (tube[i], x, y, z);
                if (!grid.TryGetValue(cell, out var list)) grid[cell] = list = [];
                list.Add(i);
            }
        }
        static (int, int, int) Cell(V p) => ((int)MathF.Floor(p.X / Reach), (int)MathF.Floor(p.Y / Reach), (int)MathF.Floor(p.Z / Reach));

        // The nearest piece of the body, if one is within reach.
        internal bool Near(int which, V p, out V wall, out V away)
        {
            (wall, away) = (default, default);
            float best = Reach;
            if (spheres.Length > 0 && which == Tubes - 1)
            {
                for (int i = 0; i < spheres.Length; i++)
                {
                    V d = p - middle[i];
                    float gap = d.Length() - spheres[i].Radius;
                    if (gap >= best || d.LengthSquared() < 1e-10f) continue;
                    away = V.Normalize(d);
                    (best, wall) = (gap, middle[i] + away * spheres[i].Radius);
                }
                return best < Reach;
            }
            var (x, y, z) = Cell(p);
            int near = -1;
            best *= best;
            for (int a = x - 1; a <= x + 1; a++)
                for (int b = y - 1; b <= y + 1; b++)
                    for (int c = z - 1; c <= z + 1; c++)
                        if (grid.TryGetValue((which, a, b, c), out var list))
                            foreach (int i in list)
                                if (V.DistanceSquared(p, at[i]) is var d && d < best) (best, near) = (d, i);
            if (near < 0) return false;
            (wall, away) = (at[near], normal[near]);
            return true;
        }
    }
}
