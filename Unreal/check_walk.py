# Walks a pretend player through a place built with "build-place ... for unreal", without Unreal:
#
#   python3 Unreal/check_walk.py FOLDER --walk "0,0,3 > 0,0,-3 > 2,2.8,-3"    must get to each spot in turn
#                                       --blocked "0,0,3 > 0,0,-3"            must not get there
#                                       --stand 2,2.8,-3                      something to stand on, and room for it
#                                       --routes Docs/examples/walks/motel-room.json     the same, kept in a file
#                                       --level -0.12       as if the place stood on level ground at this height
#   python3 Unreal/check_walk.py        tests the checker itself on small made-up places
#
# Spots are x, y, z in metres in the recipe's frame, at the player's feet. Everything but FOLDER can be
# given more than once. It ends with code 1 when anything is not as it should be, 2 when it can't read
# what it was given.
#
# It reads only what Unreal will get: layout.json and the UCX_ shapes in pieces/*.glb, and the ground's
# own surface. It shares no code with the recipe reader or the builder, so it can catch their mistakes.
#
# How it works. The player is an upright capsule. For one spot on the plan, every solid (a convex shape,
# or one triangle of the ground) rules out one stretch of heights for the feet. Both ends of that stretch
# are where the capsule's round end just touches one of the solid's corners, edges or faces, so they are
# worked out exactly, with no boxes or samples. Walking is then a matter of small moves on the plan: the
# feet go on the highest thing they fit on that is no more than a step up or down.
#
# Where it differs from Unreal's CharacterMovement:
# - It has no speed. Someone who walks off an edge drops straight down, so a gap that a running player
#   sails over counts as a fall here. There is no jumping, crouching or swimming.
# - It heads straight for the next spot and slides along what it meets, in steps of 5 degrees. It never
#   steers around things by itself: give the route a corner there.
# - Unreal floats the capsule about 2 cm over the floor. Here it touches, is 2 cm taller, and 1 mm thinner.
# - A step is measured to the point that is touched, as in Unreal, but it is taken in one small move.
# - A drop of more than 1 m fails a route even if the player lands well: it is meant to be walked.
# - Drawn surfaces are not solid. If Unreal loses the UCX_ shapes, place_in_unreal.py uses those instead.

import argparse
import itertools
import json
import math
import os
import struct
import sys
import tempfile
import time

import numpy as np

RADIUS, HEIGHT, STEP, SLOPE = 0.34, 1.76, 0.45, 44.0   # Unreal's own player, in metres and degrees
SKIN = 0.001        # the capsule is this much thinner, so things may touch it
MOVE = 0.025        # one small move on the plan
FLOAT = 0.02        # Unreal holds the capsule this far over the floor, so its head is that much higher
DROP = 1.0          # a route may not go down more than this at once
NEAR = 0.05         # how close to a spot counts as there, sideways, and in height on a level floor
NEAR_ROUND = 0.15   # and in height on slopes and edges, where the round end rides higher
TINY = 1e-5
CELL = 1.0
PATIENCE = 400      # this many small moves without getting any closer means stuck

R = RADIUS - SKIN
H = HEIGHT + FLOAT - SKIN
# The most that the floor rises in one move when it is a slope and not a step.
CREEP = MOVE * math.tan(math.radians(SLOPE)) * 1.2
WALKABLE = math.cos(math.radians(SLOPE)) - 1e-6
FORMAT, ROUTES = "aRigStudio place layout 1", "aRigStudio walk routes 1"


class Unreadable(Exception):
    pass


# ---------------------------------------------------------------- reading the files

KINDS = {5120: "i1", 5121: "u1", 5122: "<i2", 5123: "<u2", 5125: "<u4", 5126: "<f4"}
WIDE = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4}


def turn_of(q):
    x, y, z, w = np.array(q, float) / np.linalg.norm(q)
    return np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                     [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                     [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])


def read_glb(path):
    """Every mesh in a GLB as (name, points, triangles), with its nodes' moves applied."""
    with open(path, "rb") as file:
        data = file.read()
    if len(data) < 20 or data[:4] != b"glTF":
        raise Unreadable(f"{path} is not a GLB file.")
    at, doc, binary = 12, None, b""
    while at + 8 <= len(data):
        size, kind = struct.unpack_from("<II", data, at)
        chunk = data[at + 8:at + 8 + size]
        if kind == 0x4E4F534A:
            doc = json.loads(chunk)
        elif kind == 0x004E4942 and not binary:
            binary = chunk
        at += 8 + size
    if doc is None:
        raise Unreadable(f"{path} has no contents list. Build the place again.")

    def table(index):
        spec = doc["accessors"][index]
        if "sparse" in spec or "bufferView" not in spec:
            raise Unreadable(f"{path} is packed in a way this check can't read.")
        view = doc["bufferViews"][spec["bufferView"]]
        if "uri" in doc["buffers"][view["buffer"]] or view.get("extensions"):
            raise Unreadable(f"{path} is packed in a way this check can't read.")
        kind, wide, count = np.dtype(KINDS[spec["componentType"]]), WIDE[spec["type"]], spec["count"]
        start = view.get("byteOffset", 0) + spec.get("byteOffset", 0)
        stride = view.get("byteStride") or kind.itemsize * wide
        return np.ndarray((count, wide), kind, binary, start, (stride, kind.itemsize)).copy()

    out, nodes = [], doc.get("nodes", [])

    def visit(index, above):
        node = nodes[index]
        if "matrix" in node:
            own = np.array(node["matrix"], float).reshape(4, 4).T
        else:
            own = np.eye(4)
            own[:3, :3] = turn_of(node.get("rotation", [0, 0, 0, 1])) * np.array(node.get("scale", [1, 1, 1]), float)
            own[:3, 3] = node.get("translation", [0, 0, 0])
        full = above @ own
        if "mesh" in node:
            mesh = doc["meshes"][node["mesh"]]
            points, triangles, before = [], [], 0
            for part in mesh["primitives"]:
                if part.get("mode", 4) != 4:
                    continue
                here = table(part["attributes"]["POSITION"]).astype(float)
                order = table(part["indices"]).astype(np.int64) if "indices" in part else np.arange(len(here))
                points.append(here @ full[:3, :3].T + full[:3, 3])
                triangles.append(order.reshape(-1, 3) + before)
                before += len(here)
            if points:
                names = [node.get("name", ""), mesh.get("name", "")]
                name = next((n for n in names if n.startswith("UCX_")), names[0] or names[1])
                out.append((name, np.concatenate(points), np.concatenate(triangles)))
        for child in node.get("children", []):
            visit(child, full)

    scenes = doc.get("scenes")
    tops = scenes[doc.get("scene", 0)].get("nodes", []) if scenes else range(len(nodes))
    for top in tops:
        visit(top, np.eye(4))
    return out


def welded(points, triangles):
    """The same surface with one point at each corner and no triangles without an area."""
    _, first, same = np.unique(np.round(points, 5), axis=0, return_index=True, return_inverse=True)
    triangles = same.reshape(-1)[triangles]
    a, b, c = triangles.T
    return points[first], triangles[(a != b) & (b != c) & (c != a)]


