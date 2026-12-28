# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 the aRigStudio authors.
#
# Checks that the collision build_prop.py makes with --collision is right, by building small
# test props and reading the saved GLB back. Run it after changing collision.py:
#
#   blender --background --factory-startup --python-exit-code 3 --python Blender/check_collision.py
#
# Add recipes after -- to check those too (formulas already worked out): -- some/recipe.json ...
# For every prop it checks that each hull is closed, convex and named for Unreal, that there are at
# most 32, and that they cover the prop's surface. The test props also list points that have to be
# empty, such as the middle of a doorway, and points that have to be solid. Ends with code 1 when
# something is wrong.

import json
import math
import os
import random
import struct
import sys
import tempfile

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

sys.dont_write_bytecode = True
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import build_prop  # noqa: E402

# How far, in metres, a prop's surface may be outside every hull. Parts left out on purpose (neon
# tubes, lettering, wires) make this larger on real props, so there it is only reported.
COVER = 0.05

WALL = {"name": "Wall", "shape": "box", "size": [4, 2.6, 0.12], "at": [0, 1.3, 0]}


def cut(size, at, **more):
    return dict({"shape": "box", "size": size, "at": at}, **more)


def door(x):
    return cut([0.9, 2.1, 0.3], [x, 1.0, 0])


