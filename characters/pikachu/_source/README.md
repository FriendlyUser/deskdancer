# Pikachu (`pikachu`)

- **Source:** Google Drive `gen1/pikachu` (`1lwr748LoH-B7PU-R-_rHdG7F_8vUpRlx`)
- **Manifest version:** `2.0-universal-color-locked`
- **Dex ID:** `25`
- **QA baseline:** `all_passed=True, turnaround_chroma=0.0%`
- **Imported runtime assets:** Animated `.webp` clips + `character.json` only (22.9 MB, 20 clips; `strips/`, `mp4/`, and preview GIFs pruned).
- **Drag & fall states (12-frame upgrade):** Added dedicated 12-frame matte `drag.webp` (`80 ms/frame`, `fringe=0`) and `fall.webp` (`70 ms/frame`, `fringe=0`) loops from chained 2×2 green `#00FF00` Gemini Web sprite sheets (`sheetA`–`sheetC`) via `tools/build_move_clip.py --key green --no-fill-holes --match-idle-palette` (`medianRGB` dist `1.4` and `1.0`).
- **Walk cycle & signature special moves (12f / 16f upgrade):** `walk.webp` was upgraded to **12 frames** (`sheetA`–`sheetC`, `80 ms/frame`) and all eight signature moves (`dance_thunderbolt.webp`, `dance_quick_attack.webp`, `dance_tail_whip.webp`, `dance_electro_ball.webp`, `dance_volt_tackle.webp`, `action_thunderbolt.webp`, `action_static_sneeze.webp`, and `action_ketchup_bottle.webp`) were upgraded to **16 frames** (`sheetA`–`sheetD`) from chained 2×2 chroma-green `#00FF00` sprite sheets generated with Gemini Web using the matte reference-locked prompt locked to Pikachu's `idle.webp` style and converted to lossless 512×512 animated `.webp` clips via `tools/build_move_clip.py --key green --no-fill-holes --match-idle-palette` (`--mode single --airborne-frames 4,5,6,7,8,9 --airborne-lift-px 30` on `action_thunderbolt`). `action_thunderbolt` carries the `thunderbolt.wav` sound cue and data-driven `electric_shock` interaction (`triggerFrame: 5`, aligned to outward lightning discharge peak, `maxRangeDip: 500`).
- **Animation review note:** All upgraded clips matched `idle.webp` matte yellow tones, cheek accents, and crisp dark outlines (`medianRGB` dist 1.4–7.1). See `docs/CHARACTERS.md`.

Rebuild with:

```bash
python3 tools/import_v2_pack.py pikachu --drive-id 1lwr748LoH-B7PU-R-_rHdG7F_8vUpRlx
```

Note: `_source/` is excluded from desktop and Android builds by `packaging/DeploymentPack.targets`.
