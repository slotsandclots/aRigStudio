"""Build "Wren", an original rig-ready test character for aRigStudio.

Everything is made from simple shapes in code, so running this script again
gives the same model. No outside art is used.

Output (written next to this script unless a folder is given):
  wren.glb          glTF 2.0 binary: mesh, materials, 23-joint skeleton, skin weights
  wren.obj/.mtl     the same mesh at rest, for the editor's "Import OBJ"
  wren_preview.png  turnaround and a posed test render

Conventions match the built-in characters in Studio/Characters:
metres, Y up, the character faces +Z, +X is the character's left, T-pose,
joints carry translation only, JOINTS_0 = unsigned short, WEIGHTS_0 = float,
indices = unsigned int, one primitive per material.

Usage:  python build_wren.py [output_folder]
Needs:  numpy, scikit-image, fast-simplification, pillow (see requirements.txt)
"""
import json
import math
import os
import struct
import sys

import numpy as np
from PIL import Image, ImageDraw
from skimage.measure import marching_cubes
import fast_simplification

OUT = sys.argv[1] if len(sys.argv) > 1 else os.path.dirname(os.path.abspath(__file__))
NAME = "wren"

# --------------------------------------------------------------------------
# Skeleton (world positions in the T-pose). Names match the built-in models.
# --------------------------------------------------------------------------
J = {
    "root": (0, 0, 0),
    "hips": (0, 0.90, 0),
    "spine": (0, 0.98, -0.005),
    "chest": (0, 1.08, -0.005),
    "upperChest": (0, 1.18, -0.008),
    "neck": (0, 1.355, -0.014),
    "head": (0, 1.445, -0.012),
}
for s, side in ((1, "left"), (-1, "right")):
    J[side + "Shoulder"] = (0.025 * s, 1.315, -0.014)
    J[side + "UpperArm"] = (0.150 * s, 1.310, -0.016)
    J[side + "LowerArm"] = (0.410 * s, 1.310, -0.020)
    J[side + "Hand"] = (0.650 * s, 1.310, -0.016)
    J[side + "UpperLeg"] = (0.085 * s, 0.885, 0.0)
    J[side + "LowerLeg"] = (0.085 * s, 0.485, 0.006)
    J[side + "Foot"] = (0.085 * s, 0.080, -0.012)
    J[side + "Toes"] = (0.085 * s, 0.022, 0.105)
PARENT = {"root": "", "hips": "root", "spine": "hips", "chest": "spine", "upperChest": "chest",
          "neck": "upperChest", "head": "neck"}
for side in ("left", "right"):
    PARENT.update({side + "Shoulder": "upperChest", side + "UpperArm": side + "Shoulder",
                   side + "LowerArm": side + "UpperArm", side + "Hand": side + "LowerArm",
                   side + "UpperLeg": "hips", side + "LowerLeg": side + "UpperLeg",
                   side + "Foot": side + "LowerLeg", side + "Toes": side + "Foot"})
ORDER = ["root", "hips", "spine", "chest", "upperChest", "neck", "head",
         "leftShoulder", "leftUpperArm", "leftLowerArm", "leftHand",
         "leftUpperLeg", "leftLowerLeg", "leftFoot", "leftToes",
         "rightShoulder", "rightUpperArm", "rightLowerArm", "rightHand",
         "rightUpperLeg", "rightLowerLeg", "rightFoot", "rightToes"]
BONE = {n: i for i, n in enumerate(ORDER)}
JP = {k: np.array(v, dtype=np.float64) for k, v in J.items()}

# --------------------------------------------------------------------------
# Colours (sRGB). An original palette: auburn bob, green eyes, oatmeal
# sweater, olive trousers, white canvas sneakers with gum soles.
# --------------------------------------------------------------------------
COLORS = {
    "skin": "#f1c9aa", "hair": "#7d3a2c", "hair_under": "#4e2119",
    "top": "#e8dcc4", "bottom": "#55623f", "shoes": "#f3f1ea", "shoes_sole": "#c79a66",
    "face_eyewhite": "#fbf7f1", "face_iris": "#3f8a68", "face_iris_shade": "#24533f",
    "face_pupil": "#14201a", "face_highlight": "#ffffff", "face_lash": "#3b221d",
    "face_brow": "#5a2e24", "face_mouth": "#9c4f4a", "face_blush": "#f2b4a0",
}


def hex_rgb(h):
    return tuple(int(h[i:i + 2], 16) / 255 for i in (1, 3, 5))


def to_linear(c):
    return [x / 12.92 if x <= 0.04045 else ((x + 0.055) / 1.055) ** 2.4 for x in c]


# --------------------------------------------------------------------------
# Signed distance shapes (negative inside). p is an (N, 3) array.
# --------------------------------------------------------------------------
def ellipsoid(c, r):
    c, r = np.array(c, float), np.array(r, float)

    def f(p):
        q = (p - c) / r
        k0 = np.linalg.norm(q, axis=1)
        k1 = np.linalg.norm(q / r, axis=1)
        return k0 * (k0 - 1) / np.maximum(k1, 1e-9)
    return f


def round_cone(a, b, r1, r2):
    a, b = np.array(a, float), np.array(b, float)
    ba = b - a
    l2 = ba @ ba
    rr = r1 - r2
    a2 = l2 - rr * rr
    il2 = 1.0 / l2

    def f(p):
        pa = p - a
        y = pa @ ba
        z = y - l2
        w = pa * l2 - np.outer(y, ba)
        x2 = np.einsum("ij,ij->i", w, w)
        y2 = y * y * l2
        z2 = z * z * l2
        k = np.sign(rr) * rr * rr * x2
        d_end = np.sqrt(x2 + z2) * il2 - r2
        d_start = np.sqrt(x2 + y2) * il2 - r1
        d_side = (np.sqrt(x2 * a2 * il2) + y * rr) * il2 - r1
        return np.where(np.sign(z) * a2 * z2 > k, d_end, np.where(np.sign(y) * a2 * y2 < k, d_start, d_side))
    return f


