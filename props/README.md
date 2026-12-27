# Prop recipes

A prop recipe describes an object, such as an ice machine, a crate or a lamp, as a list of simple
parts. Blender bevels the edges, cuts the openings, joins everything into one mesh and saves a
GLB, and aRigStudio makes a turnaround sheet. Recipes are plain text, so Claude can write one from
a description and change it on request.

In the Windows editor, choose **Build an object**, pick a recipe and choose where to save the model.
If the recipe has settings, a small window shows them first as sliders and choices. **Reset** puts
them back, and the editor remembers what you last used until you close it.
Blender builds it in the background while you work. The editor shows an eight-view preview when the
model and sheet are ready. Your current scene stays open and the object is saved separately.

You can also use the no-mouse instruction `build-prop`.

```
build-prop motel-ice-machine
```

This saves `motel-ice-machine.glb` and `motel-ice-machine-sheet.png` next to the instruction file.
`build-prop motel-ice-machine as lobby-ice` picks other file names. It needs Blender (see `Blender/README.md`).

Recipes with settings can be changed on the way:

```
prop-settings
prop-settings bedside-table
build-prop bedside-table with width=0.7 drawers=3 as wide-table
```

The first line lists every recipe, the second lists one recipe's settings and how far each can go,
and the third builds a changed copy. Listing works without Blender.

`build-prop bedside-table for unreal` adds collision: a few simple, invisible shapes that Unreal uses to
stop players. Doorways and the space under a table stay open; lettering, neon and other small details are
left out. Other programs show those shapes as extra meshes named `UCX_...`, so leave `for unreal` off for them.
In the Windows editor, pick **3D object for Unreal** as the file type when saving.

To put props together into a room or a street, see `places/README.md`.

## Frame and units

Metres. Y is up, the front faces +Z, and the floor is y = 0, the same as characters. The GLB comes
out in glTF's standard frame, which Unreal, Unity and Blender all convert on import.

## The recipe

```json
{
  "format": "aRigStudio prop 1",
  "name": "Motel ice machine",
  "style": "stylized realistic",
  "about": "One or two sentences for people.",
  "materials": {
    "steel": { "color": "#B9BEC2", "metal": 1.0, "rough": 0.36 },
    "light_green": { "color": "#2FE36A", "glow": 6.0 }
  },
  "parts": [
    { "name": "Bin", "shape": "box", "size": [0.76, 1.0, 0.74], "at": [0, 0.65, 0], "bevel": 0.012, "material": "steel" }
  ]
}
```

`style` and `about` are notes; the builder does not read them.

### Materials

| Setting | Meaning |
| --- | --- |
| `color` | The surface colour, like `#B9BEC2`. |
| `metal` | 0 for paint, plastic, wood and rubber; 1 for bare metal. |
| `rough` | 0 is mirror-shiny, 1 is fully matte. Brushed steel is about 0.35. |
| `glow` | Makes it give off its own light, such as an indicator lamp. 0 is off. |
| `clear` | How see-through it is, from 0 (solid) to 0.95. Window glass is about 0.9. Needs "prop 2". |

See-through parts are saved as a second mesh in the same file, named after the prop with `_glass` on
the end, because Unreal's Nanite format cannot draw them. (A prop that is all glass stays one mesh.) Put something inside a glass shape, such
as a liquid a little smaller than its bottle, and it shows through.

### Which format to write

| First line | When |
| --- | --- |
| `"format": "aRigStudio prop 1"` | Boxes, cylinders and text with plain numbers. Older recipes stay as they are and build exactly as before. |
| `"format": "aRigStudio prop 2"` | Anything that uses a sphere, cone, spin, sweep or hull, settings, formulas or `when`. |

If a recipe uses something newer without saying "prop 2", aRigStudio tells you which part and what
to change. In a "prop 2" recipe every part also has to come out as a closed solid. If a cut
leaves a hole, the message names the part.

### Parts

