# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 the aRigStudio authors.
#
# This script runs inside Blender, so it is licensed under the GPL like Blender itself
# (see COPYING.txt next to it). The rest of aRigStudio only starts Blender and reads the
# files this script writes. What it builds belongs to whoever wrote the recipe.
#
# aRigStudio calls it like this (Blender stays hidden):
#   blender --background --factory-startup --python-exit-code 3 --python build_prop.py --
#       --recipe props/motel-ice-machine.json --glb out/ice.glb --views out/views
#       --report out/report.json --panel 432 686
#
# It builds the prop described by the recipe, saves it as a GLB, and renders one picture per
# view for aRigStudio to put on a turnaround sheet. A problem with the recipe is printed on a
# line that starts with ARIG-ERROR so aRigStudio can show it in plain words.
#
# With --collision the GLB also gets simple collision shapes for Unreal (see collision.py).
# build_place.py uses the functions here to build the pieces of a place.

import argparse
import json
import math
import os
import sys

import bmesh
import bpy
from mathutils import Matrix, Quaternion, Vector
from mathutils.bvhtree import BVHTree

FORMAT = "aRigStudio prop 1"
FORMAT_2 = "aRigStudio prop 2"
SHAPES = ("box", "cylinder", "text")
# These need "aRigStudio prop 2", so an older aRigStudio says it can't read them.
NEW_SHAPES = ("sphere", "cone", "spin", "sweep", "hull")
# Points closer than this (metres) count as the same point.
TINY = 1e-5


class RecipeError(Exception):
    pass


# Recipes use aRigStudio's frame: metres, Y up, the front faces +Z. Blender is Z up with the
# front facing -Y. RECIPE_TO_BLENDER turns one into the other; the glTF exporter turns it back.
RECIPE_TO_BLENDER = Matrix(((1, 0, 0, 0), (0, 0, -1, 0), (0, 1, 0, 0), (0, 0, 0, 1)))


def say(message):
    print("ARIG: " + message, flush=True)


# ---------------------------------------------------------------- reading the recipe

def number(value, what, low=None, high=None):
    if isinstance(value, bool) or not isinstance(value, (int, float)) or not math.isfinite(value):
        raise RecipeError(f"{what} should be a number, not {json.dumps(value)}.")
    if low is not None and value < low or high is not None and value > high:
        raise RecipeError(f"{what} is {value}, but it has to be between {low} and {high}.")
    return float(value)


def triple(value, what, positive=False):
    if not isinstance(value, list) or len(value) != 3:
        raise RecipeError(f"{what} should be three numbers like [0.5, 1, 0.2].")
    out = [number(v, what) for v in value]
    if positive and min(out) <= 0:
        raise RecipeError(f"{what} needs three sizes above zero.")
    return out


def flag(spec, key, what):
    value = spec.get(key, False)
    if not isinstance(value, bool):
        raise RecipeError(f'{what}: "{key}" can be true or false.')
    return value


def point_list(value, size, least, what, example):
    if not isinstance(value, list) or len(value) < least:
        raise RecipeError(f"{what} should be a list of at least {least} points like {example}.")
    out = []
    for i, point in enumerate(value):
        if not isinstance(point, list) or len(point) != size:
            raise RecipeError(f"{what} point {i + 1} should be {'two' if size == 2 else 'three'} numbers, as in {example}.")
        numbers = [number(v, f"{what} point {i + 1}", -100, 100) for v in point]
        out.append(Vector(numbers + [0.0] * (3 - size)))
    return out


def colour(text, what):
    if not isinstance(text, str) or len(text) != 7 or text[0] != "#":
        raise RecipeError(f"{what} should be a colour like #B9BEC2.")
    try:
        rgb = [int(text[i:i + 2], 16) / 255 for i in (1, 3, 5)]
    except ValueError:
        raise RecipeError(f"{what} should be a colour like #B9BEC2.") from None

    # Picture colours are sRGB; Blender's materials want linear light.
    def linear(c):
        return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4

    return [linear(c) for c in rgb] + [1.0]


def turn_matrix(turn):
    rx, ry, rz = (math.radians(t) for t in turn)
    return Matrix.Rotation(rz, 4, "Z") @ Matrix.Rotation(ry, 4, "Y") @ Matrix.Rotation(rx, 4, "X")


# Every copy a part asks for, as matrices in the recipe frame: the repeat steps first, then a
# mirror across x = 0 and/or z = 0 of each of those.
def copies(spec, what):
    out = [Matrix.Identity(4)]
    repeat = spec.get("repeat")
    if repeat is not None:
        if not isinstance(repeat, dict):
            raise RecipeError(f'{what}: "repeat" should look like {{"count": 4, "step": [0, 0.1, 0]}}.')
        count = int(number(repeat.get("count"), f"{what} repeat count", 1, 200))
        step = Vector(triple(repeat.get("step"), f"{what} repeat step"))
        out = [Matrix.Translation(step * i) for i in range(count)]
    mirror = spec.get("mirror", "")
    if not isinstance(mirror, str) or any(a not in "xz" for a in mirror.lower()):
        raise RecipeError(f'{what}: "mirror" can be "x", "z" or "xz".')
    for axis in sorted(set(mirror.lower())):
        flip = Matrix.Diagonal((-1, 1, 1, 1) if axis == "x" else (1, 1, -1, 1))
        out += [flip @ m for m in out]
    return out


# ---------------------------------------------------------------- building shapes

def curve_steps(angle, length):
    """How many straight steps draw a curve of this length that turns by this angle (radians).

    Small curves take 12 degrees a step. Wide ones take finer steps, down to 5 degrees, so the
    flats stay under about half a millimetre and do not show.
    """
    if angle < 1e-6:
        return 1
    step = math.sqrt(0.005 * angle / max(length, 1e-6))
    return max(1, math.ceil(angle / max(math.radians(5), min(math.radians(12), step)) - 1e-6))


