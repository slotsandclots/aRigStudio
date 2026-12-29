namespace Studio;

// A repeatable fitting pass. Solve against the actual rest skeleton so the same
// clip can be rebuilt after changing proportions. No runtime IK is required.
internal static class MotionCheck
{
    internal static void Create(Scene scene, Rig rig, Action beforeApply)
    {
        if (scene.Design == null || !PlantedPose.Available(rig))
            throw new InvalidOperationException("Start with a recipe character before checking motion.");
        if (scene.Pending) throw new InvalidOperationException("Record or discard your current pose first.");
        if (PlantedPose.ScaledLegs(scene)) throw new InvalidOperationException(PlantedPose.ScaleHint);

        var skeleton = rig.Skeleton();
        var bones = skeleton.Bones.ToDictionary(b => b.Name);
        // Leave props and extra joints in place, but isolate the check from the previous take.
        var generated = rig.Base.Select(j => j.Name).ToHashSet();
        bool Keep(string key) => !Scene.Animated(key) ||
            ((key.StartsWith("r/") || key.StartsWith("t/")) && !generated.Contains(key.Split('/')[1]));
        var rest = scene.Values.Where(kv => Keep(kv.Key)).ToDictionary();
        var sample = new Scene { Model = "Empty", Design = scene.Design, Values = rest };
        skeleton.Stand(sample);
        M parent = skeleton.Parent(bones["hips"].Parent);
        float length = bones["leftLowerLeg"].Offset.Length();
        string name = scene.FreeClipName("Motion check");
        var keys = new SortedDictionary<int, Dictionary<string, float>>();
        Dictionary<string, float>? previous = null;
        const int end = 216;
        for (int frame = 0; frame <= end; frame++)
        {
            float Ramp(int start, int stop)
            {
                float t = Math.Clamp((float)(frame - start) / (stop - start), 0, 1);
                return t * t * (3 - 2 * t);
            }
            float Pulse(int start, int peak, int stop) => Ramp(start, peak) - Ramp(peak, stop);
            float walk = Ramp(0, 8) - Ramp(32, 40), run = Ramp(40, 48) - Ramp(80, 88);
            float phase = MathF.Tau * (frame < 40 ? frame / 24f : (frame - 40) / 16f);
            float stride = MathF.Cos(phase), swing = MathF.Sin(phase);
            float squat = Pulse(88, 104, 120), sit = Pulse(120, 140, 160);
            float reach = Pulse(160, 176, 192), roll = Pulse(192, 198, 204) - Pulse(204, 210, end);
            float lift = Ramp(190, 198) - Ramp(210, end);
            float drop = (.09f * walk + .18f * run) * (.78f + .22f * stride * stride)
                + .72f * squat + .98f * sit;
            float lean = 5 * walk + 13 * run + 23 * squat + 8 * sit - 5 * reach;
            float turn = (9 * walk + 16 * run) * stride + 20 * roll;
            sample.Values = new(rest);
            void Rotate(string id, V v) => Turns.Write(sample.Values, "r/", id, v);
            Turns.Write(sample.Values, "t/", "hips", length * new V(0, -drop, -.34f * squat - .95f * sit));
            Rotate("spine", new(lean * .6f, turn * .4f, 0));
            Rotate("chest", new(lean * .4f, turn * .6f, 0));
            Rotate("head", new(-lean * .7f, -turn * .8f, 0));
            var feet = new Dictionary<string, M>();
            foreach (string side in new[] { "left", "right" })
            {
                int sign = side == "left" ? 1 : -1;
                float high = Math.Max(0, -sign * swing);
                M foot = skeleton.World[side + "Foot"];
                foot.Translation += V.TransformNormal(length * new V(0, high * high * (.29f * walk + .63f * run),
                    sign * stride * (.38f * walk + .56f * run)), parent);
                feet[side + "Foot"] = foot;

                string arm = side + "UpperArm";
                sample.RaiseArm(sign > 0, -70 + 153 * reach + 62 * lift, arm, side + "Shoulder");
                sample.Values["r/" + arm + "/x"] = (21 * walk + 28 * run) * sign * stride
                    + 15 * run - 87 * squat - 29 * sit;
                Rotate(side + "LowerArm", new(0, -sign * (12 + 14 * walk + 67 * run + 28 * sit + 36 * lift), 0));
                Rotate(side + "Hand", new(sign * 80 * roll, 0, 0));
            }
            // A straight rest leg has no reliable bend plane. Pin the knee pole forward
            // to avoid a sideways pop when the moving foot passes under the hip.
            var solved = PlantedPose.Solve(sample, bones, feet, parent, 0, followKnee: false);
            // Keep the Euler representation continuous through deep knee bends.
            foreach (string side in new[] { "left", "right" })
                foreach (string limb in new[] { "UpperLeg", "LowerLeg", "Foot" })
                {
                    string id = side + limb;
                    V near = previous == null ? V.Zero : Turns.Read(previous, "r/", id);
                    V angles = Turns.Read(solved, "r/", id);
                    if (V.DistanceSquared(angles, near) > 90 * 90)
                        Turns.Write(solved, "r/", id, Turns.Angles(Turns.Of(angles), near));
                }
            previous = keys[frame] = solved.Where(kv => Scene.Animated(kv.Key)).ToDictionary();
        }
        beforeApply();
        scene.NewClip(name);
        scene.Values = rest;
        scene.Keys = keys;
        scene.End = end;
        scene.PhysicsOwned = null;
        scene.Seek(0);
        rig.Update(scene);
    }
}
