# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 the aRigStudio authors. See COPYING.txt.
"""Run inside Blender with -- input.json output.json. Distances are in metres."""

import json
import math
import sys

import bpy
from mathutils import Quaternion


WARMUP = 24


def read_motion(data):
    width, length = data["width"], data["length"]
    cols, rows = data["cols"], data["rows"]
    if not all(type(n) is int and n >= 2 for n in (cols, rows)):
        raise ValueError("The cape needs at least two columns and two rows.")
    if not all(math.isfinite(d) and d > 0 for d in (width, length)):
        raise ValueError("Choose a positive width and length for the cape.")
    poses = []
    for frame in data["frames"]:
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
    return width, length, cols, rows, poses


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
    settings.quality = 10
    settings.mass = .06
    settings.air_damping = 2
    settings.tension_stiffness = 35
    settings.compression_stiffness = 25
    settings.shear_stiffness = 12
    settings.bending_stiffness = .25
    cloth.collision_settings.use_collision = True
    cloth.collision_settings.distance_min = .004
    cloth.collision_settings.collision_quality = 4
    cloth.point_cache.frame_start = 1
    cloth.point_cache.frame_end = end
    return cape


def simulate(width, length, cols, rows, poses):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.render.fps = 24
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
    torso(anchor, width, length)
    cape = make_cape(anchor, width, length, cols, rows, scene.frame_end)
    seam = [[v.co.x, 0, 0] for v in cape.data.vertices[:cols]]
    samples = []
    # Cloth integrates in world space. Its evaluated vertices are already
    # relative to the moving object, which shares the back's transform.
    for frame in range(1, scene.frame_end + 1):
        scene.frame_set(frame)
        if frame <= WARMUP:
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
