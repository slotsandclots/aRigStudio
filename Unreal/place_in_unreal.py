# Puts a place built by aRigStudio together inside Unreal Editor.
#
# "build-place NAME for unreal" saves a copy of this script in the place's folder, next to
# layout.json. In Unreal: turn on the Python Editor Script Plugin and Editor Scripting Utilities once,
# open the level the place should go in, choose Tools > Execute Python Script and pick that copy.
#
# It imports each piece once, with its collision, into /Game/aRigStudio/<place>, then stands copies
# of them in the open level. Running it again after a rebuild replaces what it placed before and
# nothing else. Unreal's own Import Into Level can also read the whole-place file, but it leaves
# collision out, so players would walk through everything.
#
# The arithmetic at the top runs without Unreal, which is how it is tested (check_place.py).

import json
import math
import os
import re

FORMAT = "aRigStudio place layout 1"
# How far, in centimetres, an imported piece may be from the size the layout gives.
CLOSE = 2.0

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

def import_file(unreal, path, into):
    """Imports one GLB and returns its Static Meshes, the solid one first."""
    task = unreal.AssetImportTask()
    task.filename = path
    task.destination_path = into
    task.automated = True
    task.replace_existing = True
    task.save = False
    unreal.AssetToolsHelpers.get_asset_tools().import_asset_tasks([task])
    # Only what this import made. The folder may still hold meshes from an earlier version of the piece.
    found = [unreal.EditorAssetLibrary.load_asset(p) for p in task.get_editor_property("imported_object_paths")]
    meshes = [a for a in found if isinstance(a, unreal.StaticMesh)]
    # Shapes that arrived as meshes of their own were not understood as collision.
    return sorted((m for m in meshes if not m.get_name().startswith("UCX_")), key=lambda m: len(m.get_name()))


def bounds_of(meshes):
    boxes = [mesh.get_bounding_box() for mesh in meshes]
    low = tuple(min(getattr(b.min, axis) for b in boxes) for axis in "xyz")
    high = tuple(max(getattr(b.max, axis) for b in boxes) for axis in "xyz")
    return low, high


def use_surface_as_collision(unreal, editor, mesh):
    """Makes a mesh solid exactly where it is drawn. Right for ground; dearer than simple shapes."""
    # With Nanite on, Unreal would use a simplified copy of the surface, and feet would sink or hover.
    nanite = editor.get_nanite_settings(mesh)
    if nanite.get_editor_property("enabled"):
        nanite.set_editor_property("enabled", False)
        editor.set_nanite_settings(mesh, nanite, True)
    setup = mesh.get_editor_property("body_setup")
    setup.set_editor_property("collision_trace_flag", unreal.CollisionTraceFlag.CTF_USE_COMPLEX_AS_SIMPLE)
    mesh.modify()


def build(unreal, folder):
    if not hasattr(unreal, "EditorAssetLibrary"):
        raise RuntimeError("Turn on the Editor Scripting Utilities plugin (Edit > Plugins), restart Unreal and run this again.")
    layout = read_layout(folder)
    name = asset_name(layout["name"])
    home, tag = f"/Game/aRigStudio/{name}", f"aRigStudio place {name}"
    editor = unreal.get_editor_subsystem(unreal.StaticMeshEditorSubsystem)
    actors = unreal.get_editor_subsystem(unreal.EditorActorSubsystem)
    pieces, ground = layout["pieces"], layout.get("ground")
    notes, meshes = [], {}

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
            if piece["collision"] and not editor.get_simple_collision_count(made[0]) + editor.get_convex_collision_count(made[0]):
                use_surface_as_collision(unreal, editor, made[0])
                notes.append(f"{piece['id']} arrived without its collision shapes, so its own surface is used instead.")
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
