namespace Studio;

public static class CharacterBuilder
{
    public static Rig Build(CharacterRecipe recipe, string? vrmPath = null)
    {
        var rig = VrmLoader.LoadBase(recipe.Body, recipe.Face, vrmPath);
        var metrics = BodyMetrics.Measure(rig);

        HairGenerator.Generate(rig, recipe, metrics);
        GarmentGenerator.Generate(rig, recipe, metrics);
        AccessoryGenerator.Generate(rig, recipe, metrics);

        PopulateColliders(rig, metrics);
        rig.Procedural = true;
        rig.InitProceduralShares();
        // Keep the hair, accessories, rig and springs identical on live edits
        // and on reopen. Only the face and its expressions change.
        if (recipe.Face != recipe.Face.NeutralShape()) rig.ShapeDesignFace(recipe.Face);
        return rig;
    }

    public static Rig BuildFromFile(string path, string? vrmPath = null)
    {
        var recipe = CharacterRecipe.Load(path);
        return Build(recipe, vrmPath);
    }

    public static Rig BuildByName(string nameOrPath, string? baseDir = null, string? vrmPath = null)
    {
        string path = CharacterRecipe.FindPath(nameOrPath, baseDir);
        return BuildFromFile(path, vrmPath);
    }

    static void PopulateColliders(Rig rig, BodyMetrics m)
    {
        rig.Colliders.Clear();
        rig.Colliders.Add(new SpringCollider
        {
            Bone = "head",
            Offset = m.SkullCenter - m.Bone("head"),
            Radius = MathF.Max(m.SkullRx, m.SkullRz) * 1.04f
        });
        rig.Colliders.Add(new SpringCollider
        {
            Bone = "upperChest",
            Offset = new V(0, 0.01f, 0.01f),
            Radius = MathF.Max(0.085f, m.ChestRadiusX * 0.92f)
        });
        rig.Colliders.Add(new SpringCollider
        {
            Bone = "chest",
            Offset = new V(0, 0.0f, 0.005f),
            Radius = MathF.Max(0.080f, m.WaistRadiusX * 1.05f)
        });
        rig.Colliders.Add(new SpringCollider
        {
            Bone = "hips",
            Offset = new V(0, -0.02f, -0.005f),
            Radius = MathF.Max(0.095f, m.HipRadiusX * 0.88f)
        });
        float thighR = MathF.Max(0.055f, m.ThighRadius * 1.04f);
        rig.Colliders.Add(new SpringCollider
        {
            Bone = "leftUpperLeg",
            Offset = new V(0, -m.ThighLength * 0.36f, 0),
            Radius = thighR
        });
        rig.Colliders.Add(new SpringCollider
        {
            Bone = "rightUpperLeg",
            Offset = new V(0, -m.ThighLength * 0.36f, 0),
            Radius = thighR
        });
    }
}