class Hull:
    """One UCX_ shape: corners, edges and faces with outward normals, and what is wrong with it, if anything."""

    def __init__(self, points, triangles):
        self.points, self.faces = p, f = welded(points, triangles)
        self.wrong = None
        if len(f) < 4 or np.linalg.matrix_rank(p - p.mean(axis=0), tol=1e-4) < 3:
            self.wrong = "is flat, and Unreal needs a solid shape"
        across = np.cross(p[f[:, 1]] - p[f[:, 0]], p[f[:, 2]] - p[f[:, 0]]) if len(f) else np.zeros((0, 3))
        size = np.linalg.norm(across, axis=1)
        longest = max((np.linalg.norm(p[f[:, i]] - p[f[:, i - 1]], axis=1) for i in range(3)), key=lambda s: s.max(initial=0)) if len(f) else size
        # A sliver's direction is mostly rounding. Its edges still count; its face is left to its neighbours.
        self.fair = size > 1e-4 * np.maximum(longest, 1e-3)
        self.normals = across / np.maximum(size, 1e-12)[:, None]
        inward = np.einsum("ij,ij->i", self.normals, p[f[:, 0]] - p.mean(axis=0)) < 0
        self.normals[inward] *= -1
        # Each edge once, with the faces on its two sides.
        sides = {}
        for i, (a, b, c) in enumerate(f.tolist()):
            for one, two in ((a, b), (b, c), (c, a)):
                sides.setdefault((min(one, two), max(one, two)), []).append(i)
        self.edges = np.array(list(sides), np.int64).reshape(-1, 2)
        self.beside = np.array([(s + s)[:2] for s in sides.values()], np.int64).reshape(-1, 2)
        if self.wrong is None:
            out = (p @ self.normals[self.fair].T - np.einsum("ij,ij->i", self.normals, p[f[:, 0]])[self.fair]).max(initial=0)
            if any(len(s) != 2 for s in sides.values()):
                self.wrong = "is not closed, and Unreal would close it its own way"
            elif out > 0.005:
                self.wrong = f"has a dent or a hole {out * 100:.1f} cm deep, which Unreal would fill in"


# ---------------------------------------------------------------- the place

class Column:
    """What rules out heights for the feet at one spot on the plan. `low` and `high` are the ends of each
    solid's stretch, `top` and `under` how high the solid is where it is touched from above and below."""

    def __init__(self, low, high, top, under, up, way, level, owner):
        self.low, self.high, self.top, self.under = low, high, top, under
        self.up, self.way, self.level, self.owner = up, way, level, owner

    def inside(self, y):
        return np.flatnonzero((self.low + TINY < y) & (y < self.high - TINY))

    def floor(self, y):
        """The highest solid at or under some height, or None."""
        under = np.flatnonzero(self.high <= y + TINY)
        return under[np.argmax(self.high[under])] if len(under) else None

    def resting(self, i):
        """What it is like to stand on a solid: (how upright its surface is, height touched, touched right under?)."""
        same = np.flatnonzero(np.abs(self.high - self.high[i]) < 0.002)
        best = same[np.argmax(self.up[same])]
        return self.up[best], self.top[best], self.level[best]


