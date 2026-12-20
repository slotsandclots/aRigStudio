namespace Studio;

// High-craft anime pose presets and showcase animation working across any 55-bone humanoid rig
// (with graceful fallback when optional finger or tail bones are absent).
public static class Poses
{
    public static readonly string[] Presets = ["apose", "contrapposto", "overhead", "hero", "idle"];

    static string Normalize(string name) =>
        name.Replace("-", "").Replace("_", "").Replace(" ", "").ToLowerInvariant();

    public static bool IsPreset(string name) => Normalize(name) is "apose" or "a" or "contrapposto" or "overhead" or "hero" or "idle";

    public static bool Apply(Scene scene, Rig rig, string preset)
    {
        switch (Normalize(preset))
        {
            case "apose":
            case "a":
                APose(scene, rig);
                return true;
            case "contrapposto":
                Contrapposto(scene, rig);
                return true;
            case "overhead":
                Overhead(scene, rig);
                return true;
            case "hero":
                Hero(scene, rig);
                return true;
            case "idle":
                Idle(scene, rig);
                return true;
            default:
                return false;
        }
    }

    // Graceful anime A-pose (~38 deg lowered arms, gentle elbow/wrist softening, curled fingers, poised chin).
    public static void APose(Scene scene, Rig rig)
    {
        var bones = ResetBody(scene, rig);
        Rot(scene, bones, "spine", -1.5f, 0f, 0f);
        Rot(scene, bones, "chest", 1.5f, 0f, 0f);
        Rot(scene, bones, "neck", 2f, 0f, 0f);
        Rot(scene, bones, "head", 3f, 0f, 0f);

        Rot(scene, bones, "leftShoulder", 0f, 0f, -5f);
        Rot(scene, bones, "leftUpperArm", 2f, -4f, -36f);
        Rot(scene, bones, "leftLowerArm", 0f, -10f, -4f);
        Rot(scene, bones, "leftHand", 0f, -4f, 7f);

        Rot(scene, bones, "rightShoulder", 0f, 0f, 5f);
        Rot(scene, bones, "rightUpperArm", 2f, 4f, 36f);
        Rot(scene, bones, "rightLowerArm", 0f, 10f, 4f);
        Rot(scene, bones, "rightHand", 0f, 4f, -7f);

        CurlHand(scene, bones, left: true, 14f, 20f, 26f, 32f, 12f);
        CurlHand(scene, bones, left: false, 14f, 20f, 26f, 32f, 12f);

        Rot(scene, bones, "leftUpperLeg", 0f, 3f, 2.5f);
        Rot(scene, bones, "leftLowerLeg", 2f, 0f, 0f);
        Rot(scene, bones, "leftFoot", -2f, 0f, -2.5f);

        Rot(scene, bones, "rightUpperLeg", 0f, -3f, -2.5f);
        Rot(scene, bones, "rightLowerLeg", 2f, 0f, 0f);
        Rot(scene, bones, "rightFoot", -2f, 0f, 2.5f);

        CurveTail(scene, bones, [(-8f, 6f), (-4f, 10f), (4f, 6f), (8f, -4f), (6f, -6f), (4f, -4f)]);
    }

    // ZZZ-style dynamic rogue contrapposto idle: pelvis shift + tilt, weight-bearing left leg,
    // relaxed bent right knee, subtle torso twist, poised asymmetric hands, confident head tilt,
    // and graceful S-curved tail when tail bones exist.
    public static void Contrapposto(Scene scene, Rig rig)
    {
        var bones = ResetBody(scene, rig);

        Move(scene, bones, "hips", 0.032f, -0.026f, 0f);
        Rot(scene, bones, "hips", 2f, -10f, 7f);

        // Weight-bearing left leg
        Rot(scene, bones, "leftUpperLeg", -2f, 5f, -5.5f);
        Rot(scene, bones, "leftLowerLeg", 4f, 0f, 0f);
        Rot(scene, bones, "leftFoot", -2f, 2f, -2f);

        // Relaxed bent right leg popped forward/out
        Rot(scene, bones, "rightUpperLeg", -16f, -12f, -10f);
        Rot(scene, bones, "rightLowerLeg", 24f, 0f, 0f);
        Rot(scene, bones, "rightFoot", -8f, -4f, 4f);

        // Counter-balanced torso S-curve
        Rot(scene, bones, "spine", -3f, 7f, -5f);
        Rot(scene, bones, "chest", 2f, 8f, -4f);
        Rot(scene, bones, "upperChest", 1f, 5f, -2f);

        // Confident tilted head looking at viewer
        Rot(scene, bones, "neck", 2f, -5f, 4f);
        Rot(scene, bones, "head", 4f, -8f, 6f);

        // Left arm poised near hip
        Rot(scene, bones, "leftShoulder", 0f, 4f, -6f);
        Rot(scene, bones, "leftUpperArm", 10f, -14f, -56f);
        Rot(scene, bones, "leftLowerArm", 0f, -34f, -10f);
        Rot(scene, bones, "leftHand", -4f, -8f, 14f);
        CurlHand(scene, bones, left: true, 18f, 26f, 34f, 40f, 16f);

        // Right arm raised in poised rogue gesture
        Rot(scene, bones, "rightShoulder", 0f, -5f, 4f);
        Rot(scene, bones, "rightUpperArm", -8f, 22f, 42f);
        Rot(scene, bones, "rightLowerArm", -6f, 54f, -24f);
        Rot(scene, bones, "rightHand", -10f, 12f, -18f);
        CurlHand(scene, bones, left: false, 10f, 16f, 34f, 42f, 18f);

        // Sinuous S-curved rogue tail
        CurveTail(scene, bones, [(-12f, 16f), (-6f, 24f), (8f, 18f), (16f, -16f), (20f, -24f), (12f, -16f)]);
    }

