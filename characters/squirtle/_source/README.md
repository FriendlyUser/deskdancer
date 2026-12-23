# Squirtle (`squirtle`)

- **Source:** Google Drive `gen1/squirtle` (`1lCWsOZwJktVE_4N19_KDR6W-0kY8ynOY`)
- **Manifest version:** `2.0-universal-color-locked`
- **Dex ID:** `7`
- **QA baseline:** `all_passed=True, turnaround_chroma=0.0%`
- **Imported runtime assets:** Animated `.webp` clips + `character.json` only (15.3 MB, 17 clips; `strips/`, `mp4/`, and preview GIFs pruned).
- **Signature special moves:** `dance_water_gun.webp`, `dance_bubble_pop.webp`, `dance_rapid_spin.webp`, `dance_aqua_tail.webp`, `dance_hydro_pump.webp`, `action_shell_peek.webp`, and `action_sunglasses_strut.webp` were generated from 1024×1024 2×2 chroma-green `#00FF00` sprite sheets with an AI image generator (Nano Banana) using the matte reference-locked prompt locked to Squirtle's `idle.webp` style (facing left, opaque cartoon water/bubble VFX) and converted to lossless 512×512 animated `.webp` clips via `tools/build_move_clip.py --key green --no-fill-holes --match-idle-palette` (0–1 px fringe; `--max-scale 0.96` on `dance_rapid_spin` and `--max-scale 0.92` on `action_shell_peek` to match `idle` height). `dance_water_gun` carries the `water_splash.wav` sound cue and data-driven `force_clip` interaction (`triggerFrame: 2`, `maxRangeDip: 500`).
- **Animation review note:** All seven signature moves matched `idle.webp` matte sky-blue skin, brown shell, and crisp dark outlines on dark and light QA strips with zero edge clipping. Review transition smoothness alongside the other Pokémon packs (see `docs/CHARACTERS.md`).

Rebuild with:

```bash
python3 tools/import_v2_pack.py squirtle --drive-id 1lCWsOZwJktVE_4N19_KDR6W-0kY8ynOY --facing left
```

Note: `_source/` is excluded from desktop and Android builds by `packaging/DeploymentPack.targets`.
