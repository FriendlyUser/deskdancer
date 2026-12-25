# Eevee (`eevee`)

- **Source:** Google Drive `gen1/eevee` (`1rO9uDvMoCzF59RmV2_vZsResk-KDwmvC`)
- **Manifest version:** `2.0-universal-color-locked`
- **Dex ID:** `133`
- **QA baseline:** `all_passed=True, turnaround_chroma=0.0%`
- **Imported runtime assets:** Animated `.webp` clips + `character.json` only (25.9 MB, 19 clips; `strips/`, `mp4/`, and preview GIFs pruned).
- **Drag & fall states (12-frame upgrade):** Added dedicated 12-frame matte `drag.webp` (`80 ms/frame`, `fringe=0`) and `fall.webp` (`70 ms/frame`, `fringe=0`) loops from chained 2×2 green `#00FF00` Gemini Web sprite sheets (`sheetA`–`sheetC`) via `tools/build_move_clip.py --key green --no-fill-holes --match-idle-palette` (`medianRGB` dist `3.7` and `3.0`).
- **Signature special moves (16-frame upgrade):** `dance_swift.webp`, `dance_quick_attack.webp`, `dance_tail_whip.webp`, `dance_helping_hand.webp`, `dance_sand_attack.webp`, `action_fluff_shake.webp`, and `action_ribbon_chase.webp` were upgraded to **16 frames** from chained 2×2 chroma-green `#00FF00` sprite sheets (`sheetA`–`sheetD`) generated with Gemini Web using the matte reference-locked prompt locked to Eevee's `idle.webp` style and converted to lossless 512×512 animated `.webp` clips via `tools/build_move_clip.py --key green --no-fill-holes --match-idle-palette` (`medianRGB` dist 1.7–4.1). `dance_swift` carries a data-driven `force_clip` interaction (`triggerFrame: 8`, aligned to golden star-burst peak, `maxRangeDip: 520`).
- **Animation review note:** All seven 16-frame signature moves matched `idle.webp` matte fur/ruff tones and dark outlines with smooth continuity across all four sheets. See `docs/CHARACTERS.md`.
- **Fall polish:** Pruned 2 off-model bipedal frames (`F8`/`F10`) from `fall.webp` (`10f`, `85 ms/frame` = `0.85s`) so Eevee stays in a consistent four-legged airborne tumble throughout `MateState.Fall`.

Rebuild with:

```bash
python3 tools/import_v2_pack.py eevee --drive-id 1rO9uDvMoCzF59RmV2_vZsResk-KDwmvC
```

Note: `_source/` is excluded from desktop and Android builds by `packaging/DeploymentPack.targets`.
