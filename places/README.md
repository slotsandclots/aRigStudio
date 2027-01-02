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
| `pieces/<piece>-lod1.glb`, `-lod2`, `-lod3` | Only with `for unreal`: lighter versions of detailed pieces for far away. See below. |
| `layout.json` | Where every copy of every piece stands, and which lighter versions it has. |
| `room-12-sheet.png` | Pictures: an overview, a plan from above, any lower floors, and up to four views from inside. |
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

It imports the pieces into `/Game/aRigStudio/Place_<id>`. The Outliner shows the name and a short ID.
Each new build folder gets a unique `placeId` in `layout.json`. Keep that file when rebuilding.
Copying an entire build preserves its identity. To make an independent place, build into a fresh folder.
Older name-only imports are left alone, so check for duplicate scenery when upgrading.
Running the new script again replaces the copies it made before, including any you moved by hand.
Unreal may clear the undo history. In a World Partition level, load the
whole area first, since copies that aren't loaded can't be found and would be left behind. **This has not been run in Unreal
yet**; the test steps are in `Docs/ImportTests.md`.

### Walking through it

`Unreal/check_walk.py` walks a pretend player through a place built `for unreal`, without Unreal. It
uses only the finished files (`layout.json` and the collision in `pieces/`), so it finds a doorway that
collision closes, a wall that lets players through, or a step that is too high. It needs Python with numpy.
It comes with aRigStudio's source code, not with the installed app.

```
python3 Unreal/check_walk.py room-12 --walk "0,0,1 > 1.4,0,-3.6" --blocked "0,0,0 > 4,0,0" --stand 0,0,0
python3 Unreal/check_walk.py room-12 --routes Docs/examples/walks/motel-room.json
```

| Setting | Meaning |
| --- | --- |
| `--walk "a > b > c"` | A player who starts at `a` must get to each spot in turn, at the height given. |
| `--blocked "a > b"` | A player who starts at `a` and heads for `b` must not get there, at any height. |
| `--stand a` | There must be something to stand on, with room for a player. |
| `--routes FILE` | The same, kept in a file with a name for each. `Docs/examples/walks` has one for each place here. |
| `--level -0.12` | As if the place stood on level ground at this height. A room without `ground` has nothing outside its door otherwise. |

Spots are `x,y,z` in the recipe's metres, at the feet. The player is Unreal's usual one (0.34 m radius,
1.76 m tall, steps up to 0.45 m, slopes up to 44 degrees), heads straight for each spot, and slides along
what is in the way but doesn't look for a way around it, so give a route its corners. When something is
wrong it says where the player got stuck or fell, and on which piece. A route checks only
the spots it passes. `--blocked` proves only that one straight line is closed, not the whole wall. The top of the script lists where it differs from Unreal's own player.

### Lighter versions for far away

A lantern with 11,000 triangles is wasted on a lantern that is forty pixels high. With `for unreal`,
each piece of 500 triangles or more also comes in one to three lighter versions (LODs). Below that,
drawing the piece at all costs more than its triangles do, so plain walls, windows and floors get none.
The full version is exactly the same as without them.

A lighter version is built from the recipe again: round parts with fewer sides, no rounded edges where
they can't be seen, flat lettering, and no parts narrower than half a pixel. What is still heavy is then
thinned out. It keeps its materials in the same order and its see-through half apart, has no collision
of its own, and is left out when it doesn't save at least 40% of the triangles of the one before it.

| Piece | Full | Lighter |
| --- | --- | --- |
| Lantern post | 11,496 | 1,876, then 1,064 |
| Potion stall | 35,780 | 3,576, then 1,830 |
| Wishing well | 43,760 | 11,324, then 5,292 |
| Luggage cart | 17,474 | 1,872 |

Each one is measured against the full version. It takes over where its largest difference is one pixel
on a 1080p screen, so nothing should visibly change. `layout.json` lists them under the piece as `lods`:

| Field | Meaning |
| --- | --- |
| `file`, `triangles` | The file, and how many triangles it has. |
| `error` | How far, in metres, its surface is from the full one at most. A part that was left out counts with twice its width. |
| `screen` | How tall the piece is on the screen when this version takes over, as a share of the screen's height (0 to 1). The piece counts as a ball around its outer box. |

`place_in_unreal.py` attaches them to their piece. If your Unreal can't, or one doesn't import, the
place is still built, with the full version at every distance, and the Output Log says so.

