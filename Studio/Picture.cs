using System.IO.Compression;
using System.Runtime.CompilerServices;
namespace Studio;

// The editor's software renderer without a window. The desktop viewport draws through it,
// and the no-mouse mode uses it to make pictures and turnaround sheets on any system.
// Supports Orthographic & Perspective cameras, Classic / Anime (NPR cel) / Soft looks,
// bilinear sampling, brow-over-hair layering, sheer alpha sorting, floor shadow/reflection,
// G-buffer silhouette & interior ink outlines, 2x SSAA, and separable Gaussian bloom.
public sealed class Painter
{
    public float Spin = -.23f, Tilt = .13f, Zoom = 1;
    public V Center = new(0, .87f, 0);
    public bool Grid = true, Wire, Sculpting;
    public string Selected = "";
    public int Face = -1;
    public HashSet<int> SelectedFaces = [];
    public string WeightPaintBone = "";
    public int WidthPx, HeightPx;
    public float Unit;
    public int[] Rgb = [];

    M camera = M.Identity;
    internal M CameraBasis = M.Identity;
    bool perspectiveActive;
    float camDistance;
    int[] hit = [];
    float[] depth = [];
    readonly List<(string id, int face)> table = [("", -1)];

    static readonly RenderSettings DefaultRender = new();

    public V Project(V world)
    {
        var v = V.TransformNormal(world - Center, camera);
        if (perspectiveActive && camDistance > 1e-4f)
        {
            float dist = MathF.Max(MathF.Max(0.03f, camDistance * 0.04f), camDistance - v.Z);
            float scale = camDistance / dist;
            return new(WidthPx * .5f + v.X * Unit * scale, HeightPx * .5f - v.Y * Unit * scale, v.Z);
        }
        return new(WidthPx * .5f + v.X * Unit, HeightPx * .5f - v.Y * Unit, v.Z);
    }

    public V Unproject(float x, float y) => V.TransformNormal(new V(x, -y, 0) / Unit, M.Transpose(camera));

    // The line of sight through a pixel of the last picture, for tools that draw in the air.
    public (V From, V Along) Ray(float x, float y)
    {
        V on = Center + Unproject(x - WidthPx * .5f, y - HeightPx * .5f), back = V.TransformNormal(V.UnitZ, M.Transpose(camera));
        if (!perspectiveActive || camDistance <= 1e-4f) return (on + back * 20, -back);
        V eye = Center + back * camDistance;
        return (eye, V.Normalize(on - eye));
    }

    public V SurfaceAt(int x, int y)
    {
        float z = depth[x + y * WidthPx];
        float sx = x + .5f - WidthPx * .5f;
        float sy = y + .5f - HeightPx * .5f;
        if (perspectiveActive && camDistance > 1e-4f && float.IsFinite(z))
        {
            float invScale = MathF.Max(0.03f, camDistance - z) / camDistance;
            sx *= invScale;
            sy *= invScale;
        }
        return Center + Unproject(sx, sy) + V.TransformNormal(new(0, 0, z), M.Transpose(camera));
    }

    public bool Visible(V world, float tolerance)
    {
        var q = Project(world); int x = (int)q.X, y = (int)q.Y;
        return x >= 0 && y >= 0 && x < WidthPx && y < HeightPx && depth[x + y * WidthPx] <= q.Z + tolerance;
    }

    // True when nothing nearer than the point (within the tolerance) was drawn at its pixel.
    public bool InFront(V screen, float tolerance)
    {
        int x = (int)screen.X, y = (int)screen.Y;
        return x >= 0 && y >= 0 && x < WidthPx && y < HeightPx && depth[y * WidthPx + x] <= screen.Z + tolerance;
    }

    public (string id, int face) Pick(int x, int y) =>
        x >= 0 && x < WidthPx && y >= 0 && y < HeightPx ? table[hit[x + y * WidthPx]] : ("", -1);

    // True where a character surface or mesh, not the background or grid, was drawn.
    public bool Covered(int x, int y) => hit[x + y * WidthPx] != 0;
    public static M Camera(float spin, float tilt) => M.CreateRotationY(spin) * M.CreateRotationX(tilt);
    public static float UnitFor(int w, int h, float zoom) => Math.Min(w * .56f, h * .505f) * zoom;

    sealed class FrameBuffers
    {
        public int W, H;
        public int[] Rgb = [];
        public float[] Depth = [];
        public int[] Hit = [];
        public V[] Normals = [];
        public byte[] Layer = [];
        public byte[] OutlineMask = [];
        public byte[] SkinMask = [];
        public int[] PartGroup = [];
        public V[]? Emissive;

        public void Ensure(int w, int h, bool needExtended, bool needEmissive)
        {
            int n = w * h;
            W = w; H = h;
            if (Rgb.Length != n) { Rgb = new int[n]; Depth = new float[n]; Hit = new int[n]; }
            if (needExtended)
            {
                if (Normals.Length != n)
                {
                    Normals = new V[n];
                    Layer = new byte[n];
                    OutlineMask = new byte[n];
                    SkinMask = new byte[n];
                    PartGroup = new int[n];
                }
            }
            if (needEmissive)
            {
                if (Emissive == null || Emissive.Length != n) Emissive = new V[n];
                Array.Clear(Emissive);
            }
            else
            {
                Emissive = null;
            }
        }
    }

    readonly FrameBuffers ssaaBuf = new();
    readonly FrameBuffers mainBuf = new();
    float[]? shadowDepthBuf;
    static readonly AnimeShader.PreparedMaterial PortraitSkinMat = new(AnimeShader.PortraitSkin, "skin_face");

    const int RasterBandH = 32;

    readonly struct PreparedSurface
    {
        public readonly Surface Part;
        public readonly int Key;
        public readonly int PartGroup;
        public readonly AnimeShader.PreparedMaterial Mat;
        public readonly V[] CamPos;
        public readonly V[] ScreenPos;
        public readonly float[] InvW;
        public readonly V[] CamNorm;
        public readonly float[] ClassicShade;
        public readonly V TintRgb;
        public readonly bool IsBlend;

        public PreparedSurface(
            Surface part, int key, int partGroup, AnimeShader.PreparedMaterial mat,
            V[] camPos, V[] screenPos, float[] invW, V[] camNorm, float[] classicShade, bool isBlend)
        {
            Part = part; Key = key; PartGroup = partGroup; Mat = mat;
            CamPos = camPos; ScreenPos = screenPos; InvW = invW; CamNorm = camNorm;
            ClassicShade = classicShade; TintRgb = AnimeShader.UnpackRgb(part.Tint);
            IsBlend = isBlend;
        }
    }

    readonly struct BlendTri
    {
        public readonly int SurfaceIdx;
        public readonly int A, B, C;
        public readonly float SortZ;

        public BlendTri(int surfaceIdx, int a, int b, int c, float sortZ)
        {
            SurfaceIdx = surfaceIdx; A = a; B = b; C = c; SortZ = sortZ;
        }
    }

    readonly struct BinTri
    {
        public readonly int SurfaceIdx;
        public readonly int A, B, C;

        public BinTri(int surfaceIdx, int a, int b, int c)
        {
            SurfaceIdx = surfaceIdx; A = a; B = b; C = c;
        }
    }

    sealed class ShadowMap
    {
        public const int Size = 768;
        public const int BandH = 64; // 768 / 64 = 12 bands
        public readonly float[] Depth;
        public readonly V RightW, UpW, DirW;
        public readonly V CamRight, CamUp, CamDir;
        public readonly V CenterOffset;
        public readonly float OriginX, OriginY, ScaleXY, NormalOffset, DepthBias;

        static readonly (float X, float Y)[] PcfDisk9 =
        [
            ( 0.000f,  0.000f),
            ( 0.943f,  0.000f),
            ( 0.471f,  0.816f),
            (-0.471f,  0.816f),
            (-0.943f,  0.000f),
            (-0.471f, -0.816f),
            ( 0.471f, -0.816f),
            ( 0.000f,  0.480f),
            ( 0.000f, -0.480f)
        ];

        static readonly (float Cos, float Sin)[] PcfRotLut16 = BuildRotLut16();

        static (float Cos, float Sin)[] BuildRotLut16()
        {
            var lut = new (float, float)[16];
            for (int i = 0; i < 16; i++)
            {
                float ang = i * (MathF.Tau / 16f);
                lut[i] = (MathF.Cos(ang), MathF.Sin(ang));
            }
            return lut;
        }

        public ShadowMap(
            float[] depth, V rightW, V upW, V dirW,
            V camRight, V camUp, V camDir, V centerOffset,
            float originX, float originY, float scaleXY, float normalOffset, float depthBias)
        {
            Depth = depth; RightW = rightW; UpW = upW; DirW = dirW;
            CamRight = camRight; CamUp = camUp; CamDir = camDir; CenterOffset = centerOffset;
            OriginX = originX; OriginY = originY; ScaleXY = scaleXY;
            NormalOffset = normalOffset; DepthBias = depthBias;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public V ProjectWorld(V w) => new(
            (V.Dot(w, RightW) - OriginX) * ScaleXY,
            (V.Dot(w, UpW) - OriginY) * ScaleXY,
            V.Dot(w, DirW));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public V ProjectCam(V c) => new(
            (CenterOffset.X + V.Dot(c, CamRight) - OriginX) * ScaleXY,
            (CenterOffset.Y + V.Dot(c, CamUp) - OriginY) * ScaleXY,
            CenterOffset.Z + V.Dot(c, CamDir));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float SamplePcf(float sx, float sy, float sz, int px, int py, bool crispEdge)
        {
            var (ca, sa) = PcfRotLut16[((px & 3) << 2) | (py & 3)];
            float radius = crispEdge ? 1.55f : 2.35f;
            float lit = 0f;
            for (int k = 0; k < 9; k++)
            {
                var tap = PcfDisk9[k];
                int ix = (int)MathF.Round(sx + (tap.X * ca - tap.Y * sa) * radius);
                int iy = (int)MathF.Round(sy + (tap.X * sa + tap.Y * ca) * radius);
                if ((uint)ix >= Size || (uint)iy >= Size || sz >= Depth[iy * Size + ix])
                    lit += 1f;
            }
            float vis = lit * (1f / 9f);
            return crispEdge ? AnimeShader.SmoothStep(0.28f, 0.72f, vis) : vis;
        }
    }

    readonly struct ShadowCaster
    {
        public readonly V[] World;
        public readonly int[] Indices;
        public readonly Surface? MaskSurface;

        public ShadowCaster(V[] world, int[] indices, Surface? maskSurface)
        {
            World = world; Indices = indices; MaskSurface = maskSurface;
        }
    }

    public void Draw(Scene s, Rig r, int w, int h)
    {
        if (w < 2 || h < 2) return;
        var rs = s.Render ?? DefaultRender;
        bool useSsaa = rs.Ssaa;

        if (w != WidthPx || h != HeightPx)
        {
            WidthPx = w; HeightPx = h;
            Rgb = new int[w * h]; depth = new float[w * h]; hit = new int[w * h];
        }
        Unit = UnitFor(w, h, Zoom);
        camera = CameraBasis * Camera(Spin, Tilt);
        perspectiveActive = rs.Camera == CameraMode.Perspective;
        float fovRad = Math.Clamp(rs.Fov, 6f, 95f) * (MathF.PI / 180f);
        camDistance = perspectiveActive ? (h * 0.5f) / MathF.Max(1e-4f, Unit * MathF.Tan(fovRad * 0.5f)) : 0f;

        bool needEm = !rs.Silhouette && (rs.Bloom > 0.001f || rs.Halation > 0.001f);
        bool needExt = !rs.Silhouette && (rs.Look != RenderLook.Classic || rs.Ao > 0.005f);

        if (useSsaa)
        {
            int sw = w * 2, sh = h * 2;
            ssaaBuf.Ensure(sw, sh, needExt, needEm);
            DrawCore(s, r, ssaaBuf, rs, 2f);
            PostProcess.Downsample2x(ssaaBuf.Rgb, ssaaBuf.Depth, ssaaBuf.Hit, sw, sh, Rgb, depth, hit, w, h);
            if (!rs.Silhouette)
            {
                if (rs.Dof > 0.005f) PostProcess.ApplyDof(Rgb, depth, hit, w, h, rs.Dof);
                if (needEm)
                {
                    var finalEm = DownsampleEmissive2x(ssaaBuf.Emissive!, sw, sh, w, h);
                    PostProcess.ApplyBloom(Rgb, finalEm, w, h, rs.Bloom, rs.Halation);
                }
                PostProcess.ApplyFilmAndOptics(Rgb, hit, w, h, rs);
            }
        }
        else
        {
            mainBuf.Ensure(w, h, needExt, needEm);
            mainBuf.Rgb = Rgb; mainBuf.Depth = depth; mainBuf.Hit = hit;
            DrawCore(s, r, mainBuf, rs, 1f);
            if (!rs.Silhouette)
            {
                if (rs.Dof > 0.005f) PostProcess.ApplyDof(Rgb, depth, hit, w, h, rs.Dof);
                if (needEm)
                    PostProcess.ApplyBloom(Rgb, mainBuf.Emissive, w, h, rs.Bloom, rs.Halation);
                PostProcess.ApplyFilmAndOptics(Rgb, hit, w, h, rs);
            }
        }
    }

