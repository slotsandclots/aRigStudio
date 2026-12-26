using System.Runtime.InteropServices;
using System.Text;

namespace Studio.Tests;

// GLB, glTF and BVH files built by hand, with answers worked out by hand. Reading back our own
// exports would not notice a mistake that the exporter shares.
public class MotionReadersTests
{
    static void Near(V expected, V actual, float within = 1e-3f) => Assert.True(V.Distance(expected, actual) < within, $"expected {expected}, got {actual}");
    static void Near(Quaternion expected, Quaternion actual) => Assert.True(Math.Abs(Quaternion.Dot(expected, actual)) > 1 - 1e-5f, $"expected {expected}, got {actual}");
    static Quaternion Turn(V axis, float degrees) => Quaternion.CreateFromAxisAngle(axis, degrees * MathF.PI / 180);

    sealed class Glb
    {
        readonly List<byte> bytes = [];
        readonly JsonArray views = [], accessors = [], samplers = [], channels = [];
        public JsonArray Nodes = [], Skins = [];
        public string Name = "Move";

        public int Put(byte[] data, string type, int count, int kind = 5126, int stride = 0)
        {
            while (bytes.Count % 4 != 0) bytes.Add(0);
            var view = new JsonObject { ["buffer"] = 0, ["byteOffset"] = bytes.Count, ["byteLength"] = data.Length };
            if (stride > 0) view["byteStride"] = stride;
            views.Add(view); bytes.AddRange(data);
            accessors.Add(new JsonObject { ["bufferView"] = views.Count - 1, ["componentType"] = kind, ["count"] = count, ["type"] = type });
            return accessors.Count - 1;
        }
        public int Put(string type, params float[] v) => Put(MemoryMarshal.AsBytes<float>(v).ToArray(), type, v.Length / type switch { "SCALAR" => 1, "VEC3" => 3, "VEC4" => 4, _ => 16 });
        public void Track(int node, string path, int times, int values, string way = "LINEAR")
        {
            samplers.Add(new JsonObject { ["input"] = times, ["output"] = values, ["interpolation"] = way });
            channels.Add(new JsonObject { ["sampler"] = samplers.Count - 1, ["target"] = new JsonObject { ["node"] = node, ["path"] = path } });
        }
        public void Skin(int[] joints, params M[] binds)
        {
            float[] all = [.. binds.SelectMany(b => { M.Invert(b, out var i); return new[] { i.M11, i.M12, i.M13, i.M14, i.M21, i.M22, i.M23, i.M24, i.M31, i.M32, i.M33, i.M34, i.M41, i.M42, i.M43, i.M44 }; })];
            Skins.Add(new JsonObject { ["joints"] = new JsonArray([.. joints.Select(j => (JsonNode)j)]), ["inverseBindMatrices"] = Put("MAT4", all) });
        }
        public byte[] Bytes()
        {
            var g = new JsonObject
            {
                ["asset"] = new JsonObject { ["version"] = "2.0" }, ["nodes"] = Nodes.DeepClone(), ["buffers"] = new JsonArray(new JsonObject { ["byteLength"] = bytes.Count }),
                ["bufferViews"] = views.DeepClone(), ["accessors"] = accessors.DeepClone(),
                ["animations"] = new JsonArray(new JsonObject { ["name"] = Name, ["samplers"] = samplers.DeepClone(), ["channels"] = channels.DeepClone() })
            };
            if (Skins.Count > 0) g["skins"] = Skins.DeepClone();
            string json = g.ToJsonString();
            var stream = new MemoryStream(); var w = new BinaryWriter(stream);
            var text = Encoding.UTF8.GetBytes(json.PadRight((Encoding.UTF8.GetByteCount(json) + 3) / 4 * 4));
            byte[] binary = [.. bytes, .. new byte[(4 - bytes.Count % 4) % 4]];
            w.Write(0x46546C67); w.Write(2); w.Write(28 + text.Length + binary.Length);
            w.Write(text.Length); w.Write(0x4E4F534A); w.Write(text);
            w.Write(binary.Length); w.Write(0x004E4942); w.Write(binary);
            return stream.ToArray();
        }
        public MotionFile Read() { var f = MotionGltf.Read(Bytes(), null); f.Check(); return f; }
    }
    static JsonObject Node(string name, int[]? children = null, V move = default, Quaternion? turn = null, V? scale = null)
    {
        var q = turn ?? Quaternion.Identity; var s = scale ?? V.One;
        var n = new JsonObject
        {
            ["name"] = name, ["translation"] = new JsonArray(move.X, move.Y, move.Z), ["rotation"] = new JsonArray(q.X, q.Y, q.Z, q.W), ["scale"] = new JsonArray(s.X, s.Y, s.Z)
        };
        if (children != null) n["children"] = new JsonArray([.. children.Select(c => (JsonNode)c)]);
        return n;
    }

