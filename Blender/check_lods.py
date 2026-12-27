# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 the aRigStudio authors.
#
# Checks the lighter versions lods.py makes, by building small test pieces and reading the saved
# files back. Run it after changing lods.py:
#
#   blender --background --factory-startup --python-exit-code 3 --python Blender/check_lods.py
#
# Add folders made by "build-place ... for unreal" after -- to check the pieces in them too.
# For every version it measures the distance to the full surface both ways, without using lods.py's
# own bookkeeping, and looks at both from 14 sides with one ray per pixel at the size where the
# version takes over. The outline may not differ by more than a pixel, nothing may be missing or
# inside out, and few pixels may change colour or catch the light
# differently. Ends with code 1 when something is wrong.

import json
import math
import os
import struct
import sys
import tempfile

import bpy
from mathutils import Vector
from mathutils.interpolate import poly_3d_calc
from mathutils.bvhtree import BVHTree

sys.dont_write_bytecode = True
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import build_place  # noqa: E402
import build_prop  # noqa: E402
import lods  # noqa: E402
from check_collision import samples  # noqa: E402

# The share of a piece's pixels that may show another material than any pixel next to it did.
RECOLOURED = 0.05
# The share that may lie in the middle of a patch lit from another direction, by more than this many degrees.
RELIT, TURN = 0.01, 25

METAL, RED, WOOD = {"color": "#888888", "metal": 1}, {"color": "#AA2222"}, {"color": "#886644"}
GLASS = {"color": "#AACCDD", "clear": 0.7}
LOOKS = {"metal": METAL, "red": RED, "wood": WOOD, "glass": GLASS}


def box(size, at, material="wood", **more):
    return dict({"shape": "box", "size": size, "at": at, "material": material}, **more)


