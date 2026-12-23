# Charmander (`charmander`)

- **Source:** Google Drive `gen1/charmander` (`1b5QlfFsiXdKo-gIxw0UIVARupYjY3uby`)
- **Manifest version:** `2.0-universal-color-locked`
- **Dex ID:** `4`
- **QA baseline:** `all_passed=True, turnaround_chroma=0.0%`
- **Imported runtime assets:** Animated `.webp` clips + `character.json` only (12.4 MB, 14 clips; `strips/`, `mp4/`, and preview GIFs pruned).
- **Signature special moves (4/7 committed):** `dance_flamethrower.webp`, `dance_flame_charge.webp`, `dance_tail_flare.webp`, and `dance_fire_spin.webp` were generated from 1024×1024 2×2 chroma-green `#00FF00` sprite sheets with an AI image generator (Nano Banana) using the matte reference-locked prompt locked to Charmander's `idle.webp` style (facing left, opaque cartoon flame VFX) and converted to lossless 512×512 animated `.webp` clips via `tools/build_move_clip.py --key green --no-fill-holes --match-idle-palette` (all 4 clips `fringe=0`, `medianRGB` dist 0.0–1.0). `dance_flamethrower` carries a data-driven `force_clip` interaction (`triggerFrame: 2`, `maxRangeDip: 500`). Remaining 3 moves (`dance_dragon_breath`, `action_smoke_cough`, `action_campfire_marshmallow`) will follow in the next update for Issue #84.
- **Animation review note:** All four committed signature moves matched `idle.webp` matte orange skin, cream belly, teal eyes, and crisp dark outlines on dark and light QA strips with zero edge clipping. Review transition smoothness alongside the other Pokémon packs (see `docs/CHARACTERS.md`).

Rebuild with:

```bash
python3 tools/import_v2_pack.py charmander --drive-id 1b5QlfFsiXdKo-gIxw0UIVARupYjY3uby --facing left
```

Note: `_source/` is excluded from desktop and Android builds by `packaging/DeploymentPack.targets`.
