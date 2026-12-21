# SPDX-License-Identifier: GPL-3.0-or-later
# Standalone Blender Python prop generator invoked headlessly by aRigStudio:
#   blender --background --factory-startup --python generate_prop.py -- <recipe.json> <output.glb>

import json
import math
import os
import sys
import bpy
import bmesh
from mathutils import Vector, Matrix


def srgb_to_linear(c):
    if c <= 0.04045:
        return c / 12.92
    return ((c + 0.055) / 1.055) ** 2.4


def hex_to_rgba(hex_str, default=(0.6, 0.4, 0.25, 1.0)):
    if not hex_str:
        return default
    s = hex_str.strip().lstrip("#")
    if len(s) != 6:
        return default
    try:
        r = srgb_to_linear(int(s[0:2], 16) / 255.0)
        g = srgb_to_linear(int(s[2:4], 16) / 255.0)
        b = srgb_to_linear(int(s[4:6], 16) / 255.0)
        return (r, g, b, 1.0)
    except ValueError:
        return default


def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def make_material(name, hex_color, roughness=0.55, metallic=0.0, emission_strength=0.0, style="anime"):
    mat = bpy.data.materials.new(name=name)
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = nt.nodes.get("Principled BSDF")
    rgba = hex_to_rgba(hex_color)
    if bsdf:
        bsdf.inputs["Base Color"].default_value = rgba
        r_eff = max(0.08, min(0.95, roughness * (0.92 if style == "anime" else 1.05)))
        bsdf.inputs["Roughness"].default_value = r_eff
        bsdf.inputs["Metallic"].default_value = max(0.0, min(1.0, metallic))
        if emission_strength > 0.0 and "Emission Color" in bsdf.inputs:
            bsdf.inputs["Emission Color"].default_value = rgba
            if "Emission Strength" in bsdf.inputs:
                bsdf.inputs["Emission Strength"].default_value = emission_strength
    return mat


def add_box(bm, center, size, mat_index=0):
    mat = Matrix.Translation(center) @ Matrix.Diagonal((size[0], size[1], size[2], 1.0))
    ret = bmesh.ops.create_cube(bm, size=1.0, matrix=mat)
    verts = set(ret["verts"])
    for f in bm.faces:
        if all(v in verts for v in f.verts):
            f.material_index = mat_index
    return ret["verts"]


def add_cylinder(bm, center, radius_bottom, radius_top, height, segments=24, mat_index=0):
    mat = Matrix.Translation(center)
    ret = bmesh.ops.create_cone(
        bm,
        cap_ends=True,
        cap_tris=False,
        segments=max(8, segments),
        radius1=radius_bottom,
        radius2=radius_top,
        depth=height,
        matrix=mat,
    )
    verts = set(ret["verts"])
    for f in bm.faces:
        if all(v in verts for v in f.verts):
            f.material_index = mat_index
    return ret["verts"]


def add_lathe(bm, profile_rz, segments=24, mat_index=0, closed_loop=False, cap_bottom=True, cap_top=True):
    segs = max(12, segments)
    rings = []
    for r, z in profile_rz:
        ring = []
        for i in range(segs):
            ang = 2.0 * math.pi * i / segs
            v = bm.verts.new((math.cos(ang) * r, math.sin(ang) * r, z))
            ring.append(v)
        rings.append(ring)
    ring_count = len(rings) if closed_loop else len(rings) - 1
    for j in range(ring_count):
        r0, r1 = rings[j], rings[(j + 1) % len(rings)]
        for i in range(segs):
            ni = (i + 1) % segs
            f = bm.faces.new((r0[i], r0[ni], r1[ni], r1[i]))
            f.material_index = mat_index
    if not closed_loop:
        if cap_bottom and profile_rz[0][0] > 1e-4:
            f_bot = bm.faces.new(list(reversed(rings[0])))
            f_bot.material_index = mat_index
        if cap_top and profile_rz[-1][0] > 1e-4:
            f_top = bm.faces.new(rings[-1])
            f_top.material_index = mat_index