    // Arms raised overhead: clavicle lift + bodysuit/corset shoulder skinning stress test.
    public static void Overhead(Scene scene, Rig rig)
    {
        var bones = ResetBody(scene, rig);

        Rot(scene, bones, "spine", -4f, 0f, 0f);
        Rot(scene, bones, "chest", -5f, 0f, 0f);
        Rot(scene, bones, "upperChest", -3f, 0f, 0f);
        Rot(scene, bones, "neck", -2f, 0f, 0f);
        Rot(scene, bones, "head", -4f, 0f, 2f);

        Rot(scene, bones, "leftShoulder", 0f, -4f, 18f);
        Rot(scene, bones, "leftUpperArm", -4f, -10f, 54f);
        Rot(scene, bones, "leftLowerArm", 0f, -16f, 24f);
        Rot(scene, bones, "leftHand", 0f, -6f, 10f);

        Rot(scene, bones, "rightShoulder", 0f, 4f, -18f);
        Rot(scene, bones, "rightUpperArm", -4f, 10f, -54f);
        Rot(scene, bones, "rightLowerArm", 0f, 16f, -24f);
        Rot(scene, bones, "rightHand", 0f, 6f, -10f);

        CurlHand(scene, bones, left: true, 12f, 18f, 24f, 30f, 14f);
        CurlHand(scene, bones, left: false, 12f, 18f, 24f, 30f, 14f);

        Rot(scene, bones, "leftUpperLeg", 0f, 4f, 3f);
        Rot(scene, bones, "leftLowerLeg", 3f, 0f, 0f);
        Rot(scene, bones, "leftFoot", -3f, 0f, -3f);

        Rot(scene, bones, "rightUpperLeg", 0f, -4f, -3f);
        Rot(scene, bones, "rightLowerLeg", 3f, 0f, 0f);
        Rot(scene, bones, "rightFoot", -3f, 0f, 3f);

        CurveTail(scene, bones, [(-10f, 8f), (-4f, 12f), (6f, 8f), (10f, -8f), (8f, -10f), (6f, -6f)]);
    }

    // Dynamic 3/4 action stance.
    public static void Hero(Scene scene, Rig rig)
    {
        var bones = ResetBody(scene, rig);

        Move(scene, bones, "hips", 0f, -0.06f, 0f);
        Rot(scene, bones, "hips", 6f, -22f, 4f);

        // Front braced left leg
        Rot(scene, bones, "leftUpperLeg", -28f, 14f, 8f);
        Rot(scene, bones, "leftLowerLeg", 32f, 0f, 0f);
        Rot(scene, bones, "leftFoot", -6f, -4f, -4f);

        // Back driving right leg
        Rot(scene, bones, "rightUpperLeg", 20f, -10f, -12f);
        Rot(scene, bones, "rightLowerLeg", 14f, 0f, 0f);
        Rot(scene, bones, "rightFoot", -12f, 4f, 6f);

        // Counter-rotated action torso facing front
        Rot(scene, bones, "spine", 4f, 12f, -2f);
        Rot(scene, bones, "chest", 2f, 14f, -3f);
        Rot(scene, bones, "upperChest", 0f, 8f, -1f);
        Rot(scene, bones, "neck", 2f, -6f, 2f);
        Rot(scene, bones, "head", 5f, -8f, 3f);

        // Forward guard left arm
        Rot(scene, bones, "leftShoulder", 0f, -8f, -4f);
        Rot(scene, bones, "leftUpperArm", 8f, -38f, -32f);
        Rot(scene, bones, "leftLowerArm", 0f, -58f, 18f);
        Rot(scene, bones, "leftHand", 0f, -6f, 8f);
        CurlHand(scene, bones, left: true, 44f, 48f, 52f, 54f, 32f);

        // Swept-back right arm
        Rot(scene, bones, "rightShoulder", 0f, 10f, 6f);
        Rot(scene, bones, "rightUpperArm", 14f, -18f, 46f);
        Rot(scene, bones, "rightLowerArm", 0f, 32f, -12f);
        Rot(scene, bones, "rightHand", -4f, 8f, -10f);
        CurlHand(scene, bones, left: false, 20f, 28f, 36f, 42f, 18f);

        CurveTail(scene, bones, [(4f, -18f), (10f, -22f), (12f, -14f), (8f, 10f), (6f, 16f), (4f, 12f)]);
    }

