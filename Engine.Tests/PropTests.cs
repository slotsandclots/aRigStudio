namespace Studio.Tests;

// Props built through Blender (Studio/Engine/Blender.cs, Blender/build_prop.py, props/).
// These run without Blender. scripts/check.ps1 also builds the ice machine when Blender is installed.
public class PropTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "arig-" + Guid.NewGuid().ToString("N"));
    public PropTests() => Directory.CreateDirectory(folder);
    public void Dispose() => Directory.Delete(folder, true);

    [Fact]
    public void TheIceMachineRecipeShipsAndReadsCleanly()
    {
        string path = PropRecipe.FindPath("motel-ice-machine");
        Assert.Equal("props", Path.GetFileName(Path.GetDirectoryName(path)));
        var (name, parts) = PropRecipe.Check(File.ReadAllText(path));
        Assert.Equal("Motel ice machine", name);
        Assert.True(parts >= 15, $"Only {parts} parts");
    }

    [Theory]
    [InlineData("{\"parts\": [{\"shape\": \"box\"}]}", "needs a \"name\"")]
    [InlineData("{\"name\": \"Crate\"}", "list of \"parts\"")]
    [InlineData("{\"name\": \"Crate\", \"parts\": [{\"name\": \"Lid\", \"shape\": \"sphere\"}]}", "Part \"Lid\" has shape \"sphere\"")]
    [InlineData("{\"name\": \"Crate\", \"parts\": [{\"shape\": \"box\", \"material\": \"oak\"}]}", "material \"oak\", which the recipe does not list")]
    [InlineData("{\"name\": \"Crate\",\n \"parts\": [}", "not valid JSON (line 2)")]
    [InlineData("{\"format\": \"aRigStudio prop 9\", \"name\": \"Crate\", \"parts\": [{\"shape\": \"box\"}]}", "this aRigStudio reads")]
    public void RecipeMistakesAreExplainedBeforeBlenderStarts(string json, string expected)
    {
        var problem = Assert.Throws<InvalidDataException>(() => PropRecipe.Check(json));
        Assert.Contains(expected, problem.Message);
    }

    [Fact]
    public void TheNewestInstalledBlenderIsChosenUnlessOneIsSetByHand()
    {
        string foundation = Path.Combine(folder, "Blender Foundation");
        foreach (string version in new[] { "4.5", "5.10", "5.2" })
        {
            Directory.CreateDirectory(Path.Combine(foundation, "Blender " + version));
            File.WriteAllText(Path.Combine(foundation, "Blender " + version, "blender.exe"), "");
        }
        var places = BlenderBridge.Installed(foundation).ToList();
        Assert.EndsWith(Path.Combine("Blender 5.10", "blender.exe"), places[0]);
        Assert.EndsWith(Path.Combine("Blender 4.5", "blender.exe"), places[^1]);
        Assert.Equal(places[0], BlenderBridge.Find(null, places));

        string chosen = Path.Combine(foundation, "Blender 4.5", "blender.exe");
        Assert.Equal(chosen, BlenderBridge.Find(chosen, places));
        var wrong = Assert.Throws<InvalidOperationException>(() => BlenderBridge.Find(Path.Combine(folder, "nope.exe"), places));
        Assert.Contains(BlenderBridge.Setting, wrong.Message);
        Assert.Null(BlenderBridge.Find(null, [Path.Combine(folder, "missing", "blender.exe")]));
        Assert.Empty(BlenderBridge.Installed(Path.Combine(folder, "nothing here")));
    }

    [Theory]
    [InlineData(null, "auto"), InlineData("Cycles", "cycles"), InlineData(" eevee ", "eevee"), InlineData("vray", "auto")]
    public void TheRendererCanBePickedByHand(string? setting, string expected)
    {
        string? before = Environment.GetEnvironmentVariable(PropBuilder.RendererSetting);
        try
        {
            Environment.SetEnvironmentVariable(PropBuilder.RendererSetting, setting);
            Assert.Equal(expected, PropBuilder.Renderer());
        }
        finally { Environment.SetEnvironmentVariable(PropBuilder.RendererSetting, before); }
    }

    [Fact]
    public void TheBlenderScriptShipsUnderTheGpl()
    {
        string script = BlenderBridge.Script("build_prop.py");
        Assert.StartsWith("# SPDX-License-Identifier: GPL-3.0-or-later", File.ReadAllText(script));
        Assert.Contains("GNU GENERAL PUBLIC LICENSE", File.ReadAllText(Path.Combine(Path.GetDirectoryName(script)!, "COPYING.txt")));
    }

    [Fact]
    public void BlendersPicturesSitOnTheSheetBackdropWithLabels()
    {
        const int pw = 120, ph = 200, ih = ph - 34;
        var panels = PropBuilder.Views.Select((_, i) =>
        {
            var pixels = new int[pw * ih];
            // A solid red square in the middle of each picture, the rest see-through.
            for (int y = 60; y < 100; y++) for (int x = 40; x < 80; x++) pixels[y * pw + x] = unchecked((int)0xffff0000);
            // A half see-through pixel blends with the backdrop.
            pixels[10 * pw + 10] = unchecked((int)0x80ffffff);
            return (pixels, pw, ih);
        }).ToArray();
        var (sheet, w, h) = PropBuilder.Compose(panels, pw, ph);
        Assert.Equal((pw * 4, ph * 2), (w, h));
        for (int i = 0; i < 8; i++)
        {
            int left = i % 4 * pw, top = i / 4 * ph;
            Assert.Equal(0xff0000, sheet[(top + 34 + 80) * w + left + 60]);
            int y = 34 + 150, c = 37 + (int)(15f * y / ph);
            Assert.Equal((c << 16) + ((c + 4) << 8) + c + 13, sheet[(top + y) * w + left + 100]);
            int blended = sheet[(top + 34 + 10) * w + left + 10] & 255;
            Assert.InRange(blended, 140, 160);
            Assert.Contains(0xdfe6f2, sheet.Skip(top * w).Take(34 * w).Where((_, k) => k % w >= left && k % w < left + pw));
        }
        Assert.Equal(0x161623, sheet[50 * w + pw]);
    }

    [Fact]
    public void APropNeedsBlenderAndSaysSoPlainly()
    {
        string? before = Environment.GetEnvironmentVariable(BlenderBridge.Setting);
        try
        {
            Environment.SetEnvironmentVariable(BlenderBridge.Setting, Path.Combine(folder, "no-blender.exe"));
            var session = new Session { Folder = folder };
            string start = session.Scene.Pack();
            var problem = Assert.Throws<InvalidOperationException>(() => session.Run("build-prop motel-ice-machine"));
            Assert.Contains("there is no file there", problem.Message);
            Assert.Equal(start, session.Scene.Pack());
            Assert.Contains("build-prop motel-ice-machine", Assert.Throws<InvalidOperationException>(() => session.Run("build-prop")).Message);
        }
        finally { Environment.SetEnvironmentVariable(BlenderBridge.Setting, before); }
    }
}