def build_crate(bm, w, h, d):
    # Main recessed wooden body (mat 0)
    add_box(bm, (0, 0, h * 0.5), (w * 0.90, d * 0.90, h * 0.90), mat_index=0)
    # 12 perimeter framing battens (mat 1)
    bw = min(w, h, d) * 0.11
    for sx in (-1, 1):
        for sy in (-1, 1):
            add_box(bm, (sx * (w * 0.5 - bw * 0.5), sy * (d * 0.5 - bw * 0.5), h * 0.5), (bw, bw, h), mat_index=1)
    for sz in (bw * 0.5, h - bw * 0.5):
        for sy in (-1, 1):
            add_box(bm, (0, sy * (d * 0.5 - bw * 0.5), sz), (w, bw, bw), mat_index=1)
        for sx in (-1, 1):
            add_box(bm, (sx * (w * 0.5 - bw * 0.5), 0, sz), (bw, d, bw), mat_index=1)
    # Diagonal front & back braces (mat 1)
    diag_len = math.hypot(w - bw * 2.1, h - bw * 2.1)
    angle = math.atan2(h - bw * 2.1, w - bw * 2.1)
    for sy in (-1, 1):
        m = (
            Matrix.Translation((0, sy * (d * 0.47), h * 0.5))
            @ Matrix.Rotation(angle, 4, "Y")
            @ Matrix.Diagonal((diag_len, bw * 0.45, bw * 0.72, 1.0))
        )
        ret = bmesh.ops.create_cube(bm, size=1.0, matrix=m)
        verts = set(ret["verts"])
        for f in bm.faces:
            if all(v in verts for v in f.verts):
                f.material_index = 1
    # 8 corner iron brackets (mat 2)
    cb = bw * 1.12
    for sx in (-1, 1):
        for sy in (-1, 1):
            for sz in (cb * 0.48, h - cb * 0.48):
                add_box(bm, (sx * (w * 0.5 - cb * 0.46), sy * (d * 0.5 - cb * 0.46), sz), (cb, cb, cb), mat_index=2)


def build_barrel(bm, w, h, d, detail):
    r_mid = min(w, d) * 0.5
    r_end = r_mid * 0.80
    r_inner = r_end * 0.88
    chime = min(0.032, h * 0.04)
    profile = [(r_inner, chime), (r_inner, 0.0)]
    steps = 12
    for i in range(steps + 1):
        t = i / steps
        bulge = math.sin(t * math.pi)
        r = r_end + (r_mid - r_end) * (bulge ** 0.75)
        profile.append((r, t * h))
    profile.extend([(r_inner, h), (r_inner, h - chime)])
    add_lathe(bm, profile, segments=max(20, detail), mat_index=0, cap_bottom=False, cap_top=False)
    # Recessed dark-wood lid and floor boards (mat 1), cleanly offset from outer rim
    add_cylinder(bm, (0, 0, chime + 0.012), r_inner * 1.005, r_inner * 1.005, 0.024, segments=max(20, detail), mat_index=1)
    add_cylinder(bm, (0, 0, h - chime - 0.012), r_inner * 1.005, r_inner * 1.005, 0.024, segments=max(20, detail), mat_index=1)
    # 4 iron hoops (mat 2)
    for frac in (0.14, 0.34, 0.66, 0.86):
        bulge = math.sin(frac * math.pi)
        r_hoop = (r_end + (r_mid - r_end) * (bulge ** 0.75)) + 0.011
        add_cylinder(bm, (0, 0, frac * h), r_hoop, r_hoop, h * 0.052, segments=max(20, detail), mat_index=2)


def build_lamp(bm, w, h, d, detail):
    r = min(w, d) * 0.5
    segs = max(24, detail)
    # Smooth turned ceramic/wood base & brass stem (mat 1)
    base_profile = [
        (r * 0.62, 0.0),
        (r * 0.64, h * 0.025),
        (r * 0.61, h * 0.05),
        (r * 0.46, h * 0.085),
        (r * 0.49, h * 0.14),
        (r * 0.53, h * 0.22),
        (r * 0.50, h * 0.30),
        (r * 0.41, h * 0.38),
        (r * 0.28, h * 0.45),
        (r * 0.15, h * 0.50),
        (r * 0.10, h * 0.54),
        (r * 0.09, h * 0.66),
    ]
    add_lathe(bm, base_profile, segments=segs, mat_index=1)
    # Hollow conical lampshade with clean wall thickness & edge-loop support (mat 0)
    r_ob, z_b = r * 0.96, h * 0.50
    r_ot, z_t = r * 0.60, h * 0.94
    thick = max(0.008, r * 0.055)
    shade_profile = [
        (r_ob, z_b),
        (r_ob + (r_ot - r_ob) * 0.04, z_b + (z_t - z_b) * 0.04),
        (r_ob + (r_ot - r_ob) * 0.50, z_b + (z_t - z_b) * 0.50),
        (r_ob + (r_ot - r_ob) * 0.96, z_b + (z_t - z_b) * 0.96),
        (r_ot, z_t),
        (r_ot - thick, z_t),
        (r_ot - thick + (r_ob - r_ot) * 0.04, z_t - (z_t - z_b) * 0.04),
        (r_ot - thick + (r_ob - r_ot) * 0.96, z_b + (z_t - z_b) * 0.04),
        (r_ob - thick, z_b),
    ]
    add_lathe(bm, shade_profile, segments=segs, mat_index=0, closed_loop=True)
    # Inner warm glowing bulb + top spider/brass finial (mat 2 & 1)
    add_cylinder(bm, (0, 0, h * 0.69), r * 0.17, r * 0.13, h * 0.15, segments=16, mat_index=2)
    add_cylinder(bm, (0, 0, h * 0.945), r * 0.09, r * 0.08, h * 0.02, segments=16, mat_index=1)
    add_cylinder(bm, (0, 0, h * 0.975), r * 0.06, r * 0.015, h * 0.055, segments=14, mat_index=1)


