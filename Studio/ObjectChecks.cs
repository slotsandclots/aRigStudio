namespace Studio;

public partial class Editor
{
    partial void CheckObjectTree(Action<string> capture, Action<bool, string> require)
    {
        LoadScene(new() { Model = "Empty" }, null);
        void New(string shape, string name, V place, V size)
        {
            Add(Prop.Primitive(shape));
            var p = Current!;
            Change(() =>
            {
                p.Name = name;
                scene.Put(p, place);
                for (int i = 0; i < 3; i++) scene.Values["s/" + p.Id + "/" + "xyz"[i]] = size[i];
            });
        }
        bool Near(V[] a, V[] b) => a.Length == b.Length && a.Zip(b).All(v => V.Distance(v.First, v.Second) < 1e-4f);
        Prop Find(string name) => scene.Props.Single(p => p.Name == name);
        void Select(string name) { selected = Find(name).Id; ClearFace(); Switch("Model"); }
        // Where a click on the middle of an object lands.
        Point Middle(Prop p)
        {
            var v = View.Project(rig.World[p.Id].Translation);
            return new(v.X, v.Y);
        }

        const string stool = "Stool with a long name";
        New("Cube", "Table", new(0, .4f, 0), new(3, .3f, 3));
        New("Cylinder", "Lamp", new(.2f, .65f, 0), new(.4f, 1, .4f));
        New("Cone", "Shade", new(.2f, .95f, 0), new(1, .7f, 1));
        New("Sphere", "Ball", new(-1.2f, .2f, 0), V.One);
        New("Cube", stool, new(1.3f, .2f, 0), V.One);
        rig.Update(scene);
        var before = scene.Props.ToDictionary(p => p.Name, p => rig.Posed[p.Id]);
        AttachObject(Find("Shade"), Find("Lamp").Id);
        AttachObject(Find("Lamp"), Find("Table").Id);
        require(before.All(b => Near(b.Value, rig.Posed[Find(b.Key).Id])), "Attaching moved an object");
        GroupObject(Find("Table"), new() { Name = "Furniture" }); GroupObject(Find(stool), scene.Groups![0]);
        History(undo, redo);
        require(scene.GroupOf(Find(stool)) == null && scene.GroupOf(Find("Shade"))?.Name == "Furniture", "Undo grouping");
        History(redo, undo);
        ToggleLocked(Find("Ball")); ToggleHidden(Find(stool));
        Select("Lamp"); Camera(-.4f, .3f); Fit(); capture("object-tree");

        // The capture laid the window out, so clicks can be tried on it.
        require(View.Pick(Middle(Find("Ball"))).id == Find("Ball").Id && SayLocked(Middle(Find("Ball"))), "A locked object was clickable");
        require(!SayLocked(Middle(Find("Table"))), "An unlocked object was not clickable");
        require(View.Pick(Middle(Find(stool))).id != Find(stool).Id, "A hidden object was clickable");
        string open = scene.Pack();
        Select("Ball"); capture("object-locked");
        Switch("Sculpt"); require(!View.Sculpting, "A locked object could be sculpted");
        material = Find("Ball").Id; Switch("Materials");
        Select(stool); Switch("Sculpt"); require(!rig.Posed.ContainsKey(selected), "A hidden object was drawn for sculpting");
        Switch("Rig"); Switch("Model");
        require(scene.Pack() == open, "Looking at locked or hidden objects changed the project");

        Select("Table");
        Change(() => selected = scene.Duplicate(Current!).Id);
        require(scene.Props.Count == 8 && scene.ChildrenOf(Current!).Count == 1, "Duplicate left out what is attached");
        History(undo, redo);
        require(scene.Pack() == open, "Undo duplicate");
        Select("Table"); DeleteObject(Current!);
        require(scene.Props.Count == 4 && Find("Lamp").Parent == "" && Near(before["Lamp"], rig.Posed[Find("Lamp").Id]) && Near(before["Shade"], rig.Posed[Find("Shade").Id]), "Deleting a parent moved its children");
        History(undo, redo);
        require(scene.Pack() == open, "Undo delete");
        folded.Add(scene.Groups![0].Id); Refresh();
        require(Tree.Children.OfType<DockPanel>().Count() == 2, "A folded group still lists its objects");
        folded.Clear();

        var glb = Export.Glb(scene, rig);
        var names = JsonNode.Parse(glb.AsSpan(20, BitConverter.ToInt32(glb, 12)))!["nodes"]!.AsArray().Select(n => n!["name"]!.ToString()).ToArray();
        require(names.SequenceEqual(["Table", "Lamp", "Shade", "Ball"]), "Exported objects: " + string.Join(", ", names));
        Scene.Write("checks/Objects.glb", glb);
        scene.Save("checks/Objects.arig");
        LoadScene(Scene.Read(File.ReadAllText("checks/Objects.arig")), null);
        require(scene.Pack() == open, "Object tree round trip");
        LoadScene(new() { Model = "Empty" }, null);
    }
}
