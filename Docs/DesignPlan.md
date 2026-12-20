# aRigStudio design plan

*Designer's plan, December 2026. Written in plain words so anyone on the team, including Noble, can follow it.*

## What aRigStudio is for

aRigStudio is a Windows tool for making, rigging, posing and animating **stylized anime characters** and exporting them to Unity and Unreal as GLB files.

The quality bar comes from Noble's references: a polished anime figure photo and a Sketchfab model. We use them only to judge *what the tool must be able to do*. We never recreate those characters or any other existing character. Every test asset the team makes is original.

## What the references ask of the tool

Looking at the reference photo, a character at that level needs:

1. **Soft, clean shading.** Skin reads as smooth gradients with a gentle rim of light, not faceted polygons. Edges and silhouettes are crisp.
2. **Expressive faces.** Large eyes built in layers (white, iris, pupil, highlight), lashes, simple nose, a mouth that can open and smile, blush.
3. **Hair as thick, flowing ribbons.** Long locks that curl and taper, with a glossy highlight band, and that swing when the body moves.
4. **Thin cloth that drapes and can be held.** A loose sheet of fabric gripped in the hands, slightly see-through, folding around the body.
5. **Thin straps and trims** that follow the body's curves tightly.
6. **Real hands.** Five fingers, each bendable, so a hand can grip cloth or make a gesture.
7. **Natural posing.** Weight on one leg, a tilted head, shoulders and hips that bend smoothly without crushing the mesh.
8. **Soft secondary motion.** Hair, cloth and other soft parts that settle after the body moves.

## Where the editor stands today

From reading `Studio/` on main:

- **Viewport:** a software (CPU) renderer with an orthographic camera. Good for picking and tests, but shading is basic and large meshes run slowly. No outline or anime-style shading.
- **Modeling and sculpting:** clay brushes, mirror, subdivide, extrude and inset. A "build figure" mannequin with simplified hands and feet.
- **Rigging:** a fitted skeleton, hand and foot dragging, manual weights. **Each point can follow only two joints**, which is why shoulders, hips and soft areas bend poorly. Game engines expect up to four.
- **Faces:** the bundled starter models carry facial shapes (morphs), but there is no tool to make new ones.
- **Animation:** one clip, whole-pose keys at 24 fps, timeline editing.
- **Export:** GLB with materials, skin weights, facial shapes and motion. OBJ import (geometry only).
- **Missing entirely:** hair tools, clothing tools, cloth or spring motion, UV editing, texture painting, finger rigs on new figures, anime shading.

## Milestones, in order

Each milestone ends with something Noble can open and see. The reviewer checks the "Done when" list before merging.

### M0. A build anyone can trust *(running now)*
- The project builds in the cloud on every pull request and runs the existing `--check` regression test.
- The rendered test images are saved with each run so changes can be compared by eye.
- **Done when:** every PR shows a green or red build result, and main is green.

### M1. Looks right in the viewport
- Smooth shading (averaged normals) on all meshes, including sculpted ones.
- A perspective camera option next to the current orthographic one.
- An **anime shading mode**: two or three tone bands for light and shadow, a soft rim light, and an optional ink outline with adjustable thickness.
- Move drawing to the graphics card if the CPU renderer cannot keep a 50,000-triangle character smooth. Keep the CPU path for tests.
- **Done when:** the test character renders with clean outlines and banded shading at a usable speed, and the regression images still match.

### M2. Bends right
- Up to **four joints per point** (the standard glTF and engine limit), with a weight-paint brush: add, remove, smooth.
- Better automatic weights for shoulders, hips and neck.
- **Five-finger hands** on the "build figure" mannequin, with a curl slider per finger and a few grip presets (fist, relaxed, pinch, open).
- Old `.arig` files with two-joint weights still open unchanged.
- **Done when:** the test character can raise an arm overhead and close a fist without the shoulder or palm caving in, and the GLB loads in Unity with correct bending.

### M3. Faces
- A face-shape editor: sculpt a change, save it as a named facial shape, preview it with a slider.
- A starter set of named shapes every new head gets: blink (each eye), smile, open mouth, the five mouth vowels, angry and sad brows, blush on/off.
- Layered eye parts with a "look at" control.
- **Done when:** the test character blinks, smiles and talks through vowel shapes, and the shapes export with their names.

### M4. Hair
- **Ribbon hair tool:** draw a curve on or near the head and get a tapered, thick hair lock. Adjust width, thickness, taper, twist and curl along the curve.
- Lock groups (bangs, sides, back), mirrored copies, and a glossy highlight band in the material.
- One-click hair bones: a chain of joints down each lock, weighted automatically.
- **Done when:** an artist can make long, layered, curling hair in under an hour, and it poses with its bones.

### M5. Clothing and straps
- **Shell from body:** select an area of the body and lift it into a separate garment piece with thickness.
- **Strap tool:** draw a path on the body and get a thin band that hugs it.
- **Free cloth sheet:** a flat piece of fabric that can be pinned to hands or the body and draped.
- Material options for cloth: double-sided, partly see-through, soft sheen.
- **Done when:** the test character wears a layered outfit with a strap and a loose scarf or cape held in one hand.

### M6. Soft motion
- **Spring bones** for hair, cloth and accessories: stiffness, drag and gravity per chain, with simple collision spheres on head and body.
- Preview in the timeline. On export, bake the motion into the animation so every engine plays it the same.
- **Done when:** hair and cape swing and settle after a turn-and-wave animation, both in the editor and in Unity.

### M7. Surface detail
- Basic UV unwrapping (automatic, with seams the user can mark).
- Texture painting: flat colour, soft brush, and a shadow-colour layer for anime shading.
- **Done when:** the test character's skin, eyes and outfit are painted in aRigStudio and look the same in Unity and Unreal.

### M8. Ready for games
- Tested import into Unity and Unreal with a short checklist each (skeleton, weights, shapes, materials, animation).
- Several animation clips per project, and a pose library.
- Optional VRM export for anime avatar tools.

## What each teammate builds first

- **Programmer:** finish M0 (cloud build plus `--check` on every PR). Then start M2's four-joint weights, because hair, cloth and good shoulders all depend on it. Smooth normals from M1 are a good small task alongside.
- **Artist:** build one **original** test character that exercises every milestone: an adult anime-style character with long layered hair, large layered eyes, a layered outfit with at least one thin strap, a loose cloth piece (scarf, cape or shawl) that a hand can hold, and five-finger hands. Fully clothed, everyday or fantasy outfit. Keep it in `Studio/Examples/` as an `.arig` plus a GLB. Each milestone's "Done when" uses this character, so it should start simple and gain detail as tools arrive.
- **Reviewer:** merge only PRs with a green build, and check each milestone's "Done when" list against the test character. Watch that `Studio/Characters` and `vendor/` are not replaced without a migration plan (see `CLAUDE.md`).
- **Designer:** next, a short screen-by-screen sketch of the ribbon hair tool (M4) and the face-shape editor (M3), so they are ready when M2 lands.

## Rules for the team

- Keep the editor engine-neutral. Unity and Unreal are targets, not dependencies.
- Only original assets, or assets whose licence allows inclusion in a character-creation tool. Record where every outside asset came from.
- Every new feature gets at least one automated check in `--check`.
- Old `.arig` projects must keep opening. Any file format change bumps `Format` and includes an upgrade step.
- Plain-language labels and hints in the UI. Noble is the main user and is not a 3D professional.
