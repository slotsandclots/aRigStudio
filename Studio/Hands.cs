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

    public static string Side(bool left) => left ? "left" : "right";
    // The joints of one finger that this skeleton has, knuckle first.
    public static string[] Joints(Rig rig, bool left, string finger) =>
        Segments.Select(s => Side(left) + finger + s).Where(n => rig.Bones.Any(b => b.Name == n)).ToArray();
    public static bool Has(Rig rig, bool left) => Fingers.Any(f => Joints(rig, left, f).Length > 0);

    // Curls one finger: 0 is straight, 1 is fully closed. Replaces any earlier turn of its joints.
    // The thumb's first joint also swings across and under the palm; a grip sets that swing, and a
    // plain curl keeps whatever swing is there, so nudging the thumb does not undo a grip.
    public static void Curl(Scene scene, Rig rig, bool left, string finger, float amount, float? across = null, float? under = null)
    {
        amount = Math.Clamp(amount, 0, 1);
        int sign = left ? 1 : -1;
        string first = Side(left) + finger + Segments[0];
        if (finger == "Thumb" && rig.Bones.Any(b => b.Name == first))
        {
            float was = Amount(scene, rig, left, finger);
            under ??= scene.Get($"r/{first}/x") - Thumb[0] * was;
            across ??= sign * scene.Get($"r/{first}/y") - Thumb[1] * was;
        }
        for (int i = 0; i < Segments.Length; i++)
        {
            string joint = Side(left) + finger + Segments[i];
            if (!rig.Bones.Any(b => b.Name == joint)) continue;
            foreach (char axis in "xyz") scene.Values.Remove($"r/{joint}/{axis}");
            // Turns about the up and forward axes change sign on the right hand; turns about the arm's own line do not.
            float x = 0, y = 0, z = -Finger[i] * amount;
            if (finger == "Thumb")
            {
                (x, y, z) = (Thumb[i * 3] * amount, Thumb[i * 3 + 1] * amount, Thumb[i * 3 + 2] * amount);
                if (i == 0) { x += under ?? 0; y += across ?? 0; }
            }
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
        int[] order = finger == "Thumb" ? [1, 2, 0] : [0, 1, 2];
        foreach (int i in order)
        {
            string joint = Side(left) + finger + Segments[i];
            if (!rig.Bones.Any(b => b.Name == joint)) continue;
            float turn = finger == "Thumb" ? sign * scene.Get($"r/{joint}/y") / Thumb[i * 3 + 1] : -sign * scene.Get($"r/{joint}/z") / Finger[i];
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
        var (curl, across, under) = shape.Value;
        for (int i = 0; i < Fingers.Length; i++) Curl(scene, rig, left, Fingers[i], curl[i], across, under);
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
