# Bulbasaur (`bulbasaur`)

- **Source:** Google Drive `gen1/bulbasaur` (`1FVQb8jqrs4C1VDIf_qXVPJvuw0VGO_HA`)
- **Manifest version:** `2.0-universal-color-locked`
- **Dex ID:** `1`
- **QA baseline:** `all_passed=True, turnaround_chroma=0.0%`
- **Imported runtime assets:** Animated `.webp` clips + `character.json` only (17.9 MB; `strips/`, `mp4/`, and preview GIFs pruned).
- **Signature special moves:** `dance_vine_whip.webp`, `dance_razor_leaf.webp`, `dance_solar_beam.webp`, `dance_seed_bomb.webp`, `dance_petal_breeze.webp`, `action_sunbeam_bask.webp`, and `action_berry_vine.webp` were generated from 1024×1024 2×2 chroma-keyed sprite sheets with an AI image generator (Nano Banana) using the matte reference-locked prompt locked to Bulbasaur's `idle.webp` style and converted to lossless 512×512 animated `.webp` clips via `tools/build_move_clip.py --match-idle-palette` (crimson-eye-safe magenta key for six clips, `--no-fill-holes` on `dance_vine_whip` and `action_berry_vine` to clear closed vine-loop pockets, and royal blue key for `dance_petal_breeze` to preserve both the green bulb and pastel pink petals). `dance_vine_whip` carries a data-driven `force_clip` interaction (`triggerFrame: 2`, `maxRangeDip: 480`).
- **Animation review note:** All seven signature moves matched `idle.webp` matte body/bulb tones, vivid crimson eyes, and crisp dark outlines on dark and light QA strips. Review transition smoothness alongside the other Pokémon packs (see `docs/CHARACTERS.md`).

Rebuild with:

```bash
python3 tools/import_v2_pack.py bulbasaur --drive-id 1FVQb8jqrs4C1VDIf_qXVPJvuw0VGO_HA --facing left
```

Note: `_source/` is excluded from desktop and Android builds by `packaging/DeploymentPack.targets`.
