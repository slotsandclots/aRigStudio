namespace Studio;

// Visual Weight Paint brush engine, Blender-style blue-to-red heatmap ramp,
// X-mirrored bone weight painting, and character-to-prop weight transfer.
public static class WeightPaint
{
    public static readonly string[] Modes = ["Add", "Subtract", "Set", "Smooth"];

    // Classic Blender weight-paint ramp: 0.0 blue -> 0.25 cyan -> 0.50 green -> 0.75 yellow -> 1.0 red.
    public static int HeatColor(float weight)
    {
        float w = Math.Clamp(weight, 0f, 1f);
        int c0, c1;
        float t;
        if (w < 0.25f) { c0 = 0x1638A8; c1 = 0x1CC8E8; t = w / 0.25f; }
        else if (w < 0.50f) { c0 = 0x1CC8E8; c1 = 0x38DC54; t = (w - 0.25f) / 0.25f; }
        else if (w < 0.75f) { c0 = 0x38DC54; c1 = 0xF8DC28; t = (w - 0.50f) / 0.25f; }
        else { c0 = 0xF8DC28; c1 = 0xF02820; t = (w - 0.75f) / 0.25f; }
        return RecipeColor.Lerp(c0, c1, t);
    }

    public static float VertexWeight(Skin skin, int vertexIdx, string boneName)
    {
        if (vertexIdx < 0 || vertexIdx >= skin.Weights.Count) return 0f;
        int bi = Array.IndexOf(skin.Names, boneName);
        if (bi < 0) return 0f;
        float sum = 0f;
        foreach (var (joint, share) in skin.Weights[vertexIdx].Shares())
            if (joint == bi) sum += share;
        return Math.Clamp(sum, 0f, 1f);
    }

    public static float FaceWeight(Prop p, int faceIdx, string boneName)
    {
        if (p.Skin == null || faceIdx < 0 || faceIdx >= p.Faces.Count) return 0f;
        var f = p.Faces[faceIdx];
        if (f.Length == 0) return 0f;
        float sum = 0f;
        foreach (int v in f) sum += VertexWeight(p.Skin, v, boneName);
        return sum / f.Length;
    }

    public static string MirrorBoneName(string name)
    {
        if (name.StartsWith("left", StringComparison.Ordinal)) return "right" + name[4..];
        if (name.StartsWith("right", StringComparison.Ordinal)) return "left" + name[5..];
        if (name.StartsWith("Left", StringComparison.Ordinal)) return "Right" + name[4..];
        if (name.StartsWith("Right", StringComparison.Ordinal)) return "Left" + name[5..];
        return name;
    }

