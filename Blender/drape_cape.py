# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 the aRigStudio authors. See COPYING.txt.
"""Run inside Blender with -- input.json output.json. Distances are in metres."""

import json
import math
import sys

import bpy
import numpy as np
from mathutils import Quaternion, Vector


WARMUP = 24  # frames at 24 fps


def read_wind(data):
    if not data:
        return None
    direction = data.get("direction")
    strength = data.get("strength", 0.0)
    gust = data.get("gust", 0.0)
    turbulence = data.get("turbulence", 0.0)
    if (not isinstance(direction, list) or len(direction) != 3
            or not all(isinstance(v, (int, float)) and math.isfinite(v) for v in direction)):
        raise ValueError("Wind direction needs three finite numbers.")
    if not all(isinstance(v, (int, float)) and math.isfinite(v) for v in (strength, gust, turbulence)):
        raise ValueError("Wind parameters must be finite numbers.")
    if strength <= 0:
        return None
    dx, dy, dz = direction
    mag = math.sqrt(dx * dx + dy * dy + dz * dz)
    if mag < 1e-6:
        return None
    # Studio (x, y, z) -> Blender (x, -z, y)
    return (dx / mag, -dz / mag, dy / mag), float(strength), max(0.0, float(gust)), max(0.0, float(turbulence))


def read_motion(data):
    width, length = data["width"], data["length"]
    cols, rows = data["cols"], data["rows"]
    if not all(type(n) is int and n >= 2 for n in (cols, rows)):
        raise ValueError("The cape needs at least two columns and two rows.")
    if not all(math.isfinite(d) and d > 0 for d in (width, length)):
        raise ValueError("Choose a positive width and length for the cape.")
    steps = data.get("steps", 1)
    if type(steps) is not int or not 1 <= steps <= 16:
        raise ValueError("Use 1 to 16 steps per frame.")
    # Without steps the frames are the whole path.
    path = data["path"] if steps > 1 else data["frames"]
    if len(path) != (len(data["frames"]) - 1) * steps + 1:
        raise ValueError("The path needs one back position per step.")
    poses = []
    for frame in path:
        if len(frame) != 7 or not all(map(math.isfinite, frame)):
            raise ValueError("Each back position needs three coordinates and four rotation numbers.")
        x, y, z, qx, qy, qz, qw = frame
        # Studio to Blender is a quarter turn about X, including the rotation axis.
        q = Quaternion((qw, qx, -qz, qy))
        if q.magnitude < 1e-8:
            raise ValueError("The back rotation cannot be all zeros.")
        q.normalize()
        if poses and q.dot(poses[-1][1]) < 0:
            q.negate()
        poses.append(((x, -z, y), q))
    if not poses:
        raise ValueError("The cape needs at least one back position.")
    body = read_body(data["body"], len(poses)) if data.get("body") else None
    wind = read_wind(data.get("wind"))
    return width, length, cols, rows, steps, poses, body, wind


def read_body(data, count):
    """Returns the faces, a function giving the body's points at one move, and how many moves lead in."""
    points = np.array(data["points"], float)
    joints, weights = np.array(data["joints"]), np.array(data["weights"], float)
    lead, faces = data["lead"], data["faces"]
    moves = np.array(data["moves"], float)
    if (points.ndim != 2 or points.shape[1] != 3 or moves.ndim != 2 or moves.shape[1] % 12
            or joints.shape != (len(points), 4) or weights.shape != joints.shape
            or type(lead) is not int or lead < 0 or len(moves) != lead + count):
        raise ValueError("The body needs four joints for each point and one move per step.")
    if not (np.isfinite(points).all() and np.isfinite(weights).all() and np.isfinite(moves).all()):
        raise ValueError("The body has a position that is not a number.")
    moves = moves.reshape(len(moves), -1, 4, 3)
    if joints.min() < 0 or joints.max() >= moves.shape[1] or any(not 0 <= i < len(points) for f in faces for i in f):
        raise ValueError("The body refers to a joint or point that is not there.")
    points = np.column_stack((points, np.ones(len(points))))

    def posed(index):
        x, y, z = np.einsum("pk,pi,pkij->jp", weights, points, moves[index][joints])
        return np.column_stack((x, -z, y))

    return faces, posed, lead


