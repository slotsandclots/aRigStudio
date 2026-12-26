using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Studio.Tests;

// Every file here is built in memory. The same scene is written as binary (both header sizes,
// packed or not) and as text, and all of them have to read the same.
public class MotionFbxTests
{
    const long Second = 46186158000;

    sealed class Item(string name, params object[] values)
    {
        public readonly string Name = name;
        public readonly object[] Values = values;
        public List<Item> Items = [];
        public Item With(params Item?[] items) { Items.AddRange(items.OfType<Item>()); return this; }
    }

    static byte[] Binary(Item root, int version = 7400, bool zip = false)
    {
        var stream = new MemoryStream();
        var w = new BinaryWriter(stream);
        bool wide = version >= 7500;
        w.Write("Kaydara FBX Binary  \0\x1a\0"u8);
        w.Write(version);
        void Size(long n) { if (wide) w.Write(n); else w.Write((uint)n); }
        void Array(char kind, int count, byte[] bytes)
        {
            w.Write((byte)kind); w.Write(count); w.Write(zip ? 1 : 0);
            if (zip)
            {
                var packed = new MemoryStream();
                using (var z = new ZLibStream(packed, CompressionLevel.Optimal, true)) z.Write(bytes);
                bytes = packed.ToArray();
            }
            w.Write(bytes.Length); w.Write(bytes);
        }
        static byte[] Raw<T>(T[] values) where T : unmanaged => System.Runtime.InteropServices.MemoryMarshal.AsBytes<T>(values).ToArray();
        void Write(Item item)
        {
            long start = stream.Position;
            Size(0); Size(0); Size(0);
            w.Write((byte)item.Name.Length); w.Write(Encoding.ASCII.GetBytes(item.Name));
            long from = stream.Position;
            foreach (object value in item.Values)
                switch (value)
                {
                    case int i: w.Write((byte)'I'); w.Write(i); break;
                    case long l: w.Write((byte)'L'); w.Write(l); break;
                    case double d: w.Write((byte)'D'); w.Write(d); break;
                    case string s:
                        int mark = s.IndexOf("::", StringComparison.Ordinal);
                        var text = Encoding.UTF8.GetBytes(mark < 0 ? s : s[(mark + 2)..] + "\0\u0001" + s[..mark]);
                        w.Write((byte)'S'); w.Write(text.Length); w.Write(text); break;
                    case double[] a: Array('d', a.Length, Raw(a)); break;
                    case float[] a: Array('f', a.Length, Raw(a)); break;
                    case long[] a: Array('l', a.Length, Raw(a)); break;
                    case int[] a: Array('i', a.Length, Raw(a)); break;
                    case (char kind, int count, byte[] bytes): Array(kind, count, bytes); break;
                }
            long to = stream.Position;
            if (item.Items.Count > 0) { foreach (var child in item.Items) Write(child); End(); }
            long end = stream.Position;
            stream.Position = start;
            Size(end); Size(item.Values.Length); Size(to - from);
            stream.Position = end;
        }
        void End() => w.Write(new byte[wide ? 25 : 13]);
        foreach (var item in root.Items) Write(item);
        End();
        return stream.ToArray();
    }

    static byte[] Text(Item root, int version = 7400)
    {
        var text = new StringBuilder($"; FBX {version / 1000}.{version / 100 % 10}.0 project file\n; ----\n\n");
        static string Number(object n) => n switch
        {
            // Real exporters write these floats as whole numbers that have the same bits.
            float f => BitConverter.SingleToInt32Bits(f).ToString(CultureInfo.InvariantCulture),
            _ => ((IFormattable)n).ToString(null, CultureInfo.InvariantCulture)
        };
        void Write(Item item, string indent)
        {
            text.Append(indent).Append(item.Name).Append(": ").AppendJoin(", ", item.Values.Select(v => v switch
            {
                string s => '"' + s + '"',
                Array a => $"*{a.Length} {{\n{indent}\ta: {string.Join(",", a.Cast<object>().Select(n => item.Name == "KeyValueFloat" ? ((float)n).ToString("R", CultureInfo.InvariantCulture) : Number(n)))}\n{indent}}}",
                _ => Number(v)
            }));
            if (item.Items.Count > 0)
            {
                text.Append(" {\n");
                foreach (var child in item.Items) Write(child, indent + "\t");
                text.Append(indent).Append('}');
            }
            text.Append('\n');
        }
        foreach (var item in root.Items) Write(item, "");
        return Encoding.UTF8.GetBytes(text.ToString());
    }

