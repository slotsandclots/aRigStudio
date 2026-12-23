# aRigStudio anime look for Unreal Engine 5.4 and newer.
#
# Shows a character exported with "For Unreal Engine" the way the editor draws it. In short:
# import the GLB, select its meshes, then Tools > Execute Python Script > this file.
# README.txt beside this file has the full steps, the settings and how to undo it.
#
# What it does: reads the shading data the GLB carries, makes textures, materials and one
# settings asset in a new folder beside the mesh, and puts them on the mesh. Nothing else in
# the project is changed. It is safe to run again, for example after a new export.

import base64
import hashlib
import json
import math
import os
import re
import shutil
import struct
import tempfile
import traceback
import zlib

import unreal

# Only needed if the script says it cannot find your files. Keep the r in front, for example
# GLB_PATH = r"C:\Characters\Mira_Unreal.glb"
GLB_PATH = r""
# The folder that holds this script and aRigAnime.hlsl.
KIT_FOLDER = r""

SHADER_FILE = "aRigAnime.hlsl"
SETTINGS_NAME = "MPC_LookSettings"
TABLE_NAME = "T_LookTable"
# Notes the script leaves on its own assets, so a second run knows what the first one did.
TAG_SOURCE = "aRigSource"        # what an asset was made from; the same means nothing to redo
TAG_ORIGINALS = "aRigOriginals"  # the materials the mesh had before, for remove_anime_look.py
TAG_WRITTEN = "aRigWritten"      # the settings as the script wrote them, to spot your changes


class KitError(Exception):
    """A problem worth showing to the person as it is written."""


# ---------------------------------------------------------------------------------------------
# The GLB. Nothing in this part needs Unreal.
# ---------------------------------------------------------------------------------------------

class Glb:
    """The parts of an exported character that the anime look needs."""

    def __init__(self, path):
        self.path = path
        with open(path, "rb") as f:
            data = f.read()
        if len(data) < 20 or data[:4] != b"glTF":
            raise KitError("This is not a GLB file: " + path)
        self.json, self.bin = None, b""
        at = 12
        while at + 8 <= len(data):
            size, kind = struct.unpack_from("<II", data, at)
            chunk = data[at + 8:at + 8 + size]
            if kind == 0x4E4F534A and self.json is None:
                self.json = json.loads(chunk.decode("utf-8"))
            elif kind == 0x004E4942 and not self.bin:
                self.bin = chunk
            at += 8 + size
        look = ((self.json or {}).get("asset", {}).get("extras") or {}).get("animeLook")
        if not look:
            raise KitError("This GLB does not carry the anime look: " + path +
                           "\n\nExport it again from aRigStudio and choose \"For Unreal Engine\".")
        if look.get("version") != 1:
            raise KitError("This GLB comes from a different version of aRigStudio than this script. "
                           "Use the script that was saved beside the GLB.")
        self.look = look
        self.rows = [bytes.fromhex(r) for r in look["rows"]]
        if not self.rows or any(len(r) != look["columns"] * 4 for r in self.rows):
            raise KitError("The look table in this GLB is damaged. Export the character again.")

    def view_bytes(self, index):
        view = self.json["bufferViews"][index]
        start = view.get("byteOffset", 0)
        return self.bin[start:start + view["byteLength"]]

    def mesh_rows(self, accessor):
        """The table rows that a TEXCOORD_1 accessor names."""
        a = self.json["accessors"][accessor]
        if a["componentType"] != 5126 or "bufferView" not in a:
            return set()
        view = self.json["bufferViews"][a["bufferView"]]
        start = view.get("byteOffset", 0) + a.get("byteOffset", 0)
        step = view.get("byteStride", 8)
        return {int(math.floor(struct.unpack_from("<f", self.bin, start + i * step)[0] + .5))
                for i in range(a["count"])}

    def slots(self):
        """What each glTF material that takes the anime look needs, in file order."""
        used = {}
        for mesh in self.json.get("meshes", []):
            for part in mesh["primitives"]:
                if "material" in part:
                    used.setdefault(part["material"], []).append(part["attributes"].get("TEXCOORD_1"))
        result = []
        for index, m in enumerate(self.json.get("materials", [])):
            mark = (m.get("extras") or {}).get("animeLook")
            if mark is None:
                continue
            parts = used.get(index, [])
            # An object the user added has no rows on its mesh; the row on its material serves it.
            from_mesh = bool(parts) and all(p is not None for p in parts)
            rows = set().union(*(self.mesh_rows(p) for p in parts)) if from_mesh else {mark["row"]}
            if any(r < 0 or r >= len(self.rows) for r in rows):
                raise KitError("The look table in this GLB is damaged. Export the character again.")
            pbr = m.get("pbrMetallicRoughness") or {}
            texture = (pbr.get("baseColorTexture") or {}).get("index")
            result.append(Slot(
                name=m.get("name") or "Material_%d" % index,
                blend=m.get("alphaMode", "OPAQUE"),
                cutoff=float(m.get("alphaCutoff", .5)),
                two_sided=bool(m.get("doubleSided", False)),
                factor=[float(v) for v in pbr.get("baseColorFactor", [1, 1, 1, 1])],
                texture=texture,
                from_mesh=from_mesh,
                row=int(mark["row"]),
                # Column 9, green: whether the editor draws ink around this part.
                inked=any(self.rows[r][9 * 4 + 1] > 127 for r in rows)))
        return result

    def image(self, texture):
        """The picture behind a glTF texture, as (bytes, file ending, repeats at the edge)."""
        t = self.json["textures"][texture]
        if "source" not in t:
            raise KitError("A texture in this GLB has a format Unreal cannot read.")
        image = self.json["images"][t["source"]]
        if "bufferView" in image:
            data = self.view_bytes(image["bufferView"])
        elif image.get("uri", "").startswith("data:"):
            data = base64.b64decode(image["uri"].split(",", 1)[1])
        else:
            raise KitError("This GLB keeps its pictures in separate files. Export it again from aRigStudio.")
        sampler = self.json["samplers"][t["sampler"]] if "sampler" in t else {}
        repeats = (sampler.get("wrapS", 10497) == 10497, sampler.get("wrapT", 10497) == 10497)
        return data, ".jpg" if data[:2] == b"\xff\xd8" else ".png", repeats


