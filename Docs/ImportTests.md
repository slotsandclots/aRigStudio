# Import tests for Unreal and Unity

*Milestone M2. Plain steps for checking that an exported character drops into each engine. The cloud build can only check the file itself, so these are run on a PC. Write down what you see next to each step, including anything that needed fixing by hand: every fix-up is a bug for us.*

## Before either test

1. Open aRigStudio and choose **Mira**.
2. Choose **Animate**, click **Load wave example**.
3. Click **Export GLB**. In the save window, open **Save as type** and pick the engine:
   - **For Unreal Engine** for the Unreal test. Save as `Mira_Unreal.glb`.
   - **For Unity** for the Unity test. Save as `Mira_Unity.glb`.

The three choices produce the same character. The engine choices rename the bones to follow each engine's naming, and gather the character's many materials (28 for Mira) into a handful that share texture sheets, because every material is a slot to set up and a separate draw in a game. "For Blender and other tools" keeps the editor's own names.

## Unreal test

Use the same Unreal version as the Last Stop Motel project.

1. Drag `Mira_Unreal.glb` into the Content Browser. Leave the import window as it is and import. You should get one Skeletal Mesh with the face in it, one Skeleton, one Physics Asset and one Animation Sequence, plus materials and textures.
2. **Skeleton:** open the skeleton it made. The bones should read `root`, `pelvis`, `spine_01`, `spine_02`, `spine_03`, `neck_01`, `head`, `clavicle_l`, `upperarm_l`, `lowerarm_l`, `hand_l`, `thigh_l`, `calf_l`, `foot_l`, `ball_l`, the same with `_r`, and fingers such as `index_01_l`.
3. **Size and facing:** drop the character into a level next to the default mannequin. She should stand upright on the floor, about 1.6 m tall, facing the same way as the mannequin.
4. **Skin:** in the skeleton editor, turn an upper arm and a thigh. The body should bend with the bone and nothing should be left behind.
5. **Face shapes:** open the skeletal mesh and look at its Morph Target list. It should list 54 face shapes (Unreal leaves out the ones that move nothing), and dragging one should move the face.
6. **Materials:** there should be 8 material slots: `skin_body`, `skin_face`, `face`, `face_iris`, `face_soft`, `hair`, `clothes` and `accessories`. Check that colours and textures look right, and look closely at the eyes, lashes and brows: `face_soft` holds the see-through parts and `face_iris` the cut-out iris, and those are the ones most likely to need a setting changed in the engine. Then move the camera about 10 metres away and look at the skirt's waist and the trims: a thin line of the wrong colour there means neighbouring patches on a texture sheet are bleeding into each other. Note anything that looks different from the editor.
7. **Animation:** open the Animation Sequence that came in with the file (`Mira_Unreal_Anim`: Unreal names it after the file, not the clip) and play it. She should wave.
8. **Optional, Unreal 5.4 or newer:** right-click a mannequin animation, choose **Retarget Animations** and pick Mira as the target. Note whether Unreal lines the bones up by itself. Mannequin animations are not expected to play on her without this step: her bones use the mannequin's naming, but she rests in a T-pose with fewer bones.

### The anime look in Unreal

Exporting for Unreal also makes a folder, **aRigStudio anime look (Unreal Engine)**, beside the GLB. Its README.txt has the full steps and settings.

1. Turn on the plugins **Python Editor Script Plugin** and **Editor Scripting Utilities** (once per project).
2. Select the imported Skeletal Mesh (all of them if there are several), choose **Tools > Execute Python Script** and pick `apply_anime_look.py` from that folder.
3. Compare her with the editor: two-tone shading on skin and cloth, the band of light on the hair, dark outlines, lashes without a pale edge. In a Post Process Volume set **Tone Curve Amount** and **Expand Gamut** to 0 first, or Unreal's own film colours get in the way.
4. Turn the level's sun. The shading should follow it. Then set `FollowSun` to 0 in `MPC_LookSettings`: the shading should look as in the editor from every side.
5. Run `remove_anime_look.py`. She should have her ordinary materials back.
6. Note the Unreal version, and copy any red lines from the Output Log.

### Props in Unreal