    static V[] DownsampleEmissive2x(V[] src, int sw, int sh, int dw, int dh)
    {
        var dst = new V[dw * dh];
        for (int y = 0; y < dh; y++)
        {
            int sy0 = y * 2 * sw, sy1 = sy0 + sw, dy = y * dw;
            for (int x = 0; x < dw; x++)
            {
                int sx = x * 2;
                dst[dy + x] = (src[sy0 + sx] + src[sy0 + sx + 1] + src[sy1 + sx] + src[sy1 + sx + 1]) * 0.25f;
            }
        }
        return dst;
    }

    void DrawCore(Scene s, Rig r, FrameBuffers fb, RenderSettings rs, float renderScale)
    {
        int w = fb.W, h = fb.H;
        float unit = UnitFor(w, h, Zoom);
        M cam = camera;
        bool persp = rs.Camera == CameraMode.Perspective;
        float fovRad = Math.Clamp(rs.Fov, 6f, 95f) * (MathF.PI / 180f);
        float distD = persp ? (h * 0.5f) / MathF.Max(1e-4f, unit * MathF.Tan(fovRad * 0.5f)) : 0f;
        float nearPlane = persp ? MathF.Max(0.03f, distD * 0.04f) : 0f;

        bool classic = rs.Look == RenderLook.Classic || rs.Silhouette;
        bool hasExt = !rs.Silhouette && (rs.Look != RenderLook.Classic || rs.Ao > 0.005f);
        bool bilinear = rs.Bilinear;
        var light = AnimeShader.GetLight(rs.Light, rs.LightAzimuth);
        V classicKey = classic ? ClassicKey(rs, light) : default;

        Array.Fill(fb.Depth, float.NegativeInfinity);
        Array.Clear(fb.Hit);
        if (hasExt)
        {
            Array.Clear(fb.Normals);
            Array.Clear(fb.Layer);
            Array.Clear(fb.OutlineMask);
            Array.Clear(fb.SkinMask);
            Array.Clear(fb.PartGroup);
        }
        table.Clear();
        table.Add(("", -1));

        // Helper for projecting a world point at render resolution.
        V ProjPoint(V world, out V camPos, out float invW)
        {
            camPos = V.TransformNormal(world - Center, cam);
            if (persp)
            {
                float d = MathF.Max(nearPlane, distD - camPos.Z);
                invW = distD / d;
                return new(w * .5f + camPos.X * unit * invW, h * .5f - camPos.Y * unit * invW, camPos.Z);
            }
            invW = 1f;
            return new(w * .5f + camPos.X * unit, h * .5f - camPos.Y * unit, camPos.Z);
        }

        // 0. Background gradient + optional creamy optical bokeh orbs masked strictly above floor horizon.
        FillBackground(fb.Rgb, w, h, rs);
        if (rs.BokehBackground && !rs.Silhouette)
        {
            var floorRef = ProjPoint(new V(Center.X, 0f, Center.Z), out _, out _);
            int horizonPx = (rs.FloorShadow || rs.FloorReflection || rs.CastShadow)
                ? Math.Clamp((int)floorRef.Y - (int)(h * 0.04f), (int)(h * 0.45f), (int)(h * 0.82f))
                : (int)(h * 0.78f);
            PostProcess.DrawBokehBackground(fb.Rgb, w, h, rs.Light, horizonPx);
        }

        // 0.5. Editor ground grid (only when Grid == true).
        if (Grid)
        {
            for (int i = -30; i <= 30; i++)
            {
                float x = i * .25f;
                int color = i % 4 == 0 ? 0x454b58 : 0x3b414d;
                Line(fb, ProjPoint(new(-7.5f, 0, x), out _, out _), ProjPoint(new(7.5f, 0, x), out _, out _), i == 0 ? 0x81545f : color, false);
                Line(fb, ProjPoint(new(x, 0, -7.5f), out _, out _), ProjPoint(new(x, 0, 7.5f), out _, out _), i == 0 ? 0x48668a : color, false);
            }
        }

        // 1. Floor effects (glossy vertical floor reflection + grounded contact shadow + directional cast shadow).
        if (!rs.Silhouette && (rs.FloorShadow || rs.FloorReflection || rs.CastShadow))
        {
            DrawFloorEffects(s, r, fb, rs, cam, unit, persp, distD, nearPlane, light, renderScale);
        }

        // Prepare all Rig surfaces in parallel (projected vertices, camera-space positions/normals, styles).
        int partCount = r.Parts.Count;
        var prepared = new PreparedSurface[partCount];
        int basePartKey = table.Count;
        for (int pIdx = 0; pIdx < partCount; pIdx++)
            table.Add((r.Parts[pIdx].Name, -1));

        void PrepPart(int pIdx)
        {
            var part = r.Parts[pIdx];
            int key = basePartKey + pIdx;
            var mat = AnimeShader.Prepare(part);
            bool isBlend = part.Alpha == "BLEND" || mat.Opacity < 0.999f;
            string lowName = part.Name.ToLowerInvariant();
            int group = (lowName == "skin_face" || lowName == "skin_body") ? -2 : key;

            int vCount = part.World.Length;
            var camPos = new V[vCount];
            var scrPos = new V[vCount];
            var invW = new float[vCount];
            var camNorm = new V[vCount];
            var cShade = classic ? new float[vCount] : Array.Empty<float>();

            if (partCount <= 2 && vCount >= 2048)
            {
                Parallel.For(0, vCount, i =>
                {
                    scrPos[i] = ProjPoint(part.World[i], out camPos[i], out invW[i]);
                    var n = V.TransformNormal(part.Directions[i], cam);
                    camNorm[i] = n.LengthSquared() > 1e-12f ? V.Normalize(n) : V.UnitZ;
                    if (classic) cShade[i] = ClassicLight(camNorm[i], classicKey);
                });
            }
            else
            {
                for (int i = 0; i < vCount; i++)
                {
                    scrPos[i] = ProjPoint(part.World[i], out camPos[i], out invW[i]);
                    var n = V.TransformNormal(part.Directions[i], cam);
                    camNorm[i] = n.LengthSquared() > 1e-12f ? V.Normalize(n) : V.UnitZ;
                    if (classic) cShade[i] = ClassicLight(camNorm[i], classicKey);
                }
            }

            prepared[pIdx] = new PreparedSurface(part, key, group, mat, camPos, scrPos, invW, camNorm, cShade, isBlend);
        }

        if (partCount >= 4)
            Parallel.For(0, partCount, PrepPart);
        else
            for (int pIdx = 0; pIdx < partCount; pIdx++) PrepPart(pIdx);

        // 1.5. Tight-fitted directional orthographic shadow map for self-shadowing (only when SelfShadow > 0).
        ShadowMap? shadowMap = (!classic && rs.SelfShadow > 0.005f)
            ? BuildShadowMap(s, r, prepared, cam, light)
            : null;

        // Partition prepared surfaces into Pass 1 (opaque/mask), Pass 3 (sorted blend), and Pass 4 (layer2).
        var opaqueList = new List<int>(partCount);
        var blendList = new List<BlendTri>(1024);
        var layer2List = new List<int>(8);
        int opaqueTriCount = 0;
        int layer2TriCount = 0;

        for (int sIdx = 0; sIdx < partCount; sIdx++)
        {
            var ps = prepared[sIdx];
            if (!classic && ps.Mat.RenderLayer == 2)
            {
                layer2List.Add(sIdx);
                layer2TriCount += ps.Part.Indices.Length / 3;
                continue;
            }
            if (ps.IsBlend)
            {
                var idx = ps.Part.Indices;
                for (int i = 0; i < idx.Length; i += 3)
                {
                    int a = idx[i], b = idx[i + 1], c = idx[i + 2];
                    float sortZ = (ps.CamPos[a].Z + ps.CamPos[b].Z + ps.CamPos[c].Z) * (1f / 3f);
                    blendList.Add(new BlendTri(sIdx, a, b, c, sortZ));
                }
                continue;
            }
            opaqueList.Add(sIdx);
            opaqueTriCount += ps.Part.Indices.Length / 3;
        }

        // 2. Pass 1: Opaque & Mask surfaces (RenderLayer != 2) via deterministic scanline-band parallel rasterization.
        if (opaqueList.Count > 0)
        {
            DrawPreparedSurfaceList(fb, prepared, opaqueList, opaqueTriCount, rs, light, shadowMap,
                persp, distD, nearPlane, unit, bilinear, false);
        }

        // 3. Pass 2: Scene Props (figures / editor primitives / editable layered hair).
        foreach (var p in s.Shown())
        {
            int col = Convert.ToInt32(s.Colors.GetValueOrDefault(p.Id, "94B8EB"), 16);
            DrawMesh(p, r.Posed[p.Id], col, p.PortraitSurface(col), p.Id, false);
            if (p.BuildHair() is not { } hair) continue;
            var transform = Sculpting && Selected == p.Id && p.Skin != null ? M.Identity : p.HairTransform(r);
            DrawMesh(hair.Mesh, hair.Mesh.Points.Select(v => V.Transform(v, transform)).ToArray(), 0xffffff, hair.Map, p.Id, true);
        }
        void DrawMesh(Prop p, V[] world, int col, Surface? portrait, string owner, bool hair)
        {
            var propMat = AnimeShader.PrepareProp(hair ? "hair" : p.Name);
            var camPos = new V[world.Length];
            var verts = new V[world.Length];
            var invW = new float[world.Length];
            for (int i = 0; i < world.Length; i++) verts[i] = ProjPoint(world[i], out camPos[i], out invW[i]);

            V[]? smoothNorms = p.Smooth ? p.Normals(world).Select(n =>
            {
                var cn = V.TransformNormal(n, cam);
                return cn.LengthSquared() > 1e-12f ? V.Normalize(cn) : V.UnitZ;
            }).ToArray() : null;

            float[]? smoothShade = (classic && smoothNorms != null) ? smoothNorms.Select(n => ClassicLight(n, classicKey)).ToArray() : null;
            int propGroup = table.Count;
            int layer = table.Count;
            var customPaint = !hair ? p.PaintSurface() : null;
            bool hasCustomFaceUvs = customPaint != null && p.FaceUvs != null && p.FaceUvs.Count == p.Faces.Count;
            if (hair) table.Add((owner, -2));

            for (int i = 0; i < p.Faces.Count; i++)
            {
                int key = hair ? layer : table.Count;
                if (!hair) table.Add((owner, i));
                int[] f = p.Faces[i];
                V faceNorm = default;
                float l = 1;
                if (smoothNorms == null)
                {
                    var n = V.TransformNormal(p.Normal(i, world), cam);
                    faceNorm = n.Z < 0 ? -n : n;
                    if (faceNorm.LengthSquared() > 1e-12f) faceNorm = V.Normalize(faceNorm);
                    else faceNorm = V.UnitZ;
                    if (classic) l = ClassicLight(faceNorm, classicKey);
                }
                var paint = hair || (portrait != null && p.PortraitFront(f)) ? portrait : (hasCustomFaceUvs ? customPaint : null);
                var faceUvs = paint == customPaint && hasCustomFaceUvs ? p.FaceUvs![i] : null;
                int baseCol = paint == null ? col : 0xffffff;
                bool isWeightView = !hair && WeightPaintBone.Length > 0 && owner == Selected && p.Skin != null;
                if (isWeightView)
                {
                    paint = null;
                    faceUvs = null;
                    baseCol = WeightPaint.HeatColor(WeightPaint.FaceWeight(p, i, WeightPaintBone));
                }
                else if (!hair && Sculpting && owner == Selected && p.Mask is { Length: > 0 })
                {
                    float mSum = 0f;
                    foreach (int vi in f) mSum += p.MaskAt(vi);
                    float mAvg = mSum / f.Length;
                    if (mAvg > 0.02f) baseCol = RecipeColor.Lerp(baseCol, 0x262936, mAvg * 0.72f);
                }
                bool isSel = !hair && !isWeightView && owner == Selected && (Face == i || SelectedFaces.Contains(i));

                void DrawFace(int a, int b, int c)
                {
                    int ia = f[a], ib = f[b], ic = f[c];
                    Vector2 uva = faceUvs != null ? faceUvs[a] : (paint?.Uv.Length > 0 ? paint.Uv[ia] : default);
                    Vector2 uvb = faceUvs != null ? faceUvs[b] : (paint?.Uv.Length > 0 ? paint.Uv[ib] : default);
                    Vector2 uvc = faceUvs != null ? faceUvs[c] : (paint?.Uv.Length > 0 ? paint.Uv[ic] : default);
                    if (classic)
                    {
                        TriangleClassicUv(fb, verts[ia], verts[ib], verts[ic], invW[ia], invW[ib], invW[ic],
                            key, baseCol, paint,
                            smoothShade?[ia] ?? l, smoothShade?[ib] ?? l, smoothShade?[ic] ?? l,
                            uva, uvb, uvc, isSel, persp, bilinear, false, 1f, 0, h - 1);
                    }
                    else
                    {
                        V na = smoothNorms?[ia] ?? faceNorm;
                        V nb = smoothNorms?[ib] ?? faceNorm;
                        V nc = smoothNorms?[ic] ?? faceNorm;
                        var mat = hair ? propMat : (paint != null && paint == portrait ? PortraitSkinMat : propMat);
                        TriangleStyled(fb,
                            verts[ia], verts[ib], verts[ic],
                            camPos[ia], camPos[ib], camPos[ic],
                            invW[ia], invW[ib], invW[ic],
                            na, nb, nc,
                            uva, uvb, uvc,
                            key, propGroup, AnimeShader.UnpackRgb(baseCol), paint, mat, rs, light, shadowMap,
                            persp, distD, bilinear, false, false, isSel, 0, h - 1);
                    }
                }

                if (f.Length == 4 && p.Smooth)
                {
                    DrawFace(0, 1, 2); DrawFace(0, 2, 3); continue;
                }
                foreach (var (a, b, c) in Polygon.Triangles(p, i))
                    DrawFace(a, b, c);
            }
        }

        // 4. Pass 3: Back-to-front sorted BLEND / sheer triangles via deterministic scanline-band parallel rasterization.
        if (blendList.Count > 0)
        {
            blendList.Sort((x, y) => x.SortZ.CompareTo(y.SortZ));
            DrawBlendList(fb, prepared, blendList, rs, light, shadowMap, persp, distD, nearPlane, unit, bilinear);
        }

        // 5. Pass 4: Over-hair RenderLayer == 2 surfaces (brows, lashes, eyelines composite gently over hair bangs).
        if (layer2List.Count > 0)
        {
            DrawPreparedSurfaceList(fb, prepared, layer2List, layer2TriCount, rs, light, shadowMap,
                persp, distD, nearPlane, unit, bilinear, true);
        }

        // Rule 41 Silhouette Readability Audit mode: solid dark silhouette on clean light neutral backdrop.
        if (rs.Silhouette)
        {
            float invH = h > 1 ? 1f / (h - 1) : 0f;
            V bgTop = AnimeShader.UnpackRgb(0xECEEF4);
            V bgBot = AnimeShader.UnpackRgb(0xDCE0EA);
            for (int y = 0; y < h; y++)
            {
                int bgCol = AnimeShader.PackRgb(V.Lerp(bgTop, bgBot, y * invH));
                int row = y * w;
                for (int x = 0; x < w; x++)
                    fb.Rgb[row + x] = fb.Hit[row + x] != 0 ? 0x14151E : bgCol;
            }
            return;
        }

        // 5.5. Screen-Space Ambient Occlusion (tangent-plane-biased crevice darkening before ink outlines).
        if (rs.Ao > 0.005f)
        {
            PostProcess.ApplySsao(fb.Rgb, fb.Depth, fb.Hit, hasExt ? fb.Normals : null, hasExt ? fb.SkinMask : null, w, h, rs.Ao, renderScale, unit, light);
        }

        // 6. Pass 5: Outlines & selection highlight.
        if (classic)
        {
            for (int y = 1; y < h - 1; y++) for (int x = 1; x < w - 1; x++)
            {
                int i = y * w + x, k = fb.Hit[i];
                if (k == 0) continue;
                if (fb.Hit[i + 1] != k || fb.Hit[i - 1] != k || fb.Hit[i + w] != k || fb.Hit[i - w] != k)
                {
                    var item = table[k];
                    bool silhouette = table[fb.Hit[i + 1]].id != item.id || table[fb.Hit[i - 1]].id != item.id || table[fb.Hit[i + w]].id != item.id || table[fb.Hit[i - w]].id != item.id;
                    if (!Sculpting && Selected == item.id && (item.face == Face || SelectedFaces.Contains(item.face) || (Face < 0 && SelectedFaces.Count == 0 && silhouette))) fb.Rgb[i] = 0x61e4ce;
                    else if (rs.Outlines && (fb.Hit[i + 1] == 0 || fb.Hit[i - 1] == 0 || fb.Hit[i + w] == 0 || fb.Hit[i - w] == 0)) fb.Rgb[i] = 0x161623;
                }
            }
        }
        else
        {
            // Editor selection highlight first (if any).
            bool hasSelection = !Sculpting && Selected.Length > 0;
            if (hasSelection)
            {
                for (int y = 1; y < h - 1; y++) for (int x = 1; x < w - 1; x++)
                {
                    int i = y * w + x, k = fb.Hit[i];
                    if (k == 0) continue;
                    var item = table[k];
                    if (item.id != Selected) continue;
                    if (fb.Hit[i + 1] != k || fb.Hit[i - 1] != k || fb.Hit[i + w] != k || fb.Hit[i - w] != k)
                    {
                        bool silhouette = table[fb.Hit[i + 1]].id != item.id || table[fb.Hit[i - 1]].id != item.id || table[fb.Hit[i + w]].id != item.id || table[fb.Hit[i - w]].id != item.id;
                        if (item.face == Face || SelectedFaces.Contains(item.face) || (Face < 0 && SelectedFaces.Count == 0 && silhouette)) fb.Rgb[i] = 0x61e4ce;
                    }
                }
            }

            if (rs.Outlines)
            {
                Func<int, bool>? isSelKey = hasSelection ? k => table[k].id == Selected : null;
                AnimeShader.ApplyOutlines(fb.Rgb, fb.Hit, fb.Depth, fb.Normals, fb.OutlineMask, fb.SkinMask, fb.Layer, fb.PartGroup, w, h, rs, renderScale, isSelKey);
            }
        }
    }

