using System.Buffers.Text;
using System.IO.Compression;
using System.Text;

namespace Studio;

// Reads the skeleton and its animations out of an FBX 7 file, in its binary or its text form.
// Files are untrusted: every count is checked before memory is set aside for it, and arrays are
// only unpacked when the animation needs them, so meshes and pictures cost nothing.
internal static class MotionFbx
{
    const int DeepestNode = 64, MostJoints = 4096, MostTakes = 1000, MostLayers = 100;
    const long MostParts = 6_000_000, MostNumbers = 40_000_000;
    static InvalidDataException Damaged() => new("This FBX file is damaged or incomplete. Export it again.");

    public static MotionFile Read(byte[] data) => new Document(data).Build();

    // ---- The file as a tree -------------------------------------------------------------

    sealed class Part(string name)
    {
        public readonly string Name = name;
        public readonly List<object> Values = []; // long, double, string or Packed
        public readonly List<Part> Parts = [];
        Dictionary<string, Part>? named;
        // A setting is written as P: "its name", ..., so those are found by that name.
        // Looked up in one step, or a file could make the same search again and again.
        public Part? this[string name]
        {
            get
            {
                if (named == null) { named = []; foreach (var p in Parts) named.TryAdd(p.Name == "P" ? p.Text(0) : p.Name, p); }
                return named.GetValueOrDefault(name);
            }
        }
        public string Text(int i) => i < Values.Count && Values[i] is string s ? s : "";
        public long Whole(int i) => i < Values.Count ? Values[i] switch { long l => l, double d => (long)d, _ => 0 } : 0;
        public double? Number(int i) => i < Values.Count ? Values[i] switch { long l => l, double d => d, _ => null } : null;
    }
    // Where an array sits in the file. Kind is the FBX letter, or 't' for numbers written as text.
    readonly record struct Packed(char Kind, int Count, bool Zipped, int Start, int Length);

    // None of these say anything about how a skeleton moves.
    static readonly HashSet<string> Skipped = ["Geometry", "Material", "Texture", "Video", "NodeAttribute", "Implementation",
        "BindingTable", "SceneInfo", "Takes", "Audio", "AudioLayer", "Constraint", "Documents", "References"];

