# Character packs and generating new animations

This is the agent-facing guide to making or rebuilding animations for DeskDancer
packs. The user-facing format is in characters/README.md; this file adds the
production pipeline used for the shipped Vulpix and Deerling packs, including
the mistakes that were already made and fixed once. Read the per-pack
_source/README.md before changing a shipped pack: it records where every clip
came from and how it was rebuilt.

## Pack anatomy

A pack is a folder, characters/<id>/, whose name is the character id. The app
auto-discovers it; nothing is registered in code.

    character.json        Optional manifest. Use this exact name.
    idle.webp             The only clip that is really needed.
    walk.webp sit.webp sleep.webp drag.webp fall.webp
    dance.webp dance_<name>.webp     Dances: looped to the beat.
    action_<name>.webp               Actions: played once, off the beat.
    run.webp                         Alias of walk (see below).
    _source/              Build scripts and provenance. Ignored by the app.

Facts that surprise agents:

- Unknown clip names become dances. Names starting with dance are dances;
  names starting with action are actions; anything else is prefixed dance_.
- Aliases are normalised by the loader: run, running and walking become walk;
  stand, standing, default and rest become idle; sleeping and nap become
  sleep; sitting becomes sit; dragging, held, grab and pickup become drag;
  falling becomes fall. So a json key of run plays as the walk clip.
- Fallbacks: sleep falls back to sit, drag and fall fall back to each other,
  and anything missing falls back to idle plus built-in body motion. With no
  idle at all, the first frame of another clip is used.
- Manifest entries win over auto-discovered files, and if two manifest keys
  normalise to the same clip (walk and run, say), the later entry in the file
  wins. Keep exactly one entry per clip.
- Folders starting with underscore or dot are ignored, inside a pack as well
  as at the top level. That is what _source is for.
- Never put a sprite strip named strip.png or a spare manifest.json in a
  personal install: the loader misreads extra images as extra dance clips.
  Personal installs are WebPs plus character.json only.
- A clip can be an animated GIF/WebP (timings from the file), a sprite sheet
  named <clip>_<cols>x<rows>.png, or a folder of frames in natural name order.
- Unpacked clips are capped at 400 frames and shrunk to at most 640px on the
  longest side at load. A single-file GIF/WebP action with an anchor in
  character.json is streamed instead and can be much longer.

## character.json

Every setting is optional. Shipped packs set removeBackground false and give
an anchor for every clip.

Top level:

    name               Menu name. Defaults to the folder name.
    height             Screen height in px at 100% size. Default 150.
    facing             right or left: which way the artwork faces.
    pixelArt           true keeps hard edges when scaled up.
    fps                Default frame rate for sheets and frame folders (10).
    removeBackground   auto (default), false, or a colour such as #00ff00.
    tolerance          Background removal tolerance, 0 to 200 (default 28).
    normalize          true scales every clip to idle's content height.
    danceBase          Clip used behind built-in dance moves (default dance; set idle to avoid double motion).
    clips              Per-clip settings, keyed <clip name>.

Per clip:

    file or folder     Where the frames are, relative to the pack folder.
    columns, rows, count
                       Sprite sheet grid; count if the last row is short.
    fps, loop          Frame rate; whether it repeats. Everything loops
                       unless told otherwise, except actions.
    name               Menu name for a dance or an action.
    scale              Size multiplier for this clip only. See Sizing below.
    anchor             [x, y] of the point between the feet, in frame pixels.
    travel             Actions only: [[seconds, heights], ...] saying how far
                       the mate has got by each moment (heights, positive to
                       the right of the picture, straight lines between).

## Sizing and anchors (read before rebuilding anything)

The renderer draws a clip by placing its anchor point at the mate's feet point
on screen. The on-screen scale is:

    screenHeight / idleContentHeight x clipScale

where idleContentHeight is the measured height of the idle clip's artwork and
the loader also cancels any difference in load-time shrinking between clips.
Two consequences:

1. Only relative sizes matter. If every clip is on a 512 canvas, the pack's
   idle content height defines the unit. Vulpix uses 270px at anchor
   [256, 495]; Deerling uses 370px at [256, 492] after its 2026-12-14 rebuild.
   Consistency inside one pack is what counts, not the absolute number.
2. scale in character.json compensates for a clip drawn at a different size
   in its file. Normalising frames correctly in the file (below) is better
   than carrying a large compensation scale, because the app then downscales
   once from sharp source art.