    // Natural relaxed standing pose.
    public static void Idle(Scene scene, Rig rig)
    {
        var bones = ResetBody(scene, rig);

        Move(scene, bones, "hips", 0.012f, -0.006f, 0f);
        Rot(scene, bones, "hips", 0f, -3f, 2.5f);

        Rot(scene, bones, "spine", -1f, 2f, -2f);
        Rot(scene, bones, "chest", 1f, 2f, -1.5f);
        Rot(scene, bones, "neck", 1f, -1f, 1.5f);
        Rot(scene, bones, "head", 2f, -2f, 2.5f);

        Rot(scene, bones, "leftShoulder", 0f, 0f, -6f);
        Rot(scene, bones, "leftUpperArm", 3f, -5f, -64f);
        Rot(scene, bones, "leftLowerArm", 0f, -14f, -4f);
        Rot(scene, bones, "leftHand", 0f, -4f, 8f);

        Rot(scene, bones, "rightShoulder", 0f, 0f, 5f);
        Rot(scene, bones, "rightUpperArm", 2f, 8f, 60f);
        Rot(scene, bones, "rightLowerArm", 0f, 18f, 4f);
        Rot(scene, bones, "rightHand", 0f, 4f, -8f);

        CurlHand(scene, bones, left: true, 16f, 22f, 28f, 34f, 14f);
        CurlHand(scene, bones, left: false, 16f, 22f, 28f, 34f, 14f);

        Rot(scene, bones, "leftUpperLeg", -2f, 3f, 2f);
        Rot(scene, bones, "leftLowerLeg", 3f, 0f, 0f);
        Rot(scene, bones, "leftFoot", -1f, 0f, -2f);

        Rot(scene, bones, "rightUpperLeg", -5f, -4f, -4f);
        Rot(scene, bones, "rightLowerLeg", 7f, 0f, 0f);
        Rot(scene, bones, "rightFoot", -2f, 0f, 3f);

        CurveTail(scene, bones, [(-10f, 10f), (-6f, 14f), (4f, 10f), (10f, -8f), (8f, -12f), (4f, -8f)]);
    }