# name, parts, how many lighter versions there have to be (None: at least one)
CASES = [
    ("Plain wall", [box([1, 2.6, 0.12], [0, 1.3, 0])], 0),
    ("Wall with window", [box([1.8, 2.6, 0.12], [0, 1.3, 0], cuts=[box([1.2, 1.1, 0.3], [0, 1.45, 0], None)]),
                          box([1.2, 1.1, 0.01], [0, 1.45, 0], "glass")], 0),
    ("Rounded chest", [box([1, 0.6, 0.6], [0, 0.3, 0], bevel=0.02, bevelSegments=6),
                       {"shape": "cylinder", "axis": "x", "radius": 0.29, "length": 0.98, "at": [0, 0.6, 0], "material": "red", "bevel": 0.01},
                       box([0.05, 0.05, 0.02], [0.3, 0.45, 0.31], "metal", mirror="x", bevel=0.004)], None),
    # The label lies 1 mm in front of the jar, and must not sink into it.
    ("Jar with label", [{"shape": "spin", "smooth": True, "sides": 64, "material": "wood",
                         "profile": [[0, 0], [0.1, 0], [0.1, 0], [0.1, 0.12], [0.1, 0.25], [0.06, 0.3], [0.06, 0.34], [0.06, 0.34], [0, 0.34]]},
                        {"shape": "spin", "loop": True, "sides": 48, "material": "red",
                         "profile": [[0.098, 0.08], [0.101, 0.08], [0.101, 0.2], [0.098, 0.2]]}], None),
    ("Sign with letters", [box([1.6, 0.4, 0.05], [0, 2, 0], bevel=0.01, bevelSegments=4),
                           {"shape": "text", "text": "GOODNIGHT", "size": 0.2, "depth": 0.01, "at": [0, 2, 0.03], "material": "red"}], None),
    # The thin wire is all there is of the outline on top, so it may never be dropped.
    ("Globe with wire", [{"shape": "sphere", "radius": 0.3, "sides": 48, "at": [0, 0.3, 0], "material": "wood"},
                         {"shape": "sweep", "radius": 0.002, "path": [[0, 0.55, 0], [0, 1.4, 0]], "material": "wood"}], None),
    ("Lamp with glass", [{"shape": "spin", "smooth": True, "sides": 48, "material": "glass", "profile": [[0, 0.5], [0.2, 0.6], [0.25, 0.8], [0.15, 1], [0, 1.05]]},
                         {"shape": "cylinder", "radius": 0.1, "length": 0.5, "at": [0, 0.25, 0], "material": "metal", "bevel": 0.01},
                         box([0.3, 0.02, 0.3], [0, 0.49, 0], "wood", bevel=0.005)], None),
    # Without its rounded edges a drawer front must still be lit as a flat board.
    ("Drawer fronts", [box([0.46, 0.18, 0.02], [0, 0.3, 0.2], bevel=0.005, repeat={"count": 3, "step": [0, 0.2, 0]}),
                       box([0.5, 0.7, 0.4], [0, 0.45, 0], "red", bevel=0.005)], None),
    ("Pipes and holes", [{"shape": "sweep", "radius": 0.03, "bend": 0.2, "material": "metal", "path": [[-0.6, 0, 0], [-0.6, 1.2, 0], [0.6, 1.2, 0], [0.6, 0, 0]]},
                         box([1, 0.8, 0.04], [0, 0.6, 0], "red", bevel=0.004, cuts=[{"shape": "cylinder", "axis": "z", "radius": 0.15, "length": 1, "at": [0, 0.6, 0]}])], None),
    # Some coarser attempts at the half ball are refused, and must leave nothing behind.
    ("Half ball", [{"shape": "sphere", "radius": 0.2, "material": "red", "cuts": [{"shape": "box", "size": [2, 0.2, 2], "at": [0, 0.1, 0]}]},
                   {"shape": "sphere", "radius": 0.2, "at": [2, 0, 0], "material": "red"}], None),
    # Towards its tip, a cone is lit from ever more sides at once.
    ("Pointed cones", [{"shape": "cone", "radius": 0.15, "length": 0.4, "at": [0, 0.2, 0], "material": "red", "repeat": {"count": 8, "step": [0.5, 0, 0]}}], None),
    ("Rounded cone", [{"shape": "cone", "radius": 0.15, "length": 0.4, "at": [0, 0.2, 0], "material": "red", "bevel": 0.01, "repeat": {"count": 4, "step": [0.5, 0, 0]}}], None),
    ("Bare knob", [{"shape": "sphere", "radius": 0.1, "sides": 48}], None),
    ("Tiny bead", [{"shape": "sphere", "radius": 0.004, "sides": 48, "material": "red"}], None),
    ("Loose letters", [{"shape": "text", "text": "GOODNIGHT", "size": 0.2, "depth": 0.004, "material": "red"}], None),
]


def read(path):
    """What a file draws: for each mesh, its name and each material's name with its triangles and the way
    their corners face for the light."""
    with open(path, "rb") as file:
        data = file.read()
    size = struct.unpack_from("<I", data, 12)[0]
    document, binary = json.loads(data[20:20 + size]), data[28 + size:]

    def values(index, wide):
        accessor = document["accessors"][index]
        view = document["bufferViews"][accessor["bufferView"]]
        kind = {5126: "f", 5123: "H", 5125: "I", 5121: "B"}[accessor["componentType"]]
        return struct.unpack_from(f"<{accessor['count'] * wide}{kind}", binary, view.get("byteOffset", 0) + accessor.get("byteOffset", 0))

    out = []
    for node in document["nodes"]:
        if "mesh" not in node or node["name"].startswith("UCX_"):
            continue
        mesh, looks = document["meshes"][node["mesh"]], []
        for primitive in mesh["primitives"]:
            flat, index = values(primitive["attributes"]["POSITION"], 3), values(primitive["indices"], 1)
            corners = [Vector(flat[i:i + 3]) for i in range(0, len(flat), 3)]
            flat = values(primitive["attributes"]["NORMAL"], 3)
            facing = [Vector(flat[i:i + 3]) for i in range(0, len(flat), 3)]
            looks.append((document["materials"][primitive["material"]]["name"] if "material" in primitive else "no material",
                          [[corners[k] for k in index[i:i + 3]] for i in range(0, len(index), 3)],
                          [[facing[k] for k in index[i:i + 3]] for i in range(0, len(index), 3)]))
        out.append((mesh["name"], looks))
    return sorted(out, key=lambda m: len(m[0])), any(m["name"].startswith("UCX_") for m in document["meshes"])


