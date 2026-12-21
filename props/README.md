# Prop recipes

A prop recipe describes an object, such as an ice machine, a crate or a lamp, as a list of simple
parts. Blender bevels the edges, cuts the openings, joins everything into one mesh and saves a
GLB, and aRigStudio makes a turnaround sheet. Recipes are plain text, so Claude can write one from
a description and change it on request.

Build one with the no-mouse instruction `build-prop`:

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
