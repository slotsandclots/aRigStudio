namespace Studio;

public sealed record LookAtSpec(
    V TargetWorld,
    float EyesWeight = 1f,
    float HeadWeight = 0.55f,
    float NeckWeight = 0.25f,
    float ChestWeight = 0.10f,
    bool Additive = false);

// Hierarchical top-down look-at solver distributing gaze across upperChest -> neck -> head -> leftEye & rightEye
// with anatomical yaw/pitch clamps, LargeIris eye tightening, and independent eye convergence rays.
public static class LookAtSolver
{
    const float RadToDeg = 180f / MathF.PI;

    // Anatomical yaw/pitch limits in degrees.
    // Convention: +yaw turns +Z toward +X (character's left); +pitch tilts +Z downward (-Y), -pitch tilts upward (+Y).
    const float ChestMaxYaw = 25f, ChestUpMax = 18f, ChestDownMax = 20f;
    const float NeckMaxYaw = 30f, NeckUpMax = 22f, NeckDownMax = 25f;
    const float HeadMaxYaw = 55f, HeadUpMax = 35f, HeadDownMax = 40f;

    // Eye limits match VRM first-person bone look-at constraints (Vrm.cs:VrmLook).
    const float EyeNormalInner = 8f, EyeNormalOuter = 12f, EyeNormalUp = 10f, EyeNormalDown = 10f;
    const float EyeLargeInner = 5.5f, EyeLargeOuter = 10f, EyeLargeUp = 8f, EyeLargeDown = 6f;

    // Solves hierarchical look-at on the current pose in scene.Values.
    public static void Apply(Scene scene, Rig rig, LookAtSpec spec, Action? beforeApply = null)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(rig);
        ArgumentNullException.ThrowIfNull(spec);
        ValidateSpec(spec);

        var bare = rig.Skeleton();
        var stand = new Scene
        {
            Model = scene.Model,
            Props = scene.Props,
            Groups = scene.Groups,
            Joints = scene.Joints,
            Values = new(scene.Values)
        };
        bare.Stand(stand);

        bool largeIris = HasLargeIris(rig);
        var activeBones = ResolveActiveBones(bare, spec);
        if (activeBones.Count == 0) return;

        var prev = new Dictionary<string, V>(activeBones.Count);
        foreach (string b in activeBones)
            prev[b] = Turns.Read(stand.Values, "r/", b);

        SolveOnStand(stand, bare, spec, largeIris, prev);