def curve_points(points, smooth, loop, what, axis_ends=False):
    """The points to build through: as given, or a smooth curve through them.

    On a smooth curve, a point given twice keeps a sharp corner there. axis_ends rounds a spin
    profile over where it meets the middle line, instead of leaving a point.
    """
    if loop and (points[0] - points[-1]).length < TINY:
        raise RecipeError(f"{what} joins its own end, so leave out the last point, which repeats the first.")
    kept, corner = [], []
    for i, point in enumerate(points):
        if kept and (point - kept[-1]).length < TINY:
            if not smooth or corner[-1]:
                raise RecipeError(f"{what} point {i + 1} is in the same place as the one before it.")
            corner[-1] = True
        else:
            kept.append(point)
            corner.append(False)
    if len(kept) < 2:
        raise RecipeError(f"{what} needs at least two different points.")
    if not smooth or len(kept) == 2:
        return kept

    def beyond(i, other):
        """The point past the end of the span i..other, which sets the direction of the curve at i."""
        after = 2 * i - other
        n = len(kept)
        if corner[i] or not loop and not 0 <= after < n:
            here = kept[i]
            if axis_ends and not corner[i] and here.x < TINY:
                return Vector((-kept[other].x, kept[other].y, 0))
            return here * 2 - kept[other]
        return kept[after % n]

    count = len(kept)
    out = []
    for i in range(count if loop else count - 1):
        j = i + 1
        b, c = kept[i], kept[j % count]
        a = beyond(i, j)
        if loop and j == count:
            d = c * 2 - b if corner[0] else kept[1]
        else:
            d = beyond(j, i)
        # A centripetal Catmull-Rom curve: it passes through every point and never loops back
        # between two of them.
        t0, t1 = 0.0, (b - a).length ** 0.5
        t2 = t1 + (c - b).length ** 0.5
        t3 = t2 + (d - c).length ** 0.5

        def at(t):
            a1 = a.lerp(b, (t - t0) / (t1 - t0))
            a2 = b.lerp(c, (t - t1) / (t2 - t1))
            a3 = c.lerp(d, (t - t2) / (t3 - t2))
            b1 = a1.lerp(a2, (t - t0) / (t2 - t0))
            b2 = a2.lerp(a3, (t - t1) / (t3 - t1))
            return b1.lerp(b2, (t - t1) / (t2 - t1))

        fine = [at(t1 + (t2 - t1) * k / 48) for k in range(49)]
        turned = [0.0]
        for k in range(1, 48):
            turned.append(turned[-1] + (fine[k] - fine[k - 1]).angle(fine[k + 1] - fine[k], 0.0))
        out.append(b)
        # Spread the steps by how much the curve turns, so straight stretches stay cheap.
        steps = curve_steps(turned[-1], (c - b).length)
        last = 0
        for s in range(1, steps):
            k = next(k for k, angle in enumerate(turned) if angle >= turned[-1] * s / steps)
            if k > last and (fine[k] - out[-1]).length > TINY and (fine[k] - c).length > TINY:
                out.append(fine[k])
                last = k
    if not loop:
        out.append(kept[-1])
    return out


def round_corners(points, radius, loop, what):
    """Replaces each corner of a straight path with an arc of the given radius."""
    count = len(points)
    cut = [0.0] * count
    arcs = [None] * count
    for i in range(count) if loop else range(1, count - 1):
        before, after = points[i] - points[i - 1], points[(i + 1) % count] - points[i]
        angle = before.angle(after)
        if angle < 1e-4:
            continue
        if angle > math.radians(170):
            raise RecipeError(f"{what} doubles back on itself at point {i + 1}.")
        cut[i] = radius * math.tan(angle / 2)
        arcs[i] = (before.normalized(), after.normalized(), angle)
    for i in range(count if loop else count - 1):
        j = (i + 1) % count
        if cut[i] + cut[j] > (points[j] - points[i]).length + TINY:
            raise RecipeError(f"{what}: a bend of {radius:g} does not fit between points {i + 1} and {j + 1}. Use a smaller bend or move them apart.")
    out = []
    for i, point in enumerate(points):
        if arcs[i] is None:
            out.append(point)
            continue
        before, after, angle = arcs[i]
        start = point - before * cut[i]
        middle = start + (after - before * before.dot(after)).normalized() * radius
        axis = before.cross(after).normalized()
        steps = curve_steps(angle, radius * angle)
        for s in range(steps + 1):
            out.append(middle + Quaternion(axis, angle * s / steps) @ (start - middle))
    # Two arcs that meet share a point.
    clean = [p for i, p in enumerate(out) if i == 0 or (p - out[i - 1]).length > TINY]
    if loop and (clean[0] - clean[-1]).length < TINY:
        clean.pop()
    return clean


def check_outline(points, what):
    """Refuses a flat closed outline that crosses or touches itself, or has no area."""
    count = len(points)
    edges = [(points[i], points[(i + 1) % count]) for i in range(count)]

    def side(a, b, p):
        return (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x)

    def distance(p, edge):
        a, b = edge
        along = max(0.0, min(1.0, (p - a).dot(b - a) / (b - a).length_squared))
        return (p - a.lerp(b, along)).length

    for i in range(count):
        a, b = edges[i]
        folded = (b - a).angle(edges[(i + 1) % count][1] - b) > math.radians(179.5)
        touching = False
        for j in range(i + 2, count):
            if i == 0 and j == count - 1:
                continue
            c, d = edges[j]
            crossing = side(a, b, c) * side(a, b, d) < 0 and side(c, d, a) * side(c, d, b) < 0
            touching = touching or crossing or min(distance(a, edges[j]), distance(b, edges[j]),
                                                   distance(c, edges[i]), distance(d, edges[i])) < TINY
        if folded or touching:
            raise RecipeError(f"{what} crosses or touches itself near [{b.x:.3g}, {b.y:.3g}]. Move its points apart.")
    area = sum(a.x * b.y - b.x * a.y for a, b in edges) / 2
    if abs(area) < 1e-9:
        raise RecipeError(f"{what} is flat, so there is nothing solid to make.")


