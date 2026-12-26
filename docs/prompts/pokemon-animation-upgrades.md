# Pokémon Animation Expansion & Detail Prompt Library (8f / 12f)

Reference library for upgrading frame count, secondary motion, and visual detail across the **8 shipped Pokémon packs**: **Snorlax (#143)**, **Eevee (#133)**, **Bulbasaur (#001)**, **Pikachu (#025)**, **Squirtle (#007)**, **Charmander (#004)**, **Alolan Vulpix (#037)**, and **Spring Deerling (#585)**.

> [!NOTE]
> Use these prompts directly with Nano Banana / Gemini Web or `image-generator` subagents, then stitch Sheet A (`F1–F4`), Sheet B (`F5–F8`), and optional Sheet C (`F9–F12`) using `tools/build_move_clip.py` (which supports multiple 2×2 sheets, `--match-idle-palette`, `--trigger-frame`, and `--airborne-frames`).

---

## 1. Frame-Count Audit & Expansion Roadmap

| Pack | Dex | Facing | Clips | Current Signature / Short Clips | Already 8f+ | Upgrade Targets |
| --- | --- | --- | --- | --- | --- | --- |
| **Snorlax** | #143 | `right` | 17 | 5× `4f` signature moves | `action_body_slam` (`8f`), `dance_belly_drum` (`8f`); base `12f` | 5 moves → `8f` (optional `12f` on Body Slam & Belly Drum) |
| **Eevee** | #133 | `right` | 17 | 7× `4f` signature moves | base `12f` | 7 moves → `8f` |
| **Bulbasaur** | #001 | `left` | 17 | 7× `4f` signature moves | base `12f` | 7 moves → `8f` |
| **Pikachu** | #025 | `right` | 18 | 8× `4f` signature moves, `walk` (`6f`) | 9 base clips `12f` | 8 moves → `8f` + optional `walk` → `12f` |
| **Squirtle** | #007 | `left` | 17 | 7× `4f` signature moves | base `12f` | 7 moves → `8f` |
| **Charmander** | #004 | `left` | 17 | 7× `4f` signature moves | base `12f` | 7 moves → `8f` |
| **Alolan Vulpix** | #037 | `right` | 18 | `sit` (`5f`), `drag` (`8f`), `walk` (`9f`), `sleep` (`9f`), `action_mousing_dive` (`9f`), `action_icy_breeze` (`10f`) | 12 clips `16–52f` | Optional polish: `action_icy_breeze` & `action_mousing_dive` → `12f` |
| **Spring Deerling** | #585 | `right` | 21 | `dance_bounce` (`7f`), `drag` (`8f`) | 19 clips `16–17f` | Optional polish: `dance_bounce` → `12f` |

**Totals across the 6 Gen-1 packs:** 43 signature moves total (`2` already `8f`, `41` at `4f`). Base states are `12f` everywhere except Pikachu `walk` (`6f`).

### Recommended Upgrade Tiers

- **Tier 1 — Highest Visual Payoff (17 clips → `8f`):**
  - *Interactive moves:* `pikachu/action_thunderbolt` (`electric_shock`), `squirtle/dance_water_gun` (`force_clip`), `charmander/dance_flamethrower` (`force_clip`), `bulbasaur/dance_vine_whip` (`force_clip`), `eevee/dance_swift` (`force_clip`).
  - *Fast spins & dashes (benefit most from doubled in-betweens):* `snorlax/dance_rollout`, `squirtle/dance_rapid_spin`, `charmander/dance_fire_spin`, `pikachu/dance_volt_tackle`, `pikachu/dance_quick_attack`, `eevee/dance_quick_attack`.
  - *Multi-beat narrative skits:* `snorlax/action_snack_feast`, `pikachu/action_ketchup_bottle`, `squirtle/action_sunglasses_strut`, `charmander/action_campfire_marshmallow`, `bulbasaur/action_berry_vine`, `eevee/action_ribbon_chase`.
- **Tier 2 — Full Gen-1 `8f` Parity (24 clips + Pikachu `walk`):**
  - Remaining `4f` signature dances/actions on Snorlax, Eevee, Bulbasaur, Pikachu, Squirtle, and Charmander, plus optional `pikachu/walk` (`6f` → `12f`).
- **Tier 3 — Optional `12f` Polish (3 clips + optional Sheet C extensions):**
  - `vulpix/action_icy_breeze` (`10f` → `12f`), `vulpix/action_mousing_dive` (`9f` → `12f`), `deerling/dance_bounce` (`7f` → `12f`), and Sheet C (`F9–F12`) extensions for `snorlax/action_body_slam` and `snorlax/dance_belly_drum`.

---

## 2. Master Matte Style-Lock, Detail Boost Rules & Multi-Sheet Workflow

### Copy-Pasteable Master Header (Prepend to Every Sheet Prompt)

```text
Generate ONE 1:1 2x2 sprite sheet PNG/JPG (4 frames in 2x2 grid:
top-left = F[start], top-right = F[start+1],
bottom-left = F[start+2], bottom-right = F[start+3]).

REFERENCE LOCK:
- Match the attached canonical idle reference EXACTLY: flat matte finish,
  cool-neutral diffuse ambient shading, exact colors, exact body proportions,
  exact silhouette, and crisp dark outlines.
- If Sheet A is also attached (generating Sheet B or Sheet C), match Sheet A's
  exact line weight, character scale, baseline height, and VFX size/style.
- Strictly NO glossy highlights, NO specular shine spots, NO warm yellow/orange
  lighting cast on body, NO heavy anime cel-shading.

BACKGROUND & FRAMING:
- Solid flat uniform pure chroma [KEY_NAME] ([KEY_HEX]) background covering the
  entire image.
- NO grid lines, NO borders, NO panel dividers, NO numbers, NO text, NO cast
  floor shadows.
- Character faces [FACING] in all frames unless a beat explicitly specifies a
  brief turn/spin.
- Keep character compact (~55-65% of quadrant height) with generous pure
  [KEY_HEX] margin around EVERY pose and VFX so nothing touches or crosses
  quadrant midlines (x=50%, y=50%) or outer edges.
- All VFX (water, bubbles, smoke, fire, lightning, petals, stars, ribbons)
  must be 100% OPAQUE cartoon shapes with crisp dark outlines — ZERO
  transparency, ZERO chroma background showing through VFX.
```

### Multi-Sheet Consistency Workflow (`8f` = 2 sheets, `12f` = 3 sheets)

1. **Sheet A (`F1–F4`):** Attach `<slug>_ref.png` only.
2. **Sheet B (`F5–F8`):** Attach **both** `<slug>_ref.png` **and** Sheet A. Explicitly state: *"Continue directly from F4 of the attached Sheet A; match exact character height, foot baseline, outline thickness, and VFX style."*
3. **Optional Sheet C (`F9–F12`):** Attach `<slug>_ref.png` **and** Sheet B. Loop dances smoothly return toward F1; one-shot actions end in the exact F1 neutral idle pose.

Canonical idle reference images:
Extract frame 0 of `characters/<slug>/idle.webp` (e.g. via Pillow: `Image.open('characters/<slug>/idle.webp').save('<slug>_ref.png')`) and attach it as `<slug>_ref.png` when generating Sheet A.

### Detail Enhancement Checklist (Readable at ~150 px Desktop Scale)

- **Anticipation & Follow-Through:** Add one dedicated squash/inhale/wind-up frame before each peak and one settle/overshoot frame after landing.
- **Secondary Motion:** Offset trailing parts by 1 frame (ears flopping, tail/flame lagging, shell water trailing, neck fluff ruffling, vine tips whipping).
- **Expressive Mid-Frames:** Vary eyes and mouths across beats (squinting/determined charge, cheeks puffed, startled wide eyes, closed-eye grin, happy pant/smirk).
- **3-Stage Opaque VFX Progression:** *Gather* (small specks/rings) → *Peak* (bold solid shape with crisp outline) → *Dissipate* (smaller crisp droplets, puffs, embers, or 4-point sparkles).
- **Grounded One-Shots:** For `--mode grounded` actions, keep `F1` and the final frame (`F8` or `F12`) strictly aligned to the standing `idle` pose and height.

### Standard `tools/build_move_clip.py` Templates

**8-frame looping dance (~1.50 s total):**
```bash
python tools/build_move_clip.py <slug> <clip_id> sheetA.jpg sheetB.jpg \
  --key <green|magenta|blue> --no-fill-holes --match-idle-palette \
  --durations 175,185,195,205,195,185,180,180 --loop 0 --name "<Display Name>" \
  --update-json --qa-strip qa/<slug>_<clip_id>.png
```

**8-frame one-shot action (~2.4–2.8 s total):**
```bash
python tools/build_move_clip.py <slug> <clip_id> sheetA.jpg sheetB.jpg \
  --key <green|magenta|blue> --mode grounded --no-fill-holes --match-idle-palette \
  --durations 220,260,320,380,360,320,260,240 --loop 1 --name "<Display Name>" \
  --update-json --qa-strip qa/<slug>_<clip_id>.png
```

**12-frame / 16-frame loop or action (add `sheetC.jpg` / `sheetD.jpg`):**
- Pass `sheetA.jpg sheetB.jpg sheetC.jpg` with pleasing, eye-friendly durations (e.g. `155–220 ms/frame` for dances so VFX beats read clearly, or `220–500 ms` storytelling beat holds on one-shot actions; see `tools/retime_webp.py --apply-pokemon-presets`).
- Remember to remap `--trigger-frame` (0-indexed) whenever converting a 4f interactive clip to 8f or 12f! Check `character.json` afterward so `sound` and `interaction` fields stay synced.

---

## 3. Complete Per-Pokémon 8-Frame Prompt Reference

### Snorlax (#143)
- **Facing:** `right` | **Chroma Key:** green `#00FF00` | **Ref:** `snorlax_ref.png`
- **Palette Lock:** Deep teal-blue fur, pale cream face/belly/foot soles, closed happy curved eyes, two tiny bottom fangs when grinning, tiny rounded ears, heavy wide pear silhouette.

#### `dance_rollout` ("Heavy Rollout") — Tier 1 | `4f → 8f`
- **Sheet A (F1–F4):**
  - **F1:** Grounded wide stance facing right, arms raised preparing to tuck, sleepy-excited smirk.
  - **F2:** Deep crouch squash leaning forward, knees bent wide, cheeks puffed, dust wisps at heels.
  - **F3:** Mid-tuck curl bringing arms and head over cream belly, tiny solid white motion arcs behind back.
  - **F4:** Full compact round rolling ball tilted forward-right, crisp curved solid white/cyan speed lines wrapping shell-like body.
- **Sheet B (F5–F8):**
  - **F5:** Ball rolled 120° further showing teal back + cream ear tips flashing by, stronger double speed arcs + tiny ground dust puff.
  - **F6:** Ball braking upright slightly, front paws popping out to skid, tiny comic friction dust puffs behind feet.
  - **F7:** Uncurling into joyful hop bounce facing right, belly jiggling slightly, arms thrown wide, dizzy-happy squint grin.
  - **F8:** Grounded proud settle stance facing right matching F1 baseline, tiny 4-point sparkles settling.
- **Optional Sheet C (F9–F12):** Insert extra 90° ball spin frames before braking + a gentle belly-pat recovery.
- **Build flags:** `--key green --no-fill-holes --match-idle-palette --durations 120,115,110,105,105,120,130,145 --loop 0 --name "Heavy Rollout"`

#### `dance_yawn_pop` ("Yawn Bubble Pop") — Tier 2 | `4f → 8f`
- **VFX rule:** Bubbles must be **100% OPAQUE cartoon pastel sky-blue and pure white** with a crisp white crescent highlight — ZERO transparency, ZERO green showing through.
- **Sheet A (F1–F4):**
  - **F1:** Drowsy neutral sway facing right, small sleepy stretch.
  - **F2:** Head tilted slightly back, eyes crinkled shut starting big comfy yawn, tiny opaque bubble forming at lip.
  - **F3:** Mid-yawn inflating a medium opaque pastel sky-blue bubble with white crescent shine, stubby arms lifting slightly.
  - **F4:** Peak giant opaque round sky-blue bubble wobbling in front of Snorlax's mouth, tiny sleepy ear wiggle.
- **Sheet B (F5–F8):**
  - **F5:** Bubble stretches slightly oval right before bursting, Snorlax blinking awake curiously.
  - **F6:** Crisp opaque starburst pop! Opaque white-blue splash shards + 4 yellow 4-point sparkles; Snorlax startled tiny hop with wide eyes.
  - **F7:** Happy giggle bounce rubbing tummy with one paw while sparkles drift outward.
  - **F8:** Grounded contented sway facing right, matching F1 smoothly.
- **Build flags:** `--key green --match-idle-palette --durations 140,130,130,160,110,120,130,140 --loop 0 --name "Yawn Bubble Pop"` *(omit `--no-fill-holes` for solid bubble shapes)*

#### `dance_rest_groove` ("Rest Recovery Groove") — Tier 2 | `4f → 8f`
- **Sheet A (F1–F4):**
  - **F1:** Relaxed grounded groove facing right, gentle head bob, soft smile.
  - **F2:** Cozy lean slightly left holding belly, eyes peacefully shut, one tiny opaque pale-blue "Z" floating up.
  - **F3:** Deep relaxing breath chest/belly expanded, subtle opaque mint-green healing halo ring curving low around feet.
  - **F4:** Gentle floating shimmer rising up past belly with 2 opaque pale-mint/yellow 4-point sparkles.
- **Sheet B (F5–F8):**
  - **F5:** Healing sparkle pulse peaking near head/ears, cozy ear flop, second tiny opaque white-blue "Z" fading.
  - **F6:** Snorlax wakes with refreshed wide happy smile, arms reaching upward in a comfy stretch.
  - **F7:** Refreshed joyful bounce rocking onto heels, belly glowing subtly with 3 crisp opaque pastel sparkles.
  - **F8:** Grounded relaxed sway facing right matching F1.
- **Build flags:** `--key green --no-fill-holes --match-idle-palette --durations 130,135,135,130,130,130,125,135 --loop 0 --name "Rest Recovery Groove"`

#### `dance_giga_stomp` ("Giga Impact Stomp") — Tier 2 | `4f → 8f`
- **Sheet A (F1–F4):**
  - **F1:** Heavy eager bounce facing right, leaning slightly left lifting right foot high.
  - **F2:** Peak foot lift — stubby right foot raised high with tiny opaque golden charge glint around toes, arms wide for balance.
  - **F3:** Slam downward anticipation — knee driving fast toward baseline, body tilted, tiny speed streaks above foot.
  - **F4:** Stomp impact! Right foot slams flat onto floor line, belly squashing wide, crisp opaque white-gold semicircle shockwave ring + two cartoon pebbles popping left/right.
- **Sheet B (F5–F8):**
  - **F5:** Shockwave expands slightly with crisp opaque cream dust clouds curling outward from both sides.
  - **F6:** Rebound shift onto right foot lifting left foot eagerly, playful pumped-arm pose.
  - **F7:** Second smaller left-foot stomp bounce with tiny crisp sparkle burst and happy open grin.
  - **F8:** Grounded settled sway facing right matching F1.
- **Build flags:** `--key green --no-fill-holes --match-idle-palette --durations 130,140,95,120,130,125,120,140 --loop 0 --name "Giga Impact Stomp"`

#### `action_snack_feast` ("Snack Feast Nap") — Tier 1 | `4f → 8f` (One-Shot)
- **Sheet A (F1–F4):**
  - **F1:** Exact calm standing `idle` pose facing right.
  - **F2:** Eyes light up sniffing air, lean forward spotting a plump opaque pink-red Pecha/Oran berry held in right paw.
  - **F3:** Happy munch anticipation raising berry close to wide open grin, tiny sparkle beside berry.
  - **F4:** Big happy bite! Cheeks puffed chewing blissfully, closed curved happy eyes, tiny opaque crumb specks popping out.
- **Sheet B (F5–F8):**
  - **F5:** Second satisfied gulp patting big round cream belly with both paws, rosy satisfied smirk.
  - **F6:** Drowsy post-snack blink, arms flopping down comfortably, shoulders softening.
  - **F7:** Cute satisfied mini-yawn stretch with one tiny floating opaque cream sparkle / "z".
  - **F8:** Return cleanly to calm standing `idle` pose matching F1 height & baseline.
- **Build flags:** `--key green --mode grounded --no-fill-holes --match-idle-palette --durations 200,200,190,240,220,200,210,200 --loop 1 --name "Snack Feast Nap"`

> **Optional `12f` Sheet C notes (already `8f`):**
> - `action_body_slam` (add F9–F12): Extra high-apex hang-time silhouette, bigger double-ring floor rebound dust, tiny belly wobble settle, and return to exact `idle`. Keep `triggerFrame` mapped to impact frame.
> - `dance_belly_drum` (add F9–F12): Alternate left/right faster double-tap beats with rising golden musical sparkle notes and an exuberant final chest-puff bow.

---

### Eevee (#133)
- **Facing:** `right` | **Chroma Key:** green `#00FF00` | **Ref:** `eevee_ref.png`
- **Palette Lock:** Warm medium-brown fur, fluffy cream neck ruff and bushy cream-tipped tail, large dark-brown eyes, long pointed ears with dark-brown inner shade, slender paws.

#### `dance_swift` ("Swift Star Swirl") — Tier 1 | `4f → 8f` (`force_clip`)
- **Interaction:** Keep `force_clip` in `character.json` and update `triggerFrame` to **`4`** (F5 peak star ring launch).
- **Sheet A (F1–F4):**
  - **F1:** Eager bouncy crouch facing right, tail flicked up, bright grin.
  - **F2:** Pivoting hop lifting front paws, 2 tiny opaque gold 5-point stars popping off tail tip.
  - **F3:** Rising twirl mid-air with fluffy neck ruff flowing, 4 opaque gold stars beginning to orbit waist.
  - **F4:** Peak spin front-3/4 facing right, 6 crisp opaque golden-yellow 5-point stars with tiny cream trail ribbons circling cleanly.
- **Sheet B (F5–F8):**
  - **F5:** **Trigger peak:** Eevee punches happily upward as the ring of opaque gold stars bursts outward slightly with crisp sparkle dots.
  - **F6:** Graceful descent twisting back right, ears streaming trailing the drop, stars scattering smaller.
  - **F7:** Soft landing bounce paws grounded, bushy tail sweeping proudly high behind, 2 fading stars.
  - **F8:** Grounded cheerful settle facing right matching F1.
- **Build flags:** `--key green --no-fill-holes --match-idle-palette --trigger-frame 4 --durations 120,115,115,115,125,115,125,140 --loop 0 --name "Swift Star Swirl"`

#### `dance_quick_attack` ("Quick Attack Zoom") — Tier 1 | `4f → 8f`
- **Sheet A (F1–F4):**
  - **F1:** Low sprinter crouch facing right, ears pinned back, bushy tail taut behind.
  - **F2:** Explosive push-off stride forward-right, single opaque white/cyan speed streak line trailing behind hind paw.
  - **F3:** Darting low-profile zoom pose stretched out horizontally, 2 crisp opaque white-gold zig-zag motion lines behind tail.
  - **F4:** Snap brake planting front paws leaning back slightly, tiny opaque cream dust puff curling at paws.
- **Sheet B (F5–F8):**
  - **F5:** Quick zig-zag spring hop leaning back-left playfully, bright grin, crisp small spark lines.
  - **F6:** Snappy rebound forward-right wagging bushy tail high with fluffy ear bounce.
  - **F7:** Playful landing skid settling heels down with tiny dust specks.
  - **F8:** Grounded alert stance facing right matching F1.
- **Build flags:** `--key green --no-fill-holes --match-idle-palette --durations 125,95,95,115,100,105,120,140 --loop 0 --name "Quick Attack Zoom"`

#### `dance_tail_whip` ("Tail Whip Twirl") — Tier 2 | `4f → 8f`
- **Sheet A (F1–F4):**
  - **F1:** Playful grounded pose facing right, glancing cheerfully back over shoulder at tail.
  - **F2:** Weight shifts to front paws raising bushy cream-tipped tail high behind.
  - **F3:** Mid-swing wag whipping tail right with a soft opaque cream curved swish ribbon.
  - **F4:** Big joyful pirouette turn showing fluffy back & cream tail tip fanning wide in an arc.
- **Sheet B (F5–F8):**
  - **F5:** Opposite tail whip swish whipping tail back left with 2 crisp opaque gold sparkles.
  - **F6:** Twirl completion ears flopping outward catching up to head turn.
  - **F7:** Cute bow-bounce landing with eyes closed smiling brightly, tail wagging high.
  - **F8:** Grounded poised stance facing right matching F1.
- **Build flags:** `--key green --no-fill-holes --match-idle-palette --durations 120,115,115,115,120,115,125,140 --loop 0 --name "Tail Whip Twirl"`

#### `dance_helping_hand` ("Helping Hand Cheer") — Tier 2 | `4f → 8f`
- **Sheet A (F1–F4):**
  - **F1:** Warm smiling stance facing right, paws tucked playfully near cream ruff.
  - **F2:** Tiny bounce leaning forward extending right front paw up with 1 opaque pink-yellow sparkle.
  - **F3:** Rising cheer hop lifting both front paws joyfully, ears perked tall, big open smile.
  - **F4:** Mid-air double-paw clap peak! Compact opaque golden-cream burst ring + 3 tiny hearts/stars floating cleanly above paws.
- **Sheet B (F5–F8):**
  - **F5:** Secondary gentle sway catching the cheer energy, eyes happy crescents, sparkles expanding slightly.
  - **F6:** Landing softly on front paws doing a cute hip-wiggle with bushy tail high.
  - **F7:** Warm encouraging nod extending left paw forward with 2 small fading gold stars.
  - **F8:** Grounded cheerful pose facing right matching F1.
- **Build flags:** `--key green --no-fill-holes --match-idle-palette --durations 125,120,120,130,125,120,120,140 --loop 0 --name "Helping Hand Cheer"`

#### `dance_sand_attack` ("Sand Attack Shuffle") — Tier 2 | `4f → 8f`
- **Sheet A (F1–F4):**
  - **F1:** Alert playful stance facing right, tail low ready to flick.
  - **F2:** Cute low dip pawing ground lightly with front paw, tiny opaque tan-cream dust dot.
  - **F3:** Back-kick shuffle kicking right hind paw backward, launching a compact opaque sandy-tan dust puff arc.
  - **F4:** Mid-shuffle side-hop shaking neck ruff while opaque tan cartoon pebbles & dust cloud swirl behind.
- **Sheet B (F5–F8):**
  - **F5:** Opposite left-paw kick sending a matching compact opaque tan dust puff arc.
  - **F6:** Mischievous grinning pause peeking around the settling puff, ear tilted playfully.
  - **F7:** Light bouncy tap dance settling paws neatly on baseline, tiny dust specks fading.
  - **F8:** Grounded poised stance facing right matching F1.
- **Build flags:** `--key green --no-fill-holes --match-idle-palette --durations 120,115,115,120,120,120,120,140 --loop 0 --name "Sand Attack Shuffle"`

#### `action_fluff_shake` ("Fluff Shake") — Tier 2 | `4f → 8f` (One-Shot)
- **Sheet A (F1–F4):**
  - **F1:** Exact calm standing `idle` pose facing right.
  - **F2:** Tight scrunch anticipation lowering head & pinning ears slightly, ruff puffed up.
  - **F3:** First rapid shake twist left! Neck ruff & tail flared wide/spiky with crisp opaque white shake motion arcs.
  - **F4:** Opposite rapid shake twist right! Ears flopping outward, eyes squeezed shut tightly, 2 tiny opaque cream fluff tufts popping free.
- **Sheet B (F5–F8):**
  - **F5:** Second smaller shake twist left, neck ruff super extra-fluffy and poofed round like a dandelion.
  - **F6:** Ears springing upright slightly startled by fluffiness, tiny fluff tuft drifting gently down.
  - **F7:** Proud little chest-puff settle smoothing ears neatly with cute happy smile.
  - **F8:** Return cleanly to exact standing `idle` pose matching F1.
- **Build flags:** `--key green --mode grounded --no-fill-holes --match-idle-palette --durations 180,150,110,110,115,160,170,180 --loop 1 --name "Fluff Shake"`

#### `action_ribbon_chase` ("Shiny Ribbon Chase") — Tier 1 | `4f → 8f` (One-Shot)
- **Sheet A (F1–F4):**
  - **F1:** Exact calm standing `idle` pose facing right.
  - **F2:** Eyes widen excitedly noticing a looping opaque pastel-pink/gold satin ribbon fluttering just ahead of nose.
  - **F3:** Eager play-bow crouch wiggling rear/tail, ribbon curling slightly higher with 1 tiny gold sparkle.
  - **F4:** Playful lunge hop forward pawing up at the fluttering ribbon tip, ears stretched forward.
- **Sheet B (F5–F8):**
  - **F5:** Ribbon twirls cleanly behind Eevee's back; Eevee twists playfully chasing its own tail & ribbon tip.
  - **F6:** Cute stumble-spin catching the curled ribbon gently between front paws, joyful startled grin.
  - **F7:** Proud seated/standing bounce holding paw up as ribbon pops away in 3 crisp opaque gold sparkles.
  - **F8:** Return cleanly to exact standing `idle` pose matching F1.
- **Build flags:** `--key green --mode grounded --no-fill-holes --match-idle-palette --durations 180,180,160,160,160,170,180,180 --loop 1 --name "Shiny Ribbon Chase"`

---

### Bulbasaur (#001)
- **Facing:** `left` | **Chroma Key:** **magenta `#FF00FF`** *(crimson-eye-safe)* EXCEPT `dance_petal_breeze` uses **royal blue `#0000FF`** | **Ref:** `bulbasaur_ref.png`
- **Palette Lock:** Mint-teal skin with darker teal-blue spots, bright forest-green bulb with distinct layered leaves, vivid crimson-red eyes with crisp white dot, sturdy four-legged stance.

#### `dance_vine_whip` ("Vine Whip Groove") — Tier 1 | `4f → 8f` (`force_clip`, magenta)
- **Interaction:** Keep `force_clip` in `character.json` and update `triggerFrame` to **`4`** (F5 whip peak).
- **Sheet A (F1–F4):**
  - **F1:** Ready squat bounce facing left, green bulb shifting slightly forward, determined cute grin.
  - **F2:** Two crisp opaque dark-green vines sprout partway upward from bulb edges in symmetrical curls.
  - **F3:** Vines pull wide back/up in wind-up arcs, Bulbasaur leaning low bracing front feet.
  - **F4:** Rapid forward whip crack! Vines sweep forward-left in bold looping S-curves with crisp opaque lime-white motion trails.
- **Sheet B (F5–F8):**
  - **F5:** **Trigger peak:** Vines snap high into a crisp overhead heart/wave flourish with 3 opaque yellow 4-point sparkles.
  - **F6:** Opposite cross-whip groove lifting one front paw playfully while vines trail down beside shoulders.
  - **F7:** Vines neatly coil/retract back into bulb sides as Bulbasaur lands a joyful little hop.
  - **F8:** Grounded cheerful pose facing left matching F1.
- **Build flags:** `--key magenta --no-fill-holes --match-idle-palette --trigger-frame 4 --durations 120,115,115,115,125,120,120,140 --loop 0 --name "Vine Whip Groove"`

#### `dance_razor_leaf` ("Razor Leaf Spin") — Tier 2 | `4f → 8f` (magenta)
- **Sheet A (F1–F4):**
  - **F1:** Grounded sway facing left, bulb rustling slightly with 1 crisp green leaf peeking up.
  - **F2:** Wind-up crouch twisting torso slightly right, 2 opaque forest-green sharp leaves launching outward.
  - **F3:** Energetic mid-spin facing left-front, 4 crisp outlined green leaves orbiting smoothly around bulb height.
  - **F4:** High-energy spin facing right-rear glance, leaves angled cleanly showing crisp pale-green midribs + white swooshes.
- **Sheet B (F5–F8):**
  - **F5:** Peak hop bounce! Leaf ring widens slightly with 3 tiny opaque gold sparkles twinkling between leaves.
  - **F6:** Descending spin twisting back left, leaves fluttering downward gently.
  - **F7:** Solid 4-paw landing bounce shaking bulb happily as last 2 leaves drift low.
  - **F8:** Grounded poised stance facing left matching F1.
- **Build flags:** `--key magenta --no-fill-holes --match-idle-palette --durations 120,115,115,115,120,115,125,140 --loop 0 --name "Razor Leaf Spin"`

#### `dance_solar_beam` ("Solar Beam Glow") — Tier 2 | `4f → 8f` (magenta)
- **Sheet A (F1–F4):**
  - **F1:** Calm grounded sway facing left, bulb opening slightly upward.
  - **F2:** Deep inhale crouch pulling energy — 3 tiny opaque golden-yellow orbs drifting inward toward bulb tip.
  - **F3:** Bulb charges into a bright opaque pale-yellow & warm-gold core orb framed with crisp dark outline, eyes squinting happily.
  - **F4:** Peak charge wobble! Solid concentric pastel-gold light rays radiating neatly around bulb (generous magenta margin!).
- **Sheet B (F5–F8):**
  - **F5:** Joyful mini-leap shooting a compact crisp opaque golden-yellow light pillar straight upward briefly with tiny stars.
  - **F6:** Light pillar narrows into floating opaque golden petal-sparkles fluttering gracefully outward.
  - **F7:** Cozy landing bounce patting paws happily, bulb glowing softly warm-yellow at its rim.
  - **F8:** Grounded relaxed pose facing left matching F1.
- **Build flags:** `--key magenta --no-fill-holes --match-idle-palette --durations 135,125,125,125,135,125,125,140 --loop 0 --name "Solar Beam Glow"`

#### `dance_seed_bomb` ("Seed Bomb Juggle") — Tier 2 | `4f → 8f` (magenta)
- **Sheet A (F1–F4):**
  - **F1:** Bouncy stance facing left, happy grin looking upward eagerly.
  - **F2:** Bulb pops up **1** plump opaque brown-green glowing seed straight overhead.
  - **F3:** Bulb pops **2nd** seed while **1st** arcs left above head; Bulbasaur nudges rhythmically left-right.
  - **F4:** Peak juggle! **3** crisp outlined seeds arcing in a neat rainbow overhead, cute wide-eyed focus.
- **Sheet B (F5–F8):**
  - **F5:** First seed lands gently near bulb rim making a playful little opaque star-pop sparkle.
  - **F6:** Bulbasaur hops happily catching/tossing the remaining pair with rhythmic paw tap.
  - **F7:** Seeds pop cleanly into 4 tiny opaque mint-green/gold confetti sparkles raining past shoulders.
  - **F8:** Grounded cheerful settle facing left matching F1.
- **Build flags:** `--key magenta --no-fill-holes --match-idle-palette --durations 120,115,115,125,120,115,125,140 --loop 0 --name "Seed Bomb Juggle"`

#### `dance_petal_breeze` ("Petal Breeze Shimmy") — Tier 2 | `4f → 8f` (**ROYAL BLUE `#0000FF`**)
- **Important:** Use **solid royal blue `#0000FF`** background so **both** the green bulb AND pastel-pink cherry petals survive cleanly!
- **Sheet A (F1–F4):**
  - **F1:** Gentle sway facing left, relaxed sweet smile, 1 crisp opaque pastel-pink petal drifting off bulb.
  - **F2:** Cute shoulder shimmy leaning forward-left as a ribbon of 4 opaque pink/white petals lifts off bulb.
  - **F3:** Opposite shimmy leaning right with joyful closed-eye smile, petals swirling diagonally around mid-body.
  - **F4:** Breezy mini-hop turning slightly forward, crisp opaque pale-pink swirl arc + 6 outlined petals orbiting cleanly.
- **Sheet B (F5–F8):**
  - **F5:** Peak flutter! Petals spread smoothly upward with 3 tiny opaque gold 4-point sparkles.
  - **F6:** Gentle descent swaying left, paws tapping baseline softly, petals drifting sideways.
  - **F7:** Happy bulb wiggle shaking off 2 final small petals landing near feet.
  - **F8:** Grounded sweet sway facing left matching F1.
- **Build flags:** `--key blue --no-fill-holes --match-idle-palette --durations 125,120,120,125,125,120,125,140 --loop 0 --name "Petal Breeze Shimmy"`

#### `action_sunbeam_bask` ("Sunbeam Bask") — Tier 2 | `4f → 8f` (One-Shot, magenta)
- **Sheet A (F1–F4):**
  - **F1:** Exact calm standing `idle` pose facing left.
  - **F2:** Tilts snout gently upward spotting warm overhead light, subtle bright yellow halo cone outline beginning above bulb.
  - **F3:** Sits down cozily leaning slightly back into a compact opaque pastel cream-yellow diagonal sunbeam patch (no transparency).
  - **F4:** Eyes softly closed smiling in bliss, bulb plumping slightly happier with 2 tiny golden floating motes.
- **Sheet B (F5–F8):**
  - **F5:** Gentle contented breath sway, tiny green leaf tip perked brightly inside the beam.
  - **F6:** Soft happy yawn stretching front paws slightly outward as sunbeam shrinks upward.
  - **F7:** Stands back up refreshed with crisp bright eyes and 2 tiny fading gold sparkles above bulb.
  - **F8:** Return cleanly to exact standing `idle` pose matching F1.
- **Build flags:** `--key magenta --mode grounded --no-fill-holes --match-idle-palette --durations 190,190,220,240,220,200,190,190 --loop 1 --name "Sunbeam Bask"`

#### `action_berry_vine` ("Berry Vine Reach") — Tier 1 | `4f → 8f` (One-Shot, magenta)
- **Sheet A (F1–F4):**
  - **F1:** Exact calm standing `idle` pose facing left.
  - **F2:** Curious glance up-left spotting a plump opaque blue-purple Oran berry hovering/growing high-left.
  - **F3:** Extends **1** crisp opaque dark-green vine gracefully up-left curling gently toward the berry.
  - **F4:** Vine wraps neatly around the berry and plucks it cleanly with a tiny opaque cream pop sparkle.
- **Sheet B (F5–F8):**
  - **F5:** Vine arcs berry smoothly down right in front of Bulbasaur's wide happy mouth.
  - **F6:** Big blissful bite! Cheeks puffed chewing with eyes crinkled shut, tiny berry crumbs popping out.
  - **F7:** Happy little hop retracting vine neatly back into bulb, wiping mouth with sweet smile.
  - **F8:** Return cleanly to exact standing `idle` pose matching F1.
- **Build flags:** `--key magenta --mode grounded --no-fill-holes --match-idle-palette --durations 190,180,190,180,190,240,190,190 --loop 1 --name "Berry Vine Reach"`

---

### Pikachu (#025)
- **Facing:** `right` | **Chroma Key:** green `#00FF00` | **Ref:** `pikachu_ref.png`
- **Palette Lock:** Bright matte canary yellow, crisp black ear tips, warm-red round cheeks, twin brown back stripes, iconic lightning-bolt tail with brown base, expressive dark eyes with white dot.

#### `action_thunderbolt` ("Thunderbolt") — Tier 1 | `4f → 8f` (`electric_shock`, One-Shot)
- **Interaction:** Keep `sound: "thunderbolt.wav"` and `electric_shock` in `character.json`; update `triggerFrame` to **`4`** (F5 discharge peak) and use `--mode single --airborne-frames 2,3,4,5 --airborne-lift-px 30`.
- **Sheet A (F1–F4):**
  - **F1:** Exact calm standing `idle` pose facing right.
  - **F2:** Anticipation crouch! Ears folded slightly back, cheeks brightening with tiny opaque bright-yellow static sparks.
  - **F3:** Spring leap upward-right! Body tucked mid-air gathering crisp opaque yellow jagged charge bolts around cheeks.
  - **F4:** High apex hover! Eyes fiercely determined/joyful, cheeks flaring with crackling opaque yellow-white arcs framing ears & tail.
- **Sheet B (F5–F8):**
  - **F5:** **Discharge peak (`triggerFrame: 4`):** Arms wide, bold stylized **100% opaque yellow/white lightning bolts** branching outward around Pikachu (full margin inside quadrant!).
  - **F6:** Recoil descent arching back happily as jagged bolts split into smaller crisp yellow sparks drifting outward.
  - **F7:** Grounded landing squash absorbing jump, ears wobbling forward, 3 small yellow static pips fading beside cheeks.
  - **F8:** Return cleanly to exact standing `idle` pose matching F1 height & baseline.
- **Build flags:** `--key green --mode single --airborne-frames 2,3,4,5 --airborne-lift-px 30 --trigger-frame 4 --no-fill-holes --match-idle-palette --durations 160,130,115,120,170,130,150,180 --loop 1 --name "Thunderbolt" --sound thunderbolt.wav`

#### `dance_thunderbolt` ("Thunderbolt Drop") — Tier 2 | `4f → 8f`
- **Sheet A (F1–F4):**
  - **F1:** Upbeat ready bounce facing right, paws raised near cheeks, bright smile.
  - **F2:** Ears perk high as 2 tiny opaque yellow sparks snap between red cheeks.
  - **F3:** Energetic upward hop throwing arms wide, compact opaque yellow lightning crown arching behind ears.
  - **F4:** Mid-air beat drop! Crisp zigzag opaque yellow bolt drops down beside right shoulder while Pikachu grins excitedly.
- **Sheet B (F5–F8):**
  - **F5:** Landing bounce on heels sending 2 tiny opaque spark puffs left/right off baseline.
  - **F6:** Groove sway left pumping fists, tiny yellow electric chevron flickering near tail tip.
  - **F7:** Groove sway right winking happily, last 2 crisp 4-point yellow sparkles fading.
  - **F8:** Grounded upbeat stance facing right matching F1.
- **Build flags:** `--key green --no-fill-holes --match-idle-palette --durations 120,115,115,120,120,115,120,140 --loop 0 --name "Thunderbolt Drop"`

#### `dance_quick_attack` ("Quick Attack Zig-Zag") — Tier 1 | `4f → 8f`
- **Sheet A (F1–F4):**
  - **F1:** Low sprinter crouch facing right, tail pointing sharply back, determined grin.
  - **F2:** Fast blur-free dash forward-right leaning low, crisp opaque pale-yellow/white motion streaks trailing tail.
  - **F3:** Sudden plant & tilt back leaning left, crisp opaque dust kick-up at front paws.
  - **F4:** High diagonal zig-zag spring hop right with ears pinned cleanly back, double speed chevrons behind.
- **Sheet B (F5–F8):**
  - **F5:** Mid-air snap twist looking left briefly with playful wink, tiny crisp yellow static trail.
  - **F6:** Sharp diagonal drop landing slightly forward-right on toes, tail whipping high for balance.
  - **F7:** Quick celebratory hip-hop bounce settling feet cleanly back onto baseline.
  - **F8:** Grounded alert stance facing right matching F1.
- **Build flags:** `--key green --no-fill-holes --match-idle-palette --durations 120,95,100,105,100,105,120,140 --loop 0 --name "Quick Attack Zig-Zag"`

#### `dance_tail_whip` ("Iron Tail Spin") — Tier 2 | `4f → 8f`
- **Sheet A (F1–F4):**
  - **F1:** Poised side glance facing right, lightning tail lifted sharply behind.
  - **F2:** Tail turns crisp **opaque metallic silver-white** with dark outline and 1 bright white glint sparkle.
  - **F3:** Mid-twirl leap sweeping the glowing silver tail upward in a bold opaque silver-cyan crescent arc.
  - **F4:** Full 180° peak spin slicing silver arc overhead with 2 crisp yellow/white 4-point sparkles.
- **Sheet B (F5–F8):**
  - **F5:** Follow-through spin turning back forward-right, silver arc thinning around tail base.
  - **F6:** Descending graceful hop, ears trailing slightly, tail transitioning back toward yellow.
  - **F7:** Confident landing pose hands on hips, wide happy grin, 2 tiny silver-gold sparks fading.
  - **F8:** Grounded poised stance facing right matching F1.
- **Build flags:** `--key green --no-fill-holes --match-idle-palette --durations 120,115,115,115,120,115,125,140 --loop 0 --name "Iron Tail Spin"`

#### `dance_electro_ball` ("Electro Ball Juggle") — Tier 2 | `4f → 8f`
- **Sheet A (F1–F4):**
  - **F1:** Playful bounce facing right, paws cupped beside chest charging.
  - **F2:** Tiny opaque bright-yellow crackling orb pops up above right paw.
  - **F3:** Orb swells slightly into crisp outlined yellow-white Electro Ball tossed smoothly across overhead arc.
  - **F4:** Pikachu hops catching/bouncing orb cleanly off left paw toward tail with tiny white-yellow sparks.
- **Sheet B (F5–F8):**
  - **F5:** Playful tail-bonk! Pikachu flips orb upward straight off its lightning-bolt tail tip, grinning wide.
  - **F6:** Orb reaches high center crest beaming 3 tiny crisp 4-point yellow sparkles.
  - **F7:** Pikachu catches orb gently in both paws absorbing it back into glowing red cheeks with happy giggle.
  - **F8:** Grounded upbeat stance facing right matching F1.
- **Build flags:** `--key green --no-fill-holes --match-idle-palette --durations 120,115,115,120,120,115,120,140 --loop 0 --name "Electro Ball Juggle"`

#### `dance_volt_tackle` ("Volt Tackle Groove") — Tier 1 | `4f → 8f`
- **Sheet A (F1–F4):**
  - **F1:** Intense eager crouch facing right, red cheeks snapping with tiny yellow sparks.
  - **F2:** Launch stride forward-right surrounded by a thin crisp opaque yellow-gold energy ribbon.
  - **F3:** Energetic shoulder-charge hop! Wrapped cleanly in bold opaque golden-yellow lightning aura ring with crisp dark edges.
  - **F4:** Mid-groove spin burst keeping full aura ring, tail blazing crisp white-yellow streaks.
- **Sheet B (F5–F8):**
  - **F5:** Impact brake stomp! Aura pops cleanly outward into 5 crisp jagged yellow bolts & tiny dust puffs.
  - **F6:** Happy recoil hop shaking sparks playfully off ears, huge victorious grin.
  - **F7:** Bouncy double-tap settle paws back squarely on baseline, cheeks fading gently.
  - **F8:** Grounded cheerful pose facing right matching F1.
- **Build flags:** `--key green --no-fill-holes --match-idle-palette --durations 120,105,105,105,125,115,125,140 --loop 0 --name "Volt Tackle Groove"`

#### `action_static_sneeze` ("Static Sneeze") — Tier 2 | `4f → 8f` (One-Shot)
- **Sheet A (F1–F4):**
  - **F1:** Exact calm standing `idle` pose facing right.
  - **F2:** Nose twitches! Eyes squint half-shut, head tilting slightly back inhaling slowly.
  - **F3:** Peak pre-sneeze! Head tilted high back, ears pulled tight, cheeks puffing with 2 tiny opaque yellow sparks.
  - **F4:** *"ACHOO!"* Head snaps sharply forward-right launching a compact opaque yellow zig-zag spark puff & 3 white stars cleanly ahead of nose.
- **Sheet B (F5–F8):**
  - **F5:** Comedic recoil hop back slightly, fur slightly poofed/spiky on top of head with 2 dangling zig-zag sparks.
  - **F6:** Blinking dazed-cute eyes rubbing nose sheepishly with tiny paw.
  - **F7:** Head shakes neat again, happy sheepish giggle with ears springing upright.
  - **F8:** Return cleanly to exact standing `idle` pose matching F1.
- **Build flags:** `--key green --mode grounded --no-fill-holes --match-idle-palette --durations 190,170,190,140,170,210,190,190 --loop 1 --name "Static Sneeze"`

#### `action_ketchup_bottle` ("Ketchup Bottle") — Tier 1 | `4f → 8f` (One-Shot)
- **Sheet A (F1–F4):**
  - **F1:** Exact calm standing `idle` pose facing right.
  - **F2:** Eyes sparkle happily hugging a plump opaque bright-red cartoon ketchup bottle with white cap & yellow label.
  - **F3:** Tilts bottle enthusiastically taking one cute playful lick/sip near cap, ears perked straight up in joy.
  - **F4:** Blissful starry-eyed delight! Hugging bottle tightly to cheek with 2 crisp opaque pink/gold hearts or sparkles.
- **Sheet B (F5–F8):**
  - **F5:** Gentle happy rocking bounce hugging bottle close, eyes curved shut grinning hugely.
  - **F6:** Satisfied sigh tilting bottle upright again neatly by its side.
  - **F7:** Sets bottle down/pops it away cleanly with 2 tiny opaque cream dust/star pips, smiling brightly.
  - **F8:** Return cleanly to exact standing `idle` pose matching F1.
- **Build flags:** `--key green --mode grounded --no-fill-holes --match-idle-palette --durations 190,190,220,240,220,190,190,190 --loop 1 --name "Ketchup Bottle"`

#### Optional: `walk` (`6f → 12f` Lateral Side-Profile Expansion)
- Use strict **lateral side-profile facing right** (zero 3/4 twist, matching `walk.webp`). Split into **3 sheets (F1–F4, F5–F8, F9–F12)** covering a full 2-step bouncy trot cycle:
  - **F1–F4:** Right-foot contact → down-cushion squash → passing (left knee lifted, ears dipping) → high push-off arc.
  - **F5–F8:** Opposite left-foot contact → down-cushion squash → passing (right knee lifted, tail bobbing high) → high push-off arc.
  - **F9–F12:** Smooth return transition bridging secondary ear/tail flop back seamlessly into F1 contact.

---

### Squirtle (#007)
- **Facing:** `left` | **Chroma Key:** green `#00FF00` | **Ref:** `squirtle_ref.png`
- **Palette Lock:** Matte sky-blue skin, warm-brown shell with pale cream rim & segmented belly, deep red-brown eyes, curled tail, crisp dark outlines.
- **VFX Rule:** ALL water jets, ribbons, splashes, and bubbles must be **100% OPAQUE cartoon pastel sky-blue and pure white** with crisp dark outlines — ZERO transparency.

#### `dance_water_gun` ("Water Gun Groove") — Tier 1 | `4f → 8f` (`force_clip`)
- **Interaction:** Keep `sound: "water_splash.wav"` and `force_clip` in `character.json`; update `triggerFrame` to **`4`** (F5 peak spray).
- **Sheet A (F1–F4):**
  - **F1:** Eager bouncy stance facing left, slight lean back, bright smile.
  - **F2:** Deep inhale puffing cheeks wide with 2 tiny opaque sky-blue droplets hovering near lips.
  - **F3:** Quick hop-turn squaring forward-left blasting a short opaque blue-white water jet (clean left margin!).
  - **F4:** Steady stream sweeping slightly upward with crisp white pressure rings around jet.
- **Sheet B (F5–F8):**
  - **F5:** **Trigger peak:** Jet arches crisply upward-left breaking into an exuberant spray of opaque blue droplets & 3 gold sparkles.
  - **F6:** Playful recoil bounce swaying backward happily as droplets rain cleanly beside feet.
  - **F7:** Cheerful splash-step stomping lightly in 2 tiny opaque blue splash pips.
  - **F8:** Grounded upbeat stance facing left matching F1.
- **Build flags:** `--key green --no-fill-holes --match-idle-palette --trigger-frame 4 --durations 120,120,115,120,130,120,120,140 --loop 0 --name "Water Gun Groove" --sound water_splash.wav`

#### `dance_bubble_pop` ("Bubble Pop") — Tier 2 | `4f → 8f`
- **VFX Rule:** Every bubble is **100% OPAQUE cartoon pastel sky-blue & pure white** with white crescent highlight — ZERO green bleed.
- **Sheet A (F1–F4):**
  - **F1:** Cheerful sway facing left, relaxed open smile.
  - **F2:** Puffed cheeks exhaling **2 small opaque sky-blue bubbles** floating cleanly up-left.
  - **F3:** Raises one hand waving gently as **3 medium opaque bubbles** drift higher in an arc.
  - **F4:** Playful jump pointing joyfully at the largest **opaque round bubble** overhead.
- **Sheet B (F5–F8):**
  - **F5:** Hand taps bubble! Crisp opaque starburst splash & pure white droplets pop outward with 3 yellow sparkles.
  - **F6:** Second tiny pop above tail as Squirtle giggles mid-hop swaying happily.
  - **F7:** Soft landing bounce clapping hands warmly while 2 tiny sparkle specks drift down.
  - **F8:** Grounded cheerful pose facing left matching F1.
- **Build flags:** `--key green --match-idle-palette --durations 125,120,120,125,115,120,125,140 --loop 0 --name "Bubble Pop"` *(omit `--no-fill-holes` for solid bubbles)*

#### `dance_rapid_spin` ("Rapid Spin") — Tier 1 | `4f → 8f`
- **Note:** Match idle scale cleanly (tune `--max-scale 0.96` if tucked shell frames push median height up).
- **Sheet A (F1–F4):**
  - **F1:** Grounded alert stance facing left, hands tucked up near chin ready to withdraw.
  - **F2:** Head & limbs half-tucked snugly into brown shell, tiny opaque sky-blue spin swooshes forming.
  - **F3:** Full tucked shell spinning horizontally counter-clockwise with **1** crisp opaque light-blue/white vortex ring.
  - **F4:** Shell tilted diagonally left-high spinning fast with **2** stacked crisp opaque water-blue speed rings.
- **Sheet B (F5–F8):**
  - **F5:** Shell tilted diagonally opposite angle (right-high) spinning briskly with crisp motion arcs & 2 tiny droplets.
  - **F6:** Shell settling upright slowing down, speed rings dissolving cleanly into small curved wisps.
  - **F7:** Joyful pop-out! Head & limbs spring wide open with closed-eye happy grin + 3 tiny yellow 4-point sparkles.
  - **F8:** Grounded bouncy settle facing left matching F1.
- **Build flags:** `--key green --no-fill-holes --match-idle-palette --max-scale 0.96 --durations 120,110,100,100,100,110,130,145 --loop 0 --name "Rapid Spin"`

#### `dance_aqua_tail` ("Aqua Tail Swish") — Tier 2 | `4f → 8f`
- **Sheet A (F1–F4):**
  - **F1:** Playful stance facing left glancing over shoulder at curled tail with tiny opaque blue water ring around tail.
  - **F2:** Pivots left raising tail wrapped tightly in crisp opaque sky-blue & white water swirl.
  - **F3:** Upward whip lifting a sweeping opaque water crescent arc cleanly behind shell (full margin inside quadrant!).
  - **F4:** Mid-twirl whipping the crisp water ribbon overhead into an S-curve with 3 flying blue droplets.
- **Sheet B (F5–F8):**
  - **F5:** Follow-through whip swinging water ribbon around toward left side with 3 tiny yellow 4-point sparkles.
  - **F6:** Ribbon narrows cleanly back down around curled tail tip as Squirtle hops gracefully.
  - **F7:** Happy grounded landing arms wide, small opaque droplets settling near tail.
  - **F8:** Grounded cheerful pose facing left matching F1.
- **Build flags:** `--key green --no-fill-holes --match-idle-palette --durations 120,115,115,115,120,115,125,140 --loop 0 --name "Aqua Tail Swish"`

#### `dance_hydro_pump` ("Hydro Pump Jet") — Tier 2 | `4f → 8f`
- **Framing Note:** Keep Squirtle ~55% of quadrant height so the entire left jet AND overhead fountain arch have generous pure `#00FF00` margin on every side (never clip edges like early v1/v2 drafts).
- **Sheet A (F1–F4):**
  - **F1:** Grounded leaning back slightly facing left, cheeks puffed huge inhaling, 2 tiny opaque droplets at mouth.
  - **F2:** Compact high-pressure opaque blue-white jet bursts **left** with **1** crisp white pressure ring (full green margin left of jet!).
  - **F3:** Jet intensifies with **2** crisp opaque white-blue pressure rings, Squirtle bracing feet firmly.
  - **F4:** Squirtle begins tilting chin happily upward while angling stream neatly into a compact rising arc.
- **Sheet B (F5–F8):**
  - **F5:** Joyful hop underneath a **compact overhead opaque water fountain arch** staying well inside top margin + 3 tiny yellow sparkles.
  - **F6:** Fountain splits into symmetrical crisp opaque blue rain droplets falling cleanly around shell.
  - **F7:** Cheerful wide-grin landing bounce shaking arms happily with small foot splash pips.
  - **F8:** Grounded poised stance facing left matching F1.
- **Build flags:** `--key green --no-fill-holes --match-idle-palette --durations 130,115,115,115,130,120,125,140 --loop 0 --name "Hydro Pump Jet"`

#### `action_shell_peek` ("Shell Peek") — Tier 2 | `4f → 8f` (One-Shot)
- **Sheet A (F1–F4):**
  - **F1:** Exact calm standing `idle` pose facing left.
  - **F2:** Shy little blink pulling arms close to belly, knees bending slightly.
  - **F3:** Tucks legs & arms neatly inside shell, eyes peeking slightly above cream rim.
  - **F4:** Completely tucked inside brown shell resting flat on baseline — dark cozy shell opening visible on left.
- **Sheet B (F5–F8):**
  - **F5:** Cute shy wiggle! Shell tilts slightly left with tiny white comic shake lines.
  - **F6:** Peeks top half of head cautiously out of left opening, wide curious red-brown eyes glancing left-up.
  - **F7:** Pops cheerfully halfway back out resting tiny hands on cream shell rim with relieved sweet smile.
  - **F8:** Stands back cleanly into exact standing `idle` pose matching F1 height & baseline.
- **Build flags:** `--key green --mode grounded --no-fill-holes --match-idle-palette --max-scale 0.92 --durations 190,170,180,240,180,230,200,190 --loop 1 --name "Shell Peek"`

#### `action_sunglasses_strut` ("Sunglasses Strut") — Tier 1 | `4f → 8f` (One-Shot)
- **Note:** Iconic pointed triangular matte charcoal/black Squirtle sunglasses with crisp white diagonal glint lines.
- **Sheet A (F1–F4):**
  - **F1:** Exact calm standing `idle` pose facing left, no sunglasses.
  - **F2:** Confident grin raising pointed black sunglasses smoothly with right hand.
  - **F3:** Slides sunglasses onto face cleanly with finger tap; **1** crisp yellow 4-point sparkle pops off lens corner.
  - **F4:** Strikes cool crossed-arms stance facing left, chin up slightly, **2** crisp yellow sparkles gleaming beside shades.
- **Sheet B (F5–F8):**
  - **F5:** Confident little side-step strut tilting head subtly with proud open smirk, tail bobbing high.
  - **F6:** Cheeky half-lower peek! Taps shades slightly down snout winking one red-brown eye with cheeky grin.
  - **F7:** Lifts sunglasses neatly off face waving them aside happily as sparkle fades.
  - **F8:** Returns cleanly to exact standing `idle` pose facing left matching F1.
- **Build flags:** `--key green --mode grounded --no-fill-holes --match-idle-palette --durations 190,180,180,230,210,220,180,190 --loop 1 --name "Sunglasses Strut"`

---

### Charmander (#004)
- **Facing:** `left` | **Chroma Key:** green `#00FF00` EXCEPT `dance_dragon_breath` uses **magenta `#FF00FF`** | **Ref:** `charmander_ref.png`
- **Palette Lock:** Matte orange-vermilion skin, pale cream belly and foot soles, bright teal-blue eyes, signature orange-yellow flame tip on tail, crisp dark outlines.
- **VFX Rule:** ALL flames, embers, Dragon Breath sparkles, and smoke rings must be **100% OPAQUE cartoon shapes with crisp dark outlines** — ZERO transparency.

#### `dance_flamethrower` ("Flamethrower Riff") — Tier 1 | `4f → 8f` (`force_clip`)
- **Interaction:** Keep `force_clip` in `character.json` and update `triggerFrame` to **`4`** (F5 flame peak).
- **Sheet A (F1–F4):**
  - **F1:** Eager bouncy stance facing left, slight backward lean, tail flame steady.
  - **F2:** Deep inhale puffing cheeks wide, hands slightly curled near chest, tail flame flaring slightly larger.
  - **F3:** Short joyful roar exhaling a small crisp opaque orange-yellow flame puff left.
  - **F4:** Full compact stylized **opaque orange-yellow flame jet** directed forward-left (generous green margin!).
- **Sheet B (F5–F8):**
  - **F5:** **Trigger peak:** Charmander hops playfully lifting snout slightly upward waving the flame ribbon into a neat curling plume + 3 opaque yellow sparks.
  - **F6:** Flame stream breaks cleanly into 3 crisp floating opaque yellow-orange ember puffs.
  - **F7:** Lands smoothly with proud hands-on-hips grin as 2 tiny ember specks fade.
  - **F8:** Grounded upbeat stance facing left matching F1.
- **Build flags:** `--key green --no-fill-holes --match-idle-palette --trigger-frame 4 --durations 120,120,115,120,130,120,120,140 --loop 0 --name "Flamethrower Riff"`

#### `dance_flame_charge` ("Flame Charge Dash") — Tier 1 | `4f → 8f`
- **Sheet A (F1–F4):**
  - **F1:** Low sprinter crouch facing left, hands clenched eagerly, tiny opaque orange flame wisps at feet.
  - **F2:** Explosive forward-left lunge step, crisp opaque orange-yellow flame ribbon trailing cleanly behind tail.
  - **F3:** Mid-stride bounding trot arms pumping, blazing flame tip curling longer upward.
  - **F4:** Joyful rising spin-hop facing front-left with compact swirling opaque fire ring forming around waist.
- **Sheet B (F5–F8):**
  - **F5:** Peak mid-air dash spin wrapped cleanly in full crisp opaque orange-yellow speed ring + 2 yellow sparkles.
  - **F6:** Snappy descent braking heels down toward baseline, flame ring peeling cleanly away into small wisps.
  - **F7:** Proud pumped-fists landing bounce smiling hugely, 3 tiny opaque amber sparks fading beside feet.
  - **F8:** Grounded energetic stance facing left matching F1.
- **Build flags:** `--key green --no-fill-holes --match-idle-palette --durations 120,105,105,110,110,115,125,140 --loop 0 --name "Flame Charge Dash"`

#### `dance_tail_flare` ("Tail-Flame Flare") — Tier 2 | `4f → 8f`
- **Sheet A (F1–F4):**
  - **F1:** Grounded playful stance facing left peeking back over shoulder at tail tip.
  - **F2:** Gently fans tail tip with happy grin; flame swells brighter into a crisp rounded yellow-orange bulb.
  - **F3:** Wags tail enthusiastically upward launching a compact curved opaque orange flame ribbon arc.
  - **F4:** Flame blooms dramatically into a bright opaque golden starburst ring behind tail tip.
- **Sheet B (F5–F8):**
  - **F5:** Joyful little side-hop bounce showing cream foot pads as **4 crisp outlined yellow 4-point sparkles** pop around tail.
  - **F6:** Soft landing clap happily watching fading ember motes flutter beside tail.
  - **F7:** Tail swishes smoothly back to center with cheerful rhythmic bounce.
  - **F8:** Grounded smiling stance facing left matching F1.
- **Build flags:** `--key green --no-fill-holes --match-idle-palette --durations 125,120,120,125,125,120,120,140 --loop 0 --name "Tail-Flame Flare"`

#### `dance_fire_spin` ("Fire Spin Swirl") — Tier 1 | `4f → 8f`
- **Sheet A (F1–F4):**
  - **F1:** Grounded pose facing left beginning graceful twirl, arms out, tiny opaque orange flame wisp curling around ankles.
  - **F2:** Pivoting front-left as flame ribbon rises into a crisp opaque spiral ring orbiting knees.
  - **F3:** Full mid-twirl spinning briskly with bold opaque golden-orange fire spiral circling cleanly around waist.
  - **F4:** Hopping lightly mid-spin turning tail right-side forward, spiral rising higher with 2 crisp outlined sparkles.
- **Sheet B (F5–F8):**
  - **F5:** Peak celebratory twirl! Spiral opens cleanly with 4 opaque yellow-orange ember confetti flakes spinning outward.
  - **F6:** Descending graceful spin returning face left, flame ribbon shrinking smoothly into loose sparks.
  - **F7:** Cute little bow/curtsy pose facing left with wide happy grin as ember confetti drifts past.
  - **F8:** Grounded cheerful settle facing left matching F1.
- **Build flags:** `--key green --no-fill-holes --match-idle-palette --durations 120,115,115,115,120,115,125,140 --loop 0 --name "Fire Spin Swirl"`

#### `dance_dragon_breath` ("Dragon Breath Jam") — Tier 2 | `4f → 8f` (**MAGENTA `#FF00FF`**)
- **Important:** Use **solid pure magenta `#FF00FF`** background so **mint-green, seafoam-teal, and golden-yellow** Dragon Breath sparkles survive cleanly!
- **Sheet A (F1–F4):**
  - **F1:** Grooving stance facing left, knees slightly bent, cheeks puffed with 2 tiny opaque mint-green sparkle dots at lips.
  - **F2:** Slight bounce forward-left exhaling a compact stylized wave of **100% opaque mint-green, teal, and gold ribbons**.
  - **F3:** Rock-star hop angling the crisp opaque mint-teal & gold sparkle stream higher upward-left (clean magenta margin!).
  - **F4:** Peak burst! Stream blossoms into 5 crisp outlined mint-teal & gold 4-point cartoon stars above-left.
- **Sheet B (F5–F8):**
  - **F5:** Mid-groove sway grinning wide as mint-gold stars twinkle slightly further outward.
  - **F6:** Cute playful spin-tap tapping right heel while tail flame flares slightly brighter behind.
  - **F7:** Confident rock-star landing pose arms flung wide, huge smile, 2 final gold sparkles fading.
  - **F8:** Grounded happy stance facing left matching F1.
- **Build flags:** `--key magenta --no-fill-holes --match-idle-palette --durations 125,120,120,125,125,120,120,140 --loop 0 --name "Dragon Breath Jam"`

#### `action_smoke_cough` ("Smoke Cough") — Tier 2 | `4f → 8f` (One-Shot)
- **VFX Rule:** Smoke puffs & rings MUST be **100% OPAQUE cartoon light-grey and pure white with crisp dark outlines** — ZERO transparency, ZERO green bleed.
- **Sheet A (F1–F4):**
  - **F1:** Exact calm standing `idle` pose facing left.
  - **F2:** Relaxed sleepy mini-yawn, eyes blinking shut briefly, tail steady.
  - **F3:** Sudden cute throat tickle! Eyes squint tight, hand hovering near chest leaning forward slightly.
  - **F4:** *"COUGH!"* Tiny comic hiccup puffing out **1 neat 100% opaque light-grey cartoon smoke ring** floating ahead-left.
- **Sheet B (F5–F8):**
  - **F5:** Smoke ring drifts upward slightly wider while Charmander blinks surprised looking at it.
  - **F6:** Sheepish wave raising one stubby hand awkwardly fanning the smoke ring away.
  - **F7:** Smoke ring breaks into 2 tiny opaque white-grey puff dots popping away; cute embarrassed grin.
  - **F8:** Return cleanly to exact standing `idle` pose facing left matching F1.
- **Build flags:** `--key green --mode grounded --no-fill-holes --match-idle-palette --durations 190,190,180,170,190,210,190,190 --loop 1 --name "Smoke Cough"`

#### `action_campfire_marshmallow` ("Campfire Marshmallow") — Tier 1 | `4f → 8f` (One-Shot)
- **Sheet A (F1–F4):**
  - **F1:** Exact calm standing `idle` pose facing left.
  - **F2:** Eyes light up spotting/holding a small wooden twig tipped with **1 plump opaque white marshmallow**.
  - **F3:** Curls orange tail forward neatly around its side placing tail flame cleanly beside its knees.
  - **F4:** Cozily holds the marshmallow on the twig over its own tail flame, happy eager anticipation grin.
- **Sheet B (F5–F8):**
  - **F5:** Marshmallow turns cute **golden-brown toasted** with 2 tiny opaque warm-yellow glow sparkles.
  - **F6:** Gently puffs cheeks blowing softly to cool toasted marshmallow, eyes squinting cutely.
  - **F7:** Big blissful bite! Cheeks puffed happily chewing with eyes curved shut & 2 tiny opaque cream crumbs.
  - **F8:** Satisfied cozy smile returning cleanly to exact standing `idle` pose facing left matching F1.
- **Build flags:** `--key green --mode grounded --no-fill-holes --match-idle-palette --durations 190,190,200,230,220,200,220,190 --loop 1 --name "Campfire Marshmallow"`

---

### Tier 3 — Optional Targeted `12f` Polish (Alolan Vulpix & Spring Deerling)

#### Alolan Vulpix (#037, facing `right`, green `#00FF00`, `vulpix_ref.png`)
- **`action_icy_breeze` (`10f → 12f`, `wind_gust`):** Add 2 extra in-between wind-up & follow-through frames around the breeze blast (Sheet C: extra icy-blue swirl curl + gentle ear/tail settle back to exact `idle`, keeping `sound: "icy_breeze.wav"` and `triggerFrame` synced to the peak gust frame). Keep pure matte snow-white fur, pastel ice-blue ear tips/tail curls, and crisp opaque ice-blue/white snow gusts.
- **`action_mousing_dive` (`9f → 12f`):** Insert 3 smoother dive frames: *sniff-perk* → *high parabolic pounce arc* → *tucked tail wag peeking from crisp opaque white snow puff* → *shake-out recovery*, eliminating abrupt snaps between crouch and burrowed tail.

#### Spring Deerling (#585, facing `right`, green `#00FF00`, `deerling_ref.png`)
- **`dance_bounce` (`7f → 12f`):** Expand the 7-frame bounce into a full 2-beat 12-frame loop (`Sheet A–C`) matching Deerling's other `16f` dances: soft crouch squash → spring lift-off with head flower bouncing slightly late → peak float with long legs tucked gracefully → front-hoof cushion landing → ear & flower follow-through bob → second lower happy rebound → smooth return to F1.
