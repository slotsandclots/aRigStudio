# No-mouse mode

aRigStudio can be driven without its window. You write a short list of instructions in a text
file, the program carries them out, and it saves pictures you can look at. This is how Claude
changes a character and shows Noble the result from every side.

It is the first milestone (M1) of `Docs/DesignPlan.md`.

## Running a list of instructions

On Windows, with the built editor:

```powershell
Desktop\aRigStudio.exe run my-instructions.txt
```

On any system with the .NET 10 SDK (this is what Claude uses in the cloud):

```sh
dotnet run --project Cli -c Release -- run my-instructions.txt
```

Both use the same engine as the editor, so a project saved here opens in the editor and the
other way round. Files named in the instructions are found and saved next to the instruction
file. What happened is written to `my-instructions.txt.log.txt`. If a line cannot be done, the
program stops there and the log says which line and why.

By default, outputs must stay in the instruction file's folder or a subfolder.
Use ordinary folders without symbolic links or junctions. Input files can still
come from a shared library. For a trusted job that needs to write elsewhere,
add `--allow-outside-output` **when launching** either version of the program.
For example, `Desktop\aRigStudio.exe run my-instructions.txt --allow-outside-output`
allows this run to replace files anywhere your account can write. The instruction
file itself cannot enable this option.

## A first example

`Docs/examples/mira-longer-hair.txt` changes Mira, makes a picture sheet, and takes the change back:

```
new Mira
sheet mira-before.png

set hairLength 1.6
color hair #6C96F3
face Joy 0.8
sheet mira-after.png

undo 3
sheet mira-undone.png
```

## The turnaround sheet

`sheet name.png` saves one picture with eight views:

