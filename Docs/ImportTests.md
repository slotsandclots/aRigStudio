# Import tests for Unreal and Unity

*Milestone M2. Plain steps for checking that an exported character drops into each engine. The cloud build can only check the file itself, so these are run by hand on a PC. Write down what you see next to each step, including anything that needed fixing by hand: every fix-up is a bug for us.*

## Before either test

1. Open aRigStudio and choose **Mira**.
2. Choose **Animate**, click **Load wave example**.
3. Click **Export GLB**. In the save window, open **Save as type** and pick the engine:
   - **Unreal Engine bone names** for the Unreal test. Save as `Mira_Unreal.glb`.
   - **Unity bone names** for the Unity test. Save as `Mira_Unity.glb`.

The three choices produce the same character. Only the bone names differ, so each engine recognises the skeleton. "Neutral bone names" is the editor's own naming and is the right choice for Blender and other tools.

## Unreal test

Use the same Unreal version as the Last Stop Motel project.

1. Drag `Mira_Unreal.glb` into the Content Browser and accept the import window's defaults.
2. **Skeleton:** open the skeleton it made. The bones should read `root`, `pelvis`, `spine_01`, `spine_02`, `spine_03`, `neck_01`, `head`, `clavicle_l`, `upperarm_l`, `lowerarm_l`, `hand_l`, `thigh_l`, `calf_l`, `foot_l`, `ball_l`, the same with `_r`, and fingers such as `index_01_l`.
3. **Size and facing:** drop the character into a level next to the default mannequin. She should stand upright on the floor, about 1.6 m tall, facing the same way as the mannequin.
4. **Skin:** in the skeleton editor, turn an upper arm and a thigh. The body should bend with the bone and nothing should be left behind.
5. **Face shapes:** open the skeletal mesh and look at its Morph Target list. It should list the face shapes, and dragging one should move the face.
6. **Materials:** note how many material slots there are and whether the colours and textures look right. (Today this is 28 slots; cutting it down is a later M2 step.)
7. **Animation:** open the animation that came in with the file and play it. She should wave.

## Unity test

Unity does not read GLB files by itself. Install Unity's free **glTFast** package once (Window > Package Manager > add by name: `com.unity.cloud.gltfast`).

1. Drag `Mira_Unity.glb` into the Project window.
2. **Skeleton:** drag her into the scene and unfold her in the Hierarchy. The bones should read `Root`, `Hips`, `Spine`, `Chest`, `UpperChest`, `Neck`, `Head`, `LeftShoulder`, `LeftUpperArm`, `LeftLowerArm`, `LeftHand`, `LeftUpperLeg`, `LeftLowerLeg`, `LeftFoot`, `LeftToes`, the same with `Right`, and fingers such as `LeftIndexProximal`.
3. **Size and facing:** she should stand upright on the ground, about 1.6 units tall, facing along the blue (Z) arrow.
4. **Skin:** rotate `LeftUpperArm` and `LeftUpperLeg`. The body should bend with the bone.
5. **Face shapes:** select the face mesh. The Skinned Mesh Renderer should list the face shapes under BlendShapes, and dragging one should move the face.
6. **Materials:** note how many materials there are and whether the colours and textures look right.
7. **Animation:** play the animation clip that came in with the file. She should wave.

## Not known yet

- Nothing from aRigStudio has been opened in Unreal or Unity so far. These tests are the first time.
- Whether Unity can set this character up as a **Humanoid** (for sharing animations between characters) straight from a GLB is not confirmed. If it cannot, the plan needs another export format for Unity, and that is a decision to bring back to Noble.
