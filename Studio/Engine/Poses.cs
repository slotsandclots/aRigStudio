namespace Studio;

// High-craft anime pose presets and showcase animation working across any 55-bone humanoid rig
// (with graceful fallback when optional finger or tail bones are absent).
public static class Poses
{
    public static readonly string[] Presets = ["apose", "contrapposto", "overhead", "hero", "idle", "hands-on-hips", "pinup", "seated", "walk"];

    static string Normalize(string name) =>
        name.Replace("-", "").Replace("_", "").Replace(" ", "").ToLowerInvariant();

    public static bool IsPreset(string name) => Normalize(name) is "apose" or "a" or "contrapposto" or "overhead" or "hero" or "idle" or "handsonhips" or "akimbo" or "pinup" or "seated" or "sit" or "walk";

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
            case "handsonhips":
            case "akimbo":
                HandsOnHips(scene, rig);
                return true;
            case "pinup":
                Pinup(scene, rig);
                return true;
            case "seated":
            case "sit":
                Seated(scene, rig);
                return true;
            case "walk":
                Walk(scene, rig);
                return true;
            default:
                return false;
        }
    }

    // Graceful anime A-pose (~42 deg softened arms, delicate elbow/wrist poise, softly curled fingers, subtle head tilt).
    public static void APose(Scene scene, Rig rig)
    {
        var bones = ResetBody(scene, rig);
        Rot(scene, bones, "spine", -2f, 0f, 0f);
        Rot(scene, bones, "chest", 1.5f, 0f, 0f);
        Rot(scene, bones, "neck", 1.5f, 0f, 1f);
        Rot(scene, bones, "head", 3f, -2f, 2f);

        Rot(scene, bones, "leftShoulder", 0f, 0f, -5f);
        Rot(scene, bones, "leftUpperArm", 2f, -5f, -36f);
        Rot(scene, bones, "leftLowerArm", 0f, -12f, -5f);
        Rot(scene, bones, "leftHand", -2f, -5f, 8f);

        Rot(scene, bones, "rightShoulder", 0f, 0f, 5f);
        Rot(scene, bones, "rightUpperArm", 2f, 5f, 36f);
        Rot(scene, bones, "rightLowerArm", 0f, 12f, 5f);
        Rot(scene, bones, "rightHand", -2f, 5f, -8f);

        CurlHand(scene, bones, left: true, 12f, 20f, 28f, 36f, 14f);
        CurlHand(scene, bones, left: false, 12f, 20f, 28f, 36f, 14f);

        Rot(scene, bones, "leftUpperLeg", 0f, 3.5f, 3f);
        Rot(scene, bones, "leftLowerLeg", 2f, 0f, 0f);
        Rot(scene, bones, "leftFoot", -2f, 0f, -3f);

        Rot(scene, bones, "rightUpperLeg", 0f, -3.5f, -3f);
        Rot(scene, bones, "rightLowerLeg", 2f, 0f, 0f);
        Rot(scene, bones, "rightFoot", -2f, 0f, 3f);

        CurveTail(scene, bones, [(8f, 6f), (-4f, 10f), (4f, 6f), (8f, -4f), (6f, -6f), (4f, -4f)]);
    }

    // ZZZ-style dynamic rogue contrapposto idle: clear hip shift + pelvis tilt, weight-bearing left leg
    // angled cleanly inward, relaxed right knee bent outward with both soles grounded flat, counter-twisted
    // torso, elbows comfortably near waist with poised wrists & curled fingers (clearing skirt cleanly!),
    // confident head tilt, and iconic S-curved spade tail sweeping visibly beside her right leg.
    public static void Contrapposto(Scene scene, Rig rig)
    {
        var bones = ResetBody(scene, rig);

        Move(scene, bones, "hips", 0.036f, -0.018f, 0f);
        Rot(scene, bones, "hips", 2f, -14f, 8f);

        // Weight-bearing left leg angled subtly inward under shifted pelvis
        Rot(scene, bones, "leftUpperLeg", 2f, 10f, -10.5f);
        Rot(scene, bones, "leftLowerLeg", 3f, 0f, 0f);
        Rot(scene, bones, "leftFoot", -5f, 2f, 2.5f);

        // Relaxed free right leg stepped gracefully outward & slightly forward with balanced stance width
        Rot(scene, bones, "rightUpperLeg", -16f, -15f, -20f);
        Rot(scene, bones, "rightLowerLeg", 24f, 0f, 7f);
        Rot(scene, bones, "rightFoot", -8f, -3f, 5f);

        // Counter-balanced torso S-curve & twist
        Rot(scene, bones, "spine", -3f, 7f, -5.5f);
        Rot(scene, bones, "chest", 2f, 9f, -4.5f);
        Rot(scene, bones, "upperChest", 1f, 6f, -2f);

        // Confident slight head tilt toward camera
        Rot(scene, bones, "neck", 2f, -5f, 3.5f);
        Rot(scene, bones, "head", 3.5f, -7f, 5.5f);

        // Left arm: relaxed & poised clearly OUTSIDE the flared skirt hem (zero skirt clipping!)
        Rot(scene, bones, "leftShoulder", 0f, 4f, -5f);
        Rot(scene, bones, "leftUpperArm", 6f, -6f, -52f);
        Rot(scene, bones, "leftLowerArm", 0f, -18f, 8f);
        Rot(scene, bones, "leftHand", -4f, -10f, 16f);
        CurlHand(scene, bones, left: true, 16f, 24f, 34f, 42f, 16f);

        // Right arm: elbow comfortably near waist with poised rogue wrist & expressive fingers (no stiff tray-arm!)
        Rot(scene, bones, "rightShoulder", 0f, -4f, 6f);
        Rot(scene, bones, "rightUpperArm", 6f, 14f, 60f);
        Rot(scene, bones, "rightLowerArm", -6f, 46f, -20f);
        Rot(scene, bones, "rightHand", -14f, 12f, 16f);
        CurlHand(scene, bones, left: false, 10f, 18f, 36f, 44f, 18f);

        // Iconic S-curved spade tail: gently opens the tail's natural S-curve downward/outward to Vesper's right (-X)
        // so the crimson/brass spade frames cleanly beside her right calf in front, 3/4, and back views!
        CurveTail(scene, bones, [(-10f, 8f), (-6f, 6f), (2f, 2f), (8f, -6f), (10f, -8f), (6f, -4f)]);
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

        CurveTail(scene, bones, [(8f, 10f), (-4f, 14f), (6f, 10f), (10f, -8f), (8f, -10f), (6f, -6f)]);
    }

    // Dynamic 3/4 action stance.
    public static void Hero(Scene scene, Rig rig)
    {
        var bones = ResetBody(scene, rig);

        Move(scene, bones, "hips", 0f, -0.06f, 0f);
        Rot(scene, bones, "hips", 6f, -22f, 4f);

        // Front braced left leg
        Rot(scene, bones, "leftUpperLeg", -28f, 14f, 4f);
        Rot(scene, bones, "leftLowerLeg", 32f, 0f, 0f);
        Rot(scene, bones, "leftFoot", -6f, -4f, -4f);

        // Back driving right leg
        Rot(scene, bones, "rightUpperLeg", 20f, -10f, -16f);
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

        CurveTail(scene, bones, [(8f, -18f), (10f, -22f), (12f, -14f), (8f, 10f), (6f, 16f), (4f, 12f)]);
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

        Rot(scene, bones, "leftUpperLeg", -2f, 3f, -4.5f);
        Rot(scene, bones, "leftLowerLeg", 3f, 0f, 0f);
        Rot(scene, bones, "leftFoot", -1f, 0f, 2f);

        Rot(scene, bones, "rightUpperLeg", -5f, -4f, -6.5f);
        Rot(scene, bones, "rightLowerLeg", 7f, 0f, 0f);
        Rot(scene, bones, "rightFoot", -2f, 0f, 4f);

        CurveTail(scene, bones, [(8f, 10f), (-4f, 14f), (4f, 10f), (10f, -8f), (8f, -12f), (4f, -8f)]);
    }

    readonly record struct CurvyClearance(float HipExtra, float BustExtra, float ThighExtra, float HeightScale);

    // Measures hip, bust, and thigh fullness relative to a standard slim anime base so poses flare
    // elbows, wrists, and thighs cleanly outside wide hips, full thighs, and large busts.
    static CurvyClearance MeasureClearance(Rig rig)
    {
        bool canMeasure = rig.Base.Count > 0 &&
            rig.Rest.ContainsKey("head") &&
            rig.Rest.ContainsKey("hips") &&
            rig.Rest.ContainsKey("spine") &&
            rig.Rest.ContainsKey("chest") &&
            rig.Rest.ContainsKey("upperChest") &&
            rig.Rest.ContainsKey("neck") &&
            rig.Rest.ContainsKey("leftUpperArm") &&
            rig.Rest.ContainsKey("leftLowerArm") &&
            rig.Rest.ContainsKey("leftHand") &&
            rig.Rest.ContainsKey("leftUpperLeg") &&
            rig.Rest.ContainsKey("leftLowerLeg") &&
            rig.Rest.ContainsKey("leftFoot");
        if (!canMeasure) return new CurvyClearance(0f, 0f, 0f, 1f);

        var m = BodyMetrics.Measure(rig);
        float hScale = Math.Clamp(m.Height / 1.66f, 0.78f, 1.25f);
        float hipNorm = m.HipRadiusX / hScale;
        float bustNorm = m.BustFrontZ / hScale;

        // Measure true geometric mid-thigh half-width from skin_body (independent of bone Z/pelvis offset).
        float thighHalfW = m.ThighRadius;
        var bodySkin = rig.Parts.Find(p => p.Name == "skin_body");
        if (bodySkin != null && bodySkin.Vertices.Length > 0)
        {
            float midThighY = (m.Bone("leftUpperLeg").Y + m.KneeY) * 0.52f;
            float minX = float.MaxValue, maxX = float.MinValue;
            foreach (var v in bodySkin.Vertices)
            {
                if (v.X > 0.002f && v.X < 0.32f && MathF.Abs(v.Y - midThighY) < 0.03f)
                {
                    if (v.X < minX) minX = v.X;
                    if (v.X > maxX) maxX = v.X;
                }
            }
            if (maxX > minX + 0.02f) thighHalfW = (maxX - minX) * 0.5f;
        }
        float thighNorm = thighHalfW / hScale;
        float pearRatio = MathF.Max(0f, (m.HipRadiusX - m.ShoulderX) / hScale);

        float hipExtra = Math.Clamp((hipNorm - 0.142f) / 0.065f + pearRatio * 3.0f, 0f, 1.6f);
        float bustExtra = Math.Clamp((bustNorm - 0.120f) / 0.065f, 0f, 1.5f);
        float thighExtra = Math.Clamp((thighNorm - 0.072f) / 0.048f + MathF.Max(0f, hipNorm - 0.165f) * 6.0f, 0f, 1.6f);
        return new CurvyClearance(hipExtra, bustExtra, thighExtra, hScale);
    }

    // Confident akimbo / hands-on-hips pose: dynamically flares upper arms & elbows outward as hip width grows
    // so wrists and palms rest neatly on the outer waist/hip crest without clipping into wide hips or skirts.
    public static void HandsOnHips(Scene scene, Rig rig)
    {
        var bones = ResetBody(scene, rig);
        var c = MeasureClearance(rig);

        Move(scene, bones, "hips", 0.024f * c.HeightScale, -0.012f * c.HeightScale, 0f);
        Rot(scene, bones, "hips", 2f, -8f, 5f);

        Rot(scene, bones, "spine", -2.5f, 4f, -3.5f);
        Rot(scene, bones, "chest", 1.5f, 5f, -2.5f);
        Rot(scene, bones, "upperChest", 1f, 3f, -1.5f);
        Rot(scene, bones, "neck", 1.5f, -3f, 2f);
        Rot(scene, bones, "head", 3f, -5f, 4f);

        // Elbows wing cleanly outward; forearms fold inward (-Z / +Z) onto the outer hip crest
        // (wider hips fold slightly less so palms rest on the outer curve without clipping).
        float armDrop = 36f - 4f * c.HipExtra;
        float elbowFold = 96f - 13f * c.HipExtra;
        Rot(scene, bones, "leftShoulder", 0f, 3f, -3f);
        Rot(scene, bones, "leftUpperArm", 4f, 10f, -armDrop);
        Rot(scene, bones, "leftLowerArm", 0f, -20f, -elbowFold);
        Rot(scene, bones, "leftHand", -6f, -10f, 34f);

        Rot(scene, bones, "rightShoulder", 0f, -3f, 3f);
        Rot(scene, bones, "rightUpperArm", 4f, -10f, armDrop);
        Rot(scene, bones, "rightLowerArm", 0f, 20f, elbowFold);
        Rot(scene, bones, "rightHand", -6f, 10f, -34f);

        CurlHand(scene, bones, left: true, 16f, 22f, 28f, 34f, 12f);
        CurlHand(scene, bones, left: false, 16f, 22f, 28f, 34f, 12f);

        // Balanced stance with inner-thigh clearance
        Rot(scene, bones, "leftUpperLeg", 1f, 7f, -4.5f + 2.5f * c.ThighExtra);
        Rot(scene, bones, "leftLowerLeg", 3f, 0f, 0f);
        Rot(scene, bones, "leftFoot", -4f, 2f, 2f);

        Rot(scene, bones, "rightUpperLeg", -11f, -11f, -11f - 3f * c.ThighExtra);
        Rot(scene, bones, "rightLowerLeg", 16f, 0f, 4f);
        Rot(scene, bones, "rightFoot", -6f, -2f, 4f);

        CurveTail(scene, bones, [(-8f, 10f), (-4f, 8f), (4f, 2f), (8f, -6f), (8f, -8f), (5f, -4f)]);
    }

    // Classic anime figure / swimsuit S-curve pinup pose: strong hip pop, lifted left arm framing
    // the head/hair (clearing full busts cleanly), right hand poised on the outer hip, and thigh-safe stance.
    public static void Pinup(Scene scene, Rig rig)
    {
        var bones = ResetBody(scene, rig);
        var c = MeasureClearance(rig);

        Move(scene, bones, "hips", 0.042f * c.HeightScale, -0.020f * c.HeightScale, 0f);
        Rot(scene, bones, "hips", 4f, -18f, 9.5f);

        Rot(scene, bones, "spine", -4f, 10f, -6f);
        Rot(scene, bones, "chest", -2f, 10f, -5f);
        Rot(scene, bones, "upperChest", 0f, 6f, -2.5f);
        Rot(scene, bones, "neck", 2f, -6f, 4f);
        Rot(scene, bones, "head", 4f, -10f, 7f);

        // Left arm gracefully lifted behind/beside head, clearing large bust and shoulders
        Rot(scene, bones, "leftShoulder", 0f, -3f, 14f);
        Rot(scene, bones, "leftUpperArm", -4f, -6f + 4f * c.BustExtra, 40f);
        Rot(scene, bones, "leftLowerArm", 0f, -38f, 70f);
        Rot(scene, bones, "leftHand", -6f, -10f, 18f);
        CurlHand(scene, bones, left: true, 12f, 18f, 26f, 34f, 14f);

        // Right hand poised lightly on the popped right hip crest
        float rightDrop = 36f - 4f * c.HipExtra;
        float rightFold = 92f - 12f * c.HipExtra;
        Rot(scene, bones, "rightShoulder", 0f, -3f, 4f);
        Rot(scene, bones, "rightUpperArm", 4f, -10f, rightDrop);
        Rot(scene, bones, "rightLowerArm", 0f, 20f, rightFold);
        Rot(scene, bones, "rightHand", -6f, 10f, -30f);
        CurlHand(scene, bones, left: false, 14f, 20f, 28f, 36f, 14f);

        // Weight-bearing left leg + playful popped right knee with dynamic thigh clearance
        Rot(scene, bones, "leftUpperLeg", 2f, 10f, -7.5f + 2.5f * c.ThighExtra);
        Rot(scene, bones, "leftLowerLeg", 3f, 0f, 0f);
        Rot(scene, bones, "leftFoot", -5f, 2f, 2f);

        Rot(scene, bones, "rightUpperLeg", -18f, -14f, -15f - 3.5f * c.ThighExtra);
        Rot(scene, bones, "rightLowerLeg", 28f, 0f, 6f);
        Rot(scene, bones, "rightFoot", 8f, -4f, 4f);

        CurveTail(scene, bones, [(-12f, 10f), (-6f, 8f), (4f, 4f), (10f, -8f), (10f, -10f), (6f, -6f)]);
    }

    // Graceful anime seated pose: hips lowered, thighs abducted proportionally to thigh fullness so
    // plush thighs never intersect, and hands braced cleanly outside wide hips and large busts.
    public static void Seated(Scene scene, Rig rig)
    {
        var bones = ResetBody(scene, rig);
        var c = MeasureClearance(rig);

        Move(scene, bones, "hips", 0f, -0.34f * c.HeightScale, 0f);
        Rot(scene, bones, "hips", -8f, -6f, 2f);

        Rot(scene, bones, "spine", 5f, 3f, -1.5f);
        Rot(scene, bones, "chest", 4f, 4f, -1.5f);
        Rot(scene, bones, "upperChest", 2f, 2f, -1f);
        Rot(scene, bones, "neck", 2f, -2f, 1.5f);
        Rot(scene, bones, "head", 4f, -5f, 3.5f);

        // Knees bent ~88 deg with curvy thigh spread so inner thighs stay cleanly separated
        float spread = 4.5f * c.ThighExtra;
        Rot(scene, bones, "leftUpperLeg", -84f, 5f, 4f + spread);
        Rot(scene, bones, "leftLowerLeg", 86f, 0f, -2f);
        Rot(scene, bones, "leftFoot", 12f, 0f, -2f);

        Rot(scene, bones, "rightUpperLeg", -80f, -6f, -5f - spread);
        Rot(scene, bones, "rightLowerLeg", 92f, 0f, 2f);
        Rot(scene, bones, "rightFoot", 18f, 0f, 2f);

        // Lift the five front panels over the thighs at the waist, then bend them
        // back down halfway along the cloth so the hem falls around the knees.
        if (scene.Design?.Outfit.Bottom is { LapCover: false } bottom &&
            string.Equals(bottom.Type, "asymSkirt", StringComparison.OrdinalIgnoreCase))
        {
            void Panel(int chain, V waist, V bend)
            {
                Rot(scene, bones, SkirtRing.Name(chain, 0), waist.X, waist.Y, waist.Z);
                Rot(scene, bones, SkirtRing.Name(chain, 1), bend.X, bend.Y, bend.Z);
            }

            Panel(0, new(-50, 0, 0), new(15, 0, 0));
            Panel(1, new(-55, 0, 20), new(55, -10, -15));
            Panel(2, new(-40, 25, 50), new(40, -15, -45));
            Panel(10, new(-40, -25, -50), new(40, 15, 45));
            Panel(11, new(-55, 0, -20), new(55, 10, 15));
        }

        // Arms braced naturally downward beside the hips/ledge, flaring just enough to clear wide hips
        float hipClear = 5.5f * c.HipExtra;
        float bustClear = 3f * c.BustExtra;
        Rot(scene, bones, "leftShoulder", 0f, 2f, -5f);
        Rot(scene, bones, "leftUpperArm", 12f, 14f, -60f + hipClear);
        Rot(scene, bones, "leftLowerArm", -4f, -26f - bustClear, -8f);
        Rot(scene, bones, "leftHand", -22f, -6f, 18f);

        Rot(scene, bones, "rightShoulder", 0f, -2f, 5f);
        Rot(scene, bones, "rightUpperArm", 10f, -14f, 58f - hipClear);
        Rot(scene, bones, "rightLowerArm", -4f, 30f + bustClear, 10f);
        Rot(scene, bones, "rightHand", -20f, 6f, -18f);

        CurlHand(scene, bones, left: true, 14f, 20f, 26f, 32f, 12f);
        CurlHand(scene, bones, left: false, 14f, 20f, 26f, 32f, 12f);

        CurveTail(scene, bones, [(14f, 16f), (10f, 18f), (6f, 12f), (4f, 6f), (2f, 4f), (2f, 2f)]);
    }

    // Mid-stride anime catwalk / runway walk pose: counter-swinging hips, shoulders, and arms that
    // dynamically abduct past wide hips, full thighs, and large busts with zero limb-to-body clipping.
    public static void Walk(Scene scene, Rig rig)
    {
        var bones = ResetBody(scene, rig);
        var c = MeasureClearance(rig);

        Move(scene, bones, "hips", 0.020f * c.HeightScale, -0.024f * c.HeightScale, 0f);
        Rot(scene, bones, "hips", 2f, -12f, 5.5f);

        Rot(scene, bones, "spine", -2f, 6f, -3f);
        Rot(scene, bones, "chest", 1f, 8f, -3f);
        Rot(scene, bones, "upperChest", 1f, 5f, -1.5f);
        Rot(scene, bones, "neck", 1.5f, -3f, 1.5f);
        Rot(scene, bones, "head", 2.5f, -5f, 2.5f);

        // Leading left leg + push-off right leg with inner-thigh clearance
        float thighClear = 3f * c.ThighExtra;
        Rot(scene, bones, "leftUpperLeg", -26f, 4f, -1.5f + thighClear);
        Rot(scene, bones, "leftLowerLeg", 14f, 0f, 0f);
        Rot(scene, bones, "leftFoot", 8f, 0f, 1f);

        Rot(scene, bones, "rightUpperLeg", 20f, -4f, -1.5f - thighClear);
        Rot(scene, bones, "rightLowerLeg", 24f, 0f, 0f);
        Rot(scene, bones, "rightFoot", 18f, 0f, -1f);

        // Counter-swinging arms with natural hip & bust clearance
        float hipClear = 6f * c.HipExtra;
        float bustClear = 2.5f * c.BustExtra;
        Rot(scene, bones, "leftShoulder", 0f, 5f, -6f);
        Rot(scene, bones, "leftUpperArm", 6f, 18f, -62f + hipClear);
        Rot(scene, bones, "leftLowerArm", 0f, -20f, -4f);
        Rot(scene, bones, "leftHand", -4f, -4f, 8f);

        Rot(scene, bones, "rightShoulder", 0f, -5f, 6f);
        Rot(scene, bones, "rightUpperArm", -4f, 22f, 60f - hipClear - bustClear);
        Rot(scene, bones, "rightLowerArm", 0f, 30f, -6f);
        Rot(scene, bones, "rightHand", -4f, 6f, -8f);

        CurlHand(scene, bones, left: true, 16f, 22f, 28f, 34f, 14f);
        CurlHand(scene, bones, left: false, 16f, 22f, 28f, 34f, 14f);

        CurveTail(scene, bones, [(10f, -10f), (6f, -12f), (4f, -6f), (6f, 8f), (6f, 10f), (4f, 6f)]);
    }

    // 72-frame showcase animation cycling graceful torso turn, arm gesture, head tilt,
    // and facial blink/smile specifically designed to excite spring physics on hair, ears, and tail.
    public static void ShowcaseAnim(Scene scene, Rig rig)
    {
        scene.ClearKeys();
        scene.End = 72;
        scene.Clip = "Showcase";
        scene.TidyClips();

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
            Rot(scene, bones, "leftUpperLeg", -4f + 5f * sway, 4f, 2f - 4.5f * sway);
            Rot(scene, bones, "leftLowerLeg", 5f - 3f * sway, 0f, 0f);
            Rot(scene, bones, "leftFoot", -2f, 0f, -2f);

            Rot(scene, bones, "rightUpperLeg", -4f - 5f * sway, -4f, -2f - 4.5f * sway);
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
        SpringSolver.MarkAuthored(scene, bones);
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
        var touched = new List<string>(segments.Length);
        for (int i = 0; i < segments.Length; i++)
        {
            string name = "tail_" + i;
            if (!bones.Contains(name)) continue;
            Rot(scene, bones, name, segments[i].x, segments[i].y, 0f);
            touched.Add(name);
        }
        if (touched.Count > 0) SpringSolver.MarkAuthored(scene, touched);
    }
}
