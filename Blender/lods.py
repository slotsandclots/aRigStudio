# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 the aRigStudio authors.
#
# Makes lighter versions of a detailed piece, for a game to show when it is far away. build_place.py
# uses it for --unreal. The full version is never touched.
#
# The recipe still says what is round, bevelled or lettering, so each part is built again with fewer
# sides and without what is too small to see, and only then thinned out point by point if it is still
# heavy. Every attempt is measured against the full part, and the largest distance found decides how
# far away the lighter version may take over: where that distance is one pixel on a 1080p screen.

import contextlib
import copy
import math
import os
import random
import sys

import bmesh
import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree
from mathutils.interpolate import poly_3d_calc

# Blender doesn't look for modules next to the script it runs. No __pycache__ either: this folder
# may be inside Program Files.
sys.dont_write_bytecode = True
if os.path.dirname(os.path.abspath(__file__)) not in sys.path:
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import build_prop as prop  # noqa: E402

# Pieces with fewer triangles than this get no lighter versions. At a few hundred, telling the
# graphics card to draw the piece costs more than its triangles do, and every version is one more
# mesh to load. Plain walls have 12 to 32, and the simplest piece of furniture has thousands.
WORTH = 500
# A version has to do with this share of the triangles of the one before it, or it is left out.
SHARE = 0.6
# How tall the piece is on the screen, as a share of the screen's height, where each version is meant
# to take over. The error measured on what was really built sets the final number.
AIMS = (0.30, 0.12, 0.05)
# An error this many pixels long on a screen this many pixels high goes unnoticed.
PIXELS, SCREEN = 1.0, 1080
# The closest a lighter version ever takes over.
NEAREST = 0.6
# How many flat sides a round shape can come down to.
SIDES = (6, 8, 10, 12, 16, 20, 24, 32, 48)
# Shapes with this many sides or fewer are meant to look faceted, so they keep them.
FACETED = 9
# The share of a part's visible surface that may end up behind another colour.
HIDDEN = 0.03
# A part's surface may move by this share of its width at most, or a thin pipe would come out as a sliver.
SLIM = 0.35
# A part is only left out where it is narrower than half a pixel, so its width counts double as an
# error. Rows of trim one pixel wide still give a thing its colour.
SPECK = 0.5
# Together, the parts left out may cover this share of what can be seen of a piece, for the same reason.
GONE = 0.02


# ---------------------------------------------------------------- sizes on the screen

def screen_for(error, radius):
    """The share of the screen's height a piece takes up where an error is PIXELS long.

    The piece counts as a ball of this radius, as Unreal does it (ComputeBoundsScreenSize): a ball
    that fills the height has SCREEN pixels for its 2 x radius. The camera's angle cancels out.
    """
    return PIXELS * 2 * radius / (max(error, 1e-6) * SCREEN)


def error_for(screen, radius):
    return PIXELS * 2 * radius / (screen * SCREEN)


# ---------------------------------------------------------------- measuring

def tree_of(mesh):
    return BVHTree.FromPolygons([v.co for v in mesh.vertices], [p.vertices for p in mesh.polygons], epsilon=0.0)


def triangles_of(mesh):
    return sum(len(p.vertices) - 2 for p in mesh.polygons)


def samples_of(mesh, spacing, most=3000, corners=True):
    """Points all over a surface, with the way it faces there: its corners and an even spread.

    The spread always falls the same way, so the same recipe always gives the same versions.
    """
    mesh.calc_loop_triangles()
    out = [(v.co.copy(), v.normal.copy()) for v in mesh.vertices] if corners else []
    triangles = [(t, t.area) for t in mesh.loop_triangles if t.area > 1e-12]
    whole = sum(area for _, area in triangles)
    if whole <= 0:
        return out
    count = max(100, min(most, math.ceil(whole / max(spacing, 1e-5) ** 2)))
    chance, step, along, gone = random.Random(7), whole / count, whole / count / 2, 0.0
    for t, area in triangles:
        a, b, c = (mesh.vertices[i].co for i in t.vertices)
        while along < gone + area:
            u, v = chance.random(), chance.random()
            if u + v > 1:
                u, v = 1 - u, 1 - v
            out.append((a + (b - a) * u + (c - a) * v, t.normal.copy()))
            along += step
        gone += area
    return out