class World:
    def __init__(self, folder, level=None):
        self.level, self.problems, self.cells = level, [], {}
        path = os.path.join(folder, "layout.json")
        if not os.path.isfile(path):
            raise Unreadable(f'There is no layout.json in {folder}. Give the folder that "build-place ... for unreal" made.')
        with open(path, encoding="utf-8") as file:
            layout = json.load(file)
        if layout.get("format") != FORMAT:
            raise Unreadable(f'The layout is "{layout.get("format")}"; this check reads "{FORMAT}".')
        self.title = layout.get("name", folder)

        def load(file):
            path = os.path.join(folder, file)
            if not os.path.isfile(path):
                raise Unreadable(f"{file} is missing from {folder}. Build the place again.")
            return read_glb(path)

        shapes = {}
        for piece in layout["pieces"]:
            hulls = [(name, Hull(p, t)) for name, p, t in load(piece["file"]) if name.startswith("UCX_")]
            if len(hulls) != piece.get("collision", 0):
                self.problems.append(f'{piece["file"]} has {len(hulls)} collision shapes, but layout.json says {piece.get("collision", 0)}.'
                                     + (' Build it "for unreal".' if not hulls else ""))
            self.problems += [f'{name} in {piece["file"]} {hull.wrong}.' for name, hull in hulls if hull.wrong]
            shapes[piece["id"]] = [hull for _, hull in hulls]
        self.names, self.solids, lows, highs = [], [], [], []
        for one in layout["instances"]:
            called = one["name"] if one["name"] == one["piece"] else f'{one["name"]} ({one["piece"]})'
            scale = float(one.get("scale", 1))
            turn, at = turn_of(one["quaternion"]) * scale, np.array(one["at"], float)
            for hull in shapes[one["piece"]]:
                points = hull.points @ turn.T + at
                lows.append(points.min(axis=0))
                highs.append(points.max(axis=0))
                self.solids.append((hull, points, turn / scale, len(self.names)))
            self.names.append(called)
        self.low, self.high = np.array(lows).reshape(-1, 3), np.array(highs).reshape(-1, 3)
        # The ground is solid where it is drawn, from both sides.
        self.land = np.zeros((0, 3, 3))
        if layout.get("ground"):
            self.land = np.concatenate([p[t] for name, p, t in load(layout["ground"]["file"]) if not name.startswith("UCX_")])
        self.ground = len(self.names)
        self.names += ["the ground", "the level ground outside"]
        self.land_low, self.land_high = (f(axis=1)[:, [0, 2]] if len(self.land) else np.zeros((0, 2)) for f in (self.land.min, self.land.max))

    def cell(self, key):
        """The corners, edges and faces near one square of the plan, as tables."""
        low = np.array(key) * CELL - RADIUS
        high = low + CELL + 2 * RADIUS
        points, points_up, points_of, ends, edges_up, edges_of, faces, normals, faces_of, owner = ([] for _ in range(10))
        near = np.flatnonzero((self.high[:, [0, 2]] >= low).all(axis=1) & (self.low[:, [0, 2]] <= high).all(axis=1)) if len(self.low) else []
        for body, i in enumerate(near):
            hull, p, turn, whose = self.solids[i]
            n = hull.normals @ turn.T
            up = np.where(hull.fair, n[:, 1], -1.0)
            of_points = np.full(len(p), -1.0)
            np.maximum.at(of_points, hull.faces.ravel(), np.repeat(up, 3))
            points.append(p)
            points_up.append(of_points)
            points_of.append(np.full(len(p), body))
            ends.append(p[hull.edges])
            edges_up.append(up[hull.beside].max(axis=1))
            edges_of.append(np.full(len(hull.edges), body))
            fair = hull.fair & (np.abs(n[:, 1]) > 1e-6)
            faces.append(p[hull.faces[fair]])
            normals.append(n[fair])
            faces_of.append(np.full(fair.sum(), body))
            owner.append(whose)
        land = self.land[(self.land_high >= low).all(axis=1) & (self.land_low <= high).all(axis=1)]
        if len(land):
            n = np.cross(land[:, 1] - land[:, 0], land[:, 2] - land[:, 0])
            size = np.linalg.norm(n, axis=1)
            land, n = land[size > 1e-10], (n / np.maximum(size, 1e-12)[:, None])[size > 1e-10]
            n[n[:, 1] < 0] *= -1
            bodies = np.arange(len(land)) + len(near)
            points.append(land.reshape(-1, 3))
            points_up.append(np.repeat(n[:, 1], 3))
            points_of.append(np.repeat(bodies, 3))
            ends.append(np.stack([land, np.roll(land, -1, axis=1)], axis=2).reshape(-1, 2, 3))
            edges_up.append(np.repeat(n[:, 1], 3))
            edges_of.append(np.repeat(bodies, 3))
            flat = n[:, 1] > 1e-6
            faces += [land[flat]] * 2
            normals += [n[flat], -n[flat]]
            faces_of += [bodies[flat]] * 2
            owner += [self.ground] * len(land)
        if not owner:
            return None
        points, ends, faces, normals = (np.concatenate(v) for v in (points, ends, faces, normals))
        along = ends[:, 1] - ends[:, 0]
        length = np.linalg.norm(along, axis=1)
        along /= np.maximum(length, 1e-12)[:, None]
        # An upright edge touches nothing that its two corners don't.
        leaning = (length > 1e-9) & (np.abs(along[:, 1]) < 1 - 1e-9)
        a, b, c = faces.transpose(1, 0, 2)
        ab, ac = b - a, c - a
        flat = ab[:, 0] * ac[:, 2] - ab[:, 2] * ac[:, 0]
        # Slivers seen from above are covered by their edges.
        wide = np.abs(flat) > 1e-12
        return ((points, np.concatenate(points_up), np.concatenate(points_of)),
                (ends[leaning, 0], along[leaning], length[leaning], np.concatenate(edges_up)[leaning], np.concatenate(edges_of)[leaning]),
                (a[wide], ab[wide], ac[wide], flat[wide], normals[wide], np.concatenate(faces_of)[wide]),
                np.array(owner))

    def column(self, x, z):
        key = (math.floor(x / CELL), math.floor(z / CELL))
        if key not in self.cells:
            self.cells[key] = self.cell(key)
        found = self.cells[key]
        # One row per touch: height of the round end's middle, height touched, uprightness, away from it in x and z, solid.
        over, below = [np.zeros((0, 6))], [np.zeros((0, 6))]
        count, owner = 0, np.zeros(0, int)
        if found:
            (p, p_up, p_of), (a, u, length, e_up, e_of), (fa, ab, ac, flat, n, f_of), owner = found
            count = len(owner)

            def add(rows, middle, touch, up, gx, gz, of):
                rows.append(np.stack([middle, touch, up, gx, gz, of], axis=1))
            dx, dz = x - p[:, 0], z - p[:, 2]
            room = R * R - dx * dx - dz * dz
            hit = room > 0
            if hit.any():
                dx, dz, rise, y, up, of = dx[hit], dz[hit], np.sqrt(room[hit]), p[hit, 1], p_up[hit], p_of[hit]
                add(over, y + rise, y, up, dx, dz, of)
                add(below, y - rise, y, up, dx, dz, of)
            if len(a):
                dx, dz = x - a[:, 0], z - a[:, 2]
                k, uy = dx * u[:, 0] + dz * u[:, 2], u[:, 1]
                lean = 1 - uy * uy
                inner = k * k * uy * uy - lean * (dx * dx + dz * dz - k * k - R * R)
                hit = np.flatnonzero(inner > 0)
                if len(hit):
                    dx, dz, k, uy, lean, root = dx[hit], dz[hit], k[hit], uy[hit], lean[hit], np.sqrt(inner[hit])
                    for rows, sign in ((over, 1), (below, -1)):
                        h = (k * uy + sign * root) / lean
                        t = k + h * uy
                        on = (t >= 0) & (t <= length[hit])
                        i, t = hit[on], t[on]
                        add(rows, a[i, 1] + h[on], a[i, 1] + t * u[i, 1], e_up[i], dx[on] - t * u[i, 0], dz[on] - t * u[i, 2], e_of[i])
            if len(fa):
                # The spot on each face's plane that the ball touches.
                dx, dz = x - R * n[:, 0] - fa[:, 0], z - R * n[:, 2] - fa[:, 2]
                s = (dx * ac[:, 2] - dz * ac[:, 0]) / flat
                t = (ab[:, 0] * dz - ab[:, 2] * dx) / flat
                hit = (s >= -1e-9) & (t >= -1e-9) & (s + t <= 1 + 1e-9)
                if hit.any():
                    y = fa[hit, 1] + s[hit] * ab[hit, 1] + t[hit] * ac[hit, 1]
                    n, of = n[hit], f_of[hit]
                    top = n[:, 1] > 0
                    for rows, on in ((over, top), (below, ~top)):
                        add(rows, y[on] + R * n[on, 1], y[on], np.abs(n[on, 1]), R * n[on, 0], R * n[on, 2], of[on])
        over, below = np.concatenate(over), np.concatenate(below)
        high = np.full(count, -math.inf)
        np.maximum.at(high, over[:, 5].astype(int), over[:, 0])
        low = np.full(count, math.inf)
        np.minimum.at(low, below[:, 5].astype(int), below[:, 0])
        top, under, up, way, level = np.zeros(count), np.zeros(count), np.full(count, -1.0), np.zeros((count, 2)), np.zeros(count, bool)
        for _, y, upright, gx, gz, of in over[over[:, 0] >= high[over[:, 5].astype(int)] - 1e-9]:
            of = int(of)
            # When it touches in more than one way at once, the flattest one holds it up.
            if upright > up[of]:
                top[of], up[of], way[of], level[of] = y, upright, (gx, gz), math.hypot(gx, gz) < 0.03
        for _, y, _, _, _, of in below[below[:, 0] <= low[below[:, 5].astype(int)] + 1e-9]:
            under[int(of)] = y
        real = np.flatnonzero((high > -math.inf) & (low < math.inf))
        # From the round ends' middles to the feet.
        low, high = low[real] - H + R, high[real] - R
        parts = [low, high, top[real], under[real], up[real], way[real], level[real], owner[real]]
        if self.level is not None:
            extra = [-math.inf, self.level, self.level, -math.inf, 1.0, [[0.0, 0.0]], True, self.ground + 1]
            parts = [np.concatenate([p, np.atleast_1d(e)]) for p, e in zip(parts, extra)]
        return Column(*parts)


# ---------------------------------------------------------------- the player

def spot(x, y, z):
    return ", ".join(f"{v + 0.0:.2f}" for v in (x, y, z))