**With Nanite on**, which is how Unreal imports pieces, solid pieces ignore these versions: Nanite
simplifies them by itself, and better. Leave it on where it runs. The lighter versions are for projects
and platforms without Nanite, and for see-through pieces, which Nanite can't draw; the script turns it off on those. In a project without
Nanite, turn Nanite off on the pieces too, or Unreal shows a rough stand-in of its own up close.

The ground gets none: it is one large piece you always stand on, so it never is far away. Builds without
`for unreal` get none either, since nothing would attach them, and Godot and newer versions of Unity can
make their own. To use these files in another engine, build with `for unreal` and set them up by hand
from `layout.json`. The whole-place file always has the full versions only.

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
same fields. `when` can go on any piece, room, opening, hole, stair, roof, path, placed item, scatter or view.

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
| `on` | The name of an earlier room to stand on. See "Floors above each other". |
| `holes` | Openings in the `floor` or `ceiling`: see there too. |
| `openings` | Doors and windows: `wall`, `kind` (`door` or `window`), `width`, `height`, and `at`, which is how far along the wall from its middle. Windows also take `sill` (height above the floor, 0.9) and `glass` (a material). |

Walls are `front` (+Z), `back` (-Z), `left` (+X) and `right` (-X), as on a character: left is the
room's own left. `at` runs along +X on the front and back walls, and along +Z on the other two.

Two rooms side by side share a wall: place the second one the first one's size plus one wall
thickness away, and `skip` that wall in one of them. `motel-room.json` does this for its bathroom. The
larger or taller room should build the shared wall, or part of it stays open. If both skip it, the two
rooms are open to each other.

With `ground`, lift rooms a little so grass doesn't come through the floor: put the room's `at` at a
height of 0.05, give the things inside it the same height, and put a `flat` area under it.

### Floors above each other

```json
"rooms": [
  { "name": "Hall", "size": [5, 7], "walls": "plaster", "floor": "wood", "ceiling": "plaster" },
  { "name": "Upstairs", "on": "Hall", "size": [5, 7], "walls": "plaster", "floor": "wood", "ceiling": "plaster" } ]
```

`on` stands a room on one listed before it. Its floor lies exactly on the lower room's ceiling, or on its
walls when it has no ceiling. A room without a `floor` uses the ceiling below as its floor. You don't work
out any height: something under `place` with `"on": "Upstairs"` counts its height from that room's floor.

Without `at` the room is straight above the lower one. With it, the first and last numbers are its spot
in the place, as for any room, and the middle one lifts it further (0 for none).

Upper rooms can stand next to each other like lower ones. Each stands on the room under it, so give
those the same `height`, or their floors won't be level.

`holes` cuts openings in a slab, for a hatch or a gallery:
`"holes": [ { "in": "floor", "at": [1, -0.5], "size": [1.2, 2] } ]`. `at` is measured from the middle of the
room, and the hole has to stay inside its walls. The ceiling below is a slab of its own and needs the same hole.
Stairs cut their own.

The picture sheet shows the top floor in the overview and the plan, and the floors under it one by
one below, up to three.

### Stairs

```json
"stairs": [ { "name": "Main stairs", "at": [-1.9, 0, 2.4], "from": "Hall", "to": "Upstairs",
    "material": "wood", "rail": "metal", "guard": "metal" } ]
```

| Field | Meaning |
| --- | --- |
| `at` | The middle of the front of the first step. |
| `turn` | At 0 the first step faces the front (+Z) and the stairs climb toward the back. At 90 they climb toward -X, at 180 toward the front, at 270 toward +X. |
| `from`, `to` | The rooms they join. The height comes from the two floors, so leave the middle number of `at` at 0, and the openings in the floor and the ceiling are cut for you, with 2 m free over the steps. Leave out `from` to start at the height in `at`, such as from the ground outside. |
| `height` | Instead of `to`: how far they climb, such as up to a stage. They can then be turned any way, and cut nothing. |
| `width`, `tread` | How wide they are (1) and how deep each step is (0.28). |
| `steps` | How many, counting the step onto the upper floor. Worked out unless given, about 0.17 m each. |
| `landing` | `left` or `right` for a quarter turn, `back` for a half turn, as you climb. A half turn comes back on your left. Without it they go straight up. |
| `material`, `under` | What they are made of, and `solid` (filled to the floor) or `open` underneath. |
| `rail`, `guard` | Materials for plain handrails on both sides, and for a plain railing round the opening upstairs. Neither is built unless given. The railing leaves out the side where you come out and any side along a wall. It also leaves room for other stairs that climb over the opening. |

