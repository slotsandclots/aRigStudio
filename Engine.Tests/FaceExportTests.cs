using System.Runtime.InteropServices;

namespace Studio.Tests;

[Trait("Category", "Slow")]
public class FaceExportTests
{
    [Fact]
    public void VrmLeavesMotionForLiveTrackingAndKeepsTheEditorsClips()
    {
        var scene = new Scene { Model = "Empty", Recipe = "vesper" };
        var rig = scene.BuildRig();
        rig.Update(scene);
        FacialMotion.Add(scene, rig, "blink", 1);
        rig.Update(scene);
        FacialMotion.Example(scene, rig);
        scene.Seek(37);
        rig.Update(scene);
        string before = scene.Pack();
        var expressions = rig.Expressions.ToArray();

        var avatar = Mesh.GltfJson(Export.Vrm(scene, rig, new VrmInfo("Face study", "Tester")));

        Assert.Null(avatar["animations"]);
        Assert.Equal(before, scene.Pack());
        Assert.Equal(expressions, rig.Expressions);
        var groups = avatar["extensions"]!["VRM"]!["blendShapeMaster"]!["blendShapeGroups"]!.AsArray();
        foreach (var (preset, name) in new[] { ("blink", "EYE_Close"), ("blink_l", "EYE_Close_L"), ("blink_r", "EYE_Close_R") })
        {
            var group = groups.Single(c => c!["presetName"]!.ToString() == preset)!;
            var bind = Assert.Single(group["binds"]!.AsArray())!;
            var mesh = avatar["meshes"]![bind["mesh"]!.GetValue<int>()]!;
            Assert.Equal(name, mesh["extras"]!["targetNames"]![bind["index"]!.GetValue<int>()]!.ToString());
        }
    }