1. Drag the prop's GLB in. A prop with glass arrives as two Static Meshes, the solid part and one ending in `_glass`. Place both at the same spot.
2. **Nanite:** Unreal turns Nanite on for imported props. In a project where Nanite cannot run, such as one that does not target Shader Model 6, Unreal shows a rough stand-in with mangled lettering. If you see that, untick **Build Nanite** when importing, or turn Nanite off on the mesh.
3. **Collision:** a prop built with `for unreal` carries simple shapes. Open the mesh and choose Show > Simple Collision: they should follow the prop, with doorways and the space under tables open. The Content Browser should hold no meshes named `UCX_...`. Then press Play and walk into it. Props built without `for unreal` have none. This has not been tried in Unreal yet.

### Places in Unreal

Not tried in Unreal yet. The cloud checks the script's arithmetic against a stand-in for Unreal, which can't show whether Unreal behaves as expected.

1. Build `Docs/examples/places.txt`, or choose **Build a place** in the editor, and follow "In Unreal" in `places/README.md` with an empty level open.
2. The Output Log should end with "placed 37 copies of 18 pieces from Motel room". Note any line starting with `aRigStudio:` that says collision shapes were missing.
3. **Layout:** compare the level with the sheet, and look for walls that are turned, mirrored or out of line.
4. **Collision:** press Play, walk through both doors, and try to walk through a wall, a window and a bedside table.
5. In the market lane, walk up a hill. You should neither sink in nor float.
6. **Again:** run the script a second time. Nothing should be doubled, and anything else in the level should be untouched.
7. **Lighter versions:** in the market lane, open the mesh `lantern` from the Content Browser. Under **LOD Settings** it should have 3 LODs, with 11,496, 1,876 and 1,064 triangles, and the same 10 materials as before, with none listed twice. There should be no folder called `_lighter_versions` in `/Game/aRigStudio/Market_lane`. Note any line in the Output Log that ends in "far away" or mentions lighter versions.
8. Turn **Nanite** off on that mesh, apply, and check that its collision is unchanged (Show > Simple Collision). In the level, set the view to **Level of Detail Coloration > Mesh LOD Coloration** and walk away from a lantern: the colour should change at about 10 and 56 metres (at a 90 degree field of view). Back in the normal view, walk the same way again: you should not see it change shape, colour or shading.
9. Turn Nanite on again. The lantern should look the same at every distance and Unreal should pick the detail by itself.
10. Run the script a second time and open `lantern` again. It should still have 3 LODs, not 5.
11. **Stairs, floors and roofs:** in the two-storey house, press Play and walk in at the front door, up the stairs and across the upper floor, then down again. You should glide up without catching on a step or on the edge at the top, not bump your head, and not get through the railing. Go outside and check that the roof has no gaps where it meets the walls.

## Unity test

Install **glTFast** once. In Window → Package Management → Package Manager, click **+**, choose **Install package by name** and enter `com.unity.cloud.gltfast`. Use version **6.22.0** for the tested setup. In Unity 6000.7.0f1 we reproduced a `SortAndNormalizeBoneWeightsJob` error on 6.10.3. Reimport the GLBs after updating.

1. Drag `Mira_Unity.glb` into the Project window.
2. **Skeleton:** drag her into the scene and unfold her in the Hierarchy. Next to `mira` and `mira_face` (the body and face meshes) is the skeleton. Its bones should read `Root`, `Hips`, `Spine`, `Chest`, `UpperChest`, `Neck`, `Head`, `LeftShoulder`, `LeftUpperArm`, `LeftLowerArm`, `LeftHand`, `LeftUpperLeg`, `LeftLowerLeg`, `LeftFoot`, `LeftToes`, the same with `Right`, and fingers such as `LeftIndexProximal`.
3. **Size and facing:** she should stand upright on the ground, about 1.6 units tall, facing along the blue (Z) arrow.
4. **Skin:** rotate `LeftUpperArm` and `LeftUpperLeg`. The body should bend with the bone.
5. **Face shapes:** select the face mesh. The Skinned Mesh Renderer should list the face shapes under BlendShapes, and dragging one should move the face.
6. **Materials:** there should be 8 materials, named as in the Unreal test. Check that colours and textures look right, especially the eyes, lashes and brows, and from far away as in the Unreal test.
7. **Anime look:** exporting for Unity also makes a folder, **aRigStudio anime look (Unity)**, beside the GLB. Drag that whole folder into the Project window once, then right-click the GLB and choose **aRigStudio > Set up the anime look**. Drag the new `Mira_Unity (anime)` prefab into the scene and compare it with the editor: two-tone shading, the band of light on the hair, outlines, brows showing faintly through the fringe. Try it with the Universal Render Pipeline and, if you can, with the Built-in one. Note the Unity version and any red lines in the Console.
8. **Animation:** select `Mira_Unity.glb` in the Project window. In the Inspector set **Animation** to **Legacy** and click **Apply**. Drag her into the scene and press Play. She should wave. (With the default setting, Mecanim, the clip is imported but not hooked up to anything.)