    // A scene in the making: joints, takes and what hangs from what.
    sealed class File
    {
        public readonly Item Objects = new("Objects"), Links = new("Connections"), Root = new("");
        readonly Dictionary<(long, long, string), long> nodes = [];
        long next = 100;
        public File(int version = 7400) => Root.With(new Item("FBXHeaderExtension").With(new Item("FBXHeaderVersion", 1003), new Item("FBXVersion", version)), Objects, Links);
        public void Link(long from, long to, string? property = null) =>
            Links.With(property == null ? new Item("C", "OO", from, to) : new Item("C", "OP", from, to, property));
        public static Item P(string name, params object[] values) => new("P", [name, "", "", "A", .. values]);
        public long Add(string kind, string name, string type, params Item[] inside)
        {
            Objects.With(new Item(kind, ++next, name, type).With(inside));
            return next;
        }
        public long Joint(string name, long parent, V at, params Item[] settings)
        {
            long id = Add("Model", "Model::" + name, "LimbNode", new Item("Properties70").With([P("Lcl Translation", (double)at.X, (double)at.Y, (double)at.Z), P("RotationActive", 1), .. settings]));
            Link(id, parent);
            return id;
        }
        public (long Stack, long Layer) Take(string name, double? from = null, double? to = null)
        {
            var span = new Item("Properties70").With(from is { } f ? P("LocalStart", (long)(f * Second)) : null, to is { } t ? P("LocalStop", (long)(t * Second)) : null);
            long stack = Add("AnimationStack", "AnimStack::" + name, "", span), layer = Add("AnimationLayer", "AnimLayer::Base", "");
            Link(layer, stack);
            return (stack, layer);
        }
        public void Curve(long layer, long joint, string property, string axis, double[] times, float[] values, int[]? flags = null, float[]? slopes = null, int[]? runs = null)
        {
            long curve = Add("AnimationCurve", "AnimCurve::", "",
                new Item("KeyTime", times.Select(t => (long)Math.Round(t * Second)).ToArray()), new Item("KeyValueFloat", values),
                new Item("KeyAttrFlags", flags ?? [4]), new Item("KeyAttrDataFloat", slopes ?? new float[4]), new Item("KeyAttrRefCount", runs ?? [times.Length]));
            if (!nodes.TryGetValue((layer, joint, property), out long node))
            {
                nodes[(layer, joint, property)] = node = Add("AnimationCurveNode", "AnimCurveNode::T", "");
                Link(node, layer);
                Link(node, joint, property);
            }
            Link(curve, node, axis);
        }
    }

    static MotionFile Read(File file) => Read(Binary(file.Root));
    static MotionFile Read(byte[] data)
    {
        var motion = MotionFbx.Read(data);
        motion.Check();
        return motion;
    }
    static void Near(V expected, V actual, float within = 1e-4f) => Assert.True(V.Distance(expected, actual) < within, $"expected {expected}, got {actual}");
    static void Near(Quaternion expected, Quaternion actual) => Assert.True(Math.Abs(Quaternion.Dot(expected, actual)) > 1 - 1e-6f, $"expected {expected}, got {actual}");
    static Quaternion Turn(V axis, float degrees) => Quaternion.CreateFromAxisAngle(axis, degrees * MathF.PI / 180);
    static string Refused(byte[] data) => Assert.Throws<InvalidDataException>(() => Read(data)).Message;

    static File Walk(int version = 7400)
    {
        var file = new File(version);
        long hips = file.Joint("mixamorig:Hips", 0, new(0, 100, 0));
        long spine = file.Joint("mixamorig:Spine", hips, new(0, 10, 0));
        var (_, layer) = file.Take("Walk", 1, 3);
        file.Curve(layer, hips, "Lcl Translation", "d|X", [1, 3], [0, 40]);
        file.Curve(layer, hips, "Lcl Rotation", "d|Z", [1, 3], [0, 90]);
        file.Curve(layer, spine, "Lcl Rotation", "d|X", [1, 2, 3], [0, 90, 0], [0x408], [30, 90, 0, 0, 0, 0, 0, 0], [3]);
        return file;
    }

