# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 the aRigStudio authors.
#
# This script runs inside Blender, so it is licensed under the GPL like Blender itself
# (see COPYING.txt next to it). What it builds belongs to whoever wrote the recipe.
#
# aRigStudio calls it like this (Blender stays hidden):
#   blender --background --factory-startup --python-exit-code 3 --python build_place.py --
#       --plan plan.json --out out --name motel-room --views out/views --panel 640 400
#       --report out/report.json [--unreal]
#
# The plan is what aRigStudio makes of a place recipe: a list of pieces, each an ordinary prop
# recipe with plain numbers, where every copy of them stands, and the ground as a grid of heights.
# This builds each piece once, places linked copies of it, and saves the whole place as one GLB
# plus one GLB per piece. With --unreal the piece files also carry collision (see collision.py),
# and detailed pieces get lighter versions for far away (see lods.py).
# A problem is printed on a line that starts with ARIG-ERROR, as in build_prop.py.

import argparse
import json
import math
import os
import re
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
from build_prop import RECIPE_TO_BLENDER, RecipeError, number, say, triple  # noqa: E402

FORMAT = "aRigStudio place plan 1"
GROUND = "ground"
BLENDER_TO_RECIPE = RECIPE_TO_BLENDER.inverted()


# ---------------------------------------------------------------- pieces

class Materials:
    """Makes each material once, however many pieces list it."""

    def __init__(self):
        self.made, self.names = {}, {}

    def get(self, name, spec, newer):
        key = (name, json.dumps(spec, sort_keys=True), newer)
        if key not in self.made:
            # Two pieces may use one name for different looks. The second gets a number.
            count = self.names[name] = self.names.get(name, 0) + 1
            material = prop.make_material(name, spec, newer)
            material.name = name if count == 1 else f"{name}_{count}"
            self.made[key] = material
        return self.made[key]


def points_of(meshes):
    """Every point of some meshes as rows of x, y, z in Blender's frame."""
    out = []
    for mesh in meshes:
        flat = np.empty(len(mesh.vertices) * 3, dtype=np.float32)
        mesh.vertices.foreach_get("co", flat)
        out.append(flat.reshape(-1, 3))
    return np.concatenate(out).astype(np.float64)


def moved(points, matrix):
    m = np.array(matrix, dtype=np.float64)
    return points @ m[:3, :3].T + m[:3, 3]


def recipe_box(points):
    """The smallest and largest x, y and z of points in Blender's frame, in the recipe's."""
    turned = moved(points, BLENDER_TO_RECIPE)
    return turned.min(axis=0), turned.max(axis=0)


def triangles_of(meshes):
    return sum(len(p.vertices) - 2 for mesh in meshes for p in mesh.polygons)


def save_glb(path):
    bpy.ops.export_scene.gltf(filepath=path, export_format="GLB", export_yup=True,
                              export_apply=True, export_cameras=False, export_lights=False)


class Piece:
    """One building block: its meshes, solid first, and what the report says about it."""

    def __init__(self, name, meshes, hulls, role=""):
        self.name, self.meshes, self.role = name, meshes, role
        self.points = points_of(meshes)
        self.triangles = triangles_of(meshes)
        self.lamps = lamps_of(meshes)
        low, high = recipe_box(self.points)
        self.about = {"id": name, "points": len(self.points), "triangles": self.triangles,
                      "low": [round(float(v), 4) for v in low], "high": [round(float(v), 4) for v in high], "collision": hulls}
        # Unreal has to draw these another way (place_in_unreal.py).
        clear = [mesh.name for mesh in meshes if any(m and m.surface_render_method == "BLENDED" for m in mesh.materials)]
        if clear:
            self.about["seeThrough"] = clear