    // Applies one visual Weight Paint brush dab on a skinned Prop (with optional X-symmetry bone mirroring).
    // Always preserves exact 4-bone normalized Influence sum == 1.0f!
    public static int PaintDab(
        Prop p, string boneName, V centerPos, float radius,
        float strength, float targetWeight = 1f, string mode = "Add", bool mirror = true,
        IReadOnlyList<V>? evalPositions = null)
    {
        if (p.Skin == null || p.Skin.Weights.Count != p.Points.Count || radius <= 1e-6f) return 0;
        var skin = p.Skin;
        int boneIdx = Array.IndexOf(skin.Names, boneName);
        if (boneIdx < 0) return 0;

        string mirrorName = MirrorBoneName(boneName);
        int mirrorBoneIdx = Array.IndexOf(skin.Names, mirrorName);
        if (mirrorBoneIdx < 0) mirrorBoneIdx = boneIdx;

        var pts = evalPositions ?? p.Points;
        var links = mode.Equals("Smooth", StringComparison.OrdinalIgnoreCase) ? p.Neighbors() : null;
        var partners = mirror ? p.Pairs() : null;
        strength = Math.Clamp(strength, 0.01f, 1f);
        targetWeight = Math.Clamp(targetWeight, 0f, 1f);

        // Snapshot weights for Smooth pass so dab is order-independent
        var origWeights = mode.Equals("Smooth", StringComparison.OrdinalIgnoreCase) ? skin.Weights.ToArray() : null;
        void ApplyToVertex(int vi, int targetBone, float alpha)
        {
            if (alpha <= 1e-5f) return;
            var mix = skin.Weights[vi].ToMix();
            float cur = mix.GetValueOrDefault(targetBone, 0f);
            float desired;
            if (mode.Equals("Subtract", StringComparison.OrdinalIgnoreCase))
                desired = MathF.Max(0f, cur - alpha);
            else if (mode.Equals("Set", StringComparison.OrdinalIgnoreCase))
                desired = float.Lerp(cur, targetWeight, alpha);
            else if (mode.Equals("Smooth", StringComparison.OrdinalIgnoreCase) && links != null && links[vi].Count > 0)
            {
                var srcWeights = origWeights ?? skin.Weights.ToArray();
                float avg = 0f;
                foreach (int nb in links[vi])
                {
                    foreach (var (j, s) in srcWeights[nb].Shares())
                        if (j == targetBone) avg += s;
                }
                avg /= links[vi].Count;
                desired = float.Lerp(cur, avg, alpha);
            }
            else // Add
            {
                desired = MathF.Min(targetWeight, cur + alpha * MathF.Max(0.15f, targetWeight - cur + 0.25f));
            }
            desired = Math.Clamp(desired, 0f, 1f);

            // Rebalance remaining bones cleanly so sum == 1.0f (never zeroing out all weights!)
            float remOther = 0f;
            foreach (var (j, w) in mix) if (j != targetBone) remOther += w;

            if (desired >= 0.999f)
            {
                mix.Clear();
                mix[targetBone] = 1f;
            }
            else if (remOther > 1e-5f)
            {
                float scale = (1f - desired) / remOther;
                foreach (int j in mix.Keys.ToArray())
                    if (j != targetBone) mix[j] *= scale;
                if (desired > 1e-4f) mix[targetBone] = desired;
                else mix.Remove(targetBone);
            }
            else if (desired > 1e-4f)
            {
                mix[targetBone] = 1f;
            }
            else
            {
                // Cannot remove the sole 100% joint — keep valid fallback to joint 0 if different
                int fallback = targetBone == 0 && skin.Names.Length > 1 ? 1 : 0;
                mix.Clear();
                mix[fallback] = 1f;
            }

            skin.Weights[vi] = Influence.From(mix);
        }

        var brushed = new List<(int vi, float falloff)>();
        for (int i = 0; i < pts.Count; i++)
        {
            float maskGuard = 1f - p.MaskAt(i);
            if (maskGuard <= 1e-4f) continue;
            float t = V.Distance(pts[i], centerPos) / radius;
            if (t >= 1f) continue;
            float fall = (1f - t * t) * (1f - t * t) * strength * maskGuard;
            brushed.Add((i, fall));
        }

        var touched = new HashSet<int>();
        foreach (var (vi, fall) in brushed)
        {
            if (touched.Contains(vi)) continue;
            ApplyToVertex(vi, boneIdx, fall);
            touched.Add(vi);
            if (partners != null)
            {
                int mv = partners[vi];
                if (mv >= 0 && mv != vi && !touched.Contains(mv))
                {
                    ApplyToVertex(mv, mirrorBoneIdx, fall);
                    touched.Add(mv);
                }
            }
        }
        return touched.Count;
    }