    public static TheoryData<string, int> Forms => new() { { "binary", 7400 }, { "binary", 7700 }, { "packed", 7300 }, { "packed", 7500 }, { "text", 7400 }, { "text", 7700 } };

    [Theory, MemberData(nameof(Forms))]
    public void EveryFormOfTheFileReadsTheSame(string form, int version)
    {
        var root = Walk(version).Root;
        var motion = Read(form == "text" ? Text(root, version) : Binary(root, version, form == "packed"));

        Assert.Equal([("mixamorig:Hips", -1), ("mixamorig:Spine", 0)], motion.Joints);
        Near(new V(0, 110, 0), motion.Rest[1].Place);
        var take = Assert.Single(motion.Takes);
        Assert.Equal("Walk", take.Name);
        Assert.Equal(2, take.Seconds, 4);
        var pose = take.At(1); // The take starts at second 1 of the file.
        Near(new V(20, 100, 0), pose[0].Place);
        Near(Turn(V.UnitZ, 45), pose[0].Turn);
        Near(new V(20 - 10 * MathF.Sin(MathF.PI / 4), 100 + 10 * MathF.Cos(MathF.PI / 4), 0), pose[1].Place);
        Near(Quaternion.Concatenate(Turn(V.UnitX, 90), Turn(V.UnitZ, 45)), pose[1].Turn);
        // Leaves at 30 degrees a second and arrives at 90: halfway is 45 + (30 - 90) / 8.
        Near(Quaternion.Concatenate(Turn(V.UnitX, 37.5f), Turn(V.UnitZ, 22.5f)), take.At(.5f)[1].Turn);
        Near(new V(40, 100, 0), take.At(99)[0].Place);
        Near(new V(0, 100, 0), take.At(float.NaN)[0].Place);
    }

    [Theory, InlineData(0, "XYZ"), InlineData(1, "XZY"), InlineData(2, "YZX"), InlineData(3, "YXZ"), InlineData(4, "ZXY"), InlineData(5, "ZYX")]
    public void TurnsHappenInTheOrderTheJointAsksFor(int order, string letters)
    {
        var file = new File();
        long joint = file.Joint("Hips", 0, default, File.P("RotationOrder", order), File.P("PreRotation", 0d, 0d, 25d), File.P("PostRotation", 35d, 0d, 0d), File.P("Lcl Rotation", 20d, 50d, 70d));
        file.Curve(file.Take("A").Layer, joint, "Lcl Translation", "d|X", [0, 1], [0, 1]);

        var expected = Quaternion.Inverse(Turn(V.UnitX, 35));
        foreach (char axis in letters)
            expected = Quaternion.Concatenate(expected, axis switch { 'X' => Turn(V.UnitX, 20), 'Y' => Turn(V.UnitY, 50), _ => Turn(V.UnitZ, 70) });
        expected = Quaternion.Concatenate(expected, Turn(V.UnitZ, 25));
        var motion = Read(file);
        Near(expected, motion.Rest[0].Turn);
        Near(expected, motion.Takes[0].At(.5f)[0].Turn);
    }

    [Fact]
    public void ExtraTurnsAreLeftOutWhenTheJointSwitchesThemOff()
    {
        var file = Walk();
        file.Joint("Prop", 0, default, File.P("PreRotation", 90d, 0d, 0d));
        file.Objects.Items[^1].Items[0].Items.Single(p => (string)p.Values[0] == "RotationActive").Values[4] = 0;
        Near(Quaternion.Identity, Read(file).Rest[2].Turn);
    }