def lamps_of(meshes):
    """Where a piece gives off light: (place, strength, colour) for each glowing patch.

    A glowing surface lights nothing around it in quick pictures, so they get a lamp there too.
    """
    spots = {}
    for mesh in meshes:
        for polygon in mesh.polygons:
            material = mesh.materials[polygon.material_index] if mesh.materials else None
            shader = material and material.node_tree.nodes.get("Principled BSDF")
            strength = shader.inputs["Emission Strength"].default_value if shader else 0
            if strength <= 0:
                continue
            tint = tuple(shader.inputs["Emission Color"].default_value)[:3]
            if max(tint) <= 0:
                continue
            spot = spots.setdefault((tuple(round(v / 0.6) for v in polygon.center), tint), [0.0, Vector()])
            power = polygon.area * strength * max(tint)
            spot[0] += power
            spot[1] += polygon.center * power
    return [(where / power, power, tint) for (_, tint), (power, where) in spots.items()]


def build_piece(spec, index, materials, folder, unreal):
    if not isinstance(spec, dict) or not isinstance(spec.get("id"), str) or not re.fullmatch(r"[a-z0-9-]+", spec["id"]):
        raise RecipeError(f'Piece {index + 1} needs an "id" of small letters, digits and dashes.')
    name = spec["id"]
    if name == GROUND:
        raise RecipeError(f'A piece is called "{GROUND}", which is the name of the ground itself. Call it something else.')
    try:
        props, _ = prop.build_prop(spec.get("recipe"), materials.get)
        # The id is unique in the place; the recipe's own name may not be.
        for obj, called in zip(props, (name, name + "_glass")):
            obj.name = obj.data.name = called
        hulls = []
        if unreal:
            import collision
            hulls = collision.add_collision(spec["recipe"], props)
    except RecipeError as problem:
        raise RecipeError(f'Piece "{name}": {problem}') from None
    save_glb(os.path.join(folder, name + ".glb"))
    if hulls:
        collision.remove_collision(hulls)
    meshes = [obj.data for obj in props]
    for obj in props:
        bpy.data.objects.remove(obj)
    return Piece(name, meshes, len(hulls), spec.get("role", ""))


def add_lods(listed, pieces, folder):
    """Saves the lighter versions of detailed pieces, once every full one is safely saved.

    They work from the recipe and leave the scene as empty as they found it. A piece can do without them,
    so nothing that goes wrong here stops the place. Returns what to tell about the ones that got none.
    """
    taken, notes = {GROUND, *pieces}, []
    for spec in listed:
        piece, saved, made = pieces[spec["id"]], [], []

        def save(name):
            saved.append(os.path.join(folder, name + ".glb"))
            save_glb(saved[-1])
        try:
            import lods
            with lods.tidy():
                made = lods.add_lods(spec["recipe"], piece.meshes, piece.name, taken, save)
                if bpy.data.objects:
                    raise RuntimeError("something was left in the scene")
        except Exception as problem:  # Blender's own errors come in many kinds.
            made = []
            for path in saved:
                if os.path.exists(path):
                    os.remove(path)
            for obj in list(bpy.data.objects):
                bpy.data.objects.remove(obj)
            notes.append(f'Piece "{piece.name}" got no lighter versions for far away ({" ".join(str(problem).split()) or type(problem).__name__}). The full one is fine.')
            say(notes[-1])
        if made:
            piece.about["lods"] = made
            say(f"{piece.name}: {piece.triangles} triangles, then " + ", ".join(str(one["triangles"]) for one in made))
    return notes


