# Puts a place built by aRigStudio together inside Unreal Editor.
#
# "build-place NAME for unreal" saves a copy of this script in the place's folder, next to
# layout.json. In Unreal: turn on the Python Editor Script Plugin and Editor Scripting Utilities once,
# open the level the place should go in, choose Tools > Execute Python Script and pick that copy.
#
# It imports each piece once, with its collision, into /Game/aRigStudio/Place_<id>, then stands copies
# of them in the open level. Detailed pieces come with lighter versions, which become the LODs of their
# mesh: Unreal shows those from far away where Nanite is off or can't draw the piece. Running it again after a rebuild replaces what it placed before and
# nothing else. Unreal's own Import Into Level can also read the whole-place file, but it leaves
# collision out, so players would walk through everything.
#
# The arithmetic at the top runs without Unreal, which is how it is tested (check_place.py).

import json
import math
import os
import re
import uuid

FORMAT = "aRigStudio place layout 1"
# How far, in centimetres, an imported piece may be from the size the layout gives.
CLOSE = 2.0
# What the lighter versions need from Unreal. Without one of these the place is built without them.
LOD_TOOLS = ("get_lod_count", "remove_lods", "set_lod_from_static_mesh", "set_lod_screen_sizes")
# They are imported here, copied into their pieces and deleted again. No piece's own folder starts with "_".
PARTS = "_lighter_versions"

# The ways a glTF file's directions (Y up, front +Z, right-handed) can arrive in Unreal (Z up,
# left-handed). Each row says what one Unreal axis is made of. Importers have differed on which way
# is forward, so the pieces' real sizes decide which one this Unreal uses.
WAYS = {
    "front along +Y": ((1, 0, 0), (0, 0, 1), (0, 1, 0)),
    "front along +X": ((0, 0, 1), (-1, 0, 0), (0, 1, 0)),
}


def turned(way, v):
    return tuple(sum(row[i] * v[i] for i in range(3)) for row in way)


def place_of(way, at):
    """A spot in metres as Unreal's centimetres."""
    return tuple(100.0 * v for v in turned(way, at))


def quaternion_of(way, q):
    """A turn as Unreal's quaternion. Both ways mirror the world, which reverses every turn."""
    x, y, z = turned(way, q[:3])
    return (-x, -y, -z, q[3])


def box_of(way, low, high):
    a, b = place_of(way, low), place_of(way, high)
    return tuple(map(min, a, b)), tuple(map(max, a, b))


def way_off(way, pieces, boxes):
    """How far, at worst, the imported boxes are from where this way would put them."""
    worst = 0.0
    for piece in pieces:
        if piece["id"] in boxes:
            for wanted, real in zip(box_of(way, piece["low"], piece["high"]), boxes[piece["id"]]):
                worst = max([worst] + [abs(a - b) for a, b in zip(wanted, real)])
    return worst


def pick_way(pieces, boxes):
    """The name of the way that fits the imported pieces, and how far off it is."""
    # When every piece is the same both ways round, the first one is what Unreal's importer does.
    return min(((name, way_off(way, pieces, boxes)) for name, way in WAYS.items()), key=lambda found: round(found[1], 1))


def screen_sizes(piece, radius):
    """Unreal's screen sizes for a mesh of a piece, whose ball reaches this far in centimetres.

    The layout counts the whole piece, as a ball round its outer box. Unreal counts each mesh by
    itself, so the see-through half needs numbers of its own to change at the same distance.
    """
    whole = 50.0 * math.dist(piece["low"], piece["high"])
    return [1.0] + [lod["screen"] * radius / whole for lod in piece["lods"]]


def asset_name(text):
    return re.sub(r"[^A-Za-z0-9_]+", "_", text).strip("_") or "Place"


def read_layout(folder):
    path = os.path.join(folder, "layout.json")
    if not os.path.isfile(path):
        raise RuntimeError(f"There is no layout.json in {folder}. Run the copy of this script that is in the place's own folder.")
    with open(path, encoding="utf-8") as file:
        layout = json.load(file)
    if layout.get("format") != FORMAT:
        raise RuntimeError(f'This layout is "{layout.get("format")}"; this script reads "{FORMAT}".')
    files = [piece["file"] for piece in layout["pieces"]] + ([layout["ground"]["file"]] if layout.get("ground") else [])
    for name in files:
        if not os.path.isfile(os.path.join(folder, name)):
            raise RuntimeError(f"{name} is missing from {folder}. Build the place again.")
    return layout


