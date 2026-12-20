# aRigStudio design plan

*Designer's plan, December 2026, revised Dec 20 to line up with Noble's own goals and with the C# editor Codex built. Written in plain words so anyone on the team, including Noble, can follow it.*

## Noble's goals (the source of truth)

Taken from Noble's own words in the sessions that started aRigStudio (Dec 19) and from the notes Codex left in the repo (`CLAUDE.md`, `README.md`, `Studio/README.md`, `Studio/Quick start.txt`). Where this plan and these goals disagree, the goals win.

1. **A local tool like VRoid** for making characters, "robust enough to use for daily modeling work".
2. **Claude does the modeling; Noble watches and gives feedback.** Noble asked for the tool "for your own use when working with me" and chose "watch and give feedback" over working the sliders themselves. So every feature must be usable by Claude without a mouse, and Noble must be able to look at the result from every side and say what to change in plain words.
3. **Anime-style characters** are the specialty, not every style.
4. **Unreal Engine is the destination**, but Noble does not want to be "stuck on one engine": exports must also drop straight into Unity and other tools ("drag and drop").
5. **Characters are judged from all sides:** front, back, sides, above and below.
6. **Only original designs and freely licensed parts.** Reference pictures set the quality bar only. Never copy an existing character, never use ripped game models, and never use content from the current VRoid Studio app. The CC0 VRoid base body in `vendor/` is allowed, and its provenance note must stay.
7. **Keep the C# desktop editor** (Codex's rebuild). It must stay engine-neutral, keep old `.arig` projects opening, and keep the three embedded characters unless there is a migration plan. A C++, Unreal or Blender rebuild was discussed and advised against; Noble has not decided otherwise.
8. **Costumes Noble wants later:** a bunny costume for original, clearly adult characters (fitted bodysuit, stockings with a see-through pattern, gloves, collar and bow, ear headpiece that follows the head).

## What the reference pictures ask of the tool

Noble's photo and Sketchfab link are a quality bar, not something to copy. A character at that level needs:

1. **Soft, clean anime shading** with crisp silhouettes and outlines, *and that look has to survive export*, not only appear in our own viewport.
2. **Expressive faces:** layered eyes (white, iris, pupil, highlight), lashes, a mouth that opens and smiles, blush.
3. **Hair as thick, free-standing locks** that curl, taper, have a glossy band and swing when the body moves.
4. **Clothing in layers:** tight straps and trims, loose cloth that drapes, see-through patterned fabrics.
5. **Real hands** with bendable fingers.
6. **Natural posing** without the shoulders, hips or soft areas caving in.
7. **Soft secondary motion** for hair, cloth and accessories.
8. **Accessories that follow a body part**, such as an item floating above the head.

## Where things stand

**What Codex's C# editor has** (`Studio/`):

- Three built-in characters (Mira, Nova, Aria) made by the retired JavaScript generator. Mira sits on the CC0 VRoid base: 55 bones including fingers and eyes, 56 face shapes, 28 materials. The editor shows them with preset sliders (proportions, hair length and volume, skirt length and flare, expressions, colour tints).
- A "build figure" mannequin with simplified hands and feet, clay sculpting, mirror, subdivide, extrude and inset, a fitted skeleton, hand and foot dragging, one animation clip, GLB export and OBJ import.
- A software (CPU) viewport with an orthographic camera and plain shading.
- A built-in `--check` test that renders pictures and checks saving, rigging and animation.

**What the team added on Dec 19-20:** a cloud build and 36 engine tests on every pull request (PR 2), and Wren, an original test character (PR 3: 23 bones, no fingers or face shapes yet).

**What the old JavaScript version had that the C# version dropped:**

- **Recipe files that build a whole character** (body, face colours, hair, outfit, accessories). The recipes survive in `characters/*.json` as reference, but nothing in C# reads them, so new characters can't be generated the VRoid way yet.
- **Export profiles with engine bone names** for Unreal, Unity and a neutral set, which is what makes a model drag-and-drop in each engine.
- **Anime shading and outlines** in the viewer.
- A way for Claude to **build, render and export from the command line**.