def farthest(samples, own, other, spacing, enough=math.inf):
    """The largest distance from one surface to another, from samples of the first. Stops early once past
    enough. The worst place is seldom exactly on a sample, so it looks on around the worst few."""
    found = []
    for point, _ in samples:
        off = other.find_nearest(point)[3]
        if off > enough:
            return off
        found.append((off, point))
    worst, chance = 0.0, random.Random(7)
    for off, point in sorted(found, key=lambda f: -f[0])[:12]:
        reach = spacing
        for _ in range(40):
            near = own.find_nearest(point + Vector([chance.uniform(-reach, reach) for _ in range(3)]))[0]
            further = other.find_nearest(near)[3]
            if further > off:
                off, point = further, near
            else:
                reach *= 0.85
        worst = max(worst, off)
    return worst


# ---------------------------------------------------------------- a part with less in it

def fewest_sides(radius, sides, tolerance):
    """The fewest sides whose flats stay within a distance of the true curve."""
    if sides <= FACETED:
        return sides
    return min(sides, next((n for n in SIDES if radius * (1 - math.cos(math.pi / n)) <= tolerance), sides))


def roundness(spec):
    """How wide a round shape is and how many sides build_prop.py gives it, or None when it isn't round."""
    shape = spec.get("shape")
    if shape == "cylinder":
        radius, usual = spec["radius"], lambda r: max(12, min(48, round(r * 900)))
    elif shape == "cone":
        radius, usual = max(spec["radius"], spec.get("topRadius", 0)), lambda r: max(12, min(48, round(r * 900)))
    elif shape == "spin":
        radius, usual = max(p[0] for p in spec["profile"]), lambda r: max(12, min(48, round(r * 900)))
    elif shape == "sphere":
        radius = max(spec["radius"]) if isinstance(spec["radius"], list) else spec["radius"]
        usual = lambda r: max(12, min(48, round(r * 400)))
    elif shape == "sweep" and "radius" in spec:
        radius, usual = spec["radius"], lambda r: max(8, min(32, round(8 + r * 600)))
    else:
        return None
    return radius, int(spec.get("sides", usual(radius)))


def visible_width(spec):
    """How wide one copy of a part looks at its narrowest from the side that shows most of it."""
    if spec["shape"] == "sweep":
        return 2 * spec["radius"] if "radius" in spec else max(spec["size"])
    if spec["shape"] == "text":
        # Letters fade into a pattern long before they are too small to see.
        return spec.get("size", 0.1) * 0.5
    bm = prop.shape_mesh(spec, "Part")
    points = [v.co for v in bm.verts]
    sizes = sorted(max(p[i] for p in points) - min(p[i] for p in points) for i in range(3))
    bm.free()
    return sizes[1]


def simpler(spec, tolerance):
    """A part's recipe with fewer sides, and without bevels and cuts too small to see."""
    out = copy.deepcopy(spec)
    bevel = out.get("bevel", 0)
    if bevel * 0.75 <= tolerance:
        out.pop("bevel", None)
    elif bevel * 0.3 <= tolerance:
        out["bevelSegments"] = 1
    elif bevel * 0.08 <= tolerance:
        out["bevelSegments"] = min(2, out.get("bevelSegments", 3))
    cuts = [cut for cut in out.pop("cuts", []) if visible_width(cut) > tolerance]
    if cuts:
        out["cuts"] = cuts
    for shape in [out, *cuts]:
        if round_one := roundness(shape):
            shape["sides"] = fewest_sides(*round_one, tolerance)
    return out