    static void FillBackground(int[] rgb, int w, int h, RenderSettings rs)
    {
        if (rs.BackgroundTop == null && rs.BackgroundBottom == null)
        {
            for (int y = 0; y < h; y++)
            {
                int c = 37 + (int)(15f * y / h);
                Array.Fill(rgb, (c << 16) + ((c + 4) << 8) + c + 13, y * w, w);
            }
            return;
        }
        int topHex = rs.BackgroundTop ?? rs.BackgroundBottom!.Value;
        int botHex = rs.BackgroundBottom ?? rs.BackgroundTop!.Value;
        V top = AnimeShader.UnpackRgb(topHex);
        V bot = AnimeShader.UnpackRgb(botHex);
        float invH = h > 1 ? 1f / (h - 1) : 0f;
        for (int y = 0; y < h; y++)
        {
            int col = AnimeShader.PackRgb(V.Lerp(top, bot, y * invH));
            Array.Fill(rgb, col, y * w, w);
        }
    }

    void DrawFloorEffects(
        Scene s, Rig r, FrameBuffers fb, RenderSettings rs,
        M cam, float unit, bool persp, float distD, float nearPlane,
        in AnimeShader.LightRig light, float renderScale)
    {
        int w = fb.W, h = fb.H;
        V camFloorN = V.TransformNormal(V.UnitY, cam);
        // Do not draw top-of-floor shadow/reflection when looking up from beneath the floor.
        if (camFloorN.Z < -0.05f) return;

        // Gather lowest Y & foot contact clusters.
        float minY = float.MaxValue;
        float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
        bool any = false;
        void ScanVerts(IEnumerable<V> verts)
        {
            foreach (var v in verts)
            {
                any = true;
                if (v.Y < minY) minY = v.Y;
                if (v.X < minX) minX = v.X;
                if (v.X > maxX) maxX = v.X;
                if (v.Z < minZ) minZ = v.Z;
                if (v.Z > maxZ) maxZ = v.Z;
            }
        }
        foreach (var part in r.Parts) ScanVerts(part.World);
        foreach (var p in s.Shown()) ScanVerts(r.Posed[p.Id]);
        if (!any) return;

        float floorY = MathF.Abs(minY) < 0.08f ? minY : 0f;
        float midX = (minX + maxX) * 0.5f;
        float midZ = (minZ + maxZ) * 0.5f;

        // Compute left/right foot contact footprints near floorY.
        V leftSum = default, rightSum = default;
        int leftCnt = 0, rightCnt = 0;
        void ScanFeet(IEnumerable<V> verts)
        {
            foreach (var v in verts)
            {
                if (v.Y - floorY > 0.09f) continue;
                if (v.X >= midX) { leftSum += v; leftCnt++; }
                else { rightSum += v; rightCnt++; }
            }
        }
        foreach (var part in r.Parts) ScanFeet(part.World);
        foreach (var p in s.Shown()) ScanFeet(r.Posed[p.Id]);

        V leftFoot = leftCnt > 0 ? leftSum / leftCnt : new(midX + 0.09f, floorY, midZ);
        V rightFoot = rightCnt > 0 ? rightSum / rightCnt : new(midX - 0.09f, floorY, midZ);

        // 1. Glossy vertical mirror reflection (skowt.cc aesthetic) when FloorReflection == true.
        if (rs.FloorReflection && camFloorN.Z < 0.85f)
        {
            DrawFloorReflection(s, r, fb, rs, cam, unit, persp, distD, nearPlane, light, floorY, renderScale);
        }

        // 1.5. Perspective-grounded directional cast shadow with contact hardening + distance-widening penumbra.
        if (rs.CastShadow && camFloorN.Z < 0.92f)
        {
            DrawCastShadow(s, r, fb, cam, unit, persp, distD, nearPlane, light, floorY, renderScale);
        }

        // 2. Grounded soft floor contact shadow on y = floorY.
        if (!rs.FloorShadow && !rs.FloorReflection) return;
        float stanceRx = Math.Clamp((maxX - minX) * 0.48f, 0.18f, 0.44f);
        float stanceRz = Math.Clamp(MathF.Max(maxZ - minZ, 0.26f) * 0.68f, 0.18f, 0.40f);

        if (persp || camFloorN.Z > 0.04f)
        {
            // Project corners of the floor shadow stage to bound screen-space ray-plane intersection.
            float padX = MathF.Max(0.75f, stanceRx * 2.8f), padZ = MathF.Max(0.75f, stanceRz * 2.8f);
            int sx0 = w, sy0 = h, sx1 = -1, sy1 = -1;
            V[] corners = [
                new(midX - padX, floorY, midZ - padZ), new(midX + padX, floorY, midZ - padZ),
                new(midX - padX, floorY, midZ + padZ), new(midX + padX, floorY, midZ + padZ)
            ];
            foreach (var c in corners)
            {
                var cv = V.TransformNormal(c - Center, cam);
                float sc = persp ? distD / MathF.Max(nearPlane, distD - cv.Z) : 1f;
                int px = (int)(w * 0.5f + cv.X * unit * sc);
                int py = (int)(h * 0.5f - cv.Y * unit * sc);
                if (px < sx0) sx0 = px; if (px > sx1) sx1 = px;
                if (py < sy0) sy0 = py; if (py > sy1) sy1 = py;
            }
            sx0 = Math.Clamp(sx0 - 4, 0, w - 1); sx1 = Math.Clamp(sx1 + 4, 0, w - 1);
            sy0 = Math.Clamp(sy0 - 4, 0, h - 1); sy1 = Math.Clamp(sy1 + 4, 0, h - 1);
            if (sx0 <= sx1 && sy0 <= sy1)
            {
                M invCam = M.Transpose(cam);
                V camOriginWorld = Center + V.TransformNormal(new V(0, 0, distD), invCam);
                float invUnit = 1f / unit;
                float invStanceX2 = 1f / (stanceRx * stanceRx);
                float invStanceZ2 = 1f / (stanceRz * stanceRz);
                const float footR2 = 0.13f * 0.13f;
                const float stageR2 = 0.72f * 0.72f;

                for (int y = sy0; y <= sy1; y++)
                {
                    float cy = -(y + 0.5f - h * 0.5f) * invUnit;
                    int row = y * w;
                    for (int x = sx0; x <= sx1; x++)
                    {
                        float cx = (x + 0.5f - w * 0.5f) * invUnit;
                        V hitWorld;
                        if (persp)
                        {
                            V dirCam = new(cx, cy, -distD);
                            V dirWorld = V.TransformNormal(dirCam, invCam);
                            if (dirWorld.Y >= -1e-4f) continue;
                            float t = (floorY - camOriginWorld.Y) / dirWorld.Y;
                            if (t <= 0f || t > 25f) continue;
                            hitWorld = camOriginWorld + dirWorld * t;
                        }
                        else
                        {
                            V pWorld = Center + V.TransformNormal(new V(cx, cy, 0), invCam);
                            V dirWorld = V.TransformNormal(new V(0, 0, -1), invCam);
                            if (MathF.Abs(dirWorld.Y) < 1e-4f) continue;
                            float t = (floorY - pWorld.Y) / dirWorld.Y;
                            hitWorld = pWorld + dirWorld * t;
                        }

                        float dx = hitWorld.X - midX, dz = hitWorld.Z - midZ;
                        float dist2 = dx * dx + dz * dz;
                        if (dist2 > stageR2 * 2.4f) continue;

                        // Subtle radial studio stage lift on shadow-only mode makes grounded shadows pop on dark backgrounds.
                        V bg = AnimeShader.UnpackRgb(fb.Rgb[row + x]);
                        if (!rs.FloorReflection)
                        {
                            float stageGlow = MathF.Exp(-dist2 / stageR2) * 0.045f;
                            bg += new V(stageGlow * 0.94f, stageGlow * 0.96f, stageGlow * 1.08f);
                        }

                        float poolD2 = dx * dx * invStanceX2 + dz * dz * invStanceZ2;
                        float pool = poolD2 < 3.2f ? MathF.Exp(-poolD2 * 1.35f) * 0.42f : 0f;
                        float ldx = hitWorld.X - leftFoot.X, ldz = hitWorld.Z - leftFoot.Z;
                        float rdx = hitWorld.X - rightFoot.X, rdz = hitWorld.Z - rightFoot.Z;
                        float lFoot = leftCnt > 0 ? MathF.Exp(-(ldx * ldx + ldz * ldz) / footR2) * 0.64f : 0f;
                        float rFoot = rightCnt > 0 ? MathF.Exp(-(rdx * rdx + rdz * rdz) / footR2) * 0.64f : 0f;
                        float occ = Math.Clamp(pool + MathF.Max(lFoot, rFoot), 0f, 0.80f);

                        fb.Rgb[row + x] = AnimeShader.PackRgb(bg * (1f - occ));
                    }
                }
            }
        }
        else
        {
            // Level orthographic camera: draw a soft grounded elliptical contact shadow at the foot baseline.
            var fc = V.TransformNormal(new V(midX, floorY, midZ) - Center, cam);
            float scx = w * 0.5f + fc.X * unit;
            float scy = h * 0.5f - fc.Y * unit;
            float rx = Math.Clamp(stanceRx * unit * 1.15f, 10f, w * 0.36f);
            float ry = Math.Clamp(unit * 0.036f, 4f, Math.Max(4f, (h - scy - 6f) * 0.75f));
            int x0 = Math.Clamp((int)(scx - rx * 1.7f), 4, w - 5);
            int x1 = Math.Clamp((int)(scx + rx * 1.7f), 4, w - 5);
            int y0 = Math.Clamp((int)(scy - ry * 1.7f), 4, h - 5);
            int y1 = Math.Clamp((int)(scy + ry * 1.7f), 4, h - 5);
            for (int y = y0; y <= y1; y++)
            {
                float ny = (y + 0.5f - scy) / ry;
                int row = y * w;
                for (int x = x0; x <= x1; x++)
                {
                    float nx = (x + 0.5f - scx) / rx;
                    float d2 = nx * nx + ny * ny;
                    if (d2 > 2.8f) continue;
                    float occ = MathF.Exp(-d2 * 1.35f) * 0.62f;
                    V bg = AnimeShader.UnpackRgb(fb.Rgb[row + x]);
                    fb.Rgb[row + x] = AnimeShader.PackRgb(bg * (1f - occ));
                }
            }
        }
    }