def ring_faces(bm, rings, loop, shift=0):
    """Joins neighbouring rings of points with faces. A ring of one point is a tip."""
    count = max(len(r) for r in rings)
    for i in range(len(rings) if loop else len(rings) - 1):
        a, b = rings[i], rings[(i + 1) % len(rings)]
        move = shift if loop and i == len(rings) - 1 else 0
        for k in range(count):
            n = (k + 1) % count
            corners = [a[k % len(a)], a[n % len(a)], b[(n + move) % len(b)], b[(k + move) % len(b)]]
            bm.faces.new(list(dict.fromkeys(corners)))
    if not loop:
        for end in (rings[0], rings[-1]):
            if len(end) > 2:
                bm.faces.new(end)


def face_outwards(bm):
    """The new shapes are single closed skins whose faces all wind one way or all the other."""
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    if bm.calc_volume(signed=True) < 0:
        bmesh.ops.reverse_faces(bm, faces=bm.faces)


def lathe(bm, profile, sides, loop):
    """Spins points of [distance from the middle, height] around the y axis."""
    rings = []
    for p in profile:
        if p.x < TINY:
            rings.append([bm.verts.new((0, p.y, 0))])
        else:
            turns = [2 * math.pi * k / sides for k in range(sides)]
            rings.append([bm.verts.new((p.x * math.sin(a), p.y, p.x * math.cos(a))) for a in turns])
    ring_faces(bm, rings, loop)
    face_outwards(bm)


def lay_along(bm, axis, what):
    """Turns a shape that stands on y so that its top points along x or z instead."""
    if axis == "x":
        turn = Matrix(((0, 1, 0), (0, 0, 1), (1, 0, 0)))
    elif axis == "z":
        turn = Matrix(((0, 0, 1), (1, 0, 0), (0, 1, 0)))
    elif axis == "y":
        return
    else:
        raise RecipeError(f'{what}: "axis" can be "x", "y" or "z".')
    bmesh.ops.transform(bm, matrix=turn.to_4x4(), verts=bm.verts)


def round_sides(spec, widest, what, least=3):
    """How many flat sides make up a round shape: enough to look round at its size."""
    return int(number(spec.get("sides", max(12, min(48, round(widest * 900)))), f"{what} sides", least, 128))


def sphere_mesh(bm, spec, what):
    radius = spec.get("radius")
    if isinstance(radius, list):
        radii = [number(r, f"{what} radius", 0.0005, 50) for r in triple(radius, f"{what} radius", positive=True)]
    else:
        radii = [number(radius, f"{what} radius", 0.0005, 50)] * 3
    sides = int(number(spec.get("sides", max(12, min(48, round(max(radii) * 400)))), f"{what} sides", 6, 128))
    rows = max(3, round(sides / 2))
    arc = [math.pi * i / rows for i in range(rows + 1)]
    lathe(bm, [Vector((0 if i in (0, rows) else math.sin(a), -math.cos(a), 0)) for i, a in enumerate(arc)], sides, False)
    bmesh.ops.scale(bm, vec=Vector(radii), verts=bm.verts)


def cone_mesh(bm, spec, what):
    bottom = number(spec.get("radius"), f"{what} radius", 0, 50)
    top = number(spec.get("topRadius", 0), f"{what} topRadius", 0, 50)
    length = number(spec.get("length"), f"{what} length", 0.0005, 100)
    if max(bottom, top) < 0.0005:
        raise RecipeError(f"{what} needs a radius above zero at one end.")
    sides = round_sides(spec, max(bottom, top), what)
    lathe(bm, [Vector((bottom, -length / 2, 0)), Vector((top, length / 2, 0))], sides, False)
    lay_along(bm, spec.get("axis", "y"), what)


def spin_mesh(bm, spec, what):
    loop = flag(spec, "loop", what)
    what_profile = f"{what} profile"
    given = point_list(spec.get("profile"), 2, 3 if loop else 2, what_profile, "[[0.1, 0], [0.1, 0.3]]")
    if min(p.x for p in given) < 0:
        raise RecipeError(f"{what_profile} has a point with a distance below zero. The first number is how far out from the middle it is.")
    points = curve_points(given, flag(spec, "smooth", what), loop, what_profile, axis_ends=True)
    inside = points if loop else points[1:-1]
    if any(p.x < TINY for p in inside):
        raise RecipeError(f"{what_profile} touches the middle line partway. Only its first and last points can be at distance 0"
                          + (", and a loop has to stay clear of it." if loop else "."))
    if not loop:
        # A flat bottom or top is one clean face, not a fan of thin triangles.
        if points[0].x < TINY and abs(points[0].y - points[1].y) < TINY:
            points = points[1:]
        if len(points) > 1 and points[-1].x < TINY and abs(points[-1].y - points[-2].y) < TINY:
            points = points[:-1]
    closed = list(points)
    if not loop:
        if closed[0].x >= TINY:
            closed.insert(0, Vector((0, closed[0].y, 0)))
        if closed[-1].x >= TINY:
            closed.append(Vector((0, closed[-1].y, 0)))
        if (closed[0] - closed[-1]).length < TINY:
            raise RecipeError(f"{what_profile} starts and ends at the same height in the middle, so there is nothing solid to make.")
    check_outline(closed, what_profile)
    lathe(bm, points, round_sides(spec, max(p.x for p in points), what), loop)
    lay_along(bm, spec.get("axis", "y"), what)


