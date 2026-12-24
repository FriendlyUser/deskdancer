# Charmander (`charmander`)

- **Source:** Google Drive `gen1/charmander` (`1b5QlfFsiXdKo-gIxw0UIVARupYjY3uby`)
- **Manifest version:** `2.0-universal-color-locked`
- **Dex ID:** `4`
- **QA baseline:** `all_passed=True, turnaround_chroma=0.0%`
- **Imported runtime assets:** Animated `.webp` clips + `character.json` only (13.6 MB, 17 clips; `strips/`, `mp4/`, and preview GIFs pruned).
- **Signature special moves:** `dance_flamethrower.webp`, `dance_flame_charge.webp`, `dance_tail_flare.webp`, `dance_fire_spin.webp`, `dance_dragon_breath.webp`, `action_smoke_cough.webp`, and `action_campfire_marshmallow.webp` were generated from 1024×1024 2×2 chroma-keyed sprite sheets with an AI image generator (Nano Banana) using the matte reference-locked prompt locked to Charmander's `idle.webp` style (facing left, opaque cartoon flame/smoke/sparkle VFX) and converted to lossless 512×512 animated `.webp` clips via `tools/build_move_clip.py --no-fill-holes --match-idle-palette` (chroma-green `#00FF00` key for six clips and chroma-magenta `#FF00FF` key for `dance_dragon_breath` to preserve mint-green/teal sparkles; all 7 clips `fringe=0`, `medianRGB` dist 0.0–2.4). `dance_flamethrower` carries a data-driven `force_clip` interaction (`triggerFrame: 2`, `maxRangeDip: 500`).
- **Animation review note:** All seven signature moves matched `idle.webp` matte orange skin, cream belly, teal eyes, and crisp dark outlines on dark and light QA strips with zero edge clipping. Review transition smoothness alongside the other Pokémon packs (see `docs/CHARACTERS.md`).

Rebuild with:

```bash
python3 tools/import_v2_pack.py charmander --drive-id 1b5QlfFsiXdKo-gIxw0UIVARupYjY3uby --facing left
```

Note: `_source/` is excluded from desktop and Android builds by `packaging/DeploymentPack.targets`.
