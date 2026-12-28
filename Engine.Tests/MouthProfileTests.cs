namespace Studio.Tests;

[Trait("Category", "Slow")]
public class MouthProfileTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void CornersBendTogetherAndTheWholeMouthMovesInDepth(float sign)
    {
        var rig = VrmLoader.LoadBase(face: new FaceSpec { Smile = 0 });
        var skin = rig.Parts.Single(p => p.Name == "face_skin");
        var mouth = rig.Parts.Single(p => p.Name == "face_mouth");
        var face = skin.Vertices.ToArray();
        var inside = mouth.Vertices.ToArray();
        var expressions = skin.Morphs.Select(m => m.ToArray()).ToArray();
        var targets = mouth.Morphs.Select(m => m.ToArray()).ToArray();
        var skinIds = skin.Indices.Distinct().ToArray();
        var mouthIds = mouth.Indices.Distinct().ToArray();
        var byPoint = mouthIds.ToLookup(i => inside[i]);
        var rim = skinIds.Where(i => byPoint.Contains(face[i])).ToArray();
        Assert.Equal(32, rim.Length);
        int left = rim.MinBy(i => face[i].X), right = rim.MaxBy(i => face[i].X);
        float mid = (face[left].X + face[right].X) / 2;
        int[] center = [.. rim.Where(i => MathF.Abs(face[i].X - mid) < .0005f)];
        Assert.Equal(2, center.Length);
        int nose = skinIds.Where(i => face[i].Y > face[left].Y && face[i].Y < rig.Rest["leftEye"].Y)
                          .MaxBy(i => face[i].Z);
        var faces = skin.Indices.ToArray();
        var lining = mouth.Indices.ToArray();

        FaceSculpt.Apply(rig, new FaceSpec { MouthDepth = sign, MouthCurve = sign });

        Assert.Equal(faces, skin.Indices);
        Assert.Equal(lining, mouth.Indices);
        Assert.Equal(face[nose], skin.Vertices[nose]);
        foreach (int i in center) Assert.Equal(face[i].Y, skin.Vertices[i].Y);
        foreach (int i in new[] { left, right })
            Assert.InRange(sign * (skin.Vertices[i].Y - face[i].Y), .001f, .0025f);
        float shift = skin.Vertices[left].Z - face[left].Z;
        Assert.InRange(sign * shift, .0015f, .0035f);
        Assert.Equal(56, targets.Length);
        foreach (int i in mouthIds)
        {
            V change = mouth.Vertices[i] - inside[i];
            Assert.InRange(MathF.Abs(change.Z - shift), 0, 1e-7f);
            bool teethOrTongue = mouth.Uv[i].Y < .5f;
            if (teethOrTongue) Assert.Equal(0f, change.Y);
            for (int m = 0; m < targets.Length; m++)
            {
                Assert.Equal(targets[m][i].Z, mouth.Morphs[m][i].Z);
                if (teethOrTongue) Assert.Equal(targets[m][i], mouth.Morphs[m][i]);
            }
        }
        foreach (int i in rim)
        foreach (int j in byPoint[face[i]])
        {
            Assert.Equal(skin.Vertices[i], mouth.Vertices[j]);
            for (int m = 0; m < targets.Length; m++)
                Assert.Equal(skin.Morphs[m][i], mouth.Morphs[m][j]);
        }
        CheckTriangles(skin, face, expressions);
        CheckTriangles(mouth, inside, targets);
    }

    static void CheckTriangles(Surface part, V[] points, V[][] targets)
    {
        for (int m = -1; m < targets.Length; m++)
        {
            V Before(int i) => points[i] + (m < 0 ? V.Zero : targets[m][i]);
            V After(int i) => part.Vertices[i] + (m < 0 ? V.Zero : part.Morphs[m][i]);
            for (int t = 0; t < part.Indices.Length; t += 3)
            {
                int a = part.Indices[t], b = part.Indices[t + 1], c = part.Indices[t + 2];
                V old = V.Cross(Before(b) - Before(a), Before(c) - Before(a));
                if (old.Length() < 1e-9f) continue;
                V current = V.Cross(After(b) - After(a), After(c) - After(a));
                Assert.True(V.Dot(old, current) > 0);
                Assert.InRange(current.Length() / old.Length(), .25f, 2.5f);
            }
        }
    }

    [Fact]
    public void BatchEditsReopenAndResetToTheOriginalProject()
    {
        var editor = new Session();
        editor.Run("recipe celeste");
        string before = editor.Scene.Pack();
        Assert.DoesNotContain("MouthDepth", before);
        Assert.DoesNotContain("MouthCurve", before);
        Assert.Throws<InvalidOperationException>(() => editor.Run("sculpt-face mouthDepth 1 mouthCurve -2"));
        Assert.Equal(before, editor.Scene.Pack());
        editor.Run("sculpt-face mouthDepth -0.75 mouthCurve 0.5");
        string saved = editor.Scene.Pack();
        var scene = Scene.Read(saved);
        Assert.Equal(Scene.MouthProfileFormat, scene.Format);
        Assert.Equal(-.75f, scene.Design!.Face.MouthDepth);
        Assert.Equal(.5f, scene.Design.Face.MouthCurve);
        Assert.Equal(saved, scene.Pack());
        var rebuilt = scene.BuildRig();
        rebuilt.Update(scene);
        foreach (string name in new[] { "face_skin", "face_mouth" })
        {
            var edited = editor.Rig.Parts.Single(p => p.Name == name);
            var reopened = rebuilt.Parts.Single(p => p.Name == name);
            Assert.Equal(edited.Vertices, reopened.Vertices);
            Assert.Equal(edited.Morphs.Length, reopened.Morphs.Length);
            for (int m = 0; m < edited.Morphs.Length; m++)
                Assert.True(edited.Morphs[m].AsSpan().SequenceEqual(reopened.Morphs[m]));
        }
        editor.Run("sculpt-face reset");
        Assert.Equal(before, editor.Scene.Pack());
    }

    [Fact]
    public void OnlyProjectsUsingTheProfileNeedTheNewFormat()
    {
        var face = new FaceSpec { MouthHeight = .5f };
        var scene = new Scene { Recipe = "study", Design = new CharacterRecipe { Face = face } };
        string original = scene.Pack();
        Assert.Equal(7, scene.Format);
        face.MouthCurve = .4f;
        Assert.Equal(8, Scene.Read(scene.Pack()).Format);
        face.MouthCurve = 0;
        Assert.Equal(original, scene.Pack());
        face.Own = new FaceSpec { MouthDepth = -.6f };
        var loaded = Scene.Read(scene.Pack());
        Assert.Equal(8, loaded.Format);
        Assert.Equal(-.6f, loaded.Design!.Face.Own!.MouthDepth);
        Assert.Throws<InvalidDataException>(() => Scene.Read("""{"Format":8}"""));
    }
}
