# Pokémon `drag` & `fall` Animation Audit & Prompt Library (`12f`)

Post-`v1.6.4` audit and ready-to-use Gemini Web prompt pack for adding the missing **`drag`** and **`fall`** core states across the **8 shipped Pokémon packs**: **Bulbasaur (#001)**, **Charmander (#004)**, **Squirtle (#007)**, **Pikachu (#025)**, **Eevee (#133)**, **Snorlax (#143)**, **Alolan Vulpix (#037)**, and **Spring Deerling (#585)**.

---

## 1. Post-`v1.6.4` Audit: Missing `drag` & `fall` Animations

| Pack | Dex | Facing | Chroma Key | `drag` | `fall` | Other `<12f` Clips |
| --- | --- | --- | --- | --- | --- | --- |
| **Bulbasaur** | #001 | `left` | **magenta `#FF00FF`** | **MISSING** | **MISSING** | None (all 17 clips `12–16f`) |
| **Charmander** | #004 | `left` | green `#00FF00` | **MISSING** | **MISSING** | None (all 17 clips `12–16f`) |
| **Squirtle** | #007 | `left` | green `#00FF00` | **MISSING** | **MISSING** | None (all 17 clips `12–16f`) |
| **Pikachu** | #025 | `right` | green `#00FF00` | **MISSING** | **MISSING** | None (all 18 clips `12–16f`) |
| **Eevee** | #133 | `right` | green `#00FF00` | **MISSING** | **MISSING** | None (all 17 clips `12–16f`) |
| **Snorlax** | #143 | `right` | green `#00FF00` | **MISSING** | **MISSING** | None (all 17 clips `12–16f`) |
| **Alolan Vulpix** | #037 | `right` | **magenta `#FF00FF`** | `8f` *(optional → `12f`)* | **MISSING** *(falls back to `drag`)* | `sit` (`5f`), `walk` (`9f`), `sleep` (`9f`) |
| **Spring Deerling** | #585 | `right` | green `#00FF00` | `8f` *(optional → `12f`)* | **MISSING** *(falls back to `drag`)* | None (other 19 clips `12–17f`) |

**Summary:**
- **Required new clips:** **6 missing `drag` clips + 8 missing `fall` clips = 14 new clips** (`42` 2×2 sheets at `12f`, or `28` sheets at `8f`).
- **Optional polish:** upgrade `vulpix/drag` (`8f → 12f`), `deerling/drag` (`8f → 12f`), `vulpix/walk` (`9f → 12f`), and `vulpix/sleep` (`9f → 12f`).

*(Note: When a pack lacks `fall.webp`, DeskDancer falls back to `drag.webp`; when it lacks both `drag.webp` and `fall.webp`, it falls back to `idle.webp` with built-in sway.)*

---

## 2. Drive Folder Layout, Master Prompt Header & Build Commands

### Drive Folder Layout (Matches `build_move_clip.py` Batch Automation)

Upload your generated 1:1 2×2 sprite sheets using this exact structure:

```text
<drive_root>/
  <slug>/
    12f/
      drag_sheetA.jpg   # F1–F4 (missing on bulbasaur, charmander, squirtle, pikachu, eevee, snorlax; optional on vulpix, deerling)
      drag_sheetB.jpg   # F5–F8
      drag_sheetC.jpg   # F9–F12
      fall_sheetA.jpg   # F1–F4 (missing on ALL 8 Pokémon packs)
      fall_sheetB.jpg   # F5–F8
      fall_sheetC.jpg   # F9–F12
```

### Canonical Reference Image

Extract frame 0 of `characters/<slug>/idle.webp` (e.g. via Pillow: `Image.open('characters/<slug>/idle.webp').save('<slug>_ref.png')`) and attach `<slug>_ref.png` for **Sheet A**. For **Sheet B**, attach **both** `<slug>_ref.png` **and** Sheet A. For **Sheet C**, attach `<slug>_ref.png` **and** Sheet B.

### Copy-Pasteable Master Airborne Loop Header (Prepend to Every Sheet Prompt)

```text
Generate ONE 1:1 2x2 sprite sheet PNG/JPG (4 frames in 2x2 grid:
top-left = F[start], top-right = F[start+1],
bottom-left = F[start+2], bottom-right = F[start+3]).

REFERENCE LOCK:
- Match the attached canonical idle reference EXACTLY: flat matte finish,
  cool-neutral diffuse ambient shading, exact colors, exact body proportions,
  exact silhouette, and crisp dark outlines.
- If Sheet A or Sheet B is also attached, continue directly from the previous
  sheet's last frame and match its exact scale, outline thickness, and palette.
- Strictly NO glossy highlights, NO specular shine spots, NO warm yellow/orange
  lighting cast on body, NO heavy anime cel-shading.

AIRBORNE LOOP RULES (CRITICAL):
- Solid flat uniform pure chroma [KEY_NAME] ([KEY_HEX]) background covering the
  entire image.
- NO grid lines, NO borders, NO panel dividers, NO numbers, NO text, NO cast
  floor shadows, NO ground plane.
- Strictly NO hands, NO mouse cursors, NO strings, NO hooks, NO ropes, NO
  harnesses, and NO claws holding the character — DeskDancer draws the real
  cursor on top of the suspended pose.
- Character faces [FACING] in all frames, suspended cleanly in mid-air near
  the center of EACH quadrant (~55-65% height) with generous pure [KEY_HEX]
  margin so ears, tails, limbs, and wind streaks never cross quadrant midlines
  (x=50%, y=50%) or outer edges.
- All VFX (wind streaks, embers, sparkles, petals, sweat drops) must be 100%
  OPAQUE cartoon shapes with crisp dark outlines — ZERO transparency.
- F12 flows seamlessly back into F1 as a continuous loop.
```

### Standard `tools/build_move_clip.py` Conversion Commands

*(Do NOT pass `--name` for core states `drag` or `fall`.)*

```bash
# 12-frame drag loop (gentle suspended sway, 135 ms/frame = 1.62 s)
python tools/build_move_clip.py <slug> drag \
  <slug>/12f/drag_sheetA.jpg <slug>/12f/drag_sheetB.jpg <slug>/12f/drag_sheetC.jpg \
  --key <green|magenta> --mode grounded --durations 135 --loop 0 \
  --no-fill-holes --match-idle-palette --update-json --qa-strip qa/<slug>_drag.png

# 12-frame fall loop (readable cartoon flutter, 135 ms/frame = 1.62 s)
python tools/build_move_clip.py <slug> fall \
  <slug>/12f/fall_sheetA.jpg <slug>/12f/fall_sheetB.jpg <slug>/12f/fall_sheetC.jpg \
  --key <green|magenta> --mode grounded --durations 135 --loop 0 \
  --no-fill-holes --match-idle-palette --update-json --qa-strip qa/<slug>_fall.png
```

---

## 3. Complete Per-Pokémon `12f` Prompts (14 Missing Clips + Optional Polish)

### Bulbasaur (#001) — Facing `left` | Key: **magenta `#FF00FF`**
*Palette lock: mint-teal skin with darker teal-blue spots, bright forest-green bulb with distinct layered leaves, vivid crimson-red eyes with white dot.*

#### `drag` (MISSING — `12f` seamless dangling loop)
- **Sheet A (F1–F4):**
  - **F1:** Suspended upright-center facing left, surprised wide crimson eyes, body hanging gently as if lifted by top bulb, all 4 stubby legs dangling slightly inward.
  - **F2:** Body swings slightly left (~8° tilt), hind legs kicking lightly down-right, tiny cute "o" mouth.
  - **F3:** Peak left pendulum swing (~12° tilt), front paws paddling outward in air, bulb leaf tips lagging right.
  - **F4:** Swing reverses toward center, eyes blinking nervously cute, back paws tucking slightly.
- **Sheet B (F5–F8):**
  - **F5:** Passes neutral vertical center facing left, legs extended down, cheeks slightly puffed.
  - **F6:** Body swings slightly right (~8° tilt), front paws kicking gently left, bulb tilting subtly.
  - **F7:** Peak right pendulum swing (~12° tilt), all 4 legs paddling playfully, wide startled smile.
  - **F8:** Swing eases back toward center, bulb leaves bouncing late, eyes softening slightly.
- **Sheet C (F9–F12):**
  - **F9:** Passing center with cute curious head tilt glancing slightly down-left.
  - **F10:** Tiny secondary left wobble, one front paw waving softly, tiny shy grin.
  - **F11:** Gentle settle toward upright, legs hanging relaxed, leaf tips settling.
  - **F12:** Nearly matching F1 vertical suspended pose facing left so `F12 → F1` loops seamlessly.

#### `fall` (MISSING — `12f` rapid startled airborne drop)
- **Sheet A (F1–F4):**
  - **F1:** Falling straight down facing left, eyes wide open startled, all 4 legs splayed downward-outward, bulb leaves streaming sharply upward.
  - **F2:** Tiny upward wind-puff lifts legs slightly wider; 2 crisp opaque pale-white wind streaks beside cheeks.
  - **F3:** Front paws kick frantically upward-left, hind legs stretching down, mouth open in cute gasp.
  - **F4:** Opposite kick: hind paws tucking up slightly as 2 tiny opaque bright-green leaf specks trail upward off bulb.
- **Sheet B (F5–F8):**
  - **F5:** Body pitches slightly nose-down left, bulb leaves fluttering high like a tiny parachute.
  - **F6:** Rapid leg-paddle mid-drop, crisp opaque white upward speed lines framing shoulders.
  - **F7:** Pitches slightly back right balancing air resistance, determined wide eyes, cheeks puffed.
  - **F8:** High-lift flutter peak with tiny opaque green/cream leaf speck rising past bulb.
- **Sheet C (F9–F12):**
  - **F9:** Recovers level facing left, all 4 legs paddling evenly underneath.
  - **F10:** Fast opposite paw scramble, bulb leaves rippling crisply upward.
  - **F11:** Slight upward wind drag puff under belly, eyes squinting bravely.
  - **F12:** Opens back smoothly into F1 wide startled pose for a seamless fast fall loop.

---

### Charmander (#004) — Facing `left` | Key: **green `#00FF00`**
*Palette lock: matte orange-vermilion skin, pale cream belly and foot soles, bright teal-blue eyes, steady bright orange-yellow flame tip on tail.*

#### `drag` (MISSING — `12f` seamless dangling loop)
- **Sheet A (F1–F4):**
  - **F1:** Suspended upright-center facing left, stubby arms out for balance, legs dangling lightly, wide surprised teal-blue eyes, tail flame flickering upright.
  - **F2:** Body sways gently left (~8° tilt), legs paddling alternately, tail curving slightly right trailing swing.
  - **F3:** Peak left swing (~12° tilt), arms lifted higher, small startled open smile, tail flame flaring slightly larger.
  - **F4:** Reversing back toward center, feet kicking lightly together, tail lagging behind.
- **Sheet B (F5–F8):**
  - **F5:** Passes vertical center facing left, quick cute blink, flame steady upright.
  - **F6:** Sways gently right (~8° tilt), arms reaching out left for balance, left foot kicking forward.
  - **F7:** Peak right swing (~12° tilt), surprised cute grin, tail curling smoothly up-left with crisp orange-yellow flame.
  - **F8:** Swings back toward center, right foot dangling lower, arms lowering.
- **Sheet C (F9–F12):**
  - **F9:** Passes center glancing down-left curiously at dangling feet.
  - **F10:** Slight playful left sway, cute embarrassed sheepish smile, tiny tail bob.
  - **F11:** Eases upright center facing left, arms relaxing outward, flame calm.
  - **F12:** Nearly matching F1 vertical suspended pose so `F12 → F1` loops smoothly.

#### `fall` (MISSING — `12f` rapid comet-tail drop)
- **Sheet A (F1–F4):**
  - **F1:** Falling facing left, both arms flung high fluttering, feet kicking lightly, startled open mouth, long tail streaming straight upward with bright opaque orange-yellow comet flame.
  - **F2:** Legs kick rapidly opposite direction, 1 tiny opaque orange ember speck detaches upward from flame tip.
  - **F3:** Arms windmill up-and-out frantically, crisp opaque white upward speed streaks framing torso.
  - **F4:** Slight nose-down tilt left, tail flame stretching tall upward shedding 2 tiny opaque yellow sparks.
- **Sheet B (F5–F8):**
  - **F5:** Mid-drop recoil arching slightly right, wide startled teal eyes, arms wide.
  - **F6:** Opposite frantic leg pedal, tail flame whipping crisply sideways-up.
  - **F7:** Determined tiny squint inhaling cheeks, feet tucked slightly together against wind.
  - **F8:** Burst flutter! Arms wave high, 2 crisp opaque orange-yellow ember specks rise cleanly above flame.
- **Sheet C (F9–F12):**
  - **F9:** Levels out facing left, rapid alternate arm wave, crisp white wind lines alongside head.
  - **F10:** Feet splay wide again catching air, tail tip glowing brightly upright.
  - **F11:** Slight left wobble smoothing straight downward.
  - **F12:** Transitions cleanly back into F1 arms-high startled fall pose.

---

### Squirtle (#007) — Facing `left` | Key: **green `#00FF00`**
*Palette lock: matte sky-blue skin, warm-brown shell with pale cream rim & segmented belly, deep red-brown eyes, curled tail.*

#### `drag` (MISSING — `12f` seamless dangling loop)
- **Sheet A (F1–F4):**
  - **F1:** Suspended upright-center facing left (as if held gently by top of shell — NO hand drawn!), arms & legs dangling slightly out, wide curious red-brown eyes.
  - **F2:** Body sways gently left (~8° tilt), little arms & legs paddling playfully, curled tail wagging right.
  - **F3:** Peak left swing (~12° tilt), happy startled open grin, feet kicking alternately.
  - **F4:** Reversing back toward center, quick blink, tail catching up behind shell.
- **Sheet B (F5–F8):**
  - **F5:** Passes vertical center facing left, arms held out wide, cute "o" mouth.
  - **F6:** Sways gently right (~8° tilt), feet kicking forward-left, shell angled subtly.
  - **F7:** Peak right swing (~12° tilt), playful flailing arms, curled tail bobbing up.
  - **F8:** Easing smoothly back toward center, happy smile widening slightly.
- **Sheet C (F9–F12):**
  - **F9:** Passing center looking briefly down-left at dangling toes.
  - **F10:** Small gentle left bob, paws tucking slightly closer to cream belly.
  - **F11:** Returning upright center facing left, tail un-lagging neatly.
  - **F12:** Nearly matching F1 vertical suspended pose so `F12 → F1` loops seamlessly.

#### `fall` (MISSING — `12f` rapid windmilling drop)
- **Sheet A (F1–F4):**
  - **F1:** Falling facing left, both arms windmilling wide overhead, wobbling shell tilted slightly, surprised red-brown eyes, 1 crisp opaque sky-blue cartoon sweat-drop popping near temple.
  - **F2:** Arms rotate higher inward, legs kicking briskly in air, crisp opaque white upward wind streaks.
  - **F3:** Arms swing wide outward again, tail flipped high behind shell, cute open gasp.
  - **F4:** Slight tilt forward-left trying to balance, 2 crisp opaque white-blue speed lines rising beside shell.
- **Sheet B (F5–F8):**
  - **F5:** Mid-drop wobble tipping slightly right, legs kicking alternate bicycle motion.
  - **F6:** Briefly pulls arms tight near cream belly bracing against wind, eyes squinted shut cutely.
  - **F7:** Springs arms back wide windmilling fast, 1 tiny opaque sky-blue sweat-drop popping up-right.
  - **F8:** Determined wide-eyed focus flapping arms upward for lift.
- **Sheet C (F9–F12):**
  - **F9:** Shell levels upright facing left, feet pedaling quickly downward.
  - **F10:** Windmill stroke swinging arms forward-up, curled tail wobbling high.
  - **F11:** Crisp white wind lines framing shoulders as legs splay cleanly.
  - **F12:** Smoothly connects back into F1 windmilling startled drop pose.

---

### Pikachu (#025) — Facing `right` | Key: **green `#00FF00`**
*Palette lock: bright matte canary yellow, crisp black ear tips, warm-red round cheeks, twin brown back stripes, iconic lightning-bolt tail with brown base.*

#### `drag` (MISSING — `12f` seamless dangling loop)
- **Sheet A (F1–F4):**
  - **F1:** Suspended upright-center facing right, long ears flopping gently back, paws dangling loosely, cute surprised eyes & small "o" mouth.
  - **F2:** Body sways gently right (~8° tilt), little feet paddling alternately, lightning tail swinging left.
  - **F3:** Peak right swing (~12° tilt), arms lifted slightly out, ears trailing cleanly behind, playful surprised grin.
  - **F4:** Swinging back toward center, quick nervous-cute blink, tail lagging behind.
- **Sheet B (F5–F8):**
  - **F5:** Passes vertical center facing right, cheeks calm red, paws tucked lightly.
  - **F6:** Sways gently left (~8° tilt), feet kicking forward-right, ears tilting back-right.
  - **F7:** Peak left swing (~12° tilt), arms splayed playfully, tail bobbing high right.
  - **F8:** Reversing back toward center, happy mischievous smile peeking out.
- **Sheet C (F9–F12):**
  - **F9:** Passing center glancing briefly down-right curiously.
  - **F10:** Soft secondary right bob, ears bouncing slightly taller.
  - **F11:** Easing upright center facing right, paws relaxing neatly.
  - **F12:** Nearly matching F1 vertical suspended pose so `F12 → F1` loops seamlessly.

#### `fall` (MISSING — `12f` rapid ears-streaming drop)
- **Sheet A (F1–F4):**
  - **F1:** Falling facing right, arms splayed wide, long black-tipped ears streaming straight upward, feet kicking lightly, tail flicked high with 2 tiny opaque bright-yellow static sparks.
  - **F2:** Rapid alternating foot kick, crisp opaque white upward speed lines beside cheeks.
  - **F3:** Arms flutter higher overhead, cute wide startled mouth, tail snapping subtly upward.
  - **F4:** Slight nose-down tilt right, red cheeks flashing 1 tiny opaque yellow static zig-zag pip.
- **Sheet B (F5–F8):**
  - **F5:** Mid-drop wobble leaning left, ears rippling crisply straight up in wind.
  - **F6:** Eyes squint determinedly, paws reaching briefly inward bracing against air rush.
  - **F7:** Paws spring back wide open, tail waving high with 2 fresh tiny opaque yellow static pips.
  - **F8:** Joyful-startled open grin paddling both feet rapidly underneath.
- **Sheet C (F9–F12):**
  - **F9:** Levels upright facing right, ears pinned sharply high, crisp upward wind streaks.
  - **F10:** Fast opposite arm flutter, tail swinging cleanly behind back.
  - **F11:** Slight gentle wobble smoothing downward.
  - **F12:** Flows cleanly back into F1 arms-splayed spark-trail drop pose.

---

### Eevee (#133) — Facing `right` | Key: **green `#00FF00`**
*Palette lock: warm medium-brown fur, fluffy cream neck ruff and bushy cream-tipped tail, large dark-brown eyes with white dot, long pointed ears with dark-brown inner shade.*

#### `drag` (MISSING — `12f` seamless scruff-dangle loop)
- **Sheet A (F1–F4):**
  - **F1:** Scruff-suspended upright-center facing right (NO hand drawn!), fluffy cream neck ruff puffed around chin, long ears back, all 4 slender paws dangling loosely, big surprised dark-brown eyes.
  - **F2:** Body sways gently right (~8° tilt), paws paddling playfully, bushy cream-tipped tail swinging left.
  - **F3:** Peak right swing (~12° tilt), front paws lifted higher, cute startled "o" mouth, ruff rippling.
  - **F4:** Swings back toward center, quick adorable blink, ears lagging behind.
- **Sheet B (F5–F8):**
  - **F5:** Passes vertical center facing right, hind paws kicking lightly.
  - **F6:** Sways gently left (~8° tilt), tail curving upward trailing body.
  - **F7:** Peak left swing (~12° tilt), paws splayed playfully, happy startled grin.
  - **F8:** Easing back toward center, ears gently un-pinning slightly.
- **Sheet C (F9–F12):**
  - **F9:** Passing center glancing down-right curiously at dangling paws.
  - **F10:** Small gentle right wobble, bushy tail bobbing warmly.
  - **F11:** Returning upright center facing right, neck ruff settling neatly.
  - **F12:** Nearly matching F1 vertical suspended pose so `F12 → F1` loops smoothly.

#### `fall` (MISSING — `12f` rapid tail-parachute drop)
- **Sheet A (F1–F4):**
  - **F1:** Falling facing right, startled wide eyes, long ears streaming straight upward, all 4 paws flailing downward-outward, bushy cream-tipped tail flaring wide overhead like a fluffy parachute.
  - **F2:** Rapid alternating paw scramble, crisp opaque white upward wind streaks framing ruff.
  - **F3:** Cream neck ruff puffs slightly higher around cheeks, cute open startled gasp.
  - **F4:** Slight nose-down pitch right, bushy tail whipping gracefully upward behind shoulders.
- **Sheet B (F5–F8):**
  - **F5:** Pitches gently left catching air, ears rippling sharply upright.
  - **F6:** Tucks front paws close briefly with eyes squinted tight against wind.
  - **F7:** Springs all 4 paws wide again, bushy tail flaring full & fluffy overhead with 2 tiny opaque white air wisps.
  - **F8:** Cute determined blink paddling hind paws briskly underneath.
- **Sheet C (F9–F12):**
  - **F9:** Levels upright facing right, ears pinned high, crisp upward wind lines.
  - **F10:** Playful alternating front-paw flutter, tail bobbing high behind.
  - **F11:** Slight steady drop wobble preparing loop seam.
  - **F12:** Smoothly connects back into F1 wide parachute-tail drop pose.

---

### Snorlax (#143) — Facing `right` | Key: **green `#00FF00`**
*Palette lock: deep teal-blue fur, pale cream face/belly/foot soles, closed happy curved eyes (optional surprised dots in `fall`), two tiny bottom fangs when open-mouthed, tiny rounded ears, heavy wide pear silhouette.*

#### `drag` (MISSING — `12f` comical heavy dead-weight dangle)
- **Sheet A (F1–F4):**
  - **F1:** Heavy comical dead-weight dangle facing right (NO hand drawn!), stubby arms hanging slightly wide, cream belly stretching subtly downward, peaceful sleepy unbothered smile.
  - **F2:** Slow heavy pendulum sway right (~6° tilt), left foot wiggling lazily.
  - **F3:** Peak right sway (~9° tilt), arms flopping slightly out, tiny sleepy yawn beginning.
  - **F4:** Slow heavy swing back toward center, mouth relaxing closed again.
- **Sheet B (F5–F8):**
  - **F5:** Passes vertical center facing right, completely unbothered cozy expression, tiny right toe wiggle.
  - **F6:** Slow heavy sway left (~6° tilt), big cream belly shifting heavily left.
  - **F7:** Peak left sway (~9° tilt), tiny eyes peeking half-open curiously, stubby arms trailing.
  - **F8:** Swinging slowly back toward center, eyes curving peacefully shut again.
- **Sheet C (F9–F12):**
  - **F9:** Passes center with gentle happy belly jiggle.
  - **F10:** Tiny lazy right bob, ears flopping subtly.
  - **F11:** Settles smoothly toward upright center facing right.
  - **F12:** Nearly matching F1 heavy vertical dangle pose so `F12 → F1` loops seamlessly.

#### `fall` (MISSING — `12f` comical starfish belly drop)
- **Sheet A (F1–F4):**
  - **F1:** Comical tilted starfish drop facing right, tiny arms & stubby legs splayed wide, surprised wide-open mouth showing two tiny bottom fangs, crisp opaque white upward wind streaks around tiny ears.
  - **F2:** Tiny arms flap frantically upward, feet paddling awkwardly fast, belly wobbling slightly.
  - **F3:** Slight roll leaning forward-right, crisp opaque white-cream air-puff arcs beneath wide belly.
  - **F4:** Eyes squeeze shut startled mid-drop, tiny arms waving rapidly overhead.
- **Sheet B (F5–F8):**
  - **F5:** Rebounds tilted slightly left, heavy feet kicking rapidly against air rush.
  - **F6:** One cute tiny blink realizing it's okay, stubby arms paddling smoothly.
  - **F7:** Big belly jiggle flattening slightly wide, crisp opaque white upward speed lines framing sides.
  - **F8:** Flaps both arms fast with startled-funny open grin.
- **Sheet C (F9–F12):**
  - **F9:** Levels upright-tilted facing right, legs pedaling comically quickly underneath.
  - **F10:** Arms splay wide catching wind, belly puffing round.
  - **F11:** Subtle upward wind-line ripple near ears smoothing straight downward.
  - **F12:** Smoothly connects back into F1 comical starfish drop pose.

---

### Alolan Vulpix (#037) — Facing `right` | Key: **magenta `#FF00FF`**
*Palette lock: matte snow-white fur, pastel ice-blue ear interiors and curled paw tips, bright sky-blue eyes, billowing cloud-like white tail & head tuft.*

#### `fall` (MISSING — `12f` snowy cloud-tail parachute drop)
- **Sheet A (F1–F4):**
  - **F1:** Falling facing right, startled wide sky-blue eyes, ears streaming straight upward, all 4 ice-blue paws flailing downward-outward, huge cloud-like snowy tail puffing wide overhead like a parachute.
  - **F2:** Rapid alternating paw paddle, 2 crisp opaque white/pale-ice-blue upward wind wisps beside cheeks.
  - **F3:** Head tuft curls flutter smoothly high, cute surprised open mouth.
  - **F4:** Slight nose-down pitch right, huge fluffy tail fanning wide trailing upward air streaks.
- **Sheet B (F5–F8):**
  - **F5:** Rebounds tilted gently left, ears pinned sharply upright, paws scrambling.
  - **F6:** Brief cute squint bracing against breeze, front paws tucked slightly inward.
  - **F7:** Paws spring back wide open, snowy tail cloud billowing high with 2 tiny opaque ice-blue frost pips.
  - **F8:** Determined wide-eyed focus flapping hind paws quickly underneath.
- **Sheet C (F9–F12):**
  - **F9:** Levels facing right, crisp opaque white upward wind lines framing body.
  - **F10:** Alternating brisk paw flutter, fluffy tail rippling steadily overhead.
  - **F11:** Subtle wobble calming smoothly straight down.
  - **F12:** Connects cleanly back into F1 wide cloud-tail drop pose.

#### Optional Polish: `drag` (`8f → 12f`, magenta `#FF00FF`)
- Smooth scruff-dangle loop (NO hand drawn!), icy-blue paws kicking gently, cloud tail swaying lazily left/right, wide surprised sky-blue eyes, flattened-ear peak around F6–F7, returning seamlessly to F1 on F12. *(Existing `vulpix/drag.webp` is already clean at `8f`, so this is optional.)*

---

### Spring Deerling (#585) — Facing `right` | Key: **green `#00FF00`**
*Palette lock: matte pastel-pink upper coat with cream back spots, soft cream belly & long slender legs with dark-brown hooves, large pointed ears with pale yellow inner ear, yellow head flower.*

#### `fall` (MISSING — `12f` startled airborne drop)
- **Sheet A (F1–F4):**
  - **F1:** Falling facing right, all 4 slender legs splayed downward-outward with dark-brown hooves kicking lightly, large ears streaming straight upward, yellow head flower rustling upright, wide startled dark eyes.
  - **F2:** Alternating fast hoof paddle, crisp opaque white upward wind streaks beside shoulders.
  - **F3:** Tiny pink tail & head flower lag slightly upward, 1 crisp opaque pastel-pink petal drifting off flower.
  - **F4:** Slight nose-down pitch right, front hooves reaching gently forward-down.
- **Sheet B (F5–F8):**
  - **F5:** Pitches gently back left catching air, ears rippling tall straight up.
  - **F6:** Brief cute blink tucking front legs slightly toward cream chest.
  - **F7:** All 4 long legs splay wide again, 2 crisp opaque pink petals fluttering upward beside ears.
  - **F8:** Determined cute squint paddling hooves rapidly underneath.
- **Sheet C (F9–F12):**
  - **F9:** Levels facing right, ears pinned high, crisp upward wind lines.
  - **F10:** Fast opposite hoof scramble, head flower bouncing briskly.
  - **F11:** Slight steady downward wobble calming into seam.
  - **F12:** Connects smoothly back into F1 wide splayed airborne drop pose.

#### Optional Polish: `drag` (`8f → 12f`, green `#00FF00`)
- Smooth scruff-dangle loop (NO hand drawn!), all 4 long slender hooves dangling and kicking gently, large ears back, yellow head flower bobbing late on the sway, surprised wide eyes, returning seamlessly to F1 on F12. *(Existing `deerling/drag.webp` is already clean at `8f`, so this is optional.)*
