namespace Studio;

// The 52 face shapes an iPhone reports (ARKit), built out of the shapes the base face already has.
// VTuber programs call a model that carries them "Perfect Sync". The base face has whole-face and
// whole-mouth shapes, so a one-sided shape is the matching half of one of those, faded across the
// middle so that left and right together make the original again. Shapes the base has nothing for
// (a mouth sliding sideways, puffed cheeks) are small moves of one region of the face.
public static class FaceTracking
{
    // Everything ARKit names, spelled the way VRM clips spell it. EyeLook shapes stay empty,
    // because the eye bones turn instead.
    public static readonly string[] Names =
    [
        "BrowInnerUp", "BrowDownLeft", "BrowDownRight", "BrowOuterUpLeft", "BrowOuterUpRight",
        "EyeLookUpLeft", "EyeLookUpRight", "EyeLookDownLeft", "EyeLookDownRight", "EyeLookInLeft", "EyeLookInRight", "EyeLookOutLeft", "EyeLookOutRight",
        "EyeBlinkLeft", "EyeBlinkRight", "EyeSquintLeft", "EyeSquintRight", "EyeWideLeft", "EyeWideRight",
        "CheekPuff", "CheekSquintLeft", "CheekSquintRight", "NoseSneerLeft", "NoseSneerRight",
        "JawOpen", "JawForward", "JawLeft", "JawRight",
        "MouthFunnel", "MouthPucker", "MouthLeft", "MouthRight", "MouthRollUpper", "MouthRollLower", "MouthShrugUpper", "MouthShrugLower", "MouthClose",
        "MouthSmileLeft", "MouthSmileRight", "MouthFrownLeft", "MouthFrownRight", "MouthDimpleLeft", "MouthDimpleRight",
        "MouthUpperUpLeft", "MouthUpperUpRight", "MouthLowerDownLeft", "MouthLowerDownRight",
        "MouthPressLeft", "MouthPressRight", "MouthStretchLeft", "MouthStretchRight", "TongueOut"
    ];

    static float Fade(float from, float to, float x)
    {
        float t = Math.Clamp((x - from) / (to - from), 0, 1);
        return t * t * (3 - 2 * t);
    }

