# Eevee (`eevee`)

- **Source:** Google Drive `gen1/eevee` (`1rO9uDvMoCzF59RmV2_vZsResk-KDwmvC`)
- **Manifest version:** `2.0-universal-color-locked`
- **Dex ID:** `133`
- **QA baseline:** `all_passed=True, turnaround_chroma=0.0%`
- **Imported runtime assets:** Animated `.webp` clips + `character.json` only (14.2 MB; `strips/`, `mp4/`, and preview GIFs pruned).
- **Signature special moves:** `dance_swift.webp`, `dance_quick_attack.webp`, `dance_tail_whip.webp`, `dance_helping_hand.webp`, `dance_sand_attack.webp`, `action_fluff_shake.webp`, and `action_ribbon_chase.webp` were generated from 1024×1024 2×2 chroma-keyed sprite sheets with an AI image generator (Nano Banana) using the matte reference-locked prompt locked to Eevee's `idle.webp` style and converted to lossless 512×512 animated `.webp` clips via `tools/build_move_clip.py --match-idle-palette` (green key; `--despill-interior` on `dance_sand_attack.webp`; `0` chroma fringe across all seven clips). `dance_swift` carries a data-driven `force_clip` interaction (`triggerFrame: 2`, `maxRangeDip: 520`).
- **Animation review note:** All seven signature moves matched `idle.webp` matte fur/ruff tones and dark outlines on dark and light QA strips. Review transition smoothness alongside the other Pokémon packs (see `docs/CHARACTERS.md`).

Rebuild with:

```bash
python3 tools/import_v2_pack.py eevee --drive-id 1rO9uDvMoCzF59RmV2_vZsResk-KDwmvC
```

Note: `_source/` is excluded from desktop and Android builds by `packaging/DeploymentPack.targets`.
