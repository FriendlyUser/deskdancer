# Bulbasaur (`bulbasaur`)

- **Source:** Google Drive `gen1/bulbasaur` (`1FVQb8jqrs4C1VDIf_qXVPJvuw0VGO_HA`)
- **Manifest version:** `2.0-universal-color-locked`
- **Dex ID:** `1`
- **QA baseline:** `all_passed=True, turnaround_chroma=0.0%`
- **Imported runtime assets:** Animated `.webp` clips + `character.json` only (14.3 MB; `strips/`, `mp4/`, and preview GIFs pruned).

Rebuild with:

```bash
python3 tools/import_v2_pack.py bulbasaur --drive-id 1FVQb8jqrs4C1VDIf_qXVPJvuw0VGO_HA --facing left
```

Note: `_source/` is excluded from desktop and Android builds by `packaging/DeploymentPack.targets`.