def sweep_mesh(bm, spec, what):
    loop, smooth = flag(spec, "loop", what), flag(spec, "smooth", what)
    what_path = f"{what} path"
    path = point_list(spec.get("path"), 3, 3 if loop else 2, what_path, "[[0, 0, 0], [0, 0.5, 0]]")
    path = curve_points(path, smooth, loop, what_path)
    bend = number(spec.get("bend", 0), f"{what} bend", 0, 50)
    if bend > 0:
        if smooth:
            raise RecipeError(f'{what}: use "smooth" or "bend", not both.')
        path = round_corners(path, bend, loop, what_path)

    if ("radius" in spec) == ("size" in spec):
        raise RecipeError(f'{what} needs either a "radius" (round) or a "size" of [width, height] (rectangular), and not both.')
    if "radius" in spec:
        radius = number(spec["radius"], f"{what} radius", 0.0005, 10)
        sides = int(number(spec.get("sides", max(8, min(32, round(8 + radius * 600)))), f"{what} sides", 3, 128))
        outline = [(radius * math.cos(2 * math.pi * k / sides), radius * math.sin(2 * math.pi * k / sides)) for k in range(sides)]
        same = 1  # Turning the outline by this many points leaves it looking the same.
    else:
        size = spec["size"]
        if not isinstance(size, list) or len(size) != 2:
            raise RecipeError(f"{what} size should be two numbers like [0.04, 0.02].")
        w, h = (number(v, f"{what} size", 0.0005, 20) / 2 for v in size)
        outline = [(w, -h), (w, h), (-w, h), (-w, -h)]
        same = 1 if abs(w - h) < TINY else 2

    count = len(path)
    spans = count if loop else count - 1
    ways = [(path[(i + 1) % count] - path[i]).normalized() for i in range(spans)]
    for i in range(spans if loop else spans - 1):
        if ways[i].angle(ways[(i + 1) % spans]) > math.radians(150):
            p = path[(i + 1) % count]
            raise RecipeError(f"{what_path} doubles back on itself near [{p.x:.3g}, {p.y:.3g}, {p.z:.3g}].")

    # Width runs level and height runs up; on a path that starts straight up or down, width is
    # left to right and height is back to front. The outline is then carried along the path
    # without twisting.
    up = Vector((0, 0, 1)) if abs(ways[0].y) > 0.99 else Vector((0, 1, 0))
    across = up.cross(ways[0]).normalized()
    frames = [(across, ways[0].cross(across))]
    for i in range(1, spans + (1 if loop else 0)):
        turn = ways[i - 1].rotation_difference(ways[i % spans])
        frames.append((turn @ frames[-1][0], turn @ frames[-1][1]))
    twist, shift = 0.0, 0
    if loop:
        # A loop through space can come back turned. Join it at the nearest match and share out
        # what is left along the way.
        back = frames.pop()[0]
        turned = math.atan2(back.dot(frames[0][1]), back.dot(frames[0][0]))
        unit = 2 * math.pi / len(outline) * same
        steps = round(turned / unit)
        shift, twist = steps * same, -(turned - steps * unit)
    lengths = [(path[(i + 1) % count] - path[i]).length for i in range(spans)]

    rings, travelled = [], 0.0
    for i in range(count):
        span = i if i < spans else spans - 1
        before = ways[i - 1] if loop or i > 0 else ways[0]
        after = ways[i % spans] if loop or i < spans else ways[-1]
        plane = (before + after).normalized()
        roll = Quaternion(ways[span], twist * travelled / sum(lengths))
        side, rise = (roll @ axis for axis in frames[span])
        ring = []
        for x, y in outline:
            offset = side * x + rise * y
            ring.append(path[i] + offset - ways[span] * (offset.dot(plane) / ways[span].dot(plane)))
        rings.append(ring)
        travelled += lengths[span] if i < spans else 0
    for i in range(spans):
        for k in range(len(outline)):
            move = shift if loop and i == spans - 1 else 0
            if (rings[(i + 1) % count][(k + move) % len(outline)] - rings[i][k]).dot(ways[i]) < TINY / 10:
                p = path[i]
                raise RecipeError(f"{what} is too thick for the turn near [{p.x:.3g}, {p.y:.3g}, {p.z:.3g}] of its path. "
                                  "Make it thinner, or the turn wider.")
    ring_faces(bm, [[bm.verts.new(v) for v in ring] for ring in rings], loop, shift)
    face_outwards(bm)
    # Two far-apart stretches of the path may still run through each other.
    bm.faces.ensure_lookup_table()
    tree = BVHTree.FromBMesh(bm, epsilon=0.0)
    for a, b in tree.overlap(tree):
        if a < b and not set(bm.faces[a].verts) & set(bm.faces[b].verts):
            p = bm.faces[a].calc_center_median()
            raise RecipeError(f"{what} runs into itself near [{p.x:.3g}, {p.y:.3g}, {p.z:.3g}]. Move its path apart or make it thinner.")


def hull_mesh(bm, spec, what):
    """The solid that a skin stretched tight round some points would enclose."""
    points = point_list(spec.get("points"), 3, 4, f"{what} points", "[[0, 0, 0], [1, 0, 0], [0, 1, 0], [0, 0, 1]]")
    for p in {tuple(round(v, 5) for v in p): p for p in points}.values():
        bm.verts.new(p)
    if len(bm.verts) >= 4:
        bmesh.ops.convex_hull(bm, input=list(bm.verts))
        # Points inside the solid are not corners of it, and flat sides are one face, not triangles.
        bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context="VERTS")
        bmesh.ops.dissolve_limit(bm, angle_limit=math.radians(0.1), verts=list(bm.verts), edges=list(bm.edges))
        bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
        if bm.calc_volume(signed=True) < 0:
            bmesh.ops.reverse_faces(bm, faces=list(bm.faces))
    if len(bm.faces) < 4 or bm.calc_volume(signed=True) < 1e-9:
        raise RecipeError(f"{what} points are all in one flat plane or line, which encloses nothing. Move one of them out of it.")