A straight stair is one `tread` long for each step but the last: 4.5 m for the usual 2.6 m room. Leave
0.8 m free at both ends. With a landing it is about half as long plus the `width`.
In a stairwell with one above the other, give the upper ones `"under": "open"`, or they fill the space over the lower ones.

In a game, players walk on a smooth, invisible ramp through the front edges of the steps, so the view
doesn't shake. It starts one `tread` in front of the first step. Stairs of 44 degrees or steeper are refused, because players would slide down.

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

Name every room that a roof covers. With floors above each other, only the top one holds the roof. If a room can be switched off with `when`, make two roofs, one with
that room and one without, and give each its own `when`.

Against a taller room that runs along a whole side, a roof stops at that room's wall instead of sticking
through it. For a lean-to, let the taller room build the wall they share, `skip` it in the low room, and
point the shed roof's `low` side away from it.

The overview and the plan leave roofs off, like ceilings; the views show them. In Unreal, roofs are solid
and the space under them is open. They can't have openings, so stairs lead
up to a flat roof only from outside. Players can walk on them up to about 44 degrees and slide off steeper ones.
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
or three numbers), `scale`, `repeat` (`count` and `step`), `onGround`, which adds the height of the
ground there, and `on`, the name of a room whose floor its height counts from.

`scatter` spreads pieces at random but the same way every time:

| Field | Meaning |
| --- | --- |
| `pieces`, `count` | What to spread and how many. Name one twice to get more of it. |
| `at`, `size` | Where. The whole ground unless given. |
| `seed` | Which arrangement you get (1). |
| `spacing`, `avoid` | Room between them (0.5), and between them and rooms or placed pieces (0.25). |
| `scale`, `turn` | A number or a range such as `[0.8, 1.3]`; degrees, or `"any"`. |
| `maxSlope`, `offPaths` | Steepest ground in degrees, and `true` to keep off paths. |

Scattered things land on the ground, or at height 0 without any, never on an upper floor. Use `place` upstairs.

Paths that cross or meet are brought to one height. Two that run side by side at different heights need
room for a bank between them, so keep them further apart than their widths and `blend` together.

On a slope a scattered piece sinks until none of what it stands on hangs in the air. Give wide or low
pieces a `maxSlope` of about 20 so they don't sink far.

### Views

Up to four pictures from inside: `name`, `at` (where the eye is, 1.6 m up for a person) and `look`.

## What it checks for you

`place-settings NAME` and `build-place` mention, without stopping:

- rooms that run into each other, build the same wall twice, or leave a hole beside a skipped wall;
- doors that are blocked, open onto a wall, too small for most players, or have a step higher than 0.45 m,
  and upstairs doors that open onto a drop;
- rooms that run into the one below, and stairs that are too narrow, too low overhead, blocked at an
  end, outside their room, or don't meet a floor;
- pieces that float, are buried, stand on a steep slope, or run into walls or each other. It compares
  outer boxes, so a chair pushed under a table is mentioned too;
- roofs with a room poking through them, with a gap above a lower room, that run through each other, that
  nothing holds up, or whose eaves hang too low in front of a door;
- paths steeper than 40 degrees.

## Limits

200 different pieces, 5000 copies, and 300 by 300 squares of ground. Stairs are straight or have one landing:
there are no spirals, and rooms are never turned. A roof can be up to 200 m long and 100 m high, and covers
a rectangle: give an L-shaped building one for each wing. A piece has at most three lighter versions for far
away, and only with `for unreal`; the ground has none.

## Places here

They use the existing props and flat colours. They show what the tool can do and are not finished designs.

| Recipe | What it shows | What you can adjust |
| --- | --- | --- |
| `motel-room.json` | Two rooms sharing a wall, doors, windows and props. | `width`, `depth`, `bathroom` |
| `market-lane.json` | Hills, a path, stalls, lanterns in rows and scattered stones. | `lanterns`, `stones`, `hills` |
| `two-storey-house.json` | Two floors, stairs with a railing, a roof and a porch. | `width`, `depth`, `pitch` |
