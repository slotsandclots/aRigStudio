namespace Studio.Tests;

public class BlenderBridgeTests
{
    static string RepoRoot()
    {
        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8; i++)
        {
            if (Directory.Exists(Path.Combine(dir, "props")) && Directory.Exists(Path.Combine(dir, "blender")))
                return dir;
            dir = Path.GetDirectoryName(dir) ?? dir;
        }
        return Directory.GetCurrentDirectory();
    }

    [Fact]
    public void GlbImportRoundTripPreservesMeshUvsAndEmbeddedTexture()
    {
        var scene = new Scene { Model = "Empty" };
        var cube = Prop.Primitive("Cube");
        cube.Name = "PaintedCube";
        cube.InitTexturePaint(512, 0xCC8844, "box");
        // Paint a bright stroke so the prop carries a 512x512 embedded PNG texture
        TexturePaint.PaintDab(cube, new V(0.5f, 0.5f, 0.5f), 0.6f, 0xFF5533, 1.0f);
        Assert.True(cube.HasPaintTexture);

        scene.Props.Add(cube);
        scene.Colors[cube.Id] = "CC8844";
        var rig = scene.BuildRig();
        rig.Update(scene);

        byte[] glb = Export.Glb(scene, rig);
        Assert.True(glb.Length > 200);

        var imported = GlbImport.FromBytes(glb, "PaintedCube");
        Assert.Single(imported);
        var p = imported[0].Prop;
        Assert.True(p.Points.Count >= 8);
        Assert.True(p.Faces.Count >= 12);
        Assert.NotNull(p.FaceUvs);
        Assert.Equal(p.Faces.Count, p.FaceUvs!.Count);
        Assert.True(p.HasPaintTexture);
        Assert.Equal(512, p.PaintWidth);
        Assert.Equal(512, p.PaintHeight);
    }

    [Fact]
    public void StarterPropRecipesLoadAndValidate()
    {
        string root = RepoRoot();
        foreach (string name in new[] { "jrpg_crate", "motel_lamp", "tavern_barrel", "jrpg_sword" })
        {
            string? path = PropRecipe.TryFindPath(name, root);
            Assert.NotNull(path);
            var rec = PropRecipe.Load(path!);
            Assert.False(string.IsNullOrWhiteSpace(rec.Name));
            Assert.Contains(rec.Type, PropRecipe.BuiltInTypes);
            Assert.True(rec.Width > 0 && rec.Height > 0 && rec.Depth > 0);
        }

        foreach (string type in PropRecipe.BuiltInTypes)
        {
            var anime = PropRecipe.Starter(type, "anime");
            var realistic = PropRecipe.Starter(type, "realistic");
            Assert.Equal(type, anime.Type);
            Assert.Equal(type, realistic.Type);
            Assert.Equal("anime", anime.Style);
            Assert.Equal("realistic", realistic.Style);
        }
    }

    [Fact]
    public void MissingBlenderReportsPlainEnglishErrorWithoutBreakingCharacters()
    {
        string missingExe = Path.Combine(Path.GetTempPath(), "definitely-no-blender-" + Guid.NewGuid().ToString("N"), "blender.exe");
        Assert.Null(BlenderBridge.FindExecutable(missingExe));

        var probe = BlenderBridge.Probe(missingExe);
        Assert.False(probe.Available);
        Assert.Contains("blender.org", probe.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("character tools still work", probe.Message, StringComparison.OrdinalIgnoreCase);

        string script = BlenderBridge.FindScript("generate_prop.py", RepoRoot());
        Assert.True(File.Exists(script));
        string scriptHead = File.ReadLines(script).First();
        Assert.Contains("SPDX-License-Identifier: GPL-3.0-or-later", scriptHead);

        var ex = Assert.Throws<InvalidOperationException>(() =>
            BlenderBridge.RunScript(script, ["a", "b"], overridePath: missingExe));
        Assert.Contains("Blender is not installed", ex.Message);

        // Character editing and export remain 100% functional without Blender
        var session = new Session();
        session.Run("new Mira");
        session.Run("set hairLength 1.2");
        byte[] charGlb = Export.Glb(session.Scene, session.Rig);
        Assert.True(charGlb.Length > 1000);
    }

    [Fact]
    public void SessionImportGlbCommandAddsEditableProps()
    {
        var src = new Scene { Model = "Empty" };
        var cyl = Prop.Primitive("Cylinder");
        cyl.Name = "Pillar";
        src.Props.Add(cyl);
        src.Colors[cyl.Id] = "6688AA";
        var srcRig = src.BuildRig();
        srcRig.Update(src);

        string tmpDir = Path.Combine(Path.GetTempPath(), "arig-glb-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try
        {
            string glbPath = Path.Combine(tmpDir, "pillar.glb");
            File.WriteAllBytes(glbPath, Export.Glb(src, srcRig));

            var session = new Session { Folder = tmpDir };
            session.Run("new Empty");
            session.Run("import-glb pillar.glb");
            Assert.Single(session.Scene.Props);
            Assert.True(session.Scene.Props[0].Faces.Count >= 12);
            Assert.Contains("Imported 1 mesh part(s)", session.Log[^1]);
        }
        finally
        {
            try { Directory.Delete(tmpDir, true); } catch { }
        }
    }

    [Fact]
    public void LiveBlenderPropGenerationProofWhenInstalled()
    {
        if (BlenderBridge.FindExecutable() == null)
            return; // CI runners do not install Blender; verified locally when Blender is present.

        string tmpDir = Path.Combine(Path.GetTempPath(), "arig-blender-proof-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try
        {
            var session = new Session { Folder = tmpDir };
            session.Run("blender status");
            Assert.Contains("Blender ready:", session.Log[^1]);

            session.Run("new Empty");
            session.Run("blender-prop jrpg_crate crate.glb");
            string glbFile = Path.Combine(tmpDir, "crate.glb");
            Assert.True(File.Exists(glbFile));
            Assert.True(new FileInfo(glbFile).Length > 4096);
            Assert.True(session.Scene.Props.Count >= 2);
            Assert.All(session.Scene.Props, p =>
            {
                Assert.True(p.Faces.Count > 0);
                Assert.NotNull(p.FaceUvs);
                Assert.Equal(p.Faces.Count, p.FaceUvs!.Count);
            });

            // Also verify the GLB contains Unreal collision & LOD helpers when read with skipCollisionAndLods: false
            var allParts = GlbImport.FromFile(glbFile, skipCollisionAndLods: false);
            Assert.True(allParts.Count > session.Scene.Props.Count);

            // Render a turnaround sheet of the generated Blender prop
            session.Run("sheet crate_sheet.png");
            string pngFile = Path.Combine(tmpDir, "crate_sheet.png");
            Assert.True(File.Exists(pngFile));
            Assert.True(new FileInfo(pngFile).Length > 4096);
        }
        finally
        {
            try { Directory.Delete(tmpDir, true); } catch { }
        }
    }
}