public sealed class BodyMetrics
{
    public Dictionary<string, int> BoneIndices { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, V> BoneWorld { get; } = new(StringComparer.Ordinal);

    public V SkullCenter;
    public float SkullRx, SkullRy, SkullRz;
    public float CrownY, BrowY, EyeY, ChinY, ForeheadZ;

    public float Height;
    public float NeckY, NeckRadius;
    public float ShoulderX, UpperChestY, ChestY, WaistY, HipsY, CrotchY;
    public float BustFrontZ, BackSpineZ;
    public float ChestRadiusX, WaistRadiusX, HipRadiusX;
    public float ThighLength, ThighRadius, KneeY, AnkleY;
    public float ArmStartX, ElbowX, WristX, ArmY, ArmRadius;
    public V LeftFootMin, LeftFootMax, RightFootMin, RightFootMax;

    public V Bone(string name) => BoneWorld[name];
    public int BoneIdx(string name) => BoneIndices[name];

    public static BodyMetrics Measure(Rig rig)
    {
        var m = new BodyMetrics();
        for (int i = 0; i < rig.Base.Count; i++)
        {
            var b = rig.Base[i];
            m.BoneIndices[b.Name] = i;
            m.BoneWorld[b.Name] = rig.Rest[b.Name];
        }

        var faceSkin = rig.Parts.Find(p => p.Name == "face_skin");
        var bodySkin = rig.Parts.Find(p => p.Name == "skin_body");
        V headP = m.Bone("head");

        // Measure FULL cranium (front face from face_skin + back/top skull from skin_body) so scalp cap has ZERO bald spots!
        V sMin = new(float.MaxValue), sMax = new(float.MinValue);
        bool hasSkull = false;
        if (faceSkin != null)
            foreach (var v in faceSkin.Vertices) { sMin = V.Min(sMin, v); sMax = V.Max(sMax, v); hasSkull = true; }
        if (bodySkin != null)
            foreach (var v in bodySkin.Vertices)
                if (v.Y > headP.Y + 0.015f) { sMin = V.Min(sMin, v); sMax = V.Max(sMax, v); hasSkull = true; }

        if (hasSkull)
        {
            m.CrownY = sMax.Y;
            m.ChinY = sMin.Y;
            m.ForeheadZ = sMax.Z;
            m.SkullRx = (sMax.X - sMin.X) * 0.50f;
            m.SkullRy = (sMax.Y - sMin.Y) * 0.48f;
            m.SkullRz = (sMax.Z - sMin.Z) * 0.50f;
            m.SkullCenter = new V(0, sMax.Y - m.SkullRy * 0.94f, (sMin.Z + sMax.Z) * 0.50f);
        }
        else
        {
            m.SkullCenter = headP + new V(0, 0.085f, -0.01f);
            m.SkullRx = 0.088f; m.SkullRy = 0.105f; m.SkullRz = 0.105f;
            m.CrownY = headP.Y + 0.19f; m.ChinY = headP.Y - 0.02f; m.ForeheadZ = headP.Z + 0.095f;
        }

        m.EyeY = m.BoneWorld.TryGetValue("leftEye", out var eye) ? eye.Y : headP.Y + 0.06f;
        m.BrowY = m.EyeY + (m.CrownY - m.EyeY) * 0.20f;
        m.Height = m.CrownY;

        m.NeckY = m.Bone("neck").Y;
        m.UpperChestY = m.Bone("upperChest").Y;
        m.ChestY = m.Bone("chest").Y;
        m.WaistY = (m.Bone("spine").Y + m.ChestY) * 0.52f;
        m.HipsY = m.Bone("hips").Y;
        m.KneeY = m.Bone("leftLowerLeg").Y;
        m.AnkleY = m.Bone("leftFoot").Y;
        m.ThighLength = MathF.Max(0.25f, m.Bone("leftUpperLeg").Y - m.KneeY);
        m.ShoulderX = MathF.Abs(m.Bone("leftUpperArm").X);
        m.ArmStartX = m.ShoulderX;
        m.ElbowX = MathF.Abs(m.Bone("leftLowerArm").X);
        m.WristX = MathF.Abs(m.Bone("leftHand").X);
        m.ArmY = m.Bone("leftUpperArm").Y;
        m.BackSpineZ = m.Bone("spine").Z;

        // Measure anatomical radii directly from shaped skin_body
        m.NeckRadius = 0.044f;
        m.ChestRadiusX = 0.115f;
        m.WaistRadiusX = 0.088f;
        m.HipRadiusX = 0.135f;
        m.BustFrontZ = 0.10f;
        m.ThighRadius = 0.065f;
        m.ArmRadius = 0.036f;
        m.CrotchY = m.Bone("leftUpperLeg").Y - 0.06f;

        if (bodySkin != null && bodySkin.Vertices.Length > 0)
        {
            float MaxXBand(float y, float halfH, float maxAbsX = 0.25f)
            {
                float best = 0;
                foreach (var v in bodySkin.Vertices)
                    if (MathF.Abs(v.Y - y) < halfH && MathF.Abs(v.X) < maxAbsX)
                        best = MathF.Max(best, MathF.Abs(v.X));
                return best;
            }
            float MaxZBand(float y, float halfH, float maxAbsX = 0.16f)
            {
                float best = -1f;
                foreach (var v in bodySkin.Vertices)
                    if (MathF.Abs(v.Y - y) < halfH && MathF.Abs(v.X) < maxAbsX)
                        best = MathF.Max(best, v.Z);
                return best;
            }

            // Measure true narrow mid-neck radius (between neck base and jaw, avoiding trapezius flare)
            float neckMidY = float.Lerp(m.NeckY, headP.Y, 0.55f);
            float nr = MaxXBand(neckMidY, 0.012f, 0.065f);
            if (nr > 0.02f) m.NeckRadius = nr;
            float cr = MaxXBand(m.UpperChestY, 0.025f, 0.18f);
            if (cr > 0.06f) m.ChestRadiusX = cr;
            float wr = MaxXBand(m.WaistY, 0.025f, 0.18f);
            if (wr > 0.05f) m.WaistRadiusX = wr;
            float hr = MaxXBand(m.HipsY - 0.04f, 0.035f, 0.22f);
            if (hr > 0.08f) m.HipRadiusX = hr;
            float bz = MaxZBand(m.UpperChestY + 0.01f, 0.045f, 0.14f);
            if (bz > 0.02f) m.BustFrontZ = bz;

            // Measure thigh radius around mid-left thigh
            V lHip = m.Bone("leftUpperLeg"), lKnee = m.Bone("leftLowerLeg");
            float midThighY = (lHip.Y + lKnee.Y) * 0.52f;
            float midThighX = (lHip.X + lKnee.X) * 0.52f;
            float maxTr = 0;
            foreach (var v in bodySkin.Vertices)
                if (v.X > 0.005f && MathF.Abs(v.Y - midThighY) < 0.025f)
                    maxTr = MathF.Max(maxTr, MathF.Sqrt((v.X - midThighX) * (v.X - midThighX) + (v.Z - lHip.Z) * (v.Z - lHip.Z)));
            if (maxTr > 0.03f) m.ThighRadius = maxTr;

            // Measure arm radius around mid-upper arm
            float midArmX = (m.ArmStartX + m.ElbowX) * 0.5f;
            float maxAr = 0;
            foreach (var v in bodySkin.Vertices)
                if (v.X > midArmX - 0.02f && v.X < midArmX + 0.02f && MathF.Abs(v.Y - m.ArmY) < 0.09f)
                    maxAr = MathF.Max(maxAr, MathF.Abs(v.Y - m.ArmY));
            if (maxAr > 0.02f) m.ArmRadius = maxAr;

            // Measure foot bounding boxes
            V lMin = new(float.MaxValue), lMax = new(float.MinValue);
            V rMin = new(float.MaxValue), rMax = new(float.MinValue);
            bool hasL = false, hasR = false;
            float footCutoffY = m.AnkleY + 0.03f;
            foreach (var v in bodySkin.Vertices)
            {
                if (v.Y > footCutoffY) continue;
                if (v.X >= 0) { lMin = V.Min(lMin, v); lMax = V.Max(lMax, v); hasL = true; }
                else { rMin = V.Min(rMin, v); rMax = V.Max(rMax, v); hasR = true; }
            }
            m.LeftFootMin = hasL ? lMin : m.Bone("leftFoot") - new V(0.045f, m.AnkleY, 0.05f);
            m.LeftFootMax = hasL ? lMax : m.Bone("leftToes") + new V(0.045f, 0.06f, 0.06f);
            m.RightFootMin = hasR ? rMin : m.Bone("rightFoot") - new V(0.045f, m.AnkleY, 0.05f);
            m.RightFootMax = hasR ? rMax : m.Bone("rightToes") + new V(0.045f, 0.06f, 0.06f);
        }

        return m;
    }

    public static float BoneWeightSum(Surface s, int vIdx, HashSet<int> bones)
    {
        float sum = 0f;
        int o = vIdx * 4;
        for (int k = 0; k < 4; k++)
            if (bones.Contains(s.Bones[o + k])) sum += s.Weights[o + k];
        return sum;
    }
}

internal sealed class MeshBuilder
{
    public readonly List<V> Vertices = [];
    public readonly List<V> Normals = [];
    public readonly List<Vector2> Uvs = [];
    public readonly List<int> Indices = [];
    public readonly List<ushort> Bones = [];
    public readonly List<float> Weights = [];

