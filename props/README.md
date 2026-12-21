# Prop recipes

A prop recipe describes an object, such as an ice machine, a crate or a lamp, as a list of simple
parts. Blender bevels the edges, cuts the openings, joins everything into one mesh and saves a
GLB, and aRigStudio makes a turnaround sheet. Recipes are plain text, so Claude can write one from
a description and change it on request.

In the Windows editor, choose **Build an object**, pick a recipe and choose where to save the model.
Blender builds it in the background while you work. The editor shows an eight-view preview when the
model and sheet are ready. Your current scene stays open and the object is saved separately.

You can also use the no-mouse instruction `build-prop`.

```
build-prop motel-ice-machine
```

This saves `motel-ice-machine.glb` and `motel-ice-machine-sheet.png` next to the instruction file.
`build-prop motel-ice-machine as lobby-ice` picks other file names. It needs Blender (see `Blender/README.md`).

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

### Parts

Every part has a `shape`, a `material` from the list above, and `at` (its centre). Optional:
`name`, `turn` (degrees around x, y and z), and `bevel` (how much to round the edges, in metres).

| Shape | Its own settings |
| --- | --- |
| `box` | `size`: width, height, depth. |
| `cylinder` | `radius`, `length`, and `axis` (`"x"`, `"y"` or `"z"`; standing up on `"y"` unless given). `sides` overrides how round it is. |
| `text` | `text`, `size` (letter height), `depth` (how far it stands out). It reads from the front. |

Any part can also have:

| Setting | Meaning |
| --- | --- |
| `repeat` | `{"count": 8, "step": [0, -0.024, 0]}` makes that many copies, each one step further. Good for louvers and slats. |
| `mirror` | `"x"` adds a copy on the other side (left and right), `"z"` front and back, `"xz"` all four corners. |
| `cuts` | A list of boxes or cylinders carved out of the part, for recesses, slots and holes. Each cut takes `at`, `turn`, `repeat` and `mirror` too. |
| `bevelSegments` | How smooth a bevel is, 1 to 12 (3 unless given). |

## Recipes here

| Recipe | What it is |
| --- | --- |
| `motel-ice-machine.json` | A free-standing motel ice machine in the stylized realistic look, for Last Stop Motel. Original design. |
| `lantern-walk.json` | Tidebell Quay timber walkway, 3 m wide × 1.58 m tall × 3 m deep. Deck height is 0.32 m. |
| `lantern-post.json` | Matching amber lantern, 1.08 m wide × 3.31 m tall × 0.99 m deep, on a 0.58 m square foot. |

Build both with `Docs/examples/lantern-walk.txt`. Both origins are centred at ground level.
Repeat the walk every 3 m along Z so the half uprights meet. For a level landing at Y = 0,
set the walk to Y = -0.32 m. Place lanterns on the landing at X = ±1.35 m, Z = 1.9 m
relative to the last walk centre at the +Z end. The glass glows on its own. Add a warm
light at the core (2.25 m above the foot) if the game needs light on nearby surfaces.
