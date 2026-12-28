namespace Studio;

// A second rest shape on the shared humanoid topology. Work in torso and
// thigh lengths so the profile follows changes in stature and leg length.
internal static class Hourglass
{
    internal static void Sculpt(Surface skin, V[] joints, Dictionary<string, int> index, float amount)
    {
        V Joint(string name) => joints[index[name]];
        V pelvis = Joint("hips"), spine = Joint("spine"), chest = Joint("chest");
        V neck = Joint("neck"), hip = Joint("leftUpperLeg"), knee = Joint("leftLowerLeg");
        float unit = (neck.Y - pelvis.Y) / .405f;
        if (unit <= 0 || hip.Y <= knee.Y) throw new InvalidDataException("The hourglass base needs an upright humanoid.");
        float waist = (chest.Y + spine.Y) * .5f;
        float apex = float.Lerp(chest.Y, Joint("upperChest").Y, .75f);
        float strength = Math.Clamp(amount, 0, 1);

        static float Ease(float from, float to, float x)
        {
            float t = Math.Clamp((x - from) / (to - from), 0, 1);
            return t * t * (3 - 2 * t);
        }

        for (int i = 0; i < skin.Vertices.Length; i++)
        {
            V p = skin.Vertices[i];
            if (p.Y <= knee.Y || p.Y >= neck.Y) continue;
            float x = Math.Abs(p.X) / unit, z = (p.Z - spine.Z) / unit;
            float y = (p.Y - waist) / unit;
            float down = (hip.Y - p.Y) / (hip.Y - knee.Y);
            float sign = Math.Sign(p.X);

            // Keep the sternum and arm sockets still. Spread the volume
            // laterally and below the apex, preserving a rounded side profile.
            float h = (p.Y - apex) / unit;
            float front = Ease(.024f, .103f, z) * Ease(.18f, .12f, x)
                * Ease(-.125f, -.052f, h) * Ease(.122f, .047f, h);
            float outside = Ease(.005f, .104f, x);
            float fullness = front * Ease(.002f, .048f, x);
            float dx = .052f * front * outside;
            // Limit downward travel near the ribcage so adjacent rows never cross.
            float dy = (.040f * MathF.Tanh(13f * h) - .010f) * fullness;
            float dz = (.040f + .13f * z) * fullness;

            // A short waist with a continuous transition into the pelvis.
            float taper = Ease(-.104f, .010f, y) * Ease(.115f, .035f, y);
            dx -= .165f * x * taper;
            dz -= .13f * z * taper;
            float seat = Ease(.004f, -.13f, y) * Ease(.68f, .02f, down);
            float thigh = Ease(-.08f, .18f, down) * Ease(.94f, .32f, down);
            float outsideLeg = Ease(.008f, .15f, x);
            dx += (.014f * seat + .023f * thigh) * outsideLeg;
            dz += z * (.09f * seat + .22f * thigh)
                - .024f * seat * Ease(-.02f, -.097f, z) * Ease(0, .045f, x);
            skin.Vertices[i] = p + new V(sign * dx, dy, dz) * (strength * unit);
        }
    }
}