# ---------------------------------------------------------------- inside Unreal

def import_file(unreal, path, into, temporary=None):
    """Imports one GLB and returns its Static Meshes, the solid one first."""
    task = unreal.AssetImportTask()
    task.filename = path
    task.destination_path = into
    task.automated = True
    task.replace_existing = temporary is None
    task.save = False
    unreal.AssetToolsHelpers.get_asset_tools().import_asset_tasks([task])
    # Only what this import made. The folder may still hold meshes from an earlier version of the piece.
    paths = list(task.get_editor_property("imported_object_paths"))
    if temporary is not None:
        # Only newly imported assets in this job's private destination can be removed.
        for item in paths:
            if not item.startswith(into + "/") or "\\" in item or any(s in (".", "..") for s in item.split("/")):
                raise RuntimeError("Unexpected temporary asset path")
            temporary.add(item)
    found = [unreal.EditorAssetLibrary.load_asset(p) for p in paths]
    meshes = [a for a in found if isinstance(a, unreal.StaticMesh)]
    # Shapes that arrived as meshes of their own were not understood as collision.
    return sorted((m for m in meshes if not m.get_name().startswith("UCX_")), key=lambda m: len(m.get_name()))


def bounds_of(meshes):
    boxes = [mesh.get_bounding_box() for mesh in meshes]
    low = tuple(min(getattr(b.min, axis) for b in boxes) for axis in "xyz")
    high = tuple(max(getattr(b.max, axis) for b in boxes) for axis in "xyz")
    return low, high


def turn_nanite_off(editor, mesh):
    nanite = editor.get_nanite_settings(mesh)
    if nanite.get_editor_property("enabled"):
        nanite.set_editor_property("enabled", False)
        editor.set_nanite_settings(mesh, nanite, True)


def is_glass(piece, i):
    """Whether one of a piece's meshes is see-through. The solid one comes first, when there is one."""
    return i > 0 or piece.get("mesh") in piece.get("seeThrough", ())


def use_surface_as_collision(unreal, editor, mesh):
    """Makes a mesh solid exactly where it is drawn. Right for ground; dearer than simple shapes."""
    # With Nanite on, Unreal would use a simplified copy of the surface, and feet would sink or hover.
    turn_nanite_off(editor, mesh)
    setup = mesh.get_editor_property("body_setup")
    setup.set_editor_property("collision_trace_flag", unreal.CollisionTraceFlag.CTF_USE_COMPLEX_AS_SIMPLE)
    mesh.modify()


def slot_names(mesh):
    return [str(slot.get_editor_property("material_slot_name")) for slot in mesh.get_editor_property("static_materials")]


def borrow_materials(mesh, light):
    """Gives a lighter version the materials of the full mesh. Returns which slot of the full mesh each
    of its slots stands for.

    Each file brings its own copies of the materials. Unreal only joins slots whose material is the very
    same one, and would add the copies as extra slots otherwise.
    """
    ours, theirs = slot_names(mesh), slot_names(light)
    if all(name in ours for name in theirs):
        match = [ours.index(name) for name in theirs]
    elif len(ours) == len(theirs):
        # The files list their materials in the same order.
        match = list(range(len(ours)))
    else:
        raise RuntimeError("its materials don't match the full version's")
    for i, slot in enumerate(match):
        light.set_material(i, mesh.get_material(slot))
    return match


