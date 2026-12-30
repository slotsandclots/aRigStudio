aRigStudio anime look for Unity
===============================

This makes your character look in Unity the way it looks in aRigStudio: the
same two-tone or soft shading, the same hair shine, and an ink outline. It
works in the Universal Render Pipeline and in the Built-in one, but not in the
High Definition one (HDRP).

The Studio edition characters imported with their anime materials in Unity
6000.7.0f1 with glTFast 6.22.0. Check the final lighting in your own scene.


ONCE FOR EACH PROJECT
---------------------
1. Install Unity's free glTFast package, which reads GLB files: open the
   Package Manager, click +, choose "Install package by name" and enter
   com.unity.cloud.gltfast and version 6.22.0. If an older importer reports
   SortAndNormalizeBoneWeightsJob, update it and reimport the GLB.
2. Drag this whole folder into the Project window. One copy is enough for all
   your characters. A second copy gives errors.


FOR EACH CHARACTER
------------------
1. Drag the GLB you exported with "For Unity" into the Project window.
2. A prefab with "(anime)" after its name appears beside it. Drag that one
   into your scene.

If no prefab appears, right-click the GLB and choose aRigStudio > Set up the
anime look. The Console window says what is missing.


SETTINGS YOU CAN CHANGE
-----------------------
Open the folder "... anime look" beside the character, select all the
materials in it, and change them together in the Inspector:

  Light from the scene's sun      On: the light comes from your Directional
                                  Light. Off: from the editor's own light,
                                  which moves with the camera.
  Take on the sun's colour        0 keeps the editor's colours. 1 makes the
                                  character darken at night and turn warm at
                                  sunset.
  Shadows from the scene ...      0 is the clean anime look. 1 lets shadows
                                  fall on the character, its own included.
                                  Universal Render Pipeline only.
  Soft painted look               Off is the two-tone anime look.
  Outline, Width                  The ink line around the character.

A new export of the same character keeps your settings. To go back to the
editor's, right-click the GLB and choose aRigStudio > Reset the anime look to
the exported file.


GET THE COLOURS RIGHT
---------------------
Tonemapping and Color Adjustments in a Volume change the whole picture,
including the character. Set Tonemapping to None to see the editor's colours.


IF SOMETHING IS MISSING (UNIVERSAL RENDER PIPELINE)
---------------------------------------------------
Open your project's Universal Renderer asset and look at these two settings:

- No outline: set Depth Priming Mode to Disabled.
- Brows do not show through the hair: set Rendering Path to Forward or
  Forward+. With Deferred they stay hidden.


TAKING IT OFF AGAIN
-------------------
Use the GLB itself in your scene instead of the "(anime)" prefab. It was never
changed. You can delete the prefab and the "... anime look" folder.


WHAT IS DIFFERENT FROM THE EDITOR
---------------------------------
- The light comes from your scene unless you switch that off, so shadows on
  the character sit somewhere else than in the editor.
- The editor draws outlines on the finished picture. Unity draws a slightly
  larger dark copy behind the character. The outer edge looks much the same,
  but fine lines inside, such as between strands of hair, are missing.
- Lamps other than the sun do not light the character.
- The editor's finishing effects, such as soft contact shadows, glow around
  bright parts and film colours, are not part of this.
