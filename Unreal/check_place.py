# Checks place_in_unreal.py without Unreal, against a stand-in for the parts of Unreal it uses:
#
#   python3 Unreal/check_place.py [a folder made by "build-place ... for unreal"]
#
# This proves the arithmetic and the order of the steps. Only a real import proves that Unreal's own
# functions do what the stand-in pretends (Docs/ImportTests.md).

import contextlib
import json
import math
import os
import random
import sys
import tempfile
import types

sys.dont_write_bytecode = True
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import place_in_unreal as place  # noqa: E402


def rotate(q, v):
    """The usual quaternion formula, which Unreal shares."""
    x, y, z, w = q

    def cross(a, b):
        return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])
    t = tuple(2 * c for c in cross((x, y, z), v))
    u = cross((x, y, z), t)
    return tuple(v[i] + w * t[i] + u[i] for i in range(3))


def check_turns():
    chance = random.Random(4)
    for way in place.WAYS.values():
        for _ in range(500):
            q = [chance.gauss(0, 1) for _ in range(4)]
            size = math.sqrt(sum(c * c for c in q))
            q = [c / size for c in q]
            point, at = ([chance.uniform(-5, 5) for _ in range(3)] for _ in range(2))
            # Turning and moving in the file, then going over to Unreal, has to end in the same spot
            # as going over first and turning and moving there.
            wanted = place.place_of(way, [a + b for a, b in zip(rotate(q, point), at)])
            inside = rotate(place.quaternion_of(way, q), place.place_of(way, point))
            got = [a + b for a, b in zip(inside, place.place_of(way, at))]
            assert max(abs(a - b) for a, b in zip(wanted, got)) < 1e-6, (wanted, got)


class Settings(dict):
    get_editor_property = dict.__getitem__
    set_editor_property = dict.__setitem__


class Task(types.SimpleNamespace):
    def get_editor_property(self, name):
        return getattr(self, name)


class Mesh:
    """slots holds [name, material], and each LOD is a list with the slot that each section uses."""

    def __init__(self, name, box, hulls, slots=("paint",)):
        self.name, self.box, self.hulls, self.setup = name, box, hulls, {}
        self.nanite = Settings(enabled=True)
        # Every file brings its own copies of the materials, so no two are the same one.
        self.slots = [[slot, types.SimpleNamespace(slot=slot, file=name)] for slot in slots]
        self.lods, self.screens = [list(range(len(slots)))], [1.0]

    def get_material(self, i):
        return self.slots[i][1]

    def set_material(self, i, material):
        self.slots[i][1] = material

    def get_num_sections(self, lod):
        return len(self.lods[lod])

    def get_bounds(self):
        return types.SimpleNamespace(sphere_radius=math.dist(*self.box) / 2)

    def get_name(self):
        return self.name

    def get_bounding_box(self):
        return types.SimpleNamespace(**{k: types.SimpleNamespace(x=v[0], y=v[1], z=v[2]) for k, v in zip(("min", "max"), self.box)})

    def get_editor_property(self, name):
        if name == "static_materials":
            return [Settings(material_slot_name=slot, material_interface=material) for slot, material in self.slots]
        assert name == "body_setup"
        return types.SimpleNamespace(set_editor_property=self.setup.__setitem__)

    def modify(self):
        pass


class Actor:
    def __init__(self, mesh, at, q):
        self.mesh, self.at, self.q, self.tags = mesh, at, q, []
        self.set_actor_scale3d = lambda s: setattr(self, "scale", s[0])
        self.set_actor_label = lambda label: setattr(self, "label", label)
        self.set_folder_path = lambda path: setattr(self, "folder", path)

    def actor_has_tag(self, tag):
        return tag in self.tags


