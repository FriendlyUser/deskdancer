# Snorlax (`snorlax`)

- **Source:** Google Drive `gen1/snorlax` (`1V5hVW9ItCPTzmyYKKztmYxQP3NG9DtBb`)
- **Manifest version:** `1.0-color-locked`
- **Dex ID:** `143`
- **QA baseline:** `all_passed=False, turnaround_chroma=0.0%`
- **Imported runtime assets:** Animated `.webp` clips + `character.json` only (12.5 MB; `strips/`, `mp4/`, and preview GIFs pruned).
- **Body Slam binding:** `action_body_slam` currently reuses `dance_star_jump.webp` (grounded at `[256.0, 476.0]`, `triggerFrame: 10`, `sound: "body_slam.wav"`) until a dedicated `body_slam.webp` clip is added to Drive.
- **QA note:** `qa_report.json` reports `all_passed: false` solely because `blink`, `yawn`, and `happy_bounce` had teal end-vs-start RGB deltas of `3.59–4.09`; residual chroma fringe is `0.0%` and `grounded_baseline_range_px` is `0` across every clip.

Rebuild with:

```bash
python3 tools/import_v2_pack.py snorlax --drive-id 1V5hVW9ItCPTzmyYKKztmYxQP3NG9DtBb
```

Note: `_source/` is excluded from desktop and Android builds by `packaging/DeploymentPack.targets`.
