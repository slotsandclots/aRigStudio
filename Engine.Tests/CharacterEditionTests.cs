using System.Runtime.InteropServices;

namespace Studio.Tests;

[Trait("Category", "Slow")]
public class CharacterEditionTests
{
    [Theory]
    [InlineData("celeste-studio")]
    [InlineData("lyra-studio")]
    [InlineData("vesper-studio")]
    [InlineData("nyx-studio")]
    public void EditionKeepsBlinkSmileAndSpeechThroughSaveAndGlb(string name)
    {
        var scene = new Scene { Model = "Empty", Recipe = name, End = 50 };
        var rig = scene.BuildRig();
        Assert.Equal(name, scene.Design!.Name);
        Assert.True(rig.Procedural);
        Assert.Equal(56, rig.Expressions.Length);
        Assert.Equal(56, rig.Expressions.Distinct().Count());

        // Give the motion reader a moving skeleton alongside the face-only gestures.
        scene.Key(0);
        scene.Values["r/leftUpperArm/z"] = -45;
        scene.Key(scene.End);
        scene.Seek(0);
        FacialMotion.Add(scene, rig, "blink", 1);
        scene.Seek(6);
        FacialMotion.Add(scene, rig, "smile", 1);
        scene.Seek(38);
        LipSync.Cues(scene, rig, "0:- 2:A 4:I 6:U 8:E 10:O 12:-", 1);

        var saved = Scene.Read(scene.Pack());
        Assert.NotNull(saved.Design);
        Assert.True(scene.SameCharacter(saved));
        Assert.Equal(name, saved.Recipe);
        CheckGestures(saved, rig);
        CheckRig(rig);
        CheckExport(saved, rig);
    }

    static void CheckGestures(Scene scene, Rig rig)
    {
        void Pose(int frame)
        {
            scene.Seek(frame);
            rig.Update(scene);
        }

        Pose(0);
        var lids = rig.Parts.Single(p => p.Name == "face_eyeline");
        var skin = rig.Parts.Single(p => p.Name == "face_skin");
        var mouth = rig.Parts.Single(p => p.Name == "face_mouth");
        var lining = mouth.Indices.Select(i => mouth.Vertices[i]).ToHashSet();
        var lips = skin.Indices.Distinct().Where(i => lining.Contains(skin.Vertices[i])).ToArray();
        Assert.NotEmpty(lips);
        var neutral = skin.World.ToArray();
        var open = lids.World.ToArray();
        float Gap() => lips.Max(i => skin.World[i].Y) - lips.Min(i => skin.World[i].Y);
        float restGap = Gap();

        Pose(2);
        foreach (int side in new[] { -1, 1 })
            Assert.Contains(lids.Indices, i => side * open[i].X > 0 && open[i].Y - lids.World[i].Y > .002f);
        Pose(6);
        Assert.True(open.AsSpan().SequenceEqual(lids.World), "The blink did not reopen.");

        Pose(20);
        foreach (int corner in new[] { lips.MinBy(i => neutral[i].X), lips.MaxBy(i => neutral[i].X) })
            Assert.True(skin.World[corner].Y > neutral[corner].Y + .0005f, "The smile did not raise both lip corners.");

        for (int k = 0; k < 5; k++)
        {
            Pose(40 + k * 2);
            string target = "MTH_" + "AIUEO"[k];
            Assert.Equal(1f, scene.Get("f/" + target));
            Assert.True(lips.Any(i => V.Distance(skin.World[i], neutral[i]) > .001f), $"{target} did not move the lips.");
            if (target == "MTH_A") Assert.True(Gap() > restGap + .005f, "A did not open the mouth.");
        }
        Pose(scene.End);
        Assert.True(neutral.AsSpan().SequenceEqual(skin.World), "The face did not return to rest.");
    }