def flat_text(spec, tolerance):
    """Lettering drawn with fewer points. Too thin to see from the side, it is only a front and a back."""
    curve = bpy.data.curves.new("text", "FONT")
    curve.body, curve.size = spec["text"], spec.get("size", 0.1)
    depth = spec.get("depth", 0.004)
    curve.extrude = depth / 2
    curve.align_x = curve.align_y = "CENTER"
    curve.resolution_u = 1 if curve.size * 0.05 <= tolerance else 3
    holder = bpy.data.objects.new("text", curve)
    bpy.context.scene.collection.objects.link(holder)
    bm = bmesh.new()
    evaluated = holder.evaluated_get(bpy.context.evaluated_depsgraph_get())
    bm.from_mesh(evaluated.to_mesh())
    evaluated.to_mesh_clear()
    bpy.data.objects.remove(holder)
    bpy.data.curves.remove(curve)
    if 0 < depth <= tolerance:
        bmesh.ops.delete(bm, geom=[f for f in bm.faces if abs(f.normal.z) < 0.5], context="FACES")
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-6)
    return bm


@contextlib.contextmanager
def coarse_shapes(tolerance):
    """While this lasts, build_prop.py draws curves and lettering only as finely as the tolerance asks.

    Those two have no field in a recipe, so its functions are swapped for the moment. Everything else
    about building a part stays the same code as for the full version.
    """
    steps, shape_mesh = prop.curve_steps, prop.shape_mesh

    def fewer_steps(angle, length):
        fine = steps(angle, length)
        if angle < 1e-6:
            return fine
        bend = length / angle
        most = 2 * math.acos(max(0.5, 1 - tolerance / max(bend, 1e-9)))
        return max(1, min(fine, math.ceil(angle / most - 1e-6)))

    prop.curve_steps = fewer_steps
    prop.shape_mesh = lambda spec, what: flat_text(spec, tolerance) if spec.get("shape") == "text" else shape_mesh(spec, what)
    try:
        yield
    finally:
        prop.curve_steps, prop.shape_mesh = steps, shape_mesh


def mesh_of(obj):
    mesh = obj.data
    bpy.data.objects.remove(obj)
    return mesh


@contextlib.contextmanager
def tidy():
    """Leaves nothing behind when something inside goes wrong. A part that Blender refuses has its half
    of the work in the scene by then, and every file saved later would have it in it."""
    objects, meshes = set(bpy.data.objects), set(bpy.data.meshes)
    try:
        yield
    except BaseException:
        for obj in set(bpy.data.objects) - objects:
            bpy.data.objects.remove(obj)
        for mesh in set(bpy.data.meshes) - meshes:
            bpy.data.meshes.remove(mesh)
        raise


def plain(mesh):
    """Forgets which way the corners face for the light. That belongs to corners about to change."""
    if mesh.has_custom_normals:
        mesh.attributes.remove(mesh.attributes["custom_normal"])


def thinned(mesh, ratio):
    """A copy with this share of the triangles, taking out the points that matter least, or None."""
    work = mesh.copy()
    plain(work)
    obj = bpy.data.objects.new("thin", work)
    bpy.context.scene.collection.objects.link(obj)
    modifier = obj.modifiers.new("thin", "DECIMATE")
    modifier.ratio = ratio
    modifier.use_collapse_triangulate = True
    prop.apply_modifiers(obj)
    work = mesh_of(obj)
    if not work.polygons or triangles_of(work) >= triangles_of(mesh) or opened(work) > opened(mesh) or inside_out(work, mesh):
        bpy.data.meshes.remove(work)
        return None
    return work


def opened(mesh):
    """How many edges have a gap beside them."""
    uses = {}
    for polygon in mesh.polygons:
        for key in polygon.edge_keys:
            uses[key] = uses.get(key, 0) + 1
    return sum(n == 1 for n in uses.values())


def inside_out(mesh, full):
    volumes = []
    for one in (mesh, full):
        bm = bmesh.new()
        bm.from_mesh(one)
        volumes.append(bm.calc_volume(signed=True))
        bm.free()
    return volumes[0] * volumes[1] < 0