class Player:
    """Stands somewhere: x, y, z of the feet, and the height of what holds them up."""

    def __init__(self, world, x, y, z):
        self.world = world
        self.x, self.y, self.z = x, y, z
        self.column = world.column(x, z)
        self.floor, self.fell = y, 0.0

    def stand(self):
        """Settles on what is at the height given. Returns what is wrong, or None."""
        y, column = self.y, self.column
        close, worst = None, None
        for i in np.flatnonzero(np.abs(column.high - y) <= NEAR_ROUND):
            up, floor, level = column.resting(i)
            here = column.high[i]
            if abs(here - y) > (NEAR if level else NEAR_ROUND):
                continue
            if up < WALKABLE:
                worst = worst or f"{self.name(i)} is {self.steep(up)} degrees steep there, and a player stands on {SLOPE:.0f} at most"
            elif len(stuck := column.inside(here)):
                worst = self.no_room(column, stuck[0], floor)
            elif close is None or abs(here - y) < abs(close[0] - y):
                close = (here, floor)
        if close is None:
            if worst:
                return worst
            if len(stuck := column.inside(y)):
                return f"{self.name(stuck[0])} is in the way there"
            i = column.floor(y)
            return "there is nothing there to stand on" + ("" if i is None else f"; the next thing down is {self.name(i)} at height {column.high[i]:.2f}")
        self.y, self.floor = close
        return None

    def name(self, i, column=None):
        return self.world.names[(column or self.column).owner[i]]

    @staticmethod
    def steep(up):
        return f"{math.degrees(math.acos(max(-1.0, min(1.0, up)))):.0f}"

    def no_room(self, column, i, floor):
        """Says how a solid is in the way of a player whose floor is at some height."""
        name, top, under = self.name(i, column), column.top[i] - floor, column.under[i] - floor
        if under > STEP + SKIN and max(top, 2 * under) > HEIGHT:
            return f"{name} hangs too low: {under:.2f} m above the floor there, and a player needs {HEIGHT + FLOAT:.2f}"
        if top > STEP + SKIN:
            return f"{name} is in the way: it reaches {top:.2f} m above the floor there, and a player steps up {STEP} m at most"
        return f"{name} is in the way"

    def move(self, x, z):
        """Tries one small move. Returns what stops it, or None after making it."""
        column, y = self.world.column(x, z), self.y
        while len(found := column.inside(y)):
            # The highest thing in the way is the one to get on top of, one after another.
            i = found[np.argmax(column.high[found])]
            y = column.high[i]
            if y - self.y > STEP + SKIN or column.top[i] - self.floor > STEP + SKIN:
                break
        else:
            i = None if y == self.y else i
        if i is not None:
            up, floor, _ = column.resting(i)
            why = None
            if y - self.y > STEP + SKIN or column.top[i] - self.floor > STEP + SKIN:
                why = self.no_room(column, i, self.floor)
            elif up < WALKABLE:
                why = f"{self.name(i, column)} is {self.steep(up)} degrees steep there, and a player walks up {SLOPE:.0f} at most"
            elif y - self.y > CREEP:
                # A step is climbed before it is stepped onto, so there has to be room over the old spot.
                over = np.flatnonzero((self.column.low >= self.y - TINY) & (self.column.low < y - TINY))
                if len(over):
                    why = self.no_room(self.column, over[0], floor)
            if why is None:
                self.x, self.y, self.z, self.floor, self.column = x, y, z, floor, column
                return None
            # Going down under a ceiling that goes down too, the head has to follow the floor.
            lower = min(column.low[column.inside(self.y)], default=self.y)
            if self.y - lower > CREEP or len(column.inside(lower)):
                return why
            y = lower
        i = column.floor(y)
        if i is not None and y - column.high[i] <= STEP + SKIN:
            up, floor, _ = column.resting(i)
            if up >= WALKABLE:
                self.x, self.y, self.z, self.floor, self.column = x, column.high[i], z, floor, column
                return None
        self.x, self.y, self.z, self.column = x, y, z, column
        return self.fall()

    def fall(self):
        """Drops straight down, and slides down whatever is too steep, until something holds."""
        # Counted from the edge it left. The feet are a little lower by then, as the round end rolls over it.
        start = max(self.y, self.floor)
        x, z = self.x, self.z
        while True:
            i = self.column.floor(self.y)
            if i is None:
                self.y = -math.inf
                return f"it falls out of the place at {spot(x, start, z)}: there is nothing below"
            up, floor, _ = self.column.resting(i)
            self.y = self.column.high[i]
            if up >= WALKABLE:
                self.floor, self.fell = floor, max(self.fell, start - self.y)
                return None
            way = math.atan2(self.column.way[i][1], self.column.way[i][0])
            for off in (0, 30, -30, 60, -60, 85, -85):
                nx, nz = self.x + MOVE * math.cos(way + math.radians(off)), self.z + MOVE * math.sin(way + math.radians(off))
                column = self.world.column(nx, nz)
                j = column.floor(self.y)
                if not len(column.inside(self.y)) and (j is None or column.high[j] < self.y - MOVE / 50):
                    self.x, self.z, self.column = nx, nz, column
                    break
            else:
                self.floor, self.fell = floor, max(self.fell, start - self.y)
                return f"it slides down {self.name(i)}, which is {self.steep(up)} degrees steep, and gets wedged at {spot(self.x, self.y, self.z)}"

    def go(self, x, z, drop=math.inf):
        """Heads straight for a spot on the plan, sliding along what is in the way. Returns what stops it, or None."""
        best, since, last = math.inf, 0, None
        while (far := math.hypot(x - self.x, z - self.z)) > 1e-6:
            # Someone who slides back down a slope each time could try for ever.
            best, since = (far, 0) if far < best - MOVE / 10 else (best, since + 1)
            if since > PATIENCE:
                return last or "it gets no closer"
            way, size, first = math.atan2(z - self.z, x - self.x), min(MOVE, far), None
            for off in range(0, 81, 5):
                part = size * max(0.4, math.cos(math.radians(off)))
                for side in ((1, -1) if off else (1,)):
                    turn = way + side * math.radians(off)
                    before = self.y, self.fell
                    why = self.move(self.x + part * math.cos(turn), self.z + part * math.sin(turn))
                    if self.fell > max(drop, before[1]):
                        return f"it falls {self.fell:.2f} m, down to {spot(self.x, self.y, self.z)}"
                    if why is None:
                        break
                    if self.y != before[0]:
                        return why
                    first = last = first or why
                else:
                    continue
                break
            else:
                return None if far <= NEAR else first
        return None


# ---------------------------------------------------------------- the checks

def points_of(text, what, count=None):
    try:
        points = [tuple(float(v) for v in part.split(",")) for part in text.split(">")]
        if any(len(p) != 3 or not all(map(math.isfinite, p)) for p in points):
            raise ValueError
    except (ValueError, AttributeError):
        raise Unreadable(f'{what} "{text}" should be spots of three numbers with > between them, like "0,0,3 > 0,0,-3".') from None
    if count and len(points) not in count:
        raise Unreadable(f'{what} "{text}" needs {"one spot" if 1 in count else "two spots" if len(count) == 1 else "at least two spots"}.')
    return points


