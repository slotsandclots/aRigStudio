# Blender scripts

aRigStudio uses Blender as a back end for props, and later for cloth, UVs, baking and terrain
(`Docs/DesignPlan.md`, "Props, worlds and Blender"). Blender is not part of aRigStudio: you
install it yourself from [blender.org](https://www.blender.org/download/), and aRigStudio starts
it with no window when a feature needs it. Characters never need it.

## Which Blender

Blender 4.2 or newer. The project is tested with **Blender 5.2 LTS**. aRigStudio looks for it in
this order:

1. The `ARIGSTUDIO_BLENDER` setting (an environment variable), if it is set, pointing at `blender.exe`.
2. The newest `C:\Program Files\Blender Foundation\Blender x.y\blender.exe`, then a per-user or Steam install.
3. On a Mac, `/Applications/Blender.app`; anywhere, a `blender` program on the PATH.

If none is found, the `build-prop` instruction says so in plain words and nothing else is affected.

## Scripts

| Script | What it does |
| --- | --- |
| `build_prop.py` | Builds a prop recipe (`props/*.json`, see `props/README.md`), saves a GLB, and renders eight views that aRigStudio lays out as a turnaround sheet. |
| `build_place.py` | Builds a whole place (`places/*.json`, see `places/README.md`) from the plan aRigStudio works out. |
| `collision.py` | Works out simple collision shapes for the two above. |
| `check_collision.py` | Checks those shapes on test props. Run it after changing `collision.py`. |
| `blender_from_pip.py` | Stands in for the Blender program on a Linux or Mac machine that has only Blender's Python module. |
| `drape_cape.py` | Simulates a cape pinned across the upper back using Blender Cloth. |

Recipes with settings (`"aRigStudio prop 2"`, see `props/README.md`) reach the script with their
formulas already worked out, so it only ever reads plain numbers. Build those through aRigStudio.
The script shows newer recipes at a lower exposure, so colours on their sheets look closer to
the ones written in the recipe. Older recipes keep their brighter pictures.

aRigStudio runs a script like this; you can run it by hand the same way:

```powershell
& "C:\Program Files\Blender Foundation\Blender 5.2\blender.exe" --background --factory-startup --python-exit-code 3 --python Blender\build_prop.py -- --recipe props\motel-ice-machine.json --glb out\ice.glb --views out\views --report out\report.json
```

A mistake in the recipe is printed on a line starting `ARIG-ERROR:`, which aRigStudio shows as
its message. Any other failure leaves Blender's last lines in the message.

## Cape motion

Run the simulation with two file paths after `--`.

```powershell
& "C:\Program Files\Blender Foundation\Blender 5.2\blender.exe" --background --factory-startup --python-exit-code 3 --python Blender\drape_cape.py -- input.json output.json
```

This example holds the cape still for one sample. For motion, supply one entry per frame at 24 fps.

```json
{"frames":[[0,1.35,-0.12,0,0,0,1]],"width":0.3,"length":0.29,"cols":9,"rows":13}
```

Each entry gives the world position of the top seam's centre on the back, followed by its
rotation as a quaternion in `qx, qy, qz, qw` order. Studio uses metres, with Y up and Z forward.
The cape starts flared slightly backwards. Blender holds the first pose for 24 extra frames
to let gravity settle the fabric against a rounded torso that follows the back.

Fast moves need more, and aRigStudio always sends it. All of it is optional.

| Entry | Meaning |
| --- | --- |
| `steps` | Samples per frame, 1 to 16. The cloth still moves at its 24 fps speed. |
| `path` | With more than one step: back positions at every step, `(frames - 1) × steps + 1` of them. |
| `body` | The moving body the cape must stay outside of. |

`body` is a set of closed shapes measured on the character: `points` and `faces` in the unposed
character, four `joints` and `weights` for each point, and `moves`. A move holds twelve numbers for
each joint, the first three columns of its four by four matrix, row by row. The first `lead` moves
bring the arms from the unposed character to the first pose while the fabric settles. After them
comes one move for each back position in the path. Hair, skirts and loose accessories are left out,
so the fabric can still pass through those.

The output's `frames` array has one entry per input sample, excluding warmup. Each entry contains
`rows × cols` points in `[x,y,z]` order relative to that sample's back position and rotation.
Rows run from the pinned seam to the hem. Each row starts on the negative X side and runs
towards positive X. The top row stays identical across samples.

## Licence

These scripts run inside Blender, so, like Blender, they are licensed under the **GNU GPL,
version 3 or later** (`COPYING.txt`). This applies to the files in this folder only. Do not copy
Blender's own source code anywhere in this repository. What the scripts build from your recipes
(GLB files and pictures) is yours.
