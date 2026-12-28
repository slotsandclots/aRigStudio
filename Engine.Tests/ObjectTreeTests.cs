using System.Text.Json;

namespace Studio.Tests;

[Trait("Category", "Slow")]
public class ObjectTreeTests
{
    static (Scene Scene, Rig Rig, Prop[] Props) Make(params string[] names)
    {
        var scene = new Scene { Model = "Empty" };
        foreach (string name in names) { var p = Prop.Primitive("Cube"); p.Name = name; scene.Props.Add(p); }
        var rig = new Rig("Empty"); rig.Update(scene);
        return (scene, rig, scene.Props.ToArray());
    }
    static void Set(Scene s, string track, Prop p, float x, float y, float z)
    {
        s.Values[$"{track}/{p.Id}/x"] = x; s.Values[$"{track}/{p.Id}/y"] = y; s.Values[$"{track}/{p.Id}/z"] = z;
    }
    static void Attach(Scene s, Rig r, Prop p, string parent)
    {
        r.Update(s);
        s.Apply(s.PlanAttach(r, p, parent));
        r.Update(s);
    }
    static void Close(IReadOnlyList<V> expected, IReadOnlyList<V> actual, float within = 1e-4f)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (int i = 0; i < expected.Count; i++) Assert.True(V.Distance(expected[i], actual[i]) < within, $"Point {i}: {expected[i]} became {actual[i]}");
    }
    static Session Run(params string[] lines)
    {
        var s = new Session();
        foreach (string line in lines.Prepend("new Empty")) s.Run(line);
        return s;
    }
    static Prop Named(Session s, string name) => Assert.Single(s.Scene.Props, p => p.Name == name);
    static string Why(Func<object?> action) => Assert.Throws<InvalidOperationException>(action).Message;
    static string Refused(Session s, string line)
    {
        string before = s.Scene.Pack();
        string message = Assert.Throws<InvalidOperationException>(() => s.Run(line)).Message;
        Assert.Equal(before, s.Scene.Pack());
        return message;
    }
    // Where a node of an exported file ends up, following its chain of parents.
    static M NodeWorld(JsonNode g, int node)
    {
        var nodes = g["nodes"]!.AsArray();
        float[] Read(string name, float[] rest) => nodes[node]![name] is { } n ? n.Deserialize<float[]>()! : rest;
        float[] t = Read("translation", [0, 0, 0]), r = Read("rotation", [0, 0, 0, 1]), s = Read("scale", [1, 1, 1]);
        var local = M.CreateScale(s[0], s[1], s[2]) * M.CreateFromQuaternion(new(r[0], r[1], r[2], r[3])) * M.CreateTranslation(t[0], t[1], t[2]);
        int parent = ParentNode(g, node);
        return parent < 0 ? local : local * NodeWorld(g, parent);
    }
    static int ParentNode(JsonNode g, int node) =>
        g["nodes"]!.AsArray().ToList().FindIndex(n => n!["children"]?.AsArray().Any(c => c!.GetValue<int>() == node) == true);
    static int NodeNamed(JsonNode g, string name)
    {
        var nodes = g["nodes"]!.AsArray().ToList();
        Assert.Single(nodes, n => n!["name"]!.ToString() == name);
        return nodes.FindIndex(n => n!["name"]!.ToString() == name);
    }

    // ---- Attaching ----

    [Fact]
    public void ChildFollowsItsParentWhateverTheListOrder()
    {
        var (s, r, p) = Make("Bulb", "Lamp", "Table");
        p[0].Parent = p[1].Id; p[1].Parent = p[2].Id;
        Set(s, "t", p[2], 1, 0, 0); Set(s, "r", p[2], 0, 90, 0); Set(s, "t", p[1], 0, 1, 0); Set(s, "t", p[0], 0, 0, 2);
        r.Update(s);
        Assert.True(V.Distance(new(3, 1, 0), r.World[p[0].Id].Translation) < 1e-5f);
        Assert.Equal([p[2], p[1], p[0]], s.Ordered());
        Assert.Equal(["Bulb", "Lamp", "Table"], s.Props.Select(x => x.Name));
    }

    [Theory]
    [InlineData(20, 40, -70, 1.7f)]
    [InlineData(90, 30, 0, .5f)]
    [InlineData(-90, 0, 45, 2)]
    [InlineData(180, -135, 180, .01f)]
    [InlineData(89.99f, 10, 20, 3)]
    public void AttachingAndDetachingKeepsTheObjectInPlace(float x, float y, float z, float size)
    {
        var (s, r, p) = Make("Table", "Lamp");
        Set(s, "t", p[0], 3, -1, .5f); Set(s, "r", p[0], x, y, z); Set(s, "s", p[0], size, size, size);
        Set(s, "t", p[1], -2, 1, 4); Set(s, "r", p[1], 33, -80, 12); Set(s, "s", p[1], .3f, 1, 2);
        r.Update(s);
        var before = r.Posed[p[1].Id];
        Attach(s, r, p[1], p[0].Id);
        Close(before, r.Posed[p[1].Id]);
        s.Values[$"t/{p[0].Id}/x"] += 1; r.Update(s);
        Close(before.Select(v => v + V.UnitX).ToArray(), r.Posed[p[1].Id]);
        before = r.Posed[p[1].Id];
        Attach(s, r, p[1], "");
        Assert.Equal("", p[1].Parent);
        Close(before, r.Posed[p[1].Id]);
    }

    [Fact]
    public void AttachingRefusesToDistort()
    {
        var (s, r, p) = Make("Table", "Lamp");
        Set(s, "s", p[0], 3, 1, 1); Set(s, "r", p[1], 0, 30, 0);
        r.Update(s);
        string before = s.Pack();
        Assert.Contains("uneven scale", Why(() => s.PlanAttach(r, p[1], p[0].Id)));
        Assert.Equal(before, s.Pack());
        // Lined up with the stretch it fits exactly.
        Set(s, "r", p[1], 0, 90, 0); r.Update(s);
        var place = r.Posed[p[1].Id];
        Attach(s, r, p[1], p[0].Id);
        Close(place, r.Posed[p[1].Id]);
        // Turned afterwards, it is skewed and cannot stand alone.
        Set(s, "r", p[1], 0, 30, 0); r.Update(s);
        Assert.Contains("uneven scale", Why(() => s.PlanAttach(r, p[1], "")));
        Assert.Contains("not deleted", Why(() => s.PlanDelete(r, p[0])));
        Assert.Equal(2, s.Props.Count);
    }

    [Fact]
    public void CirclesAndSkinnedObjectsAreRefused()
    {
        var (s, r, p) = Make("A", "B", "C");
        Attach(s, r, p[1], p[0].Id); Attach(s, r, p[2], p[1].Id);
        Assert.Contains("itself", Why(() => s.PlanAttach(r, p[0], p[0].Id)));
        Assert.Contains("already attached", Why(() => s.PlanAttach(r, p[0], p[2].Id)));

        var (t, q, k) = Make("Body", "Hat");
        t.Joints.Add(new("Low", "", default)); t.Joints.Add(new("High", "Low", V.UnitY)); q.Update(t);
        k[0].Skin = Skin.Bind(k[0], q); q.Update(t);
        Assert.Contains("joints", Why(() => t.PlanAttach(q, k[1], k[0].Id)));
        Assert.Contains("skeleton", Why(() => t.PlanAttach(q, k[0], k[1].Id)));
        Attach(t, q, k[1], "High");
        Assert.Equal("High", k[1].Parent);
    }

    [Fact]
    public void AttachingFitsEveryPoseOfEveryClip()
    {
        var (s, r, p) = Make("Cart", "Box");
        Set(s, "t", p[1], 0, 2, 0); Set(s, "t", p[0], 1, 0, 0);
        s.Key(0); s.Values[$"t/{p[0].Id}/x"] = 5; s.Key(24);
        s.NewClip("Second"); s.Key(0);
        s.UseClip("Take 01"); s.Seek(24);
        r.Update(s);
        var before = r.Posed[p[1].Id];
        Attach(s, r, p[1], p[0].Id);
        Close(before, r.Posed[p[1].Id]);
        Assert.All(s.AllPoses(), d => Assert.Equal(-5, d[$"t/{p[1].Id}/x"], .0001f));
        s = Scene.Read(s.Pack());
        // The box rides on the cart in between keys as well, where the cart is at 3.
        s.Seek(12); r.Update(s);
        Assert.Equal(-2, r.World[p[1].Id].Translation.X, .0001f);
        // The second clip started from the pose with the cart at 5.
        s.UseClip("Second"); r.Update(s);
        Assert.Equal(0, r.World[p[1].Id].Translation.X, .0001f);
    }

    [Fact]
    public void AnObjectWithItsOwnAnimationIsNotReattached()
    {
        var (s, r, p) = Make("Cart", "Box");
        s.Key(0); Set(s, "r", p[1], 0, 90, 0); s.Key(24);
        string before = s.Pack();
        Assert.True(s.MovesByItself(p[1])); Assert.False(s.MovesByItself(p[0]));
        r.Update(s);
        Assert.Contains("own animation", Why(() => s.PlanAttach(r, p[1], p[0].Id)));
        Assert.Equal(before, s.Pack());
        // The same goes for movement in a clip that is not being edited.
        s.NewClip("Still"); r.Update(s);
        Assert.Empty(s.Keys);
        Assert.Contains("own animation", Why(() => s.PlanAttach(r, p[1], p[0].Id)));
        Assert.True(s.Animates(p[1]));
    }

    [Fact]
    public void DeletingAParentLeavesItsChildrenInPlace()
    {
        var (s, r, p) = Make("Room", "Table", "Lamp", "Bulb");
        Set(s, "t", p[0], 1, 2, 3); Set(s, "r", p[1], 10, 50, -20); Set(s, "t", p[2], 0, 1, 1); Set(s, "t", p[3], 2, 0, 0);
        for (int i = 1; i < 4; i++) Attach(s, r, p[i], p[i - 1].Id);
        var before = new[] { r.Posed[p[0].Id], r.Posed[p[2].Id], r.Posed[p[3].Id] };
        s.Delete(p[1], s.PlanDelete(r, p[1])); r.Update(s);
        Assert.Equal(p[0].Id, p[2].Parent);
        Assert.DoesNotContain(s.Values.Keys, k => k.Contains(p[1].Id));
        Close(before[0], r.Posed[p[0].Id]); Close(before[1], r.Posed[p[2].Id]); Close(before[2], r.Posed[p[3].Id]);
        s.Delete(p[0], s.PlanDelete(r, p[0])); r.Update(s);
        Assert.Equal("", p[2].Parent);
        Close(before[1], r.Posed[p[2].Id]); Close(before[2], r.Posed[p[3].Id]);
        Scene.Read(s.Pack());
    }

    [Fact]
    public void DuplicateTakesAttachedObjectsAndMovementInEveryClip()
    {
        var (s, r, p) = Make("Cart", "Box");
        Set(s, "t", p[0], 1, 0, 0); Set(s, "t", p[1], 0, 1, 0);
        Attach(s, r, p[1], p[0].Id);
        s.Colors[p[1].Id] = "AABBCC";
        s.Key(0); s.Values[$"t/{p[0].Id}/x"] = 3; s.Key(24);
        s.NewClip("Second"); s.UseClip("Take 01");
        var copy = s.Duplicate(p[0]);
        var box = Assert.Single(s.ChildrenOf(copy));
        Assert.Equal("Cart copy", copy.Name); Assert.Equal("Box copy", box.Name);
        Assert.Equal("AABBCC", s.Colors[box.Id]);
        Assert.Same(p[1], Assert.Single(s.ChildrenOf(p[0])));
        foreach (string clip in new[] { "Take 01", "Second" })
            foreach (int frame in new[] { 0, 12, 24 })
            {
                s.UseClip(clip); s.Seek(frame); r.Update(s);
                Assert.Equal(.22f, r.World[copy.Id].Translation.X - r.World[p[0].Id].Translation.X, .0001f);
                Assert.Equal(.22f, r.World[box.Id].Translation.X - r.World[p[1].Id].Translation.X, .0001f);
            }
        Scene.Read(s.Pack());
    }

    // ---- Hiding and locking ----

    [Fact]
    public void HiddenObjectsAreInNoPictureOrPick()
    {
        var (s, r, p) = Make("Seen", "Far", "Held");
        Set(s, "t", p[1], 4, 0, 0); Set(s, "t", p[2], 4, 1, 0);
        s.Render = new() { FloorShadow = true, CastShadow = true, FloorReflection = true, Outlines = true, Look = RenderLook.Anime };
        Attach(s, r, p[2], p[1].Id);
        var both = Sheet.Turnaround(s, r, 200).rgb;
        p[1].Hidden = true; r.Update(s);
        Assert.True(s.IsHidden(p[2]));
        var hidden = Sheet.Turnaround(s, r, 200).rgb;
        var painter = new Painter { Grid = false, Zoom = .3f, Center = new(2, 0, 0) };
        painter.Draw(s, r, 300, 200);
        var picked = Enumerable.Range(0, 300 * 200).Select(i => painter.Pick(i % 300, i / 300).id).Distinct().ToArray();
        Assert.Contains(p[0].Id, picked); Assert.DoesNotContain(p[1].Id, picked); Assert.DoesNotContain(p[2].Id, picked);
        var alone = new Scene { Model = "Empty", Props = [p[0]], Render = s.Render };
        r.Update(alone);
        Assert.Equal(Sheet.Turnaround(alone, r, 200).rgb, hidden);
        Assert.NotEqual(both, hidden);
    }

    [Fact]
    public void HiddenFiguresTakeTheirHairWithThem()
    {
        var body = new Figure().Create(true); body.Hair = new HairStyle(); body.Name = "Head";
        var cube = Prop.Primitive("Cube"); cube.Name = "Cube";
        var s = new Scene { Model = "Empty", Props = [body, cube] };
        var r = new Rig("Empty");
        body.Hidden = true; r.Update(s);
        var with = Sheet.Picture(s, r, "front", 200, 260);
        var g = Mesh.GltfJson(Export.Glb(s, r));
        Assert.Equal("Cube", Assert.Single(g["nodes"]!.AsArray())!["name"]!.ToString());
        var alone = new Scene { Model = "Empty", Props = [cube] };
        r.Update(alone);
        Assert.Equal(Sheet.Picture(alone, r, "front", 200, 260), with);
    }

    [Fact]
    public void GroupsHideAndLockWhatIsInThem()
    {
        var (s, r, p) = Make("Table", "Lamp", "Rock");
        var g = new ObjectGroup { Name = "Furniture" };
        s.SetGroup(p[0], g);
        Attach(s, r, p[1], p[0].Id);
        g.Hidden = g.Locked = true;
        Assert.True(s.IsHidden(p[1])); Assert.True(s.IsLocked(p[1])); Assert.False(s.IsHidden(p[2]));
        Assert.Equal([p[2]], s.Shown());
        g.Hidden = g.Locked = false;
        Attach(s, r, p[1], "");
        Assert.Same(g, s.GroupOf(p[1]));
        s.SetGroup(p[1], null); s.SetGroup(p[0], null);
        Assert.Null(s.Groups);
    }

    // ---- Exporting ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExportNestsChildrenAndLeavesOutHiddenObjects(bool grouped)
    {
        var (s, r, p) = Make("Bulb", "Lamp", "Table", "Secret", "Pocket");
        Set(s, "t", p[2], 1, 2, 3); Set(s, "r", p[2], 0, 90, 0); Set(s, "s", p[2], 2, 2, 2); Set(s, "t", p[1], 0, 1, 0); Set(s, "t", p[0], 0, 5, 1);
        Attach(s, r, p[0], p[1].Id); Attach(s, r, p[1], p[2].Id); Attach(s, r, p[4], p[3].Id);
        p[3].Hidden = true; r.Update(s);
        string before = s.Pack();
        var g = Mesh.GltfJson(Export.Glb(s, r, groupMaterials: grouped));
        Assert.Equal(before, s.Pack());
        Assert.Equal(3, g["nodes"]!.AsArray().Count); Assert.Equal(3, g["meshes"]!.AsArray().Count);
        int bulb = NodeNamed(g, "Bulb"), lamp = NodeNamed(g, "Lamp"), table = NodeNamed(g, "Table");
        Assert.Equal(lamp, ParentNode(g, bulb)); Assert.Equal(table, ParentNode(g, lamp)); Assert.Equal(-1, ParentNode(g, table));
        Assert.Equal(table, Assert.Single(g["scenes"]![0]!["nodes"]!.AsArray())!.GetValue<int>());
        for (int i = 0; i < 3; i++)
        {
            var world = NodeWorld(g, NodeNamed(g, p[i].Name));
            Close(p[i].Points.Select(v => V.Transform(v, r.World[p[i].Id])).ToArray(), p[i].Points.Select(v => V.Transform(v, world)).ToArray());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExportingOnlyHiddenObjectsExplainsItself(bool grouped)
    {
        var (s, r, p) = Make("Crate");
        p[0].Hidden = true; r.Update(s);
        Assert.Contains("hidden", Why(() => Export.Glb(s, r, groupMaterials: grouped)));
        Assert.Contains("hidden", Why(() => Sheet.Turnaround(s, r, 200)));
        // A character still exports with every added object hidden.
        s.Model = "Mira"; var mira = new Rig("Mira"); mira.Update(s);
        Assert.DoesNotContain(Mesh.GltfJson(Export.Glb(s, mira, groupMaterials: grouped))["nodes"]!.AsArray(), n => n!["name"]!.ToString() == "Crate");
    }

    // ---- Saving ----

    [Fact]
    public void ProjectsWithoutTheseFeaturesAreSavedAsBefore()
    {
        var (s, _, p) = Make("A", "B");
        s.Joints.Add(new("Pivot", "", default)); p[1].Parent = "Pivot";
        s.Groups = [];
        string json = s.Pack();
        Assert.Equal(Scene.StandardFormat, s.Format);
        Assert.Equal(new[] { "AutoKey", "BeforePose", "Clip", "Colors", "End", "Format", "Joints", "Keys", "Model", "Pending", "Playhead", "Props", "Values" },
            JsonNode.Parse(json)!.AsObject().Select(k => k.Key).Order(StringComparer.Ordinal));
        foreach (string word in new[] { "Hidden", "Locked", "Group" }) Assert.DoesNotContain(word, json);
        Assert.Equal(json, Scene.Read(json).Pack());
    }

    [Fact]
    public void OldProjectsAttachedToABuiltInJointStillOpen()
    {
        var hat = Prop.Primitive("Cone"); hat.Parent = "head";
        string json = new Scene { Model = "Mira", Props = [hat] }.Pack();
        Assert.Contains("\"Format\":2", json);
        var read = Scene.Read(json);
        Assert.Equal("head", read.Props[0].Parent);
        var rig = new Rig("Mira"); rig.Update(read);
        Assert.Equal(rig.World["head"], rig.World[read.Props[0].Id]);
        Assert.Equal(json, read.Pack());
    }

    [Fact]
    public void EachFeatureRaisesTheFormatAndSurvivesSaving()
    {
        void Check(Action<Scene, Rig, Prop[]> use, Func<Scene, bool> kept)
        {
            var (s, r, p) = Make("A", "B");
            use(s, r, p);
            var read = Scene.Read(s.Pack());
            Assert.Equal(Scene.StudioFormat, read.Format);
            Assert.True(kept(read));
            Assert.Equal(s.Pack(), read.Pack());
        }
        Check((s, r, p) => Attach(s, r, p[1], p[0].Id), s => s.ParentOf(s.Props[1]) == s.Props[0]);
        Check((s, _, p) => p[0].Hidden = true, s => s.IsHidden(s.Props[0]));
        Check((s, _, p) => p[0].Locked = true, s => s.IsLocked(s.Props[0]));
        Check((s, _, p) => s.SetGroup(p[0], new() { Name = "Folder", Hidden = true }), s => s.IsHidden(s.Props[0]) && s.Groups![0].Name == "Folder");
    }

    [Fact]
    public void BrokenTreesAreRejected()
    {
        void Bad(Action<Scene, Prop[]> spoil)
        {
            var (s, _, p) = Make("A", "B");
            spoil(s, p);
            string json = JsonSerializer.Serialize(s, Scene.Options);
            Assert.Throws<InvalidDataException>(() => Scene.Read(json));
        }
        Bad((_, p) => { p[0].Parent = p[1].Id; p[1].Parent = p[0].Id; });
        Bad((_, p) => p[0].Parent = p[0].Id);
        Bad((_, p) => p[0].Parent = Guid.NewGuid().ToString("N"));
        Bad((s, p) => { s.Format = 5; p[0].Parent = "nothing"; });
        Bad((_, p) => p[0].Group = "nothing");
        Bad((s, _) => s.Groups = [new() { Name = " " }]);
        Bad((s, _) => s.Groups = [new() { Id = "x" }, new() { Id = "x" }]);
        Bad((_, p) => p[1].Id = p[0].Id);
    }

    // ---- No-mouse instructions ----

    [Fact]
    public void ObjectsAreAddedMovedAndRemovedByName()
    {
        var s = Run("object add cube as Toy box at 1 0 2", "object add sphere", "object move Toy box by 0 0.5 0", "object turn toy-box 0 45 0", "object scale Toy box 2", "object rename Sphere to Ball to throw");
        var box = Named(s, "Toy box");
        Assert.Equal(new V(1, .5f, 2), s.Scene.Move(box.Id));
        Assert.Equal(45, s.Scene.Get($"r/{box.Id}/y")); Assert.Equal(new V(2), s.Scene.Scale(box.Id));
        s.Run("object scale Ball to throw 1 2 3");
        Assert.Equal(new V(1, 2, 3), s.Scene.Scale(Named(s, "Ball to throw").Id));
        // Added last, so it is the picked object.
        s.Run("object move 3 0 0");
        Assert.Equal(3, s.Scene.Move(Named(s, "Ball to throw").Id).X);
        s.Run("object delete Toy box");
        Assert.Single(s.Scene.Props);
        s.Run("undo");
        Assert.Equal(new V(1, .5f, 2), s.Scene.Move(Named(s, "Toy box").Id));
    }

    [Fact]
    public void RepeatedNamesAskForANumber()
    {
        var s = Run("object add cube as Crate", "object add cube as Crate", "object add cube as Crate 2");
        string message = Refused(s, "object move Crate 1 0 0");
        Assert.Contains("2 objects", message); Assert.Contains("number 1, number 2", message);
        s.Run("object move number 2 1 0 0");
        Assert.Equal([0, 1, 0], s.Scene.Props.Select(p => s.Scene.Move(p.Id).X));
        s.Run("object move Crate 2 5 0 0");
        Assert.Equal(5, s.Scene.Move(s.Scene.Props[2].Id).X);
        Assert.Contains("no object called \"Barrel\"", Refused(s, "object hide Barrel"));
        Assert.Contains("no object called \"number 9\"", Refused(s, "object hide number 9"));
    }

    [Fact]
    public void AttachFindsWhichToJoinsTheNames()
    {
        var s = Run("object add cube as Road to town", "object add cube as Sign");
        s.Run("object attach Sign to Road to town");
        Assert.Equal(Named(s, "Road to town"), s.Scene.ParentOf(Named(s, "Sign")));
        s.Run("object detach Sign");
        s.Run("object attach Road to town to Sign");
        Assert.Equal(Named(s, "Sign"), s.Scene.ParentOf(Named(s, "Road to town")));
        Assert.Contains("already attached", Refused(s, "object attach Sign to Road to town"));
        // Splitting at either word would fit now.
        s.Run("object add cube as Road"); s.Run("object add cube as town to Sign");
        Assert.Contains("more than one way", Refused(s, "object attach Road to town to Sign"));
    }

    [Fact]
    public void AnObjectCanBeAttachedToAJoint()
    {
        var s = Run("new Mira", "object add cone as Hat at 0 1.7 0");
        var before = s.Rig.Posed[Named(s, "Hat").Id];
        s.Run("object attach Hat to head");
        Close(before, s.Rig.Posed[Named(s, "Hat").Id]);
        s.Run("turn head 0 0 40");
        Assert.True(V.Distance(before[0], s.Rig.Posed[Named(s, "Hat").Id][0]) > .01f);
        s.Run("object add cube as head");
        Assert.Contains("both a joint and an object", Refused(s, "object attach Hat to head"));
        s.Run("object detach Hat"); s.Run("object attach Hat to joint head");
        Assert.Equal("head", Named(s, "Hat").Parent);
    }

    [Fact]
    public void MeshEditsWorkOnTheSelectedObject()
    {
        var s = Run("prop cube", "prop sphere", "prop cone");
        int Faces(int i) => s.Scene.Props[i].Faces.Count;
        int cube = Faces(0), sphere = Faces(1), cone = Faces(2);
        s.Run("extrude-faces 0.1 0 0");
        Assert.True(Faces(2) > cone, "The last object is edited when none was selected");
        s.Run("undo"); s.Run("object select Cube"); s.Run("extrude-faces 0.1 0 0");
        Assert.True(Faces(0) > cube); Assert.Equal((sphere, cone), (Faces(1), Faces(2)));
        s.Run("undo"); s.Run("extrude-faces 0.1 0 0");
        Assert.True(Faces(0) > cube, "The selection survives undo");
        // Something newly added is edited next, as before; taking it back returns to the selection.
        s.Run("undo"); s.Run("prop plane"); s.Run("extrude-faces 0.1 0 0");
        Assert.True(Faces(3) > 1); Assert.Equal(cube, Faces(0));
        s.Run("undo 2"); s.Run("extrude-faces 0.1 0 0");
        Assert.True(Faces(0) > cube);
        // Deleting the selected object falls back, and undo brings it back selected.
        s.Run("undo"); s.Run("object delete Cube"); s.Run("undo"); s.Run("extrude-faces 0.1 0 0");
        Assert.True(Faces(0) > cube); Assert.Equal((sphere, cone), (Faces(1), Faces(2)));
    }

    [Fact]
    public void LockedAndHiddenObjectsAreNotEdited()
    {
        var s = Run("object add cube as Crate", "object add cube as Lid", "object attach Lid to Crate", "object group Crate into Boxes", "object lock group Boxes");
        foreach (string line in new[] { "object move Lid 1 0 0", "object rename Crate to X", "object delete Crate", "object detach Lid", "object ungroup Crate", "object group Crate into Other", "object duplicate Crate", "mirror-x", "object unlock Lid", "object rename group Boxes to X", "color Crate #112233" })
            Assert.Contains("locked", Refused(s, line));
        s.Run("object unlock Boxes"); s.Run("object move Lid 1 0 0");
        s.Run("object hide Crate");
        Assert.Contains("hidden because", Refused(s, "object show Lid"));
        s.Run("object select Lid");
        Assert.Contains("Show it", Refused(s, "mirror-x"));
        s.Run("object show Crate"); s.Run("mirror-x");
        s.Run("object ungroup Boxes");
        Assert.Null(s.Scene.Groups);
    }

    [Fact]
    public void MovingInAnAnimationKeepsTheOtherFrames()
    {
        var s = Run("object add cube as Door", "object move Door 1 0 0", "object add cube as Post", "key 0", "key 48", "frame 48", "object move Post 0 3 0", "frame 0");
        Assert.Equal(0, s.Scene.Move(Named(s, "Post").Id).Y); Assert.Equal(1, s.Scene.Move(Named(s, "Door").Id).X);
        s.Run("frame 24");
        Assert.Equal(1.5f, s.Scene.Move(Named(s, "Post").Id).Y, .0001f);
        s.Run("object add cube as Late at 7 0 0");
        foreach (int f in new[] { 0, 24, 48 }) { s.Run("frame " + f); Assert.Equal(7, s.Scene.Move(Named(s, "Late").Id).X); }
        // Resting at a spot no key mentions yet: the first new key must not pull the others to the origin.
        var (q, r, p) = Make("Loose");
        q.Key(0); q.Key(48); Set(q, "t", p[0], 5, 0, 0);
        var t = new Session { Scene = q, Rig = r };
        t.Run("frame 48"); t.Run("object move Loose 6 0 0"); t.Run("frame 0");
        Assert.Equal(5, q.Move(p[0].Id).X);
    }

    [Fact]
    public void ListShowsTheTreeOnlyWhenItSaysSomething()
    {
        var s = Run("prop cube", "list");
        Assert.DoesNotContain(s.Log, l => l.StartsWith("Objects"));
        foreach (string line in new[] { "object add cube as Lid", "object attach Lid to Cube", "object group Cube into Boxes", "object hide Lid", "object lock Boxes" }) s.Run(line);
        s.Log.Clear(); s.Run("list");
        Assert.Contains("Objects (2):", s.Log);
        Assert.Contains("  Group Boxes (locked)", s.Log); Assert.Contains("    1. Cube", s.Log); Assert.Contains("      2. Lid (selected, hidden)", s.Log);
        Assert.Contains("Objects (2):", Run("prop cube", "prop cube", "list").Log);
    }

    [Theory]
    [InlineData("object")]
    [InlineData("object polish Crate")]
    [InlineData("object add blob")]
    [InlineData("object add cube Crate")]
    [InlineData("object move Crate 1 2")]
    [InlineData("object scale Crate 0")]
    [InlineData("object scale Crate -1")]
    [InlineData("object turn Crate 0 270 0")]
    [InlineData("object move Crate 1 2 1e9")]
    [InlineData("object attach Crate")]
    [InlineData("object attach Crate to Moon")]
    [InlineData("object group Crate Boxes")]
    [InlineData("object ungroup group Boxes")]
    [InlineData("object rename Crate to")]
    public void WrongInstructionsChangeNothing(string line)
    {
        var s = Run("object add cube as Crate");
        Refused(s, line);
        s.Run("undo 2");
        Assert.Throws<InvalidOperationException>(() => s.Run("undo"));
    }

    [Fact]
    public void FittingAFigureMindsAttachedObjectsAndOtherClips()
    {
        var s = Run("figure", "object add cube as Hat", "object attach Hat to number 1");
        Assert.Contains("Detach it first", Refused(s, "fit"));
        s.Run("object detach Hat");
        var body = s.Scene.Props[0];
        s.Scene.NewClip("Moved"); Set(s.Scene, "t", body, 1, 0, 0); s.Scene.UseClip("Take 01");
        Assert.Equal(M.Identity, s.Scene.Local(body.Id, default));
        Assert.Contains("before moving", Refused(s, "fit"));
        s.Scene.DeleteClip("Moved"); s.Run("fit");
        Assert.NotNull(s.Scene.Props[0].Skin);
    }

    [Fact]
    public void ACopyOfAnUnmovedObjectStaysPutWhenSomethingElseIsKeyed()
    {
        var s = Run("prop cube", "object add cube as Other", "key 0", "key 24", "object duplicate Cube", "frame 24", "object move Other 0 0 3");
        var copy = s.Scene.Props[^1];
        foreach (int f in new[] { 0, 12, 24 }) { s.Run("frame " + f); Assert.Equal(.22f, s.Scene.Move(copy.Id).X, 4); }
    }

    [Fact]
    public void TransferringWeightsKeepsTheGroupItHadThroughItsParent()
    {
        var s = Run("new Mira", "object add cube as T", "object add cube as L", "object group T into G", "object attach L to T", "weight-transfer");
        Assert.NotNull(Named(s, "L").Skin);
        Assert.Equal("G", s.Scene.GroupOf(Named(s, "L"))?.Name);
    }

    [Fact]
    public void LockedGroupsAndHiddenThingsAreRespected()
    {
        var s = Run("object add cube as T", "object add cube as L", "object group T into G", "object lock group G");
        Assert.Contains("locked group", Refused(s, "object attach L to T"));
        s.Run("object unlock group G"); s.Run("object hide T"); s.Log.Clear(); s.Run("object attach L to T");
        Assert.Contains("which is hidden", Assert.Single(s.Log));
        s.Run("object show T");
        Assert.Contains("group menu", Refused(s, "object group T into No group"));
        var figure = Run("figure", "object hide number 1");
        Assert.Contains("Show it before", Refused(figure, "shape jaw 0.5"));
    }
}
