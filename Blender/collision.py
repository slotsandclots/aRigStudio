# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 the aRigStudio authors.
#
# Works out simple collision for a prop: a few closed, convex hulls that a game can test cheaply.
# build_prop.py uses it for --collision and build_place.py for --unreal. It reads the recipe, not
# the finished mesh, because the recipe still says which box is a wall and which is its doorway.
#
# What has to be right is what a player notices: doorways stay open, there is room under a table,
# and nothing invisible sticks out into the way. Details a player can't feel are left out.

import functools
import math
import os
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector

# Blender doesn't look for modules next to the script it runs. No __pycache__ either: this folder
# may be inside Program Files.
sys.dont_write_bytecode = True
if os.path.dirname(os.path.abspath(__file__)) not in sys.path:
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import build_prop as prop  # noqa: E402

MOST = 32          # hulls per prop
SLACK = 0.03       # how far, in metres, a hull may be from the real surface
OPENING = 0.15     # a hole through something is kept open when it is at least this wide both ways
RECESS = 0.30      # a hole that stops partway is kept open when it is at least this big every way
SLIVER = 0.002     # what is left beside a cut is ignored when thinner than this


class Hull:
    """A convex solid: its corners, its flat sides as (outward normal, distance), and its volume."""

    def __init__(self, corners, triangles, axes):
        self.corners, self.triangles, self.axes = corners, triangles, axes
        self.low = Vector([min(c[i] for c in corners) for i in range(3)])
        self.high = Vector([max(c[i] for c in corners) for i in range(3)])
        self.middle = middle = sum(corners, Vector()) / len(corners)
        self.volume = sum((corners[a] - middle).dot((corners[b] - middle).cross(corners[c] - middle)) for a, b, c in triangles) / 6
        # How much of it is really solid. Joining hulls takes in empty space, and this keeps count.
        self.filled = self.volume

    @functools.cached_property
    def sides(self):
        corners, out = self.corners, []
        for a, b, c in self.triangles:
            across = (corners[b] - corners[a]).cross(corners[c] - corners[a])
            if across.length < 1e-10:
                continue
            normal = across.normalized()
            distance = max(map(normal.dot, corners))
            if not any(normal.dot(n) > 0.99999 and abs(distance - d) < 1e-4 for n, d in out):
                out.append((normal, distance))
        return out

    @functools.cached_property
    def flats(self):
        """The sides again, as a table to test many points at once."""
        return np.array([n for n, _ in self.sides]).T, np.array([d for _, d in self.sides])

    def extent(self, axis):
        along = list(map(axis.dot, self.corners))
        return max(along) - min(along)

    def extents(self):
        return sorted(self.extent(a) for a in self.axes)

    def way_out(self, start, direction):
        """How far a point inside has to go in a direction to leave."""
        return min(((d - n.dot(start)) / n.dot(direction) for n, d in self.sides if n.dot(direction) > 1e-6), default=math.inf)


def hull_of(points, axes, tidy=True):
    """The convex hull of some points, or None when they are flat or in one place."""
    bm = bmesh.new()
    try:
        # Points within a tenth of a millimetre count as one, which avoids needle triangles.
        for p in {tuple(round(v, 4) for v in p): p for p in points}.values():
            bm.verts.new(p)
        if len(bm.verts) < 4:
            return None
        bmesh.ops.convex_hull(bm, input=list(bm.verts))
        bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context="VERTS")
        if len(bm.verts) < 4 or len(bm.faces) < 4:
            return None
        # A flat side comes back as triangles that are a hair off flat. Make it one side again.
        if tidy:
            bmesh.ops.dissolve_limit(bm, angle_limit=math.radians(0.3), verts=list(bm.verts), edges=list(bm.edges))
        bmesh.ops.triangulate(bm, faces=list(bm.faces))
        bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
        if bm.calc_volume(signed=True) < 0:
            bmesh.ops.reverse_faces(bm, faces=list(bm.faces))
        bm.verts.index_update()
        hull = Hull([v.co.copy() for v in bm.verts], [tuple(v.index for v in f.verts) for f in bm.faces], axes)
        return hull if hull.volume > 1e-9 else None
    finally:
        bm.free()


def clip(hull, normal, distance):
    """The part of a hull on the inner side of a flat side, or None when nothing worth keeping is."""
    if hull is None:
        return None
    heights = [normal.dot(c) - distance for c in hull.corners]
    if max(heights) <= 1e-5:
        return hull
    if min(heights) > -SLIVER:
        return None
    points = [c for c, h in zip(hull.corners, heights) if h <= 0]
    for triangle in hull.triangles:
        for a, b in zip(triangle, triangle[1:] + triangle[:1]):
            if heights[a] < 0 < heights[b]:
                points.append(hull.corners[a].lerp(hull.corners[b], heights[a] / (heights[a] - heights[b])))
    return hull_of(points, hull.axes)