def shape_mesh(spec, what):
    """The bare shape, centred on the origin in the recipe frame."""
    shape = spec.get("shape")
    bm = bmesh.new()
    if shape == "box":
        size = triple(spec.get("size"), f"{what} size", positive=True)
        bmesh.ops.create_cube(bm, size=1.0)
        bmesh.ops.scale(bm, vec=Vector(size), verts=bm.verts)
    elif shape == "cylinder":
        radius = number(spec.get("radius"), f"{what} radius", 0.0005, 50)
        length = number(spec.get("length"), f"{what} length", 0.0005, 100)
        sides = int(number(spec.get("sides", max(12, min(48, round(radius * 900)))), f"{what} sides", 3, 128))
        bmesh.ops.create_cone(bm, cap_ends=True, cap_tris=False, segments=sides,
                              radius1=radius, radius2=radius, depth=length)
        axis = spec.get("axis", "y")
        if axis == "y":
            bmesh.ops.rotate(bm, matrix=Matrix.Rotation(-math.pi / 2, 3, "X"), verts=bm.verts)
        elif axis == "x":
            bmesh.ops.rotate(bm, matrix=Matrix.Rotation(math.pi / 2, 3, "Y"), verts=bm.verts)
        elif axis != "z":
            raise RecipeError(f'{what}: "axis" can be "x", "y" or "z".')
    elif shape == "text":
        text = spec.get("text")
        if not isinstance(text, str) or not text.strip():
            raise RecipeError(f'{what}: a text part needs "text", such as "ICE".')
        curve = bpy.data.curves.new("text", "FONT")
        curve.body = text
        curve.size = number(spec.get("size", 0.1), f"{what} size", 0.001, 10)
        curve.extrude = number(spec.get("depth", 0.004), f"{what} depth", 0, 1) / 2
        curve.align_x = "CENTER"
        curve.align_y = "CENTER"
        holder = bpy.data.objects.new("text", curve)
        bpy.context.scene.collection.objects.link(holder)
        evaluated = holder.evaluated_get(bpy.context.evaluated_depsgraph_get())
        bm.from_mesh(evaluated.to_mesh())
        evaluated.to_mesh_clear()
        bpy.data.objects.remove(holder)
        bpy.data.curves.remove(curve)
        bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-6)
    elif shape == "sphere":
        sphere_mesh(bm, spec, what)
    elif shape == "cone":
        cone_mesh(bm, spec, what)
    elif shape == "spin":
        spin_mesh(bm, spec, what)
    elif shape == "sweep":
        sweep_mesh(bm, spec, what)
    elif shape == "hull":
        hull_mesh(bm, spec, what)
    else:
        raise RecipeError(f'{what}: "shape" has to be one of {", ".join(SHAPES + NEW_SHAPES)}.')
    return bm


def build_object(spec, what, name):
    """A Blender object holding every copy of a shape, placed in Blender's frame."""
    at = Vector(triple(spec.get("at", [0, 0, 0]), f"{what} at"))
    place = Matrix.Translation(at) @ turn_matrix(triple(spec.get("turn", [0, 0, 0]), f"{what} turn"))
    mesh = bpy.data.meshes.new(name)
    whole = bmesh.new()
    for copy in copies(spec, what):
        bm = shape_mesh(spec, what)
        matrix = RECIPE_TO_BLENDER @ copy @ place
        bmesh.ops.transform(bm, matrix=matrix, verts=bm.verts)
        if matrix.determinant() < 0:
            bmesh.ops.reverse_faces(bm, faces=bm.faces)
        bm.to_mesh(mesh)
        whole.from_mesh(mesh)
        bm.free()
    whole.to_mesh(mesh)
    whole.free()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    return obj


def apply_modifiers(obj):
    evaluated = obj.evaluated_get(bpy.context.evaluated_depsgraph_get())
    mesh = bpy.data.meshes.new_from_object(evaluated)
    old = obj.data
    obj.modifiers.clear()
    obj.data = mesh
    bpy.data.meshes.remove(old)


def check_solid(mesh, what):
    """A finished part has to be a closed solid: no holes, no doubled faces, nothing inside out."""
    bm = bmesh.new()
    bm.from_mesh(mesh)
    empty = not bm.faces
    broken = any(len(e.link_faces) != 2 or not e.is_contiguous for e in bm.edges) or any(not v.link_faces for v in bm.verts)
    volume = bm.calc_volume(signed=True)
    bm.free()
    if empty:
        raise RecipeError(f"{what} is cut away completely.")
    if broken or volume <= 0:
        raise RecipeError(f"{what} does not come out as a closed solid. Move its cuts so none of them ends exactly on "
                          "its surface, or use a smaller bevel.")


def build_part(spec, index, newer):
    if not isinstance(spec, dict):
        raise RecipeError(f"Part {index + 1} should be a group in {{ }}.")
    name = spec.get("name") or f"Part {index + 1}"
    what = f'Part "{name}"'
    if spec.get("shape") in NEW_SHAPES and not newer:
        raise RecipeError(f'{what} has shape "{spec["shape"]}", which needs "format": "{FORMAT_2}" at the top of the recipe.')
    obj = build_object(spec, what, name)
    # Flat faces stay crisp, bevels and round sides shade smoothly.
    obj.data.shade_smooth()
    obj.data.set_sharp_from_angle(angle=math.radians(40))

    cutters = []
    for i, cut in enumerate(spec.get("cuts", [])):
        shapes = ("box", "cylinder") + (NEW_SHAPES if newer else ())
        if not isinstance(cut, dict) or cut.get("shape") not in shapes:
            raise RecipeError(f"{what}: cut {i + 1} has to be a box or a cylinder"
                              + (", or a sphere, cone, spin, sweep or hull." if newer else "."))
        cutter = build_object(cut, f"{what} cut {i + 1}", f"{name} cut {i + 1}")
        cutters.append(cutter)
        if newer:
            # A round cut shades smoothly inside, like a round part does outside.
            cutter.data.shade_smooth()
            cutter.data.set_sharp_from_angle(angle=math.radians(40))
        boolean = obj.modifiers.new(f"cut {i + 1}", "BOOLEAN")
        boolean.operation = "DIFFERENCE"
        boolean.solver = "EXACT"
        boolean.object = cutter
    if cutters and newer:
        # Where a cut runs exactly along the part's own edges, the cutter leaves pairs of points
        # in one place. Joined up, the part is a closed solid again.
        weld = obj.modifiers.new("weld", "WELD")
        weld.merge_threshold = TINY

    bevel = spec.get("bevel")
    if bevel is not None:
        modifier = obj.modifiers.new("bevel", "BEVEL")
        modifier.width = number(bevel, f"{what} bevel", 0, 1)
        modifier.segments = int(number(spec.get("bevelSegments", 3), f"{what} bevelSegments", 1, 12))
        modifier.limit_method = "ANGLE"
        modifier.angle_limit = math.radians(30)
        modifier.use_clamp_overlap = True
        modifier.miter_outer = "MITER_ARC"
        # Keeps big flat faces flat next to a rounded edge, instead of shading them like a pillow.
        modifier.harden_normals = True

    if obj.modifiers:
        apply_modifiers(obj)
    for cutter in cutters:
        bpy.data.meshes.remove(cutter.data)
    if not obj.data.has_custom_normals:
        obj.data.shade_smooth()
        obj.data.set_sharp_from_angle(angle=math.radians(40))
    # Letters come from a font, whose outlines may touch themselves; that is not the recipe's fault.
    if newer and spec.get("shape") != "text":
        check_solid(obj.data, what)
    return obj


