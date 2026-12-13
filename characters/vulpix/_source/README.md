# How Vulpix was made

Alolan Vulpix is animated from Gemini-generated sprite sheets, by way of the
PokeBuddy pipeline (the maintainer's workspace, not this repository): each sheet
is a 4x2 grid of eight poses of the same character on a white background. The
pipeline cuts each pose out with a flood fill from the edges, erodes the white
halo, flips it to face right, scales it to a common size on a 512x512 canvas
(anchor [256, 505], the point between its feet near the bottom), and encodes
animated WebP. The app never reads this folder (its name starts with `_`); it
is here so where the animations came from is on record.

| Sheet | Clips |
| --- | --- |
| idle | `idle` (eye-blink cycle) |
| walk | `walk` (happy trot) |
| sit | `sit` |
| sleep | `sleep` (curled up) |
| happy | `dance_happy` (play bow), and the poses `action_pounce` is built from |
| turnaround | `dance_spin` |
| (transforms of the above) | `dance_bounce`, `dance_zoomies`, `dance_star_jump`, `action_nod_off`, `action_sig_ice_twirl` |
| mousing dive | `action_mousing_dive` |
| burrow | `action_burrow_peek` |
| aurora look | `dance_aurora_look` |

The core clips (`dd_idle`, `dd_walk`, `dd_sit`, `dd_nap`, `dd_dance_bounce`,
`dd_happy`, `dd_dance_spin`) were re-exported on 2026-12-12 as eight unique
frames each, with the holds carried by per-frame durations instead of repeated
frames; that export faced left, so each frame was mirrored back to face right
and re-encoded losslessly (Pillow), which keeps the drawings pixel-identical
and preserves every frame duration. Re-encoding through ffmpeg's or sharp's
animated WebP writers introduces faint disposal banding in the transparent
areas, so they are not used for these files.

`dance_snow_shake` and `action_pounce` were generated from the pack's own
frames with Pillow: the shake is the idle pose oscillated a few degrees with
soft snowflakes shed from the fur, and the pounce strings the happy sheet's
play-bow poses into crouch (with a rear wiggle), leap and landing.

`action_mousing_dive`, `action_burrow_peek` and `dance_aurora_look` came from
three further Gemini sheets generated the same way (the sheets themselves are
large and stay in the maintainer's workspace). They went through the same
mirror-and-lossless-encode step.

`character.json` sets the height on screen to 150 pixels at 100% size, like
the other packs here (the pipeline exports carry a larger frame-space height),
faces right, and leaves the alpha alone (`"removeBackground": false`): the
cut-outs already have real transparency.


On 2026-12-12 the walk and Happy animations were repacked from refined
16-pose Gemini sheets (a neutral stepping sheet for walk, a happy trotting
sheet with play-bow dips for Happy), cut out from the sheets' mottled grey
background by a distance flood from each cell's borders, flipped to face
right, normalized to the same 512 canvas and anchor, and encoded losslessly
with the holds as per-frame durations (16 unique poses instead of 8). The
standing-happy sheet became a new dance, Prance. Idle, sit and sleep keep
the earlier sheets: no refined sheets were made for them.


The pixel-art sheets of 2026-12-12’s following batch (grooming, gallop) were cut
from dark gridded sheets by luminance flood, flipped to face right where
needed, nearest-neighbour scaled onto the same canvas (so the pixel art stays
crisp), scrubbed of their drawn ground lines, and encoded losslessly. Run is
an action with travel: the mate gallops across the screen while it plays.

## Rebuilding

The sheet-cutting and clip-building scripts are in the PokeBuddy workspace
(`dd-pipeline/scripts/make-gemini-pack.mjs` and friends): cut a new sheet the
same way, flip each frame to face right, and encode animated WebP losslessly
with per-frame durations. Then right-click the mate and choose
**Character > Reload characters**.

On 2026-12-13 the pack was rebuilt from a new set of dark-background 4x4
Gemini sheets (16 poses each): idle, sit, sleep, Happy (play bow), Prance,
Spin, Zoomies, Star Jump, Nod Off, Snow Shake, Pounce, Mousing Dive,
Burrow & Peek, Groom Paw, Run (pixel gallop, nearest-neighbour scaled) and
the Ice Twirl signature were re-cut (luminance flood + fragment merge),
normalized to the same 512 canvas/anchor facing right, and encoded
losslessly with Pillow (holds as per-frame durations, no baked transforms
or dissolves). Walk keeps the refined stepping sheet from the previous
repack and Aurora Look keeps its earlier pose sheet (aurora ribbons are
rejected overlay slop). Sheets live in the PokeBuddy workspace
(banana/vulpix-2026-12-13) as the reference point.
