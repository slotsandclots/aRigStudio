# Place recipes

A place recipe puts a whole room, street or clearing together from reusable pieces: walls with doors
and windows, props from the `props` folder, ground with hills and paths, and things scattered about.
aRigStudio works everything out, and Blender builds it. Recipes are plain text, so Claude can write
one from a description and change it on request.

```
place-settings
place-settings motel-room
build-place motel-room with width=5 for unreal as room-12
build-place my-place.json
```

The first line lists every place, the second lists one place's settings, and the third builds it into
a folder called `room-12` next to the instruction file. A recipe of your own works by its file name:

| File | What it is |
| --- | --- |
| `room-12.glb` | The whole place in one file, for looking at and for engines other than Unreal. |
| `pieces/` | Each different piece once, as its own GLB. With `for unreal` they carry collision. |
| `layout.json` | Where every copy of every piece stands. |
| `room-12-sheet.png` | Pictures: an overview, a plan from above, and up to four views from inside. |
| `place_in_unreal.py` | Only with `for unreal`: puts the pieces together in an Unreal level. See below. |

In the Windows editor, choose **Build a place**. It always includes the Unreal parts.

Building again into the same folder replaces what the last build made, as `layout.json` lists it, and
leaves other files alone. If a file of yours has a name the build needs, it stops before changing anything.
It needs Blender (see `Blender/README.md`); the listing does not.

## In Unreal

Importing the whole-place file with **Import Into Level** works, but Unreal leaves collision out there,
so players walk through walls. Use the script instead:

1. Turn on **Python Editor Script Plugin** and **Editor Scripting Utilities** (Edit > Plugins) once and restart Unreal.
2. Open the level the place should go in.
3. Choose **Tools > Execute Python Script** and pick `place_in_unreal.py` in the place's folder.

It imports the pieces into `/Game/aRigStudio/<place>` and stands copies of them in the level, in a
folder of the same name in the Outliner. Run it again after a rebuild: it replaces the copies it made
before, including any you moved by hand, and touches nothing else. In a World Partition level, load the
whole area first, since copies that aren't loaded can't be found and would be left behind. **This has not been run in Unreal
yet**; the test steps are in `Docs/ImportTests.md`.

## The recipe

Metres, Y up, and the front faces +Z, as in props. Every field is checked, and a misspelt one is an
error that lists the fields it could have been.

```json
{
  "format": "aRigStudio place 1",
  "name": "Small room",
  "settings": [ { "name": "width", "label": "Width in metres", "default": 4, "low": 3, "high": 6 } ],
  "materials": { "plaster": { "color": "#D8D2C4", "rough": 0.9 }, "wood": { "color": "#8A6A52" } },
  "pieces": { "table": { "recipe": "bedside-table", "with": { "drawers": 3 } } },
  "rooms": [ { "size": ["=width", 5], "walls": "plaster", "floor": "wood", "ceiling": "plaster",
      "openings": [ { "wall": "front", "kind": "door", "at": 1, "width": 0.9, "height": 2.05 } ] } ],
  "place": [ { "piece": "table", "at": ["=0.3 - width / 2", 0, -2], "turn": 90 } ]
}
```

`settings`, formulas and `when` work as they do in props (`props/README.md`), and `materials` have the
same fields. `when` can go on any piece, room, roof, opening, path, placed item, scatter or view.

### Pieces

