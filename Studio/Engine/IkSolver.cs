namespace Studio;

public sealed record IkTarget(
    string Limb,
    V TargetWorld,
    V? PoleWorld = null,
    float SwivelDeg = 0f,
    Quaternion? EndRotationWorld = null,
    bool KeepEndRotation = false,
    float ClavicleAssist = 0f);

public readonly record struct IkResult(bool Reached, float MissMeters, V EndWorld, V MidWorld);

// Unified analytical 2-bone IK solver for arms and legs with pole-vector steering, swivel angle,
// optional clavicle pre-rotation, end-effector world orientation lock, and motion-range layering.
public static class IkSolver
{
    const float ReachToleranceMeters = 0.005f;
    const float MaxClavicleDeg = 30f;

    public static string NormalizeLimb(string limb) => limb.Trim().ToLowerInvariant() switch
    {
        "lefthand" or "leftarm" or "lhand" or "larm" => "leftHand",
        "righthand" or "rightarm" or "rhand" or "rarm" => "rightHand",
        "leftfoot" or "leftleg" or "lfoot" or "lleg" => "leftFoot",
        "rightfoot" or "rightleg" or "rfoot" or "rleg" => "rightFoot",
        _ => limb
    };

    static (string Limb, string Upper, string Middle, string? Clavicle, bool IsLeg) ResolveChain(Rig rig, string rawLimb)
    {
        string limb = NormalizeLimb(rawLimb);
        if (Contacts.Carriers(rig, limb) is not var (upper, middle))
            throw new InvalidOperationException($"Choose a hand or foot (leftHand, rightHand, leftFoot, rightFoot); \"{rawLimb}\" has no 2-bone limb chain.");

        bool isLeg = limb.EndsWith("Foot", StringComparison.Ordinal);
        string? clavicle = null;
        if (!isLeg)
        {
            string parent = rig.Bones.Find(b => b.Name == upper)?.Parent ?? "";
            if (parent.EndsWith("Shoulder", StringComparison.Ordinal) && rig.Bones.Any(b => b.Name == parent))
                clavicle = parent;
        }
        return (limb, upper, middle, clavicle, isLeg);
    }

    // Solves analytical 2-bone IK on the current pose in scene.Values.
    public static IkResult SolveTwoBone(Scene scene, Rig rig, IkTarget spec, Action? beforeApply = null)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(rig);
        ArgumentNullException.ThrowIfNull(spec);
        ValidateTarget(spec);

        var bare = rig.Skeleton();
        var stand = CloneStandScene(scene);
        bare.Stand(stand);
        var chain = ResolveChain(bare, spec.Limb);

        var prev = new Dictionary<string, V>(4);
        foreach (string b in AffectedBones(chain, spec))
            prev[b] = Turns.Read(stand.Values, "r/", b);

        SolveOnStand(stand, bare, chain, spec, prev);

        beforeApply?.Invoke();
        var authored = AffectedBones(chain, spec);
        foreach (string b in authored)
            Turns.Write(scene.Values, "r/", b, Turns.Read(stand.Values, "r/", b));
        SpringSolver.MarkAuthored(scene, authored);
        rig.Stand(scene);