def build_table(bm, w, h, d):
    top_t = max(0.035, h * 0.07)
    leg_w = min(w, d) * 0.085
    # Tabletop (mat 0)
    add_box(bm, (0, 0, h - top_t * 0.5), (w, d, top_t), mat_index=0)
    # Apron frame (mat 1)
    apron_h = top_t * 1.45
    apron_z = h - top_t - apron_h * 0.5
    add_box(bm, (0, d * 0.5 - leg_w, apron_z), (w - leg_w * 2, leg_w * 0.45, apron_h), mat_index=1)
    add_box(bm, (0, -d * 0.5 + leg_w, apron_z), (w - leg_w * 2, leg_w * 0.45, apron_h), mat_index=1)
    add_box(bm, (w * 0.5 - leg_w, 0, apron_z), (leg_w * 0.45, d - leg_w * 2, apron_h), mat_index=1)
    add_box(bm, (-w * 0.5 + leg_w, 0, apron_z), (leg_w * 0.45, d - leg_w * 2, apron_h), mat_index=1)
    # 4 legs + brass feet (mat 1 & 2)
    leg_h = h - top_t
    for sx in (-1, 1):
        for sy in (-1, 1):
            lx, ly = sx * (w * 0.5 - leg_w * 0.9), sy * (d * 0.5 - leg_w * 0.9)
            add_box(bm, (lx, ly, leg_h * 0.5), (leg_w, leg_w, leg_h), mat_index=1)
            add_box(bm, (lx, ly, 0.025), (leg_w * 1.08, leg_w * 1.08, 0.05), mat_index=2)


def build_chair(bm, w, h, d):
    seat_h = h * 0.48
    seat_t = 0.045
    leg_w = min(w, d) * 0.095
    # Seat cushion (mat 1) & frame (mat 0)
    add_box(bm, (0, 0, seat_h), (w, d, seat_t), mat_index=0)
    add_box(bm, (0, 0, seat_h + seat_t * 0.65), (w * 0.90, d * 0.88, seat_t * 0.7), mat_index=1)
    # 4 legs (front short, back tall posts)
    for sx in (-1, 1):
        lx = sx * (w * 0.5 - leg_w * 0.6)
        add_box(bm, (lx, -d * 0.5 + leg_w * 0.6, seat_h * 0.5), (leg_w, leg_w, seat_h), mat_index=0)
        add_box(bm, (lx, d * 0.5 - leg_w * 0.6, h * 0.5), (leg_w, leg_w, h), mat_index=0)
    # Backrest slats (mat 0 & 1)
    add_box(bm, (0, d * 0.5 - leg_w * 0.6, h - 0.07), (w - leg_w, leg_w * 0.65, 0.11), mat_index=0)
    add_box(bm, (0, d * 0.5 - leg_w * 0.6, (seat_h + h) * 0.5), (w - leg_w * 1.4, leg_w * 0.55, (h - seat_h) * 0.36), mat_index=1)


def build_door(bm, w, h, d):
    # Main door slab (mat 0)
    add_box(bm, (0, 0, h * 0.5), (w, d * 0.65, h), mat_index=0)
    # Outer door frame (mat 1)
    fw = w * 0.11
    add_box(bm, (-w * 0.5 + fw * 0.5, 0, h * 0.5), (fw, d, h), mat_index=1)
    add_box(bm, (w * 0.5 - fw * 0.5, 0, h * 0.5), (fw, d, h), mat_index=1)
    add_box(bm, (0, 0, h - fw * 0.5), (w, d, fw), mat_index=1)
    add_box(bm, (0, 0, fw * 0.5), (w, d, fw), mat_index=1)
    add_box(bm, (0, 0, h * 0.45), (w, d * 0.9, fw * 0.8), mat_index=1)
    # Brass doorknob & lock plate on both sides (mat 2)
    kx = w * 0.34
    kz = h * 0.46
    for sy in (-1, 1):
        add_box(bm, (kx, sy * (d * 0.42), kz), (0.045, 0.015, 0.14), mat_index=2)
        add_cylinder(bm, (kx, sy * (d * 0.55 + 0.03), kz), 0.028, 0.028, 0.04, segments=16, mat_index=2)