    [Fact]
    public void GltfCurvesUseTheTangentsInTheirOrder()
    {
        var g = new Glb { Nodes = [Node("a")] };
        // Each key is: slope coming in, value, slope going out. Halfway between two keys a second
        // apart that is half of each value, plus an eighth of the first slope out, less an eighth of the next slope in.
        g.Track(0, "translation", g.Put("SCALAR", 0, 1), g.Put("VEC3", 9, 9, 9, 0, 2, 0, 2, 0, 8, 4, 0, 0, 1, 4, 0, 7, 7, 7), "CUBICSPLINE");
        var take = g.Read().Takes[0];
        Near(new(0, 2, 0), take.At(0)[0].Place);
        Near(new(.5f + .25f - .5f, 3, 1), take.At(.5f)[0].Place);
        Near(new(1, 4, 0), take.At(1)[0].Place);
    }

    [Fact]
    public void GltfStepsChangeOnTheirOwnFrameAndTimeStartsAtTheFirstKey()
    {
        var g = new Glb { Nodes = [Node("a")] };
        float[] times = [.. Enumerable.Range(0, 200).Select(i => 3.7f + i / 24f)];
        g.Track(0, "translation", g.Put("SCALAR", times), g.Put("VEC3", [.. Enumerable.Range(0, 200).SelectMany(i => new float[] { i, 0, 0 })]), "STEP");
        var take = g.Read().Takes[0];
        Assert.Equal(199 / 24f, take.Seconds, 1e-4f);
        for (int f = 0; f < 200; f++) Assert.Equal(f, take.At(f / 24f)[0].Place.X);
        Assert.Equal(4, take.At(4.9f / 24)[0].Place.X);
    }

    [Theory, InlineData(5120), InlineData(5122), InlineData(5126)]
    public void GltfTurnsCanBePackedSmallAndSpreadApart(int kind)
    {
        var g = new Glb { Nodes = [Node("a")] };
        var data = new MemoryStream(); var w = new BinaryWriter(data);
        foreach (var q in new[] { Quaternion.Identity, Turn(V.UnitX, -90) })
            for (int i = 0; i < 6; i++) // two numbers of something else after each turn
            {
                float v = i < 4 ? q[i] : .5f;
                if (kind == 5120) w.Write((sbyte)MathF.Round(v * 127)); else if (kind == 5122) w.Write((short)MathF.Round(v * 32767)); else w.Write(v);
            }
        g.Track(0, "rotation", g.Put("SCALAR", 0, 1), g.Put(data.ToArray(), "VEC4", 2, kind, stride: (int)data.Length / 2));
        var take = g.Read().Takes[0];
        Assert.InRange(Math.Abs(Quaternion.Dot(Turn(V.UnitX, -90), take.At(1)[0].Turn)), .9999f, 1.0001f);
        Assert.InRange(Math.Abs(Quaternion.Dot(Turn(V.UnitX, -45), take.At(.5f)[0].Turn)), .9999f, 1.0001f);
    }