def apart(a, b, gap=0.0):
    return any(a.low[i] > b.high[i] + gap or b.low[i] > a.high[i] + gap for i in range(3))


def overlap(a, b):
    """The solid two hulls share, or None."""
    if apart(a, b):
        return None
    for normal, distance in b.sides:
        a = clip(a, normal, distance)
        if a is None:
            return None
    return a


def shared(a, b):
    both = overlap(a, b)
    return both.volume if both else 0.0


def leftovers(hull, cutter):
    """A hull with a convex cutter taken out, as convex pieces: beside it, above it and so on."""
    if apart(hull, cutter) or overlap(hull, cutter) is None:
        return [hull]
    out, rest, sides = [], hull, list(cutter.sides)
    while rest and sides:
        # Biggest piece first, so a wall splits into its two full-height ends and a lintel.
        beyond = [(piece.volume, i, piece) for i, (n, d) in enumerate(sides) if (piece := clip(rest, -n, -d))]
        if not beyond:
            break
        _, i, piece = max(beyond, key=lambda b: b[:2])
        out.append(piece)
        rest = clip(rest, *sides.pop(i))
    return out


def matters(hull, cutter):
    """The opening a cutter makes in a hull, when a player could notice it being closed."""
    hole = overlap(hull, cutter)
    if hole is None:
        return None
    for axes in (hull.axes, cutter.axes):
        sizes = [hole.extent(a) for a in axes]
        if min(sizes) >= RECESS:
            return hole
        for i, axis in enumerate(axes):
            through = all(hull.way_out(hole.middle, way) <= cutter.way_out(hole.middle, way) + 0.005 for way in (axis, -axis))
            if through and min(sizes[:i] + sizes[i + 1:]) >= OPENING:
                return hole
    return None


# ---------------------------------------------------------------- shapes to hulls

def laid(points, spec):
    """Points of a shape that stands on y, turned to its axis exactly as the shape itself is."""
    bm = bmesh.new()
    for p in points:
        bm.verts.new(p)
    prop.lay_along(bm, spec.get("axis", "y"), "shape")
    out = [v.co.copy() for v in bm.verts]
    bm.free()
    return out


def circle(radius, height, sides, start=0.0, turn=2 * math.pi):
    angles = [start + turn * k / sides for k in range(sides)]
    return [Vector((radius * math.sin(a), height, radius * math.cos(a))) for a in angles]


def shape_points(spec):
    bm = prop.shape_mesh(spec, "shape")
    out = [v.co.copy() for v in bm.verts]
    bm.free()
    return out


def fewer_sides(spec, most):
    return dict(spec, sides=min(int(spec.get("sides", most)), most))


def spin_points(spec, cutting):
    loop = spec.get("loop", False)
    given = prop.point_list(spec["profile"], 2, 2, "profile", "")
    profile = prop.curve_points(given, spec.get("smooth", False), loop, "profile", axis_ends=True)
    inner, outer = min(p.x for p in profile), max(p.x for p in profile)
    if loop and (cutting or inner * 2 >= RECESS):
        # A ring: wedges side by side, as many as keep their flat inner sides out of the hole.
        count = max(6, min(16, math.ceil(math.pi / math.acos(max(0.0, 1 - SLACK / max(inner, SLACK))))))
        step = 2 * math.pi / count
        return [laid([q for p in profile for q in circle(p.x, p.y, 3, k * step, step * 1.5)], spec) for k in range(count)]

    # Anything else is as wide as its outside at each height; a bowl counts as full. It is one
    # hull, or one each for the foot, stem and head when a single hull would be much too fat.
    heights = sorted({round(p.y, 5) for p in profile})
    if len(heights) < 2:
        return []

    def width(y):
        found = [0.0]
        for a, b in zip(profile, profile[1:] + ([profile[0]] if loop else [])):
            if min(a.y, b.y) <= y <= max(a.y, b.y) and abs(a.y - b.y) > 1e-9:
                found.append(a.x + (b.x - a.x) * (y - a.y) / (b.y - a.y))
        return max(found)

    nudge = 1e-6
    above = [width(y + nudge) for y in heights]
    below = [width(y - nudge) for y in heights]
    sides = 16 if outer < 1 else 24
    if "sides" in spec:
        sides = min(sides, int(spec["sides"]))
    out = []

    def split(i, j):
        rows = [(heights[i], above[i])] + [(heights[m], w) for m in range(i + 1, j) for w in (below[m], above[m])] + [(heights[j], below[j])]
        worst, where = SLACK, None
        for m in range(i + 1, j):
            y, here = heights[m], min(below[m], above[m])
            span = max((a[1] + (b[1] - a[1]) * (y - a[0]) / (b[0] - a[0])
                        for a in rows if a[0] < y for b in rows if b[0] > y), default=here)
            if max(span, below[m], above[m]) - here > worst:
                worst, where = max(span, below[m], above[m]) - here, m
        if where is None:
            out.append(laid([p for y, w in rows for p in (circle(w, y, sides) if w > 1e-5 else [Vector((0, y, 0))])], spec))
        else:
            split(i, where)
            split(where, j)

    split(0, len(heights) - 1)
    return out