    public int AddVertex(V pos, V normal, Vector2 uv, int b0, float w0 = 1f, int b1 = 0, float w1 = 0f, int b2 = 0, float w2 = 0f, int b3 = 0, float w3 = 0f)
    {
        float sum = w0 + w1 + w2 + w3;
        if (sum <= 1e-6f) { w0 = 1f; w1 = w2 = w3 = 0f; sum = 1f; }
        float inv = 1f / sum;
        int idx = Vertices.Count;
        Vertices.Add(pos);
        Normals.Add(normal.LengthSquared() > 1e-10f ? V.Normalize(normal) : V.UnitY);
        Uvs.Add(uv);
        Bones.Add((ushort)b0); Bones.Add((ushort)b1); Bones.Add((ushort)b2); Bones.Add((ushort)b3);
        Weights.Add(w0 * inv); Weights.Add(w1 * inv); Weights.Add(w2 * inv); Weights.Add(w3 * inv);
        return idx;
    }

    public void AddTri(int a, int b, int c)
    {
        if (a == b || b == c || c == a) return;
        Indices.Add(a); Indices.Add(b); Indices.Add(c);
    }

    public void AddQuad(int a, int b, int c, int d)
    {
        AddTri(a, b, c);
        AddTri(a, c, d);
    }

    public void AddSphere(V center, float rx, float ry, float rz, int stacks, int slices, int bone, Vector2 uvCenter = default)
    {
        int baseV = Vertices.Count;
        for (int i = 0; i <= stacks; i++)
        {
            float phi = MathF.PI * i / stacks;
            float sp = MathF.Sin(phi), cp = MathF.Cos(phi);
            for (int j = 0; j <= slices; j++)
            {
                float theta = MathF.Tau * j / slices;
                float ct = MathF.Cos(theta), st = MathF.Sin(theta);
                V dir = new(sp * ct, cp, sp * st);
                V pos = center + new V(dir.X * rx, dir.Y * ry, dir.Z * rz);
                V nrm = V.Normalize(new V(dir.X / MathF.Max(1e-4f, rx), dir.Y / MathF.Max(1e-4f, ry), dir.Z / MathF.Max(1e-4f, rz)));
                Vector2 uv = uvCenter == default ? new Vector2((float)j / slices, (float)i / stacks) : uvCenter;
                AddVertex(pos, nrm, uv, bone);
            }
        }
        int stride = slices + 1;
        for (int i = 0; i < stacks; i++)
            for (int j = 0; j < slices; j++)
            {
                int a = baseV + i * stride + j;
                int b = a + stride;
                int c = b + 1;
                int d = a + 1;
                // Outward CCW when viewed from outside (+Z)
                AddQuad(a, d, c, b);
            }
    }

