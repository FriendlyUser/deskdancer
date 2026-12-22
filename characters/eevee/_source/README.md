# Eevee (`eevee`)

- **Source:** Google Drive `gen1/eevee` (`1rO9uDvMoCzF59RmV2_vZsResk-KDwmvC`)
- **Manifest version:** `2.0-universal-color-locked`
- **Dex ID:** `133`
- **QA baseline:** `all_passed=True, turnaround_chroma=0.0%`
- **Imported runtime assets:** Animated `.webp` clips + `character.json` only (11.0 MB; `strips/`, `mp4/`, and preview GIFs pruned).

Rebuild with:

```bash
python3 tools/import_v2_pack.py eevee --drive-id 1rO9uDvMoCzF59RmV2_vZsResk-KDwmvC
```

Note: `_source/` is excluded from desktop and Android builds by `packaging/DeploymentPack.targets`.
