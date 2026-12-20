namespace Studio.Tests;

// Mirrors the geometry parts of the in-app regression check (Program.cs and ClayTests.cs)
// that do not need a window.
public class GeometryTests
{
    static Prop LShape() => new()
    {
        Points = [new(0, 0, 0), new(3, 0, 0), new(3, 3, 0), new(2, 3, 0), new(2, 1, 0), new(1, 1, 0), new(1, 3, 0), new(0, 3, 0)],
        Faces = [[0, 1, 2, 3, 4, 5, 6, 7]]
    };

    [Fact]
    public void ConcavePolygonTriangulatesToItsArea()
    {
        var p = LShape();
        float area = Polygon.Triangles(p, 0).Sum(t => V.Cross(p.Points[t.b] - p.Points[t.a], p.Points[t.c] - p.Points[t.a]).Length() * .5f);
        Assert.Equal(7, area, .001f);
    }

    [Fact]
    public void ConcaveSubdivisionDoesNotOverlap()
    {
        var p = LShape();
        p.Subdivide();
        Assert.Equal(18, p.Faces.Count);
        Assert.DoesNotContain(p.Points, v => v.X > 1.1251f && v.X < 1.8749f && v.Y > 1.01f);
        Assert.All(Enumerable.Range(0, p.Faces.Count), i => Assert.True(p.Normal(i).Z > 0));
    }

    [Theory]
    [InlineData("Cube"), InlineData("Sphere"), InlineData("Cylinder"), InlineData("Cone")]
    public void ClosedPrimitivesAreWatertight(string type)
    {
        var p = Prop.Primitive(type);
        p.Check();
        Mesh.AssertWatertight(p);
    }

    [Fact]
    public void SubdividedSphereStaysWatertight()
    {
        var ball = Prop.Primitive("Sphere");
        ball.Subdivide(); ball.Subdivide();
        Mesh.AssertWatertight(ball);
    }

    [Fact]
    public void ExtrudeAddsCapAndSides()
    {
        var cube = Prop.Primitive("Cube");
        cube.Extrude(1, .22f, .35f);
        Assert.Equal(10, cube.Faces.Count);
        Assert.Equal(12, cube.Points.Count);
        Mesh.AssertWatertight(cube);
    }

    [Fact]
    public void PlaneIsFlatSingleQuad()
    {
        var plane = Prop.Primitive("Plane");
        Assert.Single(plane.Faces);
        Assert.All(plane.Points, v => Assert.Equal(0, v.Y));
    }

    [Fact]
    public void FiguresAndHeadStudyAreWatertight()
    {
        Mesh.AssertWatertight(new Figure().Create());
        Mesh.AssertWatertight(new Figure().Create(true));
        Mesh.AssertWatertight(new Figure(1.25f, .82f, .79f, .86f, .78f).Create());
        Mesh.AssertWatertight(new Figure(2.15f, 1.4f, 1.18f, 1.23f, 1.18f).Create());
    }

    [Fact]
    public void FigureHasMirrorPairs()
    {
        var p = new Figure().Create();
        Assert.All(p.Pairs(), i => Assert.True(i >= 0));
    }

    [Fact]
    public void ObjImportReadsPointsAndFaces()
    {
        string file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".obj");
        File.WriteAllText(file, "# quad\nv 0 0 0\nv 1 0 0\nv 1 1 0\nv 0 1 0\nf 1/1 2/2 3/3 -1\n");
        try
        {
            var p = Prop.FromObj(file);
            Assert.Equal(4, p.Points.Count);
            Assert.Equal([0, 1, 2, 3], p.Faces[0]);
        }
        finally { File.Delete(file); }
    }
}