        beforeApply?.Invoke();
        foreach (string b in activeBones)
            Turns.Write(scene.Values, "r/", b, Turns.Read(stand.Values, "r/", b));
        SpringSolver.MarkAuthored(scene, activeBones);
        rig.Stand(scene);
    }

    // Applies hierarchical look-at across frames [from..to] with optional smoothstep easing,
    // layered cleanly through MotionLayer.Apply.
    public static void ApplyRange(Scene scene, Rig rig, LookAtSpec spec, int from, int to, int ease = 0, Action? beforeApply = null)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(rig);
        ArgumentNullException.ThrowIfNull(spec);
        ValidateSpec(spec);
        if (scene.Pending) throw new InvalidOperationException("Save or discard the current pose first.");
        if (from < 0 || to < from || to > scene.End)
            throw new InvalidOperationException($"Choose a start and an end between frame 0 and frame {scene.End}, with the end after the start.");
        if (ease is < 0 or > 48)
            throw new InvalidOperationException("Easing in and out can take 0 to 48 frames.");

        var bare = rig.Skeleton();
        var still = scene.Values.Where(v => !Scene.Animated(v.Key)).ToDictionary();
        var stand = new Scene { Model = scene.Model, Props = scene.Props, Groups = scene.Groups, Joints = scene.Joints, Values = new(scene.Values) };
        bare.Stand(stand);

        bool largeIris = HasLargeIris(rig);
        var activeBones = ResolveActiveBones(bare, spec);
        if (activeBones.Count == 0) return;

        int start = Math.Max(0, from - ease);
        int end = Math.Min(scene.End, to + ease);

        float Share(int frame)
        {
            if (ease == 0) return frame >= from && frame <= to ? 1f : 0f;
            float away = Math.Max(from - frame, frame - to);
            float s = away <= 0 ? 1f : Math.Max(0f, 1f - away / (ease + 1f));
            return s * s * (3f - 2f * s);
        }

        var prev = new Dictionary<string, V>(activeBones.Count);
        MotionLayer.Apply(scene, start, end, (i, pose) =>
        {
            int frame = start + i;
            float share = Share(frame);
            foreach (string b in activeBones) prev.TryAdd(b, Turns.Read(pose, "r/", b));
            if (share <= 0f) return;

            stand.Values = new(still);
            foreach (var (k, v) in pose) stand.Values[k] = v;
            bare.Stand(stand);

            var origRot = new Dictionary<string, Quaternion>(activeBones.Count);
            foreach (string b in activeBones) origRot[b] = stand.Rotation(b);

            SolveOnStand(stand, bare, spec, largeIris, prev);

            foreach (string b in activeBones)
            {
                var solvedRot = stand.Rotation(b);
                var blended = share >= 0.9999f ? solvedRot : Quaternion.Slerp(origRot[b], solvedRot, share);
                var euler = Turns.Angles(blended, prev[b]);
                prev[b] = euler;
                Turns.Write(pose, "r/", b, euler);
            }
        }, beforeApply);

        SpringSolver.MarkAuthored(scene, activeBones);
        rig.Update(scene);
    }

    // Resets look-at bone rotations in the current pose back to neutral.
    public static void Clear(Scene scene, Rig rig, Action? beforeApply = null)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(rig);

        if (rig.Bones.Count == 0 && rig.Base.Count > 0) rig.Stand(scene);
        string chestBone = rig.Bones.Any(b => b.Name == "upperChest") ? "upperChest" : "chest";
        string[] candidates = [chestBone, "neck", "head", "leftEye", "rightEye"];
        var cleared = new List<string>(candidates.Length);

        beforeApply?.Invoke();
        foreach (string bone in candidates)
        {
            if (!rig.Bones.Any(b => b.Name == bone)) continue;
            cleared.Add(bone);
            string prefix = "r/" + bone + "/";
            scene.Values.Remove(prefix + "x");
            scene.Values.Remove(prefix + "y");
            scene.Values.Remove(prefix + "z");
        }
        if (cleared.Count > 0) SpringSolver.MarkAuthored(scene, cleared);
        rig.Stand(scene);
    }

    static bool HasLargeIris(Rig rig) =>
        rig.Parts.Any(p => p.Name == "face_skin" && p.Style?.LargeIris == true);

    static void ValidateSpec(LookAtSpec spec)
    {
        if (!float.IsFinite(spec.TargetWorld.X) || !float.IsFinite(spec.TargetWorld.Y) || !float.IsFinite(spec.TargetWorld.Z))
            throw new ArgumentException("Look-at target position must be finite.", nameof(spec));
    }

    static string? ResolveChestBone(Rig bare) =>
        bare.World.ContainsKey("upperChest") ? "upperChest"
        : bare.World.ContainsKey("chest") ? "chest"
        : null;

    static List<string> ResolveActiveBones(Rig bare, LookAtSpec spec)
    {
        var list = new List<string>(5);
        if (spec.ChestWeight > 0f && ResolveChestBone(bare) is { } chest) list.Add(chest);
        if (spec.NeckWeight > 0f && bare.World.ContainsKey("neck")) list.Add("neck");
        if (spec.HeadWeight > 0f && bare.World.ContainsKey("head")) list.Add("head");
        if (spec.EyesWeight > 0f)
        {
            if (bare.World.ContainsKey("leftEye")) list.Add("leftEye");
            if (bare.World.ContainsKey("rightEye")) list.Add("rightEye");
        }
        return list;
    }

    static V GazeOrigin(Rig bare, string fallbackBone)
    {
        bool hasL = bare.World.TryGetValue("leftEye", out var lEye);
        bool hasR = bare.World.TryGetValue("rightEye", out var rEye);
        if (hasL && hasR) return (lEye.Translation + rEye.Translation) * 0.5f;
        if (hasL) return lEye.Translation;
        if (hasR) return rEye.Translation;
        if (bare.World.TryGetValue("head", out var head)) return head.Translation;
        return bare.World[fallbackBone].Translation;
    }

    static void SolveOnStand(Scene stand, Rig bare, LookAtSpec spec, bool largeIris, Dictionary<string, V> prevEuler)
    {
        string? chestBone = ResolveChestBone(bare);
        float chestW = Math.Clamp(spec.ChestWeight, 0f, 1f);
        float neckW = Math.Clamp(spec.NeckWeight, 0f, 1f);
        float headW = Math.Clamp(spec.HeadWeight, 0f, 1f);
        float eyesW = Math.Clamp(spec.EyesWeight, 0f, 1f);

        if (!spec.Additive)
        {
            void Zero(string? b)
            {
                if (b == null || !bare.World.ContainsKey(b)) return;
                stand.Values.Remove("r/" + b + "/x");
                stand.Values.Remove("r/" + b + "/y");
                stand.Values.Remove("r/" + b + "/z");
            }
            if (chestW > 0f) Zero(chestBone);
            if (neckW > 0f) Zero("neck");
            if (headW > 0f) Zero("head");
            if (eyesW > 0f) { Zero("leftEye"); Zero("rightEye"); }
            bare.Stand(stand);
        }

        // 1. Upper chest (or chest fallback)
        if (chestW > 0f && chestBone != null)
        {
            AimBone(stand, bare, chestBone, GazeOrigin(bare, chestBone), spec.TargetWorld,
                chestW, -ChestMaxYaw, ChestMaxYaw, -ChestUpMax, ChestDownMax, spec.Additive, prevEuler);
            bare.Stand(stand);
        }

        // 2. Neck
        if (neckW > 0f && bare.World.ContainsKey("neck"))
        {
            AimBone(stand, bare, "neck", GazeOrigin(bare, "neck"), spec.TargetWorld,
                neckW, -NeckMaxYaw, NeckMaxYaw, -NeckUpMax, NeckDownMax, spec.Additive, prevEuler);
            bare.Stand(stand);
        }

        // 3. Head
        if (headW > 0f && bare.World.ContainsKey("head"))
        {
            AimBone(stand, bare, "head", GazeOrigin(bare, "head"), spec.TargetWorld,
                headW, -HeadMaxYaw, HeadMaxYaw, -HeadUpMax, HeadDownMax, spec.Additive, prevEuler);
            bare.Stand(stand);
        }

        // 4. Independent left and right eyes (stereoscopic convergence rays + LargeIris clamps)
        if (eyesW > 0f)
        {
            float inner = largeIris ? EyeLargeInner : EyeNormalInner;
            float outer = largeIris ? EyeLargeOuter : EyeNormalOuter;
            float up = largeIris ? EyeLargeUp : EyeNormalUp;
            float down = largeIris ? EyeLargeDown : EyeNormalDown;

            // leftEye (+X side): +yaw turns outward (left), -yaw turns inward (right/nose).
            if (bare.World.ContainsKey("leftEye"))
            {
                AimBone(stand, bare, "leftEye", bare.World["leftEye"].Translation, spec.TargetWorld,
                    eyesW, -inner, outer, -up, down, spec.Additive, prevEuler);
            }
            // rightEye (-X side): +yaw turns inward (left/nose), -yaw turns outward (right).
            if (bare.World.ContainsKey("rightEye"))
            {
                AimBone(stand, bare, "rightEye", bare.World["rightEye"].Translation, spec.TargetWorld,
                    eyesW, -outer, inner, -up, down, spec.Additive, prevEuler);
            }
            bare.Stand(stand);
        }
    }

    static void AimBone(
        Scene stand,
        Rig bare,
        string boneName,
        V rayOriginWorld,
        V targetWorld,
        float weight,
        float minYawDeg,
        float maxYawDeg,
        float minPitchDeg,
        float maxPitchDeg,
        bool additive,
        Dictionary<string, V> prevEuler)
    {
        V rayWorld = targetWorld - rayOriginWorld;
        if (rayWorld.LengthSquared() < 1e-10f) return;

        var boneWorldRot = Turns.Of(bare.World[boneName]);
        V rayLocal = V.Transform(V.Normalize(rayWorld), Quaternion.Inverse(boneWorldRot));

        float resYawDeg = MathF.Atan2(rayLocal.X, rayLocal.Z) * RadToDeg;
        float horiz = MathF.Sqrt(rayLocal.X * rayLocal.X + rayLocal.Z * rayLocal.Z);
        float resPitchDeg = MathF.Atan2(-rayLocal.Y, horiz) * RadToDeg;

        float deltaYaw = resYawDeg * weight;
        float deltaPitch = resPitchDeg * weight;

        V finalEuler;
        if (!additive)
        {
            float yaw = Math.Clamp(deltaYaw, minYawDeg, maxYawDeg);
            float pitch = Math.Clamp(deltaPitch, minPitchDeg, maxPitchDeg);
            finalEuler = new(pitch, yaw, 0f);
        }
        else
        {
            var curRot = stand.Rotation(boneName);
            var deltaRot = Turns.Of(new V(deltaPitch, deltaYaw, 0f));
            var near = prevEuler.TryGetValue(boneName, out var pe) ? pe : (V?)null;
            var combined = Turns.Angles(Quaternion.Normalize(curRot * deltaRot), near);
            finalEuler = new(
                Math.Clamp(combined.X, minPitchDeg, maxPitchDeg),
                Math.Clamp(combined.Y, minYawDeg, maxYawDeg),
                combined.Z);
        }

        Turns.Write(stand.Values, "r/", boneName, finalEuler);
    }
}
