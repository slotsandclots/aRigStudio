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

import argparse
import json
import math
import os
import sys

import bmesh
import bpy
from mathutils import Matrix, Vector

FORMAT = "aRigStudio prop 1"
SHAPES = ("box", "cylinder", "text")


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
    else:
        raise RecipeError(f'{what}: "shape" has to be one of {", ".join(SHAPES)}.')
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


def build_part(spec, index):
    if not isinstance(spec, dict):
        raise RecipeError(f"Part {index + 1} should be a group in {{ }}.")
    name = spec.get("name") or f"Part {index + 1}"
    what = f'Part "{name}"'
    obj = build_object(spec, what, name)
    # Flat faces stay crisp, bevels and round sides shade smoothly.
    obj.data.shade_smooth()
    obj.data.set_sharp_from_angle(angle=math.radians(40))

    cutters = []
    for i, cut in enumerate(spec.get("cuts", [])):
        if not isinstance(cut, dict) or cut.get("shape") not in ("box", "cylinder"):
            raise RecipeError(f"{what}: cut {i + 1} has to be a box or a cylinder.")
        cutter = build_object(cut, f"{what} cut {i + 1}", f"{name} cut {i + 1}")
        cutters.append(cutter)
        boolean = obj.modifiers.new(f"cut {i + 1}", "BOOLEAN")
        boolean.operation = "DIFFERENCE"
        boolean.solver = "EXACT"
        boolean.object = cutter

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
    return obj


def make_material(name, spec):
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
    # Props are closed shapes, so engines need not draw the inside faces.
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


def build_prop(recipe):
    if not isinstance(recipe, dict):
        raise RecipeError("The recipe should be one group in { }.")
    if recipe.get("format", FORMAT) != FORMAT:
        raise RecipeError(f'This recipe is "{recipe.get("format")}"; this Blender script reads "{FORMAT}".')
    name = recipe.get("name")
    if not isinstance(name, str) or not name.strip():
        raise RecipeError('The recipe needs a "name", such as "Motel ice machine".')
    specs = recipe.get("materials") or {}
    if not isinstance(specs, dict):
        raise RecipeError('"materials" should be a group of named materials.')
    materials = {key: make_material(key, value) for key, value in specs.items()}
    parts = recipe.get("parts")
    if not isinstance(parts, list) or not parts:
        raise RecipeError('The recipe needs a list of "parts".')

    whole = bmesh.new()
    slots = []
    for i, spec in enumerate(parts):
        obj = build_part(spec, i)
        key = spec.get("material")
        if key is not None and key not in materials:
            raise RecipeError(f'Part "{obj.name}" uses material "{key}", which the recipe does not list.')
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

    box_uvs(whole)
    label = "_".join(name.split())
    mesh = bpy.data.meshes.new(label)
    whole.to_mesh(mesh)
    whole.free()
    for key in slots:
        mesh.materials.append(materials[key] if key else None)
    prop = bpy.data.objects.new(label, mesh)
    bpy.context.scene.collection.objects.link(prop)
    return prop, name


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


# EEVEE is quick but needs a graphics card. Cycles on the processor works anywhere, such as a
# cloud machine, and takes longer. aRigStudio asks for "cycles" when EEVEE cannot start.
def setup_render(scene, width, height, renderer):
    wanted = ("CYCLES",) if renderer == "cycles" else ("BLENDER_EEVEE", "BLENDER_EEVEE_NEXT", "CYCLES")
    engine = None
    for name in wanted:
        try:
            scene.render.engine = name  # Blender refuses names this version does not have.
            engine = name
            break
        except TypeError:
            continue
    if engine is None:
        raise RecipeError("This Blender has none of the renderers aRigStudio uses (EEVEE or Cycles).")
    if engine == "CYCLES":
        scene.cycles.device = "CPU"
        scene.cycles.samples = 48
        scene.cycles.use_adaptive_sampling = True
        scene.cycles.use_denoising = True
    else:
        scene.eevee.taa_render_samples = 64
        if hasattr(scene.eevee, "use_raytracing"):
            scene.eevee.use_raytracing = True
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


def render_views(prop, folder, width, height, renderer="auto"):
    scene = bpy.context.scene
    setup_world(scene)
    engine = setup_render(scene, width, height, renderer)
    points = [prop.matrix_world @ v.co for v in prop.data.vertices]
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
    parser.add_argument("--renderer", choices=("auto", "eevee", "cycles"), default="auto")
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
    prop, name = build_prop(recipe)

    os.makedirs(os.path.dirname(os.path.abspath(options.glb)), exist_ok=True)
    bpy.ops.export_scene.gltf(filepath=options.glb, export_format="GLB", export_yup=True,
                              export_apply=True, export_cameras=False, export_lights=False)
    say("saved " + options.glb)

    engine, files, size = None, [], None
    if options.views:
        os.makedirs(options.views, exist_ok=True)
        engine, files, size = render_views(prop, options.views, *options.panel, options.renderer)

    mesh = prop.data
    if size is None:
        points = [v.co for v in mesh.vertices]
        size = Vector((max(p[i] for p in points) - min(p[i] for p in points) for i in range(3)))
    report = {
        "name": name,
        "blender": bpy.app.version_string,
        "renderer": engine,
        "points": len(mesh.vertices),
        "triangles": sum(len(p.vertices) - 2 for p in mesh.polygons),
        "materials": [m.name if m else "" for m in mesh.materials],
        # Width, height and depth in metres, back in aRigStudio's frame.
        "size": [round(size.x, 4), round(size.z, 4), round(size.y, 4)],
        "views": [os.path.splitext(os.path.basename(f))[0] for f in files],
    }
    if options.report:
        with open(options.report, "w", encoding="utf-8") as file:
            json.dump(report, file, indent=2)
    say("done")


try:
    main()
except RecipeError as problem:
    print("ARIG-ERROR: " + str(problem), flush=True)
    sys.exit(3)