Every part has a `shape`, a `material` from the list above, and `at` (its centre). Optional:
`name`, `turn` (degrees around x, y and z), and `bevel` (how much to round the edges, in metres).

| Shape | Its own settings |
| --- | --- |
| `box` | `size`: width, height, depth. |
| `cylinder` | `radius`, `length`, and `axis` (`"x"`, `"y"` or `"z"`; standing up on `"y"` unless given). `sides` overrides how round it is. |
| `text` | `text`, `size` (letter height), `depth` (how far it stands out). It reads from the front. |
| `sphere` | `radius`: one number, or `[across, up, deep]` for an oval. `sides` overrides how round it is. |
| `cone` | `radius` (bottom), `topRadius` (0, a point, unless given), `length`, `axis`, `sides`. With `"sides": 4` it is a tapered square post; `radius` then reaches to the corners, and `"turn": [0, 45, 0]` faces a flat side forward. |
| `spin` | `profile`: a side outline spun around the middle, for bottles, bowls and lamps. See below. |
| `sweep` | `path`: a round or rectangular bar that follows a line, for pipes, handles, cables and rails. See below. |
| `hull` | `points`: a list of at least four `[x, y, z]` corners, measured from `at`. It is the solid you get by stretching a skin tight round them: wedges, ramps, gables and sloping slabs. It never curves inwards; a point inside the others does nothing. |

The last five need "prop 2".

**Spin.** Each `profile` point is `[distance from the middle, height]`. Go up the outside; for a
bowl, carry on over the rim and down the inside. A first or last point that is not at distance 0 is
closed with a flat disc. `at` is where `[0, 0]` of the profile sits, not the centre. `axis` and
`sides` work as they do for a cylinder.

```json
{ "name": "Bowl", "shape": "spin", "smooth": true, "material": "clay",
  "profile": [[0, 0], [0.06, 0], [0.06, 0], [0.13, 0.05], [0.15, 0.12], [0.15, 0.12], [0.14, 0.12], [0.14, 0.12], [0.12, 0.06], [0, 0.02]] }
```

**Sweep.** Each `path` point is `[x, y, z]`, measured from `at`. Give `radius` for a round bar or
`"size": [width, height]` for a rectangular one. Width runs level and height runs up; if the path
starts straight up or down, width is left to right and height is front to back.

```json
{ "name": "Handle", "shape": "sweep", "radius": 0.006, "bend": 0.012, "material": "brass",
  "path": [[-0.06, 0, 0], [-0.06, 0, 0.03], [0.06, 0, 0.03], [0.06, 0, 0]], "at": [0, 0.5, 0.2] }
```

| For `spin` and `sweep` | Meaning |
| --- | --- |
| `"smooth": true` | Draws a smooth curve through the points. Give a point twice to keep a sharp corner there. |
| `"loop": true` | Joins the last point to the first. A looped `spin` is a ring, such as a tyre or hoop; a looped `sweep` is a frame. |
| `bend` (sweep only) | Rounds the corners of a straight path by this radius. |

A profile or path that crosses itself, doubles back, or is too thick for its own bends is refused
with a message naming the part.

Any part can also have:

| Setting | Meaning |
| --- | --- |
| `repeat` | `{"count": 8, "step": [0, -0.024, 0]}` makes that many copies, each one step further. Good for louvers and slats. |
| `mirror` | `"x"` adds a copy on the other side (left and right), `"z"` front and back, `"xz"` all four corners. |
| `cuts` | A list of shapes carved out of the part, for recesses, slots and holes: boxes and cylinders, and in "prop 2" also spheres, cones, spins, sweeps and hulls. Each cut takes `at`, `turn`, `repeat` and `mirror` too. |
| `collision` | Only matters with `for unreal`. `"none"` leaves the part out of what players bump into. `"only"` is the opposite: solid but never drawn, such as the smooth ramp that carries feet up a stair. |
| `bevelSegments` | How smooth a bevel is, 1 to 12 (3 unless given). |
| `when` | "Prop 2" only. A formula; the part (or cut) is built only when it comes to more than zero. |

