using System.Runtime.InteropServices;

namespace Studio.Tests;

[Trait("Category", "Slow")]
public class ExportAndClearanceTests
{
    static (JsonNode Json, byte[] Bin) UnpackGlb(byte[] glb)
    {
        int jsonLen = BitConverter.ToInt32(glb, 12);
        var json = JsonNode.Parse(glb.AsSpan(20, jsonLen))!;
        int binLen = BitConverter.ToInt32(glb, 20 + jsonLen);
        var bin = glb.AsSpan(28 + jsonLen, binLen).ToArray();
        return (json, bin);
    }

    static T[] ReadAccessor<T>(JsonNode g, byte[] bin, int accessorIndex) where T : struct
    {
        var acc = g["accessors"]![accessorIndex]!;
        var view = g["bufferViews"]![Rig.Index(acc["bufferView"])]!;
        int offset = (view["byteOffset"]?.GetValue<int>() ?? 0) + (acc["byteOffset"]?.GetValue<int>() ?? 0);
        int count = Rig.Index(acc["count"]);
        int byteLen = count * Marshal.SizeOf<T>();
        return MemoryMarshal.Cast<byte, T>(bin.AsSpan(offset, byteLen)).ToArray();
    }

    static void AssertAllTangentsValid(byte[] glb, bool requireOnEveryTexturedPrimitive = true)
    {
        var (g, bin) = UnpackGlb(glb);
        int checkedTangents = 0;
        foreach (var mesh in g["meshes"]!.AsArray())
        {
            foreach (var prim in mesh!["primitives"]!.AsArray())
            {
                var attrs = prim!["attributes"]!;
                if (attrs["TEXCOORD_0"] == null) continue;
                if (requireOnEveryTexturedPrimitive)
                    Assert.NotNull(attrs["TANGENT"]);
                if (attrs["TANGENT"] == null) continue;

                int tanIdx = Rig.Index(attrs["TANGENT"]);
                var tanAcc = g["accessors"]![tanIdx]!;
                Assert.Equal("VEC4", tanAcc["type"]!.ToString());
                Assert.Equal(5126, Rig.Index(tanAcc["componentType"]));

                var normals = ReadAccessor<V>(g, bin, Rig.Index(attrs["NORMAL"]));
                var tangents = ReadAccessor<Vector4>(g, bin, tanIdx);
                Assert.Equal(normals.Length, tangents.Length);

                for (int i = 0; i < tangents.Length; i++)
                {
                    Vector4 t = tangents[i];
                    Assert.True(float.IsFinite(t.X) && float.IsFinite(t.Y) && float.IsFinite(t.Z) && float.IsFinite(t.W),
                        $"Non-finite tangent at vertex {i}: {t}");
                    V t3 = new(t.X, t.Y, t.Z);
                    float len = t3.Length();
                    Assert.InRange(len, 0.999f, 1.001f);
                    Assert.True(MathF.Abs(MathF.Abs(t.W) - 1f) < 1e-5f, $"Invalid tangent handedness w={t.W}");

                    V n = normals[i];
                    if (n.LengthSquared() > 1e-6f)
                    {
                        float dot = MathF.Abs(V.Dot(t3, V.Normalize(n)));
                        Assert.True(dot < 1e-3f, $"Tangent not orthogonal to normal at vertex {i}: |dot|={dot}");
                    }
                    checkedTangents++;
                }
            }
        }
        Assert.True(checkedTangents > 0, "Expected at least one TANGENT vertex to be validated.");
    }

    static int NodeIndex(JsonNode g, string name) =>
        Enumerable.Range(0, g["nodes"]!.AsArray().Count).Single(i => g["nodes"]![i]!["name"]?.ToString() == name);

