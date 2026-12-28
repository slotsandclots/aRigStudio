namespace Studio.Tests;

[Trait("Category", "Slow")]
public class PortableDesignTests
{
    [Fact]
    public void MovedProjectRetainsCustomRecipeAndUndoDistinguishesSameName()
    {
        var folder = Directory.CreateTempSubdirectory("arig-portable-");
        try
        {
            var editor = new Session { Folder = folder.FullName };
            string path = Path.Combine(folder.FullName, "design.json");
            File.Copy(CharacterRecipe.FindPath("celeste"), path);
            editor.Run("recipe design.json");
            editor.Run("face Joy 0.6");
            editor.Run("key");
            editor.Run("save first.arig");
            var first = editor.Rig.Parts.SelectMany(p => p.Vertices).ToArray();
            string firstProject = editor.Scene.Pack();
            Assert.DoesNotContain(folder.FullName, firstProject);
            Assert.Equal(Scene.FinishFormat, Scene.Read(firstProject).Format);
            File.Copy(CharacterRecipe.FindPath("vesper"), path, true);
            editor.Run("recipe design.json");
            Assert.Equal("vesper", editor.Scene.Design!.Name);
            Assert.False(first.SequenceEqual(editor.Rig.Parts.SelectMany(p => p.Vertices)));
            editor.Run("save second.arig");
            File.Delete(path);
            editor.Run("undo");
            Assert.Equal(firstProject, editor.Scene.Pack());
            Assert.Equal(first, editor.Rig.Parts.SelectMany(p => p.Vertices));
            editor.Run("open second.arig");
            Assert.Equal("vesper", editor.Scene.Design!.Name);
            editor.Run("open first.arig");
            Assert.Equal(first, editor.Rig.Parts.SelectMany(p => p.Vertices));
            Assert.Equal(firstProject, editor.Scene.Pack());
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void LegacyProjectResolvesRelativeRecipeOnceBesideTheProject()
    {
        var root = Directory.CreateTempSubdirectory("arig-legacy-");
        try
        {
            string folder = root.CreateSubdirectory("hero").FullName;
            string recipe = Path.Combine(folder, "custom.json");
            File.Copy(CharacterRecipe.FindPath("vesper"), recipe);
            File.WriteAllText(Path.Combine(folder, "old.arig"),
                """{"Format":2,"Model":"Empty","Recipe":"custom.json"}""");
            var editor = new Session { Folder = root.FullName };
            editor.Run("open hero/old.arig");
            editor.Run("save new.arig");
            File.Delete(recipe);
            editor.Run("open new.arig");
            Assert.Equal("vesper", editor.Scene.Design!.Name);
            Assert.True(editor.Rig.Procedural);
            Assert.Equal(3, editor.Scene.Format);
            Assert.Equal(2, Scene.Read(new Scene().Pack()).Format);
        }
        finally { root.Delete(true); }
    }
}
