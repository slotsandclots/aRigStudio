namespace Studio;

// Solve each pose, then store only normal translation and rotation channels.
// Both legs must succeed before the caller records undo or changes the scene.
internal static class PlantedPose
{
    static readonly string[] Sides = ["left", "right"];
    internal static bool ScaledLegs(Scene scene) => Sides.Any(s =>
        scene.Scale(s + "UpperLeg") != V.One || scene.Scale(s + "LowerLeg") != V.One);
    internal const string ScaleHint = "Set Thighs to 100% under Character or rebuild the character with curves before planting the feet.";

    internal static bool Available(Rig rig) => rig.Bones.Any(b => b.Name == "hips") &&
        Sides.All(s => rig.Bones.Any(b => b.Name == s + "UpperLeg" && b.Parent == "hips") &&
                       rig.Bones.Any(b => b.Name == s + "LowerLeg" && b.Parent == s + "UpperLeg") &&
                       rig.Bones.Any(b => b.Name == s + "Foot" && b.Parent == s + "LowerLeg"));

    internal static void Lower(Scene scene, Rig rig, float metres, Action? beforeApply = null)
    {
        if (!(metres >= .01f && metres <= .20f)) throw new ArgumentOutOfRangeException(nameof(metres));
        if (!Available(rig)) throw new InvalidOperationException("Fit a humanoid skeleton with two legs and feet first.");
        var bones = rig.Bones.ToDictionary(b => b.Name);
        var values = Solve(scene, bones, rig.World, rig.Parent(bones["hips"].Parent), metres);
        beforeApply?.Invoke();
        scene.Values = values;
    }

    // Position interpolation alone lets the feet drift between two planted keys.
    // Sample from the original clip and commit only when every frame is reachable.
    internal static void Hold(Scene scene, Rig rig, Action? beforeApply = null)
    {
        if (!Available(rig)) throw new InvalidOperationException("Fit a humanoid skeleton first.");
        if (scene.Keys.Count < 2) throw new InvalidOperationException("Record two poses first.");
        if (scene.Pending) throw new InvalidOperationException("Record or discard your current pose first.");
        var bones = rig.Bones.ToDictionary(b => b.Name);
        var tracks = scene.Tracks();
        var sample = new Scene { Values = new(scene.Values), Keys = scene.Keys, Eases = scene.Eases };
        var baked = new SortedDictionary<int, Dictionary<string, float>>();
        int start = scene.Keys.First().Key, end = scene.Keys.Last().Key;
        var world = new Dictionary<string, M>();
        Dictionary<string, M>? fixedFeet = null;
        for (int frame = start; frame <= end; frame++)
        {
            sample.Seek(frame, tracks);
            // Evaluate the skeleton alone. No skinning, garment or hair rebuild per frame.
            foreach (var joint in rig.Bones)
                world[joint.Name] = sample.Local(joint.Name, joint.Offset) *
                    (joint.Parent == "" ? M.Identity : world[joint.Parent]);
            fixedFeet ??= new(world);
            string parent = bones["hips"].Parent;
            try
            {
                var pose = Solve(sample, bones, fixedFeet, parent == "" ? M.Identity : world[parent], 0);
                baked[frame] = pose.Where(kv => Scene.Animated(kv.Key)).ToDictionary();
            }
            catch (InvalidOperationException e)
            {
                throw new InvalidOperationException($"Frame {frame}. {e.Message}", e);
            }
        }
        beforeApply?.Invoke();
        scene.Keys = baked;
        // Curves were sampled above. Preserve step changes until their exact key
        // instead of interpolating them across the final frame of a held pose.
        scene.Eases = null;
        int previous = start;
        foreach (int key in sample.Keys.Keys)
        {
            if (sample.EaseAt(previous) == Easing.Hold)
                for (int i = previous; i < key; i++) scene.SetEase(i, Easing.Hold);
            previous = key;
        }
        scene.Seek(scene.Playhead);
    }

