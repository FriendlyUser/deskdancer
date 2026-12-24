# How Deerling was made

Deerling (spring form) is animated from Gemini-generated sprite sheets, by way
of the PokeBuddy pipeline (the maintainer's workspace, not this repository):
each sheet is a 4x2 grid of eight poses of the same character on a white
background. The pipeline cuts each pose out with a flood fill from the edges,
erodes the white halo, flips it to face right, scales it to a common size on a
512x512 canvas (anchor [256, 505], the point between its feet near the
bottom), and encodes animated WebP. The app never reads this folder (its name
starts with `_`); it is here so where the animations came from is on record.

| Sheet | Clips |
| --- | --- |
| idle | `idle` (eye-blink cycle) |
| walk | `walk` (stride cycle), and the frames `dance_frolic` hops on |
| sit | `sit` |
| sleep | `sleep` (curled up) |
| happy | `dance_happy` |
| happy trot | `dance_trot_happy` |
| turnaround | `dance_spin` |
| (transforms of the above) | `dance_bounce`, `dance_zoomies`, `dance_star_jump`, `action_nod_off`, `action_sig_take_down` |
| graze | `action_graze_nibble` |
| butterfly watch | `action_butterfly_watch` |
| foreleg stamp | `dance_foreleg_stamp` |

The core clips (`dd_idle`, `dd_walk`, `dd_sit`, `dd_nap`, `dd_dance_bounce`,
`dd_happy`, `dd_dance_spin`) were re-exported on 2026-12-12 as eight unique
frames each, with the holds carried by per-frame durations instead of repeated
frames; that export faced left, so each frame was mirrored back to face right
and re-encoded losslessly (Pillow), which keeps the drawings pixel-identical
and preserves every frame duration. Re-encoding through ffmpeg's or sharp's
animated WebP writers introduces faint disposal banding in the transparent
areas, so they are not used for these files.

`dance_petal_shake`, `dance_frolic` and `action_sneeze` were generated from
the pack's own frames with Pillow: the shake is the idle pose oscillated a few
degrees with petals drifting from the flower on its head, the frolic is the
walk cycle with a bounding hop and pitch on each stride, and the sneeze is an
inhale squash, a head jerk, and a small puff of pollen at its nose.

`action_graze_nibble`, `action_butterfly_watch` and `dance_foreleg_stamp`
came from three further Gemini sheets generated the same way (the sheets
themselves are large and stay in the maintainer's workspace). They went
through the same mirror-and-lossless-encode step. No butterfly is drawn in
Butterfly Watch: the poses turn and tilt its head following something just out
of frame, which is how the sheet was generated.

`character.json` sets the height on screen to 150 pixels at 100% size, like
the other packs here (the pipeline exports carry a larger frame-space height),
faces right, and leaves the alpha alone (`"removeBackground": false`): the
cut-outs already have real transparency.


On 2026-12-12 idle, walk, sit, sleep, Happy and Frolic were repacked from
refined 16-pose Gemini sheets, cut out from the sheets' mottled grey
background by a distance flood from each cell's borders, flipped to face
right, normalized to the same 512 canvas and anchor, and encoded losslessly
with the holds as per-frame durations (16 unique poses instead of 8). Frolic
uses the side-view leap poses only, centre-aligned so the airborne offsets
survive; the sheet's front-facing star-jump poses are not used, and Star Jump
keeps its earlier transform clip.


The pixel-art sheets of 2026-12-12’s following batch (bucking play-kick,
gallop) were cut from dark gridded sheets by luminance flood, flipped to face
right where needed, nearest-neighbour scaled onto the same canvas (so the
pixel art stays crisp), and encoded losslessly. Run is an action with
travel: the mate gallops across the screen while it plays.

On 2026-12-14 `idle`, `sit` and `walk` were rebuilt from new 4x4 green-screen Gemini sheets (standing blink, lying-down blink, trotting gait; `Gemini_Generated_Image_9l84i9l84i9l84i9`, `adbiagadbiagadbi`, `lwx08qlwx08qlwx0`): chroma flood from the cell borders, largest piece kept, strong-green pockets removed, eroded and feathered. Idle and sit are bottom/centre-aligned per frame (sit also per-frame height-normalised, its sheet frames jitter ~4% in drawn size); walk uses one transform anchored on its contact frames. All normalised to the existing canvas heights (idle content 410px, anchor [256, 490]; sit/walk bottoms at 491-492), so `character.json` is unchanged. Script: `build_deeridle.py` in this folder.

On 2026-12-14 all 20 clips were rebuilt to the unified spec in the maintainer's master prompt: 18 from new 4x4 green-screen sheets (blue for graze), chroma-keyed with edge decontamination, one transform per clip anchored on its grounded/standing frames, standing height normalised per clip to 370px in the 512 canvas with hoof baseline y=492, durations stretched from the 16 sheet frames to each clip's spec total (action_run kept at exactly 1.36s over its 16 frames), and every anchor in `character.json` set to [256, 492] (names and run travel preserved). `dance_happy` and `dance_bounce` had no new sheets, so their existing frames were renormalised onto the same scale/anchor. Script: `build_rebuild20.py` in this folder.

Later on 2026-12-14 all 20 clips were audited frame by frame and refined with `build_refine.py`:

- **Proportions & floor grounding**: rescaled `sit` (`0.84x`) and `sleep` (`0.83x`) from their bloated lying-down height (`367px`) to match `idle` and `action_nod_off`'s true resting anatomy (`~305px`), fixed `f0` (-4%) size jitter with fine pixel registration, added a smooth glance-in frame on `sit`, removed the flickering baked-in cyan `Zzz` letters from `sleep` so they no longer clash with DeskDancer's own sleep particles, and lowered `action_nod_off`'s lying-down frames (`f3..f9`, `f11..f12`) by ~18px onto the floor line while keeping the startled hop on `f10` airborne.
- **Dances & seams**: scaled `dance_bounce` down from `395px` (+7.6% oversized) to `367px` matching `idle` and dropped its duplicate end frame (`f7` ~= `f0`) for a springy 7-frame loop; reordered `dance_star_jump` to start upright (`f12`) with a monotonic crouch entry so entering from `idle` and looping are both seamless (cutting the loop seam jump roughly in half).
- **Edges, timings & manifest**: despilled green chroma fringe across all 19 green-screen clips (notably `action_butterfly_watch` wings, `dance_star_jump` sparkles and `action_sig_take_down`) and blue-screen fringe on `action_graze_nibble` (preserving the green grass tuft); removed tiny stray noise specks; tuned stride, spin and action timings; added `"name": "Take Down"` to `action_sig_take_down` in `character.json` (fixing `"Sig Take Down"` in menus); and replaced `action_run`'s linear `travel` with an eased acceleration/deceleration curve synced to the gallop frames so hooves never slide while standing still.

On 2026-12-15 a dedicated `drag.webp` clip (also covering `fall` via DeskDancer's fallback) was added from an AI-generated (Gemini) 4x2 chroma-green sprite sheet referenced from Deerling's canonical standing pose: scruff-dangling mid-air loop with all four hooves kicking and surprised expression (8 frames, 700ms total, native 1:1 resolution with `scale: 1.18` in `character.json` matching `idle` head proportions, anchor `[256, 492]`, hue-safe green despill and outer-edge decontamination, lossless animated WebP). Script: `build_drag.py` in this folder.

On 2026-12-23 `dance_bounce.webp` was upgraded from 7 frames to a smooth 12-frame loop (`85 ms/frame`, `fringe=0`, `medianRGB` dist `6.1`) using three chained 2×2 chroma-green `#00FF00` sprite sheets (`sheetA`–`sheetC`) generated with Gemini Web and converted via `tools/build_move_clip.py --key green --no-fill-holes --match-idle-palette` (anchor `[255.5, 490.5]`).

On 2026-12-24 added dedicated 12-frame `fall.webp` (`70 ms/frame`, `fringe=0`) and upgraded `drag.webp` (`8f → 12f`, `80 ms/frame`, `fringe=0`, stale `scale: 1.18` removed) from chained 2×2 green `#00FF00` Gemini Web sprite sheets (`sheetA`–`sheetC`) via `tools/build_move_clip.py --key green --no-fill-holes --match-idle-palette` (`medianRGB` dist `6.1` and `5.2`). Pack runtime size: 25.1 MB (22 clips).

## Rebuilding

The sheet-cutting and clip-building scripts are in the PokeBuddy workspace
(`dd-pipeline/scripts/make-gemini-pack.mjs` and friends): cut a new sheet the
same way, flip each frame to face right, and encode animated WebP losslessly
with per-frame durations. Then right-click the mate and choose
**Character > Reload characters**.