def mesh_object(parent, name, points, faces):
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(points, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    obj.parent = parent
    return obj


def torso(parent, width, length):
    # Closed horizontal ovals from shoulder to hip. The rear edge recedes at
    # the waist and rounds out below it. Leave clearance at the pinned seam.
    segments = 24
    points, faces = [], []
    rings = [(0, .40, -.012), (.16, .46, .009), (.45, .37, 0),
             (.69, .43, .029), (.83, .44, .035), (.97, .41, .006)]
    for row, (drop, radius, rear) in enumerate(rings):
        for col in range(segments):
            angle = math.tau * col / segments
            points.append((width * radius * math.cos(angle),
                           rear + .115 * (math.sin(angle) - 1), -drop * length))
            if row:
                i = row * segments + col
                j = row * segments + (col + 1) % segments
                faces.append((i, j, j - segments, i - segments))
    faces.append(tuple(range(segments)))
    faces.append(tuple(reversed(range(len(points) - segments, len(points)))))
    body = mesh_object(parent, "Torso", points, faces)
    body.modifiers.new("Back and hips", "COLLISION")
    body.collision.thickness_outer = .004


def make_cape(parent, width, length, cols, rows, end):
    points, faces = [], []
    for row in range(rows):
        d = length * row / (rows - 1)
        for col in range(cols):
            i = len(points)
            side = 2 * col / (cols - 1) - 1
            drop = d * (1 - .27 * side * side)
            spread = 1 + .20 * d / length
            fold = .012 * (d / length) * math.cos(3 * math.pi * side)
            points.append((.5 * width * side * spread, drop * .24 + fold, -drop * .97))
            if row and col:
                faces.append((i - cols - 1, i - cols, i, i - 1))
    cape = mesh_object(parent, "Cape", points, faces)
    pins = cape.vertex_groups.new(name="Shoulders")
    pins.add(list(range(cols)), 1.0, "REPLACE")
    cloth = cape.modifiers.new("Drape", "CLOTH")
    settings = cloth.settings
    settings.vertex_group_mass = pins.name
    settings.quality = 30
    settings.mass = .06
    settings.air_damping = 2
    settings.tension_stiffness = 35
    settings.compression_stiffness = 25
    settings.shear_stiffness = 12
    settings.bending_stiffness = .25
    cloth.collision_settings.use_collision = True
    cloth.collision_settings.distance_min = .004
    cloth.collision_settings.collision_quality = 16
    # An arm sweeping into the cape presses it against the back. Without a limit on each push,
    # points caught between them are shot out and drag the fabric to several times its length.
    cloth.collision_settings.impulse_clamp = .004
    cloth.point_cache.frame_start = 1
    cloth.point_cache.frame_end = end
    return cape


def simulate(width, length, cols, rows, steps, poses, body, wind=None):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    # Each step is a whole Blender frame, because Blender reads moving shapes once a frame.
    scene.render.fps = 24 * steps
    scene.gravity = (0, 0, -9.81)
    scene.frame_end = WARMUP + len(poses)
    anchor = bpy.data.objects.new("Upper back", None)
    scene.collection.objects.link(anchor)
    anchor.rotation_mode = "QUATERNION"
    # Constant extrapolation before the first key lets the fabric settle.
    for frame, (position, rotation) in enumerate(poses, WARMUP + 1):
        anchor.location = position
        anchor.rotation_quaternion = rotation
        anchor.keyframe_insert("location", frame=frame)
        anchor.keyframe_insert("rotation_quaternion", frame=frame)
    # The oval gives the fabric its resting shape. The body, when there is one, does the moving.
    torso(anchor, width, length)
    skin = None
    if body:
        faces, posed, lead = body
        skin = mesh_object(None, "Body", posed(0).tolist(), faces)
        skin.modifiers.new("Body", "COLLISION")
        skin.collision.thickness_outer = .004
    if wind:
        bdir, strength, gust, turbulence = wind
        bpy.ops.object.effector_add(type="WIND", location=(0, 0, 0))
        eff = bpy.context.active_object
        eff.name = "Wind"
        eff.rotation_mode = "QUATERNION"
        eff.rotation_quaternion = Vector(bdir).to_track_quat("Z", "Y")
        base_strength = strength * 120.0
        eff.field.strength = base_strength
        eff.field.noise = turbulence * 4.0
        eff.field.flow = 0.5
        if gust > 1e-4:
            for frame in range(WARMUP + 1, scene.frame_end + 1, max(1, steps)):
                t = (frame - WARMUP - 1) / (24.0 * steps)
                eff.field.strength = max(0.0, base_strength * (1.0 + gust * math.sin(math.tau * 0.65 * t)))
                eff.field.keyframe_insert("strength", frame=frame)
    cape = make_cape(anchor, width, length, cols, rows, scene.frame_end)
    # Cloth counts frames, not seconds, so it is slowed by the extra frames or it would fall that
    # much faster. The warmup has no fast motion to follow and needs no steps.
    settings = cape.modifiers["Drape"].settings
    for frame, speed in ((1, 1), (WARMUP, 1), (WARMUP + 1, 1 / steps)):
        settings.time_scale = speed
        settings.keyframe_insert("time_scale", frame=frame)
    seam = [[v.co.x, 0, 0] for v in cape.data.vertices[:cols]]
    samples = []
    # Cloth integrates in world space. Its evaluated vertices are already
    # relative to the moving object, which shares the back's transform.
    for frame in range(1, scene.frame_end + 1):
        if skin:
            # Moved before the frame changes, so the cloth sees where each point came from.
            # The lead-in runs at the start of the warmup, and the rest of it lets the fabric settle.
            index = min(frame - 1, lead) if frame <= WARMUP else lead + frame - WARMUP - 1
            skin.data.vertices.foreach_set("co", posed(index).ravel())
            skin.data.update()
        scene.frame_set(frame)
        if frame <= WARMUP or (frame - WARMUP - 1) % steps:
            continue
        evaluated = cape.evaluated_get(bpy.context.evaluated_depsgraph_get())
        points = seam.copy()
        for vertex in evaluated.data.vertices[cols:]:
            x, y, z = vertex.co
            points.append([x, z, -y])
        samples.append(points)
    return {"frames": samples}


def main():
    source, destination = sys.argv[sys.argv.index("--") + 1:]
    with open(source, encoding="utf-8-sig") as file:
        motion = read_motion(json.load(file))
    result = simulate(*motion)
    with open(destination, "w", encoding="utf-8") as file:
        json.dump(result, file, allow_nan=False, separators=(",", ":"))


try:
    main()
except (ValueError, KeyError, TypeError, OSError) as error:
    print("ARIG-ERROR: Could not drape the cape. " + str(error), flush=True)
    sys.exit(3)
