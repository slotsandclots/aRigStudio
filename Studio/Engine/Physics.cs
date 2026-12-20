namespace Studio;

// Damped Verlet + angular constraint Spring-Bone / PhysBone solver for dynamic hair, ears,
// tails, and ribbons with sphere-collider push-out and 24fps keyframe baking.
public static class SpringSolver
{
    sealed class BoneState
    {
        public required Joint Joint;
        public required SpringChain Chain;
        public V LocalDir;     // Unit rest direction from this bone toward its child/tip in local space
        public float Length;   // Segment length in metres
        public V CurrTip;      // World-space tip position at current step
        public V PrevTip;      // World-space tip position at previous step
        public V EulerDeg;     // Latest solved local Euler rotation (degrees)
    }

    // Collects all configured chains from both Rig and Scene (preserving order, skipping empty).
    public static List<SpringChain> AllChains(Scene scene, Rig rig)
    {
        var list = new List<SpringChain>(rig.Springs.Count + (scene.Springs?.Count ?? 0));
        foreach (var c in rig.Springs) if (c.Bones.Length > 0) list.Add(c);
        if (scene.Springs != null)
            foreach (var c in scene.Springs) if (c.Bones.Length > 0) list.Add(c);
        return list;
    }

    // Collects all configured sphere colliders from both Rig and Scene.
    public static List<SpringCollider> AllColliders(Scene scene, Rig rig)
    {
        var list = new List<SpringCollider>(rig.Colliders.Count + (scene.Colliders?.Count ?? 0));
        list.AddRange(rig.Colliders);
        if (scene.Colliders != null) list.AddRange(scene.Colliders);
        return list;
    }

    // Builds standard body sphere colliders (head, neck, chest, hips, thighs) for a humanoid rig.
    public static List<SpringCollider> BuildDefaultColliders(Rig rig)
    {
        var names = rig.Base.Select(b => b.Name).ToHashSet();
        var list = new List<SpringCollider>();
        void Add(string bone, V offset, float radius)
        {
            if (names.Contains(bone)) list.Add(new SpringCollider { Bone = bone, Offset = offset, Radius = radius });
        }
        Add("head", new(0, 0.085f, 0.01f), 0.105f);
        Add("neck", new(0, 0.03f, 0f), 0.055f);
        Add("upperChest", new(0, 0.03f, 0.02f), 0.125f);
        Add("chest", new(0, 0.02f, 0.01f), 0.115f);
        Add("hips", new(0, 0.0f, 0f), 0.125f);
        Add("leftUpperLeg", new(0, -0.14f, 0f), 0.085f);
        Add("rightUpperLeg", new(0, -0.14f, 0f), 0.085f);
        return list;
    }

    // Zeroes out spring-bone rotations (`r/<bone>/*`) in Scene.Values and Scene.Keys.
    public static void Clear(Scene scene, Rig rig)
    {
        var chains = AllChains(scene, rig);
        if (chains.Count == 0) return;
        var boneSet = chains.SelectMany(c => c.Bones).ToHashSet();
        foreach (string bone in boneSet)
        {
            string prefix = "r/" + bone + "/";
            foreach (char axis in "xyz")
            {
                string key = prefix + axis;
                scene.Values.Remove(key);
                foreach (var frame in scene.Keys.Values)
                    frame.Remove(key);
            }
        }
    }

    // Settles all spring chains under gravity and colliders for the current pose,
    // writing local Euler rotations (`r/<bone>/*`) into Scene.Values.
    public static void SolveStatic(Scene scene, Rig rig, int settleSteps = 24)
    {
        var chains = AllChains(scene, rig);
        if (chains.Count == 0) return;
        var colliders = AllColliders(scene, rig);

        var allBones = rig.Base.Concat(scene.Joints).ToList();
        var states = BuildStates(chains, allBones);
        if (states.Count == 0) return;

        var springSet = states.Select(s => s.Joint.Name).ToHashSet();
        ClearValuesOnly(scene.Values, springSet);

        var world = ComputeBoneWorld(scene, allBones);
        InitRestTips(states, world);

        int steps = Math.Clamp(settleSteps, 1, 240);
        for (int step = 0; step < steps; step++)
        {
            // Higher damping during static settle ensures smooth convergence without oscillation.
            StepSimulation(scene, allBones, states, colliders, world, substeps: 2, staticSettle: true);
        }

        WriteEulerToDict(scene.Values, states);
        rig.Update(scene);
    }