class Part:
    """One part of the piece: its recipe, its full shape, and the lighter ones tried so far."""

    def __init__(self, spec, index, newer):
        self.spec, self.index, self.newer = spec, index, newer
        self.material = spec.get("material")
        self.mesh = mesh_of(prop.build_part(spec, index, newer))
        self.tree, self.triangles = tree_of(self.mesh), triangles_of(self.mesh)
        self.width, self.area = visible_width(spec), sum(p.area for p in self.mesh.polygons)
        self.tried, self.crisp = {}, None

    def error(self, mesh, tolerance):
        """The largest distance between a lighter shape and the full one, looking from each to the other."""
        spacing = tolerance / 2
        tree = tree_of(mesh)
        there = farthest(samples_of(self.mesh, spacing), self.tree, tree, spacing, tolerance)
        return there if there > tolerance else max(there, farthest(samples_of(mesh, spacing), tree, self.tree, spacing, tolerance))

    def lighter(self, tolerance):
        """The lightest shape within a distance of the full one, and how far off it really is."""
        tolerance = min(tolerance, self.width * SLIM)
        if tolerance not in self.tried:
            self.tried[tolerance] = self.search(tolerance)
        return self.tried[tolerance]

    def search(self, tolerance):
        best, error = self.mesh, 0.0

        def better(mesh):
            """Takes a shape over when it is lighter and close enough."""
            nonlocal best, error
            off = self.error(mesh, tolerance) if triangles_of(mesh) < triangles_of(best) else math.inf
            if off > tolerance:
                bpy.data.meshes.remove(mesh)
                return False
            if best is not self.mesh:
                bpy.data.meshes.remove(best)
            best, error = mesh, off
            return True

        # Fewer sides, fewer steps and no bevel can add up to more than each allows alone.
        for share in (0.9, 0.5, 0.25):
            spec = simpler(self.spec, tolerance * share)
            try:
                with tidy(), coarse_shapes(tolerance * share):
                    mesh = mesh_of(prop.build_part(spec, self.index, self.newer))
            except prop.RecipeError:
                # A coarser curve can run into itself where the fine one did not.
                continue
            if better(mesh):
                break
        # Still heavy: more than a box with a few extras.
        for ratio in (0.7, 0.5, 0.35, 0.25, 0.15, 0.1, 0.06, 0.03):
            if triangles_of(best) <= 24 or self.spec["shape"] == "text":
                break
            start = self.mesh if best is self.mesh else best
            mesh = thinned(start, max(ratio, 12 / triangles_of(start)))
            if mesh is None or not better(mesh):
                break
        if best is not self.mesh and self.spec["shape"] != "text":
            self.light(best)
        return best, error

    def light(self, mesh):
        """Makes a lighter shape catch the light as the full one does, by facing its corners the same way.

        Fewer sides then still look round, and a board whose rounded edges are gone still looks flat.
        For that the full shape is taken without its bevels, whose slopes belong to no side.
        """
        if not self.crisp:
            spec = {k: v for k, v in self.spec.items() if k != "bevel"}
            self.crisp = mesh_of(prop.build_part(spec, self.index, self.newer)) if len(spec) < len(self.spec) else self.mesh
            self.crisp_tree = tree_of(self.crisp)
        plain(mesh)
        mesh.shade_smooth()
        mesh.calc_loop_triangles()

        def facing(point, normal):
            where, _, side, _ = self.crisp_tree.find_nearest(point)
            polygon = self.crisp.polygons[side]
            weights = poly_3d_calc([self.crisp.vertices[v].co for v in polygon.vertices], where)
            found = sum((self.crisp.corner_normals[c].vector * w for c, w in zip(polygon.loop_indices, weights)), Vector())
            # The side itself has to face this way, not the light on it: at the tip of a cone that points up.
            return found.normalized() if polygon.normal.dot(normal) > 0.5 and found.length > 1e-6 else None

        normals = [None] * len(mesh.loops)
        # Of the triangles that share a corner, the largest one speaks for it.
        for triangle in sorted(mesh.loop_triangles, key=lambda t: -t.area):
            corners, normal = [mesh.vertices[v].co for v in triangle.vertices], triangle.normal
            centre = sum(corners, Vector()) / 3
            for loop, corner in zip(triangle.loops, corners):
                if normals[loop] is None:
                    inside = facing(corner.lerp(centre, 0.3), normal)
                    flat = inside is not None and inside.dot(normal) > 0.998
                    normals[loop] = normal.copy() if flat else facing(corner, normal) or facing(corner.lerp(centre, 0.05), normal) or normal.copy()
        mesh.normals_split_custom_set(normals)

    def free(self):
        for mesh in {self.mesh, *(mesh for mesh, _ in self.tried.values()), *([self.crisp] if self.crisp else [])}:
            bpy.data.meshes.remove(mesh)