A bevel needs room: keep it under half the width of the narrowest groove or edge on the part.

### Settings (sliders and choices)

A "prop 2" recipe can list settings, and use their names in any number:

```json
"settings": [
  { "name": "width", "label": "Width in metres", "default": 0.5, "low": 0.4, "high": 0.75 },
  { "name": "drawers", "label": "Drawers", "default": 2, "low": 1, "high": 3, "step": 1 },
  { "name": "tag", "label": "Paper tag", "default": 1, "choices": { "No": 0, "Yes": 1 } }
],
"parts": [
  { "name": "Drawer", "shape": "box", "size": ["=width - 0.05", 0.15, 0.03], "at": [0, 0.2, 0.2],
    "repeat": { "count": "=drawers", "step": [0, 0.16, 0] } },
  { "name": "Tag", "shape": "box", "size": [0.03, 0.05, 0.002], "at": [0, 0.3, 0.2], "when": "=tag" }
]
```

`name` is one word for formulas and instructions; `label` is what people see. `step` is a whole
number and makes the slider move in steps. `choices` gives each pick a name and a number.

A formula is text that starts with `=`. It knows numbers, setting names, `+ - * /`, brackets,
`min( , )`, `max( , )` and `round( )`, and nothing else. Counts must come out whole, so use `round`
when dividing. For one of several choices, `"when": "=1 - (colour - 2) * (colour - 2)"` is true only
for choice 2. Words, colours, `axis` and `mirror` can't be formulas.

aRigStudio works the formulas out first and hands Blender plain numbers. A mistake is explained
with the part and field it is in.

## Recipes here

| Recipe | What it is |
| --- | --- |
| `motel-ice-machine.json` | A free-standing motel ice machine in the stylized realistic look, for Last Stop Motel. Original design. |
| `lantern-walk.json` | Tidebell Quay timber walkway, 3 m wide × 1.58 m tall × 3 m deep. Deck height is 0.32 m. |
| `lantern-post.json` | Matching amber lantern, 1.08 m wide × 3.31 m tall × 0.99 m deep, on a 0.58 m square foot. |

These eight have settings. All are original designs.

| Recipe | What it is | What you can adjust |
| --- | --- | --- |
| `bedside-table.json` | Last Stop Motel: walnut bedside table on brass-tipped legs. | `width`, `height`, `depth`, `drawers` |
| `luggage-cart.json` | Last Stop Motel: brass birdcage luggage cart with carpeted deck and casters. | `length`, `width`, `height`, `rails` |
| `vending-machine.json` | Last Stop Motel: lit snack machine with made-up snacks. They sit behind a glass window. | `width`, `height`, `shelves`, `columns`, `light` |
| `neon-sign.json` | Last Stop Motel: two-sided roadside neon sign. | `height`, `vacancy`, `arrow`, `glow` |
| `treasure-chest.json` | JRPG: iron-strapped chest, shut, or open with treasure inside. | `width`, `depth`, `open`, `straps` |
| `potion-bottle.json` | JRPG: round potion bottle in a gold cage. See-through glass, a little over half full. | `height`, `width`, `liquid`, `tag`, `glow` |
| `wishing-well.json` | JRPG: stone well with winch, bucket and tiled roof. | `radius`, `courses`, `roof` |
| `market-stall.json` | JRPG: stall with striped awning and crates. A wider one gets more stripes and crates. | `width`, `height`, `goods`, `lanterns` |

`Docs/examples/adjustable-props.txt` shows how to build them with changes.

For the lantern pair, use `Docs/examples/lantern-walk.txt`. Both origins are centred at ground level.
Repeat the walk every 3 m along Z so the half uprights meet. For a level landing at Y = 0,
set the walk to Y = -0.32 m. Place lanterns on the landing at X = ±1.35 m, Z = 1.9 m
relative to the last walk centre at the +Z end. The glass glows on its own. Add a warm
light at the core (2.25 m above the foot) if the game needs light on nearby surfaces.
