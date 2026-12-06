#!/usr/bin/env python3
"""Makes the sounds that come with the app: chime.wav, alarm.wav, eating.wav and sleeping.wav.

Every sound is worked out from numbers here (sine waves and filtered noise): nothing is
recorded, sampled or taken from anywhere else. Run it again after changing a sound:

    python3 sounds/_source/make_sounds.py            # writes into sounds/
    python3 sounds/_source/make_sounds.py <folder>   # or into a folder of your choosing

The same numbers always give the same files, byte for byte. Needs Python 3 and numpy.

The four sounds:
  chime     three bell notes going up (C, E, G): what a reminder plays unless told otherwise
  alarm     an alarm clock: two groups of four beeps
  eating    four crunchy bites and a gulp, for a meal or a snack
  sleeping  the first six notes of Brahms' lullaby (Wiegenlied, 1868, long out of copyright)
            on a music box, for bedtime
"""
import os
import struct
import sys

import numpy as np

RATE = 44100


def seconds(length):
    return np.arange(int(round(length * RATE))) / RATE


def place(track, sound, at):
    """Adds a sound into a track, starting `at` seconds in."""
    start = int(round(at * RATE))
    end = min(len(track), start + len(sound))
    if end > start:
        track[start:end] += sound[: end - start]


def fade(sound, attack, release):
    """Ramps the first `attack` and the last `release` seconds, so nothing clicks."""
    out = sound.copy()
    a = min(len(out), int(attack * RATE))
    r = min(len(out), int(release * RATE))
    if a > 0:
        out[:a] *= np.linspace(0.0, 1.0, a)
    if r > 0:
        out[-r:] *= np.linspace(1.0, 0.0, r)
    return out


def bell(pitch, length, ring=0.38, partials=((1.0, 1.0), (2.0, 0.42), (3.0, 0.18), (4.2, 0.08))):
    """A struck note: the pitch and a few tones above it, each dying away, the high ones first."""
    t = seconds(length)
    out = np.zeros_like(t)
    for times, level in partials:
        out += level * np.sin(2 * np.pi * pitch * times * t) * np.exp(-t / (ring / times ** 0.7))
    return fade(out, 0.004, 0.03)


def band(noise, low, high):
    """Keeps only the part of a noise between two pitches."""
    spectrum = np.fft.rfft(noise)
    pitches = np.fft.rfftfreq(len(noise), 1.0 / RATE)
    keep = 1.0 / (1.0 + (low / np.maximum(pitches, 1.0)) ** 6) / (1.0 + (pitches / high) ** 6)
    return np.fft.irfft(spectrum * keep, len(noise))


def chime():
    track = np.zeros(int(1.5 * RATE))
    for index, pitch in enumerate((523.25, 659.25, 783.99)):  # C5, E5, G5
        place(track, bell(pitch, 1.1) * (0.85 + 0.08 * index), 0.16 * index)
    return track, 0.70


def alarm():
    track = np.zeros(int(1.62 * RATE))
    t = seconds(0.085)
    beep = np.sin(2 * np.pi * 1975.5 * t) + 0.28 * np.sin(2 * np.pi * 3 * 1975.5 * t) + 0.12 * np.sin(2 * np.pi * 987.8 * t)
    beep = fade(beep, 0.004, 0.008)
    for group in range(2):
        for index in range(4):
            place(track, beep, 0.02 + group * 0.82 + index * 0.15)
    return track, 0.45


def eating():
    random = np.random.default_rng(7)
    track = np.zeros(int(1.5 * RATE))
    for bite in range(4):
        length = 0.15
        crunch = np.zeros(int(length * RATE))
        # A bite is a handful of little cracks, close together, each a click of noise dying away.
        for crack in range(9):
            at = random.uniform(0.0, 0.105) if crack else 0.0
            size = random.uniform(0.004, 0.014)
            t = seconds(size * 4)
            grain = random.standard_normal(len(t)) * np.exp(-t / size) * random.uniform(0.45, 1.0)
            place(crunch, grain, at)
        crunch = band(crunch, 900.0 + 150.0 * (bite % 2), 5200.0)
        crunch *= np.exp(-seconds(length) / 0.09)
        place(track, fade(crunch, 0.001, 0.02), 0.03 + bite * 0.235)
    # The gulp: a note that dips and comes back up.
    t = seconds(0.17)
    pitch = np.where(t < 0.09, 430.0 - 1700.0 * t, 277.0 + 3600.0 * (t - 0.09))
    gulp = np.sin(2 * np.pi * np.cumsum(pitch) / RATE) * np.sin(np.pi * t / 0.17) ** 1.5
    place(track, 0.75 * gulp, 1.08)
    return track, 0.70


def sleeping():
    track = np.zeros(int(3.3 * RATE))
    step = 0.23
    # E E G, E E G: "Lullaby, and good night", an octave up, as a music box plays it.
    notes = ((659.25, 0.0), (659.25, 1.0), (783.99, 2.0), (659.25, 5.0), (659.25, 6.0), (783.99, 7.0))
    for pitch, at in notes:
        long = at in (2.0, 7.0)
        note = bell(pitch, 1.5 if long else 0.6, ring=0.55 if long else 0.3,
                    partials=((1.0, 1.0), (2.0, 0.5), (3.0, 0.12), (5.4, 0.05)))
        place(track, note * (1.0 if long else 0.8), 0.03 + at * step)
    return track, 0.60


def write(path, track, peak):
    track = track * (peak / np.max(np.abs(track)))
    samples = np.round(track * 32767.0).astype("<i2")
    data = samples.tobytes()
    with open(path, "wb") as file:
        file.write(b"RIFF" + struct.pack("<I", 36 + len(data)) + b"WAVE")
        file.write(b"fmt " + struct.pack("<IHHIIHH", 16, 1, 1, RATE, RATE * 2, 2, 16))
        file.write(b"data" + struct.pack("<I", len(data)) + data)
    return len(samples) / RATE


def main():
    folder = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(os.path.abspath(__file__)), "..")
    os.makedirs(folder, exist_ok=True)
    for name, make in (("chime", chime), ("alarm", alarm), ("eating", eating), ("sleeping", sleeping)):
        track, peak = make()
        length = write(os.path.join(folder, name + ".wav"), track, peak)
        print("%s.wav: %.2f seconds" % (name, length))


if __name__ == "__main__":
    main()