# ---------------------------------------------------------------- a whole piece

def joined_tree(meshes):
    """One surface to look at from outside, and which entry each of its sides came from."""
    points, sides, owners = [], [], []
    for i, mesh in enumerate(meshes):
        if mesh:
            start = len(points)
            points += [v.co for v in mesh.vertices]
            sides += [[start + v for v in p.vertices] for p in mesh.polygons]
            owners += [i] * len(mesh.polygons)
    return BVHTree.FromPolygons(points, sides, epsilon=0.0), owners


def covered(parts, chosen, seen, tolerance):
    """The parts that got lost behind another colour, and the parts that hide them.

    A label 1 mm in front of a jar is lost when the two are simplified differently. A colour that only
    moved by less than the tolerance is fine: that is no worse than a shape that did.
    """
    tree, owners = joined_tree(chosen)

    def colour_at(point, normal):
        hit = tree.ray_cast(point + normal * tolerance * 2, -normal, tolerance * 4)[2]
        return None if hit is None else owners[hit]

    out = set()
    for i, points in enumerate(seen):
        if parts[i].width <= tolerance * SPECK:
            continue
        hiding = []
        for point, normal in points:
            found = colour_at(point, normal)
            if found is None or parts[found].material == parts[i].material:
                continue
            side = normal.orthogonal().normalized() * tolerance
            around = (side, -side, normal.cross(side), -normal.cross(side))
            if not any((near := colour_at(point + step, normal)) is not None and parts[near].material == parts[i].material for step in around):
                hiding.append(found)
        if len(hiding) > HIDDEN * len(points):
            out |= {i, *hiding}
    return out


def in_sight(parts, tolerance):
    """For each part, points of its surface with nothing close in front of them, and what share of its
    whole surface they stand for."""
    tree, owners = joined_tree([part.mesh for part in parts])
    out, shares = [], []
    for i, part in enumerate(parts):
        points, spread = [], samples_of(part.mesh, tolerance, most=600, corners=False)
        for point, normal in spread:
            hit = tree.ray_cast(point + normal * tolerance * 2, -normal, tolerance * 4)[2]
            if hit is not None and owners[hit] == i:
                points.append((point, normal))
        out.append(points)
        shares.append(len(points) / max(1, len(spread)))
    return out, shares


def level(parts, tolerance, before):
    """The lightest piece whose surface stays within a distance of the full one: a shape for each part
    (None where it is left out) with the largest distance that was really measured.

    before is the same list for the level before it, which is known to look right.
    """
    seen, open_share = in_sight(parts, tolerance)
    found = [part.lighter(tolerance) for part in parts]
    limits, settled = [tolerance] * len(parts), set()
    while trouble := covered(parts, [mesh for mesh, _ in found], seen, tolerance) - settled:
        for i in trouble:
            # Closer and closer to the full shape, until the level before is no heavier.
            limits[i] /= 2
            earlier = before[i] if before[i][0] else (parts[i].mesh, 0.0)
            found[i] = parts[i].lighter(limits[i]) if limits[i] > tolerance / 10 else earlier
            if triangles_of(found[i][0]) >= triangles_of(earlier[0]):
                found[i] = earlier
                settled.add(i)
    chosen, errors = [mesh for mesh, _ in found], [error for _, error in found]
    # Leave out what is too small to see and sits close to something that stays. The last part of each
    # material stays, so every version has the same materials in the same order as the full one.
    left = {}
    for part in parts:
        left[part.material] = left.get(part.material, 0) + 1
    # Only a share of a part's surface can be seen; the rest is inside other parts.
    shows = [part.area * share for part, share in zip(parts, open_share)]
    small, spare = [], GONE * sum(shows)
    for i in sorted(range(len(parts)), key=lambda i: shows[i]):
        part = parts[i]
        if part.width <= tolerance * SPECK and left[part.material] > 1 and shows[i] <= spare:
            left[part.material] -= 1
            spare -= shows[i]
            small.append(i)
    kept = joined_tree([None if i in small else mesh for i, mesh in enumerate(chosen)])[0]
    for i in small:
        off = farthest(samples_of(parts[i].mesh, tolerance / 2), parts[i].tree, kept, tolerance / 2, tolerance)
        if off <= tolerance:
            chosen[i], errors[i] = None, max(off, parts[i].width / SPECK)
    return list(zip(chosen, errors))