def attach(editor, piece, mesh, versions):
    """Makes the lighter versions of a mesh its LODs. The collision stays that of the full mesh."""
    for i, light in enumerate(versions, 1):
        match = borrow_materials(mesh, light)
        if editor.set_lod_from_static_mesh(mesh, i, light, 0, True) != i:
            raise RuntimeError("Unreal did not accept it")
        # Look again whether every part of it kept the right material, where this Unreal can tell.
        if hasattr(editor, "get_lod_material_slot") and hasattr(editor, "set_lod_material_slot"):
            for section in range(light.get_num_sections(0)):
                wanted = editor.get_lod_material_slot(light, 0, section)
                if 0 <= wanted < len(match) and editor.get_lod_material_slot(mesh, i, section) != match[wanted]:
                    editor.set_lod_material_slot(mesh, match[wanted], i, section)
    if editor.get_lod_count(mesh) != len(versions) + 1:
        raise RuntimeError("Unreal did not keep it")
    if not editor.set_lod_screen_sizes(mesh, screen_sizes(piece, mesh.get_bounds().sphere_radius)):
        raise RuntimeError("Unreal did not take the distances")


def add_lods(unreal, editor, folder, piece, meshes, into, temporary):
    """Imports a piece's lighter versions and attaches them. Returns why it could not, or None.

    A piece without them only costs speed, so nothing that goes wrong here may stop the place.
    """
    try:
        versions = []
        for lod in piece["lods"]:
            path = os.path.join(folder, lod["file"])
            dest = f"{into}/{asset_name(os.path.basename(path)[:-4])}"
            if unreal.EditorAssetLibrary.does_directory_exist(dest):
                raise RuntimeError("Temporary import folder already exists")
            made = import_file(unreal, path, dest, temporary) if os.path.isfile(path) else []
            if len(made) != len(meshes):
                raise RuntimeError(f"{lod['file']} did not import as it should")
            for full, light in zip(meshes, made):
                off = max(abs(a - b) for one, two in zip(bounds_of([full]), bounds_of([light])) for a, b in zip(one, two))
                if off > CLOSE + 100 * lod["error"]:
                    raise RuntimeError(f"{lod['file']} arrived {off:.0f} cm larger or smaller")
            versions.append(made)
        for i, mesh in enumerate(meshes):
            attach(editor, piece, mesh, [made[i] for made in versions])
    except Exception as problem:  # Unreal's own errors come in many kinds.
        full_only(editor, meshes)
        return str(problem) or type(problem).__name__
    return None


def full_only(editor, meshes):
    for mesh in meshes:
        try:
            if editor.get_lod_count(mesh) > 1:
                editor.remove_lods(mesh)
        except Exception:
            pass  # It keeps what it has, which still shows.


def clear_parts(unreal, temporary):
    """Never recursively delete a folder, even after a partial import."""
    cleaned = True
    for path in temporary:
        try:
            if not unreal.EditorAssetLibrary.delete_asset(path):
                cleaned = False
        except Exception:
            cleaned = False
    return cleaned


def place_identity(layout, folder):
    # Old exports have no ID. Isolate them by folder without claiming old name-only actors.
    if "placeId" not in layout:
        return uuid.uuid5(uuid.NAMESPACE_URL, os.path.normcase(os.path.realpath(folder))).hex
    key = layout["placeId"]
    if not isinstance(key, str) or not re.fullmatch("[0-9a-f]{32}", key) or key == "0" * 32:
        raise RuntimeError("Invalid place identity. Rebuild this place in aRigStudio.")
    return key