    // Transfers exact 4-bone smooth skinning weights from the active rigged character (`skin_body` or all character parts)
    // onto a custom Prop (e.g. a Shrinkwrapped garment shell!), binding it cleanly to `rig.Bones`!
    public static int TransferFromCharacter(Prop p, Rig rig, M propWorld)
    {
        if (rig.Bones.Count == 0 || rig.Parts.Count == 0 || p.Points.Count == 0)
            throw new InvalidOperationException("Load a rigged character first to transfer weights.");

        var src = rig.Parts.Find(s => s.Name == "skin_body") ?? rig.Parts[0];
        var srcPts = src.World.Length == src.Vertices.Length ? src.World : src.Vertices;
        if (srcPts.Length == 0 || src.Bones.Length < srcPts.Length * 4)
            throw new InvalidOperationException("Character surface has no valid skin weights.");

        var boneNames = rig.Bones.Select(b => b.Name).ToArray();
        var invBind = new M[boneNames.Length];
        for (int i = 0; i < boneNames.Length; i++)
        {
            if (!M.Invert(rig.World[boneNames[i]], out invBind[i]))
                throw new InvalidDataException($"Joint \"{boneNames[i]}\" has zero scale.");
        }

        // Convert prop points to current world space (evaluating existing Skin if already skinned so re-transfer works in any pose!)
        List<V> worldPts;
        if (p.Skin is { } oldSkin && oldSkin.Weights.Count == p.Points.Count)
        {
            worldPts = new List<V>(p.Points.Count);
            var oldMats = new M[oldSkin.Names.Length];
            for (int b = 0; b < oldSkin.Names.Length; b++)
                oldMats[b] = oldSkin.Inverse[b] * rig.World.GetValueOrDefault(oldSkin.Names[b], M.Identity);
            for (int i = 0; i < p.Points.Count; i++)
            {
                V v = p.Points[i], acc = V.Zero;
                float wSum = 0f;
                foreach (var (j, s) in oldSkin.Weights[i].Shares())
                {
                    if (j < 0 || j >= oldMats.Length) continue;
                    acc += V.Transform(v, oldMats[j]) * s;
                    wSum += s;
                }
                worldPts.Add(wSum > 1e-5f ? acc / wSum : v);
            }
        }
        else
        {
            worldPts = p.Points.Select(v => V.Transform(v, propWorld)).ToList();
        }

        var newWeights = new List<Influence>(worldPts.Count);
        var mix = new Dictionary<int, float>(16);

        for (int i = 0; i < worldPts.Count; i++)
        {
            V wp = worldPts[i];
            int b0 = 0, b1 = 0, b2 = 0, b3 = 0;
            float d0 = float.MaxValue, d1 = float.MaxValue, d2 = float.MaxValue, d3 = float.MaxValue;
            for (int j = 0; j < srcPts.Length; j++)
            {
                float d2s = V.DistanceSquared(wp, srcPts[j]);
                if (d2s < d0) { d3 = d2; b3 = b2; d2 = d1; b2 = b1; d1 = d0; b1 = b0; d0 = d2s; b0 = j; }
                else if (d2s < d1) { d3 = d2; b3 = b2; d2 = d1; b2 = b1; d1 = d2s; b1 = j; }
                else if (d2s < d2) { d3 = d2; b3 = b2; d2 = d2s; b2 = j; }
                else if (d2s < d3) { d3 = d2s; b3 = j; }
            }

            mix.Clear();
            void Accum(int srcIdx, float distSq)
            {
                float invW = 1f / (MathF.Sqrt(distSq) + 1e-4f);
                int o = srcIdx * 4;
                for (int k = 0; k < 4; k++)
                {
                    float w = src.Weights[o + k];
                    if (w <= 1e-5f) continue;
                    int bi = src.Bones[o + k];
                    if (bi >= 0 && bi < boneNames.Length)
                        mix[bi] = mix.GetValueOrDefault(bi) + w * invW;
                }
            }
            Accum(b0, d0);
            if (srcPts.Length > 1) Accum(b1, d1);
            if (srcPts.Length > 2) Accum(b2, d2);
            if (srcPts.Length > 3) Accum(b3, d3);
            if (mix.Count == 0) mix[0] = 1f;
            newWeights.Add(Influence.From(mix));
        }

        if (p.Skin == null && p.Portrait != null) p.FaceBasis *= propWorld;
        p.Points = worldPts;
        p.Parent = "";
        p.Skin = new Skin { Names = boneNames, Inverse = invBind, Weights = newWeights };
        return worldPts.Count;
    }
}
