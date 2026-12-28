namespace Studio;

// Damped Verlet + angular constraint Spring-Bone / PhysBone solver for hair, ears,
// tails, and ribbons with gentle tangential sphere-collider push-out, inter-segment curvature
// smoothing, and 24fps keyframe baking. This half settles a still pose. SpringMotion.cs has the
// half that follows a moving body.
public static partial class SpringSolver
{
    sealed class BoneState
    {
        public required Joint Joint;
        public required SpringChain Chain;
        public int ChainIndex;       // Index of this bone within its chain (0 = root)
        public int ChainLength;      // Total bones in its chain
        public bool IsHair;          // Hair chains receive tighter static cone clamp + curvature smoothing
        public bool IsPonytail;      // High ponytail chains: strong crown arch + rearward back-clearing drape
        public bool IsTwintail;      // Sweeping twin-tails: arch-preserving roots (seg 0-1) + soft tip sway
        public bool IsSoftBody;      // Damped soft-body bust chains: <=2.5 deg static droop, <=6 deg dynamic follow-through
        public bool IsWing;          // Spread wing chains: firm shoulder root lift + gentle feather tip flex
        public float SideSign;       // +1 left (+X), -1 right (-X) for outward twin-tail escape
        public bool PreserveAuthored;
        public Quaternion BaseRot = Quaternion.Identity;
        public V LocalDir;           // Unit rest direction from this bone toward its child/tip in local space
        public float Length;         // Segment length in metres
        public V CurrTip;            // World-space tip position at current step
        public V PrevTip;            // World-space tip position at previous step
        public V SolvedDir;          // World-space unit direction after current substep
        public V EulerDeg;           // Latest solved local Euler rotation (degrees)
    }

    // Collects all configured chains from both Rig and Scene (deduplicated, preserving order, skipping empty).
    public static List<SpringChain> AllChains(Scene scene, Rig rig)
    {
        var list = new List<SpringChain>(rig.Springs.Count + (scene.Springs?.Count ?? 0));
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void AddRange(IEnumerable<SpringChain> src)
        {
            foreach (var c in src)
            {
                if (c.Bones.Length == 0) continue;
                string key = c.Name + "|" + string.Join(',', c.Bones);
                if (seen.Add(key)) list.Add(c);
            }
        }
        AddRange(rig.Springs);
        if (scene.Springs != null) AddRange(scene.Springs);
        return list;
    }