def build_ground(spec, materials, folder):
    """The ground as one mesh. Each square cell is split from its (low x, low z) corner to its
    (high x, high z) corner, exactly as aRigStudio does when it stands things on it."""
    origin = spec.get("origin")
    if not isinstance(origin, list) or len(origin) != 2:
        raise RecipeError('The ground needs an "origin" of two numbers.')
    x0, z0 = (number(v, "The ground's origin") for v in origin)
    step = number(spec.get("step"), "The ground's step", 0.001, 1000)
    columns = int(number(spec.get("columns"), "The ground's columns", 2, 1001))
    rows = int(number(spec.get("rows"), "The ground's rows", 2, 1001))
    heights, cells, looks = spec.get("heights"), spec.get("cells"), spec.get("materials")
    if not isinstance(heights, list) or len(heights) != columns * rows:
        raise RecipeError(f"The ground needs {columns * rows} heights, one for each of its {columns} by {rows} points.")
    if not isinstance(looks, list) or not looks:
        raise RecipeError('The ground needs a list of "materials".')
    if not isinstance(cells, list) or len(cells) != (columns - 1) * (rows - 1):
        raise RecipeError(f"The ground needs {(columns - 1) * (rows - 1)} cells, one for each square between its points.")
    if any(not isinstance(c, int) or not 0 <= c < len(looks) for c in cells):
        raise RecipeError("A cell of the ground uses a material that is not in its list.")
    # Blender's frame: x stays, z becomes -y and height becomes z.
    corners = [(x0 + step * c, -(z0 + step * r), number(heights[r * columns + c], "A height of the ground"))
               for r in range(rows) for c in range(columns)]
    faces, slots = [], []
    for r in range(rows - 1):
        for c in range(columns - 1):
            here = r * columns + c
            faces += [(here, here + columns, here + columns + 1), (here, here + columns + 1, here + 1)]
            slots += [cells[r * (columns - 1) + c]] * 2
    mesh = bpy.data.meshes.new(GROUND)
    mesh.from_pydata(corners, [], faces)
    for look in looks:
        if not isinstance(look, dict) or not isinstance(look.get("name"), str):
            raise RecipeError('Every material of the ground needs a "name".')
        mesh.materials.append(materials.get(look["name"], {k: v for k, v in look.items() if k != "name"}, True))
    mesh.polygons.foreach_set("material_index", slots)
    mesh.shade_smooth()
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bm.normal_update()
    prop.box_uvs(bm)
    bm.to_mesh(mesh)
    bm.free()
    obj = bpy.data.objects.new(GROUND, mesh)
    bpy.context.scene.collection.objects.link(obj)
    save_glb(os.path.join(folder, GROUND + ".glb"))
    # Unreal walks on the mesh itself, so the ground needs no hulls.
    return Piece(GROUND, [mesh], 0), obj


def place_copies(plan, pieces):
    """An object for every copy, sharing its piece's meshes. Returns (piece, object) pairs."""
    instances = plan.get("instances")
    if not isinstance(instances, list):
        raise RecipeError('The plan needs a list of "instances".')
    scene, out = bpy.context.scene, []
    for i, spec in enumerate(instances):
        if not isinstance(spec, dict) or spec.get("piece") not in pieces:
            raise RecipeError(f"Item {i + 1} of the place uses a piece that the plan does not list.")
        piece = pieces[spec["piece"]]
        name = spec.get("name") or piece.name
        what = f'"{name}"'
        scale = number(spec.get("scale", 1), f"{what} scale", 0.001, 1000)
        stand = Matrix.Translation(Vector(triple(spec.get("at", [0, 0, 0]), f"{what} at"))) \
            @ prop.turn_matrix(triple(spec.get("turn", [0, 0, 0]), f"{what} turn")) @ Matrix.Scale(scale, 4)
        solid = bpy.data.objects.new(name, piece.meshes[0])
        # The meshes are in Blender's frame already, so step back into the recipe's to place them.
        solid.matrix_world = RECIPE_TO_BLENDER @ stand @ BLENDER_TO_RECIPE
        scene.collection.objects.link(solid)
        for mesh in piece.meshes[1:]:
            glass = bpy.data.objects.new(name + "_glass", mesh)
            glass.parent = solid
            scene.collection.objects.link(glass)
        out.append((piece, solid))
    bpy.context.view_layer.update()
    return out


# ---------------------------------------------------------------- pictures

# From straight down (0) to straight up (1). The far distance is pale haze rather than a hard, dark
# edge, because places are small and most views look out past where the ground stops.
SKY = [(0.0, (0.30, 0.28, 0.25)), (0.40, (0.42, 0.43, 0.42)), (0.49, (0.80, 0.86, 0.92)),
       (0.52, (0.72, 0.83, 0.96)), (0.62, (0.36, 0.58, 0.95)), (1.0, (0.19, 0.36, 0.74))]