    // The new shapes for every part of the face, in the order of the returned names.
    // A name with nothing behind it is left out.
    public static (string[] Names, Dictionary<Surface, V[][]> Shapes) Build(Rig rig)
    {
        if (rig.OwnTracking is { } own) return own();
        var faces = rig.Parts.Where(p => p.Morphs.Length == rig.Expressions.Length && p.Morphs.Length > 0).ToList();
        int open = Array.IndexOf(rig.Expressions, "MTH_A");
        if (faces.Count == 0 || open < 0) return ([], []);

        // The mouth is where opening it moves the face; its size sets the reach of every region.
        V centre = V.Zero; float total = 0;
        var skin = faces.Find(p => p.Name == "face_skin") ?? faces[0];
        for (int i = 0; i < skin.Vertices.Length; i++)
        {
            float w = skin.Morphs[open][i].LengthSquared();
            centre += skin.Vertices[i] * w; total += w;
        }
        if (total <= 0) return ([], []);
        centre /= total;
        float middle = skin.Vertices.Average(v => v.X);
        centre.X = middle;
        // The face is about 4.6 mouth units tall, whatever size the head was made.
        float unit = (skin.Vertices.Max(v => v.Y) - skin.Vertices.Min(v => v.Y)) / 4.6f * .5f;

        // Left is the character's own left, +X. Zero means both sides.
        float Half(V v, int side) => side == 0 ? 1 : Fade(-unit * .35f, unit * .35f, (v.X - middle) * side);
        float Near(V v, V at, float rx, float ry)
        {
            float x = (v.X - at.X) / rx, y = (v.Y - at.Y) / ry;
            float d = MathF.Sqrt(x * x + y * y);
            return v.Z < at.Z - unit * 2.2f ? 0 : 1 - Fade(.35f, 1, d);
        }
        float Upper(V v) => Fade(-unit * .05f, unit * .12f, v.Y - centre.Y);

        var shapes = new List<(string Name, Func<Surface, int, V> Move)>();
        void Add(string name, Func<Surface, int, V> move) => shapes.Add((name, move));
        Func<Surface, int, V> Part(string from, float amount, int side = 0, Func<V, float>? mask = null)
        {
            int m = Array.IndexOf(rig.Expressions, from);
            if (m < 0) return (_, _) => V.Zero;
            return (p, i) => p.Morphs[m][i] * (amount * Half(p.Vertices[i], side) * (mask?.Invoke(p.Vertices[i]) ?? 1));
        }
        Func<Surface, int, V> Shift(V by, Func<V, float> mask) => (p, i) => by * mask(p.Vertices[i]);

        V Cheek(int side) => centre + new V(side * unit * 1.35f, unit * .55f, 0);
        float Mouth(V v) => Near(v, centre, unit * 1.7f, unit * 1.0f);
        float Jaw(V v) => Near(v, centre - new V(0, unit * .75f, 0), unit * 2.4f, unit * 1.35f) * (1 - Upper(v) * .8f);

        Add("BrowInnerUp", Part("BRW_Sorrow", 1));
        Add("CheekPuff", (p, i) =>
        {
            V v = p.Vertices[i];
            return new V(.4f, 0, .8f) * (unit * .48f * Near(v, Cheek(1), unit * 1.5f, unit * 1.5f))
                + new V(-.4f, 0, .8f) * (unit * .48f * Near(v, Cheek(-1), unit * 1.5f, unit * 1.5f));
        });
        Add("JawOpen", Part("MTH_A", 1));
        Add("JawForward", Shift(new(0, 0, unit * .22f), Jaw));
        Add("JawLeft", Shift(new(unit * .3f, 0, 0), Jaw));
        Add("JawRight", Shift(new(-unit * .3f, 0, 0), Jaw));
        Add("MouthFunnel", Part("MTH_O", .75f));
        Add("MouthPucker", Part("MTH_U", 1));
        Add("MouthLeft", Shift(new(unit * .38f, 0, 0), Mouth));
        Add("MouthRight", Shift(new(-unit * .38f, 0, 0), Mouth));
        Add("MouthRollUpper", Shift(new(0, 0, -unit * .08f), v => Near(v, centre, unit * 1.1f, unit * .45f) * Upper(v)));
        Add("MouthRollLower", Shift(new(0, 0, -unit * .08f), v => Near(v, centre, unit * 1.1f, unit * .45f) * (1 - Upper(v))));
        Add("MouthShrugUpper", Part("MTH_Up", .2f, 0, Upper));
        Add("MouthShrugLower", Shift(new(0, unit * .1f, unit * .05f), v => Near(v, centre - new V(0, unit * .35f, 0), unit * 1.1f, unit * .6f)));
        // Sent together with JawOpen: the lips meet again while the chin stays down.
        Add("MouthClose", Part("MTH_A", -1, 0, v => 1 - Fade(unit * .45f, unit * .95f, centre.Y - v.Y)));
        if (faces.Find(p => p.Name == "face_mouth") is { } inside)
        {
            // The mouth parts a little and the front of the tongue slides out over the lower lip.
            var tongue = inside.Indices.Distinct().Where(i => FaceFinish.IsTongue(inside, i)).ToHashSet();
            if (tongue.Count > 0)
            {
                float back = tongue.Min(i => inside.Vertices[i].Z), front = tongue.Max(i => inside.Vertices[i].Z);
                var part = Part("MTH_A", .45f);
                Add("TongueOut", (p, i) =>
                {
                    V move = part(p, i);
                    if (p != inside || !tongue.Contains(i)) return move;
                    float t = (inside.Vertices[i].Z - back) / (front - back);
                    return move + new V(0, -.012f * t * t * t, .024f * t);
                });
            }
        }
        foreach (var (side, end) in new[] { (1, "Left"), (-1, "Right") })
        {
            string s = side > 0 ? "_L" : "_R";
            Add("BrowDown" + end, Part("BRW_Angry", 1, side));
            Add("BrowOuterUp" + end, Part("BRW_Surprised", 1, side));
            Add("EyeBlink" + end, Part("EYE_Close" + s, 1));
            Add("EyeSquint" + end, Part("EYE_Joy" + s, .3f));
            Add("EyeWide" + end, Part("EYE_Surprised", 1, side));
            Add("CheekSquint" + end, Shift(new(0, unit * .07f, unit * .05f), v => Near(v, Cheek(side), unit * .9f, unit * .7f)));
            Add("NoseSneer" + end, Shift(new(0, unit * .08f, 0), v => Near(v, centre + new V(side * unit * .25f, unit * .9f, 0), unit * .5f, unit * .5f)));
            Add("MouthSmile" + end, Part("MTH_Fun", 1, side));
            Add("MouthFrown" + end, Part("MTH_Down", .5f, side));
            Add("MouthDimple" + end, Part("MTH_Fun", .3f, side));
            Add("MouthUpperUp" + end, Part("MTH_I", .7f, side, Upper));
            Add("MouthLowerDown" + end, Part("MTH_A", .4f, side, v => 1 - Upper(v)));
            Add("MouthPress" + end, Part("MTH_Neutral", .3f, side));
            Add("MouthStretch" + end, Part("MTH_E", .35f, side));
        }

        var built = shapes.Where(shape => faces.Any(p => Enumerable.Range(0, p.Vertices.Length).Any(i => shape.Move(p, i).LengthSquared() > 1e-10f))).ToList();
        return ([.. built.Select(b => b.Name)],
            faces.ToDictionary(p => p, p => built.Select(b => Enumerable.Range(0, p.Vertices.Length).Select(i => b.Move(p, i)).ToArray()).ToArray()));
    }
}