def sweep_points(spec, cutting):
    if "radius" in spec:
        spec = fewer_sides(spec, 8 if spec["radius"] < 0.25 else 16)
        around = spec["sides"]
    else:
        around = 4
    points = shape_points(spec)
    size = max(max(p[i] for p in points) - min(p[i] for p in points) for i in range(3))
    if size < RECESS and not cutting:
        return [points]
    rings = [points[i:i + around] for i in range(0, len(points), around)]
    if spec.get("loop", False):
        rings.append(rings[0])
    centres = [sum(ring, Vector()) / around for ring in rings]

    def straight(i, j):
        chord = centres[j] - centres[i]
        if chord.length < 1e-6:
            return False
        way = chord.normalized()
        return all((c - centres[i] - way * way.dot(c - centres[i])).length < SLACK for c in centres[i + 1:j])

    out, start = [], 0
    while start < len(rings) - 1:
        end = start + 1
        while end + 1 < len(rings) and straight(start, end + 1):
            end += 1
        out.append([p for ring in rings[start:end + 1] for p in ring])
        start = end
    return out


def convex_parts(spec, cutting=False):
    """A shape as lists of points, each list the corners of one convex piece."""
    shape = spec["shape"]
    if shape == "spin":
        return spin_points(spec, cutting)
    if shape == "sweep":
        return sweep_points(spec, cutting)
    if shape in ("cylinder", "cone"):
        widest = max(spec["radius"], spec.get("topRadius", 0))
        return [shape_points(fewer_sides(spec, 16 if widest < 1 else 24))]
    if shape == "sphere":
        return [shape_points(fewer_sides(spec, 12))]
    return [shape_points(spec)]


def placed(spec, cutting=False):
    """Every copy of a shape as hulls, in the recipe's frame."""
    place = Matrix.Translation(Vector(spec.get("at", [0, 0, 0]))) @ prop.turn_matrix(spec.get("turn", [0, 0, 0]))
    parts = convex_parts(spec, cutting)
    out = []
    for copy in prop.copies(spec, "shape"):
        matrix = copy @ place
        axes = [matrix.to_3x3() @ Vector(a) for a in ((1, 0, 0), (0, 1, 0), (0, 0, 1))]
        out += [hull for points in parts if (hull := hull_of([matrix @ p for p in points], axes))]
    return out


def ring_holes(spec):
    """The holes through a ring's copies, when they are wide enough to matter."""
    given = prop.point_list(spec["profile"], 2, 2, "profile", "")
    inner = min(p.x for p in given)
    if inner * 2 < RECESS:
        return []
    low, high = min(p.y for p in given), max(p.y for p in given)
    # A little smaller than the hole, because the wedges round it have flat inner sides.
    hole = {"shape": "cylinder", "radius": inner * 0.95, "length": max(high - low, SLIVER * 2), "axis": "y"}
    middle = Matrix.Translation(Vector((0, (low + high) / 2, 0)))
    points = laid([middle @ p for p in shape_points(fewer_sides(hole, 16))], spec)
    place = Matrix.Translation(Vector(spec.get("at", [0, 0, 0]))) @ prop.turn_matrix(spec.get("turn", [0, 0, 0]))
    axes = [Vector((1, 0, 0)), Vector((0, 1, 0)), Vector((0, 0, 1))]
    return [h for copy in prop.copies(spec, "shape") if (h := hull_of([copy @ place @ p for p in points], axes))]


def thickness(spec, hull):
    """How thick a long part is, however it bends."""
    if spec["shape"] != "sweep":
        return hull.extents()[1]
    return 2 * spec["radius"] if "radius" in spec else max(spec["size"])