def make_material(name, spec, newer):
    what = f'Material "{name}"'
    if not isinstance(spec, dict):
        raise RecipeError(f"{what} should be a group in {{ }}.")
    material = bpy.data.materials.new(name)
    if bpy.app.version < (5, 0, 0):
        material.use_nodes = True
    shader = material.node_tree.nodes.get("Principled BSDF")
    rgba = colour(spec.get("color"), f"{what} color")
    shader.inputs["Base Color"].default_value = rgba
    shader.inputs["Metallic"].default_value = number(spec.get("metal", 0), f"{what} metal", 0, 1)
    shader.inputs["Roughness"].default_value = number(spec.get("rough", 0.5), f"{what} rough", 0, 1)
    glow = number(spec.get("glow", 0), f"{what} glow", 0, 100)
    if glow > 0:
        shader.inputs["Emission Color"].default_value = rgba
        shader.inputs["Emission Strength"].default_value = glow
    material.diffuse_color = rgba
    if "clear" in spec and not newer:
        raise RecipeError(f'{what} has "clear", which needs "format": "{FORMAT_2}" at the top of the recipe.')
    clear = number(spec.get("clear", 0), f"{what} clear", 0, 0.95)
    if clear > 0:
        # Saved in the GLB as plain see-through blending, which every engine reads.
        shader.inputs["Alpha"].default_value = 1 - clear
        # The other way of drawing it, which is what Blender starts with, leaves a grain on the sheet.
        material.surface_render_method = "BLENDED"
    # Props are closed shapes, so engines need not draw the inside faces. On glass this also means
    # one layer to look through instead of two, which no engine can sort wrongly.
    material.use_backface_culling = True
    return material


# World-space box mapping: one texture repeat per metre on every side, so tiling materials
# line up from part to part. Engines make their own lightmap layout on import.
def box_uvs(bm):
    for old in list(bm.loops.layers.uv.values()):
        bm.loops.layers.uv.remove(old)
    layer = bm.loops.layers.uv.new("UVMap")
    for face in bm.faces:
        n = face.normal
        axis = max(range(3), key=lambda i: abs(n[i]))
        for loop in face.loops:
            x, y, z = loop.vert.co
            if axis == 0:
                uv = (-y if n.x > 0 else y, z)
            elif axis == 1:
                uv = (x if n.y < 0 else -x, z)
            else:
                uv = (x, -y if n.z > 0 else y)
            loop[layer].uv = uv


def build_prop(recipe, make=make_material):
    """The finished prop as one object, or two when it has see-through parts: solid, then glass.

    make turns a name and its settings into a material; build_place.py shares them between pieces.

    Unreal's fast mesh format (Nanite) can't draw see-through surfaces. One pane of glass would make
    it swap the whole prop for a rough stand-in with mangled lettering, so glass is kept apart.
    """
    if not isinstance(recipe, dict):
        raise RecipeError("The recipe should be one group in { }.")
    if recipe.get("format", FORMAT) not in (FORMAT, FORMAT_2):
        raise RecipeError(f'This recipe is "{recipe.get("format")}"; this Blender script reads "{FORMAT}" and "{FORMAT_2}".')
    newer = recipe.get("format") == FORMAT_2
    if "settings" in recipe:
        raise RecipeError("This recipe has settings, which aRigStudio works out before Blender starts. Build it with build-prop.")
    name = recipe.get("name")
    if not isinstance(name, str) or not name.strip():
        raise RecipeError('The recipe needs a "name", such as "Motel ice machine".')
    specs = recipe.get("materials") or {}
    if not isinstance(specs, dict):
        raise RecipeError('"materials" should be a group of named materials.')
    materials = {key: make(key, value, newer) for key, value in specs.items()}
    parts = recipe.get("parts")
    if not isinstance(parts, list) or not parts:
        raise RecipeError('The recipe needs a list of "parts".')

    solid, glass = (bmesh.new(), []), (bmesh.new(), [])
    for i, spec in enumerate(parts):
        if isinstance(spec, dict) and spec.get("collision", "auto") not in ("auto", "none", "only"):
            raise RecipeError(f'Part {i + 1}: "collision" can be "auto", "none" or "only".')
        if isinstance(spec, dict) and spec.get("collision") == "only":
            # Felt but never seen, like the ramp that carries feet up a stair (collision.py).
            continue
        obj = build_part(spec, i, newer)
        key = spec.get("material")
        if key is not None and key not in materials:
            raise RecipeError(f'Part "{obj.name}" uses material "{key}", which the recipe does not list.')
        whole, slots = glass if key is not None and specs[key].get("clear", 0) > 0 else solid
        if key not in slots:
            slots.append(key)
        before = len(whole.faces)
        whole.from_mesh(obj.data)
        whole.faces.ensure_lookup_table()
        for face in whole.faces[before:]:
            face.material_index = slots.index(key)
        say(f"built {obj.name} ({len(obj.data.polygons)} faces)")
        mesh = obj.data
        bpy.data.objects.remove(obj)
        bpy.data.meshes.remove(mesh)

    label = "_".join(name.split())
    props = []
    for whole, slots in (solid, glass):
        if slots:
            box_uvs(whole)
            called = label + "_glass" if props else label
            mesh = bpy.data.meshes.new(called)
            whole.to_mesh(mesh)
            for key in slots:
                mesh.materials.append(materials[key] if key else None)
            prop = bpy.data.objects.new(called, mesh)
            bpy.context.scene.collection.objects.link(prop)
            if props:
                # Moving the prop moves its glass.
                prop.parent = props[0]
            props.append(prop)
        whole.free()
    if not props:
        raise RecipeError('Every part has "collision": "only", so there is nothing to see.')
    return props, name


