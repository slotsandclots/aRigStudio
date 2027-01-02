# aRigStudio desktop

The Windows app uses C# and WPF on .NET 10. Mira, Nova and Aria in Characters are a fixed snapshot of the retired generator's neutral output. Wren is the fourth built-in character: an original test character, copied from `art/test-characters/wren/wren.glb`, where the script that builds her lives. Keep those assets with the source. Replacing them can change existing projects because .arig stores model names and edits. The built-in names are listed once, in `Scene.Starters`; only ever add to that list, because a project whose model name is missing from it will not open. When the artist updates Wren, copy the new file over `Characters/wren.glb` and check that a saved Wren project still opens and looks right. New figures and studies are generated locally in C# and saved as geometry in the project.

## Studio editions

Under Character, the Studio editions of Celeste, Vesper, Nyx and Lyra use separate recipes. The original editions and embedded models remain available. Each Studio edition has its own head shape, eye shading, body proportions and finished hair. Vesper wears a layered bob. The seated pose also turns the front panels of her asymmetric skirt so they clear her legs.

In **Sculpt face → Portrait details**, use **Model study** to pin the current portrait before changing the sliders. **Apply portrait** rebuilds the character in one undo step. Apply or cancel before changing frames, playing or exporting. Projects with iris detail or a layered bob require an editor that understands format 15. Other designs still save in their earliest compatible format.

## Review and reuse motion

In **Animate**, set A and B on two different frames. Space repeats both endpoints and everything between them. Clear removes the range. Preview speed leaves the keys and export timing alone. Voice playback always runs at normal speed without looping. Changing clips clears the range except when creating a blended copy.

**Keep** remembers the current pose until you close the editor or keep another pose. In **Rig**, use **Keep pose for Animate**. **Save…** writes the pose currently on screen to an `.arigpose` file. **Open…** loads a pose without changing the character. Pick the part to use and the strength. **Apply at current frame** changes the current clip, preserving adjacent whole frames. **Blend into new clip** eases the pose into a duplicate over A–B. Undo removes the copy.

