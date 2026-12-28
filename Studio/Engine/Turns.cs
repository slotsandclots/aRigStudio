namespace Studio;

// Turns written as the three angles projects store, for code that changes every frame of a movement.
internal static class Turns
{
    // The same three angles Scene.Rotation reads. The same turn can be written in several ways, so
    // this gives the one closest to "near" and motion between keys never spins the long way round.
    internal static V Angles(Quaternion q, V? near)
    {
        var m = M.CreateFromQuaternion(Quaternion.Normalize(q));
        float pitch = MathF.Asin(Math.Clamp(-m.M32, -1, 1)), yaw = MathF.Atan2(m.M31, m.M33), roll = MathF.Atan2(m.M12, m.M22);
        if (Math.Abs(m.M32) > .99999f)
        {
            // Looking straight up or down only the sum of the other two counts, so keep the roll.
            roll = near is { } b ? b.Z * (MathF.PI / 180) : 0;
            float both = MathF.Atan2(-m.M13, m.M11);
            yaw = both + (m.M32 < 0 ? roll : -roll);
        }
        V first = new V(pitch, yaw, roll) * (180 / MathF.PI);
        if (near is not { } last) return first;
        V Close(V v)
        {
            for (int i = 0; i < 3; i++) v[i] += MathF.Round((last[i] - v[i]) / 360) * 360;
            return v;
        }
        V a = Close(first), c = Close(new(180 - first.X, first.Y + 180, first.Z + 180));
        return V.DistanceSquared(a, last) <= V.DistanceSquared(c, last) ? a : c;
    }
    internal static Quaternion Of(V degrees)
    {
        V a = degrees * (MathF.PI / 180);
        return Quaternion.CreateFromYawPitchRoll(a.Y, a.X, a.Z);
    }
    internal static V Read(Dictionary<string, float> pose, string kind, string id) =>
        new(pose.GetValueOrDefault(kind + id + "/x"), pose.GetValueOrDefault(kind + id + "/y"), pose.GetValueOrDefault(kind + id + "/z"));
    internal static void Write(Dictionary<string, float> pose, string kind, string id, V v)
    {
        for (int i = 0; i < 3; i++) pose[kind + id + "/" + "xyz"[i]] = v[i];
    }
    // The turn inside a joint's matrix, which may also hold the character's build and height sliders.
    internal static Quaternion Of(in M m)
    {
        V x = new(m.M11, m.M12, m.M13), y = new(m.M21, m.M22, m.M23);
        if (!(x.LengthSquared() > 1e-12f && y.LengthSquared() > 1e-12f)) return Quaternion.Identity;
        x = V.Normalize(x); y -= x * V.Dot(x, y);
        if (!(y.LengthSquared() > 1e-12f)) return Quaternion.Identity;
        y = V.Normalize(y);
        V z = V.Cross(x, y);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1)));
    }
}

public sealed partial class Rig
{
    // Works out where every joint and object is, without the slow part of moving the skin.
    internal void Stand(Scene s)
    {
        Bones = [.. Base, .. s.Joints];
        World.Clear();
        foreach (var b in Bones) World.Add(b.Name, s.Local(b.Name, b.Offset) * Parent(b.Parent));
        // An object can be attached to another one, whose place has to be known first.
        foreach (var p in s.Ordered()) World.Add(p.Id, s.Local(p.Id, default) * Parent(p.Parent));
    }
    // The same skeleton with nothing on it, for trying poses without touching the picture on screen.
    internal Rig Skeleton() => new("Empty") { Model = Model, Base = Base, Bones = [.. Bones], Inverse = Inverse, Rest = Rest };
}