    public void AddTorus(V center, V axisX, V axisY, float majorR, float minorR, int majorSegs, int minorSegs, int bone)
    {
        V axisZ = V.Normalize(V.Cross(axisX, axisY));
        axisY = V.Normalize(V.Cross(axisZ, axisX));
        axisX = V.Normalize(axisX);
        int baseV = Vertices.Count;
        for (int i = 0; i <= majorSegs; i++)
        {
            float u = (float)i / majorSegs;
            float a = u * MathF.Tau;
            V radial = axisX * MathF.Cos(a) + axisY * MathF.Sin(a);
            V ringCenter = center + radial * majorR;
            for (int j = 0; j <= minorSegs; j++)
            {
                float v = (float)j / minorSegs;
                float b = v * MathF.Tau;
                V nrm = V.Normalize(radial * MathF.Cos(b) + axisZ * MathF.Sin(b));
                AddVertex(ringCenter + nrm * minorR, nrm, new Vector2(u, v), bone);
            }
        }
        int stride = minorSegs + 1;
        for (int i = 0; i < majorSegs; i++)
            for (int j = 0; j < minorSegs; j++)
            {
                int a = baseV + i * stride + j;
                int b = a + stride;
                int c = b + 1;
                int d = a + 1;
                AddQuad(a, b, c, d);
            }
    }