    [Fact]
    public void GltfScaleMatrixAndMirrorReachTheJointsBelow()
    {
        // The matrix is a quarter turn around Z, taking +X to +Y, with a move, written column by column.
        var top = new JsonObject { ["name"] = "top", ["children"] = new JsonArray(1), ["matrix"] = new JsonArray(0, 2, 0, 0, -2, 0, 0, 0, 0, 0, 2, 0, 5, 0, 0, 1) };
        var g = new Glb { Nodes = [top, Node("low", null, new(3, 0, 0)), Node("mirror", [3], default, null, new(-1, 1, 1)), Node("hand", null, new(1, 0, 0))] };
        g.Track(1, "rotation", g.Put("SCALAR", 0, 1), g.Put("VEC4", 0, 0, 0, 1, 0, 0, 0, 1));
        var around = Turn(V.UnitY, 60);
        g.Track(3, "rotation", 0, g.Put("VEC4", 0, 0, 0, 1, around.X, around.Y, around.Z, around.W));
        var file = g.Read();
        var pose = file.Takes[0].At(1);
        Near(new(5, 6, 0), pose[1].Place);
        Near(Turn(V.UnitZ, 90), pose[1].Turn);
        Near(new(-1, 0, 0), pose[3].Place);
        // Seen in a mirror a turn to the left goes to the right.
        Near(Turn(V.UnitY, -60), pose[3].Turn * Quaternion.Inverse(file.Rest[3].Turn));
    }

    [Fact]
    public void GltfRestComesFromTheSkinEvenWhenTheFileWasSavedMidMove()
    {
        var lean = Turn(V.UnitX, 25);
        Glb Make(Quaternion hips, params M[] binds)
        {
            var g = new Glb { Nodes = [Node("hips", [1], new(0, 1, 0), hips), Node("spine", null, new(0, .2f, 0), Turn(V.UnitZ, 40))] };
            g.Skin([0, 1], binds);
            g.Track(0, "rotation", g.Put("SCALAR", 0, 1), g.Put("VEC4", 0, 0, 0, 1, 0, 0, 0, 1));
            return g;
        }
        var up = M.CreateTranslation(0, 1, 0); var over = M.CreateTranslation(0, 1.2f, 0);
        var file = Make(lean, up, over).Read();
        Assert.True(file.SureRest);
        Near(Quaternion.Identity, file.Rest[0].Turn); Near(new(0, 1, 0), file.Rest[0].Place);
        Near(Quaternion.Identity, file.Rest[1].Turn); Near(new(0, 1.2f, 0), file.Rest[1].Place);
        // A skin made with Z up in a file with Y up: the quarter turn between them is no lean.
        var tip = Turn(V.UnitX, -90); var back = M.CreateFromQuaternion(Quaternion.Inverse(tip));
        file = Make(Quaternion.Identity, up * back, over * back).Read();
        Near(Quaternion.Identity, file.Rest[0].Turn); Near(new(0, 1.2f, 0), file.Rest[1].Place);
        Assert.True(file.SureRest);
    }

    [Fact]
    public void GltfSkinsWithDifferentOriginsAreNotMixed()
    {
        var g = new Glb { Nodes = [Node("hips", [1], new(0, 1, 0)), Node("spine", [2], new(0, .2f, 0)), Node("head", null, new(0, .5f, 0))] };
        g.Skin([1], M.CreateTranslation(0, 100, 0)); // a hat, made somewhere else
        g.Skin([0, 1, 2], M.CreateTranslation(0, 1, 0), M.CreateTranslation(0, 1.3f, 0), M.CreateTranslation(0, 1.7f, 0));
        g.Track(0, "rotation", g.Put("SCALAR", 0, 1), g.Put("VEC4", 0, 0, 0, 1, 0, 0, 0, 1));
        var rest = g.Read().Rest;
        Near(new(0, 1.3f, 0), rest[1].Place); Near(new(0, 1.7f, 0), rest[2].Place);
    }