def walk(world, points):
    """Walks a route. Returns what went wrong, or None."""
    player = Player(world, *points[0])
    if wrong := player.stand():
        return f"can't start at {spot(*points[0])}: {wrong}."
    for i, (x, y, z) in enumerate(points[1:], 1):
        why = player.go(x, z, DROP)
        if why:
            here = "" if why.startswith("it ") else f"gets stuck at {spot(player.x, player.y, player.z)}, {math.hypot(x - player.x, z - player.z):.2f} m short: "
            return f"on the way to {spot(x, y, z)} {here}{why}."
        column = player.column
        _, _, level = column.resting(column.floor(player.y))
        if abs(player.y - y) > (NEAR if level else NEAR_ROUND):
            return f"gets to {x:.2f}, {z:.2f} on the plan, but at height {player.y:.2f} instead of {y:.2f}, on {player.name(column.floor(player.y))}."
    return None


def blocked(world, points):
    """Returns (whether the player is kept from the second spot, how it went)."""
    player = Player(world, *points[0])
    if wrong := player.stand():
        return False, f"can't start at {spot(*points[0])}: {wrong}, so this proves nothing."
    x, y, z = points[1]
    why = player.go(x, z)
    if why is None:
        # At any height: past a wall and onto lower ground is through it.
        return False, f"gets there, at {spot(player.x, player.y, player.z)}" + (f" after a fall of {player.fell:.2f} m." if player.fell > STEP else ".")
    if why.startswith(("it falls", "it slides")):
        # Nothing was in the way. In a finished level there may be ground there.
        return False, f"nothing stopped it: {why}. If the place stands on level ground, give its height with --level."
    if why.startswith("it "):
        return True, f"{why} on this straight line."
    return True, f"on this straight line it stops at {spot(player.x, player.y, player.z)}: {why}."


def once(pairs):
    """Refuses a name that is given twice, of which only the last would count."""
    out = {}
    for key, value in pairs:
        if key in out:
            raise ValueError(f'"{key}" is in it twice. Put everything for it in one list.')
        out[key] = value
    return out


def read_routes(path):
    try:
        with open(path, encoding="utf-8") as file:
            routes = json.load(file, object_pairs_hook=once)
    except (OSError, ValueError) as problem:
        raise Unreadable(f"The routes in {path} can't be read: {problem}") from None
    if not isinstance(routes, dict) or routes.get("format") != ROUTES:
        raise Unreadable(f'{path} should start with "format": "{ROUTES}".')
    known = ["format", "about", "level", "walk", "blocked", "stand"]
    if wrong := [k for k in routes if k not in known]:
        raise Unreadable(f'{path} has "{wrong[0]}", which is not one of {", ".join(known)}.')
    if routes.get("level") is not None and (isinstance(routes["level"], bool) or not isinstance(routes["level"], (int, float))):
        raise Unreadable(f'"level" in {path} should be a height in metres.')
    out = []
    for kind in ("walk", "blocked", "stand"):
        listed = routes.get(kind, [])
        if not isinstance(listed, list):
            raise Unreadable(f'"{kind}" in {path} should be a list in [ ].')
        for one in listed:
            if not isinstance(one, dict) or set(one) != {"name", "route"}:
                raise Unreadable(f'Each "{kind}" in {path} needs a "name" and a "route", and nothing else.')
            out.append((kind, one["name"], one["route"]))
    if not out:
        raise Unreadable(f"{path} has no routes in it, so there is nothing to check.")
    return routes.get("level"), out


COUNTS = {"walk": range(2, 1000), "blocked": (2,), "stand": (1,)}


def check(world, wanted):
    """Runs (kind, name, route) checks, says how each went, and returns how many failed."""
    failed = 0
    for kind, name, route in wanted:
        points = points_of(route, f"--{kind}", COUNTS[kind])
        if kind == "walk":
            wrong = walk(world, points)
            good, how = wrong is None, wrong or "gets there."
        elif kind == "blocked":
            good, how = blocked(world, points)
        else:
            wrong = Player(world, *points[0]).stand()
            good, how = wrong is None, f"{wrong}." if wrong else "holds a player."
        failed += not good
        print(f"{'ok  ' if good else 'FAIL'}  {kind}  {name + ' ' if name else ''}[{route}]: {how}")
    return failed


# ---------------------------------------------------------------- testing the checker

CUBE = [(x, y, z) for x in (0, 1) for y in (0, 1) for z in (0, 1)]


def solid(points):
    """A convex shape's surface from its corners, by trying every three of them. Only for small shapes."""
    p = np.array(points, float)
    faces = {}
    for a, b, c in itertools.combinations(range(len(p)), 3):
        n = np.cross(p[b] - p[a], p[c] - p[a])
        if np.linalg.norm(n) < 1e-9:
            continue
        n /= np.linalg.norm(n)
        side = (p - p[a]) @ n
        if side.min() < -1e-7 < 1e-7 < side.max():
            continue
        on = np.flatnonzero(np.abs(side) < 1e-7)
        # The corners of this face in order around its middle, as a fan.
        right = (p[b] - p[a]) / np.linalg.norm(p[b] - p[a])
        out = (p[on] - p[on].mean(axis=0)) @ np.array([right, np.cross(n, right)]).T
        ring = on[np.argsort(np.arctan2(out[:, 1], out[:, 0]))].tolist()
        faces[tuple(on)] = [(ring[0], ring[i], ring[i + 1]) for i in range(1, len(ring) - 1)]
    return p, np.array(sum(faces.values(), []))


def box(low, high):
    return [[low[i] + c[i] * (high[i] - low[i]) for i in range(3)] for c in CUBE]


def write_glb(path, meshes):
    """Saves (name, points, triangles, node settings) meshes, with the points spread out in the file the
    way some programs do it, so that reading them with a stride is tested too."""
    binary, doc = bytearray(), {"asset": {"version": "2.0"}, "scene": 0, "scenes": [{"nodes": []}],
                                "nodes": [], "meshes": [], "accessors": [], "bufferViews": []}
    for name, points, triangles, node in meshes:
        start = len(binary)
        for p in points:
            binary += b"\xff" * 4 + struct.pack("<3f", *p) + b"\xff" * 8
        doc["bufferViews"].append({"buffer": 0, "byteOffset": start, "byteLength": len(binary) - start, "byteStride": 24})
        doc["accessors"].append({"bufferView": len(doc["bufferViews"]) - 1, "byteOffset": 4, "componentType": 5126, "count": len(points), "type": "VEC3"})
        start = len(binary)
        binary += np.asarray(triangles, "<u2").tobytes()
        doc["bufferViews"].append({"buffer": 0, "byteOffset": start, "byteLength": len(binary) - start})
        binary += b"\0" * (-len(binary) % 4)
        doc["accessors"].append({"bufferView": len(doc["bufferViews"]) - 1, "componentType": 5123, "count": 3 * len(triangles), "type": "SCALAR"})
        doc["meshes"].append({"name": name, "primitives": [{"attributes": {"POSITION": len(doc["accessors"]) - 2}, "indices": len(doc["accessors"]) - 1}]})
        # Each mesh hangs under a node of its own, so moves have to add up.
        doc["nodes"] += [{"name": "group", "children": [len(doc["nodes"]) + 1], **node.get("above", {})},
                         {"name": name, "mesh": len(doc["meshes"]) - 1, **node.get("own", {})}]
        doc["scenes"][0]["nodes"].append(len(doc["nodes"]) - 2)
    doc["buffers"] = [{"byteLength": len(binary)}]
    text = json.dumps(doc).encode()
    text += b" " * (-len(text) % 4)
    with open(path, "wb") as file:
        file.write(struct.pack("<4sIIII", b"glTF", 2, 28 + len(text) + len(binary), len(text), 0x4E4F534A) + text
                   + struct.pack("<II", len(binary), 0x004E4942) + bytes(binary))


