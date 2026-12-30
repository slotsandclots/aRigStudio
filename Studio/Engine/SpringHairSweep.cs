namespace Studio;

public static partial class SpringSolver
{
    // Extra pitch along the hanging sheet, in degrees from the simulated style.
    // Lift over the arm, then turn back down so the ends still follow the spring.
    static ReadOnlySpan<float> SweepArc(int joints) => joints switch
    {
        3 => [30, 45, 10],
        4 => [30, 50, 20, 0],
        _ => [30, 50, 30, 10, 0]
    };

    // The arm can pass between a strand's joints in a single frame. Pushing
    // those joints individually can send them to opposite sides of the arm.
    // Measure the finished motion first, then lift the loose hair as one sheet.
    static void SweepHair(Rig rig, BoneState[] roots, List<SpringCollider> colliders,
        SortedDictionary<int, Dictionary<string, float>> keys, Dictionary<string, float> baseValues,
        string[] baseTracks, bool loop)
    {
        if (roots.Length == 0 || keys.Count < 2 || rig.Inverse.Length != rig.Base.Count) return;
        var skeleton = rig.Skeleton();
        var joints = rig.Base.Select(b => b.Name).ToHashSet();
        if (!joints.Contains("chest")) return;
        var arms = (from side in new[] { "left", "right" }
                    let shoulder = side + "UpperArm"
                    let elbow = side + "LowerArm"
                    where joints.Contains(shoulder) && joints.Contains(elbow)
                    from c in colliders
                    where c.IsCapsule && c.Radius > 0 && (c.Bone == shoulder || c.Bone == elbow)
                    select (shoulder, elbow, c)).ToArray();
        if (arms.Length == 0) return;

        // Only visible vertices carried mainly by a free strand count. Keep all
        // four influences when posing them, including the fixed hair at the crown.
        var loose = roots.SelectMany(s => s.Chain.Bones).ToHashSet();
        var points = new List<(Surface Part, int Index)>();
        foreach (var part in rig.Parts.Where(p => p.Name.StartsWith("hair") && p.Weights.Length > 0))
            foreach (int i in part.Indices.Distinct())
            {
                int main = 4 * i;
                for (int k = main + 1; k < 4 * i + 4; k++)
                    if (part.Weights[k] > part.Weights[main]) main = k;
                if (loose.Contains(rig.Base[part.Bones[main]].Name)) points.Add((part, i));
            }
        if (points.Count == 0) return;

        // Every baked frame is present. A sparse original key in a loop still
        // means zero for omitted tracks, while unkeyed settings stay constant.
        var fixedValues = baseValues.ExceptBy(baseTracks, kv => kv.Key).ToArray();
        var pose = new Scene();
        var world = skeleton.World;
        var skin = new M[rig.Base.Count];
        var active = new List<(V A, V B, float Radius, float Scale)>(arms.Length);
        int end = keys.Count - 1;
        var need = new float[end + 1];
        for (int frame = 0; frame <= end; frame++)
        {
            pose.Values = fixedValues.Length == 0 ? keys[frame] : new(keys[frame]);
            foreach (var (k, v) in fixedValues) pose.Values[k] = v;
            skeleton.Stand(pose);
            V rear = V.Normalize(V.TransformNormal(-V.UnitZ, world["chest"]));
            V up = V.Normalize(V.TransformNormal(V.UnitY, world["chest"]));
            active.Clear();
            foreach (var (shoulder, elbow, c) in arms)
            {
                V pivot = world[shoulder].Translation;
                V arm = world[elbow].Translation - pivot;
                if (V.Dot(arm, up) >= 0) continue;
                float scale = BoneWorldScale(world[shoulder]);
                M w = world[c.Bone];
                V a = V.Transform(c.Offset, w), b = V.Transform(c.Tail!.Value, w);
                // A bent forearm can reach behind the shoulder even if the elbow
                // is in front. Ignore overhead reaches and arms resting at the side.
                float reachBack = V.Dot(arm, rear);
                if (c.Bone == elbow && V.Dot(b - pivot, up) < 0)
                    reachBack = Math.Max(reachBack, V.Dot(b - pivot, rear));
                if (reachBack >= .025f * scale)
                    active.Add((a, b, c.Radius * BoneWorldScale(w), scale));
            }
            if (active.Count == 0) continue;
            for (int j = 0; j < skin.Length; j++) skin[j] = rig.Inverse[j] * world[rig.Base[j].Name];
            foreach (var (part, i) in points)
            {
                V p = default;
                for (int k = 4 * i; k < 4 * i + 4; k++)
                    if (part.Weights[k] > 0) p += V.Transform(part.Vertices[i], skin[part.Bones[k]]) * part.Weights[k];
                foreach (var (a, b, radius, scale) in active)
                {
                    float depth = radius - V.Distance(p, ClosestPointOnSegment(p, a, b));
                    need[frame] = Math.Max(need[frame], depth / (.030f * scale));
                }
                if (need[frame] >= 1) break;
            }
        }

        // Anticipate each contact and ease away over ten frames at 24 fps.
        // The duplicate end pose of a loop uses the same neighbours as frame zero.
        const int reach = 10, hold = 3;
        for (int frame = 0; frame <= end; frame++)
        {
            float amount = 0;
            for (int k = -reach; k <= reach; k++)
            {
                int other = frame + k;
                if (loop) other = (other % end + end) % end;
                else if (other < 0 || other > end) continue;
                float u = Math.Max(0, Math.Abs(k) - hold) / (float)(reach - hold);
                amount = Math.Max(amount, Math.Min(1, need[other]) * (1 - Easing.Share(Easing.Smooth, u)));
            }
            if (amount <= 0) continue;
            foreach (var root in roots) Bend(root, keys[frame], amount);
        }
    }

    static void Bend(BoneState root, Dictionary<string, float> key, float amount)
    {
        float limit = SegmentPostColliderCapDeg(root, false) * (MathF.PI / 180);
        float total = 0;
        var arc = SweepArc(root.ChainLength);
        for (int j = 0; j < arc.Length; j++)
        {
            string bone = root.Chain.Bones[j];
            V old = Turns.Read(key, "r/", bone);
            V next = old with { X = old.X + arc[j] * amount - total };
            var turn = Turns.Of(next);
            float angle = 2 * MathF.Acos(Math.Clamp(turn.W, -1, 1));
            if (angle > limit)
                next = Turns.Angles(Quaternion.Slerp(Quaternion.Identity, turn, limit / angle), old);
            // Pass on only the bend the preceding joints could not supply.
            total += next.X - old.X;
            Turns.Write(key, "r/", bone, next);
        }
    }
}