def setup_sky(scene):
    """A clear afternoon: blue overhead, pale at the horizon, and dull light from below."""
    world = bpy.data.worlds.new("Sky")
    scene.world = world
    if bpy.app.version < (5, 0, 0):
        world.use_nodes = True
    nodes, links = world.node_tree.nodes, world.node_tree.links
    background = nodes.get("Background")
    coords = nodes.new("ShaderNodeTexCoord")
    split = nodes.new("ShaderNodeSeparateXYZ")
    height = nodes.new("ShaderNodeMath")
    height.operation = "MULTIPLY_ADD"
    height.inputs[1].default_value = height.inputs[2].default_value = 0.5
    ramp = nodes.new("ShaderNodeValToRGB")
    links.new(coords.outputs["Generated"], split.inputs[0])
    links.new(split.outputs["Z"], height.inputs[0])
    links.new(height.outputs[0], ramp.inputs["Fac"])
    elements = ramp.color_ramp.elements
    elements[0].position, elements[1].position = SKY[0][0], SKY[-1][0]
    for position, _ in SKY[1:-1]:
        elements.new(position)
    # They are kept in order, so colour them once all are there.
    for element, (_, tint) in zip(elements, SKY):
        element.color = (*tint, 1)
    links.new(ramp.outputs["Color"], background.inputs["Color"])
    background.inputs["Strength"].default_value = 1.15


# How many glowing things get a lamp of their own in one picture.
MOST_GLOWS = 8


def lamp(kind, name, power, tint=(1, 1, 1)):
    data = bpy.data.lights.new(name, kind)
    data.energy, data.color = power, tint
    obj = bpy.data.objects.new(name, data)
    bpy.context.scene.collection.objects.link(obj)
    return obj


def roof_above(scene, eye):
    """How far up the first thing over a point is, or None under open sky."""
    hit, where, *_ = scene.ray_cast(bpy.context.evaluated_depsgraph_get(), eye, Vector((0, 0, 1)))
    return (where - eye).z if hit else None


