# Sounds

The built-in audio files in this folder are embedded directly into the program when it is
compiled (`src/DeskDancer/DeskDancer.csproj` takes every `.wav` file here), so nothing has
to be shipped beside it.

## Reminder sounds (`SoundLibrary.BuiltIn`)

These four sounds are listed in the Reminders window and saved by name (without `.wav`).

| File | In the app | What it is |
| --- | --- | --- |
| `chime.wav` | **Chime** | Three warm, shimmering bell notes going up (C5, E5, G5). Default reminder sound. |
| `alarm.wav` | **Alarm** | Two groups of four soft, rounded alarm beeps. |
| `eating.wav` | **Eating** | Four crisp crunchy bites with a gentle body thump, then a playful gulp. |
| `sleeping.wav` | **Sleeping** | The opening six notes of Brahms' *Wiegenlied* on a cozy music box. |

## Effect sounds (`SoundLibrary.EffectBytes`)

Character actions and interactions load these by filename. They are intentionally kept out
of `SoundLibrary.BuiltIn`, so they do not appear in the reminder sound picker.

| File | Used by | What it is |
| --- | --- | --- |
| `icy_breeze.wav` | Vulpix (**Icy Breeze**) | Airy swept wind gust layered with delicate crystalline sparkles (~1.40 s). |
| `wall_bonk.wav` | Wind gust wall impact | Soft cushioned rubbery thud with brief puff and gentle tinkle (~0.30 s). |
| `thunderbolt.wav` | `electric_shock` interactions | Brief static charge ticks into a crisp electric snap and crackling tail (~1.00 s). |
| `surf_swell.wav` | Piplup (**Surf**) | Rising ocean wave whoosh with bubbly crest pops and soft foam decay (~1.80 s). |
| `water_splash.wav` | `surf_wave` mate hit | Playful splash burst paired with a cute rising water bloop (~0.42 s). |
| `body_slam.wav` | `slam_bounce` interactions | Heavy resonant pitch-drop floor thump, warm sub-boom and dust puff (~0.62 s). |

## Format and mastering

Every `.wav` file is mono, 16-bit PCM, 44,100 Hz, generated procedurally with:

- DC offset removal and raised-cosine fade-in/fade-out ramps so the first and last
  samples are exact zero (no clicks or pops).
- Active A-weighted RMS loudness matching across the four reminder sounds
  (`-15.5 dBFS` target), so switching between Chime, Alarm, Eating and Sleeping does not
  cause jarring volume jumps.
- A soft-knee peak ceiling at `-1.0 dBFS` (`0.891` linear) to prevent clipping.

## Where they come from

All built-in sounds are original. `_source/make_sounds.py` works every one of them out from
numbers (additive synthesis, filtered noise and short damped echoes): nothing is recorded,
sampled or taken from anywhere else. The tune **Sleeping** plays is the opening of Brahms'
*Wiegenlied* (Op. 49 No. 4, 1868), which is public domain; the music-box rendering here is
the script's own.

## Regenerating or adding a sound

```bash
python3 sounds/_source/make_sounds.py
```

writes all sound files again (needs Python 3 and `numpy`). Each generator uses a fixed seed,
so running the script always produces the exact same files byte for byte.

- **Adding a reminder sound:** register it in `REMINDER_SOUNDS` inside
  `_source/make_sounds.py`, regenerate, and add its id (without `.wav`) and display name
  to `BuiltIn` in `src/DeskDancer/Sounds/SoundLibrary.cs`.
- **Adding a character effect sound:** write a generator returning `(track, target_aw_db)`,
  register it in `EFFECT_SOUNDS` inside `_source/make_sounds.py`, and regenerate. Load it
  from code with `SoundLibrary.EffectBytes("<name>.wav")`.

Sounds of your own need none of this: the Reminders window takes any `.wav` file
(**Add a sound file...**), and keeps it in a `sounds` folder beside your settings.