    [Fact]
    public void GltfWithTooManyJointsIsRefusedBeforeItCosts()
    {
        var g = new Glb { Nodes = [.. Enumerable.Range(0, 6000).Select(i => (JsonNode)Node("n" + i, i < 5999 ? [i + 1] : null))] };
        g.Track(5999, "rotation", g.Put("SCALAR", 0, 1), g.Put("VEC4", 0, 0, 0, 1, 0, 0, 0, 1));
        Assert.Contains("too many joints", Assert.Throws<InvalidDataException>(() => g.Read()).Message);
    }

    const string Two = "HIERARCHY\nROOT hips\n{\nOFFSET 0 0 0\nCHANNELS 6 Zposition Xposition Yposition Zrotation Xrotation Yrotation\nJOINT low\n{\nOFFSET 0 -10 0\nCHANNELS 6 Xposition Yposition Zposition Zrotation Xrotation Yrotation\nEnd Site\n{\nOFFSET 0 -5 0\n}\n}\n}\n";
    const string Rows = "3 1 2 0 0 0 0 -10 0 0 0 0\n6 1 2 0 0 0 0 -12 0 0 0 0\n";

    [Theory]
    [InlineData("MOTION\nFrames: 2\nFrame Time: 0.5\n"), InlineData("MOTION\nFrames:2\nFrame Time:0.5\n"), InlineData("MOTION:\nFrames : 2\nFrameTime: 0.5\n")]
    [InlineData("# made by hand\n; and another\nmotion\r\nFRAMES:\t2\r\nFRAME TIME: 0.5\r\n")]
    public void BvhHeadersCanBeWrittenInSeveralWays(string header)
    {
        foreach (string rows in new[] { Rows, Rows.Replace(' ', ','), Rows.Replace(" ", ", "), "# first\n" + Rows })
        {
            var file = MotionBvh.Read(Two + header + rows); file.Check();
            Assert.Equal(.5f, file.Takes[0].Seconds);
            var last = file.Takes[0].At(.5f);
            Near(new(1, 2, 6), last[0].Place); // moves are in the order the file lists them
            Near(new(1, -10, 6), last[1].Place); // and replace the offset
            Near(new(1, -15, 6), last[2].Place);
        }
    }

    [Fact]
    public void BvhMovesThatOnlyAddToTheOffsetAreNoticed()
    {
        var file = MotionBvh.Read(Two + "MOTION\nFrames: 2\nFrame Time: 0.5\n" + Rows.Replace("-10", "0").Replace("-12", "-2"));
        Near(new(1, -8, 3), file.Takes[0].At(0)[1].Place);
        Near(new(1, -10, 6), file.Takes[0].At(.5f)[1].Place);
    }

    [Fact]
    public void BvhNamesCannotGrowWithoutEnd()
    {
        string ends = string.Concat(Enumerable.Repeat("End Site\n{\nOFFSET 0 1 0\n}\n", 3000));
        string text = Two.Replace("hips", new string('h', 1_000_000)).Replace("End Site\n{\nOFFSET 0 -5 0\n}\n", ends) + "MOTION\nFrames: 1\nFrame Time: 1\n0 0 0 0 0 0 0 0 0 0 0 0\n";
        long before = GC.GetAllocatedBytesForCurrentThread();
        var file = MotionBvh.Read(text.Replace("JOINT low", "JOINT " + new string('l', 1_000_000)));
        Assert.All(file.Joints, j => Assert.InRange(j.Name.Length, 1, 210));
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 60_000_000);
    }

    [Fact]
    public void AFileAnotherProgramHoldsOpenIsExplained()
    {
        string path = Path.Combine(Directory.CreateTempSubdirectory("arig-motion").FullName, "busy.bvh");
        try
        {
            File.WriteAllText(path, Two);
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Assert.Contains("another program", Assert.Throws<InvalidOperationException>(() => MotionFile.Open(path)).Message);
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, true); }
    }
}