class Slot:
    def __init__(self, **values):
        self.__dict__.update(values)


def make_png(width, height, rgba):
    """An uncompressed-colour PNG. Any program can read it, and every value survives."""
    def chunk(kind, body):
        return struct.pack(">I", len(body)) + kind + body + struct.pack(">I", zlib.crc32(kind + body) & 0xFFFFFFFF)
    lines = b"".join(b"\0" + rgba[y * width * 4:(y + 1) * width * 4] for y in range(height))
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0)) +
            chunk(b"IDAT", zlib.compress(lines, 9)) + chunk(b"IEND", b""))


def table_tga(glb):
    """The look table as a picture: one line per row. Padded to a power of two, so that Unreal
    never has a reason to resize it. Not a PNG, because Unreal may recolour a PNG's clear pixels."""
    height = 1
    while height < len(glb.rows):
        height *= 2
    blank = bytes(glb.look["columns"] * 4)
    rgba = b"".join(glb.rows + [blank] * (height - len(glb.rows)))
    bgra = bytearray(rgba)
    bgra[0::4], bgra[2::4] = rgba[2::4], rgba[0::4]
    # Uncompressed colour, 32 bits a pixel of which 8 are alpha, first line at the top.
    return struct.pack("<BBBHHBHHHHBB", 0, 0, 2, 0, 0, 0, 0, 0, glb.look["columns"], height, 32, 0x28) + bytes(bgra)


def linear(v):
    """Display (sRGB) to linear, for one channel."""
    v = max(v, 0.0)
    return v / 12.92 if v <= .04045 else ((v + .055) / 1.055) ** 2.4


def look_settings(glb):
    """The settings asset's values. Colours are stored as linear, which is what Unreal's colour
    picker expects, and the shader turns them back into display colours."""
    look, light, ink = glb.look, glb.look["light"], glb.look["outline"]
    soft = look["look"] == "soft"
    numbers = {
        "Brightness": 1.0,
        "IgnoreAutoExposure": 1.0,
        "FollowSun": 1.0,
        "ExtraGlow": 0.0,
        "SoftLook": 1.0 if soft else 0.0,
        "ShadowDepth": light["shadowDepth"],
        "RimStrength": light["rimStrength"],
        "HairSheen": look["hairSheen"],
        "SkinGlow": look["sss"],
        "BounceLight": look["bounce"],
        "Reflections": look["environment"],
        "OutlineOn": 1.0 if ink["on"] else 0.0,
        "OutlineWidth": ink["width"],
        "OutlineMaxCm": 0.6,
        # The editor's soft look draws its ink partly see-through (AnimeShader.ApplyOutlines).
        "OutlineStrength": 0.68 if soft else 0.96,
    }
    vectors = {"KeyDirection": light["keyDir"] + [0], "RimDirection": light["rimDir"] + [0]}
    for name, colour in (("KeyColor", light["keyColor"]), ("RimColor", light["rimColor"]),
                         ("ShadeColor", light["ambient"]), ("SkyColor", light["skyColor"]),
                         ("BounceColor", light["bounceColor"]), ("OutlineColor", ink["color"])):
        vectors[name] = [linear(c) for c in colour] + [1]
    return {k: float(v) for k, v in numbers.items()}, {k: [float(c) for c in v] for k, v in vectors.items()}


# ---------------------------------------------------------------------------------------------
# The shader code for the Custom nodes.
# ---------------------------------------------------------------------------------------------

# Finds the row of the look table for this pixel. UV1 holds it, the same all over a triangle.
ROW_CODE = """
int Row = (int)floor((RowFromMaterial > 0.5 ? MaterialRow : RowUV.x) + 0.5);
ARigStyle Style = ARig.ARigDecode(
    LookTable.Load(int3(0, Row, 0)), LookTable.Load(int3(1, Row, 0)), LookTable.Load(int3(2, Row, 0)),
    LookTable.Load(int3(3, Row, 0)), LookTable.Load(int3(4, Row, 0)), LookTable.Load(int3(5, Row, 0)),
    LookTable.Load(int3(6, Row, 0)), LookTable.Load(int3(7, Row, 0)), LookTable.Load(int3(8, Row, 0)),
    LookTable.Load(int3(9, Row, 0)));
"""
ROW_INPUTS = ["LookTable", "RowUV", "RowFromMaterial", "MaterialRow"]

SHADE_INPUTS = ROW_INPUTS + [
    "BaseColor", "BaseTint", "UV", "NormalInView", "ToCameraInView", "FacingSign", "SunInWorld", "SunInView",
    "FollowSun", "KeyDirection", "KeyColor", "RimDirection", "RimColor", "RimStrength", "ShadeColor",
    "ShadowDepth", "SkyColor", "BounceColor", "HairSheen", "SkinGlow", "BounceLight", "Reflections",
    "SoftLook", "ExtraGlow", "Brightness", "Exposure", "IgnoreAutoExposure"]