class Surface:
    def __init__(self, meshes):
        self.triangles, self.looks, self.facing = [], [], []
        for _, looks in meshes:
            for look, triangles, facing in looks:
                for triangle, normals in zip(triangles, facing):
                    # A triangle without any area has no side to see.
                    if (triangle[1] - triangle[0]).cross(triangle[2] - triangle[0]).length > 1e-12:
                        self.triangles.append(triangle)
                        self.looks.append(look)
                        self.facing.append(normals)
        points = [p for t in self.triangles for p in t]
        self.tree = BVHTree.FromPolygons(points, [(i, i + 1, i + 2) for i in range(0, len(points), 3)])
        self.low = Vector([min(p[i] for p in points) for i in range(3)])
        self.high = Vector([max(p[i] for p in points) for i in range(3)])

    def seen(self, start, way):
        """The material a ray meets, "inside out" when it meets the back of a side, or None. Then the
        way the surface faces there for the light."""
        while True:
            where, _, index, _ = self.tree.ray_cast(start, way)
            if index is None:
                return None, None
            a, b, c = self.triangles[index]
            across = (b - a).cross(c - a).normalized().dot(way)
            if abs(across) > 1e-3:
                weights = poly_3d_calc((a, b, c), where)
                normal = sum((n * w for n, w in zip(self.facing[index], weights)), Vector()).normalized()
                return self.looks[index] if across < 0 else "inside out", normal
            # Met exactly on its edge, a side counts for neither.
            start = where + way * 1e-5


DIRECTIONS = [Vector(d).normalized() for d in
              [(1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1)] + [(x, y, z) for x in (1, -1) for y in (0.7, -0.7) for z in (1.3, -1.3)]]


def compare(full, light, pixel):
    """Looks at two surfaces from every side, as many pixels wide as they would be on the screen.

    Returns the worst share of pixels that differ in outline, that differ in colour, that show a side
    that is inside out in the light version only, and that are lit differently. A pixel only differs when none beside it matches.
    """
    centre, reach = (full.low + full.high) / 2, (full.high - full.low).length / 2 + pixel
    # Small pictures get several rays per pixel, or things thinner than one would be hit or missed by luck.
    fine = max(1, min(3, int(200 * pixel / reach)))
    pixel /= fine
    half = math.ceil(reach / pixel)
    near = [(i, j) for i in range(-fine, fine + 1) for j in range(-fine, fine + 1)]
    outline = colour = turned = shading = 0
    # A sheet that is about a pixel thick altogether, such as loose lettering, may vanish seen from its edge.
    thick, thin = min((high - low, i) for i, (low, high) in enumerate(zip(full.low, full.high)))
    alike = math.cos(math.radians(TURN))
    for way in DIRECTIONS:
        edge_on = thick < 1.5 * pixel * fine and abs(way[thin]) < 0.1
        across = way.cross(Vector((0.13, 1, 0.21))).normalized()
        up = across.cross(way)
        # A little off centre, so rays do not run along the edges of a level, square shape.
        start = centre - way * reach * 2 + across * pixel * 0.31 + up * pixel * 0.17
        spots = [(x, y) for x in range(-half, half + 1) for y in range(-half, half + 1)]
        a, b = ({s: one.seen(start + (across * s[0] + up * s[1]) * pixel, way) for s in spots} for one in (full, light))
        drawn = lost = other = back = 0
        relit = set()
        for x, y in spots:
            (one, facing), (two, turn) = a[x, y], b[x, y]
            drawn += one is not None
            # Letters have no sides, so a ray may slip in beside a stroke. Next to it, the front is still there.
            back += two == "inside out" and one != two and not any(b.get((x + i, y + j), (None, None))[0] == one for i, j in near)
            if one == two:
                if one and facing.dot(turn) < alike:
                    # Bright lines along rounded edges are a pixel wide and may go. Whole patches may not.
                    if not any((n := b.get((x + i, y + j), (None, None))[1]) is not None and facing.dot(n) >= alike for i, j in near):
                        relit.add((x, y))
                continue
            if two == "inside out":
                continue
            if one is None or two is None:
                lost += not edge_on and all((b if two is None else a).get((x + i, y + j), (None, None))[0] is None for i, j in near)
            else:
                other += all(b.get((x + i, y + j), (None, None))[0] != one for i, j in near) or all(a.get((x + i, y + j), (None, None))[0] != two for i, j in near)
        if drawn:
            outline, colour, turned = max(outline, lost / drawn), max(colour, other / drawn), max(turned, back / drawn)
            shading = max(shading, sum(all((x + i, y + j) in relit for i, j in near) for x, y in relit) / drawn)
    return outline, colour, turned, shading