# name, parts, points that must be empty, points that must be solid, how many hulls (or None), materials
CASES = [
    ("Wall with door", [dict(WALL, cuts=[door(0)])],
     [[0, 1, 0], [0.4, 0.05, 0.05], [-0.4, 2.0, 0]], [[1, 1, 0], [-1, 1, 0], [0, 2.3, 0]], 3, {}),
    ("Wall with window", [dict(WALL, cuts=[cut([1.4, 1.1, 0.3], [0.5, 1.45, 0])])],
     [[0.5, 1.45, 0], [-0.15, 0.95, 0], [1.15, 1.95, 0]], [[0.5, 0.4, 0], [0.5, 2.3, 0], [-1, 1.4, 0], [1.6, 1.4, 0]], 4, {}),
    ("Wall with glazed window", [dict(WALL, material="wall", cuts=[cut([1.4, 1.1, 0.3], [0.5, 1.45, 0])]),
                                 {"shape": "box", "size": [1.4, 1.1, 0.01], "at": [0.5, 1.45, 0], "material": "glass"}],
     [[0.5, 1.45, 0.04], [0.5, 1.45, -0.04]], [[0.5, 1.45, 0], [0.5, 0.4, 0]], 5, {"wall": {"color": "#888888"}, "glass": {"color": "#AACCDD", "clear": 0.8}}),
    ("Wall with two doors", [dict(WALL, cuts=[door(-1), door(1)])],
     [[-1, 1, 0], [1, 1, 0], [1.4, 0.05, 0]], [[0, 1, 0], [-1.8, 1, 0], [1.8, 1, 0], [1, 2.3, 0], [-1, 2.3, 0]], 5, {}),
    ("Wall with thirty windows", [{"shape": "box", "size": [12, 6, 0.2], "at": [0, 3, 0],
                                   "cuts": [cut([0.6, 0.9, 0.5], [-5.4, 0.8 + 1.8 * row, 0], repeat={"count": 10, "step": [1.2, 0, 0]}) for row in range(3)]}],
     [], [[0, 0.1, 0], [-5.9, 3, 0], [0, 5.9, 0]], None, {}),
    ("Table", [{"shape": "box", "size": [1.2, 0.04, 0.7], "at": [0, 0.73, 0], "bevel": 0.005},
               {"shape": "box", "size": [0.05, 0.71, 0.05], "at": [0.55, 0.355, 0.3], "mirror": "xz"}],
     [[0, 0.4, 0], [0, 0.6, 0.3], [0.45, 0.1, 0], [0.55, 0.3, 0]], [[0, 0.73, 0], [0.55, 0.3, 0.3], [-0.55, 0.3, -0.3]], 5, {}),
    ("Arch", [{"shape": "box", "size": [2.4, 2.8, 0.4], "at": [0, 1.4, 0],
               "cuts": [cut([1.4, 1.6, 1], [0, 0.7, 0]), {"shape": "cylinder", "axis": "z", "radius": 0.7, "length": 1, "at": [0, 1.5, 0]}]}],
     [[0, 1, 0], [0, 2.1, 0], [0.45, 1.95, 0], [-0.6, 0.1, 0.1]], [[1, 1, 0], [-1, 1, 0], [0, 2.5, 0], [0.62, 2.12, 0]], None, {}),
    ("Ring", [{"shape": "spin", "loop": True, "axis": "z", "at": [0, 1, 0], "profile": [[0.8, -0.1], [1.0, -0.1], [1.0, 0.1], [0.8, 0.1]]}],
     [[0, 1, 0], [0.5, 1.5, 0], [-0.7, 1, 0]], [[0.9, 1, 0], [0, 1.9, 0], [0, 0.1, 0]], None, {}),
    ("U-shaped rail", [{"shape": "sweep", "radius": 0.03, "bend": 0.2, "path": [[-0.6, 0, 0], [-0.6, 1.2, 0], [0.6, 1.2, 0], [0.6, 0, 0]]}],
     [[0, 0.6, 0], [0, 1.1, 0], [-0.45, 0.9, 0], [0, 0.05, 0]], [[-0.6, 0.5, 0], [0.6, 0.5, 0], [0, 1.2, 0]], None, {}),
    ("Ramp under steps", [{"shape": "box", "size": [1, 0.05, 0.2], "at": [0, 0.025, -0.1], "collision": "none"},
                          {"shape": "box", "size": [1, 0.1, 0.2], "at": [0, 0.05, -0.3], "collision": "none"},
                          {"shape": "hull", "points": [[-0.5, 0, 0], [0.5, 0, 0], [-0.5, 0, -0.4], [0.5, 0, -0.4], [-0.5, 0.1, -0.4], [0.5, 0.1, -0.4]], "collision": "only"}],
     [[0, 0.09, -0.21], [0, 0.04, -0.03]], [[0, 0.04, -0.2], [0, 0.08, -0.38]], 1, {}),
    ("Gable", [{"shape": "hull", "points": [[-2, 0, -0.1], [2, 0, -0.1], [0, 1.5, -0.1], [-2, 0, 0.1], [2, 0, 0.1], [0, 1.5, 0.1], [0, 0.5, 0]]}],
     [[1.5, 1, 0]], [[0, 1.3, 0], [1.5, 0.2, 0]], 1, {}),
    # The wall is turned 30 degrees about y and tipped 10 about x; its cut is turned the same way.
    ("Turned wall with cut", [{"shape": "box", "size": [3, 2, 0.2], "at": [1, 2, -1], "turn": [10, 30, 0],
                               "cuts": [cut([1, 1, 1], [1, 2, -1], turn=[10, 30, 0])]}],
     [[1, 2, -1], [1 + 0.4 * math.cos(math.radians(30)), 2, -1 - 0.4 * math.sin(math.radians(30))]],
     [[1 + 1.2 * math.cos(math.radians(30)), 2, -1 - 1.2 * math.sin(math.radians(30))]], 4, {}),
    ("Mirrored gates", [{"shape": "box", "size": [1.6, 2.4, 0.2], "at": [1.5, 1.2, 0], "turn": [0, 20, 0], "mirror": "x",
                         "cuts": [cut([0.8, 3.8, 1], [1.5, 0, 0], turn=[0, 20, 0], mirror="x")]}],
     [[1.5, 1, 0], [-1.5, 1, 0], [0, 1, 0]], [[1.5, 2.2, 0], [-1.5, 2.2, 0]], 6, {}),
    ("All glass", [{"shape": "box", "size": [1, 1.2, 0.02], "at": [0, 0.6, 0.5], "mirror": "z", "material": "glass"}],
     [[0, 0.6, 0]], [[0, 0.6, 0.5], [0, 0.6, -0.5]], 2, {"glass": {"color": "#AACCDD", "clear": 0.8}}),
    ("Steps", [{"shape": "box", "size": [1, 0.51, 0.9], "at": [0, 0.255, 0],
                "cuts": [cut([2, 1, 0.6], [0, 0.67, 0.3]), cut([2, 1, 0.3], [0, 0.84, 0]), cut([2, 1, 0.31], [0, 0.67, 0.3])]}],
     [[0, 0.3, 0.3], [0, 0.45, 0]], [[0, 0.1, 0.3], [0, 0.1, 0], [0, 0.4, -0.3]], None, {}),
    ("Mushroom table", [{"shape": "spin", "profile": [[0, 0], [0.3, 0], [0.3, 0.03], [0.05, 0.05], [0.05, 0.7], [0.6, 0.7], [0.6, 0.74], [0, 0.74]]}],
     [[0.3, 0.4, 0], [0.45, 0.6, 0]], [[0, 0.4, 0], [0.55, 0.72, 0]], 3, {}),
    ("Lettering", [{"shape": "text", "text": "OPEN", "size": 0.3, "depth": 0.004, "at": [0, 1, 0]}], [[0, 1, 0.1]], [], 1, {}),
    ("Small button", [{"shape": "cylinder", "radius": 0.01, "length": 0.004, "at": [0, 0.002, 0]}], [], [[0, 0.002, 0]], 1, {}),
]


