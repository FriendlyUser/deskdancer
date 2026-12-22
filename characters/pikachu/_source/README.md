# Pikachu (`pikachu`)

- **Source:** Google Drive `gen1/pikachu` (`1lwr748LoH-B7PU-R-_rHdG7F_8vUpRlx`)
- **Manifest version:** `2.0-universal-color-locked`
- **Dex ID:** `25`
- **QA baseline:** `all_passed=True, turnaround_chroma=0.0%`
- **Imported runtime assets:** Animated `.webp` clips + `character.json` only (9.6 MB; `strips/`, `mp4/`, and preview GIFs pruned).
- **Walk cycle rebuild:** `walk.webp` was rebuilt as a 6-frame right-facing lateral side-profile walk cycle matching Munchlax's orientation and `idle.webp`'s thin warm-brown linework and soft cel shading, downscaled (`k=0.9188`, zero upscaling) from two 1:1 `1024×1024` 2×2 AI-generated (Nano Banana) chroma-green `#00FF00` sprite sheets via `characters/pikachu/_source/build_walk.py` (outline-preserving soft alpha + nearest-interior decontamination; `ANMF=6`, `100 ms/frame`, `485 KB`, `green_fringe=0`, `magenta=0`, grounded anchor `[255.8, 470.0]`).

Rebuild with:

```bash
python3 tools/import_v2_pack.py pikachu --drive-id 1lwr748LoH-B7PU-R-_rHdG7F_8vUpRlx
```

Note: `_source/` is excluded from desktop and Android builds by `packaging/DeploymentPack.targets`.
