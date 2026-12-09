# Assets

The game runs entirely on procedural placeholders. Drop real assets into these
paths and they are picked up automatically, no code changes needed.

## Trash models (`assets/trash/`)

| File | Replaces |
| --- | --- |
| `styrofoam_cup.tscn` | Styrofoam cup |
| `soda_can.tscn` | Crumpled soda can |
| `plastic_bottle.tscn` | Plastic bottle |
| `plastic_bag.tscn` | Plastic bag |
| `snack_wrapper.tscn` | Snack wrapper |
| `glass_bottle.tscn` | Glass bottle |
| `juice_box.tscn` | Juice box |
| `pizza_box.tscn` | Pizza box |
| `newspaper.tscn` | Crumpled newspaper |
| `takeout_box.tscn` | Takeout box |
| `cardboard_box.tscn` | Cardboard box |

Each scene's root should be a `Node3D` with your meshes underneath, centred on the
object and about real-world size (a can is roughly 12 cm tall). Optionally add a
`CollisionShape3D` named **`Collision`** directly under the root; it replaces the
placeholder collision shape. In that case the item is placed on the ground the way
it's oriented in your scene. Without one, the placeholder's resting poses are used
(e.g. cans lying on their side or standing).

Thousands of copies are drawn with MultiMesh, so keep these models light (a few
hundred triangles) and use `MaterialOverride` on the MeshInstance3D, or materials
on the mesh itself. Per-surface override materials are ignored. Gameplay numbers (value, mass, bounce, wind) live in
`scripts/Trash/TrashCatalog.cs`, and the grip point and radius in
`scripts/Trash/TrashFactory.cs`.

## Props (`assets/props/`)

| File | Replaces | Notes |
| --- | --- | --- |
| `tongs.tscn` | The grabber viewmodel | Tongs point down **-Z** from the handle at the origin. Child `Node3D`s it looks for: `Head` (slides out along -Z as the shaft telescopes; put the jaws and tip inside it), `JawLeft` / `JawRight` (rotate around local Y to open), `Trigger`, `Tip` (where trash is held, required), and optionally `Telescope` (its Z scale is set to the extension in metres, so model it 1 m long along -Z). |
| `trash_bag.tscn` | The bag at the bottom-left of the view | It's scaled up as the bag fills. |
| `recycling_station.tscn` | The kiosk | Front faces **+Z**. The bins' catch areas and the interact zone are still added in code. |

## Audio (`assets/audio/`)

Any of these, as `.ogg`, `.wav` or `.mp3`, replaces the synthesised placeholder:

`tong_clack`, `tong_grip`, `can_crunch`, `can_clink`, `soft_tok`, `plastic_bonk`,
`glass_clink`, `rustle`, `bag_pop`, `whoosh`, `coins`, `purchase`, `denied`, `step`, `chirp`,
and `ambience` (looping background).

## Keeping the look

Use `shaders/toon.gdshader` on imported models: create a `ShaderMaterial`, set its
shader to that file and plug your texture into `albedo_texture`. The ink outline is
a screen-space effect, so imported models get it automatically, except trash. Grabbable
trash deliberately has no outline. Its materials are swapped for a copy that opts out
(`Toon.NoOutline`): toon materials get `no_outline = true`, and standard materials get
roughness 0. If a trash model uses its own custom shader, write `ROUGHNESS = 0.0;` in it
to opt out as well.