SHADE_CODE = ROW_CODE + """
// Unreal looks along +z in view space; the editor has z towards the viewer.
float3 N = normalize(NormalInView * float3(1.0, 1.0, -1.0) * FacingSign);
float3 V = normalize(ToCameraInView * float3(1.0, 1.0, -1.0));

ARigLight Light;
Light.keyDir = normalize(KeyDirection.xyz);
// The sun is up when its direction points above the horizon. With no sun Unreal gives zero or
// straight up, and after sunset it points down: the editor's own light takes over in all of them.
float SunUp = FollowSun > 0.5 && abs(SunInWorld.x) + abs(SunInWorld.y) > 0.0001 ? saturate(SunInWorld.z * 10.0) : 0.0;
Light.keyDir = normalize(lerp(Light.keyDir, SunInView * float3(1.0, 1.0, -1.0), SunUp) + float3(0.0, 0.0, 0.00001));
Light.keyColor = ARig.ARigToDisplay(KeyColor.xyz);
Light.rimDir = normalize(RimDirection.xyz);
Light.rimColor = ARig.ARigToDisplay(RimColor.xyz);
Light.rimStrength = RimStrength;
Light.ambient = ARig.ARigToDisplay(ShadeColor.xyz);
Light.shadowDepth = ShadowDepth;
Light.skyColor = ARig.ARigToDisplay(SkyColor.xyz);
Light.bounceColor = ARig.ARigToDisplay(BounceColor.xyz);
Light.hairSheen = HairSheen;
Light.sss = SkinGlow;
Light.bounce = BounceLight;
Light.environment = Reflections;
Light.soft = SoftLook;
Light.lit = 1.0;

float3 Glow = float3(0.0, 0.0, 0.0);
float3 Albedo = saturate(ARig.ARigToDisplay(BaseColor.xyz * BaseTint.xyz));
float3 Shaded = ARig.ARigToLinear(ARig.ARigShade(Albedo, N, V, UV, Style, Light, Glow)) + ARig.ARigToLinear(Glow) * ExtraGlow;
// Divides away the camera's exposure, so the character keeps its colours in bright and dark scenes.
return Shaded * Brightness * pow(max(Exposure, 0.000001), -IgnoreAutoExposure);
"""

INK_INPUTS = ROW_INPUTS + ["BaseColor", "BaseTint", "OutlineColor", "OutlineStrength", "Brightness", "Exposure", "IgnoreAutoExposure"]
INK_CODE = ROW_CODE + """
float3 Albedo = saturate(ARig.ARigToDisplay(BaseColor.xyz * BaseTint.xyz));
float3 Ink = ARig.ARigInk(Albedo, ARig.ARigToDisplay(OutlineColor.xyz), Style);
return ARig.ARigToLinear(lerp(Albedo, Ink, OutlineStrength)) * Brightness * pow(max(Exposure, 0.000001), -IgnoreAutoExposure);
"""

# The outline is a second, slightly larger copy of the mesh of which only the inside is drawn.
INK_MASK_INPUTS = ROW_INPUTS + ["FacingSign", "Alpha", "BaseAlpha", "AlphaCutoff", "OutlineOn"]
INK_MASK_CODE = ROW_CODE + """
return FacingSign < 0.0 && Style.outline > 0.5 && OutlineOn > 0.5 && Alpha * BaseAlpha >= AlphaCutoff ? 1.0 : 0.0;
"""

# How far to grow that copy. A width of 1 is one pixel on a picture 1080 pixels high, at any
# distance, up to OutlineMaxCm so that far characters do not drown in ink.
INK_GROW_INPUTS = ["NormalInWorld", "FromCameraInView", "TanHalfFov", "OutlineWidth", "OutlineMaxCm"]
INK_GROW_CODE = """
float PerPixel = max(FromCameraInView.z, 0.0) * TanHalfFov.y * 2.0 / 1080.0;
return normalize(NormalInWorld) * min(PerPixel * OutlineWidth, OutlineMaxCm);
"""

# 0.5 is the material's clip value, so this cuts exactly at the glTF material's own cutoff.
CUT_INPUTS = ["Alpha", "BaseAlpha", "AlphaCutoff"]
CUT_CODE = "return Alpha * BaseAlpha - AlphaCutoff + 0.5;"
FADE_INPUTS = ROW_INPUTS + ["BaseColor", "BaseTint", "Alpha", "BaseAlpha"]
FADE_CODE = ROW_CODE + """
return ARig.ARigOpacity(Alpha * BaseAlpha, ARig.ARigToDisplay(BaseColor.xyz * BaseTint.xyz), Style, true);
"""


def wrap_shader(text):
    """aRigAnime.hlsl as a struct. A Custom node is the inside of a function, where functions
    cannot be written but a struct can, and a struct can hold functions. The shader's own structs
    go in front of it, because not every compiler takes one inside another."""
    text = re.sub(r"/\*.*?\*/", "", text, flags=re.S)
    text = re.sub(r"//[^\n]*", "", text)
    text = "\n".join(line.rstrip() for line in text.splitlines() if line.strip())
    own = re.findall(r"^struct \w+\n\{.*?^\};\n", text, flags=re.S | re.M)
    for s in own:
        text = text.replace(s, "")
    return ("// The editor's shading, from aRigAnime.hlsl.\n" + "".join(own) +
            "struct FARig\n{\n" + text + "\n};\nFARig ARig;\n")


def node_code(shader, body):
    return (wrap_shader(shader) if "ARig." in body else "") + body.strip() + "\n"