def render_place(plan, placed, ground, folder, width, height):
    scene = bpy.context.scene
    setup_sky(scene)
    prop.setup_render(scene, width, height)
    if not os.environ.get("ARIGSTUDIO_SAMPLES", "").strip():
        # A place has several big pictures and no fine detail to polish.
        if scene.render.engine == "CYCLES":
            scene.cycles.samples = 24
        else:
            scene.eevee.taa_render_samples = 24
    scene.view_settings.exposure = -0.25

    # Sun from the front left, high enough to reach the floor of a room with its ceiling off.
    sun = lamp("SUN", "Sun", 4.0, (1.0, 0.94, 0.84))
    sun.data.angle = math.radians(4)
    sun.matrix_world = (RECIPE_TO_BLENDER.to_3x3() @ Vector((-0.45, 1.0, 0.55))).to_track_quat("Z", "Y").to_matrix().to_4x4()

    clouds = [moved(piece.points, obj.matrix_world) for piece, obj in placed]
    if ground:
        clouds.append(ground[0].points)
    # Roofs are off in the pictures from outside, so those don't leave room for them.
    kept = [c for (piece, _), c in zip(placed, clouds) if piece.role != "roof"] + clouds[len(placed):]
    everything = np.concatenate(kept or clouds)
    low, high = everything.min(axis=0), everything.max(axis=0)
    centre, reach = Vector((low + high) / 2), float(np.linalg.norm(high - low))
    lids = [o for piece, obj in placed if kept and piece.role in ("ceiling", "roof") for o in (obj, *obj.children)]
    # How many floors are under each copy.
    levels = [int(spec.get("level", 0)) for spec in plan["instances"]]
    glows = [(obj.matrix_world @ where, power * obj.matrix_world.to_scale().x ** 2, tint)
             for piece, obj in placed for where, power, tint in piece.lamps]

    data = bpy.data.cameras.new("Camera")
    camera = bpy.data.objects.new("Camera", data)
    scene.collection.objects.link(camera)
    scene.camera = camera
    data.sensor_fit = "AUTO"
    data.clip_end = reach * 20 + 100
    aspect = width / height
    files = []

    def take(name, eye, look):
        # Glowing things light what is near them. The strongest few are enough.
        close = sorted(glows, key=lambda g: -g[1] / max(0.3, (g[0] - look).length_squared))[:MOST_GLOWS]
        extra = []
        for where, power, tint in close:
            light = lamp("POINT", "Glow", power * 6, tuple(c / max(tint) for c in tint))
            # It sits inside the glowing shape, whose own surface must not block it.
            light.data.use_shadow = False
            light.data.shadow_soft_size = 0.1
            light.matrix_world = Matrix.Translation(where)
            extra.append(light)
        if eye is not None and (roof := roof_above(scene, eye)) is not None:
            # Indoors the sun can't get in, so hang a soft lamp between the camera and what it
            # looks at, a little under the ceiling.
            aim = eye.lerp(look, 0.5)
            spot = Vector((aim.x, aim.y, eye.z + min(roof * 0.7, 2.0)))
            light = lamp("POINT", "Room light", 25 * max(1.5, min(5.0, (look - eye).length)) ** 2, (1.0, 0.94, 0.86))
            light.data.shadow_soft_size = 0.35
            # No bright disc of it in the windows.
            light.data.specular_factor = 0
            light.matrix_world = Matrix.Translation(spot)
            extra.append(light)
        path = os.path.join(folder, name + ".png")
        scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        files.append(name)
        for light in extra:
            bulb = light.data
            bpy.data.objects.remove(light)
            bpy.data.lights.remove(bulb)
        say(f"rendered {name}")

    def fit(direction, up):
        turn = prop.camera_basis(Vector(direction), Vector(up))
        return turn, (everything - np.array(centre)) @ np.array(turn, dtype=np.float64)

    # Seen from outside, with the lids off.
    for obj in lids:
        obj.hide_render = True
    margin, half = 1.06, 18.0 / 50.0
    tan_x, tan_y = (half, half / aspect) if aspect >= 1 else (half * aspect, half)
    # Rooms are looked into from higher up, so the near walls hide less.
    tilt = 0.85 if lids else 0.55
    turn, local = fit((math.sin(0.6) * math.cos(tilt), math.sin(tilt), math.cos(0.6) * math.cos(tilt)), (0, 1, 0))
    data.lens = 50
    data.clip_start = 0.05
    # The nearest the camera can be, and how far to slide it sideways and up, to fit every point.
    x, y, z = local.T
    right, left = (x + z * tan_x).max(), (-x + z * tan_x).max()
    top, bottom = (y + z * tan_y).max(), (-y + z * tan_y).max()
    distance = max((right + left) / 2 / tan_x, (top + bottom) / 2 / tan_y) * margin
    camera.matrix_world = Matrix.Translation(centre + turn @ Vector(((right - left) / 2, (top - bottom) / 2, distance))) @ turn.to_4x4()
    take("overview", None, centre)
    # The floors above hide the lower ones, so the lowest three are also seen without them.
    for level in range(min(3, max(levels, default=0))):
        above = [o for (_, obj), at in zip(placed, levels) if at > level for o in (obj, *obj.children)]
        for obj in above:
            obj.hide_render = True
        take(f"floor{level + 1}", None, centre)
        for obj in above:
            obj.hide_render = obj in lids

    # Straight down, with the front at the bottom of the picture.
    turn, local = fit((0, 1, 0), (0, 0, -1))
    wide, tall = np.ptp(local[:, 0]), np.ptp(local[:, 1])
    data.type = "ORTHO"
    data.ortho_scale = float(max(wide, tall * aspect) if aspect >= 1 else max(tall, wide / aspect)) * margin
    camera.matrix_world = Matrix.Translation(centre + Vector((0, 0, reach + 1))) @ turn.to_4x4()
    take("plan", None, centre)

    # From where a person might stand, with the ceilings and roofs back on and the sky showing.
    for obj in lids:
        obj.hide_render = False
    scene.render.film_transparent = False
    data.type = "PERSP"
    data.lens = 22
    for i, view in enumerate(plan.get("views") or []):
        what = f'View "{view.get("name") or i + 1}"' if isinstance(view, dict) else f"View {i + 1}"
        if not isinstance(view, dict):
            raise RecipeError(f"{what} should be a group in {{ }}.")
        eye, look = Vector(triple(view.get("at"), f"{what} at")), Vector(triple(view.get("look"), f"{what} look"))
        back = eye - look
        if back.length < 0.001:
            raise RecipeError(f"{what} looks at the spot it stands on. Move one of the two.")
        up = Vector((0, 0, -1)) if abs(back.normalized().y) > 0.999 else Vector((0, 1, 0))
        eye, look = RECIPE_TO_BLENDER @ eye, RECIPE_TO_BLENDER @ look
        camera.matrix_world = Matrix.Translation(eye) @ prop.camera_basis(back, up).to_4x4()
        take(f"view{i + 1}", eye, look)
    return files