def pretend(layout, way, collision=True, broken=(), without=(), refuse=False, leave=False):
    """A stand-in for the unreal module whose importer turns files the given way.

    broken lists files that import nothing, and without the functions this Unreal does not have.
    With refuse it turns every LOD down, and with leave it can't delete folders.
    """
    assets, level, warned = {}, [], []
    boxes = {file: place.box_of(way, p["low"], p["high"]) for p in layout["pieces"] for file in [p["file"], *(lod["file"] for lod in p.get("lods", []))]}
    slots = {file: p.get("slots", ["paint"]) for p in layout["pieces"] for file in [p["file"], *(lod["file"] for lod in p.get("lods", []))]}

    def run(tasks):
        for task in tasks:
            assert os.path.isabs(task.filename) and os.path.isfile(task.filename)
            file = "pieces/" + os.path.basename(task.filename)
            name = os.path.basename(file)[:-4]
            hulls = next((p["collision"] for p in layout["pieces"] if p["file"] == file), 0) if collision else 0
            path = f"{task.destination_path}/{name}"
            task.imported_object_paths = []
            if file in broken:
                continue
            old = assets.get(path)
            for half in ("", "_glass"):
                if half and not any(p.get("glass") and name.startswith(p["id"]) for p in layout["pieces"]):
                    # A glass half that an earlier version of the piece had and this one doesn't.
                    if task.replace_existing:
                        assets[path + half] = "left over"
                    continue
                # The pane is thinner than the piece, so Unreal gives it a smaller ball.
                low, high = boxes.get(file, ((0, 0, 0), (1, 1, 1)))
                mesh = Mesh(name + half, (low, tuple((a + b) / 2 for a, b in zip(low, high))) if half else (low, high), 0 if half else hulls,
                            ["glass"] if half else slots.get(file, ["paint"]))
                task.imported_object_paths.append(path + half)
                if half == "" and old is not None:
                    # Imported over itself, a mesh keeps the LODs it had.
                    mesh.lods, mesh.screens = mesh.lods + old.lods[1:], old.screens
                assets[path + half] = mesh

    class Progress:
        def __enter__(self):
            return types.SimpleNamespace(make_dialog=lambda on: None, should_cancel=lambda: False, enter_progress_frame=lambda n, what: None)

        def __exit__(self, *_):
            pass

    def spawn(mesh, at, turn):
        level.append(Actor(mesh, at, turn))
        return level[-1]

    def set_lod(mesh, index, light, source, reuse):
        """As the documentation tells it: joins slots with the very same material, and adds the others."""
        if refuse:
            return -1
        assert index == len(mesh.lods) and source == 0 and reuse
        sections = []
        for slot in light.lods[0]:
            material = light.slots[slot][1]
            match = next((i for i, (_, one) in enumerate(mesh.slots) if one is material), None)
            if match is None:
                match = len(mesh.slots)
                mesh.slots.append([light.slots[slot][0], material])
            sections.append(match)
        mesh.lods.append(sections)
        return index

    def set_screens(mesh, sizes):
        assert len(sizes) == len(mesh.lods) and all(a > b > 0 for a, b in zip(sizes, sizes[1:])), sizes
        mesh.screens = sizes
        return True

    def delete(path):
        assert "/" + place.PARTS + "/" in path
        if not leave:
            del assets[path]
        return not leave

    lods = dict(get_lod_count=lambda m: len(m.lods), remove_lods=lambda m: m.lods.__delitem__(slice(1, None)) or True,
                set_lod_from_static_mesh=set_lod, set_lod_screen_sizes=set_screens,
                get_lod_material_slot=lambda m, lod, section: m.lods[lod][section],
                set_lod_material_slot=lambda m, slot, lod, section: m.lods[lod].__setitem__(section, slot))
    editor = types.SimpleNamespace(**{k: v for k, v in lods.items() if k not in without}, get_simple_collision_count=lambda m: 0, get_convex_collision_count=lambda m: m.hulls,
                                   get_nanite_settings=lambda m: Settings(m.nanite), set_nanite_settings=lambda m, s, apply: setattr(m, "nanite", s))
    actors = types.SimpleNamespace(get_all_level_actors=lambda: list(level), destroy_actor=level.remove, spawn_actor_from_object=spawn)
    fake = types.SimpleNamespace(
        AssetImportTask=Task, StaticMesh=Mesh, StaticMeshEditorSubsystem=editor, EditorActorSubsystem=actors,
        get_editor_subsystem=lambda kind: kind, ScopedSlowTask=lambda n, what: Progress(), ScopedEditorTransaction=lambda what: contextlib.nullcontext(),
        AssetToolsHelpers=types.SimpleNamespace(get_asset_tools=lambda: types.SimpleNamespace(import_asset_tasks=run)),
        EditorAssetLibrary=types.SimpleNamespace(load_asset=assets.get, delete_asset=delete,
                                                 does_directory_exist=lambda folder: any(p.startswith(folder + "/") for p in assets),
                                                 save_directory=lambda *_, **__: None),
        CollisionTraceFlag=types.SimpleNamespace(CTF_USE_COMPLEX_AS_SIMPLE="surface"),
        Vector=lambda *v: v, Quat=lambda *q: types.SimpleNamespace(rotator=lambda: q), log=print, log_warning=warned.append)
    fake.warned = warned
    return fake, level, assets


