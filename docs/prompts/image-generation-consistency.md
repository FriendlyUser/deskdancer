# Sprite Sheet Image Generation Consistency Guide

Lessons learned from the `v1.6.4`, `v1.6.5`, and PR #100 Pokémon animation batches, plus the mandatory workflow and before-vs-after acceptance gate for keeping generated clips visually consistent with each pack's `idle.webp` and the `munchlax` quality bar.

## Why Previous Batches Had High Revert Rates

During PR #100, 14 of 21 newly generated/patched clips were reverted after visual and live-motion review. Every regression traced back to four repeatable failure modes:

1. **Text-only prompts without attached reference images**
   - Referencing a GitHub URL or describing a Pokémon in text is not enough to lock line weight, eye shape, or exact color temperature.
   - Examples: `vulpix/sit` came back with thin, washed-out outlines and lost the original blink; `charmander/sleep` drifted to a flatter, redder orange than `charmander/idle.webp`.
2. **Independent sheet generation (`Sheet A` / `B` / `C` / `D`) without visual chaining**
   - Generating each 2×2 sheet in isolation causes visible boiling/wobble across sheet boundaries (`F4 -> F5`, `F8 -> F9`, `F12 -> F13`) and occasional horizontal flips (e.g., Pikachu's tail jumping from right to left at `F9`).
   - Example: `charmander/sleep` had **3× higher frame-to-frame pixel delta** than `main` (`step 15.6` vs `5.3`, `seam 21.0` vs `13.7`), turning a calm breathing loop into visible jitter.
3. **Half-clip splices (`Sheet C–D` onto live `F1–F8`) without showing `F7` and `F8` to the generator**
   - Without seeing the exact posture of `F8` and `F1`, the generator guesses the continuation.
   - Examples: in `pikachu/dance_tail_whip`, `F8` was already standing upright while the generated `F9` dropped back into a whip crouch (double-whip stutter); in `pikachu/dance_electro_ball`, the orb popped back overhead on `F9–F10` then vanished by `F12` while Pikachu's face drifted off-model.
4. **Judging replacements from small static thumbnails instead of live playback + high-res before/after strips**
   - Subtle resting loops (`sit`, `sleep`) magnify even 2–3 px outline jitter when playing at 8–10 fps; a 5-frame crisp clip (`vulpix/sit`) can look noticeably better in motion than a 12-frame boiling clip.

---

## Mandatory Workflow for Consistent Generation

### 1. Export and Attach Real Reference Frames (Never Text-Only)
Before generating any sheets for `<slug>`, export PNG reference frames from the live pack:
- `idle_f0.png` — frame 0 of `characters/<slug>/idle.webp` (locked model sheet: exact outline weight, outline color, eye style, body proportions, and flat matte palette).
- If patching a partial clip (`Sheet C–D`), also export `F1`, `F7`, and `F8` of the existing clip and attach them directly.

### 2. Chain Sheets Sequentially With Visual Anchors
Generate one sheet at a time in the same visual context and attach the previous sheet:
- **Sheet A (`F1–F4`):** attach `idle_f0.png`. Lock `F1` closely to `idle_f0.png` (or the agreed seated/curled base pose).
- **Sheet B (`F5–F8`):** attach `idle_f0.png` **and** `Sheet A`. Explicitly instruct the model to continue directly from `F4` (bottom-right cell of `Sheet A`) with identical outline thickness and body scale.
- **Sheet C (`F9–F12`):** attach `idle_f0.png` **and** `Sheet B`. Continue directly from `F8`; for 12f clips, land `F12` smoothly back into `F1` / `idle_f0.png`.
- **Sheet D (`F13–F16`):** attach `idle_f0.png` **and** `Sheet C`. Continue from `F12` and resolve cleanly back onto `F1` / `idle_f0.png` (even for `loop: false` one-shots, ending near the standing `idle` silhouette prevents a jarring snap when DeskDancer returns to `idle`).

### 3. Enforce Strict Style & Facing Locks
- **Outline lock:** Match `idle_f0.png`'s exact outline thickness and ink color (never thin pale grey/blue outlines).
- **Matte flat cel lock:** Zero glossy highlights, airbrushed gradients, drop shadows, floor lines, grid dividers, text, or baked-in `"Zzz"` letters.
- **Opaque VFX only:** Every spark, petal, bubble, or dust puff must be 100% opaque with clean outlines so chroma keying produces `fringe=0`.
- **Facing lock:** Keep tail and facing side identical across every frame of a clip (e.g., front-3/4 Pikachu clips keep the tail strictly on the **right**; `walk` cycles are strict lateral side-profile facing right for `right`-facing packs and left for `left`-facing packs).
- **Resting loop stability (`sit` / `sleep`):** Keep the seated/curled body silhouette anchored across frames and limit motion to localized beats (gentle chest rise, blink, tail-tip sway). Do **not** redraw the entire silhouette differently across 3 sheets just to hit 12 frames.

### 4. Build Flags Checklist (`tools/build_move_clip.py`)
- Always run with `--no-fill-holes --match-idle-palette` and verify `fringe=0`. Add `--despill-interior` whenever magenta/green edges remain on light-colored sprites (`vulpix`, `bulbasaur`, white VFX).
- Use `--mode single` for `walk`, jumps/hops, spins, and dashes; `--mode grounded` for stationary/resting moves.
- Use `--max-scale` on curled `sleep` / seated `sit` clips and crouched stretches (`action_yawn`) so standing frames do not bloat past `idle.webp` height.
- Remove legacy `scale` overrides in `character.json` once a low-res clip is replaced at full native resolution.

---

## Mandatory Before-vs-After Acceptance Gate (Before Opening a PR)

Do **not** commit a replacement clip until it passes all four checks against `origin/main`:

1. **High-res side-by-side strip (`BEFORE` vs `AFTER` vs `IDLE`):**
   - Inspect at high resolution (≥ 135 px cells), including explicit sheet-boundary columns (`F4 | F5`, `F8 | F9`, `F12 | F13`) and loop return (`F_last | F1`).
   - Reject immediately if outline weight, ink darkness, eye shape, or character proportions drift from `idle.webp`.
2. **Quantitative regression check:**
   - Compare `mean_step`, `max_step`, sheet-boundary jumps (`F4->F5`, `F8->F9`), `F_last->F1` loop seam, horizontal centroid wobble (`cxSpan`), and height jitter (`h%`) against `origin/main`.
   - For resting loops (`sit`, `sleep`), reject if `mean_step` or `seam` worsens significantly (indicator of outline boiling/jitter).
3. **Live animated playback check:**
   - Preview the actual `.webp` playing at target durations (or inside DeskDancer) — double-beat stutters, scale pops, and line boiling that look minor in static frames show up immediately in motion.
4. **Validation & build:**
   - Confirm `fringe=0`, `python tools/validate_packs.py` passes with 0 errors and 0 warnings, and `dotnet build DeskDancer.slnx` succeeds cleanly.

---

## Follow-Up Backlog (For Future Reference-Chained Runs)

Clips intentionally left untouched on `main` in PR #100 until regenerated with attached reference frames and sequential sheet chaining:
- **Pikachu half-clip fixes still pending:** `dance_tail_whip` and `dance_electro_ball` (attach `F1`, `F7`, `F8`, and `idle_f0.png` when regenerating `Sheet C–D`).
- **Low-frame / resting polish (only replace if strictly smoother in live playback):** `vulpix/sit` (keep thick blue outlines & blink), `charmander/sleep`, and continuous resting `sit`/`sleep` loops where desired.
- **Walk cycles (separate batch):** `pikachu`, `bulbasaur`, `squirtle`, `charmander`, and `vulpix` (strict lateral side-profile with attached `idle_f0.png` + sequential chaining).