    [Fact]
    public void ComputeTangentsHandlesStandardMirroredAndDegenerateUvs()
    {
        V[] pos = [new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(0, 1, 0)];
        V[] norms = [V.UnitZ, V.UnitZ, V.UnitZ, V.UnitZ];
        int[] idx = [0, 1, 2, 0, 2, 3];

        // Standard right-handed UV quad: T = +X, w = +1
        Vector2[] uvStd = [new(0, 0), new(1, 0), new(1, 1), new(0, 1)];
        var tStd = Export.ComputeTangents(pos, norms, uvStd, idx);
        Assert.Equal(4, tStd.Length);
        foreach (var t in tStd)
        {
            Assert.True(t.X > 0.999f && MathF.Abs(t.Y) < 1e-4f && MathF.Abs(t.Z) < 1e-4f);
            Assert.Equal(1f, t.W);
        }

        // Mirrored UV quad: T = -X, w = -1
        Vector2[] uvMirror = [new(1, 0), new(0, 0), new(0, 1), new(1, 1)];
        var tMirror = Export.ComputeTangents(pos, norms, uvMirror, idx);
        foreach (var t in tMirror)
        {
            Assert.True(t.X < -0.999f && MathF.Abs(t.Y) < 1e-4f && MathF.Abs(t.Z) < 1e-4f);
            Assert.Equal(-1f, t.W);
        }

        // Degenerate/collapsed UV quad: deterministic finite orthonormal fallback, zero NaNs
        Vector2[] uvDegen = [new(0.5f, 0.5f), new(0.5f, 0.5f), new(0.5f, 0.5f), new(0.5f, 0.5f)];
        var tDegen = Export.ComputeTangents(pos, norms, uvDegen, idx);
        foreach (var t in tDegen)
        {
            Assert.True(float.IsFinite(t.X + t.Y + t.Z + t.W));
            V t3 = new(t.X, t.Y, t.Z);
            Assert.InRange(t3.Length(), 0.999f, 1.001f);
            Assert.True(MathF.Abs(V.Dot(t3, V.UnitZ)) < 1e-5f);
            Assert.Equal(1f, MathF.Abs(t.W));
        }
    }

