# Wren: test character

Wren is an original, rig-ready character made for testing aRigStudio. She is an adult in everyday
clothes: an oatmeal sweater, olive trousers and white canvas sneakers, with an auburn bob and green
eyes. Everything is built from simple shapes by `build_wren.py`, so running it again gives the same
model. No outside art, scans or existing characters were used. The anime figure style reference was
used for general look only.

![Wren turnaround](wren_preview.png)

![Wren face](wren_preview_face.png)

## Files

| File | What it is |
| --- | --- |
| `wren.glb` | glTF 2.0 binary: mesh, 16 flat-colour materials, 23-joint skeleton and skin weights |
| `wren.obj`, `wren.mtl` | The same mesh at rest, for **Import OBJ** in the editor (geometry only) |
| `wren_preview.png` | Front, three-quarter, back, a test pose driven by the skeleton, and the left forearm's skin weights |
| `wren_preview_face.png` | Close-up of the head |
| `build_wren.py` | The script that makes all of the above |

## Specs

- About 32,000 vertices and 61,000 triangles, 1.68 m tall including hair.
- Metres, Y up, faces +Z, +X is her left, T-pose. Same conventions as the built-in characters.
- Joints: the same 23 names and hierarchy as `Studio/Characters/*.glb` (`root`, `hips`, `spine`,
  `chest`, `upperChest`, `neck`, `head`, then shoulders, arms, hands, legs, feet and toes on each side).
  Joint nodes carry translation only, as the editor's GLB reader expects.
- Up to 4 joint weights per vertex. `JOINTS_0` unsigned short, `WEIGHTS_0` float, indices unsigned int,
  one primitive per material, material names follow the built-in pattern (`skin`, `hair`, `top`,
  `bottom`, `shoes`, `face_*`).
- Clothing is layered properly: body surfaces hidden under the clothes are removed, so clothing edges
  are clean and no triangles are wasted.
- Passes the Khronos glTF Validator with 0 errors, 0 warnings, 0 infos and 0 hints.

## Using it in the editor

- **Import OBJ**: choose `wren.obj`. It comes in as one mesh. Add or pick joints in Rig and bind with
  automatic weights to test the editor's own binding.
- **As a built-in starter**: Wren is the fourth starter character in the editor, next to Mira, Nova
  and Aria. The editor embeds its own copy, `Studio/Characters/wren.glb`. After rebuilding Wren, copy
  the new `wren.glb` over that file so the editor picks it up, and keep the 23 standard joint names
  (extra joints such as fingers can be added after them).
- **Game engines**: `wren.glb` imports as a standard skinned glTF in Unity (glTFast or UniGLTF), Unreal
  (glTF importer) and Blender.

## Rebuilding

```
pip install -r requirements.txt
python build_wren.py            # writes next to the script
python build_wren.py some/folder
```

It takes about 2 to 3 minutes. `WREN_STEP` and `WREN_HAIR_STEP` (metres) change the meshing detail
for quick drafts, for example `WREN_STEP=0.007 WREN_HAIR_STEP=0.004`.

## Licence

Original work made for aRigStudio. No third-party content.
