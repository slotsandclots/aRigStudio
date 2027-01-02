namespace Studio.Tests;

public class FileBoundaryTests : IDisposable
{
    readonly DirectoryInfo work = Directory.CreateTempSubdirectory("arig-boundary-");
    string Project => work.CreateSubdirectory("project").FullName;
    public void Dispose() => work.Delete(true);

    [Theory]
    [InlineData("""[{"children":[0]}]""")]
    [InlineData("""[{},{"children":[2]},{"children":[1]}]""")]
    public void DamagedVrmStopsBeforeFollowingParents(string json)
    {
        var error = Assert.Throws<InvalidDataException>(() => VrmLoader.SkeletonParents(JsonNode.Parse(json)!.AsArray()));
        Assert.Contains("cycle", error.Message);
    }

    [Fact]
    public void VrmAcceptsParentsAfterChildrenButRejectsInvalidReferences()
    {
        static int[] Read(string json) => VrmLoader.SkeletonParents(JsonNode.Parse(json)!.AsArray());
        Assert.Equal([2, -1, 1], Read("""[{},{"children":[2]},{"children":[0]}]"""));
        Assert.Throws<InvalidDataException>(() => Read("""[{"children":[5]}]"""));
        Assert.Throws<InvalidDataException>(() => Read("""[{"children":[2]},{"children":[2]},{}]"""));
    }

    [Fact]
    public void OnlyTheLauncherCanAllowOutsideWrites()
    {
        string list = Path.Combine(Project, "steps.txt"), outside = Path.Combine(work.FullName, "outside.arig");
        File.WriteAllText(outside, "keep");
        File.WriteAllLines(list, ["new Empty", "save sub/inside.arig", "save ../outside.arig"]);
        Assert.Equal(1, Session.RunAndReport(list));
        Assert.True(File.Exists(Path.Combine(Project, "sub", "inside.arig")));
        Assert.Equal("keep", File.ReadAllText(outside));
        Assert.Contains(Session.OutsideOutputOption, File.ReadAllText(list + ".log.txt"));
        Assert.Equal(0, Session.RunAndReport(list, allowOutsideOutput: true));
        var s = new Session { Folder = Project };
        s.Run("open ../outside.arig");
        Assert.Throws<InvalidOperationException>(() => s.Run("save " + outside));
        Assert.Throws<InvalidOperationException>(() => s.Run("save ../project-other/file.arig"));
        Assert.Throws<InvalidOperationException>(() => s.Run("film ."));
        Assert.Throws<InvalidOperationException>(() => s.Run("export ../out.glb"));
        Assert.False(Directory.Exists(Path.Combine(work.FullName, "project-other")));
        Assert.False(File.Exists(Path.Combine(work.FullName, "out.glb")));
    }

    [Fact]
    public void UnityKitCannotUpdateAnotherFolderInTheSameUnityProject()
    {
        work.CreateSubdirectory("ProjectSettings");
        string shared = work.CreateSubdirectory("Assets/Shared").FullName;
        var session = new Session { Folder = work.CreateSubdirectory("Assets/Job").FullName };
        var rig = new Rig("Mira");
        string kit = AnimeLook.WriteKit(Path.Combine(shared, "first.glb"), ExportProfiles.Unity, rig)!;
        string script = Path.Combine(kit, "Editor", "aRigAnimeSetup.cs");
        File.WriteAllText(script, "keep");
        Assert.Throws<InvalidOperationException>(() => AnimeLook.WriteKit(
            Path.Combine(session.Folder, "second.glb"), ExportProfiles.Unity, rig, session.OutputPath));
        Assert.Equal("keep", File.ReadAllText(script));
    }

    [Fact]
    public void LinksCannotRedirectOutputsOrLogs()
    {
        string target = work.CreateSubdirectory("other").FullName, list = Path.Combine(Project, "steps.txt");
        try { Directory.CreateSymbolicLink(Path.Combine(Project, "link"), target); }
        catch (Exception e) when (OperatingSystem.IsWindows() && e is IOException or UnauthorizedAccessException)
        {
            // Windows without Developer Mode may not permit creating symlinks. Linux CI runs this.
            return;
        }
        var s = new Session { Folder = Project };
        Assert.Throws<InvalidOperationException>(() => s.Run("save link/out.arig"));
        File.WriteAllText(list, "new Empty");
        string original = Path.Combine(target, "original.txt");
        File.WriteAllText(original, "keep");
        File.CreateSymbolicLink(list + ".log.txt", original);
        Assert.Equal(0, Session.RunAndReport(list));
        Assert.Equal("keep", File.ReadAllText(original));
        Assert.False(File.Exists(Path.Combine(target, "out.arig")));
    }

    [Fact]
    public void BlenderOnlyUsesPackagedScripts()
    {
        string foreign = Path.Combine(work.CreateSubdirectory("Blender").FullName, "edit_mesh.py");
        File.WriteAllText(foreign, "# project file");
        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "Blender", "edit_mesh.py"), BlenderBridge.Script("edit_mesh.py", work.FullName));
        Assert.Throws<InvalidOperationException>(() => BlenderBridge.Script(foreign));
        Assert.Throws<InvalidOperationException>(() => BlenderBridge.Run("unused", foreign, [], TimeSpan.Zero));
    }
}
