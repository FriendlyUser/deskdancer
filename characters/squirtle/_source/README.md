# Squirtle (`squirtle`)

- **Source:** Google Drive `gen1/squirtle` (`1lCWsOZwJktVE_4N19_KDR6W-0kY8ynOY`)
- **Manifest version:** `2.0-universal-color-locked`
- **Dex ID:** `7`
- **QA baseline:** `all_passed=True, turnaround_chroma=0.0%`
- **Imported runtime assets:** Animated `.webp` clips + `character.json` only (12.2 MB; `strips/`, `mp4/`, and preview GIFs pruned).

Rebuild with:

```bash
python3 tools/import_v2_pack.py squirtle --drive-id 1lCWsOZwJktVE_4N19_KDR6W-0kY8ynOY --facing left
```

Note: `_source/` is excluded from desktop and Android builds by `packaging/DeploymentPack.targets`.
