# Snorlax (`snorlax`)

- **Source:** Google Drive `gen1/snorlax` (`1V5hVW9ItCPTzmyYKKztmYxQP3NG9DtBb`)
- **Manifest version:** `1.0-color-locked`
- **Dex ID:** `143`
- **QA baseline:** `all_passed=False, turnaround_chroma=0.0%`
- **Imported runtime assets:** Animated `.webp` clips + `character.json` only (17.1 MB; `strips/`, `mp4/`, and preview GIFs pruned).
- **Body Slam binding:** `action_body_slam` now uses a dedicated 8-frame matte `action_body_slam.webp` clip (two 2×2 sheets: standing, deep crouch, takeoff, apex leap, drop, grounded slam squash with opaque cream dust puffs, rebound, recovery; `triggerFrame: 5`, `sound: "body_slam.wav"`).
- **Signature special moves:** `action_body_slam.webp`, `dance_belly_drum.webp`, `dance_rollout.webp`, `dance_yawn_pop.webp`, `dance_rest_groove.webp`, `dance_giga_stomp.webp`, and `action_snack_feast.webp` were generated from 1024×1024 2×2 chroma-keyed sprite sheets with an AI image generator (Nano Banana) locked to Snorlax's `idle.webp` style and converted to lossless 512×512 animated `.webp` clips using `tools/build_move_clip.py --match-idle-palette` (outline-preserving soft key-excess alpha keying, nearest-interior decontamination, and k-means tonal quantile transfer from `idle.webp`; green key for six clips, `--despill-interior` on `dance_yawn_pop.webp`, and magenta key for `dance_rest_groove` to preserve mint-green recovery sparkles; `0` chroma fringe across all seven clips).
- **Animation review note:** Palette matching aligned teal body tones (`[67–70, 136–140, 160–163]` vs `idle` `[69, 139, 162]`), darkened outlines (`[27–29, 32–38, 38–47]` vs `idle` `[26, 33, 39]`), cooled cream bellies (`[233–235, 226–230, 217–220]` vs `idle` `[225, 219, 209]`), and grounded `action_body_slam` (`anchor: [255.2, 475.0]`). Upgraded `action_body_slam` (8 frames, `triggerFrame: 5`), `dance_belly_drum` (8 frames), and `dance_yawn_pop` (opaque pastel sky-blue/white cartoon bubble) with the matte reference-locked style lock. Optional follow-up: upgrade `action_snack_feast` with 8 frames and a `travel` curve. All Pokémon packs should be reviewed for transition consistency; see `docs/CHARACTERS.md`.
- **QA note:** `qa_report.json` reports `all_passed: false` solely because `blink`, `yawn`, and `happy_bounce` had teal end-vs-start RGB deltas of `3.59–4.09`; residual chroma fringe is `0.0%` and `grounded_baseline_range_px` is `0` across every clip.

Rebuild with:

```bash
python3 tools/import_v2_pack.py snorlax --drive-id 1V5hVW9ItCPTzmyYKKztmYxQP3NG9DtBb
```

Note: `_source/` is excluded from desktop and Android builds by `packaging/DeploymentPack.targets`.
