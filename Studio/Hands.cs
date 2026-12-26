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
    static readonly float[] Thumb = [45, 35, 0, 0, 40, 0, 0, 45, 0];

    // The new male hands (recipe setting maleHands) have longer thumbs and a wider spread, so they close by turns of their own.
    // Per finger: the three bends, how far it leans in beside its neighbour and turns about its own length, and the middle
    // joint's own small lean and turn. No two fingers bend quite alike, so one cannot look through the closed fist.
    static readonly float[][] ManFinger = [[70.3f, 115.3f, 29.2f, 21.8f, -8.3f, 1.5f, -1.2f], [79.5f, 105, 53.4f, 3.8f, -8.2f, -7, 7.6f], [88.1f, 105.4f, 81.5f, -8.6f, 5.7f, -4.9f, -.9f], [99.3f, 103.2f, 76.7f, -19.2f, 11.9f, -13.9f, 4.4f]];
    // A full curl of this thumb already lays its pad across the closed index and middle fingers.
    static readonly float[] ManThumb = [24.9f, 23.9f, 6.2f, 25, 29.7f, -12.5f, 43.7f, 51.1f, -12.7f];
    static bool Man(Rig rig) => rig.Parts.Any(p => p.Name == "skin_nails");
    // How much broader this palm is for its length than the one the turns above were measured on (0 is the same).
    static float Wider(Rig rig, bool left)
    {
        V At(string joint) => rig.Rest.GetValueOrDefault(Side(left) + joint);
        float length = V.Distance(At("Hand"), At("MiddleProximal"));
        return length < 1e-4f ? 0 : Math.Clamp(MathF.Abs(At("IndexProximal").Z - At("LittleProximal").Z) / length / .815f - 1, -.15f, .15f);
    }
    // The turns (x, y, z per segment) of one finger at a full curl.
    static float[] Closed(Rig rig, bool left, string finger)
    {
        int f = Array.IndexOf(Fingers, finger) - 1;
        if (!Man(rig)) return f < 0 ? Thumb : [0, 0, -Finger[0], 0, 0, -Finger[1], 0, 0, -Finger[2]];
        float wider = Wider(rig, left);
        if (f < 0)
        {
            float[] t = [.. ManThumb];
            t[0] += 3.3f * wider; t[1] += 40.9f * wider; t[2] += 37 * wider;
            for (int i = 3; i < 6; i++) t[i] *= 1 + .67f * wider;
            return t;
        }
        float[] m = ManFinger[f];
        return [m[3] + wider * (42 - 28 * f), m[4], -m[0], m[5], m[6], -m[1], 0, 0, -m[2]];
    }

    public static string Side(bool left) => left ? "left" : "right";
    // The joints of one finger that this skeleton has, knuckle first.
    public static string[] Joints(Rig rig, bool left, string finger) =>
        Segments.Select(s => Side(left) + finger + s).Where(n => rig.Bones.Any(b => b.Name == n)).ToArray();
    public static bool Has(Rig rig, bool left) => Fingers.Any(f => Joints(rig, left, f).Length > 0);

    // Curls one finger: 0 is straight, 1 is fully closed. Replaces any earlier turn of its joints.
    // The thumb's first joint also swings across and under the palm; a grip sets that swing, and a
    // plain curl keeps whatever swing is there, so nudging the thumb does not undo a grip.
    public static void Curl(Scene scene, Rig rig, bool left, string finger, float amount, float? across = null, float? under = null, float? roll = null)
    {
        amount = Math.Clamp(amount, 0, 1);
        int sign = left ? 1 : -1;
        float[] full = Closed(rig, left, finger);
        string first = Side(left) + finger + Segments[0];
        if (finger == "Thumb" && rig.Bones.Any(b => b.Name == first))
        {
            float was = Amount(scene, rig, left, finger);
            under ??= scene.Get($"r/{first}/x") - full[0] * was;
            across ??= sign * scene.Get($"r/{first}/y") - full[1] * was;
            roll ??= sign * scene.Get($"r/{first}/z") - full[2] * was;
        }
        for (int i = 0; i < Segments.Length; i++)
        {
            string joint = Side(left) + finger + Segments[i];
            if (!rig.Bones.Any(b => b.Name == joint)) continue;
            foreach (char axis in "xyz") scene.Values.Remove($"r/{joint}/{axis}");
            // Turns about the up and forward axes change sign on the right hand; turns about the arm's own line do not.
            var (x, y, z) = (full[i * 3] * amount, full[i * 3 + 1] * amount, full[i * 3 + 2] * amount);
            if (finger == "Thumb" && i == 0) { x += under ?? 0; y += across ?? 0; if (Man(rig)) z += roll ?? 0; }
            if (Math.Abs(x) > 1e-4f) scene.Values[$"r/{joint}/x"] = x;
            if (Math.Abs(y) > 1e-4f) scene.Values[$"r/{joint}/y"] = sign * y;
            if (Math.Abs(z) > 1e-4f) scene.Values[$"r/{joint}/z"] = sign * z;
        }
    }
    // How far a finger is curled now, read back from its joints: 0 straight, 1 closed.
    public static float Amount(Scene scene, Rig rig, bool left, string finger)
    {
        int sign = left ? 1 : -1;
        // The thumb is read from a later segment where there is one, because its first also swings across the palm.
        float[] full = Closed(rig, left, finger);
        int[] order = finger == "Thumb" ? [1, 2, 0] : [0, 1, 2];
        foreach (int i in order)
        {
            string joint = Side(left) + finger + Segments[i];
            if (!rig.Bones.Any(b => b.Name == joint)) continue;
            float turn = finger == "Thumb" ? sign * scene.Get($"r/{joint}/y") / full[i * 3 + 1] : sign * scene.Get($"r/{joint}/z") / full[i * 3 + 2];
            return Math.Clamp(turn, 0, 1);
        }
        return 0;
    }
    // Sets the whole hand to a named grip. Returns false if the name is not a grip.
    public static bool Grip(Scene scene, Rig rig, bool left, string grip)
    {
        // Curl per finger, thumb first, then how far the thumb swings across the palm and under it.
        (float[] curl, float across, float under)? shape = grip.ToLowerInvariant() switch
        {
            "open" => ([0, 0, 0, 0, 0], 0, 0),
            "relaxed" => ([.2f, .22f, .28f, .34f, .4f], 0, 6),
            // The thumb drops under the palm and lies across the curled fingers instead of passing through them.
            "fist" => ([.55f, 1, 1, 1, 1], 25, 35),
            // Thumb and index fingertips meet; the other fingers stay loosely curled.
            "pinch" => ([.1f, .5f, .3f, .36f, .42f], 20, 35.5f),
            _ => null
        };
        if (shape == null) return false;
        float roll = 0;
        if (Man(rig)) (shape, roll) = grip.ToLowerInvariant() switch
        {
            "relaxed" => (([.3f, .27f, .3f, .34f, .38f], 6, 2), 0),
            "fist" => (([1, 1, 1, 1, 1], 0, 0), 0),
            // This thumb also rolls over to bring its pad round to the index finger's.
            "pinch" => (([.28f, .453f, .34f, .36f, .4f], 39.2f, 63.6f), 59.6f),
            _ => (shape, 0f)
        };
        var (curl, across, under) = shape.Value;
        for (int i = 0; i < Fingers.Length; i++) Curl(scene, rig, left, Fingers[i], curl[i], across, under, roll);
        return true;
    }

    // A close look at one hand's grip from three sides: from the front and above, from the thumb
    // side, and from underneath (the palm). The hand is shown with the arm straight out to the side
    // whatever the character's pose is, so clothes and the body never hide it; only the fingers'
    // own turns are kept.
    public static int[] Picture(Scene scene, bool left, int w, int h, Rig? shown = null)
    {
        var copy = Scene.Read(scene.Pack());
        copy.Keys.Clear();
        string[] kept = [.. Fingers.SelectMany(f => Segments.Select(s => $"r/{Side(left)}{f}{s}/"))];
        foreach (string key in copy.Values.Keys.Where(k => (k.StartsWith("r/") || k.StartsWith("t/") || k.StartsWith("s/")) && !kept.Any(k.StartsWith)).ToArray())
            copy.Values.Remove(key);
        // A character made from a recipe has a body of its own, which the model's name does not lead to.
        var rig = shown ?? new Rig(copy.Model);
        rig.Update(copy);
        string hand = Side(left) + "Hand";
        if (!rig.World.TryGetValue(hand, out var wrist)) throw new InvalidOperationException($"There is no joint called {hand}, so there is no hand to show.");
        // Aim at the middle of the hand: a little out from the wrist, toward the fingers.
        V center = wrist.Translation + new V(left ? .06f : -.06f, -.02f, .015f);
        const float wide = .21f, tall = .12f;
        var rgb = new int[w * h];
        int part = h / 3;
        (float spin, float tilt)[] sides = [(left ? -.5f : .5f, .45f), (0, 0), (0, -MathF.PI / 2)];
        for (int k = 0; k < 3; k++)
        {
            var canvas = new Painter { Spin = sides[k].spin, Tilt = sides[k].tilt, Grid = false, Zoom = Math.Min(w / wide, part / tall) / Painter.UnitFor(w, part, 1), Center = center };
            canvas.Draw(copy, rig, w, part);
            Array.Copy(canvas.Rgb, 0, rgb, k * part * w, w * part);
        }
        return rgb;
    }
}