def cutters(spec):
    """The convex cutters of a cut. One that would carve far more than the real cut does is left out."""
    if spec["shape"] in ("spin", "sweep"):
        bm = prop.shape_mesh(spec, "cut")
        real = abs(bm.calc_volume(signed=True)) * len(prop.copies(spec, "cut"))
        bm.free()
        found = placed(spec, True)
        return found if sum(h.volume for h in found) < real * 1.3 else []
    return placed(spec, True)


# ---------------------------------------------------------------- fewer hulls

def inside(small, big, slack):
    return all(n.dot(c) <= d + slack for n, d in big.sides for c in small.corners)


# Spots spread over a triangle, as shares of its three corners.
SPOTS = np.array([(a / 6, b / 6, (6 - a - b) / 6) for a in range(7) for b in range(7 - a)])


def stand_off(joined, a, b):
    """How far, at worst, the surface of two joined hulls is from both of them: how much of a
    wall you can't see it makes."""
    corners = np.array(joined.corners)[np.array(joined.triangles)]
    points = (SPOTS @ corners).reshape(-1, 3)
    return float(np.minimum(*((points @ normals - distances).max(axis=1) for normals, distances in (a.flats, b.flats))).max())


class Joiner:
    """Joins neighbours until there are few enough, never closing an opening."""

    def __init__(self, hulls, openings):
        self.hulls = dict(enumerate(hulls))
        self.openings = sorted(openings, key=lambda o: -o.volume)
        self.next = len(hulls)
        self.joins, self.costs, self.closing = {}, {}, {}

    def join_of(self, i, j):
        """The hull that would take the place of two."""
        key = (min(i, j), max(i, j))
        if key not in self.joins:
            a, b = self.hulls[i], self.hulls[j]
            joined = hull_of(a.corners + b.corners, a.axes if a.volume >= b.volume else b.axes)
            # What the two share counts once. Their boxes' overlap is close enough and quick.
            both = min(a.volume, b.volume, math.prod(max(0.0, min(a.high[k], b.high[k]) - max(a.low[k], b.low[k])) for k in range(3)))
            joined.filled = a.filled + b.filled - both
            self.joins[key] = joined
        return self.joins[key]

    def cost(self, i, j):
        """How bad joining two hulls would be. An unseen wall is worse the further it stands from
        anything. Between equals the ones that fill less space, and then the smaller ones, go first."""
        key = (min(i, j), max(i, j))
        if key not in self.costs:
            joined = self.join_of(i, j)
            self.costs[key] = stand_off(joined, self.hulls[i], self.hulls[j]) + max(0.0, joined.volume - joined.filled) + 0.01 * joined.volume
        return self.costs[key]

    def closes(self, i, j, joined):
        key = (min(i, j), max(i, j))
        if key not in self.closing:
            a, b = self.hulls[i], self.hulls[j]
            self.closing[key] = any(shared(joined, o) > shared(a, o) + shared(b, o) + 0.02 * o.volume
                                    for o in self.openings if not apart(joined, o))
        return self.closing[key]

    def neighbours(self, i, count):
        """The hulls nearest to one."""
        a = self.hulls[i]

        def distance(j):
            b = self.hulls[j]
            gap = sum(max(0.0, a.low[k] - b.high[k], b.low[k] - a.high[k]) ** 2 for k in range(3))
            return gap, (a.middle - b.middle).length_squared, j
        return sorted((j for j in self.hulls if j != i), key=distance)[:count]

    def join(self, i, j, joined):
        del self.hulls[i], self.hulls[j]
        for known in (self.joins, self.costs, self.closing):
            for key in [k for k in known if i in k or j in k]:
                del known[key]
        self.hulls[self.next] = joined
        self.next += 1

    def best(self, count, allowed):
        """The cheapest join that is allowed and closes no opening, as (i, j, joined), or None."""
        found = {}
        for i in self.hulls:
            for j in self.neighbours(i, count):
                if (min(i, j), max(i, j)) not in found and allowed(joined := self.join_of(i, j)):
                    found[min(i, j), max(i, j)] = (self.cost(i, j), joined)
        for (i, j), (_, joined) in sorted(found.items(), key=lambda f: (f[1][0], f[0])):
            if not self.closes(i, j, joined):
                return i, j, joined
        return None

    def run(self, most):
        # Boards with hardly a gap between them are one floor, and a row of cans on a shelf is one
        # lump, however few hulls there are.
        def close(joined):
            empty = joined.volume - joined.filled
            return empty < min(0.003, 0.06 * joined.volume) or empty < 0.0005 and joined.extents()[2] < 0.6

        while len(self.hulls) > 1 and (found := self.best(6, close)):
            self.join(*found)
        while len(self.hulls) > most:
            found = self.best(8, lambda joined: True) or self.best(len(self.hulls), lambda joined: True)
            if found:
                self.join(*found)
            else:
                # Every join would close an opening, so the smallest one has to go.
                self.openings.pop()
                self.closing.clear()
        return [self.hulls[i] for i in sorted(self.hulls)]


