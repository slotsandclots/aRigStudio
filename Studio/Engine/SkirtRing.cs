namespace Studio;

// The joints that let a skirt swing: chains hung around the waistband, all under the hips. They only
// take over the share of each point that the hips had, so with no rotation the skirt is where it was.
internal sealed class SkirtRing
{
    internal const int Chains = 12, Levels = 2, Rows = 10;
    internal static string Name(int chain, int level) => $"skirt_{chain:00}_{level}";
    internal static bool Owns(string joint) => joint.StartsWith("skirt_", StringComparison.Ordinal);

    int hips, first, rings, segs;
    float frontHold, backHold;

    // Where each level turns: at the waistband and halfway down the cloth.
    static int TopRow(int level, int rings) => level * rings / Levels;

    internal static SkirtRing Add(Rig rig, int hips, MeshBuilder cloth, int rings, int segs, bool lapCover)
    {
        var ring = new SkirtRing
        {
            hips = hips, first = rig.Base.Count, rings = rings, segs = segs,
            // A point can follow four joints. Near the middle the legs take all but one of them, so
            // the middle chain moves that strip alone and the blend to the next one starts beside it.
            frontHold = lapCover ? MathF.Asin(.35f) : MathF.Asin(1f / 6), backHold = lapCover ? 0 : MathF.Asin(1f / 6)
        };
        V origin = rig.Rest[rig.Base[hips].Name];
        for (int c = 0; c < Chains; c++)
        {
            float at = (float)c / Chains * segs;
            V above = origin;
            string parent = rig.Base[hips].Name;
            for (int level = 0; level < Levels; level++)
            {
                int row = TopRow(level, rings) * (segs + 1), left = (int)at;
                V p = V.Lerp(cloth.Vertices[row + left], cloth.Vertices[row + left + 1], at - left);
                string name = Name(c, level);
                rig.Base.Add(new Joint(name, parent, p - above));
                rig.Rest[name] = above = p;
                parent = name;
            }
        }
        return ring;
    }

    internal void TakeHipsShare(MeshBuilder cloth, int start)
    {
        const float step = MathF.Tau / Chains;
        // The waistband itself stays under the belt, so the first row is left alone.
        for (int r = 1; r <= rings; r++)
        {
            int level = Levels - 1;
            while (r <= TopRow(level, rings)) level--;
            for (int s = 0; s <= segs; s++)
            {
                float angle = s == segs ? 0 : (float)s / segs * MathF.Tau;
                int a = (int)(angle / step), b = (a + 1) % Chains;
                float from = a == 0 ? frontHold : a == Chains / 2 ? backHold : 0;
                float to = step - (b == 0 ? frontHold : b == Chains / 2 ? backHold : 0);
                float blend = Math.Clamp((angle - a * step - from) / (to - from), 0, 1);

                int o = (start + r * (segs + 1) + s) * 4;
                float share = 0;
                var free = new List<int>(4);
                for (int k = o; k < o + 4; k++)
                {
                    if (cloth.Bones[k] == hips) share += cloth.Weights[k];
                    else if (cloth.Weights[k] > 0) continue;
                    (cloth.Bones[k], cloth.Weights[k]) = ((ushort)hips, 0);
                    free.Add(k);
                }
                // Weights that fade out rather than end leave one slot a little early.
                if (free.Count < 2) blend = MathF.Round(blend);
                float second = share * blend;
                if (blend < 1) Give(a, share - second);
                if (blend > 0) Give(b, second);

                void Give(int chain, float weight)
                {
                    cloth.Bones[free[0]] = (ushort)(first + chain * Levels + level);
                    cloth.Weights[free[0]] = weight;
                    free.RemoveAt(0);
                }
            }
        }
    }
}
