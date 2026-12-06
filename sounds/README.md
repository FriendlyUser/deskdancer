# Sounds

The four sounds a reminder can play. They are built into the program when it is compiled
(`src/DeskDancer/DeskDancer.csproj` takes every `.wav` file in this folder), so nothing
here has to be shipped beside it.

| File | In the app | What it is |
| --- | --- | --- |
| `chime.wav` | **Chime** | Three bell notes going up (C, E, G). What a reminder plays unless told otherwise. |
| `alarm.wav` | **Alarm** | An alarm clock: two groups of four beeps. |
| `eating.wav` | **Eating** | Four crunchy bites and a gulp. |
| `sleeping.wav` | **Sleeping** | The first six notes of a lullaby on a music box. |

Each is mono, 16 bits, 44,100 samples a second, and between one and a half and three and a
half seconds long.

## Where they come from

They are original. `_source/make_sounds.py` works every one of them out from numbers (sine
waves and filtered noise): nothing in them is recorded, sampled or taken from anywhere else.
The tune **Sleeping** plays is the opening of Brahms' *Wiegenlied* (Op. 49 No. 4, 1868),
which is long out of copyright; the playing of it here is the script's own.

## Changing one, or adding one

```bash
python3 sounds/_source/make_sounds.py
```

writes the four files again (it needs Python 3 and numpy). The same numbers always give the
same files, byte for byte, so a change to a file here should come with the change to the
script that made it.

A fifth sound needs its file here, and its name in `BuiltIn` in
`src/DeskDancer/Sounds/SoundLibrary.cs`: the name of the file, without `.wav`, is what a
reminder that plays it is saved with. The smoke test then checks that it is in the program
and can be read. Keep to plain WAV (the program reads 8, 16, 24 and 32 bits and floating
point, mono or stereo) and to a second or three: a reminder's sound comes round again every
three minutes while its note waits.

Sounds of your own need none of this: the reminders window takes any `.wav` file
(**Add a sound file...**), and keeps it in a `sounds` folder beside your settings.
