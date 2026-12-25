# Charmander (`charmander`)

- **Source:** Google Drive `gen1/charmander` (`1b5QlfFsiXdKo-gIxw0UIVARupYjY3uby`)
- **Manifest version:** `2.0-universal-color-locked`
- **Dex ID:** `4`
- **QA baseline:** `all_passed=True, turnaround_chroma=0.0%`
- **Imported runtime assets:** Animated `.webp` clips + `character.json` only (24.7 MB, 19 clips; `strips/`, `mp4/`, and preview GIFs pruned).
- **Drag & fall states (12-frame upgrade):** Added dedicated 12-frame matte `drag.webp` (`80 ms/frame`, `fringe=0`) and `fall.webp` (`70 ms/frame`, `fringe=0`) loops from chained 2×2 green `#00FF00` Gemini Web sprite sheets (`sheetA`–`sheetC`) via `tools/build_move_clip.py --key green --no-fill-holes --match-idle-palette` (`medianRGB` dist `1.4` and `1.0`).
- **Signature special moves (16-frame upgrade):** `dance_flamethrower.webp`, `dance_flame_charge.webp`, `dance_tail_flare.webp`, `dance_fire_spin.webp`, `dance_dragon_breath.webp`, `action_smoke_cough.webp`, and `action_campfire_marshmallow.webp` were upgraded to **16 frames** from chained 2×2 chroma-keyed sprite sheets (`sheetA`–`sheetD`) generated with Gemini Web using the matte reference-locked prompt locked to Charmander's `idle.webp` style (facing left, opaque cartoon flame/smoke/sparkle VFX) and converted to lossless 512×512 animated `.webp` clips via `tools/build_move_clip.py --no-fill-holes --match-idle-palette` (chroma-green `#00FF00` key for six clips and chroma-magenta `#FF00FF` key for `dance_dragon_breath`; `medianRGB` dist 0.0–2.2). `dance_flamethrower` carries a data-driven `force_clip` interaction (`triggerFrame: 4`, aligned to peak flame jet, `maxRangeDip: 500`).
- **Animation review note:** All seven 16-frame signature moves matched `idle.webp` matte orange skin, cream belly, teal eyes, and crisp dark outlines with zero edge clipping. See `docs/CHARACTERS.md`.
- **Resting-loop polish:** Narrowed `sit.webp` (`7f`, `4.00s`, `anchor=[263.5, 471.0]`) to stay continuously seated throughout `MateState.Sit` (removing standing transition frames, reducing height jitter from `18.8%` to `2.9%` and `mean_step` from `13.3` to `7.3`).

Rebuild with:

```bash
python3 tools/import_v2_pack.py charmander --drive-id 1b5QlfFsiXdKo-gIxw0UIVARupYjY3uby --facing left
```

Note: `_source/` is excluded from desktop and Android builds by `packaging/DeploymentPack.targets`.