def check(full_path, entries, folder):
    """What is wrong with one piece's lighter versions, and a line about each."""
    whole, _ = read(full_path)
    full, wrong, told = Surface(whole), [], []
    radius, count, before = (full.high - full.low).length / 2, len(full.triangles), 1.0
    for i, entry in enumerate(entries):
        meshes, solid = read(os.path.join(folder, entry["file"]))
        light, name = Surface(meshes), os.path.basename(entry["file"])
        triangles = sum(len(part[1]) for _, looks in meshes for part in looks)
        if solid:
            wrong.append(f"{name} has collision in it")
        if [[part[0] for part in looks] for _, looks in meshes] != [[part[0] for part in looks] for _, looks in whole]:
            wrong.append(f"{name} has other meshes or materials than the full version")
        if [m[0].endswith("_glass") for m in meshes] != [m[0].endswith("_glass") for m in whole]:
            wrong.append(f"{name} does not keep the see-through half apart")
        # Blender leaves triangles without any area out of the file.
        if not entry["triangles"] * 0.99 <= triangles <= entry["triangles"] or triangles > count * lods.SHARE:
            wrong.append(f"{name} has {triangles} triangles, reports {entry['triangles']}, and the one before it {count}")
        off = max(max(two.tree.find_nearest(p)[3] for p in samples(one.triangles, 6000)) for one, two in ((full, light), (light, full)))
        box_off = max(abs(a - b) for one, two in ((full.low, light.low), (full.high, light.high)) for a, b in zip(one, two))
        if max(off, box_off) > entry["error"] + 2e-5:
            wrong.append(f"{name} is off by {off * 1000:.1f} mm and its outer box by {box_off * 1000:.1f}, but reports {entry['error'] * 1000:.1f}")
        pixel = 2 * radius / (entry["screen"] * lods.SCREEN)
        # The error is given in hundredths of a millimetre, rounded up, which a tiny piece notices.
        if entry["error"] - 1e-5 > pixel * lods.PIXELS * 1.02 or not 0 < entry["screen"] < before:
            wrong.append(f"{name} takes over at {entry['screen']}, where its error is {entry['error'] / pixel:.2f} pixels")
        outline, colour, turned, shading = compare(full, light, pixel)
        if outline > 0.002:
            wrong.append(f"{name} changes the outline by more than a pixel in {outline:.1%} of its pixels")
        # A ray that runs along the crease between two sides can slip through.
        if turned > 0.001:
            wrong.append(f"{name} shows the back of its surface in {turned:.1%} of its pixels")
        if colour > RECOLOURED:
            wrong.append(f"{name} changes the colour of {colour:.1%} of its pixels")
        if shading > RELIT:
            wrong.append(f"{name} catches the light differently in {shading:.1%} of its pixels")
        told.append(f"{triangles} triangles, off by {off * 1000:.1f} mm, from {entry['screen']:.0%} of the screen, {colour:.1%} recoloured, {shading:.1%} relit, {turned:.2%} inside out")
        count, before = triangles, entry["screen"]
    return wrong, f"{len(full.triangles)} triangles" + "".join("\n      " + line for line in told)