def capsule(a, b, r):
    return round_cone(a, b, r, r)


def round_box(c, h, r):
    c, h = np.array(c, float), np.array(h, float)

    def f(p):
        q = np.abs(p - c) - h
        return np.linalg.norm(np.maximum(q, 0), axis=1) + np.minimum(q.max(axis=1), 0) - r
    return f


def torus_y(c, R, r):
    c = np.array(c, float)

    def f(p):
        q = p - c
        d = np.sqrt(q[:, 0] ** 2 + q[:, 2] ** 2) - R
        return np.sqrt(d * d + q[:, 1] ** 2) - r
    return f


def smin(a, b, k):
    if k <= 0:
        return np.minimum(a, b)
    h = np.clip(0.5 + 0.5 * (b - a) / k, 0, 1)
    return b * (1 - h) + a * h - k * h * (1 - h)


class Part:
    def __init__(self, bone, fn, k=0.02):
        self.bone, self.fn, self.k = bone, fn, k


def union(parts, p, k=None):
    d = None
    for part in parts:
        v = part.fn(p)
        d = v if d is None else smin(d, v, part.k if k is None else k)
    return d


# --------------------------------------------------------------------------
# Body (skin). Each piece belongs to one bone; that drives the skin weights.
# --------------------------------------------------------------------------
HEAD = [
    Part("head", ellipsoid((0, 1.560, -0.012), (0.082, 0.097, 0.096))),        # cranium
    Part("head", ellipsoid((0, 1.505, 0.018), (0.064, 0.074, 0.074)), 0.03),  # face and jaw
    Part("head", ellipsoid((0, 1.452, 0.040), (0.026, 0.026, 0.028)), 0.03),  # chin
    Part("head", ellipsoid((0, 1.497, 0.086), (0.0055, 0.011, 0.007)), 0.008),  # nose
]
for s in (1, -1):
    HEAD.append(Part("head", ellipsoid((0.082 * s, 1.522, -0.012), (0.011, 0.022, 0.015)), 0.008))  # ears

BODY = list(HEAD) + [
    Part("neck", capsule((0, 1.30, -0.014), (0, 1.47, -0.018), 0.040), 0.02),
    Part("hips", ellipsoid((0, 0.925, -0.006), (0.150, 0.110, 0.102)), 0.04),
    Part("spine", ellipsoid((0, 1.040, -0.006), (0.118, 0.090, 0.084)), 0.05),
    Part("chest", ellipsoid((0, 1.160, -0.004), (0.132, 0.105, 0.092)), 0.05),
    Part("upperChest", ellipsoid((0, 1.255, -0.012), (0.142, 0.075, 0.088)), 0.05),
]
for s, side in ((1, "left"), (-1, "right")):
    S = side
    BODY += [
        Part("upperChest", ellipsoid((0.050 * s, 1.190, 0.050), (0.052, 0.046, 0.040)), 0.03),  # chest
        Part("hips", ellipsoid((0.062 * s, 0.880, -0.058), (0.072, 0.078, 0.058)), 0.04),     # seat
        Part(S + "Shoulder", capsule((0.0, 1.300, -0.016), (0.150 * s, 1.302, -0.016), 0.048), 0.04),
        Part(S + "UpperArm", ellipsoid((0.175 * s, 1.300, -0.016), (0.060, 0.050, 0.048)), 0.03),  # deltoid
        Part(S + "UpperArm", round_cone((0.15 * s, 1.306, -0.016), (0.41 * s, 1.310, -0.020), 0.043, 0.034), 0.02),
        Part(S + "LowerArm", round_cone((0.41 * s, 1.310, -0.020), (0.643 * s, 1.310, -0.016), 0.033, 0.023), 0.015),
        Part(S + "LowerArm", ellipsoid((0.475 * s, 1.311, -0.020), (0.070, 0.034, 0.035)), 0.02),
        Part(S + "Hand", round_box((0.700 * s, 1.307, -0.016), (0.040, 0.003, 0.030), 0.012), 0.015),  # palm
        Part(S + "Hand", round_box((0.782 * s, 1.305, -0.016), (0.036, 0.002, 0.027), 0.0105), 0.012),  # fingers
        Part(S + "Hand", round_cone((0.690 * s, 1.302, 0.020), (0.742 * s, 1.298, 0.050), 0.0115, 0.0085), 0.01),  # thumb
        Part(S + "UpperLeg", round_cone((0.085 * s, 0.900, 0.0), (0.085 * s, 0.485, 0.006), 0.083, 0.050), 0.03),
        Part(S + "LowerLeg", round_cone((0.085 * s, 0.485, 0.006), (0.085 * s, 0.090, -0.010), 0.048, 0.030), 0.02),
        Part(S + "LowerLeg", ellipsoid((0.085 * s, 0.355, -0.016), (0.050, 0.100, 0.050)), 0.03),  # calf
        Part(S + "Foot", ellipsoid((0.085 * s, 0.045, 0.020), (0.040, 0.035, 0.085)), 0.02),
        Part(S + "Toes", ellipsoid((0.085 * s, 0.030, 0.110), (0.040, 0.025, 0.040)), 0.02),
    ]

TOP_SRC = [p for p in BODY if p.bone in ("hips", "spine", "chest", "upperChest") or
           "Shoulder" in p.bone or "Arm" in p.bone]
BOTTOM_SRC = [p for p in BODY if p.bone == "hips" or "UpperLeg" in p.bone or "LowerLeg" in p.bone]


def sd_skin(p):
    return union(BODY, p)


def sd_top(p):
    d = union(TOP_SRC, p, k=0.05) - 0.013
    x, y = np.abs(p[:, 0]), p[:, 1]
    d = smin(d, sd_bottom(p) - 0.006, 0.015)                                # drape over the trousers
    d -= 0.0035 * np.clip((0.900 - y) / 0.004, 0, 1)                        # ribbed hem
    d -= 0.0030 * np.clip((x - 0.605) / 0.004, 0, 1)                        # ribbed cuffs
    d = np.maximum(d, 0.875 - y)                                            # hem
    d = np.maximum(d, x - 0.628)                                            # cuffs
    collar = torus_y((0, 1.338, -0.012), 0.047, 0.0085)(p)
    return smin(d, collar, 0.012)