    // Collects all configured sphere colliders from both Rig and Scene (deduplicated).
    public static List<SpringCollider> AllColliders(Scene scene, Rig rig)
    {
        var list = new List<SpringCollider>(rig.Colliders.Count + (scene.Colliders?.Count ?? 0));
        var seen = new HashSet<(string, int, int, int, int)>();
        void AddRange(IEnumerable<SpringCollider> src)
        {
            foreach (var c in src)
            {
                var key = (c.Bone, (int)MathF.Round(c.Offset.X * 1000f), (int)MathF.Round(c.Offset.Y * 1000f),
                    (int)MathF.Round(c.Offset.Z * 1000f), (int)MathF.Round(c.Radius * 1000f));
                if (seen.Add(key)) list.Add(c);
            }
        }
        AddRange(rig.Colliders);
        if (scene.Colliders != null) AddRange(scene.Colliders);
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

    // Marks bones as artist-posed (not physics-generated) so SolveStatic preserves intentional curves.
    internal static void MarkAuthored(Scene scene, IEnumerable<string> bones)
    {
        if (scene.PhysicsOwned is not { } owned) return;
        owned.ExceptWith(bones);
        if (owned.Count == 0) scene.PhysicsOwned = null;
    }

    // Zeroes out spring-bone rotations (`r/<bone>/*`) in Scene.Values and Scene.Keys.
    public static void Clear(Scene scene, Rig rig)
    {
        var chains = AllChains(scene, rig);
        if (chains.Count == 0) return;
        var boneSet = chains.SelectMany(c => c.Bones).ToHashSet();
        MarkAuthored(scene, boneSet);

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
    // writing smooth local Euler rotations (`r/<bone>/*`) into Scene.Values.
    // Preserves intentional authored tail poses (e.g. contrapposto S-curve) while gently
    // keeping them clear of body colliders.
    public static void SolveStatic(Scene scene, Rig rig, int settleSteps = 24)
    {
        var chains = AllChains(scene, rig);
        if (chains.Count == 0) return;
        var colliders = AllColliders(scene, rig);

        var allBones = rig.Base.Concat(scene.Joints).ToList();
        var states = BuildStates(chains, allBones);
        if (states.Count == 0) return;

        // A neutral sample can belong to a hand-animated strand. Do not transfer
        // ownership of the entire track to physics just because it is straight here.
        var keyed = scene.Tracks().ToHashSet();
        foreach (var st in states)
        {
            string b = st.Joint.Name;
            bool isOwnedByPhysics = scene.PhysicsOwned?.Contains(b) == true;
            V curEuler = scene.Vector("r/" + b + "/");
            if (!isOwnedByPhysics && (curEuler.LengthSquared() > 1e-4f ||
                (st.IsHair && "xyz".Any(axis => keyed.Contains($"r/{b}/{axis}")))))
            {
                st.PreserveAuthored = true;
                st.BaseRot = scene.Rotation(b);
            }
            else
            {
                st.PreserveAuthored = false;
                st.BaseRot = Quaternion.Identity;
                foreach (char axis in "xyz") scene.Values.Remove("r/" + b + "/" + axis);
            }
        }

        var world = ComputeBoneWorld(scene, allBones);
        InitRestTips(states, world);

        int steps = Math.Clamp(settleSteps, 1, 240);
        for (int step = 0; step < steps; step++)
        {
            bool finalStep = step == steps - 1;
            StepSimulation(scene, states, colliders, world, substeps: 2, finalExactClearance: finalStep);
        }

        WriteEulerToDict(scene.Values, states);
        foreach (var st in states)
            if (!st.PreserveAuthored) (scene.PhysicsOwned ??= []).Add(st.Joint.Name);
        rig.Update(scene);
    }

    // Runs a damped multi-frame Verlet simulation across frames 0..scene.End at 24 fps
    // (with warmup at frame 0), baking smooth spring-bone rotations into Scene.Keys.
    public static void BakeToScene(Scene scene, Rig rig, int warmupFrames = 12)
        => Bake(scene, rig, warmupFrames, hairOnly: false, soft: false);

    public static bool HasHair(Scene scene, Rig rig) =>
        BuildStates(AllChains(scene, rig), rig.Base.Concat(scene.Joints).ToList()).Any(s => s.IsHair);

    // Bake only hair. Other spring tracks (including posed ears and tails)
    // are sampled with the original body animation, never resimulated.
    public static void BakeHair(Scene scene, Rig rig, bool soft = false)
        => Bake(scene, rig, 12, hairOnly: true, soft);

    public static void BakeLoopHair(Scene scene, Rig rig, bool soft = false, Action? beforeApply = null)
        => Bake(scene, rig, 12, hairOnly: true, soft, requireLoop: true, beforeApply: beforeApply);

    static void Bake(Scene scene, Rig rig, int warmupFrames, bool hairOnly, bool soft, bool requireLoop = false,
        Action? beforeApply = null)
    {
        var chains = AllChains(scene, rig);
        if (chains.Count == 0 && !requireLoop) return;

        var allBones = rig.Base.Concat(scene.Joints).ToList();
        var states = BuildStates(chains, allBones);
        if (hairOnly)
        {
            states.RemoveAll(s => !s.IsHair);
            if (states.Count == 0) throw new InvalidOperationException("Choose a character with movable hair.");
            if (scene.Keys.Count < 2) throw new InvalidOperationException("Record at least two poses before adding hair movement.");
            if (scene.Pending) throw new InvalidOperationException("Save or discard the current pose before adding hair movement.");
            if (requireLoop)
            {
                if (scene.End < 1) throw new InvalidOperationException("A loop needs at least one frame.");
                // Keep a hand-posed strand together. Curvature smoothing expects complete chains.
                var tracks = scene.Tracks().ToHashSet();
                var posed = states.Where(s => scene.PhysicsOwned?.Contains(s.Joint.Name) != true &&
                    "xyz".Any(axis => tracks.Contains($"r/{s.Joint.Name}/{axis}") ||
                                      scene.Get($"r/{s.Joint.Name}/{axis}") != 0))
                    .Select(s => s.Chain).ToHashSet();
                states.RemoveAll(s => posed.Contains(s.Chain));
                if (states.Count == 0)
                    throw new InvalidOperationException("All hair strands have hand-set poses. Leave at least one strand free to simulate.");
            }
            if (soft)
                foreach (var st in states)
                {
                    var c = st.Chain;
                    st.Chain = new SpringChain
                    {
                        Name = c.Name, Bones = c.Bones, Radius = c.Radius, Gravity = c.Gravity,
                        Drag = MathF.Max(.58f, c.Drag), Stiffness = c.Stiffness * 1.35f,
                        MaxAngle = MathF.Min(12, c.MaxAngle)
                    };
                }
        }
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

        var baseEases = scene.Eases;
        var baseTracks = baseKeys.Values.SelectMany(d => d.Keys).Distinct().ToArray();

        // The loop pass works off the timeline until all samples are ready.
        var sample = requireLoop ? new Scene() : scene;
        void ApplyBasePoseAt(int frame)
        {
            sample.Values.Clear();
            foreach (var (k, v) in baseValues) sample.Values[k] = v;
            Easing.Sample(baseKeys, baseEases, frame, baseTracks, sample.Values);
        }

        // Only loop when the rest of the pose closes. Allow roundoff and full turns.
        bool loop = false;
        if (baseKeys.Count > 1 && scene.End > 0)
        {
            var first = baseKeys.First().Value;
            var last = baseKeys.Last().Value;
            loop = baseTracks.All(k =>
            {
                float delta = last.GetValueOrDefault(k) - first.GetValueOrDefault(k);
                return k.StartsWith("r/", StringComparison.Ordinal)
                    ? MathF.Abs(MathF.IEEERemainder(delta, 360f)) < .0001f
                    : MathF.Abs(delta) < .000001f;
            });
        }

        if (requireLoop && !loop)
            throw new InvalidOperationException("The first and last poses must match for a loop. Match the body and face or use regular hair movement.");

        // Lead into frame zero with six seconds of motion, skipping the duplicate end pose.
        // Long hair takes that long to forget that it started at rest.
        int start = loop ? -6 * Scene.Fps : 0;
        int SampleFrame(int frame) => frame < 0 ? (frame % scene.End + scene.End) % scene.End : frame;
        ApplyBasePoseAt(SampleFrame(start));
        rig.Style(sample);
        // Open clips start from rest.
        var motion = new Movement(rig, allBones, states, AllColliders(scene, rig), Movement.Read(sample, allBones, springSet));
        motion.Settle(Math.Clamp(warmupFrames, 0, 120));

        void Advance(int frame)
        {
            ApplyBasePoseAt(SampleFrame(frame));
            motion.Advance(Movement.Read(sample, allBones, springSet));
        }

        if (requireLoop)
        {
            var baked = new SortedDictionary<int, Dictionary<string, float>>();
            var eases = new SortedDictionary<int, string>();
            int previous = -1;
            for (int frame = start; frame <= scene.End; frame++)
            {
                Advance(frame);
                if (frame < 0) continue;
                Dictionary<string, float> key;
                if (baseKeys.TryGetValue(frame, out var original))
                {
                    // Retain sparse poses and the exact instant of each held jump.
                    if (previous >= 0 && scene.EaseAt(previous) == Easing.Hold)
                        eases[frame - 1] = Easing.Hold;
                    previous = frame;
                    key = new(original);
                }
                else key = baseTracks.ToDictionary(k => k, k => sample.Values[k]);
                WriteEulerToDict(key, states);
                baked.Add(frame, key);
            }
            if (Easing.Stored(scene.EaseAt(scene.End))) eases[scene.End] = scene.EaseAt(scene.End);

            // Continue through the seam without stepping the duplicate pose twice.
            // Fade back to the first pass over half a second, with zero slope at both ends.
            // Hair rotations are cone-limited, so these local angles cannot wrap at 180 degrees.
            int overlap = Math.Min(Scene.Fps / 2, scene.End);
            WriteEulerToDict(baked[0], states);
            for (int frame = 1; frame < overlap; frame++)
            {
                Advance(frame);
                float weight = Easing.Share(Easing.Smooth, (float)frame / overlap);
                var key = baked[frame];
                foreach (var st in states)
                {
                    string prefix = "r/" + st.Joint.Name + "/";
                    key[prefix + "x"] = float.Lerp(st.EulerDeg.X, key[prefix + "x"], weight);
                    key[prefix + "y"] = float.Lerp(st.EulerDeg.Y, key[prefix + "y"], weight);
                    key[prefix + "z"] = float.Lerp(st.EulerDeg.Z, key[prefix + "z"], weight);
                }
            }
            beforeApply?.Invoke();
            scene.Keys = baked;
            scene.Eases = eases.Count == 0 ? null : eases;
        }
        else
        {
            // Every frame gets its own key with the easing already in it.
            scene.Keys.Clear(); scene.Eases = null;
            for (int frame = start; frame <= scene.End; frame++)
            {
                Advance(frame);
                if (frame < 0) continue;

                WriteEulerToDict(scene.Values, states);
                scene.Key(frame);
            }

            // Match the seam exactly without changing any authored tracks.
            if (loop) WriteEulerToDict(scene.Keys[0], states);
        }
        (scene.PhysicsOwned ??= []).UnionWith(springSet);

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
            string firstBone = chain.Bones.Length > 0 ? chain.Bones[0] : "";
            bool isSoftBody = chain.Name.Contains("bust", StringComparison.OrdinalIgnoreCase) ||
                              firstBone.Contains("bust", StringComparison.OrdinalIgnoreCase);
            bool isPonytail = !isSoftBody && (chain.Name.Contains("pony", StringComparison.OrdinalIgnoreCase) ||
                              firstBone.StartsWith("pony", StringComparison.OrdinalIgnoreCase));
            bool isTwintail = !isSoftBody && (chain.Name.Contains("twintail", StringComparison.OrdinalIgnoreCase) ||
                              firstBone.StartsWith("twintail", StringComparison.OrdinalIgnoreCase));
            bool isHair = !isSoftBody && (isPonytail || isTwintail ||
                          chain.Name.Contains("hair", StringComparison.OrdinalIgnoreCase) ||
                          firstBone.StartsWith("hair", StringComparison.OrdinalIgnoreCase));
            bool isWing = !isSoftBody && !isHair && (chain.Name.Contains("wing", StringComparison.OrdinalIgnoreCase) ||
                          firstBone.StartsWith("wing", StringComparison.OrdinalIgnoreCase));
            float sideSign = 0f;
            if (isTwintail)
            {
                if (chain.Name.Contains("_l", StringComparison.OrdinalIgnoreCase) || firstBone.Contains("_l", StringComparison.OrdinalIgnoreCase))
                    sideSign = 1f;
                else if (chain.Name.Contains("_r", StringComparison.OrdinalIgnoreCase) || firstBone.Contains("_r", StringComparison.OrdinalIgnoreCase))
                    sideSign = -1f;
                else if (byName.TryGetValue(firstBone, out var fb))
                    sideSign = fb.Offset.X >= 0f ? 1f : -1f;
            }
            var validBones = chain.Bones.Where(b => byName.ContainsKey(b) && !added.Contains(b)).ToArray();

            for (int i = 0; i < validBones.Length; i++)
            {
                string name = validBones[i];
                if (!added.Add(name)) continue;
                var joint = byName[name];

                V localVec = default;
                if (i + 1 < validBones.Length && byName[validBones[i + 1]].Parent == name)
                {
                    localVec = byName[validBones[i + 1]].Offset;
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
                    ChainIndex = i,
                    ChainLength = validBones.Length,
                    IsHair = isHair,
                    IsPonytail = isPonytail,
                    IsTwintail = isTwintail,
                    IsSoftBody = isSoftBody,
                    IsWing = isWing,
                    SideSign = sideSign,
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
            V localAim = V.Transform(st.LocalDir, st.BaseRot);
            V restDir = V.TransformNormal(localAim, parentWorld);
            restDir = restDir.LengthSquared() > 1e-10f ? V.Normalize(restDir) : -V.UnitY;
            st.CurrTip = head + restDir * st.Length;
            st.PrevTip = st.CurrTip;
            st.SolvedDir = restDir;
        }
    }

    static void StepSimulation(
        Scene scene,
        List<BoneState> states,
        List<SpringCollider> colliders,
        Dictionary<string, M> world,
        int substeps,
        bool finalExactClearance)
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
            bool exactPass = finalExactClearance && sub == substeps - 1;

            // Pass 1: Solve Verlet + stiffness + gravity + smooth tangential collider push-out per bone.
            for (int i = 0; i < states.Count; i++)
            {
                var st = states[i];
                var chain = st.Chain;
                M parentWorld = st.Joint.Parent == "" ? M.Identity : world.GetValueOrDefault(st.Joint.Parent, M.Identity);
                V scale = scene.Scale(st.Joint.Name);
                V head = V.Transform(st.Joint.Offset + scene.Move(st.Joint.Name), parentWorld);

                V localRestAim = V.Transform(st.LocalDir, st.BaseRot);
                V restDir = V.TransformNormal(localRestAim, parentWorld);
                restDir = restDir.LengthSquared() > 1e-10f ? V.Normalize(restDir) : -V.UnitY;
                float boneLen = st.Length;

                // Authored curved poses (e.g. contrapposto S-curved tail) keep high stiffness toward their
                // intentional arc and gentle gravity so they never collapse or ram forward into skirts.
                float drag = st.IsSoftBody
                    ? Math.Clamp(MathF.Max(chain.Drag, 0.72f), 0.35f, 0.96f)
                    : Math.Clamp(MathF.Max(chain.Drag, 0.58f), 0.02f, 0.98f);
                float baseStiff = st.PreserveAuthored ? MathF.Max(chain.Stiffness, 0.85f) : Math.Clamp(chain.Stiffness, 0f, 1.5f);
                float baseGrav = st.PreserveAuthored ? chain.Gravity * 0.12f : chain.Gravity;

                // Progressive root-to-tip arch preservation for twin-tails (preserving sculpted outward S-wave plumes),
                // high ponytails (crisp crown lift transitioning into clean rearward drape),
                // spread wing chains (proud shoulder root lift + gentle outer-feather flex),
                // and damped soft-body bust chains (subtle natural weight droop <=2.5 deg).
                float stiffScale = 1f;
                float gravMult = st.IsHair ? 0.58f : 0.45f;
                if (st.IsSoftBody)
                {
                    stiffScale = 2.4f;
                    gravMult = 0.14f;
                }
                else if (st.IsWing)
                {
                    if (st.ChainIndex == 0) { stiffScale = 2.6f; gravMult = 0.10f; }
                    else if (st.ChainIndex == 1) { stiffScale = 1.9f; gravMult = 0.18f; }
                    else { stiffScale = 1.35f; gravMult = 0.25f; }
                }
                else if (st.IsTwintail)
                {
                    if (st.ChainIndex == 0) { stiffScale = 2.8f; gravMult = 0.10f; }
                    else if (st.ChainIndex == 1) { stiffScale = 2.2f; gravMult = 0.16f; }
                    else { stiffScale = 1.65f; gravMult = 0.24f; }
                }
                else if (st.IsPonytail)
                {
                    if (st.ChainIndex == 0) { stiffScale = 2.0f; gravMult = 0.20f; }
                    else { stiffScale = 1.25f; gravMult = 0.42f; }
                }

                float stiffness = baseStiff * stiffScale;
                float gravity = baseGrav;

                V velocity = (st.CurrTip - st.PrevTip) * MathF.Pow(1f - drag, dtScale);
                V nextTip = st.CurrTip + velocity;

                // Restoring spring pulls toward rest orientation; gravity drapes smoothly downward (-Y).
                V force = restDir * (stiffness * boneLen * 0.50f)
                        + new V(0f, -1f, 0f) * (gravity * boneLen * gravMult);
                nextTip += force * (dtScale * dtScale);

                V dir = nextTip - head;
                dir = dir.LengthSquared() > 1e-10f ? V.Normalize(dir) : restDir;

                float segMaxDeg = SegmentMaxAngleDeg(st, true);
                float maxRad = Math.Clamp(segMaxDeg, 0.5f, 179f) * (MathF.PI / 180f);
                dir = ClampAngle(restDir, dir, maxRad);

                // Smooth tangential sphere-collider push-out.
                // Skip body colliders for internal soft-body bust bones (which sit inside the chest sphere!),
                // and for wing roots attached directly behind the shoulder blades.
                // The strands beside the face start against the head and hang before the chest,
                // where the push toward the back meant for long hair would fight them.
                if (!st.IsSoftBody && !(st.IsWing && st.ChainIndex == 0) && !chain.Name.StartsWith("hair_side", StringComparison.Ordinal))
                {
                    float relax = st.IsPonytail ? 0.50f : st.IsHair ? 0.35f : (exactPass ? 1.0f : 0.72f);
                    for (int pass = 0; pass < 2; pass++)
                    {
                        for (int c = 0; c < colliders.Count; c++)
                        {
                            if (!colActive[c]) continue;
                            float minDist = st.IsHair && !st.IsPonytail
                                ? colliders[c].Radius * 0.85f + chain.Radius * 0.45f
                                : colliders[c].Radius + chain.Radius;
                            if (minDist <= 0f) continue;
                            V pushed = PushDirOutsideSphere(head, dir, boneLen, colCenters[c], minDist,
                                preferRearward: st.IsHair && !st.IsTwintail, outwardSign: st.IsTwintail ? st.SideSign : 0f);
                            if (pushed != dir)
                                dir = V.Normalize(V.Lerp(dir, pushed, relax));
                        }
                    }
                }

                // Hair chains strictly enforce post-collider cone limit so a tight shoulder/hip collider
                // can NEVER snap a hair lock, ponytail, or twin-tail into a jagged spike!
                if (st.IsHair)
                {
                    float hairPostMax = Math.Clamp(SegmentPostColliderCapDeg(st, true), 1f, 179f) * (MathF.PI / 180f);
                    dir = ClampAngle(restDir, dir, hairPostMax);
                }

                st.SolvedDir = dir;
                ApplyDirectionToBone(scene, st, dir, parentWorld, scale, world, updatePrev: true);
            }

            // Pass 2: Inter-segment angular curvature smoothing on multi-bone hair chains (length >= 3)
            // so adjacent segments flow in a silky continuous C1 curve with zero sharp kinks.
            int idx = 0;
            V[] smoothedBuf = Array.Empty<V>();
            while (idx < states.Count)
            {
                int len = states[idx].ChainLength;
                if (states[idx].IsHair && len >= 3 && idx + len <= states.Count)
                {
                    if (smoothedBuf.Length < len) smoothedBuf = new V[len];
                    for (int k = 0; k < len; k++)
                    {
                        if (k == 0)
                            smoothedBuf[k] = V.Normalize(states[idx].SolvedDir * 0.80f + states[idx + 1].SolvedDir * 0.20f);
                        else if (k == len - 1)
                            smoothedBuf[k] = V.Normalize(states[idx + k - 1].SolvedDir * 0.20f + states[idx + k].SolvedDir * 0.80f);
                        else
                            smoothedBuf[k] = V.Normalize(states[idx + k - 1].SolvedDir * 0.22f + states[idx + k].SolvedDir * 0.56f + states[idx + k + 1].SolvedDir * 0.22f);
                    }

                    for (int k = 0; k < len; k++)
                    {
                        var st = states[idx + k];
                        M parentWorld = st.Joint.Parent == "" ? M.Identity : world.GetValueOrDefault(st.Joint.Parent, M.Identity);
                        V head = V.Transform(st.Joint.Offset + scene.Move(st.Joint.Name), parentWorld);
                        V localRestAim = V.Transform(st.LocalDir, st.BaseRot);
                        V restDir = V.TransformNormal(localRestAim, parentWorld);
                        restDir = restDir.LengthSquared() > 1e-10f ? V.Normalize(restDir) : -V.UnitY;

                        V smoothDir = smoothedBuf[k];
                        if (!st.IsSoftBody && !st.Chain.Name.StartsWith("hair_side", StringComparison.Ordinal))
                        {
                            float relax = st.IsPonytail ? 0.50f : 0.35f;
                            for (int c = 0; c < colliders.Count; c++)
                            {
                                if (!colActive[c]) continue;
                                float minDist = !st.IsPonytail
                                    ? colliders[c].Radius * 0.85f + st.Chain.Radius * 0.45f
                                    : colliders[c].Radius + st.Chain.Radius;
                                if (minDist <= 0f) continue;
                                V pushed = PushDirOutsideSphere(head, smoothDir, st.Length, colCenters[c], minDist,
                                    preferRearward: !st.IsTwintail, outwardSign: st.IsTwintail ? st.SideSign : 0f);
                                if (pushed != smoothDir)
                                    smoothDir = V.Normalize(V.Lerp(smoothDir, pushed, relax));
                            }
                        }

                        float capRad = Math.Clamp(SegmentPostColliderCapDeg(st, true), 1f, 179f) * (MathF.PI / 180f);
                        smoothDir = ClampAngle(restDir, smoothDir, capRad);
                        st.SolvedDir = smoothDir;
                        ApplyDirectionToBone(scene, st, smoothDir, parentWorld, scene.Scale(st.Joint.Name), world, updatePrev: false);
                    }
                }
                idx += Math.Max(1, len);
            }
        }
    }

    static void ApplyDirectionToBone(Scene scene, BoneState st, V dir, M parentWorld, V scale, Dictionary<string, M> world, bool updatePrev = true)
    {
        V head = V.Transform(st.Joint.Offset + scene.Move(st.Joint.Name), parentWorld);
        V finalTip = head + dir * st.Length;
        if (updatePrev) st.PrevTip = st.CurrTip;
        st.CurrTip = finalTip;

        Quaternion localRot = st.BaseRot;
        if (M.Invert(parentWorld, out var invParent))
        {
            V targetLocal = V.TransformNormal(dir, invParent);
            if (targetLocal.LengthSquared() > 1e-10f)
            {
                targetLocal = V.Normalize(targetLocal);
                if (st.PreserveAuthored)
                {
                    V authoredLocal = V.Transform(st.LocalDir, st.BaseRot);
                    localRot = Quaternion.Normalize(FromToRotation(authoredLocal, targetLocal) * st.BaseRot);
                }
                else
                {
                    localRot = FromToRotation(st.LocalDir, targetLocal);
                }
            }
        }

        st.EulerDeg = QuaternionToEulerDegrees(localRot);
        world[st.Joint.Name] = M.CreateScale(scale) * M.CreateFromQuaternion(localRot)
                             * M.CreateTranslation(st.Joint.Offset + scene.Move(st.Joint.Name)) * parentWorld;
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

    static float SegmentMaxAngleDeg(BoneState st, bool staticSettle)
    {
        float max = st.Chain.MaxAngle;
        if (st.IsSoftBody)
            return MathF.Min(max, staticSettle ? 2.5f : 6.0f);
        if (st.IsWing)
        {
            if (staticSettle)
                return MathF.Min(max, st.ChainIndex == 0 ? 3.5f : st.ChainIndex == 1 ? 5.5f : 7.5f);
            return MathF.Min(max, st.ChainIndex == 0 ? 8f : st.ChainIndex == 1 ? 14f : 20f);
        }
        if (st.IsTwintail)
        {
            if (staticSettle)
                return MathF.Min(max, st.ChainIndex == 0 ? 4.5f : st.ChainIndex == 1 ? 6.0f : 7.5f);
            return MathF.Min(max, st.ChainIndex == 0 ? 12f : st.ChainIndex == 1 ? 18f : 26f);
        }
        if (st.IsPonytail)
        {
            if (staticSettle)
                return MathF.Min(max, st.ChainIndex == 0 ? 6.5f : 8.5f);
            return MathF.Min(max, st.ChainIndex == 0 ? 15f : 25f);
        }
        if (st.IsHair)
            return MathF.Min(max, staticSettle ? 8f : 24f);
        return max;
    }

    static float SegmentPostColliderCapDeg(BoneState st, bool staticSettle)
    {
        float max = st.Chain.MaxAngle;
        if (st.IsWing)
        {
            if (staticSettle)
                return MathF.Min(max, st.ChainIndex == 0 ? 4f : st.ChainIndex == 1 ? 6.5f : 8.5f);
            return MathF.Min(max, st.ChainIndex == 0 ? 10f : st.ChainIndex == 1 ? 16f : 22f);
        }
        if (st.IsTwintail)
        {
            if (staticSettle)
                return MathF.Min(max, st.ChainIndex == 0 ? 5.5f : st.ChainIndex == 1 ? 7.0f : 8.5f);
            return MathF.Min(max, st.ChainIndex == 0 ? 14f : st.ChainIndex == 1 ? 20f : 28f);
        }
        if (st.IsPonytail)
        {
            if (staticSettle)
                return MathF.Min(max, st.ChainIndex == 0 ? 7.5f : 10f);
            return MathF.Min(max, st.ChainIndex == 0 ? 17f : 28f);
        }
        return MathF.Min(max, staticSettle ? 9f : 26f);
    }

    // Rotates unit direction `dir` (with tip = head + dir * L) so that |tip - colCenter| >= minDist,
    // while keeping tip strictly at distance L from head. Back hair / ponytails bias escape rearward (-Z);
    // sweeping twin-tails bias escape outward (+-X) to preserve their iconic wide arch.
    static V PushDirOutsideSphere(V head, V dir, float L, V colCenter, float minDist, bool preferRearward = false, float outwardSign = 0f)
    {
        V tip = head + dir * L;
        V diff = tip - colCenter;
        float distSq = diff.LengthSquared();
        float minDistSq = minDist * minDist;
        if (distSq >= minDistSq) return dir;

        V c = colCenter - head;
        float d = c.Length();
        if (d < 1e-6f) return dir;

        V cHat = c / d;
        float cosTarget = (L * L + d * d - minDistSq) / (2f * L * d);
        if (cosTarget <= -1f) return -cHat;

        cosTarget = Math.Clamp(cosTarget, -1f, 1f);
        cosTarget = MathF.Max(-1f, cosTarget - 1e-4f);
        float sinTarget = MathF.Sqrt(MathF.Max(0f, 1f - cosTarget * cosTarget));

        V escapeHint = dir;
        if (outwardSign != 0f)
        {
            // Keep sweeping twin-tails outside shoulders/arms while preserving wide outward arch.
            escapeHint = V.Normalize(dir + new V(outwardSign * 0.85f, -0.15f, -0.35f));
        }
        else if (preferRearward && tip.Z < colCenter.Z + 0.04f)
        {
            // Gently steer escape backward (-Z) and downward (-Y) so long hair/ponytails glide over shoulders/back cleanly.
            // The steering grows with depth. At full strength on first touch, it threw a strand
            // that only grazed the shoulder sideways, let it fall back and threw it again for ever.
            float share = Math.Clamp((colCenter.Z + 0.04f - tip.Z) / 0.04f, 0f, 1f)
                        * Math.Clamp((minDist - MathF.Sqrt(distSq)) / 0.012f, 0f, 1f);
            escapeHint = V.Normalize(dir + new V(0f, -0.25f, -0.85f) * share);
        }

        V perp = escapeHint - cHat * V.Dot(escapeHint, cHat);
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
