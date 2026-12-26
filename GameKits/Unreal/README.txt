aRigStudio anime look for Unreal Engine
=======================================

This makes your character look in Unreal the way it looks in aRigStudio: the
same two-tone or soft shading, the same hair shine, and an ink outline.

It is made for Unreal Engine 5.4 to 5.9. It has been checked against Epic's
documentation, but not yet in every one of those versions. If something looks
wrong, tell us your Unreal version and what you see.

Keep all the files in this folder together, next to the GLB you exported.


ONCE FOR EACH PROJECT
---------------------
1. In Unreal, open Edit > Plugins.
2. Search for "Python" and tick "Python Editor Script Plugin".
3. Search for "Scripting" and tick "Editor Scripting Utilities".
4. Restart Unreal if it asks you to.


FOR EACH CHARACTER
------------------
1. Drag the GLB into the Content Browser and import it with the settings
   Unreal suggests.
2. In the Content Browser, click the character's Skeletal Mesh once, so that
   it is selected. It is the one with the pink line under its picture.
   If there are more of them, or you gave the character objects that came in
   as Static Meshes (light blue line), hold Ctrl and click those too. Unreal
   5.8 and newer often splits a character like that. To get one mesh instead,
   choose "Combine All That Use Same Skeleton" for Combine Skeletal Meshes in
   the import window.
3. Choose Tools > Execute Python Script (in some versions it is in the File
   menu) and pick apply_anime_look.py from this folder.
4. Wait. The first time, Unreal has to prepare the new materials, which can
   take a few minutes. A message tells you when the script is done.

Everything the script makes goes in a new folder next to each mesh, named
after it, such as Mira_AnimeLook. On the mesh it changes only which materials
it uses. No other character or material is touched.

You can run it again whenever you like, for example after exporting and
importing the character again. Settings you changed yourself are kept.


GET THE COLOURS RIGHT (WORTH DOING)
-----------------------------------
Unreal changes the colours of the whole picture before you see it, like a film
camera would. White turns light grey and bright colours look duller. This is
the "tone mapper", and a material cannot switch it off. To see the colours
from the editor:

1. Add a Post Process Volume to your level (or select the one you have).
2. In its Details, tick "Infinite Extent (Unbound)".
3. Search for "Tone Curve Amount", tick it and set it to 0.
4. Search for "Expand Gamut", tick it and set it to 0.
5. If bright parts look foggy, search for "Bloom" and set its Intensity to 0.

This changes the rest of your level too. If you would rather keep Unreal's
film look, skip this and raise Brightness a little (see below).

Unreal also brightens dark scenes and darkens bright ones by itself. The
script already keeps your character steady while that happens. If the
background slowly turns too dark or too bright in close-ups, search for
"Metering Mode" in the Post Process Volume and set it to Manual.


SETTINGS YOU CAN CHANGE
-----------------------
Open MPC_LookSettings in the character's new folder. Every part of the
character follows it. Change the "Default Value" of:

  Brightness          1 is the same as the editor.
  IgnoreAutoExposure  1 keeps the character's colours steady. 0 lets the
                      camera brighten and darken it with the scene.
  FollowSun           1 lights the character from the level's sun. That is a
                      Directional Light with "Atmosphere Sun Light" ticked,
                      as in Unreal's own starting levels. With no sun, or at
                      night, the editor's light is used.
                      0 always uses the editor's light, which stays in the
                      same place as seen from the camera.
  SoftLook            0 is the anime look, 1 is the soft painted look.
  ShadowDepth         How dark the shaded side is.
  RimStrength         The bright edge around the character.
  HairSheen, SkinGlow, BounceLight, Reflections
                      The editor's extra effects.
  ExtraGlow           Above 0, shiny and glowing parts get brighter than
                      white, so that Unreal's Bloom makes them glow.
  OutlineOn           1 draws the ink outline, 0 leaves it out.
  OutlineWidth        1 is one pixel wide on a 1080p screen.
  OutlineMaxCm        The widest the ink may get, in centimetres. It keeps
                      characters far away from turning black.
  OutlineStrength     How strong the ink is, from 0 to 1.
  The colours         KeyColor is the light, ShadeColor tints the shaded side,
                      OutlineColor is the ink.

To go back to the settings from the editor, delete MPC_LookSettings and run
apply_anime_look.py again.


TAKING IT OFF AGAIN
-------------------
1. Select the same meshes in the Content Browser.
2. Run remove_anime_look.py the same way. The character gets back the
   materials it had before.
3. Delete the character's "_AnimeLook" folder if you do not need it any more.
   Do this last: the script needs that folder to know what to put back.


WHAT IS DIFFERENT FROM THE EDITOR
---------------------------------
- With FollowSun on, the light comes from your level, so shadows on the
  character sit somewhere else than in the editor. Set it to 0 to compare.
- Shadows of other things do not fall on the character, and lamps in the level
  do not light it. The character does cast its own shadow.
- The editor draws the outline on the finished picture. Unreal draws it as a
  slightly larger dark copy behind the character. The outer edge looks much
  the same, but some fine lines inside, such as between strands of hair, are
  missing. The line can break at very sharp corners.
- See-through parts, such as lashes and sheer stockings, have no outline.
- Brows and lashes do not show through the hair in front of them.
- The editor's finishing effects, such as soft contact shadows and film
  colours, are not part of this.
- In Unreal 5.4 and 5.5 all parts share one ink, so its colour follows each
  part less closely. From 5.6 on every part has its own.
- In a level with fog, the character fades into the fog like everything else.


IF IT DOES NOT WORK
-------------------
- "The GLB file this character came from was not found": put the GLB back
  where it was when you imported it. Or open apply_anime_look.py in Notepad
  and write its place in GLB_PATH near the top.
- "This GLB does not carry the anime look": export the character again from
  the newest aRigStudio, and pick "For Unreal Engine" in "Save as type".
- The character is grey with a checker pattern: Unreal is still preparing the
  materials. If it stays that way, open Window > Output Log, copy the red
  lines and send them to us.
- The character is not lit from where the sun is: check that the Directional
  Light has "Atmosphere Sun Light" ticked.
