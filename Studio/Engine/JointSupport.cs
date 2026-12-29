namespace Studio;

// Ordinary linear skinning averages two rotations at a hinge. On a 90 degree
// bend an evenly weighted point loses 29% of its radius. Give the shared part
// of the blend to a joint turning halfway, tapering along the limb. The same
// four weights and sampled rotations work in the editor and in a GLB.
internal static class JointSupport
{
    // A helper is a real joint, so changing the fit must respect attachments.
    internal static string[] CheckRefit(Scene scene, Rig current, Rig rebuilt)
    {
        var helpers = rebuilt.Base.Where(j => j.HalfTurnOf != null).Select(j => j.Name).ToHashSet();
        if (scene.Joints.Any(j => helpers.Contains(j.Name)) || scene.Props.Any(p => helpers.Contains(p.Id)))
            throw new InvalidOperationException("Rename the extra joint or object that shares a joint volume name first.");
        var removed = current.Base.Where(j => j.HalfTurnOf != null && !helpers.Contains(j.Name)).Select(j => j.Name).ToArray();
        foreach (string id in removed)
        {
            if (scene.Joints.Any(j => j.Parent == id) || scene.Props.Any(p => p.Parent == id || p.Skin?.Uses(id) == true)
                || scene.Colliders?.Any(c => c.Bone == id) == true || scene.Springs?.Any(c => c.Bones.Contains(id)) == true)
                throw new InvalidOperationException($"Detach objects, joints or physics from {id} before disabling joint volume.");
        }
        return removed;
    }

    internal static void Add(Rig rig, float strength)
    {
        foreach (string side in new[] { "left", "right" })
        {
            Fit(side + "LowerLeg", side + "KneeVolume", knee: true);
            Fit(side + "LowerArm", side + "ElbowVolume", knee: false);
        }

        void Fit(string driver, string name, bool knee)
        {
            int lower = rig.Base.FindIndex(j => j.Name == driver);
            if (lower < 0) return;
            var joint = rig.Base[lower];
            int upper = rig.Base.FindIndex(j => j.Name == joint.Parent);
            float length = joint.Offset.Length();
            if (upper < 0 || length < .001f) return;
            V axis = joint.Offset / length, pivot = rig.Rest[driver];
            int helper = rig.Base.Count;
            rig.Base.Add(new Joint(name, joint.Parent, joint.Offset) { HalfTurnOf = driver });

            foreach (var part in rig.Parts)
            {
                if (part.Name != "skin_body" && part.MaterialGroup != "Outfit") continue;
                for (int i = 0; i < part.Vertices.Length; i++)
                {
                    V delta = part.Vertices[i] - pivot;
                    float distance = Math.Abs(V.Dot(delta, axis)) / length;
                    if (distance >= .18f) continue;
                    int a = -1, b = -1, free = -1;
                    for (int k = 4 * i; k < 4 * i + 4; k++)
                    {
                        if (part.Weights[k] == 0) free = k;
                        else if (part.Bones[k] == upper) a = k;
                        else if (part.Bones[k] == lower) b = k;
                    }
                    // Never evict a fourth authored influence to fit the helper.
                    if (a < 0 || b < 0 || free < 0) continue;
                    float t = Math.Clamp((.18f - distance) / .13f, 0, 1);
                    // Allow the inside of the knee to tuck as the shin folds.
                    float support = knee ? Math.Clamp(.8f + delta.Z / (.13f * length), .25f, 1) : 1;
                    float share = strength * support * t * t * (3 - 2 * t)
                        * Math.Min(part.Weights[a], part.Weights[b]) * .85f;
                    if (share <= 0) continue;
                    part.Weights[a] -= share;
                    part.Weights[b] -= share;
                    part.Bones[free] = (ushort)helper;
                    part.Weights[free] = 2 * share;
                }
            }
        }
    }
}
