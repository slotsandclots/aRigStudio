namespace Studio;

/// <summary>One ring of the sculpted outline. Every number is a share: 1 leaves that side of the body as it was.</summary>
public sealed class SculptRing
{
    /// <summary>Torso and legs: 0 ankle, 1 knee, 2 top of the legs, 3 hips, 4 waist, 5 chest, 6 neck. Arms: 0 shoulder, 1 elbow, 2 wrist.</summary>
    public float At { get; set; }
    public float Width { get; set; } = 1;
    public float Front { get; set; } = 1;
    public float Back { get; set; } = 1;
}

/// <summary>A silhouette of its own for one character: rings up the body and along the arm, joined by smooth curves.</summary>
public sealed class SculptSpec
{
    public List<SculptRing> Body { get; set; } = [];
    public List<SculptRing> Arm { get; set; } = [];
}

/// <summary>Shapes a body to its sculpted rings. The bones, and so poses and clips, stay the same.</summary>
static class BodySculpt
{
    static float Smooth(float a, float b, float x) { float t = Math.Clamp((x - a) / (b - a), 0f, 1f); return t * t * (3 - 2 * t); }

    /// <summary>A smooth curve through the rings that never swings past them.</summary>
    static V Read(SculptRing[] rings, float at)
    {
        static V Of(SculptRing r) => new(Math.Clamp(r.Width, .6f, 1.5f), Math.Clamp(r.Front, .6f, 1.5f), Math.Clamp(r.Back, .6f, 1.5f));
        if (rings.Length == 0) return V.One;
        if (at <= rings[0].At) return Of(rings[0]);
        if (at >= rings[^1].At) return Of(rings[^1]);
        int k = 0; while (at > rings[k + 1].At) k++;
        V Slope(int i)
        {
            if (i <= 0 || i >= rings.Length - 1) return V.Zero;
            float d0 = rings[i].At - rings[i - 1].At, d1 = rings[i + 1].At - rings[i].At;
            V a = (Of(rings[i]) - Of(rings[i - 1])) / d0, b = (Of(rings[i + 1]) - Of(rings[i])) / d1;
            static float One(float a, float b) => a * b <= 0 ? 0 : 2 * a * b / (a + b);
            return new(One(a.X, b.X), One(a.Y, b.Y), One(a.Z, b.Z));
        }
        float h = rings[k + 1].At - rings[k].At, t = (at - rings[k].At) / h, t2 = t * t, t3 = t2 * t;
        return Of(rings[k]) * (2 * t3 - 3 * t2 + 1) + Slope(k) * h * (t3 - 2 * t2 + t) + Of(rings[k + 1]) * (3 * t2 - 2 * t3) + Slope(k + 1) * h * (t3 - t2);
    }

    public static void Apply(Rig rig, SculptSpec spec)
    {
        if (rig.Parts.Find(p => p.Name == "skin_body") is not { } skin) return;
        var body = spec.Body.OrderBy(r => r.At).DistinctBy(r => r.At).ToArray(); var along = spec.Arm.OrderBy(r => r.At).DistinctBy(r => r.At).ToArray();
        var arms = BodyFinish.ArmShare(rig, skin);
        V ankle = rig.Rest["leftFoot"], knee = rig.Rest["leftLowerLeg"], hip = rig.Rest["leftUpperLeg"], neck = rig.Rest["neck"];
        float[] mark = [ankle.Y, knee.Y, hip.Y - .10f * (hip.Y - knee.Y), rig.Rest["hips"].Y, rig.Rest["spine"].Y + .35f * (rig.Rest["chest"].Y - rig.Rest["spine"].Y), rig.Rest["upperChest"].Y, neck.Y];
        for (int k = 1; k < mark.Length; k++) mark[k] = MathF.Max(mark[k], mark[k - 1] + .01f);
        float At(float y)
        {
            if (y <= mark[0]) return (y - mark[0]) / (mark[1] - mark[0]);
            for (int k = 0; k < 6; k++) if (y < mark[k + 1]) return k + (y - mark[k]) / (mark[k + 1] - mark[k]);
            return 6 + (y - mark[6]) / .1f;
        }
        V Leg(float y) => y > knee.Y ? V.Lerp(knee, hip, Math.Clamp((y - knee.Y) / (hip.Y - knee.Y), 0, 1)) : V.Lerp(ankle, knee, Math.Clamp((y - ankle.Y) / (knee.Y - ankle.Y), 0, 1));
        float spine = rig.Rest["spine"].Z;
        for (int i = 0; i < skin.Vertices.Length; i++)
        {
            V p = skin.Vertices[i];
            // The face and the feet keep their shape.
            float hold = Smooth(neck.Y - .005f, neck.Y - .05f, p.Y) * Smooth(ankle.Y - .02f, ankle.Y + .05f, p.Y) * Math.Clamp(1 - arms[i] * 1.6f, 0, 1);
            if (body.Length > 0 && hold > 0)
            {
                float at = At(p.Y), legs = Smooth(2.35f, 1.75f, at); V leg = Leg(p.Y), k = Read(body, at); float sign = p.X < 0 ? -1 : 1;
                // A leg is scaled around its own middle, the torso around the middle of the body.
                float outside = p.X * k.X, own = sign * leg.X + (p.X - sign * leg.X) * k.X, x = float.Lerp(outside, own, legs);
                if (x * sign < 0) x = 0;
                float mid = float.Lerp(spine, leg.Z, legs), z = mid + (p.Z - mid) * float.Lerp(k.Z, k.Y, Smooth(-.02f, .02f, p.Z - mid));
                p = V.Lerp(p, new(x, p.Y, z), hold);
            }
            if (along.Length > 0 && arms[i] > 0)
            {
                string side = p.X > 0 ? "left" : "right"; V top = rig.Rest[side + "UpperArm"], elbow = rig.Rest[side + "LowerArm"], wrist = rig.Rest[side + "Hand"];
                bool lower = (p.X - elbow.X) * MathF.Sign(top.X) > 0; V a = lower ? elbow : top, b = lower ? wrist : elbow;
                float t = V.Dot(p - a, b - a) / (b - a).LengthSquared(), at = lower ? 1 + t : t, keep = arms[i] * Smooth(-.25f, .10f, at) * Smooth(2, 1.85f, at);
                if (keep > 0)
                {
                    V centre = a + (b - a) * t, d = p - centre, k = Read(along, at);
                    p = centre + V.Lerp(d, new(d.X, d.Y * k.X, d.Z * (d.Z > 0 ? k.Y : k.Z)), keep);
                }
            }
            skin.Vertices[i] = p;
        }
        skin.Original = (V[])skin.Vertices.Clone();
        VrmLoader.RecomputeWeldedSmoothNormals(skin);
    }
}