    // Runs a damped multi-frame Verlet simulation across frames 0..scene.End at 24 fps
    // (with warmup at frame 0), baking spring-bone rotations into Scene.Keys.
    public static void BakeToScene(Scene scene, Rig rig, int warmupFrames = 12)
    {
        var chains = AllChains(scene, rig);
        if (chains.Count == 0) return;
        var colliders = AllColliders(scene, rig);

        var allBones = rig.Base.Concat(scene.Joints).ToList();
        var states = BuildStates(chains, allBones);
        if (states.Count == 0) return;

        var springSet = states.Select(s => s.Joint.Name).ToHashSet();
        int origPlayhead = scene.Playhead;

        // Snapshot base (non-spring) animation so re-baking is idempotent.
        var baseKeys = new SortedDictionary<int, Dictionary<string, float>>();
        foreach (var (frame, dict) in scene.Keys)
        {
            var copy = new Dictionary<string, float>(dict.Count);
            foreach (var (k, v) in dict)
                if (!IsSpringRotKey(k, springSet)) copy[k] = v;
            baseKeys[frame] = copy;
        }
        var baseValues = new Dictionary<string, float>(scene.Values.Count);
        foreach (var (k, v) in scene.Values)
            if (!IsSpringRotKey(k, springSet)) baseValues[k] = v;

        var baseTracks = baseKeys.Values.SelectMany(d => d.Keys).Distinct().ToArray();

        void ApplyBasePoseAt(int frame)
        {
            scene.Values.Clear();
            foreach (var (k, v) in baseValues) scene.Values[k] = v;
            if (baseKeys.Count > 0)
            {
                var a = baseKeys.LastOrDefault(k => k.Key <= frame, baseKeys.First());
                var b = baseKeys.FirstOrDefault(k => k.Key >= frame, baseKeys.Last());
                float f = a.Key == b.Key ? 0f : (float)(frame - a.Key) / (b.Key - a.Key);
                foreach (string k in baseTracks)
                    scene.Values[k] = float.Lerp(a.Value.GetValueOrDefault(k), b.Value.GetValueOrDefault(k), f);
            }
        }

        // Initialize at frame 0 and run warmup steps so frame 0 starts cleanly settled.
        ApplyBasePoseAt(0);
        var world = ComputeBoneWorld(scene, allBones);
        InitRestTips(states, world);

        int warmup = Math.Clamp(warmupFrames, 0, 120);
        for (int w = 0; w < warmup; w++)
            StepSimulation(scene, allBones, states, colliders, world, substeps: 2, staticSettle: true);

        // Zero velocity right after static warmup so frame 0 begins cleanly from rest equilibrium.
        foreach (var st in states) st.PrevTip = st.CurrTip;

        scene.Keys.Clear();
        for (int frame = 0; frame <= scene.End; frame++)
        {
            ApplyBasePoseAt(frame);
            world = ComputeBoneWorld(scene, allBones);
            StepSimulation(scene, allBones, states, colliders, world, substeps: 2, staticSettle: false);

            WriteEulerToDict(scene.Values, states);
            scene.Key(frame);
        }

        scene.Seek(Math.Clamp(origPlayhead, 0, scene.End));
        rig.Update(scene);
    }

    static bool IsSpringRotKey(string key, HashSet<string> springSet)
    {
        if (!key.StartsWith("r/", StringComparison.Ordinal)) return false;
        int slash = key.IndexOf('/', 2);
        if (slash <= 2) return false;
        return springSet.Contains(key[2..slash]);
    }

    static void ClearValuesOnly(Dictionary<string, float> values, HashSet<string> springSet)
    {
        foreach (string bone in springSet)
            foreach (char axis in "xyz")
                values.Remove("r/" + bone + "/" + axis);
    }

    static void WriteEulerToDict(Dictionary<string, float> dict, List<BoneState> states)
    {
        foreach (var st in states)
        {
            string prefix = "r/" + st.Joint.Name + "/";
            dict[prefix + "x"] = st.EulerDeg.X;
            dict[prefix + "y"] = st.EulerDeg.Y;
            dict[prefix + "z"] = st.EulerDeg.Z;
        }
    }

    static List<BoneState> BuildStates(List<SpringChain> chains, List<Joint> allBones)
    {
        var byName = allBones.ToDictionary(b => b.Name);
        var children = new Dictionary<string, List<Joint>>();
        foreach (var b in allBones)
        {
            if (b.Parent == "") continue;
            if (!children.TryGetValue(b.Parent, out var list)) children[b.Parent] = list = [];
            list.Add(b);
        }

        var states = new List<BoneState>();
        var added = new HashSet<string>();

        foreach (var chain in chains)
        {
            for (int i = 0; i < chain.Bones.Length; i++)
            {
                string name = chain.Bones[i];
                if (!byName.TryGetValue(name, out var joint) || !added.Add(name)) continue;

                // Determine bone tip vector in local space from next bone in chain, direct child, or own offset.
                V localVec = default;
                if (i + 1 < chain.Bones.Length && byName.TryGetValue(chain.Bones[i + 1], out var nextJoint) && nextJoint.Parent == name)
                {
                    localVec = nextJoint.Offset;
                }
                else if (children.TryGetValue(name, out var kids) && kids.Count > 0)
                {
                    localVec = kids[0].Offset;
                }
                else if (joint.Offset.LengthSquared() > 1e-6f)
                {
                    localVec = joint.Offset;
                }
                else
                {
                    localVec = new(0, -0.08f, 0);
                }

                float len = localVec.Length();
                if (len < 0.01f)
                {
                    localVec = new(0, -0.08f, 0);
                    len = 0.08f;
                }

                states.Add(new BoneState
                {
                    Joint = joint,
                    Chain = chain,
                    LocalDir = localVec / len,
                    Length = len
                });
            }
        }

        return states;
    }