    [Fact]
    public void JointsTurnAndScaleAroundTheirPivots()
    {
        var file = Walk();
        V move = new(1, 2, 3), turnPivot = new(4, 0, 1), turnOffset = new(0, 5, 0), scalePivot = new(0, 2, 2), scaleOffset = new(1, 1, 0), scale = new(2, 3, .5f);
        static Item Three(string name, V v) => File.P(name, (double)v.X, (double)v.Y, (double)v.Z);
        long parent = file.Joint("Pivoted", 0, move, Three("RotationPivot", turnPivot), Three("RotationOffset", turnOffset), Three("ScalingPivot", scalePivot),
            Three("ScalingOffset", scaleOffset), Three("Lcl Scaling", scale), File.P("Lcl Rotation", 0d, 0d, 90d));
        file.Joint("Child", parent, new(1, 1, 1));
        var whole = M.CreateTranslation(-scalePivot) * M.CreateScale(scale) * M.CreateTranslation(scalePivot + scaleOffset - turnPivot) *
            M.CreateRotationZ(MathF.PI / 2) * M.CreateTranslation(turnPivot + turnOffset + move);
        var motion = Read(file);
        int at = Array.FindIndex(motion.Joints, j => j.Name == "Pivoted");
        Near(whole.Translation, motion.Rest[at].Place);
        Near(V.Transform(V.One, whole), motion.Rest[at + 1].Place);
        Near(Turn(V.UnitZ, 90), motion.Rest[at + 1].Turn);
    }

    // 0 keeps scale along the joints, 1 nests plainly, 2 is Maya's segment scale compensate.
    [Theory, InlineData(0, 4, 6), InlineData(1, 4, 6), InlineData(2, 4, 5)]
    public void ScaleReachesThePlacesBelowIt(int inherit, float child, float tip)
    {
        var file = new File();
        long a = file.Joint("A", 0, V.Zero, File.P("Lcl Scaling", 2d, 2d, 2d));
        long b = file.Joint("B", a, new(0, 2, 0), File.P("InheritType", inherit));
        file.Joint("C", b, new(0, 1, 0), File.P("InheritType", inherit));
        file.Curve(file.Take("T").Layer, a, "Lcl Rotation", "d|X", [0, 1], [0, 0]);
        var pose = Read(file).Takes[0].At(0);
        Near(new V(0, child, 0), pose[1].Place);
        Near(new V(0, tip, 0), pose[2].Place);
    }

    [Fact]
    public void AScaledArmatureAboveTheSkeletonIsWorkedIn()
    {
        var file = new File();
        long armature = file.Add("Model", "Model::Armature", "Null", new Item("Properties70").With(File.P("Lcl Scaling", 100d, 100d, 100d), File.P("Lcl Rotation", -90d, 0d, 0d)));
        file.Link(armature, 0);
        long hips = file.Joint("Hips", armature, new(0, 0, 1));
        file.Curve(file.Take("Armature|Idle").Layer, hips, "Lcl Translation", "d|Z", [0, 1], [1, 2]);
        var motion = Read(file);
        Assert.Equal("Armature|Idle", motion.Takes[0].Name);
        Near(new V(0, 100, 0), motion.Rest[1].Place, 1e-3f);
        Near(new V(0, 150, 0), motion.Takes[0].At(.5f)[1].Place, 1e-3f);
        Near(Turn(V.UnitX, -90), motion.Rest[1].Turn);
    }

    [Fact]
    public void CurvesHoldStepAndEase()
    {
        var file = new File();
        long joint = file.Joint("Hips", 0, V.Zero);
        long layer = file.Take("T", 0, 3).Layer;
        // Held; held at the next value; straight.
        file.Curve(layer, joint, "Lcl Translation", "d|X", [0, 1, 2, 3], [1, 5, 7, 9], [2, 0x102, 4], new float[12], [1, 1, 2]);
        // Automatic slopes: the middle key follows its neighbours, 10 a second here, whatever the file stores.
        file.Curve(layer, joint, "Lcl Translation", "d|Y", [0, 1, 2, 3], [0, 10, 20, 30], [0x2108], [0, 0, 0, 0], [4]);
        // Automatic, but never past a key that is a peak.
        file.Curve(layer, joint, "Lcl Translation", "d|Z", [0, 1, 2, 3], [0, 10, 0, 0], [0x6108], new float[4], [4]);
        file.Curve(layer, joint, "Lcl Scaling", "d|X", [0, 3], [1, 1]);
        var take = Read(file).Takes[0];
        Near(new V(1, 5, 5), take.At(.5f)[0].Place);
        Near(new V(1, 9.9f, take.At(.99f)[0].Place.Z), take.At(.99f)[0].Place);
        Near(new V(5, 10, 10), take.At(1)[0].Place);
        Near(new V(7, 15, 5), take.At(1.5f)[0].Place);
        Near(new V(8, 25, 0), take.At(2.5f)[0].Place);
    }