    // 72-frame showcase animation cycling graceful torso turn, arm gesture, head tilt,
    // and facial blink/smile specifically designed to excite spring physics on hair, ears, and tail.
    public static void ShowcaseAnim(Scene scene, Rig rig)
    {
        scene.Keys.Clear();
        scene.End = 72;
        scene.Clip = "Showcase";

        var bones = BoneSet(rig);
        bool hasBlink = rig.Expressions.Contains("EYE_Close");
        bool hasJoy = rig.Expressions.Contains("ALL_Joy");

        // Keyframes designed for smooth, energetic turns and gestures that excite secondary physics.
        int[] frames = [0, 12, 16, 18, 21, 24, 36, 48, 54, 56, 59, 60, 72];
        foreach (int f in frames)
        {
            float t = (float)f / 72f;
            float phase = t * MathF.Tau;
            float sway = MathF.Sin(phase);
            float sway2 = MathF.Sin(phase * 2f);

            ResetBody(scene, rig);

            // Smooth hip sway & subtle bounce
            Move(scene, bones, "hips", 0.025f * sway, -0.014f + 0.008f * MathF.Cos(phase * 2f), 0f);
            Rot(scene, bones, "hips", 1.5f, -16f * sway, 4.5f * sway);

            // Graceful torso turn & counter-sway
            Rot(scene, bones, "spine", -2f + 2f * sway2, 12f * sway, -3f * sway);
            Rot(scene, bones, "chest", 1.5f, 14f * sway, -2.5f * sway);
            Rot(scene, bones, "upperChest", 1f, 8f * sway, -1.5f * sway);

            // Expressive head tilt & turn (drives hair + ear spring physics!)
            Rot(scene, bones, "neck", 2f - 2f * sway2, -6f * sway, 4f * sway);
            Rot(scene, bones, "head", 3f - 3f * sway2, -12f * sway, 8f * sway);

            // Balanced legs supporting the weight shift
            Rot(scene, bones, "leftUpperLeg", -4f + 5f * sway, 4f, 2f - 3f * sway);
            Rot(scene, bones, "leftLowerLeg", 5f - 3f * sway, 0f, 0f);
            Rot(scene, bones, "leftFoot", -2f, 0f, -2f);

            Rot(scene, bones, "rightUpperLeg", -4f - 5f * sway, -4f, -2f - 3f * sway);
            Rot(scene, bones, "rightLowerLeg", 5f + 3f * sway, 0f, 0f);
            Rot(scene, bones, "rightFoot", -2f, 0f, 2f);

            // Left arm: graceful gentle sweep
            Rot(scene, bones, "leftShoulder", 0f, 2f * sway, -5f);
            Rot(scene, bones, "leftUpperArm", 4f - 6f * sway, -8f - 10f * sway, -46f + 10f * sway);
            Rot(scene, bones, "leftLowerArm", 0f, -18f - 14f * MathF.Max(0f, sway), -6f);
            Rot(scene, bones, "leftHand", -2f, -6f, 10f);
            CurlHand(scene, bones, left: true, 14f, 20f, 26f, 32f, 14f);

            // Right arm: expressive raised gesture peaking around frame 24-36
            float gesture = MathF.Sin(Math.Clamp((f - 8f) / 40f, 0f, 1f) * MathF.PI);
            Rot(scene, bones, "rightShoulder", 0f, -4f * gesture, 5f - 6f * gesture);
            Rot(scene, bones, "rightUpperArm", -4f - 8f * gesture, 6f + 22f * gesture, 48f - 28f * gesture);
            Rot(scene, bones, "rightLowerArm", -6f * gesture, 14f + 52f * gesture, -28f * gesture);
            Rot(scene, bones, "rightHand", -8f * gesture, 10f * gesture, -10f - 10f * gesture);
            CurlHand(scene, bones, left: false, 12f, 18f, 28f + 8f * gesture, 34f + 8f * gesture, 16f);

            // Facial blink & smile
            if (hasBlink)
            {
                float blink = f is 18 or 56 ? 1f : 0f;
                scene.Values["f/EYE_Close"] = blink;
            }
            if (hasJoy)
            {
                float smile = 0.25f + 0.55f * gesture;
                scene.Values["f/ALL_Joy"] = smile;
            }

            scene.Key(f);
        }

        scene.Seek(0);
        rig.Update(scene);
    }

    static HashSet<string> BoneSet(Rig rig) =>
        rig.Base.Select(b => b.Name).Concat(rig.Bones.Select(b => b.Name)).ToHashSet();

    static HashSet<string> ResetBody(Scene scene, Rig rig)
    {
        var bones = BoneSet(rig);
        foreach (string b in bones)
        {
            foreach (char axis in "xyz")
            {
                scene.Values.Remove("r/" + b + "/" + axis);
                scene.Values.Remove("t/" + b + "/" + axis);
            }
        }
        return bones;
    }

    static void Rot(Scene scene, HashSet<string> bones, string bone, float x, float y, float z)
    {
        if (!bones.Contains(bone)) return;
        scene.Values["r/" + bone + "/x"] = x;
        scene.Values["r/" + bone + "/y"] = y;
        scene.Values["r/" + bone + "/z"] = z;
    }

    static void Move(Scene scene, HashSet<string> bones, string bone, float x, float y, float z)
    {
        if (!bones.Contains(bone)) return;
        scene.Values["t/" + bone + "/x"] = x;
        scene.Values["t/" + bone + "/y"] = y;
        scene.Values["t/" + bone + "/z"] = z;
    }

    static void CurlHand(
        Scene scene, HashSet<string> bones, bool left,
        float index, float middle, float ring, float little, float thumb)
    {
        string side = left ? "left" : "right";
        float sign = left ? -1f : 1f;

        void Finger(string name, float curl)
        {
            Rot(scene, bones, side + name + "Proximal", 0f, 0f, sign * curl);
            Rot(scene, bones, side + name + "Intermediate", 0f, 0f, sign * curl * 1.15f);
            Rot(scene, bones, side + name + "Distal", 0f, 0f, sign * curl * 0.75f);
        }

        Finger("Index", index);
        Finger("Middle", middle);
        Finger("Ring", ring);
        Finger("Little", little);

        Rot(scene, bones, side + "ThumbProximal", 0f, sign * thumb * 0.7f, sign * thumb * 0.45f);
        Rot(scene, bones, side + "ThumbIntermediate", 0f, sign * thumb * 0.4f, sign * thumb * 0.55f);
        Rot(scene, bones, side + "ThumbDistal", 0f, 0f, sign * thumb * 0.5f);
    }

    static void CurveTail(Scene scene, HashSet<string> bones, (float x, float y)[] segments)
    {
        for (int i = 0; i < segments.Length; i++)
        {
            string name = "tail_" + i;
            if (!bones.Contains(name)) continue;
            Rot(scene, bones, name, segments[i].x, segments[i].y, 0f);
        }
    }
}