    public void AddCone(V baseCenter, V tip, float baseRadius, int sides, int bone)
    {
        V axis = tip - baseCenter;
        float len = axis.Length();
        if (len < 1e-5f) return;
        V dir = axis / len;
        V up = MathF.Abs(dir.Y) < 0.9f ? V.UnitY : V.UnitX;
        V right = V.Normalize(V.Cross(up, dir));
        V fwd = V.Normalize(V.Cross(dir, right));

        int tipIdx = AddVertex(tip, dir, new Vector2(0.5f, 0f), bone);
        int capCenter = AddVertex(baseCenter, -dir, new Vector2(0.5f, 1f), bone);
        int ringStart = Vertices.Count;
        for (int i = 0; i < sides; i++)
        {
            float a = MathF.Tau * i / sides;
            V radial = right * MathF.Cos(a) + fwd * MathF.Sin(a);
            V pos = baseCenter + radial * baseRadius;
            V nrm = V.Normalize(radial * len + dir * baseRadius);
            AddVertex(pos, nrm, new Vector2((float)i / sides, 1f), bone);
        }
        for (int i = 0; i < sides; i++)
        {
            int next = (i + 1) % sides;
            AddTri(ringStart + i, ringStart + next, tipIdx);
            AddTri(capCenter, ringStart + next, ringStart + i);
        }
    }

    public void AddBox(V center, V halfExtents, V axisX, V axisY, V axisZ, int bone)
    {
        V[] corners =
        [
            center - axisX * halfExtents.X - axisY * halfExtents.Y + axisZ * halfExtents.Z, // 0: ---+
            center + axisX * halfExtents.X - axisY * halfExtents.Y + axisZ * halfExtents.Z, // 1: +--+
            center + axisX * halfExtents.X + axisY * halfExtents.Y + axisZ * halfExtents.Z, // 2: +++
            center - axisX * halfExtents.X + axisY * halfExtents.Y + axisZ * halfExtents.Z, // 3: -++
            center - axisX * halfExtents.X - axisY * halfExtents.Y - axisZ * halfExtents.Z, // 4: ---
            center + axisX * halfExtents.X - axisY * halfExtents.Y - axisZ * halfExtents.Z, // 5: +--
            center + axisX * halfExtents.X + axisY * halfExtents.Y - axisZ * halfExtents.Z, // 6: ++-
            center - axisX * halfExtents.X + axisY * halfExtents.Y - axisZ * halfExtents.Z  // 7: -+-
        ];
        void Face(int a, int b, int c, int d, V n)
        {
            int i0 = AddVertex(corners[a], n, new Vector2(0, 1), bone);
            int i1 = AddVertex(corners[b], n, new Vector2(1, 1), bone);
            int i2 = AddVertex(corners[c], n, new Vector2(1, 0), bone);
            int i3 = AddVertex(corners[d], n, new Vector2(0, 0), bone);
            AddQuad(i0, i1, i2, i3);
        }
        Face(0, 1, 2, 3, axisZ);
        Face(5, 4, 7, 6, -axisZ);
        Face(1, 5, 6, 2, axisX);
        Face(4, 0, 3, 7, -axisX);
        Face(3, 2, 6, 7, axisY);
        Face(4, 5, 1, 0, -axisY);
    }

    public Surface ToSurface(string name, string materialGroup, int color, MaterialStyle style, int[]? pixels = null, int w = 0, int h = 0, string alpha = "OPAQUE", bool twoSided = false, bool recomputeNormals = false)
    {
        var surf = new Surface
        {
            Name = name,
            MaterialGroup = materialGroup,
            Color = color,
            Tint = color,
            Style = style,
            Pixels = pixels,
            W = w,
            H = h,
            Alpha = alpha,
            TwoSided = twoSided,
            Vertices = Vertices.ToArray(),
            Normals = Normals.ToArray(),
            Uv = Uvs.ToArray(),
            Indices = Indices.ToArray(),
            Bones = Bones.ToArray(),
            Weights = Weights.ToArray()
        };
        if (recomputeNormals) VrmLoader.RecomputeSmoothNormals(surf);
        return surf;
    }
}