Normalisation rule, learned the hard way: size a clip by its standing or
ground-contact reference frames (median height of those frames), never by the
tallest frame in the clip. Tallest-frame normalisation leaves standing frames
about 8 percent small, so the character visibly shrinks when the clip starts
and grows back at the end. Airborne frames may then exceed the target height;
that is correct, provided they stay inside the canvas.

Placement modes, one transform per clip (never resize frames individually,
except near-static blink loops where the generator jittered its drawn size):

- Grounded, per-frame: bottom-align each frame on the common floor line and
  centre on the anchor x. For idle, sit and sleep style loops.
- Single transform: one scale and offset for the whole clip, anchored on the
  grounded reference frames. For walks, dances with leaps, spins and all
  actions. This preserves leap arcs and forward drift exactly as drawn.
- Centre-aligned: only for sheet dances whose cells were already centred per
  pose (the old Deerling frolic exception). Prefer single transform.

Loops must flow from the last frame back into the first with no duplicate
start/end frame. One-shot actions must start and end in the idle pose so the
mate does not teleport when the action begins or ends.

## Generating source art

- Lock one canonical reference frame first (clean standing pose, facing the
  pack's facing direction) and generate every sheet or video from it. Anatomy
  drift between clips is the most visible defect in a pack.
- Sheets: even grids (4x4 = 16 poses is the working size; 2000x2000 px has
  proven good). Characters must not touch cell borders.
- Video: 24 or 25 fps, green screen, one action segment. Find standing-to-
  standing cycle boundaries and cut there; discard long idle tails and
  repeated bursts after the first clean one.
- Backgrounds: flat uniform chroma green #00FF00 by default. Use chroma blue
  #0000FF only when a green prop must survive (Deerling's grass tuft). Never
  generate a white-furred character on white: only a faint outline separates
  fur from background and the cutout halo follows. No baked ground shadows,
  floor bars or gradients: the app draws the floor.
- Keep every pose inside the canvas margins after conversion (roughly
  x 16..496, y 16..504 in a 512 frame), ears and leaps included.

## Conversion pipeline (sheet or video to clip)

This is the proven sequence; the build scripts in each pack's _source folder
are working examples (Vulpix: build_newsheets.py, build_run.py,
build_sleep2.py, build_pounce.py, build_icetwirl.py, build_starvideo.py,
build_renorm.py. Deerling: build_deeridle.py, build_rebuild20.py).

1. Probe first. List the source files; check sizes; count the frames
   yourself (for WebP, count ANMF chunks in the file; manifests and file
   names lie). Confirm the grid is an even split of the image and that no
   character touches a cell border.
2. Segment (video only). Extract frames with ffmpeg, tile a contact sheet,
   and pick cycle boundaries where the pose repeats (usually standing to
   standing). Sample every second frame for an 83ms cadence, or keep the
   native rate for fast moves.
3. Key the background, by flooding from the cell borders:
   - Green or blue screen: pixels dominated by the key colour and connected
     to the border are background. Fill holes, then delete any remaining
     key-dominant pixels (green pockets enclosed between a ring effect and
     the body are the classic trap), erode 2px, feather alpha 1px.
   - Mottled grey or white/art backgrounds: flood through low-gradient
     pixels only, treating strong gradients and dark outlines as barriers
     (dilated a few px so thin outlines seal). The character interior is
     enclosed by its outline, so it survives even when fur and background
     share colours.
   - Keep the largest component plus nearby non-background pieces (snow,
     sparkles, petals, butterflies, grass): within about 60px at sheet
     scale, not themselves key-coloured. Drop everything else.
   - Decontaminate edges: pixels with partial alpha take the colour of the
     nearest fully solid pixel. Do not rely on erosion alone.
4. Place and size frames on the 512 canvas with one of the placement modes
   above, using the standing-reference normalisation rule.
5. Time frames to the clip's total duration (specs state fps and frame count;
   with a 16-frame sheet, stretch holds to reach the same total, shortening
   blink and startle frames). Keep action_run-style travel actions at their
   exact total seconds so travel keys stay in sync.
6. Encode losslessly with Pillow (method 6), per-frame durations, loop 0 for
   looping clips and 1 for one-shot actions. Do not use ffmpeg or sharp
   animated WebP writers: both introduce disposal banding in transparent
   areas. Do not flip frames with an animated writer either; mirror per frame
   and re-encode losslessly if a source faces the wrong way.