def sd_bottom(p):
    d = union(BOTTOM_SRC, p, k=0.03) - 0.012
    for s in (1, -1):
        leg = round_cone((0.085 * s, 0.52, 0.002), (0.087 * s, 0.07, -0.010), 0.064, 0.060)(p)
        d = smin(d, leg, 0.03)
    y = p[:, 1]
    d -= 0.003 * np.clip((0.100 - y) / 0.004, 0, 1)                          # turned-up hem
    d = np.maximum(d, y - 0.985)
    d = np.maximum(d, 0.068 - y)
    return d


def sd_shoes(p):
    d = None
    for s in (1, -1):
        body = round_box((0.087 * s, 0.045, 0.040), (0.030, 0.022, 0.092), 0.022)(p)
        toe = ellipsoid((0.087 * s, 0.040, 0.120), (0.050, 0.040, 0.058))(p)
        collar = round_cone((0.086 * s, 0.050, -0.020), (0.086 * s, 0.105, -0.016), 0.050, 0.040)(p)
        sole = round_box((0.087 * s, 0.010, 0.042), (0.040, 0.004, 0.110), 0.008)(p)
        shoe = smin(smin(body, toe, 0.03), collar, 0.025)
        shoe = np.maximum(shoe, -p[:, 1])            # flat on the ground
        shoe = smin(shoe, np.maximum(sole, -p[:, 1]), 0.004)
        d = shoe if d is None else np.minimum(d, shoe)
    return d


LAYERS = [("skin", sd_skin), ("top", sd_top), ("bottom", sd_bottom), ("shoes", sd_shoes)]


def sd_figure(p):
    return np.min(np.stack([f(p) for _, f in LAYERS]), axis=0)


# --------------------------------------------------------------------------
# Hair: a hollow bob with pointed clump ends, plus swept bangs and side locks.
# --------------------------------------------------------------------------
def sd_head(p):
    return union(HEAD, p)


def surface_z(x, y, sdf=sd_head, z_far=0.16, z_near=-0.02):
    """Front surface depth of a shape along +Z at (x, y), found by bisection."""
    x, y = np.atleast_1d(np.asarray(x, float)), np.atleast_1d(np.asarray(y, float))
    lo = np.full(x.shape, z_near)   # inside (hopefully)
    hi = np.full(x.shape, z_far)    # outside
    inside = sdf(np.stack([x, y, lo], 1)) < 0
    for _ in range(40):
        mid = (lo + hi) / 2
        neg = sdf(np.stack([x, y, mid], 1)) < 0
        lo = np.where(neg, mid, lo)
        hi = np.where(neg, hi, mid)
    return np.where(inside, (lo + hi) / 2, np.nan)


def bezier(a, c, b, n):
    t = np.linspace(0, 1, n)[:, None]
    return (1 - t) ** 2 * a + 2 * (1 - t) * t * c + t * t * b


def clump_strands():
    """Sphere-swept strands for the bangs and side locks: (centres, radii)."""
    bangs = [  # start (x, y), control, end, start radius
        ((0.024, 1.648), (-0.010, 1.640), (-0.058, 1.578), 0.017),
        ((0.018, 1.650), (0.000, 1.625), (-0.026, 1.566), 0.016),
        ((0.030, 1.650), (0.022, 1.620), (0.006, 1.560), 0.016),
        ((0.036, 1.648), (0.040, 1.615), (0.040, 1.568), 0.015),
        ((0.046, 1.642), (0.058, 1.618), (0.066, 1.582), 0.013),
        ((0.010, 1.650), (-0.040, 1.645), (-0.080, 1.598), 0.015),
    ]
    centres, radii = [], []
    for a, c, b, r0 in bangs:
        a, r0 = (a[0], a[1] - 0.010), r0 - 0.003           # start inside the hair cap
        pts = bezier(np.array(a), np.array(c), np.array(b), 16)
        z = surface_z(pts[:, 0], pts[:, 1])
        z = np.where(np.isnan(z), 0.06, z)
        rad = r0 * (1 - np.linspace(0, 1, 16)) ** 0.8 + 0.0015
        centres.append(np.c_[pts, z + 0.006 + rad * 0.55])
        radii.append(rad)
    for s in (1, -1):  # side locks in front of the ears, framing the face
        pts = bezier(np.array([0.082 * s, 1.585, 0.022]), np.array([0.084 * s, 1.520, 0.040]),
                     np.array([0.074 * s, 1.448, 0.042]), 18)
        rad = 0.014 * (1 - np.linspace(0, 1, 18)) ** 0.7 + 0.0015
        centres.append(pts)
        radii.append(rad)
    return np.concatenate(centres), np.concatenate(radii)


STRANDS = clump_strands()


def sd_hair_parts(p):
    x, y, z = p[:, 0], p[:, 1], p[:, 2]
    theta = np.arctan2(x, -(z + 0.02))            # 0 at the back of the head
    n = 16
    outer = ellipsoid((0, 1.548, -0.022), (0.111, 0.124, 0.121))(p)
    cap = ellipsoid((0, 1.562, -0.012), (0.095, 0.110, 0.109))(p)
    outer = smin(outer, cap, 0.02)
    low = np.clip((1.60 - y) / 0.06, 0, 1)
    outer += 0.0045 * (0.5 - 0.5 * np.cos(n * theta)) * low      # grooves between clumps
    ends = 1.452 + 0.024 * np.abs(np.sin(n * theta / 2)) + 0.012 * np.clip(np.abs(theta) - 2.0, 0, 1)
    outer = np.maximum(outer, ends - y)                           # pointed clump tips
    face_cut = ellipsoid((0, 1.505, 0.125), (0.084, 0.118, 0.145))(p)
    outer = np.maximum(outer, -face_cut)                          # open the face
    inner = ellipsoid((0, 1.505, -0.016), (0.090, 0.125, 0.098))(p) - 0.002
    inner = np.minimum(inner, sd_head(p) - 0.0025)
    shell = np.maximum(outer, -inner)
    c, r = STRANDS
    strands = None
    for i in range(len(r)):
        q = (p - c[i]) / np.array([1, 1, 0.6])
        d = (np.linalg.norm(q, axis=1) - r[i]) * 0.6
        strands = d if strands is None else smin(strands, d, 0.004)
    hair = smin(shell, strands, 0.006)
    return hair, shell, outer, inner, strands


