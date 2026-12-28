using System.Runtime.CompilerServices;

namespace Studio;

// Unit dual quaternion representing a rigid 3D transformation (rotation + translation).
// Stored in Hamilton convention matching System.Numerics.Quaternion (V.Transform(v, Real) + Translation).
public readonly struct DualQuaternion
{
    public readonly Quaternion Real;
    public readonly Quaternion Dual;

    public static readonly DualQuaternion Identity = new(Quaternion.Identity, default);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public DualQuaternion(Quaternion real, Quaternion dual)
    {
        Real = real;
        Dual = dual;
    }

    // Constructs a unit dual quaternion from a rotation quaternion and translation vector.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static DualQuaternion FromRotationTranslation(Quaternion rotation, V translation)
    {
        var real = rotation.LengthSquared() > 1e-12f ? Quaternion.Normalize(rotation) : Quaternion.Identity;
        var dual = new Quaternion(translation.X * 0.5f, translation.Y * 0.5f, translation.Z * 0.5f, 0f) * real;
        return new(real, dual);
    }

    // Normalizes a linearly blended dual quaternion back onto the unit dual-quaternion manifold.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public DualQuaternion Normalized()
    {
        float lenSq = Real.LengthSquared();
        if (!(lenSq > 1e-12f)) return Identity;
        float invLen = 1f / MathF.Sqrt(lenSq);
        var r = Real * invLen;
        var d = Dual * invLen;
        float dot = Quaternion.Dot(r, d);
        d -= r * dot;
        return new(r, d);
    }

    // Extracts translation t = 2 * (Dual * Conjugate(Real)).xyz from a unit dual quaternion.
    public V Translation
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            var tq = Dual * Quaternion.Conjugate(Real);
            return new(tq.X * 2f, tq.Y * 2f, tq.Z * 2f);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public V TransformPoint(V point) => V.Transform(point, Real) + Translation;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public V TransformNormal(V normal) => V.Transform(normal, Real);
}

// Scale-aware dual-quaternion skinning helpers. Rigid bones convert cleanly to unit dual
// quaternions, while scaled or sheared bones are flagged so vertices touching them fall
// back to exact linear blend skinning without losing scale or introducing shear.
public static class DualQuaternionSkinning
{
    // Converts skinning palette matrices into unit dual quaternions and flags which bones are rigid.
    public static void BuildBoneDualQuaternions(M[] matrices, out DualQuaternion[] dqs, out bool[] rigid)
    {
        int n = matrices.Length;
        dqs = new DualQuaternion[n];
        rigid = new bool[n];
        for (int i = 0; i < n; i++)
        {
            ref readonly var m = ref matrices[i];
            rigid[i] = IsRigid(in m);
            var q = Turns.Of(in m);
            dqs[i] = DualQuaternion.FromRotationTranslation(q, m.Translation);
        }
    }

    // True when the upper-left 3x3 is an orthonormal proper rotation (column and row lengths 1 ± 1e-3,
    // orthogonal axes, positive determinant) and the translation is finite.
    public static bool IsRigid(in M m)
    {
        V r0 = new(m.M11, m.M12, m.M13);
        V r1 = new(m.M21, m.M22, m.M23);
        V r2 = new(m.M31, m.M32, m.M33);

        if (!(MathF.Abs(r0.Length() - 1f) <= 1e-3f &&
              MathF.Abs(r1.Length() - 1f) <= 1e-3f &&
              MathF.Abs(r2.Length() - 1f) <= 1e-3f))
            return false;

        V c0 = new(m.M11, m.M21, m.M31);
        V c1 = new(m.M12, m.M22, m.M32);
        V c2 = new(m.M13, m.M23, m.M33);

        if (!(MathF.Abs(c0.Length() - 1f) <= 1e-3f &&
              MathF.Abs(c1.Length() - 1f) <= 1e-3f &&
              MathF.Abs(c2.Length() - 1f) <= 1e-3f))
            return false;

        if (MathF.Abs(V.Dot(r0, r1)) > 2e-3f ||
            MathF.Abs(V.Dot(r0, r2)) > 2e-3f ||
            MathF.Abs(V.Dot(r1, r2)) > 2e-3f)
            return false;

        float det = V.Dot(V.Cross(r0, r1), r2);
        return det > 0f && float.IsFinite(m.M41) && float.IsFinite(m.M42) && float.IsFinite(m.M43);
    }

    // Blends up to four weighted bone dual quaternions with hemisphere sign alignment against the
    // first active influence, returning false if the blended real part degenerates near zero.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool Blend4(
        DualQuaternion[] dqs,
        int b0, float w0,
        int b1, float w1,
        int b2, float w2,
        int b3, float w3,
        out DualQuaternion blended)
    {
        Quaternion qRef = default;
        bool hasRef = false;
        Quaternion sumR = default, sumD = default;

        if (w0 != 0f)
        {
            ref readonly var dq = ref dqs[b0];
            qRef = dq.Real;
            hasRef = true;
            sumR = dq.Real * w0;
            sumD = dq.Dual * w0;
        }
        if (w1 != 0f)
        {
            ref readonly var dq = ref dqs[b1];
            float sw = w1;
            if (!hasRef) { qRef = dq.Real; hasRef = true; }
            else if (Quaternion.Dot(qRef, dq.Real) < 0f) sw = -w1;
            sumR += dq.Real * sw;
            sumD += dq.Dual * sw;
        }
        if (w2 != 0f)
        {
            ref readonly var dq = ref dqs[b2];
            float sw = w2;
            if (!hasRef) { qRef = dq.Real; hasRef = true; }
            else if (Quaternion.Dot(qRef, dq.Real) < 0f) sw = -w2;
            sumR += dq.Real * sw;
            sumD += dq.Dual * sw;
        }
        if (w3 != 0f)
        {
            ref readonly var dq = ref dqs[b3];
            float sw = w3;
            if (!hasRef) { qRef = dq.Real; hasRef = true; }
            else if (Quaternion.Dot(qRef, dq.Real) < 0f) sw = -w3;
            sumR += dq.Real * sw;
            sumD += dq.Dual * sw;
        }

        if (!hasRef || !(sumR.LengthSquared() > 1e-12f))
        {
            blended = DualQuaternion.Identity;
            return false;
        }

        blended = new DualQuaternion(sumR, sumD).Normalized();
        return true;
    }
}