# ---------------------------------------------------------------- main

def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    parser = argparse.ArgumentParser(prog="build_place.py")
    parser.add_argument("--plan", required=True)
    parser.add_argument("--out", required=True)
    parser.add_argument("--name", required=True)
    parser.add_argument("--views")
    parser.add_argument("--panel", nargs=2, type=int, default=[640, 400])
    parser.add_argument("--report")
    parser.add_argument("--unreal", action="store_true")
    options = parser.parse_args(argv)

    if bpy.app.version < (4, 2, 0):
        raise RecipeError(f"This needs Blender 4.2 or newer; this one is {bpy.app.version_string}.")
    try:
        with open(options.plan, encoding="utf-8") as file:
            plan = json.load(file)
    except json.JSONDecodeError as problem:
        raise RecipeError(f"The plan is not valid JSON (line {problem.lineno}): {problem.msg}.") from None
    if not isinstance(plan, dict) or plan.get("format") != FORMAT:
        found = plan.get("format") if isinstance(plan, dict) else None
        raise RecipeError(f'This plan is "{found}"; this Blender script reads "{FORMAT}". Build places through aRigStudio.')

    for obj in list(bpy.data.objects):
        bpy.data.objects.remove(obj)
    # Blender takes a relative path from the drive's root in places, not the working folder.
    out = os.path.abspath(options.out)
    folder = os.path.join(out, "pieces")
    os.makedirs(folder, exist_ok=True)

    materials, pieces = Materials(), {}
    listed = plan.get("pieces")
    if not isinstance(listed, list):
        raise RecipeError('The plan needs a list of "pieces".')
    for i, spec in enumerate(listed):
        piece = build_piece(spec, i, materials, folder, options.unreal)
        if piece.name in pieces:
            raise RecipeError(f'Two pieces are called "{piece.name}".')
        pieces[piece.name] = piece
        say(f"piece {i + 1} of {len(listed)}: {piece.name}")
    notes = []
    if options.unreal:
        notes = add_lods(listed, pieces, folder)
    ground = build_ground(plan["ground"], materials, folder) if plan.get("ground") else None
    placed = place_copies(plan, pieces)
    if not placed and not ground:
        raise RecipeError("There is nothing in this place yet. Add a room, some ground or something to stand in it.")

    save_glb(os.path.join(out, options.name + ".glb"))
    say(f"saved {options.name}.glb and {len(pieces) + bool(ground)} pieces")

    files = []
    if options.views:
        views = os.path.abspath(options.views)
        os.makedirs(views, exist_ok=True)
        files = render_place(plan, placed, ground, views, *options.panel)

    boxes = [recipe_box(moved(piece.points, obj.matrix_world)) for piece, obj in placed]
    if ground:
        boxes.append(recipe_box(ground[0].points))
    size = np.max([b[1] for b in boxes], axis=0) - np.min([b[0] for b in boxes], axis=0)
    report = {
        "name": plan.get("name"),
        "blender": bpy.app.version_string,
        "pieces": [piece.about for piece in pieces.values()] + ([ground[0].about] if ground else []),
        "instances": len(placed),
        "triangles": sum(piece.triangles for piece, _ in placed) + (ground[0].triangles if ground else 0),
        # Width, height and depth in metres, in aRigStudio's frame.
        "size": [round(float(v), 4) for v in size],
        "views": files,
    }
    if notes:
        report["notes"] = notes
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
