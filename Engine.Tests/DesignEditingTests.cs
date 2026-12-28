namespace Studio.Tests;

[Trait("Category", "Slow")]
public class DesignEditingTests
{
    [Fact]
    public void OnlyNonNeutralSculptsRequireFormatFour()
    {
        var scene = new Scene { Model = "Empty", Recipe = "study", Design = new CharacterRecipe() };
        var original = scene.Pack();
        Assert.Equal(3, Scene.Read(original).Format);
        scene.Design.Face.ChinRoundness = .8f;
        var sculpt = Scene.Read(scene.Pack());
        Assert.Equal(4, sculpt.Format);
        Assert.Equal(.8f, sculpt.Design!.Face.ChinRoundness);
        sculpt.Design.Face = sculpt.Design.Face.NeutralShape();
        Assert.Equal(original, sculpt.Pack());
        Assert.Throws<InvalidDataException>(() => Scene.Read("""{"Format":4}"""));
        sculpt.Design.Body.Calves = 1.12f;
        var legs = Scene.Read(sculpt.Pack());
        Assert.Equal(Scene.CalfFormat, legs.Format);
        Assert.Equal(1.12f, legs.Design!.Body.Calves);
        sculpt.Design.Body.Calves = 1;
        Assert.Equal(original, sculpt.Pack());
        Assert.Throws<InvalidDataException>(() => Scene.Read("{\"Format\":" + (Scene.Newest + 1) + ",\"Recipe\":\"study\",\"Design\":{}}"));
    }

    static Surface Part(Rig rig, string name) => rig.Parts.Single(p => p.Name == name);
    static V[] Geometry(Rig rig) => rig.Parts.Where(p => p.MaterialGroup == "Face")
        .SelectMany(p => p.Indices.Distinct().Select(i => p.Vertices[i])).ToArray();

    [Theory]
    [InlineData("celeste", 1)]
    [InlineData("vesper", -1)]
    public void EyelidsFollowBlinkAndStayJoinedWhileIrisStaysRound(string name, float amount)
    {
        var session = new Session();
        session.Run("recipe " + name);
        var rig = session.Rig;
        var white = Part(rig, "face_eye_white");
        var skin = Part(rig, "face_skin");
        var iris = Part(rig, "face_eye_iris");
        var before = iris.Vertices.ToArray();
        var original = white.Vertices.ToArray();
        var byPoint = skin.Indices.Distinct().ToLookup(i => skin.Vertices[i]);
        var pairs = white.Indices.Distinct().SelectMany(i => byPoint[white.Vertices[i]].Select(j => (i, j))).ToArray();
        Assert.NotEmpty(pairs);
        rig.ShapeDesignFace(new FaceSpec { EyeTilt = amount, EyeOpening = -amount, EyeSize = amount, LidArch = amount, LowerLid = -amount, EyeLength = amount });
        Assert.True(before.AsSpan().SequenceEqual(iris.Vertices));
        Assert.Contains(pairs, pair => Math.Abs(white.Vertices[pair.i].Y - original[pair.i].Y) > .001f);
        foreach (string pose in new[] { "blink 1", "Joy 0.8", "EYE_Surprised 1" })
        {
            session.Run("face clear");
            session.Run("face " + pose);
            foreach (var (i, j) in pairs) Assert.InRange(V.Distance(white.World[i], skin.World[j]), 0, .00001f);
        }
    }

    [Fact]
    public void DesignChangesAreReversibleAndIndependentOfAnimation()
    {
        var editor = new Session();
        Assert.Throws<InvalidOperationException>(() => editor.Run("sculpt-face jawWidth 1"));
        editor.Run("recipe vesper");
        editor.Run("key");
        editor.Run("frame 12");
        editor.Run("face mouthOpen 0.7");
        editor.Run("key");
        editor.Run("turn head 0 15 0");
        string before = editor.Scene.Pack();
        var neutral = Geometry(editor.Rig);
        Assert.Throws<InvalidOperationException>(() => editor.Run("sculpt-face jawWidth 1 chinDepth 2"));
        Assert.Equal(before, editor.Scene.Pack());
        const string edit = "sculpt-face eyeTilt 0.72 eyeOpening -0.6 eyeSize 0.4 lidArch 0.5 lowerLid -0.4 eyeLength 0.6 faceLength 0.7 jawWidth -0.3 cheeks 0.5 chinDepth 0.4 chinLength -0.3 chinRoundness 0.8 lipFullness 0.5 noseDepth 0.4 noseBridge 0.6 noseHeight 0.6 noseWidth -0.5 mouthWidth 0.7 mouthHeight 0.3 browTilt 0.8 browArch -0.5 browThickness 0.6 browHeight 0.4";
        editor.Run(edit);
        var shaped = Geometry(editor.Rig);
        Assert.False(neutral.AsSpan().SequenceEqual(shaped));
        var project = Scene.Read(editor.Scene.Pack());
        Assert.Equal(.8f, project.Design!.Face.ChinRoundness);
        var rebuilt = project.BuildRig();
        rebuilt.Update(project);
        Assert.True(shaped.AsSpan().SequenceEqual(Geometry(rebuilt)));
        Assert.Equal(12, project.Playhead);
        Assert.Equal(.7f, project.Keys[12]["f/MTH_A"]);
        editor.Run("undo");
        Assert.Equal(before, editor.Scene.Pack());
        Assert.True(neutral.AsSpan().SequenceEqual(Geometry(editor.Rig)));
        editor.Run(edit);
        editor.Run("sculpt-face eyeTilt -1 chinDepth -1");
        editor.Run(edit);
        Assert.True(shaped.AsSpan().SequenceEqual(Geometry(editor.Rig)));
        editor.Run("sculpt-face reset");
        Assert.True(neutral.AsSpan().SequenceEqual(Geometry(editor.Rig)));
        Assert.Equal(before, editor.Scene.Pack());
    }
}