7. Verify the file: frame count and integer-ms durations parsed from the
   ANMF headers (Pillow's read-back info is unreliable for durations),
   every frame decodes, no alpha touching the canvas border unexpectedly.
8. QA contact strip of every frame on mid-grey. Check facing, floor anchoring,
   fringe colour, stray specks, and that loop seams and action start/end
   poses match idle.
9. Install: back the old pack folder up first (repo characters/_backup/ and
   the personal folder's _character-backups/), then copy the WebPs and
   character.json to the repo pack and to the personal folder
   (%APPDATA%/DeskDancer/characters/<id> on Windows). Update the pack
   _source/README.md provenance and add the build script to _source/. If the
   pack ships in the repo, update characters/README.md, the README character
   section and docs/<id>.png when the look changes.
10. Verify in the app: --render-test <dir> --character <id> must exit 0 and
    the sheets must show correct facing, anchoring and no banding. Then
    restart the mate or use Character > Reload characters.

## Quality rules for moves

- Pose-carried moves only. A move whose point is a prop (bowls, bubbles,
  instruments, thrown objects, weather overlays) reads as slop at 150px and
  has been rejected before. Particles are garnish only where the pose itself
  carries the move (snow kicked up by a landing pounce, petals off a shake,
  sparkles on a star leap).
- Blur at small sizes is usually not encoding. Causes, in order: thin
  outlines from large frames shown small, white halo fringes from the cutout,
  baked-in transforms or cross-dissolves re-rasterising stills, and few unique
  drawings held a long time. Fixes: thicker outlines in the source, edge
  decontamination, no baked transforms (the app's body motion adds bounce and
  spin), lossless encoding, and more unique poses. More interpolated frames
  of a soft source only make smoother mush.
- Do not mix pixel art and smooth art in one pack, and do not upscale small
  drawings in the file: leave them small and let character.json scale do the
  work, or redraw bigger.

## Pokémon pack animation consistency & review notes

When generating or rebuilding moves for the Pokémon packs (`snorlax`, `eevee`,
`bulbasaur`, `pikachu`, `squirtle`, `charmander`), use these rules to prevent
clip-to-clip shading and proportion jumps:

- **Matte style lock:** Do **not** include `"cel/smooth shading"` or
  `"upper-right directional lighting"` cues in image prompts—they trigger
  glossy highlights, warm yellow-cream casts, and washed-out outlines that clash
  with the base `idle.webp`. Instead, lock explicitly to each Pokémon's
  `idle.webp` **flat matte finish, cool-neutral diffuse shading, exact body
  proportions, and crisp dark outlines**.
- **Palette matching & grounding:** Always convert new sheets with
  `tools/build_move_clip.py --match-idle-palette` (transfers body tonal
  quantiles from `idle.webp` while leaving non-body VFX untouched; pass one or
  more 2×2 sheets to stitch 8-frame clips in a single command). For
  single-transform leaping clips (`--mode single`), ground the standing start
  and recovery frames at `idle`'s baseline (use `--airborne-frames` for jump
  arcs).
- **Cadence & consistency gate:** Prefer 12-frame (`3` 2×2 sheets) or 16-frame
  (`4` 2×2 sheets) sequences for signature moves and core loops, and always
  follow [prompts/image-generation-consistency.md](prompts/image-generation-consistency.md)
  (attach real `idle.webp` frame 0 plus previous sheet / `F7`+`F8` when chaining
  or splicing, pass `--no-fill-holes --match-idle-palette` and `--despill-interior`
  when needed so `fringe=0`, and run a high-res before-vs-after strip plus live
  playback check before opening a PR).
- **Validation:** Run `python3 tools/validate_packs.py` (must report 0 errors
  and 0 warnings) and `python3 tools/validate_packs.py --packs snorlax,eevee,bulbasaur,pikachu,squirtle,charmander --report-palette`
  to check clip integrity and median RGB drift.

## Shipped packs

Generated-image sheet packs (the ones this pipeline applies to):

- vulpix (Alolan Vulpix): sheet and video clips on a 512 canvas, anchor
  [256, 495], standing content 270px. Provenance in
  characters/vulpix/_source/README.md; build scripts beside it.
- deerling (Spring Deerling): all 20 clips rebuilt 2026-12-14, anchor
  [256, 492], standing content 370px. Provenance in
  characters/deerling/_source/README.md.

The other shipped packs are animated from a single picture (mochi, lyra,
sprig, frankie, biscuit, piplup), drawn entirely by scripts (domo,
domo-plush, kori, ember, aspen, munchlax), or drawn in code (builtin Remix).
Each has a _source/README.md saying how it was made; copy the nearest one as
the template for new work of the same kind.
