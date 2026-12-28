namespace Studio.Tests;

[Trait("Category", "Slow")]
public class FaceShapeControlTests
{
    static Rig Shaped(FaceSpec face)
    {
        var session = new Session();
        session.Run("recipe celeste");
        session.Rig.ShapeDesignFace(face);
        return session.Rig;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void BrowsKeepRestingOnTheForehead(float amount)
    {
        static float Lift(Rig rig)
        {
            Surface brow = rig.Parts.Single(p => p.Name == "face_brow"), skin = rig.Parts.Single(p => p.Name == "face_skin");
            V[] near = [.. skin.Indices.Distinct().Select(i => skin.Vertices[i]).Where(p => p.Z > rig.Rest["leftEye"].Z)];
            return brow.Indices.Distinct().Max(i => near.Min(p => V.Distance(p, brow.Vertices[i])));
        }
        float before = Lift(Shaped(new FaceSpec()));
        var rig = Shaped(new FaceSpec { BrowTilt = amount, BrowArch = -amount, BrowHeight = amount, BrowThickness = amount });
        Assert.InRange(Lift(rig), 0, before + .004f);
    }

    [Fact]
    public void AWiderMouthStaysJoinedToTheFaceWhileTalking()
    {
        var rig = Shaped(new FaceSpec { MouthWidth = 1, MouthHeight = 1, NoseHeight = -1, NoseWidth = 1 });
        Surface skin = rig.Parts.Single(p => p.Name == "face_skin"), mouth = rig.Parts.Single(p => p.Name == "face_mouth");
        var byPoint = skin.Indices.Distinct().ToLookup(i => skin.Vertices[i]);
        var pairs = mouth.Indices.Distinct().SelectMany(i => byPoint[mouth.Vertices[i]].Select(j => (i, j))).ToArray();
        Assert.True(pairs.Length > 8);
        for (int m = 0; m < skin.Morphs.Length; m++)
            foreach (var (i, j) in pairs)
                Assert.InRange(V.Distance(mouth.Morphs[m][i], skin.Morphs[m][j]), 0, .0001f);
    }

    [Fact]
    public void ALongerFaceLowersTheChinButNotTheEyesOrNeck()
    {
        Surface Skin(float length) => Shaped(new FaceSpec { FaceLength = length }).Parts.Single(p => p.Name == "face_skin");
        Surface plain = Skin(0), longer = Skin(1);
        int[] ids = [.. plain.Indices.Distinct()];
        Assert.InRange(ids.Min(i => plain.Vertices[i].Y) - ids.Min(i => longer.Vertices[i].Y), .005f, .02f);
        float top = ids.Max(i => plain.Vertices[i].Y), low = ids.Min(i => plain.Vertices[i].Y);
        Assert.All(ids.Where(i => plain.Vertices[i].Y > (top + low) / 2), i => Assert.InRange(V.Distance(plain.Vertices[i], longer.Vertices[i]), 0, .001f));
    }
}
