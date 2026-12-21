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
3. On a Mac, `/Applications/Blender.app`; on Linux, `~/.local/blender/blender` (where `scripts/get-blender.sh` puts it) or `/opt/blender/blender`; anywhere, a `blender` program on the PATH.

If none is found, the `build-prop` instruction says so in plain words and nothing else is affected.

## In the cloud

A cloud session starts on a fresh Linux machine with no Blender. Run this once per session:

```sh
sh scripts/get-blender.sh
```

It downloads Blender 5.2.6 LTS from blender.org, checks it against Blender's published checksums,
unpacks it into `~/.local/blender` and adds any missing system libraries. The session's network
settings must allow download.blender.org.

Cloud machines have no graphics card, so EEVEE cannot draw the sheet there. aRigStudio notices
and draws it again with Cycles on the processor, which looks nearly the same and takes about half
a minute more. `ARIGSTUDIO_RENDERER=cycles` (or `eevee`) picks one by hand.

## Scripts

| Script | What it does |
| --- | --- |
| `build_prop.py` | Builds a prop recipe (`props/*.json`, see `props/README.md`), saves a GLB, and renders eight views that aRigStudio lays out as a turnaround sheet. |

aRigStudio runs a script like this; you can run it by hand the same way:

```powershell
& "C:\Program Files\Blender Foundation\Blender 5.2\blender.exe" --background --factory-startup --python-exit-code 3 --python Blender\build_prop.py -- --recipe props\motel-ice-machine.json --glb out\ice.glb --views out\views --report out\report.json
```

A mistake in the recipe is printed on a line starting `ARIG-ERROR:`, which aRigStudio shows as
its message. Any other failure leaves Blender's last lines in the message.

## Licence

These scripts run inside Blender, so, like Blender, they are licensed under the **GNU GPL,
version 3 or later** (`COPYING.txt`). This applies to the files in this folder only. Do not copy
Blender's own source code anywhere in this repository. What the scripts build from your recipes
(GLB files and pictures) is yours.
