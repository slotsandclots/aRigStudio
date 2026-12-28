namespace Studio.Tests;

[Trait("Category", "Slow")]
public class FaceSculptTests
{
    static Rig Load(string name)
    {
        var recipe = CharacterRecipe.Load(CharacterRecipe.FindPath(name));
        return VrmLoader.LoadBase(recipe.Body, recipe.Face);
    }

    static Surface Skin(Rig rig) => rig.Parts.Single(p => p.Name == "face_skin");
    static Surface Mouth(Rig rig) => rig.Parts.Single(p => p.Name == "face_mouth");

    static FaceSpec Shape(float amount) => new()
    {
        JawWidth = amount, ChinLength = amount, ChinDepth = amount, ChinRoundness = amount,
        Cheeks = amount, NoseDepth = amount, LipFullness = amount
    };

    [Fact]
    public void DefaultFacePreservesAllGeometryAndExpressions()
    {
        var rig = Load("celeste");
        var arrays = rig.Parts.SelectMany(s => s.Morphs.Append(s.Vertices).Append(s.Normals))
                              .Select(a => (Values: a, Copy: a.ToArray())).ToArray();
        FaceSculpt.Apply(rig, new FaceSpec());
        foreach (var pair in arrays) Assert.True(pair.Values.AsSpan().SequenceEqual(pair.Copy));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void EachControlMovesItsOwnLandmarksInMillimetres(float sign)
    {
        // Independent samples on Celeste's indexed surface, in mm from the floor.
        // Check the opposite side too, reflected around her actual off-centre midline.
        void Check(FaceSpec spec, V point, V direction, float min, float max)
        {
            var rig = Load("celeste");
            var skin = Skin(rig);
            var ids = skin.Indices.Distinct().ToArray();
            float center = 500 * (rig.Rest["leftEye"].X + rig.Rest["rightEye"].X);
            V[] before = skin.Vertices.ToArray();
            FaceSculpt.Apply(rig, spec);
            foreach (int side in new[] { 1, -1 })
            {
                V sample = point with { X = center + side * point.X };
                int i = ids.MinBy(i => V.DistanceSquared(1000 * before[i], sample));
                Assert.InRange(V.Distance(1000 * before[i], sample), 0, .25f);
                V change = 1000 * sign * (skin.Vertices[i] - before[i]);
                Assert.InRange(V.Dot(change, direction with { X = side * direction.X }), min, max);
                if (spec.Cheeks != 0) Assert.InRange(change.X * side, 2, 5);
            }
            Assert.InRange(ids.Count(i => before[i] != skin.Vertices[i]), 8, ids.Length / 2);
        }

        Check(new() { JawWidth = sign }, new(44.16f, 1485.67f, 42.30f), V.UnitX, 4.4f, 5.2f);
        Check(new() { ChinLength = sign }, new(0, 1461.86f, 66.76f), -V.UnitY, 5, 6);
        Check(new() { ChinDepth = sign }, new(0, 1468.49f, 71.22f), V.UnitZ, 4, 6);
        Check(new() { ChinRoundness = sign }, new(12.02f, 1466.68f, 53.65f), -V.UnitY,
            sign > 0 ? 1.4f : .56f, sign > 0 ? 2.5f : 1f);
        Check(new() { Cheeks = sign }, new(54.33f, 1508.16f, 57.55f), V.UnitZ, 3, 5);
        Check(new() { NoseDepth = sign }, new(0, 1512.99f, 94.82f), V.UnitZ, 4, 6);
        Check(new() { LipFullness = sign }, new(0, 1491.02f, 82.82f), V.UnitZ, 2, 3.5f);
    }

    [Theory]
    [InlineData(.85f, .65f, -.72f)]
    [InlineData(1, 1, -1)]
    public void WideShortFaceTapersFromJawToEar(float jaw, float cheeks, float length)
    {
        var rig = Load("celeste");
        var skin = Skin(rig);
        var before = skin.Vertices.ToArray();
        FaceSculpt.Apply(rig, new FaceSpec
        {
            JawWidth = jaw, Cheeks = cheeks, ChinLength = length,
            ChinDepth = .3f, NoseDepth = .8f, LipFullness = .55f
        });

        // Follow the front outline on both sides. A square bulge turns sharply
        // at the mouth line and leaves a near-vertical edge towards the ear.
        float center = 500 * (rig.Rest["leftEye"].X + rig.Rest["rightEye"].X);
        foreach (int side in new[] { 1, -1 })
        {
            int Sample(float x, float y, float z) => skin.Indices.MinBy(i =>
                V.DistanceSquared(1000 * before[i], new V(center + side * x, y, z)));
            int lower = Sample(42, 1483.8f, 30.2f);
            int corner = Sample(53.8f, 1493.7f, 34.4f);
            int upper = Sample(60.2f, 1502.1f, 28.5f);
            float Angle(int a, int b)
            {
                var d = skin.Vertices[b] - skin.Vertices[a];
                return MathF.Atan2(d.Y, side * d.X) * 180 / MathF.PI;
            }
            Assert.InRange(Angle(corner, upper) - Angle(lower, corner), 5, 23);
            Assert.InRange(side * (skin.Vertices[lower].X - before[lower].X), .0035f, .0055f);
            Assert.InRange(side * (skin.Vertices[upper].X - skin.Vertices[corner].X), .004f, .007f);
        }
    }

    [Theory]
    [InlineData(-1, -1)]
    [InlineData(-1, 1)]
    [InlineData(1, -1)]
    [InlineData(1, 1)]
    public void RoundingKeepsTheChinTipCenteredAndTheJawCornersFixed(float width, float length)
    {
        var rig = Load("celeste");
        var skin = Skin(rig);
        int tip = skin.Indices.MinBy(i => skin.Vertices[i].Y);
        var corners = skin.Indices.Where(i => Math.Abs(skin.Vertices[i].X) > .05f).Distinct().ToArray();
        Assert.NotEmpty(corners);
        var spec = new FaceSpec { JawWidth = width, ChinLength = length };
        FaceSculpt.Apply(rig, spec);
        foreach (float amount in new float[] { -1, 1 })
        {
            var other = Load("celeste");
            FaceSculpt.Apply(other, spec with { ChinRoundness = amount });
            var changed = Skin(other);
            Assert.InRange(V.Distance(skin.Vertices[tip], changed.Vertices[tip]), 0, .00001f);
            Assert.Equal(tip, changed.Indices.MinBy(i => changed.Vertices[i].Y));
            foreach (int i in corners) Assert.Equal(skin.Vertices[i], changed.Vertices[i]);
        }
    }

    [Fact]
    public void HeadScaleChangesDistancesProportionally()
    {
        static V[] Changes(float height, float head, float legs)
        {
            var rig = VrmLoader.LoadBase(new BodySpec { Height = height, Head = head, LegLength = legs });
            var skin = Skin(rig);
            var before = skin.Vertices.ToArray();
            float unit = V.Distance(rig.Rest["leftEye"], rig.Rest["rightEye"]);
            FaceSculpt.Apply(rig, Shape(1));
            return skin.Indices.Distinct().Select(i => (skin.Vertices[i] - before[i]) / unit).ToArray();
        }
        var small = Changes(1.35f, .78f, 1.28f);
        var large = Changes(2.05f, 1.18f, .85f);
        Assert.True(small.Max(v => v.Length()) > .2f);
        Assert.InRange(small.Zip(large, V.Distance).Max(), 0, .0001f);
    }

    [Theory]
    [InlineData("celeste", 1)]
    [InlineData("vesper", -1)]
    public void PosesPreserveSeamsEyesAndFineTriangles(string name, float sign)
    {
        var rig = Load(name);
        var skin = Skin(rig);
        var mouth = Mouth(rig);
        var original = rig.Parts.ToDictionary(s => s, s => (
            Points: s.Vertices.ToArray(), Normals: s.Normals.ToArray(),
            Targets: s.Morphs.Select(a => a.ToArray()).ToArray()));
        var faceIds = skin.Indices.Distinct().ToArray();
        var mouthIds = mouth.Indices.Distinct().ToLookup(i => mouth.Vertices[i]);
        var seam = faceIds.Where(i => mouthIds.Contains(skin.Vertices[i])).ToArray();
        Assert.Equal(32, seam.Length);
        var eyes = rig.Parts.Single(s => s.Name == "face_eye_white");
        var white = eyes.Indices.Select(i => eyes.Vertices[i]).ToHashSet();
        var lids = faceIds.Where(i => white.Contains(skin.Vertices[i])).ToArray();
        Assert.NotEmpty(lids);

        FaceSculpt.Apply(rig, Shape(sign));
        foreach (var s in rig.Parts.Where(s => s != skin && s != mouth))
        {
            Assert.True(s.Vertices.AsSpan().SequenceEqual(original[s].Points));
            Assert.True(s.Normals.AsSpan().SequenceEqual(original[s].Normals));
            for (int m = 0; m < s.Morphs.Length; m++)
                Assert.True(s.Morphs[m].AsSpan().SequenceEqual(original[s].Targets[m]));
        }
        // The loader can leave a sub-millimetre offset between face and body
        // after head scaling. The sculpt must not widen it at the neck.
        var body = rig.Parts.Single(s => s.Name == "skin_body");
        var neck = body.Indices.Distinct().Select(i => body.Vertices[i])
                       .Where(p => MathF.Abs(p.Y - rig.Rest["head"].Y) < .06f).ToArray();
        var boundary = faceIds.Where(i => original[skin].Points[i].Y < rig.Rest["leftEye"].Y &&
            neck.Any(p => V.DistanceSquared(p, original[skin].Points[i]) < .0005f * .0005f)).ToArray();
        Assert.True(boundary.Length >= 9);
        foreach (int i in lids.Concat(boundary))        {
            Assert.Equal(original[skin].Points[i], skin.Vertices[i]);
            Assert.Equal(original[skin].Normals[i], skin.Normals[i]);
            for (int m = 0; m < skin.Morphs.Length; m++)
                Assert.Equal(original[skin].Targets[m][i], skin.Morphs[m][i]);
        }

        foreach (var s in new[] { skin, mouth })
        {
            var old = original[s];
            Assert.True(s.Vertices.AsSpan().SequenceEqual(s.Original));
            Assert.True(s.Normals.AsSpan().SequenceEqual(s.OriginalNormals));
            Assert.Contains(s.Indices, i => V.Distance(s.Normals[i], old.Normals[i]) > .05f);
            foreach (int i in s.Indices.Distinct()) Assert.InRange(s.Normals[i].Length(), .99f, 1.01f);
            Assert.Equal(56, s.Morphs.Length);
            for (int m = -1; m < s.Morphs.Length; m++)
            {
                V Before(int i) => old.Points[i] + (m < 0 ? default : old.Targets[m][i]);
                V After(int i) => s.Vertices[i] + (m < 0 ? default : s.Morphs[m][i]);
                for (int t = 0; t < s.Indices.Length; t += 3)
                {
                    int a = s.Indices[t], b = s.Indices[t + 1], c = s.Indices[t + 2];
                    V prior = V.Cross(Before(b) - Before(a), Before(c) - Before(a));
                    if (prior.Length() < 1e-9f) continue; // Collapsed in the source pose.
                    V now = V.Cross(After(b) - After(a), After(c) - After(a));
                    Assert.True(V.Dot(prior, now) > 0);
                    Assert.InRange(now.Length() / prior.Length(), .25f, 2.5f);
                }
            }
        }

        foreach (int i in seam)
        foreach (int j in mouthIds[original[skin].Points[i]])
        {
            Assert.Equal(skin.Vertices[i], mouth.Vertices[j]);
            for (int m = 0; m < skin.Morphs.Length; m++)
                Assert.Equal(skin.Morphs[m][i], mouth.Morphs[m][j]);
        }

        foreach (string pose in new[] { "MTH_A", "MTH_O", "ALL_Joy" })
        {
            int m = Array.IndexOf(rig.Expressions, pose);
            Assert.True(m >= 0);
            Assert.Contains(seam, i => V.Distance(original[skin].Targets[m][i], skin.Morphs[m][i]) > .0005f);
            var scene = new Scene { Model = "Empty" };
            scene.Values["f/" + pose] = 1;
            rig.Update(scene);
            float opening = seam.Max(i => skin.World[i].Y) - seam.Min(i => skin.World[i].Y);
            Assert.InRange(opening, .011f, .035f);
            foreach (int i in seam)
            foreach (int j in mouthIds[original[skin].Points[i]])
                Assert.InRange(V.Distance(skin.World[i], mouth.World[j]), 0, .000001f);
        }
    }
}
