using System.Runtime.InteropServices;

namespace Studio.Tests;

[Trait("Category", "Slow")]
public class ProfileIntegrityTests
{
    static Session Load(string recipe)
    {
        var editor = new Session();
        editor.Run("recipe " + recipe);
        return editor;
    }

    static Surface Part(Rig rig, string name) => rig.Parts.Single(p => p.Name == name);

    // Find the seam BEFORE touching the controls. Searching after the edit would
    // silently drop precisely the points that pulled apart.
    static (int Skin, int Mouth)[] Seam(Surface skin, Surface mouth)
    {
        var outer = skin.Indices.Distinct().ToLookup(i => skin.Vertices[i]);
        var pairs = mouth.Indices.Distinct()
            .SelectMany(j => outer[mouth.Vertices[j]].Select(i => (Skin: i, Mouth: j))).ToArray();
        Assert.True(pairs.Length >= 32, $"Only {pairs.Length} shared lip vertices before editing");
        return pairs;
    }

    [Theory]
    [InlineData("celeste")]
    [InlineData("base-male-average")]
    [InlineData("base-male-broad")]
    [InlineData("base-male-slim")]
    public void ProfileEditsKeepTheOriginalSeamClosedInEveryExpression(string recipe)
    {
        var editor = Load(recipe);
        var rig = editor.Rig;
        var skin = Part(rig, "face_skin");
        var mouth = Part(rig, "face_mouth");
        var seam = Seam(skin, mouth);
        int vowel = Array.IndexOf(rig.Expressions, "MTH_A");
        Assert.True(vowel >= 0);
        var rest = skin.Vertices.ToArray();
        var speech = skin.Morphs[vowel].ToArray();

        foreach (string control in new[] { "mouthDepth", "mouthCurve" })
        foreach (int sign in new[] { -1, 1 })
        {
            editor.Run("sculpt-face reset");
            editor.Run($"sculpt-face {control} {sign}");
            Assert.Contains(seam, p => V.Distance(rest[p.Skin], skin.Vertices[p.Skin]) > .0001f);
            // Depth moves the whole cavity rigidly. Curve follows the moving corners.
            if (control == "mouthDepth")
                foreach (var (i, _) in seam) Assert.Equal(speech[i], skin.Morphs[vowel][i]);
            else
                Assert.Contains(seam, p => V.Distance(speech[p.Skin], skin.Morphs[vowel][p.Skin]) > .00001f);
            Assert.Contains(seam, p => skin.Morphs[vowel][p.Skin].Length() > .001f);
            Assert.Equal(rig.Expressions.Length, skin.Morphs.Length);
            Assert.Equal(rig.Expressions.Length, mouth.Morphs.Length);
            foreach (var (i, j) in seam)
            {
                Assert.InRange(V.Distance(skin.Vertices[i], mouth.Vertices[j]), 0, .000001f);
                for (int m = 0; m < rig.Expressions.Length; m++)
                {
                    V a = skin.Vertices[i] + skin.Morphs[m][i];
                    V b = mouth.Vertices[j] + mouth.Morphs[m][j];
                    Assert.True(V.Distance(a, b) <= .000001f,
                        $"{control} {sign}, {rig.Expressions[m]} split lip vertices {i}/{j}");
                }
            }
        }
    }

    [Fact]
    public void SmoothedLipEdgesStayAgainstTheInsideOfTheMouthDuringSpeech()
    {
        var editor = Load("base-male-average");
        var skin = Part(editor.Rig, "face_skin");
        var mouth = Part(editor.Rig, "face_mouth");
        var rim = Seam(skin, mouth).Select(p => p.Mouth).ToHashSet();
        // SkinRefine subdivides the skin twice. Check the extra points between
        // shared endpoints too, since a curved edge can bow away from a straight one.
        var byPoint = skin.Indices.Distinct().ToLookup(i => skin.Vertices[i]);
        var samples = new List<(int Skin, int A, int B)>();
        for (int t = 0; t < mouth.Indices.Length; t += 3)
        for (int k = 0; k < 3; k++)
        {
            int a = mouth.Indices[t + k], b = mouth.Indices[t + (k + 1) % 3];
            if (!rim.Contains(a) || !rim.Contains(b)) continue;
            V left = mouth.Vertices[a], right = mouth.Vertices[b], mid = (left + right) / 2;
            foreach (V point in new[] { (left + mid) / 2, mid, (mid + right) / 2 })
                foreach (int i in byPoint[point]) samples.Add((i, a, b));
        }
        Assert.True(samples.Count >= 32, $"Found only {samples.Count} intermediate lip points");
        editor.Run("sculpt-face mouthWidth 0.6 mouthHeight -0.4 lipFullness 0.5 mouthDepth 1 mouthCurve -1");
        editor.Run("turn head 0 20 0");
        foreach (var pose in new[] { "MTH_A", "MTH_O", "ALL_Joy" })
        {
            editor.Run("face clear");
            editor.Run($"face {pose} 0.8");
            foreach (var (i, a, b) in samples)
            {
                V start = mouth.World[a], edge = mouth.World[b] - start, point = skin.World[i] - start;
                float along = Math.Clamp(V.Dot(point, edge) / Math.Max(edge.LengthSquared(), 1e-16f), 0, 1);
                float gap = (point - along * edge).Length();
                Assert.True(gap <= .0001f, $"{pose}: skin {i} is {gap * 1000:F3} mm off mouth edge {a}-{b}");
            }
        }
    }