    [Fact]
    public void GlbExportEmitsValidTangentsCapsuleColliderTailAndRespectsSizeBudget()
    {
        var rig = CharacterBuilder.BuildByName("nesemine");
        var scene = new Scene
        {
            Model = "Empty",
            Recipe = "nesemine",
            Springs = rig.Springs,
            Colliders =
            [
                .. rig.Colliders,
                new SpringCollider
                {
                    Bone = "spine",
                    Offset = new(0f, 0.02f, 0f),
                    Tail = new(0f, 0.14f, 0f),
                    Radius = 0.095f
                }
            ]
        };

        byte[] glb = Export.Glb(scene, rig, ExportProfiles.Unreal, groupMaterials: true);
        Assert.True(glb.Length < 5_000_000, $"Expected Nesemine GLB < 5.0 MB, got {glb.Length / 1048576.0:0.00} MB");
        AssertAllTangentsValid(glb);

        var g = Mesh.GltfJson(glb);
        var cols = g["extras"]!["springBones"]!["colliders"]!.AsArray();
        var capsule = cols.FirstOrDefault(c =>
            c!["tail"] != null &&
            string.Equals(c["bone"]?.ToString(), "spine_01", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(capsule);
        var tail = capsule!["tail"]!.AsArray().Select(v => v!.GetValue<float>()).ToArray();
        Assert.Equal(3, tail.Length);
        Assert.Equal(0.14f, tail[1], 1e-4f);
        // Non-capsule sphere colliders omit tail cleanly
        Assert.Contains(cols, c => c!["tail"] == null);
    }

    [Theory]
    [InlineData("nesemine")]
    [InlineData("momo")]
    [InlineData("elise")]
    public void Vrm0AndVrm1ParityExportsCapsulesCenterNodesWingTaperAndValidTangents(string name)
    {
        var rig = CharacterBuilder.BuildByName(name);
        var explicitCapsule = new SpringCollider
        {
            Bone = "spine",
            Offset = new(0.02f, 0.01f, 0.01f),
            Tail = new(0.02f, 0.13f, -0.01f),
            Radius = 0.0417f
        };
        var scene = new Scene
        {
            Model = "Empty",
            Recipe = name,
            Springs = rig.Springs,
            Colliders = [.. rig.Colliders, explicitCapsule]
        };

        // --- VRM 0.x checks ---
        byte[] vrm0Bytes = Export.Vrm(scene, rig, new VrmInfo(name, "Tester"), VrmVersion.Old);
        AssertAllTangentsValid(vrm0Bytes); // FaceBackwards preserves orthonormal VEC4 TANGENTs
        var g0 = Mesh.GltfJson(vrm0Bytes);
        var sec0 = g0["extensions"]!["VRM"]!["secondaryAnimation"]!;
        var colGroups0 = sec0["colliderGroups"]!.AsArray();
        var boneGroups0 = sec0["boneGroups"]!.AsArray();

        // Explicit spine capsule must decompose into 3 evenly spaced VRM 0.x spheres along [Offset, Tail] with mirrored X.
        int spineNode0 = NodeIndex(g0, "spine");
        var spineGroup0 = colGroups0.Single(cg => Rig.Index(cg!["node"]) == spineNode0)!;
        var spineSpheres0 = spineGroup0["colliders"]!.AsArray()
            .Where(c => MathF.Abs(c!["radius"]!.GetValue<float>() - 0.0417f) < 1e-4f)
            .ToList();
        Assert.Equal(3, spineSpheres0.Count);
        float[] expectedYs = [0.01f, 0.07f, 0.13f];
        for (int k = 0; k < 3; k++)
        {
            var off = spineSpheres0[k]!["offset"]!;
            Assert.Equal(-0.02f, off["x"]!.GetValue<float>(), 1e-4f);
            Assert.Equal(expectedYs[k], off["y"]!.GetValue<float>(), 1e-4f);
        }

        // Thigh capsules also discretize into >= 3 spheres per leg in VRM 0.x.
        int lLegNode0 = NodeIndex(g0, "leftUpperLeg");
        var lLegGroup0 = colGroups0.Single(cg => Rig.Index(cg!["node"]) == lLegNode0)!;
        Assert.True(lLegGroup0["colliders"]!.AsArray().Count >= 3);

        int upperChest0 = NodeIndex(g0, "upperChest");
        int hips0 = NodeIndex(g0, "hips");
        var bustGroups0 = boneGroups0.Where(bg => bg!["comment"]!.ToString().Contains("Bust", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.NotEmpty(bustGroups0);
        foreach (var bg in bustGroups0)
        {
            Assert.Equal(upperChest0, Rig.Index(bg!["center"]));
            Assert.Empty(bg["colliderGroups"]!.AsArray()); // No chest colliders on internal bust springs!
        }

        // --- VRM 1.0 checks ---
        byte[] vrm1Bytes = Export.Vrm(scene, rig, new VrmInfo(name, "Tester"), VrmVersion.New);
        AssertAllTangentsValid(vrm1Bytes);
        var g1 = Mesh.GltfJson(vrm1Bytes);
        var sb1 = g1["extensions"]!["VRMC_springBone"]!;
        var cols1 = sb1["colliders"]!.AsArray();
        var colGroups1 = sb1["colliderGroups"]!.AsArray();
        var springs1 = sb1["springs"]!.AsArray();

        // No empty arrays anywhere in VRM 1.0 extensions.
        void AssertNoEmptyArrays(JsonNode? node)
        {
            if (node is JsonArray arr)
            {
                Assert.NotEmpty(arr);
                foreach (var item in arr) AssertNoEmptyArrays(item);
            }
            else if (node is JsonObject obj)
            {
                foreach (var (_, val) in obj) AssertNoEmptyArrays(val);
            }
        }
        AssertNoEmptyArrays(g1["extensions"]);

        // Native VRM 1.0 capsule colliders exist (spine, thighs, upper arms) with VRM 1.0 +Z coordinates.
        var capsules1 = cols1.Where(c => c!["shape"]?["capsule"] != null).ToList();
        Assert.True(capsules1.Count >= 5, $"Expected >= 5 native VRM 1.0 capsule colliders on {name}, got {capsules1.Count}");
        int spineNode1 = NodeIndex(g1, "spine");
        var spineCap1 = capsules1.First(c => Rig.Index(c!["node"]) == spineNode1 && MathF.Abs(c["shape"]!["capsule"]!["radius"]!.GetValue<float>() - 0.0417f) < 1e-4f)!;
        var capData = spineCap1["shape"]!["capsule"]!;
        Assert.Equal(0.02f, capData["offset"]![0]!.GetValue<float>(), 1e-4f);
        Assert.Equal(0.01f, capData["offset"]![1]!.GetValue<float>(), 1e-4f);
        Assert.Equal(0.13f, capData["tail"]![1]!.GetValue<float>(), 1e-4f);
        Assert.Equal(-0.01f, capData["tail"]![2]!.GetValue<float>(), 1e-4f);

        // All spring joint nodes are unique across VRM 1.0 springs.
        var allJointNodes = springs1.SelectMany(sp => sp!["joints"]!.AsArray()).Select(j => Rig.Index(j!["node"])).ToList();
        Assert.Equal(allJointNodes.Count, allJointNodes.Distinct().Count());

        int upperChest1 = NodeIndex(g1, "upperChest");
        int hips1 = NodeIndex(g1, "hips");
        var colGroupNames1 = colGroups1.Select(cg => cg!["name"]!.ToString()).ToList();

        // Bust springs use upperChest center and omit colliderGroups (no chest colliders!).
        var bustSprings1 = springs1.Where(sp => sp!["name"]!.ToString().Contains("Bust", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.NotEmpty(bustSprings1);
        foreach (var sp in bustSprings1)
        {
            Assert.Equal(upperChest1, Rig.Index(sp!["center"]));
            Assert.Null(sp["colliderGroups"]);
        }

        if (name == "nesemine")
        {
            // 3-bone feather wings: upperChest center, progressive root->mid->tip stiffness taper,
            // torso/thigh/arm collider groups WITHOUT chest/upperChest!
            var wingSprings1 = springs1.Where(sp => sp!["name"]!.ToString().StartsWith("wing_", StringComparison.OrdinalIgnoreCase)).ToList();
            Assert.Equal(2, wingSprings1.Count);
            foreach (var ws in wingSprings1)
            {
                Assert.Equal(upperChest1, Rig.Index(ws!["center"]));
                var jArr = ws["joints"]!.AsArray();
                Assert.True(jArr.Count >= 4); // wing_0, wing_1, wing_2, wing_2_end
                float s0 = jArr[0]!["stiffness"]!.GetValue<float>();
                float s1 = jArr[1]!["stiffness"]!.GetValue<float>();
                float s2 = jArr[2]!["stiffness"]!.GetValue<float>();
                Assert.True(s0 > s1 && s1 > s2, $"Expected progressive wing stiffness taper, got {s0} -> {s1} -> {s2}");

                var cgNames = ws["colliderGroups"]!.AsArray().Select(idx => colGroupNames1[Rig.Index(idx)]).ToHashSet();
                Assert.Contains("hips", cgNames);
                Assert.Contains("leftUpperLeg", cgNames);
                Assert.DoesNotContain("chest", cgNames);
                Assert.DoesNotContain("upperChest", cgNames);
            }

            // VRM 0.x wings also have upperChest center and non-empty colliderGroups without chest.
            var wingGroups0 = boneGroups0.Where(bg => bg!["comment"]!.ToString().StartsWith("wing_", StringComparison.OrdinalIgnoreCase)).ToList();
            Assert.Equal(2, wingGroups0.Count);
            Assert.All(wingGroups0, wg =>
            {
                Assert.Equal(upperChest0, Rig.Index(wg!["center"]));
                Assert.NotEmpty(wg["colliderGroups"]!.AsArray());
            });
        }

        if (name == "momo")
        {
            // Shoulder cape: hips center + torso/thigh/arm collider groups in both VRM 0.x and VRM 1.0!
            var cape1 = springs1.Single(sp => sp!["name"]!.ToString().Contains("cape", StringComparison.OrdinalIgnoreCase))!;
            Assert.Equal(hips1, Rig.Index(cape1["center"]));
            var capeCgNames = cape1["colliderGroups"]!.AsArray().Select(idx => colGroupNames1[Rig.Index(idx)]).ToHashSet();
            Assert.Contains("hips", capeCgNames);
            Assert.Contains("chest", capeCgNames);
            Assert.Contains("leftUpperLeg", capeCgNames);

            var capeJoints = cape1["joints"]!.AsArray();
            Assert.True(capeJoints[0]!["stiffness"]!.GetValue<float>() > capeJoints[2]!["stiffness"]!.GetValue<float>());

            var cape0 = boneGroups0.Single(bg => bg!["comment"]!.ToString().Contains("cape", StringComparison.OrdinalIgnoreCase))!;
            Assert.Equal(hips0, Rig.Index(cape0["center"]));
            Assert.NotEmpty(cape0["colliderGroups"]!.AsArray());
        }
    }

    [Fact]
    public void GarmentClearancePushesSunkenOuterShellCleanlyOutsideSkinWithoutNanOrBallooning()
    {
        // Build a synthetic 7x7 planar skin_body grid at z = 0 with outward normal +Z.
        static Surface MakeGrid(string name, Func<float, float, float> zFunc)
        {
            const int N = 7;
            var verts = new V[N * N];
            var norms = new V[N * N];
            var uvs = new Vector2[N * N];
            var indices = new List<int>();
            for (int r = 0; r < N; r++)
            for (int c = 0; c < N; c++)
            {
                float x = (c - 3) * 0.015f;
                float y = 1.0f + (r - 3) * 0.015f;
                float z = zFunc(x, y);
                int i = r * N + c;
                verts[i] = new(x, y, z);
                norms[i] = V.UnitZ;
                uvs[i] = new(c / (float)(N - 1), r / (float)(N - 1));
            }
            for (int r = 0; r < N - 1; r++)
            for (int c = 0; c < N - 1; c++)
            {
                int a = r * N + c, b = a + 1, d = a + N, e = d + 1;
                indices.AddRange([a, b, e, a, e, d]);
            }
            return new Surface
            {
                Name = name,
                Vertices = verts,
                Normals = norms,
                Uv = uvs,
                Indices = indices.ToArray()
            };
        }

        var skin = MakeGrid("skin_body", (_, _) => 0f);
        // Intentionally sink the center of outfit_corset -4mm inside skin_body, while outer ring sits +3.5mm outside.
        var corset = MakeGrid("outfit_corset", (x, y) =>
        {
            float d = MathF.Sqrt(x * x + (y - 1.0f) * (y - 1.0f));
            return d < 0.025f ? -0.004f : 0.0035f;
        });
        // Bikini ties and face_skin must be skipped untouched.
        var ties = MakeGrid("outfit_bikini_ties", (_, _) => -0.002f);
        var face = MakeGrid("face_skin", (_, _) => -0.002f);

        V[] beforeCorset = [.. corset.Vertices];
        V[] beforeTies = [.. ties.Vertices];
        V[] beforeFace = [.. face.Vertices];

        var rig = new Rig("Empty") { Procedural = true };
        rig.Parts.AddRange([skin, corset, ties, face]);

        GarmentClearance.Resolve(rig);

        for (int i = 0; i < corset.Vertices.Length; i++)
        {
            V v = corset.Vertices[i];
            V n = corset.Normals[i];
            Assert.True(float.IsFinite(v.X + v.Y + v.Z), $"Non-finite corset vertex at {i}: {v}");
            Assert.True(float.IsFinite(n.X + n.Y + n.Z), $"Non-finite corset normal at {i}: {n}");
            Assert.InRange(n.Length(), 0.999f, 1.001f);
            // Every previously sunken vertex is now pushed cleanly outside skin_body (>= ~1.8mm).
            Assert.True(v.Z >= 0.0017f, $"Corset vertex {i} still too close/penetrating skin_body: z={v.Z:0.0000}");
            // Max push strictly clamped <= 10mm (no ballooning!).
            float disp = V.Distance(beforeCorset[i], v);
            Assert.True(disp <= 0.0101f, $"Corset vertex {i} ballooned by {disp * 1000f:0.2} mm");
        }

        // Skipped parts are strictly unmodified.
        Assert.Equal(beforeTies, ties.Vertices);
        Assert.Equal(beforeFace, face.Vertices);
    }

    [Fact]
    public void CrossArchetypeShapeBodyAndOutfitSwapProducesCleanFiniteClearedMeshes()
    {
        var session = new Session();
        session.Run("recipe elise");
        session.Run("shape-body preset voluptuous");
        session.Run("outfit-from vesper");

        var outfitParts = session.Rig.Parts.Where(p => p.Name.StartsWith("outfit_", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(outfitParts);
        foreach (var part in outfitParts)
        {
            for (int i = 0; i < part.Vertices.Length; i++)
            {
                V v = part.Vertices[i];
                V n = part.Normals[i];
                Assert.True(float.IsFinite(v.X + v.Y + v.Z), $"{part.Name} non-finite vertex {i}");
                Assert.True(float.IsFinite(n.X + n.Y + n.Z), $"{part.Name} non-finite normal {i}");
            }
        }

        byte[] glb = Export.Glb(session.Scene, session.Rig, ExportProfiles.Neutral, groupMaterials: true);
        Assert.True(glb.Length < 4_500_000, $"Cross-archetype swap GLB exceeded 4.5 MB: {glb.Length / 1048576.0:0.2} MB");
        AssertAllTangentsValid(glb);
    }
}