def build(unreal, folder):
    if not hasattr(unreal, "EditorAssetLibrary"):
        raise RuntimeError("Turn on the Editor Scripting Utilities plugin (Edit > Plugins), restart Unreal and run this again.")
    layout = read_layout(folder)
    key = place_identity(layout, folder)
    name = f'{asset_name(layout["name"])}_{key[:8]}'
    home, tag = f"/Game/aRigStudio/Place_{key}", f"aRigStudio place id {key}"
    editor = unreal.get_editor_subsystem(unreal.StaticMeshEditorSubsystem)
    actors = unreal.get_editor_subsystem(unreal.EditorActorSubsystem)
    pieces, ground = layout["pieces"], layout.get("ground")
    notes, meshes, plain, left_over = [], {}, {}, False
    parts = f"{home}/{PARTS}/{uuid.uuid4().hex}"
    detailed = [piece["id"] for piece in pieces if piece.get("lods")]
    lods_work = all(hasattr(editor, name) for name in LOD_TOOLS)
    if detailed and not lods_work:
        notes.append("this Unreal can't attach the lighter versions for far away, so every piece shows its full version at any distance.")

    with unreal.ScopedSlowTask(len(pieces) + len(layout["instances"]) + 1, f"Placing {layout['name']}") as progress:
        progress.make_dialog(True)

        def step(what):
            if progress.should_cancel():
                raise RuntimeError("Stopped. Run the script again to finish the place.")
            progress.enter_progress_frame(1, what)

        for piece in pieces:
            step("Importing " + piece["id"])
            made = import_file(unreal, os.path.join(folder, piece["file"]), f"{home}/{asset_name(piece['id'])}")
            if not made:
                raise RuntimeError(f"Unreal imported nothing from {piece['file']}. Look in the Output Log for why.")
            meshes[piece["id"]] = made
            for i, mesh in enumerate(made):
                if is_glass(piece, i):
                    # Nanite can't draw see-through surfaces and would show a rough stand-in up close.
                    try:
                        turn_nanite_off(editor, mesh)
                    except Exception as problem:
                        notes.append(f"turn Nanite off on {mesh.get_name()} by hand, because it is see-through ({problem}).")
            if lods_work:
                # Importing over a mesh from an earlier run may leave that run's lighter versions on it.
                full_only(editor, made)
                if piece.get("lods"):
                    temporary = set()
                    problem = add_lods(unreal, editor, folder, piece, made, parts, temporary)
                    if not clear_parts(unreal, temporary):
                        left_over = True
                    if problem:
                        plain[piece["id"]] = problem
            if piece["collision"] and not editor.get_simple_collision_count(made[0]) + editor.get_convex_collision_count(made[0]):
                use_surface_as_collision(unreal, editor, made[0])
                notes.append(f"{piece['id']} arrived without its collision shapes, so its own surface is used instead.")
        if plain:
            notes.append(f"{', '.join(plain)} got no lighter versions for far away, so the full one shows at any distance ({next(iter(plain.values()))}).")
        if left_over:
            notes.append(f"some temporary assets could not be removed. Review {parts}.")
        step("Importing the ground")
        land = import_file(unreal, os.path.join(folder, ground["file"]), f"{home}/ground") if ground else []
        if ground and not land:
            raise RuntimeError("Unreal imported nothing from the ground file. Look in the Output Log for why.")
        for mesh in land:
            use_surface_as_collision(unreal, editor, mesh)

        # Checked before anything in the level changes.
        way = "front along +Y"
        if pieces:
            way, off = pick_way(pieces, {key: bounds_of(made) for key, made in meshes.items()})
            if off > CLOSE:
                raise RuntimeError(f"The imported pieces are up to {off:.0f} cm from the size they should be, so nothing was placed. "
                                   "Import them with Unreal's standard settings: scale 1 and no extra turn.")

        with unreal.ScopedEditorTransaction("Place " + layout["name"]):
            for actor in actors.get_all_level_actors():
                if actor.actor_has_tag(tag):
                    actors.destroy_actor(actor)

            def stand(mesh, label, at, q, scale):
                actor = actors.spawn_actor_from_object(mesh, unreal.Vector(*at), unreal.Quat(*q).rotator())
                actor.set_actor_scale3d(unreal.Vector(scale, scale, scale))
                actor.set_actor_label(label)
                actor.set_folder_path(f"aRigStudio/{name}")
                actor.tags = [tag]

            for mesh in land:
                stand(mesh, "Ground", (0, 0, 0), (0, 0, 0, 1), 1)
            for one in layout["instances"]:
                step("Placing " + one["name"])
                at, q = place_of(WAYS[way], one["at"]), quaternion_of(WAYS[way], one["quaternion"])
                # The see-through half of a piece is a mesh of its own at the same spot.
                for i, mesh in enumerate(meshes[one["piece"]]):
                    stand(mesh, one["name"] + (" glass" if i else ""), at, q, one["scale"])

    unreal.EditorAssetLibrary.save_directory(home, only_if_is_dirty=True, recursive=True)
    for note in notes:
        unreal.log_warning("aRigStudio: " + note)
    unreal.log(f"aRigStudio: placed {len(layout['instances'])} copies of {len(pieces)} pieces from {layout['name']} ({way}). "
               "Save the level to keep them.")


if __name__ == "__main__":
    import unreal
    build(unreal, os.path.dirname(os.path.abspath(__file__)))