    [Fact]
    public void WeightedHandlesBendTime()
    {
        var file = new File();
        long joint = file.Joint("Hips", 0, V.Zero);
        // Both handles flat and reaching 0.9 of the way: slow at the ends, nearly a jump in the middle.
        float weights = BitConverter.Int32BitsToSingle(9000 << 16 | 9000);
        file.Curve(file.Take("T").Layer, joint, "Lcl Translation", "d|X", [0, 1], [0, 1], [0x3000408, 0x408], [0, 0, weights, 0, 0, 0, 0, 0], [1, 1]);
        foreach (var data in new[] { Binary(file.Root), Text(file.Root) })
        {
            var take = Read(data).Takes[0];
            Assert.Equal(.5f, take.At(.5f)[0].Place.X, 3);
            // Solved by hand: at u = 0.2 the time is 0.3632 and the value is 0.104.
            Assert.Equal(.104f, take.At(.3632f)[0].Place.X, 3);
        }
    }

    [Fact]
    public void SeveralTakesKeepTheirNamesAndEmptyOnesAreDropped()
    {
        var file = Walk();
        file.Take("Take 001", 0, 5);
        long hips = (long)file.Objects.Items[0].Values[0];
        // No start or stop: the keys say how long it is.
        file.Curve(file.Take("Jump").Layer, hips, "Lcl Translation", "d|Y", [2, 2.5], [100, 200]);
        // A curve on something that is not a joint is not a take either.
        file.Curve(file.Take("Fade").Layer, 9999, "Opacity", "d|X", [0, 1], [0, 1]);
        var motion = Read(file);
        Assert.Equal(["Walk", "Jump"], motion.Takes.Select(t => t.Name));
        Assert.Equal(.5f, motion.Takes[1].Seconds, 4);
        Near(new V(0, 150, 0), motion.Takes[1].At(.25f)[0].Place);
    }

    [Fact]
    public void ALayerOnTopAddsToTheOneBelow()
    {
        var file = new File();
        long joint = file.Joint("Hips", 0, V.Zero);
        var (stack, layer) = file.Take("T", 0, 1);
        file.Curve(layer, joint, "Lcl Rotation", "d|Z", [0, 1], [0, 60]);
        file.Curve(layer, joint, "Lcl Translation", "d|X", [0, 1], [0, 10]);
        long top = file.Add("AnimationLayer", "AnimLayer::Top", "", new Item("Properties70").With(File.P("Weight", 50d)));
        file.Link(top, stack);
        file.Curve(top, joint, "Lcl Rotation", "d|X", [0, 1], [40, 40]);
        file.Curve(top, joint, "Lcl Translation", "d|X", [0, 1], [6, 6]);
        var pose = Read(file).Takes[0].At(.5f)[0];
        Near(new V(8, 0, 0), pose.Place);
        Near(Quaternion.Concatenate(Turn(V.UnitX, 20), Turn(V.UnitZ, 30)), pose.Turn);
    }

    static double[] Bind(M m) => [m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44];

    [Fact]
    public void RestComesFromTheSkinThenTheBindPoseThenTheJoint()
    {
        var file = Walk();
        long hips = (long)file.Objects.Items[0].Values[0], spine = (long)file.Objects.Items[1].Values[0];
        long head = file.Joint("Head", spine, new(0, 20, 0));
        var atHips = M.CreateScale(2) * M.CreateRotationY(.7f) * M.CreateTranslation(1, 90, 2);
        var atSpine = M.CreateRotationZ(MathF.PI / 2) * M.CreateTranslation(0, 105, 0);
        file.Link(hips, file.Add("Deformer", "SubDeformer::", "Cluster", new Item("TransformLink", Bind(atHips))));
        file.Add("Pose", "Pose::Bind", "BindPose", new Item("Type", "BindPose"),
            new Item("PoseNode").With(new Item("Node", hips), new Item("Matrix", Bind(M.Identity))),
            new Item("PoseNode").With(new Item("Node", spine), new Item("Matrix", Bind(atSpine))));
        var rest = Read(file).Rest;
        Near(new V(1, 90, 2), rest[0].Place);
        Near(Turn(V.UnitY, .7f * 180 / MathF.PI), rest[0].Turn);
        Near(new V(0, 105, 0), rest[1].Place);
        // The head is in neither, so it hangs from where the spine was put.
        Near(new V(-20, 105, 0), rest[2].Place);
        Near(Turn(V.UnitZ, 90), rest[2].Turn);
    }

