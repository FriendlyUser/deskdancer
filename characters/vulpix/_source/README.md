# How Vulpix was made

Alolan Vulpix was rebuilt from scratch on 2026-12-13 from a set of
Gemini-generated sprite sheets drawn on a green screen, replacing the earlier
packs entirely. Each sheet is a grid of numbered poses of the same character;
the poses were cut out with a chroma-key flood (green-dominant pixels connected
to the cell borders are background), the largest connected piece kept, edges
eroded two pixels to take the green fringe off, and alpha feathered one pixel.
Near-duplicate consecutive poses were merged into longer holds. Frames are
normalized to a common scale on a 512x512 canvas with anchor [256, 495] (505 before 2026-12-13)
(bottom-aligned for grounded poses, centre-aligned for airborne ones), at
native resolution: sheets that draw the character small are not upscaled in
the file, and `character.json` carries a per-clip `scale` instead, so the
app's own downscaling does the final sizing and stays sharp. Encoded as
lossless animated WebP (Pillow), which preserves every frame duration exactly;
ffmpeg's and sharp's animated writers introduce disposal banding in
transparent areas and are not used. The app never reads this folder (its name
starts with `_`); it is here so where the animations came from is on record.
The sheets themselves are large and stay in the maintainer's workspace.

| Sheet (frames) | Clips |
| --- | --- |
| standing blink (48) | `idle` |
| trotting gait (34) - superseded 2026-12-13, see below | `walk` (old) |
| sitting blink (48) - superseded 2026-12-13, see below | `sit` (old) |
| curled asleep (50) - superseded 2026-12-13, see below | `sleep` (old) |
| happy leaps (16) | `dance` (Happy Leaps, the generic dance) |
| play bow (20) | `dance_happy` |
| turnaround (20) | `dance_spin` |
| front star jump (24) | `action_pounce` (old, superseded 2026-12-13 by the video pounce below); `dance_star_jump` superseded 2026-12-13, see below |
| head shake (24) | `dance_snow_shake` |
| bounding trot (44) | `dance_zoomies` |
| happy bounds (20) | `dance_prance` |
| sit, nod off, sleep, wake (52) | `action_nod_off` |
| spin with ice sparkles (48) - superseded 2026-12-13, see below | `action_sig_ice_twirl` (old) |
| mouse-hunt dive (68) - superseded 2026-12-13, see below | `action_mousing_dive` (old) |
| grooming (48) | `action_groom_paw` |

One further standing sheet (16 poses, alert looking-around) was made as a
spare idle variant and is not used. A dedicated `drag` clip (also used as the
fallback for `fall`) was added on 2026-12-15; see below.

## Rebuilding

Cut a new sheet the same way (chroma-key flood from the cell borders, largest
piece, erode, feather), merge near-duplicate frames if you must, normalize to
the 512 canvas at native resolution with a per-clip `scale` in
`character.json` to match the idle clip's on-screen height, and encode
lossless animated WebP with per-frame durations. Height in
`character.json` is 150 pixels at 100% size, like the other packs here.
Then right-click the mate and choose **Character > Reload characters**.

## 2026-12-13: four clips rebuilt from mottled-grey sheets

Four clips were rebuilt from a new set of 2000x2000 Gemini sheets on a
mottled grey-brown background (`Gemini_Generated_Image_y28lbky28lbky28l`):

| Sheet (frames) | Clip | Notes |
| --- | --- | --- |
| sitting (2x2, 4) | `sit` | side-profile sit, blink frame held 300ms, others 650ms |
| asleep (2x2, 4) | `sleep` | breathing loop, 1000ms/frame; replaces the tiny 140px-tall frames that needed scale 1.883 (superseded later 2026-12-13 by the 27-frame cycle below) |
| fall-asleep + asleep + wake (3x3 x3, 27) | `sleep` | white-background sheets (`Gemini_Generated_Image_yazvtryazvtryazv`): standing sleepy, yawn, lie down, asleep breathing, stir, sit/stretch, stand - one ~23s loop. Script: `build_sleep2.py` |
| happy leaps / star jump (3x3, 9) | `dance_star_jump` (old) | sparkles kept as garnish; replaces the clip whose last frame was a corrupted dissolve (superseded 2026-12-13 by the video below) |
| star dance video (24fps, frames 120-168) | `dance_star_jump` | green-screen Gemini video (`gemini_generated_video_1a1365cd.mp4`): two side-view sparkly prance-leap cycles, every 2nd frame at 83ms, standing-normalised single transform. Script: `build_starvideo.py` |
| pounce dive (3x3, 9) | `action_mousing_dive` | stand, crouch, spring, head-down dive, snow landing, recover; replaces the tiny frames (scale 1.472) that buried into a snow pile |
| trotting gait (3x3, 9) | `run` | plays as `walk` (the loader aliases run -> walk); one transform for all frames so the gait bob/airborne frames keep their height, 120ms/frame; replaces the old walk gait (scale 0.816). Script: `build_run.py` |
| ice twirl video (24fps, frames 1-55) | `action_sig_ice_twirl` | green-screen Gemini video (`gemini_generated_video_6ea8656d.mp4`, 1280x720): first twirl burst only (the video repeats it after long idle), every 2nd frame at 83ms, chroma flood with strong-green pockets between ring and body removed; one transform preserving the rear-up lift. Script: `build_icetwirl.py` |
| renormalisation (2026-12-13) | `action_mousing_dive`, `dance_star_jump`, `run` | standing/contact-frame normalised (median standing height = 270px in canvas) instead of tallest-frame normalised, which left standing frames ~8% small vs `idle`. Sit and sleep audited: already correct. Script: `build_renorm.py` |
| pounce video (24fps, frames 37-127) | `action_pounce` | green-screen Gemini video (`gemini_generated_video_8ceab834.mp4`): crouch, leap, airborne reach, snowy landing, settle; every 2nd frame at 67ms (~3s), one transform preserving the leap arc. Script: `build_pounce.py` |