# ---------------------------------------------------------------------------------------------
# Unreal: finding things.
# ---------------------------------------------------------------------------------------------

if not hasattr(unreal, "EditorAssetLibrary"):
    raise RuntimeError("Turn on the plugin \"Editor Scripting Utilities\" in Edit > Plugins, restart Unreal and run this again.")
assets = unreal.EditorAssetLibrary
materials = unreal.MaterialEditingLibrary


def say(text):
    unreal.log("aRigStudio: " + text)


def show(title, text):
    unreal.log("aRigStudio: " + text) if title.startswith("Done") else unreal.log_warning("aRigStudio: " + text)
    unreal.EditorDialog.show_message(title, text, unreal.AppMsgType.OK)


def get(thing, name):
    return thing.get_editor_property(name)


def put(thing, **values):
    for name, value in values.items():
        thing.set_editor_property(name, value)


def plain(name):
    return re.sub(r"[^a-z0-9]", "", str(name).lower())


def match_slots(mesh, slots):
    """Pairs the mesh's material slots with the GLB's materials by name: {slot index: Slot}."""
    exact = {s.name: s for s in slots}
    loose = {plain(s.name): s for s in slots}
    result = {}
    for index, slot in enumerate(get(mesh, slots_of(mesh))):
        names = [str(get(slot, "material_slot_name")), str(get(slot, "imported_material_slot_name"))]
        current = get(slot, "material_interface")
        if current:
            own = current.get_name()
            names += [own, re.sub(r"^(MI|M|MAT)_", "", own)]
        found = next((exact[n] for n in names if n in exact), None)
        found = found or next((loose[plain(n)] for n in names if plain(n) in loose), None)
        if found:
            result[index] = found
    return result


def import_paths(mesh):
    """The files Unreal remembers importing this mesh from."""
    data = get(mesh, "asset_import_data")
    if not data:
        return []
    paths = []
    # Meshes imported through Interchange, Unreal's importer for GLB, answer to the first two.
    for ask in ("script_extract_filenames", "script_get_first_filename", "extract_filenames", "get_first_filename"):
        if hasattr(data, ask):
            answer = getattr(data, ask)()
            paths += [answer] if isinstance(answer, str) else [str(p) for p in answer]
    return list(dict.fromkeys(p for p in paths if p))


def kit_folder(mesh):
    here = globals().get("__file__")
    tries = [KIT_FOLDER, os.path.dirname(os.path.abspath(here)) if here else ""]
    # aRigStudio saves the kit in a folder beside the GLB.
    for path in import_paths(mesh):
        beside = os.path.dirname(path)
        if os.path.isdir(beside):
            tries += [os.path.join(beside, n) for n in sorted(os.listdir(beside)) if n.startswith("aRigStudio anime look (Unreal")]
    for folder in tries:
        if folder and os.path.isfile(os.path.join(folder, SHADER_FILE)):
            return folder
    raise KitError("The file " + SHADER_FILE + " has to be in the same folder as this script.\n\n"
                   "If it is, open the script in a text editor and fill in KIT_FOLDER near the top.")


def find_glb(mesh, kit):
    if GLB_PATH:
        if not os.path.isfile(GLB_PATH):
            raise KitError("GLB_PATH at the top of the script names a file that is not there:\n" + GLB_PATH)
        return Glb(GLB_PATH)
    known = import_paths(mesh)
    for path in known:
        if path.lower().endswith(".glb") and os.path.isfile(path):
            return Glb(path)
    # The file was moved. The kit is saved beside the GLB, so look there for one that fits.
    beside, fits = os.path.dirname(kit), []
    for name in sorted(os.listdir(beside)):
        if name.lower().endswith(".glb"):
            try:
                glb = Glb(os.path.join(beside, name))
            except (KitError, ValueError, KeyError, OSError, struct.error):
                continue
            if len(match_slots(mesh, glb.slots())) == len(get(mesh, slots_of(mesh))):
                fits.append(glb)
    if len(fits) == 1:
        say("using " + fits[0].path)
        return fits[0]
    raise KitError("The GLB file this character came from was not found" +
                   (":\n" + known[0] if known else ".") +
                   "\n\nPut it back there, or open this script in a text editor and fill in GLB_PATH near the top.")


# ---------------------------------------------------------------------------------------------
# Unreal: making the assets.
# ---------------------------------------------------------------------------------------------

def look_folder(mesh):
    """Where everything the script makes for a mesh goes."""
    package = mesh.get_path_name().split(".")[0]
    return package + "_AnimeLook"


def asset_name(text):
    return re.sub(r"[^A-Za-z0-9_]+", "_", text).strip("_") or "Part"


def digest(*parts):
    h = hashlib.sha1()
    for p in parts:
        h.update(p if isinstance(p, bytes) else json.dumps(p, sort_keys=True).encode("utf-8"))
        h.update(b"\0")
    return h.hexdigest()