| Top row | Bottom row |
| --- | --- |
| Front | From above (the face points to the bottom of the picture) |
| Left side (the character's own left) | From below (the face points to the top) |
| Back | Face close-up |
| Right side | Three-quarter view |

The four views in the top row share one scale, so sizes can be compared between them.

## Instructions

One instruction per line. Anything after a `#` is a note for people and is ignored, except a
colour such as `#6C96F3`. Capital letters do not matter, and `hairLength`, `hair-length` and
`hair_length` all mean the same.

### Start or open

| Instruction | What it does |
| --- | --- |
| `new Mira` | Starts a fresh scene with a built-in character: `Mira`, `Nova`, `Aria` or `Wren`. `new Empty` starts with nothing. |
| `open hero.arig` | Opens a saved project. |

### Start with a dressed character

Use `recipe celeste`, `recipe vesper` or `recipe my-character.json`. These commands start a new scene. Saving an `.arig` captures the design, so editing the JSON later does not change the saved character. Reopen it with the matching app and its bundled vendor folder.

For [four portrait studies](examples/studio-editions.txt) use `recipe celeste-studio`, `recipe vesper-studio`, `recipe nyx-studio` or `recipe lyra-studio`. In a recipe, `face.eyes.detail` ranges from 0 (original eye texture) to 1 (full iris detail). Vesper uses `"style": "layered-bob"` with `"finish": 1` under `hair`. Vary the tip lengths with `hair.back.vary` and turn the ends out with `hair.sides.flare`.

Use `sculpt-face` on a recipe character. Each setting goes from −1 to 1. Try
`eyeTilt`, `eyeOpening`, `eyeSize`, `jawWidth`, `cheeks`, `chinLength`, `chinRoundness`, `chinDepth`,
`noseDepth`, `noseBridge`, `noseHeight`, `noseWidth`, `mouthWidth`, `mouthHeight`, `mouthDepth`, `mouthCurve`, `lipFullness`,
`faceLength`, `eyeLength`, `lidArch`, `lowerLid`, `browTilt`, `browArch`, `browThickness` and `browHeight`. One line is one undo step. `sculpt-face reset`
restores the original base proportions. The shape applies to all expressions
and keyframes. See [face-study.txt](examples/face-study.txt).

Run [model-study.txt](examples/model-study.txt) for still comparisons. `study profile face.png 384` writes three square views of the current expression in one PNG. Panel size is optional, from 128 to 768 pixels, default 384. Use a filename without spaces. Replace `profile` with `clay` for untextured skin, `mesh` for triangles, `styled` for hair and costume, or `light` for a fixed three-quarter view with three light angles. Separate scene objects stay hidden. Use `look anime` or `look soft` and `hair-sheen 0.8` to see moving highlights. The range is 0 to 1. The default is off.

### Build a figure and edit its face

Try [portrait.txt](examples/portrait.txt). Each line is one undo step. Give settings in any order.
For a full example with layered hair, a fitted skeleton and both game exports, try
[iris.txt](examples/iris.txt). Adjust the first line to change its proportions.

```text
figure height 1.76 head 95% hips 1.1
shape jaw -0.3 cheeks 0.2
paint color #357ED6 brow 0.2 smile 0.6
hair length 0.48 sweep -0.3 color #493565 tips #D597B8
fit
turn head 0 20 0
picture face portrait.png
```

`figure` starts a **new scene**. Used alone it makes the default figure. Height is in metres
(1.25 to 2.15, default 1.72). Other settings start at 1.

| Figure setting | Range |
| --- | --- |
| head | 0.82 to 1.4 |
| build | 0.79 to 1.18 |
| shoulders | 0.86 to 1.23 |
| legs | 0.78 to 1.18 |
| chest, waist, hips, thighs, calves, arms | 0.8 to 1.2 |
| bustDepth, seatDepth | 0 to 2 |

`fit` adds the figure's skeleton once. Do this before moving the figure or posing it with
`turn` or `reach`. Use `shape` and `paint` before or after fitting. They change every frame
and keep any settings you leave out.

| Command | Settings | Range or choices |
| --- | --- | --- |
| shape | jaw, cheeks, chin (length), chinWidth, chinDepth, nose, lips | −1 to 1, with 0 restoring the original 3D shape |
| paint | eyeWidth, opening, spacing | 0.75 to 1.16, 0.56 to 1.28, 0.84 to 1.13 respectively |
| paint | iris, lashes, mouth | 0.68 to 1.25, 0.55 to 1.4, 0.65 to 1.45 respectively |
| paint | tilt, brow, arch, smile | −1 to 1 |
| paint | blush, part (mouth opening) | 0 to 1 |
| paint | color | Iris colour such as `#357ED6` |
| paint | pupil | round or slit |
| paint | visible | on or off |

These edits require a scene containing just one generated figure or head study with face
controls already enabled. Older projects without those controls stay unchanged. Only a
full figure can take a skeleton. Use `face` below for built-in characters.

### Hair for a generated figure or head study

Use `hair on` for the default style, or start with a line like
`hair length 0.52 fringe 95% curl 0.7 color #49549B tips #92B6EF`.
Each line changes only the settings you name and counts as one edit when it changes the style.
Use `list` to see the current settings.

| Setting | Range | Default |
| --- | --- | --- |
| length | 0.14 to 0.66 metres on a standard head, scaled to your head size | 0.42 |
| fringe | 0.65 to 1.18 | 1 |
| sweep | −1 to 1 | 0.25 |
| volume | 0.85 to 1.22 | 1 |
| curl | 0 to 1 | 0.55 |
| color | Six-digit base colour | `#49549B` |
| tips | Six-digit colour at the ends | `#92B6EF` |

`hair off` hides the hair and keeps the settings. You can edit them while hidden.
`hair on` shows it again. `hair clear` removes the style, so the next `hair on` starts fresh.
Use `undo` to take back a change. Hair follows the head across all frames.

`picture face close.png` frames the face and crown. For the full length, use
`picture front full.png` or `sheet views.png`. Only the settings are saved in the project.
No separate hair files are needed.

### Shape, hair and clothing for built-in characters

These are the sliders under **Character** in the editor, with the same limits. 1 is the starting value. A percentage works too: `set height 110%`.

| Instruction | Goes from | To |
| --- | --- | --- |
| `set height 1.1` | 0.75 | 1.25 |
| `set build 1.1` | 0.7 | 1.35 |
| `set headSize 1.1` | 0.75 | 1.3 |
| `set armLength 1.1` | 0.75 | 1.25 |
| `set legWidth 1.1` | 0.75 | 1.25 |
| `set handSize 1.1` | 0.7 | 1.4 |
| `set chest 1.15` | 0.85 | 1.3 |
| `set waist 0.9` | 0.8 | 1.2 |
| `set hips 1.15` | 0.85 | 1.3 |
| `set hairLength 1.5` | 0.6 | 2.1 |
| `set hairVolume 1.1` | 0.97 | 1.22 |
| `set skirtLength 1.3` | 0.85 | 1.75 |
| `set skirtFlare 1.2` | 0.9 | 1.45 |

Chest, waist and hips reshape the body and the clothes on it together. `reset hairLength` puts one setting back. `reset all` puts them all back. Wren wears trousers, so she has no skirt settings.

### Colours

| Instruction | What it does |
| --- | --- |
| `color hair #6C96F3` | Tints a surface. On a textured surface the pattern stays and the colour is mixed in. |
| `color hair original` | Removes the tint. |

`list` shows the surface names of the current character, such as `hair`, `skin`, `top`, `bottom` and `shoes`.

### Face

| Instruction | What it does |
| --- | --- |
| `face Joy 0.8` | Sets a face shape between 0 (off) and 1 (full). `Joy`, `Angry`, `Sorrow` and `Fun` are whole-face expressions. |
| `face blink 1` | Closes the eyes. `face mouthOpen 0.5` opens the mouth. |
| `face clear` | Turns every face shape off. |

`list` shows every face shape a character has. Mira has the most. Wren has none yet.

### Your own expressions

Mix the built-in face shapes into something new, sculpt it further, and use it like any other face shape: `face Smirk 1`, keys, clips and exports all work. Left and right are the character's own. Mira and every recipe character can have them. In the editor the same tool is **Expressions…** under Character. [own-expressions.txt](examples/own-expressions.txt) is a complete example.

| Instruction | What it does |
| --- | --- |
| `expression new Smirk` | Starts a blank expression. `expression new Smirk from MTH_Joy` starts from a built-in shape or another of yours, and `from current` starts from the face as it is set now. |
| `expression mix Smirk MTH_Fun 0.8 left` | Sets how much of a built-in shape is in it, from -1 (the opposite) to 1. End with `left` or `right` for one side only. 0 takes it out. |
| `expression shapes` | Lists the built-in shapes that do something on this face.. |
| `expression push Smirk leftMouthCorner 0.002 0.005 0 0.02` | Pulls a part of the face: where, then how far along x, y and z, then the brush radius, in metres. Instead of a named part you can give a spot as three numbers. |
| `expression smooth Smirk leftCheek 0.03 80%` | Evens out the movement there. The radius comes first, then an optional strength. `inflate` and `deflate` puff out or draw in, and `erase` takes sculpting away again. |
| `expression spots Smirk` | Lists the named parts of the face and where they are while that expression shows. |
| `expression push MTH_A chin 0 -0.004 0 0.03` | Corrects a built-in shape on this character. Speech and expressions that use the shape follow. |
| `expression reset Smirk` | Removes its sculpting and keeps the mix. `expression reset MTH_A` removes your correction. |
| `expression copy Smirk Grin` | Makes a copy. `expression mirror Smirk SmirkRight` makes one with left and right swapped. |
| `expression rename Smirk Sly` | Renames it, in the keys of every clip too. `expression delete Sly` removes it and its keys. |
| `expression vrm Smirk happy` | Avatar files (VRM) always hold it under its own name. This also shows it when a program asks for `happy`, `angry`, `sad`, `relaxed`, `surprised`, `neutral`, `blink`, `blink left`, `blink right` or a mouth sound such as `mouth aa`. `none` undoes that. |
| `expression save faces.expressions` | Saves all of them, with your corrections, to a small file. `expression load faces.expressions` adds them to another character. Mixes always come over. Sculpting does only when the face mesh is the same, and the log says so when it is not. |
| `expression list` | Lists yours and anything that could not be used. |

Words you can add at the end of `push`, `smooth`, `inflate`, `deflate` and `erase`: `mirror` does the same on the other side, `together` lets the brush reach both lips at once (without it each lip moves alone), and `only brows`, `only lashes`, `only eyes` or `only mouth` moves those parts and leaves the skin.

`expression surprise`, `expression concern` and `expression delight` are something else: they add a short piece of acting to the animation.

### Pose

| Instruction | What it does |
| --- | --- |
| `pose relax` | Arms lowered, everything else straight. This is how a new character starts. |
| `pose t` | Arms straight out to the sides. |
| `turn head 0 25 0` | Turns a joint, in degrees, around its x, y and z axes. |
| `raise left 90` | Lifts that arm from straight out to the side: 90 is straight up, -70 is down by the side. It goes from -90 to 100. Above 30 the collarbone shares the lift, as a real shoulder does, so the shoulder rises with the arm. It replaces any earlier turn of that arm and collarbone, so swing the arm forward with `turn` afterwards. Use `right` for the other arm. |
| `grip left fist` | Sets the whole hand to a grip: `open`, `relaxed`, `fist` or `pinch` (thumb and index fingertips together). Use `right` for the other hand. Works on characters whose hands have finger joints; today that is Mira. |
| `curl left index 0.5` | Curls one finger: 0 is straight, 1 is fully closed. Fingers are `thumb`, `index`, `middle`, `ring` and `little`; `all` curls every finger. It replaces any earlier turn of that finger's joints. |
| `reach leftHand 0.3 1.4 0.2` | Moves a hand or foot to a spot, in metres, bending the elbow or knee to get there. The floor is 0 and up is the second number. |
| `reach leftHand by 0 0.2 0` | Moves a hand or foot from where it is now. |

`list` shows the joint names. If the spot is too far away, the limb stretches as far as it can and the log says how far short it fell.

### Reusable poses

Save a pose on one character and blend the arm into a second character’s motion. The last instruction saves both clips in one editable project.

```text
new Mira
turn rightHand 0 45 0
save-pose wrist turn.arigpose
new Nova
wave
blend-pose right-arm 75 12 36 wrist turn.arigpose
save corrected.arig
```

Use `apply-pose right-arm 50 wrist turn.arigpose` to apply half strength to the current frame instead. Strength runs from 1 to 100. Regions are `whole-pose`, `left-arm`, `right-arm`, `left-hand`, `right-hand`, `legs`, `torso` and `face`. Missing controls stay unchanged. The arm includes the wrist and excludes the fingers. The hand includes both. Only joint rotations and expressions transfer.

Blending duplicates the clip, fades over up to six frames on each side, and keeps frames outside the range unchanged at 24 fps. One or two frames apply at the selected strength without a fade. An edit may add keys to preserve easing at whole frames. Sampling between frames can differ. Use `film review from 12 to 36` to inspect the result and `undo` to remove the edit.

### Animation

For a showcase character with at least two poses, use `physics hair soft` or
`physics hair flow` to animate the hair. It replaces existing hair rotations
and records the character's motion at every frame. Use `undo` to return to
your original keys. Try `recipe lyra`, `showcase-anim`, then `physics hair flow`.
Hair follows the real arc of a fast turn or kick, lies on the moving trunk and legs whichever way the
character faces, and returns to its designed style when the body stops. `physics bake` does the same for
ears, tails and wings as well.

Loose back hair with three or more joints lifts as an arm swings behind the body
and settles as it passes. Side locks and overhead reaches can still intersect.
Use `physics hair-loop soft` on a loop to keep strands you posed by hand.
Regular hair simulation replaces those poses.

Use `physics skirt` to make a skirt swing behind the body, open in a spin and slide over the legs
instead of letting them through. It needs a character with a skirt and at least two poses, records
every frame, and changes nothing else in the clip. Standing still, the skirt goes back to its designed
shape. Joints named `skirt_...` carry the movement; a part of the skirt you turned by hand keeps its
pose. `physics bake` includes the skirt. `physics clear` takes the movement out again, along with any hand-set
hair and skirt turns. Try `recipe vesper`, `motion import fight-moves.bvh as Fight`, then `physics skirt`.

In **Animate → Skirt movement**, choose a fabric after recording the body motion. Keep the project and playhead unchanged until the simulation finishes. Each choice records the result into the current clip. Use Ctrl+Z to return to your original keys. In a command file use one of these options.

| Command | Motion |
| --- | --- |
| `physics skirt light` | The hem swings freely and responds more to wind. |
| `physics skirt regular` | The original response, also used by `physics skirt` and `physics bake`. |
| `physics skirt stiff` | The hem follows the hips more closely and resists wind. |

The setting applies to this simulation only. The solver samples the clip into frame keys. Duplicate the clip first to keep the original timing curves. The recorded motion is saved with the project and exported in animations. A VRM avatar's skirt does not swing live. The lining can still show through in very deep crouches.

To compare the same turn with two fabrics, open the saved project and switch between the Light and Stiff clips.

```text
recipe vesper-studio
pose relax
key 0
frame 18
turn hips 0 35 0
key
frame 36
pose relax
key
frame 72
key
physics wind right
clip rename Light
clip copy Stiff
physics skirt stiff
clip use Light
physics skirt light
save Fabric-study.arig
```

| Instruction | What it does |
| --- | --- |
| `wave` | Loads the wave example, replacing the current animation. |
| `frame 24` | Goes to a frame. |
| `key` | Records the current pose at the current frame. `key 48` records it at frame 48. |

Once a project has an animation, a pose or face change is recorded at the current frame, as the editor does with **Auto key** on.

`ease` sets how the movement leaves a key on its way to the next one. `ease 24 smooth` changes the key at frame 24, and `ease all smooth` changes every key in the clip.

| Kind | Movement |
| --- | --- |
| `linear` | Steady. This is the default. |
| `smooth` | Starts and stops gently. |
| `in` | Starts slowly. |
| `out` | Stops slowly. |
| `hold` | Stays still, then jumps at the next key. |
| `overshoot` | Goes a little too far and settles back. |

A new key placed inside a `hold` also holds, so whatever was waiting keeps waiting. A new key anywhere else starts as `linear`.

### Several clips in one project

A clip is one named animation, such as a walk or a wave. Each clip has its own keys, length, frame and pose. Shape, size and colours are shared by all of them. An exported GLB holds every clip that has keys, each under its own name.

| Instruction | What it does |
| --- | --- |
| `clip list` | Lists the clips and says which one is in use. |
| `clip new Walk` | Starts another clip from the current pose, 72 frames long and without keys. `key` now records into it. |
| `clip copy Run` | Copies the clip in use, with its keys and easing, and switches to the copy. |
| `clip rename Jog` | Renames the clip in use. Names must differ by more than capitals, spaces, hyphens or underscores. |
| `clip use Walk` | Switches to another clip. |
| `clip delete Walk` | Removes a clip. The only clip cannot be deleted. |
| `clip length 48` | Sets the length of the clip in use, from 1 to 2400 frames at 24 a second. It cannot be shorter than its last key. |

An object's place belongs to each clip, so moving it in one clip does not move it in the others. `physics` changes only the clip in use.

#### Joining, placing and timing clips

| Instruction | What it does |
| --- | --- |
| `clip join Fight from Walk, Jab, Kick blend 6` | Makes a new clip from other ones, end to end. Each clip is turned and moved across the floor so the hips carry on from the clip before. Neighbours overlap by the blend, 6 frames if you leave it off; `blend 0` cuts straight over. The original clips stay as they are, and a clip can be used more than once. |
| `clip join Fight from Walk, Jab as-placed` | The same, but every clip stays where it is. Use it after placing them yourself. |
| `clip place 0 1.2 facing 180` | Moves and turns the character for the whole clip in use so that it starts with the hips over that spot (x, then z, in metres) and facing that way: 0 is forward, 90 is the character's left. Leave off `facing` to keep the direction. Running it twice changes nothing more. A clip without keys moves the current pose. |
| `time 24 to 40 at 30%` | Plays that part in slow motion, or faster, from 5% to 800%. Everything after it moves along and the clip changes length. |
| `time 24 to 40 at 30% smooth` | Eases into the new speed and back out of it. The middle of the part plays at the speed you gave, so it takes a little less extra time than a sudden change. |
| `time freeze 26 for 4` | Stays on frame 26 for 4 extra frames, as when a hit lands. |

A joined clip uses the whole length of each clip, including any still frames after its last key, so shorten a clip with `clip length` first if it should carry on sooner. Height never changes, and feet can slide a little during a blend. Objects that are not attached to the character stay where their own clip put them. The joined clip and the part whose speed changed have a key on every frame; keys outside that part stay as you made them, unless an eased movement was cut in two.

### Holding on

`hold` keeps a hand or foot on something for part of a clip: a weapon in the other hand, a prop, the character's own body, or another fighter. The elbow or knee bends to get there, and a key is recorded on every frame it changes.

| Instruction | What it does |
| --- | --- |
| `hold leftHand on Sword` | The hand keeps the place and turn it has on the sword at the first frame, for the whole clip. Pose it there first, for example with `reach`. |
| `hold leftHand on hips from 12 to 30` | Only for that part. A joint's name works too. |
| `hold leftFoot on here from 10 to 24` | Stays on one spot in the world. |
| `hold rightHand on head of partner at 0 0.05 0.1 from 24 to 26 ease 4` | Puts the knuckles 5 cm above and 10 cm in front of the partner's head joint, so a punch lands. Load the other character with `partner` first. |

`at` is measured in metres along the target's own directions (left, up, forward on a joint). With it the hand keeps facing the way the movement had it. For a foot, `at` places the ankle. `ease` is how many frames it takes to get there and to let go, from 0 to 48, normally 5. When an arm or leg is too short the log says by how much. The partner's project is only read, so if its animation changes, load it again and repeat the hold.

Easing changes the frames around a hold too. To go straight from one hold to another with the same hand, leave more frames between them than their `ease`, or use a smaller one, or the second takes over the end of the first. Do `clip place` before holding on to a partner, a loose object or `here`, because moving the clip afterwards takes the hand along and leaves those behind.

### Outside animations

Animations made in other programs can be fitted to any character with a skeleton, whatever its proportions. FBX (Mixamo, Unreal, Blender, Maya), GLB, glTF, VRMA and BVH files work. Each one becomes a new clip with a key on every frame, at 24 frames a second and up to 100 seconds long. Nothing else in the project changes, and `undo` takes it out again.

| Instruction | What it does |
| --- | --- |
| `motion list walk.fbx` | Shows the animations in a file. |
| `motion import walk.fbx` | Brings in the animation, if the file has just one. |
| `motion import moves.glb take Run` | Brings in one of several. `take all` brings in every one, each as its own clip. |

Any of these can follow `motion import`:

| Setting | What it does |
| --- | --- |
| `as Slow walk` | Names the clip. |
| `from 2 to 6.5` | Uses only that part, in seconds. |
| `in-place` | Takes out the distance covered, so your game moves the character. |
| `face-front` | Turns the whole movement so it starts facing forward. |
| `loose-feet` | Leaves the feet where the legs put them. Otherwise each foot is held still while it stands on the ground. |
| `loose-hands` | Leaves the hands where the arms put them. Otherwise hands that work close together, as on a two-handed weapon, keep their distance on arms of any length. Use it if a boxing guard should keep the original's arms exactly. |
| `no-face` | Leaves out the face movement in the file and keeps the expression the character has now. |
| `face KeyAction` | Lays an animation that only moves the face over the body, starting together with it. Some programs store the two apart; `motion list` shows which ones only move the face. |
| `joints names.txt` | Says which joint is which, for a skeleton that is not recognised. |

Limbs point where the original's point, and the distance travelled is scaled to the character's legs. Fingers follow when both skeletons have them. Someone lying or sitting on the ground is moved so that their own body rests on it. A joint that was not found, such as a missing head, is named in the log. Hair and cape movement is separate: run `physics hair` or `physics cape` after bringing the animation in. If the file moves the face, that comes in too, for characters whose face has shapes that can move.

Face movement can come from GLB, glTF, VRMA and FBX files. It is matched by name: our own shape names, the 52 ARKit face tracking shapes, the VRM expressions, your own expressions and the usual mouth shapes for speech. It takes the place of the character's current expression. Shapes that only move one side, such as a one-sided smile, move both sides at half strength, except for blinks and squints. The log says how much of the face came in and names what did not. Where the eyes look, puffed cheeks and a sideways jaw have no shape to go to. A face that goes on after the body has stopped makes the clip longer, up to the 100 seconds a clip can hold, and the log says so. Damaged face movement is left out and the body still comes in. A GLB, glTF or FBX file that only moves the face cannot be brought in by itself. A VRMA file that only holds expressions can: the body stands still.

The common naming styles are recognised: Mixamo, Unreal, Unity, Rigify, 3ds Max Biped, Maya, Auto-Rig Pro, VRoid, Daz, Source and most motion capture. For anything else the message lists the joints it found, and a text file can match them, one on each line with our name first:

```text
leftUpperLeg = thigh_L
leftLowerLeg = shin_L
```

For FBX, include the character when you export or download it (**With Skin** on Mixamo), because an FBX without one does not say how its skeleton stands at ease.

Check the licence of any animation you did not make before you sell work that uses it. See [the example](examples/outside-animation.txt), which uses our own test movement.

### Objects in the scene

Names can contain spaces. If two objects share a name, use the number from `object list`, as in `object delete number 2`. Leave the name out to use the object you last selected or added.

| Instruction | What it does |
| --- | --- |
| `object list` | Shows every object with its number, what it is attached to, its group, and whether it is selected, hidden or locked. |
| `object select Crate` | Chooses the object that mesh instructions such as `extrude-faces` work on. Until you choose one, they work on the last object. |
| `object add cube as Toy box at 1 0 2` | Adds a cube, sphere, cylinder, cone or plane. The name and place are optional. |
| `object rename Crate to Big crate` | Changes a name. `object rename group Boxes to Storage` renames a group. |
| `object duplicate Crate` | Copies the object and everything attached to it, slightly to one side. |
| `object delete Crate` | Removes the object. Things attached to it stay where they are. |
| `object move Crate 1 0 2` | Puts it at that spot, in metres. `object move Crate by 0 0.5 0` nudges it. An attached object is measured from what it is attached to. |
| `object turn Crate 0 45 0` | Sets its rotation in degrees. |
| `object scale Crate 2` | Sets its size. `object scale Crate 1 2 1` sets each direction separately. |
| `object attach Lamp to Table` | The lamp stays in place and follows the table from then on. A joint works too, as in `object attach Hat to head`. If an object and a joint share a name, write `joint head`. |
| `object detach Lamp` | Lets it go, in the same place. |
| `object group Table into Furniture` | Puts it in a named folder. Groups organise, hide and lock. They do not move things. |
| `object ungroup Table` | Takes it out. `object ungroup group Furniture` removes the folder and keeps its objects. |
| `object hide Table` | Leaves it, and anything attached to it, out of pictures and exports. `object show Table` brings it back. |
| `object lock Table` | It still shows and exports, but cannot be changed. `object unlock Table` undoes this. |

`hide`, `show`, `lock` and `unlock` work on a whole group too, as in `object hide group Furniture`. Attach an object before you animate it, because one that already moves by itself cannot be attached or detached. A locked object still follows whatever it is attached to.

### Mesh tools

These work on the object chosen with `object select`, or the last one. Points and faces are
counted from 0. Everything an object carries (paint, sculpt mask, shape keys, joint weights, a
figure's painted face) stays with it.

| Instruction | What it does |
| --- | --- |
| `prop cube` | Adds a cube, sphere, cylinder, cone or plane |
| `extrude-faces 0.1 0 4 5` | Pulls faces 4 and 5 out by 0.1 m. The second number insets them |
| `loopcut 4 0 0.5` | Cuts a new loop across face 4 |
| `mirror-x`, `solidify 0.008`, `remesh 0.02` | Copies +X to -X, gives a sheet a thickness, rebuilds the surface evenly |
| `edge bevel 0.02 3 sharp` | Rounds every sharp edge by 2 cm in 3 steps. Name edges instead of `sharp`, such as `0-1 1-2` |
| `edge bridge 0-1 8-9 ...` | Joins two rims. `edge bridge-faces 0 1` connects two separate groups of faces |
| `edge fill 0-1`, `edge fill all` | Closes the hole on that edge, or every hole |
| `edge dissolve 0-1`, `edge loop 0-1` | Merges the faces on both sides, or lists the loop an edge is on |
| `faces move 0 0.1 0 soft 0.2 on 4 5` | Moves faces, pulling the surface within 0.2 m along. Also `faces turn y 30 on 4` and `faces scale 1.5 on all` |
| `faces delete on 4`, `faces separate Lid on 4 5` | Removes faces, or makes them an object of their own |
| `mesh check`, `mesh clean` | Reports or repairs doubled points, broken faces and faces that are inside out |
| `mesh join Lid into Box` | Makes two objects one without changing their surfaces |
| `mesh repeat 3 0.5 0 0`, `mesh repeat 5 turn y 60` | Copies in a row or around a centre |

### Undo

`undo` takes back the last change. `undo 3` takes back the last three. Every instruction above counts as one change. Saving and making pictures do not.

### Arm proportions and shoulder rigging

For a recipe character, open **Character → Body & legs → Shoulders and arms** or use one command to change both sides.

```text
recipe vesper
shape-body upper-arm 108% forearm 104% arm-thickness 110% shoulder-blend 100%
pose overhead
sheet reach.png
```

- `upper-arm` and `forearm` each accept 85–115%. They change the distance between joints. The hands and fingers move with the wrists and keep their size. Setting either length replaces the earlier `set armLength` scale on both sides. Recheck hand contacts after changing reach.
- `arm-thickness` accepts 80–145% on female bodies and 80–120% on male bodies. It shapes both segments and tapers off at the wrist.
- `shoulder-blend` accepts 0–100%. The **Underarm smoothing** slider softens the transition in skin weights where a raised arm meets the chest. Try it with the [arm fit example](examples/arm-fit.txt) and compare the overhead and bent poses.

These settings are stored in the recipe body as `upperArmLength`, `forearmLength`, `armThickness` and `shoulderBlend`. Projects with a non-default arm fit use format 11. Use `shape-body upper-arm 1 forearm 1 arm-thickness 1 shoulder-blend 0` to return to the original fit. Older projects start with those values.

### Motion fitting and pose checks

Choose **Character → Body & legs → Motion fitting**, adjust the sliders and select **Apply and refit clothing**. **Full support** raises all three to 100%. **Off** restores the original weights and skeleton for these controls. Existing projects start at zero.

| Control | Effect |
| --- | --- |
| `bend-support` | Spreads hip flexion across the rear hip crease. Check the seated pose and high steps. |
| `twist-support` | Shares some hand rotation with the end of the forearm. Finger weights stay intact. |
| `joint-volume` | Adds four helper joints to reduce flattening at bent elbows and knees. Vertices already using four influences keep them. |

Each setting accepts 0–100%. A nonzero setting uses project format 14. Recipe JSON uses `bendSupport`, `twistSupport` and `jointVolume` on the body, each from 0 to 1.

Choose **Rig → Motion check** or run the [complete example](examples/motion-check.txt). The command creates a separate nine-second clip at 24 fps. It leaves the previous take in the project and works with or without the fitting controls.

```text
recipe celeste
shape-body hourglass 75% bend-support 100% twist-support 75% joint-volume 100%
motion-check
frame 140
picture left seated.png
```

- Frames 0–88 cycle through walking and running in place. These are fitting poses without root travel.
- Both feet stay planted from frame 88. Inspect the squat at 104, seated pose at 140, overhead reach at 176 and opposite wrist turns at 198 and 210.
- Record or discard any pending pose first. Reset manual leg scales to 100% and use the body controls to change leg dimensions. Generate another check after changing proportions to solve the contacts again.

The helper joints follow half the local rotation of the lower arm or shin. Unreal and Unity GLB exports bake their tracks with the clip. If you retarget a different animation in another tool, drive those four extra joints there or bake the new clip in Studio. For a skeleton without extra joints, set `joint-volume` to zero before export.

### Hourglass body shape

Start with a female recipe. Open **Character → Body & legs** and use **Set all curves** or expand **Adjust individual curves**. Choose **Apply and refit clothing** to rebuild the rig and outfit together in one undo step.

| Preset | Chest fullness | Waist taper | Hip and seat curve | Thigh curve |
| --- | ---: | ---: | ---: | ---: |
| Original | 0% | 0% | 0% | 0% |
| Soft | 50% | 50% | 50% | 50% |
| Hourglass | 100% | 100% | 100% | 100% |
| Rounded | 100% | 55% | 75% | 90% |

To try Rounded from the CLI, run the following commands.

```text
recipe celeste
pose relax
shape-body chest-curve 100% waist-curve 55% hip-curve 75% thigh-curve 90%
save custom.arig
```

The sculpt adds detail to the mesh, rounds the chest, tapers the waist and fills out the hips, seat and upper thighs. The existing chest joints and weights follow the new shape. At full strength the hip pivots spread by 12% before the usual 85–120% joint spacing limits apply. Fine-tune with e.g. `shape-body hourglass 75% hip-spacing .98 thighs 1.08`. Recheck hand clearance and foot contact after changing proportions on an animated character.

Each curve accepts 0–100%. A command like `shape-body waist-curve 40%` changes just the waist. Use `shape-body hourglass 50% hip-curve 85%` to set the hips to 85% and the other three curves to 50%. Individual settings take precedence in either order. Only the hip curve changes socket spacing. Use `shape-body hourglass 0` to clear all four curves while keeping the other body edits.

In recipes, `body.chestCurve`, `body.waistCurve`, `body.hipCurve` and `body.thighCurve` each default to `body.hourglass` (0–1, initially 0). A single nonzero blend uses project format 12. Separate strengths require format 13. The [curve comparison](examples/hourglass-curves.txt) saves the Hourglass and Rounded projects plus four turnaround sheets, including a 12 cm hip drop. The [single-slider example](examples/hourglass.txt) saves the original, full and bent-knee views.

### Leg proportions and standing poses

Use [the stance example](examples/stance.txt) for an editable bend and two GLB exports.
The [hip fit example](examples/hip-fit.txt) shows the same recipe before refitting, after refitting and with the knees bent.

In **Character → Body & legs**, or with `shape-body`, adjust **hip width** for the silhouette and **hip joint spacing** for the distance between the two leg pivots. Spacing also moves the nearby skin, tapering off toward the waist and knees. The knees and feet stay in place at rest. Check foot contact in existing animation after changing the pivots and run `hold-feet` again for a stationary clip.

Each command refits the clothes in one undo step. Use only the settings you want to change. Explicit waist, hips and thighs values replace their corresponding Curves adjustments. The recipe field `body.hipSpacing` defaults to 1. Changing it from 1 requires project format 10. Reset it with `shape-body hip-spacing 100%` to return to the earliest compatible format.

| Instruction | Effect |
| --- | --- |
| `shape-legs length 1.06 calves 1.12` | Refit a recipe character and clothes. Length accepts 0.85–1.28 and calves accepts 0.8–1.2. Omit either to leave it alone. Check foot contact again after changing length. |
| `shape-body hip-spacing 1.12` | Any recipe body. Joint spacing accepts 0.85–1.20. |
| `shape-body shoulders .94 waist .90 hips 1.14 thighs 1.12 seat 1.15` | Female recipes such as `recipe vesper` accept shoulders 0.82–1.24, waist 0.62–1.38, hips and thighs 0.80–1.65, and seat depth 0.80–1.75. |
| `shape-body preset balanced forearm 1.05 hip-curve 0.4` | Apply a female preset first, then any measurements on the same line. Presets reset earlier body curves, arm fit and hip spacing. Individual edits without a preset preserve other adjustments. |
| `outfit-from vesper keep-accessories` | Refit the donor outfit and keep the current accessories. |
| `base-vrm default` | Restore the bundled base. A custom base is linked by file path. Keep it in place for reopening and export. |
| `shape-body build 0.7 muscle 0.5` | Male recipes such as `recipe base-male-average` accept build and muscle 0–1, shoulders 0.82–1.15, waist 0.78–1.06, hips 0.90–1.25 and thighs 0.80–1.25. |
| `mirror-pose left` | Copy the character's left limb offsets and rotations to the right. Use `right` for the reverse or `swap` for both. Includes paired fingers and toes. |
| `lower-hips 10` | Move the hips down another 10 cm at the current frame. Accepts 1–20 cm. The knees bend forward while both foot joints keep their position and orientation. |
| `hold-feet` | Use the first keyed pose as the anchor. Solve both legs on every frame through the last key. If a pose is unreachable the clip stays unchanged. Undo restores the sparse keys. |

Fit the skeleton on a generated figure first. For stationary poses, finish the timing and proportions before holding the feet. The solver needs unscaled leg joints. It does not detect ground or collisions, and keeps the first foot positions even if they start above the ground. Use ordinary keys for walking.

### Editable islands

`island` adds a small island at the origin of the current scene. It keeps the existing objects and animation. Use `new Empty` first for a standalone landscape. Blender is optional for this workflow.

Use `island 42 7 6` to choose a layout number (0–9999), approximate beach radius in metres (4–12), and number of trees (0–12), in that order. Changing the layout varies the shore and scenery. The centre is level at ground height. The lagoon is decorative solid geometry.

The result is a collection of editable meshes. `undo` removes the whole addition immediately after generation. Mesh commands work on the last rock until you choose another piece with `object select`. Use `list` for individual surface names and `color Meadow #86C478` to recolour the grass. With one generated figure in an Empty scene, `fit`, `shape`, `paint` and `hair` still target that figure alongside scenery.

`render overview island.png 1200 800` frames a whole scene from above at an angle. See [the example](examples/island.txt).

### Draw hair

These work on a recipe character, such as `recipe celeste`. Hair is kept in groups. A group is either made from settings (`procedural`) or drawn strand by strand (`group` and `strand`). See [the example](examples/draw-hair.txt). In the editor the same tool is under Character, Draw hair.

| Instruction | What it does |
| --- | --- |
| `draw-hair start bob` | Replaces the made hairstyle with one you can change piece by piece: `bob`, `long`, `twintails` or `short`. Add `keep` to leave the made hair on. |
| `draw-hair procedural Fringe count 11 spread 110 length 19 width 4` | Adds a group that fills itself with strands. |
| `draw-hair group Bangs mirror on color #C04060` | Adds an empty group to draw strands in. `mirror on` shows every strand on both sides. |
| `draw-hair strand Bangs -20,0.9 -25,0.5 -28,0.1,1` | Draws one strand from root to tip. A point is degrees around the head (0 is the front, 90 the character's left, 180 the back) and height (1 is the crown, 0 the widest line of the head, below 0 hangs down). A third number moves the point that many centimetres off the guide, and a fourth sets its share of the width. |
| `draw-hair set Fringe width 5 tip 0.2 section ridge` | Changes any number of settings of a group. `draw-hair set Bangs strand 2 curl 1.5` changes the shape of one strand. |
| `draw-hair move Bangs 1 3 1,0,0.5` | Moves point 3 of strand 1 by centimetres left, up and forward. The points next to it come along. |
| `draw-hair widths Bangs 1 0.6,1.5,1` | Sets the width along one strand from root to tip, as shares of the group's width. |
| `draw-hair dot Fringe 2 1 1.5` | Pushes the guide out by 1.5 cm in row 2, column 1. Rows go from the crown down, columns around from the front to the character's left. |
| `draw-hair smooth Bangs`, `flip`, `duplicate`, `delete` | Work on a group, or on one strand with `strand 2` at the end. |
| `draw-hair rename Bangs Side-bangs`, `show`, `hide` | Look after the groups. |
| `draw-hair convert Fringe` | Turns a group made from settings into separate strands that can be moved one by one. |
| `draw-hair hide-generated back` | Leaves out part of the made hairstyle: `fringe`, `sides`, `back` or `all`. `show-generated` brings it back. |
| `draw-hair scalp on` | Colours the scalp under the hair on a character with no made hairstyle. |
| `draw-hair settle` | Lets the hair hang for the current pose. |
| `draw-hair save all my-hair.hair.json`, `draw-hair load my-hair.hair.json` | Saves one group or all of them, and adds them to any other recipe character, fitted to that head. Add `replace` to `load` to take the drawn hair that is there off first. |
| `draw-hair list`, `draw-hair clear` | Lists the groups with their size, or takes all drawn hair off and brings the made hairstyle back. |

Lengths are in centimetres, angles in degrees and everything else is a share, mostly from 0 to 1.

- Shape: `width`, `thickness`, `section` (`soft`, `round`, `ridge` or `flat`), `root` and `tip` (width at the ends), `widest` (where it is widest), `twist`, `curl`, `wave`, `turns`.
- Colour: `color` and `tip-color`. `own` goes back to the character's hair colour.
- Guide, the surface strands lie on: `guide-height`, `guide-front`, `guide-back`, `guide-side`, `guide-lift`, `guide-drop`, `guide-flare`.
- Bounce: `joints` (0 to 8, 0 is stiff), `stiffness`, `drag`, `gravity`, `held` (the part at the root that stays still, or `auto`), `together` (the group swings as one).
- Groups made from settings: `count`, `layers`, `center`, `spread`, `hairline`, `length`, `vary`, `level`, `flow`, `part`, `parting`, `clump`, `clump-size`, `arch`, `random`, `seed`.

Drawn hair swings with `physics hair flow` and in VRM files. It is pushed clear of the body and clothes in the rest pose. While it swings it also stays off the moving trunk and legs. It can still go through an arm, a raised hand or a skirt.

### Paint layers

Paint on the character's own surfaces: skin, face, hair and clothes. Each surface has a stack of layers over the picture it was made with. That picture is never changed, and `layer clear` brings it back. Every export contains the paint. Surfaces without a usable flat picture get one by themselves the first time you paint on them.

| Instruction | What it does |
| --- | --- |
| `layer surfaces` | Lists what can be painted. `layer where face_skin` says where a surface is, in metres. |
| `layer add face_skin Blush` | Adds an empty layer on top. |
| `layer dab face_skin Blush #F08A98 front leftCheek size 0.04 brush soft opacity 0.6 mirror on` | Presses the brush down once at each place given. |
| `layer stroke face_skin Mark #A02030 front leftCheek 0.05 1.52 size 0.004 taper on` | Draws one smooth line through the places. `taper on` makes both ends thin. |
| `layer fill hair Tint #3355AA opacity 0.5` | Colours the whole surface. Add a place to fill just the flat piece there. |
| `layer gradient hair Tips from clear to #66CCFF top 1.5 bottom 1.2` | Fades between two colours by height. The first one is at the top. |
| `layer pattern top Print dots #FFFFFF size 0.03` | Repeats `stripes`, `bars`, `checks` or `dots` around the surface. |
| `layer decal skin_body Tattoo rose.png front 0.4 1.35 size 0.08 turn 15` | Lays a PNG on the surface like a sticker, bending round the body. |
| `layer pick face_skin front 0.03 1.45` | Says which colour is there. |

A place is where you look from and two numbers in metres: `front`, `back`, `left`, `right`, `above` or `below`. From the front these are how far to the character's left, and the height. `at x y z` is a point in space, and `flat 0.5 0.25` a spot on the flat picture, from 0 to 1. A name works in place of the numbers: a joint, as in `at leftLowerArm`, or a part of the face, as in `front leftCheek`. The parts are `nose`, `mouth`, `upperLip`, `lowerLip`, `chin`, and with `left` or `right` in front `Cheek`, `MouthCorner`, `UpperLid`, `LowerLid`, `InnerBrow`, `Brow` and `OuterBrow`. The pose counts: paint lands where the character is now. Brushes are `brush`, `soft`, `eraser`, `smudge` and `blur`. The last three work on the paint of the layer you name. `size` is the width in metres, and `hardness` and `opacity` go from 0 to 1.

| Instruction | What it does |
| --- | --- |
| `layer list` | Lists the layers from the bottom up. Layers go by name or by number; use the number when a name has spaces. |
| `layer hide face_skin Blush` | Hides a layer. `show` brings it back. |
| `layer opacity face_skin Blush 0.5` | Sets how strongly a layer shows. |
| `layer blend face_skin Blush multiply` | `normal`, `multiply`, `screen`, `overlay` or `add`. |
| `layer lock face_skin Blush on` | Painting then only recolours what is already on the layer. |
| `layer clip face_skin Shade on` | Shows the layer only where the one below has paint. On the bottom layer: only where the surface is not see-through. |
| `layer up`, `down`, `duplicate`, `merge`, `delete`, `rename` | Each takes a surface and a layer, as in `layer merge face_skin Blush`, which joins it with the layer below. `rename` takes the new name at the end. |
| `layer clear face_skin` | Removes every layer on the surface. |
| `layer export face_skin all face.png` | Saves the flat picture. In place of `all`: a layer, `base` for the bare surface, or `guide` for the flat layout as lines to paint over in another program. |
| `layer import face_skin Makeup makeup.png` | Puts a picture of the whole flat layout on a layer. PNG files with 8 bits per colour work here; the editor window reads other kinds too. |
| `layer save face_skin my.paint`, `layer load face_skin my.paint` | Takes a surface's layers to another character with the same surface. |
| `layer detail outfit_bodysuit 2048` | Sets how many pixels the longer side has: 256, 512, 1024 or 2048. |
| `layer unwrap hair off` | Goes back to the layout the surface was made with, where parts that share pixels repeat the paint. `on` gives every place its own pixels. |

Drawn hair (`hair_drawn`) is painted like the texture of one strand: the paint shows on every strand of that colour and stays when you change them. `layer unwrap hair_drawn on` lets you paint one place at a time instead, but then those layers fit only the strands as they are.

Changing the shape of a character after painting, such as its hair length in a design, can rebuild a surface. If its layers no longer fit they are kept but not shown, and `layer list` says so. See [the example](examples/painted-layers.txt).

### Two characters together

A project holds one character. To see two at once, for a fight or a conversation, save each in its own project and open the other one as the partner.

| Instruction | What it does |
| --- | --- |
| `partner rival.arig` | Shows that project's character next to the current one. It plays its clip with the same name as the current clip, or else the clip it was saved on. |
| `partner rival.arig clip Fight` | The same, with a clip you choose. |
| `partner` | Says which partner is loaded and lists its clips. |
| `partner off` | Shows the current character alone again. |
| `film frames/fight` | Writes the current clip as numbered pictures, `0000.png` and up, into that folder, with the partner. |
| `film frames/fight from 0 to 72 view threequarter size 960 540 every 2` | The same with settings, each of which can be left out: the first and last frame, the view (any view except `face`), the size in pixels, and how many frames to step. |

While a partner is loaded, `picture`, `render` and `sheet` show both characters at the current frame. The face and bust close-ups stay on the current character, and the hand close-ups and `study` show it alone. The partner stays loaded through `new`, `recipe` and `open`. It is never changed, saved or exported with this project, and `undo` does not affect it. After changing its project, run `partner` with its file again to see the change.

Both characters share one space, so each stands where its own animation puts it. To face two characters toward each other one metre apart, save one after `turn root 0 -90 0` and `reach root 0.5 0 0`, and give the other `turn root 0 90 0` and `reach root -0.5 0 0`. A partner whose clip is shorter holds its last frame. Lighting, look and background come from the current project. `floor shadow` is drawn for one character and can look wrong under two; `cast-shadow on` works for both.

A film has one still camera that fits everybody for the whole range. It can have up to 2400 pictures. Any video tool can join them: play them at 24 frames a second, or 24 divided by `every`. Many video formats need an even width and height. The folder also gets a small `film.txt` that says the pictures are a film. A new film replaces the pictures of an earlier one in the same folder, but only when that file is there, and only once the new film is finished. A folder that holds anything else, such as numbered pictures from another program, is refused and stays as it is. Put the folder in quotes if its name contains one of the setting words, as in `film "from above" view above`.

### Save and look

| Instruction | What it does |
| --- | --- |
| `save hero.arig` | Saves the editable project. |
| `export hero.glb` | Exports a GLB file with the editor's own bone names, for Blender and other tools. Every clip with keys is included. |
| `export hero.glb for unreal` | The same character with Unreal Engine bone names and its materials gathered into a handful. `for unity` does the same with Unity bone names. Both also write a folder, `aRigStudio anime look (...)`, that gives the character the editor's shading in that engine; its README.txt has the steps. |
| `export hero.vrm by Studio Name` | Saves a dressed recipe character as an avatar for VTuber programs (VRM 0.x): blinks, mouth sounds, moods, the 52 face tracking shapes, and hair that swings. The part after `by` is the author written in the file and can be left out. |
| `export hero.vrm 1.0 by Studio Name` | The same avatar as a VRM 1.0 file. A smile that already shuts the eyes holds back the blink there, so the two no longer break the eyes together. VSeeFace opens only the older kind, so check what your program reads. Objects attached to the character go into both kinds. An object that is not attached to anything goes in too, but does not follow the character. |
| `sheet hero.png` | Saves the turnaround sheet. |
| `picture face hero-face.png` | Saves one larger view: `front`, `left`, `back`, `right`, `above`, `below`, `face` or `threequarter`. `leftHand` and `rightHand` give a close look at one hand's grip from the front, from the thumb side and from underneath. The hand is shown with the arm straight out, whatever the pose, so nothing hides it. |
| `list` | Writes the current settings, face shapes, surfaces and joints to the log. |

### Props made in Blender

| Instruction | What it does |
| --- | --- |
| `build-prop motel-ice-machine` | Hands the prop recipe `props/motel-ice-machine.json` to Blender, which builds it with rounded edges and cut-outs. Saves `motel-ice-machine.glb` and a turnaround sheet, `motel-ice-machine-sheet.png`, next to the instruction file. The scene being edited is not changed, and there is nothing to undo. |
| `build-prop my-crate.json as crate-v2` | The same for any recipe file, saving `crate-v2.glb` and `crate-v2-sheet.png`. |
| `prop-settings` | Lists every prop recipe and what can be adjusted on each one. Works without Blender. |
| `prop-settings bedside-table` | Shows how far each setting of that prop goes, or which choices it has, and an example line to build it. |
| `build-prop bedside-table with width=0.7 drawers=3 as wide-table` | Builds the prop with those changes. Anything you leave out stays at its starting value. Choices go by name, such as `open=open` or `goods=potions`. A value the prop was not made for stops with a message saying what is allowed. |
| `build-prop bedside-table for unreal` | The same prop with simple collision shapes in the GLB, so players in Unreal bump into it. Goes before or after `with` and `as`. |

This needs Blender 4.2 or newer installed (tested with 5.2 LTS); see `Blender/README.md`. Without
it, the instruction stops and says so, and everything else still works. `props/README.md`
describes how to write a recipe. [motel-ice-machine.txt](examples/motel-ice-machine.txt) is a
complete example.

A prop's sheet has the same layout and backdrop as a character's, with a back three-quarter view
in place of the face close-up. Blender draws the pictures in its realistic renderer, so they show
the stylized realistic look rather than the anime look.

Not to be confused with `prop cube`, which adds a simple shape to the scene for modelling.

### Places made in Blender

| Instruction | What it does |
| --- | --- |
| `place-settings` | Lists every place recipe in the `places` folder. Works without Blender. |
| `place-settings motel-room` | Shows how many pieces that place uses and what can be adjusted. |
| `build-place motel-room` | Builds the room into a folder called `motel-room` next to the instruction file: the whole place, its separate pieces, a picture sheet and a layout file. The scene being edited is not changed. |
| `build-place motel-room with width=5 for unreal as room-12` | The same with changes, with collision and a script that puts the place in an Unreal level, in a folder called `room-12`. "for unreal" is always read this way, so an output name can't end in those words. |

`places/README.md` describes how to write a place. [places.txt](examples/places.txt) builds both examples.

### Cut, join and simplify objects

These need Blender, which aRigStudio starts without a window. Name objects as in the `object` instructions.

| Instruction | What it does |
| --- | --- |
| `cut subtract Crate with Ball` | Cuts the shape of the ball out of the crate. The ball is then removed; end the line with `keep` to leave it in the scene. |
| `cut union Crate with Ball` | Joins both into one closed object that keeps the crate's name and both objects' colours and paint. The second object's shape keys, joint weights and mask are left out. |
| `cut intersect Crate with Ball` | Keeps only the part of the crate inside the ball. |
| `simplify 50` | Leaves about 50 percent of the selected object's triangles. Lower keeps less, down to 2. |

Objects are cut as they stand in the scene. The second object has to be closed, without holes in its surface. An open first object, such as a sheet or a piece of clothing, can be cut but not fused. Paint, mask, shape keys and joint weights are kept. If a cut fails, nothing changes and there is nothing to undo.

## Not in the no-mouse mode yet

Freehand sculpting and fitting arbitrary meshes to a skeleton still need the editor window.