# ---------------------------------------------------------------- pictures

# name, direction from the prop to the camera, picture "up", orthographic. Recipe frame.
def views():
    spin, tilt = 0.6, 0.32
    three = Vector((math.sin(spin) * math.cos(tilt), math.sin(tilt), math.cos(spin) * math.cos(tilt)))
    back_three = Vector((-three.x, three.y, -three.z))
    return [
        ("front", Vector((0, 0, 1)), Vector((0, 1, 0)), True),
        ("left", Vector((1, 0, 0)), Vector((0, 1, 0)), True),
        ("back", Vector((0, 0, -1)), Vector((0, 1, 0)), True),
        ("right", Vector((-1, 0, 0)), Vector((0, 1, 0)), True),
        ("above", Vector((0, 1, 0)), Vector((0, 0, -1)), True),
        ("below", Vector((0, -1, 0)), Vector((0, 0, 1)), True),
        ("backthreequarter", back_three, Vector((0, 1, 0)), False),
        ("threequarter", three, Vector((0, 1, 0)), False),
    ]


def camera_basis(direction, up):
    """Blender rotation whose -Z looks along -direction, with the given up, from recipe vectors."""
    z = direction.normalized()
    x = up.cross(z).normalized()
    y = z.cross(x)
    turn = RECIPE_TO_BLENDER.to_3x3() @ Matrix((x, y, z)).transposed()
    return turn


def setup_world(scene):
    world = bpy.data.worlds.new("Studio")
    scene.world = world
    if bpy.app.version < (5, 0, 0):
        world.use_nodes = True
    nodes, links = world.node_tree.nodes, world.node_tree.links
    background = nodes.get("Background")
    coords = nodes.new("ShaderNodeTexCoord")
    split = nodes.new("ShaderNodeSeparateXYZ")
    height = nodes.new("ShaderNodeMath")
    height.operation = "MULTIPLY_ADD"
    height.inputs[1].default_value = 0.5
    height.inputs[2].default_value = 0.5
    ramp = nodes.new("ShaderNodeValToRGB")
    links.new(coords.outputs["Generated"], split.inputs[0])
    links.new(split.outputs["Z"], height.inputs[0])
    links.new(height.outputs[0], ramp.inputs["Fac"])
    # A soft studio, from straight down (0) to straight up (1): a dark floor, a bright band at
    # the horizon for metal to catch, and a pale sky.
    elements = ramp.color_ramp.elements
    elements[0].position, elements[0].color = 0.0, (0.05, 0.05, 0.05, 1)
    elements[1].position, elements[1].color = 0.85, (0.62, 0.66, 0.72, 1)
    for position, shade in ((0.40, 0.22), (0.50, 0.95), (0.58, 0.55)):
        elements.new(position).color = (shade, shade, shade * 0.98, 1)
    links.new(ramp.outputs["Color"], background.inputs["Color"])
    background.inputs["Strength"].default_value = 0.9


def setup_render(scene, width, height):
    engines = bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items.keys()
    engine = next(e for e in ("BLENDER_EEVEE", "BLENDER_EEVEE_NEXT", "CYCLES") if e in engines)
    scene.render.engine = engine
    # Without a graphics card (a build server, a cloud machine) full-quality pictures take minutes.
    # ARIGSTUDIO_SAMPLES asks for quicker, rougher ones.
    asked = os.environ.get("ARIGSTUDIO_SAMPLES", "").strip()
    if asked and not (asked.isdecimal() and 1 <= int(asked) <= 4096):
        raise RecipeError(f'ARIGSTUDIO_SAMPLES should be a whole number from 1 to 4096, not "{asked}". Fix that setting or remove it.')
    samples = int(asked) if asked else 64
    if engine == "CYCLES":
        scene.cycles.samples = samples
        scene.cycles.use_denoising = True
    else:
        scene.eevee.taa_render_samples = samples
        if hasattr(scene.eevee, "use_raytracing"):
            scene.eevee.use_raytracing = not asked
    scene.render.resolution_x = width
    scene.render.resolution_y = height
    scene.render.resolution_percentage = 100
    scene.render.film_transparent = True
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    scene.render.image_settings.color_depth = "8"
    scene.view_settings.view_transform = "AgX"
    return engine


def area_light(name, power, size):
    data = bpy.data.lights.new(name, "AREA")
    data.energy = power
    data.size = size
    obj = bpy.data.objects.new(name, data)
    bpy.context.scene.collection.objects.link(obj)
    return obj