Each has a name and either `recipe` (a prop, with `with` for its settings) or `parts` (written like the
parts of a "prop 2" recipe, using this place's materials and settings).

### Rooms

| Field | Meaning |
| --- | --- |
| `size` | Inside width and depth. Walls stand outside it. |
| `at` | The middle of the inside floor. `[0, 0, 0]` unless given. |
| `height`, `wall` | Inside height (2.6) and wall thickness (0.12). Floor and ceiling are as thick as the walls. |
| `walls`, `floor`, `ceiling` | The material of each. Leave one out and it isn't built. |
| `module` | How wide each plain wall piece is (1). Smaller pieces are reused more; larger ones make fewer objects. |
| `skip` | Walls to leave out, such as `["left"]`, when the room next door already has that wall. |
| `openings` | Doors and windows: `wall`, `kind` (`door` or `window`), `width`, `height`, and `at`, which is how far along the wall from its middle. Windows also take `sill` (height above the floor, 0.9) and `glass` (a material). |

Walls are `front` (+Z), `back` (-Z), `left` (+X) and `right` (-X), as on a character: left is the
room's own left. `at` runs along +X on the front and back walls, and along +Z on the other two.

Two rooms side by side share a wall: place the second one the first one's size plus one wall
thickness away, and `skip` that wall in one of them. `motel-room.json` does this for its bathroom. The
larger or taller room should build the shared wall, or part of it stays open. If both skip it, the two
rooms are open to each other.

With `ground`, lift rooms a little so grass doesn't come through the floor: put the room's `at` at a
height of 0.05, give the things inside it the same height, and put a `flat` area under it.

### Roofs

`roofs` is a list beside `rooms`. A roof covers rooms, or stands on its own as a shelter:

```json
"roofs": [
  { "kind": "gable", "over": ["Bedroom", "Bathroom"], "pitch": 35, "material": "tiles", "gable": "plaster" },
  { "kind": "shed", "at": [6, 2.4, 0], "size": [3, 2], "low": "front", "material": "wood" }
]
```

| Field | Meaning |
| --- | --- |
| `kind` | `flat`, `shed` (one slope), `gable` (two slopes that meet in a ridge) or `hip` (a slope on all four sides). |
| `material` | What the roof is made of. |
| `over` | Names of the rooms it covers. The roof goes over the box round their outside walls and rests on the tallest one's ceiling, or on its wall tops if it has no ceiling. |
| `at`, `size` | Instead of `over`, for an open shelter: the middle and the width and depth of the box it covers. The height in `at` is the underside at the edge of that box, so posts 2.4 m high just inside it go with 2.4. |
| `pitch` | How steep it is, in degrees: 5 to 75 for a gable or hip roof (30), 1 to 60 for a shed roof (12). A flat roof has none. |
| `overhang` | How far it reaches past the box on every side (0.3). On a slope the overhang also hangs lower than the wall top. |
| `thick` | Thickness (0.12). |
| `ridge` | `x` or `z`, the way the ridge runs. The longer side unless given. On a hip roof it can only be the longer side. |
| `low` | The low side of a shed roof: `front` (unless given), `back`, `left` or `right`. |
| `gable` | A material for the walls between the wall tops and the roof: the two ends of a gable roof, or the high side and both ends of a shed roof. Left out, they stay open. |
| `name`, `when` | As on other items. |

Name every room that a roof covers. If a room can be switched off with `when`, make two roofs, one with
that room and one without, and give each its own `when`.

Against a taller room that runs along a whole side, a roof stops at that room's wall instead of sticking
through it. For a lean-to, let the taller room build the wall they share, `skip` it in the low room, and
point the shed roof's `low` side away from it.

The overview and the plan leave roofs off, like ceilings; the views show them. In Unreal, roofs are solid
and the space under them is open. Players can walk on them up to about 44 degrees and slide off steeper ones.
A scatter keeps off a roofed building, but goes under a shelter when that is at least 2 m high and the
pieces fit below it.

### Ground

| Field | Meaning |
| --- | --- |
| `size`, `material` | Needed. `at` moves its middle. |
| `hills`, `hillSize`, `seed` | How high the hills go (0, level), how wide one is (12), and which hills you get (1). |
| `flat` | Level spots: `size`, `at`, `height` (0), and `blend`, how far they take to meet the hills (2). |
| `paths` | `points` to follow, `material`, `width` (2), and `blend` to the sides (half the width). |
| `step` | Size of the ground's squares (0.5, finer for narrow paths). Path edges follow these squares, so they are slightly jagged up close. |

### Place and scatter

`place` stands pieces exactly: `piece`, `at`, and optionally `name`, `turn` (degrees around the upright,
or three numbers), `scale`, `repeat` (`count` and `step`), and `onGround`, which adds the height of the
ground there.

`scatter` spreads pieces at random but the same way every time:

| Field | Meaning |
| --- | --- |
| `pieces`, `count` | What to spread and how many. Name one twice to get more of it. |
| `at`, `size` | Where. The whole ground unless given. |
| `seed` | Which arrangement you get (1). |
| `spacing`, `avoid` | Room between them (0.5), and between them and rooms or placed pieces (0.25). |
| `scale`, `turn` | A number or a range such as `[0.8, 1.3]`; degrees, or `"any"`. |
| `maxSlope`, `offPaths` | Steepest ground in degrees, and `true` to keep off paths. |

Paths that cross or meet are brought to one height. Two that run side by side at different heights need
room for a bank between them, so keep them further apart than their widths and `blend` together.

On a slope a scattered piece sinks until none of what it stands on hangs in the air. Give wide or low
pieces a `maxSlope` of about 20 so they don't sink far.

### Views

Up to four pictures from inside: `name`, `at` (where the eye is, 1.6 m up for a person) and `look`.

## What it checks for you

`place-settings NAME` and `build-place` mention, without stopping:

- rooms that run into each other, build the same wall twice, or leave a hole beside a skipped wall;
- doors that are blocked, open onto a wall, too small for most players, or have a step higher than 0.45 m;
- pieces that float, are buried, stand on a steep slope, or run into walls or each other. It compares
  outer boxes, so a chair pushed under a table is mentioned too;
- roofs with a room poking through them, with a gap above a lower room, that run through each other, that
  nothing holds up, or whose eaves hang too low in front of a door;
- paths steeper than 40 degrees.

## Limits

200 different pieces, 5000 copies, and 300 by 300 squares of ground. A roof can be up to
200 m long and 100 m high, and covers a rectangle: give an L-shaped building one for each wing. There are
no stairs, floors above each other, or distance versions (LODs) yet.

## Places here

Both use the existing props and flat colours. They show what the tool can do and are not finished designs.

| Recipe | What it shows | What you can adjust |
| --- | --- | --- |
| `motel-room.json` | Two rooms sharing a wall, doors, windows and props. | `width`, `depth`, `bathroom` |
| `market-lane.json` | Hills, a path, stalls, lanterns in rows and scattered stones. | `lanterns`, `stones`, `hills` |