### Repeat the Studio edition check

1. For each of `celeste-studio`, `vesper-studio`, `nyx-studio` and `lyra-studio`, run `recipe <name>`, `pose relax`, `face-study` and `export <Name>-unity.glb for unity`. Use the filenames below.
2. Copy one exported Unity anime kit into a clean project's Assets folder. Import `Celeste-unity.glb`, `Vesper-unity.glb`, `Nyx-unity.glb` and `Lyra-unity.glb` directly under Assets. Wait for the four anime prefabs to appear. If needed, select the GLBs and use **Assets → aRigStudio → Set up the anime look**.
3. Copy [StudioEditionCheck.cs](../scripts/Unity/StudioEditionCheck.cs) into Assets/Editor. Run **Tools → aRigStudio → Check Studio editions** or use `-executeMethod StudioEditionCheck.Run` in batch mode. Check the Console for one result per character. The check uses temporary instances and leaves the prefabs unchanged.

## Known limits and open questions

- **Tried in Unreal 5.9 on Dec 21, 2026**, in an empty project with the default import settings: Mira, Celeste (a recipe character), the potion bottle and the snack machine. Size, uprightness, bone names, materials, face shapes and the wave all came through. The run found two faults, both fixed: a recipe character arrived with no face, and every character arrived as two Skeletal Meshes, body and face. Not tried: comparing her with the mannequin, turning bones by hand, and retargeting (steps 3, 4 and 8).
- **Unity 6000.7.0f1 with glTFast 6.22.0** imported all four Studio editions in batch mode. Each had two skinned meshes, 56 facial blend shapes, a five-second Face study and 11 anime material slots. Check lighting, outlines and visual parity in a rendered scene separately. The Mira walkthrough and the Unreal anime kit still need in-engine verification.
- **Unreal:** the export aims at Unreal's retargeting, not at sharing the mannequin's own skeleton. Sharing it directly would need the mannequin's A-pose, bone directions and full bone set, which is a much larger change.
- **Unity:** glTFast has no Rig tab, so a GLB cannot be set up as **Humanoid** in the Inspector. The bone names equal Unity's `HumanBodyBones` names, which leaves two ways forward: ship a small Unity editor script that builds the Humanoid Avatar from those names, or add FBX export for Unity. That is a decision for Noble.
- A joint you add in the editor is called "Joint 1", with a space. Note whether either engine changes that name on import.

## VTuber program test

Not yet run in a real VTuber program. The file has been opened in three-vrm, a browser viewer, where expressions, blinks and hair worked, and the colours, hair shine and shadows matched the editor closely. Avatars use MToon, the shading VTuber programs share, with textures painted by the editor's own shader.

1. Open a recipe character such as Celeste, click **Export GLB** and choose **For VTuber programs** in **Save as type**.
2. Open the `.vrm` file in VSeeFace, Warudo or VMagicMirror.
3. She should stand facing you with her arms following the program's own idle pose.
4. Blink, talk and smile at the camera. Her eyes and mouth should follow. With an iPhone face tracker, turn on Perfect Sync (the name varies) and try raised brows, puffed cheeks and tongue out.
5. Nod and turn your head. Hair should swing and stay outside the body.
6. Export her again with **For VTuber programs that read VRM 1.0** and open that file in a program that reads VRM 1.0. Turn on the happy expression and blink: her eyes should stay in their smile. In the older kind of file a full blink on top of a full smile still breaks them, because that format has no way to hold the blink back. Face tracking that sends its own eye shapes (Perfect Sync) may skip this rule in some programs.
7. Hold her next to the editor's picture. The band of light on the hair should slide as she turns, and black leather and gold should look as they do in the editor.
