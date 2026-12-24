# Snorlax (`snorlax`)

- **Source:** Google Drive `gen1/snorlax` (`1V5hVW9ItCPTzmyYKKztmYxQP3NG9DtBb`)
- **Manifest version:** `1.0-color-locked`
- **Dex ID:** `143`
- **QA baseline:** `all_passed=False, turnaround_chroma=0.0%`
- **Imported runtime assets:** Animated `.webp` clips + `character.json` only (27.5 MB, 19 clips; `strips/`, `mp4/`, and preview GIFs pruned).
- **Drag & fall states (12-frame upgrade):** Added dedicated 12-frame matte `drag.webp` (`80 ms/frame`, `fringe=0`) and `fall.webp` (`70 ms/frame`, `fringe=0`) loops from chained 2×2 green `#00FF00` Gemini Web sprite sheets (`sheetA`–`sheetC`) via `tools/build_move_clip.py --key green --no-fill-holes --match-idle-palette`.
- **Body Slam & Belly Drum (12-frame upgrade):** `action_body_slam.webp` and `dance_belly_drum.webp` were extended to **12 frames** by chaining a Gemini Web `sheetC` onto the existing matte `sheetA`/`sheetB` frames via `tools/build_move_clip.py --key green --no-fill-holes --match-idle-palette` (`action_body_slam` uses `--mode single --airborne-frames 2,3,4 --airborne-lift-px 42`, preserving `triggerFrame: 5` and `sound: "body_slam.wav"`, `fringe=0`).
- **Signature special moves (16-frame upgrade):** `dance_rollout.webp`, `dance_yawn_pop.webp`, `dance_rest_groove.webp`, `dance_giga_stomp.webp`, and `action_snack_feast.webp` were upgraded to **16 frames** from chained 2×2 chroma-green `#00FF00` sprite sheets (`sheetA`–`sheetD`) generated with Gemini Web locked to Snorlax's `idle.webp` style and converted to lossless 512×512 animated `.webp` clips via `tools/build_move_clip.py --key green --no-fill-holes --match-idle-palette` (`--despill-interior` on `dance_yawn_pop` and `dance_rest_groove`; `fringe=0` across all seven upgraded clips).
- **Animation review note:** All seven signature moves matched `idle.webp` matte teal/cream tones and dark outlines across all frames (`dance_rollout` shows teal back mid-roll, like `walk`/`dance_spin`). See `docs/CHARACTERS.md`.
- **QA note:** `qa_report.json` reports `all_passed: false` solely because `blink`, `yawn`, and `happy_bounce` had teal end-vs-start RGB deltas of `3.59–4.09`; residual chroma fringe is `0.0%` and `grounded_baseline_range_px` is `0` across every clip.

Rebuild with:

```bash
python3 tools/import_v2_pack.py snorlax --drive-id 1V5hVW9ItCPTzmyYKKztmYxQP3NG9DtBb
```

Note: `_source/` is excluded from desktop and Android builds by `packaging/DeploymentPack.targets`.