    void DrawCastShadow(
        Scene s, Rig r, FrameBuffers fb,
        M cam, float unit, bool persp, float distD, float nearPlane,
        in AnimeShader.LightRig light, float floorY, float renderScale)
    {
        int w = fb.W, h = fb.H;
        // Key light direction transformed back into world space with grounded >= 38° elevation.
        V worldL = V.TransformNormal(light.KeyDir, M.Transpose(cam));
        if (worldL.Y < 0.62f) worldL = V.Normalize(new V(worldL.X * 0.78f, 0.62f, worldL.Z * 0.78f));
        float invLy = 1f / worldL.Y;

        var cov = new byte[w * h];
        var minH = new float[w * h];
        Array.Fill(minH, float.MaxValue);
        int minX = w, maxX = -1, minY = h, maxY = -1;

        void ProjectTri(V v0, V v1, V v2)
        {
            float h0 = MathF.Max(0f, v0.Y - floorY);
            float h1 = MathF.Max(0f, v1.Y - floorY);
            float h2 = MathF.Max(0f, v2.Y - floorY);
            V p0 = new(v0.X - worldL.X * h0 * invLy, floorY, v0.Z - worldL.Z * h0 * invLy);
            V p1 = new(v1.X - worldL.X * h1 * invLy, floorY, v1.Z - worldL.Z * h1 * invLy);
            V p2 = new(v2.X - worldL.X * h2 * invLy, floorY, v2.Z - worldL.Z * h2 * invLy);

            V c0 = V.TransformNormal(p0 - Center, cam);
            V c1 = V.TransformNormal(p1 - Center, cam);
            V c2 = V.TransformNormal(p2 - Center, cam);
            if (persp && (distD - c0.Z <= nearPlane || distD - c1.Z <= nearPlane || distD - c2.Z <= nearPlane)) return;

            float s0 = persp ? distD / (distD - c0.Z) : 1f;
            float s1 = persp ? distD / (distD - c1.Z) : 1f;
            float s2 = persp ? distD / (distD - c2.Z) : 1f;
            V a = new(w * 0.5f + c0.X * unit * s0, h * 0.5f - c0.Y * unit * s0, c0.Z);
            V b = new(w * 0.5f + c1.X * unit * s1, h * 0.5f - c1.Y * unit * s1, c1.Z);
            V c = new(w * 0.5f + c2.X * unit * s2, h * 0.5f - c2.Y * unit * s2, c2.Z);

            V u = b - a, v = c - a;
            float det = u.X * v.Y - u.Y * v.X;
            if (Math.Abs(det) < 1e-6f) return;

            int left = Math.Max(0, (int)MathF.Min(a.X, MathF.Min(b.X, c.X)));
            int right = Math.Min(w - 1, (int)MathF.Max(a.X, MathF.Max(b.X, c.X)));
            int top = Math.Max(0, (int)MathF.Min(a.Y, MathF.Min(b.Y, c.Y)));
            int bottom = Math.Min(h - 1, (int)MathF.Max(a.Y, MathF.Max(b.Y, c.Y)));
            if (left > right || top > bottom) return;
            if (left < minX) minX = left; if (right > maxX) maxX = right;
            if (top < minY) minY = top; if (bottom > maxY) maxY = bottom;

            float inv = 1f / det;
            for (int y = top; y <= bottom; y++)
            {
                int row = y * w;
                for (int x = left; x <= right; x++)
                {
                    float dx = x + 0.5f - a.X, dy = y + 0.5f - a.Y;
                    float j = (dx * v.Y - dy * v.X) * inv, k = (dy * u.X - dx * u.Y) * inv, i0 = 1f - j - k;
                    if (i0 < -1e-4f || j < -1e-4f || k < -1e-4f) continue;
                    int addr = row + x;
                    cov[addr] = 1;
                    float ch = h0 * i0 + h1 * j + h2 * k;
                    if (ch < minH[addr]) minH[addr] = ch;
                }
            }
        }

        foreach (var part in r.Parts)
        {
            if (part.Alpha == "BLEND" && (part.Style?.Opacity ?? 1f) < 0.4f) continue;
            var idx = part.Indices;
            for (int t = 0; t < idx.Length; t += 3)
                ProjectTri(part.World[idx[t]], part.World[idx[t + 1]], part.World[idx[t + 2]]);
        }
        foreach (var p in s.Shown())
        {
            var pts = r.Posed[p.Id];
            for (int f = 0; f < p.Faces.Count; f++)
            {
                int[] face = p.Faces[f];
                foreach (var (ia, ib, ic) in Polygon.Triangles(p, f))
                    ProjectTri(pts[face[ia]], pts[face[ib]], pts[face[ic]]);
            }
        }

        if (minX > maxX || minY > maxY) return;

        int pad = Math.Clamp((int)(12 * renderScale), 4, 20);
        int xStart = Math.Max(0, minX - pad), xEnd = Math.Min(w - 1, maxX + pad);
        int yStart = Math.Max(0, minY - pad), yEnd = Math.Min(h - 1, maxY + pad);

        // Contact-hardening penumbra gather: razor-dark hairline right at soles (h < 0.06m),
        // progressively widening soft penumbra blur as caster height above floor increases!
        void Row(int y)
        {
            int row = y * w;
            for (int x = xStart; x <= xEnd; x++)
            {
                int i = row + x;
                float hLocal = minH[i];
                if (hLocal == float.MaxValue)
                {
                    // Probe nearby caster height so soft penumbra feathers smoothly outside the hard shadow boundary.
                    int probe = Math.Max(2, (int)(5 * renderScale));
                    for (int dy = -probe; dy <= probe; dy += probe)
                    {
                        int sy = Math.Clamp(y + dy, 0, h - 1);
                        for (int dx = -probe; dx <= probe; dx += probe)
                        {
                            float nh = minH[sy * w + Math.Clamp(x + dx, 0, w - 1)];
                            if (nh < hLocal) hLocal = nh;
                        }
                    }
                    if (hLocal == float.MaxValue) continue;
                }

                float shadowVal;
                float opacity;
                if (hLocal < 0.055f)
                {
                    // Razor-dark contact shadow right beneath shoe soles / heels.
                    shadowVal = cov[i];
                    opacity = 0.76f;
                }
                else
                {
                    int rad = Math.Clamp((int)(hLocal * 5.8f * renderScale), 1, pad);
                    int step = rad > 4 ? 2 : 1;
                    float sum = 0f, wSum = 0f;
                    for (int dy = -rad; dy <= rad; dy += step)
                    {
                        int sy = Math.Clamp(y + dy, 0, h - 1);
                        int sr = sy * w;
                        for (int dx = -rad; dx <= rad; dx += step)
                        {
                            if (dx * dx + dy * dy > rad * rad + 1) continue;
                            sum += cov[sr + Math.Clamp(x + dx, 0, w - 1)];
                            wSum += 1f;
                        }
                    }
                    shadowVal = wSum > 0f ? sum / wSum : 0f;
                    opacity = float.Lerp(0.58f, 0.28f, Math.Clamp(hLocal / 1.45f, 0f, 1f));
                }

                float occ = shadowVal * opacity;
                if (occ <= 0.005f) continue;

                V bg = AnimeShader.UnpackRgb(fb.Rgb[i]);
                V coolShadow = new(1f - occ * 1.04f, 1f - occ * 1.02f, 1f - occ * 0.92f);
                fb.Rgb[i] = AnimeShader.PackRgb(bg * coolShadow);
            }
        }

        if (yEnd - yStart >= 128) Parallel.For(yStart, yEnd + 1, Row);
        else for (int y = yStart; y <= yEnd; y++) Row(y);
    }

