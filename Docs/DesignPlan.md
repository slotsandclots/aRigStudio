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
7. **Keep the C# desktop editor** (Codex's rebuild). It must stay engine-neutral, keep old `.arig` projects opening, and keep the three embedded characters unless there is a migration plan. A C++ or Unreal rebuild was advised against. On Dec 21 Noble chose to run Blender behind the editor as a back end, not as a replacement (see "Props, worlds and Blender").
8. **Costumes Noble wants later:** a bunny costume for original, clearly adult characters (fitted bodysuit, stockings with a see-through pattern, gloves, collar and bow, ear headpiece that follows the head).
9. **The tool makes assets for Noble's own games** (added Dec 21): a JRPG and Last Stop Motel (built in Unreal), and others later. So the tool needs characters, clothing, props, world pieces and animation, not only characters.
10. **Two art styles** (added Dec 21): anime for the JRPG, and stylized realistic for Last Stop Motel, in the spirit of Waterpark Simulator (real-world shapes and lighting with simplified, clean textures). Goal 3 still holds for characters; props and worlds need both looks.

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

### Reviewing an original character against Momo Violetta

Use [モモ・ヴィオレッタ (Momo Violetta) on Sketchfab](https://sketchfab.com/3d-models/36bffe18e4ca4e929568b44f2214b1f2) by z6434178901, with illustration credit to XsurugaX, alongside the Silver Palace reference. Compare the quality of the finish. Keep each character's own proportions, features and costume. Leave the reference model and its assets on Sketchfab.

Start with an [eight-view turnaround sheet](NoMouseMode.md#the-turnaround-sheet) of the same original character before and after a change. Keep the pose, framing and light fixed. Use the checks that apply to the milestone under review.

| What to inspect | What to look for |
| --- | --- |
| Body and silhouette (M4) | Compare the front, side and back. The chosen build reads from all three angles, with smooth transitions at the neck, waist and hips. |
| Face (M6) | Check the close-up and three-quarter view. Lids follow the eyes through a blink, lashes stay attached and a smile leaves the cheeks smooth. |
| Hair and clothes (M7–M8) | Look from above and below as well as behind. Locks have volume, trim follows the fabric and accessories sit on their intended attachment points. |
| Posing and motion (M5, M8–M9) | Raise an arm, turn and wave, then stop. The shoulder keeps its shape, skin stays inside the garment and hair and loose fabric settle without passing through the body. |
| Shading and export (M2–M3) | Match the editor view in Unreal and Unity for both the soft painted and two-tone looks. Compare the shadow edge on the face, eye highlights, hair outlines and transparent trim. |

Attach the relevant views or a short motion clip to the review. Name the view or frame where a problem first appears. Mark any engine or motion check that could not be run as **untested**.

## Visual target (added Dec 20 at Noble's request)

Noble shared a video review of the character models from the game Silver Palace (2AM, "Silver Palace's 3D Models are Diabolical", Dec 14, 2026) and asked that its ideas and its overall visual output go into this plan. As with every reference, we learn the techniques and the quality level; we never copy those characters or use their model files.

**The overall look we are aiming for:**

- **Two looks, one character.** Every character renders in two styles the user can switch between: the **soft painted look** from the video (shading closer to realistic, gentle gradients, painted detail in textures) and the **classic two-tone anime look** (flat light and shadow bands with ink outlines). Both must survive export to Unreal and Unity.
- **Muted base, bright accents.** Default palettes use less saturated, slightly shadowy base colours, so eyes, trims and accent colours stand out.
- **Detail you can see from every side.** Decorations are built as real 3D shapes rather than painted flat; topology is clean even where it is complex. The best models in the video reach about 250,000 points, so the viewport and export must handle that.
- **Every character looks different.** Faces and bodies vary in shape, not only in colour (see the face-profile and iris sliders below).
- **No leftovers.** Hidden body parts under shoes and clothes are removed cleanly, and no baked shadows are left behind where a garment used to be.

**Techniques from the video, by milestone:**

- **Eyes (M6):** a clear outer shell over an iris that curves inward, so the eyes seem to follow the camera; painted irises with streaks of several colours; several highlight spots; real lashes on the upper and lower lids; eyeshadow shaped around the lashes; pupil shape options (round, slit and others); makeup layers such as glitter.
- **Faces and bodies (M4, M6):** a **side-profile slider** for how far the nose and upper lip stick out, an **iris size** slider, and wide body-proportion ranges, so characters differ in silhouette.
- **Hair (M7):** hair built as big shapes that fan out into clustered strand groups, braids, a strand texture, and **two shine bands in different colours that move as the view turns**.
- **Clothing (M8):** modeled ornaments, ruffles and bunching, layered collars, half gloves, hats, lace straps that wrap around the ankle, see-through veils and coat tails, see-through fabric that lets skin tone show, worn and torn fabric, segmented armour pieces, and small, deliberate left-right differences.
- **Detail level (M3):** drawing moves to the graphics card so a 250,000-point character stays smooth.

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

### M3. The visual target, everywhere
- Draw on the graphics card, so a 250,000-point character stays smooth; keep the CPU path for tests and turnaround pictures. Smooth shading and a perspective camera option.
- **Two looks** with a switch: the soft painted look (gentle gradients, soft shadow colour, rim light) and the two-tone anime look (light and shadow bands, ink outline).
- **Muted-base palettes** with accent colours as the default colour sets.
- **On export:** ship ready-made material setups for both looks for Unreal and for Unity, with instructions, so the character looks the same in the game. **Built Dec 23:** each Unreal and Unity export writes a kit folder with the editor's shader, and avatars for VTuber programs are painted by it. Not yet tried in the real programs.
- **Done when:** turnaround sheets in both looks from aRigStudio and screenshots from Unreal look alike side by side.

### M4. A character creator, the VRoid way
This is the heart of goal 1. Characters come from settings, not from sculpting by hand.
- Port the **recipe generator** to C#: read `characters/*.json`-style recipes and build body proportions, face colours, hair, outfit layers and accessories on the CC0 base.
- New characters can be made from recipes; the three embedded characters stay as they are so old projects still open.
- Every recipe setting has a slider in the editor and a line in the M1 text file.
- Shape sliders that make characters differ in silhouette: side profile (nose and upper lip), iris size, and wide body-proportion ranges.
- **Hide body skin under clothes** so it can't poke through.
- **Done when:** a brand-new original character can be generated from a recipe, tweaked with sliders, and exported, all in C#.

### M5. Better bending
- **Four bones per skin point** inside the editor too, with a weight-paint brush (add, remove, smooth) and better automatic weights for shoulders, hips and neck.
- **Five-finger hands** on the mannequin and on Wren, with a curl slider per finger and grip presets (fist, relaxed, pinch, open). Mira already has finger bones.
- **Done when:** the test characters can raise an arm overhead and close a fist without the shoulder or palm caving in.

### M6. Faces
- A face-shape editor: sculpt a change, save it as a named face shape, preview it with a slider.
- Every new head gets a standard set: blink (each eye), smile, open mouth, the five mouth vowels, angry and sad brows, blush.
- **Layered eyes:** a clear outer shell over an inward-curved iris, painted multi-colour irises, several highlights, pupil shape options, modeled upper and lower lashes, eyeshadow shaped around the lashes, and makeup layers. A "look at" control.
- **Done when:** a recipe character blinks, smiles and talks through vowel shapes, and the shapes export with their names.

### M7. Hair
- Replace the "helmet" with **free-standing locks**: each lock is a tapered ribbon along a curve with width, thickness, taper, twist and curl. Bangs, sides and back come from recipe settings first (as the old generator did), with a draw-a-curve tool to refine single locks.
- Locks grouped into big shapes that fan out into strand clusters, plus braids and a strand texture.
- Mirrored copies, **two shine bands in different colours that move with the view**, and one-click hair bones down each lock.
- **Done when:** a recipe can produce long, layered, curling hair that reads as separate locks from every side of the turnaround.

### M8. Clothing, costumes and accessories
- Outfit layers from recipes (top, bottom, jacket, socks, shoes, straps), plus refinement tools: lift an area of the body into a garment, draw a strap along the body, add a loose cloth sheet that can be pinned to a hand.
- Detail pieces: modeled ornaments, ruffles and bunching, layered collars, half gloves, hats, lace straps, segmented armour, and small left-right differences.
- Materials for cloth: double-sided, see-through (including fabric that lets skin tone show), see-through patterns, cut-out veils and coat tails, worn and torn edges, soft sheen.
- **Accessories that follow a bone**, including ones that float above the head.
- Costume test set for original adult characters: everyday outfit, a layered fantasy outfit, and the bunny costume from goal 8.
- **Done when:** each costume in the test set can be built from a recipe and survives a turnaround and an arm-overhead pose without skin showing through, and no hidden body parts or leftover shadows show.

### M9. Soft motion
- **Spring bones** for hair, cloth and accessories: stiffness, drag and gravity per chain, with collision spheres on head and body.
- Preview in the timeline. On export, bake the motion into the animation so every engine plays it the same, and also write the spring settings for engines that can use them.
- **Done when:** hair and a cape swing and settle after a turn-and-wave, in the editor and in Unreal.

### M10. Surface detail and daily-use polish
- Basic UV unwrapping, texture painting (flat colour, soft brush, shadow-colour layer).
- Several animation clips per project, a pose library, and optional VRM export for avatar apps.

## Props, worlds and Blender (added Dec 21)

On Dec 21 a full read of the code showed where the three product goals stand. The character creator is a working early version. The animator is a basic keyframe tool: whole-pose keys, straight-line blending and one clip. Nothing generates props, buildings or terrain; the only object tools are a cube with extrude and inset, and OBJ import.

Rebuilding the rest of Blender by hand would take years, so Noble decided to use **Blender as a back end**:

- **aRigStudio stays the front end:** recipes, anime characters, the no-mouse instructions, turnaround sheets, the anime look and the Unreal and Unity export profiles.
- **Blender does the heavy tools:** building props (bevels, booleans, modifiers), cloth simulation for draping, UV unwrapping, baking, terrain and scattering, and realistic materials for the stylized realistic look.
- **How:** aRigStudio runs a separately installed Blender without a window, hands it a script and a recipe, and reads back a GLB. Noble never has to open Blender.
- **Licence:** Blender is free and open source under the GPL. Never copy Blender's source into this repository. Python scripts that run inside Blender count as part of Blender, so any we publish must be GPL too. Assets made with Blender belong to Noble.
- **aRigStudio must still open, edit and export characters without Blender installed.** Features that need Blender say so in plain words when it is missing.

### Feature map

Stage 1 comes first; the others can then run partly side by side. Stages marked (B) lean mostly on Blender.

1. **Foundation:** a graphics-card viewport, GLB and FBX import, scenes with many objects, and a recorded import test in Unreal and Unity. Also the Blender bridge itself. **Done Dec 21:** the Blender bridge, and scenes with many objects (attached objects, groups, hide and lock), and most of the import test in Unreal 5.9 (Docs/ImportTests.md says what is left). Unity is still to be tried.
2. **Object generator (B):** object recipes that Claude can write from a description, a starter prop library with sliders (crates, barrels, furniture, lamps, doors, weapons, bottles), and game-ready output with UVs, materials, distance versions (LODs) and collision shapes. First proof: one prop, made through Blender, exported as a GLB with its turnaround sheet. **Done Dec 21:** the motel ice machine (`props/motel-ice-machine.json`), built by the `build-prop` instruction through `Blender/build_prop.py`. Also done Dec 21: round, turned and swept shapes, adjustable settings with sliders, and eight adjustable props (bedside table, luggage cart, snack machine, motel sign, treasure chest, potion bottle, wishing well and market stall). See-through materials followed the same day. Collision shapes for Unreal followed on Dec 23 (`for unreal`). Distance versions (LODs) followed on Dec 27 for props that are part of a place.
3. **Modeling toolkit (B):** edit-mode tools, curves, retopology and UV unwrapping, reached through recipes and instructions rather than a copy of Blender's interface.
4. **Clothing that drapes (B):** garments from sewn panels, cloth simulation, trousers, dresses, coats, hoodies and capes, and fit on any body.
5. **Materials and textures (B):** texture painting, baking, and node materials exported as matching setups for Unreal and Unity, in both art styles.
6. **Characters, finished:** more base bodies, an expression editor, and a hair-lock drawing tool (milestones M6 and M7 above).
7. **Animation:** per-bone keys with a curve editor, a dope sheet, several clips, a control rig, retargeting of outside animations, and physics baked into exports. **Done Dec 21:** several clips per project, all exported in one file, and easing between whole-pose keys. **Done Dec 23:** bringing in outside animations (FBX, GLB, VRMA and BVH) and fitting them to our characters' proportions. Still to come: per-bone keys, the curve editor and dope sheet, and the control rig.
8. **World asset generator (B):** modular kits that snap to a grid, a building generator, rocks, trees and terrain, and scattering, exported as kits for each game. **Started Dec 23:** place recipes (`places/`) with rooms, doors and windows made of reusable wall pieces, ground with hills and paths, repeatable scattering, and a script that puts the place together in Unreal, which still has to be tried there. **Dec 27:** roofs, stairs, upper floors and distance versions (LODs). Still to come: tree and rock generators, and painted ground.

## Male and female bodies (added Dec 22)

The quality target for proportions and finish is the main cast of Trails and of Fire Emblem: Three Houses. It is a target only; every body and face here is original, and clearly adult.

**In place:**

- Three plain male bodies in shorts, ready to dress: `base-male-slim`, `base-male-average` and `base-male-broad`. Build, muscle, shoulders and waist are adjustable.
- A **new male head** (`"maleHead": true` under `face`) with its own skull, jaw, nose, eyes and ears, and **new male hands** (`"maleHands": true` under `body`) shaped on the finger joints, with nails. Both are off by default and no shipped character uses them yet. The head has a mouth that opens onto teeth and a tongue, blinks and winks, the five vowels, five moods and its own 52 face tracking shapes (Engine/MaleExpressions.cs). The hands close into a proper fist and pinch.
- **Finishing options for women's faces and bodies**, also off by default: `curves` under `body` (hips and legs in one flowing line), `lidShadow` under `eyes` (the upper lid shades the eye) and `lipLine` under `face` (drawn lips).
- **Finished bodies and tied hair** (Dec 28), off by default. `finish` from 0 to 1 under `body` rounds the whole outline, gives the leg one long curve with a real knee, models the hands and evens the shading; on a man it evens the arms. It leaves the face exactly as it was, which a test checks (Engine/BodyFinish.cs). `finish` under `hair` now also builds ponytails and twin tails (Engine/HairTied.cs), with `frame`, `strands`, `center`, `shadeColor`, `fringeTip`, `ringDrop` and `ringSoft` to adjust them. `napeLift` shows more of the neck on short cuts, `softLines` draws hair outlines in the hair's own dark shade, `open` under `back` widens a long curtain and `points` under `bangs` breaks up a blunt fringe. `sculpt` under `body` gives each character their own silhouette: rings at places along the body or arm, each with a width, front and back scale (Engine/BodySculpt.cs).
- **A new female head** can be adjusted with `design` under `face`. Noble decided on Dec 28 that the faces stay as they are, so no preview uses it.

The Studio editions are separate recipes under Character. They build on the finished bodies and hair with individual portrait settings on the original head base. Existing recipes remain available unchanged.

**Waiting for Noble:**

- Whether the new male faces are the right direction.
- Whether any Studio edition should become the default.

**Next, once the faces are approved:** sliders for the new male head, then hair and clothes for the men.

**Still weak:** the men's ears are simple and their finger joints look boxy in a fist; shoulders and toes need more work in strong poses; the women's faces are too alike; Vesper's skirt lets her thighs through when she sits.

## What each teammate builds next

- **Programmer:** add Wren as a fourth starter character (Noble's decision): embed her GLB, add her to the starter list and to the models `.arig` files accept, and keep Mira, Nova and Aria projects opening unchanged. Then start M1 (command-line mode and turnaround sheet), then the M2 export profiles. Four-bone weights are needed by M2's export and M5, so do the data change once, early in M2.
- **Artist:** as Wren becomes a starter, give her five-finger hands and the M6 standard face shapes, so Wren can serve every milestone. Then write Wren as a recipe once M4's generator can read it. Keep every design original and clearly adult.
- **Reviewer:** merge only PRs with a green build, check each milestone's "Done when" against the turnaround sheets, and watch that `Studio/Characters`, `vendor/` and old `.arig` files are not broken.
- **Designer:** write the recipe format for M4 (based on `characters/mira.json`) and the M1 instruction-file format, so both are ready when the programmer reaches them.

## Decisions from Noble

- **Dec 19:** Wren becomes a fourth built-in starter character, next to Mira, Nova and Aria.
- **Dec 19:** add the Silver Palace video's ideas and its overall visual output to the plan (see "Visual target").
- **Dec 21:** the tool serves Noble's JRPG and Last Stop Motel, in two art styles (goals 9 and 10).
- **Dec 21:** use Blender as a back end behind aRigStudio, to avoid rebuilding decades-old software (see "Props, worlds and Blender").
- **Dec 22:** characters are anime, not realistic. Designs do not change without telling Noble first; work on the engine and the technical side only.
- **Dec 22:** the earlier looks of Celeste, Nyx, Lyra and Vesper are restored (PR 42).
- **Dec 22:** the women should differ in build ("curvier, slender, thin"), with the Silver Palace video as the benchmark. Shown as previews first.
- **Dec 28:** use [Momo Violetta](#reviewing-an-original-character-against-momo-violetta) as an additional quality reference for original anime characters.

## Rules for the team

- Follow Noble's goals above.
- Keep the editor engine-neutral. Unreal and Unity are targets, not dependencies.
- Only original designs, and outside assets only when their licence allows use in a character-creation tool. Record where each came from.
- Every feature gets an automated check, and anything visual gets a turnaround sheet in the test output.
- Old `.arig` projects must keep opening. A file format change bumps `Format` and includes an upgrade step.
- Plain-language labels and hints. Noble is not a 3D professional.