Cutout: gradient-barrier flood from the cell borders (barrier = strong
colour gradient or dark outline, dilated 3px), largest piece plus nearby
pale pieces (snow, sparkles), holes filled, eroded 2px, alpha feathered -
the mottled background defeats a colour key. Each clip uses one scale
factor for all its frames (largest frame's height normalised to 270px
in the 512 canvas, matching `idle`), grounded clips bottom-aligned on the
common floor line, the star jump centre-aligned. All four now carry
scale 1.0 in `character.json`. Encoded lossless animated WebP (Pillow),
durations in the ANMF headers. The rebuild script is `build_newsheets.py`
in this folder; the sheets stay in the maintainer's personal workspace
(files/docs/deskdancer-vulpix-newsheets-20261213/). The other
twelve clips are unchanged from the green-screen sheets above.

## 2026-12-14: full-pack quality refinement

All 16 clips were audited frame by frame and refined with `build_refine.py`:

- **Edge cleanup**: stripped the exterior white and mottled-grey cutout halos
  (plus stray warm-tan backdrop specks) from `walk` (formerly `run.webp`),
  `sit`, `sleep` and `action_mousing_dive`, exposing crisp dark outlines on
  both dark and light desktops. Applied hue-safe green chroma despill and
  outer-edge decontamination across all 16 clips (preserving icy cyan paws,
  ice ribbons and golden sparkles).
- **Loop seams & ghost frames**: dropped the double-exposed cross-dissolve
  midpoint frames at the end of `dance`, `dance_happy`, `dance_spin`,
  `dance_snow_shake`, `dance_zoomies` and `dance_prance`.
- **Floor anchoring & proportions**: fixed `dance_zoomies` levitating ~183px
  above the floor anchor, `dance` floating ~33px high, `dance_prance` floating
  ~16px high, and `action_nod_off` slightly floating; restored the parabolic
  airborne leap arc on `action_mousing_dive` (previously bottom-pinned);
  renormalised `dance`, `dance_happy`, `dance_spin`, `dance_snow_shake`,
  `dance_prance` and `walk` onto `scale: 1.0` matching `idle` proportions
  (grounded paws at `y=490`, centred on `x=256`, anchor `[256, 495]`), while
  keeping native-small `dance_zoomies` and `action_nod_off` un-upscaled with
  exact integer shifts.
- **Sleep, walk & timings**: narrowed `sleep.webp` to the 9-frame curled-asleep
  breathing sheet (`f9..f17`) so Vulpix stays asleep throughout `MateState.Sleep`;
  replaced the orphaned old `walk.webp` and `run.webp` alias with a single
  canonical `walk.webp`; gave `sit` a smooth 5-frame head-tilt and 180ms blink
  cycle; fixed WebP one-shot `loop=1` headers on `action_nod_off` and
  `action_groom_paw`; and smoothed erratic per-frame micro-stutters.

## 2026-12-15: drag animation

Added a dedicated `drag.webp` clip (which also covers `fall` via DeskDancer's
fallback) from an AI-generated (Gemini) 4x2 chroma-green sprite sheet
referenced from Vulpix's canonical standing frame: scruff-dangling mid-air loop
with kicking cyan paws, swaying tail, wide surprised eyes and flattened-ear kick
peak (8 frames, 725ms total, native 1:1 resolution on the 512x512 canvas with
anchor `[256, 495]`, hue-safe green despill and outer-edge decontamination,
lossless animated WebP). Script: `build_drag.py` in this folder.


## 2026-12-16: icy breeze action

Added `action_icy_breeze.webp` from an AI-generated (Gemini) 4x2 chroma-green
sprite sheet referenced from Vulpix's canonical standing frame: inhale, brace,
sustained icy-cyan frost gust blast, and settle back to standing (10 frames
with sustained blast flutter, 1420ms total, one-shot `loop=1`, lossless WebP
on the 512x512 canvas with anchor `[256, 495]` and `scale: 1.056`, hue-safe
green despill on the body plus green-screen colour unmixing and soft right-edge
feathering on the translucent frost wisps; script `build_icy_breeze.py`).

## 2026-12-23: 12-frame Icy Breeze & Mousing Dive polish

Upgraded `action_icy_breeze.webp` (`10f → 12f`, `115 ms/frame`, `fringe=0`,
`triggerFrame: 5` preserved, old `scale: 1.056` removed) and
`action_mousing_dive.webp` (`9f → 12f`, `120 ms/frame`, `fringe=4`) from chained
2×2 magenta `#FF00FF` sprite sheets (`sheetA`–`sheetC`) generated with Gemini
Web and converted via `tools/build_move_clip.py --key magenta --no-fill-holes
--match-idle-palette` (`medianRGB` dist `3.0` and `7.5`).

## 2026-12-24: 12-frame drag, fall, walk & sleep polish

Added dedicated 12-frame `fall.webp` (`70 ms/frame`, `fringe=0`) and upgraded
`drag.webp` (`8f → 12f`, `80 ms/frame`, `fringe=0`), `walk.webp` (`9f → 12f`,
`80 ms/frame`, `fringe=0`), and `sleep.webp` (`9f → 12f`, `120 ms/frame`,
`--max-scale 0.732`, `fringe=0`) from chained 2×2 magenta `#FF00FF` Gemini Web
sprite sheets (`sheetA`–`sheetC`) via `tools/build_move_clip.py --key magenta
--no-fill-holes --match-idle-palette` (`medianRGB` dist `3.2–8.6`). Pack runtime
size: 21.3 MB (19 clips).
