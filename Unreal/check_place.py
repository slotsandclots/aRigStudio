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
    def __init__(self, name, box, hulls):
        self.name, self.box, self.hulls, self.setup = name, box, hulls, {}
        self.nanite = Settings(enabled=True)

    def get_name(self):
        return self.name

    def get_bounding_box(self):
        return types.SimpleNamespace(**{k: types.SimpleNamespace(x=v[0], y=v[1], z=v[2]) for k, v in zip(("min", "max"), self.box)})

    def get_editor_property(self, name):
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


def pretend(layout, way, collision=True):
    """A stand-in for the unreal module whose importer turns files the given way."""
    assets, level = {}, []
    boxes = {p["file"]: place.box_of(way, p["low"], p["high"]) for p in layout["pieces"]}

    def run(tasks):
        for task in tasks:
            assert os.path.isabs(task.filename) and os.path.isfile(task.filename)
            file = "pieces/" + os.path.basename(task.filename)
            name = os.path.basename(file)[:-4]
            hulls = next((p["collision"] for p in layout["pieces"] if p["file"] == file), 0) if collision else 0
            path = f"{task.destination_path}/{name}"
            task.imported_object_paths = [path]
            # A glass half that an earlier version of the piece had and this one doesn't.
            assets[path + "_glass"] = "left over"
            assets[path] = Mesh(name, boxes.get(file, ((0, 0, 0), (1, 1, 1))), hulls)

    class Progress:
        def __enter__(self):
            return types.SimpleNamespace(make_dialog=lambda on: None, should_cancel=lambda: False, enter_progress_frame=lambda n, what: None)

        def __exit__(self, *_):
            pass

    def spawn(mesh, at, turn):
        level.append(Actor(mesh, at, turn))
        return level[-1]

    editor = types.SimpleNamespace(get_simple_collision_count=lambda m: 0, get_convex_collision_count=lambda m: m.hulls,
                                   get_nanite_settings=lambda m: Settings(m.nanite), set_nanite_settings=lambda m, s, apply: setattr(m, "nanite", s))
    actors = types.SimpleNamespace(get_all_level_actors=lambda: list(level), destroy_actor=level.remove, spawn_actor_from_object=spawn)
    fake = types.SimpleNamespace(
        AssetImportTask=Task, StaticMesh=Mesh, StaticMeshEditorSubsystem=editor, EditorActorSubsystem=actors,
        get_editor_subsystem=lambda kind: kind, ScopedSlowTask=lambda n, what: Progress(), ScopedEditorTransaction=lambda what: contextlib.nullcontext(),
        AssetToolsHelpers=types.SimpleNamespace(get_asset_tools=lambda: types.SimpleNamespace(import_asset_tasks=run)),
        EditorAssetLibrary=types.SimpleNamespace(load_asset=assets.get,
                                                 save_directory=lambda *_, **__: None),
        CollisionTraceFlag=types.SimpleNamespace(CTF_USE_COMPLEX_AS_SIMPLE="surface"),
        Vector=lambda *v: v, Quat=lambda *q: types.SimpleNamespace(rotator=lambda: q), log=print, log_warning=print)
    return fake, level, assets


def check_build(folder):
    layout = place.read_layout(folder)
    for name, way in place.WAYS.items():
        fake, level, assets = pretend(layout, way)
        someone_elses = Actor(None, (0, 0, 0), None)
        level.append(someone_elses)
        for _ in range(2):  # The second run replaces the first.
            place.build(fake, folder)
            assert len(level) == 1 + len(layout["instances"]) + bool(layout.get("ground")), len(level)
        assert someone_elses in level
        placed = {a.label: a for a in level[1:]}
        turned = [p for p in layout["pieces"] if place.way_off(way, [p], {p["id"]: place.box_of(place.WAYS["front along +Y"], p["low"], p["high"])}) > 1]
        assert turned or name == "front along +Y", "The place needs a piece that is not the same both ways round."
        for one in layout["instances"]:
            assert max(abs(a - b) for a, b in zip(placed[one["name"]].at, place.place_of(way, one["at"]))) < 1e-6
        for path, mesh in assets.items():
            if mesh == "left over":
                continue
            assert mesh.nanite["enabled"] != path.endswith("/ground")
            assert (mesh.setup == {"collision_trace_flag": "surface"}) == path.endswith("/ground")
    # Without the simple shapes, each piece that should have some is solid where it is drawn.
    fake, _, assets = pretend(layout, way, collision=False)
    place.build(fake, folder)
    assert all(m.setup for m in assets.values() if m != "left over")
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


def sample(folder):
    os.makedirs(os.path.join(folder, "pieces"))
    for name in ("box", "post", "ground"):
        open(os.path.join(folder, "pieces", name + ".glb"), "wb").close()
    half = math.sqrt(0.5)
    layout = {"format": place.FORMAT, "name": "Test yard",
              "pieces": [{"id": "box", "file": "pieces/box.glb", "mesh": "box", "low": [-1, 0, -0.2], "high": [1, 1, 0.5], "collision": 1},
                         {"id": "post", "file": "pieces/post.glb", "mesh": "post", "low": [-0.1, 0, -0.1], "high": [0.1, 2, 0.1], "collision": 1}],
              "instances": [{"piece": "box", "name": "Box", "at": [1, 0, 2], "quaternion": [0, half, 0, half], "scale": 1},
                            {"piece": "box", "name": "Box 2", "at": [-3, 0.5, 2], "quaternion": [0, 0, 0, 1], "scale": 2},
                            {"piece": "post", "name": "Post", "at": [0, 0, 0], "quaternion": [0, 0, 0, 1], "scale": 1}],
              "ground": {"file": "pieces/ground.glb"}}
    with open(os.path.join(folder, "layout.json"), "w", encoding="utf-8") as file:
        json.dump(layout, file)


if __name__ == "__main__":
    check_turns()
    with tempfile.TemporaryDirectory() as made:
        sample(os.path.join(made, "yard"))
        check_build(os.path.join(made, "yard"))
    for given in sys.argv[1:]:
        check_build(os.path.abspath(given))
    print("place_in_unreal.py places everything where the layout says.")