def read_glb(path):
    """Every mesh a node of the file draws: node name, mesh name, triangles as three points each."""
    with open(path, "rb") as file:
        data = file.read()
    size = struct.unpack_from("<I", data, 12)[0]
    document, binary = json.loads(data[20:20 + size]), data[28 + size:]

    def values(index, kinds={5126: "f", 5123: "H", 5125: "I", 5121: "B"}, wide={"SCALAR": 1, "VEC3": 3}):
        accessor = document["accessors"][index]
        view = document["bufferViews"][accessor["bufferView"]]
        count = accessor["count"] * wide[accessor["type"]]
        start = view.get("byteOffset", 0) + accessor.get("byteOffset", 0)
        return struct.unpack_from(f"<{count}{kinds[accessor['componentType']]}", binary, start)

    out = []
    for node in document["nodes"]:
        if "mesh" not in node:
            continue
        if any(key in node for key in ("matrix", "translation", "rotation", "scale")):
            raise ValueError(f"{node['name']} is moved in the file; a prop and its collision should not be.")
        mesh, triangles = document["meshes"][node["mesh"]], []
        for primitive in mesh["primitives"]:
            flat = values(primitive["attributes"]["POSITION"])
            corners = [Vector(flat[i:i + 3]) for i in range(0, len(flat), 3)]
            index = values(primitive["indices"])
            triangles += [[corners[k] for k in index[i:i + 3]] for i in range(0, len(index), 3)]
        out.append((node["name"], mesh["name"], triangles))
    return out


def sides_of(triangles):
    out = []
    for a, b, c in triangles:
        across = (b - a).cross(c - a)
        # The direction of a triangle thinner than a fifth of a millimetre says nothing.
        if across.length > 0.0002 * max((b - a).length, (c - a).length, (c - b).length):
            normal = across.normalized()
            out.append((normal, normal.dot(a)))
    return out


def hull_problems(triangles):
    """What stops a hull from being a closed, convex solid."""
    edges, volume = {}, 0.0
    middle = sum((p for t in triangles for p in t), Vector()) / (3 * len(triangles))
    for t in triangles:
        keys = [tuple(round(v, 5) for v in p) for p in t]
        volume += (t[1] - t[0]).cross(t[2] - t[0]).dot(t[0] - middle) / 6
        for a, b in zip(keys, keys[1:] + keys[:1]):
            edges[a, b] = edges.get((a, b), 0) + 1
    points = [p for t in triangles for p in t]
    out = []
    if any(n != 1 or edges.get((b, a)) != 1 for (a, b), n in edges.items()):
        out.append("is not closed")
    bulge = max(n.dot(p) - d for n, d in sides_of(triangles) for p in points)
    if bulge > 0.001:
        out.append(f"is not convex (off by {bulge * 1000:.1f} mm)")
    if volume <= 1e-10 or len({tuple(p) for p in points}) < 4:
        out.append("has no inside")
    return out


def samples(triangles, count):
    """Points spread evenly over a surface, the same ones every time."""
    chance = random.Random(1)
    areas = [(b - a).cross(c - a).length for a, b, c in triangles]
    for a, b, c in chance.choices(triangles, areas, k=count):
        u, v = chance.random(), chance.random()
        if u + v > 1:
            u, v = 1 - u, 1 - v
        yield a + (b - a) * u + (c - a) * v
    for t in triangles:
        yield from t


