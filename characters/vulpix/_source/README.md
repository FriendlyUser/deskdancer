# How Vulpix was made

Alolan Vulpix was rebuilt from scratch on 2026-12-13 from a set of
Gemini-generated sprite sheets drawn on a green screen, replacing the earlier
packs entirely. Each sheet is a grid of numbered poses of the same character;
the poses were cut out with a chroma-key flood (green-dominant pixels connected
to the cell borders are background), the largest connected piece kept, edges
eroded two pixels to take the green fringe off, and alpha feathered one pixel.
Near-duplicate consecutive poses were merged into longer holds. Frames are
normalized to a common scale on a 512x512 canvas with anchor [256, 505]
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
| trotting gait (34) | `walk` |
| sitting blink (48) | `sit` |
| curled asleep (50) | `sleep` |
| happy leaps (16) | `dance` (Happy Leaps, the generic dance) |
| play bow (20) | `dance_happy` |
| turnaround (20) | `dance_spin` |
| front star jump (24) | `dance_star_jump` (star subset), `action_pounce` (full sequence) |
| head shake (24) | `dance_snow_shake` |
| bounding trot (44) | `dance_zoomies` |
| happy bounds (20) | `dance_prance` |
| sit, nod off, sleep, wake (52) | `action_nod_off` |
| spin with ice sparkles (48) | `action_sig_ice_twirl` |
| mouse-hunt dive (68) | `action_mousing_dive` |
| grooming (48) | `action_groom_paw` |

One further standing sheet (16 poses, alert looking-around) was made as a
spare idle variant and is not used. There are no drag or fall sheets yet, so
being carried or dropped falls back to the idle picture with the app's swing
motion.

## Rebuilding

Cut a new sheet the same way (chroma-key flood from the cell borders, largest
piece, erode, feather), merge near-duplicate frames if you must, normalize to
the 512 canvas at native resolution with a per-clip `scale` in
`character.json` to match the idle clip's on-screen height, and encode
lossless animated WebP with per-frame durations. Height in
`character.json` is 150 pixels at 100% size, like the other packs here.
Then right-click the mate and choose **Character > Reload characters**.