**Known problems from the Dec 19 review** (four advisers, before Codex's rebuild): the anime look existed only in the viewer, not in the exported file; nothing has ever been opened in Unreal or Unity; hair is the weakest part ("helmet" shape, boxy fringe); 28 materials where Unreal prefers about 6; skin can poke through clothes in strong poses; no hair or skirt motion. Each skin point follows at most two bones, where engines allow four.

## Milestones, in order

Each milestone ends with something Noble can look at. The reviewer checks the "Done when" list before merging.

### M0. A build anyone can trust *(done, PR 2)*
- Cloud build, engine tests and the Windows `--check` run on every pull request, with the test pictures kept for review.

### M1. Claude can drive it, Noble can see it
This milestone is new and comes first because of goal 2.
- A **command-line mode** for the same program: open or create a project, apply changes, save, export, with no window.
- **Turnaround pictures:** one command renders front, back, left, right, above and below (plus a close-up of the face) into a single sheet Claude can show Noble after every change.
- **Change by instruction:** the slider settings, colours, poses and face shapes the editor already has can be set from a small text file, so Claude can make "longer hair, softer eyes" happen exactly and repeatably.
- **Done when:** Claude can make a change to Mira from the command line, show a turnaround sheet, and undo it, without anyone touching the mouse.

### M2. Drag-and-drop into Unreal and Unity
Moved up from last place, because it is the biggest unknown and the whole point of the tool (goal 4).
- Bring back **export profiles**: Unreal bone names, Unity bone names and the neutral set, chosen at export.
- Export with **up to four bones per skin point**, correct scale and facing for each engine.
- **Merge materials** down to a handful for engines (skin, face, hair, clothes, accessories) using one shared texture sheet per group.
- A short, written **import test** for each engine: skeleton, weights, face shapes, materials, animation. Noble runs the Unreal one on their PC, in the same Unreal version their Last Stop Motel project uses; the cloud can only check the file itself.
- **Done when:** Mira exported with the Unreal profile imports into Unreal with no fix-ups and plays the wave animation, and the same holds for Unity.

### M3. The anime look, everywhere
- In the viewport: smooth shading, a perspective camera option, two or three tone bands for light and shadow, a soft rim light and an ink outline. Move drawing to the graphics card if the CPU renderer can't keep a full character smooth; keep the CPU path for tests and turnaround pictures.
- **On export:** ship a ready-made anime material setup for Unreal and one for Unity (shading bands, outline, rim) with instructions, so the character looks the same in the game.
- **Done when:** a turnaround sheet from aRigStudio and a screenshot from Unreal look alike side by side.

### M4. A character creator, the VRoid way
This is the heart of goal 1. Characters come from settings, not from sculpting by hand.
- Port the **recipe generator** to C#: read `characters/*.json`-style recipes and build body proportions, face colours, hair, outfit layers and accessories on the CC0 base.
- New characters can be made from recipes; the three embedded characters stay as they are so old projects still open.
- Every recipe setting has a slider in the editor and a line in the M1 text file.
- **Hide body skin under clothes** so it can't poke through.
- **Done when:** a brand-new original character can be generated from a recipe, tweaked with sliders, and exported, all in C#.

### M5. Better bending
- **Four bones per skin point** inside the editor too, with a weight-paint brush (add, remove, smooth) and better automatic weights for shoulders, hips and neck.
- **Five-finger hands** on the mannequin and on Wren, with a curl slider per finger and grip presets (fist, relaxed, pinch, open). Mira already has finger bones.
- **Done when:** the test characters can raise an arm overhead and close a fist without the shoulder or palm caving in.

### M6. Faces
- A face-shape editor: sculpt a change, save it as a named face shape, preview it with a slider.
- Every new head gets a standard set: blink (each eye), smile, open mouth, the five mouth vowels, angry and sad brows, blush.
- Layered eye parts with a "look at" control.
- **Done when:** a recipe character blinks, smiles and talks through vowel shapes, and the shapes export with their names.

### M7. Hair
- Replace the "helmet" with **free-standing locks**: each lock is a tapered ribbon along a curve with width, thickness, taper, twist and curl. Bangs, sides and back come from recipe settings first (as the old generator did), with a draw-a-curve tool to refine single locks.
- Mirrored copies, a glossy highlight band, and one-click hair bones down each lock.
- **Done when:** a recipe can produce long, layered, curling hair that reads as separate locks from every side of the turnaround.

### M8. Clothing, costumes and accessories
- Outfit layers from recipes (top, bottom, jacket, socks, shoes, straps), plus refinement tools: lift an area of the body into a garment, draw a strap along the body, add a loose cloth sheet that can be pinned to a hand.
- Materials for cloth: double-sided, see-through, see-through patterns, soft sheen.
- **Accessories that follow a bone**, including ones that float above the head.
- Costume test set for original adult characters: everyday outfit, a layered fantasy outfit, and the bunny costume from goal 8.
- **Done when:** each costume in the test set can be built from a recipe and survives a turnaround and an arm-overhead pose without skin showing through.

### M9. Soft motion
- **Spring bones** for hair, cloth and accessories: stiffness, drag and gravity per chain, with collision spheres on head and body.
- Preview in the timeline. On export, bake the motion into the animation so every engine plays it the same, and also write the spring settings for engines that can use them.
- **Done when:** hair and a cape swing and settle after a turn-and-wave, in the editor and in Unreal.

### M10. Surface detail and daily-use polish
- Basic UV unwrapping, texture painting (flat colour, soft brush, shadow-colour layer).
- Several animation clips per project, a pose library, and optional VRM export for avatar apps.

## What each teammate builds next

- **Programmer:** add Wren as a fourth starter character (Noble's decision): embed her GLB, add her to the starter list and to the models `.arig` files accept, and keep Mira, Nova and Aria projects opening unchanged. Then start M1 (command-line mode and turnaround sheet), then the M2 export profiles. Four-bone weights are needed by M2's export and M5, so do the data change once, early in M2.
- **Artist:** as Wren becomes a starter, give her five-finger hands and the M6 standard face shapes, so Wren can serve every milestone. Then write Wren as a recipe once M4's generator can read it. Keep every design original and clearly adult.
- **Reviewer:** merge only PRs with a green build, check each milestone's "Done when" against the turnaround sheets, and watch that `Studio/Characters`, `vendor/` and old `.arig` files are not broken.
- **Designer:** write the recipe format for M4 (based on `characters/mira.json`) and the M1 instruction-file format, so both are ready when the programmer reaches them.

## Decisions from Noble

- **Dec 19:** Wren becomes a fourth built-in starter character, next to Mira, Nova and Aria.

## Rules for the team

- Follow Noble's goals above. Codex's notes in `CLAUDE.md` still apply.
- Keep the editor engine-neutral. Unreal and Unity are targets, not dependencies.
- Only original designs, and outside assets only when their licence allows use in a character-creation tool. Record where each came from.
- Every feature gets an automated check, and anything visual gets a turnaround sheet in the test output.
- Old `.arig` projects must keep opening. A file format change bumps `Format` and includes an upgrade step.
- Plain-language labels and hints. Noble is not a 3D professional.
