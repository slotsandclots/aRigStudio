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
        // Nobody moves this far in one frame. It is a cut to another place, and the strands go along.
        const float Cut = .75f;

        readonly List<Joint> bones;
        readonly int[] parents;
        readonly List<BoneState> states;
        readonly int[] index;          // The joint each state turns.
        readonly int[] anchor;         // The joint its whole chain hangs from.
        readonly float[][] clearance;  // How close each checked point may come to each tube of the body.
        readonly V[] tip, before;
        readonly M[] world;
        readonly Shell shell;
        readonly WindField? wind;
        readonly float? loopPeriodSec;
        BodyPose last;

        internal Movement(Rig rig, List<Joint> bones, List<BoneState> states, List<SpringCollider> added, BodyPose first,
            WindField? wind = null, float? loopPeriodSec = null)
        {
            this.bones = bones; this.states = states;
            this.wind = wind; this.loopPeriodSec = loopPeriodSec;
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
            var rest = first with { Turn = [.. bones.Select(_ => Quaternion.Identity)] };
            Place(rest, rest, 0);
            shell.Place(world);
            for (int i = 0; i < states.Count; i++)
            {
                float boneScale = BoneWorldScale(world[index[i]]);
                V restTip = V.Transform(states[i].LocalDir * states[i].Length, world[index[i]]);
                states[i].RestTipAboveFloor = restTip.Y >= MathF.Max(0f, states[i].Chain.Radius * boneScale);
            }
            clearance = states.Select((s, i) =>
            {
                float scaledRadius = s.Chain.Radius * BoneWorldScale(world[index[i]]);
                return Along.SelectMany(share => Enumerable.Range(0, shell.Tubes).Select(tube =>
                {
                    V p = V.Transform(s.LocalDir * s.Length * share, world[index[i]]);
                    return shell.Near(tube, p, out V wall, out V normal) ? MathF.Min(scaledRadius, V.Dot(p - wall, normal) - .001f) : scaledRadius;
                })).ToArray();
            }).ToArray();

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
        internal void Settle(int frames, float startTimeSec = 0f)
        {
            for (int i = 0; i < frames; i++) Advance(last, startTimeSec, startTimeSec);
            tip.CopyTo(before, 0);
        }

        internal void Advance(BodyPose next, float t0 = 0f, float t1 = 0f)
        {
            Place(last, last, 0);
            var was = anchor.Select(a => a < 0 ? M.Identity : world[a]).ToArray();
            Place(next, next, 0);
            bool cut = false;
            for (int i = 0; i < states.Count; i++)
            {
                M now = anchor[i] < 0 ? M.Identity : world[anchor[i]];
                if (V.Distance(was[i].Translation, now.Translation) < Cut || !M.Invert(was[i], out var back)) continue;
                (tip[i], before[i]) = (V.Transform(tip[i], back * now), V.Transform(before[i], back * now));
                cut = true;
            }
            if (cut) last = next;
            for (int step = 1; step <= Steps; step++)
            {
                float t = (float)step / Steps;
                Place(last, next, t);
                shell.Place(world);
                Step(last, next, t, 1f / Steps, float.Lerp(t0, t1, t));
            }
            last = next;
        }

        void Step(BodyPose a, BodyPose b, float t, float dt, float timeSec)
        {
            bool hasWind = wind is { Strength: > 1e-5f };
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

                if (hasWind && !st.IsSoftBody)
                {
                    float u = st.ChainLength > 1 ? (float)st.ChainIndex / (st.ChainLength - 1) : 1f;
                    float windWeight = (st.IsHair ? 0.55f : st.IsWing ? 0.22f : 0.45f) * (0.55f + 0.45f * u);
                    pull += wind!.Evaluate(head, timeSec, loopPeriodSec) * (windWeight * length * dt * dt);
                }

                V next = tip[i] + (tip[i] - before[i]) * MathF.Pow(1 - drag, dt) + pull;
                before[i] = tip[i];
                V dir = next - head;
                float maxRad = Radians(SegmentMaxAngleDeg(st, false));
                dir = ClampAngle(rest, dir.LengthSquared() > 1e-10f ? V.Normalize(dir) : rest, maxRad);
                if (st.IsSoftBody)
                    dir = ClampSoftBodyInward(rest, dir, parent, maxRad);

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
                if (states[i].IsSoftBody || (states[i].IsWing && states[i].ChainIndex == 0)) continue;
                var (parent, head, rest, length) = Rest(a, b, t, i);
                V free = states[i].SolvedDir, dir = free;
                bool touched = false;
                for (int pass = 0; pass < 2; pass++) touched |= Push(i, head, length, ref dir);
                float scaledRadius = states[i].Chain.Radius * BoneWorldScale(world[index[i]]);
                V floored = ClampFloorClearance(head, dir, rest, length, scaledRadius, states[i].RestTipAboveFloor);
                if (floored != dir) { dir = floored; touched = true; }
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
            bool skipArms = states[i].IsHair;
            float deepest = 0;
            V move = default;
            for (int k = 0; k < Along.Length; k++)
            {
                V p = head + dir * (length * Along[k]);
                for (int tube = 0; tube < shell.Tubes; tube++)
                {
                    if (skipArms && shell.IsArm(tube)) continue;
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
                var first = states[i];
                int n = first.ChainLength;
                bool smoothChain = first.IsHair || first.IsTail || first.IsWing || first.IsCape;
                if (!smoothChain || n < 3 || i + n > states.Count) continue;
                float share = first.IsHair ? 1 - MathF.Pow(.6f, dt) : 1 - MathF.Pow(.86f, dt);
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
        float u = st.ChainLength > 1 ? (float)st.ChainIndex / (st.ChainLength - 1) : 1f;
        var (stiff, weight) = st switch
        {
            { IsSoftBody: true } => (1.75f, .22f),
            { IsWing: true, ChainIndex: 0 } => (2.5f, .10f),
            { IsWing: true, ChainIndex: 1 } => (1.8f, .18f),
            { IsWing: true } => (1.3f, .26f),
            { IsTwintail: true, ChainIndex: 0 } => (2.4f, .14f),
            { IsTwintail: true, ChainIndex: 1 } => (1.7f, .26f),
            { IsTwintail: true } => (1f, .48f),
            { IsPonytail: true, ChainIndex: 0 } => (1.85f, .24f),
            { IsPonytail: true } => (1f, .62f),
            { IsHair: true } => (1f, .58f),
            { IsTail: true } => (float.Lerp(1.35f, 0.82f, u), float.Lerp(0.30f, 0.56f, u)),
            { IsCape: true } => (float.Lerp(1.50f, 0.80f, u), float.Lerp(0.30f, 0.62f, u)),
            _ => (1f, .45f)
        };
        // Halved, as in the still solver.
        return (Math.Clamp(st.Chain.Stiffness, 0, 1.5f) * stiff * .5f, st.Chain.Gravity * weight);
    }

    // The body the strands lie on: the same tubes a simulated cape lands on, which bend with the skin.
    // The character's spheres and capsules count as well. They pad the limbs, and are all there is without a body of ours.
    sealed class Shell
    {
        const float Reach = .05f;
        readonly V[] rest = [], restNormal = [], at = [], normal = [];
        readonly (int Joint, float Weight)[][] follow = [];
        readonly M[] inverse = [];
        readonly (int A, int B, int C, int Tube)[] faces = [];
        readonly (int Joint, V A, V B, float Radius, bool IsCapsule, bool IsArm)[] primitives;
        readonly V[] worldA, worldB;
        readonly float[] worldRadius;
        readonly int bodyTubes;
        readonly Dictionary<(int, int, int, int), List<int>> grid = [];
        // Trunk, legs and primitives, each on its own: a lock may lie on the back and still not enter a raised leg.
        internal int Tubes => bodyTubes + primitives.Length;
        internal bool IsArm(int which) => which >= bodyTubes && primitives[which - bodyTubes].IsArm;

        internal Shell(Rig rig, Dictionary<string, int> joints, List<SpringCollider> added)
        {
            var body = rig.Inverse.Length == rig.Base.Count ? CapeBody.Measure(rig, arms: false) : null;
            if (body != null)
            {
                rest = [.. body.Points];
                (restNormal, at, normal) = (new V[rest.Length], new V[rest.Length], new V[rest.Length]);
                bodyTubes = body.Tubes.Count;
                var list = new List<(int, int, int, int)>();
                foreach (var f in body.Faces)
                {
                    // The lids that close a tube lie inside the body and are nothing to land on.
                    if (f.Length != 4) continue;
                    V n = V.Cross(rest[f[2]] - rest[f[0]], rest[f[3]] - rest[f[1]]);
                    foreach (int v in f) restNormal[v] += n;
                    int tube = body.Tubes.FindLastIndex(first => first <= f[0]);
                    list.Add((f[0], f[1], f[2], tube));
                    list.Add((f[0], f[2], f[3], tube));
                }
                faces = [.. list];
                for (int i = 0; i < rest.Length; i++) restNormal[i] = restNormal[i].LengthSquared() > 1e-16f ? V.Normalize(restNormal[i]) : V.UnitY;
                follow = Enumerable.Range(0, rest.Length).Select(i => Enumerable.Range(i * 4, 4).Where(k => body.Weights[k] > 0)
                    .Select(k => ((int)body.Bones[k], body.Weights[k])).ToArray()).ToArray();
                inverse = rig.Inverse;
            }
            primitives = added
                .Where(c => c.Radius > 0 && joints.ContainsKey(c.Bone))
                .Select(c => (
                    Joint: joints[c.Bone],
                    A: c.Offset,
                    B: c.IsCapsule ? c.Tail!.Value : c.Offset,
                    c.Radius,
                    c.IsCapsule,
                    IsArm: IsArmBone(c.Bone)))
                .ToArray();
            worldA = new V[primitives.Length];
            worldB = new V[primitives.Length];
            worldRadius = new float[primitives.Length];
        }

        internal void Place(M[] world)
        {
            for (int i = 0; i < primitives.Length; i++)
            {
                var p = primitives[i];
                M w = world[p.Joint];
                worldA[i] = V.Transform(p.A, w);
                worldB[i] = p.IsCapsule ? V.Transform(p.B, w) : worldA[i];
                worldRadius[i] = p.Radius * BoneWorldScale(w);
            }
            if (rest.Length == 0) return;
            var skin = new M[inverse.Length];
            for (int i = 0; i < skin.Length; i++) skin[i] = inverse[i] * world[i];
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
            }
            grid.Clear();
            for (int i = 0; i < faces.Length; i++)
            {
                var (a, b, c, tube) = faces[i];
                var (x, y, z) = Cell(V.Min(at[a], V.Min(at[b], at[c])));
                var (right, top, front) = Cell(V.Max(at[a], V.Max(at[b], at[c])));
                for (int u = x; u <= right; u++)
                    for (int v = y; v <= top; v++)
                        for (int w = z; w <= front; w++)
                        {
                            if (!grid.TryGetValue((tube, u, v, w), out var list)) grid[(tube, u, v, w)] = list = [];
                            list.Add(i);
                        }
            }
        }
        static (int, int, int) Cell(V p) => ((int)MathF.Floor(p.X / Reach), (int)MathF.Floor(p.Y / Reach), (int)MathF.Floor(p.Z / Reach));

        // The nearest piece of the body, if one is within reach.
        internal bool Near(int which, V p, out V wall, out V away)
        {
            (wall, away) = (default, default);
            if (which >= bodyTubes)
            {
                int idx = which - bodyTubes;
                var prim = primitives[idx];
                V centre = prim.IsCapsule ? ClosestPointOnSegment(p, worldA[idx], worldB[idx]) : worldA[idx];
                V d = p - centre;
                float distSq = d.LengthSquared();
                if (distSq < 1e-10f) return false;
                float dist = MathF.Sqrt(distSq);
                float radius = worldRadius[idx];
                if (dist - radius >= Reach) return false;
                away = d / dist;
                wall = centre + away * radius;
                return true;
            }
            var (x, y, z) = Cell(p);
            float best = Reach * Reach;
            int near = -1;
            V share = default;
            for (int a = x - 1; a <= x + 1; a++)
                for (int b = y - 1; b <= y + 1; b++)
                    for (int c = z - 1; c <= z + 1; c++)
                        if (grid.TryGetValue((which, a, b, c), out var list))
                            foreach (int i in list)
                            {
                                V mix = Closest(p, at[faces[i].A], at[faces[i].B], at[faces[i].C]);
                                V q = Mix(at, i, mix);
                                if (V.DistanceSquared(p, q) is var d && d < best) (best, near, share, wall) = (d, i, mix, q);
                            }
            if (near < 0) return false;
            // Blended between the corners, so that the surface feels round and not faceted.
            away = V.Normalize(Mix(normal, near, share));
            return true;
        }

        V Mix(V[] of, int face, V share) => of[faces[face].A] * share.X + of[faces[face].B] * share.Y + of[faces[face].C] * share.Z;

        // The shares of a triangle's corners at the point of it nearest to p.
        static V Closest(V p, V a, V b, V c)
        {
            V ab = b - a, ac = c - a, n = V.Cross(ab, ac);
            float area = n.LengthSquared();
            if (area > 1e-16f)
            {
                float v = V.Dot(V.Cross(p - a, ac), n) / area, w = V.Dot(V.Cross(ab, p - a), n) / area;
                if (v >= 0 && w >= 0 && v + w <= 1) return new(1 - v - w, v, w);
            }
            float x = Edge(a, b), y = Edge(b, c), z = Edge(c, a);
            float ofAb = V.DistanceSquared(p, V.Lerp(a, b, x)), ofBc = V.DistanceSquared(p, V.Lerp(b, c, y)), ofCa = V.DistanceSquared(p, V.Lerp(c, a, z));
            return ofAb <= ofBc && ofAb <= ofCa ? new(1 - x, x, 0) : ofBc <= ofCa ? new(0, 1 - y, y) : new(z, 0, 1 - z);

            float Edge(V from, V to) => (to - from).LengthSquared() is var l && l > 1e-16f ? Math.Clamp(V.Dot(p - from, to - from) / l, 0, 1) : 0;
        }
    }
}