    ref struct Reader(byte[] data)
    {
        readonly ReadOnlySpan<byte> data = data;
        int at = 0;
        long parts = 0;
        bool wide = false;

        void Count() { if (++parts > MostParts) throw new InvalidDataException("This FBX file has too much in it to be read as an animation."); }
        int Bytes(ulong count, int end)
        {
            if (count > (ulong)(end - at)) throw Damaged();
            at += (int)count;
            return at - (int)count;
        }
        uint U32(int end) => BitConverter.ToUInt32(data.Slice(Bytes(4, end), 4));
        ulong Size(int end) => wide ? BitConverter.ToUInt64(data.Slice(Bytes(8, end), 8)) : U32(end);

        // Root's parts are the top level of the file; its only value is the version.
        public Part Read()
        {
            var root = new Part("");
            bool binary = data.StartsWith("Kaydara FBX Binary  "u8);
            int version = 0;
            if (binary && data.Length < 27) throw Damaged();
            if (binary) { at = 23; version = Supported(U32(data.Length)); wide = version >= 7500; }
            else
            {
                if (data.StartsWith("\uFEFF"u8)) at = 3;
                Blank();
                if (!data[at..].StartsWith(";"u8) && !data[at..].StartsWith("FBXHeaderExtension"u8))
                    throw new InvalidDataException("This is not an FBX file, or it is damaged.");
                // Old files say so in the first line, and are written too differently to go on.
                int mark = data[..Math.Min(data.Length, 200)].IndexOf("; FBX "u8);
                if (mark >= 0 && mark + 8 < data.Length && data[mark + 6] is >= (byte)'1' and <= (byte)'6' && data[mark + 7] == '.') Supported(6000);
            }
            while (at < data.Length)
            {
                var part = binary ? Binary(data.Length, 0) : Written(0, true);
                if (part == null) break;
                root.Parts.Add(part);
                if (part.Name == "FBXHeaderExtension" && !binary && part["FBXVersion"] is { } said) version = Supported(said.Whole(0));
            }
            root.Values.Add((long)(version == 0 ? 7000 : version));
            return root;
        }
        static int Supported(long version) => version switch
        {
            <= 0 or >= 10000 => throw Damaged(),
            < 7000 => throw new InvalidDataException("This FBX file is in an old format. Open it in the program it came from and re-export as FBX 2013 or newer."),
            _ => (int)version
        };

        // Null marks the end of a list of parts.
        Part? Binary(int end, int depth)
        {
            if (depth > DeepestNode) throw Damaged();
            Count();
            ulong stop = Size(end), values = Size(end), valueBytes = Size(end);
            int letters = data[Bytes(1, end)];
            if (stop == 0) return null;
            string name = Encoding.UTF8.GetString(data.Slice(Bytes((ulong)letters, end), letters));
            if (stop < (ulong)at || stop > (ulong)end) throw Damaged();
            int last = (int)stop;
            var part = new Part(name);
            if (Skipped.Contains(name)) { at = last; return part; }
            int valuesEnd = Bytes(valueBytes, last) + (int)valueBytes;
            at = valuesEnd - (int)valueBytes;
            // A kind of value from a newer version cannot be stepped over, so the rest of the list is left out.
            for (ulong i = 0; i < values && Value(valuesEnd) is { } value; i++) { Count(); part.Values.Add(value); }
            at = valuesEnd;
            while (at < last && Binary(last, depth + 1) is { } child) part.Parts.Add(child);
            at = last;
            return part;
        }
        object? Value(int end)
        {
            char kind = (char)data[Bytes(1, end)];
            if (kind is 'S' or 'R')
            {
                uint length = U32(end);
                var bytes = data.Slice(Bytes(length, end), (int)length);
                return kind == 'S' ? Encoding.UTF8.GetString(bytes) : "";
            }
            if (kind is 'f' or 'd' or 'l' or 'i' or 'b' or 'c')
            {
                uint count = U32(end), zipped = U32(end), size = U32(end);
                return count <= int.MaxValue && zipped <= 1 ? new Packed(kind, (int)count, zipped == 1, Bytes(size, end), (int)size) : throw Damaged();
            }
            return kind switch
            {
                'Y' => (long)BitConverter.ToInt16(data.Slice(Bytes(2, end), 2)),
                'C' or 'B' or 'Z' => (long)data[Bytes(1, end)],
                'I' => (long)(int)U32(end),
                'L' => BitConverter.ToInt64(data.Slice(Bytes(8, end), 8)),
                'F' => (double)BitConverter.ToSingle(data.Slice(Bytes(4, end), 4)),
                'D' => BitConverter.ToDouble(data.Slice(Bytes(8, end), 8)),
                _ => null
            };
        }

        // Spaces, line ends and comments.
        void Blank()
        {
            while (at < data.Length)
                if (data[at] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n') at++;
                else if (data[at] == ';') { int line = data[at..].IndexOf((byte)'\n'); at = line < 0 ? data.Length : at + line; }
                else break;
        }
        // A name or a number: everything up to the next space or mark.
        ReadOnlySpan<byte> Word()
        {
            int length = data[at..].IndexOfAny(" \t\r\n:,{};\"*"u8), start = at;
            return data[start..(at = length < 0 ? data.Length : at + length)];
        }
        // Written text has no closing count, so a value ends where the next "Name:" begins.
        Part? Written(int depth, bool keep)
        {
            if (depth > DeepestNode) throw Damaged();
            Blank();
            if (at >= data.Length || data[at] == '}') return null;
            var name = Word();
            Blank();
            if (name.Length == 0 || at >= data.Length || data[at++] != ':') throw Damaged();
            var part = new Part(keep ? Encoding.UTF8.GetString(name) : "");
            keep = keep && !Skipped.Contains(part.Name);
            while (true)
            {
                Blank();
                if (at >= data.Length) break;
                object value;
                int start = at;
                if (data[at] == ',') { at++; continue; }
                if (data[at] == '"')
                {
                    int close = data[++at..].IndexOf((byte)'"');
                    if (close < 0) throw Damaged();
                    value = keep ? Encoding.UTF8.GetString(data.Slice(at, close)).Replace("&quot;", "\"") : "";
                    at += close + 1;
                }
                else if (data[at] == '*')
                {
                    at++;
                    if (!Utf8Parser.TryParse(Word(), out int count, out _) || count < 0) throw Damaged();
                    Blank();
                    int close = data[at..].IndexOf((byte)'}');
                    if (close < 1 || data[at] != '{') throw Damaged();
                    value = new Packed('t', count, false, at + 1, close - 1);
                    at += close + 1;
                }
                else if (data[at] is (byte)'{' or (byte)'}') break;
                else
                {
                    var word = Word();
                    if (word.Length == 0) throw Damaged();
                    if (at < data.Length && data[at] == ':') { at = start; break; }
                    value = Utf8Parser.TryParse(word, out long whole, out int used) && used == word.Length ? whole
                        : Utf8Parser.TryParse(word, out double real, out used) && used == word.Length ? real
                        : keep ? Encoding.UTF8.GetString(word) : "";
                }
                if (keep) { Count(); part.Values.Add(value); }
            }
            if (at < data.Length && data[at] == '{')
            {
                at++;
                while (Written(depth + 1, keep) is { } child) if (keep) { Count(); part.Parts.Add(child); }
                if (at >= data.Length) throw Damaged();
                at++;
            }
            return part;
        }
    }

    // ---- Curves -------------------------------------------------------------------------

    // One number changing over time, in seconds. Runs of keys share their settings in FBX:
    // Setting says which of them each key uses, and Slopes holds four numbers for each.
    sealed class Curve
    {
        const int Hold = 2, Cubic = 8, FromNext = 0x100, Tcb = 0x200, Drawn = 0x400, Flatten = 0x1000, EvenTime = 0x2000, NoOvershoot = 0x4000;
        // Frame times are floats, so a jump on a frame must not be missed by a rounding error.
        const double Near = 1e-5;
        public required double[] Time, Value;
        public int[] Setting = [], Flags = [];
        public double[] Slopes = [];

        // Many face shapes can share one long curve, so these are worked out once for each curve and kept.
        double? changes; bool? moves;
        // When it last changes. The keys after that only hold the same value.
        public double Changes { get { if (changes == null) { int i = Time.Length - 1; while (i > 0 && Value[i] == Value[i - 1]) i--; changes = Time[i]; } return changes.Value; } }
        // Whether it is ever anything but zero.
        public bool Moves => moves ??= Array.Exists(Value, v => v != 0);
        public double At(double t)
        {
            // The last key that has been reached. Two keys at one time are a jump, and the later one counts.
            int i = -1, beyond = Time.Length;
            while (beyond - i > 1) { int middle = (i + beyond) / 2; if (Time[middle] <= t + Near) i = middle; else beyond = middle; }
            if (i < 0) return Value[0];
            if (i >= Time.Length - 1) return Value[^1];
            double a = Value[i], b = Value[i + 1], step = Time[i + 1] - Time[i], u = Math.Clamp((t - Time[i]) / step, 0, 1);
            int flags = Flags[Setting[i]];
            if ((flags & Hold) != 0) return (flags & FromNext) != 0 && t - Time[i] > Near ? b : a;
            if ((flags & Cubic) == 0) return a + (b - a) * u;
            var s = Segment(i);
            double along = u;
            if (s.LeaveWeight != 1 / 3d || s.ArriveWeight != 1 / 3d)
            {
                // Weighted handles bend time as well, so look for the point that is at this time.
                double low = 0, high = 1;
                for (int n = 0; n < 45; n++, along = (low + high) / 2)
                    if (Bend(along, 0, s.LeaveWeight, 1 - s.ArriveWeight, 1) < u) low = along; else high = along;
            }
            return Bend(along, a, a + s.Leave * s.LeaveWeight * step, b - s.Arrive * s.ArriveWeight * step, b);
        }
        static double Bend(double u, double a, double b, double c, double d) =>
            (1 - u) * (1 - u) * ((1 - u) * a + 3 * u * b) + u * u * (3 * (1 - u) * c + u * d);
        // The slope and handle length at both ends of the stretch from key i to the next.
        (double Leave, double LeaveWeight, double Arrive, double ArriveWeight) Segment(int i)
        {
            int k = Setting[i], flags = Flags[k], next = Flags[Setting[i + 1]];
            double leave = Worked(flags) ? Tangent(i, false) : Slopes[4 * k];
            double arrive = Worked(next) ? Tangent(i + 1, true) : (flags & Tcb) != 0 ? 0 : Slopes[4 * k + 1];
            return (leave, Weight(k, false), arrive, Weight(k, true));
        }
        static bool Worked(int flags) => (flags & Cubic) != 0 && ((flags & Tcb) != 0 || (flags & Drawn) == 0);
        // Both weights are packed in one number, in ten-thousandths.
        double Weight(int k, bool arriving)
        {
            if ((Flags[k] & (arriving ? 0x2000000 : 0x1000000)) == 0) return 1 / 3d;
            uint bits = BitConverter.SingleToUInt32Bits((float)Slopes[4 * k + 2]);
            return Math.Min((arriving ? bits >> 16 : bits & 0xffff) * .0001, 1);
        }
        // Automatic slopes are not stored in the file; they follow from the keys on either side.
        double Tangent(int i, bool arriving)
        {
            int k = Setting[i], flags = Flags[k];
            bool left = i > 0 && Time[i] > Time[i - 1], right = i + 1 < Time.Length && Time[i + 1] > Time[i];
            double before = left ? Time[i] - Time[i - 1] : 0, after = right ? Time[i + 1] - Time[i] : 0;
            double a = left ? (Value[i] - Value[i - 1]) / before : 0, b = right ? (Value[i + 1] - Value[i]) / after : 0;
            if ((flags & Tcb) != 0)
            {
                double tight = 1 - Slopes[4 * k], sharp = Slopes[4 * k + 1] * (arriving ? 1 : -1), bias = Slopes[4 * k + 2];
                return (left && right ? .5 : 1) * tight * ((1 + bias) * (1 - sharp) * a + (1 - bias) * (1 + sharp) * b);
            }
            if ((flags & Flatten) != 0 && (left && Math.Abs(a * before) < 1e-9 || right && Math.Abs(b * after) < 1e-9)) return 0;
            if (!left || !right) return (flags & NoOvershoot) != 0 ? 0 : a + b;
            double slope = (a * before + b * after) / (before + after);
            if ((flags & EvenTime) == 0) slope = (slope + (a * after + b * before) / (before + after)) / 2;
            if ((flags & NoOvershoot) == 0) return slope;
            if (slope * a <= 0 || slope * b <= 0) return 0;
            double most = Math.Min(Math.Abs(a) / Math.Max(Weight(Setting[i - 1], true), 1e-9), Math.Abs(b) / Math.Max(Weight(k, false), 1e-9));
            return Math.CopySign(Math.Min(Math.Abs(slope), most), slope);
        }
    }

    // ---- Joints -------------------------------------------------------------------------

    readonly record struct D3(double X, double Y, double Z)
    {
        public static D3 operator +(D3 a, D3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static D3 operator -(D3 a, D3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static D3 operator *(D3 a, D3 b) => new(a.X * b.X, a.Y * b.Y, a.Z * b.Z);
        public static D3 operator *(D3 a, double s) => new(a.X * s, a.Y * s, a.Z * s);
        public static D3 operator *(D3 v, in Turned m) => m.X * v.X + m.Y * v.Y + m.Z * v.Z;
        public double Dot(D3 b) => X * b.X + Y * b.Y + Z * b.Z;
        public D3 Cross(D3 b) => new(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
        public D3 Map(D3 b, Func<double, double, double> f) => new(f(X, b.X), f(Y, b.Y), f(Z, b.Z));
    }
    // Three rows, used the way System.Numerics uses them: child * parent.
    readonly record struct Turned(D3 X, D3 Y, D3 Z)
    {
        public static readonly Turned None = new(new(1, 0, 0), new(0, 1, 0), new(0, 0, 1));
        public static Turned operator *(in Turned a, in Turned b) => new(a.X * b, a.Y * b, a.Z * b);
        public Turned Back => new(new(X.X, Y.X, Z.X), new(X.Y, Y.Y, Z.Y), new(X.Z, Y.Z, Z.Z));
        public Turned Scaled(D3 s) => new(X * s.X, Y * s.Y, Z * s.Z);
        // The turn inside a matrix that may also scale, mirror or lean. Turning the matrix turns the
        // answer by exactly as much, so motion measured against the rest pose is always right.
        public Turned? Straight()
        {
            double x = Math.Sqrt(X.Dot(X));
            if (!(x > 1e-12)) return null;
            D3 along = X * (1 / x), side = Y - along * along.Dot(Y);
            double y = Math.Sqrt(side.Dot(side));
            if (!(y > 1e-9 * Math.Sqrt(Y.Dot(Y))) || !(y > 1e-12)) return null;
            side *= 1 / y;
            return new(along, side, along.Cross(side));
        }
        public Quaternion Quaternion() => System.Numerics.Quaternion.Normalize(System.Numerics.Quaternion.CreateFromRotationMatrix(new M(
            (float)X.X, (float)X.Y, (float)X.Z, 0, (float)Y.X, (float)Y.Y, (float)Y.Z, 0, (float)Z.X, (float)Z.Y, (float)Z.Z, 0, 0, 0, 0, 1)));
        // Order is FBX's own numbering; the first letter is the turn that happens first.
        public static Turned Euler(D3 degrees, int order = 0)
        {
            var (sx, cx) = Math.SinCos(degrees.X * (Math.PI / 180));
            var (sy, cy) = Math.SinCos(degrees.Y * (Math.PI / 180));
            var (sz, cz) = Math.SinCos(degrees.Z * (Math.PI / 180));
            Turned x = new(new(1, 0, 0), new(0, cx, sx), new(0, -sx, cx)), y = new(new(cy, 0, -sy), new(0, 1, 0), new(sy, 0, cy)),
                z = new(new(cz, sz, 0), new(-sz, cz, 0), new(0, 0, 1));
            return order switch { 1 => x * z * y, 2 => y * z * x, 3 => y * x * z, 4 => z * x * y, 5 => z * y * x, _ => x * y * z };
        }
    }

    // A joint in the file's world, which is Frame scaled by Scale. FBX hands scale down in three
    // ways, so the scale that stays along the joints is kept out of Frame. Handed is what came from above.
    readonly record struct Posed(D3 Handed, D3 Scale, Turned Frame, D3 Place)
    {
        public static readonly Posed World = new(new(1, 1, 1), new(1, 1, 1), Turned.None, default);
        public Placed Placed()
        {
            // A joint shrunk to nothing points nowhere, so its own scale is left out then.
            var turn = (Frame.Scaled(Scale).Straight() ?? Frame.Straight() ?? Turned.None).Quaternion();
            var place = new V((float)Place.X, (float)Place.Y, (float)Place.Z);
            return float.IsFinite(turn.LengthSquared()) && float.IsFinite(place.X + place.Y + place.Z) ? new(turn, place)
                : throw new InvalidDataException("This FBX file has a joint in an impossible place.");
        }
    }

    sealed class Joint
    {
        public string Name = "";
        public int Parent = -1, Order;
        public long Inherit;
        public D3 Move, Turn, Scale, TurnOffset, TurnPivot, ScaleOffset, ScalePivot;
        public Turned Pre, PostBack;
        public double[]? Bind; // Its place when the skin was attached.

        public Posed Rest(in Posed parent)
        {
            if (Bind == null) return Pose(Move, Turned.Euler(Turn, Order), Scale, parent);
            var all = new Turned(new(Bind[0], Bind[1], Bind[2]), new(Bind[4], Bind[5], Bind[6]), new(Bind[8], Bind[9], Bind[10]));
            static double Undo(double s) => Math.Abs(s) > 1e-9 ? 1 / s : 1;
            return new(new(1, 1, 1), Scale, all.Scaled(new(Undo(Scale.X), Undo(Scale.Y), Undo(Scale.Z))), new(Bind[12], Bind[13], Bind[14]));
        }
        public Posed Pose(D3 move, in Turned spin, D3 scale, in Posed parent)
        {
            var turn = PostBack * spin * Pre;
            var place = (ScaleOffset + ScalePivot - TurnPivot - ScalePivot * scale) * turn + TurnPivot + TurnOffset + move;
            var (handed, above) = Inherit switch
            {
                0 => (parent.Scale, parent.Frame),                           // Scale passes the turn and stays along the joint.
                2 => (parent.Handed, parent.Frame),                          // Maya's segment scale compensate skips the parent's own.
                _ => (new D3(1, 1, 1), parent.Frame.Scaled(parent.Scale))    // Plain nesting.
            };
            return new(handed, handed * scale, turn * above, place * parent.Scale * parent.Frame + parent.Place);
        }
    }

    // ---- Layers -------------------------------------------------------------------------

    // Adds and Mixes come from the layer's blend mode; a layer that does neither replaces what is below.
    sealed class Layer
    {
        public bool Adds, Mixes, TurnsAsAngles, ScalesAsSum;
        public double Share;
        public Curve? Fade;
        public double Weight(double t) => Math.Clamp(Fade?.At(t) / 100 ?? Share, 0, 1);
    }
    // What one layer says about one joint's place, turn or scale. An axis without a curve stands still.
    sealed record Track(Layer Layer, Curve?[] Curves, D3 Still)
    {
        public D3 At(double t) => new(Curves[0]?.At(t) ?? Still.X, Curves[1]?.At(t) ?? Still.Y, Curves[2]?.At(t) ?? Still.Z);
    }
    static D3 Mix(List<Track>? tracks, D3 value, double t, bool scale)
    {
        foreach (var track in tracks ?? [])
        {
            var (layer, said) = (track.Layer, track.At(t));
            if (!layer.Mixes) { value = said; continue; }
            double w = layer.Weight(t);
            static double Power(double v, double e) => e <= 0 ? 1 : e >= 1 ? v : Math.CopySign(Math.Pow(Math.Abs(v), e), v);
            if (scale && !layer.ScalesAsSum)
                value = value.Map(said, (a, b) => (layer.Adds ? a : Power(a, 1 - w)) * Power(b, w));
            else value = (layer.Adds ? value : value * (1 - w)) + said * w;
        }
        return value;
    }
    static Turned Spin(List<Track>? tracks, D3 angles, int order, double t)
    {
        Turned? turn = null;
        foreach (var track in tracks ?? [])
        {
            var (layer, said) = (track.Layer, track.At(t));
            if (!layer.Mixes) { (angles, turn) = (said, null); continue; }
            double w = layer.Weight(t);
            if (layer.TurnsAsAngles && turn == null) { angles = (layer.Adds ? angles : angles * (1 - w)) + said * w; continue; }
            Turned under = turn ?? Turned.Euler(angles, order), over = Turned.Euler(said, order);
            turn = layer.Adds ? Part(over, w) * under : Part(over * under.Back, w) * under;
        }
        return turn ?? Turned.Euler(angles, order);
        static Turned Part(in Turned whole, double w)
        {
            if (w >= 1) return whole;
            var m = M.CreateFromQuaternion(Quaternion.Slerp(Quaternion.Identity, whole.Quaternion(), (float)w));
            return new(new(m.M11, m.M12, m.M13), new(m.M21, m.M22, m.M23), new(m.M31, m.M32, m.M33));
        }
    }

    // ---- Putting it together ------------------------------------------------------------

    sealed class Document
    {
        readonly byte[] data;
        readonly int version;
        readonly double ticks = 46186158000; // in one second
        readonly Part? defaults;
        readonly Dictionary<long, Part> objects = [];
        readonly List<(long From, long To, string? Property)> links = [];
        readonly Dictionary<long, Curve?> curves = [];
        long numbers = 0;

        public Document(byte[] data)
        {
            this.data = data;
            var root = new Reader(data).Read();
            version = (int)root.Whole(0);
            // Newer files may count time in different ticks, and say so here. 127 means the old ones.
            var header = root["FBXHeaderExtension"];
            bool newTicks = version >= 8000;
            if (header?["OtherFlags"]?["TCDefinition"] is { } clock && header["FBXHeaderVersion"]?.Whole(0) >= 1004) newTicks = clock.Whole(0) != 127;
            if (newTicks) ticks = 141120000;
            defaults = root["Definitions"]?.Parts.Find(p => p.Name == "ObjectType" && p.Text(0) == "Model")?["PropertyTemplate"]?["Properties70"];
            foreach (var part in root["Objects"]?.Parts ?? []) if (part.Values.Count > 0) objects.TryAdd(part.Whole(0), part);
            foreach (var link in root["Connections"]?.Parts ?? [])
                if (link.Text(0) is "OO" or "OP") links.Add((link.Whole(1), link.Whole(2), link.Text(0) == "OP" ? link.Text(3) : null));
        }

        // Binary files write "Name, 0, 1, Class" and text files write "Class::Name".
        static string NameOf(Part part)
        {
            string name = part.Text(1), kind = part.Name switch { "Model" => "Model::", "Deformer" => "SubDeformer::", _ => "AnimStack::" };
            int mark = name.IndexOf("\0\u0001", StringComparison.Ordinal);
            return mark >= 0 ? name[..mark] : name.StartsWith(kind, StringComparison.Ordinal) ? name[kind.Length..] : name;
        }
        bool Is(long id, string kind) => objects.TryGetValue(id, out var part) && part.Name == kind;
        static double? Setting(Part owner, string name) => owner["Properties70"]?[name]?.Number(4);
        static D3 Checked(double x, double y, double z) =>
            Math.Abs(x) < 1e15 && Math.Abs(y) < 1e15 && Math.Abs(z) < 1e15 ? new(x, y, z) : throw Nonsense();
        static InvalidDataException Nonsense() => new("This FBX file has numbers in it that make no sense. Export it again.");

        void Room(int more)
        {
            if (numbers + more > MostNumbers) throw new InvalidDataException("The animation in this FBX file is too long.");
            numbers += more;
        }
        double[] Numbers(Part? part)
        {
            if (part == null) return [];
            if (part.Values is not [Packed p, ..])
            {
                Room(part.Values.Count);
                return [.. part.Values.Select((_, i) => part.Number(i) ?? throw Damaged())];
            }
            Room(p.Count);
            var raw = data.AsSpan(p.Start, p.Length);
            // Checked before any memory is set aside: text takes two letters a number, and packing saves at most a thousandfold.
            int size = p.Kind switch { 'd' or 'l' => 8, 'f' or 'i' => 4, 't' => 2, _ => 1 };
            if ((long)p.Count * size > (p.Zipped ? p.Length * 1100L : p.Length + (p.Kind == 't' ? 1L : 0))) throw Damaged();
            var result = new double[p.Count];
            if (p.Kind == 't')
            {
                int at = raw.IndexOf((byte)':') + 1;
                for (int i = 0; i < result.Length; i++)
                {
                    while (at < raw.Length && raw[at] is (byte)' ' or (byte)',' or (byte)'\r' or (byte)'\n' or (byte)'\t') at++;
                    if (!Utf8Parser.TryParse(raw[at..], out result[i], out int used)) throw Damaged();
                    at += used;
                }
                return result;
            }
            if (p.Zipped)
            {
                var whole = new byte[p.Count * size];
                try
                {
                    using var zip = new ZLibStream(new MemoryStream(data, p.Start, p.Length), CompressionMode.Decompress);
                    zip.ReadExactly(whole);
                }
                catch (Exception e) when (e is IOException or InvalidDataException) { throw Damaged(); }
                raw = whole;
            }
            for (int i = 0; i < result.Length; i++)
            {
                var one = raw.Slice(i * size, size);
                result[i] = p.Kind switch
                {
                    'd' => BitConverter.ToDouble(one), 'f' => BitConverter.ToSingle(one),
                    'l' => BitConverter.ToInt64(one), 'i' => BitConverter.ToInt32(one), _ => one[0]
                };
            }
            return result;
        }

        Curve? ReadCurve(long id)
        {
            if (curves.TryGetValue(id, out var known)) return known;
            var part = objects[id];
            double[] time = Numbers(part["KeyTime"]), value = Numbers(part["KeyValueFloat"]);
            if (time.Length != value.Length) throw Damaged();
            if (time.Length == 0) return curves[id] = null;
            for (int i = 0; i < time.Length; i++)
            {
                time[i] /= ticks;
                if (!(Math.Abs(value[i]) < 1e15 && Math.Abs(time[i]) < 1e15)) throw Nonsense();
                if (i > 0 && time[i] < time[i - 1]) throw Damaged();
            }
            double[] flags = Numbers(part["KeyAttrFlags"]), slopes = Numbers(part["KeyAttrDataFloat"]), runs = Numbers(part["KeyAttrRefCount"]);
            if (flags.Length == 0) (flags, slopes, runs) = ([4], [], []); // straight lines
            // Text files from 7.2 on may write float slopes as unsigned 32-bit integer bit-patterns.
            if (part["KeyAttrDataFloat"]?.Values is [Packed { Kind: 't' }, ..] && version >= 7200
                && slopes.All(s => double.IsInteger(s) && s >= 0 && s <= uint.MaxValue)
                && slopes.Any(s => s >= 65536))
                for (int i = 0; i < slopes.Length; i++) slopes[i] = BitConverter.UInt32BitsToSingle((uint)slopes[i]);
            if (slopes.Length < flags.Length * 4) Array.Resize(ref slopes, flags.Length * 4);
            for (int i = 0; i < slopes.Length; i++) if (!double.IsFinite(slopes[i]) || (i % 4 < 2 && !(Math.Abs(slopes[i]) < 1e30))) throw Nonsense();
            var setting = new int[time.Length];
            for (int k = 0, i = 0; i < setting.Length; k++)
            {
                double run = k == flags.Length - 1 ? setting.Length : k < runs.Length ? runs[k] : 1;
                for (; run > 0 && i < setting.Length; run--) setting[i++] = k;
            }
            return curves[id] = new Curve { Time = time, Value = value, Setting = setting, Slopes = slopes, Flags = [.. flags.Select(f => (int)f)] };
        }

        public MotionFile Build()
        {
            var (joints, index) = Skeleton();
            if (joints.Length == 0) throw new InvalidDataException("There is no skeleton in this file.");
            var rest = new Posed[joints.Length];
            for (int i = 0; i < joints.Length; i++) rest[i] = joints[i].Rest(joints[i].Parent < 0 ? Posed.World : rest[joints[i].Parent]);
            // Without a skin nothing says how the skeleton stands at ease. Mixamo and Maya keep that in
            // the joints' extra turns, so standing with no turn of their own is the other likely answer.
            bool sure = joints.Any(j => j.Bind != null);
            var plain = new Posed[sure ? 0 : joints.Length];
            for (int i = 0; i < plain.Length; i++)
                plain[i] = joints[i].Pose(joints[i].Move, Turned.None, joints[i].Scale, joints[i].Parent < 0 ? Posed.World : plain[joints[i].Parent]);
            var (takes, faceTakes) = Takes(joints, index);
            return new MotionFile
            {
                SureRest = sure, OtherRests = sure ? [] : [[.. plain.Select(r => r.Placed())]],
                Joints = [.. joints.Select(j => (j.Name, j.Parent))],
                Rest = [.. rest.Select(r => r.Placed())],
                Takes = takes, FaceTakes = faceTakes
            };
        }

        (Joint[], Dictionary<long, int>) Skeleton()
        {
            var parents = new Dictionary<long, long>();
            var bound = new Dictionary<long, double[]>();
            void Bind(long id, Part? matrix)
            {
                if (!Is(id, "Model") || bound.ContainsKey(id)) return;
                if (matrix?.Values is [Packed { Count: not 16 }, ..]) return;
                var m = Numbers(matrix);
                if (m.Length != 16) return;
                if (!m.All(v => Math.Abs(v) < 1e15)) throw Nonsense();
                // Some programs leave this empty, which would put every joint on one spot.
                if (new Turned(new(m[0], m[1], m[2]), new(m[4], m[5], m[6]), new(m[8], m[9], m[10])).Straight() != null) bound[id] = m;
            }
            var wanted = new HashSet<long>();
            foreach (var (from, to, property) in links)
            {
                if (property != null || !Is(from, "Model")) continue;
                if (Is(to, "Model")) parents.TryAdd(from, to);
                else if (Is(to, "Deformer") && objects[to]["TransformLink"] is { } matrix) { wanted.Add(from); Bind(from, matrix); }
            }
            foreach (var pose in objects.Values)
                if (pose.Name == "Pose" && (pose.Text(2) == "BindPose" || pose["Type"]?.Text(0) == "BindPose"))
                    foreach (var one in pose.Parts) if (one.Name == "PoseNode") Bind(one["Node"]?.Whole(0) ?? 0, one["Matrix"]);

            foreach (var (id, part) in objects) if (part.Name == "Model" && part.Text(2) is "LimbNode" or "Limb" or "Root" or "Null") wanted.Add(id);
            foreach (long id in wanted.ToArray())
                for (long up = id; parents.TryGetValue(up, out up) && wanted.Add(up);) { }
            if (wanted.Count > MostJoints) throw new InvalidDataException("This file has too many joints.");

            // Parents before children, without recursion: an unknown file can be a chain thousands deep.
            var children = wanted.Where(parents.ContainsKey).ToLookup(id => parents[id]);
            var waiting = new Stack<long>(objects.Keys.Where(id => wanted.Contains(id) && !parents.ContainsKey(id)).Reverse());
            var joints = new List<Joint>();
            var index = new Dictionary<long, int>();
            while (waiting.TryPop(out long id))
            {
                index[id] = joints.Count;
                joints.Add(ReadJoint(objects[id], parents.TryGetValue(id, out long up) ? index[up] : -1, bound.GetValueOrDefault(id)));
                foreach (long child in children[id].Reverse()) waiting.Push(child);
            }
            // Whatever cannot be reached from the top hangs from itself.
            if (joints.Count < wanted.Count) throw new InvalidDataException("The skeleton in this file is damaged: a joint is its own parent.");
            return ([.. joints], index);
        }

        Joint ReadJoint(Part part, int parent, double[]? bind)
        {
            var own = part["Properties70"];
            D3 Three(string name, double usual = 0)
            {
                var p = own?[name] ?? defaults?[name];
                return Checked(p?.Number(4) ?? usual, p?.Number(5) ?? usual, p?.Number(6) ?? usual);
            }
            double One(string name, double usual) => (own?[name] ?? defaults?[name])?.Number(4) ?? usual;
            // When this is off, the program shows the joint without its extra turns or its own order.
            bool active = One("RotationActive", 1) != 0 && One("RotationSpaceForLimitOnly", 0) == 0;
            return new Joint
            {
                Name = NameOf(part), Parent = parent, Bind = bind, Inherit = (long)One("InheritType", 1),
                Move = Three("Lcl Translation"), Turn = Three("Lcl Rotation"), Scale = Three("Lcl Scaling", 1),
                TurnOffset = Three("RotationOffset"), TurnPivot = Three("RotationPivot"),
                ScaleOffset = Three("ScalingOffset"), ScalePivot = Three("ScalingPivot"),
                Order = active ? (int)One("RotationOrder", 0) : 0,
                Pre = active ? Turned.Euler(Three("PreRotation")) : Turned.None,
                PostBack = active ? Turned.Euler(Three("PostRotation")).Back : Turned.None
            };
        }

        (List<MotionTake>, List<FaceTake>) Takes(Joint[] joints, Dictionary<long, int> index)
        {
            // Everything belongs to one thing above it, so a file cannot make this grow by linking in circles.
            Dictionary<long, long> stackOf = [], layerOf = [];
            var layers = new List<long>();
            var moved = new List<(long Node, long Target, string Property)>();
            var axes = new Dictionary<long, Curve?[]>();
            var drawn = new List<(long Curve, long Node, int Axis)>();
            foreach (var (from, to, property) in links)
                if (Is(from, "AnimationLayer") && Is(to, "AnimationStack")) { if (stackOf.TryAdd(from, to)) layers.Add(from); }
                else if (Is(from, "AnimationCurveNode"))
                {
                    if (Is(to, "AnimationLayer") && property == null) layerOf.TryAdd(from, to);
                    else if (property != null) moved.Add((from, to, property));
                }
                else if (Is(from, "AnimationCurve") && Is(to, "AnimationCurveNode"))
                {
                    int axis = property switch { "d|X" or "d|Weight" or "d|DeformPercent" => 0, "d|Y" => 1, "d|Z" => 2, _ => -1 };
                    if (axis >= 0) drawn.Add((from, to, axis));
                }
            // The body can be fine when a face is not, so a curve that only moves the face may fail. Those
            // come last, so that however much they hold, there is room for the body.
            var onlyShapes = moved.GroupBy(m => m.Node).Where(n => n.All(m => m.Property == "DeformPercent")).Select(n => n.Key).ToHashSet();
            HashSet<long> spoiled = [], spoiledCurves = [];
            foreach (var (curve, node, axis) in drawn.OrderBy(d => onlyShapes.Contains(d.Node)))
            {
                if (!axes.TryGetValue(node, out var three)) axes[node] = three = new Curve?[3];
                if (three[axis] != null) continue;
                bool forFace = onlyShapes.Contains(node);
                // Many shapes can share a curve, and reading a bad one again and again takes long.
                if (forFace && spoiledCurves.Contains(curve)) { spoiled.Add(node); continue; }
                try { three[axis] = ReadCurve(curve); }
                catch (InvalidDataException) when (forFace) { spoiled.Add(node); spoiledCurves.Add(curve); }
            }
            var byLayer = moved.Where(m => layerOf.ContainsKey(m.Node)).ToLookup(m => layerOf[m.Node]);
            var layersOf = layers.ToLookup(l => stackOf[l]);

            // Face shapes, and how far each stands from rest when nothing moves it, in hundredths.
            var shapes = new Dictionary<long, (string Name, D3 Still)>();
            var spoiledShapes = new HashSet<long>();
            foreach (var (id, part) in objects)
                if (part.Name == "Deformer" && part.Text(2) == "BlendShapeChannel")
                    try { shapes[id] = (NameOf(part), Checked(part["DeformPercent"]?.Number(0) ?? Setting(part, "DeformPercent") ?? 0, 0, 0)); }
                    catch (InvalidDataException) { spoiledShapes.Add(id); }
            var standing = shapes.Where(s => s.Value.Still.X != 0).ToList();
            int faces = 0;

            var takes = new List<MotionTake>();
            var faceTakes = new List<FaceTake>();
            foreach (var (id, stack) in objects)
            {
                if (stack.Name != "AnimationStack" || !layersOf.Contains(id)) continue;
                if (takes.Count == MostTakes) throw new InvalidDataException("This file has too many animations.");
                var tracks = new List<Track>?[joints.Length, 3];
                var shown = new Dictionary<long, List<Track>>();
                var spoiledHere = new HashSet<long>();
                double first = double.MaxValue, last = double.MinValue;
                bool bottom = true, harmed = spoiledShapes.Count > 0;
                foreach (long layerId in layersOf[id])
                {
                    var part = objects[layerId];
                    var blend = Setting(part, "BlendMode") ?? 0;
                    var layer = new Layer
                    {
                        // The bottom layer replaces the joint's usual place; the others build on what is below.
                        Mixes = !bottom && blend is 0 or 2, Adds = blend == 0, Share = (Setting(part, "Weight") ?? 100) / 100,
                        TurnsAsAngles = Setting(part, "RotationAccumulationMode") is 1, ScalesAsSum = Setting(part, "ScaleAccumulationMode") is 1
                    };
                    bottom = false;
                    if (Setting(part, "Mute") is > 0) continue;
                    foreach (var (node, target, property) in byLayer[layerId])
                    {
                        var three = axes.GetValueOrDefault(node);
                        if (target == layerId && property == "Weight") layer.Fade = three?[0];
                        int kind = property switch { "Lcl Translation" => 0, "Lcl Rotation" => 1, "Lcl Scaling" => 2, _ => -1 };
                        if (property == "DeformPercent" && shapes.TryGetValue(target, out var shape))
                        {
                            if (!shown.TryGetValue(target, out var its)) shown[target] = its = [];
                            double stands = Setting(objects[node], "d|DeformPercent") ?? shape.Still.X;
                            if (its.Count == MostLayers || spoiled.Contains(node) || !(Math.Abs(stands) < 1e15)) spoiledHere.Add(target);
                            else its.Add(new Track(layer, three ?? new Curve?[3], new(stands, 0, 0)));
                        }
                        else if (property == "DeformPercent" && spoiledShapes.Contains(target)) spoiledHere.Add(target);
                        if (kind < 0 || !index.TryGetValue(target, out int joint)) continue;
                        three ??= new Curve?[3];
                        var usual = kind switch { 0 => joints[joint].Move, 1 => joints[joint].Turn, _ => joints[joint].Scale };
                        double Still(string axis, double value) => Setting(objects[node], axis) ?? value;
                        var said = tracks[joint, kind] ??= [];
                        if (said.Count == MostLayers) throw Damaged();
                        said.Add(new Track(layer, three, Checked(Still("d|X", usual.X), Still("d|Y", usual.Y), Still("d|Z", usual.Z))));
                        foreach (var curve in three)
                            if (curve != null) (first, last) = (Math.Min(first, curve.Time[0]), Math.Max(last, curve.Time[^1]));
                    }
                }
                harmed |= spoiledHere.Count > 0;
                var moving = new List<KeyValuePair<long, List<Track>>>();
                foreach (var one in shown)
                    if (spoiledHere.Contains(one.Key) || !one.Value.Exists(t => t.Curves[0]?.Moves ?? t.Still.X != 0)) continue;
                    else if (faces == MotionFace.MostTracks) { harmed = true; break; }
                    else { faces++; moving.Add(one); }
                bool onlyFace = last < first; // Nothing in this one moves a joint.
                if (onlyFace)
                {
                    if (moving.Count == 0 && spoiledHere.Count == 0 || faceTakes.Count == MostTakes) continue;
                    var keyed = moving.SelectMany(s => s.Value).Select(t => t.Curves[0]).OfType<Curve>().ToList();
                    (first, last) = keyed.Count == 0 ? (0, 0) : (keyed.Min(c => c.Time[0]), keyed.Max(c => c.Time[^1]));
                }
                double? from = Setting(stack, "LocalStart") / ticks, to = Setting(stack, "LocalStop") / ticks;
                if (to - (from ?? 0) is > 0 and <= MotionFile.LongestTake) (first, last) = (from ?? 0, to!.Value);
                double start = first, length = last - first;
                // Where the file sets the length itself, the face stops there as well.
                double stop = to - (from ?? 0) is > 0 and <= MotionFile.LongestTake ? length : MotionFile.LongestTake;
                var face = new List<FaceTrack>();
                foreach (var (channel, its) in moving)
                {
                    var (name, still) = shapes[channel];
                    double ends = its.Max(t => t.Curves[0]?.Changes ?? 0) - start;
                    face.Add(new(name, (float)Math.Clamp(ends, 0, stop), seconds => (float)(Mix(its, still, start + Math.Min(seconds, stop), false).X / 100)));
                }
                if (face.Count > 0)
                    foreach (var (channel, (name, still)) in standing)
                        if (shown.ContainsKey(channel)) continue;
                        else if (faces == MotionFace.MostTracks) { harmed = true; break; }
                        else { faces++; face.Add(new(name, 0, _ => (float)(still.X / 100), false)); }
                if (onlyFace) { faceTakes.Add(new(NameOf(stack), [.. face], harmed)); continue; }
                takes.Add(new MotionTake(NameOf(stack), (float)length, seconds =>
                {
                    double t = start + (seconds > 0 ? Math.Min(seconds, length) : 0);
                    var (posed, placed) = (new Posed[joints.Length], new Placed[joints.Length]);
                    for (int i = 0; i < joints.Length; i++)
                    {
                        var joint = joints[i];
                        posed[i] = joint.Pose(Mix(tracks[i, 0], joint.Move, t, false), Spin(tracks[i, 1], joint.Turn, joint.Order, t),
                            Mix(tracks[i, 2], joint.Scale, t, true), joint.Parent < 0 ? Posed.World : posed[joint.Parent]);
                        placed[i] = posed[i].Placed();
                    }
                    return placed;
                }) { Face = [.. face], FaceDamaged = harmed });
            }
            return takes.Count == 0 && faceTakes.Count > 0 ? throw new InvalidDataException(MotionFace.OnlyFace) : (takes, faceTakes);
        }
    }
}