    static void CheckRig(Rig rig)
    {
        var bones = rig.Base.Select(b => b.Name).ToHashSet();
        Assert.True(bones.Count > 55, "Expected spring bones in addition to the VRoid skeleton.");
        Assert.Equal(rig.Base.Count, bones.Count);
        foreach (string name in new[] { "root", "hips", "head", "leftEye", "rightEye", "leftHand", "rightHand", "leftFoot", "rightFoot" })
            Assert.Contains(name, bones);
        Assert.NotEmpty(rig.Springs);
        foreach (var chain in rig.Springs)
        {
            Assert.NotEmpty(chain.Bones);
            Assert.All(chain.Bones, b => Assert.Contains(b, bones));
        }

        static bool Finite(V v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
        foreach (var p in rig.Parts)
        {
            int n = p.Vertices.Length;
            Assert.Equal(n, p.Normals.Length);
            Assert.Equal(n, p.World.Length);
            Assert.Equal(n, p.Directions.Length);
            Assert.Equal(4 * n, p.Weights.Length);
            Assert.Equal(4 * n, p.Bones.Length);
            for (int i = 0; i < n; i++)
            {
                if (!Finite(p.Vertices[i]) || !Finite(p.Normals[i]) || !Finite(p.World[i]) || !Finite(p.Directions[i]))
                    Assert.Fail($"{p.Name} vertex {i} has a non-finite position or normal.");
                float sum = 0;
                for (int j = 4 * i; j < 4 * i + 4; j++)
                {
                    if (p.Bones[j] >= bones.Count || !float.IsFinite(p.Weights[j]) || p.Weights[j] < 0)
                        Assert.Fail($"{p.Name} vertex {i} has an invalid joint or weight.");
                    sum += p.Weights[j];
                }
                if (MathF.Abs(sum - 1) > .005f) Assert.Fail($"{p.Name} vertex {i} weights sum to {sum}.");
            }
            if (p.Morphs.Length == 0) continue;
            Assert.Equal(rig.Expressions.Length, p.Morphs.Length);
            foreach (var deltas in p.Morphs)
            {
                Assert.Equal(n, deltas.Length);
                foreach (var delta in deltas)
                    if (!Finite(delta)) Assert.Fail($"{p.Name} has a non-finite expression offset.");
            }
        }
    }

    static void CheckExport(Scene scene, Rig rig)
    {
        var glb = Export.Glb(scene, rig);
        var g = Mesh.GltfJson(glb);
        var joints = Assert.Single(g["skins"]!.AsArray())!["joints"]!.AsArray();
        Assert.Equal(rig.Base.Select(b => b.Name), joints.Select(j => g["nodes"]![(int)j!]!["name"]!.ToString()));
        var face = Assert.Single(g["meshes"]!.AsArray(), m => m!["extras"]?["targetNames"] != null)!;
        var names = face["extras"]!["targetNames"]!.AsArray().Select(n => n!.ToString()).ToArray();
        Assert.Equal(rig.Expressions, names);
        Assert.Equal(names.Length, face["weights"]!.AsArray().Count);
        var parts = rig.Parts.Where(p => p.Morphs.Length > 0 && p.Indices.Length >= 3).ToDictionary(p => p.Name);
        foreach (var primitive in face["primitives"]!.AsArray())
        {
            string material = g["materials"]![(int)primitive!["material"]!]!["name"]!.ToString();
            Assert.True(parts.Remove(material, out var part), $"Unexpected face material {material}.");
            var targets = primitive["targets"]!.AsArray();
            Assert.Equal(names.Length, targets.Count);
            int count = (int)g["accessors"]![(int)primitive["attributes"]!["POSITION"]!]!["count"]!;
            Assert.Equal(part.Vertices.Length, count);
            var offsets = new V[count];
            for (int k = 0; k < names.Length; k++)
            {
                ReadOffsets(glb, g, g["accessors"]![(int)targets[k]!["POSITION"]!]!, offsets);
                // The exporter omits offsets up to 0.01 mm when storing a sparse shape.
                for (int i = 0; i < count; i++)
                    if (!(V.DistanceSquared(offsets[i], part.Morphs[k][i]) <= 1e-10f))
                        Assert.Fail($"{material} {names[k]} changed at vertex {i} in the GLB.");
            }
        }
        Assert.Empty(parts);

        var file = MotionGltf.Read(glb, null);
        file.Check();
        var take = Assert.Single(file.Takes);
        Assert.False(take.FaceDamaged);
        var tracks = take.Face.ToDictionary(t => t.Name);
        foreach (string target in new[] { "EYE_Close", "MTH_Up", "MTH_Joy", "MTH_A", "MTH_I", "MTH_U", "MTH_E", "MTH_O" })
            Assert.Contains(target, tracks.Keys);
        for (int frame = 0; frame <= scene.End; frame++)
        {
            scene.Seek(frame);
            var expected = rig.Face(scene);
            for (int i = 0; i < names.Length; i++)
            {
                float actual = tracks.TryGetValue(names[i], out var track) ? track.At((float)frame / Scene.Fps) : 0;
                Assert.Equal(expected[i], actual, .00001f);
            }
        }
    }

    // The default GLB export writes either a dense array or just the vertices that move.
    static void ReadOffsets(byte[] glb, JsonNode g, JsonNode accessor, V[] offsets)
    {
        Assert.Equal(offsets.Length, (int)accessor["count"]!);
        Assert.Equal("VEC3", accessor["type"]!.ToString());
        Assert.Equal(5126, (int)accessor["componentType"]!);
        int bin = 28 + BitConverter.ToInt32(glb, 12);
        ReadOnlySpan<byte> Data(JsonNode field)
        {
            var view = g["bufferViews"]![(int)field["bufferView"]!]!;
            return glb.AsSpan(bin + ((int?)view["byteOffset"] ?? 0), (int)view["byteLength"]!)
                      .Slice((int?)field["byteOffset"] ?? 0);
        }
        if (accessor["bufferView"] == null) Array.Clear(offsets);
        else MemoryMarshal.Cast<byte, V>(Data(accessor))[..offsets.Length].CopyTo(offsets);
        if (accessor["sparse"] is not { } sparse) return;
        var indices = sparse["indices"]!;
        var ids = Data(indices);
        int type = (int)indices["componentType"]!;
        Assert.True(type is 5123 or 5125);
        var moves = MemoryMarshal.Cast<byte, V>(Data(sparse["values"]!));
        int count = (int)sparse["count"]!;
        for (int i = 0; i < count; i++)
        {
            int vertex = type == 5123 ? BitConverter.ToUInt16(ids[(2 * i)..]) : BitConverter.ToInt32(ids[(4 * i)..]);
            offsets[vertex] = moves[i];
        }
    }
}