    [Theory]
    [InlineData("nyx")]
    [InlineData("base-male-slim")]
    public void RepeatedEditsRestoreTheSameLipsNormalsAndSpeech(string recipe)
    {
        var editor = Load(recipe);
        var parts = new[] { Part(editor.Rig, "face_skin"), Part(editor.Rig, "face_mouth") };
        editor.Run("face mouthOpen 0.7");
        IEnumerable<V[]> Arrays() => parts.SelectMany(p => p.Morphs.Append(p.Vertices).Append(p.Normals)
            .Append(p.Original).Append(p.OriginalNormals).Append(p.World));
        V[][] Snapshot() => Arrays().Select(a => a.ToArray()).ToArray();
        void Check(V[][] expected)
        {
            int n = 0;
            foreach (var array in Arrays())
            {
                Assert.True(expected[n].AsSpan().SequenceEqual(array), $"Drift in face array {n}");
                n++;
            }
            Assert.Equal(expected.Length, n);
        }

        var initial = Snapshot();
        const string edit = "sculpt-face mouthDepth 0.85 mouthCurve -0.65 mouthWidth 0.4 lipFullness 0.7 chinDepth -0.3";
        editor.Run(edit);
        var shaped = Snapshot();
        for (int i = 0; i < 3; i++)
        {
            editor.Run("sculpt-face mouthDepth -1 mouthCurve 1 mouthWidth -1 lipFullness -1 chinDepth 1");
            editor.Run(edit);
            Check(shaped);
        }
        editor.Run("sculpt-face reset");
        Check(initial);
    }

    [Theory]
    [InlineData("celeste")]
    [InlineData("base-male-average")]
    public void ExportKeepsEditedLipPositionsUnitNormalsNormalizedWeightsAndSpeech(string recipe)
    {
        var editor = Load(recipe);
        var skin = Part(editor.Rig, "face_skin");
        var mouth = Part(editor.Rig, "face_mouth");
        var seam = Seam(skin, mouth);
        editor.Run("sculpt-face mouthDepth -0.8 mouthCurve 1 mouthHeight 0.5 lipFullness 0.6");
        byte[] glb = Export.Glb(editor.Scene, editor.Rig);
        var g = Mesh.GltfJson(glb);
        int start = 28 + BitConverter.ToInt32(glb, 12);
        var face = g["meshes"]!.AsArray().Single(m => m!["extras"]?["targetNames"] != null)!;
        var names = face["extras"]!["targetNames"]!.AsArray().Select(n => n!.ToString()).ToArray();
        Assert.Equal(editor.Rig.Expressions, names);

        ReadOnlySpan<T> Data<T>(JsonNode field) where T : struct
        {
            var view = g["bufferViews"]![field["bufferView"]!.GetValue<int>()]!;
            int offset = field["byteOffset"]?.GetValue<int>() ?? 0;
            int at = start + (view["byteOffset"]?.GetValue<int>() ?? 0) + offset;
            return MemoryMarshal.Cast<byte, T>(glb.AsSpan(at, view["byteLength"]!.GetValue<int>() - offset));
        }
        JsonNode Accessor(JsonNode index) => g["accessors"]![index.GetValue<int>()]!;
        V[] Deltas(JsonNode target)
        {
            var acc = Accessor(target["POSITION"]!);
            if (acc["sparse"] is not { } sparse) return Data<V>(acc).ToArray();
            var result = new V[acc["count"]!.GetValue<int>()];
            var indices = sparse["indices"]!;
            var values = Data<V>(sparse["values"]!);
            int count = sparse["count"]!.GetValue<int>();
            if (indices["componentType"]!.GetValue<int>() == 5123)
            {
                var ids = Data<ushort>(indices);
                for (int k = 0; k < count; k++) result[ids[k]] = values[k];
            }
            else
            {
                Assert.Equal(5125, indices["componentType"]!.GetValue<int>());
                var ids = Data<int>(indices);
                for (int k = 0; k < count; k++) result[ids[k]] = values[k];
            }
            return result;
        }

        // Individual materials preserve the source vertex indices.
        foreach (var part in new[] { skin, mouth })
        {
            var primitive = face["primitives"]!.AsArray().Single(p =>
                g["materials"]![p!["material"]!.GetValue<int>()]!["name"]!.ToString() == part.Name)!;
            var attrs = primitive["attributes"]!;
            var points = Data<V>(Accessor(attrs["POSITION"]!));
            var normals = Data<V>(Accessor(attrs["NORMAL"]!));
            var weights = Data<Vector4>(Accessor(attrs["WEIGHTS_0"]!));
            foreach (int i in part.Indices.Distinct())
            {
                Assert.Equal(part.Vertices[i], points[i]);
                Assert.Equal(part.Normals[i], normals[i]);
                Assert.InRange(normals[i].Length(), .99f, 1.01f);
                Assert.InRange(Vector4.Dot(weights[i], Vector4.One), .99999f, 1.00001f);
            }
            foreach (string pose in new[] { "MTH_A", "MTH_O", "ALL_Joy" })
            {
                int m = Array.IndexOf(names, pose);
                Assert.True(m >= 0);
                var delta = Deltas(primitive["targets"]![m]!);
                foreach (var pair in seam)
                {
                    int i = part == skin ? pair.Skin : pair.Mouth;
                    // The sparse writer omits movement up to 0.01 mm.
                    Assert.InRange(V.Distance(skin.Vertices[pair.Skin] + skin.Morphs[m][pair.Skin],
                        points[i] + delta[i]), 0, .000011f);
                }
            }
        }
    }
}