    [Fact]
    public void MeshesAreOnlyThereToHoldJointsTogether()
    {
        var file = new File();
        long mesh = file.Add("Model", "Model::Body", "Mesh", new Item("Properties70").With(File.P("Lcl Translation", 0d, 5d, 0d)));
        long hat = file.Add("Model", "Model::Hat", "Mesh");
        file.Link(mesh, 0);
        file.Link(hat, mesh);
        long hips = file.Joint("Hips", mesh, new(0, 1, 0));
        file.Joint("Hips", hips, new(0, 1, 0)); // Two joints with one name are both kept.
        file.Curve(file.Take("T").Layer, hips, "Lcl Translation", "d|X", [0, 1], [0, 1]);
        var motion = Read(file);
        Assert.Equal([("Body", -1), ("Hips", 0), ("Hips", 1)], motion.Joints);
        Near(new V(0, 7, 0), motion.Rest[2].Place);
    }

    [Fact]
    public void OtherFilesAndOldFilesAreRefusedInPlainWords()
    {
        Assert.Contains("not an FBX", Refused("hello"u8.ToArray()));
        Assert.Contains("not an FBX", Refused([]));
        Assert.Contains("FBX 2013 or newer", Refused(Binary(Walk().Root, 6100)));
        Assert.Contains("FBX 2013 or newer", Refused("; FBX 6.1.0 project file\nFBXHeaderExtension:  {\n\tFBXVersion: 6100\n}\n"u8.ToArray()));
        Assert.Contains("no skeleton", Refused(Binary(new File().Root)));
        var still = new File();
        still.Joint("Hips", 0, V.One);
        Assert.Contains("no animation", Refused(Binary(still.Root)));
    }

    [Fact]
    public void AJointThatIsItsOwnParentIsRefused()
    {
        var file = Walk();
        long a = file.Add("Model", "Model::A", "LimbNode"), b = file.Add("Model", "Model::B", "LimbNode");
        file.Link(a, b);
        file.Link(b, a);
        Assert.Contains("its own parent", Refused(Binary(file.Root)));
    }

    [Fact]
    public void AVeryLongChainOfJointsIsReadWithoutRunningOutOfStack()
    {
        var file = new File();
        long joint = 0, first = 0;
        for (int i = 0; i < 4096; i++) { joint = file.Joint("J" + i, joint, new(0, 1, 0)); if (i == 0) first = joint; }
        file.Curve(file.Take("T").Layer, first, "Lcl Translation", "d|X", [0, 1], [0, 1]);
        Near(new V(1, 4096, 0), Read(file).Takes[0].At(1)[^1].Place);
        file.Joint("One more", joint, V.Zero);
        Assert.Contains("too many joints", Refused(Binary(file.Root)));
    }

    [Fact]
    public void NumbersThatMakeNoSenseAreRefused()
    {
        foreach (float bad in new[] { float.NaN, float.PositiveInfinity, 1e30f })
        {
            var file = Walk();
            file.Curve(file.Take("T").Layer, (long)file.Objects.Items[0].Values[0], "Lcl Translation", "d|X", [0, 1], [0, bad]);
            Assert.Contains("make no sense", Refused(Binary(file.Root)));
        }
        var moved = Walk();
        moved.Joint("Lost", 0, new(float.NaN, 0, 0));
        Assert.Contains("make no sense", Refused(Binary(moved.Root)));
    }

