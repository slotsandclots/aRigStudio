# aRigStudio and ModBoo

## What to build next

**Start a character quality review alongside the posing tools.** The first visual deliverable should show how much we can improve one original character using lighting and materials alone. Only change the underlying shapes in a separate preview if the comparison shows a problem. [Jump to the quality plan](#character-quality).

**Make it easy to fix one moment in a performance and keep the fix.** Start with a short loop, drag the wrist away from a coat, save that arm position, and replay the correction in context. Then let a photo or webcam supply the starting pose. Every result should remain editable in aRigStudio and usable in a game.

The best first release is a connected set of posing and playback tools. The most valuable new capability after that is **pose from photo**. Live camera tracking should come after we can reliably handle a single picture, including the occasions when a person’s arm disappears behind their body.

### What I could verify

This comparison uses [aRigStudio’s main source at b139282](https://github.com/slotsandclots/aRigStudio/tree/b139282de6b9d218c77882d139f7f7b471a88410), the [project goals](https://github.com/slotsandclots/aRigStudio/blob/b139282de6b9d218c77882d139f7f7b471a88410/Docs/DesignPlan.md#nobles-goals-the-source-of-truth), the linked [ModBoo Silver Palace viewer](https://modboo.app/sp/), its guides and the [earlier review](./ModBooReview.md). This is a source and documentation comparison. I could not verify the installed Windows version, run either editor with a character, or measure which looks better or runs faster.

Three distinctions affect the estimate of work left.

- **Already in main.** [Motion check and joint improvements](https://github.com/slotsandclots/aRigStudio/pull/64) are included. We have an editable nine-second test with walking, running, sitting, reaching and wrist movement.
- **Still separate.** [Change 65](https://github.com/slotsandclots/aRigStudio/pull/65) adds better smile and wink combinations, running hair clearance, seated skirt corrections and fabric controls. It was open and unmerged when checked. It records motion into the clip. It does not provide continuous clothing simulation in a game.
- **Possibly recoverable.** Earlier local work on the animation-posing branch included reusable poses, partial-body blending, in-between poses, walk generation and preview speed. I found neither the work folder nor that branch in the GitHub branch list. Check backups before rebuilding any of those features. They are excluded from the baseline below.

## Feature comparison

ModBoo’s prepared Silver Palace characters get specific lighting, clothing and motion support. Its [file comparison](https://modboo.app/en/guide/intro/) lists much narrower controls for a user’s GLB character. That matters because GLB is aRigStudio’s main game export. A fair comparison uses our own characters inside aRigStudio and evaluates the same tasks in both tools.

| Task | What aRigStudio already has | What ModBoo adds or makes easier | Decision |
|---|---|---|---|
| Pose the body and hands | [Drag hands and feet](https://github.com/slotsandclots/aRigStudio/blob/b139282de6b9d218c77882d139f7f7b471a88410/Studio/Input.cs#L127-L132), joint controls, grips, finger curls, mirroring and planted feet | [Direct pose adjustments](https://modboo.app/en/guide/pose/) around a paused frame, with convenient reset and reuse | Bring existing controls to the paused animation. Add elbow and knee direction handles and an easy reset for one limb. |
| Save and reuse a pose | [Built-in poses](https://github.com/slotsandclots/aRigStudio/blob/b139282de6b9d218c77882d139f7f7b471a88410/Studio/Engine/Poses.cs), keys and copy/paste | Named personal poses and portable [VPD pose files](https://modboo.app/en/guide/pose/) | Recover or build a visual pose shelf. Add optional exchange formats later. |
| Inspect a movement | [Frame stepping and looping](https://github.com/slotsandclots/aRigStudio/blob/b139282de6b9d218c77882d139f7f7b471a88410/Studio/Timeline.cs), clip editing, timing changes and smoothing | [Short range loops, preview speeds, favorites and pinning in place](https://modboo.app/en/guide/motion/) | Separate watching at half speed from permanently changing timing. Add a searchable motion shelf. |
| Direct the face | [Expression sets](https://github.com/slotsandclots/aRigStudio/blob/b139282de6b9d218c77882d139f7f7b471a88410/Studio/ExpressionPanel.cs), custom shapes, gestures, voice-driven jaw motion, vowel cues and [gaze calculations](https://github.com/slotsandclots/aRigStudio/blob/b139282de6b9d218c77882d139f7f7b471a88410/Studio/Engine/LookAtSolver.cs) | [Pin one facial control](https://modboo.app/en/guide/morph/) while motion plays and follow the camera with the eyes | Add temporary overrides, thumbnail favorites and a choice to keep changes over a selected range. |
| Recreate a pose from a reference | We can move limbs toward points, fit motion to proportions and keep feet still. No complete photo input found. | [Photo analysis](https://modboo.app/en/guide/photo-pose/), editable joint markers, depth corrections, a reference overlay and camera matching | Highest-value new input. Begin with a single person and major body joints. |
| Perform on camera | [Imported motion and facial data](https://github.com/slotsandclots/aRigStudio/blob/b139282de6b9d218c77882d139f7f7b471a88410/Studio/MotionPanel.cs) and tracking-ready avatar export. No built-in webcam recorder found. | [Live webcam preview](https://modboo.app/en/guide/mocap/) for compatible models | Add local capture and **save editable takes**. ModBoo’s earlier guide excluded motion-file export. Direct live video recording there remains unconfirmed. |
| Change the look | [Body, hair, outfit, face and material editing](https://github.com/slotsandclots/aRigStudio/blob/b139282de6b9d218c77882d139f7f7b471a88410/Studio/Inspect.cs), painting, scene objects, hiding and locking | [Isolate clothing parts](https://modboo.app/en/guide/layers/), regroup them, compare variations easily | Add temporary isolation and before/after outfit views. Keep the existing character designs. |
| Preview hair and fabric | [Hair motion](https://github.com/slotsandclots/aRigStudio/blob/b139282de6b9d218c77882d139f7f7b471a88410/Studio/Engine/SpringMotion.cs), [skirt movement](https://github.com/slotsandclots/aRigStudio/blob/b139282de6b9d218c77882d139f7f7b471a88410/Studio/Engine/SkirtMotion.cs), still-pose settling and a Blender-assisted cape | [Interactive movement](https://modboo.app/en/guide/physics/) and holding cloth on certain outfits. Support varies by hardware and clothing. | Preview while posing, correct collisions, then record the approved result. Test cloth gripping on one garment first. |
| Light and frame a shot | [24, 50 and 85 mm lenses, lighting presets, shadows, reflections, color controls](https://github.com/slotsandclots/aRigStudio/blob/b139282de6b9d218c77882d139f7f7b471a88410/Studio/Inspect.cs#L86-L178), face close-up and multi-angle study | [Saved camera, light and background combinations](https://modboo.app/en/guide/view/), following a moving subject and quick framing | Add named shots, follow controls and backgrounds. Keep our renderer unless measurements reveal a bottleneck. |
| Share the result | Model study PNGs and [numbered film frames](https://github.com/slotsandclots/aRigStudio/blob/b139282de6b9d218c77882d139f7f7b471a88410/Studio/Engine/BatchStage.cs) using a fixed view | [Clean stills, transparent backgrounds, aspect ratios, GIF and WebM](https://modboo.app/en/guide/capture/) from one panel | Add one export panel with a crop preview, transparent stills, video and short loops. Preserve frame export. |
| Build reusable game assets | Editable projects, original modeling, skeletons, multiple clips, contact tools, GLB and VRM export | [PMX/PMD model viewing, VMD motion and VPD poses](https://modboo.app/en/guide/formats/). No full character or editable motion export documented. | Preserve our game workflow. Add format support in order of demonstrated demand. |
| Explore a scene | Props, buildings, places, partner preview and movement tests | [Walk-around mode](https://modboo.app/en/guide/game/), [weather and stages](https://modboo.app/en/guide/silver-palace/), custom [touch responses](https://modboo.app/en/guide/touch/) | Start with an original walk-and-turn test stage. Defer game controls and environmental effects until the animation tools are reliable. |

## Character quality

Silver Palace is the visual reference for finished characters. ModBoo is the reference for inspecting and presenting them. Its developer documents game-specific shading, physics and some original camera data. The origin and permissions of the complete models remain unverified. The [research report](./ModBooReview.md#where-the-characters-come-from) explains the evidence. Use original aRigStudio characters and licensed materials for all development and comparison projects.

**These are seven questions to investigate.** We have not measured a quality gap or established that every area needs rebuilding. Keep the original editions and current Studio versions intact. Save proposed changes as separate previews and preserve each character’s identity, especially the face, jawline and individual proportions.

| Area | What to inspect | First improvement to try if needed |
|---|---|---|
| Faces | In a close-up and profile, do the eyelids sit naturally over the eyes? Do the lashes, irises and lips stay readable during a blink, smile and wink? | Adjust the eye highlights, lash edges, lip contrast and moving face shadows first. Check the profile before considering any change to the face shape. |
| Hair | Do the locks overlap naturally around the temples, crown and nape? Does the back read as one solid mass when the head turns? | Vary the thickness, taper and spacing of locks. Add finer framing strands and highlights that follow the hair. Check clearance around moving arms. |
| Clothing | Do cuffs, hems and collars have thickness? Do folds respond to a seated pose? Are seams, stitching and trim visible at the intended camera distance? | Start with one garment. Add thickness where the silhouette needs it, paint smaller details and refine folds around bending joints. |
| Skin | Does the skin look flat, waxy or uneven when the light moves across the face, ears, neck and hands? | Test subtle warm and cool tones, softer shadow transitions and less distracting highlights. Keep the established complexion consistent. |
| Materials | Can we distinguish cloth, leather, metal and skin when their base colors are similar? | Give each surface its own highlight width, reflection strength and fine texture. Rotate the light to check how each reacts. |
| Anatomy in motion | Do shoulders keep their shape overhead? Do wrists collapse in a twist, elbows pinch or knees break through the skirt? | Use the existing [joint support controls and motion test](https://github.com/slotsandclots/aRigStudio/pull/64). Adjust how the joints move nearby skin and clothing before changing resting proportions. |
| Lighting and rendering | Does the face stay readable from the front, at an angle and in profile? Do highlights flicker or outlines disappear during a turn? | Compare a neutral setup with a portrait setup. Tune face shadows, eye reflections, hair highlights and outlines separately. Check the result in the editor and game engine. |

### First visual milestone

1. **Record the baseline during phase 0.** Use Celeste Studio for the first portrait and full-body turn. Save front, three-quarter, side and back views under even lighting. Include a plain gray surface view to make the contours easy to judge. Keep the camera angle, lens, crop, pose and resolution fixed between versions.
2. **Isolate the cause during phases 1 and 2.** Compare the unchanged original with a lighting-only version. Next try a materials-only version under the original light. If a shape issue remains visible in gray from more than one angle, test that shape on a separate copy. Show the combined result last so we can tell which changes helped.
3. **Check movement.** Use Celeste’s run and overhead reach, Nyx’s smile and wink, Vesper’s seated skirt and Lyra’s head turn. Watch at normal speed first, then slow down trouble spots. Record any clipping, stiff movement or flicker with the character, frame and viewing angle. Keep [change 65](https://github.com/slotsandclots/aRigStudio/pull/65) separate until its hair, expression and skirt fixes have been compared with the baseline.
4. **Check the game version.** Compare the same pose and motion in the editor, Unreal and Unity. If a highlight, expression or fold disappears only after export, investigate the export or engine setup first. Carry any remaining clothing or hair movement problems into phase 4.

**Review package.** Show a side-by-side portrait sheet, matching full-body views and a short before-and-after motion clip. Label each change and any remaining issue. For each of the seven areas, record *keep*, *improve* or *insufficient evidence*. Include the effect on playback speed. Apply a successful technique to the other characters only after checking that their individual features still read clearly.

**Decision rule.** If the lighting-only or materials-only preview closes the gap, keep the existing model. If the profile or silhouette still needs work, review a separate shape preview. Review any proposed face redesign separately from technical changes.

## Implementation order

The sizes below describe relative effort. A small change mostly connects existing controls. A medium change adds a reusable tool and saved data. A large change introduces new tracking, simulation or file handling and needs an early working demonstration before scheduling a release.

### 0 · Establish a safe starting point — small, with a recovery unknown

1. When development resumes, create a separate working copy at the verified main revision. Keep the original projects and installed editor intact. Look for the missing posing work in local backups and saved patches. Compare any recovered code with main and bring over only the pieces that work.
2. Review change 65 independently using Celeste running, Vesper sitting and Nyx smiling during a wink. Keep its fixes separate from new interactive physics so we can tell what caused any regression.
3. Address a specific risk before adding more ways to leave a pose. The [portrait editor](https://github.com/slotsandclots/aRigStudio/blob/b139282de6b9d218c77882d139f7f7b471a88410/Studio/PortraitDetails.cs) stages changes before applying them. [Save and export](https://github.com/slotsandclots/aRigStudio/blob/b139282de6b9d218c77882d139f7f7b471a88410/Studio/Editor.cs#L296-L347) handle that state differently. Reproduce switching frames, playing, changing clips and using the export shortcut with an unapplied face edit. Offer **Apply**, **Discard** or **Stay here** wherever a change could be lost or an older face exported.
4. Save baseline projects and matching front, side and back views of the four Studio characters. Keep their faces, proportions, clothes and original editions unchanged. Record playback speed on the same computer for later comparisons.

**Ready when** an old project can be opened and saved without changing its appearance, canceling an action keeps pending edits, and we have a list of recovered and missing work.

### 1 · Fix one moment in a clip — medium

This is the first release I would put in front of you.

- Add **Loop selection**, quarter, half, normal and double preview speed, and an in-place preview. Keep the original timing and movement through the scene intact. During slowed playback, either synchronize the voice or visibly mute the preview.
- Pause on a frame and show hand, foot, elbow and knee controls directly over the character. Use the [existing limb calculations](https://github.com/slotsandclots/aRigStudio/blob/b139282de6b9d218c77882d139f7f7b471a88410/Studio/Engine/IkSolver.cs) to steer joints. Save the whole pose or just the chosen arm, hands, legs or face with a name and picture.
- Offer **Try**, **Save pose** and **Apply to clip**. Apply to a duplicate by default. Blend the correction in and out inside the selection using the [existing motion editing code](https://github.com/slotsandclots/aRigStudio/blob/b139282de6b9d218c77882d139f7f7b471a88410/Studio/Engine/MotionLayer.cs). Show which joints could not transfer between characters. Keep the original available for comparison.
- Add in-between poses, favorites and an easy walk preview after the basic edit works. Use Motion check for the first walk sample if the earlier generator cannot be recovered.

**Ready when** we can loop a three-second turn, correct one wrist, leave the other hand, face and feet unchanged, and play the result after reopening. A single Undo restores the edit. The original clip and frames outside the chosen range still match at every project frame. Repeat on a second character with different proportions.

### 2 · Make review and sharing easy — medium

Add a strip of named pictures for full body, face, side, back and a moving follow shot. Each stores its camera, lens, light, background and framing. Add a lock to compare two outfits from exactly the same view. Let the eyes follow the camera for preview. Keep the choice to record that gaze separate. Pin a brow or mouth while the rest of the face continues playing.

In the same review screen, offer **Still**, **Video**, **Loop** and **Editable character**. Deliver clean PNG and transparent PNG first, then a normal video file and GIF with wide, square and vertical crops. Choose a redistributable video encoder after checking licensing, playback and output quality. Keep the existing frame sequence as a fallback.

**Ready when** the same saved shot can be used on Celeste and Lyra without clipping the head or feet, and a three-second export at 24 frames per second contains 72 pictures, has no editor controls and matches the preview. Temporary isolation, camera following and face overrides must leave the exported character unchanged unless explicitly applied.

### 3 · Create a pose from a photo — large

Build a small local prototype before adding a permanent dependency. Compare an offline body tracker with manually placing the same points on an image. Check redistribution rights and performance first. Keep manual correction available even if automatic detection fails.

1. Select a photo, identify one person and show movable markers for shoulders, elbows, wrists, hips, knees and ankles. Clearly mark uncertain or hidden joints.
2. Fit those targets to the selected character’s limb lengths. Let the artist choose which way an elbow or knee points, adjust foot contact or turn it off for jumps, and select a hand shape.
3. Overlay the reference, estimate the view, and show a side view to reveal incorrect depth. Apply through the pose shelf from release 1. Leave the character’s face and body design untouched.
4. Add hand detail and optional expression and gaze suggestions after body posing works. Exclude the reference image from saved projects and exports by default.

**Ready when** a small licensed test set covers standing, seated, angled, crossed-arm, hidden-limb and airborne poses on two body types. Compare time and corrections against placing each pose by hand. A hidden wrist must be easy to correct. A failed match must leave the project unchanged. Use the manual version if detection adds work.

### 4 · Make clothing respond while editing — large

Start with Celeste’s loose hair and Vesper’s asymmetric skirt. Recalculate only the affected strands or panels during a drag. Offer a lighter preview on slower machines, then calculate and store the finished motion on a duplicate clip. Retain hand-edited panels and let the artist switch between versions.

Add temporary isolation for hair, sleeves, skirt, accessories and underlying body. Keep this separate from the existing hide control because [hidden objects are omitted from export](https://github.com/slotsandclots/aRigStudio/blob/b139282de6b9d218c77882d139f7f7b471a88410/Studio/Editor.cs#L516). Try attaching one point on Vesper’s hem to a hand, then releasing it. Save the attachment timing if the result is kept.

**Ready when** running, sitting, reaching overhead, turning and releasing the hem have been watched at normal speed and in slow motion from multiple sides. Compare visible intersections, shaking and playback speed with the baseline. Verify the recorded version reopens and travels with the animation. Any remaining limitations should be identified by outfit and movement.

### 5 · Record a performance from a webcam — large

Reuse the photo system’s joint mapping and correction tools. Begin with a short local video of an original test performance to make repeated tests identical, then connect the camera with explicit permission, a visible recording indicator and a stop button. Start with body movement. Add fingers and facial movements separately so a poor face reading cannot ruin a good body take.

Calibrate from a neutral stance. Smooth shaking, keep planted feet still, and flag gaps when someone moves out of view. Let the artist retake only the affected seconds. Save a new editable clip at the project’s 24 frames per second. Keep camera footage out of the project by default. Provide a camera-free test using recorded joint positions.

**Ready when** a ten-second step, turn, wave and smile can be replayed, repaired at the wrist, saved, reopened and exported. Check lag, foot sliding, hidden hands and recovery. Denying camera permission must leave normal editing available. Verify the camera stops when capture closes.

### 6 · Expand compatibility and staging — optional, split into separate projects

| Priority | Addition | First useful result |
|---|---|---|
| First | Wider model and motion exchange | Check what arbitrary rigged GLB or VRM characters can open today, separately from importing their animation. Add a compatibility report. If MikuMikuDance files matter, start with one VPD pose, then a VMD motion, then PMX/PMD models. Test only licensed files. |
| Second | Original movement stage | Walk, turn, sit and climb a step with switchable camera views. Reuse existing props and buildings to reveal foot sliding and scale problems. |
| Later | Interactive material and scene effects | Test a painted area that responds to a touch or gust of wind, then optional time of day, rain and wet materials. Keep these separate from the character’s permanent appearance. |
| Only if needed | Browser review | A lightweight viewer for original exported samples could help remote review. Keep the Windows editor as the authoring tool. |

I would leave out Silver Palace game packages, proprietary character libraries and game-specific mod installation. Our own models, outfits and test scenes can serve the creative purpose. [Elementa’s fan rules](https://silverpalace.elementagames.com/en-us/newsDetail?id=86) also limit promotional use.

## How we will judge each release

- **What you see** — a short before-and-after video at normal speed, a slow replay of any problem area, and matching views from different sides. Use the same character design, lighting and camera in both versions. Your decision is whether the result looks right.
- **What I check** — existing project compatibility, Undo, save and reopen, unsupported characters, and a repeatable way to run every editing feature without a mouse. Keep generated samples and comparison results separate from the installed app.
- **Where I check it** — run repeatable tests in the cloud. Use the Windows app for interaction and camera checks, Blender in the background for file inspection, then Unreal first and Unity for actual import and playback. Verify movement, scale, facial animation, materials and foot contact separately. [Previous import tests](https://github.com/slotsandclots/aRigStudio/blob/b139282de6b9d218c77882d139f7f7b471a88410/Docs/ImportTests.md#known-limits-and-open-questions) cover specific examples. Full visual matching and transferring animation between different skeletons still need direct checks.

The first milestone is complete when **you can see the corrected wrist move naturally in the finished shot, reopen the project, change it again, and see the correction play in a game engine**. That same test will tell us whether photo posing and webcam capture deliver reusable animation later.