def made_up(folder, pieces, instances=None, ground=None, nodes=None, count=None):
    """Writes a place. `pieces` maps a name to a list of convex shapes, each a list of corners."""
    os.makedirs(os.path.join(folder, "pieces"), exist_ok=True)
    listed = []
    for name, hulls in pieces.items():
        meshes = [(name, *solid(box((-9, 0, -9), (9, 9, 9))), {})]   # what is drawn must not matter
        meshes += [(f"UCX_{name}_{i + 1:02d}", *solid(h), (nodes or {}).get(name, {})) for i, h in enumerate(hulls)]
        write_glb(os.path.join(folder, "pieces", name + ".glb"), meshes)
        listed.append({"id": name, "file": f"pieces/{name}.glb", "collision": len(hulls) if count is None else count})
    if ground:
        write_glb(os.path.join(folder, "pieces", "ground.glb"), [("ground", *ground, {})])
    if instances is None:
        instances = [(name, [0, 0, 0], [0, 0, 0, 1], 1) for name in pieces]
    layout = {"format": FORMAT, "name": "Test", "pieces": listed, "ground": {"file": "pieces/ground.glb"} if ground else None,
              "instances": [{"piece": n, "name": n, "at": at, "quaternion": q, "scale": s} for n, at, q, s in instances]}
    with open(os.path.join(folder, "layout.json"), "w", encoding="utf-8") as file:
        json.dump(layout, file)
    return World(folder)


