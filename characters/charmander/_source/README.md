# Charmander (`charmander`)

- **Source:** Google Drive `gen1/charmander` (`1b5QlfFsiXdKo-gIxw0UIVARupYjY3uby`)
- **Manifest version:** `2.0-universal-color-locked`
- **Dex ID:** `4`
- **QA baseline:** `all_passed=True, turnaround_chroma=0.0%`
- **Imported runtime assets:** Animated `.webp` clips + `character.json` only (10.7 MB; `strips/`, `mp4/`, and preview GIFs pruned).

Rebuild with:

```bash
python3 tools/import_v2_pack.py charmander --drive-id 1b5QlfFsiXdKo-gIxw0UIVARupYjY3uby --facing left
```

Note: `_source/` is excluded from desktop and Android builds by `packaging/DeploymentPack.targets`.