def assemble(parts, chosen, full, name):
    """The finished meshes of one version as objects, solid first, with the full version's materials."""
    out = []
    for mesh in full:
        whole = bmesh.new()
        for part, shape in zip(parts, chosen):
            if shape is None or part.home is not mesh:
                continue
            before = len(whole.faces)
            whole.from_mesh(shape)
            whole.faces.ensure_lookup_table()
            for face in whole.faces[before:]:
                face.material_index = part.slot
        prop.box_uvs(whole)
        made = bpy.data.meshes.new(name + ("_glass" if out else ""))
        whole.to_mesh(made)
        whole.free()
        for material in mesh.materials:
            made.materials.append(material)
        obj = bpy.data.objects.new(made.name, made)
        bpy.context.scene.collection.objects.link(obj)
        if out:
            obj.parent = out[0]
        out.append(obj)
    return out


def assign(parts, recipe, full):
    """Works out which of the piece's meshes and slots each part went to, as build_prop() does it."""
    looks = recipe.get("materials") or {}
    groups = ([], [])
    for part in parts:
        clear = part.material is not None and looks[part.material].get("clear", 0) > 0
        slots = groups[1 if clear else 0]
        if part.material not in slots:
            slots.append(part.material)
        part.clear, part.slot = clear, slots.index(part.material)
    both = [slots for slots in groups if slots]
    if [len(slots) for slots in both] != [len(mesh.materials) for mesh in full]:
        raise RuntimeError("The lighter versions sort their materials differently from build_prop.py.")
    for part in parts:
        part.home = full[both.index(groups[1 if part.clear else 0])]


def radius_of(full):
    """Half the diagonal of a piece's outer box, which layout.json also gives."""
    points = [v.co for mesh in full for v in mesh.vertices]
    return (Vector([max(p[i] for p in points) for i in range(3)]) - Vector([min(p[i] for p in points) for i in range(3)])).length / 2


def add_lods(recipe, full, name, taken, save):
    """Saves a piece's lighter versions and returns what the report says about each, nearest first.

    full is the piece's finished meshes, solid first. taken holds the file names already in use, and
    save(name) writes everything in the scene to a file.
    """
    heavy = sum(map(triangles_of, full))
    if heavy < WORTH:
        return []
    newer = recipe.get("format") == prop.FORMAT_2
    parts = [Part(spec, i, newer) for i, spec in enumerate(recipe["parts"]) if spec.get("collision") != "only"]
    out = []
    try:
        assign(parts, recipe, full)
        radius, before, last = radius_of(full), heavy, NEAREST
        found = [(part.mesh, 0.0) for part in parts]
        for aim in AIMS:
            found = level(parts, error_for(aim, radius), found)
            chosen, error = [mesh for mesh, _ in found], max(error for _, error in found)
            count = sum(triangles_of(mesh) for mesh in chosen if mesh)
            if count > before * SHARE:
                continue
            called = f"{name}-lod{len(out) + 1}"
            # A piece of the place may have this very name.
            while called in taken:
                called += "-far"
            taken.add(called)
            made = assemble(parts, chosen, full, called)
            save(called)
            for obj in made:
                bpy.data.meshes.remove(mesh_of(obj))
            # Rounded down, so it never takes over sooner than the error allows.
            last = min(last, math.floor(screen_for(error, radius) * 1e4) / 1e4)
            out.append({"file": f"pieces/{called}.glb", "triangles": count, "error": math.ceil(error * 1e5) / 1e5, "screen": last})
            before, last = count, last * 0.8
            if count < WORTH / 2:
                break
    finally:
        for part in parts:
            part.free()
    return out