        V endWorld = rig.World[chain.Limb].Translation;
        V midWorld = rig.World[chain.Middle].Translation;
        float miss = V.Distance(endWorld, spec.TargetWorld);
        return new IkResult(miss <= ReachToleranceMeters, miss, endWorld, midWorld);
    }

    // Applies analytical 2-bone IK across frames [from..to] with optional smoothstep easing,
    // writing continuous Euler angles via MotionLayer.Apply.
    public static IkResult SolveRange(Scene scene, Rig rig, IkTarget spec, int from, int to, int ease = 0, Action? beforeApply = null)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(rig);
        ArgumentNullException.ThrowIfNull(spec);
        ValidateTarget(spec);
        if (scene.Pending) throw new InvalidOperationException("Save or discard the current pose first.");
        if (from < 0 || to < from || to > scene.End)
            throw new InvalidOperationException($"Choose a start and an end between frame 0 and frame {scene.End}, with the end after the start.");
        if (ease is < 0 or > 48)
            throw new InvalidOperationException("Easing in and out can take 0 to 48 frames.");

        var bare = rig.Skeleton();
        var still = scene.Values.Where(v => !Scene.Animated(v.Key)).ToDictionary();
        var stand = new Scene { Model = scene.Model, Props = scene.Props, Groups = scene.Groups, Joints = scene.Joints, Values = new(scene.Values) };
        bare.Stand(stand);
        var chain = ResolveChain(bare, spec.Limb);
        var authored = AffectedBones(chain, spec);

        int start = Math.Max(0, from - ease);
        int end = Math.Min(scene.End, to + ease);

        float Share(int frame)
        {
            if (ease == 0) return frame >= from && frame <= to ? 1f : 0f;
            float away = Math.Max(from - frame, frame - to);
            float s = away <= 0 ? 1f : Math.Max(0f, 1f - away / (ease + 1f));
            return s * s * (3f - 2f * s);
        }

        var prev = new Dictionary<string, V>(4);
        var worst = new IkResult(true, 0f, default, default);
        bool hasWorst = false;

        MotionLayer.Apply(scene, start, end, (i, pose) =>
        {
            int frame = start + i;
            float share = Share(frame);
            foreach (string b in authored) prev.TryAdd(b, Turns.Read(pose, "r/", b));
            if (share <= 0f) return;

            stand.Values = new(still);
            foreach (var (k, v) in pose) stand.Values[k] = v;
            bare.Stand(stand);

            var origRot = new Dictionary<string, Quaternion>(authored.Count);
            foreach (string b in authored) origRot[b] = stand.Rotation(b);

            var frameResult = SolveOnStand(stand, bare, chain, spec, prev);

            foreach (string b in authored)
            {
                var solvedRot = stand.Rotation(b);
                var blendedRot = share >= 0.9999f ? solvedRot : Quaternion.Slerp(origRot[b], solvedRot, share);
                var euler = Turns.Angles(blendedRot, prev[b]);
                prev[b] = euler;
                Turns.Write(pose, "r/", b, euler);
            }

            if (share >= 0.9999f && (!hasWorst || frameResult.MissMeters > worst.MissMeters))
            {
                worst = frameResult;
                hasWorst = true;
            }
        }, beforeApply);

        SpringSolver.MarkAuthored(scene, authored);
        rig.Update(scene);
        return hasWorst
            ? worst
            : new IkResult(
                V.Distance(rig.World[chain.Limb].Translation, spec.TargetWorld) <= ReachToleranceMeters,
                V.Distance(rig.World[chain.Limb].Translation, spec.TargetWorld),
                rig.World[chain.Limb].Translation,
                rig.World[chain.Middle].Translation);
    }

    static void ValidateTarget(IkTarget spec)
    {
        if (!float.IsFinite(spec.TargetWorld.X) || !float.IsFinite(spec.TargetWorld.Y) || !float.IsFinite(spec.TargetWorld.Z))
            throw new ArgumentException("IK target position must be finite.", nameof(spec));
        if (spec.PoleWorld is { } p && (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z)))
            throw new ArgumentException("IK pole position must be finite.", nameof(spec));
        if (!float.IsFinite(spec.SwivelDeg))
            throw new ArgumentException("IK swivel angle must be finite.", nameof(spec));
        if (!float.IsFinite(spec.ClavicleAssist))
            throw new ArgumentException("IK clavicle assist must be finite.", nameof(spec));
    }

    static Scene CloneStandScene(Scene scene) => new()
    {
        Model = scene.Model,
        Props = scene.Props,
        Groups = scene.Groups,
        Joints = scene.Joints,
        Values = new(scene.Values)
    };

    static List<string> AffectedBones((string Limb, string Upper, string Middle, string? Clavicle, bool IsLeg) chain, IkTarget spec)
    {
        var list = new List<string>(4);
        if (chain.Clavicle != null && spec.ClavicleAssist > 0f) list.Add(chain.Clavicle);
        list.Add(chain.Upper);
        list.Add(chain.Middle);
        if (spec.EndRotationWorld.HasValue || spec.KeepEndRotation) list.Add(chain.Limb);
        return list;
    }

    static IkResult SolveOnStand(
        Scene stand,
        Rig bare,
        (string Limb, string Upper, string Middle, string? Clavicle, bool IsLeg) chain,
        IkTarget spec,
        Dictionary<string, V> prevEuler)
    {
        Joint Bone(string name) => bare.Bones.First(b => b.Name == name);
        var upperJoint = Bone(chain.Upper);
        var middleJoint = Bone(chain.Middle);

        Quaternion? desiredEndRot = spec.EndRotationWorld.HasValue
            ? Quaternion.Normalize(spec.EndRotationWorld.Value)
            : (spec.KeepEndRotation ? Turns.Of(bare.World[chain.Limb]) : null);

        // Optional clavicle pre-rotation toward the target (computed from neutral clavicle pose so
        // repeated solves are idempotent and capped within anatomical shoulder elevation/protraction).
        float clavAssist = Math.Clamp(spec.ClavicleAssist, 0f, 1f);
        if (chain.Clavicle is { } clavName && clavAssist > 0f)
        {
            var clavJoint = Bone(clavName);
            M parentMat = bare.Parent(clavJoint.Parent);
            if (M.Invert(parentMat, out var invParent))
            {
                V clavOrigin = (M.CreateTranslation(clavJoint.Offset + stand.Move(clavName)) * parentMat).Translation;
                V restChildLocal = upperJoint.Offset + stand.Move(chain.Upper);
                V targetInParent = V.TransformNormal(spec.TargetWorld - clavOrigin, invParent);
                if (restChildLocal.LengthSquared() > 1e-8f && targetInParent.LengthSquared() > 1e-8f)
                {
                    var delta = SpringSolver.FromToRotation(restChildLocal, targetInParent);
                    float fullAngle = 2f * MathF.Acos(Math.Clamp(MathF.Abs(delta.W), 0f, 1f));
                    if (fullAngle > 1e-5f)
                    {
                        float maxRad = MaxClavicleDeg * (MathF.PI / 180f) * clavAssist;
                        float applyRad = MathF.Min(fullAngle * 0.5f * clavAssist, maxRad);
                        var clavRot = Quaternion.Slerp(Quaternion.Identity, delta, applyRad / fullAngle);
                        var near = prevEuler.TryGetValue(clavName, out var pe) ? pe : (V?)null;
                        Turns.Write(stand.Values, "r/", clavName, Turns.Angles(clavRot, near));
                        bare.Stand(stand);
                    }
                }
            }
        }

        // Compute the bend plane once from the initial pose + pole/swivel so refinement iterations
        // never drift around the shoulder/hip-to-target axis.
        V a0 = bare.World[chain.Upper].Translation;
        V b0 = bare.World[chain.Middle].Translation;
        V c0 = bare.World[chain.Limb].Translation;
        V to0 = spec.TargetWorld - a0;
        V axis0 = to0.LengthSquared() > 1e-10f
            ? V.Normalize(to0)
            : (V.DistanceSquared(a0, c0) > 1e-10f ? V.Normalize(c0 - a0) : -V.UnitY);

        V baseBend = ComputeBendDirection(bare, chain, a0, b0, c0, axis0, spec.PoleWorld, spec.SwivelDeg);

        // Iterative refinement handles bone scale sliders and Euler round-trip precision cleanly.
        for (int tries = 0; tries < 6; tries++)
        {
            V a = bare.World[chain.Upper].Translation;
            V b = bare.World[chain.Middle].Translation;
            V c = bare.World[chain.Limb].Translation;
            float l1 = V.Distance(a, b);
            float l2 = V.Distance(b, c);
            if (l1 < 1e-4f || l2 < 1e-4f) break;

            V to = spec.TargetWorld - a;
            float targetDist = to.Length();
            V axis = targetDist > 1e-6f ? to / targetDist : axis0;

            float minReach = MathF.Abs(l1 - l2) + 1e-4f;
            float maxReach = MathF.Max(minReach, l1 + l2);
            float d = Math.Clamp(targetDist, minReach, maxReach);
            float x = (l1 * l1 - l2 * l2 + d * d) / (2f * d);
            float h = MathF.Sqrt(MathF.Max(0f, l1 * l1 - x * x));

            V bend = baseBend - axis * V.Dot(baseBend, axis);
            if (bend.LengthSquared() < 1e-10f)
                bend = FallbackPerp(axis, chain.IsLeg);
            else
                bend = V.Normalize(bend);

            V midDesired = a + axis * x + bend * h;
            V endDesired = a + axis * d;

            var nearUpper = prevEuler.TryGetValue(chain.Upper, out var pu) ? pu : (V?)null;
            AimJoint(stand, bare, upperJoint, b, midDesired, nearUpper);
            bare.Stand(stand);

            var nearMid = prevEuler.TryGetValue(chain.Middle, out var pm) ? pm : (V?)null;
            AimJoint(stand, bare, middleJoint, bare.World[chain.Limb].Translation, endDesired, nearMid);
            bare.Stand(stand);

            if (V.Distance(bare.World[chain.Limb].Translation, endDesired) < 1e-5f)
                break;
        }

        if (desiredEndRot is { } targetEndRot)
        {
            var midWorldRot = Turns.Of(bare.World[chain.Middle]);
            var localEndRot = Quaternion.Normalize(Quaternion.Inverse(midWorldRot) * targetEndRot);
            var nearEnd = prevEuler.TryGetValue(chain.Limb, out var pe) ? pe : (V?)null;
            Turns.Write(stand.Values, "r/", chain.Limb, Turns.Angles(localEndRot, nearEnd));
            bare.Stand(stand);
        }

        V finalEnd = bare.World[chain.Limb].Translation;
        V finalMid = bare.World[chain.Middle].Translation;
        float miss = V.Distance(finalEnd, spec.TargetWorld);
        return new IkResult(miss <= ReachToleranceMeters, miss, finalEnd, finalMid);
    }

    static V ComputeBendDirection(
        Rig bare,
        (string Limb, string Upper, string Middle, string? Clavicle, bool IsLeg) chain,
        V a, V b, V c, V axis,
        V? poleWorld, float swivelDeg)
    {
        V bend = default;
        if (poleWorld is { } pole)
        {
            V poleVec = pole - a;
            bend = poleVec - axis * V.Dot(poleVec, axis);
        }

        if (bend.LengthSquared() < 1e-8f)
        {
            bend = Posing.Bend(bare, chain.Upper, a, b, c, axis);
            if (bend.LengthSquared() < 1e-8f)
                bend = FallbackPerp(axis, chain.IsLeg);
        }

        bend = V.Normalize(bend);

        if (MathF.Abs(swivelDeg) > 1e-5f)
        {
            var swivelQ = Quaternion.CreateFromAxisAngle(axis, swivelDeg * (MathF.PI / 180f));
            bend = V.Transform(bend, swivelQ);
            bend -= axis * V.Dot(bend, axis);
            bend = bend.LengthSquared() > 1e-10f ? V.Normalize(bend) : FallbackPerp(axis, chain.IsLeg);
        }

        return bend;
    }

    static V FallbackPerp(V axis, bool isLeg)
    {
        V pref = isLeg ? V.UnitZ : -V.UnitZ;
        V perp = pref - axis * V.Dot(pref, axis);
        if (perp.LengthSquared() < 1e-8f)
            perp = V.Cross(axis, MathF.Abs(axis.X) < 0.8f ? V.UnitX : V.UnitY);
        return V.Normalize(perp);
    }

    static void AimJoint(Scene stand, Rig bare, Joint pivot, V currentChildWorld, V desiredChildWorld, V? nearEuler)
    {
        V center = bare.World[pivot.Name].Translation;
        if (!M.Invert(bare.Parent(pivot.Parent), out var invParent)) return;
        V fromLocal = V.TransformNormal(currentChildWorld - center, invParent);
        V toLocal = V.TransformNormal(desiredChildWorld - center, invParent);
        if (fromLocal.LengthSquared() < 1e-10f || toLocal.LengthSquared() < 1e-10f) return;

        var delta = SpringSolver.FromToRotation(fromLocal, toLocal);
        var nextRot = Quaternion.Normalize(delta * stand.Rotation(pivot.Name));
        Turns.Write(stand.Values, "r/", pivot.Name, Turns.Angles(nextRot, nearEuler));
    }
}
