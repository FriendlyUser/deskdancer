# Pikachu (`pikachu`)

- **Source:** Google Drive `gen1/pikachu` (`1lwr748LoH-B7PU-R-_rHdG7F_8vUpRlx`)
- **Manifest version:** `2.0-universal-color-locked`
- **Dex ID:** `25`
- **QA baseline:** `all_passed=True, turnaround_chroma=0.0%`
- **Imported runtime assets:** Animated `.webp` clips + `character.json` only (12.0 MB, 18 clips; `strips/`, `mp4/`, and preview GIFs pruned).
- **Walk cycle rebuild:** `walk.webp` was rebuilt as a 6-frame right-facing lateral side-profile walk cycle matching Munchlax's orientation and `idle.webp`'s thin warm-brown linework and soft cel shading, downscaled (`k=0.9188`, zero upscaling) from two 1:1 `1024×1024` 2×2 AI-generated (Nano Banana) chroma-green `#00FF00` sprite sheets via `characters/pikachu/_source/build_walk.py` (outline-preserving soft alpha + nearest-interior decontamination; `ANMF=6`, `100 ms/frame`, `485 KB`, `green_fringe=0`, `magenta=0`, grounded anchor `[255.8, 470.0]`).
- **Signature special moves:** `dance_thunderbolt.webp`, `dance_quick_attack.webp`, `dance_tail_whip.webp`, `dance_electro_ball.webp`, `dance_volt_tackle.webp`, `action_thunderbolt.webp`, `action_static_sneeze.webp`, and `action_ketchup_bottle.webp` were generated from 1024×1024 2×2 chroma-green `#00FF00` sprite sheets with an AI image generator (Nano Banana) using the matte reference-locked prompt locked to Pikachu's `idle.webp` style and converted to lossless 512×512 animated `.webp` clips via `tools/build_move_clip.py --key green --no-fill-holes --match-idle-palette` (all 8 clips `fringe=0`; `--mode single` with airborne lift on `action_thunderbolt`). `action_thunderbolt` carries the `thunderbolt.wav` sound cue and data-driven `electric_shock` interaction (`triggerFrame: 2`, `maxRangeDip: 500`).
- **Animation review note:** All eight signature moves matched `idle.webp` matte yellow tones, cheek accents, and crisp dark outlines on dark and light QA strips (`medianRGB` dist 3.2–11.2). Review transition smoothness alongside the other Pokémon packs (see `docs/CHARACTERS.md`).

Rebuild with:

```bash
python3 tools/import_v2_pack.py pikachu --drive-id 1lwr748LoH-B7PU-R-_rHdG7F_8vUpRlx
```

Note: `_source/` is excluded from desktop and Android builds by `packaging/DeploymentPack.targets`.
