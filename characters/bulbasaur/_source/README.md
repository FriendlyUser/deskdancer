# Bulbasaur (`bulbasaur`)

- **Source:** Google Drive `gen1/bulbasaur` (`1FVQb8jqrs4C1VDIf_qXVPJvuw0VGO_HA`)
- **Manifest version:** `2.0-universal-color-locked`
- **Dex ID:** `1`
- **QA baseline:** `all_passed=True, turnaround_chroma=0.0%`
- **Imported runtime assets:** Animated `.webp` clips + `character.json` only (31.7 MB, 19 clips; `strips/`, `mp4/`, and preview GIFs pruned).
- **Drag & fall states (12-frame upgrade):** Added dedicated 12-frame matte `drag.webp` (`80 ms/frame`, `fringe=1`) and `fall.webp` (`70 ms/frame`, `fringe=0`) loops from chained 2×2 magenta `#FF00FF` Gemini Web sprite sheets (`sheetA`–`sheetC`) via `tools/build_move_clip.py --key magenta --no-fill-holes --match-idle-palette` (`medianRGB` dist `3.7` and `3.0`).
- **Signature special moves (16-frame upgrade):** `dance_vine_whip.webp`, `dance_razor_leaf.webp`, `dance_solar_beam.webp`, `dance_seed_bomb.webp`, `dance_petal_breeze.webp`, `action_sunbeam_bask.webp`, and `action_berry_vine.webp` were upgraded to **16 frames** from chained 2×2 chroma-keyed sprite sheets (`sheetA`–`sheetD`) generated with Gemini Web using the matte reference-locked prompt locked to Bulbasaur's `idle.webp` style and converted to lossless 512×512 animated `.webp` clips via `tools/build_move_clip.py --no-fill-holes --match-idle-palette` (crimson-eye-safe magenta key for six clips; royal blue key for `dance_petal_breeze`). `dance_vine_whip` carries a data-driven `force_clip` interaction (`triggerFrame: 4`, aligned to the visual whip starburst peak, `maxRangeDip: 480`).
- **Animation review note:** All seven 16-frame signature moves matched `idle.webp` matte body/bulb tones, vivid crimson eyes, and crisp dark outlines (`medianRGB` dist 2.0–8.8; `dance_petal_breeze` 21.3 from pastel pink petals). See `docs/CHARACTERS.md`.

Rebuild with:

```bash
python3 tools/import_v2_pack.py bulbasaur --drive-id 1FVQb8jqrs4C1VDIf_qXVPJvuw0VGO_HA --facing left
```

Note: `_source/` is excluded from desktop and Android builds by `packaging/DeploymentPack.targets`.