def tests():
    chance = np.random.default_rng(3)
    floor = [box((-5, -0.2, -5), (5, 0, 5))]
    half = math.sqrt(0.5)

    def wall(low, high):   # a wall across the way with an opening from low to high in x
        return [box((-5, 0, -0.06), (low, 2.6, 0.06)), box((high, 0, -0.06), (5, 2.6, 0.06))]

    def ramp(degrees, rise, wide=2.0, start=0.0):   # up toward -z from z = start
        run = rise / math.tan(math.radians(degrees))
        return [[x, y, z] for x in (-wide / 2, wide / 2) for y, z in ((0, start), (0, start - run), (rise, start - run))], start - run

    def expect(world, route, words=None):
        """The route works, or fails with all of these words in what is said."""
        got = walk(world, points_of(route, "route"))
        if words is None:
            assert got is None, f"[{route}] should work: {got}"
        else:
            assert got and all(w in got for w in words), f"[{route}] should fail with {words}: {got}"

    with tempfile.TemporaryDirectory() as home:
        number = 0

        def place(*args, **more):
            nonlocal number
            number += 1
            return made_up(os.path.join(home, str(number)), *args, **more)

        def exact_heights():
            """The touching heights against a slow measure that shares nothing with them: many points in the shape."""
            for _ in range(12):
                points = chance.uniform(-0.6, 0.6, (7, 3))
                world = place({"rock": [points.tolist()]})
                assert not world.problems, world.problems
                p, t = solid(points)
                weights = chance.dirichlet([0.5] * 3, 40000)
                chosen = p[t[chance.integers(len(t), size=40000)]]
                cloud = np.concatenate([np.einsum("ij,ijk->ik", weights, chosen), p])
                for x, z in chance.uniform(-0.9, 0.9, (12, 2)):
                    column = world.column(x, z)
                    room = R * R - (cloud[:, 0] - x) ** 2 - (cloud[:, 2] - z) ** 2
                    near = room > 0
                    if not near.any():
                        continue
                    rise = np.sqrt(room[near])
                    high, low = (cloud[near, 1] + rise).max() - R, (cloud[near, 1] - rise).min() - H + R
                    assert len(column.high) == 1
                    # Points on the surface can only fall short of the exact answer, and only a little.
                    assert -1e-6 <= column.high[0] - high < 0.03 and -1e-6 <= low - column.low[0] < 0.03, (column.high, high, column.low, low)

        def flat_floor():
            world = place({"floor": floor})
            expect(world, "0,0,3 > 0,0,-3 > 3,0,-3 > 0,0,0")
            expect(world, "0,0,3 > 0,1,-3", ["height 0.00 instead of 1.00"])
            expect(world, "0,0.12,3 > 0,0,-3", ["can't start", "0.00"])
            expect(world, "0,0,3 > 0,0,-6", ["falls out of the place"])
            expect(world, "0,0,7 > 0,0,3", ["nothing there to stand on"])
            world.level = -0.12
            world.cells.clear()
            expect(world, "0,0,3 > 0,-0.12,-7 > 0,0,3")

        def doorways():
            expect(place({"floor": floor, "wall": wall(-0.4, 0.4)}), "0,0,2 > 0,0,-2")
            expect(place({"floor": floor, "wall": wall(-0.4, 0.4)}), "0.3,0,2 > 0.3,0,-2 > 0.3,0,2")
            expect(place({"floor": floor, "wall": wall(-0.33, 0.33)}), "0,0,2 > 0,0,-2", ["stuck", "wall", "2.60 m above"])
            assert blocked(place({"floor": floor, "wall": wall(-0.4, 0.4)}), points_of("0,0,2 > 0,0,-2", ""))[0] is False
            assert blocked(place({"floor": floor, "wall": wall(-0.4, 0.4)}), points_of("2,0,2 > 2,0,-2", ""))[0] is True

        def lintels():
            for height, words in ((1.80, None), (1.77, ["lintel", "hangs too low", "needs 1.78"]), (1.70, ["lintel", "hangs too low", "1.70 m"])):
                expect(place({"floor": floor, "lintel": [box((-5, height, -0.06), (5, 2.6, 0.06))]}), "0,0,2 > 0,0,-2", words)
            # Room to stand below and above, but not to step up under it.
            low = {"floor": floor, "step": [box((-5, 0, -5), (5, 0.4, 0))], "lintel": [box((-5, 1.9, 0.1), (5, 2.6, 0.5))]}
            expect(place(low), "0,0,2 > 0,0.4,-2", ["lintel", "hangs too low"])

        def steps():
            for height, words in ((0.4, None), (0.45, None), (0.5, ["step", "0.50 m above"])):
                world = place({"floor": floor, "step": [box((-5, 0, -5), (5, height, 0))]})
                expect(world, f"0,0,2 > 0,{height},-2", words)
                expect(world, f"0,{height},-2 > 0,0,2")

        def ramps():
            for degrees, words in ((35, None), (43, None), (50, ["ramp", "50 degrees"])):
                shape, end = ramp(degrees, 2)
                # The top runs straight into a floor of the same height, with no lip.
                world = place({"floor": floor, "ramp": [shape], "upper": [box((-1, 1.8, end - 2), (1, 2, end))]})
                expect(world, f"0,0,1 > 0,2,{end - 1}", words)
                expect(world, f"0,2,{end - 1} > 0,0,1", words and ["falls"])

        def stairs():
            count = 15
            treads = [box((-0.5, 0, -0.28 * (i + 1)), (0.5, 0.18 * (i + 1), -0.28 * i)) for i in range(count)]
            top, end = 0.18 * count, -0.28 * count
            world = place({"floor": floor, "stairs": treads, "upper": [box((-1, top - 0.2, end - 2), (1, top, end))]})
            expect(world, f"0,0,1 > 0,{top},{end - 1} > 0,0,1")

        def stairwell():
            """A ramp through the noses of a stair, up through a hole in the floor above."""
            rise, run, slab = 2.8, 4.5, 0.2
            # A capsule on a slope needs more room than its height: here 1.90 m straight up from the ramp.
            for headroom, words in ((2.0, None), (1.92, None), (1.87, ["slab", "hangs too low"])):
                # The hole starts where the slab's underside is this far above the ramp.
                edge = -(rise - slab - headroom) / rise * run
                ramp_shape = [[x, y, z] for x in (-0.5, 0.5) for y, z in ((0, 0), (0, -run), (rise, -run))]
                hole = [box((-3, rise - slab, edge), (3, rise, 4)), box((-3, rise - slab, -7), (3, rise, -run)),
                        box((-3, rise - slab, -run), (-0.5, rise, edge)), box((0.5, rise - slab, -run), (3, rise, edge))]
                world = place({"floor": [box((-5, -0.2, -8), (5, 0, 5))], "stair": [ramp_shape], "slab": hole})
                expect(world, "0,0,2 > 0,2.8,-6", words)
                if not words:
                    expect(world, "0,2.8,-6 > 0,1.4,-2.25 > 0,0,2")
                    expect(world, "2,2.8,1 > 2,2.8,-6 > -2,2.8,-6 > -2,2.8,1")
                    # Off to one side, the player leans on the hole's edge and still gets up.
                    expect(world, "0.12,0,2 > 0.12,2.8,-6")
                    # From the side, the foot of the ramp is a step, the rest a wall.
                    assert blocked(world, points_of("2,0,-4 > 0,2.4,-4", ""))[0]
                    # Walking into the hole at its low end is a fall.
                    expect(world, "0,2.8,1 > 0,2.8,-2", ["falls"])

        def holes():
            slabs = [box((-5, -0.2, 0.5), (5, 0, 5)), box((-5, -0.2, -5), (5, 0, -0.5))]
            expect(place({"floor": slabs}), "0,0,2 > 0,0,-2", ["falls out", "nothing below"])
            # Walking off an edge is not being stopped, and neither is sliding off to somewhere else.
            good, how = blocked(place({"floor": slabs}), points_of("0,0,2 > 0,0,-2", ""))
            assert not good and "nothing stopped it" in how and "--level" in how, how
            expect(place({"floor": slabs, "cellar": [box((-5, -3, -5), (5, -2.8, 5))]}), "0,0,2 > 0,0,-2", ["falls 2.80 m"])

        def sloped_ceiling():
            roof = [[x, y, z] for x in (-5, 5) for y, z in ((3, 3), (3.2, 3), (1, -3), (1.2, -3))]
            world = place({"floor": floor, "roof": [roof]})
            expect(world, "0,0,2.5 > 0,0,0")
            expect(world, "0,0,2.5 > 0,0,-2", ["roof", "hangs too low"])
            # Down a ramp under a ceiling that follows it with 1 cm to spare.
            shape, end = ramp(35, 2)
            slant = [[x, y + (HEIGHT + FLOAT) / math.cos(math.radians(35)) + 0.01 + up, z] for x in (-1, 1) for y, z in ((0, 0), (2, end)) for up in (0, 0.2)]
            world = place({"floor": floor, "ramp": [shape], "soffit": [slant]})
            expect(world, f"0,0.35,{end * 0.2} > 0,1.6,{end * 0.8} > 0,0.4,{end * 0.2}")

        def turned_and_scaled():
            # A box half as big and off its place in the file, put right by its nodes, then turned 90 degrees and doubled.
            nodes = {"beam": {"above": {"translation": [0, 1, 0]}, "own": {"translation": [0, -1, 0], "scale": [0.5, 0.5, 0.5], "rotation": [0, half, 0, half]}}}
            # In the file it lies along z after its node's quarter turn; the copy turns it to lie along x again.
            pieces = {"floor": floor, "beam": [box((-1, 0, -0.1), (1, 1, 0.1))]}
            copies = [("floor", [0, 0, 0], [0, 0, 0, 1], 1), ("beam", [1, 0, 0], [0, half, 0, half], 2)]
            world = place(pieces, copies, nodes=nodes)
            i = next(i for i, s in enumerate(world.solids) if s[3] == 1)
            assert np.allclose(world.low[i], [0, 0, -0.1], atol=1e-5) and np.allclose(world.high[i], [2, 1, 0.1], atol=1e-5), (world.low[i], world.high[i])
            expect(world, "1,0,2 > 1,0,-2", ["beam", "1.00 m above"])
            expect(world, "-0.4,0,2 > -0.4,0,-2")
            expect(world, "2.4,0,2 > 2.4,0,-2")
            assert blocked(world, points_of("0.2,0,2 > 0.2,0,0", ""))[0]
            # Which way it turns: a quarter turn takes what is in front (+z) to the left (+x).
            world = place({"floor": floor, "sign": [box((-0.1, 0, 1), (0.1, 2, 1.4))]},
                          [("floor", [0, 0, 0], [0, 0, 0, 1], 1), ("sign", [0, 0, 0], [0, half, 0, half], 1)])
            expect(world, "1.2,0,2 > 1.2,0,-2", ["sign"])
            expect(world, "-1.2,0,2 > -1.2,0,-2")

        def thin_wall():
            for turn in (0, 20, 45, 70):
                q = [0, math.sin(math.radians(turn / 2)), 0, math.cos(math.radians(turn / 2))]
                world = place({"floor": floor, "pane": [box((-9, 0, -0.001), (9, 2.6, 0.001))]},
                              [("floor", [0, 0, 0], [0, 0, 0, 1], 1), ("pane", [0, 0, 0], q, 1)])
                for route in ("0,0,2 > 0,0,-2", "0,0,-2 > 0,0,2", "0.4,0,2 > -0.7,0,-2"):
                    good, how = blocked(world, points_of(route, ""))
                    assert good and "pane" in how, how

        def sliding():
            world = place({"floor": floor, "post": [box((-0.1, 0, -0.1), (0.1, 2, 0.1))]})
            expect(world, "0.2,0,2 > 0.2,0,-2")
            expect(world, "0,0,2 > 0,0,-2", ["post"])

        def hills():
            """Ground as triangles: a slope of about 30 degrees up from a level part, and one of 50."""
            for degrees, words in ((30, None), (50, ["the ground", "50 degrees"])):
                xs, zs = np.arange(-2, 2.01, 0.5), np.arange(-3, 3.01, 0.5)
                steep = math.tan(math.radians(degrees))
                points = [[x, max(0, -z) * steep, z] for z in zs for x in xs]
                wide = len(xs)
                triangles = [t for r in range(len(zs) - 1) for c in range(wide - 1) for a in [r * wide + c]
                             for t in ((a, a + wide, a + wide + 1), (a, a + wide + 1, a + 1))]
                world = place({"post": [box((1, 0, 1), (1.2, 2, 1.2))]}, ground=(points, triangles))
                expect(world, f"0,0,2 > 0,{2 * steep},-2", words)
                if not words:
                    expect(world, f"0,{2 * steep},-2 > 0,0,2")

        def bad_shapes():
            world = place({"floor": floor}, count=3)
            assert "1 collision shapes" in world.problems[0], world.problems
            points, triangles = solid(box((0, 0, 0), (1, 1, 1)))
            dented = np.concatenate([points, [[0.5, 0.7, 0.5]]])
            top = [i for i, t in enumerate(triangles) if (points[t][:, 1] == 1).all()]
            ring = [2, 3, 7, 6]
            fan = [(ring[i], ring[(i + 1) % 4], 8) for i in range(4)]
            assert "dent" in Hull(dented, np.concatenate([np.delete(triangles, top, axis=0), fan])).wrong
            assert "closed" in Hull(points, triangles[1:]).wrong
            assert Hull(points, triangles).wrong is None

        def big_place():
            """A few thousand copies and a long way through them take seconds."""
            copies = [("floor", [10 * i, 0, 10 * j], [0, 0, 0, 1], 1) for i in range(10) for j in range(10)]
            copies += [("post", [2 * i - 4, 0, 2 * j - 4], [0, 0, 0, 1], 1) for i in range(50) for j in range(80)]
            start = time.monotonic()
            world = place({"floor": floor, "post": [box((-0.1, 0, -0.1), (0.1, 2, 0.1))]}, copies)
            expect(world, "-3,0,-3 > 93,0,-3 > 93,0,91 > -3,0,91")
            assert time.monotonic() - start < 60, "It has become far too slow."

        def routes_file():
            path = os.path.join(home, "routes.json")
            good = {"format": ROUTES, "level": 0, "walk": [{"name": "a", "route": "0,0,1 > 0,0,0"}], "stand": [{"name": "b", "route": "0,0,0"}]}
            for change, words in (({}, None), ({"wakl": []}, "wakl"), ({"level": "low"}, "level"), ({"walk": ["0,0,1"]}, "name"), ({"walk": [], "stand": []}, "no routes")):
                with open(path, "w", encoding="utf-8") as file:
                    json.dump({**good, **change}, file)
                try:
                    level, listed = read_routes(path)
                    assert words is None and level == 0 and [k for k, _, _ in listed] == ["walk", "stand"]
                except Unreadable as problem:
                    assert words and words in str(problem), problem

            with open(path, "w", encoding="utf-8") as file:
                file.write(f'{{"format": "{ROUTES}", "walk": [], "walk": []}}')
            try:
                read_routes(path)
            except Unreadable as problem:
                assert '"walk" is in it twice' in str(problem), problem
            else:
                raise AssertionError("A list that is given twice was accepted.")

        def slides_back():
            """Trying a slope that is too steep from its middle ends, and doesn't go on for ever."""
            shape, end = ramp(50, 2)
            world = place({"floor": floor, "ramp": [shape]})
            assert blocked(world, points_of(f"0,0,1 > 0.3,2,{end + 0.1}", ""))[0]
            # From a flat ledge halfway up, down onto the slope and back.
            ledge = place({"floor": floor, "ramp": [shape], "ledge": [box((-1, 0, end), (0, 1, 0))]})
            good, how = blocked(ledge, points_of(f"-0.5,1,-0.4 > 0.8,0,{end}", ""))
            assert good and "can't start" not in how, how

        for test in (exact_heights, flat_floor, doorways, lintels, steps, ramps, stairs, stairwell, holes, sloped_ceiling,
                     turned_and_scaled, thin_wall, sliding, slides_back, hills, bad_shapes, big_place, routes_file):
            test()


