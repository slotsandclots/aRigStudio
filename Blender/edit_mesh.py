# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 the aRigStudio authors.
#
# This script runs inside Blender, so it is licensed under the GPL like Blender itself
# (see COPYING.txt next to it). The rest of aRigStudio only starts Blender and reads the
# files this script writes. The shapes it makes belong to whoever made the ones it was given.
#
# aRigStudio calls it like this (Blender stays hidden):
#   blender --background --factory-startup --python-exit-code 3 --python edit_mesh.py --
#       input.json output.json
#
# It cuts, joins or overlaps two shapes, or makes one shape simpler. README.md next to it
# describes both files. A problem is printed on a line that starts with ARIG-ERROR so
# aRigStudio can show it in plain words.

import json
import math
import sys

import bpy

OPERATIONS = {"subtract": "DIFFERENCE", "union": "UNION", "intersect": "INTERSECT"}
# Remembers which face of which shape each finished face was part of.
ORIGIN = "arig_origin"


class ShapeError(Exception):
    pass


def make_object(name, shape, first):
    """A Blender object from flat x, y, z numbers and faces, whose origins count up from first."""
    numbers, faces = shape["points"], shape["faces"]
    if len(numbers) % 3 or not all(map(math.isfinite, numbers)):
        raise ShapeError(f"The {name} has a point that is not three numbers.")
    points = list(zip(numbers[0::3], numbers[1::3], numbers[2::3]))
    if not faces or any(len(f) < 3 or min(f) < 0 or max(f) >= len(points) for f in faces):
        raise ShapeError(f"The {name} has no faces, or a face with a missing point.")
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(points, [], faces)
    origins = mesh.attributes.new(ORIGIN, "INT", "FACE")
    origins.data.foreach_set("value", range(first, first + len(faces)))
    # Some solvers crash on faces that repeat a point or each other. The numbers move along.
    mesh.validate()
    thing = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(thing)
    return thing


def finished(thing):
    """The shape with its modifiers applied, in the form aRigStudio reads."""
    bpy.context.view_layer.update()
    mesh = thing.evaluated_get(bpy.context.evaluated_depsgraph_get()).data
    numbers = [0.0] * (3 * len(mesh.vertices))
    mesh.vertices.foreach_get("co", numbers)
    origins = [0] * len(mesh.polygons)
    if ORIGIN in mesh.attributes:
        mesh.attributes[ORIGIN].data.foreach_get("value", origins)
    return {"points": numbers, "faces": [list(p.vertices) for p in mesh.polygons], "from": origins}


def is_closed(shape):
    """Whether every edge joins exactly two faces that run along it in opposite directions."""
    edges = set()
    count = 0
    for face in shape["faces"]:
        for a, b in zip(face, face[1:] + face[:1]):
            edges.add((a, b))
            count += 1
    return len(edges) == count and all((b, a) in edges for a, b in edges)


def combine(data):
    target = make_object("target", data["target"], 0)
    tool = make_object("tool", data["tool"], len(data["target"]["faces"]))
    tool.hide_set(True)
    change = target.modifiers.new("Cut", "BOOLEAN")
    change.operation = OPERATIONS[data["operation"]]
    change.object = tool
    # The exact solver keeps faces with many corners whole and leaves old points where they
    # were. The other ways only matter when it leaves gaps: a shape that runs through itself
    # needs the self check, and Manifold copes with some near misses that the exact one does not.
    ways = [("EXACT", False), ("EXACT", True), ("MANIFOLD", False)]
    first = None
    for solver, crossing in ways if data["closed"] else ways[:1]:
        try:
            change.solver = solver
        except TypeError:
            continue  # Manifold arrived in Blender 4.5.
        change.use_self = crossing
        result = finished(target)
        first = first or result
        if not data["closed"] or is_closed(result):
            return result
    # aRigStudio checks this again and explains it.
    return first


def simplify(data):
    target = make_object("target", data["target"], 0)
    share = data["share"]
    if not 0 < share <= 1:
        raise ShapeError("The share to keep has to be above 0 and at most 1.")
    change = target.modifiers.new("Simplify", "DECIMATE")
    change.decimate_type = "COLLAPSE"
    change.ratio = share
    return finished(target)


def main():
    source, destination = sys.argv[sys.argv.index("--") + 1:]
    with open(source, encoding="utf-8-sig") as file:
        data = json.load(file)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    if data["operation"] == "simplify":
        result = simplify(data)
    elif data["operation"] in OPERATIONS:
        result = combine(data)
    else:
        raise ShapeError(f"There is no operation called {data['operation']}.")
    with open(destination, "w", encoding="utf-8") as file:
        json.dump(result, file, allow_nan=False, separators=(",", ":"))


try:
    main()
except (ShapeError, ValueError, KeyError, TypeError, OSError) as error:
    print("ARIG-ERROR: " + str(error), flush=True)
    sys.exit(3)