def check_build(folder, uneven=False):
    """uneven says that a piece looks different from the front and the side, so both ways can be told apart."""
    layout = place.read_layout(folder)
    seen_through = [p["id"] for p in layout["pieces"] if p.get("glass")]
    all_glass = [p["id"] for p in layout["pieces"] if p.get("mesh") in p.get("seeThrough", ())]
    panes = sum(one["piece"] in seen_through for one in layout["instances"])
    for name, way in place.WAYS.items():
        fake, level, assets = pretend(layout, way)
        someone_elses = Actor(None, (0, 0, 0), None)
        level.append(someone_elses)
        for _ in range(2):  # The second run replaces the first.
            place.build(fake, folder)
            assert len(level) == 1 + len(layout["instances"]) + panes + bool(layout.get("ground")), len(level)
        assert someone_elses in level
        placed = {a.label: a for a in level[1:]}
        turned = [p for p in layout["pieces"] if place.way_off(way, [p], {p["id"]: place.box_of(place.WAYS["front along +Y"], p["low"], p["high"])}) > 1]
        assert turned or not uneven or name == "front along +Y", "The place needs a piece that is not the same both ways round."
        for one in layout["instances"]:
            assert max(abs(a - b) for a, b in zip(placed[one["name"]].at, place.place_of(way, one["at"]))) < 1e-6
        for path, mesh in assets.items():
            if mesh == "left over":
                continue
            assert mesh.nanite["enabled"] != (path.endswith(("/ground", "_glass")) or path.endswith(tuple("/" + key for key in all_glass)))
            assert (mesh.setup == {"collision_trace_flag": "surface"}) == path.endswith("/ground")
    # Without the simple shapes, each piece that should have some is solid where it is drawn.
    fake, _, assets = pretend(layout, way, collision=False)
    place.build(fake, folder)
    assert all(m.setup for path, m in assets.items() if m != "left over" and not path.endswith("_glass"))
    # Pieces of the wrong size stop it before the level changes.
    broken = json.loads(json.dumps(layout))
    for piece in broken["pieces"]:
        piece["high"] = [v * 100 for v in piece["high"]]
    fake, level, _ = pretend(broken, way)
    try:
        place.build(fake, folder)
    except RuntimeError as problem:
        assert "nothing was placed" in str(problem) and not level
    else:
        raise AssertionError("A place at the wrong size was accepted.")