# ---------------------------------------------------------------- main

def main():
    parser = argparse.ArgumentParser(prog="check_walk.py", description="Walks a pretend player through a built place.")
    parser.add_argument("folder", nargs="?")
    for kind, what in (("walk", '"x,y,z > x,y,z > ..." the player must get along'), ("blocked", '"a > b" the player must not get through'),
                       ("stand", "x,y,z where a player must be able to stand")):
        parser.add_argument("--" + kind, action="append", default=[], help=what)
    parser.add_argument("--routes", action="append", default=[], help="a file with the same things")
    parser.add_argument("--level", type=float, help="as if the place stood on level ground at this height")
    # A spot may start with a minus sign, which would otherwise look like another option.
    given, options = sys.argv[1:], ("--walk", "--blocked", "--stand", "--level")
    joined, skip = [], False
    for one, following in zip(given, given[1:] + [None]):
        if skip:
            skip = False
        elif one in options and following is not None and following not in options:
            joined.append(f"{one}={following}")
            skip = True
        else:
            joined.append(one)
    options = parser.parse_args(joined)
    direct = [(kind, "", route) for kind in COUNTS for route in getattr(options, kind)]
    if options.folder is None:
        if direct or options.routes:
            parser.error('Give the folder that "build-place ... for unreal" made.')
        tests()
        print("check_walk.py walks, climbs, falls and gets stuck where it should.")
        return 0
    # Each routes file may stand the place on ground of its own height.
    batches = [(options.level, direct)]
    for path in options.routes:
        level, wanted = read_routes(path)
        batches.append((level if options.level is None else options.level, wanted))
    if not any(wanted for _, wanted in batches):
        raise Unreadable("Nothing was checked. Say what to try with --walk, --blocked, --stand or --routes.")
    world = World(options.folder)
    for problem in world.problems:
        print("FAIL  " + problem)
    failed, count = len(world.problems), 0
    for level, wanted in batches:
        world.level = level
        failed += check(world, wanted)
        count += len(wanted)
    print(f"{world.title}: {count} checks, " + (f"{failed} problems." if failed else "all fine."))
    return 1 if failed else 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except Unreadable as problem:
        print(problem, file=sys.stderr)
        sys.exit(2)