def render_views(props, folder, width, height, exposure):
    scene = bpy.context.scene
    setup_world(scene)
    engine = setup_render(scene, width, height)
    scene.view_settings.exposure = exposure
    points = [prop.matrix_world @ v.co for prop in props for v in prop.data.vertices]
    low = Vector((min(p[i] for p in points) for i in range(3)))
    high = Vector((max(p[i] for p in points) for i in range(3)))
    centre = (low + high) / 2
    reach = (high - low).length

    camera_data = bpy.data.cameras.new("Camera")
    camera = bpy.data.objects.new("Camera", camera_data)
    scene.collection.objects.link(camera)
    scene.camera = camera
    camera_data.clip_start = 0.01
    camera_data.clip_end = reach * 20 + 10
    camera_data.sensor_fit = "AUTO"

    # Lights travel with the camera, so every side is lit the same way: key, fill and rim.
    rig = [(area_light("Key", 240 * reach ** 2, reach), Vector((-0.8, 0.9, 1.1))),
           (area_light("Fill", 70 * reach ** 2, reach * 1.5), Vector((1.0, 0.1, 0.9))),
           (area_light("Rim", 160 * reach ** 2, reach * 0.8), Vector((0.7, 0.8, -1.1)))]

    aspect = width / height
    margin = 1.1
    plans = []
    for name, direction, up, flat in views():
        turn = camera_basis(direction, up)
        local = [turn.transposed() @ (p - centre) for p in points]
        x0, x1 = min(p.x for p in local), max(p.x for p in local)
        y0, y1 = min(p.y for p in local), max(p.y for p in local)
        if flat:
            need = max(y1 - y0, (x1 - x0) / aspect) * margin if aspect < 1 else max(x1 - x0, (y1 - y0) * aspect) * margin
            plans.append([name, turn, centre + turn @ Vector(((x0 + x1) / 2, (y0 + y1) / 2, 0)), need, True])
        else:
            plans.append([name, turn, centre, local, False])

    # The four side views share one scale so sizes compare; above and below share another.
    for group in (("front", "left", "back", "right"), ("above", "below")):
        shared = max(p[3] for p in plans if p[0] in group)
        for p in plans:
            if p[0] in group:
                p[3] = shared

    lens = 50.0
    half = 18.0 / lens  # sensor 36 mm across the longer side
    tan_x, tan_y = (half, half / aspect) if aspect >= 1 else (half * aspect, half)
    files = []
    for name, turn, aim, fit, flat in plans:
        back = turn @ Vector((0, 0, 1))
        if flat:
            camera_data.type = "ORTHO"
            camera_data.ortho_scale = fit
            distance = reach * 3 + 1
        else:
            camera_data.type = "PERSP"
            camera_data.lens = lens
            distance = max(max(p.z + abs(p.x) / (tan_x / margin), p.z + abs(p.y) / (tan_y / margin)) for p in fit)
        camera.matrix_world = Matrix.Translation(aim + back * distance) @ turn.to_4x4()
        for light, offset in rig:
            spot = aim + turn @ (offset * reach * 1.6)
            light.matrix_world = Matrix.Translation(spot) @ (centre - spot).to_track_quat("-Z", "Y").to_matrix().to_4x4()
        path = os.path.join(folder, name + ".png")
        scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        files.append(path)
        say(f"rendered {name}")
    return engine, files, high - low


# ---------------------------------------------------------------- main

def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    parser = argparse.ArgumentParser(prog="build_prop.py")
    parser.add_argument("--recipe", required=True)
    parser.add_argument("--glb", required=True)
    parser.add_argument("--views")
    parser.add_argument("--report")
    parser.add_argument("--panel", nargs=2, type=int, default=[432, 686])
    parser.add_argument("--collision", action="store_true")
    options = parser.parse_args(argv)

    if bpy.app.version < (4, 2, 0):
        raise RecipeError(f"This needs Blender 4.2 or newer; this one is {bpy.app.version_string}.")
    try:
        with open(options.recipe, encoding="utf-8") as file:
            recipe = json.load(file)
    except json.JSONDecodeError as problem:
        raise RecipeError(f"The recipe is not valid JSON (line {problem.lineno}): {problem.msg}.") from None

    for obj in list(bpy.data.objects):
        bpy.data.objects.remove(obj)
    props, name = build_prop(recipe)

    hulls = []
    if options.collision:
        here = os.path.dirname(os.path.abspath(__file__))
        if here not in sys.path:
            sys.path.insert(0, here)
        import collision
        hulls = collision.add_collision(recipe, props)
        say(f"added {len(hulls)} collision shapes")

    os.makedirs(os.path.dirname(os.path.abspath(options.glb)), exist_ok=True)
    bpy.ops.export_scene.gltf(filepath=options.glb, export_format="GLB", export_yup=True,
                              export_apply=True, export_cameras=False, export_lights=False)
    say("saved " + options.glb)
    if hulls:
        # The pictures show the prop itself.
        collision.remove_collision(hulls)

    engine, files, size = None, [], None
    if options.views:
        # Blender takes a relative picture path from the drive's root, not the working folder.
        folder = os.path.abspath(options.views)
        os.makedirs(folder, exist_ok=True)
        # The studio lights wash colours out. Newer recipes are shown closer to the colours they
        # ask for; older ones keep the pictures they have always had.
        exposure = -1.3 if recipe.get("format") == FORMAT_2 else 0.0
        engine, files, size = render_views(props, folder, *options.panel, exposure)

    meshes = [prop.data for prop in props]
    if size is None:
        points = [v.co for mesh in meshes for v in mesh.vertices]
        size = Vector((max(p[i] for p in points) - min(p[i] for p in points) for i in range(3)))
    report = {
        "name": name,
        "blender": bpy.app.version_string,
        "renderer": engine,
        "points": sum(len(mesh.vertices) for mesh in meshes),
        "triangles": sum(len(p.vertices) - 2 for mesh in meshes for p in mesh.polygons),
        "materials": [m.name if m else "" for mesh in meshes for m in mesh.materials],
        # Width, height and depth in metres, back in aRigStudio's frame.
        "size": [round(size.x, 4), round(size.z, 4), round(size.y, 4)],
        "views": [os.path.splitext(os.path.basename(f))[0] for f in files],
    }
    if options.collision:
        report["collision"] = len(hulls)
    if options.report:
        with open(options.report, "w", encoding="utf-8") as file:
            json.dump(report, file, indent=2)
    say("done")


if __name__ == "__main__":
    try:
        main()
    except RecipeError as problem:
        print("ARIG-ERROR: " + str(problem), flush=True)
        sys.exit(3)