def check_lods(folder):
    layout = place.read_layout(folder)
    way = place.WAYS["front along +Y"]
    detailed = [p for p in layout["pieces"] if p.get("lods")]
    if not detailed:
        return

    def full(assets, piece):
        path = next(p for p in assets if p.endswith("/" + piece["id"]))
        return [mesh for mesh in (assets[path], assets.get(path + "_glass", "left over")) if mesh != "left over"]

    fake, level, assets = pretend(layout, way)
    for _ in range(2):  # Again over the first: neither doubled nor left behind.
        place.build(fake, folder)
        assert not fake.warned, fake.warned
        assert not any(place.PARTS in path for path in assets), "The imported lighter versions were left in the project."
        for piece in layout["pieces"]:
            lods, meshes = piece.get("lods", []), full(assets, piece)
            distances = []
            for mesh in meshes:
                assert len(mesh.lods) == 1 + len(lods)
                # Every section of every version has a material of the full mesh, the one with its own name.
                assert all(material.file == mesh.name and material.slot == slot for slot, material in mesh.slots)
                assert all(sections == mesh.lods[0] for sections in mesh.lods)
                if lods:
                    distances.append([mesh.get_bounds().sphere_radius / size for size in mesh.screens[1:]])
            # Both halves change at the same distance.
            assert all(math.isclose(a, b) for one in distances for a, b in zip(one, distances[0]))
            assert meshes[0].hulls == piece["collision"] and not meshes[0].setup
    placed = len(level)

    # A rebuild that drops a level, or all of them, takes them off again.
    fewer = json.loads(json.dumps(layout))
    for piece in fewer["pieces"]:
        piece.pop("lods", None)
    reading, place.read_layout = place.read_layout, lambda _: fewer
    try:
        place.build(fake, folder)
    finally:
        place.read_layout = reading
    assert all(len(mesh.lods) == 1 for piece in layout["pieces"] for mesh in full(assets, piece))

    # Whatever goes wrong with them, the place is built with the full versions and says so once.
    last = detailed[-1]["lods"][-1]["file"]
    for trouble, hurt in (({"broken": [last]}, detailed[-1:]), ({"refuse": True}, detailed), ({"without": ["set_lod_from_static_mesh"]}, detailed)):
        fake, level, assets = pretend(layout, way, **trouble)
        place.build(fake, folder)
        assert len(level) == placed and len(fake.warned) == 1 and "far away" in fake.warned[0], fake.warned
        assert "without" in trouble or all(p["id"] in fake.warned[0] for p in hurt)
        for piece in detailed:
            assert all(len(mesh.lods) == (1 if piece in hurt else 1 + len(piece["lods"])) for mesh in full(assets, piece))
        assert not any(place.PARTS in path for path in assets)
    # Without the two functions that only check, it still works.
    fake, _, assets = pretend(layout, way, without=["get_lod_material_slot", "set_lod_material_slot"])
    place.build(fake, folder)
    assert not fake.warned and all(len(full(assets, p)[0].lods) == 1 + len(p["lods"]) for p in detailed)
    # A folder that can't be deleted is mentioned.
    fake, _, _ = pretend(layout, way, leave=True)
    place.build(fake, folder)
    assert len(fake.warned) == 1 and place.PARTS in fake.warned[0]


