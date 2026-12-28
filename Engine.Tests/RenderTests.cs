namespace Studio.Tests;

// Unit tests covering the Anime/Soft/Classic renderer, perspective projection,
// bilinear sampling, brow-over-hair compositing, sheer BLEND sorting, outlines,
// floor shadow/reflection, 2x SSAA, bloom, and BatchRender CLI commands.
[Trait("Category", "Slow")]
public class RenderTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "arig-render-" + Guid.NewGuid().ToString("N"));
    public RenderTests() => Directory.CreateDirectory(folder);
    public void Dispose() => Directory.Delete(folder, true);

    static Surface MakeQuad(string name, float x0, float y0, float x1, float y1, float z, int color, MaterialStyle? style = null, string alpha = "OPAQUE", bool twoSided = false)
    {
        var s = new Surface
        {
            Name = name,
            Color = color,
            Tint = color,
            Alpha = alpha,
            TwoSided = twoSided,
            Style = style,
            Vertices = [new(x0, y0, z), new(x1, y0, z), new(x1, y1, z), new(x0, y1, z)],
            Normals = [V.UnitZ, V.UnitZ, V.UnitZ, V.UnitZ],
            World = [new(x0, y0, z), new(x1, y0, z), new(x1, y1, z), new(x0, y1, z)],
            Directions = [V.UnitZ, V.UnitZ, V.UnitZ, V.UnitZ],
            Uv = [new(0, 1), new(1, 1), new(1, 0), new(0, 0)],
            Indices = [0, 1, 2, 0, 2, 3],
            Bones = new ushort[16],
            Weights = [1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0]
        };
        return s;
    }

    static Surface MakeSphere(string name, V center, float radius, int color, MaterialStyle? style = null, int rings = 16, int segs = 24)
    {
        var verts = new List<V>();
        var norms = new List<V>();
        var uvs = new List<Vector2>();
        var idx = new List<int>();
        for (int r = 0; r <= rings; r++)
        {
            float v = (float)r / rings;
            float phi = v * MathF.PI;
            float y = MathF.Cos(phi);
            float sr = MathF.Sin(phi);
            for (int s = 0; s <= segs; s++)
            {
                float u = (float)s / segs;
                float theta = u * MathF.Tau;
                V n = new(sr * MathF.Sin(theta), y, sr * MathF.Cos(theta));
                verts.Add(center + n * radius);
                norms.Add(n);
                uvs.Add(new(u, v));
            }
        }
        int stride = segs + 1;
        for (int r = 0; r < rings; r++)
            for (int s = 0; s < segs; s++)
            {
                int a = r * stride + s, b = a + 1, c = a + stride, d = c + 1;
                idx.AddRange([a, c, b, b, c, d]);
            }
        return new Surface
        {
            Name = name,
            Color = color,
            Tint = color,
            Style = style,
            Vertices = verts.ToArray(),
            Normals = norms.ToArray(),
            World = verts.ToArray(),
            Directions = norms.ToArray(),
            Uv = uvs.ToArray(),
            Indices = idx.ToArray()
        };
    }

    static (int r, int g, int b) Unpack(int c) => ((c >> 16) & 255, (c >> 8) & 255, c & 255);

    [Fact]
    public void LooksDifferClearlyOnMiraAndSkinShadowsStayWarm()
    {
        var rig = new Rig("Mira");
        var scene = new Scene { Model = "Mira" };
        Posing.Rest(scene, rig, true);
        rig.Update(scene);

        int[] DrawLook(RenderLook look)
        {
            scene.Render = new RenderSettings { Look = look, Outlines = true };
            return Sheet.Picture(scene, rig, "threequarter", 240, 320);
        }

        var classic = DrawLook(RenderLook.Classic);
        var anime = DrawLook(RenderLook.Anime);
        var soft = DrawLook(RenderLook.Soft);

        Assert.True(classic.Zip(anime).Count(p => p.First != p.Second) > 3000, "Anime look must visibly differ from Classic");
        Assert.True(classic.Zip(soft).Count(p => p.First != p.Second) > 3000, "Soft look must visibly differ from Classic");
        Assert.True(anime.Zip(soft).Count(p => p.First != p.Second) > 2000, "Anime look must visibly differ from Soft");

        // Verify Anime warm skin shadow tint on a skin sphere (right side in shadow has warm R > B).
        var skinRig = new Rig("Empty");
        skinRig.Parts.Add(MakeSphere("skin_face", new(0, 0.9f, 0), 0.35f, 0xFFE2D4));
        var skinScene = new Scene { Model = "Empty", Render = new RenderSettings { Look = RenderLook.Anime, Light = LightPreset.Dramatic, Outlines = false } };
        var painter = new Painter { Spin = 0, Tilt = 0, Grid = false, Center = new(0, 0.9f, 0), Zoom = 1.6f };
        painter.Draw(skinScene, skinRig, 160, 160);
        // Sample shadow side (lower-right of sphere facing away from upper-left key light).
        var (sr, sg, sb) = Unpack(painter.Rgb[100 * 160 + 108]);
        Assert.True(sr > sb + 12, $"Expected warm rose skin shadow (R > B), got RGB({sr},{sg},{sb})");
    }

    [Fact]
    public void PerspectiveCameraMatchesOrthoAtCenterPlaneAndForeshortensDepth()
    {
        var rig = new Rig("Empty");
        var scene = new Scene { Model = "Empty" };

        var pOrtho = new Painter { Spin = 0, Tilt = 0, Grid = false, Center = new(0, 1f, 0), Zoom = 1f };
        scene.Render = new RenderSettings { Camera = CameraMode.Orthographic };
        pOrtho.Draw(scene, rig, 300, 400);

        var pPersp = new Painter { Spin = 0, Tilt = 0, Grid = false, Center = new(0, 1f, 0), Zoom = 1f };
        scene.Render = new RenderSettings { Camera = CameraMode.Perspective, Fov = 36f };
        pPersp.Draw(scene, rig, 300, 400);

        // Center plane z = 0 must match Ortho pixel scale identically.
        V onPlane = new(0.25f, 1.30f, 0f);
        V qO = pOrtho.Project(onPlane);
        V qP = pPersp.Project(onPlane);
        Assert.Equal(qO.X, qP.X, 2);
        Assert.Equal(qO.Y, qP.Y, 2);

        // Near point (z > 0) projects farther from center than far point (z < 0) in perspective.
        V nearPt = pPersp.Project(new(0.25f, 1f, 0.4f));
        V farPt = pPersp.Project(new(0.25f, 1f, -0.4f));
        Assert.True(nearPt.X > qP.X + 4f, $"Near point should expand in perspective: near={nearPt.X}, mid={qP.X}");
        Assert.True(farPt.X < qP.X - 4f, $"Far point should shrink in perspective: far={farPt.X}, mid={qP.X}");
    }

    [Fact]
    public void BilinearSamplingSmoothsTexelsComparedToNearestNeighbor()
    {
        var quad = MakeQuad("cloth", -0.4f, 0.5f, 0.4f, 1.3f, 0f, 0xffffff,
            new MaterialStyle { ReceiveShadow = false, Outline = false, Rim = 0 });
        quad.W = 2; quad.H = 2;
        quad.Pixels = [unchecked((int)0xff000000), unchecked((int)0xffffffff), unchecked((int)0xffffffff), unchecked((int)0xff000000)];
        var rig = new Rig("Empty");
        rig.Parts.Add(quad);

        var scene = new Scene { Model = "Empty" };
        var painter = new Painter { Spin = 0, Tilt = 0, Grid = false, Center = new(0, 0.9f, 0), Zoom = 1.5f };

        scene.Render = new RenderSettings { Look = RenderLook.Anime, Bilinear = false, Outlines = false };
        painter.Draw(scene, rig, 120, 120);
        var nearestDistinct = painter.Rgb.Where((_, i) => painter.Covered(i % 120, i / 120)).Distinct().Count();

        scene.Render = new RenderSettings { Look = RenderLook.Anime, Bilinear = true, Outlines = false };
        painter.Draw(scene, rig, 120, 120);
        var bilinearDistinct = painter.Rgb.Where((_, i) => painter.Covered(i % 120, i / 120)).Distinct().Count();

        Assert.True(bilinearDistinct > nearestDistinct + 10,
            $"Bilinear sampling should produce smooth intermediate tones (nearest={nearestDistinct}, bilinear={bilinearDistinct})");
    }

    [Fact]
    public void BrowLayerCompositesOverFrontHairBangsButNotThroughBackOfHead()
    {
        var rig = new Rig("Empty");
        // Pink hair bangs in front (z = 0.03), dark brow behind it (z = 0.00).
        var hair = MakeQuad("hair_bangs", -0.35f, 0.65f, 0.35f, 1.15f, 0.03f, 0xF5C0CE,
            new MaterialStyle { RenderLayer = 1, ReceiveShadow = false, Outline = false, Rim = 0, HairRing = 0 }, twoSided: true);
        var brow = MakeQuad("face_brow", -0.15f, 0.85f, 0.15f, 0.95f, 0.00f, 0x181020,
            new MaterialStyle { RenderLayer = 2, OverHairAlpha = 0.65f, ReceiveShadow = false, Outline = false, Rim = 0 });
        rig.Parts.Add(hair);
        rig.Parts.Add(brow);

        var scene = new Scene { Model = "Empty", Render = new RenderSettings { Look = RenderLook.Anime, Outlines = false } };
        var painter = new Painter { Spin = 0, Tilt = 0, Grid = false, Center = new(0, 0.9f, 0), Zoom = 2f };
        painter.Draw(scene, rig, 120, 120);

        // Center pixel sits on brow occluded by hair -> should be noticeably darker than hair-only pixel above it.
        int hairOnly = painter.Rgb[32 * 120 + 60];
        int browThroughHair = painter.Rgb[60 * 120 + 60];
        var (hr, _, _) = Unpack(hairOnly);
        var (br, _, _) = Unpack(browThroughHair);
        Assert.True(hr - br > 55, $"Brow should show through front bangs (hairR={hr}, browOverHairR={br})");

        // From the back view (Spin = PI), brow must NOT bleed through the back of the hair!
        painter.Spin = MathF.PI;
        painter.Draw(scene, rig, 120, 120);
        int backHairOnly = painter.Rgb[32 * 120 + 60];
        int backCenter = painter.Rgb[60 * 120 + 60];
        Assert.Equal(backHairOnly, backCenter);
    }

    [Fact]
    public void SheerBlendSurfaceRevealsSkinUnderneathWithoutCorruptingDepth()
    {
        var rig = new Rig("Empty");
        var skin = MakeQuad("skin_body", -0.35f, 0.55f, 0.35f, 1.25f, 0.00f, 0xFFE2D0,
            new MaterialStyle { ReceiveShadow = false, Outline = false, Rim = 0 });
        var stocking = MakeQuad("sheer_stocking", -0.20f, 0.70f, 0.20f, 1.10f, 0.04f, 0x201830,
            new MaterialStyle { Opacity = 0.50f, ReceiveShadow = false, Outline = false, Rim = 0 }, alpha: "BLEND");
        rig.Parts.Add(skin);
        rig.Parts.Add(stocking);

        var scene = new Scene { Model = "Empty", Render = new RenderSettings { Look = RenderLook.Anime, Outlines = false } };
        var painter = new Painter { Spin = 0, Tilt = 0, Grid = false, Center = new(0, 0.9f, 0), Zoom = 2f };
        painter.Draw(scene, rig, 120, 120);

        var (skinR, _, _) = Unpack(painter.Rgb[25 * 120 + 60]);
        var (blendR, _, _) = Unpack(painter.Rgb[60 * 120 + 60]);
        Assert.True(blendR > 60 && blendR < skinR - 40,
            $"Sheer stocking should blend skin underneath (skinR={skinR}, blendR={blendR})");
    }

    [Fact]
    public void OutlinesRespectOutlineFlagAndSkipNoOutlineMaterials()
    {
        var rig = new Rig("Empty");
        var outlined = MakeQuad("jacket", -0.30f, 0.60f, 0.30f, 1.20f, 0f, 0xF0F0F0,
            new MaterialStyle { ReceiveShadow = false, Outline = true, Rim = 0 });
        rig.Parts.Add(outlined);

        var scene = new Scene { Model = "Empty", Render = new RenderSettings { Look = RenderLook.Anime, Outlines = true, OutlineWidth = 1.5f, OutlineColor = 0x100818 } };
        var painter = new Painter { Spin = 0, Tilt = 0, Grid = false, Center = new(0, 0.9f, 0), Zoom = 2f };
        painter.Draw(scene, rig, 120, 120);

        int darkInkCount = 0;
        for (int i = 0; i < painter.Rgb.Length; i++)
        {
            if (!painter.Covered(i % 120, i / 120)) continue;
            var (r, g, b) = Unpack(painter.Rgb[i]);
            if (r < 90 && g < 90 && b < 90) darkInkCount++;
        }
        Assert.True(darkInkCount > 40, $"Expected dark silhouette outline pixels, got {darkInkCount}");

        // Now mark Outline = false on the material -> zero dark outline pixels.
        outlined.Style!.Outline = false;
        painter.Draw(scene, rig, 120, 120);
        int noOutlineDark = 0;
        for (int i = 0; i < painter.Rgb.Length; i++)
        {
            if (!painter.Covered(i % 120, i / 120)) continue;
            var (r, g, b) = Unpack(painter.Rgb[i]);
            if (r < 90 && g < 90 && b < 90) noOutlineDark++;
        }
        Assert.Equal(0, noOutlineDark);
    }

    [Fact]
    public void HairRingSpecularAndRimAddExpectedAnimeHighlights()
    {
        var rig = new Rig("Empty");
        var sphere = MakeSphere("hair", new(0, 0.9f, 0), 0.35f, 0x354060,
            new MaterialStyle { Roughness = 0.20f, Specular = 0f, Rim = 0f, HairRing = 0f, Outline = false });
        rig.Parts.Add(sphere);

        var scene = new Scene { Model = "Empty", Render = new RenderSettings { Look = RenderLook.Anime, Light = LightPreset.Dramatic, Outlines = false } };
        var painter = new Painter { Spin = 0, Tilt = 0, Grid = false, Center = new(0, 0.9f, 0), Zoom = 1.6f };

        long CoveredBrightness()
        {
            painter.Draw(scene, rig, 140, 140);
            long sum = 0;
            for (int i = 0; i < painter.Rgb.Length; i++)
            {
                if (!painter.Covered(i % 140, i / 140)) continue;
                var (r, g, b) = Unpack(painter.Rgb[i]);
                sum += r + g + b;
            }
            return sum;
        }

        long baseSum = CoveredBrightness();
        sphere.Style!.HairRing = 0.85f;
        long hairRingSum = CoveredBrightness();
        Assert.True(hairRingSum > baseSum + 15000, $"HairRing should brighten crown highlight (base={baseSum}, ring={hairRingSum})");

        sphere.Style.HairRing = 0f;
        sphere.Style.Specular = 0.95f;
        long specSum = CoveredBrightness();
        Assert.True(specSum > baseSum + 10000, $"Glossy specular should brighten lit highlight (base={baseSum}, spec={specSum})");

        sphere.Style.Specular = 0f;
        sphere.Style.Rim = 0.90f;
        long rimSum = CoveredBrightness();
        Assert.True(rimSum > baseSum + 15000, $"Fresnel rim should brighten silhouette edges (base={baseSum}, rim={rimSum})");
    }

    [Fact]
    public void SsaaAntiAliasesEdgesAndBloomGlowsEmissiveHalo()
    {
        var rig = new Rig("Empty");
        // Small bright cyan emissive halo centered in a dark studio background.
        var halo = MakeQuad("astral_halo", -0.10f, 0.85f, 0.10f, 1.05f, 0f, 0x40E8FF,
            new MaterialStyle { Emissive = 1.5f, ReceiveShadow = false, Outline = false, Rim = 0 });
        rig.Parts.Add(halo);

        var scene = new Scene
        {
            Model = "Empty",
            Render = new RenderSettings
            {
                Look = RenderLook.Soft,
                Outlines = false,
                Bloom = 0f,
                Ssaa = false,
                BackgroundTop = 0x101218,
                BackgroundBottom = 0x101218
            }
        };
        var painter = new Painter { Spin = 0, Tilt = 0, Grid = false, Center = new(0, 0.95f, 0), Zoom = 1.8f };
        painter.Draw(scene, rig, 160, 160);
        int bgBefore = painter.Rgb[62 * 160 + 80]; // Just above halo in background

        scene.Render.Bloom = 0.7f;
        scene.Render.Ssaa = true;
        painter.Draw(scene, rig, 160, 160);
        Assert.Equal(160, painter.WidthPx);
        Assert.Equal(160, painter.HeightPx);
        Assert.True(painter.Covered(80, 80));

        int bgAfter = painter.Rgb[62 * 160 + 80];
        var (_, g0, b0) = Unpack(bgBefore);
        var (_, g1, b1) = Unpack(bgAfter);
        Assert.True(b1 > b0 + 12 && g1 > g0 + 8, $"Bloom should spill cyan glow into background (before=({g0},{b0}), after=({g1},{b1}))");
    }

    [Fact]
    public void FloorShadowAndFloorReflectionAppearBeneathFeet()
    {
        var rig = new Rig("Mira");
        var scene = new Scene
        {
            Model = "Mira",
            Render = new RenderSettings
            {
                Look = RenderLook.Anime,
                Camera = CameraMode.Perspective,
                BackgroundTop = 0x202430,
                BackgroundBottom = 0x202430,
                FloorShadow = false,
                FloorReflection = false
            }
        };
        Posing.Rest(scene, rig, true);
        rig.Update(scene);

        var noFloor = Session.RenderSpecialView(scene, rig, "feet", 240, 320);

        scene.Render.FloorShadow = true;
        var withShadow = Session.RenderSpecialView(scene, rig, "feet", 240, 320);
        int shadowDiff = noFloor.Zip(withShadow).Count(p => p.First != p.Second);
        Assert.True(shadowDiff > 250, $"FloorShadow should darken ground plane around feet (diff={shadowDiff})");

        scene.Render.FloorReflection = true;
        var withReflect = Session.RenderSpecialView(scene, rig, "feet", 240, 320);
        int reflectDiff = withShadow.Zip(withReflect).Count(p => p.First != p.Second);
        Assert.True(reflectDiff > 250, $"FloorReflection should draw mirrored shoes/legs on floor (diff={reflectDiff})");
    }

    [Fact]
    public void BatchRenderCommandsConfigureSceneAndRenderCustomViews()
    {
        var session = new Session { Folder = folder };
        session.Run("new Mira");
        session.Run("look anime");
        session.Run("camera perspective 32");
        session.Run("light dramatic");
        session.Run("outline on 1.2 #14101A");
        session.Run("floor reflect");
        session.Run("ssaa on");
        session.Run("bloom 0.25");
        session.Run("bg #181a24 #0c0d12");

        var rs = session.Scene.Render!;
        Assert.Equal(RenderLook.Anime, rs.Look);
        Assert.Equal(CameraMode.Perspective, rs.Camera);
        Assert.Equal(32f, rs.Fov);
        Assert.Equal(LightPreset.Dramatic, rs.Light);
        Assert.True(rs.Outlines);
        Assert.Equal(1.2f, rs.OutlineWidth);
        Assert.Equal(0x14101A, rs.OutlineColor);
        Assert.True(rs.FloorShadow);
        Assert.True(rs.FloorReflection);
        Assert.True(rs.Ssaa);
        Assert.Equal(0.25f, rs.Bloom);
        Assert.Equal(0x181a24, rs.BackgroundTop);
        Assert.Equal(0x0c0d12, rs.BackgroundBottom);

        // Undo reverts the last render setting cleanly.
        session.Run("undo");
        Assert.Null(session.Scene.Render!.BackgroundTop);

        // Render special views and custom resolutions.
        session.Run("ssaa off");
        session.Run("render bust out/bust.png 200 240");
        session.Run("render back34 out/back34.png 200 260");
        session.Run("render feet out/feet.png 200 240");
        session.Run("render front out/front.png 180 240");

        var bust = Png.Read(File.ReadAllBytes(Path.Combine(folder, "out", "bust.png")));
        var back34 = Png.Read(File.ReadAllBytes(Path.Combine(folder, "out", "back34.png")));
        var feet = Png.Read(File.ReadAllBytes(Path.Combine(folder, "out", "feet.png")));
        var front = Png.Read(File.ReadAllBytes(Path.Combine(folder, "out", "front.png")));
        Assert.Equal((200, 240), (bust.w, bust.h));
        Assert.Equal((200, 260), (back34.w, back34.h));
        Assert.Equal((200, 240), (feet.w, feet.h));
        Assert.Equal((180, 240), (front.w, front.h));

        // Validation errors are clear.
        Assert.Throws<InvalidOperationException>(() => session.Run("look photoreal"));
        Assert.Throws<InvalidOperationException>(() => session.Run("camera perspective 5"));
        Assert.Throws<InvalidOperationException>(() => session.Run("bloom 2.5"));
        Assert.Throws<InvalidOperationException>(() => session.Run("floor lava"));
        Assert.Throws<InvalidOperationException>(() => session.Run("bg notacolor"));
    }

    [Fact]
    public void NonEmissiveWhiteSilkNeverBlowsOutOrBloomsAndSkinUsesWarmInk()
    {
        var rig = new Rig("Empty");
        // White silk glove sphere (non-emissive, bright ivory #F6F2EE) next to dark background.
        var glove = MakeSphere("opera_gloves", new(0, 0.9f, 0), 0.25f, 0xF6F2EE,
            new MaterialStyle { Roughness = 0.65f, Specular = 0.10f, Rim = 0.25f, Emissive = 0f, Outline = false });
        rig.Parts.Add(glove);

        var scene = new Scene
        {
            Model = "Empty",
            Render = new RenderSettings
            {
                Look = RenderLook.Soft,
                Light = LightPreset.Soft,
                Outlines = false,
                Bloom = 0.35f,
                BackgroundTop = 0x181A22,
                BackgroundBottom = 0x181A22
            }
        };
        var painter = new Painter { Spin = 0, Tilt = 0, Grid = false, Center = new(0, 0.9f, 0), Zoom = 1.6f };
        painter.Draw(scene, rig, 140, 140);

        int clippedWhite = 0;
        int minLit = 255, maxLit = 0;
        for (int i = 0; i < painter.Rgb.Length; i++)
        {
            if (!painter.Covered(i % 140, i / 140)) continue;
            var (r, g, b) = Unpack(painter.Rgb[i]);
            if (r == 255 && g == 255 && b == 255) clippedWhite++;
            if (r < minLit) minLit = r;
            if (r > maxLit) maxLit = r;
        }
        Assert.Equal(0, clippedWhite);
        Assert.True(maxLit - minLit > 22, $"White silk should retain visible shading range (min={minLit}, max={maxLit})");

        // Adjacent dark background pixel should NOT receive radioactive bloom from non-emissive white gloves.
        Assert.Equal(0x181A22, painter.Rgb[20 * 140 + 70]);

        // Skin silhouette outline in Anime mode uses warm dark-brown ink (R > B).
        var skinRig = new Rig("Empty");
        skinRig.Parts.Add(MakeQuad("skin_body", -0.25f, 0.65f, 0.25f, 1.15f, 0f, 0xFCE0D4,
            new MaterialStyle { ReceiveShadow = false, Outline = true, Rim = 0 }));
        var skinScene = new Scene
        {
            Model = "Empty",
            Render = new RenderSettings { Look = RenderLook.Anime, Outlines = true, OutlineWidth = 1.5f, OutlineColor = 0x14101C }
        };
        painter.Draw(skinScene, skinRig, 120, 120);
        int warmOutlineCount = 0;
        for (int i = 0; i < painter.Rgb.Length; i++)
        {
            if (!painter.Covered(i % 120, i / 120)) continue;
            var (r, g, b) = Unpack(painter.Rgb[i]);
            if (r < 140 && r > b + 8) warmOutlineCount++;
        }
        Assert.True(warmOutlineCount > 30, $"Expected warm dark-brown skin ink pixels (R > B), got {warmOutlineCount}");
    }

    [Fact]
    public void Phase2LightingPresetsAzimuthBounceSssAndEnvWork()
    {
        var rig = new Rig("Empty");
        var sphere = MakeSphere("skin_body", new(0, 0.9f, 0), 0.35f, 0xF5D6C8,
            new MaterialStyle { Roughness = 0.25f, Specular = 0.2f, Sss = 0.8f, SssColor = 0xE86452, Rim = 0.3f, Outline = false });
        rig.Parts.Add(sphere);

        var scene = new Scene { Model = "Empty" };
        var painter = new Painter { Spin = 0, Tilt = 0, Grid = false, Center = new(0, 0.9f, 0), Zoom = 1.6f };

        int[] DrawPreset(LightPreset preset, float az = 0f, float bounce = 0f, float sss = 0f, float env = 0f)
        {
            scene.Render = new RenderSettings
            {
                Look = RenderLook.Anime, Light = preset, LightAzimuth = az,
                BounceStrength = bounce, Sss = sss, EnvironmentIntensity = env, Outlines = false
            };
            painter.Draw(scene, rig, 120, 120);
            return painter.Rgb.ToArray();
        }

        var golden = DrawPreset(LightPreset.GoldenHour);
        var blue = DrawPreset(LightPreset.BlueHour);
        var chiaro = DrawPreset(LightPreset.Chiaroscuro);
        var overcast = DrawPreset(LightPreset.Overcast);
        var rotated = DrawPreset(LightPreset.GoldenHour, az: 90f);

        Assert.True(golden.Zip(blue).Count(p => p.First != p.Second) > 2500);
        Assert.True(chiaro.Zip(overcast).Count(p => p.First != p.Second) > 2500);
        Assert.True(golden.Zip(rotated).Count(p => p.First != p.Second) > 1500);

        var baseImg = DrawPreset(LightPreset.Studio);
        var withBounce = DrawPreset(LightPreset.Studio, bounce: 0.8f);
        var withSss = DrawPreset(LightPreset.Studio, sss: 0.85f);
        var withEnv = DrawPreset(LightPreset.Studio, env: 0.8f);
        Assert.True(baseImg.Zip(withBounce).Count(p => p.First != p.Second) > 1500);
        Assert.True(baseImg.Zip(withSss).Count(p => p.First != p.Second) > 1000);
        Assert.True(baseImg.Zip(withEnv).Count(p => p.First != p.Second) > 1500);
    }

    [Fact]
    public void Phase2TactileFinishesClearcoatSheenIridescenceAndAnisotropyDiffer()
    {
        var rig = new Rig("Empty");
        var sphere = MakeSphere("bodysuit", new(0, 0.9f, 0), 0.35f, 0x3A2458,
            new MaterialStyle { Roughness = 0.55f, Specular = 0.25f, Rim = 0.1f, Outline = false });
        rig.Parts.Add(sphere);

        var scene = new Scene { Model = "Empty", Render = new RenderSettings { Look = RenderLook.Anime, Outlines = false } };
        var painter = new Painter { Spin = 0, Tilt = 0, Grid = false, Center = new(0, 0.9f, 0), Zoom = 1.6f };

        int[] Snap() { painter.Draw(scene, rig, 120, 120); return painter.Rgb.ToArray(); }

        var baseline = Snap();

        sphere.Style!.Clearcoat = 0.9f;
        var clearcoat = Snap();
        Assert.True(baseline.Zip(clearcoat).Count(p => p.First != p.Second) > 1500);

        sphere.Style.Clearcoat = 0f; sphere.Style.Sheen = 0.8f;
        var sheen = Snap();
        Assert.True(baseline.Zip(sheen).Count(p => p.First != p.Second) > 1200);

        sphere.Style.Sheen = 0f; sphere.Style.Iridescence = 0.85f;
        var irid = Snap();
        Assert.True(baseline.Zip(irid).Count(p => p.First != p.Second) > 2000);

        sphere.Style.Iridescence = 0f; sphere.Style.Metallic = 0.9f; sphere.Style.Specular = 0.9f;
        var isoMetal = Snap();
        sphere.Style.Anisotropy = 0.85f;
        var anisoMetal = Snap();
        Assert.True(isoMetal.Zip(anisoMetal).Count(p => p.First != p.Second) > 500);
    }

    [Fact]
    public void Phase2SsaoCastShadowReflectionBlurOpticsAndSilhouetteAuditWork()
    {
        var rig = new Rig("Mira");
        var scene = new Scene
        {
            Model = "Mira",
            Render = new RenderSettings
            {
                Look = RenderLook.Anime, Camera = CameraMode.Perspective,
                BackgroundTop = 0x262A36, BackgroundBottom = 0x262A36
            }
        };
        Posing.Rest(scene, rig, true);
        rig.Update(scene);

        var basePic = Sheet.Picture(scene, rig, "threequarter", 200, 280);

        // SSAO darkens crevices cleanly.
        scene.Render.Ao = 0.8f;
        var withAo = Sheet.Picture(scene, rig, "threequarter", 200, 280);
        Assert.True(basePic.Zip(withAo).Count(p => p.First != p.Second) > 400);

        // Directional cast shadow projects onto floor.
        scene.Render.Ao = 0f; scene.Render.CastShadow = true;
        var withCast = Sheet.Picture(scene, rig, "threequarter", 200, 280);
        Assert.True(basePic.Zip(withCast).Count(p => p.First != p.Second) > 120);

        // Contact-hardening reflection blur alters floor reflection.
        scene.Render.CastShadow = false; scene.Render.FloorReflection = true;
        var sharpRefl = Session.RenderSpecialView(scene, rig, "feet", 200, 260);
        scene.Render.ReflectionBlur = true;
        var blurRefl = Session.RenderSpecialView(scene, rig, "feet", 200, 260);
        Assert.True(sharpRefl.Zip(blurRefl).Count(p => p.First != p.Second) > 100);

        // Bokeh BG, DoF, Halation, Vignette, Grain, CA, Halftone, and Color Grades all execute cleanly.
        scene.Render.FloorReflection = false; scene.Render.ReflectionBlur = false;
        scene.Render.BokehBackground = true;
        scene.Render.Dof = 0.6f;
        scene.Render.Halation = 0.5f;
        scene.Render.Vignette = 0.5f;
        scene.Render.Grain = 0.4f;
        scene.Render.ChromaticAberration = 0.5f;
        scene.Render.Halftone = 0.5f;
        scene.Render.Grade = ColorGrade.TealOrange;
        var fullPost = Sheet.Picture(scene, rig, "threequarter", 200, 280);
        Assert.True(basePic.Zip(fullPost).Count(p => p.First != p.Second) > 5000);

        // Rule 41 Silhouette Readability Audit produces dark silhouette on light neutral backdrop.
        scene.Render.Silhouette = true;
        var sil = Sheet.Picture(scene, rig, "threequarter", 200, 280);
        int darkSil = sil.Count(c => c == 0x14151E);
        int lightBg = sil.Count(c => ((c >> 16) & 255) > 210);
        Assert.True(darkSil > 1500 && lightBg > 10000, $"Expected dark silhouette on light backdrop (sil={darkSil}, bg={lightBg})");
    }

    [Fact]
    public void Phase2BatchRenderCliCommandsParseAndRenderLowAngleAndSilhouette()
    {
        var session = new Session { Folder = folder };
        session.Run("new Mira");
        session.Run("look anime");
        session.Run("lens 85mm");
        session.Run("light goldenhour");
        session.Run("light-angle 35");
        session.Run("ao 0.6");
        session.Run("sss 0.7");
        session.Run("bounce 0.5");
        session.Run("env 0.45");
        session.Run("cast-shadow on");
        session.Run("reflection-blur on");
        session.Run("dof 0.35");
        session.Run("bokeh-bg on");
        session.Run("halation 0.3");
        session.Run("vignette 0.4");
        session.Run("grain 0.2");
        session.Run("aberration 0.25");
        session.Run("halftone 0.3");
        session.Run("grade portra");
        session.Run("silhouette off");

        var rs = session.Scene.Render!;
        Assert.Equal(CameraMode.Perspective, rs.Camera);
        Assert.InRange(rs.Fov, 15.5f, 16.5f); // 85mm -> ~16.07° vertical FOV
        Assert.Equal(LightPreset.GoldenHour, rs.Light);
        Assert.Equal(35f, rs.LightAzimuth);
        Assert.Equal(0.6f, rs.Ao);
        Assert.Equal(0.7f, rs.Sss);
        Assert.Equal(0.5f, rs.BounceStrength);
        Assert.Equal(0.45f, rs.EnvironmentIntensity);
        Assert.True(rs.CastShadow);
        Assert.True(rs.ReflectionBlur);
        Assert.Equal(0.35f, rs.Dof);
        Assert.True(rs.BokehBackground);
        Assert.Equal(0.3f, rs.Halation);
        Assert.Equal(0.4f, rs.Vignette);
        Assert.Equal(0.2f, rs.Grain);
        Assert.Equal(0.25f, rs.ChromaticAberration);
        Assert.Equal(0.3f, rs.Halftone);
        Assert.Equal(ColorGrade.Portra, rs.Grade);
        Assert.False(rs.Silhouette);

        // Render lowangle & silhouette audit views cleanly without mutating Silhouette flag.
        session.Run("render lowangle out/lowangle.png 180 240");
        session.Run("render silhouette out/sil.png 180 240");
        Assert.False(session.Scene.Render!.Silhouette);
        Assert.Equal((180, 240), Png.Read(File.ReadAllBytes(Path.Combine(folder, "out", "lowangle.png"))) switch { var p => (p.w, p.h) });
        Assert.Equal((180, 240), Png.Read(File.ReadAllBytes(Path.Combine(folder, "out", "sil.png"))) switch { var p => (p.w, p.h) });
    }

    [Fact]
    public void Phase3TanBronzeSkinGetsMahoganyShadowsAndSatinSpecular()
    {
        var rig = new Rig("Empty");
        var bronzeSphere = MakeSphere("skin_body", new(0, 0.9f, 0), 0.35f, 0xA87258,
            new MaterialStyle { Roughness = 0.72f, Specular = 0.05f, Rim = 0.25f, ShadowTint = 0, Outline = false });
        rig.Parts.Add(bronzeSphere);

        var scene = new Scene
        {
            Model = "Empty",
            Render = new RenderSettings { Look = RenderLook.Anime, Light = LightPreset.Dramatic, Outlines = false }
        };
        var painter = new Painter { Spin = 0, Tilt = 0, Grid = false, Center = new(0, 0.9f, 0), Zoom = 1.6f };
        painter.Draw(scene, rig, 160, 160);

        // Shadow side (lower-right of sphere) must be warm mahogany/terracotta (R > G > B), never chalky pink or grey.
        var (sr, sg, sb) = Unpack(painter.Rgb[102 * 160 + 110]);
        Assert.True(sr > sg + 12 && sg > sb + 4,
            $"Expected warm mahogany/terracotta shadow on bronze skin (R > G > B), got RGB({sr},{sg},{sb})");

        long SumBrightness()
        {
            long s = 0;
            for (int i = 0; i < painter.Rgb.Length; i++)
            {
                if (!painter.Covered(i % 160, i / 160)) continue;
                var (r, g, b) = Unpack(painter.Rgb[i]);
                s += r + g + b;
            }
            return s;
        }
        long matteSum = SumBrightness();
        bronzeSphere.Style!.Roughness = 0.26f;
        bronzeSphere.Style.Specular = 0.65f;
        painter.Draw(scene, rig, 160, 160);
        long satinSum = SumBrightness();
        Assert.True(satinSum > matteSum + 25000,
            $"Satin bronze skin specular should visibly brighten highlight rolloff (matte={matteSum}, satin={satinSum})");
    }

    [Fact]
    public void Phase3HairRibbonOverlapGetsCrispStrandOutlineAndFishnetHasZeroWhiteHalo()
    {
        var hairRig = new Rig("Empty");
        var backLock = MakeQuad("hair_back", -0.35f, 0.55f, 0.35f, 1.25f, 0.000f, 0xA578E8,
            new MaterialStyle { RenderLayer = 1, ReceiveShadow = false, Outline = true, Rim = 0, HairRing = 0 });
        var frontLock = MakeQuad("hair_front", -0.05f, 0.55f, 0.35f, 1.25f, 0.012f, 0xA578E8,
            new MaterialStyle { RenderLayer = 1, ReceiveShadow = false, Outline = true, Rim = 0, HairRing = 0 });
        hairRig.Parts.Add(backLock);
        hairRig.Parts.Add(frontLock);

        var scene = new Scene
        {
            Model = "Empty",
            Render = new RenderSettings { Look = RenderLook.Soft, Outlines = true, OutlineWidth = 1.0f, OutlineColor = 0x161220 }
        };
        var painter = new Painter { Spin = 0, Tilt = 0, Grid = false, Center = new(0, 0.9f, 0), Zoom = 1.8f };
        painter.Draw(scene, hairRig, 140, 140);

        int darkStrandPixels = 0;
        for (int x = 50; x <= 80; x++)
        {
            var (r, g, b) = Unpack(painter.Rgb[70 * 140 + x]);
            if (r < 115 && b < 170) darkStrandPixels++;
        }
        Assert.True(darkStrandPixels >= 1, $"Expected crisp interior hair-strand outline at 12mm lock overlap (found {darkStrandPixels})");

        var fishnet = new Surface { Name = "outfit_fishnet", W = 4, H = 4, LinearClamp = true, Pixels = new int[16] };
        for (int y = 0; y < 4; y++)
            for (int x = 0; x < 4; x++)
                fishnet.Pixels[y * 4 + x] = (x == y) ? unchecked((int)0xFF14141C) : 0x00FFFFFF;
        int sampled = AnimeShader.SampleBilinearAlphaAware(fishnet, new Vector2(0.30f, 0.25f));
        var (fr, fg, fb) = Unpack(sampled);
        Assert.True((sampled >>> 24) > 30 && fr < 40 && fg < 40 && fb < 45,
            $"Alpha-aware sampler must keep dark fishnet thread dark without white halo bleed: ARGB=0x{sampled:X8}");
    }

    [Fact]
    public void Phase3Iter2SilverWhiteHairGetsCoolSlateInteriorOutlinesInsteadOfPitchBlack()
    {
        var rig = new Rig("Empty");
        // Overlapping bright silver-white twin-tail ribbons (#EDF2F8) separated by 14mm.
        var backSilver = MakeQuad("hair_back", -0.35f, 0.55f, 0.35f, 1.25f, 0.000f, 0xEDF2F8,
            new MaterialStyle { RenderLayer = 1, ReceiveShadow = false, Outline = true, Rim = 0, HairRing = 0 });
        var frontSilver = MakeQuad("hair_front", -0.05f, 0.55f, 0.35f, 1.25f, 0.014f, 0xEDF2F8,
            new MaterialStyle { RenderLayer = 1, ReceiveShadow = false, Outline = true, Rim = 0, HairRing = 0 });
        rig.Parts.Add(backSilver);
        rig.Parts.Add(frontSilver);

        var scene = new Scene
        {
            Model = "Empty",
            Render = new RenderSettings { Look = RenderLook.Anime, Outlines = true, OutlineWidth = 1.1f, OutlineColor = 0x14101A }
        };
        var painter = new Painter { Spin = 0, Tilt = 0, Grid = false, Center = new(0, 0.9f, 0), Zoom = 1.8f };
        painter.Draw(scene, rig, 140, 140);

        // Scan interior ribbon overlap edge at y=70, x=55..75: should have cool slate shading (not pitch-black < 80, and cool B >= R).
        int softSlatePixels = 0, harshBlackPixels = 0;
        for (int x = 55; x <= 75; x++)
        {
            var (r, g, b) = Unpack(painter.Rgb[70 * 140 + x]);
            if (r < 85 && g < 85 && b < 85) harshBlackPixels++;
            else if (r < 215 && b >= r) softSlatePixels++;
        }
        Assert.Equal(0, harshBlackPixels);
        Assert.True(softSlatePixels >= 1, $"Expected delicate cool silver-slate interior strand line on silver hair (found {softSlatePixels})");
    }

    [Fact]
    public void Phase4DualLobeSkinGetsSculptedCreviceValleyAndUpperDomeContrastWithoutCheekArtifacts()
    {
        // Build two curved skin hemispheres meeting at x = 0 to form a concave 3D cleavage valley.
        var rig = new Rig("Empty");
        var style = new MaterialStyle { Roughness = 0.62f, Specular = 0.10f, Rim = 0.25f, ShadowTint = 0, Outline = true };
        rig.Parts.Add(MakeSphere("skin_body", new(-0.11f, 0.90f, 0f), 0.13f, 0xFFE2D4, style, rings: 20, segs: 28));
        rig.Parts.Add(MakeSphere("skin_body", new(0.11f, 0.90f, 0f), 0.13f, 0xFFE2D4, style, rings: 20, segs: 28));

        var scene = new Scene
        {
            Model = "Empty",
            Render = new RenderSettings
            {
                Look = RenderLook.Anime, Light = LightPreset.Studio, Outlines = true,
                OutlineWidth = 1.0f, OutlineColor = 0x161220, Ao = 0.70f
            }
        };
        var painter = new Painter { Spin = 0, Tilt = 0, Grid = false, Center = new(0, 0.90f, 0), Zoom = 3.2f };
        painter.Draw(scene, rig, 160, 160);

        // 1. Center cleavage valley (x=80, y=80) is distinctly sculpted darker than upper lobe dome (x=54, y=64) while staying warm (R > B).
        var (vr, vg, vb) = Unpack(painter.Rgb[80 * 160 + 80]);
        var (ur, ug, ub) = Unpack(painter.Rgb[64 * 160 + 54]);
        var (lr, lg, lb) = Unpack(painter.Rgb[106 * 160 + 54]);
        Assert.True(ur > vr + 20, $"Cleavage valley should be sculpted deeper than upper bust dome (upperR={ur}, valleyR={vr})");
        Assert.True(ur > lr + 20, $"Upper bust dome should be brighter than underbust curve (upperR={ur}, underR={lr})");
        Assert.True(vr > vb + 8, $"Cleavage crevice shading must remain warm skin-tinted, not muddy grey: RGB({vr},{vg},{vb})");

        // 2. A single smooth convex skin sphere (cheek/face) must have ZERO dark interior outline artifacts across its center.
        var faceRig = new Rig("Empty");
        faceRig.Parts.Add(MakeSphere("skin_face", new(0, 0.90f, 0f), 0.22f, 0xFFE2D4, style, rings: 24, segs: 32));
        painter.Zoom = 2.2f;
        painter.Draw(scene, faceRig, 160, 160);
        int darkCheekPixels = 0;
        for (int y = 65; y <= 95; y++)
            for (int x = 65; x <= 95; x++)
            {
                var (r, g, b) = Unpack(painter.Rgb[y * 160 + x]);
                if (r < 140) darkCheekPixels++;
            }
        Assert.Equal(0, darkCheekPixels);
    }
}