def sd_hair(p):
    return sd_hair_parts(p)[0]


# --------------------------------------------------------------------------
# Meshing helpers
# --------------------------------------------------------------------------
def mesh_sdf(sdf, lo, hi, step, chunk=1_500_000):
    lo, hi = np.array(lo, float), np.array(hi, float)
    dims = np.ceil((hi - lo) / step).astype(int) + 1
    axes = [lo[i] + step * np.arange(dims[i]) for i in range(3)]
    vol = np.empty(dims, np.float32)
    gx, gy = np.meshgrid(axes[0], axes[1], indexing="ij")
    plane = np.c_[gx.ravel(), gy.ravel()]
    per = max(1, chunk // len(plane))
    for k0 in range(0, dims[2], per):
        ks = axes[2][k0:k0 + per]
        pts = np.concatenate([np.c_[plane, np.full(len(plane), z)] for z in ks])
        vol[:, :, k0:k0 + len(ks)] = sdf(pts).reshape(len(ks), dims[0], dims[1]).transpose(1, 2, 0)
    verts, faces, _, _ = marching_cubes(vol, 0.0, spacing=(step, step, step))
    verts += lo
    # make sure faces wind outward (positive signed volume)
    vol_sign = np.einsum("ij,ij->i", verts[faces[:, 0]], np.cross(verts[faces[:, 1]], verts[faces[:, 2]])).sum()
    if vol_sign < 0:
        faces = faces[:, ::-1]
    return verts, faces.astype(np.int64)


def decimate(v, f, target_tris):
    reduction = 1 - target_tris / len(f)
    if reduction <= 0:
        return v, f
    v2, f2 = fast_simplification.simplify(v.astype(np.float32), f.astype(np.int32), reduction)
    v2, f2 = v2.astype(np.float64), f2.astype(np.int64)
    area = np.linalg.norm(np.cross(v2[f2[:, 1]] - v2[f2[:, 0]], v2[f2[:, 2]] - v2[f2[:, 0]]), axis=1)
    return compact(v2, f2[area > 1e-10])                 # drop collapsed triangles


def vertex_normals(v, f):
    fn = np.cross(v[f[:, 1]] - v[f[:, 0]], v[f[:, 2]] - v[f[:, 0]])
    n = np.zeros_like(v)
    for i in range(3):
        np.add.at(n, f[:, i], fn)
    length = np.linalg.norm(n, axis=1, keepdims=True)
    n = np.where(length > 1e-12, n / np.maximum(length, 1e-12), [0.0, 0.0, 1.0])
    return n


def keep_largest(v, f):
    """Drop tiny floating pieces that marching cubes can leave behind."""
    parent = np.arange(len(v))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a
    for a, b in np.r_[f[:, [0, 1]], f[:, [1, 2]]]:
        ra, rb = find(a), find(b)
        if ra != rb:
            parent[ra] = rb
    roots = np.array([find(i) for i in range(len(v))])
    counts = np.bincount(roots[f[:, 0]], minlength=len(v))
    keep = counts[roots[f[:, 0]]] >= 200
    return compact(v, f[keep])


def compact(v, f):
    used = np.unique(f)
    remap = -np.ones(len(v), np.int64)
    remap[used] = np.arange(len(used))
    return v[used], remap[f]


# --------------------------------------------------------------------------
# Face details: thin layered shapes that follow the face surface.
# --------------------------------------------------------------------------
def decal_fill(outline, offset, rings=5):
    """Fill a closed 2D outline (x, y) with rings, project it onto the face."""
    outline = np.asarray(outline, float)
    c = outline.mean(0)
    n = len(outline)
    pts = [c]
    for r in np.linspace(0, 1, rings + 1)[1:]:
        pts.extend(c + r * (outline - c))
    pts = np.array(pts)
    faces = [[0, 1 + (i + 1) % n, 1 + i] for i in range(n)]
    for k in range(rings - 1):
        a, b = 1 + k * n, 1 + (k + 1) * n
        for i in range(n):
            j = (i + 1) % n
            faces += [[a + i, a + j, b + j], [a + i, b + j, b + i]]
    return project(pts, offset), np.array(faces)


def decal_band(curve, width, offset):
    """A strip of varying width along a 2D curve (used for lashes, brows, mouth)."""
    curve = np.asarray(curve, float)
    t = np.gradient(curve, axis=0)
    t /= np.linalg.norm(t, axis=1, keepdims=True)
    nrm = np.c_[-t[:, 1], t[:, 0]]
    w = np.asarray(width, float)[:, None] / 2
    pts = np.r_[curve + nrm * w, curve - nrm * w]
    n = len(curve)
    faces = []
    for i in range(n - 1):
        faces += [[i, n + i, n + i + 1], [i, n + i + 1, i + 1]]
    return project(pts, offset), np.array(faces)


def project(pts2, offset):
    z = surface_z(pts2[:, 0], pts2[:, 1])
    if np.isnan(z).any():
        raise RuntimeError("face detail falls off the face")
    return np.c_[pts2, z + offset]


def fix_winding_front(v, f):
    fn = np.cross(v[f[:, 1]] - v[f[:, 0]], v[f[:, 2]] - v[f[:, 0]])
    flip = fn[:, 2] < 0
    f = f.copy()
    f[flip] = f[flip][:, ::-1]
    return f


def face_details():
    parts = {k: [] for k in ("face_eyewhite", "face_iris", "face_iris_shade", "face_pupil",
                             "face_highlight", "face_lash", "face_brow", "face_mouth", "face_blush")}

    def add(name, vf):
        v, f = vf
        parts[name].append((v, fix_winding_front(v, f)))

    t = np.linspace(0, 2 * np.pi, 40, endpoint=False)
    for s in (1, -1):
        ex, ey, w = 0.0335 * s, 1.535, 0.0175
        up = np.sin(t) > 0
        lift = 0.0035 * (np.cos(t) * s)          # outer corner sits a little higher
        eye = np.c_[ex + w * np.cos(t), ey + np.where(up, 0.0175, 0.0105) * np.sin(t) + lift * (1 - np.abs(np.sin(t)))]
        add("face_eyewhite", decal_fill(eye, 0.0006))
        iris_c = np.array([ex - 0.0012 * s, ey - 0.0005])
        add("face_iris_shade", decal_fill(iris_c + np.c_[0.0122 * np.cos(t), 0.0158 * np.sin(t)], 0.0011))
        add("face_iris", decal_fill(iris_c + np.c_[0.0102 * np.cos(t), 0.0128 * np.sin(t)] - [0, 0.0018], 0.0015))
        add("face_pupil", decal_fill(iris_c + np.c_[0.0052 * np.cos(t), 0.0074 * np.sin(t)], 0.0019))
        add("face_highlight", decal_fill(iris_c + [-0.0045, 0.0062] + np.c_[0.0032 * np.cos(t), 0.0034 * np.sin(t)], 0.0023))
        add("face_highlight", decal_fill(iris_c + [0.0040, -0.0068] + np.c_[0.0014 * np.cos(t), 0.0014 * np.sin(t)], 0.0023))
        # upper lash line: follows the top lid, thicker towards the outer corner, small flick
        u = np.linspace(np.pi * 0.98, np.pi * 0.02, 24) if s > 0 else np.linspace(np.pi * 0.02, np.pi * 0.98, 24)
        lid = np.c_[ex + w * 1.02 * np.cos(u), ey + 0.0182 * np.sin(u) + 0.0035 * np.cos(u) * s * (1 - np.sin(u))]
        outer_end = lid[-1] if s > 0 else lid[0]
        flick = outer_end + np.array([0.0045 * s, 0.0032])
        lid = np.r_[lid, [flick]] if s > 0 else np.r_[[flick], lid]
        prog = np.linspace(0, 1, len(lid)) if s > 0 else np.linspace(1, 0, len(lid))
        add("face_lash", decal_band(lid, 0.0016 + 0.0030 * np.sin(np.pi * np.clip(prog * 0.9, 0, 1)) + 0.0010 * prog, 0.0026))
        # short lower lash at the outer corner
        lo = np.linspace(-0.10 * np.pi, -0.45 * np.pi, 10) if s > 0 else np.linspace(-0.55 * np.pi, -0.90 * np.pi, 10)
        lower = np.c_[ex + w * 1.0 * np.cos(lo), ey - 0.0112 * np.abs(np.sin(lo)) * 1.05]
        add("face_lash", decal_band(lower, np.full(10, 0.0009), 0.0026))
        # brow
        bx = np.linspace(0.016, 0.052, 16) * s
        by = 1.5745 + 0.0045 * np.sin(np.linspace(0.15, 1.0, 16) * np.pi) - 0.002 * np.linspace(0, 1, 16)
        add("face_brow", decal_band(np.c_[bx, by][::s], 0.0026 * (1 - 0.6 * np.linspace(0, 1, 16)[::s]), 0.0009))
        # soft blush
        add("face_blush", decal_fill(np.c_[0.047 * s + 0.011 * np.cos(t), 1.508 + 0.0055 * np.sin(t)], 0.0004))
    # mouth: a small closed smile
    mx = np.linspace(-0.0115, 0.0115, 14)
    add("face_mouth", decal_band(np.c_[mx, 1.4665 + 0.0026 * (mx / 0.0115) ** 2], 0.0015 * (1 - 0.5 * np.abs(mx / 0.0115)), 0.0008))
    out = {}
    for name, items in parts.items():
        vs, fs, base = [], [], 0
        for v, f in items:
            vs.append(v)
            fs.append(f + base)
            base += len(v)
        out[name] = (np.concatenate(vs), np.concatenate(fs))
    return out


# --------------------------------------------------------------------------
# Skin weights
# --------------------------------------------------------------------------
def bone_weights(v, sigma=0.010):
    bones = sorted({p.bone for p in BODY})
    dist = np.full((len(v), len(bones)), np.inf)
    for p in BODY:
        j = bones.index(p.bone)
        dist[:, j] = np.minimum(dist[:, j], p.fn(v))
    x = v[:, 0]
    for j, b in enumerate(bones):            # keep the two sides apart (inner thighs, etc.)
        if b.startswith("left"):
            dist[x < -0.004, j] = np.inf
        if b.startswith("right"):
            dist[x > 0.004, j] = np.inf
    rel = dist - dist.min(1, keepdims=True)
    w = np.exp(-rel / sigma)
    w[w < 0.02] = 0
    idx = np.argsort(-w, axis=1)[:, :4]
    top = np.take_along_axis(w, idx, 1)
    top /= top.sum(1, keepdims=True)
    joints = np.array([[BONE[bones[i]] for i in row] for row in idx], np.uint16)
    top[top < 1e-6] = 0
    top /= top.sum(1, keepdims=True)
    joints[top == 0] = 0                     # unused slots point at joint 0 with weight 0
    return joints, top.astype(np.float32)


def rigid_weights(n, bone):
    j = np.zeros((n, 4), np.uint16)
    j[:, 0] = BONE[bone]
    w = np.zeros((n, 4), np.float32)
    w[:, 0] = 1
    return j, w


# --------------------------------------------------------------------------
# Build
# --------------------------------------------------------------------------
LAYER_BOX = {  # (low corner, high corner, triangle budget)
    "skin": ((-0.84, -0.004, -0.17), (0.84, 1.70, 0.20), 15000),
    "top": ((-0.66, 0.84, -0.15), (0.66, 1.42, 0.17), 14000),
    "bottom": ((-0.19, 0.04, -0.17), (0.19, 1.01, 0.14), 9000),
    "shoes": ((-0.17, -0.004, -0.11), (0.17, 0.15, 0.22), 3500),
}


def drop_islands(v, f, min_tris=40):
    """Remove tiny loose pieces left after hidden faces are cut away."""
    parent = np.arange(len(v))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a
    for a, b in np.r_[f[:, [0, 1]], f[:, [1, 2]]]:
        ra, rb = find(a), find(b)
        if ra != rb:
            parent[ra] = rb
    roots = np.array([find(i) for i in range(len(v))])
    counts = np.bincount(roots[f[:, 0]], minlength=len(v))
    return f[counts[roots[f[:, 0]]] >= min_tris]


def build():
    # Each clothing layer is its own closed shape; afterwards the parts of a
    # layer that are hidden inside another layer (the body under the sweater,
    # the trousers' waist under the hem, ...) are cut away. Clothing edges
    # stay clean and nothing is wasted on hidden surfaces.
    step = float(os.environ.get("WREN_STEP", "0.0035"))
    meshes = {}
    for name, fn in LAYERS:
        lo, hi, budget = LAYER_BOX[name]
        print("meshing", name, "...")
        v, f = mesh_sdf(fn, lo, hi, step)
        cen = v[f].mean(1)
        others = np.min(np.stack([g(cen) for m, g in LAYERS if m != name]), 0)
        v, f = compact(v, f[others > -0.006])       # cut deep hidden parts, keep a hidden margin
        v, f = decimate(v, f, budget)
        meshes[name] = (v, f, vertex_normals(v, f))
    prims = {}
    for name, fn in LAYERS:
        v, f, n = meshes[name]
        cen = v[f].mean(1)
        others = np.min(np.stack([g(cen) for m, g in LAYERS if m != name]), 0)
        f = f[others > -0.0012]
        f = drop_islands(v, f)
        groups = {name: f}
        if name == "shoes":
            sole = v[f].mean(1)[:, 1] < 0.019
            groups = {"shoes": f[~sole], "shoes_sole": f[sole]}
        for gname, gf in groups.items():
            used = np.unique(gf)
            sv, sf = compact(v, gf)
            j, w = bone_weights(sv)
            prims[gname] = dict(v=sv, f=sf, n=n[used], j=j, w=w)
        print(" ", name, len(f), "visible triangles")

    print("meshing hair ...")
    hv, hf = mesh_sdf(sd_hair, (-0.135, 1.40, -0.16), (0.135, 1.70, 0.13), float(os.environ.get('WREN_HAIR_STEP', '0.0022')))
    hv, hf = decimate(hv, hf, 16000)
    hv, hf = keep_largest(hv, hf)
    hn = vertex_normals(hv, hf)
    hcen = hv[hf].mean(1)
    _, shell, outer, inner, strands = sd_hair_parts(hcen)
    under = (-inner >= outer) & (strands > 0.001)
    for name, sel in (("hair", hf[~under]), ("hair_under", hf[under])):
        sv, sf = compact(hv, sel)
        used = np.unique(sel)
        j, w = rigid_weights(len(sv), "head")
        prims[name] = dict(v=sv, f=sf, n=hn[used], j=j, w=w)

    print("face details ...")
    for name, (dv, df) in face_details().items():
        j, w = rigid_weights(len(dv), "head")
        prims[name] = dict(v=dv, f=df, n=vertex_normals(dv, df), j=j, w=w)
    return prims


# --------------------------------------------------------------------------
# glTF binary writer
# --------------------------------------------------------------------------
def write_glb(prims, path):
    order = ["skin", "face_eyewhite", "face_iris_shade", "face_iris", "face_pupil", "face_highlight",
             "face_lash", "face_brow", "face_mouth", "face_blush", "hair", "hair_under",
             "top", "bottom", "shoes", "shoes_sole"]
    blob = bytearray()
    views, accessors = [], []

    def add(arr, ctype, typ, target=None, minmax=False):
        data = np.ascontiguousarray(arr).tobytes()
        while len(blob) % 4:
            blob.append(0)
        view = {"buffer": 0, "byteOffset": len(blob), "byteLength": len(data)}
        if target:
            view["target"] = target
        blob.extend(data)
        views.append(view)
        acc = {"bufferView": len(views) - 1, "componentType": ctype, "count": int(len(arr)), "type": typ}
        if minmax:
            acc["min"] = [float(x) for x in arr.min(0)]
            acc["max"] = [float(x) for x in arr.max(0)]
        accessors.append(acc)
        return len(accessors) - 1

    materials, primitives = [], []
    for name in order:
        p = prims[name]
        col = hex_rgb(COLORS[name])
        kind = "face" if name.startswith("face") else name.split("_")[0]
        materials.append({"name": name, "pbrMetallicRoughness": {
            "baseColorFactor": to_linear(col) + [1.0], "metallicFactor": 0.0, "roughnessFactor": 0.9},
            "doubleSided": name.startswith("face") or name.startswith("hair"),
            "extras": {"kind": kind, "color": COLORS[name]}})
        attrs = {
            "POSITION": add(p["v"].astype(np.float32), 5126, "VEC3", 34962, True),
            "NORMAL": add(p["n"].astype(np.float32), 5126, "VEC3", 34962),
            "JOINTS_0": add(p["j"].astype(np.uint16), 5123, "VEC4", 34962),
            "WEIGHTS_0": add(p["w"].astype(np.float32), 5126, "VEC4", 34962),
        }
        idx = add(p["f"].astype(np.uint32).ravel(), 5125, "SCALAR", 34963)
        primitives.append({"attributes": attrs, "indices": idx, "material": len(materials) - 1})

    inv = []
    for name in ORDER:
        m = np.eye(4)
        m[:3, 3] = -JP[name]
        inv.append(m.T.ravel())            # column-major
    ibm = add(np.array(inv, np.float32), 5126, "MAT4")

    nodes = []
    for name in ORDER:
        par = PARENT[name]
        off = JP[name] - (JP[par] if par else 0)
        node = {"name": name, "translation": [round(float(x), 6) for x in off]}
        kids = [BONE[c] for c in ORDER if PARENT[c] == name]
        if kids:
            node["children"] = kids
        nodes.append(node)
    nodes.append({"name": NAME, "mesh": 0, "skin": 0})
    gltf = {
        "asset": {"version": "2.0", "generator": "aRigStudio build_wren.py"},
        "scene": 0,
        "scenes": [{"name": NAME, "nodes": [0, len(nodes) - 1]}],
        "nodes": nodes,
        "meshes": [{"name": NAME, "primitives": primitives}],
        "skins": [{"joints": list(range(len(ORDER))), "inverseBindMatrices": ibm, "skeleton": 0}],
        "materials": materials,
        "accessors": accessors,
        "bufferViews": views,
        "buffers": [{"byteLength": len(blob)}],
    }
    js = json.dumps(gltf, separators=(",", ":")).encode()
    js += b" " * (-len(js) % 4)
    while len(blob) % 4:
        blob.append(0)
    total = 12 + 8 + len(js) + 8 + len(blob)
    with open(path, "wb") as fh:
        fh.write(struct.pack("<III", 0x46546C67, 2, total))
        fh.write(struct.pack("<II", len(js), 0x4E4F534A) + js)
        fh.write(struct.pack("<II", len(blob), 0x004E4942) + bytes(blob))


def write_obj(prims, path):
    mtl = os.path.splitext(path)[0] + ".mtl"
    with open(mtl, "w") as fh:
        for name, col in COLORS.items():
            if name in prims:
                fh.write("newmtl %s\nKd %.4f %.4f %.4f\n\n" % ((name,) + hex_rgb(col)))
    with open(path, "w") as fh:
        fh.write("# Wren, original aRigStudio test character (rest T-pose, metres, Y up, faces +Z)\n")
        fh.write("mtllib %s\n" % os.path.basename(mtl))
        base = 1
        for name, p in prims.items():
            fh.write("o %s\nusemtl %s\n" % (name, name))
            fh.write("".join("v %.5f %.5f %.5f\n" % tuple(x) for x in p["v"]))
            fh.write("".join("f %d %d %d\n" % tuple(t + base) for t in p["f"]))
            base += len(p["v"])


# --------------------------------------------------------------------------
# Posing (same maths as the editor: translation-only joints, rotation at joint)
# --------------------------------------------------------------------------
def rot(axis, deg):
    a = math.radians(deg)
    c, s = math.cos(a), math.sin(a)
    x, y, z = np.array(axis, float) / np.linalg.norm(axis)
    r = np.array([[c + x * x * (1 - c), x * y * (1 - c) - z * s, x * z * (1 - c) + y * s],
                  [y * x * (1 - c) + z * s, c + y * y * (1 - c), y * z * (1 - c) - x * s],
                  [z * x * (1 - c) - y * s, z * y * (1 - c) + x * s, c + z * z * (1 - c)]])
    m = np.eye(4)
    m[:3, :3] = r
    return m


def skin_matrices(pose):
    world = {}
    out = []
    for name in ORDER:
        par = PARENT[name]
        t = np.eye(4)
        t[:3, 3] = JP[name] - (JP[par] if par else 0)
        local = t @ pose.get(name, np.eye(4))
        world[name] = (world[par] if par else np.eye(4)) @ local
        ib = np.eye(4)
        ib[:3, 3] = -JP[name]
        out.append(world[name] @ ib)
    return np.array(out)


def pose_prim(p, mats):
    v4 = np.c_[p["v"], np.ones(len(p["v"]))]
    vv = np.zeros((len(v4), 3))
    nn = np.zeros((len(v4), 3))
    for k in range(4):
        m = mats[p["j"][:, k]]
        w = p["w"][:, k:k + 1]
        vv += w * np.einsum("nij,nj->ni", m, v4)[:, :3]
        nn += w * np.einsum("nij,nj->ni", m[:, :3, :3], p["n"])
    return vv, nn / np.maximum(np.linalg.norm(nn, axis=1, keepdims=True), 1e-9)


POSE_WAVE = {
    "leftUpperArm": rot((0, 0, 1), -72) @ rot((0, 1, 0), -8),
    "leftLowerArm": rot((0, 1, 0), -18),
    "rightUpperArm": rot((0, 0, 1), -35) @ rot((0, 1, 0), 20),
    "rightLowerArm": rot((0, 1, 0), 15) @ rot((0, 0, 1), -75),
    "rightHand": rot((1, 0, 0), 80),
    "head": rot((0, 0, 1), 7) @ rot((0, 1, 0), -8),
    "neck": rot((1, 0, 0), 4),
    "spine": rot((0, 0, 1), -3),
    "leftUpperLeg": rot((0, 0, 1), 4),
    "rightUpperLeg": rot((0, 0, 1), -2) @ rot((1, 0, 0), -12),
    "rightLowerLeg": rot((1, 0, 0), 22),
    "rightFoot": rot((1, 0, 0), -10),
}


# --------------------------------------------------------------------------
# Preview renderer: a small software rasterizer with soft cel shading
# --------------------------------------------------------------------------
def render(prims, yaw_deg, size=(860, 900), pose=None, weights_of=None):
    W, H = size
    mats = skin_matrices(pose or {})
    yaw = rot((0, 1, 0), yaw_deg)[:3, :3]
    cam_c = np.array([0, 0.84, 0])
    scale = H / 2.0
    img = np.zeros((H, W, 3))
    zbuf = np.full((H, W), -np.inf)
    nbuf = np.zeros((H, W, 3))
    idbuf = np.zeros((H, W), np.int32)
    light = np.array([-0.45, 0.65, 0.62])
    light /= np.linalg.norm(light)
    part_id = 0
    for name, p in prims.items():
        part_id += 1
        if pose is not None:
            v, n = pose_prim(p, mats)
        else:
            v, n = p["v"], p["n"]
        v = (v - cam_c) @ yaw.T
        n = n @ yaw.T
        sx = W / 2 + v[:, 0] * scale
        sy = H / 2 - v[:, 1] * scale
        sz = v[:, 2]
        base = np.array(hex_rgb(COLORS[name]))
        if weights_of is not None:
            wv = np.where(p["j"] == BONE[weights_of], p["w"], 0).sum(1)
            vcol = np.c_[0.15 + 0.85 * wv, 0.2 + 0.3 * (1 - np.abs(wv - 0.5) * 2), 0.85 * (1 - wv) + 0.15]
        two = name.startswith("face") or name.startswith("hair")
        for t in p["f"]:
            x0, x1, x2 = sx[t]
            y0, y1, y2 = sy[t]
            area = (x1 - x0) * (y2 - y0) - (x2 - x0) * (y1 - y0)
            if abs(area) < 1e-9 or (area > 0 and not two):
                continue
            minx, maxx = int(max(min(x0, x1, x2), 0)), int(min(max(x0, x1, x2) + 1, W))
            miny, maxy = int(max(min(y0, y1, y2), 0)), int(min(max(y0, y1, y2) + 1, H))
            if minx >= maxx or miny >= maxy:
                continue
            gx, gy = np.meshgrid(np.arange(minx, maxx) + 0.5, np.arange(miny, maxy) + 0.5)
            w0 = ((x1 - gx) * (y2 - gy) - (x2 - gx) * (y1 - gy)) / area
            w1 = ((x2 - gx) * (y0 - gy) - (x0 - gx) * (y2 - gy)) / area
            w2 = 1 - w0 - w1
            inside = (w0 >= -1e-6) & (w1 >= -1e-6) & (w2 >= -1e-6)
            if not inside.any():
                continue
            z = w0 * sz[t[0]] + w1 * sz[t[1]] + w2 * sz[t[2]]
            zb = zbuf[miny:maxy, minx:maxx]
            m = inside & (z > zb)
            if not m.any():
                continue
            zb[m] = z[m]
            nn = (w0[..., None] * n[t[0]] + w1[..., None] * n[t[1]] + w2[..., None] * n[t[2]])
            if two and area > 0:
                nn = -nn
            nbuf[miny:maxy, minx:maxx][m] = nn[m]
            idbuf[miny:maxy, minx:maxx][m] = part_id
            if weights_of is not None:
                c = w0[..., None] * vcol[t[0]] + w1[..., None] * vcol[t[1]] + w2[..., None] * vcol[t[2]]
                img[miny:maxy, minx:maxx][m] = c[m]
            else:
                img[miny:maxy, minx:maxx][m] = base
    hit = np.isfinite(zbuf)
    nrm = nbuf / np.maximum(np.linalg.norm(nbuf, axis=2, keepdims=True), 1e-9)
    lam = np.clip(nrm @ light, -1, 1)
    cel = 0.74 + 0.26 * np.clip((lam + 0.12) / 0.14, 0, 1)            # two-tone with a soft edge
    rim = 0.10 * np.clip(1 - np.abs(nrm[..., 2]), 0, 1) ** 3
    shade = cel[..., None] * img + rim[..., None]
    # outlines where depth jumps or the part changes
    zf = np.where(hit, zbuf, -10)
    edge = np.zeros((H, W), bool)
    for dy, dx in ((0, 1), (1, 0), (1, 1), (1, -1)):
        zs = np.roll(np.roll(zf, dy, 0), dx, 1)
        ids = np.roll(np.roll(idbuf, dy, 0), dx, 1)
        e = (np.abs(zf - zs) > 0.012) | ((ids != idbuf) & (np.abs(zf - zs) > 0.004))
        edge |= e
    yy = np.linspace(0, 1, H)[:, None, None]
    bg = (1 - yy) * np.array([0.93, 0.94, 0.96]) + yy * np.array([0.84, 0.86, 0.90])
    out = np.where(hit[..., None], shade, bg)
    out[edge] = out[edge] * 0.35 + np.array([0.18, 0.13, 0.12]) * 0.65
    return Image.fromarray((np.clip(out, 0, 1) * 255).astype(np.uint8))


def preview(prims, path):
    print("rendering preview ...")
    views = [render(prims, 0), render(prims, 35), render(prims, 180), render(prims, 25, pose=POSE_WAVE),
             render(prims, 0, weights_of="leftLowerArm")]
    labels = ["Front (rest pose)", "Three-quarter", "Back", "Posed with the skeleton", "Skin weights: left forearm"]
    W, H = views[0].size
    sheet = Image.new("RGB", (W * len(views), H + 40), (246, 246, 248))
    draw = ImageDraw.Draw(sheet)
    for i, (im, lab) in enumerate(zip(views, labels)):
        sheet.paste(im, (i * W, 40))
        draw.text((i * W + 16, 14), lab, fill=(60, 60, 70))
    sheet.save(path)
    head = render_closeup(prims)
    head.save(os.path.splitext(path)[0] + "_face.png")


def render_closeup(prims):
    sub = {k: v for k, v in prims.items() if k.startswith(("skin", "face", "hair", "top"))}
    W = H = 700
    # reuse the renderer with a tighter framing by scaling the scene
    big = {}
    for k, p in sub.items():
        q = dict(p)
        q["v"] = (p["v"] - [0, 1.50, 0]) * 6.0 + [0, 0.84, 0]
        big[k] = q
    return render(big, 18, size=(W, H))


def main():
    os.makedirs(OUT, exist_ok=True)
    prims = build()
    write_glb(prims, os.path.join(OUT, NAME + ".glb"))
    write_obj(prims, os.path.join(OUT, NAME + ".obj"))
    preview(prims, os.path.join(OUT, NAME + "_preview.png"))
    tris = sum(len(p["f"]) for p in prims.values())
    verts = sum(len(p["v"]) for p in prims.values())
    print("done: %d vertices, %d triangles, %d materials, %d joints" % (verts, tris, len(prims), len(ORDER)))


if __name__ == "__main__":
    main()
