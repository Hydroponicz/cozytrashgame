# Cozy Trash

A cozy first-person game about tidying up a sleepy city block with a satisfying pair
of grabber tongs. Pick up litter, fill your bag, sell it at the recycling center and
upgrade your gear.

Built with **Godot 4.7.2 (.NET / C#)**. Everything you see is a procedural placeholder,
so the project runs with no imported assets. See [`assets/README.md`](assets/README.md)
for how to drop in real models and sounds.

## Running it

1. Open the folder in the **.NET build** of Godot 4.7.2 (the standard build can't run C#).
2. Press **Build** (hammer icon, top right) the first time, then **Run** (F5).

`scenes/Main.tscn` is the main scene. The whole level is assembled in code from
`scripts/Core/Main.cs`.

## Controls

| Input | Action |
| --- | --- |
| WASD / arrows | Walk |
| Shift | Hurry |
| Space | Hop |
| Hold Left Mouse | Grab with the tongs (let go to drop) |
| E (or F) while holding | Pop it in your bag |
| Right Mouse while holding | Toss it |
| E near the RECYCLE stand | Sell your bag and buy upgrades |
| Esc / Tab | Menu (click-to-grab toggle, mouse sensitivity, brightness, anti-aliasing, upscaling, reset) |

You can also throw or drop trash straight into the three bins in front of the
recycling stand to get paid on the spot.

## Design pillars (from the concept notes)

- **Urban environment, no traffic.** A small park with a fountain, surrounded by a ring
  road and shops. The streets are closed for a street fair, which is why there are no
  cars.
- **Cel shaded, warm colours, lighting and shading.** Golden-hour sun, lilac ambient
  shadows, a two-band toon shader (`shaders/toon.gdshader`) and a screen-space ink
  outline (`shaders/outline_post.gdshader`).
- **Trash, and loads of it:** styrofoam cups, crumpled soda cans, plastic bottles,
  plastic bags, snack wrappers, glass bottles, juice boxes, pizza boxes, crumpled
  newspaper, takeout boxes and cardboard boxes. Cans are crushed differently. The
  block looks like a fleet of garbage trucks exploded: about 30 knee-to-waist-high
  mounds with litter sprayed around them, plus loose litter everywhere. That's roughly
  28,000 pieces on the default **Insane** setting. **Esc → Trash amount** switches
  between Cozy (~2.5k), Lots (~10k), Insane (~28k) and Ridiculous (~60k), and
  rebuilds the block.
- **Upgradeable bag** that stores trash. It visibly swells as it fills.
- **Tongs / grabber: satisfying, with good physics.**
  - A sphere-cast aim assist highlights what you can reach.
  - The tongs swing toward the trash and the shaft telescopes out to it, after a
    tiny wind-up. The jaws snap shut on the trash where it lies, pause for a short
    "chomp", then reel back in with the trash dangling.
  - Held trash hangs from a spring at its pinch point, so it dangles, swings and
    bumps into things.
  - Grabbing adds squash-and-stretch, sparkles, a tiny camera kick and a sound for
    each material.
  - The tongs sway with mouse look and lean toward the weight of what you're holding.
- **Sell bags of trash.** Soda cans are worth the most. A completely full bag gets a
  15% bonus.

## Graphics options

Set these in the Esc menu. They are saved and applied in `scripts/Core/GraphicsSettings.cs`.

- **Anti-aliasing:** Off, FXAA, SMAA, MSAA 4x + SMAA (the default, crispest on cel
  shading) or TAA.
- **Upscaling:** native resolution, FSR 2 (Native AA / Quality / Balanced /
  Performance) or FSR 1. FSR 2 does its own temporal AA.
- **Brightness:** scales the tonemap exposure.

DLSS isn't built into Godot. It would need a third-party GDExtension.

## Gameplay loop and tuning

| Trash | Value | Bag slots |
| --- | --- | --- |
| Soda can | $6 | 1 |
| Plastic bottle | $4 | 2 |
| Styrofoam cup | $2 | 1 |
| Snack wrapper | $2 | 1 |
| Plastic bag | $1 | 1 |
| Glass bottle | $5 | 2 |
| Cardboard box | $4 | 3 |
| Pizza box | $3 | 2 |
| Juice box | $2 | 1 |
| Takeout box | $2 | 1 |
| Crumpled newspaper | $1 | 1 |

Upgrades (`scripts/Core/GameState.cs`):

- **Bigger Bag:** 10 → 55 slots
- **Long Grabber:** reach 2.6 → 5.6 m
- **Snappy Spring:** how fast the tongs shoot out and reel in
- **Comfy Shoes:** walk speed

The HUD shows how tidy the block is, with a toast at each milestone. Want more?
**Esc → Call in another garbage truck** dumps two more heaps somewhere away from you.
Light pieces get pushed around by the odd gust of wind (`scripts/Trash/WindSystem.cs`).
Money, bag and upgrades save to `user://save.json`. The trash itself is generated
fresh each session.

## Performance: how tens of thousands of pieces stay cheap

`scripts/Trash/TrashField.cs` owns every piece of trash as a small record.

- **Dormant pieces** have no node and no physics body. They're drawn as instances of
  a MultiMesh, using a merged **low-poly** version of their variant (one mesh, colours
  baked into vertices, about 40 triangles). MultiMeshes are split into 40 m regions, so
  trash behind you is frustum-culled. Dormant trash casts no shadows.
- **Active pieces** are real `RigidBody3D`s. The **nearest** dormant pieces are
  promoted first, at most 400 at a time. When the budget is full, the farthest
  sleeping body is swapped out for a closer piece. When you aim the tongs at a dormant
  piece (e.g. deep in a mound), it's promoted on the spot so it's always grabbable.
  Bodies that are far away and asleep are demoted back to the MultiMesh where they
  came to rest.
- **Bodies spawn asleep**, so a mound costs almost nothing until you disturb it.
  Grabbing from a mound wakes the neighbours so they tumble.
- **Shared looks:** each kind has 5–9 pre-built variants (full-detail for physics,
  low-poly for far away), so meshes, materials and collision shapes are shared.
- **No per-frame code when idle:** items run `_PhysicsProcess` only while awake and
  `_Process` only while flying into the bag. Only active pieces within 7 m cast shadows.
- **Generation is spread over physics ticks** (1,500 placements per tick), so even
  the Ridiculous setting doesn't freeze the game; you watch the trucks arrive. Mounds
  stack on a temporary height field so pieces rest on each other instead of
  overlapping, and that memory is freed afterwards.

Tune it with the exported values on `TrashField` (`ActiveRadius`, `MaxActive`,
`ShadowRadius`, `GenerationBudget`) and the `Preset()` table for the amounts.
Ridiculous puts roughly 2–3 million triangles of dormant trash on screen, so it needs
a decent GPU.

## Project layout

```
scenes/Main.tscn            entry scene (just runs Main.cs)
shaders/                    toon, ink outline, hover glow
scripts/Core/               Main (level assembly), GameState (economy + save), input, layers
scripts/Player/             PlayerController, Grabber (grab/hold/throw/bag), Tongs, BagView
scripts/Trash/              TrashField (spawning + dormant/active streaming), TrashItem (physics + hold spring),
                            TrashFactory + TrashVariant (shared placeholder looks), catalog, wind
scripts/World/              CityBuilder (procedural block), RecyclingStation
scripts/UI/                 Hud (prompts, bag, money, toasts, shop, pause), theme, crosshair
scripts/Audio/Sfx.cs        synthesised placeholder sound effects and ambience
assets/                     drop-in folder for your models and audio
```

Default key bindings are added in code (`scripts/Core/GameInput.cs`) only when an
action has no events. Anything you set in **Project Settings → Input Map** takes
priority.

## Ideas for next steps

- Swap in real trash, tong and bag models (see `assets/README.md`).
- Day/night cycle with the street lamps fading in.
- Neighbours who wave, comment or tip you for a clean street.
- A "cleanliness" meter per street that brightens the area (more flowers, birds).
- Rare finds: lost keys, a vintage bottle cap, a soggy concert ticket.
- Gamepad support and rebinding UI.