    internal static Dictionary<string, float> Solve(Scene scene, Dictionary<string, Joint> bones,
        Dictionary<string, M> fixedFeet, M parent, float metres, bool followKnee = true)
    {
        var values = new Dictionary<string, float>(scene.Values);
        var pose = new Scene { Values = values };
        var hips = bones["hips"];
        // Solve below the root so the character's height and build sliders can
        // scale the whole skeleton without distorting the triangle calculation.
        if (!M.Invert(parent, out M toRoot)) throw new InvalidOperationException("Check the character scale.");
        V move = scene.Move("hips") + V.TransformNormal(-metres * V.UnitY, toRoot);
        for (int i = 0; i < 3; i++) values["t/hips/" + "xyz"[i]] = move[i];
        M pelvis = pose.Local("hips", hips.Offset);

        foreach (string side in Sides)
        {
            var thigh = bones[side + "UpperLeg"];
            var shin = bones[side + "LowerLeg"];
            var foot = bones[side + "Foot"];
            M fixedFoot = fixedFeet[foot.Name] * toRoot;
            M upper = pose.Local(thigh.Name, thigh.Offset) * pelvis;
            M currentShin = pose.Local(shin.Name, shin.Offset) * upper;
            M currentFoot = pose.Local(foot.Name, foot.Offset) * currentShin;
            if (metres == 0 && SameFoot(currentFoot, fixedFoot, .000002f)) continue;
            V hip = upper.Translation;
            V target = fixedFoot.Translation;
            V line = target - hip;
            float d = line.Length();
            float a = (shin.Offset + scene.Move(shin.Name)).Length();
            float b = (foot.Offset + scene.Move(foot.Name)).Length();
            if (!(a > .001f && b > .001f && d > Math.Abs(a - b) + 1e-5f && d <= a + b + .000001f))
                throw new InvalidOperationException("The feet cannot stay planted here. Try a smaller drop or start from a standing pose.");

            // The knee follows the character's forward direction even after a root turn.
            V axis = line / d;
            V forward = V.TransformNormal(V.UnitZ, pelvis);
            V bend = forward - axis * V.Dot(forward, axis);
            if (metres == 0 && followKnee)
            {
                V old = currentShin.Translation - hip;
                V projected = old - axis * V.Dot(old, axis);
                if (projected.LengthSquared() > .00001f && V.Dot(projected, bend) > 0) bend = projected;
            }
            if (bend.LengthSquared() < .00001f)
                throw new InvalidOperationException("Start from a more upright leg position.");
            float along = (a * a - b * b + d * d) / (2 * d);
            V knee = hip + axis * along + V.Normalize(bend) * MathF.Sqrt(Math.Max(0, a * a - along * along));

            M Aim(Joint joint, Joint child, M origin, V end)
            {
                V local = child.Offset + scene.Move(child.Name);
                V desired = V.TransformNormal(end - (pose.Local(joint.Name, joint.Offset) * origin).Translation, Inverse(origin));
                V from = V.Normalize(V.Transform(local, scene.Rotation(joint.Name)));
                V to = V.Normalize(desired);
                var swing = new Quaternion(V.Cross(from, to), 1 + V.Dot(from, to));
                if (swing.LengthSquared() < 1e-8f)
                    throw new InvalidOperationException("Straighten the leg before lowering the hips.");
                var q = Quaternion.Normalize(swing * scene.Rotation(joint.Name));
                Posing.SetRotation(pose, joint.Name, M.CreateFromQuaternion(q));
                return pose.Local(joint.Name, joint.Offset) * origin;
            }

            upper = Aim(thigh, shin, pelvis, knee);
            M lower = Aim(shin, foot, upper, target);
            Posing.SetRotation(pose, foot.Name, fixedFoot * Inverse(lower));
            M result = pose.Local(foot.Name, foot.Offset) * lower;
            if (!SameFoot(result, fixedFoot, .0001f))
                throw new InvalidOperationException("Cannot hold the feet in this pose. Check the leg scales and rotations.");
        }
        return values;
    }

    static bool SameFoot(M a, M b, float tolerance) =>
        V.Distance(a.Translation, b.Translation) < tolerance &&
        V.Distance(V.TransformNormal(V.UnitX, a), V.TransformNormal(V.UnitX, b)) < tolerance &&
        V.Distance(V.TransformNormal(V.UnitY, a), V.TransformNormal(V.UnitY, b)) < tolerance &&
        V.Distance(V.TransformNormal(V.UnitZ, a), V.TransformNormal(V.UnitZ, b)) < tolerance;

    static M Inverse(M frame)
    {
        if (!M.Decompose(frame, out var scale, out _, out _) || V.DistanceSquared(scale, V.One) > 1e-8f ||
            !M.Invert(frame, out var inverse))
            throw new InvalidOperationException("Reset thigh and lower leg scales to 100% before lowering the hips.");
        return inverse;
    }
}
