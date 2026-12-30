namespace Studio.Tests;

[Trait("Category", "Slow")]
public class SeatedSkirtTests
{
    [Theory]
    [InlineData("vesper")]
    [InlineData("vesper-studio")]
    public void VesperSitsWithoutChangingTheOutfitOrLegPose(string recipe)
    {
        var editor = new Session();
        editor.Run("recipe " + recipe);
        var rig = editor.Rig;
        var scene = editor.Scene;
        scene.End = 24;
        var skirt = rig.Parts.Single(p => p.Name == "outfit_skirt");
        var lining = rig.Parts.Single(p => p.Name == "outfit_skirt_lining");
        var skin = rig.Parts.Single(p => p.Name == "skin_body");
        var under = rig.Parts.Where(p => p.Name is "skin_body" or "outfit_under_shorts" or
            "acc_thigh_garter" or "acc_garter_gems" or "acc_garter_metal").ToArray();
        Assert.Equal(5, under.Length);

        editor.Run("key 0");
        var standing = skirt.World.ToArray();
        editor.Run("frame 24");
        editor.Run("pose seated");
        var seated = skin.World.ToArray();
        // The stock seated pose originally cut through 130 outer skirt triangles here.

        // Only the five front roots move. Their children carry the hem and lining.
        string[] joints = ["skirt_00_0", "skirt_01_0", "skirt_02_0", "skirt_10_0", "skirt_11_0"];

        for (int frame = 0; frame <= scene.End; frame++)
        {
            scene.Seek(frame);
            rig.Update(scene);
            if (frame == 0) Assert.Equal(standing, skirt.World);
            CheckLining(skirt, lining, frame);
            foreach (var cloth in new[] { skirt, lining })
            {
                int count = Crossings(cloth, under);
                Assert.True(count == 0, $"{count} triangles of {cloth.Name} crossed the body, shorts or garter at frame {frame}.");
            }
        }
        Assert.Equal(seated, skin.World);

        var glb = Mesh.GltfJson(Export.Glb(scene, rig));
        var nodes = glb["nodes"]!.AsArray();
        var rotations = glb["animations"]![0]!["channels"]!.AsArray().Select(c => c!["target"]!)
            .Where(t => t["path"]!.ToString() == "rotation")
            .Select(t => nodes[t["node"]!.GetValue<int>()]!["name"]!.ToString()).ToHashSet();
        foreach (string joint in joints) Assert.Contains(joint, rotations);
    }

    // Compare the side of each cloth triangle facing its corresponding lining at rest and in motion.
    static void CheckLining(Surface cloth, Surface lining, int frame)
    {
        for (int i = 0; i < cloth.Indices.Length; i += 3)
        {
            int a = cloth.Indices[i], b = cloth.Indices[i + 1], c = cloth.Indices[i + 2];
            float Side(V[] outer, V[] inner)
            {
                V normal = V.Cross(outer[b] - outer[a], outer[c] - outer[a]);
                return V.Dot(normal, (outer[a] - inner[a]) + (outer[b] - inner[b]) + (outer[c] - inner[c]));
            }
            Assert.True(Side(cloth.Vertices, lining.Vertices) * Side(cloth.World, lining.World) > 0,
                $"Lining reversed at triangle {i / 3} on frame {frame}.");
        }
    }

    // Count each crossed cloth triangle once. Group by height to skip distant faces.
    static int Crossings(Surface cloth, Surface[] under)
    {
        static IEnumerable<int> Bands(Triangle t)
        {
            for (int i = (int)MathF.Floor(t.Low.Y / .025f); i <= (int)MathF.Floor(t.High.Y / .025f); i++)
                yield return i;
        }
        var byHeight = under.SelectMany(Faces).SelectMany(t => Bands(t), (t, band) => (band, t))
            .ToLookup(pair => pair.band, pair => pair.t);
        return Faces(cloth).Count(face => Bands(face).Any(band => byHeight[band].Any(other => face.Cuts(other))));
    }

    static IEnumerable<Triangle> Faces(Surface part)
    {
        V Point(int i) => part.World[part.Indices[i]];
        for (int i = 0; i < part.Indices.Length; i += 3)
            yield return new(Point(i), Point(i + 1), Point(i + 2));
    }

    readonly record struct Triangle(V A, V B, V C)
    {
        public readonly V Low = V.Min(A, V.Min(B, C)), High = V.Max(A, V.Max(B, C));

        // Test edges in both directions so a thigh cutting between cloth vertices still counts.
        public bool Cuts(in Triangle other)
        {
            if (Low.X > other.High.X || Low.Y > other.High.Y || Low.Z > other.High.Z ||
                High.X < other.Low.X || High.Y < other.Low.Y || High.Z < other.Low.Z) return false;
            return other.Hits(A, B) || other.Hits(B, C) || other.Hits(C, A)
                || Hits(other.A, other.B) || Hits(other.B, other.C) || Hits(other.C, other.A);
        }

        bool Hits(V start, V end)
        {
            V direction = end - start, ab = B - A, ac = C - A;
            V h = V.Cross(direction, ac);
            float det = V.Dot(ab, h);
            if (MathF.Abs(det) < 1e-12f) return false;
            V offset = start - A, k = V.Cross(offset, ab);
            float u = V.Dot(offset, h) / det, v = V.Dot(direction, k) / det;
            float t = V.Dot(ac, k) / det;
            return u >= 0 && v >= 0 && u + v <= 1 && t > 0 && t < 1;
        }
    }
}
