# Squirtle (`squirtle`)

- **Source:** Google Drive `gen1/squirtle` (`1lCWsOZwJktVE_4N19_KDR6W-0kY8ynOY`)
- **Manifest version:** `2.0-universal-color-locked`
- **Dex ID:** `7`
- **QA baseline:** `all_passed=True, turnaround_chroma=0.0%`
- **Imported runtime assets:** Animated `.webp` clips + `character.json` only (28.0 MB, 19 clips; `strips/`, `mp4/`, and preview GIFs pruned).
- **Drag & fall states (12-frame upgrade):** Added dedicated 12-frame matte `drag.webp` (`80 ms/frame`, `fringe=0`) and `fall.webp` (`70 ms/frame`, `fringe=1`) loops from chained 2×2 green `#00FF00` Gemini Web sprite sheets (`sheetA`–`sheetC`) via `tools/build_move_clip.py --key green --no-fill-holes --match-idle-palette` (`medianRGB` dist `1.4` and `0.0`).
- **Signature special moves (16-frame upgrade):** `dance_water_gun.webp`, `dance_bubble_pop.webp`, `dance_rapid_spin.webp`, `dance_aqua_tail.webp`, `dance_hydro_pump.webp`, `action_shell_peek.webp`, and `action_sunglasses_strut.webp` were upgraded to **16 frames** from chained 2×2 chroma-green sprite sheets (`sheetA`–`sheetD`) generated with Gemini Web using the matte reference-locked prompt locked to Squirtle's `idle.webp` style (facing left, opaque cartoon water/bubble VFX) and converted to lossless 512×512 animated `.webp` clips via `tools/build_move_clip.py --key green --no-fill-holes --match-idle-palette` (`medianRGB` dist 1.0–11.3). `dance_water_gun` carries the `water_splash.wav` sound cue and data-driven `force_clip` interaction (`triggerFrame: 4`, aligned to peak spray, `maxRangeDip: 500`).
- **Animation review note:** All seven 16-frame signature moves matched `idle.webp` matte sky-blue skin, brown shell, and crisp dark outlines with zero edge clipping. See `docs/CHARACTERS.md`.
- **Resting-loop polish:** Narrowed `sit.webp` (`6f`, `3.72s`, `anchor=[264.0, 471.0]`) and `sleep.webp` (`6f`, `3.82s`, `anchor=[267.0, 471.0]`) to continuous seated and sleeping loops (removing standing-up/waking-up frames, cutting `sit` height jitter `16.6% → 3.1%` and `sleep` `mean_step` `13.1 → 3.1`).

Rebuild with:

```bash
python3 tools/import_v2_pack.py squirtle --drive-id 1lCWsOZwJktVE_4N19_KDR6W-0kY8ynOY --facing left
```

Note: `_source/` is excluded from desktop and Android builds by `packaging/DeploymentPack.targets`.