Poses transfer local rotations and matching expressions. An arm includes the wrist and leaves the fingers alone. A hand includes the wrist and fingers. The character keeps its own proportions, movement through the scene, clothing and hair. Check contacts on characters of different sizes. See [batch commands](../Docs/NoMouseMode.md#reusable-poses).

## Build

From the repository root on Windows x64, install the .NET 10 SDK and run

```powershell
dotnet publish Studio/aRigStudio.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o Desktop
```

Distribute the whole publish folder. The executable includes the runtime and four embedded characters. The characters and vendor folders include the showcase presets, the exact CC0 base and both license notes. The first build needs access to the Microsoft runtime packs.

Showcase projects use format 3 to save a snapshot of their editable recipe. A face sculpt raises this to format 4 so an older editor cannot silently discard the changes. Resetting all nine controls to zero restores format 3 on save. Format 5 is used, with or without a recipe, once a project has a second animation clip, an eased key, an object attached to another object, a group, or a hidden or locked object. Removing all of those goes back to the earlier format. A project can reopen without its original JSON, using the generator and licensed base shipped with this version. Files with just a recipe path resolve it relative to the project first and capture its settings on the next save. Other projects continue to use format 2.

Non-neutral calf shaping uses format 6. Returning calf size to 100% uses the earliest format that preserves the remaining edits. Older projects default to neutral calves. Mirrored poses and planted feet are saved as ordinary joint channels.

## Facial animation and smoothing

In Animate, choose **Face study** on Mira or a detailed recipe character to create a five-second looping clip from the current body pose. The eyes move before the head turns. The character blinks, smiles, winks and settles back to the starting pose. The original clip stays in the project. Use **Face close-up** to pause on a detail and F to fit the scene again.

To build a performance by hand, record the main poses first. **Smooth motion** rounds changes in speed through three or more poses and slows into reversals. It keeps your keyed poses and samples existing easing at 24 fps. A held pose still jumps at the next key. Smoothing writes every frame between the first and last keys, so use it before adding gestures or baking hair. Duplicate a clip first if you want to keep its sparse keys for later edits.

Move to the starting frame and choose a gesture. Strength ranges from 10% to 100%. Left and right follow the character's perspective. A blink ends six frames later, a wink 13, a glance 24 and a smile 32. Gestures record each frame and can add keys in adjacent eased intervals to preserve existing movement at whole frames. Between-frame samples can change. Each operation is one undo step.

Batch scripts can use `face-study`, `smooth-motion` and `gesture blink`, `gesture smile 80%`, `gesture wink-left`, `gesture wink-right`, `gesture glance-left` or `gesture glance-right`. The optional strength applies to one gesture. See [the example](../Docs/examples/facial-motion.txt). GLB carries the recorded motion. VRM is for live tracking.

### Dialogue and secondary motion

Try [the performance example](../Docs/examples/performance.txt) on Vesper. Start with the body poses, then add the following in Animate. Each edit can be undone.

- **Add breathing** layers staggered spine, chest and shoulder motion over the clip. Undo before changing depth. **Surprise**, **Concern** and **Delight** animate the brows, eyelids and mouth over 36 frames from the current frame. The gesture strength slider affects these tools and lip sync.
- **Import WAV** uses the volume and pauses in a 16-bit PCM mono or stereo recording to drive jaw opening. Leave enough frames for the line at 24 fps. This does not identify words. **Play with voice** previews from the imported starting frame. Audio stays separate. After reopening, go to the starting frame and choose **Listen with WAV** to preview with the original recording.
- **Apply vowel cues** replaces the five vowel tracks over the chosen interval. Count from the current frame, begin with `0:-`, enter increasing frames with A, I, U, E or O, and finish with a dash for rest. For example, `0:- 4:A 8:I 12:-` takes half a second.
- **Loop hair smoothly** needs matching first and last poses. It warms up and blends the hair through the loop while keeping hand-posed strands. Use regular hair motion for an open-ended shot.
- **Simulate shoulder cape** adds a short mantle with a pinned seam, simulated by a separate Blender installation. Finish timing the body first. The cape uses a simplified torso for collision. Check hair and accessories in a back view. One cape per character, up to 240 frames. Other clips see the resting shape. The baked project and GLB work without Blender. The GLB uses many shape targets, so check your game importer and budget before shipping.

Batch equivalents include `breathe 70%`, `expression surprise 80%`, `voice Hello.wav 75%`, `visemes 0:- 4:A 8:I 12:-`, `physics hair-loop soft` and `physics cape`.

### Fights

Characters with a skeleton also get fight tools in Animate. **Join** puts clips end to end in a new one, **Place** stands a clip on a spot facing a direction, **Change speed** and **Freeze** set the timing, and **Hold** keeps a hand or foot on a joint, an object or one spot. **Open another character** shows a second project next to this one in Character, Rig and Animate, so a hand can hold on to the partner too. The partner follows the timeline and is never changed, saved or exported. Every change is one undo step. The no-mouse mode has the same tools as `clip`, `time`, `hold` and `partner`.

## Model study

In Character, choose Vesper and open **Sculpt face → Model study**. Keep this window beside the editor. Choose **Pin before**, then edit **Mouth depth** to move the mouth forward or back, or **Mouth curve** to lift or lower the corners. Both follow expressions. Shape controls require a recipe character with the standard expressive face. Projects with these two controls in use need format 8.

The window shows the paused expression from the front, three-quarter and side at the same scale, aligned to the head. **Profile** hides hair. **Clay** and **Mesh** isolate skin and expose the eye openings. **Styled** restores the character's hair and outfit. Separate scene objects stay hidden. Changing views clears the pinned comparison. **Save PNG** saves the live row.

In Character or Materials, choose **Anime** or **Soft** under Scene lighting. Raise **Hair sheen** to add highlights to the locks. **Model study → Light sweep** turns the light by −65° and +65° around the current angle. The middle panel uses your angle. Classic switches to Anime for this comparison only. The sheen is an aRigStudio rendering effect. It does not install a shader in Unity or Unreal. The mouth geometry and expression shapes travel with the GLB.

## Regression checks

From the Studio directory run the following with no other test instance active. The test writes to checks in its working directory.

```powershell
Start-Process -FilePath ..\Desktop\aRigStudio.exe -ArgumentList '--check' -WindowStyle Hidden -Wait
Get-Content checks/result.txt
```

Confirm result.txt has a fresh timestamp. Failures write error.txt. Check the GLBs with a glTF 2.0 validator as a separate step. Test fixtures cover save/load, binding, undo/redo, keyframing, styling, custom rigs, concave faces, hand dragging, manual pose discard and object placement. The rendered PNGs are for visual review. These tests do not certify compatibility with a specific game engine.

## Checks without Windows

The engine (projects, meshes, joints, skinning and glTF export) also builds on its own in `Engine`, which links to the same source files in this folder, and `Engine.Tests` holds its unit tests. From the repository root on any system with the .NET 10 SDK, run

```sh
scripts/check.sh
```

This compiles the whole desktop editor (using `EnableWindowsTargeting`) and runs the engine tests. On Windows, `scripts/check.ps1` also publishes the app and runs the `--check` regression above. GitHub Actions runs both on every pull request and keeps the rendered PNGs as a download on the run. Keep WPF types out of the files listed in `Engine/aRigStudio.Engine.csproj`; the engine build fails if one slips in.

## Code map

- Scene.cs, Polygon.cs and Rig.cs hold projects, geometry, joints and skinning. A skin point follows up to four joints (`Influence` in Scene.cs): `Blend`, `WeightC` and `WeightD` are the shares of joints B, C and D, and A gets the rest. Project `Format` is 2 because of this; Format 1 files open unchanged, since a two-joint weight is a four-joint weight with two empty slots, and `Engine.Tests/Fixtures/format1-bound.arig` is a real Format 1 file that a test opens. Code that edits weights should go through `ToMix()` and `Influence.From`, which merges, keeps the four strongest and rescales. Export writes each joint once, strongest first. The fitted figure's weights start from two joints per point by body region and are then evened out across the mesh (`Skin.Relax`, ten passes), so shoulders, hips and the base of the neck share up to four joints and crease far less (elbows, knees, wrists, ankles and the face are left alone); the Smooth weights button runs the same step on any bound mesh. The figure's skeleton has a collarbone (`leftShoulder`, `rightShoulder`) between chest and upper arm; the top of the shoulder and the outer chest follow it. `Scene.RaiseArm` (no-mouse: `raise left 90`) shares an arm lift between collarbone and upper arm: above 30 degrees the collarbone joins in, giving up to 20 when the arm is overhead, so the shoulder rises with the arm. On narrow-shouldered figures the skin under the arm still stretches more than it should at full lift. Turning only the upper arm still leaves the shoulder low. Projects saved earlier keep the skeleton they were saved with. Binding other meshes still starts every point on two joints; subdividing and hand editing can use all four.
- Clay.cs builds the figure and fitted skeleton. MeshTools.cs handles subdivision and mirrored pairs. Sculpt.cs implements the workspace and brushes. ClayTests.cs checks geometry and motion.
- Portrait.cs stores head coordinates and applies shape changes relative to the existing sculpt. PortraitPanel.cs hosts the face controls. PortraitPaint.cs produces the same skin and eye colors for the preview and GLB.
- Hair.cs builds a cap and swept locks from the saved style. HairPanel.cs provides the editor controls. The locks move with the crown and have no collision or secondary motion. Hidden hair stays in the project and is omitted from GLB.
- Hands.cs holds finger curls and grip presets (open, relaxed, fist, pinch) for skeletons with VRM-style finger joints, as Mira has, plus a three-view close-up of one hand's grip (`picture leftHand file.png`), drawn with the arm straight out whatever the pose. The curl axes assume finger joints lined up the way Mira's are; joints with the same names but another rest direction would curl the wrong way. The Rig panel shows grip buttons and a curl slider per finger when the character has finger joints. Nova, Aria, Wren and the fitted figure have no finger joints yet.
- Engine/MaleExpressions.cs holds the new male head's face shapes. Each is a few settings, such as how far the jaw drops, and one rule moves the skin and every line drawn on it.
- Engine/MaleBody.cs reshapes the shared base into the male bodies. Engine/SkinRefine.cs smooths the result. Engine/MaleHead.cs and Engine/MaleHands.cs replace the head and the hands with original ones when a recipe sets `face.maleHead` or `body.maleHands`: each is described as blended rounded forms, meshed, and joined to the body at a straight cut where both sides follow the same bones. The new head has no expressions yet.
- Engine/FaceFinish.cs holds the painted finishing touches (irises, highlights, lid shadow, lips). Anything new there is off unless a recipe asks for it, and existing characters must come out byte for byte the same.
- Picture.cs is the CPU rasterizer with depth and picking buffers, plus PNG reading and writing, with no window. Viewport.cs shows its result in the editor and draws the joint and brush overlays.
- Engine/Blender.cs is the link to a separately installed Blender: it finds Blender, checks a prop recipe (`props/`), runs `Blender/build_prop.py` with no window and lays Blender's eight pictures out as a turnaround sheet. Engine/BatchProp.cs adds the `build-prop` and `prop-settings` instructions. Engine/PropSettings.cs reads a recipe's adjustable settings and works out its formulas, so Blender only ever gets plain numbers. PropMenu.cs has the settings window. The Python script is GPL like Blender (`Blender/README.md`); nothing else here needs Blender.
- Batch.cs is the no-mouse mode: instruction files, turnaround sheets, and the posing helpers the editor shares. `Cli` is a small command-line program around it for any system. See `Docs/NoMouseMode.md`.
- Window.xaml, Editor.cs, Input.cs and Inspect.cs implement the desktop editor.
- Engine/Clips.cs holds the animation clips and easing. The clip being edited lives in the ordinary Scene fields and the others are stored beside it, so code that changes an object's or joint's values must go through `Scene.AllPoses()`. `Easing.Sample` is the only place that works out a pose between keys. Engine/BatchClips.cs adds the `clip` and `ease` instructions.
- Engine/MotionFile.cs is an outside animation as every reader hands it over: joints, a neutral pose, and each joint's turn and place at any time. MotionFbx.cs, MotionGltf.cs and MotionBvh.cs read the formats, MotionNames.cs works out which joint is which, and MotionRetarget.cs fits the movement to the character and records it as a clip. Engine/BatchMotion.cs adds the `motion` instruction and MotionPanel.cs the button in Animate. Files are untrusted: a damaged one has to end in an InvalidDataException with a plain message.
- Engine/SceneTree.cs holds attached objects, groups, hiding and locking. Code that draws, measures or picks objects loops over `Scene.Shown()`, never `Scene.Props`. Engine/BatchObjects.cs adds the `object` instructions.
- FightPanel.cs has the fight tools in Animate, on top of Engine/ClipMoves.cs, Engine/Contacts.cs and Engine/Stage.cs. `OnStage` decides in which modes the partner is drawn: never where a click picks or paints a surface, because both characters' surfaces have the same names.
- Timeline.cs handles playback and key editing. Export.cs writes glTF 2.0 binary scenes.
- MaterialMerge.cs gathers a built-in character's materials into a handful for the Unreal and Unity exports: materials are grouped by name (skin, face, hair, clothes, accessories; see-through and cut-out ones apart), each group is painted onto one texture sheet with tints baked in, mesh parts that end up sharing a material are joined, and unused data is dropped. The neutral export and objects the user added are untouched.
- ExportProfiles.cs lists the bone names each export choice uses (Blender and other tools, which keeps the editor's names; Unreal; Unity). `Export.Glb(scene, rig, profile)` renames bones as its last step; for Unreal and Unity it also numbers any other object that shares a bone's name, and merges materials first (MaterialMerge.cs). For Unreal it also puts the face in the same mesh as the body (`JoinFaceToBody`), because Unreal makes a separate Skeletal Mesh from each mesh in the file. A new built-in bone needs a name in every profile; an engine test fails until it has one. `Docs/ImportTests.md` has the by-hand import test for each engine.
- Engine/AnimeLook.cs puts each part's shading numbers in Unreal and Unity exports and writes the engine's kit beside them. The kits are in `GameKits`; `GameKits/Shared/aRigAnime.hlsl` is a copy of Engine/AnimeShader.cs and has to change with it (see `scripts/look-parity`). Engine/AvatarPaint.cs paints an avatar's textures with the same shader.
- Engine/Vrm1.cs turns the 0.x block into VRM 1.0 when that is asked for, and works out which moods must hold back the blink.
- Engine/Vrm.cs writes a recipe character as a VRM 0.x avatar for VTuber programs, by adding the VRM block to the ordinary GLB. Engine/FaceTracking.cs derives the 52 face tracking shapes from the character's own face shapes; they are lent to the rig only while the file is written. VRM hair springs have no angle limit, so the export adds its own collision spheres down the back and thighs. A recipe's `face.own` is built in before hair and clothes are fitted, which is why the face sliders start from it and reset to it.
- Program.cs contains startup and the test harness.

Coordinates use metres, Y up, with a front-facing character looking along +Z. The GLB reader is specific to the embedded models. Mesh import currently supports OBJ geometry only. Export profiles do not change units or axes, because each engine's glTF importer converts those itself. The GLB exporter retains the original materials and uses sampled local rotations, translations and facial weights at 24 frames per second.

## Generated faces

The engine can design a face without opening the editor. For example, use the following in a C# project referencing the engine.

```csharp
var plan = Studio.Figure.Iris with { Waist = .93f, Hips = 1.08f };
var body = plan.Create();
body.ShapeFace(new Studio.FaceShape(Jaw: -.25f, Nose: .3f, ChinDepth: .1f));
body.Hair = new Studio.HairStyle(Color: 0x373158, Tips: 0x7961a0);
body.Paint = new Studio.FacePaint(Iris: 1.05f, Color: 0x357ed6, Smile: .45f);
var scene = new Studio.Scene { Model = "Empty", Props = [body], Joints = plan.Skeleton() };
scene.Colors[body.Id] = "F7CDBB";
var rig = new Studio.Rig("Empty");
rig.Update(scene);
body.Skin = plan.Bind(body, rig);
scene.Save("Study.arig");
Studio.Scene.Write("Study.glb", Studio.Export.Glb(scene, rig));
```

The generated expression is static. The surface coordinates follow the mesh through sculpting, subdivision and posing. Earlier figures keep their existing geometry and appearance until you choose Edit face. Opening a project with an older editor and saving it there can strip the new settings.
