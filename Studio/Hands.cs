namespace Studio;

// Finger curls and grip presets (plan M5) for any skeleton whose hands have finger joints
// named the way Mira's are: leftIndexProximal, leftIndexIntermediate, leftIndexDistal and so on.
public static class Hands
{
    public static readonly string[] Fingers = ["Thumb", "Index", "Middle", "Ring", "Little"];
    public static readonly string[] Segments = ["Proximal", "Intermediate", "Distal"];
    public static readonly string[] Grips = ["open", "relaxed", "fist", "pinch"];
    // How far each segment turns at a full curl, knuckle first.
    static readonly float[] Finger = [80, 95, 60];
    // The thumb folds across the palm instead: each segment turns about its own axis (x, y, z per segment).
    static readonly float[] Thumb = [0, 35, 0, 0, 40, 0, 0, 45, 0];

    public static string Side(bool left) => left ? "left" : "right";
    // The joints of one finger that this skeleton has, knuckle first.
    public static string[] Joints(Rig rig, bool left, string finger) =>
        Segments.Select(s => Side(left) + finger + s).Where(n => rig.Bones.Any(b => b.Name == n)).ToArray();
    public static bool Has(Rig rig, bool left) => Fingers.Any(f => Joints(rig, left, f).Length > 0);

    // Curls one finger: 0 is straight, 1 is fully closed. Replaces any earlier turn of its joints.
    public static void Curl(Scene scene, Rig rig, bool left, string finger, float amount, float across = 0, float under = 0)
    {
        amount = Math.Clamp(amount, 0, 1);
        int sign = left ? 1 : -1;
        foreach (string segment in Segments)
        {
            string joint = Side(left) + finger + segment;
            if (!rig.Bones.Any(b => b.Name == joint)) continue;
            int i = Array.IndexOf(Segments, segment);
            foreach (char axis in "xyz") scene.Values.Remove($"r/{joint}/{axis}");
            if (finger == "Thumb")
            {
                // Mirrored on the right hand: turns about the up and forward axes change sign.
                float x = Thumb[i * 3] * amount, y = Thumb[i * 3 + 1] * amount, z = Thumb[i * 3 + 2] * amount;
                if (i == 0) { y += across; x += under; }
                if (x != 0) scene.Values[$"r/{joint}/x"] = x;
                if (y != 0) scene.Values[$"r/{joint}/y"] = sign * y;
                if (z != 0) scene.Values[$"r/{joint}/z"] = sign * z;
            }
            else
            {
                // With the arm out to the side and the palm down, a finger closes by turning down about the forward axis.
                float z = -Finger[i] * amount;
                if (z != 0) scene.Values[$"r/{joint}/z"] = sign * z;
            }
        }
    }
    // How far a finger is curled now, read back from its joints: 0 straight, 1 closed.
    public static float Amount(Scene scene, Rig rig, bool left, string finger)
    {
        int sign = left ? 1 : -1;
        // The thumb's middle segment is read because its first one also swings across the palm.
        string segment = finger == "Thumb" ? "Intermediate" : "Proximal";
        string joint = Side(left) + finger + segment;
        if (!rig.Bones.Any(b => b.Name == joint)) return 0;
        float turn = finger == "Thumb" ? sign * scene.Get($"r/{joint}/y") / Thumb[4] : -sign * scene.Get($"r/{joint}/z") / Finger[0];
        return Math.Clamp(turn, 0, 1);
    }
    // Sets the whole hand to a named grip. Returns false if the name is not a grip.
    public static bool Grip(Scene scene, Rig rig, bool left, string grip)
    {
        // Curl per finger, thumb first, then how far the thumb swings across the palm and under it.
        (float[] curl, float across, float under)? shape = grip.ToLowerInvariant() switch
        {
            "open" => ([0, 0, 0, 0, 0], 0, 0),
            "relaxed" => ([.2f, .22f, .28f, .34f, .4f], 0, 0),
            "fist" => ([.85f, 1, 1, 1, 1], 25, 0),
            // Thumb and index fingertips meet; the other fingers stay loosely curled.
            "pinch" => ([.1f, .5f, .3f, .36f, .42f], 20, 40),
            _ => null
        };
        if (shape == null) return false;
        var (curl, across, under) = shape.Value;
        for (int i = 0; i < Fingers.Length; i++) Curl(scene, rig, left, Fingers[i], curl[i], i == 0 ? across : 0, i == 0 ? under : 0);
        return true;
    }

    // A close look at one hand from two sides: from the front and above, and from underneath (the palm).
    public static int[] Picture(Scene scene, Rig rig, bool left, int w, int h)
    {
        string hand = Side(left) + "Hand";
        if (!rig.World.TryGetValue(hand, out var wrist)) throw new InvalidOperationException($"There is no joint called {hand}, so there is no hand to show.");
        // Aim at the middle of the hand: halfway from the wrist to the fingertips, or a little past the wrist on a mitten hand.
        var tips = Fingers.SelectMany(f => Joints(rig, left, f)).Select(n => rig.World[n].Translation).ToArray();
        V center = tips.Length > 0 ? (wrist.Translation + tips.Aggregate(V.Zero, (a, b) => a + b) / tips.Length) / 2 : wrist.Translation + new V(left ? .05f : -.05f, 0, 0);
        const float size = .24f;
        var rgb = new int[w * h];
        int half = h / 2;
        (float spin, float tilt)[] sides = [(left ? -.5f : .5f, .45f), (0, -MathF.PI / 2)];
        for (int k = 0; k < 2; k++)
        {
            var canvas = new Painter { Spin = sides[k].spin, Tilt = sides[k].tilt, Grid = false, Zoom = Math.Min(w, half) / size / Painter.UnitFor(w, half, 1), Center = center };
            canvas.Draw(scene, rig, w, half);
            Array.Copy(canvas.Rgb, 0, rgb, k * half * w, w * half);
        }
        return rgb;
    }
}