class Builder:
    def __init__(self, folder, shader):
        self.folder, self.shader = folder, shader
        self.made = []
        self.temp = tempfile.mkdtemp(prefix="arig_look_")
        # A material built on something that has just been made anew has to be built anew too.
        self.fresh = False

    def existing(self, name, kind):
        path = self.folder + "/" + name
        found = assets.load_asset(path) if assets.does_asset_exist(path) else None
        if found and not isinstance(found, kind):
            raise KitError("There is something else in the way at " + path + ".\nRename or delete it, then run this again.")
        return found

    def create(self, name, kind, factory):
        """The asset with this name and whether it is new."""
        found = self.existing(name, kind)
        if found:
            self.made.append(found)
            return found, False
        asset = unreal.AssetToolsHelpers.get_asset_tools().create_asset(name, self.folder, kind, factory)
        if not asset:
            raise KitError("Unreal could not make " + self.folder + "/" + name + ".")
        self.made.append(asset)
        return asset, True

    def texture(self, name, data, ending, **settings):
        source = digest(data, {k: str(v) for k, v in settings.items()})
        found = self.existing(name, unreal.Texture2D)
        if found and assets.get_metadata_tag(found, TAG_SOURCE) == source:
            self.made.append(found)
            return found
        # Interchange names the asset after the file and ignores destination_name, so both agree.
        path = os.path.join(self.temp, name + ending)
        with open(path, "wb") as f:
            f.write(data)
        task = unreal.AssetImportTask()
        put(task, filename=path, destination_path=self.folder, destination_name=name,
            automated=True, replace_existing=True, save=False)
        unreal.AssetToolsHelpers.get_asset_tools().import_asset_tasks([task])
        texture = self.existing(name, unreal.Texture2D)
        if not texture:
            raise KitError("Unreal could not import the picture " + name + ".")
        self.fresh = self.fresh or not found
        # Virtual textures would need another kind of sampler; a project may turn them on for all.
        put(texture, virtual_texture_streaming=False, **settings)
        assets.set_metadata_tag(texture, TAG_SOURCE, source)
        self.made.append(texture)
        return texture

    def settings(self, numbers, vectors):
        """Makes or updates the settings asset. What you changed by hand stays; everything else
        follows the GLB."""
        asset, new = self.create(SETTINGS_NAME, unreal.MaterialParameterCollection, unreal.MaterialParameterCollectionFactoryNew())
        self.fresh = self.fresh or new
        try:
            before = json.loads(assets.get_metadata_tag(asset, TAG_WRITTEN) or "{}")
        except ValueError:
            before = {}

        def update(prop, kind, wanted, read, write):
            present = {str(get(p, "parameter_name")): p for p in get(asset, prop)}
            result, changed = [], False
            for name, value in wanted.items():
                p = present.get(name)
                if p is None:
                    p = kind()
                    put(p, parameter_name=name, default_value=write(value))
                    changed = True
                else:
                    now, old = read(get(p, "default_value")), before.get(name)
                    yours = old is not None and any(abs(a - b) > 1e-4 for a, b in zip(now, old))
                    if not yours and any(abs(a - b) > 1e-6 for a, b in zip(now, read(write(value)))):
                        put(p, default_value=write(value))
                        changed = True
                result.append(p)
            if changed:
                put(asset, **{prop: result})

        update("scalar_parameters", unreal.CollectionScalarParameter, numbers, lambda v: [v], float)
        update("vector_parameters", unreal.CollectionVectorParameter, vectors,
               lambda c: [c.r, c.g, c.b, c.a], lambda v: unreal.LinearColor(*v))
        written = {**{k: [v] for k, v in numbers.items()}, **vectors}
        assets.set_metadata_tag(asset, TAG_WRITTEN, json.dumps(written))
        return asset

    def material(self, name, blend, two_sided, ink, settings, table, picture):
        """A master material. It is only rebuilt when this script or the shader changed."""
        asset, new = self.create(name, unreal.Material, unreal.MaterialFactoryNew())
        recipe = [SHADE_CODE, INK_CODE, INK_MASK_CODE, INK_GROW_CODE, CUT_CODE, FADE_CODE, SHADE_INPUTS]
        source = digest(self.shader, recipe, blend, two_sided, ink)
        if not new and not self.fresh and assets.get_metadata_tag(asset, TAG_SOURCE) == source:
            return asset
        say("building " + name)
        # Cleared first, so that an interrupted build is not taken for a finished one.
        assets.set_metadata_tag(asset, TAG_SOURCE, "")
        materials.delete_all_material_expressions(asset)
        put(asset, material_domain=unreal.MaterialDomain.MD_SURFACE, shading_model=unreal.MaterialShadingModel.MSM_UNLIT,
            blend_mode={"OPAQUE": unreal.BlendMode.BLEND_OPAQUE, "MASK": unreal.BlendMode.BLEND_MASKED,
                        "BLEND": unreal.BlendMode.BLEND_TRANSLUCENT}[blend],
            two_sided=two_sided, opacity_mask_clip_value=.5,
            used_with_skeletal_mesh=True, used_with_morph_targets=True)
        Graph(asset, self.shader, settings, table, picture).build(blend, ink)
        try:
            errors = materials.recompile_material(asset)
        except Exception as problem:  # newer versions raise one when the editor runs without a renderer
            errors = [str(problem)]
        # Unreal before 5.8 does not report errors here; they are in its Output Log.
        if errors:
            raise KitError("Unreal could not compile " + name + ". Your character was not changed. "
                           "Please send this to the makers of aRigStudio:\n\n" + "\n".join(str(e) for e in errors)[:1500])
        assets.set_metadata_tag(asset, TAG_SOURCE, source)
        return asset

    def instance(self, name, parent, pictures, numbers, tint):
        asset, _ = self.create(name, unreal.MaterialInstanceConstant, unreal.MaterialInstanceConstantFactoryNew())
        materials.set_material_instance_parent(asset, parent)
        for key, value in pictures.items():
            materials.set_material_instance_texture_parameter_value(asset, key, value)
        for key, value in numbers.items():
            materials.set_material_instance_scalar_parameter_value(asset, key, value)
        materials.set_material_instance_vector_parameter_value(asset, "BaseTint", unreal.LinearColor(*tint))
        materials.update_material_instance(asset)
        return asset