def sample(folder):
    os.makedirs(os.path.join(folder, "pieces"))
    for name in ("box", "box-lod1", "box-lod2", "post", "post-lod1", "bowl", "bowl-lod1", "pane", "ground"):
        open(os.path.join(folder, "pieces", name + ".glb"), "wb").close()
    half = math.sqrt(0.5)
    layout = {"format": place.FORMAT, "name": "Test yard",
              "pieces": [{"id": "box", "file": "pieces/box.glb", "mesh": "box", "low": [-1, 0, -0.2], "high": [1, 1, 0.5], "collision": 1,
                          "slots": ["wood", "iron", "red"], "glass": True,
                          "lods": [{"file": "pieces/box-lod1.glb", "triangles": 300, "error": 0.01, "screen": 0.21}, {"file": "pieces/box-lod2.glb", "triangles": 90, "error": 0.04, "screen": 0.05}]},
                         {"id": "post", "file": "pieces/post.glb", "mesh": "post", "low": [-0.1, 0, -0.1], "high": [0.1, 2, 0.1], "collision": 1,
                          "lods": [{"file": "pieces/post-lod1.glb", "triangles": 60, "error": 0.02, "screen": 0.09}]},
                         # Nothing but glass, with a lighter version and without.
                         {"id": "bowl", "file": "pieces/bowl.glb", "mesh": "bowl", "low": [-0.2, 0, -0.2], "high": [0.2, 0.2, 0.2], "collision": 1, "seeThrough": ["bowl"],
                          "lods": [{"file": "pieces/bowl-lod1.glb", "triangles": 60, "error": 0.002, "screen": 0.2}]},
                         {"id": "pane", "file": "pieces/pane.glb", "mesh": "pane", "low": [-0.5, 0, -0.1], "high": [0.5, 1, 0.1], "collision": 1, "seeThrough": ["pane"]}],
              "instances": [{"piece": "box", "name": "Box", "at": [1, 0, 2], "quaternion": [0, half, 0, half], "scale": 1},
                            {"piece": "box", "name": "Box 2", "at": [-3, 0.5, 2], "quaternion": [0, 0, 0, 1], "scale": 2},
                            {"piece": "post", "name": "Post", "at": [0, 0, 0], "quaternion": [0, 0, 0, 1], "scale": 1}],
              "ground": {"file": "pieces/ground.glb"}}
    with open(os.path.join(folder, "layout.json"), "w", encoding="utf-8") as file:
        json.dump(layout, file)


def check_ownership(root):
    a, b = (os.path.join(root, n) for n in ("first", "second"))
    sample(a)
    sample(b)
    layout = place.read_layout(a)
    assert place.place_identity(layout, a) != place.place_identity(layout, b)
    fake, level, assets = pretend(layout, place.WAYS["front along +Y"])
    for folder, key in ((a, "a" * 32), (b, "b" * 32)):
        layout["placeId"] = key
        with open(os.path.join(folder, "layout.json"), "w", encoding="utf-8") as file:
            json.dump(layout, file)
    unrelated = "/Game/aRigStudio/Place_" + "a" * 32 + "/" + place.PARTS + "/mine"
    assets[unrelated] = "mine"
    place.build(fake, a)
    original = list(level)
    first = dict(assets)
    place.build(fake, b)
    assert len(level) == 2 * len(original) and all(actor in level for actor in original)
    assert all(assets[path] is mesh for path, mesh in first.items())
    other = level[len(original):]
    place.build(fake, a)
    assert len(level) == 2 * len(original) and all(actor in level for actor in other)
    assert all(actor not in level for actor in original)
    assert assets[unrelated] == "mine"


def level_layout(folder):
    """Leaves only pieces that look the same both ways round."""
    path = os.path.join(folder, "layout.json")
    with open(path, encoding="utf-8") as file:
        layout = json.load(file)
    layout["pieces"] = [p for p in layout["pieces"] if p["id"] in ("post", "bowl")]
    layout["instances"] = [one for one in layout["instances"] if one["piece"] in ("post", "bowl")]
    with open(path, "w", encoding="utf-8") as file:
        json.dump(layout, file)


if __name__ == "__main__":
    check_turns()
    with tempfile.TemporaryDirectory() as made:
        check_ownership(made)
        sample(os.path.join(made, "yard"))
        check_build(os.path.join(made, "yard"), uneven=True)
        even = os.path.join(made, "even")
        sample(even)
        level_layout(even)
        check_build(even)
        check_lods(os.path.join(made, "yard"))
    for given in sys.argv[1:]:
        check_build(os.path.abspath(given))
        check_lods(os.path.abspath(given))
    print("place_in_unreal.py places everything where the layout says.")