def build_sword(bm, w, h, d):
    grip_h = h * 0.20
    guard_z = grip_h + 0.025
    blade_h = h - guard_z
    # Pommel & grip (mat 2 & 1)
    add_cylinder(bm, (0, 0, 0.025), 0.028, 0.022, 0.05, segments=16, mat_index=2)
    add_cylinder(bm, (0, 0, grip_h * 0.5 + 0.02), 0.018, 0.016, grip_h, segments=16, mat_index=1)
    # Sculpted crossguard (mat 2)
    add_box(bm, (0, 0, guard_z), (w, d * 0.85, 0.036), mat_index=2)
    add_box(bm, (0, 0, guard_z + 0.008), (w * 0.32, d * 1.15, 0.055), mat_index=2)
    # Tapered diamond-section steel blade (mat 0)
    bw = min(w * 0.28, 0.062)
    bt = min(d * 0.45, 0.016)
    z0, z1, z2 = guard_z + 0.015, h - blade_h * 0.14, h
    r0 = [bm.verts.new((bw, 0, z0)), bm.verts.new((0, bt, z0)), bm.verts.new((-bw, 0, z0)), bm.verts.new((0, -bt, z0))]
    r1 = [bm.verts.new((bw * 0.72, 0, z1)), bm.verts.new((0, bt * 0.72, z1)), bm.verts.new((-bw * 0.72, 0, z1)), bm.verts.new((0, -bt * 0.72, z1))]
    tip = bm.verts.new((0, 0, z2))
    for i in range(4):
        ni = (i + 1) % 4
        f0 = bm.faces.new((r0[i], r0[ni], r1[ni], r1[i]))
        f0.material_index = 0
        f1 = bm.faces.new((r1[i], r1[ni], tip))
        f1.material_index = 0
    f_base = bm.faces.new(list(reversed(r0)))
    f_base.material_index = 0


def build_bottle(bm, w, h, d, detail):
    r = min(w, d) * 0.5
    segs = max(20, detail)
    profile = [
        (r * 0.92, 0.0),
        (r * 1.00, h * 0.06),
        (r * 1.00, h * 0.54),
        (r * 0.86, h * 0.66),
        (r * 0.36, h * 0.76),
        (r * 0.33, h * 0.92),
        (r * 0.40, h * 0.95),
        (r * 0.36, h * 0.98),
    ]
    add_lathe(bm, profile, segments=segs, mat_index=0)
    # Cork stopper (mat 1) & front label band (mat 2)
    add_cylinder(bm, (0, 0, h * 0.99), r * 0.28, r * 0.31, h * 0.09, segments=16, mat_index=1)
    add_cylinder(bm, (0, 0, h * 0.34), r * 1.015, r * 1.015, h * 0.24, segments=segs, mat_index=2)