class Graph:
    """Lays out the nodes of one master material. Each kind of input is made once and shared."""

    def __init__(self, material, shader, settings, table, picture):
        self.material, self.shader = material, shader
        self.collection, self.table, self.picture = settings, table, picture
        self.nodes, self.count = {}, 0

    def node(self, kind, **values):
        node = materials.create_material_expression(self.material, kind, -900 - 260 * (self.count % 3), 110 * (self.count // 3) - 400)
        self.count += 1
        put(node, **values)
        return node

    def wire(self, source, target, pin=""):
        node, output = source
        if not materials.connect_material_expressions(node, output, target, pin):
            raise KitError("Unreal refused a connection inside a material (" + (pin or "input") + "). "
                           "This version of Unreal may be too new or too old for this script.")

    def to_view(self, source):
        node = self.node(unreal.MaterialExpressionTransform,
                         transform_source_type=unreal.MaterialVectorCoordTransformSource.TRANSFORMSOURCE_WORLD,
                         transform_type=unreal.MaterialVectorCoordTransform.TRANSFORM_VIEW)
        self.wire(source, node)
        return node, ""

    def source(self, name):
        """The node and output that feed the Custom node input with this name."""
        if name not in self.nodes:
            self.nodes[name] = self.make(name)
        return self.nodes[name]

    def make(self, name):
        u = unreal
        if name == "LookTable":
            return self.node(u.MaterialExpressionTextureObjectParameter, parameter_name=name, texture=self.table,
                             sampler_type=u.MaterialSamplerType.SAMPLERTYPE_LINEAR_COLOR), ""
        if name in ("BaseColor", "Alpha"):
            if "picture" not in self.nodes:
                self.nodes["picture"] = self.node(u.MaterialExpressionTextureSampleParameter2D, parameter_name="BaseTexture",
                                                  texture=self.picture, sampler_type=u.MaterialSamplerType.SAMPLERTYPE_COLOR)
                self.wire(self.source("UV"), self.nodes["picture"])
            return self.nodes["picture"], "RGB" if name == "BaseColor" else "A"
        if name in ("UV", "RowUV"):
            return self.node(u.MaterialExpressionTextureCoordinate, coordinate_index=0 if name == "UV" else 1), ""
        if name == "BaseTint":
            return self.node(u.MaterialExpressionVectorParameter, parameter_name=name, default_value=u.LinearColor(1, 1, 1, 1)), ""
        if name in ("BaseAlpha", "AlphaCutoff", "RowFromMaterial", "MaterialRow"):
            default = {"BaseAlpha": 1.0, "AlphaCutoff": .5}.get(name, 0.0)
            return self.node(u.MaterialExpressionScalarParameter, parameter_name=name, default_value=default), ""
        if name == "NormalInWorld":
            return self.node(u.MaterialExpressionVertexNormalWS), ""
        if name == "NormalInView":
            return self.to_view(self.source("NormalInWorld"))
        if name == "ToCameraInView":
            return self.to_view((self.node(u.MaterialExpressionCameraVectorWS), ""))
        if name == "SunInWorld":
            return self.node(u.MaterialExpressionSkyAtmosphereLightDirection, light_index=0), ""
        if name == "SunInView":
            return self.to_view(self.source("SunInWorld"))
        if name == "FromCameraInView":
            return self.to_view((self.node(u.MaterialExpressionWorldPosition, world_position_shader_offset=
                                           u.WorldPositionIncludedOffsets.WPT_CAMERA_RELATIVE_NO_OFFSETS), ""))
        if name == "TanHalfFov":
            return self.node(u.MaterialExpressionViewProperty,
                             property_=u.MaterialExposedViewProperty.MEVP_TAN_HALF_FIELD_OF_VIEW), ""
        if name == "FacingSign":
            return self.node(u.MaterialExpressionTwoSidedSign), ""
        if name == "Exposure":
            return self.node(u.MaterialExpressionEyeAdaptation), ""
        # Everything else is one of the shared settings. The collection has to be set first: the
        # node looks the parameter up in it when its name is set.
        return self.node(u.MaterialExpressionCollectionParameter, collection=self.collection, parameter_name=name), ""

    def custom(self, title, code, inputs, size, target, y):
        node = materials.create_material_expression(self.material, unreal.MaterialExpressionCustom, -420, y)
        pins = []
        for name in inputs:
            pin = unreal.CustomInput()
            put(pin, input_name=name)
            pins.append(pin)
        put(node, description=title, inputs=pins, code=node_code(self.shader, code),
            output_type=unreal.CustomMaterialOutputType.CMOT_FLOAT3 if size == 3 else unreal.CustomMaterialOutputType.CMOT_FLOAT1)
        for name in inputs:
            self.wire(self.source(name), node, name)
        if not materials.connect_material_property(node, "", target):
            raise KitError("Unreal refused to connect " + title + " to the material.")

    def build(self, blend, ink):
        p = unreal.MaterialProperty
        if ink:
            self.custom("aRig ink colour", INK_CODE, INK_INPUTS, 3, p.MP_EMISSIVE_COLOR, 0)
            self.custom("aRig ink inside only", INK_MASK_CODE, INK_MASK_INPUTS, 1, p.MP_OPACITY_MASK, 400)
            self.custom("aRig ink width", INK_GROW_CODE, INK_GROW_INPUTS, 3, p.MP_WORLD_POSITION_OFFSET, 800)
            return
        self.custom("aRig anime shading", SHADE_CODE, SHADE_INPUTS, 3, p.MP_EMISSIVE_COLOR, 0)
        if blend == "MASK":
            self.custom("aRig cut-out", CUT_CODE, CUT_INPUTS, 1, p.MP_OPACITY_MASK, 800)
        elif blend == "BLEND":
            self.custom("aRig see-through", FADE_CODE, FADE_INPUTS, 1, p.MP_OPACITY, 800)


# ---------------------------------------------------------------------------------------------
# Unreal: putting the look on the mesh, and taking it off again.
# ---------------------------------------------------------------------------------------------

def slot_keys(slots):
    """A name for each slot that survives a new import: its slot name, numbered if it repeats."""
    seen, keys = {}, []
    for s in slots:
        name = str(get(s, "material_slot_name"))
        seen[name] = seen.get(name, 0) + 1
        keys.append(name if seen[name] == 1 else "%s#%d" % (name, seen[name]))
    return keys


def overlay_per_slot(slots):
    """Unreal 5.6 and newer can give each slot its own overlay material."""
    try:
        get(slots[0], "overlay_material_interface")
        return True
    except Exception:
        return False


def slots_of(mesh):
    """The property with the material slots. An object bound to no bone comes in as a Static Mesh."""
    return "static_materials" if isinstance(mesh, unreal.StaticMesh) else "materials"


def overlay_of(mesh):
    return mesh.get_overlay_material() if hasattr(mesh, "get_overlay_material") else None


def path_of(asset):
    return asset.get_path_name() if asset else ""


def originals(folder):
    """What the mesh wore before the first run, as remember() noted it."""
    path = folder + "/" + TABLE_NAME
    table = assets.load_asset(path) if assets.does_asset_exist(path) else None
    try:
        return json.loads((assets.get_metadata_tag(table, TAG_ORIGINALS) if table else "") or "{}")
    except ValueError:
        return {}


def remember(mesh, folder, table, earlier):
    """Notes what the mesh wears now, for remove_anime_look.py. What the script itself put
    there on an earlier run is not worth remembering."""
    kept = dict(earlier)
    slots = get(mesh, slots_of(mesh))
    each = overlay_per_slot(slots)

    def note(key, asset):
        path = path_of(asset)
        if not path.startswith(folder + "/"):
            kept[key] = path
    for key, s in zip(slot_keys(slots), slots):
        note("material:" + key, get(s, "material_interface"))
        if each:
            note("overlay:" + key, get(s, "overlay_material_interface"))
    note("mesh overlay", overlay_of(mesh))
    assets.set_metadata_tag(table, TAG_ORIGINALS, json.dumps(kept))


def dress(mesh, slots, whole_overlay):
    """Writes the slots back. The structs are the mesh's own, changed in place, so the names that
    a new import is matched by stay as they were."""
    with unreal.ScopedEditorTransaction("aRigStudio anime look"):
        put(mesh, **{slots_of(mesh): slots})
        if hasattr(mesh, "set_overlay_material"):
            mesh.set_overlay_material(whole_overlay)


def apply_to(mesh):
    kit = kit_folder(mesh)
    with open(os.path.join(kit, SHADER_FILE), "r", encoding="utf-8") as f:
        shader = f.read()
    glb = find_glb(mesh, kit)
    wanted = match_slots(mesh, glb.slots())
    if not wanted:
        raise KitError("None of the materials on this mesh have a name from the GLB:\n" + glb.path +
                       "\n\nCheck that you selected the right character, and that its material slots were not renamed.")
    folder = look_folder(mesh)
    assets.make_directory(folder)
    b = Builder(folder, shader)
    try:
        u = unreal
        # Read first: importing the table again may wipe the note it carries.
        earlier = originals(folder)
        # The numbers in the table must arrive untouched: no sRGB, no compression, no blending.
        table = b.texture(TABLE_NAME, table_tga(glb), ".tga", srgb=False,
                          compression_settings=u.TextureCompressionSettings.TC_VECTOR_DISPLACEMENTMAP,
                          mip_gen_settings=u.TextureMipGenSettings.TMGS_NO_MIPMAPS, filter=u.TextureFilter.TF_NEAREST,
                          address_x=u.TextureAddress.TA_CLAMP, address_y=u.TextureAddress.TA_CLAMP, never_stream=True)
        # Put back at once, in case something after this goes wrong.
        assets.set_metadata_tag(table, TAG_ORIGINALS, json.dumps(earlier))
        picture_settings = dict(srgb=True, compression_settings=u.TextureCompressionSettings.TC_BC7)
        white = b.texture("T_White", make_png(4, 4, b"\xff" * 64), ".png", **picture_settings)

        # Every slot's own name in the asset names, made different where two would be the same.
        parts, names = list(dict.fromkeys(wanted.values())), {}
        for part in parts:
            name, n = asset_name(part.name), 2
            while name.lower() in (v.lower() for v in names.values()):
                name, n = "%s_%d" % (asset_name(part.name), n), n + 1
            names[part] = name
        pictures = {}
        for part in parts:
            if part.texture is None:
                pictures[part] = white
                continue
            data, ending, (repeat_x, repeat_y) = glb.image(part.texture)
            wrap = lambda repeats: u.TextureAddress.TA_WRAP if repeats else u.TextureAddress.TA_CLAMP
            pictures[part] = b.texture("T_" + names[part], data, ending, address_x=wrap(repeat_x), address_y=wrap(repeat_y), **picture_settings)

        settings = b.settings(*look_settings(glb))
        slots = get(mesh, slots_of(mesh))
        each = overlay_per_slot(slots)
        masters = {}

        def master(blend, two_sided, ink=False):
            key = (blend, two_sided, ink)
            if key not in masters:
                name = "M_AnimeInk" if ink else "M_Anime_" + {"OPAQUE": "Solid", "MASK": "Cutout", "BLEND": "SeeThrough"}[blend] + ("_TwoSided" if two_sided else "")
                masters[key] = b.material(name, blend, two_sided, ink, settings, table, white)
            return masters[key]

        faces, inks = {}, {}
        for part in parts:
            row = {"RowFromMaterial": 0.0 if part.from_mesh else 1.0, "MaterialRow": float(part.row)}
            images = {"LookTable": table, "BaseTexture": pictures[part]}
            faces[part] = b.instance("MI_" + names[part], master(part.blend, part.two_sided), images,
                                     {**row, "BaseAlpha": part.factor[3], "AlphaCutoff": part.cutoff}, part.factor)
            # Ink behind a see-through part would show through it.
            if each and part.inked and part.blend != "BLEND":
                inks[part] = b.instance("MI_Ink_" + names[part], master("MASK", True, ink=True), images,
                                        {**row, "BaseAlpha": part.factor[3], "AlphaCutoff": part.cutoff if part.blend == "MASK" else -1.0}, part.factor)
        whole = None
        if not each and hasattr(mesh, "set_overlay_material") and any(p.inked for p in parts):
            # One ink for the whole mesh cannot know each part's picture, so it uses a pale colour.
            # The mesh's own rows still say which parts are inked.
            whole = b.instance("MI_Ink", master("MASK", True, ink=True), {"LookTable": table, "BaseTexture": white},
                               {"RowFromMaterial": 0.0, "MaterialRow": 0.0, "BaseAlpha": 1.0, "AlphaCutoff": -1.0}, [.6, .6, .6, 1])

        # Everything exists and compiled. Only now is the mesh touched.
        remember(mesh, folder, table, earlier)
        for index, s in enumerate(slots):
            part = wanted.get(index)
            if part:
                put(s, material_interface=faces[part])
                if each:
                    put(s, overlay_material_interface=inks.get(part))
            slots[index] = s
        dress(mesh, slots, whole if whole else other_overlay(mesh, folder))
        for asset in b.made:
            assets.save_loaded_asset(asset)
        assets.save_loaded_asset(mesh)
    finally:
        shutil.rmtree(b.temp, ignore_errors=True)
    skipped = [k for i, k in enumerate(slot_keys(slots)) if i not in wanted]
    text = "%s: %d of %d materials now use the anime look." % (mesh.get_name(), len(wanted), len(slots))
    if skipped:
        text += "\nLeft as they were, because the GLB has no anime look for them: " + ", ".join(skipped)
    return text + "\nBrightness, sun and outline settings: " + folder + "/" + SETTINGS_NAME


def other_overlay(mesh, folder):
    """The mesh's own overlay material, unless an earlier run put it there."""
    now = overlay_of(mesh)
    return None if path_of(now).startswith(folder + "/") else now


def remove_from(mesh):
    """Gives the mesh back the materials it had before."""
    folder = look_folder(mesh)
    kept = originals(folder)
    if not kept:
        raise KitError(mesh.get_name() + " does not have the anime look, or its folder " + folder + " is gone.\n\n"
                       "If its materials are missing, import the GLB again.")
    slots, lost = get(mesh, slots_of(mesh)), []

    def before(key):
        path = kept.get(key, "")
        found = assets.load_asset(path) if path and assets.does_asset_exist(path) else None
        if path and not found:
            lost.append(path)
        return found
    each = overlay_per_slot(slots)
    for index, (key, s) in enumerate(zip(slot_keys(slots), slots)):
        if path_of(get(s, "material_interface")).startswith(folder + "/"):
            put(s, material_interface=before("material:" + key))
        if each and path_of(get(s, "overlay_material_interface")).startswith(folder + "/"):
            put(s, overlay_material_interface=before("overlay:" + key))
        slots[index] = s
    now = overlay_of(mesh)
    dress(mesh, slots, before("mesh overlay") if path_of(now).startswith(folder + "/") else now)
    assets.save_loaded_asset(mesh)
    text = mesh.get_name() + " has its earlier materials back. You can delete the folder " + folder + "."
    if lost:
        text += "\nThese no longer exist, so their slots are empty: " + ", ".join(lost)
    return text


def run(work, title):
    """Does the work for every selected mesh and shows one message at the end."""
    done, failed = [], []
    try:
        meshes = [a for a in unreal.EditorUtilityLibrary.get_selected_assets() if isinstance(a, (unreal.SkeletalMesh, unreal.StaticMesh))]
        if not meshes:
            raise KitError("Select your character's Skeletal Mesh in the Content Browser first, then run this again.\n\n"
                           "It is the one with the pink line under its picture. "
                           "It has to be selected in the Content Browser, not in the level.")
        with unreal.ScopedSlowTask(len(meshes), title) as progress:
            progress.make_dialog(False)
            for mesh in meshes:
                progress.enter_progress_frame(1, title + ": " + mesh.get_name())
                try:
                    done.append(work(mesh))
                except KitError as problem:
                    failed.append(mesh.get_name() + ": " + str(problem))
                except Exception as problem:
                    unreal.log_error(traceback.format_exc())
                    failed.append(mesh.get_name() + ": something unexpected went wrong (%s). The Output Log "
                                  "has the details; please send them to the makers of aRigStudio." % problem)
    except KitError as problem:
        failed.append(str(problem))
    show("Done" if not failed else "aRigStudio anime look", "\n\n".join(done + failed))


# remove_anime_look.py loads this file under this name to use its functions, not to run it.
if __name__ != "arig_apply_anime_look":
    run(apply_to, "Applying the anime look")
