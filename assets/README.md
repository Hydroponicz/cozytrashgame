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

Each scene's root should be a `Node3D` with your meshes underneath, centred on the
object and about real-world size (a can is roughly 12 cm tall). Optionally add a
`CollisionShape3D` named **`Collision`** directly under the root; it replaces the
placeholder collision shape. Gameplay numbers (value, mass, bounce, wind) live in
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
`rustle`, `bag_pop`, `whoosh`, `coins`, `purchase`, `denied`, `step`, `chirp`,
and `ambience` (looping background).

## Keeping the look

Use `shaders/toon.gdshader` on imported models: create a `ShaderMaterial`, set its
shader to that file and plug your texture into `albedo_texture`. The ink outline is
a screen-space effect, so imported models get it automatically.