    [Fact]
    public void CountsTheFileCannotHoldAreRefusedBeforeMemoryIsUsed()
    {
        // The first array in the file is a list of key times: its count comes right after its kind.
        foreach (bool zip in new[] { false, true })
            foreach (int count in new[] { -1, int.MaxValue, 30_000_000, 3 })
            {
                var data = Binary(Walk().Root, 7400, zip);
                int at = data.AsSpan().IndexOf("KeyTimel"u8) + 8;
                BitConverter.TryWriteBytes(data.AsSpan(at), count);
                long before = GC.GetAllocatedBytesForCurrentThread();
                Refused(data);
                Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 5_000_000);
            }
        var text = Encoding.UTF8.GetString(Text(Walk().Root));
        Refused(Encoding.UTF8.GetBytes(text.Replace("KeyTime: *2", "KeyTime: *2000000000")));
        // A real bomb: 41 million numbers that are all nothing, packed small.
        var file = Walk();
        file.Curve(file.Take("T").Layer, 9999, "Lcl Translation", "d|X", new double[20], new float[20]);
        file.Objects.Items[^2].Items[0] = new Item("KeyTime", new long[41_000_000]);
        Assert.Contains("too long", Refused(Binary(file.Root, 7400, true)));
    }

    [Theory, InlineData('b', 1), InlineData('i', 7), InlineData('d', 15)]
    public void AnArrayOneByteShortIsRefused(char kind, int bytes)
    {
        var file = Walk();
        file.Curve(file.Take("T").Layer, (long)file.Objects.Items[0].Values[0], "Lcl Translation", "d|X", [0, 1], [0, 1]);
        var curve = file.Objects.Items.Last(i => i.Name == "AnimationCurve");
        curve.Items[1] = new Item("KeyValueFloat", (kind, 2, new byte[bytes]));
        Assert.Contains("damaged", Refused(Binary(file.Root)));
    }

    [Fact]
    public void WithoutASkinTheStandingPoseWithoutTurnsIsTheOtherGuess()
    {
        var file = new File();
        long hips = file.Joint("Hips", 0, new(0, 10, 0), File.P("Lcl Rotation", 0d, 0d, 90d), File.P("PreRotation", 90d, 0d, 0d));
        file.Joint("Spine", hips, new(0, 1, 0));
        file.Curve(file.Take("T").Layer, hips, "Lcl Translation", "d|X", [0, 1], [0, 1]);
        var motion = Read(file);
        Assert.False(motion.SureRest);
        // The joint's own turn (Z) comes before the one built into it (X).
        Near(new V(-1, 10, 0), motion.Rest[1].Place);
        Near(new V(0, 10, 1), Assert.Single(motion.OtherRests)[1].Place);
    }

    [Fact]
    public void NewerFilesCountTimeInTheirOwnTicks()
    {
        var file = Walk();
        var header = file.Root.Items[0];
        header.Items[0] = new Item("FBXHeaderVersion", 1004);
        header.With(new Item("OtherFlags").With(new Item("TCDefinition", 0)));
        Assert.Equal(2 * 46186158000f / 141120000, Read(file).Takes[0].Seconds, 1f);
        header.Items[^1] = new Item("OtherFlags").With(new Item("TCDefinition", 127));
        Assert.Equal(2, Read(file).Takes[0].Seconds, 1e-3f);
    }

    [Fact]
    public void NestingWithoutEndIsRefused()
    {
        var deep = new Item("Deep");
        for (int i = 0; i < 100; i++) deep = new Item("Deep").With(deep);
        var file = Walk();
        file.Objects.With(deep);
        Assert.Contains("damaged", Refused(Binary(file.Root)));
        Assert.Contains("damaged", Refused(Text(file.Root)));
        Assert.Contains("damaged", Refused(Encoding.UTF8.GetBytes("; FBX 7.4.0 project file\n" + string.Concat(Enumerable.Repeat("A: {", 200_000)))));
    }

    [Fact]
    public void AFileCutShortOrScrambledNeverFailsInAnyOtherWay()
    {
        var random = new Random(7);
        foreach (var whole in new[] { Binary(Walk().Root), Binary(Walk().Root, 7700, true), Text(Walk().Root) })
        {
            for (int length = 0; length < whole.Length; length += 3) Try(whole[..length]);
            for (int n = 0; n < 2000; n++)
            {
                var data = (byte[])whole.Clone();
                for (int k = random.Next(1, 12); k > 0; k--) data[random.Next(data.Length)] = (byte)random.Next(256);
                Try(data);
            }
        }
        static void Try(byte[] data)
        {
            try
            {
                foreach (var take in MotionFbx.Read(data).Takes)
                    foreach (var joint in take.At(take.Seconds / 2)) Assert.Equal(1, joint.Turn.Length(), 3);
            }
            catch (InvalidDataException) { }
        }
    }
}