def build(name, parts, folder):
    """Builds a test piece as build_place.py does. Returns its full file and what is said of the others."""
    bpy.ops.wm.read_factory_settings(use_empty=True)
    recipe = {"format": build_prop.FORMAT_2, "name": name, "parts": [{k: v for k, v in part.items() if v is not None} for part in parts],
              "materials": {key: look for key, look in LOOKS.items() if any(part.get("material") == key for part in parts)}}
    called = name.lower().replace(" ", "-")
    pieces = os.path.join(folder, "pieces")
    os.makedirs(pieces, exist_ok=True)
    spec = {"id": called, "recipe": recipe}
    piece = build_place.build_piece(spec, 0, build_place.Materials(), pieces, True)
    # A piece may have the name that a lighter version would get.
    taken = {called, called + "-lod1"}
    made = lods.add_lods(recipe, piece.meshes, called, taken, lambda file: build_place.save_glb(os.path.join(pieces, file + ".glb")))
    assert not bpy.data.objects, "The lighter versions left something in the scene."
    assert not any(entry["file"] == f"pieces/{called}-lod1.glb" for entry in made)
    return os.path.join(pieces, called + ".glb"), made


def check_trouble(folder):
    """Whatever goes wrong with the lighter versions, the piece stays and nothing half-made does."""
    bpy.ops.wm.read_factory_settings(use_empty=True)
    ball = {"shape": "sphere", "radius": 0.3, "sides": 48, "material": "red"}
    listed = [{"id": name, "recipe": {"format": build_prop.FORMAT_2, "name": name, "materials": {"red": RED}, "parts": [ball]}} for name in ("trouble", "fine")]
    pieces, real = os.path.join(folder, "trouble"), lods.assemble
    os.makedirs(pieces)
    built = {s["id"]: build_place.build_piece(s, i, build_place.Materials(), pieces, True) for i, s in enumerate(listed)}

    def breaks(parts, chosen, full, name):
        made = real(parts, chosen, full, name)
        if name == "trouble-lod2":
            raise RuntimeError("tried on purpose")
        return made
    lods.assemble = breaks
    try:
        notes = build_place.add_lods(listed, built, pieces)
    finally:
        lods.assemble = real
    wrong = []
    if len(notes) != 1 or "tried on purpose" not in notes[0]:
        wrong.append(f"says {notes}")
    if bpy.data.objects or "lods" in built["trouble"].about or not built["fine"].about.get("lods"):
        wrong.append("leaves something in the scene, or reports the wrong versions")
    files = {f for f in os.listdir(pieces) if not f.startswith("fine")}
    if files != {"trouble.glb"}:
        wrong.append(f"leaves {sorted(files)}")
    return wrong


def main():
    given = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    failed, count, lines = 0, 0, []

    def note(name, wrong, told):
        nonlocal failed, count
        failed, count = failed + bool(wrong), count + 1
        lines.append(f"{'WRONG' if wrong else 'ok   '} {name}: {told}" + "".join(f"\n      {w}" for w in wrong))

    with tempfile.TemporaryDirectory(prefix="arig-lods-") as folder:
        note("An error on the way", check_trouble(folder), "the piece is still built")
        for name, parts, wanted in CASES:
            full, made = build(name, parts, folder)
            wrong, told = check(full, made, folder)
            if wanted is not None and len(made) != wanted or wanted is None and not made:
                wrong.append(f"has {len(made)} lighter versions instead of {'some' if wanted is None else wanted}")
            note(name, wrong, told)
    for folder in given:
        with open(os.path.join(folder, "layout.json"), encoding="utf-8") as file:
            layout = json.load(file)
        for piece in layout["pieces"]:
            wrong, told = check(os.path.join(folder, piece["file"]), piece.get("lods", []), folder)
            if bool(piece.get("lods")) != (int(told.split()[0]) >= lods.WORTH):
                wrong.append("has lighter versions it should not have, or none where it should")
            note(f"{layout['name']}, {piece['id']}", wrong, told)
    print("\n".join(lines))
    print(f"{count - failed} of {count} pieces have good lighter versions.", flush=True)
    if failed:
        sys.exit(1)


if __name__ == "__main__":
    main()