    [Theory]
    [InlineData("Mira", "neutral")]
    [InlineData("Mira", "unity")]
    [InlineData("Mira", "unreal")]
    [InlineData("vesper", "neutral")]
    [InlineData("vesper", "unity")]
    [InlineData("vesper", "unreal")]
    public void GlbKeepsGesturesAndBodyMotionAlongsideTheLoopingExample(string model, string target)
    {
        var scene = model == "Mira" ? new Scene { Model = model } : new Scene { Model = "Empty", Recipe = model };
        var rig = scene.BuildRig();
        scene.Clip = "Moving portrait";
        scene.End = 128;
        scene.Key(0);
        scene.Values["t/hips/x"] = .18f;
        scene.Values["r/head/y"] = -25;
        scene.Key(scene.End);
        scene.SetEase(0, Easing.Smooth);
        var baseline = Scene.Read(scene.Pack());

        foreach (var (start, cue) in new[] { (2, "blink"), (10, "smile"), (44, "glance-left"),
                     (70, "glance-right"), (96, "wink-left"), (111, "wink-right") })
        {
            scene.Seek(start);
            rig.Update(scene);
            FacialMotion.Add(scene, rig, cue, .8f);
        }

        // Keep an independent reference before the example moves this clip into storage.
        var original = Scene.Read(scene.Pack());
        rig.Update(scene);
        FacialMotion.Example(scene, rig);
        Assert.Equal(120, scene.End);
        Assert.Equal(Enumerable.Range(0, 121), scene.Keys.Keys);
        Assert.Equal(2, scene.ClipCount);
        scene.Seek(37);
        rig.Update(scene);
        var profile = ExportProfiles.Find(target);
        byte[] glb = Export.Glb(scene, rig, profile, groupMaterials: rig.Procedural && profile.MergeMaterials);
        var g = Mesh.GltfJson(glb);
        Assert.Equal(2, g["animations"]!.AsArray().Count);
        CheckClip(original, baseline);
        CheckClip(scene, null);

        void CheckClip(Scene expected, Scene? body)
        {
            var animation = g["animations"]!.AsArray().Single(a => a!["name"]!.ToString() == expected.Clip)!;
            int frames = expected.End + 1;
            var nodes = g["nodes"]!.AsArray();
            var channels = animation["channels"]!.AsArray();
            JsonNode Node(JsonNode channel) => nodes[channel["target"]!["node"]!.GetValue<int>()]!;
            JsonNode Bone(string bone, string path) => channels.Single(c =>
                c!["target"]!["path"]!.ToString() == path && Node(c)["name"]!.ToString() == profile.Name(bone))!;
            float[] Samples(JsonNode channel, string type, int width)
            {
                var sampler = animation["samplers"]![channel["sampler"]!.GetValue<int>()]!;
                var times = Read(sampler["input"]!, "SCALAR", frames, frames);
                for (int i = 0; i < frames; i++) Assert.Equal((float)i / Scene.Fps, times[i]);
                return Read(sampler["output"]!, type, type == "SCALAR" ? frames * width : frames, width * frames);
            }

            var face = channels.Single(c => c!["target"]!["path"]!.ToString() == "weights")!;
            if (profile.OneMesh)
                Assert.Same(Assert.Single(nodes, n => n!["skin"] != null), Node(face));
            var mesh = g["meshes"]![Node(face)["mesh"]!.GetValue<int>()]!;
            var names = mesh["extras"]!["targetNames"]!.AsArray().Select(n => n!.ToString()).ToArray();
            Assert.Equal(rig.Expressions, names);
            foreach (var primitive in mesh["primitives"]!.AsArray())
                Assert.Equal(names.Length, primitive!["targets"]!.AsArray().Count);
            var weights = Samples(face, "SCALAR", names.Length);
            var turns = Samples(Bone("head", "rotation"), "VEC4", 4);
            // Glances move the eye bones independently of the facial shape weights.
            var rotations = new[] { "leftEye", "rightEye" }
                .ToDictionary(bone => bone, bone => Samples(Bone(bone, "rotation"), "VEC4", 4));
            if (body == null) rotations["chest"] = Samples(Bone("chest", "rotation"), "VEC4", 4);
            var hips = body == null ? null : Samples(Bone("hips", "translation"), "VEC3", 3);
            var offset = rig.Base.Single(b => b.Name == "hips").Offset;
            foreach (int i in Enumerable.Range(0, frames))
            {
                expected.Seek(i);
                body?.Seek(i);
                Assert.True(weights.AsSpan(i * names.Length, names.Length).SequenceEqual(rig.Face(expected)),
                    $"Wrong facial weights in {expected.Clip} at frame {i}");
                void CheckRotation(string bone, float[] samples, Scene reference)
                {
                    int k = 4 * i;
                    var q = new Quaternion(samples[k], samples[k + 1], samples[k + 2], samples[k + 3]);
                    Assert.InRange(q.Length(), .99999f, 1.00001f);
                    Assert.True(MathF.Abs(Quaternion.Dot(q, reference.Rotation(bone))) > .999999f,
                        $"Wrong {bone} rotation in {expected.Clip} at frame {i}");
                }
                CheckRotation("head", turns, body ?? expected);
                foreach (var (bone, samples) in rotations) CheckRotation(bone, samples, expected);
                if (hips != null)
                    Assert.True(V.Distance(new V(hips.AsSpan(3 * i, 3)), offset + body!.Move("hips")) < .00001f,
                        $"Gesture changed hip motion at frame {i}");
            }

            float Peak(string name, int start, int end)
            {
                int slot = Array.IndexOf(names, name);
                Assert.True(slot >= 0, $"Missing face target {name}");
                return Enumerable.Range(start, end - start + 1).Max(i => weights[i * names.Length + slot]);
            }
            if (body != null)
            {
                Assert.True(Peak("EYE_Close", 2, 8) > 0);
                Assert.True(Peak("MTH_Up", 10, 42) > 0);
                Assert.True(Peak("EYE_Close_L", 96, 109) > 0);
                Assert.True(Peak("EYE_Close_R", 111, 124) > 0);
            }
            else
            {
                Assert.True(Peak("EYE_Close", 0, 120) > 0);
                Assert.True(Peak("MTH_Up", 0, 120) > 0);
                Assert.Contains(Enumerable.Range(1, 120), i => MathF.Abs(turns[4 * i + 1] - turns[1]) > .001f);
                Assert.Equal(turns[..4], turns[^4..]);
                foreach (var samples in rotations.Values) Assert.Equal(samples[..4], samples[^4..]);
                Assert.Equal(weights[..names.Length], weights[^names.Length..]);
            }
        }

        float[] Read(JsonNode index, string type, int count, int floats)
        {
            var accessor = g["accessors"]![index.GetValue<int>()]!;
            Assert.Equal(5126, accessor["componentType"]!.GetValue<int>());
            Assert.Equal(type, accessor["type"]!.ToString());
            Assert.Equal(count, accessor["count"]!.GetValue<int>());
            var view = g["bufferViews"]![accessor["bufferView"]!.GetValue<int>()]!;
            int offset = accessor["byteOffset"]?.GetValue<int>() ?? 0;
            Assert.True(offset + floats * sizeof(float) <= view["byteLength"]!.GetValue<int>());
            int start = 28 + BitConverter.ToInt32(glb, 12) + (view["byteOffset"]?.GetValue<int>() ?? 0) + offset;
            return MemoryMarshal.Cast<byte, float>(glb.AsSpan(start, floats * sizeof(float))).ToArray();
        }
    }
}