def finished(hull):
    """The hull as it is saved, with at most about 60 corners, which is as many as engines like."""
    corners = hull.corners
    if len(corners) > 60:
        ways = []
        for k in range(56):
            up = 1 - 2 * (k + 0.5) / 56
            turn = k * math.pi * (3 - math.sqrt(5))
            ways.append(Vector((math.cos(turn) * math.sqrt(1 - up * up), up, math.sin(turn) * math.sqrt(1 - up * up))))
        corners = [max(corners, key=way.dot) for way in ways]
    # Tidying may leave a side slightly bent, so this goes round the corners that are left once more.
    return hull_of(corners, hull.axes, tidy=False) or hull


def hulls_for(recipe, meshes=()):
    """The collision hulls of a checked, resolved recipe, in the recipe's frame.

    meshes are the finished prop's (in Blender's frame), only used when no part is worth a hull of
    its own, such as for a coin or a sign that is all lettering.
    """
    glowing = {name for name, look in (recipe.get("materials") or {}).items() if look.get("glow", 0) > 0}
    found, openings = [], []
    for spec in recipe["parts"]:
        # A recipe can leave a part out here, or list one that is only ever felt.
        if spec["shape"] == "text" or spec.get("collision") == "none":
            continue
        cuts = [c for cut in spec.get("cuts", []) for c in cutters(cut)]
        if spec["shape"] == "spin" and spec.get("loop", False):
            openings += ring_holes(spec)
        for whole in placed(spec):
            if spec.get("material") in glowing and thickness(spec, whole) < 0.04:
                # Neon tubes and light strips.
                continue
            pieces = [whole]
            for cutter in cuts:
                if apart(whole, cutter):
                    continue
                opening = matters(whole, cutter)
                if opening:
                    openings.append(opening)
                kept = []
                for piece in pieces:
                    rest = leftovers(piece, cutter)
                    # A cut that only trims an end off costs nothing to follow, however small.
                    kept += rest if opening or len(rest) < 2 else [piece]
                pieces = kept
            found += pieces

    if found:
        size = max(max(h.high[i] for h in found) - min(h.low[i] for h in found) for i in range(3))
        # A bottle needs a closer fit than a market stall.
        slack = min(SLACK, size * 0.06)
        kept = []
        for hull in sorted(found, key=lambda h: -h.volume):
            sizes = hull.extents()
            if sizes[2] < slack * 1.3 or sizes[1] < slack / 2 or any(inside(hull, big, slack) for big in kept):
                continue
            kept.append(hull)
        found = Joiner(kept, openings).run(MOST) if kept else []
    if not found:
        back = prop.RECIPE_TO_BLENDER.inverted()
        points = [back @ v.co for mesh in meshes for v in mesh.vertices]
        axes = [Vector((1, 0, 0)), Vector((0, 1, 0)), Vector((0, 0, 1))]
        # Lettering can be paper-thin; a hull needs some thickness.
        thick = [p + a * s for p in points for a in axes for s in (-0.002, 0.002)]
        found = [h for h in [hull_of(points, axes) or hull_of(thick, axes)] if h]
    return [finished(h) for h in sorted(found, key=lambda h: -h.volume)]


def add_collision(recipe, props):
    """Adds the hulls next to a finished prop as objects named the way Unreal's importer looks for."""
    solid = props[0]
    out = []
    for i, hull in enumerate(hulls_for(recipe, [p.data for p in props])):
        name = f"UCX_{solid.data.name}_{i + 1:02d}"
        mesh = bpy.data.meshes.new(name)
        mesh.from_pydata([prop.RECIPE_TO_BLENDER @ c for c in hull.corners], [], hull.triangles)
        # Smooth shading keeps each corner one point in the file. Nothing ever draws these.
        mesh.shade_smooth()
        obj = bpy.data.objects.new(name, mesh)
        obj.matrix_world = solid.matrix_world.copy()
        bpy.context.scene.collection.objects.link(obj)
        out.append(obj)
    return out


def remove_collision(hulls):
    for obj in hulls:
        mesh = obj.data
        bpy.data.objects.remove(obj)
        bpy.data.meshes.remove(mesh)