    static Dictionary<string, M> ComputeBoneWorld(Scene scene, List<Joint> allBones)
    {
        var world = new Dictionary<string, M>(allBones.Count);
        foreach (var b in allBones)
        {
            M parent = b.Parent == "" ? M.Identity : world.GetValueOrDefault(b.Parent, M.Identity);
            world[b.Name] = scene.Local(b.Name, b.Offset) * parent;
        }
        return world;
    }

    static void InitRestTips(List<BoneState> states, Dictionary<string, M> world)
    {
        foreach (var st in states)
        {
            M parentWorld = st.Joint.Parent == "" ? M.Identity : world.GetValueOrDefault(st.Joint.Parent, M.Identity);
            V head = V.Transform(st.Joint.Offset, parentWorld);
            V restDir = V.TransformNormal(st.LocalDir, parentWorld);
            restDir = restDir.LengthSquared() > 1e-10f ? V.Normalize(restDir) : -V.UnitY;
            st.CurrTip = head + restDir * st.Length;
            st.PrevTip = st.CurrTip;
        }
    }

    static void StepSimulation(
        Scene scene,
        List<Joint> allBones,
        List<BoneState> states,
        List<SpringCollider> colliders,
        Dictionary<string, M> world,
        int substeps,
        bool staticSettle)
    {
        // Precompute collider world centers once (they live on non-spring body bones).
        var colCenters = new V[colliders.Count];
        var colActive = new bool[colliders.Count];
        for (int c = 0; c < colliders.Count; c++)
        {
            if (world.TryGetValue(colliders[c].Bone, out var cw))
            {
                colCenters[c] = V.Transform(colliders[c].Offset, cw);
                colActive[c] = true;
            }
        }

        float dtScale = 1f / substeps;
        for (int sub = 0; sub < substeps; sub++)
        {
            foreach (var st in states)
            {
                var chain = st.Chain;
                M parentWorld = st.Joint.Parent == "" ? M.Identity : world.GetValueOrDefault(st.Joint.Parent, M.Identity);
                V scale = scene.Scale(st.Joint.Name);
                V head = V.Transform(st.Joint.Offset + scene.Move(st.Joint.Name), parentWorld);

                V restDir = V.TransformNormal(st.LocalDir, parentWorld);
                restDir = restDir.LengthSquared() > 1e-10f ? V.Normalize(restDir) : -V.UnitY;
                float boneLen = st.Length;

                // Damped Verlet velocity + stiffness restoring force + gravity drape.
                float drag = Math.Clamp(staticSettle ? MathF.Max(chain.Drag, 0.55f) : chain.Drag, 0.02f, 0.98f);
                float stiffness = Math.Clamp(chain.Stiffness, 0f, 1.5f);
                float gravity = chain.Gravity;

                V velocity = (st.CurrTip - st.PrevTip) * MathF.Pow(1f - drag, dtScale);
                V nextTip = st.CurrTip + velocity;

                // Restoring spring pulls tip toward rest orientation; gravity pulls straight down (-Y).
                V force = restDir * (stiffness * boneLen * 0.50f)
                        + new V(0f, -1f, 0f) * (gravity * boneLen * 0.45f);
                nextTip += force * dtScale;

                // Enforce bone length constraint.
                V dir = nextTip - head;
                dir = dir.LengthSquared() > 1e-10f ? V.Normalize(dir) : restDir;

                // Apply MaxAngle angular cone constraint around restDir.
                float maxRad = Math.Clamp(chain.MaxAngle, 1f, 179f) * (MathF.PI / 180f);
                dir = ClampAngle(restDir, dir, maxRad);

                // Sphere collider push-out (2 passes for multi-collider corners), preserving exact bone length.
                for (int pass = 0; pass < 2; pass++)
                {
                    for (int c = 0; c < colliders.Count; c++)
                    {
                        if (!colActive[c]) continue;
                        float minDist = colliders[c].Radius + chain.Radius;
                        if (minDist <= 0f) continue;
                        dir = PushDirOutsideSphere(head, dir, boneLen, colCenters[c], minDist);
                    }
                }

                V finalTip = head + dir * boneLen;
                st.PrevTip = st.CurrTip;
                st.CurrTip = finalTip;

                // Convert world tip direction into local bone rotation (shortest-arc, twist-free).
                Quaternion localRot = Quaternion.Identity;
                if (M.Invert(parentWorld, out var invParent))
                {
                    V targetLocal = V.TransformNormal(dir, invParent);
                    if (targetLocal.LengthSquared() > 1e-10f)
                    {
                        targetLocal = V.Normalize(targetLocal);
                        localRot = FromToRotation(st.LocalDir, targetLocal);
                    }
                }

                st.EulerDeg = QuaternionToEulerDegrees(localRot);
                // Update this bone's world matrix immediately so children in the chain follow it.
                world[st.Joint.Name] = M.CreateScale(scale) * M.CreateFromQuaternion(localRot)
                                     * M.CreateTranslation(st.Joint.Offset + scene.Move(st.Joint.Name)) * parentWorld;
            }
        }
    }