def check(recipe, folder, empty=(), solid=(), count=None, strict=True):
    """Builds a prop as aRigStudio does and returns (what is wrong, a line about it)."""
    bpy.ops.wm.read_factory_settings(use_empty=True)
    source, glb, report = (os.path.join(folder, n) for n in ("recipe.json", "prop.glb", "report.json"))
    with open(source, "w", encoding="utf-8") as file:
        json.dump(recipe, file)
    sys.argv = ["blender", "--", "--recipe", source, "--glb", glb, "--report", report, "--collision"]
    build_prop.main()
    with open(report, encoding="utf-8") as file:
        told = json.load(file)["collision"]

    meshes = read_glb(glb)
    drawn = [m for m in meshes if not m[0].startswith("UCX_")]
    hulls = [m for m in meshes if m[0].startswith("UCX_")]
    wrong = []
    # The glass mesh has the solid mesh's name with more after it.
    main = min((m[1] for m in drawn), key=len)
    if [h[0] for h in hulls] != [f"UCX_{main}_{i + 1:02d}" for i in range(len(hulls))] or any(h[0] != h[1] for h in hulls):
        wrong.append(f"hull names do not match the mesh {main}: {', '.join(h[0] for h in hulls)}")
    if not 1 <= len(hulls) <= 32 or told != len(hulls):
        wrong.append(f"has {len(hulls)} hulls and reports {told}")
    if count is not None and len(hulls) != count:
        wrong.append(f"has {len(hulls)} hulls instead of {count}")
    for name, _, triangles in hulls:
        wrong += [f"{name} {problem}" for problem in hull_problems(triangles)]

    sides = [sides_of(h[2]) for h in hulls]

    def outside(point):
        return min(max(n.dot(point) - d for n, d in one) for one in sides)

    wrong += [f"{p} should be empty" for p in empty if outside(Vector(p)) < 0.005]
    wrong += [f"{p} should be solid" for p in solid if outside(Vector(p)) > 0]

    def tree(triangles):
        return BVHTree.FromPolygons([p for t in triangles for p in t], [(i, i + 1, i + 2) for i in range(0, 3 * len(triangles), 3)])

    surface = [t for m in drawn for t in m[2]]
    around, real = tree([t for h in hulls for t in h[2]]), tree(surface)
    bare = max(((around.find_nearest(p)[3], p) for p in samples(surface, 4000) if outside(p) > 0), default=(0.0, None), key=lambda b: b[0])
    if strict and bare[0] > COVER:
        wrong.append(f"leaves the surface near {[round(v, 2) for v in bare[1]]} uncovered by {bare[0]:.3f} m")
    # The other way round: hull surface far from the real one, buried or out in the open.
    air = max((real.find_nearest(p)[3], p) for h in hulls for p in samples(h[2], 300))

    def where(found):
        return f"{found[0] * 100:.1f} cm" + (f" at {[round(v, 2) for v in found[1]]}" if found[0] > 0.02 else "")
    return wrong, f"{len(hulls)} hulls, worst uncovered {where(bare)}, hull furthest from the surface {where(air)}"


def main():
    extra = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    jobs = [({"format": build_prop.FORMAT_2, "name": name, "materials": materials, "parts": parts}, dict(empty=empty, solid=solid, count=count))
            for name, parts, empty, solid, count, materials in CASES]
    for path in extra:
        with open(path, encoding="utf-8") as file:
            jobs.append((json.load(file), dict(strict=False)))
    failed, lines = 0, []
    with tempfile.TemporaryDirectory(prefix="arig-collision-") as folder:
        for recipe, wanted in jobs:
            wrong, told = check(recipe, folder, **wanted)
            failed += bool(wrong)
            lines.append(f"{'WRONG' if wrong else 'ok   '} {recipe['name']}: {told}" + "".join(f"\n      {w}" for w in wrong))
    print("\n".join(lines))
    print(f"{len(jobs) - failed} of {len(jobs)} props have good collision.", flush=True)
    if failed:
        sys.exit(1)


if __name__ == "__main__":
    main()
