namespace Studio.Tests;

// Unit tests for multi-threaded scanline-band rasterization, directional orthographic shadow map
// self-shadowing, ACES/AgX filmic tone mapping + exposure EV, median-depth Vogel-spiral bokeh DoF,
// and the corresponding BatchRender CLI commands.
public class RendererUpgradesTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "arig-renderer-upgrades-" + Guid.NewGuid().ToString("N"));
    public RendererUpgradesTests() => Directory.CreateDirectory(folder);
    public void Dispose() => Directory.Delete(folder, true);

    static (int r, int g, int b) Unpack(int c) => ((c >> 16) & 255, (c >> 8) & 255, c & 255);

    static Surface MakeHorizontalSlab(
        string name, V center, float halfX, float halfZ, int color, MaterialStyle? style = null)
    {
        float x0 = center.X - halfX, x1 = center.X + halfX;
        float z0 = center.Z - halfZ, z1 = center.Z + halfZ;
        float y = center.Y;
        V[] verts = [new(x0, y, z1), new(x1, y, z1), new(x1, y, z0), new(x0, y, z0)];
        V[] norms = [V.UnitY, V.UnitY, V.UnitY, V.UnitY];
        return new Surface
        {
            Name = name,
            Color = color,
            Tint = color,
            TwoSided = true,
            Style = style,
            Vertices = verts,
            Normals = norms,
            World = (V[])verts.Clone(),
            Directions = (V[])norms.Clone(),
            Uv = [new(0, 1), new(1, 1), new(1, 0), new(0, 0)],
            Indices = [0, 1, 2, 0, 2, 3]
        };
    }

    static Prop MakeBoxProp(string id, string name, V center, float halfX, float halfY, float halfZ)
    {
        var prop = Prop.Primitive("Cube");
        prop.Id = id;
        prop.Name = name;
        for (int i = 0; i < prop.Points.Count; i++)
        {
            V p = prop.Points[i];
            // Prop.Primitive("Cube") spans [-0.25, +0.25] around its local origin; normalize by bounding extent.
            float sx = p.X >= 0f ? halfX : -halfX;
            float sy = p.Y >= 0f ? halfY : -halfY;
            float sz = p.Z >= 0f ? halfZ : -halfZ;
            prop.Points[i] = center + new V(sx, sy, sz);
        }
        return prop;
    }

    static Surface MakeSphere(string name, V center, float radius, int color, MaterialStyle? style = null, int rings = 14, int segs = 20)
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

    [Fact]
    public void SelfShadowCastsDirectionalShadowOntoStackedSurfacesAndPropsAndRespectsFlags()
    {
        // Camera tilted down at the horizontal receiver slab centered at (0, 0.6, 0).
        const int size = 180;
        const float tilt = 0.55f;
        M cam = Painter.Camera(0f, tilt);
        var light = AnimeShader.GetLight(LightPreset.Overcast);
        V worldL = V.Normalize(V.TransformNormal(light.KeyDir, M.Transpose(cam)));

        V receiverCenter = new(0f, 0.60f, 0f);
        V blockerCenter = receiverCenter + worldL * 0.45f;

        // 1. Stacked Surfaces (skin receiver + cloth blocker above along the key light ray).
        var receiverStyle = new MaterialStyle { Roughness = 0.72f, Specular = 0f, Rim = 0f, Outline = false, ReceiveShadow = true };
        var receiver = MakeHorizontalSlab("skin_body", receiverCenter, 0.65f, 0.65f, 0xFFE2D4, receiverStyle);
        var blocker = MakeHorizontalSlab("blocker_cap", blockerCenter, 0.16f, 0.16f, 0x445566,
            new MaterialStyle { Roughness = 0.7f, Specular = 0f, Rim = 0f, Outline = false });

        var rig = new Rig("Empty");
        rig.Parts.Add(receiver);
        rig.Parts.Add(blocker);

        var scene = new Scene
        {
            Model = "Empty",
            Render = new RenderSettings
            {
                Look = RenderLook.Anime,
                Light = LightPreset.Overcast,
                Outlines = false,
                SelfShadow = 0f
            }
        };

        var painter = new Painter { Spin = 0f, Tilt = tilt, Grid = false, Center = receiverCenter, Zoom = 1.15f };
        painter.Draw(scene, rig, size, size);
        int centerUnshadowed = painter.Rgb[(size / 2) * size + (size / 2)];
        int sideUnshadowed = painter.Rgb[(size / 2) * size + (size / 2 + 44)];

        scene.Render.SelfShadow = 0.85f;
        painter.Draw(scene, rig, size, size);
        int centerShadowed = painter.Rgb[(size / 2) * size + (size / 2)];
        int sideLit = painter.Rgb[(size / 2) * size + (size / 2 + 44)];

        var (ur, ug, ub) = Unpack(centerUnshadowed);
        var (sr, sg, sb) = Unpack(centerShadowed);
        Assert.True((ur + ug + ub) - (sr + sg + sb) > 55,
            $"SelfShadow=0.85 must visibly darken receiver beneath blocker (unshadowed=({ur},{ug},{ub}), shadowed=({sr},{sg},{sb}))");
        Assert.True(sr > sb + 10,
            $"Cast self-shadow on skin must preserve warm shadow tint (R > B), got RGB({sr},{sg},{sb})");
        Assert.Equal(sideUnshadowed, sideLit);

        // Soft look also receives smooth self-shadows.
        scene.Render.Look = RenderLook.Soft;
        scene.Render.SelfShadow = 0f;
        painter.Draw(scene, rig, size, size);
        int softUnshadowed = painter.Rgb[(size / 2) * size + (size / 2)];
        scene.Render.SelfShadow = 0.85f;
        painter.Draw(scene, rig, size, size);
        int softShadowed = painter.Rgb[(size / 2) * size + (size / 2)];
        var (sur, sug, sub) = Unpack(softUnshadowed);
        var (ssr, ssg, ssb) = Unpack(softShadowed);
        Assert.True((sur + sug + sub) - (ssr + ssg + ssb) > 35,
            $"Soft look SelfShadow=0.85 must darken receiver beneath blocker (unshadowed=({sur},{sug},{sub}), shadowed=({ssr},{ssg},{ssb}))");

        // ReceiveShadow = false must stay completely unshadowed even when SelfShadow = 0.85f.
        scene.Render.Look = RenderLook.Anime;
        receiverStyle.ReceiveShadow = false;
        scene.Render.SelfShadow = 0f;
        painter.Draw(scene, rig, size, size);
        int noRecvOff = painter.Rgb[(size / 2) * size + (size / 2)];
        scene.Render.SelfShadow = 0.85f;
        painter.Draw(scene, rig, size, size);
        int noRecvOn = painter.Rgb[(size / 2) * size + (size / 2)];
        Assert.Equal(noRecvOff, noRecvOn);

        // 2. Stacked Scene Props (top blocker prop casting directional shadow onto bottom receiver prop).
        var propScene = new Scene
        {
            Model = "Empty",
            Render = new RenderSettings
            {
                Look = RenderLook.Anime,
                Light = LightPreset.Overcast,
                Outlines = false,
                SelfShadow = 0f
            }
        };
        var bottomProp = MakeBoxProp("bottom_box", "pedestal", new(0f, 0.55f, 0f), 0.60f, 0.05f, 0.60f);
        var topProp = MakeBoxProp("top_box", "blocker", blockerCenter, 0.16f, 0.05f, 0.16f);
        propScene.Props.Add(bottomProp);
        propScene.Props.Add(topProp);
        propScene.Colors["bottom_box"] = "E8E0D8";
        propScene.Colors["top_box"] = "556677";

        var propRig = new Rig("Empty");
        propRig.Update(propScene);
        painter.Draw(propScene, propRig, size, size);
        int propUnshadowed = painter.Rgb[(size / 2) * size + (size / 2)];

        propScene.Render.SelfShadow = 0.85f;
        painter.Draw(propScene, propRig, size, size);
        int propShadowed = painter.Rgb[(size / 2) * size + (size / 2)];

        var (pur, pug, pub) = Unpack(propUnshadowed);
        var (psr, psg, psb) = Unpack(propShadowed);
        Assert.True((pur + pug + pub) - (psr + psg + psb) > 45,
            $"Stacked top prop must cast shadow onto bottom prop (unshadowed=({pur},{pug},{pub}), shadowed=({psr},{psg},{psb}))");
    }

    [Fact]
    public void ToneMapAcesAndAgXCompressHighlightsSmoothlyAndNoneIsBitIdentical()
    {
        // 1. Direct mathematical monotonicity & highlight rolloff checks across HDR range [0..16].
        float[] ramp = [0f, 0.05f, 0.18f, 0.5f, 1.0f, 2.0f, 4.0f, 8.0f, 16.0f];
        float prevAces = -1f, prevAgx = -1f;
        foreach (float x in ramp)
        {
            V a = PostProcess.ToneMapAces(new V(x));
            V g = PostProcess.ToneMapAgX(new V(x));
            Assert.True(float.IsFinite(a.X) && float.IsFinite(a.Y) && float.IsFinite(a.Z));
            Assert.True(float.IsFinite(g.X) && float.IsFinite(g.Y) && float.IsFinite(g.Z));
            Assert.InRange(a.X, 0f, 1f);
            Assert.InRange(g.X, 0f, 1f);
            Assert.True(a.X >= prevAces - 1e-6f, $"ACES inverted at x={x}: {a.X} < {prevAces}");
            Assert.True(g.X >= prevAgx - 1e-6f, $"AgX inverted at x={x}: {g.X} < {prevAgx}");
            prevAces = a.X;
            prevAgx = g.X;
        }
        // Bright HDR values (> 1.0) must smoothly compress below hard clipping instead of flat-clipping at 1.0.
        V aces1 = PostProcess.ToneMapAces(V.One);
        V aces4 = PostProcess.ToneMapAces(new V(4f));
        Assert.True(aces1.X < 0.85f && aces4.X > aces1.X + 0.15f && aces4.X < 0.99f);

        V agx1 = PostProcess.ToneMapAgX(V.One);
        V agx4 = PostProcess.ToneMapAgX(new V(4f));
        Assert.True(agx1.X < 0.85f && agx4.X > agx1.X + 0.15f && agx4.X < 0.99f);

        // 2. ApplyFilmAndOptics bit-identical no-op when ToneMap == None && ExposureEv == 0f.
        const int w = 64, h = 64;
        var baseline = new int[w * h];
        var hit = new int[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int r = x * 4;
                int g = y * 4;
                int b = ((x + y) * 2) & 255;
                baseline[y * w + x] = (r << 16) | (g << 8) | b;
                hit[y * w + x] = 1;
            }

        var noneCopy = (int[])baseline.Clone();
        PostProcess.ApplyFilmAndOptics(noneCopy, hit, w, h, new RenderSettings { ToneMap = ToneMapMode.None, ExposureEv = 0f });
        Assert.Equal(baseline, noneCopy);

        // 3. ACES / AgX + ExposureEv brighten/darken cleanly without NaN or inversion.
        var acesDark = (int[])baseline.Clone();
        var acesMid = (int[])baseline.Clone();
        var acesBright = (int[])baseline.Clone();
        PostProcess.ApplyFilmAndOptics(acesDark, hit, w, h, new RenderSettings { ToneMap = ToneMapMode.Aces, ExposureEv = -1.5f });
        PostProcess.ApplyFilmAndOptics(acesMid, hit, w, h, new RenderSettings { ToneMap = ToneMapMode.Aces, ExposureEv = 0f });
        PostProcess.ApplyFilmAndOptics(acesBright, hit, w, h, new RenderSettings { ToneMap = ToneMapMode.Aces, ExposureEv = 1.5f });

        long SumLuma(int[] buf)
        {
            long sum = 0;
            for (int i = 0; i < buf.Length; i++)
            {
                var (r, g, b) = Unpack(buf[i]);
                sum += r + g + b;
            }
            return sum;
        }
        Assert.True(SumLuma(acesDark) < SumLuma(acesMid) && SumLuma(acesMid) < SumLuma(acesBright));

        var agxMid = (int[])baseline.Clone();
        PostProcess.ApplyFilmAndOptics(agxMid, hit, w, h, new RenderSettings { ToneMap = ToneMapMode.AgX, ExposureEv = 0f });
        Assert.NotEqual(baseline, agxMid);
        Assert.NotEqual(acesMid, agxMid);
    }

    [Fact]
    public void VogelDofBlursOutOfFocusBackgroundWhileKeepingMedianForegroundSharp()
    {
        const int w = 160, h = 160;
        var rgb = new int[w * h];
        var depth = new float[w * h];
        var hit = new int[w * h];
        Array.Fill(depth, float.NegativeInfinity);

        // High-frequency background checkerboard (hit == 0).
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                rgb[y * w + x] = ((x + y) & 1) == 0 ? 0x181C24 : 0xDCE4F4;

        // Crisp central foreground subject at depth = 0.0 (60x60 = 3600 px) with vertical stripe detail.
        for (int y = 50; y < 110; y++)
            for (int x = 50; x < 110; x++)
            {
                int i = y * w + x;
                hit[i] = 1;
                depth[i] = 0.0f;
                rgb[i] = (x & 1) == 0 ? 0xE85060 : 0xF8E4D8;
            }

        // Small far outlier foreground patch at depth = -3.0 (12x12 = 144 px, < 4% of foreground)
        // so true median remains 0.0 while this far patch gets blurred.
        for (int y = 12; y < 24; y++)
            for (int x = 12; x < 24; x++)
            {
                int i = y * w + x;
                hit[i] = 2;
                depth[i] = -3.0f;
                rgb[i] = ((x + y) & 1) == 0 ? 0x203040 : 0xD0E0F0;
            }

        var before = (int[])rgb.Clone();
        PostProcess.ApplyDof(rgb, depth, hit, w, h, 0.85f);

        // 1. Median-depth foreground interior must stay 100% untouched & razor-sharp.
        for (int y = 55; y < 105; y++)
            for (int x = 55; x < 105; x++)
                Assert.Equal(before[y * w + x], rgb[y * w + x]);

        // 2. Background checkerboard contrast must drop substantially from Vogel bokeh blur.
        double RegionAbsDiff(int[] buf, int x0, int y0, int x1, int y1)
        {
            double sum = 0;
            int n = 0;
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1 - 1; x++)
                {
                    var (r0, _, _) = Unpack(buf[y * w + x]);
                    var (r1, _, _) = Unpack(buf[y * w + x + 1]);
                    sum += Math.Abs(r0 - r1);
                    n++;
                }
            return sum / n;
        }
        double bgContrastBefore = RegionAbsDiff(before, 10, 120, 150, 150);
        double bgContrastAfter = RegionAbsDiff(rgb, 10, 120, 150, 150);
        Assert.True(bgContrastAfter < bgContrastBefore * 0.45,
            $"Vogel DoF must smoothly blur out-of-focus background (before={bgContrastBefore:F1}, after={bgContrastAfter:F1})");

        // 3. Far foreground outlier patch at depth=-3.0 must also be blurred.
        double farContrastBefore = RegionAbsDiff(before, 13, 13, 23, 23);
        double farContrastAfter = RegionAbsDiff(rgb, 13, 13, 23, 23);
        Assert.True(farContrastAfter < farContrastBefore * 0.75,
            $"Far foreground plane must be blurred relative to median focal plane (before={farContrastBefore:F1}, after={farContrastAfter:F1})");
    }

    [Fact]
    public void ParallelScanlineBandRasterizationIsBitIdenticalAcrossRuns()
    {
        var rig = new Rig("Empty");
        rig.Parts.Add(MakeSphere("skin_body", new(-0.12f, 0.90f, 0f), 0.22f, 0xFFE2D4));
        rig.Parts.Add(MakeSphere("hair_front", new(0.10f, 0.95f, 0.08f), 0.20f, 0x8A68D8));
        var sheer = MakeSphere("sheer_veil", new(0f, 0.92f, 0.22f), 0.18f, 0x302448,
            new MaterialStyle { Opacity = 0.45f, Outline = false });
        sheer.Alpha = "BLEND";
        rig.Parts.Add(sheer);

        var scene = new Scene
        {
            Model = "Empty",
            Render = new RenderSettings
            {
                Look = RenderLook.Anime,
                Light = LightPreset.Studio,
                Outlines = true,
                SelfShadow = 0.75f
            }
        };

        var painter = new Painter { Spin = -0.25f, Tilt = 0.12f, Grid = false, Center = new(0, 0.92f, 0), Zoom = 1.6f };
        painter.Draw(scene, rig, 220, 260);
        var run1 = (int[])painter.Rgb.Clone();

        painter.Draw(scene, rig, 220, 260);
        var run2 = (int[])painter.Rgb.Clone();
        Assert.Equal(run1, run2);

        scene.Render.Look = RenderLook.Classic;
        scene.Render.SelfShadow = 0f;
        painter.Draw(scene, rig, 220, 260);
        var classic1 = (int[])painter.Rgb.Clone();
        painter.Draw(scene, rig, 220, 260);
        Assert.Equal(classic1, painter.Rgb);
    }

    [Fact]
    public void CliCommandsParseSelfShadowToneMapAndExposureWithUndoAndValidation()
    {
        var session = new Session { Folder = folder };
        session.Run("new Empty");

        session.Run("self-shadow on");
        Assert.Equal(0.85f, session.Scene.Render!.SelfShadow, 3);

        session.Run("self-shadow 0.6");
        Assert.Equal(0.6f, session.Scene.Render!.SelfShadow, 3);

        session.Run("self-shadow off");
        Assert.Equal(0f, session.Scene.Render!.SelfShadow, 3);

        session.Run("tonemap aces");
        Assert.Equal(ToneMapMode.Aces, session.Scene.Render!.ToneMap);

        session.Run("tonemap agx");
        Assert.Equal(ToneMapMode.AgX, session.Scene.Render!.ToneMap);

        session.Run("tonemap none");
        Assert.Equal(ToneMapMode.None, session.Scene.Render!.ToneMap);

        session.Run("exposure 1.5");
        Assert.Equal(1.5f, session.Scene.Render!.ExposureEv, 3);

        session.Run("exposure -2.25");
        Assert.Equal(-2.25f, session.Scene.Render!.ExposureEv, 3);

        // Undo reverts the last exposure change cleanly.
        session.Run("undo");
        Assert.Equal(1.5f, session.Scene.Render!.ExposureEv, 3);

        // Validation errors reject out-of-range or unknown inputs.
        Assert.Throws<InvalidOperationException>(() => session.Run("self-shadow 1.5"));
        Assert.Throws<InvalidOperationException>(() => session.Run("self-shadow -0.2"));
        Assert.Throws<InvalidOperationException>(() => session.Run("tonemap reinhard"));
        Assert.Throws<InvalidOperationException>(() => session.Run("exposure 5"));
        Assert.Throws<InvalidOperationException>(() => session.Run("exposure -5"));
    }
}