    static V ClampAngle(V restDir, V dir, float maxRad)
    {
        float cosMax = MathF.Cos(maxRad);
        float dot = Math.Clamp(V.Dot(restDir, dir), -1f, 1f);
        if (dot >= cosMax) return dir;

        V perp = dir - restDir * dot;
        if (perp.LengthSquared() < 1e-10f)
        {
            V ortho = MathF.Abs(restDir.X) < 0.9f ? V.UnitX : V.UnitY;
            perp = V.Cross(restDir, ortho);
        }
        perp = V.Normalize(perp);
        return V.Normalize(restDir * cosMax + perp * MathF.Sin(maxRad));
    }

    // Rotates unit direction `dir` (with tip = head + dir * L) so that |tip - colCenter| >= minDist,
    // while keeping tip strictly at distance L from head.
    static V PushDirOutsideSphere(V head, V dir, float L, V colCenter, float minDist)
    {
        V tip = head + dir * L;
        V diff = tip - colCenter;
        float distSq = diff.LengthSquared();
        float minDistSq = minDist * minDist;
        if (distSq >= minDistSq) return dir;

        V c = colCenter - head;
        float d = c.Length();
        if (d < 1e-6f)
        {
            // Head is right at collider center: keep current direction.
            return dir;
        }

        V cHat = c / d;
        // Desired cos(alpha) = (L^2 + d^2 - R^2) / (2 * L * d)
        float cosTarget = (L * L + d * d - minDistSq) / (2f * L * d);
        if (cosTarget <= -1f)
        {
            // Even pointing directly away from collider barely clears it.
            return -cHat;
        }
        cosTarget = Math.Clamp(cosTarget, -1f, 1f);
        // Subtract a tiny epsilon so floating-point rounding lands strictly outside.
        cosTarget = MathF.Max(-1f, cosTarget - 1e-4f);
        float sinTarget = MathF.Sqrt(MathF.Max(0f, 1f - cosTarget * cosTarget));

        V perp = dir - cHat * V.Dot(dir, cHat);
        if (perp.LengthSquared() < 1e-10f)
        {
            V ortho = MathF.Abs(cHat.X) < 0.9f ? V.UnitX : V.UnitY;
            perp = V.Cross(cHat, ortho);
        }
        perp = V.Normalize(perp);
        return V.Normalize(cHat * cosTarget + perp * sinTarget);
    }

    public static Quaternion FromToRotation(V from, V to)
    {
        from = V.Normalize(from);
        to = V.Normalize(to);
        float dot = Math.Clamp(V.Dot(from, to), -1f, 1f);
        if (dot > 0.999999f) return Quaternion.Identity;
        if (dot < -0.999999f)
        {
            V ortho = MathF.Abs(from.X) < 0.9f ? V.UnitX : V.UnitY;
            V axis = V.Normalize(V.Cross(from, ortho));
            return Quaternion.CreateFromAxisAngle(axis, MathF.PI);
        }
        return Quaternion.Normalize(new Quaternion(V.Cross(from, to), 1f + dot));
    }

    // Exact inverse of Scene.Rotation (Quaternion.CreateFromYawPitchRoll(v.Y, v.X, v.Z)).
    public static V QuaternionToEulerDegrees(Quaternion q)
    {
        var m = M.CreateFromQuaternion(Quaternion.Normalize(q));
        float pitch = MathF.Asin(Math.Clamp(-m.M32, -1f, 1f));
        float yaw = MathF.Atan2(m.M31, m.M33);
        float roll = MathF.Atan2(m.M12, m.M22);
        if (MathF.Abs(m.M32) > 0.999999f)
        {
            yaw = MathF.Atan2(-m.M13, m.M11);
            roll = 0f;
        }
        return new V(pitch, yaw, roll) * (180f / MathF.PI);
    }
}
