namespace Studio;

// A second rest shape on the shared humanoid topology. Work in torso and
// thigh lengths so the profile follows changes in stature and leg length.
internal static class Hourglass
{
    internal static void Sculpt(Surface skin, V[] joints, Dictionary<string, int> index, BodySpec body)
    {
        V Joint(string name) => joints[index[name]];
        V pelvis = Joint("hips"), spine = Joint("spine"), chest = Joint("chest");
        V neck = Joint("neck"), hip = Joint("leftUpperLeg"), knee = Joint("leftLowerLeg");
        float unit = (neck.Y - pelvis.Y) / .405f;
        if (unit <= 0 || hip.Y <= knee.Y) throw new InvalidDataException("The hourglass base needs an upright humanoid.");
        // TorsoLength stretches the skeleton vertically only. Its inverse keeps
        // the lateral falloff outside the chest even on a short, broad frame.
        float widthUnit = unit / Math.Clamp(body.TorsoLength, .78f, 1.20f);
        float waist = (chest.Y + spine.Y) * .5f;
        float apex = float.Lerp(chest.Y, Joint("upperChest").Y, .75f);

        static float Ease(float from, float to, float x)
        {
            float t = Math.Clamp((x - from) / (to - from), 0, 1);
            return t * t * (3 - 2 * t);
        }

        for (int i = 0; i < skin.Vertices.Length; i++)
        {
            V p = skin.Vertices[i];
            if (p.Y <= knee.Y || p.Y >= neck.Y) continue;
            float x = Math.Abs(p.X) / widthUnit, z = (p.Z - spine.Z) / widthUnit;
            float y = (p.Y - waist) / unit;
            float down = (hip.Y - p.Y) / (hip.Y - knee.Y);
            float sign = Math.Sign(p.X);

            // Keep the sternum and arm sockets still. Spread the volume
            // laterally and below the apex, preserving a rounded side profile.
            float h = (p.Y - apex) / unit;
            float front = body.ChestStrength * Ease(.060f, .130f, z) * Ease(.246f, .126f, x)
                * Ease(-.125f, -.052f, h) * Ease(.12f, .027f, h);
            float outside = Ease(.005f, .104f, x);
            float fullness = front * Ease(.002f, .048f, x);
            float dx = .058f * front * outside;
            // Limit downward travel near the ribcage so adjacent rows never cross.
            float dy = (.040f * MathF.Tanh(13f * h) - .010f) * fullness;
            float dz = (.046f + .105f * z + .006f * Ease(.02f, -.056f, h)) * fullness;

            // A short waist with a continuous transition into the pelvis.
            float taper = body.WaistStrength * Ease(-.125f, .005f, y) * Ease(.12f, .022f, y);
            dx -= .165f * x * taper;
            dz -= .13f * z * taper;
            float seat = body.HipStrength * Ease(.004f, -.14f, y) * Ease(.72f, .01f, down);
            float thigh = body.ThighStrength * Ease(-.14f, .21f, down) * Ease(.96f, .31f, down);
            float outsideLeg = Ease(.008f, .15f, x);
            dx += (.017f * seat + .021f * thigh) * outsideLeg;
            dz += z * (.09f * seat + .22f * thigh)
                - .024f * seat * Ease(-.02f, -.097f, z) * Ease(0, .045f, x);
            skin.Vertices[i] = p + new V(sign * dx * widthUnit, dy * unit, dz * widthUnit);
        }
    }
}
