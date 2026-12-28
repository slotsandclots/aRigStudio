using System.Numerics;

namespace Studio.Tests;

public class BugFixRegressionTests
{
    static float SignedVolume(Surface s)
    {
        double vol = 0;
        for (int i = 0; i + 2 < s.Indices.Length; i += 3)
        {
            V a = s.Vertices[s.Indices[i]];
            V b = s.Vertices[s.Indices[i + 1]];
            V c = s.Vertices[s.Indices[i + 2]];
            vol += V.Dot(a, V.Cross(b, c)) / 6.0;
        }
        return (float)vol;
    }

    static bool HasOnlyTwoFaceManifoldEdges(Prop p)
    {
        var counts = new Dictionary<(int, int), int>();
        foreach (var f in p.Faces)
            for (int k = 0; k < f.Length; k++)
            {
                int a = f[k], b = f[(k + 1) % f.Length];
                var key = a < b ? (a, b) : (b, a);
                counts[key] = counts.GetValueOrDefault(key) + 1;
            }
        return counts.Values.All(c => c == 2);
    }

    [Fact]
    public void LoopCutWithOffCenterSlideProducesStraightLoopAndAlignedUvs()
    {
        var cube = Prop.Primitive("Cube");
        cube.UnwrapUvs("box");
        int cutCount = cube.LoopCut(0, edgeLocalIdx: 0, slide: 0.25f);
        Assert.Equal(4, cutCount);
        Assert.True(HasOnlyTwoFaceManifoldEdges(cube));

        // All newly created vertices along the cut ring must share the exact same cut-axis coordinate (not zig-zagging between 0.25 and 0.75!)
        var newPts = cube.Points.Skip(8).ToArray();
        Assert.Equal(4, newPts.Length);
        float spanX = newPts.Max(v => v.X) - newPts.Min(v => v.X);
        float spanY = newPts.Max(v => v.Y) - newPts.Min(v => v.Y);
        float spanZ = newPts.Max(v => v.Z) - newPts.Min(v => v.Z);
        float minSpan = MathF.Min(spanX, MathF.Min(spanY, spanZ));
        Assert.True(minSpan < 1e-4f, $"Off-center loop cut zig-zagged diagonally (spans: {spanX:F3}, {spanY:F3}, {spanZ:F3})");

        Assert.NotNull(cube.FaceUvs);
        Assert.Equal(cube.Faces.Count, cube.FaceUvs!.Count);
    }

    [Fact]
    public void ExtrudeFacesCheckerboardSplitsIntoSeparateEdgeConnectedRegions()
    {
        var cube = Prop.Primitive("Cube");
        cube.Subdivide(); // 24 quads; pick two faces sharing only a single corner vertex
        int f0 = 0;
        int fDiag = -1;
        for (int i = 1; i < cube.Faces.Count; i++)
        {
            int sharedVerts = cube.Faces[f0].Intersect(cube.Faces[i]).Count();
            if (sharedVerts == 1) { fDiag = i; break; }
        }
        Assert.True(fDiag >= 0, "Expected to find a diagonally-adjacent face sharing 1 vertex.");

        var regions = cube.Regions([f0, fDiag]);
        Assert.Equal(2, regions.Count);

        cube.ExtrudeFaces([f0, fDiag], 0.1f);
        Assert.True(HasOnlyTwoFaceManifoldEdges(cube), "Checkerboard extrude must remain strictly 2-manifold.");
    }

    [Fact]
    public void SubdividePreservesFaceUvsOnConcaveFace()
    {
        // Closed L-shaped extruded prism has concave top and bottom faces
        var p = new Prop
        {
            Points =
            [
                new(0, 0, 0), new(2, 0, 0), new(2, 0, 1), new(1, 0, 1), new(1, 0, 2), new(0, 0, 2),
                new(0, 1, 0), new(2, 1, 0), new(2, 1, 1), new(1, 1, 1), new(1, 1, 2), new(0, 1, 2)
            ],
            Faces =
            [
                [0, 1, 2, 3, 4, 5],
                [6, 11, 10, 9, 8, 7],
                [0, 6, 7, 1], [1, 7, 8, 2], [2, 8, 9, 3], [3, 9, 10, 4], [4, 10, 11, 5], [5, 11, 6, 0]
            ]
        };
        p.InitTexturePaint(64, 0xCC8844, "box");
        p.Subdivide();

        Assert.NotNull(p.FaceUvs);
        Assert.Equal(p.Faces.Count, p.FaceUvs!.Count);
        Assert.True(p.HasPaintTexture);
    }

    [Fact]
    public void SculptSymmetryRespectsMaskedPartnerVertex()
    {
        var cube = Prop.Primitive("Cube");
        cube.Subdivide();
        var mask = cube.EnsureMask();
        for (int i = 0; i < cube.Points.Count; i++)
            if (cube.Points[i].X < -0.05f) mask[i] = 1f;

        var before = cube.Points.ToArray();
        V target = cube.Points.First(v => v.X > 0.05f);
        SculptEngine.ApplyDab(cube, target, new V(0.15f, 0.1f, 0f), "Grab", 0.35f, 0.8f, symmetry: true);

        for (int i = 0; i < cube.Points.Count; i++)
        {
            if (mask[i] >= 0.99f)
                Assert.Equal(before[i], cube.Points[i]);
        }
    }