    void DrawFloorReflection(
        Scene s, Rig r, FrameBuffers fb, RenderSettings rs,
        M cam, float unit, bool persp, float distD, float nearPlane,
        in AnimeShader.LightRig light, float floorY, float renderScale)
    {
        int w = fb.W, h = fb.H;
        const float maxReflHeight = 0.52f;

        var reflRgb = new int[w * h];
        var reflDepth = new float[w * h];
        var reflH = new float[w * h];
        Array.Fill(reflDepth, float.NegativeInfinity);
        Array.Fill(reflH, -1f);

        bool bilinear = rs.Bilinear;
        bool classic = rs.Look == RenderLook.Classic;
        V classicKey = classic ? ClassicKey(rs, light) : default;
        int minScreenY = h, maxScreenY = -1;

        V ProjRefl(V world, out V camPos, out float invW)
        {
            var mirrored = new V(world.X, 2f * floorY - world.Y, world.Z);
            camPos = V.TransformNormal(mirrored - Center, cam);
            if (persp)
            {
                float d = MathF.Max(nearPlane, distD - camPos.Z);
                invW = distD / d;
                return new(w * .5f + camPos.X * unit * invW, h * .5f - camPos.Y * unit * invW, camPos.Z);
            }
            invW = 1f;
            return new(w * .5f + camPos.X * unit, h * .5f - camPos.Y * unit, camPos.Z);
        }

        foreach (var part in r.Parts)
        {
            if (part.World.Length == 0) continue;
            // Quick vertical bounds skip for upper-body parts far above floorY.
            bool hasLow = false;
            for (int i = 0; i < part.World.Length; i++)
            {
                if (part.World[i].Y - floorY < maxReflHeight) { hasLow = true; break; }
            }
            if (!hasLow) continue;

            var mat = AnimeShader.Prepare(part);
            var tintRgb = AnimeShader.UnpackRgb(part.Tint);
            int vc = part.World.Length;
            var scr = new V[vc];
            var cPos = new V[vc];
            var iw = new float[vc];
            var cNorm = new V[vc];
            var hAbove = new float[vc];
            for (int i = 0; i < vc; i++)
            {
                hAbove[i] = part.World[i].Y - floorY;
                scr[i] = ProjRefl(part.World[i], out cPos[i], out iw[i]);
                var mn = new V(part.Directions[i].X, -part.Directions[i].Y, part.Directions[i].Z);
                var cn = V.TransformNormal(mn, cam);
                cNorm[i] = cn.LengthSquared() > 1e-12f ? V.Normalize(cn) : V.UnitZ;
            }

            var idx = part.Indices;
            for (int t = 0; t < idx.Length; t += 3)
            {
                int ia = idx[t], ib = idx[t + 1], ic = idx[t + 2];
                if (hAbove[ia] > maxReflHeight && hAbove[ib] > maxReflHeight && hAbove[ic] > maxReflHeight) continue;
                if (persp && (distD - cPos[ia].Z <= nearPlane || distD - cPos[ib].Z <= nearPlane || distD - cPos[ic].Z <= nearPlane)) continue;

                V a = scr[ia], b = scr[ib], c = scr[ic];
                V u = b - a, v = c - a;
                float det = u.X * v.Y - u.Y * v.X;
                // Y-mirroring flips screen-space winding, so backface cull reverses to det < 0.
                if (Math.Abs(det) < 1e-5f || (!part.TwoSided && det < 0)) continue;

                int left = Math.Max(0, (int)MathF.Min(a.X, MathF.Min(b.X, c.X)));
                int right = Math.Min(w - 1, (int)MathF.Max(a.X, MathF.Max(b.X, c.X)));
                int top = Math.Max(0, (int)MathF.Min(a.Y, MathF.Min(b.Y, c.Y)));
                int bottom = Math.Min(h - 1, (int)MathF.Max(a.Y, MathF.Max(b.Y, c.Y)));
                if (left > right || top > bottom) continue;
                if (top < minScreenY) minScreenY = top;
                if (bottom > maxScreenY) maxScreenY = bottom;

                float inv = 1f / det;
                float iwa = iw[ia], iwb = iw[ib], iwc = iw[ic];
                bool flipN = part.TwoSided && det < 0;
                bool hasUv = part.Uv.Length > 0;
                bool hasTex = part.Pixels != null && hasUv;
                Vector2 uva = hasUv ? part.Uv[ia] : default, uvb = hasUv ? part.Uv[ib] : default, uvc = hasUv ? part.Uv[ic] : default;

                for (int y = top; y <= bottom; y++)
                {
                    int row = y * w;
                    for (int x = left; x <= right; x++)
                    {
                        float dx = x + 0.5f - a.X, dy = y + 0.5f - a.Y;
                        float j = (dx * v.Y - dy * v.X) * inv, k = (dy * u.X - dx * u.Y) * inv, i0 = 1f - j - k;
                        if (i0 < -1e-5f || j < -1e-5f || k < -1e-5f) continue;

                        float wi, wj, wk;
                        if (persp)
                        {
                            float pi = i0 * iwa, pj = j * iwb, pk = k * iwc;
                            float invSum = 1f / (pi + pj + pk);
                            wi = pi * invSum; wj = pj * invSum; wk = pk * invSum;
                        }
                        else { wi = i0; wj = j; wk = k; }

                        float hVal = hAbove[ia] * wi + hAbove[ib] * wj + hAbove[ic] * wk;
                        if (hVal < -0.01f || hVal > maxReflHeight) continue;

                        float z = a.Z * wi + b.Z * wj + c.Z * wk;
                        int addr = row + x;
                        if (z < reflDepth[addr]) continue;

                        V albedo = tintRgb;
                        if (hasTex)
                        {
                            var uv = uva * wi + uvb * wj + uvc * wk;
                            int tex = bilinear ? AnimeShader.SampleBilinear(part, uv) : AnimeShader.SampleNearest(part, uv);
                            if (part.Alpha == "MASK" && (tex >>> 24) < 255 * part.Cutoff) continue;
                            if (part.Alpha == "BLEND" && (tex >>> 24) < 24) continue;
                            albedo *= AnimeShader.UnpackRgb(tex);
                        }

                        V n = cNorm[ia] * wi + cNorm[ib] * wj + cNorm[ic] * wk;
                        if (flipN) n = -n;
                        n = n.LengthSquared() > 1e-12f ? V.Normalize(n) : V.UnitZ;
                        int shaded;
                        if (classic)
                        {
                            shaded = AnimeShader.PackRgb(albedo * ClassicLight(n, classicKey));
                        }
                        else
                        {
                            V vDir = persp ? V.Normalize(new V(0, 0, distD) - (cPos[ia] * wi + cPos[ib] * wj + cPos[ic] * wk)) : V.UnitZ;
                            shaded = AnimeShader.ShadePixel(rs.Look, albedo, n, vDir, hasUv ? (uva * wi + uvb * wj + uvc * wk) : default, mat, light, rs, out _);
                        }
                        reflRgb[addr] = shaded;
                        reflDepth[addr] = z;
                        reflH[addr] = MathF.Max(0f, hVal);
                    }
                }
            }
        }

        if (minScreenY > maxScreenY) return;

        // Floor gloss softening & height-faded Fresnel composite over background.
        // When ReflectionBlur == true, contact-hardening keeps soles razor-sharp and blurs progressively with distance!
        int yStart = Math.Max(1, minScreenY);
        int yEnd = Math.Min(h - 2, maxScreenY);
        bool contactBlur = rs.ReflectionBlur;
        for (int y = yStart; y <= yEnd; y++)
        {
            int row = y * w;
            for (int x = 1; x < w - 1; x++)
            {
                int i = row + x;
                float hv = reflH[i];
                if (hv < 0f) continue;

                V rc;
                if (contactBlur)
                {
                    int rad = (int)MathF.Floor(Math.Clamp((hv - 0.025f) / maxReflHeight, 0f, 1f) * 6.5f * renderScale);
                    if (rad <= 0)
                    {
                        rc = AnimeShader.UnpackRgb(reflRgb[i]);
                    }
                    else
                    {
                        V sum = default;
                        float wSum = 0f;
                        int step = rad > 3 ? 2 : 1;
                        for (int dy = -rad; dy <= rad; dy += step)
                        {
                            int sy = Math.Clamp(y + dy, 0, h - 1);
                            int sr = sy * w;
                            for (int dx = -rad; dx <= rad; dx += step)
                            {
                                int sx = Math.Clamp(x + dx, 0, w - 1);
                                int si = sr + sx;
                                if (reflH[si] >= 0f)
                                {
                                    sum += AnimeShader.UnpackRgb(reflRgb[si]);
                                    wSum += 1f;
                                }
                            }
                        }
                        rc = wSum > 0f ? sum / wSum : AnimeShader.UnpackRgb(reflRgb[i]);
                    }
                }
                else
                {
                    V sum = AnimeShader.UnpackRgb(reflRgb[i]) * 2f;
                    float wSum = 2f;
                    if (reflH[i - 1] >= 0f) { sum += AnimeShader.UnpackRgb(reflRgb[i - 1]); wSum += 1f; }
                    if (reflH[i + 1] >= 0f) { sum += AnimeShader.UnpackRgb(reflRgb[i + 1]); wSum += 1f; }
                    if (reflH[i - w] >= 0f) { sum += AnimeShader.UnpackRgb(reflRgb[i - w]); wSum += 1f; }
                    if (reflH[i + w] >= 0f) { sum += AnimeShader.UnpackRgb(reflRgb[i + w]); wSum += 1f; }
                    rc = sum / wSum;
                }
                float t = Math.Clamp(hv / maxReflHeight, 0f, 1f);
                float fade = (1f - t) * (1f - t);
                float alpha = 0.27f * fade;
                if (alpha <= 0.004f) continue;

                V bg = AnimeShader.UnpackRgb(fb.Rgb[i]);
                fb.Rgb[i] = AnimeShader.PackRgb(V.Lerp(bg, rc, alpha));
            }
        }
    }

