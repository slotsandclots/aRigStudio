# Resource index: aRigStudio

A one-page cheat sheet. Check it before building anything new, and read only the one to three entries that fit the task.

This is a baseline, not a cage. If an entry is outdated or weak, or you know a better approach or open-source tool, do not force the local file. Pitch the upgrade to the user in plain English first, then write code.

The external links come from a public list of free game-dev resources (offsyntax on X, 19 Dec 2026). The licence notes are that list's claims and have not been checked here. Confirm the licence on the site itself before anything is copied into this repository, and follow the asset rules in CLAUDE.md.

## Inside this project

| Task | Read this |
| --- | --- |
| Build, run or test the editor | `Studio/README.md`, `scripts/check.ps1` |
| Explain the editor to the user | `Studio/Quick start.txt`, `README.md` |
| Overall direction and planned features | `Docs/DesignPlan.md` |
| Change a character from written instructions and get pictures | `Docs/NoMouseMode.md`, samples in `Docs/examples/` |
| Check exports open correctly in Unity or Unreal | `Docs/ImportTests.md` |
| Embedded character files and their licence | `Studio/Characters/`, `Studio/Characters/LICENSE-NOTE.md` |
| Where the base character came from | `vendor/vroid-base-female/` |
| Original character recipes (reference only) | `characters/*.json`, `exports/` |
| Test characters and art | `art/test-characters/` |

## Outside references

### Rigging and animation (reference only)

The user decided on 20 Dec 2026 not to adopt these tools in aRigStudio. They are listed for comparison and ideas. Ask before installing, bundling or copying from any of them.

| Task | Resource | Licence (as claimed) |
| --- | --- | --- |
| Compare automatic skeleton fitting and skin weights | SkinTokens: https://github.com/VAST-AI-Research/SkinTokens | MIT |
| Compare auto-rig and animation export in a browser | Mesh2Motion: https://mesh2motion.org/ | MIT code, CC0 assets |
| Quality yardstick for finger weights | AccuRIG: https://actorcore.reallusion.com/auto-rig | Freeware |
| Quality yardstick for biped rigs, sample motion | Mixamo: https://www.mixamo.com/ | Free account, closed source |
| Ready-made hand poses and animations in glTF | Handcraft: https://kevintngo.github.io/handcraft/ | MIT |
| Browser character, hair and cloth editor to compare with | Humanoit: https://github.com/azakhary/humanoit | MIT code, separate asset terms |

### Models, materials and export

| Task | Resource | Licence (as claimed) |
| --- | --- | --- |
| Shrink, tidy or inspect GLB exports | glTF-Transform: https://gltf-transform.dev/ | MIT |
| Test meshes to import | Open Source 3D Assets: https://github.com/ToxSam/open-source-3D-assets | CC0 registry, check per pack |
| Test props and simple kits | Kenney: https://kenney.nl/assets | CC0 |
| Skin, cloth and hair surface textures, studio lighting | Poly Haven: https://polyhaven.com/ , ambientCG: https://ambientcg.com/ | CC0 |
| Low-poly modelling reference with glTF export | Blockbench: https://blockbench.net/ | GPL |
| Node-based material authoring reference | Material Maker: https://www.materialmaker.org/ | MIT |
| Debug a drawing or shading problem frame by frame | RenderDoc: https://renderdoc.org/ | MIT |

### Editor look and feel

| Task | Resource |
| --- | --- |
| Icons for tools and buttons (credit required, CC BY 3.0) | Game-icons.net: https://game-icons.net/ |
| Colour palettes | Lospec: https://lospec.com/ |
| Accessibility checklist | Game Accessibility Guidelines: https://gameaccessibilityguidelines.com/ |

### Code structure and maths

| Task | Resource |
| --- | --- |
| How to organise editor and engine code | Game Programming Patterns: https://gameprogrammingpatterns.com/ |
| Shading and procedural shape maths | Inigo Quilez: https://iquilezles.org/ , The Book of Shaders: https://thebookofshaders.com/ |
| Directory of 3D helper skills and connectors for AI agents | Awesome 3D Skills: https://github.com/zhuyansen/awesome-3d-skills (review before installing anything) |
