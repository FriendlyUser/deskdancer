# Pikachu (`pikachu`)

- **Source:** Google Drive `gen1/pikachu` (`1lwr748LoH-B7PU-R-_rHdG7F_8vUpRlx`)
- **Manifest version:** `2.0-universal-color-locked`
- **Dex ID:** `25`
- **QA baseline:** `all_passed=True, turnaround_chroma=0.0%`
- **Imported runtime assets:** Animated `.webp` clips + `character.json` only (22.9 MB, 20 clips; `strips/`, `mp4/`, and preview GIFs pruned).
- **Drag & fall states (12-frame upgrade):** Added dedicated 12-frame matte `drag.webp` (`80 ms/frame`, `fringe=0`) and `fall.webp` (`70 ms/frame`, `fringe=0`) loops from chained 2×2 green `#00FF00` Gemini Web sprite sheets (`sheetA`–`sheetC`) via `tools/build_move_clip.py --key green --no-fill-holes --match-idle-palette` (`medianRGB` dist `1.4` and `1.0`).
- **Walk cycle rebuild (8f side-profile consistency polish):** Rebuilt `walk.webp` into a clean, reference-chained **8-frame** upright bipedal lateral side-profile loop (`170 ms/frame` = `1.36s`, `fringe=0`, `anchor=[255.2, 471.0]`) from sequentially chained 2×2 chroma-green `#00FF00` Gemini Web sprite sheets locked to `idle.webp` (`Sheet A`–`Sheet C` choreographed into a symmetric 4+4 `Contact → Down → Passing → Reach` stride cycle via `tools/build_move_clip.py --key green --mode grounded --no-fill-holes --match-idle-palette`). Reduced height jitter from `73 px (19.5%)` to `12 px (3.2%)`, width jitter from `34 px` to `3 px`, `mean_step` from `17.02` to `13.44`, and `loop_seam` from `14.76` to `8.01`.
- **Signature special moves (16f upgrade):** All eight signature moves (`dance_thunderbolt.webp`, `dance_quick_attack.webp`, `dance_tail_whip.webp`, `dance_electro_ball.webp`, `dance_volt_tackle.webp`, `action_thunderbolt.webp`, `action_static_sneeze.webp`, and `action_ketchup_bottle.webp`) were upgraded to **16 frames** (`sheetA`–`sheetD`) from chained 2×2 chroma-green `#00FF00` sprite sheets generated with Gemini Web using the matte reference-locked prompt locked to Pikachu's `idle.webp` style and converted to lossless 512×512 animated `.webp` clips via `tools/build_move_clip.py --key green --no-fill-holes --match-idle-palette` (`--mode single --airborne-frames 4,5,6,7,8,9 --airborne-lift-px 30` on `action_thunderbolt`). `action_thunderbolt` carries the `thunderbolt.wav` sound cue and data-driven `electric_shock` interaction (`triggerFrame: 5`, aligned to outward lightning discharge peak, `maxRangeDip: 500`).
- **Animation review note:** All upgraded clips matched `idle.webp` matte yellow tones, cheek accents, and crisp dark outlines (`medianRGB` dist 1.0–10.3). See `docs/CHARACTERS.md`.
- **Frame consistency & resting-loop polish:** Narrowed `sit.webp` (`6f`, `3.80s`) and `sleep.webp` (`6f`, `3.68s`) to continuous seated/curled-asleep loops (removing standing-up frames and the left-tail glitch on old `sit` F7); pruned 3 glitch frames (`F3`/`F4`/`F6`) from `fall.webp` (`9f`, `0.81s`); replaced the flipped-tail `F8–F15` halves of `dance_tail_whip.webp` (`12f`, `1.80s`, `fringe=0`) and `dance_electro_ball.webp` (`12f`, `1.80s`, `fringe=0`) with reference-locked right-tailed Gemini Web `F8–F11` settle sheets; and applied pixel-identical storytelling beat holds to `action_static_sneeze.webp` (`4.66s`) and `action_ketchup_bottle.webp` (`5.08s`) via `tools/retime_webp.py`.

Rebuild with:

```bash
python3 tools/import_v2_pack.py pikachu --drive-id 1lwr748LoH-B7PU-R-_rHdG7F_8vUpRlx
```

Note: `_source/` is excluded from desktop and Android builds by `packaging/DeploymentPack.targets`.