def main():
    argv = sys.argv
    if "--" not in argv:
        raise RuntimeError("Expected `-- <recipe.json> <output.glb>` arguments.")
    user_args = argv[argv.index("--") + 1:]
    if len(user_args) < 2:
        raise RuntimeError("Usage: generate_prop.py -- <recipe.json> <output.glb>")
    recipe_path, out_glb = user_args[0], user_args[1]

    with open(recipe_path, "r", encoding="utf-8") as f:
        rec = json.load(f)

    name = rec.get("Name") or rec.get("name") or "Prop"
    ptype = (rec.get("Type") or rec.get("type") or "crate").strip().lower()
    style = (rec.get("Style") or rec.get("style") or "anime").strip().lower()
    w = max(0.05, float(rec.get("Width", rec.get("width", 0.8))))
    h = max(0.05, float(rec.get("Height", rec.get("height", 0.8))))
    d = max(0.05, float(rec.get("Depth", rec.get("depth", 0.8))))
    bevel_w = max(0.0, float(rec.get("Bevel", rec.get("bevel", 0.012))))
    detail = max(8, int(rec.get("Detail", rec.get("detail", 24))))
    c1 = rec.get("PrimaryColor", rec.get("primaryColor", "#8C5A38"))
    c2 = rec.get("SecondaryColor", rec.get("secondaryColor", "#5A3820"))
    c3 = rec.get("AccentColor", rec.get("accentColor", "#3B4252"))
    rough = float(rec.get("Roughness", rec.get("roughness", 0.58)))
    metal = float(rec.get("Metallic", rec.get("metallic", 0.15)))
    gen_lods = bool(rec.get("GenerateLods", rec.get("generateLods", False)))
    gen_col = bool(rec.get("GenerateCollision", rec.get("generateCollision", True)))

    clear_scene()

    mesh = bpy.data.meshes.new(name)
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)

    # 3 clean material slots: Primary, Secondary, Accent/Metal (or Emissive bulb for lamp)
    m_pri = make_material(f"{name}_Primary", c1, rough, metal if ptype == "sword" else 0.05, 0.0, style)
    m_sec = make_material(f"{name}_Secondary", c2, min(0.9, rough + 0.08), 0.10 if ptype != "lamp" else 0.55, 0.0, style)
    m_acc = make_material(
        f"{name}_Accent",
        c3,
        0.26 if ptype != "lamp" else 0.15,
        0.82 if ptype != "lamp" else 0.0,
        2.0 if ptype == "lamp" else 0.0,
        style,
    )
    obj.data.materials.append(m_pri)
    obj.data.materials.append(m_sec)
    obj.data.materials.append(m_acc)

    bm = bmesh.new()
    if ptype == "barrel":
        build_barrel(bm, w, h, d, detail)
    elif ptype == "lamp":
        build_lamp(bm, w, h, d, detail)
    elif ptype == "table":
        build_table(bm, w, h, d)
    elif ptype == "chair":
        build_chair(bm, w, h, d)
    elif ptype == "door":
        build_door(bm, w, h, d)
    elif ptype == "sword":
        build_sword(bm, w, h, d)
    elif ptype == "bottle":
        build_bottle(bm, w, h, d, detail)
    else:
        build_crate(bm, w, h, d)

    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(mesh)
    bm.free()

    # Apply subtle bevel modifier for clean catchlights on edges
    if bevel_w > 0.0005 and ptype not in ("bottle", "lamp"):
        bev = obj.modifiers.new(name="Bevel", type="BEVEL")
        bev.width = min(bevel_w, min(w, h, d) * 0.06)
        bev.segments = 2
        bev.limit_method = "ANGLE"
        bev.angle_limit = math.radians(32.0)
        bpy.ops.object.modifier_apply(modifier=bev.name)

    # Smart UV Project so every prop exports with clean game-ready UVs
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(angle_limit=math.radians(66.0), island_margin=0.02)
    bpy.ops.object.mode_set(mode="OBJECT")
    bpy.ops.object.shade_smooth()

    # Optional LOD1 / LOD2 decimated meshes
    if gen_lods:
        for lod_idx, ratio in ((1, 0.50), (2, 0.25)):
            lod_obj = obj.copy()
            lod_obj.data = obj.data.copy()
            lod_obj.name = f"{name}_LOD{lod_idx}"
            bpy.context.collection.objects.link(lod_obj)
            dec = lod_obj.modifiers.new(name="Decimate", type="DECIMATE")
            dec.ratio = ratio
            bpy.context.view_layer.objects.active = lod_obj
            bpy.ops.object.modifier_apply(modifier=dec.name)

    # Optional Unreal Engine convex collision hull (UCX_<Name>)
    if gen_col:
        bbox = [obj.matrix_world @ Vector(corner) for corner in obj.bound_box]
        bmin = Vector((min(p.x for p in bbox), min(p.y for p in bbox), min(p.z for p in bbox)))
        bmax = Vector((max(p.x for p in bbox), max(p.y for p in bbox), max(p.z for p in bbox)))
        center = (bmin + bmax) * 0.5
        size = bmax - bmin
        col_mesh = bpy.data.meshes.new(f"UCX_{name}")
        col_obj = bpy.data.objects.new(f"UCX_{name}", col_mesh)
        bpy.context.collection.objects.link(col_obj)
        cbm = bmesh.new()
        add_box(cbm, center, (max(0.02, size.x), max(0.02, size.y), max(0.02, size.z)), mat_index=0)
        cbm.to_mesh(col_mesh)
        cbm.free()

    os.makedirs(os.path.dirname(os.path.abspath(out_glb)), exist_ok=True)
    bpy.ops.export_scene.gltf(
        filepath=os.path.abspath(out_glb),
        export_format="GLB",
        export_yup=True,
        export_apply=True,
        export_materials="EXPORT",
    )
    print(f"Exported Blender prop {name} ({ptype}) -> {out_glb}")


if __name__ == "__main__":
    main()