    [Fact]
    public void CylindricalAndSphericalUnwrapKeepSeamTrianglesNonDegenerate()
    {
        foreach (string mode in new[] { "cylindrical", "spherical" })
        {
            var p = Prop.Primitive("Cube");
            p.Subdivide();
            p.UnwrapUvs(mode);
            Assert.NotNull(p.FaceUvs);
            int zeroArea = 0;
            foreach (var fuv in p.FaceUvs!)
            {
                float area = 0f;
                for (int k = 1; k + 1 < fuv.Length; k++)
                {
                    var e1 = fuv[k] - fuv[0];
                    var e2 = fuv[k + 1] - fuv[0];
                    area += MathF.Abs(e1.X * e2.Y - e1.Y * e2.X) * 0.5f;
                }
                if (area < 1e-6f) zeroArea++;
            }
            Assert.Equal(0, zeroArea);
        }
    }

    [Fact]
    public void PngReadRejectsIntegerOverflowChunkLength()
    {
        // Valid 1x1 PNG header followed by an IDAT chunk claiming length 0x7FFFFFF8 (signed overflow on at + 12 + length)
        byte[] valid = Png.Write([unchecked((int)0xFFFF0000)], 1, 1);
        byte[] bad = (byte[])valid.Clone();
        // IHDR is 8 + 12 + 13 = 33 bytes; next chunk starts at offset 33
        bad[33] = 0x7F; bad[34] = 0xFF; bad[35] = 0xFF; bad[36] = 0xF8;
        Assert.Throws<InvalidDataException>(() => Png.Read(bad));
    }

    [Fact]
    public void SceneReadRejectsNullCollectionsAndCyclicJoints()
    {
        Assert.Throws<InvalidDataException>(() => Scene.Read("""{"Format":4,"Model":"Empty","Props":null}"""));
        Assert.Throws<InvalidDataException>(() => Scene.Read("""{"Format":4,"Model":"Empty","Joints":[{"Name":"a","Parent":"b","Offset":{"X":0,"Y":0,"Z":0}},{"Name":"b","Parent":"a","Offset":{"X":0,"Y":0,"Z":0}}]}"""));
    }

    [Fact]
    public void BacklitAnimeShaderNeverProducesNaN()
    {
        var rs = new RenderSettings();
        var light = AnimeShader.GetLight(LightPreset.Studio);
        var mat = new AnimeShader.PreparedMaterial(new MaterialStyle { Specular = 0.9f, Clearcoat = 0.8f, Metallic = 0.5f }, "outfit_bodysuit");
        V exactBacklightView = -light.KeyDir;
        V n = V.Normalize(new V(0.2f, 0.3f, 0.9f));

        V col = AnimeShader.ShadeColor(RenderLook.Anime, new V(0.25f, 0.15f, 0.40f), n, exactBacklightView, new Vector2(0.5f, 0.5f), mat, light, rs, out V bloom);
        Assert.True(float.IsFinite(col.X + col.Y + col.Z), $"Expected finite color on exact backlight, got {col}");
        Assert.True(float.IsFinite(bloom.X + bloom.Y + bloom.Z), $"Expected finite bloom on exact backlight, got {bloom}");
    }

    [Fact]
    public void ProceduralShoesEarsTailAndShacklesHavePositiveOutwardWinding()
    {
        var vesper = CharacterBuilder.BuildByName("vesper");
        var sole = vesper.Parts.Single(p => p.Name == "outfit_shoes_sole");
        var ears = vesper.Parts.Single(p => p.Name == "acc_rogue_ears");
        var tail = vesper.Parts.Single(p => p.Name == "acc_spade_tail");

        Assert.True(SignedVolume(sole) > 0f, $"Platform sole volume should be positive outward, got {SignedVolume(sole)}");
        Assert.True(SignedVolume(ears) > 0f, $"acc_rogue_ears volume should be positive outward, got {SignedVolume(ears)}");
        int outward = 0, total = 0;
        for (int i = 0; i + 2 < tail.Indices.Length; i += 3)
        {
            int ia = tail.Indices[i], ib = tail.Indices[i + 1], ic = tail.Indices[i + 2];
            V fn = V.Cross(tail.Vertices[ib] - tail.Vertices[ia], tail.Vertices[ic] - tail.Vertices[ia]);
            V avgN = tail.Normals[ia] + tail.Normals[ib] + tail.Normals[ic];
            if (V.Dot(fn, avgN) > 0f) outward++;
            total++;
        }
        Assert.True(outward > total * 0.90, $"Expected acc_spade_tail faces outward-wound, got {outward}/{total}");

        var straps = CharacterBuilder.BuildByName("test-straps");
        var shackles = straps.Parts.Single(p => p.Name == "outfit_wrist_shackles");
        int sOut = 0, sTot = 0;
        for (int i = 0; i + 2 < shackles.Indices.Length; i += 3)
        {
            int ia = shackles.Indices[i], ib = shackles.Indices[i + 1], ic = shackles.Indices[i + 2];
            V fn = V.Cross(shackles.Vertices[ib] - shackles.Vertices[ia], shackles.Vertices[ic] - shackles.Vertices[ia]);
            V avgN = shackles.Normals[ia] + shackles.Normals[ib] + shackles.Normals[ic];
            if (V.Dot(fn, avgN) > 0f) sOut++;
            sTot++;
        }
        Assert.True(sOut > sTot * 0.90, $"Expected outfit_wrist_shackles faces outward-wound, got {sOut}/{sTot}");
    }
}