    ShadowMap? BuildShadowMap(Scene s, Rig r, PreparedSurface[] prepared, M cam, in AnimeShader.LightRig light)
    {
        M invCam = M.Transpose(cam);
        V lightDirW = V.TransformNormal(light.KeyDir, invCam);
        lightDirW = lightDirW.LengthSquared() > 1e-10f ? V.Normalize(lightDirW) : V.UnitY;
        V refUp = MathF.Abs(lightDirW.Y) < 0.95f ? V.UnitY : V.UnitX;
        V lightRightW = V.Normalize(V.Cross(refUp, lightDirW));
        V lightUpW = V.Cross(lightDirW, lightRightW);

        var casters = new List<ShadowCaster>(prepared.Length + 4);
        for (int i = 0; i < prepared.Length; i++)
        {
            var ps = prepared[i];
            if (ps.Part.World.Length == 0 || ps.Part.Indices.Length < 3) continue;
            if (ps.Mat.RenderLayer == 2 || ps.Mat.Emissive > 0.6f) continue;
            if (ps.Part.Alpha == "BLEND" && ps.Mat.Opacity < 0.45f) continue;
            Surface? maskSurf = ps.Part.Alpha == "MASK" && ps.Part.Pixels != null && ps.Part.Uv.Length > 0 ? ps.Part : null;
            casters.Add(new ShadowCaster(ps.Part.World, ps.Part.Indices, maskSurf));
        }

        static int[] TriangulateProp(Prop p)
        {
            var tris = new List<int>(p.Faces.Count * 6);
            for (int fIdx = 0; fIdx < p.Faces.Count; fIdx++)
            {
                int[] f = p.Faces[fIdx];
                if (f.Length == 4 && p.Smooth)
                {
                    tris.Add(f[0]); tris.Add(f[1]); tris.Add(f[2]);
                    tris.Add(f[0]); tris.Add(f[2]); tris.Add(f[3]);
                }
                else
                {
                    foreach (var (a, b, c) in Polygon.Triangles(p, fIdx))
                    {
                        tris.Add(f[a]); tris.Add(f[b]); tris.Add(f[c]);
                    }
                }
            }
            return tris.ToArray();
        }

        foreach (var p in s.Shown())
        {
            var propMat = AnimeShader.PrepareProp(p.Name);
            if (propMat.Emissive <= 0.6f && propMat.Opacity >= 0.45f && r.Posed.TryGetValue(p.Id, out var posed) && posed.Length > 0)
            {
                var idx = TriangulateProp(p);
                if (idx.Length >= 3) casters.Add(new ShadowCaster(posed, idx, null));
            }
            if (p.BuildHair() is { } hair && hair.Mesh.Points.Count > 0)
            {
                var transform = Sculpting && Selected == p.Id && p.Skin != null ? M.Identity : p.HairTransform(r);
                var hairPts = new V[hair.Mesh.Points.Count];
                for (int i = 0; i < hairPts.Length; i++) hairPts[i] = V.Transform(hair.Mesh.Points[i], transform);
                var idx = TriangulateProp(hair.Mesh);
                if (idx.Length >= 3) casters.Add(new ShadowCaster(hairPts, idx, null));
            }
        }

        if (casters.Count == 0) return null;

        float minLx = float.MaxValue, maxLx = float.MinValue;
        float minLy = float.MaxValue, maxLy = float.MinValue;
        bool anyVert = false;
        for (int cIdx = 0; cIdx < casters.Count; cIdx++)
        {
            var verts = casters[cIdx].World;
            for (int i = 0; i < verts.Length; i++)
            {
                anyVert = true;
                V v = verts[i];
                float lx = V.Dot(v, lightRightW);
                float ly = V.Dot(v, lightUpW);
                if (lx < minLx) minLx = lx; if (lx > maxLx) maxLx = lx;
                if (ly < minLy) minLy = ly; if (ly > maxLy) maxLy = ly;
            }
        }
        if (!anyVert) return null;

        const int smSize = ShadowMap.Size;
        float extX = MathF.Max(0.1f, maxLx - minLx);
        float extY = MathF.Max(0.1f, maxLy - minLy);
        float span = MathF.Max(extX, extY) * 1.06f;
        float originX = (minLx + maxLx) * 0.5f - span * 0.5f;
        float originY = (minLy + maxLy) * 0.5f - span * 0.5f;
        float scaleXY = (smSize - 1) / span;
        float texelWorld = span / (smSize - 1);
        float normalOffset = MathF.Max(1e-4f, texelWorld * 1.5f);
        float depthBias = MathF.Max(1e-4f, texelWorld * 1.0f);

        shadowDepthBuf ??= new float[smSize * smSize];
        Array.Fill(shadowDepthBuf, float.NegativeInfinity);

        V camRight = V.TransformNormal(lightRightW, cam);
        V camUp = V.TransformNormal(lightUpW, cam);
        V camDir = V.TransformNormal(lightDirW, cam);
        V centerOffset = new(V.Dot(Center, lightRightW), V.Dot(Center, lightUpW), V.Dot(Center, lightDirW));
        var sm = new ShadowMap(shadowDepthBuf, lightRightW, lightUpW, lightDirW, camRight, camUp, camDir, centerOffset,
            originX, originY, scaleXY, normalOffset, depthBias);

        var projMeshes = new V[casters.Count][];
        void ProjCaster(int mIdx)
        {
            var verts = casters[mIdx].World;
            var dst = new V[verts.Length];
            for (int i = 0; i < verts.Length; i++) dst[i] = sm.ProjectWorld(verts[i]);
            projMeshes[mIdx] = dst;
        }
        if (casters.Count >= 4) Parallel.For(0, casters.Count, ProjCaster);
        else for (int mIdx = 0; mIdx < casters.Count; mIdx++) ProjCaster(mIdx);

        const int bandH = ShadowMap.BandH;
        const int bandCount = smSize / bandH;
        var bands = new List<BinTri>[bandCount];
        for (int b = 0; b < bandCount; b++) bands[b] = new List<BinTri>(256);

        for (int mIdx = 0; mIdx < casters.Count; mIdx++)
        {
            var pts = projMeshes[mIdx];
            var idx = casters[mIdx].Indices;
            for (int t = 0; t < idx.Length; t += 3)
            {
                int ia = idx[t], ib = idx[t + 1], ic = idx[t + 2];
                V a = pts[ia], b = pts[ib], c = pts[ic];
                float det = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
                if (MathF.Abs(det) < 1e-6f) continue;
                int left = Math.Max(0, (int)MathF.Min(a.X, MathF.Min(b.X, c.X)));
                int right = Math.Min(smSize - 1, (int)MathF.Max(a.X, MathF.Max(b.X, c.X)));
                int y0 = Math.Max(0, (int)MathF.Min(a.Y, MathF.Min(b.Y, c.Y)));
                int y1 = Math.Min(smSize - 1, (int)MathF.Max(a.Y, MathF.Max(b.Y, c.Y)));
                if (left > right || y0 > y1) continue;
                int b0 = y0 / bandH, b1 = y1 / bandH;
                var bt = new BinTri(mIdx, ia, ib, ic);
                for (int bi = b0; bi <= b1; bi++) bands[bi].Add(bt);
            }
        }

        Parallel.For(0, bandCount, band =>
        {
            var list = bands[band];
            if (list.Count == 0) return;
            int yMin = band * bandH;
            int yMax = yMin + bandH - 1;
            var smDepth = sm.Depth;

            for (int ti = 0; ti < list.Count; ti++)
            {
                var bt = list[ti];
                var pts = projMeshes[bt.SurfaceIdx];
                var maskSurf = casters[bt.SurfaceIdx].MaskSurface;
                V a = pts[bt.A], b = pts[bt.B], c = pts[bt.C];
                V u = b - a, v = c - a;
                float det = u.X * v.Y - u.Y * v.X;
                if (MathF.Abs(det) < 1e-6f) continue;

                int left = Math.Max(0, (int)MathF.Min(a.X, MathF.Min(b.X, c.X)));
                int right = Math.Min(smSize - 1, (int)MathF.Max(a.X, MathF.Max(b.X, c.X)));
                int top = Math.Max(yMin, (int)MathF.Min(a.Y, MathF.Min(b.Y, c.Y)));
                int bottom = Math.Min(yMax, (int)MathF.Max(a.Y, MathF.Max(b.Y, c.Y)));
                if (left > right || top > bottom) continue;

                float inv = 1f / det;
                float djdx = v.Y * inv, dkdx = -u.Y * inv;
                int maskCut = maskSurf != null ? (int)(255f * Math.Clamp(maskSurf.Cutoff, 0.05f, 0.95f)) : 0;
                Vector2 uva = maskSurf != null ? maskSurf.Uv[bt.A] : default;
                Vector2 uvb = maskSurf != null ? maskSurf.Uv[bt.B] : default;
                Vector2 uvc = maskSurf != null ? maskSurf.Uv[bt.C] : default;

                for (int y = top; y <= bottom; y++)
                {
                    float dy = y + 0.5f - a.Y;
                    float dx0 = left + 0.5f - a.X;
                    float j = (dx0 * v.Y - dy * v.X) * inv;
                    float k = (dy * u.X - dx0 * u.Y) * inv;
                    int row = y * smSize;
                    for (int x = left; x <= right; x++, j += djdx, k += dkdx)
                    {
                        float i0 = 1f - j - k;
                        if (i0 < -1e-4f || j < -1e-4f || k < -1e-4f) continue;
                        float z = a.Z * i0 + b.Z * j + c.Z * k;
                        int addr = row + x;
                        if (z <= smDepth[addr]) continue;
                        if (maskSurf != null)
                        {
                            var uv = uva * i0 + uvb * j + uvc * k;
                            int tex = AnimeShader.SampleNearest(maskSurf, uv);
                            if ((tex >>> 24) < maskCut) continue;
                        }
                        smDepth[addr] = z;
                    }
                }
            }
        });

        return sm;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static bool TryGetScreenYRange(
        in PreparedSurface ps, int ia, int ib, int ic,
        bool persp, float distD, float nearPlane, int w, int h,
        out int y0, out int y1)
    {
        if (persp)
        {
            float da = distD - ps.CamPos[ia].Z, db = distD - ps.CamPos[ib].Z, dc = distD - ps.CamPos[ic].Z;
            if (da <= nearPlane && db <= nearPlane && dc <= nearPlane) { y0 = 1; y1 = 0; return false; }
            if (da <= nearPlane || db <= nearPlane || dc <= nearPlane)
            {
                y0 = 0; y1 = h - 1; return true;
            }
        }
        V a = ps.ScreenPos[ia], b = ps.ScreenPos[ib], c = ps.ScreenPos[ic];
        V u = b - a, v = c - a;
        float det = u.X * v.Y - u.Y * v.X;
        if (Math.Abs(det) < 1e-5f || (!ps.Part.TwoSided && det > 0)) { y0 = 1; y1 = 0; return false; }
        int left = Math.Max(0, (int)MathF.Min(a.X, MathF.Min(b.X, c.X)));
        int right = Math.Min(w - 1, (int)MathF.Max(a.X, MathF.Max(b.X, c.X)));
        y0 = Math.Max(0, (int)MathF.Min(a.Y, MathF.Min(b.Y, c.Y)));
        y1 = Math.Min(h - 1, (int)MathF.Max(a.Y, MathF.Max(b.Y, c.Y)));
        return left <= right && y0 <= y1;
    }

    void DrawPreparedSurfaceList(
        FrameBuffers fb, PreparedSurface[] prepared, List<int> surfaceIndices, int totalTris,
        RenderSettings rs, in AnimeShader.LightRig light, ShadowMap? shadowMap,
        bool persp, float distD, float nearPlane, float unit, bool bilinear, bool overHairMode)
    {
        int w = fb.W, h = fb.H;
        if (Wire || h < RasterBandH * 2 || totalTris < 64)
        {
            for (int si = 0; si < surfaceIndices.Count; si++)
            {
                var ps = prepared[surfaceIndices[si]];
                DrawPreparedSurface(fb, ps, rs, light, shadowMap, persp, distD, nearPlane, unit, bilinear, overHairMode && ps.IsBlend, overHairMode, 0, h - 1);
            }
            return;
        }

        int bandCount = (h + RasterBandH - 1) / RasterBandH;
        int initCap = Math.Max(16, (totalTris * 2) / bandCount);
        var bands = new List<BinTri>[bandCount];
        for (int b = 0; b < bandCount; b++) bands[b] = new List<BinTri>(initCap);

        for (int si = 0; si < surfaceIndices.Count; si++)
        {
            int sIdx = surfaceIndices[si];
            var ps = prepared[sIdx];
            var idx = ps.Part.Indices;
            for (int i = 0; i < idx.Length; i += 3)
            {
                int ia = idx[i], ib = idx[i + 1], ic = idx[i + 2];
                if (!TryGetScreenYRange(ps, ia, ib, ic, persp, distD, nearPlane, w, h, out int y0, out int y1)) continue;
                int b0 = y0 / RasterBandH, b1 = y1 / RasterBandH;
                var bt = new BinTri(sIdx, ia, ib, ic);
                for (int b = b0; b <= b1; b++) bands[b].Add(bt);
            }
        }

        var lightCopy = light;
        Parallel.For(0, bandCount, band =>
        {
            var list = bands[band];
            if (list.Count == 0) return;
            int yMin = band * RasterBandH;
            int yMax = Math.Min(h - 1, yMin + RasterBandH - 1);
            for (int t = 0; t < list.Count; t++)
            {
                var bt = list[t];
                var ps = prepared[bt.SurfaceIdx];
                DrawTriangleFromPrepared(fb, ps, bt.A, bt.B, bt.C, rs, lightCopy, shadowMap,
                    persp, distD, nearPlane, unit, bilinear, overHairMode && ps.IsBlend, overHairMode, yMin, yMax);
            }
        });
    }

    void DrawBlendList(
        FrameBuffers fb, PreparedSurface[] prepared, List<BlendTri> blendList,
        RenderSettings rs, in AnimeShader.LightRig light, ShadowMap? shadowMap,
        bool persp, float distD, float nearPlane, float unit, bool bilinear)
    {
        int w = fb.W, h = fb.H;
        if (Wire || h < RasterBandH * 2 || blendList.Count < 64)
        {
            for (int i = 0; i < blendList.Count; i++)
            {
                var bt = blendList[i];
                DrawTriangleFromPrepared(fb, prepared[bt.SurfaceIdx], bt.A, bt.B, bt.C, rs, light, shadowMap,
                    persp, distD, nearPlane, unit, bilinear, true, false, 0, h - 1);
            }
            return;
        }

        int bandCount = (h + RasterBandH - 1) / RasterBandH;
        int initCap = Math.Max(16, (blendList.Count * 2) / bandCount);
        var bands = new List<BinTri>[bandCount];
        for (int b = 0; b < bandCount; b++) bands[b] = new List<BinTri>(initCap);

        for (int i = 0; i < blendList.Count; i++)
        {
            var bt = blendList[i];
            var ps = prepared[bt.SurfaceIdx];
            if (!TryGetScreenYRange(ps, bt.A, bt.B, bt.C, persp, distD, nearPlane, w, h, out int y0, out int y1)) continue;
            int b0 = y0 / RasterBandH, b1 = y1 / RasterBandH;
            var bin = new BinTri(bt.SurfaceIdx, bt.A, bt.B, bt.C);
            for (int b = b0; b <= b1; b++) bands[b].Add(bin);
        }

        var lightCopy = light;
        Parallel.For(0, bandCount, band =>
        {
            var list = bands[band];
            if (list.Count == 0) return;
            int yMin = band * RasterBandH;
            int yMax = Math.Min(h - 1, yMin + RasterBandH - 1);
            for (int t = 0; t < list.Count; t++)
            {
                var bt = list[t];
                DrawTriangleFromPrepared(fb, prepared[bt.SurfaceIdx], bt.A, bt.B, bt.C, rs, lightCopy, shadowMap,
                    persp, distD, nearPlane, unit, bilinear, true, false, yMin, yMax);
            }
        });
    }

    void DrawPreparedSurface(
        FrameBuffers fb, in PreparedSurface ps, RenderSettings rs, in AnimeShader.LightRig light, ShadowMap? shadowMap,
        bool persp, float distD, float nearPlane, float unit, bool bilinear, bool blendMode, bool overHairMode,
        int yMin, int yMax)
    {
        var idx = ps.Part.Indices;
        for (int i = 0; i < idx.Length; i += 3)
            DrawTriangleFromPrepared(fb, ps, idx[i], idx[i + 1], idx[i + 2], rs, light, shadowMap, persp, distD, nearPlane, unit, bilinear, blendMode, overHairMode, yMin, yMax);
    }

    void DrawTriangleFromPrepared(
        FrameBuffers fb, in PreparedSurface ps, int ia, int ib, int ic,
        RenderSettings rs, in AnimeShader.LightRig light, ShadowMap? shadowMap,
        bool persp, float distD, float nearPlane, float unit, bool bilinear,
        bool blendMode, bool overHairMode, int yMin, int yMax)
    {
        var part = ps.Part;
        bool hasUv = part.Uv.Length > 0;
        Vector2 uva = hasUv ? part.Uv[ia] : default, uvb = hasUv ? part.Uv[ib] : default, uvc = hasUv ? part.Uv[ic] : default;

        if (persp)
        {
            float da = distD - ps.CamPos[ia].Z, db = distD - ps.CamPos[ib].Z, dc = distD - ps.CamPos[ic].Z;
            if (da <= nearPlane && db <= nearPlane && dc <= nearPlane) return;
            if (da <= nearPlane || db <= nearPlane || dc <= nearPlane)
            {
                // Sutherland-Hodgman near-plane clip against camPos.Z <= distD - nearPlane.
                Span<V> cp = stackalloc V[4];
                Span<V> cn = stackalloc V[4];
                Span<Vector2> cuv = stackalloc Vector2[4];
                Span<float> cs = stackalloc float[4];
                Span<V> inP = [ps.CamPos[ia], ps.CamPos[ib], ps.CamPos[ic]];
                Span<V> inN = [ps.CamNorm[ia], ps.CamNorm[ib], ps.CamNorm[ic]];
                Span<Vector2> inUv = [uva, uvb, uvc];
                Span<float> inS = rs.Look == RenderLook.Classic ? [ps.ClassicShade[ia], ps.ClassicShade[ib], ps.ClassicShade[ic]] : [1f, 1f, 1f];
                float maxZ = distD - nearPlane;
                int count = 0;
                for (int e = 0; e < 3; e++)
                {
                    int ne = (e + 1) % 3;
                    bool in0 = inP[e].Z <= maxZ, in1 = inP[ne].Z <= maxZ;
                    if (in0) { cp[count] = inP[e]; cn[count] = inN[e]; cuv[count] = inUv[e]; cs[count] = inS[e]; count++; }
                    if (in0 != in1)
                    {
                        float t = (maxZ - inP[e].Z) / (inP[ne].Z - inP[e].Z);
                        cp[count] = V.Lerp(inP[e], inP[ne], t);
                        cn[count] = V.Normalize(V.Lerp(inN[e], inN[ne], t));
                        cuv[count] = Vector2.Lerp(inUv[e], inUv[ne], t);
                        cs[count] = float.Lerp(inS[e], inS[ne], t);
                        count++;
                    }
                }
                if (count < 3) return;
                Span<V> sp = stackalloc V[4];
                Span<float> iw = stackalloc float[4];
                for (int k = 0; k < count; k++)
                {
                    float inv = distD / MathF.Max(nearPlane, distD - cp[k].Z);
                    iw[k] = inv;
                    sp[k] = new(fb.W * 0.5f + cp[k].X * unit * inv, fb.H * 0.5f - cp[k].Y * unit * inv, cp[k].Z);
                }
                for (int k = 1; k + 1 < count; k++)
                {
                    if (rs.Look == RenderLook.Classic || rs.Silhouette)
                        TriangleClassicUv(fb, sp[0], sp[k], sp[k + 1], iw[0], iw[k], iw[k + 1], ps.Key, part.Tint, part,
                            cs[0], cs[k], cs[k + 1], cuv[0], cuv[k], cuv[k + 1], false, true, bilinear, blendMode, ps.Mat.Opacity, yMin, yMax);
                    else
                        TriangleStyled(fb, sp[0], sp[k], sp[k + 1], cp[0], cp[k], cp[k + 1], iw[0], iw[k], iw[k + 1],
                            cn[0], cn[k], cn[k + 1], cuv[0], cuv[k], cuv[k + 1], ps.Key, ps.PartGroup, ps.TintRgb, part,
                            ps.Mat, rs, light, shadowMap, true, distD, bilinear, blendMode, overHairMode, false, yMin, yMax);
                }
                return;
            }
        }

        if (rs.Look == RenderLook.Classic || rs.Silhouette)
        {
            TriangleClassic(fb, ps.ScreenPos[ia], ps.ScreenPos[ib], ps.ScreenPos[ic],
                ps.InvW[ia], ps.InvW[ib], ps.InvW[ic],
                ps.Key, part.Tint, part,
                ps.ClassicShade[ia], ps.ClassicShade[ib], ps.ClassicShade[ic],
                ia, ib, ic, false, persp, bilinear, blendMode, ps.Mat.Opacity, yMin, yMax);
        }
        else
        {
            TriangleStyled(fb,
                ps.ScreenPos[ia], ps.ScreenPos[ib], ps.ScreenPos[ic],
                ps.CamPos[ia], ps.CamPos[ib], ps.CamPos[ic],
                ps.InvW[ia], ps.InvW[ib], ps.InvW[ic],
                ps.CamNorm[ia], ps.CamNorm[ib], ps.CamNorm[ic],
                uva, uvb, uvc,
                ps.Key, ps.PartGroup, ps.TintRgb, part, ps.Mat, rs, light, shadowMap,
                persp, distD, bilinear, blendMode, overHairMode, false, yMin, yMax);
        }
    }

    void TriangleStyled(
        FrameBuffers fb,
        V a, V b, V c,
        V ca, V cb, V cc,
        float iwa, float iwb, float iwc,
        V na, V nb, V nc,
        Vector2 uva, Vector2 uvb, Vector2 uvc,
        int key, int partGroup, V tintRgb, Surface? part,
        in AnimeShader.PreparedMaterial mat, RenderSettings rs, in AnimeShader.LightRig light, ShadowMap? shadowMap,
        bool persp, float distD, bool bilinear,
        bool blendMode, bool overHairMode, bool selected,
        int yMin, int yMax)
    {
        V u = b - a, v = c - a;
        float det = u.X * v.Y - u.Y * v.X;
        if (Math.Abs(det) < 1e-5f || (part != null && !part.TwoSided && det > 0)) return;

        int w = fb.W;
        int left = Math.Max(0, (int)MathF.Min(a.X, MathF.Min(b.X, c.X)));
        int right = Math.Min(w - 1, (int)MathF.Max(a.X, MathF.Max(b.X, c.X)));
        int top = Math.Max(yMin, (int)MathF.Min(a.Y, MathF.Min(b.Y, c.Y)));
        int bottom = Math.Min(yMax, (int)MathF.Max(a.Y, MathF.Max(b.Y, c.Y)));
        if (left > right || top > bottom) return;

        float inv = 1f / det;
        bool backFacing = det > 0;
        bool hasTex = part?.Pixels != null;
        bool isMask = part?.Alpha == "MASK";
        bool isPartBlend = part?.Alpha == "BLEND";
        bool isFishnet = (isMask || isPartBlend) && part != null
            && (part.Name.Contains("fishnet", StringComparison.OrdinalIgnoreCase) || part.Name.Contains("lace", StringComparison.OrdinalIgnoreCase));
        float maskCutF = isMask ? Math.Clamp(part!.Cutoff, 0.05f, 0.95f) : 0f;
        float maskLowF = MathF.Max(0.02f, maskCutF - 0.14f);
        float maskHighF = MathF.Min(0.99f, maskCutF + 0.14f);
        byte layerByte = (byte)mat.RenderLayer;
        byte outlineByte = (byte)(mat.Outline ? mat.SoftLines ? 2 : 1 : 0);
        byte skinByte = (byte)(mat.IsSkin ? 1 : 0);
        bool writeDepth = !blendMode && !overHairMode;
        bool hasEm = fb.Emissive != null;

        bool useShadow = shadowMap != null && mat.ReceiveShadow;
        V sa = default, sb = default, sc = default;
        if (useShadow)
        {
            sa = shadowMap!.ProjectCam(ca);
            sb = shadowMap.ProjectCam(cb);
            sc = shadowMap.ProjectCam(cc);
        }
        bool crispShadow = rs.Look == RenderLook.Anime;
        float shadowMinVis = 1f - rs.SelfShadow;

        float djdx = v.Y * inv;
        float dkdx = -u.Y * inv;

        for (int y = top; y <= bottom; y++)
        {
            float dy = y + 0.5f - a.Y;
            float dx0 = left + 0.5f - a.X;
            float j = (dx0 * v.Y - dy * v.X) * inv;
            float k = (dy * u.X - dx0 * u.Y) * inv;
            int row = y * w;

            for (int x = left; x <= right; x++, j += djdx, k += dkdx)
            {
                float i0 = 1f - j - k;
                if (i0 < -1e-5f || j < -1e-5f || k < -1e-5f) continue;

                float wi, wj, wk;
                if (persp)
                {
                    float pi = i0 * iwa, pj = j * iwb, pk = k * iwc;
                    float invSum = 1f / (pi + pj + pk);
                    wi = pi * invSum; wj = pj * invSum; wk = pk * invSum;
                }
                else { wi = i0; wj = j; wk = k; }

                float z = a.Z * wi + b.Z * wj + c.Z * wk;
                int addr = row + x;
                float curDepth = fb.Depth[addr];

                // Depth test (with brow/lash-over-hair support when overHairMode == true).
                bool isOverHair = false;
                if (overHairMode)
                {
                    if (z < curDepth - 0.0008f)
                    {
                        // Allow compositing gently over hair bangs ONLY when:
                        // 1) occluding pixel is hair (Layer == 1),
                        // 2) this brow/lash triangle is front-facing (not bleeding through back of head),
                        // 3) depth gap is within bangs-to-brow thickness (<= 0.095m).
                        if (fb.Layer[addr] == 1 && !backFacing && (curDepth - z) <= 0.095f)
                            isOverHair = true;
                        else
                            continue;
                    }
                }
                else if (blendMode)
                {
                    if (z < curDepth - 0.0002f) continue;
                }
                else
                {
                    // Early-Z reject BEFORE texture sampling & cel shading!
                    if (z < curDepth) continue;
                }

                V albedo = tintRgb;
                float alpha = mat.Opacity;
                Vector2 uv = hasTex || (rs.HairSheen > 0 && mat.RenderLayer == 1)
                    ? uva * wi + uvb * wj + uvc * wk : default;
                bool maskSoftFringe = false;
                if (hasTex)
                {
                    int tex = (bilinear || part!.LinearClamp)
                        ? ((isMask || isPartBlend) ? AnimeShader.SampleBilinearAlphaAware(part!, uv) : AnimeShader.SampleBilinear(part!, uv))
                        : AnimeShader.SampleNearest(part!, uv);
                    float texAf = (tex >>> 24) * (1f / 255f);
                    if (isMask)
                    {
                        if (texAf < maskLowF) continue;
                        if (texAf < maskHighF)
                        {
                            float cov = AnimeShader.SmoothStep(maskLowF, maskHighF, texAf);
                            if (cov <= 0.02f) continue;
                            alpha *= cov;
                            maskSoftFringe = cov < 0.78f;
                        }
                    }
                    else if (isPartBlend || blendMode || overHairMode)
                    {
                        if (isPartBlend)
                        {
                            // Preserve crisp high-contrast dark fishnet threads over skin under bilinear/SSAA.
                            float effectiveTexA = isFishnet ? AnimeShader.SmoothStep(0.10f, 0.72f, texAf) : texAf;
                            alpha *= effectiveTexA;
                        }
                        if (alpha <= 0.003f) continue;
                    }
                    albedo *= AnimeShader.UnpackRgb(tex);
                }

                V n = na * wi + nb * wj + nc * wk;
                if (backFacing) n = -n;
                n = n.LengthSquared() > 1e-12f ? V.Normalize(n) : V.UnitZ;

                if (isOverHair && n.Z < 0.05f) continue;

                V viewDir = persp
                    ? V.Normalize(new V(0, 0, distD) - (ca * wi + cb * wj + cc * wk))
                    : V.UnitZ;

                float shadowVis = 1f;
                if (useShadow)
                {
                    V sp = sa * wi + sb * wj + sc * wk;
                    float ndotlS = V.Dot(n, shadowMap!.CamDir);
                    float slopeScale = 1f - Math.Clamp(ndotlS, 0f, 1f);
                    float nOff = shadowMap.NormalOffset * (0.65f + 0.85f * slopeScale);
                    float sx = sp.X + V.Dot(n, shadowMap.CamRight) * nOff * shadowMap.ScaleXY;
                    float sy = sp.Y + V.Dot(n, shadowMap.CamUp) * nOff * shadowMap.ScaleXY;
                    float sz = sp.Z + MathF.Max(0f, ndotlS) * nOff + shadowMap.DepthBias;
                    float pcf = shadowMap.SamplePcf(sx, sy, sz, x, y, crispShadow);
                    shadowVis = float.Lerp(shadowMinVis, 1f, pcf);
                }

                int col = AnimeShader.ShadePixel(rs.Look, albedo, n, viewDir, uv, mat, light, rs, shadowVis, out V emOut);

                if (isOverHair)
                {
                    float effA = Math.Clamp(alpha * mat.OverHairAlpha, 0f, 1f);
                    col = BlendRgb(col, fb.Rgb[addr], effA);
                    fb.Rgb[addr] = col;
                    // Keep hair depth & outline intact so bangs outline isn't broken.
                    continue;
                }

                if (alpha < 0.996f)
                {
                    col = BlendRgb(col, fb.Rgb[addr], alpha);
                }

                fb.Rgb[addr] = selected ? ((col & 0xfefefe) >> 1) + 0x307267 : col;

                if (hasEm && (emOut.X > 0f || emOut.Y > 0f || emOut.Z > 0f))
                {
                    fb.Emissive![addr] = writeDepth ? emOut : fb.Emissive[addr] + emOut * alpha;
                }

                if (writeDepth && !maskSoftFringe)
                {
                    fb.Depth[addr] = z;
                    fb.Hit[addr] = key;
                    fb.Normals[addr] = n;
                    fb.Layer[addr] = layerByte;
                    fb.OutlineMask[addr] = outlineByte;
                    fb.SkinMask[addr] = skinByte;
                    fb.PartGroup[addr] = partGroup;
                }
                else if (overHairMode && alpha >= 0.99f)
                {
                    fb.Depth[addr] = z;
                    fb.Hit[addr] = key;
                    fb.Layer[addr] = layerByte;
                    fb.OutlineMask[addr] = outlineByte;
                    fb.SkinMask[addr] = skinByte;
                }
                else if (fb.Hit[addr] == 0)
                {
                    fb.Hit[addr] = key;
                    fb.OutlineMask[addr] = outlineByte;
                    fb.SkinMask[addr] = skinByte;
                }
            }
        }

        if (Wire)
        {
            Line(fb, a, b, 0x283145, true); Line(fb, b, c, 0x283145, true); Line(fb, c, a, 0x283145, true);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static int BlendRgb(int src, int dst, float alpha)
    {
        int a = Math.Clamp((int)(alpha * 255f + 0.5f), 0, 255);
        int ia = 255 - a;
        int r = (((src >> 16) & 255) * a + ((dst >> 16) & 255) * ia) / 255;
        int g = (((src >> 8) & 255) * a + ((dst >> 8) & 255) * ia) / 255;
        int b = ((src & 255) * a + (dst & 255) * ia) / 255;
        return (r << 16) | (g << 8) | b;
    }

    static V ClassicKey(RenderSettings rs, in AnimeShader.LightRig light)
    {
        if (rs.Light != LightPreset.Studio) return light.KeyDir;
        // Preserve the original Classic studio direction and intensity at zero rotation.
        V studio = new(-.42f, .66f, .62f);
        return V.TransformNormal(studio, M.CreateRotationY(rs.LightAzimuth * (MathF.PI / 180f)));
    }

    static float ClassicLight(V n, V key) => Math.Clamp(.80f + .29f * V.Dot(n, key), .55f, 1.06f);
    static int Tint(int c, int t) => (((c >> 16 & 255) * (t >> 16 & 255) / 255) << 16) + (((c >> 8 & 255) * (t >> 8 & 255) / 255) << 8) + (c & 255) * (t & 255) / 255;
    static int Shade(int c, float l) => Math.Min(255, (int)((c >> 16 & 255) * l)) * 65536 + Math.Min(255, (int)((c >> 8 & 255) * l)) * 256 + Math.Min(255, (int)((c & 255) * l));

    void TriangleClassic(
        FrameBuffers fb, V a, V b, V c, float iwa, float iwb, float iwc,
        int key, int color, Surface? part, float l0, float l1, float l2,
        int ia, int ib, int ic, bool selected, bool persp, bool bilinear, bool blendMode, float styleOpacity,
        int yMin, int yMax)
    {
        bool hasUv = part?.Pixels != null && part.Uv.Length > 0;
        Vector2 uva = hasUv ? part!.Uv[ia] : default, uvb = hasUv ? part!.Uv[ib] : default, uvc = hasUv ? part!.Uv[ic] : default;
        TriangleClassicUv(fb, a, b, c, iwa, iwb, iwc, key, color, part, l0, l1, l2, uva, uvb, uvc, selected, persp, bilinear, blendMode, styleOpacity, yMin, yMax);
    }

    void TriangleClassicUv(
        FrameBuffers fb, V a, V b, V c, float iwa, float iwb, float iwc,
        int key, int color, Surface? part, float l0, float l1, float l2,
        Vector2 uva, Vector2 uvb, Vector2 uvc, bool selected, bool persp, bool bilinear, bool blendMode, float styleOpacity,
        int yMin, int yMax)
    {
        V u = b - a, v = c - a;
        float det = u.X * v.Y - u.Y * v.X;
        if (Math.Abs(det) < .00001f || (part != null && !part.TwoSided && det > 0)) return;
        int w = fb.W;
        int left = Math.Max(0, (int)MathF.Min(a.X, MathF.Min(b.X, c.X))), right = Math.Min(w - 1, (int)MathF.Max(a.X, MathF.Max(b.X, c.X)));
        int top = Math.Max(yMin, (int)MathF.Min(a.Y, MathF.Min(b.Y, c.Y))), bottom = Math.Min(yMax, (int)MathF.Max(a.Y, MathF.Max(b.Y, c.Y)));
        float inv = 1 / det;
        bool hasTex = part?.Pixels != null;
        bool isMask = part?.Alpha == "MASK";
        bool isPartBlend = part?.Alpha == "BLEND";
        int maskCut = isMask ? (int)(255 * part!.Cutoff) : 0;

        if (left <= right && top <= bottom)
        {
            float djdx = v.Y * inv;
            float dkdx = -u.Y * inv;

            for (int y = top; y <= bottom; y++)
            {
                float dy = y + .5f - a.Y;
                float dx0 = left + .5f - a.X;
                float j = (dx0 * v.Y - dy * v.X) * inv;
                float k = (dy * u.X - dx0 * u.Y) * inv;
                int row = y * w;
                for (int x = left; x <= right; x++, j += djdx, k += dkdx)
                {
                    float i = 1f - j - k;
                    if (i < -.00001f || j < -.00001f || k < -.00001f) continue;

                    float wi, wj, wk;
                    if (persp)
                    {
                        float pi = i * iwa, pj = j * iwb, pk = k * iwc;
                        float invSum = 1f / (pi + pj + pk);
                        wi = pi * invSum; wj = pj * invSum; wk = pk * invSum;
                    }
                    else { wi = i; wj = j; wk = k; }

                    float z = a.Z * wi + b.Z * wj + c.Z * wk;
                    int address = row + x;
                    if (z < fb.Depth[address]) continue;

                    int col = color;
                    float op = styleOpacity;
                    if (hasTex)
                    {
                        var uv = uva * wi + uvb * wj + uvc * wk;
                        int tex = (bilinear || part!.LinearClamp)
                            ? AnimeShader.SampleBilinear(part!, uv)
                            : AnimeShader.SampleNearest(part!, uv);
                        if (isMask && (tex >>> 24) < maskCut) continue;
                        if (isPartBlend)
                        {
                            int texA = tex >>> 24;
                            if (texA == 0) continue;
                            op *= texA * (1f / 255f);
                        }
                        col = Tint(tex, color);
                    }
                    col = Shade(col, wi * l0 + wj * l1 + wk * l2);
                    if (op < 0.996f)
                    {
                        if (op <= 0.003f) continue;
                        col = BlendRgb(col, fb.Rgb[address], op);
                    }
                    fb.Rgb[address] = selected ? ((col & 0xfefefe) >> 1) + 0x307267 : col;
                    if (!blendMode)
                    {
                        fb.Depth[address] = z; fb.Hit[address] = key;
                    }
                    else if (fb.Hit[address] == 0)
                    {
                        fb.Hit[address] = key;
                    }
                }
            }
        }
        if (Wire)
        {
            Line(fb, a, b, 0x283145, true); Line(fb, b, c, 0x283145, true); Line(fb, c, a, 0x283145, true);
        }
    }

    static void Line(FrameBuffers fb, V a, V b, int color, bool test)
    {
        int w = fb.W, h = fb.H;
        int steps = (int)Math.Min(12000, Math.Max(Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y))) + 1;
        for (int i = 0; i <= steps; i++)
        {
            var p = V.Lerp(a, b, (float)i / steps);
            int x = (int)p.X, y = (int)p.Y;
            if (x < 0 || x >= w || y < 0 || y >= h) continue;
            int j = y * w + x;
            if (!test || p.Z >= fb.Depth[j] - .003f) fb.Rgb[j] = color;
        }
    }
}

// Reads the character textures and writes pictures as PNG files, with no window system.
public static class Png
{
    static readonly byte[] Signature = [137, 80, 78, 71, 13, 10, 26, 10];
    static readonly uint[] Crc = Enumerable.Range(0, 256).Select(n =>
    {
        uint c = (uint)n;
        for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xedb88320 ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();
    // Fully clear pixels still have a colour, often white. Nobody sees it here, but game engines
    // blend each pixel with its neighbours, which puts a pale fringe round lashes and nets. This
    // returns a copy where clear pixels take the colour of the visible ones beside them.
    public static int[] Bleed(int[] argb, int w, int h)
    {
        const int Reach = 16;
        long r = 0, g = 0, b = 0, seen = 0;
        foreach (int p in argb) if (p >>> 24 != 0) { r += p >> 16 & 255; g += p >> 8 & 255; b += p & 255; seen++; }
        if (seen == 0 || seen == argb.Length) return argb;
        var result = (int[])argb.Clone();
        var known = new bool[argb.Length];
        var edge = new List<int>();
        for (int i = 0; i < argb.Length; i++) if (argb[i] >>> 24 != 0) { known[i] = true; edge.Add(i); }
        for (int ring = 0; ring < Reach && edge.Count > 0; ring++)
        {
            var next = new Dictionary<int, (int R, int G, int B, int Count)>();
            foreach (int i in edge)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int x = i % w + dx, y = i / w + dy, at = y * w + x;
                        if (x < 0 || y < 0 || x >= w || y >= h || known[at]) continue;
                        var sum = next.GetValueOrDefault(at);
                        next[at] = (sum.R + (result[i] >> 16 & 255), sum.G + (result[i] >> 8 & 255), sum.B + (result[i] & 255), sum.Count + 1);
                    }
            edge = [.. next.Keys];
            foreach (var (at, c) in next) { result[at] = c.R / c.Count << 16 | c.G / c.Count << 8 | c.B / c.Count; known[at] = true; }
        }
        // Further away, the average colour: only a very small, distant copy of the picture reaches it.
        int rest = (int)(r / seen) << 16 | (int)(g / seen) << 8 | (int)(b / seen);
        for (int i = 0; i < argb.Length; i++) if (!known[i]) result[i] = rest;
        return result;
    }
    static uint Big(ReadOnlySpan<byte> b) => (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);
    // Pixels come back as one number each: opacity, red, green, blue from the top byte down.
    // Handles what the built-in characters use: 8 bits a channel, with or without opacity.
    public static (int[] pixels, int w, int h) Read(ReadOnlySpan<byte> file)
    {
        if (file.Length < 33 || !file[..8].SequenceEqual(Signature)) throw new InvalidDataException("Not a PNG picture.");
        int w = (int)Big(file[16..]), h = (int)Big(file[20..]);
        int kind = file[25];
        if (file[24] != 8 || kind is not (2 or 6) || file[28] != 0 || w < 1 || h < 1 || (long)w * h > 1 << 26)
            throw new InvalidDataException("Unsupported PNG picture. Use 8 bits per channel without interlacing.");
        using var packed = new MemoryStream();
        for (int at = 8; at + 12 <= file.Length;)
        {
            uint length = Big(file[at..]);
            if (length > (uint)(file.Length - at - 12)) throw new InvalidDataException("Damaged PNG picture.");
            if (file.Slice(at + 4, 4).SequenceEqual("IDAT"u8)) packed.Write(file.Slice(at + 8, (int)length));
            at += 12 + (int)length;
        }
        packed.Position = 0;
        int step = kind == 6 ? 4 : 3, row = w * step;
        var raw = new byte[(row + 1) * h];
        using (var z = new ZLibStream(packed, CompressionMode.Decompress)) z.ReadExactly(raw);
        var pixels = new int[w * h];
        var line = new byte[row]; var above = new byte[row];
        for (int y = 0; y < h; y++)
        {
            int start = y * (row + 1), filter = raw[start];
            for (int i = 0; i < row; i++)
            {
                int left = i >= step ? line[i - step] : 0, up = above[i], corner = i >= step ? above[i - step] : 0;
                int guess = filter switch
                {
                    0 => 0,
                    1 => left,
                    2 => up,
                    3 => (left + up) / 2,
                    4 => Paeth(left, up, corner),
                    _ => throw new InvalidDataException("Damaged PNG picture.")
                };
                line[i] = (byte)(raw[start + 1 + i] + guess);
            }
            for (int x = 0; x < w; x++)
            {
                int i = x * step;
                pixels[y * w + x] = (step == 4 ? line[i + 3] : 255) << 24 | line[i] << 16 | line[i + 1] << 8 | line[i + 2];
            }
            (line, above) = (above, line);
        }
        return (pixels, w, h);
    }
    static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }
    // Each pixel is red, green, blue from the third byte down. With opacity, the top byte is
    // kept as each pixel's opacity; without it the picture is solid.
    public static byte[] Write(int[] rgb, int w, int h, bool opacity = false)
    {
        int step = opacity ? 4 : 3;
        if (rgb.Length != w * h) throw new ArgumentException("Picture size does not match its pixels.");
        using var file = new MemoryStream();
        file.Write(Signature);
        void Chunk(string name, byte[] data)
        {
            var body = new byte[data.Length + 4];
            System.Text.Encoding.ASCII.GetBytes(name, body);
            data.CopyTo(body, 4);
            uint c = 0xffffffff;
            foreach (byte b in body) c = Crc[(c ^ b) & 255] ^ (c >> 8);
            c ^= 0xffffffff;
            void Number(uint v) => file.Write([(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v]);
            Number((uint)data.Length); file.Write(body); Number(c);
        }
        Chunk("IHDR", [(byte)(w >> 24), (byte)(w >> 16), (byte)(w >> 8), (byte)w, (byte)(h >> 24), (byte)(h >> 16), (byte)(h >> 8), (byte)h, 8, (byte)(opacity ? 6 : 2), 0, 0, 0]);
        using var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, CompressionLevel.Optimal, true))
        {
            var line = new byte[w * step + 1];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int c = rgb[y * w + x];
                    line[x * step + 1] = (byte)(c >> 16); line[x * step + 2] = (byte)(c >> 8); line[x * step + 3] = (byte)c;
                    if (opacity) line[x * step + 4] = (byte)(c >> 24);
                }
                z.Write(line);
            }
        }
        Chunk("IDAT", packed.ToArray());
        Chunk("IEND", []);
        return file.ToArray();
    }
}
